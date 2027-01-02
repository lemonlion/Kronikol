using System.Diagnostics;

namespace Kronikol.History;

/// <summary>
/// The deterministic observables of one ledger read, in the house style (<c>PayloadOpens</c> is the
/// precedent): the invariant a test pins is <c>LinesParsed ≤ window × suites + rosters + header</c>,
/// never a wall-clock. Scanning is file-bounded and <c>kronikol history prune</c> is what keeps it cheap;
/// parsing is window-bounded, and a regression to "parse the whole ledger" fails a test rather than slowly
/// ruining everyone's test runs (§2.6, §7.7).
/// </summary>
/// <param name="LinesScanned">Every line the reader looked at.</param>
/// <param name="LinesParsed">The lines it parsed in full: the header, every roster, shapes, scenarios and sets line, and the windowed runs.</param>
/// <param name="RunsKept">The run lines kept across every suite.</param>
/// <param name="RostersKept">The roster lines kept.</param>
/// <param name="DamagedLines">Lines that could not be parsed and were skipped.</param>
/// <param name="Elapsed">How long the read took.</param>
/// <param name="ShapesKept">The shapes lines kept.</param>
public sealed record HistoryStats(int LinesScanned, int LinesParsed, int RunsKept, int RostersKept, int DamagedLines, TimeSpan Elapsed, int ShapesKept = 0)
{
    /// <summary>Lines of a kind this build does not know, a newer Kronikol's, read past and never counted as damage (#192 R1).</summary>
    public int OtherLines { get; init; }
}

/// <summary>
/// A ledger in memory: every roster, the last <c>window</c> runs of each suite in append order, and the
/// id and stream of every run line, which is what lets a run be read against its own stream's runs from
/// before its own line however far back that is.
/// </summary>
public sealed partial class HistoryLedger
{
    private readonly Dictionary<string, HistoryRoster> _rosters;
    private readonly Dictionary<string, List<HistoryRun>> _runs;
    private readonly Dictionary<string, HistoryShapes> _shapes;
    private readonly Dictionary<string, HistorySuiteLines> _lines;
    private readonly Func<string[]?>? _reload;
    private readonly object _gate = new();

    internal HistoryLedger(int? version, string? generator, Dictionary<string, HistoryRoster> rosters,
        Dictionary<string, List<HistoryRun>> runs, HistoryStats stats, Dictionary<string, HistoryShapes>? shapes = null,
        Dictionary<string, HistorySuiteLines>? lines = null, Func<string[]?>? reload = null)
    {
        _shapes = shapes ?? new Dictionary<string, HistoryShapes>(StringComparer.Ordinal);
        _lines = lines ?? new Dictionary<string, HistorySuiteLines>(StringComparer.Ordinal);
        _reload = reload;
        Version = version;
        Generator = generator;
        _rosters = rosters;
        _runs = runs;
        Stats = stats;
    }

    /// <summary>An empty ledger — what a missing file reads as.</summary>
    public static HistoryLedger Empty { get; } = new(null, null, new Dictionary<string, HistoryRoster>(StringComparer.Ordinal),
        new Dictionary<string, List<HistoryRun>>(StringComparer.Ordinal), new HistoryStats(0, 0, 0, 0, 0, TimeSpan.Zero));

    /// <summary>The format version the file declared; null for a missing or headerless file.</summary>
    public int? Version { get; }

    /// <summary>The writer that created the file.</summary>
    public string? Generator { get; }

    /// <summary>What the ledger says once of its scenarios and calls, for every run that needs it.</summary>
    internal HistoryKnown Known { get; init; } = new();

    /// <summary>The runs that left the ledger: one of them has no line, and every line there is of its suite and branch came after it.</summary>
    internal HistoryDropped Dropped { get; init; } = new();

    /// <summary>
    /// The lines of a ledger a writer holds open, for one read as it stands then (<see cref="HistoryLedgerIndex.Ledger"/>): a line is
    /// parsed when a question comes to it, and the runs of a window are not kept, so <see cref="Runs(string?)"/> and
    /// <see cref="Suites"/> have none. Null for a ledger read from its file.
    /// </summary>
    internal IHistoryHeldLines? Held { get; init; }

    /// <summary>How many of each suite's last runs the read kept; 0 for all.</summary>
    internal int Window { get; init; }

    /// <summary>What the prunes of the file left to say of its suites, each once for every one that said it, as two branches of a repository do.</summary>
    internal IReadOnlyList<HistoryPrunedSuite> Pruned { get; init; } = [];

    /// <summary>What the read cost.</summary>
    public HistoryStats Stats { get; }

    /// <summary>
    /// Run lines parsed after the read, because an analysis asked for runs the window had not kept. The
    /// observable beside <see cref="HistoryStats.LinesParsed"/>: a test run reading its own stream leaves it at 0.
    /// </summary>
    internal int LinesParsedOnDemand { get; private set; }

    /// <summary>Counts the re-reads of a ledger's source made in the flow that set it, for the facts that hold a read to one.</summary>
    internal static readonly AsyncLocal<System.Runtime.CompilerServices.StrongBox<int>?> ReloadCounter = new();

    /// <summary>Counts the ledger files read in the flow that set it, for the facts that hold an import to one read for each run it adds.</summary>
    internal static readonly AsyncLocal<System.Runtime.CompilerServices.StrongBox<int>?> ReadCounter = new();

    /// <summary>The suites with at least one run in the window. A null suite is keyed as the empty string.</summary>
    public IReadOnlyList<string?> Suites => _runs.Keys.Select(k => k.Length == 0 ? null : k).ToArray();

    /// <summary>The runs of a suite in append order, oldest first; empty when it has none.</summary>
    public IReadOnlyList<HistoryRun> Runs(string? suite) =>
        _found is { } found && string.Equals(found.Suite, suite, StringComparison.Ordinal) ? RunsOf(found)
            : _runs.TryGetValue(SuiteKey(suite), out var runs) ? runs : [];

    /// <summary>The roster with a hash, or null.</summary>
    public HistoryRoster? Roster(string hash) =>
        _rosters.TryGetValue(hash, out var roster) ? roster : _found?.Roster(hash) ?? Held?.Roster(hash);

    /// <summary>Every roster the ledger holds.</summary>
    public IReadOnlyCollection<HistoryRoster> Rosters => _rosters.Values;

    /// <summary>The shapes list with a hash, or null.</summary>
    public HistoryShapes? Shapes(string hash) =>
        _shapes.TryGetValue(hash, out var shapes) ? shapes : Held?.Shapes(hash);

    /// <summary>Every shapes list the ledger holds.</summary>
    public IReadOnlyCollection<HistoryShapes> AllShapes => _shapes.Values;

    /// <summary>
    /// The calls a set fingerprint stands for (<see cref="HistoryRun.ShapeSet"/>, a run's own or its bridge's), sorted, from the
    /// ledger's <see cref="HistoryLineKind.Sets"/> lines: two scenarios with one fingerprint made one set of calls, so the set
    /// is written once for all of them. Null when no such line names it, which is so of a line in the larger form: its own
    /// <see cref="HistoryRun.CallSets"/> name its calls, against <see cref="Shapes"/>.
    /// </summary>
    public IReadOnlyList<string>? CallsOf(string shapeSet) => Known.CallsOf(shapeSet);

    /// <summary>The most recent run of a suite, or null.</summary>
    public HistoryRun? LatestRun(string? suite)
    {
        var runs = Runs(suite);
        return runs.Count == 0 ? null : runs[^1];
    }

