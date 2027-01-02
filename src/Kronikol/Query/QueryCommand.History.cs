using System.Globalization;
using Kronikol.History;
using Kronikol.Reports;

namespace Kronikol.Query;

/// <summary>
/// <c>kronikol query history</c>: what the last runs say about this one, from the cross-run ledger
/// (plans/CROSS_RUN_HISTORY_PLAN.md §6.4). The verdicts are the library's — the same analysis the run
/// itself performed when it wrote its digest — read again here against the ledger as it stands now, so
/// a report downloaded from CI answers "has this been flaky?" without the run that wrote it.
/// </summary>
public static partial class QueryCommand
{
    private static int History(ReportIndex index, QueryOptions options, QueryWriter writer, TextWriter error, Func<string, string?> getEnv)
    {
        var location = ReportHistory.Locate(options.HistoryPath, index.Directory, getEnv, _workingDirectory);
        if (location.Source == HistoryLocationSource.Disabled)
        {
            Refuse(error, RefusalKinds.Unsupported, $"{HistoryFormat.EnvironmentVariable}={HistoryFormat.EnvironmentOff}: history is switched off in this environment. Pass --history <file> to read a ledger anyway.");
            return 2;
        }

        if (location.Path is not { } ledgerPath)
        {
            Refuse(error, RefusalKinds.Unsupported, $"No history ledger for {Path.GetFileName(index.Path)}: nothing named by --history or ${HistoryFormat.EnvironmentVariable}, and no .kronikol or .git directory above {index.Directory}.");
            error.WriteLine("Pass --history <file>, set KRONIKOL_HISTORY, or run kronikol history init in the repository the tests live in.");
            return 2;
        }

        // A run named by --run can be anywhere in the ledger: every run is read, and the analysis applies
        // the window behind the run chosen.
        var read = HistoryLedgerReader.Read(ledgerPath, options.Run is null ? ReportHistory.ReadWindow(options.HistoryWindowOrDefault, index) : 0);
        if (read.Ledger is not { } ledger)
        {
            Refuse(error, RefusalKinds.Unreadable, read.Message ?? $"the ledger at {ledgerPath} could not be read");
            return 1;
        }

        if (!ReportHistory.TryBuildEach(index, options.SuiteOverride, error, out var runs))
            return 2;
        // A scenario is one suite's, and its view that suite's: the runs behind it, their stream, its calls and what to ask next.
        if (runs.Count > 1 && RowAsked(index, options) is { } row)
            runs = [runs.First(run => run.PositionOf(row) >= 0)];

        var described = runs;
        runs = ReportHistory.InLedger(ledger, runs, HistoryAliases.Beside(ledgerPath));

        // Under --count the text answer is one bare number, so the caveats go to stderr - the same rule
        // WriteProvenance applies to the provenance notes.
        Action<string> note = options.Count && !options.Json ? error.WriteLine : writer.Note;

        // --run with a report: the report names the ledger and the suite, the flag names the run. Its own
        // run is the ordinary reading; any other is read from the ledger, which is all that is left of it.
        // Of several suites it has to be every one's: an id can be the run one project's report is from and an earlier one of another's.
        if (options.Run is { } wanted && !options.RunIsResolved && !runs.Zip(described).All(run => ReportHistory.Names(run.First.Run, wanted) || ReportHistory.Names(run.Second.Run, wanted)))
        {
            if (runs.Count > 1)
            {
                Refuse(error, RefusalKinds.Ambiguous, $"{Path.GetFileName(index.Path)} holds {runs.Count} suites, and an earlier run is one suite's — name it with --suite: {string.Join(", ", runs.Select(run => HistorySuites.Name(run.Run.Suite)))}.");
                return 2;
            }
            // Among those its project recorded without a suite too (#194).
            ledger = ledger.For(runs[0].Run, runs[0].Roster, HistoryAliases.Beside(ledgerPath));
            if (ReportHistory.ResolveRun(ledger, runs[0].Run.Suite, options.Branch, wanted, error) is not { } other)
                return 2;
            options.RunResolvedTo(other.Id);
            if (!string.Equals(other.Id, runs[0].Run.Id, StringComparison.Ordinal))
            {
                note($"! {Path.GetFileName(index.Path)} describes {string.Join(", ", described[0].Run.Ids ?? [runs[0].Run.Id])} — reading {other.Id} from the ledger instead");
                return HistoryOfLedgerRun(ledger, other, ledgerPath, location.Source, options, writer, error, note, getEnv, index.Directory);
            }
        }

        var quarantine = ReportHistory.LoadQuarantine(ledgerPath, writer);
        var aliases = ReportHistory.LoadAliases(ledgerPath, writer);
        var analysis = ReportHistory.AnalysisOptions(options, getEnv);
        var verdicts = HistorySuites.Analyse(ledger, runs, analysis, quarantine, aliases);

        if (read.Outcome == HistoryReadOutcome.Missing)
            note($"! no ledger at {ledgerPath} yet — every scenario reads as its first run; the next recorded run starts the history");
        if (ledger.Stats.DamagedLines > 0)
            note($"! {ledger.Stats.DamagedLines} line(s) of the ledger could not be parsed and were skipped — kronikol history verify says which");
        if (ReportHistory.WithoutCalls(runs) is { } without)
            note($"{ReportHistory.WhyNoFragment(index, options.SuiteOverride)} — behaviour verdicts are off{without}; results, attempts and durations still compare");

        var subjects = runs.SelectMany(run => run.Rows).Order().Select(ordinal => HistorySubject.Of(index.Scenarios[ordinal])).ToArray();
        var reading = new HistoryReading(verdicts, subjects, ledgerPath, location.Source, HistoryReading.FromReport, analysis, runs, ledger, index.Directory);

        HistorySubject? one = null;
        if (options.Positional.Count > 0)
        {
            if (!TryScenario(index, options, error, out var scenario, out var step))
                return 2;
            if (step is not null)
                note($"! history is per scenario — scoped to {scenario.Address}; `steps {scenario.Address}/{step}` answers for the step");
            one = subjects.FirstOrDefault(s => s.Ordinal == scenario.Ordinal);
            if (one is null)
            {
                Refuse(error, RefusalKinds.NotFound, $"{scenario.Address} is a scenario of {HistorySuites.Name(scenario.Suite)}, and --suite {HistorySuites.Name(HistorySuites.Asked(options.SuiteOverride!))} was asked for.");
                return 2;
            }
        }
        else if (options.Sid is { } sid)
        {
            // The flag the report-less form needs, accepted here too: the scenario the sid: positional names.
            one = subjects.FirstOrDefault(s => string.Equals(s.StableId, sid, StringComparison.OrdinalIgnoreCase));
            if (one is null)
            {
                Refuse(error, RefusalKinds.NotFound, $"sid:{sid} is not in {Path.GetFileName(index.Path)} — `history {index.Path}` lists what is.");
                return 2;
            }
        }

        return WriteHistory(reading, one, options, writer, error, note);
    }

    /// <summary>The row of the one scenario a call is about, by its address or its <c>--sid</c>; null when it is about none, or about one that is not there, which is said where it is looked up.</summary>
    private static int? RowAsked(ReportIndex index, QueryOptions options)
    {
        if (options.Positional.Count == 0)
            return options.Sid is { } sid ? index.Scenarios.FirstOrDefault(s => string.Equals(s.StableId, sid, StringComparison.OrdinalIgnoreCase))?.Ordinal : null;
        // A question on the way to the answer: what it refuses, the real one refuses again.
        var refusedBefore = RefusalSoFar;
        var found = TryScenario(index, options, TextWriter.Null, out var scenario, out _);
        RefusalSoFar = refusedBefore;
        return found ? scenario.Ordinal : null;
    }

    /// <summary>
    /// <c>history</c> with no report (#81): the ledger holds the run a re-run overwrote, and everything the
    /// analysis takes - the run line, its roster, its calls - is in it. What it cannot give is what only a
    /// report has: steps, calls and payloads.
    /// </summary>
    private static int HistoryFromLedger(QueryOptions options, QueryWriter writer, TextWriter error, Func<string, string?> getEnv)
    {
        var start = _workingDirectory ?? Directory.GetCurrentDirectory();
        var location = ReportHistory.Locate(options.HistoryPath, start, getEnv, _workingDirectory);
        if (location.Source == HistoryLocationSource.Disabled)
        {
            Refuse(error, RefusalKinds.Unsupported, $"{HistoryFormat.EnvironmentVariable}={HistoryFormat.EnvironmentOff}: history is switched off in this environment. Pass --history <file> to read a ledger anyway.");
            return 2;
        }

        if (location.Path is not { } ledgerPath)
        {
            Refuse(error, RefusalKinds.Unsupported, $"No report given, and no history ledger: nothing named by --history or ${HistoryFormat.EnvironmentVariable}, and no .kronikol or .git directory above {start}.");
            error.WriteLine("Pass a TestRunReport.json or TestRunReport.krkl (or a directory holding one), or --history <file> to read a ledger without a report.");
            return 2;
        }

        var read = HistoryLedgerReader.Read(ledgerPath, options.HistoryReadWindow);
        if (read.Ledger is not { } ledger)
        {
            Refuse(error, RefusalKinds.Unreadable, read.Message ?? $"the ledger at {ledgerPath} could not be read");
            return 1;
        }

        if (read.Outcome == HistoryReadOutcome.Missing || ledger.IsEmpty)
        {
            Refuse(error, RefusalKinds.Unsupported, $"No report given, and no run is recorded in {ledgerPath}.");
            error.WriteLine("Pass a TestRunReport.json or TestRunReport.krkl (or a directory holding one); a ledger answers on its own once a run has been recorded.");
            return 2;
        }

        string? suite;
        if (options.SuiteOverride is { } named)
        {
            suite = HistorySuites.Asked(named);
            if (!ledger.Suites.Contains(suite, StringComparer.Ordinal))
            {
                Refuse(error, RefusalKinds.NotFound, $"No suite {HistorySuites.Name(suite)} in {ledgerPath}. It holds: {string.Join(", ", ledger.Suites.Select(HistorySuites.Name))}.");
                return 2;
            }
        }
        else if (ledger.Suites.Count == 1)
        {
            suite = ledger.Suites[0];
        }
        else if (ledger.Suites.OfType<string>().ToArray() is [var only] && ledger.LatestRun(only) is { } last && ledger.For(last, aliases: HistoryAliases.Beside(ledgerPath)).IsOneProjects)
        {
            // The runs without a suite are all its project's, from before Kronikol found it, and are read among its own (#194).
            suite = only;
        }
        else
        {
            Refuse(error, RefusalKinds.Ambiguous, $"{ledgerPath} holds {ledger.Suites.Count} suites — name one with --suite: {string.Join(", ", ledger.Suites.Select(HistorySuites.Name))}.");
            return 2;
        }

        // Among those its project recorded without a suite too (#194): its past, and the newest itself where that was run on the earlier package, on a
        // branch without the upgrade or after it was taken back.
        if (ledger.LatestRun(suite) is { } newest)
            ledger = ledger.For(newest, aliases: HistoryAliases.Beside(ledgerPath));
        HistoryRun? run;
        if (options.Run is { } wanted)
        {
            run = ReportHistory.ResolveRun(ledger, suite, options.Branch, wanted, error);
            if (run is null)
                return 2;
            // The pointer to page two names the run, never the alias: `last-failed` is a different run
            // the moment another failure is recorded.
            options.RunResolvedTo(run.Id);
        }
        else
        {
            run = ledger.LatestRun(suite);
            if (run is null)
            {
                Refuse(error, RefusalKinds.NotFound, $"No run of {HistorySuites.Name(suite)} is recorded in {ledgerPath}.");
                return 2;
            }
        }

        Action<string> note = options.Count && !options.Json ? error.WriteLine : writer.Note;
        return HistoryOfLedgerRun(ledger, run, ledgerPath, location.Source, options, writer, error, note, getEnv);
    }

