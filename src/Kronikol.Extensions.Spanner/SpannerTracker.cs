using System.Net;
using Kronikol.Constants;
using Google.Cloud.Spanner.V1;
using Google.Protobuf;
using Grpc.Core;
using Microsoft.AspNetCore.Http;
using Kronikol.Sql;
using Kronikol.Tracking;

namespace Kronikol.Extensions.Spanner;

/// <summary>
/// Tracks Google Cloud Spanner operations by intercepting client interactions for test visualization.
/// </summary>
public class SpannerTracker : ITrackingComponent
{
    private readonly SpannerTrackingOptions _options;
    private readonly IHttpContextAccessor? _httpContextAccessor;
    private readonly OpenCalls _open = new();
    private int _invocationCount;

    public SpannerTracker(SpannerTrackingOptions options, IHttpContextAccessor? httpContextAccessor = null)
    {
        _options = options;
        _httpContextAccessor = httpContextAccessor ?? options.HttpContextAccessor;
        TrackingComponentRegistry.Register(this);
    }

    public string ComponentName => $"SpannerTracker ({_options.ServiceName})";
    public bool WasInvoked => _invocationCount > 0;
    public int InvocationCount => _invocationCount;
    public bool HasHttpContextAccessor => _httpContextAccessor is not null;
    internal SpannerTrackingOptions Options => _options;

    /// <summary>Counts a call the interceptor saw and passes on unrecorded, so the tracker does not read as one nothing reached.</summary>
    internal void Saw() => Interlocked.Increment(ref _invocationCount);

    /// <summary>Says in the run's diagnostics that a call was left out of it, because Kronikol could not record it.</summary>
    internal void NotRecorded(Exception ex) => SqlCaptureFailure.Record(ComponentName, ex);

    public (Guid RequestResponseId, Guid TraceId) LogRequest(
        SpannerOperationInfo operation, string? content, string? rawContent = null)
        => LogRequestAt(operation, verbosity => verbosity == SpannerTrackingVerbosity.Raw ? rawContent ?? content : content);

    /// <summary>
    /// Logs the request of a call from the message the client sent (<see cref="SpannerRequestFormatter"/>). Its note holds what the call
    /// carried as far as <see cref="SpannerTrackingOptions.MaxRequestRows"/> and <see cref="SpannerTrackingOptions.LogSqlText"/> say.
    /// </summary>
    internal (Guid RequestResponseId, Guid TraceId) LogRequestOf(SpannerOperationInfo operation, object? request, Func<object?, int, string?>? format = null)
    {
        format ??= SpannerRequestFormatter.Format;
        string? Bare() => format(request, 0);
        return LogRequestAt(operation, verbosity =>
            verbosity == SpannerTrackingVerbosity.Raw || _options.LogSqlText ? Written(() => format(request, _options.MaxRequestRows), Bare)
            : request is ExecuteSqlRequest or ExecuteBatchDmlRequest ? null
            : Bare());
    }

    /// <summary>A note with what the call carried; where that cannot be written, the note <paramref name="without"/> it, and the run's diagnostics say so.</summary>
    internal string? Written(Func<string?> with, Func<string?>? without = null)
    {
        try
        {
            return with();
        }
        catch (Exception ex)
        {
            SqlCaptureFailure.RecordContent(ComponentName, ex);
            return without?.Invoke();
        }
    }

    /// <summary>
    /// Logs the request of a call whose note depends on the verbosity it is shown at. <paramref name="noteAt"/> is asked only for a record that is
    /// made, once for each verbosity, and never at Summarised, which shows none. What Kronikol fails on stays here: the call is left unrecorded,
    /// and is made.
    /// </summary>
    internal (Guid RequestResponseId, Guid TraceId) LogRequestAt(SpannerOperationInfo operation, Func<SpannerTrackingVerbosity, string?> noteAt)
    {
        try
        {
            return RequestLogged(operation, Once(verbosity => verbosity == SpannerTrackingVerbosity.Summarised ? null : noteAt(verbosity)));
        }
        catch (Exception ex)
        {
            NotRecorded(ex);
            return (Guid.Empty, Guid.Empty);
        }
    }

    // A record and the phases it is drawn in share a note where they share a verbosity.
    private static Func<SpannerTrackingVerbosity, string?> Once(Func<SpannerTrackingVerbosity, string?> noteAt)
    {
        var made = new Dictionary<SpannerTrackingVerbosity, string?>();
        return verbosity => made.TryGetValue(verbosity, out var note) ? note : made[verbosity] = noteAt(verbosity);
    }

