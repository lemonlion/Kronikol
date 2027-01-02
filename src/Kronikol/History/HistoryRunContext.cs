using Kronikol.Reports;
using Kronikol.Tracking;

namespace Kronikol.History;

/// <summary>
/// Everything a report generation knows about history, gathered once before any output is written and
/// handed to every writer that wants it — the digest, the CTRF document, the console pointer, the labs page and
/// any report that asks for history — so they all say the same thing about the same run.
/// </summary>
public sealed class HistoryRunContext
{
    private HistoryRunContext(HistoryLocation location, HistoryRoster roster, HistoryRun run, HistoryShapes? shapes, HistoryVerdicts? verdicts, HistoryLedger? ledger,
        bool writeLedger, string generator, HistoryQuarantineList? quarantine, HistoryAliases? aliases, HistoryRun ledgerRun, HistoryRawCalls? rawCalls)
    {
        _ledgerRun = ledgerRun;
        _rawCalls = rawCalls;
        Shapes = shapes;
        Location = location;
        Roster = roster;
        Run = run;
        Verdicts = verdicts;
        Ledger = ledger;
        WriteLedger = writeLedger;
        Generator = generator;
        Quarantine = quarantine;
        Aliases = aliases;
    }

    /// <summary>Where the ledger is, or why not.</summary>
    public HistoryLocation Location { get; }

    /// <summary>This run's roster.</summary>
    public HistoryRoster Roster { get; }

    /// <summary>This run's line, with <see cref="HistoryRun.Partial"/> resolved once the verdicts are.</summary>
    public HistoryRun Run { get; private set; }

    /// <summary>The distinct calls this run's line indexes into; null when shapes are switched off.</summary>
    public HistoryShapes? Shapes { get; }

    /// <summary>The verdicts against the ledger; null when there was no ledger to read.</summary>
    public HistoryVerdicts? Verdicts { get; }

    /// <summary>The ledger as this run reads it (<see cref="HistoryLedger.For"/>); null when unavailable.</summary>
    public HistoryLedger? Ledger { get; }

    /// <summary>Whether this run appends its line to the ledger.</summary>
    public bool WriteLedger { get; }

    /// <summary>The Kronikol version, written as the generator.</summary>
    public string Generator { get; }

    /// <summary>The quarantine list beside the ledger, when there is one.</summary>
    public HistoryQuarantineList? Quarantine { get; }

    /// <summary>The rename aliases beside the ledger, when there are any.</summary>
    public HistoryAliases? Aliases { get; }

    /// <summary>
    /// The fragment for this run — the shard unit <c>kronikol history record</c> folds. It says a run is partial only where
    /// the host said so: a shard that can see the ledger reads itself as partial, as it holds a part of the suite, and
    /// the fold keeps any shard's <c>true</c>, so the whole run's line was marked partial, nothing was then reported absent, and
    /// a merge read past that line. Whether a whole run is partial is judged when its line is appended.
    /// </summary>
    public string Fragment()
    {
        // What tells the process from the others of its run (#231), where there can be one or is.
        var says = IdCanBeShared || EarlierProcesses.Count > 0;
        return HistoryFragment.Write(Roster, Run with { Partial = HostPartial, PartialThreshold = HostThreshold }, Generator, Shapes, _rawCalls, Host,
            says ? TestKeys : null, EarlierProcesses, says ? ReportName : null, says ? ResultsHash : null, HostErrorKeys ? null : HistoryRunBuilder.HashedErrorKey, says ? ProcessId : null);
    }

    /// <summary>
    /// The processes of this same run that wrote into the reports folder before this one (#231), which the fragment hands on to whoever records the
    /// run; set by the generator once it has seen what they left there.
    /// </summary>
    internal IReadOnlyList<EarlierProcess> EarlierProcesses { get; set; } = [];

    /// <summary>The same as they were when this one began, with every scenario they left: what the line of this run holds, where they wrote it (<see cref="HistoryLedgerWriter"/>).</summary>
    internal IReadOnlyList<EarlierProcess>? Before { get; set; }

    /// <summary>The report the run writes, whose name an earlier process's is said beside where the two differ.</summary>
    internal string? ReportName { get; private init; }

    /// <summary>What the run's tests ran on, which an ingest says of its suite (<see cref="HistoryHost.OfTheRun"/>); set by the generator.</summary>
    internal string Host { get; set; } = HistoryHost.Current;