    /// <summary>The runs of a suite in one branch stream, oldest first.</summary>
    public IReadOnlyList<HistoryRun> Runs(string? suite, string stream) =>
        Runs(suite).Where(r => string.Equals(r.Stream, stream, StringComparison.Ordinal)).ToArray();

    /// <summary>
    /// The history a run is read against: the last <paramref name="window"/> runs (0 for all) of one
    /// stream of its suite that were appended before the run's own line, oldest first. A run that is not
    /// in the ledger yet, which is every run while it is being generated, reads against all of it.
    /// <para>
    /// A merged report can be several recorded runs (#230): its history ends at the line of the newest of them, and the others are
    /// left out where they stand, since which of them was appended first is only which process ended first
    /// (<see cref="HistoryRun.EndsHistory"/>, <see cref="HistoryRun.IsRecordedAs"/>).
    /// </para>
    /// </summary>
    /// <remarks>
    /// Not <see cref="Runs(string?)"/> filtered: that is the last lines of the suite whatever their stream
    /// and wherever the run sits, so a report read again later saw the runs that came after it, a report
    /// older than the window saw nothing else, and pull request runs crowded a quiet target branch out
    /// (#95). The index of every run line is what answers instead, and a line the read did not keep is
    /// parsed when it is asked for, from the source read again: that costs a second scan, and only for a
    /// request the window cannot answer, where keeping every line would cost memory on every run.
    /// </remarks>
    /// <param name="run">The run.</param>
    /// <param name="stream">The stream it is read against.</param>
    /// <param name="window">How many runs, 0 for all.</param>
    /// <param name="endedBy">For a run the ledger has no line for: only runs that had ended by then, however far back they are.</param>
    /// <param name="andItself">With the run itself, the last of them.</param>
    internal IReadOnlyList<HistoryRun> PriorRuns(HistoryRun run, string stream, int window, DateTimeOffset? endedBy = null, bool andItself = false)
    {
        List<HistoryRun> prior = [.. andItself ? new[] { run } : [], .. AsRecorded(run, stream, andItself ? window - 1 : window, endedBy)];
        prior.Reverse();
        _found?.Judge(prior, this);
        return prior;
    }

    /// <summary><see cref="PriorRuns"/>, the newest first and each parsed when it is come to, for whoever wants the first that will do.</summary>
    internal IEnumerable<HistoryRun> NewestBefore(HistoryRun run, string stream, int window, DateTimeOffset? endedBy = null) =>
        // Whether a run from before a suite was found was partial is judged from the oldest of them on.
        _found is null ? AsRecorded(run, stream, window, endedBy) : PriorRuns(run, stream, window, endedBy).Reverse();

    private IEnumerable<HistoryRun> AsRecorded(HistoryRun run, string stream, int window, DateTimeOffset? endedBy)
    {
        if (!_lines.TryGetValue(SuiteKey(run.Suite), out var lines))
            yield break;

        var source = new LineSource(_found?.File ?? this);
        var found = 0;
        foreach (var place in PlacesBefore(lines, run, stream, endedBy))
        {
            HistoryRun? earlier;
            lock (_gate)
                earlier = LineAt(SuiteKey(run.Suite), lines, place, source);
            if (earlier is null || (endedBy is { } limit && earlier.At > limit))
                continue;
            yield return earlier;
            if (++found == window)
                yield break;
        }
    }

    /// <summary>
    /// The rules the runs of a run's windows on <paramref name="streams"/> were fingerprinted under, by their keys: the ones its line
    /// keeps bridges for (<see cref="HistoryBridges.ForWindow(HistoryRun, IReadOnlySet{string})"/>). Peeked at when the lines were
    /// read, so none of them is parsed for it.
    /// </summary>
    internal IReadOnlySet<string> RulesBefore(HistoryRun run, IEnumerable<string> streams, int window) =>
        _lines.TryGetValue(SuiteKey(run.Suite), out var lines)
            ? streams.Distinct(StringComparer.Ordinal).SelectMany(stream => PlacesBefore(lines, run, stream).Where(place => _found?.IsAt(place) != false).Take(window))
                .Where(lines.Made.ContainsKey).Select(place => HistoryBridge.RuleKey(lines.Made[place].Version, lines.Made[place].Hash)).ToHashSet(StringComparer.Ordinal)
            : new HashSet<string>(StringComparer.Ordinal);

    /// <summary>The places of the lines a run is read against, the newest first, by what is known of a line that has not been parsed.</summary>
    private static IEnumerable<int> PlacesBefore(HistorySuiteLines lines, HistoryRun run, string stream, DateTimeOffset? endedBy = null)
    {
        var entries = lines.Entries;
        // The run's own line ends its history, and the first of them when merge=union left it twice:
        // that is when it was recorded.
        var end = entries.FindIndex(e => run.EndsHistory(e.Id));
        for (var place = (end < 0 ? entries.Count : end) - 1; place >= 0; place--)
        {
            var entry = entries[place];
            if (string.Equals(entry.Stream, stream, StringComparison.Ordinal) && !lines.Repeats.Contains(place) && !run.IsRecordedAs(entry.Id)
                && !HistoryRunBuilder.IsLaterAttempt(entry.Id, run.Id)
                && (endedBy is not { } bound || !lines.Ends.TryGetValue(place, out var ended) || ended <= bound))
                yield return place;
        }
    }

    /// <summary>
    /// The rules the run lines of a suite were fingerprinted under, each once: every pair of a built-in version Kronikol keeps
    /// and the consumer's patterns (none among them) that one of the last runs of any of its branches was made under, since a
    /// gate may be told to read any of them. As far back as a reader looks, and no further: a set of patterns long gone would
    /// be fingerprinted under at the end of every run for as long as the ledger lives. What a run bridges
    /// (<see cref="HistoryBridges.WithRules"/>). A line that recorded its patterns' hash and not the patterns (from before
    /// 5.17.0) is left out, as nothing can be made under them.
    /// </summary>
    internal IReadOnlyList<HistoryRule> RulesOf(string? suite)
    {
        return _lines.TryGetValue(SuiteKey(suite), out var lines) ? HistoryBridges.Compiled(lines.Rules, lines.TemplatesOf) : [];
    }

    // ── The lines that are a run's own (#230). Found by the index, so a line the read let go is found too, and only a line that is
    //    wanted is parsed.

    /// <summary>Whether a line of the run's suite is the run's own (<see cref="HistoryRun.IsRecordedAs"/>).</summary>
    internal bool Records(HistoryRun run) => _lines.TryGetValue(SuiteKey(run.Suite), out var lines) && lines.Entries.Exists(e => run.IsRecordedAs(e.Id));

    /// <summary>
    /// Whether the run was in the ledger and has left it (<see cref="Dropped"/>), to hold it to a size or to a window. It has no line to end
    /// its history then, and is older than every line there is of its suite and branch.
    /// </summary>
    internal bool HasLeft(HistoryRun run) => !Records(run) && (Dropped.Contains(run.Id) || run.Ids?.Any(Dropped.Contains) == true)
        && (WouldStandAsTheNewest(run) || !OfItsBranch(run).Any());