    /// <summary>One run read from its own ledger line: the roster and the calls it indexes are in the ledger beside it.</summary>
    private static int HistoryOfLedgerRun(HistoryLedger ledger, HistoryRun run, string ledgerPath, HistoryLocationSource source,
        QueryOptions options, QueryWriter writer, TextWriter error, Action<string> note, Func<string, string?> getEnv, string? reportsDirectory = null)
    {
        if (ledger.Roster(run.RosterHash) is not { } roster)
        {
            Refuse(error, RefusalKinds.Unreadable, $"The ledger has run {run.Id} but not its roster ({run.RosterHash}) — kronikol history verify says what else is missing.");
            return 1;
        }

        run = ledger.Judged(run);
        var shapes = run.ShapesHash is { } hash ? ledger.Shapes(hash) : null;
        var quarantine = ReportHistory.LoadQuarantine(ledgerPath, writer);
        var aliases = ReportHistory.LoadAliases(ledgerPath, writer);
        var analysis = ReportHistory.AnalysisOptions(options, getEnv);
        var runs = new[] { new SuiteRun(new HistoryFragment(HistoryFormat.Version, roster, run, shapes), [.. Enumerable.Range(0, roster.Count)], HasCalls: run.ShapeSet is not null) };
        var verdicts = HistorySuites.Analyse(ledger, runs, analysis, quarantine, aliases);

        if (ledger.Stats.DamagedLines > 0)
            note($"! {ledger.Stats.DamagedLines} line(s) of the ledger could not be parsed and were skipped — kronikol history verify says which");

        var subjects = Enumerable.Range(0, roster.Count).Select(i => HistorySubject.Of(roster, run, i)).ToArray();
        var reading = new HistoryReading(verdicts, subjects, ledgerPath, source, HistoryReading.FromLedger, analysis, runs, ledger, reportsDirectory, options.SuiteOverride);

        HistorySubject? one = null;
        if (options.Sid is { } sid)
        {
            // By the id it has now, or the one it had before its suite was found, which every report of that time shows (#194).
            one = subjects.FirstOrDefault(s => string.Equals(s.StableId, sid, StringComparison.OrdinalIgnoreCase))
                  ?? subjects.FirstOrDefault(s => ledger.RunsThatSay(run).Any(saying => saying.Aliases?.GetValueOrDefault(sid.ToLowerInvariant()) == s.StableId));
            if (one is null)
            {
                Refuse(error, RefusalKinds.NotFound, $"sid:{sid} is not in run {run.Id} — `history {reading.RunArgs}` lists what is, and the run that has it is the one to name.");
                return 2;
            }
        }
        else if (options.Positional.Count > 0)
        {
            // s3 is an ordinal in a REPORT; a run read from the ledger has none anybody else can use.
            Refuse(error, RefusalKinds.Usage, $"{options.Positional[0]} addresses a scenario of a report, and run {run.Id} is being read from the ledger — name the scenario with --sid <id> (`history {reading.RunArgs}` lists them).");
            return 2;
        }

        return WriteHistory(reading, one, options, writer, error, note);
    }

    /// <summary>Both readings, rendered once: one scenario in full, or the run.</summary>
    private static int WriteHistory(HistoryReading reading, HistorySubject? one, QueryOptions options, QueryWriter writer, TextWriter error, Action<string> note)
    {
        var verdicts = reading.Verdicts;
        var ledgerOnly = reading.Source == HistoryReading.FromLedger;
        // With a report beside it the run was looked for under runs/ before the ledger was read, so the line
        // says it is not there; with no report there is no directory to look in, and the line says the condition.
        var ledgerOnlyLine = reading.ReportsDirectory is { } beside
            ? $"ledger only — no report read; steps, calls and payloads need one, and run {verdicts.RunId} is not kept under {beside} ({ReportHistory.KeptRuns(beside)})"
            : $"ledger only — no report read; steps, calls and payloads need one (kronikol query failures <reports-dir> --run {verdicts.RunId}, when the run is retained)";

        // ── One scenario ───────────────────────────────────
        if (one is not null)
        {
            var entry = verdicts.At(one.Ordinal, one.StableId);
            if (entry is null)
            {
                Refuse(error, RefusalKinds.Unreadable, $"{one.Address} has no history entry — the report's scenario list and the ledger disagree; re-run kronikol history record for this run.");
                return 1;
            }

            if (options.Count)
            {
                writer.Count(entry.Verdicts.Count);
                return 0;
            }

            WriteScenario(writer, reading, one, entry);
            var callLines = options.Calls ? ReportHistory.CallsOf(reading, one) : null;
            if (options.Calls)
                WriteCalls(writer, callLines);
            if (verdicts.Compare is { } compared && compared.At(one.Ordinal, one.StableId) is { } other)
            {
                writer.Line();
                writer.Line($"on {compared.Stream}: {HistoryVerdictNames.Name(other.Primary)} — {QueryWriter.Flat(other.Evidence)} · {other.Series}");
            }
            if (ledgerOnly)
                writer.Line(ledgerOnlyLine);
            writer.Data("history", ReportHistory.RunLevel(reading, []));
            writer.Item(ReportHistory.Row(one, entry, detailed: true, calls: options.Calls, callLines: callLines));
            writer.Footer($"{one.Address} · {verdicts.RunsRecorded} earlier run(s) on {verdicts.Stream} · next: history{(ledgerOnly ? $" {reading.RunArgs}" : " · failures")}");
            return 0;
        }

        // ── The run ────────────────────────────────────────
        var filtered = ReportHistory.Filter(reading.Subjects, verdicts, options);
        var misses = filtered.Count == 0 ? ReportHistory.NearMisses(reading, options) : [];
        var outside = verdicts.FailingOutside.Count > 0 && (!ReportHistory.AnyFilter(options) || options.Failing || options.Regressed)
            ? verdicts.FailingOutside
            : [];
        if (options.Count)
        {
            writer.Count(filtered.Count);
            // One bare number is the contract; what the number does not say goes beside it, not into it.
            foreach (var hint in ReportHistory.HintLines(reading, misses, outside))
                note(hint);
            return 0;
        }

        // The run's tests, as the partial check counts them: a scenario that is not a test is none a filter answers for.
        var scenarioCount = verdicts.Scenarios.Count(s => s.Current != HistoryFormat.NotATest);
        writer.Line($"history: {HistorySummary.Line(verdicts)}");
        // The projects of a merged report, each as its own report says it, and what is true of one's run alone said of that one.
        foreach (var suite in verdicts.BySuite)
            writer.Line($"  {HistorySuites.Name(suite.Suite)}: {HistorySummary.Line(suite)}");
        writer.Line($"ledger: {reading.LedgerPath} · stream {verdicts.Stream} · run {verdicts.RunId}");
        foreach (var suite in verdicts.BySuite)
        {
            var name = HistorySuites.Name(suite.Suite);
            if (suite.Partial)
                writer.Line($"{name}: this run is partial: {Tests(suite)}{(suite.PreviousFullCount is { } whole ? $", the last full run had {whole}" : "")} — a filter answers for what ran of it only");
            if (HistorySummary.Degraded(suite.Runs[^1]) is { } slow)
                writer.Line($"{name}: {slow}, so none of its scenarios is read slower in this run");
        }
        // Its own line: `· partial` at the end of the line above had the weight of the stream name, and
        // what it means - every filter below answers for this roster only - is the thing #84 missed.
        if (verdicts.Partial && verdicts.BySuite.Count == 0)
        {
            var these = scenarioCount == 1 ? "this one" : $"these {scenarioCount}";
            writer.Line(verdicts.PreviousFullCount is { } full
                ? $"this run is partial: {scenarioCount} scenario{(scenarioCount == 1 ? "" : "s")}, the last full run had {full} — a filter answers for {these} only"
                : $"this run is partial: {scenarioCount} scenario{(scenarioCount == 1 ? "" : "s")} — a filter answers for {these} only");
        }
        if (ledgerOnly)
            writer.Line(ledgerOnlyLine);
        // The run's label speaks once, here: in a contended run a third of the rows would carry a note.
        if (HistorySummary.Degraded(verdicts.Runs[^1]) is { } degraded)
            writer.Line($"{degraded}, so no scenario is read slower in this run");
        if (verdicts.ColdStart && verdicts.BySuite.Count == 0)
            writer.Line(verdicts.ColdStartMessage!);
        if (verdicts.Compare is { } compare)
            writer.Line($"on {compare.Stream}: {HistorySummary.Line(compare)}");
        writer.Line();

        var absentNoted = false;
        var forOne = ledgerOnly ? $"{reading.RunArgs} --sid <id>" : "s3";
        if (filtered.Count == 0)
        {
            // Said outright rather than through the pager, whose empty page reads "nothing at --offset 0".
            writer.Note($"{ReportHistory.EmptyNote(reading, options)} · {scenarioCount} scenarios read against {HistorySuites.Against(verdicts, "earlier run(s)")}");
        }
        else
        writer.Page(filtered, options.Offset, options.PageSize(50, writer, "scenarios"), "scenarios", pair =>
        {
            var (scenario, entry) = pair;
            writer.Line($"{scenario.Address}  {scenario.FeatureName} › {scenario.Name}{scenario.InSuite}");
            // A list cuts, and says so: the footer names the view that prints this row's evidence whole.
            var cutBefore = writer.HasCut;
            writer.Line($"  {HistoryVerdictNames.Name(entry.Primary),-18} {entry.Series,-10} {writer.Cut(entry.Evidence, 180)}");
            if (!cutBefore && writer.HasCut)
                writer.CutNotice($"… marks cut text — history {reading.Next(scenario)} prints it whole");
            if (entry.Verdicts.Count > 1)
                writer.Line($"  also: {string.Join(", ", entry.Verdicts.Where(v => v != entry.Primary).OrderBy(HistoryAnalyzer.Precedence).Select(HistoryVerdictNames.Name))}");
        }, options.RerunArgs(), pair => ReportHistory.Row(pair.Scenario, pair.Entry, detailed: false),
            whenComplete: $"{filtered.Count} scenario(s) with a verdict{ReportHistory.FilterLabel(options)} · history {forOne} for one in full");

        foreach (var hint in ReportHistory.HintLines(reading, misses, outside))
            writer.Note(hint);

        if (!ReportHistory.AnyFilter(options))
        {
            if (verdicts.Absent.Count > 0)
            {
                writer.Line();
                // Each suite's last full run is its own, so a report of several has no one run to name.
                writer.Line(verdicts.BySuite.Count == 0 ? $"absent — in {verdicts.Absent[0].LastRunId} and not in this run:" : "absent — in its suite's last full run and not in this run:");
                foreach (var absent in verdicts.Absent.Take(20))
                    writer.Line($"  sid:{absent.StableId}  {absent.Feature} › {absent.Name}{(absent.SuiteShown is { } its ? $"  [{its}]" : "")}");
                if (verdicts.Absent.Count > 20)
                    writer.Line($"  … and {verdicts.Absent.Count - 20} more");
                absentNoted = true;
            }

            if (verdicts.NewDependencies.Count > 0)
            {
                if (!absentNoted) writer.Line();
                if (verdicts.BySuite.Count == 0)
                    writer.Line($"new dependencies this run: {string.Join(", ", verdicts.NewDependencies)}");
                foreach (var suite in verdicts.BySuite.Where(s => s.NewDependencies.Count > 0))
                    writer.Line($"new dependencies this run, {HistorySuites.Name(suite.Suite)}: {string.Join(", ", suite.NewDependencies)}");
            }
        }

        writer.Data("history", ReportHistory.RunLevel(reading, misses));
        return 0;

        // The run's tests, as the line for a run of one suite counts them.
        static string Tests(HistoryVerdicts of) => of.Scenarios.Count(s => s.Current != HistoryFormat.NotATest) is var tests && tests == 1 ? "1 scenario" : $"{tests} scenarios";
    }