    /// <summary>What the run ran and which of it its report has as failed, hashed (<see cref="HistoryFragment.ResultsHash"/>); set by the generator.</summary>
    internal string? ResultsHash { get; set; }

    /// <summary>The id this process gave itself (<see cref="HistoryFragment.ProcessId"/>); set by the generator.</summary>
    internal string? ProcessId { get; set; }

    /// <summary>Whether this process has written the same run already, as a report of another name: its line then has all of it. Set by the generator.</summary>
    internal bool IsDrawnAgain { get; set; }

    /// <summary>Whether another process can have this run's id: it is the CI run's, or the host's own.</summary>
    internal bool IdCanBeShared { get; private init; }

    /// <summary>The framework's own id of each position's test (<see cref="HistoryFragment.TestKeys"/>).</summary>
    private IReadOnlyList<string?> TestKeys { get; init; } = [];

    /// <summary><see cref="ReportConfigurationOptions.HistoryErrorKeys"/>: whether an error's text may reach the fragment.</summary>
    private bool HostErrorKeys { get; init; } = true;

    /// <summary><see cref="ReportConfigurationOptions.HistoryWindow"/>: how many runs back the ledger is read.</summary>
    private int Window { get; init; }

    /// <summary><see cref="ReportConfigurationOptions.HistoryPartialRun"/>: what the host said of this run, null when it said nothing.</summary>
    private bool? HostPartial { get; init; }

    /// <summary>The threshold the host set, where it set one: what <c>history record</c> judges the fragment's line under.</summary>
    private double? HostThreshold { get; init; }

    // The run's calls before any rule, which the fragment alone carries, and only where a reader of it can need them.
    private readonly HistoryRawCalls? _rawCalls;

    /// <summary>
    /// Builds the context for a run: resolves the ledger, reads it, builds the run, analyses it, and
    /// records a diagnostic for anything that stopped it. Never throws — a test run must not fail over
    /// its history — and returns null only when history is switched off or the run has nothing in it.
    /// </summary>
    public static HistoryRunContext? Create(Feature[] features, RequestResponseLog?[] logs, string? suite, CiMetadata? ci, DateTimeOffset at,
        ReportConfigurationOptions options, string reportsDirectory, string generator, Func<string, string?>? getEnv = null, string? baseDirectory = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        var rules = options.HistoryShapes ? HistoryShapeRules.Create(options.HistoryShapeTemplates) : null;
        var context = Create(features, logs, suite, ci, at, options, reportsDirectory, generator, rules, getEnv, baseDirectory);
        // The expressions are the consumer's: one that does not compile or that timed out was skipped, and is said here
        // rather than thrown.
        if (context is not null)
            foreach (var problem in rules?.Problems ?? [])
                ReportDiagnosticsScope.Record(DiagnosticKind.HistoryShapeTemplate, problem);
        return context;
    }

