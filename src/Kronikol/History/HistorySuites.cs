using System.Globalization;
using Kronikol.Reports;

namespace Kronikol.History;

/// <summary>
/// One suite's run out of a report, as the analysis takes it. A report of one suite is one of these, and a merged report of several
/// test projects one a project (#152, plans/MERGED_SUITES_PLAN.md 5.4).
/// </summary>
/// <param name="Fragment">The run as its fragment says it, or as one worked out from the report would: its scenarios, its line and the calls that indexes into.</param>
/// <param name="Rows">Which of the report's scenarios, its <c>sN</c>, each position of the roster is.</param>
/// <param name="HasCalls">Whether the line has the calls the run made, so that its behaviour can be judged.</param>
internal sealed record SuiteRun(HistoryFragment Fragment, IReadOnlyList<int> Rows, bool HasCalls = false)
{
    public HistoryRoster Roster => Fragment.Roster;

    public HistoryRun Run => Fragment.Run;

    public HistoryShapes? Shapes => Fragment.Shapes;

    /// <summary>The place of one of the report's scenarios in the run's columns; -1 where it is another suite's.</summary>
    public int PositionOf(int row)
    {
        for (var i = 0; i < Rows.Count; i++)
            if (Rows[i] == row)
                return i;
        return -1;
    }
}

/// <summary>
/// The history of a report by the suites it holds. A ledger is kept suite by suite, so each suite's run is analysed against that suite's
/// runs and no other's, exactly as its own report was, and the readings are put together in the report's order. Nothing here reads the
/// ledger or judges a scenario: whatever <see cref="HistoryAnalyzer"/> does for one suite, it does for each.
/// </summary>
internal static class HistorySuites
{
    /// <summary>The reading of a report: of its one suite, or of several put together.</summary>
    public static HistoryVerdicts Analyse(HistoryLedger ledger, IReadOnlyList<SuiteRun> runs, HistoryAnalysisOptions options,
        HistoryQuarantineList? quarantine = null, HistoryAliases? aliases = null)
    {
        var parts = runs.Select(each => HistoryAnalyzer.Analyse(ledger, each.Roster, each.Run, options, quarantine, aliases, shapes: each.Shapes)).ToArray();
        return parts.Length == 1 ? WithTheReportsRows(parts[0], runs[0].Rows) : Together(runs, parts, options);
    }

    /// <summary>One suite of several keeps the report's addresses: its first scenario need not be the report's.</summary>
    private static HistoryVerdicts WithTheReportsRows(HistoryVerdicts verdicts, IReadOnlyList<int> rows)
    {
        if (rows.Select((row, i) => row == i).All(same => same))
            return verdicts;
        var entries = rows.Select((row, i) => (row, i)).ToDictionary(p => p.row, p => p.i);
        return verdicts with { Rows = entries, Compare = verdicts.Compare is { } compare ? compare with { Rows = entries } : null };
    }

    /// <summary>A suite's name where one has to stand: what every list of suites prints, and what <c>--suite</c> takes back (<see cref="Asked"/>).</summary>
    public static string Name(string? suite) => suite ?? $"({FeatureSuites.Unnamed})";

    /// <summary>The suite a <c>--suite</c> asks for. What names none is asked for by what stands in its place, in a list or on a row, or by nothing.</summary>
    public static string? Asked(string name) => name.Length == 0 || name == Name(null) || name == FeatureSuites.Unnamed ? null : name;