    /// <summary>
    /// What the templater made of the scenario's calls in this run. A wrong <c>{id}</c> is silent - two
    /// routes collapse into one line and a real change disappears - so the lines are there to be read.
    /// </summary>
    private static void WriteCalls(QueryWriter writer, IReadOnlyList<string>? calls)
    {
        writer.Line();
        if (calls is null)
        {
            writer.Line($"no call list for this run: it needs the {HistoryFormat.FragmentFileName} the run wrote beside the report (3.17.0 or later, HistoryShapes on)");
            return;
        }

        writer.Line($"distinct calls, as templated ({calls.Count}):");
        foreach (var call in calls)
            writer.Line($"  {InteractionShape.Shown(call)}");
    }

    /// <summary>How many of a scenario's runs <c>history sN</c> lists, the last; <c>--json</c> carries every one.</summary>
    private const int MaxRunsListed = 15;

    private static void WriteScenario(QueryWriter writer, HistoryReading reading, HistorySubject scenario, ScenarioHistory entry)
    {
        var verdicts = reading.Verdicts;
        writer.Line(scenario.Address.StartsWith("sid:", StringComparison.Ordinal)
            ? $"{scenario.Address}  {scenario.FeatureName} › {scenario.Name}"
            : $"{scenario.Address}  {scenario.FeatureName} › {scenario.Name}{scenario.InSuite}  sid:{scenario.StableId}");
        writer.Line($"verdict: {entry.VerdictNames}");
        // Nothing in this view is cut (#82): it is at most fifteen rows of strings the ledger has already
        // capped, and the characters a cut removes are the ones that say what failed.
        writer.Line($"evidence: {QueryWriter.Flat(entry.Evidence)}");
        // The episode count sits beside the flips because `flips 2 · flip rate 0.50` alone is what made a
        // one-off read as flaky (#84): two flips is one break and one fix.
        writer.Line($"runs seen: {entry.RunsSeen} · verdicts: {entry.RealVerdicts} · failed {entry.Failures}{(entry.FailuresInDegradedRuns > 0 ? $" ({entry.FailuresInDegradedRuns} in a degraded run)" : "")} · flips {entry.Flips} · failing episodes {entry.FailingEpisodes} · flip rate {entry.FlipRate.ToString("0.00", CultureInfo.InvariantCulture)} · fail rate {entry.FailRate.ToString("0.00", CultureInfo.InvariantCulture)}"
                    + (entry.LastFailedRunsAgo is { } ago ? $" · last failed {ago} run(s) ago" : ""));
        if (entry.FailingSince is { } since)
            writer.Line($"failing since: {since.RunId}{(since.Commit is { } commit ? $" ({(commit.Length > 7 ? commit[..7] : commit)})" : "")} · {since.Runs} run(s)");
        if (entry.DurationMs is { } duration)
            // The bar is scaled to this run's speed, so it can stand over every raw reading under it: the
            // label says so. For a partial run nothing is scaled, and the label says that instead.
            writer.Line($"duration: {duration} ms" + (entry.DurationP95 is not { } p95 ? ""
                : entry.DurationP95IsRaw ? $" · p95 of earlier full runs {p95} ms (this run is partial, so nothing is scaled to its speed)"
                : $" · p95 of earlier full runs, at this run's speed {p95} ms"));
        if (entry.Calls is { } calls)
            writer.Line($"calls: {calls}" + (entry.PreviousCalls is { } previous && previous != calls ? $" (was {previous})" : "")
                        + (entry.PreviousShapeSet is { } shape && entry.ShapeSet is { } now && !string.Equals(shape, now, StringComparison.Ordinal) ? " · set of calls changed since the previous run" : ""));
        // The evidence names three of each and says "and N more"; the rest were only in --json.
        foreach (var call in entry.NewCalls)
            writer.Line($"  new:  {InteractionShape.Shown(call)}");
        foreach (var call in entry.GoneCalls)
            writer.Line($"  gone: {InteractionShape.Shown(call)}");
        if (entry.Quarantine is { } quarantine)
            writer.Line($"quarantined: {QueryWriter.Flat(quarantine.Reason)}"
                        + (quarantine.AddedBy is { } by ? $" · by {by}" : "")
                        + $" · since {quarantine.AddedOn.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}"
                        + (quarantine.Until is { } until ? $" · until {until.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}" : ""));
        writer.Line($"stream: {verdicts.Stream} · {verdicts.RunsRecorded} earlier run(s) in the window");
        writer.Line("last runs, oldest first (this run last):");
        // The last fifteen are listed and the earlier ones counted, which they were not (#161, plans/LIST_CAPS_PLAN.md R2):
        // the line above counts the stream's runs, not this scenario's. --json carries every one.
        if (entry.Points.Count > MaxRunsListed)
            writer.Line($"  … {(entry.Points.Count - MaxRunsListed).ToString(CultureInfo.InvariantCulture)} earlier run(s) not listed: history {scenario.Address} --json");
        var runs = verdicts.Runs.ToDictionary(r => r.RunId, StringComparer.Ordinal);
        foreach (var point in entry.Points.TakeLast(MaxRunsListed))
        {
            writer.Line($"  {point.Result}  {point.RunId,-24} {point.At.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture)}"
                        + (point.Commit is { } c ? $"  {(c.Length > 7 ? c[..7] : c)}" : "")
                        // The reading over the scenario's usual is a fact, not a cause: a failing test is usually
                        // slow because it failed. Only the run's own label says anything about the machine.
                        + (point.DurationMs is { } ms ? $"  {ms} ms" + (point.OverUsual ? $" ({HistorySummary.Times(point.TimesUsual!.Value)} usual)" : "") : "")
                        + (point.Partial ? "  (partial)" : "")
                        + (point.RunDegraded && runs.TryGetValue(point.RunId, out var degradedRun) && HistorySummary.Degraded(degradedRun) is { } label ? $"  [run {label}]" : "")
                        + (point.Attempt is { } attempt && attempt > 1 ? $"  attempt {attempt}" : ""));
            // Under the row and whole. At the end of the row it was cut at 80 characters, which for an
            // assertion is "expected X" without "but found Y".
            if (point.Error is not { } e)
                continue;
            // An error on a pass is an earlier attempt's (a retry overlaid on its run): said so, because a
            // message under a `P` row reads as a pass that failed.
            writer.Line($"       {(point.Result == HistoryFormat.Passed ? "an earlier attempt failed: " : "")}{QueryWriter.Flat(e)}");
            // The ledger keeps the first line of a message, up to 199 characters: text that ends in ITS
            // ellipsis is not cut by this view, and the rest is not in the ledger at all. An ellipsis always
            // has an address, so the row says where the rest of THIS run's message is - or that it is gone.
            if (e.Length >= HistoryFormat.ErrorKeyLimit - 1 && e.EndsWith('…'))
                writer.Line("       … first line only — " + ReportHistory.WholeMessagePointer(reading, point.RunId));
        }
    }
}

/// <summary>The report-side half of history: the run a report describes, and the ledger it belongs to.</summary>
internal static class ReportHistory
{
    /// <summary>
    /// The ledger for a report, the tool's way: <c>--history</c>, then <c>$KRONIKOL_HISTORY</c>, then the
    /// nearest marker above the report's own directory, then above the working directory.
    /// </summary>
    public static HistoryLocation Locate(string? explicitPath, string reportDirectory, Func<string, string?> getEnv, string? workingDirectory = null) =>
        HistoryPathResolver.Resolve(explicitPath, workingDirectory ?? Directory.GetCurrentDirectory(), getEnv, reportDirectory);

    /// <summary>
    /// The verdicts for a report when a ledger resolves without being asked for, and null — silently —
    /// when nothing does. What <c>failures</c> uses for its <c>history:</c> line: a verb that never
    /// mentioned history must not start failing over it.
    /// </summary>
    public static HistoryVerdicts? TryVerdictsSilently(ReportIndex index, Func<string, string?> getEnv, string? workingDirectory = null)
    {
        try
        {
            var location = Locate(null, index.Directory, getEnv, workingDirectory);
            if (location.Path is not { } path || !File.Exists(path))
                return null;
            var read = HistoryLedgerReader.Read(path, ReadWindow(new HistoryAnalysisOptions().Window, index), new HistoryLockBudget(Attempts: 20, MaxDelayMilliseconds: 10));
            if (read.Outcome != HistoryReadOutcome.Read || read.Ledger is not { } ledger || ledger.IsEmpty)
                return null;
            if (!TryBuildEach(index, null, TextWriter.Null, out var runs))
                return null;
            HistoryQuarantineList? quarantine = null;
            try { quarantine = HistoryQuarantineList.Load(HistoryQuarantineList.PathBeside(path)); } catch (Exception e) when (IsBenign(e)) { }
            var aliases = HistoryAliases.Beside(path);
            // A pull request build reads against the branch it targets, as the run itself did.
            return HistorySuites.Analyse(ledger, InLedger(ledger, runs, aliases), new HistoryAnalysisOptions { Branch = CiMetadataDetector.PullRequestTarget(getEnv) }, quarantine, aliases);
        }
        catch (Exception exception) when (IsBenign(exception))
        {
            return null;
        }
    }

    private static bool IsBenign(Exception exception) =>
        exception is IOException or UnauthorizedAccessException or FormatException or System.Text.Json.JsonException or ArgumentException;

    public static HistoryQuarantineList? LoadQuarantine(string ledgerPath, QueryWriter writer)
    {
        try
        {
            return HistoryQuarantineList.Load(HistoryQuarantineList.PathBeside(ledgerPath));
        }
        catch (Exception exception) when (IsBenign(exception))
        {
            writer.Note($"! the quarantine list beside the ledger could not be read and was ignored: {QueryWriter.OneLine(exception.Message, 120)}");
            return null;
        }
    }

    public static HistoryAliases? LoadAliases(string ledgerPath, QueryWriter writer)
    {
        try
        {
            return HistoryAliases.Load(HistoryAliases.PathBeside(ledgerPath));
        }
        catch (Exception exception) when (IsBenign(exception))
        {
            writer.Note($"! the alias file beside the ledger could not be read and was ignored: {QueryWriter.OneLine(exception.Message, 120)}");
            return null;
        }
    }