    /// <summary>
    /// <see cref="Create(Feature[], RequestResponseLog?[], string?, CiMetadata?, DateTimeOffset, ReportConfigurationOptions, string, string, Func{string, string?}?, string?)"/>
    /// with the run's templating rules, the one instance the warm-up marks and the background calls table use too, null
    /// when history keeps no shapes. Their problems are the caller's to say, once for every use.
    /// </summary>
    internal static HistoryRunContext? Create(Feature[] features, RequestResponseLog?[] logs, string? suite, CiMetadata? ci, DateTimeOffset at,
        ReportConfigurationOptions options, string reportsDirectory, string generator, HistoryShapeRules? shapeRules, Func<string, string?>? getEnv, string? baseDirectory,
        bool? suiteIsNewlyFound = null)
    {
        ArgumentNullException.ThrowIfNull(features);
        ArgumentNullException.ThrowIfNull(options);

        try
        {
            var env = getEnv ?? Environment.GetEnvironmentVariable;
            var location = HistoryPathResolver.Resolve(options.HistoryFilePath, reportsDirectory, env, baseDirectory ?? AppContext.BaseDirectory);
            if (location.Source == HistoryLocationSource.Disabled)
                return null;

            // The ledger is read before the run is built: the run bridges the consumer's earlier patterns the lines of its suite
            // were made under, which only the ledger records (#192 R1).
            HistoryLedger? ledger = null;
            HistoryAliases? aliases = null;
            if (location.Path is { } readPath)
            {
                var read = HistoryLedgerReader.Read(readPath, Math.Max(options.HistoryWindow, 1));
                switch (read.Outcome)
                {
                    case HistoryReadOutcome.Read:
                    case HistoryReadOutcome.Missing:
                        ledger = read.Ledger;
                        break;
                    default:
                        ReportDiagnosticsScope.Record(DiagnosticKind.HistoryUnavailable, read.Message ?? $"the ledger at {readPath} could not be read");
                        break;
                }

                if (ledger is { Stats.DamagedLines: > 0 })
                    ReportDiagnosticsScope.Record(DiagnosticKind.HistoryLedgerDamaged,
                        $"{ledger.Stats.DamagedLines} line(s) of the ledger at {readPath} could not be parsed and were skipped; run kronikol history verify");
            }

            // A pull request's runs form their own stream, and the question a pull request asks is what changed against
            // the branch it targets: that is the default stream on a pull request build. A push, a schedule and a run off
            // CI read their own.
            var branch = options.HistoryBranch is null ? CiMetadataDetector.PullRequestTarget(env)
                : string.IsNullOrWhiteSpace(options.HistoryBranch) ? null : options.HistoryBranch.Trim();
            var compareBranch = string.IsNullOrWhiteSpace(options.HistoryCompareBranch) ? null : options.HistoryCompareBranch.Trim();
            // Held to the read's own floor: a window of 0 means "all" to the analysis, and since a stream is read back on
            // demand (#95) that would be every run it ever had, parsed at the end of every test run.
            var window = Math.Max(options.HistoryWindow, 1);

            var build = new HistoryBuildOptions
            {
                Durations = options.HistoryDurations,
                Shapes = options.HistoryShapes,
                ErrorKeys = options.HistoryErrorKeys,
                Partial = options.HistoryPartialRun,
                ShapeRules = shapeRules,
                Bridges = true,
                ServiceId = options.ServiceId,
                // What the scenarios' ids were while Kronikol did not find this project's suite (#194). Not where the suite was set: its ids
                // are the host's choice, and were those from the first run it was set for.
                EarlierIds = ScenarioStableId.RulesBefore(suiteIsNewlyFound ?? RunSuite.FoundSince(options, suite) is not null)
            };
            if (suite is null && location.Path is not null && !options.SuiteMayBeMissing)
                ReportDiagnosticsScope.Record(DiagnosticKind.Other, RunSuite.NoSuiteFound());
            var built = HistoryRunBuilder.Build(features, logs, suite, ci, at, build,
                string.IsNullOrWhiteSpace(options.HistoryRunId) ? null : options.HistoryRunId.Trim());
            var (roster, run, shapes) = built;
            var readItsLedger = false;
            if (ledger is not null)
            {
                aliases = TryLoad(() => HistoryAliases.Load(HistoryAliases.PathBeside(location.Path!)), "alias file");
                // With the runs the project recorded while its suite was not found, where it is newly found (#194).
                ledger = ledger.For(run, roster, aliases, options.HistoryPartialThreshold);
                // Read, and with a line of this suite in it: a ledger that holds none says nothing of what an earlier run of the
                // suite was made under, and may not be the one the run is recorded in.
                readItsLedger = ledger.HasLinesOf(suite);
            }
            // The consumer's earlier patterns, bridged from the run's raw calls: every rule a line of its suite was made under,
            // on any branch and as far back as a reader looks, so no reader of the fragment needs the calls themselves, a gate
            // told to read another branch included (#192 R1, plans/HISTORY_SIZE_PLAN.md 5.1 a).
            if (options.HistoryShapes && ledger is not null)
                run = HistoryBridges.WithRules(run, built.RawCalls, ledger.RulesOf(run.Suite));
            // The Kronikol that recorded the run (#192 R1), so a change that shipped without moving the rule can be read
            // for what it was afterwards.
            // And whether it asks for the reordered verdict, which its line keeps the ordered fingerprints for.
            run = run with { Generator = generator, KeepsOrder = options.HistoryReordered };

            HistoryVerdicts? verdicts = null;
            HistoryQuarantineList? quarantine = null;

            if (location.Path is { } path)
            {
                if (ledger is not null)
                {
                    quarantine = TryLoad(() => HistoryQuarantineList.Load(HistoryQuarantineList.PathBeside(path)), "quarantine list");
                    verdicts = HistoryAnalyzer.Analyse(ledger, roster, run, new HistoryAnalysisOptions
                    {
                        Window = window,
                        MinRuns = options.HistoryMinRuns,
                        FlakyRate = options.HistoryFlakyRate,
                        SlowerBy = options.HistorySlowerBy,
                        SlowerMinMs = options.HistorySlowerMinMs,
                        AlternatingRuns = options.HistoryAlternatingRuns,
                        CountRuns = options.HistoryCountRuns,
                        DegradedBy = options.HistoryDegradedBy,
                        PartialThreshold = options.HistoryPartialThreshold,
                        ReportReordered = options.HistoryReordered,
                        Branch = branch,
                        CompareBranch = compareBranch
                    }, quarantine, aliases, shapes: shapes);

                    if (verdicts.Partial)
                    {
                        run = run with { Partial = true };
                        if (options.HistoryPartialRun is null)
                            ReportDiagnosticsScope.Record(DiagnosticKind.HistoryPartialRun,
                                $"this run has fewer than {100 - (int)(options.HistoryPartialThreshold * 100)}% of the previous run's scenarios and reads as partial (a shard's line is judged when its run is recorded, from every shard): nothing is reported absent, and its durations and calls are not what the next full run is compared against (its passes and failures are read like any other run's). Set ReportConfigurationOptions.HistoryPartialRun to say otherwise.");
                    }
                    else if (run.Partial is null)
                    {
                        run = run with { Partial = false };
                    }
                }
            }
            else if (location.Source == HistoryLocationSource.None)
            {
                ReportDiagnosticsScope.Record(DiagnosticKind.HistoryUnavailable, location.Message ?? "no history ledger");
            }

            // A ledger that could not be read is not appended to either: the writer would refuse or time
            // out for the same reason, and one diagnostic says it.
            var writeLedger = options.WriteHistoryLedger ?? (location.Source is HistoryLocationSource.Option or HistoryLocationSource.Environment || ci is null);
            // The ledger's line keeps only the bridges and the earlier ids its window can use; the fragment keeps every kept rule's and
            // every id, since `history record` folds it into a ledger this run did not read (#190 R0).
            var ledgerRun = ledger is null ? run : ledger.LineOf(run, StreamsReadAgainst(run, verdicts), window, aliases);
            // A run that read no ledger knows nothing of the templates an earlier run had, so its fragment carries the calls
            // before any rule for a reader that does; one with no templates of its own does not, since only a suite that has
            // just taken its last ones away would need them (plans/HISTORY_SIZE_PLAN.md Q1). They were most of the file.
            var rawCalls = readItsLedger || shapeRules is null ? null : built.RawCalls;
            return new HistoryRunContext(location, roster, run, shapes, verdicts, ledger, writeLedger && location.Path is not null && ledger is not null, generator, quarantine, aliases, ledgerRun,
                rawCalls)
                {
                    HostPartial = options.HistoryPartialRun, HostThreshold = options.HistoryPartialThreshold is 0.10 ? null : options.HistoryPartialThreshold,
                    IdCanBeShared = HistoryRunBuilder.CanBeShared(options.HistoryRunId, ci), TestKeys = built.TestKeys, HostErrorKeys = options.HistoryErrorKeys,
                    ReportName = options.HtmlTestRunReportFileName, Window = window
                };
        }
        catch (Exception exception)
        {
            ReportDiagnosticsScope.Record(DiagnosticKind.HistoryUnavailable, "history could not be prepared for this run", exception);
            return null;
        }
    }