    private (Guid RequestResponseId, Guid TraceId) RequestLogged(SpannerOperationInfo operation, Func<SpannerTrackingVerbosity, string?> noteAt)
    {
        Interlocked.Increment(ref _invocationCount);

        if (!PhaseConfiguration.ShouldTrack(_options.TrackDuringSetup, _options.TrackDuringAction))
            return (Guid.Empty, Guid.Empty);

        if (_options.ExcludedOperations.Contains(operation.Operation))
            return (Guid.Empty, Guid.Empty);

        var testInfo = TestInfoResolver.ResolveFor(this, _httpContextAccessor, _options.CurrentTestInfoFetcher);
        if (testInfo is null) return (Guid.Empty, Guid.Empty);

        var effectiveVerbosity = PhaseConfiguration.GetEffectiveVerbosity(
            _options.Verbosity, _options.SetupVerbosity, _options.ActionVerbosity);

        var uri = BuildUri(operation, effectiveVerbosity);
        var label = SpannerOperationClassifier.GetDiagramLabel(operation, effectiveVerbosity);
        OneOf<HttpMethod, string> method = effectiveVerbosity == SpannerTrackingVerbosity.Raw
            ? SpannerOperationClassifier.GetRawKeyword(operation) ?? "Spanner"
            : label;
        var traceId = Guid.NewGuid();
        var requestResponseId = Guid.NewGuid();

        _open.Open(new RequestResponseLog(
            testInfo.Value.Name, testInfo.Value.Id,
            method, noteAt(effectiveVerbosity), uri, [],
            _options.ServiceName, _options.CallerName,
            RequestResponseType.Request, traceId, requestResponseId, false,
            DependencyCategory: DependencyCategories.Spanner)
        {
            AttributionSource = testInfo.Value.Source,
            Phase = TestPhaseContext.Current
        }.WithVariants(_options.Verbosity, _options.SetupVerbosity, _options.ActionVerbosity,
            v => new PhaseVariant(
                v == SpannerTrackingVerbosity.Raw
                    ? SpannerOperationClassifier.GetRawKeyword(operation) ?? "Spanner"
                    : SpannerOperationClassifier.GetDiagramLabel(operation, v),
                BuildUri(operation, v), noteAt(v), [], false)));

        return (requestResponseId, traceId);
    }

    public void LogResponse(
        SpannerOperationInfo operation,
        Guid requestResponseId, Guid traceId, string? content, string? rawContent = null)
        => LogResponseCore(operation, requestResponseId, traceId,
            verbosity => verbosity == SpannerTrackingVerbosity.Raw ? rawContent ?? content : content, status: null);

    /// <summary>
    /// Logs a response whose note depends on the detail it is made at, such as the rows a query read: the call's note
    /// and each phase's are made at the detail their own verbosity resolves to. Made once, at the base verbosity, a
    /// Detailed phase of a Summarised tracker had a count where it lists the rows. <paramref name="raw"/>, when it has one,
    /// is the note at Raw.
    /// </summary>
    internal void LogResponseAtDetail(
        SpannerOperationInfo operation,
        Guid requestResponseId, Guid traceId, Func<SpannerResponseDetail, string?> contentAt, Func<string?>? raw = null)
        => LogResponseCore(operation, requestResponseId, traceId,
            verbosity => (verbosity == SpannerTrackingVerbosity.Raw ? raw?.Invoke() : null) ?? contentAt(_options.ResolveResponseDetail(verbosity)), status: null);

    /// <summary>
    /// Logs the response of a call that failed: status <c>Error</c>, with the exception's message as its content and its
    /// message chain as the error (<see cref="FailedSend.Describe"/>). Without it a failed call is drawn as an answer with
    /// nothing in it. <paramref name="answeredSince12"/>: the call was left unanswered, or answered as a success, before #232,
    /// which history's earlier rules still read (<see cref="RequestResponseLog.RecordedBefore12"/>).
    /// </summary>
    internal void LogFailure(SpannerOperationInfo operation, Guid requestResponseId, Guid traceId, Exception exception,
        bool answeredSince12 = false)
        => LogResponseCore(operation, requestResponseId, traceId, _ => exception.Message, status: "Error",
            // An exception of the application's can be one whose message cannot be made, and it is still the one the call failed with.
            error: Written(() => FailedSend.Describe(exception), () => exception.GetType().Name), before12: answeredSince12 ? RecordedBefore.NotRecorded : null);

