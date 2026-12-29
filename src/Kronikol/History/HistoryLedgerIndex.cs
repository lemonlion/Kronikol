using System.Diagnostics;
using System.Text;

namespace Kronikol.History;

/// <summary>
/// What a writer has to know of a ledger before it adds runs to it, from one pass over its lines: the version it declares, the
/// runs it holds, where each roster and shapes line is, and what it says of scenarios and calls (<see cref="HistoryKnown"/>).
/// A line added is taken as one read is, so the next run is added to the ledger as it stands by then.
/// </summary>
/// <remarks>
/// A line is found by its key and parsed when it is asked for, so one that names a key and then breaks off, a killed writer's or
/// a damaged one, stands for nothing: what is asked for is what a reader takes, the last line of a roster or a shapes list
/// that reads. What a run is read against is the reader's to say, and <see cref="Ledger"/> answers it from these lines: of
/// 2,822 lines a record of eighteen suites parses a few dozen (plans/HISTORY_SIZE_PLAN.md 2.6).
/// </remarks>
internal sealed class HistoryLedgerIndex : IHistoryHeldLines
{
    /// <summary>A line of the file, or one added to it since it was read.</summary>
    private readonly record struct Where(long At, int Length, string? Added);

    private int _number;
    private readonly Dictionary<string, HistorySuiteLines> _suites = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<Where>> _runs = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<Where>> _rosters = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<Where>> _shapes = new(StringComparer.Ordinal);

    private HistoryLedgerIndex(Stream file)
    {
        if (HistoryLedger.ReadCounter.Value is { } counter)
            Interlocked.Increment(ref counter.Value);
        Ledger = new HistoryLedger(null, null, new Dictionary<string, HistoryRoster>(StringComparer.Ordinal), new Dictionary<string, List<HistoryRun>>(StringComparer.Ordinal),
            new HistoryStats(0, 0, 0, 0, 0, TimeSpan.Zero), lines: _suites) { Known = Known, Dropped = Dropped, Pruned = Pruned, Held = this };
        Text = HistoryLines.InUtf8(file);
        EndsInALine = HistoryLines.ForEach(Text, (at, length, line) => Take(line, new Where(at, length, null)));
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

    /// <summary>What the prunes of the ledger left to say of its suites (#194).</summary>
    public List<HistoryPrunedSuite> Pruned { get; } = [];

    /// <summary>The runs that left the ledger, which are not recorded again.</summary>
    public HistoryDropped Dropped { get; } = new();

    /// <summary>The ledger as a reader has it, with the lines added since, for as long as the file is held open.</summary>
    public HistoryLedger Ledger { get; }

    /// <summary>Whether the ledger holds a line of the run already.</summary>
    public bool Holds(HistoryRun run) => Standing(run) is not null;

    /// <summary>
    /// The line of a run that another attempt of it is laid over, and where it is in the file: the first that reads, which stands
    /// for the run where a union merge left two (<see cref="HistorySuiteLines.Repeats"/>). Null when there is none.
    /// </summary>
    public (HistoryRun Run, long At, int Length)? LineOf(HistoryRun run) => Standing(run) is { Where.Added: null } line ? (line.Run, line.Where.At, line.Where.Length) : null;

    private (HistoryRun Run, Where Where)? Standing(HistoryRun run)
    {
        var suite = HistoryLedger.SuiteKey(run.Suite);
        return _suites.TryGetValue(suite, out var lines) && lines.PlaceOf(run.Id) is >= 0 and var place && Parse(_runs[suite][place])?.Run is { } line ? (line, _runs[suite][place]) : null;
    }

    /// <summary>The last roster line of a hash as it is written, or null: the one a reader takes.</summary>
    public HistoryRoster? RosterLine(string hash) => LastOf(_rosters, hash)?.Roster;

    /// <inheritdoc/>
    public HistoryRoster? Roster(string hash) => RosterLine(hash) is { } roster ? Known.Name(roster) : null;

    /// <inheritdoc/>
    public HistoryShapes? Shapes(string hash) => LastOf(_shapes, hash)?.Shapes;

    /// <inheritdoc/>
    HistoryRun? IHistoryHeldLines.Run(string suiteKey, int place) => Parse(_runs[suiteKey][place])?.Run;

    private HistoryLine? LastOf(Dictionary<string, List<Where>> lines, string hash) =>
        lines.TryGetValue(hash, out var all) ? all.AsEnumerable().Reverse().Select(Parse).FirstOrDefault(line => line is not null) : null;

    private HistoryLine? Parse(Where where) => HistoryJson.TryParse(where.Added is { } text ? Encoding.UTF8.GetBytes(text) : HistoryLines.At(Text, where.At, where.Length));

    /// <summary>Takes a line written since the file was read, as one of its own.</summary>
    public void Add(string line) => Take(Encoding.UTF8.GetBytes(line), new Where(0, 0, line));

    private void Take(ReadOnlySpan<byte> line, Where where)
    {
        IsEmpty = false;
        _number++;
        var (kind, id, suite, _, branch, at) = HistoryJson.Peek(line, throughBranch: true);
        switch (kind)
        {
            case HistoryLineKind.Header:
                if (HistoryJson.TryParse(line)?.Version is { } version && version > (Version ?? 0))
                    Version = version;
                break;
            case HistoryLineKind.Run:
                var key = HistoryLedger.SuiteKey(suite);
                if (!_suites.TryGetValue(key, out var lines))
                    (_suites[key], _runs[key]) = (lines = new HistorySuiteLines(), []);
                var places = _runs[key];
                places.Add(where);
                if (lines.Take(HistoryRunEntry.Of(id, branch, suite is null, _number, line), at, first => Parse(places[first]) is not null))
                    lines.TakeRule(line);
                Debug.Assert(places.Count == lines.Entries.Count);
                break;
            case HistoryLineKind.Shapes when id is not null:
                Add(_shapes, id, where);
                break;
            case HistoryLineKind.Roster when id is not null:
                Add(_rosters, id, where);
                break;
            case HistoryLineKind.Scenarios when HistoryJson.TryParse(line) is { } described:
                Known.Take(described.Scenarios!);
                break;
            case HistoryLineKind.Sets when HistoryJson.TryParse(line) is { } named:
                Known.Take(named.Sets!);
                break;
            case HistoryLineKind.Dropped when HistoryJson.TryParse(line) is { } left:
                Dropped.Take(left.Dropped!);
                break;
            case HistoryLineKind.Other when HistoryJson.TryParse(line)?.Pruned is { } said:
                Pruned.AddRange(said);
                break;
        }

        static void Add(Dictionary<string, List<Where>> lines, string key, Where where)
        {
            if (!lines.TryGetValue(key, out var all))
                lines[key] = all = [];
            all.Add(where);
        }
    }
}