    /// <summary>
    /// The runs a report describes, one for each suite it holds: one for a run's own report and a merge of its shards, and one a project
    /// for a merge of several projects' reports (#152), since a ledger keeps a run suite by suite. <paramref name="suite"/> names the one
    /// to read. A report that does not hold it is refused, whether it holds several or one: the runs would be that suite's and the
    /// scenarios another's. A report that names no suite is looked up under the one given.
    /// </summary>
    public static bool TryBuildEach(ReportIndex index, string? suite, TextWriter error, out IReadOnlyList<SuiteRun> runs)
    {
        runs = [];
        var asked = suite is null ? null : HistorySuites.Asked(suite);
        if (suite is not null && (index.SeveralSuites || !string.IsNullOrEmpty(index.Suite)) && !Holds(index, asked, error))
            return false;

        if (!index.SeveralSuites)
        {
            if (!TryBuild(index, asked, error, out HistoryFragment described, out var fromFragment))
                return false;
            runs = [new SuiteRun(described, [.. Enumerable.Range(0, described.Roster.Count)], fromFragment)];
            return true;
        }

        if (!HasStableIds(index, error))
            return false;
        // No fragment is a merged report's: the one a shard left beside it is one suite's, or a part of one's.
        var each = new List<SuiteRun>();
        foreach (var name in suite is null ? index.Suites : [asked])
        {
            var its = index.Scenarios.Where(s => string.Equals(s.Suite, name, StringComparison.Ordinal)).ToList();
            each.Add(new SuiteRun(Rebuilt(index, its, name), [.. its.Select(s => s.Ordinal)]));
        }
        runs = each;
        return true;
    }

    /// <summary>Whether a report holds a suite's scenarios; refused, naming those it does hold, where not.</summary>
    public static bool Holds(ReportIndex index, string? suite, TextWriter error)
    {
        if (index.Suites.Contains(suite, StringComparer.Ordinal))
            return true;
        QueryCommand.Refuse(error, RefusalKinds.NotFound, $"No suite {HistorySuites.Name(suite)} in {Path.GetFileName(index.Path)}. It holds: {string.Join(", ", index.Suites.Select(HistorySuites.Name))}.");
        return false;
    }

    /// <summary>Each run as the ledger holds it (<see cref="FindInLedger"/>), bridged to the patterns its suite's lines were recorded under.</summary>
    public static IReadOnlyList<SuiteRun> InLedger(HistoryLedger ledger, IReadOnlyList<SuiteRun> runs, HistoryAliases? aliases) => [.. runs.Select(each =>
    {
        var (run, shapes, hasCalls) = (each.Run, each.Shapes, each.HasCalls);
        FindInLedger(ledger, each.Roster, ref run, ref shapes, ref hasCalls);
        return each with { Fragment = each.Fragment with { Run = Bridged(run, each.Roster, each.Fragment.RawCalls, ledger, aliases), Shapes = shapes }, HasCalls = hasCalls };
    })];

    /// <summary>What a line that says behaviour verdicts are off adds: nothing where no run has its calls, the suites where some do; null where all do.</summary>
    public static string? WithoutCalls(IReadOnlyList<SuiteRun> runs)
    {
        var without = runs.Where(run => !run.HasCalls).ToList();
        return without.Count == 0 ? null : without.Count == runs.Count ? "" : " for " + string.Join(", ", without.Select(run => HistorySuites.Name(run.Run.Suite)));
    }

    private static bool HasStableIds(ReportIndex index, TextWriter error)
    {
        if (!index.Scenarios.Exists(s => string.IsNullOrEmpty(s.StableId)))
            return true;
        QueryCommand.Refuse(error, RefusalKinds.Unsupported, $"{Path.GetFileName(index.Path)} carries no stableIds (written before 3.0.47): history is keyed on them. Re-run the suite on a current Kronikol.");
        return false;
    }

    /// <summary>
    /// The run a report describes, as a roster and a run line. The <c>History.run.json</c> beside the
    /// report is preferred when it is this run's (<see cref="IsFragmentOf"/>) — it is the run's own line, fingerprints
    /// included — and the report is read directly otherwise, which yields results, attempts, durations
    /// and errors but no fingerprints, so behaviour verdicts are then off.
    /// </summary>
    public static bool TryBuild(ReportIndex index, string? suiteOverride, TextWriter error, out HistoryRoster roster, out HistoryRun run, out bool fromFragment)
        => TryBuild(index, suiteOverride, error, out roster, out run, out fromFragment, out _);

    /// <summary>
    /// The run and roster for a report: from the fragment beside it when that is this run's, else rebuilt from
    /// the report itself. <paramref name="shapes"/> is the run's distinct calls, when the fragment carried them;
    /// null when the run was rebuilt from the report.
    /// </summary>
    public static bool TryBuild(ReportIndex index, string? suiteOverride, TextWriter error, out HistoryRoster roster, out HistoryRun run, out bool fromFragment, out HistoryShapes? shapes)
        => TryBuild(index, suiteOverride, error, out roster, out run, out fromFragment, out shapes, out _);

    /// <summary>
    /// <see cref="TryBuild(ReportIndex, string?, TextWriter, out HistoryRoster, out HistoryRun, out bool, out HistoryShapes?)"/>
    /// with the fragment's raw calls (#192 R1, Q18), which <see cref="Bridged"/> bridges the ledger's earlier
    /// patterns from; null for a run rebuilt from the report, or a fragment from before R1.
    /// </summary>
    public static bool TryBuild(ReportIndex index, string? suiteOverride, TextWriter error, out HistoryRoster roster, out HistoryRun run, out bool fromFragment,
        out HistoryShapes? shapes, out HistoryRawCalls? rawCalls)
    {
        var built = TryBuild(index, suiteOverride, error, out HistoryFragment described, out fromFragment);
        (roster, run, shapes, rawCalls) = (described?.Roster!, described?.Run!, described?.Shapes, described?.RawCalls);
        return built;
    }

    /// <summary>
    /// The same as a fragment: the one beside the report, with the ids and the Kronikol its run goes by, or what the report says put as one.
    /// </summary>
    public static bool TryBuild(ReportIndex index, string? suiteOverride, TextWriter error, out HistoryFragment described, out bool fromFragment)
    {
        described = null!;
        fromFragment = false;

        if (!HasStableIds(index, error))
            return false;

        var ids = index.Scenarios.Select(s => s.StableId).ToArray();
        var suite = suiteOverride ?? index.Suite;

        var fragmentPath = Path.Combine(index.Directory, HistoryFormat.FragmentFileName);
        if (File.Exists(fragmentPath))
        {
            try
            {
                var fragment = HistoryFragment.Read(fragmentPath);
                if (fragment.Roster.Ids.SequenceEqual(ids, StringComparer.Ordinal)
                    && (suiteOverride is null || string.Equals(fragment.Run.Suite, suiteOverride, StringComparison.Ordinal))
                    && IsFragmentOf(fragment, index))
                {
                    // A merged report of several runs beside the fragment of one of them is still all of them.
                    var own = index.RunIds.Count > 0
                        ? fragment.Run with { Id = index.RunIds[^1], Ids = index.RunIds, CiId = HistoryRunBuilder.CiRunId(CiOf(index)) }
                        : fragment.Run with { Ids = [fragment.Run.Id], CiId = HistoryRunBuilder.CiRunId(CiOf(index)) };
                    // A line names the Kronikol that recorded it, which a fragment from before #192 R1 says of itself alone.
                    if (own.Generator is null && fragment.Generator is { Length: > 0 } wrote)
                        own = own with { Generator = wrote };
                    described = fragment with { Run = own };
                    fromFragment = true;
                    return true;
                }
            }
            catch (Exception exception) when (IsBenign(exception))
            {
                // Not this run's fragment, or not a fragment: the report itself is read instead.
            }
        }

        described = Rebuilt(index, index.Scenarios, suite);
        return true;
    }

    /// <summary>
    /// What a report says of the run it is, or, where it holds several suites, of the runs one of them is from (#152): the ids it is recorded
    /// under, its CI run, and when it began and ended.
    /// </summary>
    public static (IReadOnlyList<string> Ids, CiMetadata? Ci, DateTimeOffset? Started, DateTimeOffset? Ended) RunOf(ReportIndex index, string? suite) =>
        !index.SeveralSuites ? (index.RunIds, CiOf(index), index.Started, index.Ended)
            : index.SuiteParts.Find(part => string.Equals(part.Suite, suite, StringComparison.Ordinal)) is { } its ? (its.RunIds, CiOf(its.Ci.GetValueOrDefault), its.Started, its.Ended)
            // One that has no part, in a file somebody edited, does not say its run: the root's ids are other suites' as well.
            : ([], null, index.Started, index.Ended);

    /// <summary>The run of <paramref name="scenarios"/>, the report's or one suite's of them, worked out from the report itself.</summary>
    private static HistoryFragment Rebuilt(ReportIndex index, IReadOnlyList<ScenarioEntry> scenarios, string? suite)
    {
        var entries = scenarios.Select(s => new HistoryRosterEntry(s.StableId, s.Name, s.FeatureName,
            string.IsNullOrEmpty(s.SourceFile) ? null : s.SourceLine is { } line ? $"{s.SourceFile}:{line.ToString(CultureInfo.InvariantCulture)}" : s.SourceFile)).ToArray();
        var roster = HistoryRoster.Create(suite, entries);

        var results = new char[entries.Length];
        var attempts = new char[entries.Length];
        var durations = new int?[entries.Length];
        var errors = new string?[entries.Length];
        var errorText = new Dictionary<string, string>(StringComparer.Ordinal);
        var errorKeys = new Dictionary<string, string>(StringComparer.Ordinal);
        var deps = new SortedSet<string>(StringComparer.Ordinal);

        for (var i = 0; i < scenarios.Count; i++)
        {
            var scenario = scenarios[i];
            results[i] = ResultOf(scenario);
            attempts[i] = HistoryFormat.AttemptChar(scenario.Attempt);
            // As the run itself rounds it: half a millisecond in seconds is not quite that, and by its times a process is known (#231).
            durations[i] = scenario.DurationSeconds > 0 ? HistoryRunBuilder.Milliseconds(TimeSpan.FromTicks((long)Math.Round(scenario.DurationSeconds * TimeSpan.TicksPerSecond))) : null;
            if (results[i] == HistoryFormat.Failed)
            {
                var text = FailureText.Truncate(FailureText.ClusterKey(scenario.ErrorMessage), HistoryFormat.ErrorKeyLimit - 1);
                if (!errorKeys.TryGetValue(text, out var key))
                {
                    key = "e" + (errorKeys.Count + 1).ToString(CultureInfo.InvariantCulture);
                    errorKeys[text] = key;
                    errorText[key] = text;
                }
                errors[i] = key;
            }
            foreach (var interaction in scenario.Interactions)
                if (interaction.Type == "Request" && !string.IsNullOrEmpty(interaction.CallerName) && !string.IsNullOrEmpty(interaction.ServiceName))
                    deps.Add(interaction.CallerName + ">" + interaction.ServiceName);
        }

        var (ids, ci, _, ended) = RunOf(index, suite);
        var at = ended ?? DateTimeOffset.UtcNow;
        var part = index.SeveralSuites ? index.SuiteParts.Find(part => string.Equals(part.Suite, suite, StringComparison.Ordinal)) : null;
        return new HistoryFragment(HistoryFormat.Version, roster, new HistoryRun
        {
            // The report says which run it is, or which ones a merge put together (#230). One an older Kronikol wrote does not, and
            // then the id its CI variables give is the best guess there is until the ledger is looked in (FindInLedger).
            Id = ids.Count > 0 ? ids[^1] : HistoryRunBuilder.RunId(ci, at),
            Ids = ids.Count > 0 ? ids : null,
            CiId = HistoryRunBuilder.CiRunId(ci),
            Suite = suite,
            // Its own part's: by the version of another project's report, a project's on an earlier package read as one this version found none for (#194).
            Generator = part?.KronikolVersion ?? index.KronikolVersion,
            Aliases = EarlierIds(index, scenarios, suite),
            Partial = index.LacksSomeOf(suite) ? true : null,
            At = at,
            Branch = ci?.Branch,
            Commit = ci?.CommitSha,
            Provider = ci is { Provider: not CiEnvironment.None } ? ci.Provider.ToString() : null,
            Url = ci?.PipelineUrl,
            Shards = 1,
            RosterHash = roster.Hash,
            Results = new string(results),
            Attempts = new string(attempts),
            Durations = durations,
            Calls = null,
            ShapeSet = null,
            ShapeOrdered = null,
            Errors = errors,
            ErrorText = errorText,
            Deps = deps.ToArray(),
            ServiceId = index.ServiceId
        })
        {
            Host = HistoryHost.Of(index.EnvironmentOs, index.EnvironmentRuntime),
            // A line has one word for a test that never ended, and the process is known by what its report has it as (#231).
            ResultsHash = ProcessMark.HashOf(scenarios.Where(s => !s.NotATest).Select(s => (s.StableId, s.Failed))),
            TestKeys = [.. scenarios.Select(s => RunProcesses.TestKey(s.Id))]
        };
    }