    /// <summary>The streams a later reading of this run's line compares it with the runs of: its own, and those it was read against.</summary>
    private static IEnumerable<string> StreamsReadAgainst(HistoryRun run, HistoryVerdicts? verdicts) =>
        new[] { run.Stream, verdicts?.Stream, verdicts?.Compare?.Stream }.OfType<string>();

    private readonly HistoryRun _ledgerRun;

    private static T? TryLoad<T>(Func<T> load, string what) where T : class
    {
        try
        {
            return load();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or FormatException or System.Text.Json.JsonException)
        {
            ReportDiagnosticsScope.Record(DiagnosticKind.HistoryUnavailable, $"the {what} beside the ledger could not be read and was ignored", exception);
            return null;
        }
    }

    /// <summary>
    /// The lines this process appended, by ledger, suite, run id and report. A line with this run's id that is NOT
    /// here was written by another process - an earlier attempt of the same CI run, which a retry
    /// extension or a second workflow step starts - and is amended; one that is here is this same run
    /// writing twice (LightBDD's formatter and the adapter both reach the generator), and stays a duplicate. A second
    /// report of another name is amended too: it goes beside the first one's, or is the same run drawn twice (#231).
    /// </summary>
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<(string Path, string? Suite, string Id, string? Report), bool> AppendedHere = new();

