namespace Kronikol.Ingestion;

/// <summary>How many tests were in flight when a call was made, as their windows have it.</summary>
internal enum InFlight
{
    /// <summary>The call has no timestamp, so nothing can say.</summary>
    Untimed,

    /// <summary>No test's window held it.</summary>
    None,

    /// <summary>One test's did.</summary>
    One,

    /// <summary>Those of two or more tests did.</summary>
    Several,
}

/// <summary>
/// How many tests were in flight when each call of a capture was made: the one reading behind
/// <see cref="WindowAttributionMode.ExclusiveOnly"/>, for which calls the window pass gives a test, how many it counts, and
/// what the ingest says of those left without one.
/// </summary>
/// <remarks>
/// <para>
/// A call is judged by its request. A response answers as the request it answers, wherever the two sit in the files, and
/// for itself when it has no pair id or its request is not in the capture. Where two requests share a pair id, each answers
/// for itself and their responses for the first of them in the files, as nothing says which is whose; the window pass asks
/// that only of a response none of whose requests it could place.
/// </para>
/// <para>
/// It holds the calls' times by pair id and no record, so it can be asked about a record after a later pass has copied,
/// sorted or merged the list. That is why the ingest asks it at the end rather than carrying a number from the pass: a
/// number added up while judging counted a call once where a response followed its request, and was out of date once the
/// merge had named a call (#179).
/// </para>
/// </remarks>
internal sealed class TestsInFlight
{
    private readonly IReadOnlyList<IngestAttribution.TestWindow> _windows;
    private readonly Dictionary<string, DateTimeOffset?> _requestedAt = new(StringComparer.Ordinal);
    private readonly Dictionary<DateTimeOffset, (InFlight Count, string? Only)> _judged = [];

    public TestsInFlight(IReadOnlyList<InteractionRecord> records, IReadOnlyList<IngestAttribution.TestWindow> windows)
    {
        _windows = windows;
        foreach (var record in records)
        {
            if (record.RequestResponseId is { Length: > 0 } id && !IngestAttribution.IsResponse(record))
                _requestedAt.TryAdd(id, record.Timestamp);
        }
    }

    /// <summary>How many tests were in flight when <paramref name="record"/>'s call was made.</summary>
    public InFlight WhenMade(InteractionRecord record) => Judge(MadeAt(record)).Count;

    /// <summary>The test in flight when <paramref name="record"/>'s call was made, when there was exactly one.</summary>
    public string? OnlyTest(InteractionRecord record) => Judge(MadeAt(record)).Only;

    private DateTimeOffset? MadeAt(InteractionRecord record) =>
        IngestAttribution.IsResponse(record) && record.RequestResponseId is { Length: > 0 } id && _requestedAt.TryGetValue(id, out var requestedAt)
            ? requestedAt
            : record.Timestamp;

    /// <summary>The windows that hold <paramref name="at"/>, both their ends included; each instant is judged once.</summary>
    private (InFlight Count, string? Only) Judge(DateTimeOffset? at)
    {
        if (at is not { } when)
            return (InFlight.Untimed, null);
        if (_judged.TryGetValue(when, out var known))
            return known;

        string? only = null;
        var several = false;
        foreach (var window in _windows)
        {
            // Tests are counted, not windows: a retried test has two, and one can end as the other begins.
            if (when < window.Start || when > window.End || window.TestId == only)
                continue;
            if (only is not null)
            {
                several = true;
                break;
            }

            only = window.TestId;
        }

        return _judged[when] = several ? (InFlight.Several, null) : only is null ? (InFlight.None, null) : (InFlight.One, only);
    }
}