    /// <summary>
    /// Whether a run that <see cref="Dropped"/> names would, recorded again, stand as newer than one that is: its suite and branch
    /// hold a run that ended no earlier. The list is of runs and not of a run's suites, and one of those can be recorded, or read, for the
    /// first time after another has gone.
    /// </summary>
    internal bool WouldStandAsTheNewest(HistoryRun run) => OfItsBranch(run).Any(ended => ended is null || ended >= run.At);

    /// <summary>When the runs of a run's suite and branch ended; null for one whose line does not say it where it is looked for.</summary>
    private IEnumerable<DateTimeOffset?> OfItsBranch(HistoryRun run) => !_lines.TryGetValue(SuiteKey(run.Suite), out var lines) ? []
        : Enumerable.Range(0, lines.Entries.Count).Where(place => string.Equals(lines.Entries[place].Stream, run.Stream, StringComparison.Ordinal))
            .Select(place => lines.Ends.TryGetValue(place, out var ended) ? ended : (DateTimeOffset?)null);

    /// <summary>The place among a suite's runs of the one with <paramref name="id"/>, the first of its lines; -1 when it has none.</summary>
    internal int PlaceOf(string? suite, string id) => _lines.TryGetValue(SuiteKey(suite), out var lines) ? lines.PlaceOf(id) : -1;

    /// <summary>The run of a suite with <paramref name="id"/>, however far back; null when the ledger has none, or its line cannot be read.</summary>
    internal HistoryRun? RunOf(string? suite, string id)
    {
        if (PlaceOf(suite, id) is var place && place < 0)
            return null;
        lock (_gate)
            return LineAt(SuiteKey(suite), _lines[SuiteKey(suite)], place, new LineSource(_found?.File ?? this));
    }

    /// <summary>
    /// The newest earlier attempt of the run's CI run that was a whole one, or null. It is no run before this one, and still the best
    /// there is to judge by what the suite holds: "Re-run failed jobs" runs a part of it, whether or not an earlier run is recorded.
    /// </summary>
    internal HistoryRun? WholeAttemptBefore(HistoryRun run) => AttemptsBefore(run).LastOrDefault(attempt => attempt.Partial != true);

    /// <summary>The tests of the last whole run before a run, which it is judged a part of the suite by; null where there is none.</summary>
    internal HistoryRoster? LastFullRoster(HistoryRun run, int window)
    {
        // An earlier attempt of the same CI run is no run before it, and holds what the suite holds.
        if (WholeAttemptBefore(run) is { } attempt && Roster(attempt.RosterHash) is { } attempted)
            return HistoryAnalyzer.TestsOf(attempted, attempt);
        // Its own stream's, as a run in process reads it (HistoryAnalyzer): another branch's scenarios are none this run can be missing.
        // Its tests: a scenario it recorded as not a test is none this run can be missing (HistoryAnalyzer.TestsOf).
        foreach (var earlier in NewestBefore(run, run.Stream, window))
            if (earlier.Partial != true && Roster(earlier.RosterHash) is { } roster)
                return HistoryAnalyzer.TestsOf(roster, earlier);
        return null;
    }

    /// <summary>
    /// The earlier attempts of the run's CI run, in the order of their numbers, whichever was recorded first; none for an id Kronikol does
    /// not number the attempts of.
    /// </summary>
    internal IReadOnlyList<HistoryRun> AttemptsBefore(HistoryRun run)
    {
        if (!_lines.TryGetValue(SuiteKey(run.Suite), out var lines))
            return [];
        lock (_gate)
        {
            var attempts = new List<HistoryRun>();
            var source = new LineSource(_found?.File ?? this);
            for (var ordinal = 0; ordinal < lines.Entries.Count; ordinal++)
                if (HistoryRunBuilder.IsEarlierAttempt(lines.Entries[ordinal].Id, run.Id) && !lines.Repeats.Contains(ordinal)
                    && LineAt(SuiteKey(run.Suite), lines, ordinal, source) is { } attempt)
                    attempts.Add(attempt);
            return [.. attempts.OrderBy(attempt => HistoryRunBuilder.AttemptOf(attempt.Id))];
        }
    }

    /// <summary>The runs recorded under <paramref name="id"/>, of whatever suite: a merge of two suites' runs is of neither.</summary>
    internal IReadOnlyList<HistoryRun> RunsWith(string id) => [.. _lines.Keys.Select(suite => RunOf(suite, id)).OfType<HistoryRun>()];

    /// <summary>The runs of a suite that ended in the second <paramref name="at"/> is in, however far back, in the ledger's order.</summary>
    internal IReadOnlyList<HistoryRun> EndedInTheSecondOf(string? suite, DateTimeOffset at)
    {
        if (!_lines.TryGetValue(SuiteKey(suite), out var lines))
            return [];
        var second = at.ToUnixTimeSeconds();
        lock (_gate)
        {
            var found = new List<HistoryRun>();
            var source = new LineSource(_found?.File ?? this);
            for (var ordinal = 0; ordinal < lines.Entries.Count; ordinal++)
                if (!lines.Repeats.Contains(ordinal)
                    && (!lines.Ends.TryGetValue(ordinal, out var ended) || ended.ToUnixTimeSeconds() == second)
                    && LineAt(SuiteKey(suite), lines, ordinal, source) is { } run && run.At.ToUnixTimeSeconds() == second)
                    found.Add(run);
            return found;
        }
    }

    /// <summary>
    /// A run line as parsed: kept from the read, or from the source read again, at most once for a request (<paramref name="source"/>).
    /// </summary>
    private HistoryRun? LineAt(string suiteKey, HistorySuiteLines lines, int ordinal, LineSource source)
    {
        if (lines.Unreadable.Contains(ordinal))
            return null;
        if (lines.Parsed.TryGetValue(ordinal, out var run))
            return run;
        if (lines.Found is { } found)
        {
            if (found.Read(ordinal, source) is { } its)
                return lines.Parsed[ordinal] = its;
            lines.Unreadable.Add(ordinal);
            return null;
        }
        if (Held is { } held)
        {
            if (held.Run(suiteKey, ordinal) is { } read)
                return lines.Parsed[ordinal] = read;
            lines.Unreadable.Add(ordinal);
            return null;
        }
        return ParseOnDemand(lines, ordinal, source.Of(suiteKey));
    }

    /// <summary>The ledger's source read again, once for a request and only when a line the read let go is wanted: each suite's run lines by their place among its runs.</summary>
    internal sealed class LineSource(HistoryLedger file)
    {
        private readonly Dictionary<string, string?[]> _suites = new(StringComparer.Ordinal);
        private string[]? _raw;

        public string?[] Of(string suiteKey)
        {
            if (_suites.TryGetValue(suiteKey, out var lines))
                return lines;
            if (_raw is null)
            {
                if (ReloadCounter.Value is { } counter)
                    Interlocked.Increment(ref counter.Value);
                _raw = file._reload?.Invoke() ?? [];
            }

            var found = new List<string?>();
            foreach (var text in _raw)
            {
                var line = text.TrimEnd('\r');
                if (line.Length == 0)
                    continue;
                var (kind, _, suite, _, _) = HistoryJson.PeekRun(line);
                if (kind == HistoryLineKind.Run && string.Equals(SuiteKey(suite), suiteKey, StringComparison.Ordinal))
                    found.Add(line);
            }
            return _suites[suiteKey] = found.ToArray();
        }
    }