    // The one way an answer is logged, and nothing it fails on leaves it: the call has been made, and the application has its answer to come.
    private void LogResponseCore(
        SpannerOperationInfo operation,
        Guid requestResponseId, Guid traceId, Func<SpannerTrackingVerbosity, string?> noteAt,
        OneOf<HttpStatusCode, string>? status, string? error = null, RecordedBefore? before12 = null)
    {
        try
        {
            ResponseLogged(operation, requestResponseId, traceId,
                Once(verbosity => verbosity == SpannerTrackingVerbosity.Summarised && !_options.LogResponseContent ? null : Written(() => noteAt(verbosity))),
                status, error, before12);
        }
        catch (Exception ex)
        {
            NotRecorded(ex);
        }
    }

    private void ResponseLogged(
        SpannerOperationInfo operation,
        Guid requestResponseId, Guid traceId, Func<SpannerTrackingVerbosity, string?> noteAt,
        OneOf<HttpStatusCode, string>? status, string? error, RecordedBefore? before12)
    {
        if (!PhaseConfiguration.ShouldTrack(_options.TrackDuringSetup, _options.TrackDuringAction)) return;
        if (_options.ExcludedOperations.Contains(operation.Operation)) return;

        var testInfo = TestInfoResolver.ResolveFor(this, _httpContextAccessor, _options.CurrentTestInfoFetcher);
        if (testInfo is null) return;

        var effectiveVerbosity = PhaseConfiguration.GetEffectiveVerbosity(
            _options.Verbosity, _options.SetupVerbosity, _options.ActionVerbosity);

        var uri = BuildUri(operation, effectiveVerbosity);
        var label = SpannerOperationClassifier.GetDiagramLabel(operation, effectiveVerbosity);
        OneOf<HttpMethod, string> method = effectiveVerbosity == SpannerTrackingVerbosity.Raw
            ? SpannerOperationClassifier.GetRawKeyword(operation) ?? "Spanner"
            : label;

        Answer(requestResponseId, new RequestResponseLog(
            testInfo.Value.Name, testInfo.Value.Id,
            method, noteAt(effectiveVerbosity), uri, [],
            _options.ServiceName, _options.CallerName,
            RequestResponseType.Response, traceId, requestResponseId, false, status,
            DependencyCategory: DependencyCategories.Spanner)
        {
            AttributionSource = testInfo.Value.Source,
            Phase = TestPhaseContext.Current,
            Error = error,
            RecordedBefore12 = before12
        }.WithVariants(_options.Verbosity, _options.SetupVerbosity, _options.ActionVerbosity,
            v => new PhaseVariant(
                v == SpannerTrackingVerbosity.Raw
                    ? SpannerOperationClassifier.GetRawKeyword(operation) ?? "Spanner"
                    : SpannerOperationClassifier.GetDiagramLabel(operation, v),
                BuildUri(operation, v), noteAt(v), [], false)));
    }

    // The answer ends the call its request opened (OpenCall); one the tracker did not open, a consumer's own pair, is logged as it is.
    private void Answer(Guid requestResponseId, RequestResponseLog response)
    {
        if (_open.Take(requestResponseId) is { } call)
            call.Answer(response);
        else
            RequestResponseLogger.Log(response);
    }

    private static Uri BuildUri(SpannerOperationInfo op, SpannerTrackingVerbosity effectiveVerbosity)
    {
        var db = op.DatabaseId ?? "unknown";
        var table = op.TableName;

        return effectiveVerbosity switch
        {
            SpannerTrackingVerbosity.Raw when op.DatabaseId is not null =>
                new Uri($"spanner:///{op.DatabaseId}" + (table is not null ? $"/{table}" : "")),
            SpannerTrackingVerbosity.Raw =>
                new Uri($"spanner:///unknown" + (table is not null ? $"/{table}" : "")),
            _ when table is not null =>
                new Uri($"spanner:///{table}"),
            _ =>
                new Uri($"spanner:///{db}")
        };
    }

