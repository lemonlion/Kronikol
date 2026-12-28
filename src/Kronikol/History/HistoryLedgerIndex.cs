namespace Kronikol.History;

/// <summary>
/// What a writer has to know of a ledger before it adds a run to it, from one pass over its lines: the version it declares, the
/// runs it holds, where each roster and shapes line is, and what it says of scenarios and calls (<see cref="HistoryKnown"/>).
/// </summary>
/// <remarks>
/// A line is found by its key and parsed when it is asked for, so one that names a key and then breaks off, a killed writer's or
/// a damaged one, stands for nothing: what is asked for is what a reader takes, the last line of a roster or a shapes list
/// that reads.
/// </remarks>
internal sealed class HistoryLedgerIndex
{
    private readonly Dictionary<(string Suite, string Id), List<(long At, int Length)>> _runs = [];
    private readonly Dictionary<string, List<(long At, int Length)>> _rosters = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<(long At, int Length)>> _shapes = new(StringComparer.Ordinal);

    private HistoryLedgerIndex(Stream file)
    {
        Text = HistoryLines.InUtf8(file);
        EndsInALine = HistoryLines.ForEach(Text, Take);
    }

    /// <summary>Reads the ledger in <paramref name="file"/>, which stays open for the lines asked for again.</summary>
    public static HistoryLedgerIndex Read(Stream file) => new(file);

    /// <summary>The ledger the lines stand in: the file itself, or its text where the file is in another encoding (<see cref="HistoryLines.InUtf8"/>).</summary>
    public Stream Text { get; }

    /// <summary>Whether the file has no line yet, not even a header.</summary>
    public bool IsEmpty { get; private set; } = true;

    /// <summary>Whether the last line was ended: a writer killed partway leaves one that was not.</summary>
    public bool EndsInALine { get; }

    /// <summary>The newest format version any header of the file declares; null when none does.</summary>
    public int? Version { get; private set; }

    /// <summary>What the ledger says of scenarios and calls, for every run that needs it.</summary>
    public HistoryKnown Known { get; } = new();

    /// <summary>Whether the file holds a line of the run already.</summary>
    public bool Holds(HistoryRun run) => LineOf(run) is not null;

    /// <summary>
    /// The line of a run that another attempt of it is laid over, and where it is: the first that reads, which stands for the run
    /// where a union merge left two (<see cref="HistorySuiteLines.Repeats"/>). Null when there is none.
    /// </summary>
    public (HistoryRun Run, long At, int Length)? LineOf(HistoryRun run)
    {
        foreach (var where in _runs.GetValueOrDefault((HistoryLedger.SuiteKey(run.Suite), run.Id)) ?? [])
            if (Parse(where)?.Run is { } line)
                return (line, where.At, where.Length);
        return null;
    }

    /// <summary>The last roster line of a hash as it is written, or null: the one a reader takes.</summary>
    public HistoryRoster? RosterLine(string hash) => LastOf(_rosters, hash)?.Roster;

    /// <summary>The shapes list of a hash, or null.</summary>
    public HistoryShapes? Shapes(string hash) => LastOf(_shapes, hash)?.Shapes;

    private HistoryLine? LastOf(Dictionary<string, List<(long At, int Length)>> lines, string hash) =>
        lines.TryGetValue(hash, out var all) ? all.AsEnumerable().Reverse().Select(Parse).FirstOrDefault(line => line is not null) : null;

    private HistoryLine? Parse((long At, int Length) where) => HistoryJson.TryParse(HistoryLines.At(Text, where.At, where.Length));

    private void Take(long at, int length, ReadOnlySpan<byte> line)
    {
        IsEmpty = false;
        var (kind, id, suite, _, _, _) = HistoryJson.Peek(line, throughBranch: false);
        switch (kind)
        {
            case HistoryLineKind.Header:
                if (HistoryJson.TryParse(line)?.Version is { } version && version > (Version ?? 0))
                    Version = version;
                break;
            case HistoryLineKind.Run when id is not null:
                Add(_runs, (HistoryLedger.SuiteKey(suite), id));
                break;
            case HistoryLineKind.Shapes when id is not null:
                Add(_shapes, id);
                break;
            case HistoryLineKind.Roster when id is not null:
                Add(_rosters, id);
                break;
            case HistoryLineKind.Scenarios when HistoryJson.TryParse(line) is { } described:
                Known.Take(described.Scenarios!);
                break;
            case HistoryLineKind.Sets when HistoryJson.TryParse(line) is { } named:
                Known.Take(named.Sets!);
                break;
        }

        void Add<TKey>(Dictionary<TKey, List<(long, int)>> lines, TKey key) where TKey : notnull
        {
            if (!lines.TryGetValue(key, out var all))
                lines[key] = all = [];
            all.Add((at, length));
        }
    }
}