    /// <summary>
    /// The ids the scenarios of one of a report's suites had while no release found it, to the ones they have, which the run's fragment has as its
    /// aliases (<see cref="HistoryRun.Aliases"/>); null where the report does not say that none did (<see cref="ReportIndex.SuiteFoundSince"/>, #194).
    /// A scenario whose own id does not come out of what the file says of it is left out: the other would be no better than a guess.
    /// </summary>
    private static IReadOnlyDictionary<string, string>? EarlierIds(ReportIndex index, IReadOnlyList<ScenarioEntry> scenarios, string? suite)
    {
        if (suite is null || (!index.SeveralSuites ? index.SuiteFoundSince : index.SuiteParts.Find(part => string.Equals(part.Suite, suite, StringComparison.Ordinal))?.FoundSince) is null)
            return null;
        var ids = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var scenario in scenarios.Where(s => string.Equals(s.StableIdUnder(suite), s.StableId, StringComparison.Ordinal)))
            ids[scenario.StableIdUnder(null)] = scenario.StableId;
        return ids.Count > 0 ? ids : null;
    }

    /// <summary>
    /// <paramref name="run"/> bridged to the consumer's earlier patterns the lines of its suite in <paramref name="ledger"/>, those its project
    /// recorded without one among them (#194), were fingerprinted under, from the fragment's raw calls: a run that only wrote its fragment
    /// could not know them (#192 R1, Q18). The run as it is without raw calls, which one that read its ledger has no need of.
    /// </summary>
    public static HistoryRun Bridged(HistoryRun run, HistoryRoster roster, HistoryRawCalls? rawCalls, HistoryLedger ledger, HistoryAliases? aliases) =>
        rawCalls is null ? run : HistoryBridges.WithRules(run, rawCalls, ledger.For(run, roster, aliases).RulesOf(run.Suite));

    /// <summary>
    /// How many of a suite's newest runs a read of the ledger keeps for a report: the window, and the lines the report is itself, so the
    /// analysis finds every run it compares in what was read. 0, every run, stays every run.
    /// </summary>
    public static int ReadWindow(int window, ReportIndex index) => ReadWindow(window, index.RunIds.Count);

    /// <inheritdoc cref="ReadWindow(int, ReportIndex)"/>
    public static int ReadWindow(int window, int ownLines) => window <= 0 ? 0 : window + Math.Max(1, ownLines);

    /// <summary>
    /// Whether the fragment beside a report is that report's run (#230): the id is one the report says, or, for a report that does not
    /// say, the one its CI variables give, or else the two ended in one second, which a run writes into both; and the results are the
    /// report's. A run that writes no fragment leaves the one before it where the runs are not kept, and a run whose data file could
    /// not be written leaves the report before it, and the one was then read as the other.
    /// </summary>
    private static bool IsFragmentOf(HistoryFragment fragment, ReportIndex index)
    {
        var run = fragment.Run;
        var named = index.RunIds.Count > 0
            ? index.RunIds.Contains(run.Id, StringComparer.Ordinal)
            : string.Equals(run.Id, HistoryRunBuilder.CiRunId(CiOf(index)), StringComparison.Ordinal)
              || index.Ended is not { } end
              || run.At.ToUnixTimeSeconds() == end.ToUnixTimeSeconds();
        if (!named)
            return false;
        for (var i = 0; i < index.Scenarios.Count; i++)
            if (!Agree(run.ResultAt(i), ResultOf(index.Scenarios[i])))
                return false;
        return true;
    }

    /// <summary>A scenario's result as a history line records it, read back from a report.</summary>
    private static char ResultOf(ScenarioEntry scenario) =>
        // A scenario that is not a test is N, as the run's own fragment records it: rebuilt from a file without the
        // flag, an ingest's fold scenario was imported as a pass (plans/RUN_WINDOW_PLAN.md R1).
        scenario.NotATest ? HistoryFormat.NotATest
            // Nor is a default a verdict: the run's line has it as unknown (plans/MERGE_AS_ONE_RUN_PLAN.md 7).
            : scenario.ResultDefaulted ? HistoryFormat.Unknown
            : Enum.TryParse<ExecutionResult>(scenario.Result, ignoreCase: true, out var parsed) ? HistoryFormat.ResultChar(parsed) : HistoryFormat.Unknown;

    /// <summary>
    /// Whether what a run recorded of a scenario and what its report says of it can be one result. A line says of a result that it was
    /// defaulted, or was no test's, where the report gives the result it was given (and until 5.2.6 a pass to what is not a test).
    /// </summary>
    private static bool Agree(char recorded, char reported) =>
        recorded == reported || SaysNoVerdict(recorded) || reported == HistoryFormat.Unknown;

    private static bool SaysNoVerdict(char recorded) => recorded is HistoryFormat.Unknown or HistoryFormat.NotATest;

    /// <summary>
    /// The run a report describes, as the ledger holds it: under the ids it is recorded under (<see cref="FoundIn"/>), and by its own
    /// line where that holds what the report does. That is the better reading of a report with no fragment: it is the run's own,
    /// fingerprints included, so behaviour verdicts come back with it. Otherwise only its place is taken: the line of a fold holds more
    /// than a shard's report, and a merge of a re-run's shards with those it did not run again has results no one line has.
    /// </summary>
    public static void FindInLedger(HistoryLedger ledger, HistoryRoster roster, ref HistoryRun run, ref HistoryShapes? shapes, ref bool fromFragment)
    {
        run = FoundIn(ledger, roster, run);
        if (fromFragment || ledger.RunOf(run.Suite, run.Id) is not { } line || InTheReportsPlace(ledger, line, roster, run) is not { } own)
            return;
        run = own with { Ids = run.Ids };
        shapes = own.ShapesHash is { } hash ? ledger.Shapes(hash) : null;
        fromFragment = own.ShapeSet is not null;
    }

    /// <summary>
    /// The run under the ids the ledger holds it under: the one rule every reader finds a report's own lines by (#230,
    /// plans/RUN_IDENTITY_PLAN.md 5.3). The ids a report says, or its fragment, are believed where a line has one of them. A report that
    /// does not say goes by the id its CI variables give and by every line that holds what it holds (<see cref="Holds"/>): both, since an
    /// import by an older tool can have left the run in the ledger under each, and by the first of them, where it was recorded. So does
    /// one whose ids no line has, which was imported under an id given to it. The run as it was given where no line is its own.
    /// </summary>
    public static HistoryRun FoundIn(HistoryLedger ledger, HistoryRoster roster, HistoryRun run)
    {
        var recorded = ledger.Records(run);
        // Two frameworks' runs off CI can end in one second with the same results, so a local id that has a line is all there is to know.
        if (recorded && run.Ids is not null && run.Ids.Any(IsLocal))
            return run;

        var own = ledger.EndedInTheSecondOf(run.Suite, run.At).Where(line => Holds(ledger, line, roster, run)).Select(line => line.Id).ToList();
        if (recorded && run.Ids is not null)
        {
            // Its own line is known. Another, under an id a tool made for it or its CI variables give, is what an import that did not know
            // its own left beside it.
            var minted = own.Where(id => (IsLocal(id) || id == run.CiId) && !run.IsRecordedAs(id)).ToList();
            return minted.Count == 0 ? run : run with { Ids = [.. run.Ids, .. minted] };
        }
        if (own.Count == 0)
            return run;
        if (recorded)
            own.Add(run.Id);
        return run with
        {
            Id = own.MinBy(id => ledger.PlaceOf(run.Suite, id))!,
            Ids = [.. own.Concat(run.Ids ?? []).Distinct(StringComparer.Ordinal)]
        };
    }

    /// <summary>
    /// Whether a line that ended in the report's second holds what the report does: the same scenarios, each with the same result, in any
    /// order, the rows that share an id taken together, since a fold can put them in another. Never a line under an id that CI gave to
    /// another run: the report's own CI variables give this one's.
    /// </summary>
    private static bool Holds(HistoryLedger ledger, HistoryRun line, HistoryRoster roster, HistoryRun report)
    {
        if (HistoryRunBuilder.IsCiRunId(line.Id) && line.Id != report.CiId || ledger.Roster(line.RosterHash) is not { } theirs || theirs.Count != roster.Count)
            return false;

        var recorded = ResultsById(theirs, line);
        foreach (var (id, reported) in ResultsById(roster, report))
        {
            if (!recorded.TryGetValue(id, out var held) || held.Count != reported.Count)
                return false;
            // Equal results answer each other; what is left has to be a result one side does not give as a verdict.
            foreach (var result in reported.Where(r => r != HistoryFormat.Unknown).ToArray())
                if (held.Remove(result))
                    reported.Remove(result);
            if (held.Count(r => !SaysNoVerdict(r)) > reported.Count(r => r == HistoryFormat.Unknown))
                return false;
        }
        return true;
    }

    private static bool IsLocal(string id) => id.StartsWith("local:", StringComparison.Ordinal);

    /// <summary>
    /// Why a report was read without a fragment, as a banner: there is none beside it, it cannot be read, or it is not this report's
    /// (<see cref="IsFragmentOf"/>), but another run's that shared the folder or a shard's that a merge was written over.
    /// </summary>
    public static string WhyNoFragment(ReportIndex index, string? suiteOverride)
    {
        var path = Path.Combine(index.Directory, HistoryFormat.FragmentFileName);
        if (!File.Exists(path))
            return $"! no {HistoryFormat.FragmentFileName} beside the report";
        try
        {
            return HistoryFragment.Read(path).Run.Suite is var suite && suiteOverride is not null && !string.Equals(suite, HistorySuites.Asked(suiteOverride), StringComparison.Ordinal)
                ? $"! the {HistoryFormat.FragmentFileName} beside the report is of another suite than --suite names"
                : $"! the {HistoryFormat.FragmentFileName} beside the report is not this report's";
        }
        catch (Exception exception) when (IsBenign(exception))
        {
            return $"! the {HistoryFormat.FragmentFileName} beside the report cannot be read";
        }
    }

    private static Dictionary<string, List<char>> ResultsById(HistoryRoster roster, HistoryRun run)
    {
        var results = new Dictionary<string, List<char>>(StringComparer.Ordinal);
        for (var i = 0; i < roster.Count; i++)
        {
            if (!results.TryGetValue(roster.Ids[i], out var list))
                results[roster.Ids[i]] = list = [];
            list.Add(run.ResultAt(i));
        }
        return results;
    }

    /// <summary>
    /// A line with its positions in the report's order, which the line of a folded run does not have (<see cref="HistoryFold.InTheOrderOf"/>),
    /// so that it can be read in the report's place; null where the two do not hold the same scenarios with the same results.
    /// </summary>
    private static HistoryRun? InTheReportsPlace(HistoryLedger ledger, HistoryRun line, HistoryRoster roster, HistoryRun report)
    {
        if (ledger.Roster(line.RosterHash) is not { } theirs || HistoryFold.InTheOrderOf(line, theirs, roster) is not { } ordered)
            return null;
        for (var i = 0; i < roster.Count; i++)
            if (!Agree(ordered.ResultAt(i), report.ResultAt(i)))
                return null;
        return ordered;
    }

    /// <summary>
    /// Where the whole of a message the ledger cut is: the report on top for the run being read from it, the
    /// kept run under <c>runs/</c> when the run is kept there, "not kept" when the directory is known and it
    /// is not, and the condition when no report was given and there is no directory to look in.
    /// </summary>
    public static string WholeMessagePointer(HistoryReading reading, string runId)
    {
        if (reading.ReportsDirectory is not { } directory)
            return $"the whole message is in that run's Failures.md (kronikol query failures <reports-dir> --run {runId}, when the run is retained)";
        if (reading.Source == HistoryReading.FromReport && string.Equals(runId, reading.Verdicts.RunId, StringComparison.Ordinal))
            return $"the whole message is in this run's Failures.md: kronikol query failures {directory}";
        return KeptUnder(directory, runId)
            ? $"the whole message is in that run's Failures.md: kronikol query failures {directory} --run {runId}"
            : $"the whole message was in that run's Failures.md, and run {runId} is not kept under {directory}";
    }

    /// <summary>Whether <paramref name="runId"/> is kept under <paramref name="directory"/>: the run on top (its <c>Run.json</c>) or one under <c>runs/</c>. Manifests are all this reads.</summary>
    public static bool KeptUnder(string directory, string runId) =>
        RunManifest.TryRead(Path.Combine(directory, RunManifest.FileName)) is { } top && string.Equals(top.Run, runId, StringComparison.Ordinal)
        || ReportFolders.RetainedRuns(directory).Any(r => string.Equals(r.Manifest.Run, runId, StringComparison.Ordinal));

    /// <summary>What is kept under <paramref name="directory"/>, for a line that says a run is not: the ids under <c>runs/</c>, or that there are none.</summary>
    public static string KeptRuns(string directory)
    {
        var kept = ReportFolders.RetainedRuns(directory);
        return kept.Count == 0 ? "nothing is kept under runs/" : "kept: " + string.Join(", ", kept.Select(r => r.Manifest.Run));
    }

    private static CiMetadata? CiOf(ReportIndex index) => CiOf(member => member switch
    {
        "provider" => index.CiProvider,
        "buildNumber" => index.CiBuildNumber,
        "branch" => index.CiBranch,
        "commitSha" => index.CiCommitSha,
        "pipelineUrl" => index.CiPipelineUrl,
        "repository" => index.CiRepository,
        "runId" => index.CiRunId,
        _ => index.CiRunAttempt
    });

    /// <summary>The CI run a <c>ciMetadata</c> names, by its members; null off CI.</summary>
    private static CiMetadata? CiOf(Func<string, string?> member) =>
        Enum.TryParse<CiEnvironment>(member("provider"), ignoreCase: true, out var provider) && provider != CiEnvironment.None
            ? new CiMetadata(provider, member("buildNumber"), member("branch"), member("commitSha"), member("pipelineUrl"), member("repository"), member("runId"), member("runAttempt"))
            : null;

    public static bool AnyFilter(QueryOptions options) =>
        options.Flaky || options.New || options.Failing || options.Regressed || options.Changed;

    public static string FilterLabel(QueryOptions options)
    {
        var parts = new List<string>();
        if (options.Regressed) parts.Add("regressed");
        if (options.Flaky) parts.Add("flaky");
        if (options.New) parts.Add("new");
        if (options.Failing) parts.Add("failing");
        if (options.Changed) parts.Add("changed");
        return parts.Count == 0 ? "" : " (" + string.Join(" or ", parts) + ")";
    }

    /// <summary>
    /// The scenarios worth a row: those carrying any verdict but stable when no filter is given, or
    /// those carrying one of the verdicts asked for. Regressions first, then the rest by address.
    /// </summary>
    public static IReadOnlyList<(HistorySubject Scenario, ScenarioHistory Entry)> Filter(IReadOnlyList<HistorySubject> subjects, HistoryVerdicts verdicts, QueryOptions options)
    {
        var rows = new List<(HistorySubject, ScenarioHistory)>();
        foreach (var scenario in subjects)
        {
            if (verdicts.At(scenario.Ordinal, scenario.StableId) is not { } entry)
                continue;
            var wanted = AnyFilter(options)
                ? options.Regressed && entry.Has(HistoryVerdictKind.Broke)
                  || options.Flaky && entry.Has(HistoryVerdictKind.Flaky)
                  || options.New && entry.Has(HistoryVerdictKind.New)
                  || options.Failing && (entry.Has(HistoryVerdictKind.Failing) || entry.Has(HistoryVerdictKind.AlwaysFailing))
                  || options.Changed && (entry.Has(HistoryVerdictKind.BehaviourChanged) || entry.Has(HistoryVerdictKind.Reordered) || entry.Has(HistoryVerdictKind.Slower))
                : entry.Primary != HistoryVerdictKind.Stable;
            if (wanted)
                rows.Add((scenario, entry));
        }

        return rows.OrderBy(r => HistorySummary.Rank(r.Item2)).ThenBy(r => r.Item1.Ordinal).ToArray();
    }

    /// <summary>
    /// The scenario's distinct calls in the run being read, as the templater wrote them; null when the
    /// run's line did not record them. Read from the run itself, or by its fingerprint from the ledger that names the
    /// calls once for every run: the analysis spells out only the call lists a verdict is named from (#91), and this one is
    /// wanted whether or not anything changed.
    /// </summary>
    public static IReadOnlyList<string>? CallsOf(HistoryReading reading, HistorySubject scenario)
    {
        // The scenario's place in the run it is of, whose columns the calls are in.
        if (reading.Runs.FirstOrDefault(run => run.PositionOf(scenario.Ordinal) >= 0) is not { } its)
            return null;
        var position = its.PositionOf(scenario.Ordinal);
        return its.Run.CallSetAt(position) is { } indices && its.Shapes is { } shapes
            ? [.. indices.Select(shapes.At).OfType<string>()]
            : its.Run.ShapeSetAt(position) is { } fingerprint ? reading.Ledger.CallsOf(fingerprint) : null;
    }

    /// <summary>One scenario's row of the <c>--json</c> envelope.</summary>
    public static object Row(HistorySubject scenario, ScenarioHistory entry, bool detailed, bool calls = false, IReadOnlyList<string>? callLines = null)
    {
        var row = new Dictionary<string, object?>
        {
            ["address"] = scenario.Address,
            ["stableId"] = scenario.StableId,
            ["feature"] = scenario.FeatureName,
            ["suite"] = scenario.Suite,
            ["scenario"] = scenario.Name,
            ["result"] = scenario.Result,
            ["primary"] = HistoryVerdictNames.Name(entry.Primary),
            ["verdicts"] = entry.Verdicts.OrderBy(HistoryAnalyzer.Precedence).Select(HistoryVerdictNames.Name).ToArray(),
            ["evidence"] = entry.Evidence,
            ["newCalls"] = entry.NewCalls,
            ["goneCalls"] = entry.GoneCalls,
            ["series"] = entry.Series,
            ["runsSeen"] = entry.RunsSeen,
            ["failRate"] = Math.Round(entry.FailRate, 3),
            ["flipRate"] = Math.Round(entry.FlipRate, 3),
            ["flips"] = entry.Flips,
            ["failingEpisodes"] = entry.FailingEpisodes,
            ["failingSince"] = entry.FailingSince is { } since ? new { runId = since.RunId, at = since.At, commit = since.Commit, runs = since.Runs } : null,
            ["durationMs"] = entry.DurationMs,
            ["durationP95Ms"] = entry.DurationP95,
            ["durationP95IsRaw"] = entry.DurationP95IsRaw,
            ["failuresInDegradedRuns"] = entry.FailuresInDegradedRuns,
            ["quarantine"] = entry.Quarantine is { } q ? new { reason = q.Reason, addedBy = q.AddedBy, addedOn = q.AddedOn.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), until = q.Until?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) } : null
        };
        if (calls)
            row["calls"] = callLines;
        if (detailed)
            row["runs"] = entry.Points.Select(p => new { runId = p.RunId, at = p.At, commit = p.Commit, result = p.Result.ToString(), durationMs = p.DurationMs, timesUsual = p.TimesUsual is { } t ? Math.Round(t, 2) : (double?)null, overUsual = p.OverUsual, partial = p.Partial, runDegraded = p.RunDegraded, attempt = p.Attempt, error = p.Error }).ToArray();
        return row;
    }

    /// <summary>The run-level member of the envelope.</summary>
    public static object RunLevel(HistoryReading reading, IReadOnlyList<NearMiss> misses)
    {
        var verdicts = reading.Verdicts;
        return new
        {
            summary = HistorySummary.Line(verdicts),
            // Where the run being read came from: a report, or - with no report, or with --run naming
            // another run - its own line of the ledger.
            source = reading.Source,
            ledger = reading.LedgerPath,
            ledgerSource = reading.LedgerSource.ToString(),
            // Every suite the run being read is of, one for most reports: what is said of each is its own, where the members beside
            // this one add them up.
            suites = Parts(reading).Select(part => new
            {
                suite = part.Verdicts.Suite,
                summary = HistorySummary.Line(part.Verdicts),
                runId = part.Verdicts.RunId,
                runsRecorded = part.Verdicts.RunsRecorded,
                coldStart = part.Verdicts.ColdStart,
                partial = part.Verdicts.Partial,
                previousFullCount = part.Verdicts.PreviousFullCount,
                pace = PaceOf(part.Verdicts),
                degraded = part.Verdicts.Runs[^1].Degraded,
                behaviourVerdicts = part.Run.HasCalls,
                counts = CountsOf(part.Verdicts),
                absent = AbsentOf(part.Verdicts),
                newDependencies = part.Verdicts.NewDependencies
            }).ToArray(),
            stream = verdicts.Stream,
            runId = verdicts.RunId,
            runsRecorded = verdicts.RunsRecorded,
            minRuns = verdicts.MinRuns,
            coldStart = verdicts.ColdStart,
            partial = verdicts.Partial,
            previousFullCount = verdicts.PreviousFullCount,
            pace = PaceOf(verdicts),
            degraded = verdicts.Runs.Count > 0 && verdicts.Runs[^1].Degraded,
            behaviourVerdicts = reading.BehaviourVerdicts,
            counts = CountsOf(verdicts),
            absent = AbsentOf(verdicts),
            newDependencies = verdicts.NewDependencies,
            nearMisses = misses.Select(m => new { address = m.Subject.Address, stableId = m.Subject.StableId, kind = m.Kind, reason = m.Reason, runId = m.RunId, runsAgo = m.RunsAgo }).ToArray(),
            failingOutside = EachOf(verdicts).SelectMany(of => of.FailingOutside.Select(o => new { stableId = o.StableId, suite = of.Suite, feature = o.Feature, scenario = o.Name, runId = o.RunId, runsAgo = o.RunsAgo })).ToArray(),
            compare = verdicts.Compare is { } c ? new { stream = c.Stream, summary = HistorySummary.Line(c), runsRecorded = c.RunsRecorded } : null
        };

        static double? PaceOf(HistoryVerdicts of) => of.Runs.Count > 0 && of.Runs[^1].Pace is { } pace ? Math.Round(pace, 2) : null;
        static object CountsOf(HistoryVerdicts of) => of.Counts.OrderBy(p => HistoryAnalyzer.Precedence(p.Key)).ToDictionary(p => HistoryVerdictNames.Name(p.Key), p => p.Value);
        static IEnumerable<HistoryVerdicts> EachOf(HistoryVerdicts of) => of.BySuite.Count > 0 ? of.BySuite : [of];
        static object AbsentOf(HistoryVerdicts verdicts) => EachOf(verdicts).SelectMany(of => of.Absent.Select(a => new { stableId = a.StableId, suite = of.Suite, feature = a.Feature, scenario = a.Name, lastRunId = a.LastRunId })).ToArray();
    }

    /// <summary>Each suite's part of a reading, its own verdicts beside the run and the scenarios they are of; the whole where there is one.</summary>
    private static IEnumerable<(HistoryVerdicts Verdicts, SuiteRun Run, IReadOnlyList<HistorySubject> Subjects)> Parts(HistoryReading reading)
    {
        if (reading.Runs.Count == 1)
            return [(reading.Verdicts, reading.Runs[0], reading.Subjects)];
        var subjects = reading.Subjects.ToDictionary(s => s.Ordinal);
        return reading.Runs.Zip(reading.Verdicts.BySuite, (run, verdicts) => (verdicts, run, (IReadOnlyList<HistorySubject>)[.. run.Rows.Select(row => subjects[row])]));
    }

    /// <summary>The analysis options the verb's flags give, the same for a report and for a ledger line.</summary>
    public static HistoryAnalysisOptions AnalysisOptions(QueryOptions options, Func<string, string?> getEnv)
    {
        var analysis = new HistoryAnalysisOptions
        {
            Window = options.HistoryWindowOrDefault,
            // A pull request build reads against the branch it targets, as the run itself did.
            Branch = options.Branch ?? CiMetadataDetector.PullRequestTarget(getEnv),
            CompareBranch = options.CompareBranch
        };
        if (options.MinRuns is { } minRuns)
            analysis = analysis with { MinRuns = minRuns };
        if (options.AlternatingRuns is { } alternatingRuns)
            analysis = analysis with { AlternatingRuns = alternatingRuns };
        if (options.CountRuns is { } countRuns)
            analysis = analysis with { CountRuns = countRuns };
        if (options.DegradedBy is { } degradedBy)
            analysis = analysis with { DegradedBy = degradedBy };
        return analysis;
    }

    /// <summary>Whether <paramref name="wanted"/> is this run's own id, spelled out.</summary>
    public static bool Names(HistoryRun run, string wanted) => string.Equals(run.Id, wanted, StringComparison.Ordinal);

    /// <summary>The two names a run can be asked for by without knowing its id.</summary>
    public const string LastFailedAlias = "last-failed", PreviousAlias = "previous";

    /// <summary>
    /// The run <c>--run</c> names, among the suite's runs (and the stream's, when <paramref name="stream"/>
    /// is given): a whole id, a substring only one id has, or an alias. Null - with the refusal, and the
    /// runs there are, already written - when it names none or more than one, so the refusal is the index.
    /// </summary>
    public static HistoryRun? ResolveRun(HistoryLedger ledger, string? suite, string? stream, string wanted, TextWriter error)
    {
        var runs = ledger.Runs(suite).Where(r => stream is null || string.Equals(r.Stream, stream, StringComparison.Ordinal)).ToList();
        var label = HistorySuites.Name(suite) + (stream is null ? "" : $" on {stream}");

        if (string.Equals(wanted, LastFailedAlias, StringComparison.OrdinalIgnoreCase))
        {
            if (runs.LastOrDefault(r => r.Results.Contains(HistoryFormat.Failed)) is { } failed)
                return failed;
            QueryCommand.Refuse(error, RefusalKinds.NotFound, $"--run {LastFailedAlias}: no run of {label} in the ledger has a failure ({runs.Count} run(s) read).");
            return null;
        }

        if (string.Equals(wanted, PreviousAlias, StringComparison.OrdinalIgnoreCase))
        {
            if (runs.Count >= 2)
                return runs[^2];
            QueryCommand.Refuse(error, RefusalKinds.NotFound, $"--run {PreviousAlias}: the ledger holds {runs.Count} run(s) of {label} — there is no run before the newest.");
            return null;
        }

        if (runs.LastOrDefault(r => string.Equals(r.Id, wanted, StringComparison.Ordinal)) is { } exact)
            return exact;

        var matches = runs.Where(r => r.Id.Contains(wanted, StringComparison.OrdinalIgnoreCase)).ToList();
        if (matches.Count == 1)
            return matches[0];

        QueryCommand.Refuse(error, matches.Count == 0 ? RefusalKinds.NotFound : RefusalKinds.Ambiguous, matches.Count == 0 && ledger.Dropped.Contains(wanted)
            ? $"Run {wanted} was recorded and has left the ledger since, which is held to a size or a window. The newest of the {runs.Count} run(s) of {label} in it:"
            : matches.Count == 0
            ? $"No run matching {wanted} among the {runs.Count} run(s) of {label} in the ledger. The newest:"
            : $"{matches.Count} runs of {label} match {wanted} — name one. The newest:");
        foreach (var run in (matches.Count == 0 ? runs : matches).TakeLast(10).Reverse())
        {
            var failed = run.Results.Count(c => c == HistoryFormat.Failed);
            error.WriteLine($"  {run.Id}  {run.At.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture)}  {run.Stream}  {run.Results.Count(c => c == HistoryFormat.Passed)} passed, {failed} failed{(run.Partial == true ? ", partial" : "")}");
        }
        error.WriteLine($"Aliases: {LastFailedAlias} (the newest run with a failure), {PreviousAlias} (the run before the newest).");
        return null;
    }

    /// <summary>What an empty answer is empty OF: this run, and the verdict asked for - never "nothing failed".</summary>
    public static string EmptyNote(HistoryReading reading, QueryOptions options)
    {
        if (!AnyFilter(options))
            return "no scenario in this run has a verdict other than stable";

        // `failing` is a verdict - failing now AND before - so a scenario that broke in this run fails it
        // and is not in the answer. Only a run with no failure at all may be told nothing is failing.
        var failedNow = reading.Verdicts.Scenarios.Any(s => s.Current == HistoryFormat.Failed);
        var parts = new List<string>();
        if (options.Regressed) parts.Add(failedNow ? "broke in this run (what fails in it was failing already)" : "broke in this run");
        if (options.Flaky) parts.Add("is flaky as of this run");
        if (options.New) parts.Add("is new in this run");
        if (options.Failing) parts.Add(failedNow ? "has been failing since an earlier run (what fails in this one broke in it)" : "is failing in this run");
        if (options.Changed) parts.Add("changed its calls or its duration in this run");
        return "no scenario " + string.Join(", or ", parts);
    }

    /// <summary>
    /// What an empty filter nearly held: a scenario of this run that failed earlier in the window, one that
    /// fails now under another verdict, one that has flipped without being flaky. Newest failure first.
    /// </summary>
    public static IReadOnlyList<NearMiss> NearMisses(HistoryReading reading, QueryOptions options) =>
        [.. Parts(reading).SelectMany(part => NearMisses(part.Verdicts, part.Subjects, reading, options)).OrderBy(m => m.RunsAgo).ThenBy(m => m.Subject.Ordinal)];

    /// <summary>One suite's: how many runs ago something was is counted in that suite's runs.</summary>
    private static List<NearMiss> NearMisses(HistoryVerdicts verdicts, IReadOnlyList<HistorySubject> subjects, HistoryReading reading, QueryOptions options)
    {
        var position = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < verdicts.Runs.Count; i++)
            position[verdicts.Runs[i].RunId] = i;
        // The distance in the STREAM's runs: LastFailedRunsAgo counts the scenario's own verdicts, which
        // on a stream of filtered re-runs is a smaller number than the reader means.
        int? Ago(string runId) => position.TryGetValue(runId, out var at) ? verdicts.Runs.Count - 1 - at : null;

        var misses = new List<NearMiss>();
        foreach (var subject in subjects)
        {
            // From the whole reading, which has a suite's entries under the report's rows.
            if (reading.Verdicts.At(subject.Ordinal, subject.StableId) is not { } entry)
                continue;
            var failedNow = entry.Current == HistoryFormat.Failed;
            var lastFailure = entry.Points.Take(entry.Points.Count - 1).LastOrDefault(p => p.Result == HistoryFormat.Failed);

            if (options.Failing || options.Regressed)
            {
                if (failedNow)
                    misses.Add(new NearMiss(subject, entry, NearMiss.FailedNow, HistoryVerdictNames.Name(entry.Primary), verdicts.RunId, 0));
                else if (lastFailure is not null)
                    misses.Add(new NearMiss(subject, entry, NearMiss.FailedEarlier, null, lastFailure.RunId, Ago(lastFailure.RunId) ?? entry.LastFailedRunsAgo ?? 0));
            }

            if (options.Flaky && entry.FlakyShortfall != HistoryFlakyShortfall.None)
                misses.Add(new NearMiss(subject, entry, NearMiss.FlipsNotFlaky, ShortfallName(entry.FlakyShortfall),
                    failedNow ? verdicts.RunId : lastFailure?.RunId, failedNow ? 0 : lastFailure is null ? 0 : Ago(lastFailure.RunId) ?? entry.LastFailedRunsAgo ?? 0));
        }

        return misses;
    }

    private static string ShortfallName(HistoryFlakyShortfall shortfall)
    {
        var names = new List<string>();
        if (shortfall.HasFlag(HistoryFlakyShortfall.OneEpisode)) names.Add("one-episode");
        if (shortfall.HasFlag(HistoryFlakyShortfall.TooFewVerdicts)) names.Add("too-few-verdicts");
        if (shortfall.HasFlag(HistoryFlakyShortfall.BelowRate)) names.Add("below-rate");
        return string.Join("+", names);
    }

    /// <summary>
    /// The reason, from the analyzer's own record and never inferred here (#84 inferred it, and named a bar
    /// the scenario had met). The episode leads when it applies, and then the bar is stated without its
    /// flag: lowering <c>--min-runs</c> makes nothing flaky that has failed in one stretch only.
    /// </summary>
    internal static string ShortfallText(ScenarioHistory entry, HistoryReading reading)
    {
        var shortfall = entry.FlakyShortfall;
        var parts = new List<string>();
        if (shortfall.HasFlag(HistoryFlakyShortfall.OneEpisode))
            parts.Add("one failing episode");
        if (shortfall.HasFlag(HistoryFlakyShortfall.TooFewVerdicts))
            parts.Add(shortfall.HasFlag(HistoryFlakyShortfall.OneEpisode)
                ? $"and {entry.RealVerdicts} of the {reading.Verdicts.MinRuns} verdicts"
                : $"{entry.RealVerdicts} of the {reading.Verdicts.MinRuns} verdicts flaky needs (--min-runs)");
        if (shortfall.HasFlag(HistoryFlakyShortfall.BelowRate) && !shortfall.HasFlag(HistoryFlakyShortfall.OneEpisode))
            parts.Add($"a flip rate of {entry.FlipRate.ToString("0.00", CultureInfo.InvariantCulture)}, under the {reading.Analysis.FlakyRate.ToString("0.00", CultureInfo.InvariantCulture)} flaky needs");
        return string.Join(" ", parts);
    }

    /// <summary>The hint lines under an empty answer, and the partial run's <c>also:</c> line. At most five addresses each.</summary>
    public static IEnumerable<string> HintLines(HistoryReading reading, IReadOnlyList<NearMiss> misses, IReadOnlyList<FailingOutside> outside)
    {
        const int runsBack = 5, addresses = 5;
        static string Plural(int n, string one, string many) => n == 1 ? one : many;
        static string More(int total) => total > addresses ? $" … and {total - addresses} more" : "";

        var now = misses.Where(m => m.Kind == NearMiss.FailedNow).ToList();
        if (now.Count > 0)
            yield return $"{now.Count} {Plural(now.Count, "scenario", "scenarios")} failed in this run under another verdict: "
                         + string.Join(", ", now.Take(addresses).Select(m => $"{m.Subject.Address} ({m.Reason})")) + More(now.Count)
                         + $" · next: history {reading.Next(now[0].Subject)}";

        // An older failure is counted, not listed - but never without an address. The run view lists
        // verdicts, and a scenario that failed eight runs ago and has passed since is `stable`: it is in no
        // listing this verb prints, so "see the unfiltered view" would be one more empty answer.
        var earlier = misses.Where(m => m.Kind == NearMiss.FailedEarlier).ToList();
        var recent = earlier.Where(m => m.RunsAgo <= runsBack).ToList();
        var older = earlier.Count - recent.Count;
        var newestOlder = earlier.FirstOrDefault(m => m.RunsAgo > runsBack);
        if (recent.Count > 0)
        {
            // The run is said once per run of addresses that share it: five scenarios one run broke are one fact.
            string? said = null;
            var named = recent.Take(addresses).Select(m =>
            {
                var where = $"{m.RunsAgo} {Plural(m.RunsAgo, "run", "runs")} ago, {m.RunId}";
                var text = where == said ? m.Subject.Address : $"{m.Subject.Address} ({where})";
                said = where;
                return text;
            }).ToList();
            yield return $"{recent.Count} {Plural(recent.Count, "scenario", "scenarios")} here failed earlier in the window: {string.Join(", ", named)}{More(recent.Count)}"
                         + (newestOlder is not null ? $" · and {older} older, the newest {newestOlder.RunsAgo} runs ago in {newestOlder.RunId}" : "")
                         + $" · next: history {reading.Next(recent[0].Subject)}";
        }
        else if (newestOlder is not null)
        {
            yield return $"{older} {Plural(older, "scenario", "scenarios")} here failed more than {runsBack} runs ago, the newest {newestOlder.Subject.Address} ({newestOlder.RunsAgo} runs ago, {newestOlder.RunId})"
                         + $" · next: history {reading.Next(newestOlder.Subject)}";
        }

        var flips = misses.Where(m => m.Kind == NearMiss.FlipsNotFlaky).ToList();
        var recentFlips = flips.Where(m => m.RunsAgo <= runsBack).ToList();
        if (recentFlips.Count > 0)
            yield return $"{recentFlips.Count} {Plural(recentFlips.Count, "scenario has", "scenarios have")} flips but {Plural(recentFlips.Count, "is", "are")} not flaky: "
                         + string.Join("; ", recentFlips.Take(addresses).Select(m => $"{m.Subject.Address} — {m.Entry.Flips} {Plural(m.Entry.Flips, "flip", "flips")}, {ShortfallText(m.Entry, reading)}")) + More(recentFlips.Count)
                         + (recentFlips.Any(m => m.Entry.FlakyShortfall.HasFlag(HistoryFlakyShortfall.OneEpisode)) ? "; flaky needs two" : "")
                         + (flips.Count > recentFlips.Count ? $" · and {flips.Count - recentFlips.Count} whose last failure is more than {runsBack} runs back" : "")
                         + $" · next: history {reading.Next(recentFlips[0].Subject)}";
        else if (flips.Count > 0)
            yield return $"{flips.Count} {Plural(flips.Count, "scenario has", "scenarios have")} flips but {Plural(flips.Count, "is", "are")} not flaky, the last failure more than {runsBack} runs back: "
                         + $"{flips[0].Subject.Address} — {flips[0].Entry.Flips} {Plural(flips[0].Entry.Flips, "flip", "flips")}, {ShortfallText(flips[0].Entry, reading)} ({flips[0].RunsAgo} runs ago)"
                         + $" · next: history {reading.Next(flips[0].Subject)}";

        // Suite by suite in a report of several: which run was partial, and whose earlier run is the one to ask for.
        foreach (var its in outside.GroupBy(o => o.SuiteShown, StringComparer.Ordinal).Select(group => group.ToList()))
        {
            // The run is named, not aliased: `last-failed` is the newest run with ANY failure, which a newer
            // filtered run can be. And unfiltered: what failed there may have BROKEN there, and `--failing`
            // would be empty a second time.
            var newest = its.OrderBy(o => o.RunsAgo).First();
            var suite = newest.SuiteShown;
            yield return $"also: {its.Count} {Plural(its.Count, "scenario", "scenarios")} outside {(suite is null ? "this" : $"{suite}'s")} partial run {Plural(its.Count, "was", "were")} failing when {Plural(its.Count, "it", "they")} last ran "
                         + (its.Count == 1 ? $"({newest.RunId})" : $"(most recently in {newest.RunId})")
                         + $" · next: history --run {newest.RunId}" + (suite is null ? "" : $" --suite {QueryOptions.Quote(suite)}");
        }
    }
}

