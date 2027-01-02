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
/// <see cref="WindowAttributionMode.ExclusiveOnly"/>, for which calls the window pass gives a test and how many it counts, and
/// behind what the ingest says of those left without one (<see cref="UnattributedReason"/>).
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
    private readonly Dictionary<string, DateTimeOffset?> _requestedAt = new(StringComparer.Ordinal);

    // The instants at which a window opens or closes, in order, and who runs at each of them and from it until the next.
    private readonly DateTimeOffset[] _edges;
    private readonly (InFlight Count, string? Only)[] _at, _after;

    public TestsInFlight(IReadOnlyList<InteractionRecord> records, IReadOnlyList<IngestAttribution.TestWindow> windows)
    {
        foreach (var record in records)
        {
            if (record.RequestResponseId is { Length: > 0 } id && !IngestAttribution.IsResponse(record))
                _requestedAt.TryAdd(id, record.Timestamp);
        }

        // A window that ends before it starts, which only a caller's own can, holds nothing.
        var held = windows.Where(w => w.Start <= w.End).ToList();
        var opens = held.ToLookup(w => w.Start, w => w.TestId);
        var closes = held.ToLookup(w => w.End, w => w.TestId);
        _edges = [.. held.SelectMany(w => new[] { w.Start, w.End }).Distinct().Order()];
        _at = new (InFlight, string?)[_edges.Length];
        _after = new (InFlight, string?)[_edges.Length];

        // By test, how many of its windows are open: tests are counted, not windows, as a retried test has one for each attempt and one
        // can end as the next begins.
        var running = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < _edges.Length; i++)
        {
            foreach (var test in opens[_edges[i]])
                running[test] = running.GetValueOrDefault(test) + 1;
            _at[i] = Read(running);
            foreach (var test in closes[_edges[i]])
            {
                if (--running[test] == 0)
                    running.Remove(test);
            }

            _after[i] = Read(running);
        }

        static (InFlight, string?) Read(Dictionary<string, int> running) => running.Count switch
        {
            0 => (InFlight.None, null),
            1 => (InFlight.One, running.Keys.First()),
            _ => (InFlight.Several, null),
        };
    }

    /// <summary>How many tests were in flight when <paramref name="record"/>'s call was made.</summary>
    public InFlight WhenMade(InteractionRecord record) => Judge(MadeAt(record)).Count;

    /// <summary>The test in flight when <paramref name="record"/>'s call was made, when there was exactly one.</summary>
    public string? OnlyTest(InteractionRecord record) => Judge(MadeAt(record)).Only;

    private DateTimeOffset? MadeAt(InteractionRecord record) =>
        IngestAttribution.IsResponse(record) && record.RequestResponseId is { Length: > 0 } id && _requestedAt.TryGetValue(id, out var requestedAt)
            ? requestedAt
            : record.Timestamp;

    /// <summary>The tests whose windows hold <paramref name="at"/>, both their ends included.</summary>
    private (InFlight Count, string? Only) Judge(DateTimeOffset? at)
    {
        if (at is not { } when)
            return (InFlight.Untimed, null);
        var edge = Array.BinarySearch(_edges, when);
        if (edge >= 0)
            return _at[edge];
        // ~edge is the first edge after it: what ran from the one before it is what runs, and before the first nothing does.
        return ~edge == 0 ? (InFlight.None, null) : _after[~edge - 1];
    }
}