    /// <summary>
    /// Forgets what this process appended to <paramref name="ledger"/>, so a test can stand in for a new process; to any when null, which
    /// takes it from the tests that run beside it too.
    /// </summary>
    internal static void ForgetAppendsForTests(string? ledger = null)
    {
        foreach (var key in AppendedHere.Keys.Where(key => ledger is null || string.Equals(key.Path, Path.GetFullPath(ledger), StringComparison.Ordinal)))
            AppendedHere.TryRemove(key, out _);
    }

    /// <summary>
    /// Appends this run's line to the ledger, when the run writes one. Called after every output is on
    /// disk, so a run whose report failed to write still has its fragment for the fold, and a lock that
    /// cannot be won costs a diagnostic rather than the run.
    /// </summary>
    public HistoryAppendResult? Append()
    {
        if (!WriteLedger || Location.Path is not { } path)
            return null;

        try
        {
            var key = (Path: Path.GetFullPath(path), Run.Suite, Run.Id, Report: ReportName);
            var wroteTheLine = AppendedHere.Keys.Any(one => (one.Path, one.Suite, one.Id) == (key.Path, key.Suite, key.Id));
            var result = HistoryLedgerWriter.Append(path, Roster, _ledgerRun, Generator, shapes: Shapes);
            // Somebody else's line under this run's id: an earlier attempt of this run, and this one goes
            // over it. The writer still refuses when that line is not older than this run.
            if (result.Outcome == HistoryAppendOutcome.Duplicate && !AppendedHere.ContainsKey(key) && !(wroteTheLine && IsDrawnAgain))
                result = HistoryLedgerWriter.Amend(path, Roster, _ledgerRun, Generator, budget: null, Shapes,
                    Before is null ? null : new AmendingProcess(TestKeys, Before, ReportName, Host, IsPartial)
                    {
                        WroteTheLine = wroteTheLine
                    });
            switch (result.Outcome)
            {
                case HistoryAppendOutcome.Appended:
                case HistoryAppendOutcome.Amended:
                    AppendedHere[key] = true;
                    break;
                // Recorded before and let go since, to hold the ledger to a size: there is nothing to write again.
                case HistoryAppendOutcome.Duplicate or HistoryAppendOutcome.Dropped:
                    break;
                default:
                    ReportDiagnosticsScope.Record(DiagnosticKind.HistoryUnavailable, result.Message ?? $"the run was not appended to the ledger at {path} ({result.Outcome})");
                    break;
            }
            // Whoever appends to it is who can shorten it; on CI that is the step that records, which says so itself.
            if (new FileInfo(path) is { Exists: true, Length: >= HistoryFormat.LargeLedger and var bytes })
                ReportDiagnosticsScope.Record(DiagnosticKind.HistoryLedgerLarge,
                    $"the ledger at {path} is {(bytes / 1048576.0).ToString("0", System.Globalization.CultureInfo.InvariantCulture)} MB. Every run reads it whole, and GitHub refuses a push that holds a file over 100 MiB: "
                    + $"kronikol history prune --max-size {HistoryFormat.LargeLedger / 1048576}MB --history \"{path}\" holds it to a size, dropping first what no reader looks back to");
            return result;
        }
        catch (Exception exception)
        {
            ReportDiagnosticsScope.Record(DiagnosticKind.HistoryUnavailable, $"the run could not be appended to the ledger at {path}", exception);
            return null;
        }
    }

    /// <summary>Whether scenarios are a part of the suite's, by what the host said of the run, else by the last whole run before it; null where there is none to say.</summary>
    private bool? IsPartial(HistoryRoster roster)
    {
        if (HostPartial is not null || Ledger?.LastFullRoster(Run, Window) is not { } previous)
            return HostPartial;
        return HistoryAnalyzer.IsPartial(roster, HistoryAliases.With(Aliases, [Run])?.Apply(previous) ?? previous, HostThreshold ?? 0.10);
    }