/// <summary>
/// What a history row is about: a scenario of the report (<c>s3</c>), or - with no report - a position of
/// the run's roster, which has no ordinal anybody else can use and is addressed by its stable id.
/// </summary>
/// <param name="Suite">The suite it is of; null where none was named.</param>
/// <param name="InSuite">What a row says of that after the name, in a report that holds several suites' scenarios; empty in any other.</param>
internal sealed record HistorySubject(string Address, int Ordinal, string StableId, string FeatureName, string Name, string Result, string? Suite, string InSuite = "")
{
    public static HistorySubject Of(ScenarioEntry scenario) =>
        new(scenario.Address, scenario.Ordinal, scenario.StableId, scenario.FeatureName, scenario.Name, scenario.Result, scenario.Suite, scenario.InSuite);

    public static HistorySubject Of(HistoryRoster roster, HistoryRun run, int position) =>
        new("sid:" + roster.Ids[position], position, roster.Ids[position], roster.Features[position], roster.Names[position], ResultName(run.ResultAt(position)), run.Suite);

    /// <summary>What follows <c>history</c> to ask for this scenario alone: the address with a report, the flag without one.</summary>
    public string NextArgs => Address.StartsWith("sid:", StringComparison.Ordinal) ? "--sid " + StableId : Address;

