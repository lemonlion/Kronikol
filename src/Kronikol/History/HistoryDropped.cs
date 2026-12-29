using System.Text.Json;

namespace Kronikol.History;

/// <summary>
/// The ids of the runs that left a ledger, the newest thousand, as its <c>dropped</c> line holds them. A run is a duplicate as
/// long as its line is there; without this list, recording an old run again would append it as the newest of its suite, and
/// the next run would be read against it (plans/HISTORY_SIZE_PLAN.md 5.3).
/// </summary>
internal sealed class HistoryDropped
{
    /// <summary>How many ids are kept: about 20 KB of them, some months of runs.</summary>
    public const int Kept = 1000;

    // By where the run's line stood, the oldest first. What an earlier cut took is older than any line there is, and in the order that one had.
    private readonly SortedSet<(long Place, string Id)> _ids = [];
    private readonly Dictionary<string, long> _places = new(StringComparer.Ordinal);
    private long _earlier = long.MinValue;
    private long _weight;

    /// <summary>The ids, the newest last.</summary>
    public IReadOnlyCollection<string> Ids => [.. _ids.Select(held => held.Id)];

    /// <summary>Whether a run with the id left the ledger, of whichever suite.</summary>
    public bool Contains(string id) => _places.ContainsKey(id);

    /// <summary>Takes the ids of a line; a union merge leaves one from either side.</summary>
    public void Take(IEnumerable<string> ids)
    {
        foreach (var id in ids)
            Add(id, _earlier++);
    }

    /// <summary>
    /// Takes the id of a run whose line stood at <paramref name="place"/>, and lets the oldest go when there are too many: whole
    /// branches leave after the runs past the window and are older, so the last to leave are not the newest.
    /// </summary>
    public void Add(string id, long place)
    {
        if (_places.TryGetValue(id, out var before))
        {
            // The suites of one run stand one behind another.
            if (place <= before)
                return;
            Remove((before, id));
        }
        _ids.Add((place, id));
        _places[id] = place;
        _weight += Weigh(id);
        if (_ids.Count > Kept)
            Remove(_ids.Min);
    }

    private void Remove((long Place, string Id) held)
    {
        _ids.Remove(held);
        _places.Remove(held.Id);
        _weight -= Weigh(held.Id);
    }

    /// <summary>The line that holds them; null when none left.</summary>
    public string? Line => _ids.Count == 0 ? null : HistoryJson.DroppedLine(Ids);

    /// <summary>What <see cref="Line"/> and its line break take.</summary>
    public long Bytes => _ids.Count == 0 ? 0 : Frame + _weight - 1;

    // An id as the line writes it, between quotes and with a comma after it.
    private static int Weigh(string id) => JsonEncodedText.Encode(id).EncodedUtf8Bytes.Length + 3;

    private static readonly int Frame = HistoryJson.DroppedLine([]).Length + 1;
}