    /// <summary>
    /// The one line the console pointer and the CI summary print about history: the counts that matter,
    /// or why there are none.
    /// </summary>
    public string Summary()
    {
        if (Verdicts is not null)
            return "history: " + HistorySummary.Line(Verdicts) + HistorySummary.CompareTail(Verdicts);

        return Location.Source switch
        {
            HistoryLocationSource.None => "history: no ledger found (the History.run.json fragment was written; the HistoryUnavailable diagnostic says how to enable it)",
            _ => "history: the ledger could not be read (see the HistoryUnavailable diagnostic)"
        };
    }
}

/// <summary>The one-line reading of a run's verdicts every surface prints the same way.</summary>
public static class HistorySummary
{
    /// <summary>The counts that matter and what they were measured against; "nothing changed" when none do.</summary>
    public static string Line(HistoryVerdicts verdicts)
    {
        ArgumentNullException.ThrowIfNull(verdicts);

        var parts = new List<string>();
        void Count(HistoryVerdictKind kind, string label)
        {
            var n = verdicts.Count(kind);
            if (n > 0) parts.Add($"{n} {label}");
        }

        Count(HistoryVerdictKind.Broke, "broke");
        Count(HistoryVerdictKind.Fixed, "fixed");
        Count(HistoryVerdictKind.Flaky, "flaky");
        Count(HistoryVerdictKind.Failing, "still failing");
        Count(HistoryVerdictKind.AlwaysFailing, "always failing");
        Count(HistoryVerdictKind.New, "new");
        Count(HistoryVerdictKind.Slower, "slower");
        Count(HistoryVerdictKind.BehaviourChanged, "behaviour changed");
        Count(HistoryVerdictKind.Quarantined, "quarantined");
        if (verdicts.Absent.Count > 0) parts.Add($"{verdicts.Absent.Count} absent");

        var head = parts.Count == 0 ? "nothing changed" : string.Join(", ", parts);
        var tail = verdicts.BySuite.Count > 1
            ? HistorySuites.Tail(verdicts)
            : verdicts.ColdStart
            ? $" ({verdicts.ColdStartMessage})"
            : $" (against {verdicts.RunsRecorded} earlier run{(verdicts.RunsRecorded == 1 ? "" : "s")} on {verdicts.Stream})";
        return head + tail;
    }

    /// <summary>
    /// What a surface says about a degraded run: <c>degraded: passing scenarios took 2.3× their usual</c>,
    /// or null when the run is not degraded. A fact about the run, which is what earns the causal word;
    /// a single reading over its usual never does.
    /// </summary>
    public static string? Degraded(RunPoint? run) =>
        run is { Degraded: true, Pace: { } pace } ? $"degraded: passing scenarios took {Times(pace)} their usual" : null;

    /// <summary><c>2.3×</c>: a factor to one decimal place, the way every history surface prints one.</summary>
    public static string Times(double factor) => factor.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + "×";

    /// <summary>
    /// The second reading, when the run was read against another stream too: <c> · on main: 1 broke
    /// (against 12 earlier runs on main)</c>, or nothing.
    /// </summary>
    public static string CompareTail(HistoryVerdicts verdicts)
    {
        ArgumentNullException.ThrowIfNull(verdicts);
        return verdicts.Compare is { } compare ? $" · on {compare.Stream}: {Line(compare)}" : "";
    }

    /// <summary>
    /// The order failures are worked through when history is known: what broke first, then what has no
    /// history, then what was already failing, then what flips, then what is quarantined. A reader with
    /// five minutes reads the regression, not the flake.
    /// </summary>
    public static int Rank(ScenarioHistory? history) => history?.Primary switch
    {
        null => 2,
        HistoryVerdictKind.Broke => 0,
        HistoryVerdictKind.New => 1,
        HistoryVerdictKind.Unknown => 2,
        HistoryVerdictKind.Failing => 3,
        HistoryVerdictKind.AlwaysFailing => 4,
        HistoryVerdictKind.Flaky => 5,
        _ => history.Has(HistoryVerdictKind.Quarantined) ? 6 : 2
    };
}