    private static string ResultName(char result) => result switch
    {
        HistoryFormat.Passed => nameof(ExecutionResult.Passed),
        HistoryFormat.Failed => nameof(ExecutionResult.Failed),
        HistoryFormat.Skipped => nameof(ExecutionResult.Skipped),
        HistoryFormat.Bypassed => nameof(ExecutionResult.Bypassed),
        HistoryFormat.SkippedAfterFailure => nameof(ExecutionResult.SkippedAfterFailure),
        _ => "Unknown"
    };
}

/// <summary>One reading of one run, however the run was come by, or of a merged report's several, one a suite.</summary>
/// <param name="Source"><see cref="FromReport"/> or <see cref="FromLedger"/>.</param>
/// <param name="Runs">The run that was analysed, or each suite's, for what is read off its own line (<c>--calls</c>).</param>
/// <param name="Ledger">The ledger it was read against, which names the calls behind a fingerprint.</param>
/// <param name="ReportsDirectory">The directory of the report the command was given, when one was: where a run is kept under <c>runs/</c>, or is not. Null for a reading with no report at all.</param>
/// <param name="SuiteAsked">The suite the command named, as it named it.</param>
internal sealed record HistoryReading(HistoryVerdicts Verdicts, IReadOnlyList<HistorySubject> Subjects, string LedgerPath, HistoryLocationSource LedgerSource,
    string Source, HistoryAnalysisOptions Analysis, IReadOnlyList<SuiteRun> Runs, HistoryLedger Ledger, string? ReportsDirectory = null, string? SuiteAsked = null)
{
    public const string FromReport = "report", FromLedger = "ledger";

    /// <summary>Whether the behaviour of every run that was read could be judged.</summary>
    public bool BehaviourVerdicts => Runs.All(run => run.HasCalls);

    /// <summary>What names the run again: a report or a ledger of several suites is asked about one of them, and a run is one suite's.</summary>
    public string RunArgs => $"--run {Verdicts.RunId}" + (SuiteAsked is { } suite ? $" --suite {QueryOptions.Quote(suite)}" : "");

    /// <summary>
    /// What follows <c>history</c> to ask for one scenario of THIS reading. A run read from the ledger is
    /// named every time, the newest included: followed a run later, a bare <c>--sid</c> would land in
    /// another run, and one the scenario may not be in.
    /// </summary>
    public string Next(HistorySubject subject) =>
        Source == FromLedger ? $"{RunArgs} {subject.NextArgs}" : subject.NextArgs;
}

/// <summary>A scenario an empty filter nearly held.</summary>
/// <param name="Kind">One of the three constants.</param>
/// <param name="Reason">For <see cref="FlipsNotFlaky"/>, the analyzer's shortfall; for <see cref="FailedNow"/>, the verdict it has instead.</param>
internal sealed record NearMiss(HistorySubject Subject, ScenarioHistory Entry, string Kind, string? Reason, string? RunId, int RunsAgo)
{
    public const string FailedEarlier = "failed-earlier", FailedNow = "failed-now", FlipsNotFlaky = "flips-not-flaky";
}
