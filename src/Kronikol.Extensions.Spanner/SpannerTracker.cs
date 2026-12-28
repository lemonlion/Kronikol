using System.Net;
using Kronikol.Constants;
using Google.Cloud.Spanner.V1;
using Google.Protobuf;
using Grpc.Core;
using Microsoft.AspNetCore.Http;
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

    public (Guid RequestResponseId, Guid TraceId) LogRequest(
        SpannerOperationInfo operation, string? content, string? rawContent = null)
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

        var logContent = effectiveVerbosity == SpannerTrackingVerbosity.Summarised ? null :
            effectiveVerbosity == SpannerTrackingVerbosity.Raw ? (rawContent ?? content) : content;

        _open.Open(new RequestResponseLog(
            testInfo.Value.Name, testInfo.Value.Id,
            method, logContent, uri, [],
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
                BuildUri(operation, v),
                v == SpannerTrackingVerbosity.Summarised ? null :
                    v == SpannerTrackingVerbosity.Raw ? (rawContent ?? content) : content,
                [], false)));

        return (requestResponseId, traceId);
    }

    public void LogResponse(
        SpannerOperationInfo operation,
        Guid requestResponseId, Guid traceId, string? content, string? rawContent = null)
        => LogResponseCore(operation, requestResponseId, traceId, _ => content, rawContent, status: null);

    /// <summary>
    /// Logs a response whose note depends on the detail it is made at, such as the rows a query read: the call's note
    /// and each phase's are made at the detail their own verbosity resolves to. Made once, at the base verbosity, a
    /// Detailed phase of a Summarised tracker had a count where it lists the rows.
    /// </summary>
    internal void LogResponseAtDetail(
        SpannerOperationInfo operation,
        Guid requestResponseId, Guid traceId, Func<SpannerResponseDetail, string?> contentAt, string? rawContent = null)
        => LogResponseCore(operation, requestResponseId, traceId,
            verbosity => contentAt(_options.ResolveResponseDetail(verbosity)), rawContent, status: null);

    /// <summary>
    /// Logs the response of a call that failed: status <c>Error</c>, with the exception's message as its content and its
    /// message chain as the error (<see cref="FailedSend.Describe"/>). Without it a failed call is drawn as an answer with
    /// nothing in it. <paramref name="answeredSince12"/>: the call was left unanswered, or answered as a success, before #232,
    /// which history's earlier rules still read (<see cref="RequestResponseLog.RecordedBefore12"/>).
    /// </summary>
    internal void LogFailure(SpannerOperationInfo operation, Guid requestResponseId, Guid traceId, Exception exception,
        bool answeredSince12 = false)
        => LogResponseCore(operation, requestResponseId, traceId, _ => exception.Message, rawContent: null, status: "Error",
            error: FailedSend.Describe(exception), before12: answeredSince12 ? RecordedBefore.NotRecorded : null);

    private void LogResponseCore(
        SpannerOperationInfo operation,
        Guid requestResponseId, Guid traceId, Func<SpannerTrackingVerbosity, string?> contentAt, string? rawContent,
        OneOf<HttpStatusCode, string>? status, string? error = null, RecordedBefore? before12 = null)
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

        var logContent = effectiveVerbosity == SpannerTrackingVerbosity.Summarised && !_options.LogResponseContent ? null :
            effectiveVerbosity == SpannerTrackingVerbosity.Raw ? (rawContent ?? contentAt(effectiveVerbosity)) : contentAt(effectiveVerbosity);

        Answer(requestResponseId, new RequestResponseLog(
            testInfo.Value.Name, testInfo.Value.Id,
            method, logContent, uri, [],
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
                BuildUri(operation, v),
                v == SpannerTrackingVerbosity.Summarised && !_options.LogResponseContent ? null :
                    v == SpannerTrackingVerbosity.Raw ? (rawContent ?? contentAt(v)) : contentAt(v),
                [], false)));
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
            var (content, rawContent) = RequestContent(request, tracker._options);
            var (reqId, traceId) = tracker.LogRequest(opInfo, content, rawContent);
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
                tracker.LogResponseCore(op, reqId, traceId, _ => code.ToString(), rawContent: null, status: "Error", error: code.ToString());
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

    /// <summary>
    /// A request's content at Detailed verbosity and at Raw, as the ADO.NET command gives its own: a statement's SQL text
    /// is the Detailed content only when <see cref="SpannerTrackingOptions.LogSqlText"/> is on, and always the Raw
    /// content. Both are given whatever the current phase's verbosity, since <see cref="LogRequest"/> leaves content out
    /// at Summarised and takes each phase's own for its variants.
    /// </summary>
    internal static (string? Content, string? RawContent) RequestContent(object? request, SpannerTrackingOptions options)
    {
        var sql = request switch
        {
            ExecuteSqlRequest statement => statement.Sql,
            ExecuteBatchDmlRequest batch => string.Join("\n", batch.Statements.Select(s => s.Sql)),
            _ => null
        };
        if (sql is not null)
            return (options.LogSqlText ? sql : null, sql);

        var content = request switch
        {
            ReadRequest read => $"Read table: {read.Table}",
            CommitRequest commit => FormatCommitContent(commit),
            _ => null
        };
        return (content, content);
    }

    private static string FormatCommitContent(CommitRequest commit)
    {
        if (commit.Mutations.Count == 0) return "Commit (no mutations)";

        var parts = commit.Mutations.Select(m => m.OperationCase switch
        {
            Mutation.OperationOneofCase.Insert => $"INSERT {m.Insert.Table}",
            Mutation.OperationOneofCase.Update => $"UPDATE {m.Update.Table}",
            Mutation.OperationOneofCase.InsertOrUpdate => $"UPSERT {m.InsertOrUpdate.Table}",
            Mutation.OperationOneofCase.Replace => $"REPLACE {m.Replace.Table}",
            Mutation.OperationOneofCase.Delete => $"DELETE {m.Delete.Table}",
            _ => "Unknown mutation"
        });

        return string.Join("; ", parts);
    }
}