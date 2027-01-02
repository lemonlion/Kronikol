using Google.Cloud.Spanner.V1;
using Google.Protobuf;
using Grpc.Core;
using Grpc.Core.Interceptors;
using Microsoft.AspNetCore.Http;
using Kronikol.Tracking;

namespace Kronikol.Extensions.Spanner;

/// <summary>
/// gRPC interceptor that tracks all Spanner operations at the transport level.
/// Captures operations regardless of whether the calling code uses SpannerConnection-specific
/// methods (CreateInsertCommand, CreateSelectCommand, etc.) or standard DbCommand.
/// </summary>
public class SpannerTrackingInterceptor : Interceptor, ITrackingComponent
{
    private readonly SpannerTracker _tracker;
    private readonly SpannerTrackingOptions _options;
    private int _invocationCount;

    public SpannerTrackingInterceptor(SpannerTrackingOptions options, IHttpContextAccessor? httpContextAccessor = null)
    {
        _options = options;
        _tracker = new SpannerTracker(options, httpContextAccessor);
    }

    public string ComponentName => $"SpannerTrackingInterceptor ({_options.ServiceName})";
    public bool WasInvoked => _invocationCount > 0;
    public int InvocationCount => _invocationCount;

    /// <summary>
    /// Records a synchronous call as its asynchronous twin. The ADO.NET client makes none, whatever its own caller waits for; code that holds a
    /// <see cref="SpannerClient"/> can.
    /// </summary>
    public override TResponse BlockingUnaryCall<TRequest, TResponse>(
        TRequest request,
        ClientInterceptorContext<TRequest, TResponse> context,
        BlockingUnaryCallContinuation<TRequest, TResponse> continuation)
    {
        Interlocked.Increment(ref _invocationCount);

        if (Begin(context.Method, request, unseenBefore14: true) is not var (opInfo, reqId, traceId))
            return continuation(request, context);

        TResponse response;
        try
        {
            response = continuation(request, context);
        }
        catch (Exception ex)
        {
            _tracker.LogFailure(opInfo, reqId, traceId, ex);
            throw;
        }

        LogAnswer(request, response, opInfo, reqId, traceId);
        return response;
    }

    public override AsyncUnaryCall<TResponse> AsyncUnaryCall<TRequest, TResponse>(
        TRequest request,
        ClientInterceptorContext<TRequest, TResponse> context,
        AsyncUnaryCallContinuation<TRequest, TResponse> continuation)
    {
        Interlocked.Increment(ref _invocationCount);

        if (Begin(context.Method, request) is not var (opInfo, reqId, traceId))
            return continuation(request, context);

        AsyncUnaryCall<TResponse> call;
        try
        {
            call = continuation(request, context);
        }
        catch (Exception ex)
        {
            // A call that throws before it has a response is still answered: before #232 it left the request alone.
            _tracker.LogFailure(opInfo, reqId, traceId, ex, answeredSince12: true);
            throw;
        }

        var wrappedResponse = WrapUnaryResponse(request, call.ResponseAsync, opInfo, reqId, traceId);

        return new AsyncUnaryCall<TResponse>(
            wrappedResponse,
            call.ResponseHeadersAsync,
            call.GetStatus,
            call.GetTrailers,
            call.Dispose);
    }

    public override AsyncServerStreamingCall<TResponse> AsyncServerStreamingCall<TRequest, TResponse>(
        TRequest request,
        ClientInterceptorContext<TRequest, TResponse> context,
        AsyncServerStreamingCallContinuation<TRequest, TResponse> continuation)
    {
        Interlocked.Increment(ref _invocationCount);

        if (Begin(context.Method, request) is not var (opInfo, reqId, traceId))
            return continuation(request, context);

        AsyncServerStreamingCall<TResponse> call;
        try
        {
            call = continuation(request, context);
        }
        catch (Exception ex)
        {
            _tracker.LogFailure(opInfo, reqId, traceId, ex, answeredSince12: true);
            throw;
        }

        // Wrapped with LogResponseContent off too, which collects no rows: the response waits for the stream to end, so a
        // read that fails is drawn as a failure, where logging it here drew every read as answered before it was read.
        var wrappedStream = new TrackingAsyncStreamReader<TResponse>(
            call.ResponseStream, _tracker, _options, opInfo, reqId, traceId, sent: request);

        var originalDispose = call.Dispose;
        void WrappedDispose()
        {
            wrappedStream.LogIfNotAlreadyLogged();
            originalDispose();
        }

        return new AsyncServerStreamingCall<TResponse>(
            wrappedStream,
            call.ResponseHeadersAsync,
            call.GetStatus,
            call.GetTrailers,
            WrappedDispose);
    }

