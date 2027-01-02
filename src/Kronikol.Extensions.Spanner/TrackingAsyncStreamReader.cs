using Google.Cloud.Spanner.V1;
using Grpc.Core;

namespace Kronikol.Extensions.Spanner;

/// <summary>
/// Wraps a streamed call's IAsyncStreamReader: logs the response when the stream ends, with the PartialResultSet rows
/// read while LogResponseContent is on, or the failure when a read throws.
/// </summary>
internal sealed class TrackingAsyncStreamReader<TResponse> : IAsyncStreamReader<TResponse>
{
    private readonly IAsyncStreamReader<TResponse> _inner;
    private readonly SpannerTracker _tracker;
    private readonly SpannerTrackingOptions _options;
    private readonly SpannerOperationInfo _opInfo;
    private readonly Guid _reqId;
    private readonly Guid _traceId;
    private readonly int? _groups;
    private SpannerRowCollector? _rows;
    private string? _failure;
    private int _answered, _committed;
    private bool _logged, _ended;

    public TrackingAsyncStreamReader(
        IAsyncStreamReader<TResponse> inner,
        SpannerTracker tracker,
        SpannerTrackingOptions options,
        SpannerOperationInfo opInfo,
        Guid reqId, Guid traceId, SpannerRowCollector? rows = null, object? sent = null)
    {
        _inner = inner;
        _tracker = tracker;
        _options = options;
        _opInfo = opInfo;
        _reqId = reqId;
        _traceId = traceId;
        _groups = (sent as BatchWriteRequest)?.MutationGroups.Count;
        var resumed = sent is ExecuteSqlRequest { ResumeToken.IsEmpty: false } or ReadRequest { ResumeToken.IsEmpty: false };
        _rows = options.LogResponseContent ? rows ?? new SpannerRowCollector(options.MaxResponseRows, resumed) : null;
    }

    public TResponse Current => _inner.Current;

    public async Task<bool> MoveNext(CancellationToken cancellationToken)
    {
        bool hasNext;
        try
        {
            hasNext = await _inner.MoveNext(cancellationToken);
        }
        catch (Exception ex)
        {
            // A read that fails is drawn as a unary call that fails is: status Error, with the call's message. Anything but
            // an RpcException was answered as a success when the call was disposed before #232.
            if (!_logged)
            {
                _logged = true;
                _tracker.LogFailure(_opInfo, _reqId, _traceId, ex, answeredSince12: ex is not RpcException);
            }
            throw;
        }

        // Outside the try, so that what Kronikol fails on is never taken for the read's own failure.
        _ended = !hasNext;
        if (!hasNext)
            LogIfNotAlreadyLogged();
        else if (_rows is not null && _inner.Current is PartialResultSet message)
            Read(_rows, message);
        else if (_inner.Current is BatchWriteResponse written)
            Read(written);
        return hasNext;
    }

    // A batch of writes is committed group by group, and each message says of some of them how that went.
    private void Read(BatchWriteResponse written)
    {
        _answered += written.Indexes.Count;
        if (SpannerResponseFormatter.FailureIn(written) is { } failure)
            _failure ??= failure;
        else
            _committed += written.Indexes.Count;
    }

    // Each message as it arrives, before the client has it: what is left unread of the rows is left out of the note, and the stream goes on.
    private void Read(SpannerRowCollector rows, PartialResultSet message)
    {
        try
        {
            rows.Add(message);
        }
        catch (Exception ex)
        {
            _rows = null;
            _tracker.NotWritten(ex);
        }
    }

    /// <summary>
    /// Logs the response with the rows read so far if it is not logged yet. Called when the call is disposed, so a
    /// stream left before its end is still answered.
    /// </summary>
    internal void LogIfNotAlreadyLogged()
    {
        if (_logged) return;
        _logged = true;
        LogStreamResponse();
    }

    // Each note is made at the detail its own verbosity resolves to, from the rows read once.
    private void LogStreamResponse() => _tracker.LogResponseAtDetail(_opInfo, _reqId, _traceId, detail =>
        _failure is not null && _options.LogResponseContent && _groups is { } groups ? Committed($"of {groups} mutation group{(groups == 1 ? "" : "s")}") : _rows?.Format(detail),
        failure: _failure);

    // The application can leave the stream at the first group that failed, and what became of those behind it is in no message it has read.
    private string Committed(string ofAll) => _ended ? $"{_committed} {ofAll} committed" : $"{_answered} {ofAll} answered, {_committed} committed";
}