    private HistoryRun? ParseOnDemand(HistorySuiteLines lines, int ordinal, string?[] source)
    {
        // The source may have been pruned or compacted since the read, and then a place among the runs no
        // longer names the same line: the id says whether it does, and a line that does not is left out.
        if (ordinal >= source.Length || source[ordinal] is not { } line
            || !string.Equals(HistoryJson.PeekRun(line).Id, lines.Entries[ordinal].Id, StringComparison.Ordinal))
            return null;

        try
        {
            LinesParsedOnDemand++;
            if (HistoryJson.Parse(line).Run is { } run)
                return lines.Parsed[ordinal] = run;
        }
        catch (FormatException)
        {
        }

        lines.Unreadable.Add(ordinal);
        return null;
    }

    /// <summary>Whether the file holds a run line of the suite, in the read's window or before it.</summary>
    internal bool HasLinesOf(string? suite) => _lines.TryGetValue(SuiteKey(suite), out var lines) && lines.Found?.HasLines() != false;

    /// <summary>The runs of the suite a reading is for (<see cref="For"/>), as many of the last as the read kept, oldest first.</summary>
    private List<HistoryRun> RunsOf(FoundSuite found)
    {
        lock (_gate)
        {
            var source = new LineSource(found.File);
            return Enumerable.Range(0, found.Lines.Entries.Count).Reverse().Where(ordinal => !found.Lines.Repeats.Contains(ordinal))
                .Select(ordinal => LineAt(SuiteKey(found.Suite), found.Lines, ordinal, source)).OfType<HistoryRun>().Take(Window > 0 ? Window : int.MaxValue).Reverse().ToList();
        }
    }

    /// <summary>The key a suite is stored under.</summary>
    public static string SuiteKey(string? suite) => suite ?? "";

    /// <summary>Whether any suite has a run.</summary>
    public bool IsEmpty => _runs.Count == 0;
}

/// <summary>The lines of a ledger that is held open, each parsed when it is asked for (<see cref="HistoryLedgerIndex"/>).</summary>
internal interface IHistoryHeldLines
{
    /// <summary>The roster of a hash, by the names a reader has for it; null when no line that reads has the hash.</summary>
    HistoryRoster? Roster(string hash);

    /// <summary>The shapes list of a hash, or null.</summary>
    HistoryShapes? Shapes(string hash);

    /// <summary>The run line at a place among a suite's; null when it cannot be read.</summary>
    HistoryRun? Run(string suiteKey, int place);
}

/// <summary>What a peek says of a run line.</summary>
/// <param name="Id">The run's id.</param>
/// <param name="Stream">The branch stream it belongs to.</param>
/// <param name="Line">Which of the file's lines it is, which orders the runs of two suites.</param>
/// <param name="Roster">The hash of the roster it names.</param>
/// <param name="RosterFromBefore">The same, on a line without a suite that a Kronikol wrote which did not find every project's (#194); null on any other.</param>
/// <param name="HasAliases">Whether it says what its scenarios' ids were before (<see cref="HistoryRun.Aliases"/>).</param>
/// <param name="Commit">The commit it tested, where <paramref name="RosterFromBefore"/> is there, or on a line of a suite that a Kronikol wrote which finds every project's.</param>
/// <param name="IsNamedFromBefore">On a line of a suite, whether a Kronikol wrote it that did not find every project's, and so found this one; null where the line does not name its writer.</param>
internal readonly record struct HistoryRunEntry(string? Id, string Stream, int Line = 0, string? Roster = null, string? RosterFromBefore = null, bool HasAliases = false, bool? IsNamedFromBefore = null, string? Commit = null)
{
    /// <summary>What a search of a run line's text says, beside what a peek did.</summary>
    public static HistoryRunEntry Of(string? id, string? branch, bool isUnnamed, int number, string line) => Of(id, branch, isUnnamed, number, line, HistoryJson.HasAliases(line));

    /// <summary>The same by a search of its bytes: what is asked of stands ahead of the arrays that are the bulk of the line, where Kronikol wrote it.</summary>
    public static HistoryRunEntry Of(string? id, string? branch, bool isUnnamed, int number, ReadOnlySpan<byte> line)
    {
        var head = line.IndexOf("\"results\":"u8) is > 0 and var end && line[..end].IndexOf("\"roster\":"u8) > 0 ? line[..end] : line;
        return Of(id, branch, isUnnamed, number, System.Text.Encoding.UTF8.GetString(head), line.IndexOf("\"aliases\":{"u8) >= 0);
    }

    private static HistoryRunEntry Of(string? id, string? branch, bool isUnnamed, int number, string head, bool hasAliases)
    {
        var fromBefore = isUnnamed ? HistoryJson.PeekRosterFromBefore(head) : null;
        bool? isNamedFromBefore = isUnnamed ? null : HistoryJson.PeekIsFromBefore(head);
        return new HistoryRunEntry(id, branch is { Length: > 0 } ? branch : HistoryRun.LocalStream, number, HistoryJson.PeekRoster(head), fromBefore, hasAliases,
            isNamedFromBefore, fromBefore is not null || isNamedFromBefore == false ? HistoryJson.PeekCommit(head) : null);
    }
}

/// <summary>
/// Every run line of one suite as the reader scanned it, in append order: its id and its stream, which
/// cost a peek, and the run itself once the line has been parsed. Small beside the lines themselves, so
/// it is kept for every line where the window keeps only the last of them.
/// </summary>
internal sealed class HistorySuiteLines
{
    /// <summary>What a peek said of each run line, by its place among the suite's runs.</summary>
    public List<HistoryRunEntry> Entries { get; } = [];

    /// <summary>
    /// For a suite that is newly found, whose lines without a suite are among these, and for a run that has none: what reads each
    /// (<see cref="HistoryLedger.For"/>). One that is another project's reads as no run.
    /// </summary>
    public HistoryLedger.FoundSuite? Found { get; init; }

    /// <summary>When each line says its run ended, by the same place; a line that says it after its stream, or not at all, has none here.</summary>
    public Dictionary<int, DateTimeOffset> Ends { get; } = [];

    /// <summary>
    /// The places of lines that are no run of their own (#230): one <c>merge=union</c> left a second time, where the first stands for
    /// the run, or the stub of a line a killed writer left, where the run was then recorded again.
    /// </summary>
    public HashSet<int> Repeats { get; } = [];

    /// <summary>The runs parsed so far, by the same place.</summary>
    public Dictionary<int, HistoryRun> Parsed { get; } = [];

    /// <summary>The places whose line was tried and could not be parsed.</summary>
    public HashSet<int> Unreadable { get; } = [];

    /// <summary>The rule each line's fingerprints were made by, by the same place: the built-in version, and the hash of the consumer's patterns or null. A line that says none has none here.</summary>
    public Dictionary<int, (int Version, string? Hash)> Made { get; } = [];

    private readonly Dictionary<string, int> _standsFor = new(StringComparer.Ordinal);

    /// <summary>The place of the line that stands for a run, or -1: the first that can be read, where it has more than one.</summary>
    public int PlaceOf(string id) => _standsFor.GetValueOrDefault(id, -1);

    /// <summary>
    /// Takes the next run line, by what a peek at it says. False for one that is no run of its own: <c>merge=union</c> can leave one run's
    /// line on both sides of a merge. It is one run, where it was first, and takes one place of the window; unless that line is the stub of
    /// one a killed writer left, which is no line of the run. <paramref name="isWhole"/> says of the line at a place whether it can be read
    /// to its end, and is asked only when an id comes again.
    /// </summary>
    public bool Take(HistoryRunEntry entry, DateTimeOffset? at, Func<int, bool> isWhole)
    {
        var place = Entries.Count;
        var id = entry.Id;
        Entries.Add(entry);
        if (at is { } ended)
            Ends[place] = ended;
        if (id is null || _standsFor.TryAdd(id, place))
            return true;
        var first = _standsFor[id];
        if (isWhole(first))
        {
            Repeats.Add(place);
            return false;
        }
        Repeats.Add(first);
        _standsFor[id] = place;
        return true;
    }

