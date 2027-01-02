namespace Kronikol.Ingestion;

/// <summary>
/// The calls that two or more running tests claimed (<see cref="IngestAttribution.AttributeByClaims"/>), each with its contest: who
/// claimed it, and on what. The one reading behind the line that names the contests and what the ingest says of a call left without a test.
/// </summary>
/// <remarks>
/// A call is contested whole, whichever of its halves the tests claimed. It is known by its pair id, so a record can be asked about
/// after a later pass has copied, sorted or merged the list, as <see cref="TestsInFlight"/> can. A record with no pair id is a call
/// by itself and is known by reference: no pass copies one while it has no test.
/// </remarks>
internal sealed class ContestedCalls
{
    private readonly Dictionary<string, string> _byPairId = new(StringComparer.Ordinal);
    private readonly Dictionary<InteractionRecord, string> _alone = new(ReferenceEqualityComparer.Instance);

    /// <summary>Two or more tests claimed <paramref name="record"/>. The first of a call's records to be claimed so names its contest.</summary>
    public void Add(InteractionRecord record, string contest)
    {
        if (record.RequestResponseId is { Length: > 0 } id)
            _byPairId.TryAdd(id, contest);
        else
            _alone[record] = contest;
    }

    /// <summary>The contest over <paramref name="record"/>'s call, or null where there is none.</summary>
    public string? Of(InteractionRecord record) =>
        record.RequestResponseId is { Length: > 0 } id ? _byPairId.GetValueOrDefault(id) : _alone.GetValueOrDefault(record);

    /// <summary>
    /// Two records turned out to be two views of one call (<see cref="InteractionMerger"/>), which goes by <paramref name="kept"/>'s pair id
    /// from now on: a contest found on <paramref name="folded"/> alone is the call's.
    /// </summary>
    public void Fold(InteractionRecord folded, InteractionRecord kept)
    {
        if (Of(folded) is { } contest)
            Add(kept, contest);
    }

    /// <summary>The contests over <paramref name="records"/>, each with how many of them it holds, most first.</summary>
    public List<(string Contest, int Records)> Among(IEnumerable<InteractionRecord> records) =>
    [
        .. records.Select(Of).OfType<string>()
            .GroupBy(contest => contest, StringComparer.Ordinal)
            .Select(c => (Contest: c.Key, Records: c.Count()))
            .OrderByDescending(c => c.Records)
            .ThenBy(c => c.Contest, StringComparer.Ordinal),
    ];
}
