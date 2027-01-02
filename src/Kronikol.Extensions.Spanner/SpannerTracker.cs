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

    /// <summary>Says in the run's diagnostics that a call is in it without what it carried, because Kronikol could not write that.</summary>
    internal void NotWritten(Exception ex) => SqlCaptureFailure.RecordContent(ComponentName, ex);

    public (Guid RequestResponseId, Guid TraceId) LogRequest(
        SpannerOperationInfo operation, string? content, string? rawContent = null)
        => LogRequestAt(operation, verbosity => verbosity == SpannerTrackingVerbosity.Raw ? rawContent ?? content : content);

    /// <summary>
    /// Logs the request of a call from the message the client sent (<see cref="SpannerRequestFormatter"/>). Its note holds what the call
    /// carried as far as <see cref="SpannerTrackingOptions.MaxRequestRows"/> and <see cref="SpannerTrackingOptions.LogSqlText"/> say.
    /// </summary>
    /// <param name="operation">The call, classified.</param>
    /// <param name="request">The message.</param>
    /// <param name="format">Writes the note of a message with at most so many rows, in place of the formatter.</param>
    /// <param name="unseenBefore14">Whether a call made this way was not recorded before history's rule 14.</param>
    internal (Guid RequestResponseId, Guid TraceId) LogRequestOf(SpannerOperationInfo operation, object? request, Func<object?, int, string?>? format = null, bool unseenBefore14 = false)
    {
        format ??= SpannerRequestFormatter.Format;
        string? Bare() => format(request, 0);
        return LogRequestAt(operation, verbosity =>
            verbosity == SpannerTrackingVerbosity.Raw || _options.LogSqlText ? Written(() => format(request, _options.MaxRequestRows), Bare)
            : request is ExecuteSqlRequest or ExecuteBatchDmlRequest or PartitionQueryRequest ? null
            : Bare(), verbosity => unseenBefore14 ? RecordedBefore.NotRecorded : Before14(request, verbosity));
    }

    /// <summary>
    /// What was recorded before 14 of a call that had no name then but its method's: no address and no note, for history's earlier rules
    /// (<see cref="RequestResponseLog.RecordedBefore14"/>). Null for every other call.
    /// </summary>
    private RecordedBefore? Before14(object? request, SpannerTrackingVerbosity verbosity)
    {
        SpannerOperation? then = request switch
        {
            BatchWriteRequest => SpannerOperation.Other,
            PartitionQueryRequest => SpannerOperation.PartitionQuery,
            PartitionReadRequest => SpannerOperation.PartitionRead,
            _ => null
        };
        if (then is not { } operation)
            return null;
        if (_options.ExcludedOperations.Contains(operation))
            return RecordedBefore.NotRecorded;
        var call = new SpannerOperationInfo(operation);
        return new RecordedBefore(MethodOf(call, verbosity), BuildUri(call, verbosity)) { WithoutContent = true };
    }

    private static OneOf<HttpMethod, string> MethodOf(SpannerOperationInfo operation, SpannerTrackingVerbosity verbosity) =>
        verbosity == SpannerTrackingVerbosity.Raw
            ? SpannerOperationClassifier.GetRawKeyword(operation) ?? "Spanner"
            : SpannerOperationClassifier.GetDiagramLabel(operation, verbosity);

    /// <summary>A note with what the call carried; where that cannot be written, the note <paramref name="without"/> it, and the run's diagnostics say so.</summary>
    internal string? Written(Func<string?> with, Func<string?>? without = null)
    {
        try
        {
            return with();
        }
        catch (Exception ex)
        {
            NotWritten(ex);
            return without?.Invoke();
        }
    }

    /// <summary>
    /// Logs the request of a call whose note depends on the verbosity it is shown at. <paramref name="noteAt"/> is asked only for a record that is
    /// made, once for each verbosity, and never at Summarised, which shows none. What Kronikol fails on stays here: the call is left unrecorded,
    /// and is made.
    /// </summary>
    internal (Guid RequestResponseId, Guid TraceId) LogRequestAt(SpannerOperationInfo operation, Func<SpannerTrackingVerbosity, string?> noteAt,
        Func<SpannerTrackingVerbosity, RecordedBefore?>? before14 = null)
    {
        try
        {
            return RequestLogged(operation, Once(verbosity => verbosity == SpannerTrackingVerbosity.Summarised ? null : noteAt(verbosity)), before14);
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

    private (Guid RequestResponseId, Guid TraceId) RequestLogged(SpannerOperationInfo operation, Func<SpannerTrackingVerbosity, string?> noteAt,
        Func<SpannerTrackingVerbosity, RecordedBefore?>? before14)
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
        var method = MethodOf(operation, effectiveVerbosity);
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
            Phase = TestPhaseContext.Current,
            RecordedBefore14 = before14?.Invoke(effectiveVerbosity)
        }.WithVariants(_options.Verbosity, _options.SetupVerbosity, _options.ActionVerbosity,
            v => new PhaseVariant(MethodOf(operation, v), BuildUri(operation, v), noteAt(v), [], false)));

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
    /// is the note at Raw. <paramref name="failure"/>: why the call failed, where its answer says that it did
    /// (<see cref="SpannerResponseFormatter.FailureIn"/>); until rule 14 it was answered as a success.
    /// </summary>
    internal void LogResponseAtDetail(
        SpannerOperationInfo operation,
        Guid requestResponseId, Guid traceId, Func<SpannerResponseDetail, string?> contentAt, Func<string?>? raw = null, string? failure = null)
        => LogResponseCore(operation, requestResponseId, traceId,
            verbosity => (verbosity == SpannerTrackingVerbosity.Raw ? raw?.Invoke() : null) ?? contentAt(_options.ResolveResponseDetail(verbosity)),
            status: failure is null ? default(OneOf<HttpStatusCode, string>?) : "Error", error: failure, before14: failure is null ? null : RecordedBefore.NotRecorded);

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
        OneOf<HttpStatusCode, string>? status, string? error = null, RecordedBefore? before12 = null, RecordedBefore? before14 = null)
    {
        try
        {
            ResponseLogged(operation, requestResponseId, traceId,
                Once(verbosity => verbosity == SpannerTrackingVerbosity.Summarised && !_options.LogResponseContent ? null : Written(() => noteAt(verbosity))),
                status, error, before12, before14);
        }
        catch (Exception ex)
        {
            NotRecorded(ex);
        }
    }

    private void ResponseLogged(
        SpannerOperationInfo operation,
        Guid requestResponseId, Guid traceId, Func<SpannerTrackingVerbosity, string?> noteAt,
        OneOf<HttpStatusCode, string>? status, string? error, RecordedBefore? before12, RecordedBefore? before14)
    {
        // The call its request opened comes first: an answer is its request's, whatever phase it comes in and whatever flow brings it.
        var call = _open.Take(requestResponseId);
        var leftOut = !PhaseConfiguration.ShouldTrack(_options.TrackDuringSetup, _options.TrackDuringAction) || _options.ExcludedOperations.Contains(operation.Operation);
        if (call is null && leftOut) return;

        var testInfo = IdentityOf(call);
        if (testInfo is null) return;

        // Until 14 an answer was asked what a request is, and dropped where the phase or the flow it came in was left out. A failure among them is a status where
        // history's earlier rules have none.
        if (call is not null && status is not null && (leftOut || !IsOnItsTestsFlow(call)))
            before14 = RecordedBefore.NotRecorded;

        var phase = PhaseConfiguration.PhaseOfAnswer(call, _options.TrackDuringSetup, _options.TrackDuringAction);
        var effectiveVerbosity = PhaseConfiguration.GetEffectiveVerbosity(phase,
            _options.Verbosity, _options.SetupVerbosity, _options.ActionVerbosity);

        var uri = BuildUri(operation, effectiveVerbosity);
        var method = MethodOf(operation, effectiveVerbosity);

        var answer = new RequestResponseLog(
            testInfo.Value.Name, testInfo.Value.Id,
            method, noteAt(effectiveVerbosity), uri, [],
            _options.ServiceName, _options.CallerName,
            RequestResponseType.Response, traceId, requestResponseId, false, status,
            DependencyCategory: DependencyCategories.Spanner)
        {
            AttributionSource = testInfo.Value.Source,
            Phase = phase,
            Error = error,
            RecordedBefore12 = before12,
            RecordedBefore14 = before14
        };
        answer.AttachVariants(phase, _options.Verbosity, _options.SetupVerbosity, _options.ActionVerbosity,
            v => new PhaseVariant(MethodOf(operation, v), BuildUri(operation, v), noteAt(v), [], false));
        Answer(call, answer);
    }

    private bool IsOnItsTestsFlow(OpenCall call) => TestInfoResolver.ResolveWithSource(_httpContextAccessor, _options.CurrentTestInfoFetcher)?.Id == call.Request.TestId;

    // The test an answer belongs to: its request's, read once, when the request was logged (OpenCall); read now only for a call this tracker did not open.
    private TestIdentity? IdentityOf(OpenCall? call) => call is not null
        ? new TestIdentity(call.Request.TestName, call.Request.TestId, call.Request.AttributionSource ?? AttributionSource.None)
        : TestInfoResolver.ResolveFor(this, _httpContextAccessor, _options.CurrentTestInfoFetcher);

    // The answer ends the call its request opened; one the tracker did not open, a consumer's own pair, is logged as it is.
    private static void Answer(OpenCall? call, RequestResponseLog response)
    {
        if (call is not null)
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
        // Every request seen and not answered yet, in the order they came, those with no record among them: the answer of a call that was
        // left out is then nobody else's. One that is never answered is let go of when this many have come since: a server has few calls in flight, and a
        // message can be large.
        const int inFlight = 1_000;
        var waiting = new LinkedList<(string Method, IMessage Request, DateTimeOffset At, (Guid ReqId, Guid TraceId, SpannerOperationInfo Op)? Record)>();

        void OnRequest(string methodName, IMessage request, DateTimeOffset timestamp)
        {
            var opInfo = SpannerOperationClassifier.ClassifyRequest(methodName, request, withDatabase: false);
            var (reqId, traceId) = tracker.LogRequestOf(opInfo, request);
            lock (waiting)
            {
                waiting.AddLast((methodName, request, timestamp, reqId == Guid.Empty ? null : (reqId, traceId, opInfo)));
                if (waiting.Count > inFlight)
                    waiting.RemoveFirst();
            }
        }

        // A server hands on the request with its answer: the message it was sent, or one of its own that says the same, of the same method, and of several the
        // one that was sent when the answer says it was. Found by the method's name alone, until 5.47.1, the answer of one of two calls in flight went to
        // the other (#252).
        bool Waited(string methodName, IMessage request, DateTimeOffset sent, out (Guid ReqId, Guid TraceId, SpannerOperationInfo Op)? record)
        {
            lock (waiting)
            {
                var (found, apart) = (default(LinkedListNode<(string Method, IMessage Request, DateTimeOffset At, (Guid, Guid, SpannerOperationInfo)? Record)>), TimeSpan.MaxValue);
                for (var node = waiting.First; node is not null; node = node.Next)
                {
                    if (ReferenceEquals(node.Value.Request, request))
                    {
                        found = node;
                        break;
                    }
                    var late = (node.Value.At - sent).Duration();
                    if (node.Value.Method == methodName && late < apart && node.Value.Request.Equals(request))
                        (found, apart) = (node, late);
                }

                record = found?.Value.Record;
                if (found is null)
                    return false;
                waiting.Remove(found);
                return true;
            }
        }

        void OnResponse(string methodName, IMessage request, IMessage? response,
            TimeSpan duration, StatusCode? statusCode, DateTimeOffset timestamp)
        {
            var waited = Waited(methodName, request, timestamp - duration, out var record);
            if (waited && record is null)
                return;

            // One whose request was not seen is logged by itself.
            var (reqId, traceId, op) = record ?? (Guid.Empty, Guid.Empty, SpannerOperationClassifier.ClassifyRequest(methodName, request, withDatabase: false));

            // A call that failed is drawn with its error, as through the ADO.NET command and the interceptor: the
            // status is all the observer has of it, so the status names it.
            if (statusCode is { } code && code != StatusCode.OK)
                tracker.LogResponseCore(op, reqId, traceId, _ => code.ToString(), status: "Error", error: code.ToString());
            // One that went well as a call can say in its answer that a part of it failed.
            else if (SpannerResponseFormatter.FailureIn(response) is { } failure)
                tracker.LogResponseAtDetail(op, reqId, traceId, detail => !tracker._options.LogResponseContent ? null
                    : response is ExecuteBatchDmlResponse batch ? SpannerResponseFormatter.FormatBatchDmlResponse(batch, detail, (request as ExecuteBatchDmlRequest)?.Statements.Count) : null, failure: failure);
            else
                tracker.LogResponse(op, reqId, traceId, null);
        }

        return (OnRequest, OnResponse);
    }
}