    private static HistoryVerdicts Together(IReadOnlyList<SuiteRun> runs, IReadOnlyList<HistoryVerdicts> parts, HistoryAnalysisOptions options)
    {
        var scenarios = new ScenarioHistory[runs.Sum(run => run.Rows.Count)];
        for (var p = 0; p < parts.Count; p++)
            for (var i = 0; i < parts[p].Scenarios.Count; i++)
                scenarios[runs[p].Rows[i]] = parts[p].Scenarios[i] with { SuiteShown = Shown(parts[p]) };

        var cold = parts.All(p => p.ColdStart);
        // Where they are of several runs, the one that ended last, as the newest of a report's ids is.
        var newest = runs.Zip(parts).MaxBy(part => part.First.Run.At).Second.RunId;
        return new HistoryVerdicts
        {
            Suite = null,
            Stream = string.Join(", ", parts.Select(p => p.Stream).Distinct(StringComparer.Ordinal)),
            RunId = newest,
            RunsRecorded = parts.Min(p => p.RunsRecorded),
            MinRuns = parts[0].MinRuns,
            // Of the whole only where it is so of every suite: a new project beside nine old ones holds back none of theirs.
            ColdStart = cold,
            ColdStartMessage = cold
                ? $"none of the {parts.Count.ToString(CultureInfo.InvariantCulture)} suites has the {parts[0].MinRuns.ToString(CultureInfo.InvariantCulture)} runs recorded that flakiness and duration verdicts need"
                : null,
            Partial = parts.Any(p => p.Partial),
            PreviousFullCount = parts.All(p => p.PreviousFullCount is not null) ? parts.Sum(p => p.PreviousFullCount) : null,
            FailingOutside = [.. parts.SelectMany(p => p.FailingOutside.Select(o => o with { SuiteShown = Shown(p) }))],
            Scenarios = scenarios,
            Absent = [.. parts.SelectMany(p => p.Absent.Select(a => a with { SuiteShown = Shown(p) }))],
            Counts = parts.SelectMany(p => p.Counts).GroupBy(c => c.Key).ToDictionary(g => g.Key, g => g.Sum(c => c.Value)),
            Runs = Trend(parts, options.Window, newest),
            NewDependencies = [.. parts.SelectMany(p => p.NewDependencies).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)],
            FirstSeen = parts.Sum(p => p.FirstSeen),
            Compare = parts.All(p => p.Compare is not null) ? Together(runs, [.. parts.Select(p => p.Compare!)], options) : null,
            BySuite = parts
        };
    }

    private static string Shown(HistoryVerdicts part) => part.Suite ?? FeatureSuites.Unnamed;

    /// <summary>
    /// The runs of the whole: those that share an id, as the jobs of one CI run do, added up. One that lacks a suite recorded before it is
    /// partial, so a project that is new does not dim the runs from before it existed. Where no two suites share a run, as off CI, the
    /// whole has none but this one.
    /// </summary>
    private static List<RunPoint> Trend(IReadOnlyList<HistoryVerdicts> parts, int window, string current)
    {
        var earlier = parts.SelectMany((part, suite) => part.Runs.SkipLast(1).Select(run => (Suite: suite, Run: run)))
            .GroupBy(r => r.Run.RunId, StringComparer.Ordinal).ToList();
        // What a suite did before the oldest run its window holds is not known, so nothing of the whole is before it either.
        var known = parts.Where(p => window > 0 && p.RunsRecorded >= window).Select(p => p.Runs[0].At).DefaultIfEmpty(DateTimeOffset.MinValue).Max();
        var runs = earlier.Exists(run => run.Select(r => r.Suite).Distinct().Count() > 1)
            ? earlier.Select(run => Sum(run)).Where(run => run.At >= known).OrderBy(run => run.At).ToList()
            : [];
        runs.Add(Sum(parts.Select((part, suite) => (suite, part.Runs[^1]))) with { RunId = current });
        return runs;

        RunPoint Sum(IEnumerable<(int Suite, RunPoint Run)> of)
        {
            // Once a suite: a ledger merged by git can hold a line twice.
            var points = of.GroupBy(p => p.Suite).ToDictionary(g => g.Key, g => g.Last().Run);
            var at = points.Values.Max(p => p.At);
            var lacks = Enumerable.Range(0, parts.Count).Any(suite => !points.ContainsKey(suite) && parts[suite].Runs[0].At <= at);
            return new RunPoint(points.Values.First().RunId, at, points.Values.Select(p => p.Commit).FirstOrDefault(c => c is not null),
                points.Values.Sum(p => p.Passed), points.Values.Sum(p => p.Failed), points.Values.Sum(p => p.Total),
                points.Values.Any(p => p.DurationMs is not null) ? points.Values.Sum(p => p.DurationMs ?? 0) : null, lacks || points.Values.Any(p => p.Partial));
        }
    }

    /// <summary>
    /// What a one-line reading of several suites says they were read against. Where none has the runs that verdicts about flakiness and time
    /// need, it says so, as a report of one does: "nothing changed" is then no all-clear.
    /// </summary>
    public static string Tail(HistoryVerdicts verdicts)
    {
        var (least, most) = (verdicts.BySuite.Min(p => p.RunsRecorded), verdicts.BySuite.Max(p => p.RunsRecorded));
        var against = least == most ? $"each against {Against(verdicts, most == 1 ? "earlier run" : "earlier runs")}" : $"against {Against(verdicts, "")} each";
        return $" ({verdicts.BySuite.Count.ToString(CultureInfo.InvariantCulture)} suites, {against} on {verdicts.Stream}"
               + (verdicts.ColdStart ? $"; flakiness and duration verdicts need {verdicts.MinRuns.ToString(CultureInfo.InvariantCulture)}" : "") + ")";
    }

    /// <summary>How many earlier runs a reading is against, in <paramref name="words"/>; the fewest and the most where its suites differ.</summary>
    public static string Against(HistoryVerdicts verdicts, string words)
    {
        var (least, most) = verdicts.BySuite.Count == 0 ? (verdicts.RunsRecorded, verdicts.RunsRecorded) : (verdicts.BySuite.Min(p => p.RunsRecorded), verdicts.BySuite.Max(p => p.RunsRecorded));
        return least == most ? $"{most.ToString(CultureInfo.InvariantCulture)} {words}" : $"{least.ToString(CultureInfo.InvariantCulture)} to {most.ToString(CultureInfo.InvariantCulture)} earlier runs";
    }
}