    /// <summary>The runs of a branch whose rules are kept: as far back as a reader looks by default, or the read's own window when that is further.</summary>
    public int RulesWindow { get; init; } = new HistoryAnalysisOptions().Window;

    private readonly Dictionary<string, Queue<(int Version, string? Hash)?>> _lastRules = new(StringComparer.Ordinal);

    /// <summary>The places of the last <paramref name="window"/> lines of each branch, 0 for all, among those that <paramref name="isRead"/>, the newest first.</summary>
    public IEnumerable<int> Latest(int window, Func<int, bool> isRead)
    {
        var read = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var place = Entries.Count - 1; place >= 0; place--)
        {
            var before = read.GetValueOrDefault(Entries[place].Stream);
            if ((window > 0 && before >= window) || !isRead(place))
                continue;
            read[Entries[place].Stream] = before + 1;
            yield return place;
        }
    }

    /// <summary>The rules the last lines of each branch were fingerprinted under, each once: the built-in version, and the hash of the consumer's patterns or null.</summary>
    public IReadOnlyList<(int Version, string? Hash)> Rules =>
        Found?.Rules() ?? _lastRules.Values.SelectMany(branch => branch).OfType<(int Version, string? Hash)>().Distinct().ToList();

    /// <summary>The consumer's patterns by their hash, from the first line that recorded each.</summary>
    public Dictionary<string, IReadOnlyList<HistoryShapeTemplate>> Templates { get; } = new(StringComparer.Ordinal);

    /// <summary>The consumer's patterns of a hash, of whichever kind of line the suite has.</summary>
    public IReadOnlyList<HistoryShapeTemplate>? TemplatesOf(string hash) => Found is { } found ? found.TemplatesOf(hash) : Templates.GetValueOrDefault(hash);

    /// <summary>Takes the rule of the line taken last, by a search of its text (<see cref="HistoryJson.PeekRule(string)"/>).</summary>
    public void TakeRule(string line)
    {
        if (TakeRule(HistoryJson.PeekRule(line)) is { } hash && HistoryJson.PeekTemplates(line) is { Count: > 0 } templates)
            Templates[hash] = templates;
    }

    /// <summary>The same by a search of its bytes.</summary>
    public void TakeRule(ReadOnlySpan<byte> line)
    {
        if (TakeRule(HistoryJson.PeekRule(line)) is { } hash && HistoryJson.PeekTemplates(line) is { Count: > 0 } templates)
            Templates[hash] = templates;
    }

    /// <summary>Takes the rule of the line taken last; the hash of the consumer's patterns when no line has recorded those yet.</summary>
    private string? TakeRule((int Version, string? Hash)? made)
    {
        var place = Entries.Count - 1;
        if (!_lastRules.TryGetValue(Entries[place].Stream, out var last))
            _lastRules[Entries[place].Stream] = last = new Queue<(int, string?)?>();
        last.Enqueue(made);
        if (RulesWindow > 0 && last.Count > RulesWindow)
            last.Dequeue();
        if (made is not { } rule)
            return null;
        Made[place] = rule;
        return rule.Hash is { } hash && !Templates.ContainsKey(hash) ? hash : null;
    }
}

/// <summary>How a read ended.</summary>
public enum HistoryReadOutcome
{
    /// <summary>The ledger was read; it may still hold no runs.</summary>
    Read,

    /// <summary>There is no ledger at that path yet — no history, and not an error.</summary>
    Missing,

    /// <summary>A writer held the lock for longer than the retry budget; the read was abandoned (§3.4).</summary>
    Locked,

    /// <summary>The file declares a format version this build does not understand (§3.5).</summary>
    UnsupportedVersion,

    /// <summary>The file could not be read for another reason, named in the message.</summary>
    Unreadable
}

/// <summary>The result of a read: a ledger when there is one, and why not otherwise.</summary>
/// <param name="Ledger">The ledger, on <see cref="HistoryReadOutcome.Read"/> and <see cref="HistoryReadOutcome.Missing"/>; null otherwise.</param>
/// <param name="Outcome">How the read ended.</param>
/// <param name="Message">What to tell a person, when the outcome is not a plain read.</param>
public sealed record HistoryReadResult(HistoryLedger? Ledger, HistoryReadOutcome Outcome, string? Message);

/// <summary>
/// The retry budget for a locked file: <paramref name="Attempts"/> tries, each preceded by a jittered
/// delay of up to <paramref name="MaxDelayMilliseconds"/>. The defaults come from the measured harness in
/// <c>tools/history-bench</c>: 32 writers appending one line each were all served in 135&#160;ms, and
/// 3,200 contended appends exhausted a 200-attempt budget three times — and said so (§6.5).
/// </summary>
public sealed record HistoryLockBudget(int Attempts = 200, int MaxDelayMilliseconds = 25)
{
    /// <summary>The budget a run uses when nothing overrides it.</summary>
    public static HistoryLockBudget Default { get; } = new();

    /// <summary>
    /// The budget of a command that was asked to write, about a minute: a ledger near GitHub's limit takes another's rewrite some ten
    /// seconds, and no test run waits behind the command.
    /// </summary>
    internal static HistoryLockBudget Patient { get; } = new(Attempts: 4800);
}

/// <summary>
/// Reads a ledger by streaming it: every line scanned, only the windowed runs parsed, a damaged line
/// skipped and counted rather than fatal, and a locked file retried rather than failed (§3.4).
/// </summary>
public static class HistoryLedgerReader
{
    /// <summary>
    /// Reads the last <paramref name="window"/> runs of every suite (0 for all of them). Never throws for
    /// a missing, locked, damaged or foreign file: the outcome says which, because a test run must never
    /// fail over its history (§6.2).
    /// </summary>
    public static HistoryReadResult Read(string path, int window, HistoryLockBudget? budget = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        budget ??= HistoryLockBudget.Default;
        if (HistoryLedger.ReadCounter.Value is { } counter)
            Interlocked.Increment(ref counter.Value);

        if (!File.Exists(path))
            return new HistoryReadResult(HistoryLedger.Empty, HistoryReadOutcome.Missing, $"no ledger at {path}");

        var watch = Stopwatch.StartNew();
        string[] lines;
        try
        {
            lines = ReadLines(path, budget);
        }
        catch (HistoryLockTimeoutException exception)
        {
            return new HistoryReadResult(null, HistoryReadOutcome.Locked,
                $"the ledger at {path} stayed locked by another writer for {exception.Attempts} attempts; history is unavailable for this run");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return new HistoryReadResult(null, HistoryReadOutcome.Unreadable, $"could not read the ledger at {path}: {exception.Message}");
        }

        // The lines are let go once the window is built. A run read against a stream the window did not
        // keep (HistoryLedger.PriorRuns) has them read again, under the same budget, rather than held.
        return Build(lines, window, watch, path, () =>
        {
            try
            {
                return File.Exists(path) ? ReadLines(path, budget) : null;
            }
            catch (Exception exception) when (exception is HistoryLockTimeoutException or IOException or UnauthorizedAccessException)
            {
                return null;
            }
        });
    }