    public override AsyncClientStreamingCall<TRequest, TResponse> AsyncClientStreamingCall<TRequest, TResponse>(
        ClientInterceptorContext<TRequest, TResponse> context,
        AsyncClientStreamingCallContinuation<TRequest, TResponse> continuation)
    {
        Interlocked.Increment(ref _invocationCount);
        return continuation(context);
    }

    public override AsyncDuplexStreamingCall<TRequest, TResponse> AsyncDuplexStreamingCall<TRequest, TResponse>(
        ClientInterceptorContext<TRequest, TResponse> context,
        AsyncDuplexStreamingCallContinuation<TRequest, TResponse> continuation)
    {
        Interlocked.Increment(ref _invocationCount);
        return continuation(context);
    }

    // ─── Private helpers ────────────────────────────────────

    // The request's record, or null for a call that is made and not recorded: one left out, one of no test, and one Kronikol fails on.
    private (SpannerOperationInfo Operation, Guid RequestResponseId, Guid TraceId)? Begin<TRequest, TResponse>(Method<TRequest, TResponse> method, TRequest request,
        bool unseenBefore14 = false)
        where TRequest : class where TResponse : class
    {
        try
        {
            var operation = SpannerOperationClassifier.ClassifyRequest(method.Name, request, withDatabase: true);
            if (!ShouldTrack(operation))
            {
                _tracker.Saw();
                return null;
            }

            var (requestResponseId, traceId) = _tracker.LogRequestOf(operation, request, unseenBefore14: unseenBefore14);
            return requestResponseId == Guid.Empty ? null : (operation, requestResponseId, traceId);
        }
        catch (Exception ex)
        {
            _tracker.NotRecorded(ex);
            return null;
        }
    }

    private bool ShouldTrack(SpannerOperationInfo opInfo) =>
        !_options.ExcludedOperations.Contains(opInfo.Operation);

    private async Task<TResponse> WrapUnaryResponse<TResponse>(
        object request, Task<TResponse> responseTask,
        SpannerOperationInfo opInfo, Guid reqId, Guid traceId)
    {
        TResponse response;
        try
        {
            response = await responseTask;
        }
        catch (Exception ex)
        {
            // Whatever the call fails with: anything but an RpcException left the request alone before #232.
            _tracker.LogFailure(opInfo, reqId, traceId, ex, answeredSince12: ex is not RpcException);
            throw;
        }

        // Outside the try, so that what Kronikol fails on is never taken for the call's own failure.
        LogAnswer(request, response, opInfo, reqId, traceId);
        return response;
    }

    // The content at each detail, so the tracker makes each note at the detail its own verbosity resolves to, and when it needs it.
    private void LogAnswer<TResponse>(object request, TResponse response, SpannerOperationInfo opInfo, Guid reqId, Guid traceId)
    {
        var failure = SpannerResponseFormatter.FailureIn(response);
        if (!_options.LogResponseContent)
        {
            _tracker.LogResponseAtDetail(opInfo, reqId, traceId, _ => null, failure: failure);
            return;
        }

        _tracker.LogResponseAtDetail(opInfo, reqId, traceId, detail => response switch
        {
            ResultSet rs => SpannerResponseFormatter.FormatResultSet(rs, detail, _options.MaxResponseRows),
            CommitResponse cr => SpannerResponseFormatter.FormatCommitResponse(cr),
            ExecuteBatchDmlResponse batch => SpannerResponseFormatter.FormatBatchDmlResponse(batch, detail, (request as ExecuteBatchDmlRequest)?.Statements.Count),
            Transaction tx => $"Transaction: {tx.Id.ToBase64()}",
            _ => null
        }, () => SpannerResponseFormatter.FormatRaw(response), failure);
    }
}