    /// <summary>
    /// Creates a pair of observer delegates for wiring to a Spanner server's
    /// OnRequestReceived/OnResponseSent callbacks. The delegates use standard types
    /// (string, IMessage, DateTimeOffset, etc.) — no dependency on any emulator package.
    /// </summary>
    /// <returns>
    /// A tuple of (onRequest, onResponse) delegates that can be assigned to server callbacks.
    /// </returns>
    public static (
        Action<string, IMessage, DateTimeOffset> OnRequest,
        Action<string, IMessage, IMessage?, TimeSpan, StatusCode?, DateTimeOffset> OnResponse
    ) CreateServerObservers(SpannerTracker tracker)
    {
        // Track request-response ID pairs keyed by a per-call correlation
        var pendingRequests = new System.Collections.Concurrent.ConcurrentDictionary<string, (Guid ReqId, Guid TraceId, SpannerOperationInfo Op)>();

        void OnRequest(string methodName, IMessage request, DateTimeOffset timestamp)
        {
            var opInfo = ClassifyServerRequest(methodName, request);
            var (reqId, traceId) = tracker.LogRequestOf(opInfo, request);
            if (reqId != Guid.Empty)
            {
                // Store for pairing with response using a correlation key
                var key = $"{methodName}:{timestamp.Ticks}:{request.GetHashCode()}";
                pendingRequests[key] = (reqId, traceId, opInfo);
            }
        }

        void OnResponse(string methodName, IMessage request, IMessage? response,
            TimeSpan duration, StatusCode? statusCode, DateTimeOffset timestamp)
        {
            // Try to find the matching request
            // Walk backwards through pending requests for this method
            (Guid ReqId, Guid TraceId, SpannerOperationInfo Op)? matched = null;
            foreach (var kvp in pendingRequests)
            {
                if (kvp.Key.StartsWith($"{methodName}:"))
                {
                    if (pendingRequests.TryRemove(kvp.Key, out var value))
                    {
                        matched = value;
                        break;
                    }
                }
            }

            var (op, reqId, traceId) = matched is { } pending
                ? (pending.Op, pending.ReqId, pending.TraceId)
                // Fallback: log as standalone if we can't match
                : (ClassifyServerRequest(methodName, request), Guid.Empty, Guid.Empty);

            // A call that failed is drawn with its error, as through the ADO.NET command and the interceptor: the
            // status is all the observer has of it, so the status names it.
            if (statusCode is { } code && code != StatusCode.OK)
                tracker.LogResponseCore(op, reqId, traceId, _ => code.ToString(), status: "Error", error: code.ToString());
            else
                tracker.LogResponse(op, reqId, traceId, null);
        }

        return (OnRequest, OnResponse);
    }

    private static SpannerOperationInfo ClassifyServerRequest(string methodName, IMessage request)
    {
        string? tableName = null;
        string? databaseId = null;
        string? sqlText = null;
        var statement = SpannerOperation.Other;

        switch (request)
        {
            case ExecuteSqlRequest sql:
                sqlText = sql.Sql;
                var sqlClassified = SpannerOperationClassifier.ClassifySql(sql.Sql);
                tableName = sqlClassified.TableName;
                statement = sqlClassified.Operation;
                break;
            case ReadRequest read:
                tableName = read.Table;
                break;
            case CommitRequest commit when commit.Mutations.Count > 0:
                var m = commit.Mutations[0];
                tableName = m.OperationCase switch
                {
                    Mutation.OperationOneofCase.Insert => m.Insert.Table,
                    Mutation.OperationOneofCase.Update => m.Update.Table,
                    Mutation.OperationOneofCase.InsertOrUpdate => m.InsertOrUpdate.Table,
                    Mutation.OperationOneofCase.Replace => m.Replace.Table,
                    Mutation.OperationOneofCase.Delete => m.Delete.Table,
                    _ => null
                };
                break;
        }

        var op = SpannerOperationClassifier.ClassifyGrpc(methodName, tableName, databaseId);
        if (sqlText is not null) op = op with { SqlText = sqlText };

        // ExecuteSql carries DML as well as queries, which the method name cannot tell apart (as SpannerTrackingInterceptor).
        if (statement != SpannerOperation.Other)
            op = op with { Operation = statement };

        // Reclassify Commit with mutations to specific operation type
        if (request is CommitRequest commitReq && commitReq.Mutations.Count > 0)
        {
            var mutation = commitReq.Mutations[0];
            var (operation, table) = mutation.OperationCase switch
            {
                Mutation.OperationOneofCase.Insert => (SpannerOperation.Insert, mutation.Insert.Table),
                Mutation.OperationOneofCase.Update => (SpannerOperation.Update, mutation.Update.Table),
                Mutation.OperationOneofCase.InsertOrUpdate => (SpannerOperation.InsertOrUpdate, mutation.InsertOrUpdate.Table),
                Mutation.OperationOneofCase.Replace => (SpannerOperation.Replace, mutation.Replace.Table),
                Mutation.OperationOneofCase.Delete => (SpannerOperation.Delete, mutation.Delete.Table),
                _ => (SpannerOperation.Commit, op.TableName)
            };
            op = op with { Operation = operation, TableName = table };
        }

        return op;
    }
}