    private static string[] ReadLines(string path, HistoryLockBudget budget) =>
        HistoryLock.Retry(budget, () =>
        {
            // Permissive sharing, so a reader is denied only while a writer holds the exclusive lock
            // for the length of one append; the retry covers exactly that window.
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var reader = new StreamReader(stream, System.Text.Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            var read = new List<string>();
            while (reader.ReadLine() is { } line)
                read.Add(line);
            return read.ToArray();
        });

    /// <summary>Reads a ledger already in memory — the same rules over text, for tests and for verification.</summary>
    public static HistoryReadResult Parse(string text, int window)
    {
        ArgumentNullException.ThrowIfNull(text);
        string[] Lines() => text.Split('\n', '\r');
        return Build(Lines(), window, Stopwatch.StartNew(), "<text>", Lines);
    }

    private static HistoryReadResult Build(string[] lines, int window, Stopwatch watch, string path, Func<string[]?> reload)
    {
        int? version = null;
        string? generator = null;
        var rosters = new Dictionary<string, HistoryRoster>(StringComparer.Ordinal);
        var shapes = new Dictionary<string, HistoryShapes>(StringComparer.Ordinal);
        var kept = new Dictionary<string, Queue<(int Ordinal, string Line)>>(StringComparer.Ordinal);
        var index = new Dictionary<string, HistorySuiteLines>(StringComparer.Ordinal);
        var runLines = new Dictionary<(string Suite, string Id), string>();
        var scanned = 0;
        var parsed = 0;
        var damaged = 0;
        var others = 0;
        var known = new HistoryKnown();
        var dropped = new HistoryDropped();
        var pruned = new List<HistoryPrunedSuite>();

        foreach (var raw in lines)
        {
            var line = raw.TrimEnd('\r');
            if (line.Length == 0)
                continue;
            scanned++;

            var (kind, id, suite, branch, at) = HistoryJson.PeekRunLine(line);
            switch (kind)
            {
                case HistoryLineKind.Header:
                    // The header is read for its version and not counted as parsed: LinesParsed is the
                    // window-bounded figure a test pins, and the header is one fixed line.
                    var headerParsed = 0;
                    if (TryParse(line, ref headerParsed, ref damaged) is { } header)
                    {
                        version = header.Version;
                        generator = header.Generator;
                        if (version is { } declared && declared > HistoryFormat.Version)
                            return new HistoryReadResult(null, HistoryReadOutcome.UnsupportedVersion,
                                $"the ledger at {path} declares historyFormatVersion {declared}; this build understands {HistoryFormat.Version}. Upgrade Kronikol.");
                    }
                    break;

                case HistoryLineKind.Roster:
                    if (TryParse(line, ref parsed, ref damaged)?.Roster is { } roster)
                        rosters[roster.Hash] = roster;
                    break;

                case HistoryLineKind.Scenarios:
                    if (TryParse(line, ref parsed, ref damaged)?.Scenarios is { } scenarios)
                        known.Take(scenarios);
                    break;

                case HistoryLineKind.Sets:
                    if (TryParse(line, ref parsed, ref damaged)?.Sets is { } sets)
                        known.Take(sets);
                    break;

                case HistoryLineKind.Shapes:
                    if (TryParse(line, ref parsed, ref damaged)?.Shapes is { } shapesLine)
                        shapes[shapesLine.Hash] = shapesLine;
                    break;

                case HistoryLineKind.Run:
                    // Bucketed by suite before it is parsed: the window is per suite, and only the lines
                    // that survive it pay for a full parse.
                    var key = HistoryLedger.SuiteKey(suite);
                    if (!kept.TryGetValue(key, out var queue))
                    {
                        kept[key] = queue = new Queue<(int, string)>();
                        index[key] = new HistorySuiteLines { RulesWindow = window <= 0 ? 0 : Math.Max(window, new HistoryAnalysisOptions().Window) };
                    }
                    // Every run line is indexed by id and stream, which the peek already paid for: what a
                    // run is read against is a stream's runs before its own line, not the suite's last ones.
                    var suiteLines = index[key];
                    if (!suiteLines.Take(HistoryRunEntry.Of(id, branch, suite is null, scanned, line), at, _ => IsWhole(runLines[(key, id!)])))
                        break;
                    if (id is not null)
                        runLines[(key, id)] = line;
                    queue.Enqueue((suiteLines.Entries.Count - 1, line));
                    suiteLines.TakeRule(line);
                    if (window > 0 && queue.Count > window)
                        queue.Dequeue();
                    break;

                case HistoryLineKind.Dropped:
                    if (TryParse(line, ref parsed, ref damaged)?.Dropped is { } ids)
                        dropped.Take(ids);
                    break;

                case HistoryLineKind.Other when HistoryJson.IsPrunedLine(line):
                    if (TryParse(line, ref parsed, ref damaged)?.Pruned is { } left)
                        pruned.AddRange(left);
                    break;

                case HistoryLineKind.Other:
                    others++;
                    break;

                default:
                    damaged++;
                    break;
            }
        }

        // What a scenario is described as is the last line's to say, so a roster that does not name it is named once the file
        // has been read.
        foreach (var hash in rosters.Keys.ToArray())
            rosters[hash] = known.Name(rosters[hash]);

        var runs = new Dictionary<string, List<HistoryRun>>(StringComparer.Ordinal);
        foreach (var (key, queue) in kept)
        {
            var list = new List<HistoryRun>(queue.Count);
            foreach (var (place, line) in queue)
            {
                if (TryParse(line, ref parsed, ref damaged)?.Run is { } run)
                {
                    list.Add(run with { NamedBy = known });
                    index[key].Parsed[place] = list[^1];
                }
                else
                {
                    index[key].Unreadable.Add(place);
                }
            }
            if (list.Count > 0)
                runs[key] = list;
        }

        watch.Stop();
        var stats = new HistoryStats(scanned, parsed, runs.Values.Sum(r => r.Count), rosters.Count, damaged, watch.Elapsed, shapes.Count) { OtherLines = others };
        return new HistoryReadResult(new HistoryLedger(version, generator, rosters, runs, stats, shapes, index, reload) { Known = known, Dropped = dropped, Window = window, Pruned = pruned }, HistoryReadOutcome.Read, null);
    }

    /// <summary>Whether a line can be read to its end: one a killed writer left half written cannot, though its id can be peeked.</summary>
    internal static bool IsWhole(string line)
    {
        try
        {
            HistoryJson.Parse(line);
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private static HistoryLine? TryParse(string line, ref int parsed, ref int damaged)
    {
        try
        {
            var result = HistoryJson.Parse(line);
            parsed++;
            return result;
        }
        catch (FormatException)
        {
            damaged++;
            return null;
        }
    }

    /// <summary>
    /// The structural checks <c>kronikol history verify</c> runs: a version this build reads, every run's
    /// roster present, every positional array the roster's length, and — the one <c>merge=union</c> can
    /// produce — no two rosters sharing a key with different contents (§3.1). In the smaller form, that every scenario of a
    /// roster is described and every fingerprint of a run names its calls, and that each call and each set stands under the
    /// hash of what it says. Empty means sound.
    /// </summary>
    public static IReadOnlyList<string> Verify(string path) => Verify(path, out _);

    /// <summary>
    /// <see cref="Verify(string)"/>, saying whether a line that names scenarios or calls for the others is gone: a
    /// <c>prune</c> or a <c>compact</c> of a Kronikol older than 5.17.0 takes those out, not knowing them. One that is there and
    /// cannot be read is said by itself, and no tool took it.
    /// </summary>
    internal static IReadOnlyList<string> Verify(string path, out bool namesAreGone)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        namesAreGone = false;
        var findings = new List<string>();
        if (!File.Exists(path))
        {
            findings.Add($"no ledger at {path}");
            return findings;
        }

        var rosters = new Dictionary<string, HistoryRoster>(StringComparer.Ordinal);
        var shapes = new Dictionary<string, HistoryShapes>(StringComparer.Ordinal);
        var known = new HistoryKnown();
        var last = new Dictionary<string, (int Line, HistoryRoster Roster)>(StringComparer.Ordinal);
        var runs = new List<(int Line, HistoryRun Run)>();
        var number = 0;
        var sawHeader = false;
        var tornNames = false;

        foreach (var raw in File.ReadAllLines(path))
        {
            number++;
            var line = raw.TrimEnd('\r');
            if (line.Length == 0)
                continue;

            HistoryLine parsed;
            try
            {
                parsed = HistoryJson.Parse(line);
            }
            catch (FormatException exception)
            {
                findings.Add($"line {number}: unreadable ({exception.Message})");
                tornNames |= HistoryJson.Peek(line).Kind is null or HistoryLineKind.Scenarios or HistoryLineKind.Sets;
                continue;
            }

            switch (parsed.Kind)
            {
                case HistoryLineKind.Header:
                    sawHeader = true;
                    if (number != 1)
                        findings.Add($"line {number}: a header that is not the first line");
                    if (parsed.Version is { } version && version > HistoryFormat.Version)
                        findings.Add($"line {number}: historyFormatVersion {version} is newer than this build understands ({HistoryFormat.Version})");
                    break;

                case HistoryLineKind.Roster:
                    var roster = parsed.Roster!;
                    last[roster.Hash] = (number, roster);
                    if (!string.Equals(HistoryRoster.ComputeHash(roster.Suite, roster.Ids), roster.Hash, StringComparison.Ordinal))
                        findings.Add($"line {number}: roster {roster.Hash} does not hash its own suite and ids (expected {HistoryRoster.ComputeHash(roster.Suite, roster.Ids)})");
                    if (rosters.TryGetValue(roster.Hash, out var existing))
                    {
                        if (!existing.Ids.SequenceEqual(roster.Ids, StringComparer.Ordinal))
                            findings.Add($"line {number}: roster {roster.Hash} appears twice with different contents — a counter-keyed roster merged under union; every run referencing it is ambiguous");
                    }
                    else
                    {
                        rosters[roster.Hash] = roster;
                    }
                    break;

                case HistoryLineKind.Run:
                    runs.Add((number, parsed.Run!));
                    break;

                case HistoryLineKind.Scenarios:
                    known.Take(parsed.Scenarios!);
                    break;

                case HistoryLineKind.Sets:
                    foreach (var (hash, call) in parsed.Sets!.Calls)
                    {
                        if (!string.Equals(InteractionShape.Hash8(call), hash, StringComparison.Ordinal))
                            findings.Add($"line {number}: call {hash} is not the hash of what it says (expected {InteractionShape.Hash8(call)})");
                        else if (known.Calls.TryGetValue(hash, out var other) && !string.Equals(other, call, StringComparison.Ordinal))
                            findings.Add($"line {number}: call {hash} appears twice with different contents");
                    }
                    known.Take(parsed.Sets);
                    break;

                case HistoryLineKind.Shapes:
                    var shapesLine = parsed.Shapes!;
                    if (!string.Equals(HistoryShapes.ComputeHash(shapesLine.Calls), shapesLine.Hash, StringComparison.Ordinal))
                        findings.Add($"line {number}: shapes {shapesLine.Hash} does not hash its own calls (expected {HistoryShapes.ComputeHash(shapesLine.Calls)})");
                    if (shapes.TryGetValue(shapesLine.Hash, out var existingShapes))
                    {
                        if (!existingShapes.Calls.SequenceEqual(shapesLine.Calls, StringComparer.Ordinal))
                            findings.Add($"line {number}: shapes {shapesLine.Hash} appears twice with different contents");
                    }
                    else
                    {
                        shapes[shapesLine.Hash] = shapesLine;
                    }
                    break;
            }
        }

        if (!sawHeader)
            findings.Add("no header line: the file does not declare a historyFormatVersion");

        // What the smaller form leaves to a line of its own, asked of the roster line a reader takes. Not of one that only runs with
        // no Kronikol's version have: another tool's results, whose tests may have no name to lose. The set's own hash is
        // checked against its calls once every call is known, since a union merge puts the lines in any order.
        var recorded = runs.Where(r => r.Run.Generator is not null).Select(r => r.Run.RosterHash).ToHashSet(StringComparer.Ordinal);
        foreach (var (line, roster) in last.Values.Where(l => !l.Roster.NamesItself && recorded.Contains(l.Roster.Hash)))
        {
            if (roster.Ids.Where(id => !known.TryLabel(id, out _)).Distinct(StringComparer.Ordinal).ToList() is not { Count: > 0 } nameless)
                continue;
            namesAreGone = !tornNames;
            findings.Add($"line {line}: roster {roster.Hash} holds {nameless.Count} scenario(s) no line describes, {nameless[0]} the first; they read with blank names");
        }
        foreach (var (fingerprint, hashes) in known.Sets)
        {
            if (hashes.FirstOrDefault(h => !known.Calls.ContainsKey(h)) is { } lost)
            {
                namesAreGone = !tornNames;
                findings.Add($"set {fingerprint} names call {lost}, which no line holds");
            }
            else if (HistorySets.Fingerprint(hashes.Select(h => known.Calls[h])) is var expected && !string.Equals(expected, fingerprint, StringComparison.Ordinal))
                findings.Add($"set {fingerprint} is not the hash of its calls (expected {expected})");
        }
        foreach (var (line, run) in runs)
        {
            // Asked only of a run a Kronikol recorded in the smaller form: before 3.17.0 no run recorded its calls, and one of
            // those written smaller since still has fingerprints nobody can name. And of its own calls: what an earlier rule made of
            // them can hold what a later one keeps out of a ledger, so a bridge may give its fingerprints alone, and so may a shard on
            // a later Kronikol than another's, which the run is recorded with under a rule both know. Of several shards that is known where the line
            // names two versions, and can be so under any rule before 13 where some are named: a tool before that named the version of the shard that
            // ended last.
            if (run.CallSets is not null || run.OldestGenerator is not null || (run.Shards > 1 && run.ShapeVersion is < 13 && run.ShapeSet?.Any(known.Sets.ContainsKey) == true) || !HistorySmallerLines.MayBe(run)
                || (run.ShapeSet ?? []).Where(f => f.Length > 0 && !known.Sets.ContainsKey(f)).Distinct(StringComparer.Ordinal).ToList() is not { Count: > 0 } silent)
                continue;
            namesAreGone = !tornNames;
            findings.Add($"line {line}: run {run.Id} has {silent.Count} fingerprint(s) whose calls no line names, {silent[0]} the first; a change to one is reported without naming the call");
        }

        var seen = new HashSet<(string?, string)>();
        foreach (var (line, run) in runs)
        {
            if (!rosters.TryGetValue(run.RosterHash, out var roster))
            {
                findings.Add($"line {line}: run {run.Id} references roster {run.RosterHash}, which is not in the file");
                continue;
            }

            if (!seen.Add((run.Suite, run.Id)))
                findings.Add($"line {line}: run {run.Id} of suite {run.Suite ?? "(null)"} appears more than once");

            if (run.Results.Length != roster.Count)
                findings.Add($"line {line}: run {run.Id} has {run.Results.Length} results against a roster of {roster.Count}");
            if (run.Attempts.Length != 0 && run.Attempts.Length != roster.Count)
                findings.Add($"line {line}: run {run.Id} has {run.Attempts.Length} attempts against a roster of {roster.Count}");
            if (run.Durations is { } durations && durations.Count != roster.Count)
                findings.Add($"line {line}: run {run.Id} has {durations.Count} durations against a roster of {roster.Count}");
            if (run.ShapeSet is { } shapeSet && shapeSet.Count != roster.Count)
                findings.Add($"line {line}: run {run.Id} has {shapeSet.Count} shapes against a roster of {roster.Count}");
            if (run.ShapesHash is { } shapesHash)
            {
                if (!shapes.TryGetValue(shapesHash, out var referencedShapes))
                    findings.Add($"line {line}: run {run.Id} references shapes {shapesHash}, which is not in the file");
                if (run.CallSets is { } callSets)
                {
                    if (callSets.Count != roster.Count)
                        findings.Add($"line {line}: run {run.Id} has {callSets.Count} call sets against a roster of {roster.Count}");
                    if (referencedShapes is not null && callSets.Any(set => set?.Any(index => index < 0 || index >= referencedShapes.Count) == true))
                        findings.Add($"line {line}: run {run.Id} indexes past the {referencedShapes.Count} calls of shapes {shapesHash}");
                }
            }
            else if (run.CallSets is not null)
            {
                findings.Add($"line {line}: run {run.Id} carries call sets but names no shapes line");
            }
            if (run.Errors is { } errors)
            {
                if (errors.Count != roster.Count)
                    findings.Add($"line {line}: run {run.Id} has {errors.Count} errors against a roster of {roster.Count}");
                foreach (var key in errors.Where(k => k is not null && !run.ErrorText.ContainsKey(k)).Distinct())
                    findings.Add($"line {line}: run {run.Id} references error key {key} with no text");
            }
            foreach (var (rule, bridge) in run.Bridge ?? new Dictionary<string, HistoryBridge>())
                VerifyBridge(findings, line, run, rule, bridge, roster.Count, shapes);
        }

        return findings;
    }

    /// <summary>A bridge's checks (#190 R0): its arrays the roster's length, and the shapes line it names present and indexed within.</summary>
    private static void VerifyBridge(List<string> findings, int line, HistoryRun run, string rule, HistoryBridge bridge, int rosterCount, Dictionary<string, HistoryShapes> shapes)
    {
        var where = $"line {line}: run {run.Id}'s bridge for rule {rule}";
        if (HistoryBridges.VersionOf(rule) is null)
            findings.Add($"{where} is not keyed by a rule");
        if (bridge.ShapeSet is { } set && set.Count != rosterCount)
            findings.Add($"{where} has {set.Count} shapes against a roster of {rosterCount}");
        if (bridge.ShapeOrdered is { } ordered && ordered.Count != rosterCount)
            findings.Add($"{where} has {ordered.Count} ordered shapes against a roster of {rosterCount}");
        if (bridge.Calls is { } calls && calls.Count != rosterCount)
            findings.Add($"{where} has {calls.Count} call counts against a roster of {rosterCount}");
        if (bridge.ShapesHash is { } hash)
        {
            if (!shapes.TryGetValue(hash, out var referenced))
                findings.Add($"{where} references shapes {hash}, which is not in the file");
            if (bridge.CallSets is { } callSets)
            {
                if (callSets.Count != rosterCount)
                    findings.Add($"{where} has {callSets.Count} call sets against a roster of {rosterCount}");
                if (referenced is not null && callSets.Any(callSet => callSet?.Any(index => index < 0 || index >= referenced.Count) == true))
                    findings.Add($"{where} indexes past the {referenced.Count} calls of shapes {hash}");
            }
        }
        else if (bridge.CallSets is not null)
        {
            findings.Add($"{where} carries call sets but names no shapes line");
        }
    }
}

/// <summary>Thrown inside <see cref="HistoryLock.Retry"/> when the budget is exhausted; callers translate it into an outcome.</summary>
public sealed class HistoryLockTimeoutException(int attempts, Exception inner)
    : IOException($"the ledger stayed locked for {attempts} attempts", inner)
{
    /// <summary>How many attempts were made.</summary>
    public int Attempts { get; } = attempts;
}

/// <summary>The jittered retry both the reader and the writer use around a file that another process holds.</summary>
internal static class HistoryLock
{
    /// <summary>Called with the tries so far in place of the wait after each, so a fact can let go of a file at one of them.</summary>
    internal static readonly AsyncLocal<Action<int>?> InPlaceOfWaiting = new();

    /// <summary>Runs <paramref name="action"/> until it succeeds or the budget is spent.</summary>
    public static T Retry<T>(HistoryLockBudget budget, Func<T> action)
    {
        var attempts = Math.Max(1, budget.Attempts);
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return action();
            }
            catch (IOException exception) when (attempt < attempts && IsSharingViolation(exception))
            {
                // Jitter, not a fixed delay: thirty-two writers released at once and retrying on the same
                // clock would collide again on the same clock.
                if (InPlaceOfWaiting.Value is { } instead)
                    instead(attempt);
                else
                    Thread.Sleep(Random.Shared.Next(1, Math.Max(2, budget.MaxDelayMilliseconds + 1)));
            }
            catch (IOException exception) when (attempt >= attempts && IsSharingViolation(exception))
            {
                throw new HistoryLockTimeoutException(attempts, exception);
            }
        }
    }

    /// <summary>
    /// Opens a ledger to be written, made with its folder where there is none. Both can go between the two steps: whoever made them and
    /// had nothing to add takes them back (<see cref="HistoryLedgerSession.Dispose"/>).
    /// </summary>
    public static FileStream OpenOrMake(string path)
    {
        var folder = Path.GetDirectoryName(Path.GetFullPath(path));
        for (var again = false; ; again = true)
        {
            if (!string.IsNullOrEmpty(folder))
                Directory.CreateDirectory(folder);
            try
            {
                return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (DirectoryNotFoundException) when (!again)
            {
            }
        }
    }

    /// <summary>
    /// Whether an <see cref="IOException"/> is the file being held by someone else rather than a
    /// permanent condition. Neither <c>FileNotFound</c> nor <c>DirectoryNotFound</c> nor a full disk is
    /// worth retrying two hundred times.
    /// </summary>
    private static bool IsSharingViolation(IOException exception) =>
        exception is not (FileNotFoundException or DirectoryNotFoundException or PathTooLongException) && !IsFull(exception);

    /// <summary>A disk with no room, or none for this user: Windows' codes for it, and ENOSPC and EDQUOT everywhere else.</summary>
    private static bool IsFull(IOException exception) =>
        OperatingSystem.IsWindows() ? (exception.HResult & 0xFFFF) is 0x70 or 0x27 or 0x50F : exception.HResult == 28 || exception.HResult == (OperatingSystem.IsMacOS() ? 69 : 122);
}
