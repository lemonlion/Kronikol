using System.Globalization;
using System.Text.Json;
using Kronikol.History;
using Kronikol.Query;
using Kronikol.Reports;
using Kronikol.Reports.Merge;

namespace Kronikol.Tool;

/// <summary>
/// The 3.10.0 verbs of <c>kronikol history</c>: the history-aware gate, quarantine, rename aliases, the
/// doctor, and imports from reports the run did not write (plans/CROSS_RUN_HISTORY_PLAN.md §7.3-§7.6).
/// </summary>
internal static partial class HistoryCommand
{
    /// <summary>Everything the verbs read from the command line, parsed once.</summary>
    private sealed class Args
    {
        public string? Ledger;
        public string? Suite;
        public int? Window;
        public string? Reason;
        public string? By;
        public DateOnly? Until;
        public bool Release;
        public bool List;
        public string? FailOn;
        public int MaxNewFailures;
        public double? MinPassRate;
        public double? FlakyThreshold;
        public double? SlowerBy;
        public int? SlowerMinMs;
        public int? AlternatingRuns;
        public int? CountRuns;
        public double? DegradedBy;
        public string? Branch;
        public int? MinRuns;
        public bool FromCtrf;
        public bool FromAllure;
        public string? RunId;
        public bool AcceptRenames;
        public long? MaxSize;
        public readonly List<string> KeepBranches = [];
        public readonly List<string> Inputs = [];
    }

    private static readonly string[] GateCategories = ["new-failures", "flaky", "duration-regression", "behaviour-change"];

    // ─── gate ──────────────────────────────────────────────────

    /// <summary>
    /// The gate: exit 1 on what the ledger says is <i>new</i>, and a reading of everything else. A gate
    /// that fails on any red cannot tell a regression from the test that has flipped for a month, and a
    /// team that cannot tell them apart learns to ignore red. Below the minimum runs the statistical
    /// verdicts are advisory - printed, never tripped on - because the ledger does not have them yet.
    /// </summary>
    private static int Gate(Args args, Func<string, string?> getEnv, TextWriter @out, TextWriter error)
    {
        if (args.Inputs.Count != 1)
        {
            error.WriteLine("gate takes one report: kronikol history gate <report|dir> [--fail-on new-failures,flaky,duration-regression,behaviour-change]");
            return 2;
        }

        var categories = (args.FailOn ?? "new-failures").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(c => c.ToLowerInvariant()).Distinct().ToArray();
        var unknown = categories.Where(c => !GateCategories.Contains(c, StringComparer.Ordinal)).ToArray();
        if (unknown.Length > 0)
        {
            error.WriteLine($"--fail-on does not know {string.Join(", ", unknown)}. It takes a comma list of: {string.Join(", ", GateCategories)}.");
            return 2;
        }

        // A folder that could not be listed may hold another report, and one that was not read is never a pass.
        var looked = QueryCommand.LookForReport(args.Inputs[0], error);
        if (looked.Report is null || looked.Unlisted is not null || LoadReport(looked.Report, error) is not { } index)
            return 2;
        using var loaded = index;
        if (looked.Below)
            error.WriteLine($"Reading {looked.Report}, the only report under {args.Inputs[0]}");
        // As record says of a fragment: what the newer one changed, an ids' computation or a suite found, this tool reads as something new.
        if (NewerThanTool(index.KronikolVersion))
            error.WriteLine($"! a report newer than this tool, gated as this tool reads it: written by Kronikol {HistoryVersions.Parse(index.KronikolVersion)}, this is Kronikol.Tool {Commands.Version}. {MoveTheTool(index.KronikolVersion)}");

        var ledgerPath = Locate(args.Ledger, index.Directory, getEnv, error, mustExist: true);
        if (ledgerPath is null)
            return 2;

        var read = HistoryLedgerReader.Read(ledgerPath, ReportHistory.ReadWindow(args.Window ?? DefaultWindow, index));
        if (read.Ledger is not { } ledger)
        {
            error.WriteLine(read.Message);
            return 1;
        }

        // A merged report of several test projects is a run a project, each judged by that project's runs (#152).
        if (!ReportHistory.TryBuildEach(index, args.Suite, error, out var runs))
            return 2;
        var aliases = LoadAliasesOrNull(ledgerPath);
        // A run gated once it is recorded is read as it was before: never against its own line (#230).
        runs = ReportHistory.InLedger(ledger, runs, aliases);

        var quarantine = LoadQuarantineOrNull(ledgerPath);
        var defaults = new HistoryAnalysisOptions();
        var verdicts = HistorySuites.Analyse(ledger, runs, new HistoryAnalysisOptions
        {
            Window = args.Window ?? DefaultWindow,
            MinRuns = args.MinRuns ?? defaults.MinRuns,
            FlakyRate = args.FlakyThreshold ?? defaults.FlakyRate,
            SlowerBy = args.SlowerBy ?? defaults.SlowerBy,
            SlowerMinMs = args.SlowerMinMs ?? defaults.SlowerMinMs,
            AlternatingRuns = args.AlternatingRuns ?? defaults.AlternatingRuns,
            CountRuns = args.CountRuns ?? defaults.CountRuns,
            DegradedBy = args.DegradedBy ?? defaults.DegradedBy,
            // A pull request build reads against the branch it targets, as the run itself did.
            Branch = args.Branch ?? CiMetadataDetector.PullRequestTarget(getEnv)
        }, quarantine, aliases);

        // The report's scenarios, or with --suite the ones of that suite: what is judged, and what the pass rate is of.
        var judged = runs.SelectMany(r => r.Rows).Order().Select(row => index.Scenarios[row]).ToList();
        var rows = judged.Select(s => (Scenario: s, Entry: verdicts.At(s.Ordinal, s.StableId))).Where(p => p.Entry is not null).ToList();
        bool Free(ScenarioHistory e) => !e.Has(HistoryVerdictKind.Quarantined);
        var newFailures = rows.Where(r => r.Entry!.Current == HistoryFormat.Failed && Free(r.Entry) && !r.Entry.Has(HistoryVerdictKind.Flaky)
                                          && (r.Entry.Has(HistoryVerdictKind.Broke) || r.Entry.Has(HistoryVerdictKind.New) || r.Entry.Has(HistoryVerdictKind.Unknown))).ToList();
        var flaky = rows.Where(r => Free(r.Entry!) && r.Entry!.Has(HistoryVerdictKind.Flaky)).ToList();
        var slower = rows.Where(r => Free(r.Entry!) && r.Entry!.Has(HistoryVerdictKind.Slower)).ToList();
        var changed = rows.Where(r => Free(r.Entry!) && r.Entry!.Has(HistoryVerdictKind.BehaviourChanged)).ToList();
        var quarantined = rows.Where(r => !Free(r.Entry!)).ToList();
        // The tests' pass rate: a scenario that is not a test (an ingest's fold) passed nothing (plans/RUN_WINDOW_PLAN.md R1).
        var passed = judged.Count(s => !s.NotATest && s.Result.Equals("Passed", StringComparison.OrdinalIgnoreCase));
        var failed = judged.Count(s => !s.NotATest && s.Failed);
        var passRate = passed + failed == 0 ? 1.0 : (double)passed / (passed + failed);

        @out.WriteLine($"history: {HistorySummary.Line(verdicts)}");
        foreach (var suite in verdicts.BySuite)
            @out.WriteLine($"  {HistorySuites.Name(suite.Suite)}: {HistorySummary.Line(suite)}");
        @out.WriteLine($"ledger: {ledgerPath} · stream {verdicts.Stream} · run {verdicts.RunId}" + (ReportHistory.WithoutCalls(runs) is { } without ? $" · {ReportHistory.WhyNoFragment(index, args.Suite)[2..]}, behaviour verdicts off{without}" : ""));
        // Each suite's own: one with too few runs holds back its own statistical verdicts and no other's.
        foreach (var part in verdicts.BySuite.Count > 0 ? verdicts.BySuite : [verdicts])
        {
            var whose = verdicts.BySuite.Count > 0 ? HistorySuites.Name(part.Suite) + ": " : "";
            if (part.ColdStart)
                @out.WriteLine($"advisory: {whose}{part.ColdStartMessage}; flaky, duration-regression and behaviour-change do not trip the gate {(whose.Length > 0 ? "for it " : "")}yet");
            // A build must not fail for the machine's bad day, and must be told that the gate looked.
            if (HistorySummary.Degraded(part.Runs[^1]) is { } degraded)
                @out.WriteLine($"advisory: {whose}this run is {degraded}; no duration-regression is read in a degraded run (--degraded-by 0 switches that off)");
        }
        var cold = runs.Zip(verdicts.BySuite.Count > 0 ? verdicts.BySuite : [verdicts]).Where(p => p.Second.ColdStart).SelectMany(p => p.First.Rows).ToHashSet();
        int Settled(List<(ScenarioEntry Scenario, ScenarioHistory? Entry)> list) => list.Count(r => !cold.Contains(r.Scenario.Ordinal));

        void Section(string name, List<(ScenarioEntry Scenario, ScenarioHistory? Entry)> list)
        {
            @out.WriteLine($"{name}: {list.Count}");
            foreach (var (scenario, entry) in list.Take(50))
                @out.WriteLine($"  {scenario.Address}  {scenario.FeatureName} › {scenario.Name}{scenario.InSuite}  {HistoryVerdictNames.Name(entry!.Primary)} — {QueryWriter.OneLine(entry.Evidence, 160)}");
            if (list.Count > 50)
                @out.WriteLine($"  … and {list.Count - 50} more");
        }

        Section("new-failures", newFailures);
        Section("flaky", flaky);
        Section("duration-regression", slower);
        Section("behaviour-change", changed);
        Section("quarantined", quarantined);
        var otherFailures = rows.Where(r => r.Entry!.Current == HistoryFormat.Failed && !newFailures.Contains(r) && !flaky.Contains(r) && !quarantined.Contains(r)).ToList();
        if (otherFailures.Count > 0)
            Section("already-failing", otherFailures);
        @out.WriteLine($"pass rate {passRate.ToString("0.00", CultureInfo.InvariantCulture)}" + (args.MinPassRate is { } min ? $" (min {min.ToString("0.00", CultureInfo.InvariantCulture)})" : ""));

        var tripped = new List<string>();
        if (categories.Contains("new-failures") && newFailures.Count > args.MaxNewFailures)
            tripped.Add($"new-failures {newFailures.Count} > {args.MaxNewFailures}");
        if (args.MinPassRate is { } minimum && passRate < minimum)
            tripped.Add($"pass rate {passRate.ToString("0.00", CultureInfo.InvariantCulture)} < {minimum.ToString("0.00", CultureInfo.InvariantCulture)}");
        if (categories.Contains("flaky") && Settled(flaky) is > 0 and var flaking) tripped.Add($"flaky {flaking}");
        if (categories.Contains("duration-regression") && Settled(slower) is > 0 and var slowed) tripped.Add($"duration-regression {slowed}");
        if (categories.Contains("behaviour-change") && Settled(changed) is > 0 and var moved) tripped.Add($"behaviour-change {moved}");

        if (tripped.Count == 0)
        {
            @out.WriteLine("gate: passed");
            return 0;
        }

        @out.WriteLine($"gate: FAILED ({string.Join("; ", tripped)})");
        return 1;
    }

    private static ReportIndex? LoadReport(string path, TextWriter error)
    {
        if (QueryCommand.ResolveReport(path, error) is not { } resolved)
            return null;
        ReportIndex index;
        try
        {
            index = ReportScanner.Scan(resolved);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            error.WriteLine($"Could not read {resolved}: {exception.Message}");
            return null;
        }
        return ReportGate.Refuse(index, resolved, error) is null ? index : null;
    }

    private static HistoryQuarantineList? LoadQuarantineOrNull(string ledgerPath)
    {
        try { return HistoryQuarantineList.Load(HistoryQuarantineList.PathBeside(ledgerPath)); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or FormatException or JsonException) { return null; }
    }

    private static HistoryAliases? LoadAliasesOrNull(string ledgerPath)
    {
        try { return HistoryAliases.Load(HistoryAliases.PathBeside(ledgerPath)); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or FormatException or JsonException) { return null; }
    }

    // ─── quarantine ────────────────────────────────────────────

    private static int Quarantine(Args args, Func<string, string?> getEnv, TextWriter @out, TextWriter error)
    {
        var ledgerPath = Locate(args.Ledger, null, getEnv, error, mustExist: false);
        if (ledgerPath is null)
            return 2;
        var path = HistoryQuarantineList.PathBeside(ledgerPath);

        HistoryQuarantineList list;
        try
        {
            list = HistoryQuarantineList.Load(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or FormatException or JsonException)
        {
            error.WriteLine($"Could not read {path}: {exception.Message}");
            return 1;
        }

        if (args.List)
        {
            if (list.Entries.Count == 0)
            {
                @out.WriteLine("nothing is quarantined");
                return 0;
            }
            var today = DateOnly.FromDateTime(DateTime.UtcNow);
            foreach (var entry in list.Entries)
                @out.WriteLine($"{entry.StableId}  {entry.Reason}" + (entry.AddedBy is { } by ? $"  by {by}" : "") + $"  since {Day(entry.AddedOn)}"
                               + (entry.Until is { } until ? $"  until {Day(until)}" + (entry.AppliesOn(today) ? "" : "  (expired)") : ""));
            return 0;
        }

        if (args.Inputs.Count != 1 || ParseStableId(args.Inputs[0]) is not { } id)
        {
            error.WriteLine("Which scenario? Pass its stableId (16 hex, with or without the sid: prefix) - kronikol query history <report> s3 prints it. Or --list.");
            return 2;
        }

        if (args.Release)
        {
            var removed = list.Release(id);
            var told = new List<string>();
            // The one made before the scenario's suite was found is under the id it had then, and every report shows the one it has now (#194). One
            // entry was of the test of that name of each project without a suite: the others keep it, those that have a suite by now under the ids theirs
            // have, and one that has none yet as it is.
            var ledger = File.Exists(ledgerPath) ? HistoryLedgerReader.Read(ledgerPath, 1).Ledger : null;
            var ids = ledger?.EarlierIds() ?? [];
            foreach (var was in ids.Where(known => known.Now == id).Select(known => known.Was).Distinct(StringComparer.Ordinal).ToList())
            {
                if (list.Entries.FirstOrDefault(e => string.Equals(e.StableId, was, StringComparison.Ordinal)) is not { } entry || entry.ReleasedFor.Contains(id, StringComparer.Ordinal))
                    continue;
                removed = true;
                told.Add($"  its entry was made under {was}, the id it had before its suite was found");
                var its = ids.Where(known => known.Was == was).ToList();
                foreach (var (_, now, suite) in its.Where(known => known.Now != id && !entry.ReleasedFor.Contains(known.Now, StringComparer.Ordinal) && list.Entries.All(e => e.StableId != known.Now)))
                {
                    list.Add(now, entry.Reason, entry.AddedBy, entry.AddedOn, entry.Until);
                    told.Add($"  {now} of {HistorySuites.Name(suite)} was set aside by the same entry, and still is");
                }
                if (ledger!.IsOneWithoutASuite(was, LoadAliasesOrNull(ledgerPath)))
                {
                    list.ReleaseFor(was, its.Select(known => known.Now));
                    told.Add("  it stays for the test of that name of a project whose runs are recorded without a suite");
                }
                else
                {
                    list.Release(was);
                }
            }
            list.Save(path);
            @out.WriteLine(removed ? $"released {id}" : $"{id} was not quarantined");
            told.ForEach(@out.WriteLine);
            // An entry from before that no line of the ledger says the scenario of: it holds for the run that says so itself, and only its own id releases it.
            var known = (ledger?.Rosters ?? []).Where(roster => roster.Suite is not null).SelectMany(roster => roster.Ids).Concat(ids.Select(known => known.Was)).ToHashSet(StringComparer.Ordinal);
            if (!removed && list.Entries.Where(e => !known.Contains(e.StableId)).ToList() is { Count: > 0 } strangers)
                @out.WriteLine($"  {Counted(strangers.Count, "entry", "entries")} under an id this ledger says nothing of, as one made before its scenario's suite was found can be, and that id releases it: "
                               + string.Join(", ", strangers.Select(e => $"{e.StableId} ({e.Reason})")));
            return 0;
        }

        if (string.IsNullOrWhiteSpace(args.Reason))
        {
            error.WriteLine("A quarantine needs --reason: the ticket, the sentence a reviewer will read in the diff.");
            return 2;
        }

        list.Add(id, args.Reason.Trim(), args.By, DateOnly.FromDateTime(DateTime.UtcNow), args.Until);
        list.Save(path);
        @out.WriteLine($"quarantined {id}: {args.Reason.Trim()}" + (args.Until is { } u ? $" until {Day(u)}" : "") + $" → {path}");
        @out.WriteLine("It still runs and still records; it carries the quarantined verdict and does not trip the gate. Commit the file.");
        return 0;
    }

    /// <summary>What a ledger says the ids of its scenarios were before (<see cref="HistoryLedger.EarlierIds"/>); nothing where there is none to read.</summary>
    private static IReadOnlyList<(string Was, string Now, string? Suite)> EarlierIdsIn(string ledgerPath) =>
        File.Exists(ledgerPath) ? HistoryLedgerReader.Read(ledgerPath, 1).Ledger?.EarlierIds() ?? [] : [];

    /// <summary>A day as the quarantine file writes it, the same on every machine: a Thai one wrote 2569 for 2026 until 4.7.3.</summary>
    private static string Day(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string? ParseStableId(string text)
    {
        var id = text.StartsWith("sid:", StringComparison.OrdinalIgnoreCase) ? text[4..] : text;
        return id.Length == 16 && id.All(char.IsAsciiHexDigitLower) ? id : null;
    }

    // ─── rename ────────────────────────────────────────────────

    private static int Rename(Args args, Func<string, string?> getEnv, TextWriter @out, TextWriter error)
    {
        if (args.Inputs.Count != 2 || ParseStableId(args.Inputs[0]) is not { } oldId || ParseStableId(args.Inputs[1]) is not { } newId)
        {
            error.WriteLine("rename takes two stableIds: kronikol history rename <old> <new>");
            return 2;
        }

        var ledgerPath = Locate(args.Ledger, null, getEnv, error, mustExist: false);
        if (ledgerPath is null)
            return 2;
        var path = HistoryAliases.PathBeside(ledgerPath);
        try
        {
            var aliases = HistoryAliases.Load(path);
            aliases.Add(oldId, newId);
            aliases.Save(path);
            @out.WriteLine($"aliased {oldId} → {newId} in {path}; history recorded under the old id now reads as the new one. Commit the file.");
            // The entry stays with the id, which a new test may take: carried over, it would hide the break of whichever of the two it is not of.
            var its = EarlierIdsIn(ledgerPath).Where(known => known.Now == oldId).Select(known => known.Was).Append(oldId).ToHashSet(StringComparer.Ordinal);
            if (LoadQuarantineOrNull(ledgerPath)?.Entries.Any(e => its.Contains(e.StableId)) == true)
                @out.WriteLine($"{oldId} is quarantined, and {newId} is not: kronikol history quarantine {newId} --reason TEXT, and quarantine {oldId} --release");
            return 0;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or FormatException or JsonException)
        {
            error.WriteLine($"Could not update {path}: {exception.Message}");
            return 1;
        }
    }

    /// <summary>
    /// Scenarios that look renamed between the previous full roster and a new one: an id present only
    /// on one side whose feature and name match an id present only on the other. Returned as
    /// (old, new) pairs; ambiguous names are left alone.
    /// </summary>
    internal static IReadOnlyList<(string OldId, string NewId, string Name)> SuggestRenames(HistoryRoster previous, HistoryRoster current)
    {
        var currentIds = new HashSet<string>(current.Ids, StringComparer.Ordinal);
        var previousIds = new HashSet<string>(previous.Ids, StringComparer.Ordinal);
        var gone = previous.Entries().Where(e => !currentIds.Contains(e.StableId)).GroupBy(e => (e.Feature, e.Name)).Where(g => g.Count() == 1).ToDictionary(g => g.Key, g => g.Single());
        var arrived = current.Entries().Where(e => !previousIds.Contains(e.StableId)).GroupBy(e => (e.Feature, e.Name)).Where(g => g.Count() == 1).ToDictionary(g => g.Key, g => g.Single());
        return gone.Where(g => arrived.ContainsKey(g.Key))
            .Select(g => (g.Value.StableId, arrived[g.Key].StableId, $"{g.Key.Feature} › {g.Key.Name}"))
            .OrderBy(p => p.Item3, StringComparer.Ordinal)
            .ToArray();
    }

    // ─── doctor ────────────────────────────────────────────────

    private static string Counted(int count, string noun, string? several = null) => $"{count.ToString(CultureInfo.InvariantCulture)} {(count == 1 ? noun : several ?? noun + "s")}";

    private static int Doctor(Args args, Func<string, string?> getEnv, TextWriter @out, TextWriter error)
    {
        var problems = 0;
        void Line(bool ok, string text)
        {
            if (!ok) problems++;
            @out.WriteLine((ok ? "ok       " : "problem  ") + text);
        }

        var env = getEnv(HistoryFormat.EnvironmentVariable);
        @out.WriteLine($"env      {HistoryFormat.EnvironmentVariable}={(string.IsNullOrEmpty(env) ? "(unset)" : env)}");

        // Asked about a reports directory, the kept runs are answered for whatever the ledger's state:
        // they do not depend on it, and KeepRuns works with history switched off.
        var askedAboutReports = args.Inputs.Any(Directory.Exists);
        var ledgerPath = Locate(args.Ledger, null, getEnv, askedAboutReports ? TextWriter.Null : error, mustExist: false);
        if (ledgerPath is null)
        {
            if (!askedAboutReports)
                return 2;
            @out.WriteLine("         no ledger to check: history is switched off here, or nothing names one");
            ReportsDirectories();
            @out.WriteLine(problems == 0 ? "doctor: healthy" : $"doctor: {problems} problem(s)");
            return problems == 0 ? 0 : 1;
        }
        if (!File.Exists(ledgerPath))
        {
            Line(false, $"ledger {ledgerPath} does not exist yet - run kronikol history init, or record a run");
            return 1;
        }

        var read = HistoryLedgerReader.Read(ledgerPath, 0);
        if (read.Ledger is not { } ledger)
        {
            Line(false, $"ledger {ledgerPath}: {read.Message}");
            return 1;
        }

        Line(true, $"ledger {ledgerPath} · format v{ledger.Version?.ToString(CultureInfo.InvariantCulture) ?? "?"} · written by Kronikol {ledger.Generator ?? "?"}");
        Line(ledger.Stats.DamagedLines == 0, ledger.Stats.DamagedLines == 0
            ? $"{ledger.Stats.LinesScanned} lines, none damaged"
            : $"{ledger.Stats.DamagedLines} damaged line(s) of {ledger.Stats.LinesScanned} - kronikol history verify names them, compact rewrites without them");
        // A newer Kronikol's kind of line is no damage: read past, and kept by prune and compact (#192 R1).
        if (ledger.Stats.OtherLines > 0)
            Line(true, $"{ledger.Stats.OtherLines.ToString(CultureInfo.InvariantCulture)} line{(ledger.Stats.OtherLines == 1 ? "" : "s")} of a kind this Kronikol does not know, a newer one's, read past and kept");
        var suites = ledger.Suites;
        var runs = suites.Sum(s => ledger.Runs(s).Count);
        Line(true, $"{suites.Count} suite{(suites.Count == 1 ? "" : "s")}, {runs} runs, {ledger.Rosters.Count} rosters");
        // Lines from before 5.38.0 name their calls themselves, over and over; they read the same written smaller (#246).
        if (HistoryLedgerWriter.WouldWriteSmaller(ledgerPath) is > 0 and var larger)
            Line(true, $"{larger.ToString(CultureInfo.InvariantCulture)} run{(larger == 1 ? "" : "s")} still in the larger form of an earlier Kronikol - kronikol history compact writes them smaller, and no verdict changes");
        foreach (var suite in suites)
        {
            var list = ledger.Runs(suite);
            var partial = list.Count(r => r.Partial == true);
            var streams = list.Select(r => r.Stream).Distinct(StringComparer.Ordinal).ToArray();
            @out.WriteLine($"         {HistorySuites.Name(suite)}: {list.Count} runs, streams {string.Join(", ", streams)}" + (partial > 0 ? $", {partial} partial" : ""));
        }
        // Of the runs recorded with no suite, a name helps the ones a Kronikol that finds every project's had none to find for. Setting one for
        // the others would start their project's history again: they are read among its suite's once it is found (#194).
        var unnamed = ledger.Runs(null).ToLookup(HistoryLedger.IsFromBeforeSuitesWereFound);
        if (unnamed[true].Count() is var before and > 0)
            Line(true, $"{Counted(before, "run")} recorded with no suite by a Kronikol that did not find every project's: read among their own suite's once their project runs on {HistoryFormat.SuitesFoundSince} or later");
        if (unnamed[false].Count() is var nameless and > 0)
            Line(false, $"{Counted(nameless, "run")} recorded with no suite, which {(nameless == 1 ? "shares its" : "share their")} history with every other recorded with none: set ReportConfigurationOptions.SuiteName, or give the ingest its --suite");

        var findings = HistoryLedgerReader.Verify(ledgerPath);
        Line(findings.Count == 0, findings.Count == 0 ? "structure verified" : $"{findings.Count} structural finding(s) - kronikol history verify");
        if (HistoryLedgerWriter.CutShort(ledgerPath) is { } cutShort)
            Line(false, cutShort);
        if (new FileInfo(ledgerPath).Length is >= HistoryFormat.LargeLedger and var bytes)
            Line(true, $"{Megabytes(bytes)}, which every run reads whole, and GitHub refuses a push that holds a file over 100 MiB - kronikol history prune --max-size {HistoryFormat.LargeLedger / 1048576}MB holds it to a size");

        var directory = Path.GetDirectoryName(ledgerPath)!;
        var attributesDirectory = string.Equals(Path.GetFileName(directory), HistoryFormat.DirectoryName, StringComparison.Ordinal) ? Path.GetDirectoryName(directory) ?? directory : directory;
        var attributes = Path.Combine(attributesDirectory, ".gitattributes");
        var hasAttribute = File.Exists(attributes) && File.ReadAllText(attributes).Contains("history.jsonl", StringComparison.Ordinal);
        Line(hasAttribute, hasAttribute
            ? $"merge=union attribute present in {attributes}"
            : $"merge=union attribute missing from {attributes} - two branches that both appended will conflict; kronikol history init adds it");

        var quarantinePath = HistoryQuarantineList.PathBeside(ledgerPath);
        try
        {
            var quarantine = HistoryQuarantineList.Load(quarantinePath);
            var today = DateOnly.FromDateTime(DateTime.UtcNow);
            var expired = quarantine.Entries.Where(e => !e.AppliesOn(today)).ToList();
            Line(expired.Count == 0, quarantine.Entries.Count == 0
                ? "no quarantine list"
                : $"{quarantine.Entries.Count} quarantined" + (expired.Count == 0 ? "" : $", {expired.Count} expired - release them: " + string.Join(", ", expired.Select(e => e.StableId))));

            // One made under an id from before its scenario had a suite holds still, for the test that had it of every project: each is named, so
            // that it can be made again under the ids they have.
            var known = ledger.EarlierIds();
            var ofNow = quarantine.Entries.Select(e => e.StableId).ToHashSet(StringComparer.Ordinal);
            var moved = quarantine.Entries.Except(expired).Select(e => (e.StableId, Now: known.Where(id => id.Was == e.StableId && !ofNow.Contains(id.Now) && !e.ReleasedFor.Contains(id.Now, StringComparer.Ordinal)).Select(id => $"{id.Now} of {HistorySuites.Name(id.Suite)}").ToList()))
                .Where(e => e.Now.Count > 0).ToList();
            if (moved.Count > 0)
                Line(true, $"{moved.Count.ToString(CultureInfo.InvariantCulture)} quarantined under an id from before the suite was found, which holds still: "
                           + string.Join(", ", moved.Select(e => $"{e.StableId} is now {string.Join(" and ", e.Now)}")));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or FormatException or JsonException)
        {
            Line(false, $"quarantine list {quarantinePath} could not be read: {exception.Message}");
        }

        var aliasPath = HistoryAliases.PathBeside(ledgerPath);
        try
        {
            var aliases = HistoryAliases.Load(aliasPath);
            Line(true, aliases.Mappings.Count == 0 ? "no rename aliases" : $"{aliases.Mappings.Count} rename alias(es)");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or FormatException or JsonException)
        {
            Line(false, $"alias file {aliasPath} could not be read: {exception.Message}");
        }

        // A reports directory, when one is named: the runs it keeps, and what a killed rotation left. The
        // rotation resumes on the next run (a staging folder holding Run.json is complete and is published;
        // one matching the newest run is carried on with), so what is named here is what neither rule
        // explains - and nothing prunes it or offers it to --run until a person has looked.
        ReportsDirectories();

        @out.WriteLine(problems == 0 ? "doctor: healthy" : $"doctor: {problems} problem(s)");
        return problems == 0 ? 0 : 1;

        void ReportsDirectories()
        {
            foreach (var reports in args.Inputs.Where(Directory.Exists))
            {
                var retained = Kronikol.Reports.ReportFolders.RetainedRuns(reports);
                var unfinished = Kronikol.Reports.ReportFolders.Unfinished(reports);
                Line(unfinished.Count == 0, $"{reports}: {retained.Count} run{(retained.Count == 1 ? "" : "s")} retained"
                    + (retained.FirstOrDefault(r => r.Manifest.Failed > 0) is { } failed ? $", the newest failing one {Path.GetFileName(failed.Directory)} ({failed.Manifest.Failed} failed)" : "")
                    + (unfinished.Count == 0 ? "" : $"; {unfinished.Count} left by an interrupted rotation, never pruned and never offered to --run: {string.Join(", ", unfinished.Select(Path.GetFileName))} - the next run resumes what it can, delete the rest"));
            }
        }
    }

    // ─── import ────────────────────────────────────────────────

    private static int Import(Args args, Func<string, string?> getEnv, TextWriter @out, TextWriter error)
    {
        if (args.Inputs.Count == 0)
        {
            error.WriteLine("Nothing to import. Pass reports directories or files: kronikol history import <report|dir>... [--from-ctrf|--from-allure]");
            return 2;
        }
        if (args.FromCtrf && args.FromAllure)
        {
            error.WriteLine("--from-ctrf and --from-allure name two formats; pass one.");
            return 2;
        }

        var ledgerPath = Locate(args.Ledger, FirstInputDirectory(args.Inputs), getEnv, error, mustExist: false);
        if (ledgerPath is null)
            return 2;

        var reports = new List<ImportedReport>();
        var staged = 0;
        var failed = 0;
        foreach (var input in args.Inputs)
        {
            try
            {
                if (args.FromCtrf) reports.AddRange(ImportCtrf(input, args, error, ref failed).Select(run => ImportedReport.Of(input, run)));
                else if (args.FromAllure) reports.AddRange(ImportAllure(input, args, error).Select(run => ImportedReport.Of(input, run)));
                else reports.AddRange(ImportKronikol(input, args, error, ref staged, ref failed));
            }
            catch (Exception exception) when (IsAReadFailure(exception))
            {
                error.WriteLine($"Skipped {input}: {exception.Message}");
                failed++;
            }
        }

        if (staged > 0)
            @out.WriteLine($"{staged} report(s) of an unfinished rotation left alone (under {RunsFolderName}/{ReportFolders.IncomingPrefix}*, which kronikol history doctor names)");

        if (reports.Count == 0)
        {
            // Where one was found and not taken, that has been said.
            if (failed == 0)
                error.WriteLine(args.FromCtrf ? "No CTRF document found under the inputs (a *.json with reportFormat CTRF)."
                    : args.FromAllure ? "No Allure results found under the inputs (*-result.json)."
                    : "No TestRunReport.json or TestRunReport.krkl found under the inputs.");
            return failed > 0 ? 1 : 2;
        }

        HistoryLedgerSession session;
        try
        {
            session = HistoryLedgerSession.Open(ledgerPath, Commands.Version, HistoryLockBudget.Patient);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            error.WriteLine($"Could not open the ledger at {ledgerPath}: {exception.Message}");
            return 1;
        }
        using var opened = session;
        // The ledger as the run added before left it: each run is judged by the runs before it, those of this import among them.
        var held = session.Ledger;

        // Kronikol's own reports are made runs of; a CTRF document or a folder of Allure results is one as it is.
        var severalRuns = new List<ImportedReport>();
        var runs = args.FromCtrf || args.FromAllure ? [.. reports.Select(r => new RunToImport([new ShardToImport(r.Fragment, [], r.Fragment.Run.Suite)]))] : RunsOf(reports, held, args, severalRuns, @out);

        // Each process counts once, as record counts the fragments (#231): where its own report is, and else as what a later one wrote down of it. That can be
        // another suite's that wrote into the same folder: what it failed is that suite's, and imported under it.
        var given = GivenBy(runs.SelectMany(run => run.Shards).Select(shard => ((object)shard, shard.Top, shard.Earlier, shard.Suite)));
        var lacking = new List<(string Id, EarlierProcess Process)>();
        foreach (var shard in runs.SelectMany(run => run.Shards).Where(shard => shard.Top.EarlierProcesses.Count > 0).ToList())
        {
            var legs = RunLegs.Of(shard.Top, shard.Earlier, given, shard);
            lacking.AddRange(legs.Lacking.Select(process => (shard.Top.Run.Id, process)));
            foreach (var leg in legs.Legs.Where(leg => !string.Equals(leg.Fragment.Run.Suite, shard.Top.Run.Suite, StringComparison.Ordinal) && !string.Equals(leg.Fragment.Run.Suite, shard.Suite, StringComparison.Ordinal)))
            {
                var its = runs.Find(run => run.Is(leg.Fragment.Run)) ?? new RunToImport([]);
                if (its.IsEmpty)
                    runs.Add(its);
                its.Beside.Add(leg);
            }
        }

        var target = CiMetadataDetector.PullRequestTarget(getEnv);
        // Said once the file has been written: until then none of them is imported.
        var said = new List<string>();
        var imported = 0;
        var duplicates = 0;
        foreach (var toImport in runs.OrderBy(r => r.At))
        {
            // What only the ledger knows, the consumer's earlier patterns, is bridged from each report's raw calls before they are laid
            // together, as record bridges a fragment's (#192 R1): the runs imported before this one are among the ledger's too.
            HistoryFragment InItsLedger(HistoryFragment attempt) => attempt.RawCalls is null
                ? attempt
                : attempt with { Run = ReportHistory.Bridged(attempt.Run, attempt.Roster, attempt.RawCalls, held, LoadAliasesOrNull(ledgerPath)) };
            // The legs of each folder, as record makes them of its fragments (#231): another target framework's report beneath the one on top is no attempt
            // before it. Another suite's is its own run, and is imported as one.
            var legs = toImport.Shards.SelectMany(shard => RunLegs.Of(InItsLedger(shard.Top), shard.Earlier.Select(InItsLedger), given, shard).Legs
                .Where(leg => string.Equals(leg.Fragment.Run.Suite, shard.Suite, StringComparison.Ordinal))).Concat(toImport.Beside).ToList();
            var folded = HistoryFold.Fold(legs.Select(leg => leg.Fragment))[0];
            var (roster, run, shapes) = folded;

            // As the run reads it: with the runs its project recorded while Kronikol did not find its suite, where it is newly found (#194).
            var asRead = held?.For(run, roster, LoadAliasesOrNull(ledgerPath), run.PartialThreshold ?? 0.10);
            // The previous roster as its ids now are, through the alias file and the ids Kronikol itself changed (Q15).
            var previous = LastFullRoster(asRead, run);
            if (previous is not null && HistoryAliases.With(LoadAliasesOrNull(ledgerPath), [run]) is { } known)
                previous = known.Apply(previous);
            var line = run.Partial is null ? run with { Partial = HistoryAnalyzer.IsPartial(roster, previous, run.PartialThreshold ?? 0.10) } : run;
            // A fragment bridges every rule Kronikol keeps; the ledger's line keeps only what its windows need, as record's does.
            if (asRead is not null)
                line = asRead.LineOf(line, new[] { line.Stream, target }.OfType<string>(), DefaultWindow, LoadAliasesOrNull(ledgerPath));
            var result = session.Add(roster, line, shapes);
            var label = $"{run.Id}  {HistorySuites.Name(run.Suite)}  {Scenarios(line)}"
                        + (legs.Count > 1 ? $" from {legs.Count.ToString(CultureInfo.InvariantCulture)} shards" : "")
                        + (legs.Max(leg => leg.Processes) is var tries and > 1 ? $", {tries.ToString(CultureInfo.InvariantCulture)} attempts" : "")
                        + $"  {run.At.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture)}";
            switch (result.Outcome)
            {
                case HistoryAppendOutcome.Appended:
                    imported++;
                    said.Add($"imported   {label}" + (folded.Note is { } note ? $"{Environment.NewLine}  ! {note}" : ""));
                    foreach (var lacks in WhatIsLacking(lacking.Where(l => l.Id == run.Id && l.Process.Suite == run.Suite).Select(l => l.Process), "report", hasLine: true))
                        said.Add(lacks);
                    break;
                case HistoryAppendOutcome.Duplicate: duplicates++; said.Add($"duplicate  {label}"); break;
                case HistoryAppendOutcome.Dropped: duplicates++; said.Add($"dropped    {label}  (in the ledger before, and dropped from it since)"); break;
                default: failed++; error.WriteLine($"not imported  {label}: {result.Message}"); break;
            }
        }

        try
        {
            session.Save();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            error.WriteLine($"not imported  {Count(imported, "run")}: could not write the ledger at {ledgerPath}: {exception.Message}");
            (failed, imported) = (failed + imported, 0);
            said.RemoveAll(l => l.StartsWith("imported ", StringComparison.Ordinal));
        }
        foreach (var line in said)
            @out.WriteLine(line);

        foreach (var lacks in lacking.Where(l => !runs.Exists(run => run.Is(l.Id, l.Process.Suite))).GroupBy(l => (l.Id, l.Process.Suite)).SelectMany(run => WhatIsLacking(run.Select(l => l.Process), "report", hasLine: false)))
            @out.WriteLine(lacks);
        @out.WriteLine($"{imported} run(s) imported, {duplicates} already there, {failed} failed{(severalRuns.Count > 0 ? $", {severalRuns.Count} not imported" : "")} → {ledgerPath}");
        @out.WriteLine("Imported runs carry results, attempts and durations; behaviour verdicts need the History.run.json a Kronikol run writes.");
        // A merge of several runs beside the runs themselves is one more copy of them. One whose runs are not there, or that has a shard none of
        // their lines has, its own report being gone, was left out of the ledger. One that says whose each scenario is, is asked of that suite's
        // lines: another's hold tests of the same names under the same ids (#152).
        var missing = false;
        foreach (var merge in severalRuns)
        {
            var (ids, suite) = (merge.Fragment.Run.Ids!, merge.Fragment.Run.Suite);
            var lines = ids.Select(held.RunsWith).ToList();
            var its = lines.Select(line => line.Where(run => suite is null || run.Suite == suite).ToList()).ToList();
            missing |= ids.Where((id, i) => lines[i].Count == 0 && !held.Dropped.Contains(id)).Any();
            // One of its runs may have been in the ledger and left it since, which a run does a suite at a time: then there is no line to ask,
            // for what of the merge is its.
            if (ids.Where((id, i) => its[i].Count == 0 && held.Dropped.Contains(id)).Any())
                continue;
            var lost = LostOf(merge, [.. its.SelectMany(line => line).Select(line => held.Roster(line.RosterHash)).OfType<HistoryRoster>()]);
            missing |= lost.Count > 0;
            if (lost.Count > 0 && lines.TrueForAll(line => line.Count > 0))
                @out.WriteLine($"  ! {merge.Path}: {(lost.Count == 1 ? "1 scenario of it is" : $"{lost.Count.ToString(CultureInfo.InvariantCulture)} scenarios of it are")} in no line of those runs: {lost[0]}{(lost.Count > 1 ? " the first" : "")}");
        }
        return failed > 0 || missing ? 1 : 0;
    }

    /// <summary>
    /// The scenarios of a merge of several runs that are in none of <paramref name="rosters"/>, those runs' own, by what the merge calls them. One is
    /// there by its name; by its id, since a ledger can call it what a later run does; or by the id it has in a roster's suite, since a merge of
    /// two suites gives each scenario another.
    /// </summary>
    private static List<string> LostOf(ImportedReport merge, IReadOnlyList<HistoryRoster> rosters)
    {
        var called = rosters.SelectMany(roster => roster.Entries()).Select(entry => (entry.Feature, entry.Name)).ToHashSet();
        var ids = rosters.SelectMany(roster => roster.Ids).ToHashSet(StringComparer.Ordinal);
        var lost = merge.Fragment.Roster.Entries().Where(entry => !called.Contains((entry.Feature, entry.Name)) && !ids.Contains(entry.StableId)).ToList();
        if (lost.Count == 0)
            return [];

        // What an id is made of is not in the roster, so the report is read again for it, as a merge reads one. One that no merge
        // could read is judged by its names and ids alone.
        MergeableReport report;
        try { report = MergeableReportReader.ReadFile(merge.Path); }
        catch (Exception exception) when (exception is FormatException or JsonException or IOException or InvalidOperationException) { return [.. lost.Select(entry => entry.Name)]; }
        var suites = rosters.Select(roster => roster.Suite).Distinct(StringComparer.Ordinal).ToList();
        var there = report.Features.SelectMany(feature => feature.Scenarios
            .Where(scenario => suites.Exists(suite => ids.Contains(ScenarioStableId.Under(suite, feature, scenario))))
            .Select(scenario => ScenarioStableId.For(report.Suite, feature, scenario))).ToHashSet(StringComparer.Ordinal);
        return [.. lost.Where(entry => !there.Contains(entry.StableId)).Select(entry => entry.Name)];
    }

    /// <summary>
    /// A report to import: the run it describes, and what tells one report's scenarios from another's. A merged report of several test
    /// projects is one of these a project, each with the scenarios of its own suite (#152).
    /// </summary>
    /// <param name="Path">Where it was found.</param>
    /// <param name="Fragment">The run it describes: its fragment's line where the report has its fragment, else what the report gives.</param>
    /// <param name="Ran">Each scenario as it ran there, which a merge carries as it is and another run of the same tests does not repeat.</param>
    /// <param name="Started">When the report says its run began.</param>
    /// <param name="Ended">When it says it ended.</param>
    private sealed record ImportedReport(string Path, HistoryFragment Fragment, IReadOnlyList<RanScenario> Ran, DateTimeOffset? Started, DateTimeOffset? Ended)
    {
        /// <summary>The report's file, whichever of a data file's two names it has: a run kept from before 5.0.0 has the other.</summary>
        public string Name { get; } = System.IO.Path.GetFileNameWithoutExtension(Path);

        /// <summary>The run it is a report of: its suite and the id it goes by.</summary>
        public (string? Suite, string Id) Run => (Fragment.Run.Suite, Fragment.Run.Id);

        /// <summary>Whether the run's line is its own, with the calls it made, and not one made again from the report.</summary>
        public bool HasCalls => Fragment.Run.ShapeSet is not null;

        public ImportedReport Under(string id, IReadOnlyList<string>? ids) => this with { Fragment = Fragment with { Run = Fragment.Run with { Id = id, Ids = ids } } };

        public static ImportedReport Of(string path, (HistoryRoster Roster, HistoryRun Run) run) =>
            new(path, new HistoryFragment(HistoryFormat.Version, run.Roster, run.Run), [], null, null);
    }

    /// <summary>A scenario as it ran in a report's run: its id and result, how long it took, the id of one of its calls, null where it made none, and the tries it took.</summary>
    private readonly record struct RanScenario(string Id, string Result, long Ticks, string? Call, int? Attempt)
    {
        /// <summary>The most a merge by an earlier Kronikol cut off a duration, and more.</summary>
        private const long Cut = 10;

        /// <summary>Whether another report has it from the same run of the scenario.</summary>
        public bool Is(RanScenario other) => Math.Abs(Ticks - other.Ticks) <= Cut && string.Equals(Call, other.Call, StringComparison.Ordinal);

        /// <summary>
        /// How much it says that another report has it with this result, duration and call, in bits. A call is one run's alone. The next run of a
        /// test takes a tenth more or less, so a duration that is known to the microsecond leaves little to chance and one in whole
        /// milliseconds more, and a test that takes no time says nothing.
        /// </summary>
        public double Says => Call is not null ? Enough
            : Math.Log2(1 + 0.1 * Ticks / (Ticks % TimeSpan.TicksPerMillisecond is var part && part is > Cut and < TimeSpan.TicksPerMillisecond - Cut ? 2 * Cut : TimeSpan.TicksPerMillisecond));

        /// <summary>What it takes to believe it: a chance of one in a thousand.</summary>
        public const double Enough = 10;
    }

    /// <summary>One run to add: its shards, and what the reports of other suites that shared a folder with it write down of its processes (<see cref="Beside"/>).</summary>
    private sealed record RunToImport(IReadOnlyList<ShardToImport> Shards)
    {
        private IEnumerable<HistoryFragment> All => Shards.SelectMany(shard => shard.Earlier.Append(shard.Top)).Concat(Beside.Select(leg => leg.Fragment));

        public List<RunLeg> Beside { get; } = [];

        public bool IsEmpty => !All.Any();

        public DateTimeOffset At => All.Max(attempt => attempt.Run.At);

        public bool Is(HistoryRun run) => Is(run.Id, run.Suite);

        public bool Is(string id, string? suite) => All.FirstOrDefault()?.Run is { } its && string.Equals(its.Id, id, StringComparison.Ordinal) && string.Equals(its.Suite, suite, StringComparison.Ordinal);
    }

    /// <summary>What was written into one reports directory of one suite's tests.</summary>
    /// <param name="Top">The report on top, which can be another suite's where that wrote there last.</param>
    /// <param name="Earlier">The attempts made before it that were kept.</param>
    /// <param name="Suite">The suite they are imported under.</param>
    private sealed record ShardToImport(HistoryFragment Top, IReadOnlyList<HistoryFragment> Earlier, string? Suite);

    /// <summary>
    /// The runs the reports are of, made as <c>history record</c> makes them of fragments (#230, plans/RUN_IDENTITY_PLAN.md 5.5): the
    /// reports of one suite and id are one run, one a rotation kept below the report of its id an earlier attempt of it, and the others its
    /// shards. A merged report beside the shards it was made of, or a copy, adds nothing and is left out. A merge of several runs is not
    /// imported (<paramref name="severalRuns"/>): as one line it would be counted again with each of them, when its own report or fragment came.
    /// </summary>
    private static List<RunToImport> RunsOf(List<ImportedReport> reports, HistoryLedger held, Args args, List<ImportedReport> severalRuns, TextWriter @out)
    {
        var known = new List<ImportedReport>();
        foreach (var report in reports.GroupBy(r => r.Path, PathComparer).SelectMany(file => file.DistinctBy(r => r.Fragment.Run.Suite)))
        {
            if (args.RunId is null && report.Fragment.Run.Ids is { Count: > 1 } several)
            {
                Refuse(report, several);
                continue;
            }

            // A report that does not say which run it is, from an older Kronikol, may be in the ledger under an id it does not know. One
            // that says is believed: two frameworks' runs of a suite can end in one second with the same results.
            var run = report.Fragment.Run;
            if (args.RunId is null && run.Ids is null)
                run = ReportHistory.FoundIn(held, report.Fragment.Roster, run);
            known.Add(report with { Fragment = report.Fragment with { Run = run } });
        }

        // Nor need the ledger have it: a merge by an earlier Kronikol is of the runs of the reports beside it that it was made of, and a report
        // that is a part of one that says its run is of that run. The smaller first, so that a merge of merges finds them settled.
        if (args.RunId is null)
            foreach (var report in known.Where(r => r.Fragment.Run.Ids is null).OrderBy(r => r.Ran.Count).ToList())
            {
                var beside = known.Where(r => !ReferenceEquals(r, report) && r.Fragment.Run.Suite == report.Fragment.Run.Suite && CanBeOneRun(r, report)).ToList();
                var its = PartsOf(report, beside, out _).OrderBy(part => part.Fragment.Run.At).Select(part => part.Fragment.Run.Id).Distinct(StringComparer.Ordinal).ToList();
                if (its.Count > 1)
                {
                    known.Remove(report);
                    Refuse(report, its);
                }
                else if ((its.Count == 1 ? its[0] : beside.Find(r => r.Fragment.Run.Ids is not null && PartsOf(r, [report], out _).Count > 0)?.Fragment.Run.Id) is { } id)
                    known[known.IndexOf(report)] = report.Under(id, [id]);
            }

        // What a rotation moved into runs/, by the folders' names. An older Kronikol's report says no id, and the Run.json kept with it does.
        var kept = KeptFolders(known.Select(r => (r.Path, r.Fragment.Run.Suite,
            r.Fragment.Run.Ids is null && RunManifest.TryRead(Path.Combine(Path.GetDirectoryName(r.Path) ?? "", RunManifest.FileName)) is { } manifest ? manifest.Run : r.Fragment.Run.Id,
            Known: r.Fragment.Run.Ids is not null || r.Fragment.Run.Id == r.Fragment.Run.CiId || File.Exists(Path.Combine(Path.GetDirectoryName(r.Path) ?? "", RunManifest.FileName)))));

        // The id that is given names one run: in each folder the one on top, or the newest it keeps where nothing is, and none of the
        // others it keeps.
        if (args.RunId is { } given)
        {
            var otherRuns = known.GroupBy(r => PlaceOf(r.Path, kept).Directory, PathComparer).SelectMany(folder =>
            {
                var named = folder.Where(r => !PlaceOf(r.Path, kept).Kept).ToList();
                if (named.Count == 0)
                    named.Add(folder.MaxBy(r => r.Fragment.Run.At)!);
                return folder.Where(r => !named.Exists(top => top.Run == r.Run));
            }).ToList();
            if (otherRuns.Count > 0)
                @out.WriteLine($"{otherRuns.Count.ToString(CultureInfo.InvariantCulture)} kept report(s) of other runs left alone (under {RunsFolderName}/): --run-id names one run");
            known = [.. known.Except(otherRuns).Select(r => r.Under(given, null))];
        }

        return [.. known.GroupBy(r => r.Run).Select(run => new RunToImport(ShardsOf([.. run], known, kept, @out)))];

        // Whatever the two hold, reports whose CI variables give two runs are of two runs; two attempts of one can be in one merge.
        static bool CanBeOneRun(ImportedReport a, ImportedReport b) =>
            a.Fragment.Run.CiId is not { } one || b.Fragment.Run.CiId is not { } other || one[..one.LastIndexOf(':')] == other[..other.LastIndexOf(':')];

        void Refuse(ImportedReport merge, IReadOnlyList<string> ids)
        {
            severalRuns.Add(merge.Under(ids[^1], ids));
            // Whose, where the file holds several suites: the others of it are runs of their own.
            var whose = reports.Exists(r => PathComparer.Equals(r.Path, merge.Path) && r.Fragment.Run.Suite != merge.Fragment.Run.Suite) ? $" of {HistorySuites.Name(merge.Fragment.Run.Suite)}" : "";
            @out.WriteLine($"not imported  {merge.Path}: a merge of {ids.Count.ToString(CultureInfo.InvariantCulture)} runs{whose} ({string.Join(", ", ids)}). Import the reports of the runs themselves, or name the one line it is to be with --run-id.");
        }
    }

    private static readonly StringComparer PathComparer = StringComparer.FromComparison(AttachmentPlacement.PathComparison);

    /// <summary>
    /// The reports another was merged from, or is a copy of: those that ran while it did, since a merge runs from its shards' first start to
    /// their last end, and whose every scenario it has from the same run of it (<see cref="RanScenario.Is"/>). None where what they share is no
    /// more than chance would give: the legs of a matrix run the same tests, and quick tests that call nothing look alike in every run.
    /// </summary>
    /// <param name="whole">The report.</param>
    /// <param name="others">The reports beside it.</param>
    /// <param name="entirely">Whether they have everything it has.</param>
    private static List<ImportedReport> PartsOf(ImportedReport whole, IEnumerable<ImportedReport> others, out bool entirely)
    {
        entirely = false;
        var candidates = others.Where(o => o.Ran.Count > 0 && o.Ran.Count <= whole.Ran.Count && !(o.Started < whole.Started) && !(o.Ended > whole.Ended)).ToList();
        if (candidates.Count == 0)
            return [];

        var left = whole.Ran.GroupBy(r => (r.Id, r.Result)).ToDictionary(g => g.Key, g => g.ToList());
        var parts = new List<ImportedReport>();
        var says = 0.0;
        foreach (var part in candidates.OrderByDescending(o => o.Ran.Count).ThenBy(o => o.Path, StringComparer.Ordinal))
        {
            var taken = new List<RanScenario>(part.Ran.Count);
            foreach (var ran in part.Ran)
                if (left.TryGetValue((ran.Id, ran.Result), out var there) && there.FindIndex(ran.Is) is >= 0 and var at)
                {
                    taken.Add(there[at]);
                    there.RemoveAt(at);
                }
            if (taken.Count == part.Ran.Count)
            {
                parts.Add(part);
                says += part.Ran.Sum(ran => ran.Says);
            }
            else
                foreach (var ran in taken)
                    left[(ran.Id, ran.Result)].Add(ran);
        }

        entirely = parts.Count > 0 && parts.Sum(p => p.Ran.Count) == whole.Ran.Count;
        // Tests that say nothing leave how the reports lie to each other. That they began and ended together is worth something, and so is that
        // several make up the whole between them, where one that has the same tests is what a matrix has; and a copy is the same file.
        if (says < RanScenario.Enough && parts.Count > 0 && parts.Min(p => p.Started) == whole.Started && parts.Max(p => p.Ended) == whole.Ended)
            says += entirely && (parts.Count > 1 || IsTheSameFile(whole.Path, parts[0].Path)) ? RanScenario.Enough : RanScenario.Enough / 2;
        if (says >= RanScenario.Enough)
            return parts;
        entirely = false;
        return [];
    }

    private static bool IsTheSameFile(string path, string other)
    {
        try { return new FileInfo(path).Length == new FileInfo(other).Length && File.ReadAllBytes(path).AsSpan().SequenceEqual(File.ReadAllBytes(other)); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>A shard of a run: a report, and the reports of the attempts made before it in its folder.</summary>
    private sealed class ImportedShard(ImportedReport top, IEnumerable<ImportedReport> earlier)
    {
        public ImportedReport Top { get; } = top;
        public List<ImportedReport> Earlier { get; } = [.. earlier];

        /// <summary>
        /// Another suite's report, on top of the folder that all of these are kept beneath, which names them (#231): the last to write there knows what ran again of each, and the last of these
        /// does not know what came after it. Null for any other.
        /// </summary>
        public ImportedReport? Beneath { get; init; }

        /// <summary>The report on top with what only an attempt before it ran, as a merge from 5.47.1 on puts the two together (#231); null where none was kept.</summary>
        public ImportedReport? Together()
        {
            var attempts = InOrder(Reports).Where(r => HistoryHost.IsOne(r.Fragment.Host, Top.Fragment.Host)).ToList();
            if (attempts.Count < 2 || attempts.Exists(r => r.Ran.Count != r.Fragment.Roster.Count))
                return null;
            var rows = RunProcesses.Lay([.. attempts.Select(r => (IReadOnlyList<ProcessRow>)[.. r.Fragment.Roster.Ids.Select((id, i) =>
                new ProcessRow(id, r.Fragment.TestKeys?[i], r.Fragment.Run.ResultAt(i), r.Fragment.Run.AttemptAt(i)))])]);
            return Top with { Ran = [.. rows.Select(row => attempts[row.Process].Ran[row.Position] with { Attempt = row.Attempt })], Started = attempts.Min(r => r.Started), Ended = attempts.Max(r => r.Ended) };
        }

        /// <summary>The attempts, the oldest first, and the one on top last whatever they say.</summary>
        public IEnumerable<ImportedReport> Reports => InOrder(Earlier).Append(Top);

        /// <summary>Attempts of one run in the order they ran.</summary>
        public static IEnumerable<ImportedReport> InOrder(IEnumerable<ImportedReport> attempts) => HistoryCommand.InOrder(attempts, attempt => attempt.Fragment);
    }

    /// <summary>One run's reports as its shards, each with the attempts kept below it laid under it.</summary>
    /// <param name="run">The reports of one suite and one id.</param>
    /// <param name="known">All that were given, those of the folders' other suites among them.</param>
    /// <param name="keptFolders">The folders of those that a rotation moved.</param>
    /// <param name="out">Where what is left out is said.</param>
    private static List<ShardToImport> ShardsOf(List<ImportedReport> run, List<ImportedReport> known, HashSet<string> keptFolders, TextWriter @out)
    {
        var shards = run.Where(r => !PlaceOf(r.Path, keptFolders).Kept).Select(top => new ImportedShard(top, [])).ToList();
        List<ImportedShard> OnTopOf(string? folder) => shards.FindAll(s => PathComparer.Equals(Path.GetDirectoryName(s.Top.Path), folder));
        // A fragment names the processes of every report that was written into its folder.
        static bool Names(ImportedReport report, ImportedReport other) => ProcessMark.Of(other.Fragment) is var mark && report.Fragment is var its
            && its.EarlierProcesses.Any(named => named.IsOf(its.Report, its.Run.Suite, its.Host) && ProcessMark.Of(its.Run.Id, named, its.Host).IsOne(mark));
        static bool NamesAny(ImportedReport report, ImportedReport other) => ProcessMark.Of(other.Fragment) is var mark && report.Fragment is var its
            && its.EarlierProcesses.Any(named => ProcessMark.Of(its.Run.Id, named, its.Host).IsOne(mark));

        // One run that its process wrote as two reports is one shard (#231), which the folder's Run.json says of the last of them.
        static bool IsDrawnAgain(ImportedReport top, ImportedReport other) => RunManifest.TryRead(Path.Combine(Path.GetDirectoryName(top.Path) ?? "", RunManifest.FileName)) is { AlsoReports: { Count: > 0 } names } own
            && names.Contains(other.Name, StringComparer.OrdinalIgnoreCase) && ProcessMark.Of(top.Fragment) is var mark && ProcessMark.Of(own, mark.Host).IsOne(mark) && mark.HasTheResultsOf(ProcessMark.Of(other.Fragment));
        foreach (var first in shards.ToList())
            if (OnTopOf(Path.GetDirectoryName(first.Top.Path)).Find(s => !ReferenceEquals(s, first) && IsDrawnAgain(s.Top, first.Top)) is { } again)
                LeaveOut(first, again);

        // One that stands beside the one that names it, in the reports folder of that one, a step having given it a name of its own, is that one's earlier attempt, as in a merge (#231): of the
        // last that names it, which names the most. In a folder that somebody collected reports in it can be another job's.
        static bool IsItsFolder(ImportedReport top) => RunsOwnProcesses.IsTheFolderOf(ProcessMark.Of(top.Fragment), Path.GetDirectoryName(top.Path) ?? "");
        foreach (var beside in shards.ToList())
            if (OnTopOf(Path.GetDirectoryName(beside.Top.Path)).Where(s => !ReferenceEquals(s, beside) && Names(s.Top, beside.Top) && IsItsFolder(s.Top)).MaxBy(s => s.Top.Fragment.EarlierProcesses.Count) is { } last)
            {
                last.Earlier.AddRange(beside.Reports);
                shards.Remove(beside);
            }

        var alone = new List<ImportedReport>();
        foreach (var kept in run.Where(r => PlaceOf(r.Path, keptFolders).Kept))
        {
            // What a kept report is an earlier attempt of: the one on top of its folder that names it, or that has its name. One whose own process says which it was is no attempt of any
            // other, as a later one of its report would name it; and one that says nothing is of whichever is on top.
            var above = OnTopOf(PlaceOf(kept.Path, keptFolders).Directory);
            // A merge written over the job's own report has what is kept beneath it, as a merge reads it again.
            if (above.Find(s => string.Equals(s.Top.Name, kept.Name, StringComparison.OrdinalIgnoreCase) && HoldsWhatIsKept(s.Top)) is { } merged)
            {
                @out.WriteLine($"left out   {kept.Path}: its {Scenarios(kept.Fragment.Run)} are in {merged.Top.Path}");
                continue;
            }
            if ((above.Find(s => Names(s.Top, kept)) ?? above.Find(s => string.Equals(s.Top.Name, kept.Name, StringComparison.OrdinalIgnoreCase))
                 ?? (RunManifest.TryRead(Path.Combine(Path.GetDirectoryName(kept.Path) ?? "", RunManifest.FileName))?.Process is null ? above.FirstOrDefault() : null)) is { } shard)
                shard.Earlier.Add(kept);
            else
                alone.Add(kept);
        }
        // Kept ones with nothing on top of them, given by name or below another run's or another name's report: attempts of one another, those of one name.
        shards.AddRange(alone.GroupBy(r => (Folder: PlaceOf(r.Path, keptFolders).Directory.ToUpperInvariant(), Name: r.Name.ToUpperInvariant())).Select(its => ImportedShard.InOrder(its).ToList())
            .Select(attempts => new ImportedShard(attempts[^1], attempts[..^1])
            {
                Beneath = known.Find(r => r.Run.Id == attempts[^1].Run.Id && r.Run.Suite != attempts[^1].Run.Suite && !PlaceOf(r.Path, keptFolders).Kept
                    && PathComparer.Equals(Path.GetDirectoryName(r.Path), PlaceOf(attempts[^1].Path, keptFolders).Directory) && NamesAny(r, attempts[^1]))
            }));

        // A merged report beside its shards, or a copy. Where the others have everything it has it is what goes, since they have the calls: so
        // the one with the most scenarios is asked about first, and one without its calls before one that has them. Where it has more, a shard's
        // own report being gone, they go. One with attempts of its own is asked last, and gives them to the one that has what it had.
        foreach (var whole in shards.OrderBy(s => s.Earlier.Count > 0).ThenByDescending(s => s.Top.Ran.Count).ThenBy(s => s.Top.HasCalls)
                     .ThenByDescending(s => s.Top.Path, StringComparer.Ordinal).ToList())
        {
            if (!shards.Contains(whole))
                continue;
            var together = shards.Where(s => !ReferenceEquals(s, whole)).ToDictionary(s => s, s => s.Together());
            // Put together before the one on top alone, which has the same scenarios where all of them ran again.
            var parts = PartsOf(whole.Top, together.SelectMany(s => s.Key.Reports.Prepend(s.Value!).Where(report => report is not null)), out var entirely);
            var theirs = shards.FindAll(s => s.Reports.Any(parts.Contains) || IsAPart(s));
            if (entirely && (whole.Earlier.Count == 0 || theirs.Count == 1 && ProcessMark.CanBeOneFolder(MarksOf(whole), MarksOf(theirs[0]))))
                LeaveOut(whole, theirs[0]);
            else if (!entirely)
                foreach (var shard in theirs.Where(s => parts.Contains(s.Top) || IsAPart(s)))
                {
                    // One that has the shard's attempts put together, tries and all, needs none of them again.
                    if (IsAPart(shard) && together[shard]!.Ran.All(ran => ran.Attempt is not > 1 || whole.Top.Ran.Any(its => its.Id == ran.Id && its.Is(ran) && its.Attempt == ran.Attempt)))
                        shard.Earlier.Clear();
                    LeaveOut(shard, whole);
                }

            bool IsAPart(ImportedShard s) => together.GetValueOrDefault(s) is { } report && parts.Contains(report);
        }

        return [.. shards.Select(s => s.Beneath is { } over ? new ShardToImport(over.Fragment, [.. s.Reports.Select(r => r.Fragment)], s.Top.Run.Suite)
            : new ShardToImport(s.Top.Fragment, [.. s.Reports.SkipLast(1).Select(r => r.Fragment)], s.Top.Run.Suite))];

        static List<ProcessMark> MarksOf(ImportedShard shard) => [.. shard.Earlier.Select(report => ProcessMark.Of(report.Fragment))];

        static bool HoldsWhatIsKept(ImportedReport top) => RunManifest.TryRead(Path.Combine(Path.GetDirectoryName(top.Path) ?? "", RunManifest.FileName)) is { } own && own.Run == top.Fragment.Run.Id
            && RunsOwnProcesses.HoldsWhatIsKept(own, top.Path, ProcessMark.Of(top.Fragment), top.Fragment.EarlierProcesses.Count > 0);

        void LeaveOut(ImportedShard shard, ImportedShard holder)
        {
            // An attempt it kept is handed on where it is not there already: a folder and its copy.
            holder.Earlier.AddRange(shard.Earlier.Where(attempt => !holder.Reports.Any(r => r.Ended == attempt.Ended && r.Ran.SequenceEqual(attempt.Ran))).ToList());
            shards.Remove(shard);
            @out.WriteLine($"left out   {shard.Top.Path}: its {Scenarios(shard.Top.Fragment.Run)} are in the other reports of {shard.Top.Fragment.Run.Id}");
        }
    }

    private static List<ImportedReport> ImportKronikol(string input, Args args, TextWriter error, ref int staged, ref int failed)
    {
        var full = Path.GetFullPath(input);
        var files = File.Exists(full)
            ? [full]
            : Directory.Exists(full)
                ? QueryCommand.DistinctReports(FolderSweep.Files(full, leftOut: LeftOut).Where(f => QueryCommand.IsReportFile(f) && !LeftOut(f)), error)
                : throw new FileNotFoundException($"not found: {input}");

        // As for record: what runs are compared with is no run of the folder's, and what a run attached is none at all.
        bool LeftOut(string file) => ReportFolders.IsAttachment(full, file) || ReportFolders.IsBaseline(full, file);

        var reports = new List<ImportedReport>();
        foreach (var file in files)
        {
            // What a sweep finds, never what it is given: a copy a failed rotation left is the run on top a second time, as for record.
            if (InAStagedRotation(full, file) && !string.Equals(full, file, StringComparison.Ordinal))
            {
                staged++;
                continue;
            }
            // A report that cannot be read is said, and the import does not end as if it were in: its run goes in without it.
            if (LoadReport(file, error) is not { } index)
            {
                failed++;
                continue;
            }
            using var loaded = index;
            // No failure: nothing makes a history of such a report, and a folder kept for years is imported without it.
            if (index.Scenarios.Exists(s => string.IsNullOrEmpty(s.StableId)))
            {
                error.WriteLine($"Skipped {file}: it carries no stableIds (written before 3.0.47), and history is keyed on them.");
                continue;
            }
            // A run a suite: a merged report of several test projects is a line of each, as its projects' own reports are.
            if (!ReportHistory.TryBuildEach(index, args.Suite, error, out var runs))
            {
                failed++;
                continue;
            }
            // What the shards of a run are laid together by is where its fragment is, or would be, as for a record of the fragments.
            var place = HistoryFragment.PlaceOf(Path.Combine(index.Directory, HistoryFormat.FragmentFileName));
            foreach (var its in runs)
            {
                var (_, _, started, ended) = ReportHistory.RunOf(index, its.Run.Suite);
                // Which report it is the file's name says, where no fragment does; and the processes of its run before it the report writes down as the fragment does (#231).
                var described = its.Fragment with { Report = its.Fragment.Report ?? Path.GetFileNameWithoutExtension(file) };
                if (described.EarlierProcesses.Count == 0 && !index.SeveralSuites)
                    described = described with { EarlierProcesses = MergeableReportReader.ProcessesBefore(file, described.Report, described.Run.Suite, described.Host) };
                if (described.Process is null && described.EarlierProcesses.Count > 0)
                    described = described with { Process = EarlierProcess.NumberAfter(described.EarlierProcesses) };
                reports.Add(new ImportedReport(file, described with { Run = described.Run with { Branch = args.Branch ?? described.Run.Branch }, Place = place },
                    [.. its.Rows.Select(row => index.Scenarios[row]).Select(s => new RanScenario(s.StableId, s.Result, (long)Math.Round(s.DurationSeconds * TimeSpan.TicksPerSecond),
                        s.Interactions.Select(i => i.RequestResponseId).OfType<string>().Min(StringComparer.Ordinal), s.Attempt))], started, ended));
            }
        }
        if (!File.Exists(full))
            reports.AddRange(LeftAFragmentAlone(reports, full, args).ToList());
        return reports;
    }

    /// <summary>
    /// The processes that left a fragment on top of a folder and no report among the files (#231): one that was killed between the two, or whose report a step has taken away. What each ran is in
    /// that, and goes into the line as it does when the fragments are recorded.
    /// </summary>
    /// <param name="reports">The reports that were found.</param>
    /// <param name="given">The folder that was searched for them: of a folder kept under <c>runs/</c> that is given by name, what is on top of it is not asked for.</param>
    /// <param name="args">What the command was told.</param>
    private static IEnumerable<ImportedReport> LeftAFragmentAlone(List<ImportedReport> reports, string given, Args args)
    {
        bool IsGiven(string folder) => PathComparer.Equals(folder, given) || folder.StartsWith(given.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, AttachmentPlacement.PathComparison);
        foreach (var path in reports.SelectMany(r => new[] { Path.GetDirectoryName(r.Path), AboveRuns(r.Path) }).OfType<string>().Distinct(PathComparer).Where(IsGiven)
                     .Select(folder => Path.Combine(folder, HistoryFormat.FragmentFileName)).Where(File.Exists))
        {
            var folder = Path.GetDirectoryName(path)!;
            HistoryFragment fragment;
            try { fragment = HistoryFragment.Read(path); }
            catch (Exception exception) when (IsAReadFailure(exception)) { continue; }
            var (run, mark) = (fragment.Run, ProcessMark.Of(fragment));
            if (args.Suite is { } asked && !string.Equals(HistorySuites.Asked(asked), run.Suite, StringComparison.Ordinal))
                continue;
            var rows = Enumerable.Range(0, fragment.Roster.Count).Select(i => new RanScenario(fragment.Roster.Ids[i], InAReport(run.ResultAt(i)),
                (run.DurationAt(i) ?? 0) * TimeSpan.TicksPerMillisecond, null, run.AttemptAt(i))).ToList();
            var its = reports.Where(r => r.Fragment.Run.Id == run.Id).ToList();
            bool IsHere(ImportedReport r) => PathComparer.Equals(Path.GetDirectoryName(r.Path), folder);

            bool IsBefore(ImportedReport r) => fragment.EarlierProcesses.Any(named => ProcessMark.Of(run.Id, named, fragment.Host).IsOne(ProcessMark.Of(r.Fragment)));
            // By the millisecond, which is all that a fragment has. In this folder: another leg's can have the same tests to the same end.
            bool HasAllOfIt(ImportedReport r) => IsHere(r) && rows.TrueForAll(row => r.Ran.Any(ran => ran.Id == row.Id && ran.Result == row.Result && Math.Abs(ran.Ticks - row.Ticks) <= TimeSpan.TicksPerMillisecond));
            // A report of its name on top, and not of a process before it, took its own one's place, a merge or what a step put there: what stands there is what is imported.
            bool TookItsPlace(ImportedReport r) => IsHere(r) && (fragment.Report is null || string.Equals(r.Name, fragment.Report, StringComparison.OrdinalIgnoreCase)) && !IsBefore(r);
            // Of the run that has a report there, whichever project's: one that kept another run's is no folder of this one's.
            if (its.Exists(r => IsHere(r) || PathComparer.Equals(AboveRuns(r.Path), folder)) && !its.Exists(r => ProcessMark.Of(r.Fragment).IsOne(mark) || HasAllOfIt(r) || TookItsPlace(r)))
                yield return new ImportedReport(path, fragment with { Run = run with { Ids = [run.Id], Branch = args.Branch ?? run.Branch }, Place = HistoryFragment.PlaceOf(path) }, rows, null, null);
        }
    }

    /// <summary>The result of a ledger's character as a report writes it: a test whose end nobody knows passed there.</summary>
    private static string InAReport(char result) => Enum.GetValues<ExecutionResult>().FirstOrDefault(one => HistoryFormat.ResultChar(one) == result, ExecutionResult.Passed).ToString();

    /// <summary>What reading a file somebody else wrote may throw: it is not there, or not JSON, or a value in it is of another kind or no time at all.</summary>
    private static bool IsAReadFailure(Exception exception) =>
        exception is IOException or UnauthorizedAccessException or JsonException or FormatException or InvalidOperationException or ArgumentOutOfRangeException;

    /// <summary>A folder holds other JSON beside what is looked for, with comments in it and as deep as it likes, which is not said to be none.</summary>
    private static readonly JsonDocumentOptions AnyJson = new() { MaxDepth = int.MaxValue, CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    private static List<(HistoryRoster, HistoryRun)> ImportCtrf(string input, Args args, TextWriter error, ref int failed)
    {
        var full = Path.GetFullPath(input);
        var named = File.Exists(full);
        var files = named ? [full]
            : Directory.Exists(full) ? FolderSweep.Files(full, "*.json", f => ReportFolders.IsAttachment(full, f)).Where(f => !ReportFolders.IsAttachment(full, f)).OrderBy(f => f, StringComparer.Ordinal).ToArray()
            : throw new FileNotFoundException($"not found: {input}");

        var runs = new List<(HistoryRoster, HistoryRun)>();
        var left = new List<string>();
        foreach (var file in files)
        {
            var text = "";
            try
            {
                text = File.ReadAllText(file);
                using var document = JsonDocument.Parse(text, AnyJson);
                if (IsCtrf(document.RootElement))
                    runs.Add(CtrfRun(document.RootElement.GetProperty("results"), args));
            }
            catch (Exception exception) when (IsAReadFailure(exception))
            {
                // Found, not given, and no JSON: a failing run's empty specifications file, a log. It ended the import of every
                // document after it. One that says it is a CTRF document, by its name or in what is left of it, has been
                // damaged: it is named and fails the import, and the others go in, as for a report that cannot be read.
                if (exception is JsonException && !named && !Path.GetFileName(file).Contains("ctrf", StringComparison.OrdinalIgnoreCase) && !text.Contains("\"CTRF\"", StringComparison.Ordinal))
                {
                    left.Add(file);
                    continue;
                }
                error.WriteLine($"Skipped {(named ? input : file)}: {exception.Message}");
                failed++;
            }
        }
        if (left.Count > 0)
            error.WriteLine($"left {left.Count} {(left.Count == 1 ? "file that is" : "files that are")} not valid JSON: {CliInputs.FirstOf(left)}");
        return runs;

        // By its shape, which every version of the format has: results in what Semgrep writes is a list, and stopped the import too.
        // One test is enough: a document with something among them that is none is read, and named for it.
        static bool IsCtrf(JsonElement root) =>
            root.ValueKind == JsonValueKind.Object && root.TryGetProperty("results", out var results)
            && results.ValueKind == JsonValueKind.Object && results.TryGetProperty("tests", out var tests)
            && tests.ValueKind == JsonValueKind.Array && (tests.GetArrayLength() == 0 || tests.EnumerateArray().Any(test => test.ValueKind == JsonValueKind.Object));
    }

    /// <summary>The run a CTRF document's <c>results</c> describe.</summary>
    private static (HistoryRoster, HistoryRun) CtrfRun(JsonElement results, Args args)
    {
        var summary = results.TryGetProperty("summary", out var s) ? s : default;
        long? start = summary.ValueKind == JsonValueKind.Object && summary.TryGetProperty("start", out var st) && st.ValueKind == JsonValueKind.Number ? st.GetInt64() : null;
        long? stop = summary.ValueKind == JsonValueKind.Object && summary.TryGetProperty("stop", out var sp) && sp.ValueKind == JsonValueKind.Number ? sp.GetInt64() : null;
        var at = stop is { } ms ? DateTimeOffset.FromUnixTimeMilliseconds(ms) : start is { } sms ? DateTimeOffset.FromUnixTimeMilliseconds(sms) : DateTimeOffset.UtcNow;
        var environment = results.TryGetProperty("environment", out var env) && env.ValueKind == JsonValueKind.Object ? env : default;
        string? Env(string name) => environment.ValueKind == JsonValueKind.Object && environment.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

        var entries = new List<HistoryRosterEntry>();
        var chars = new List<char>();
        var attempts = new List<char>();
        var durations = new List<int?>();
        var errors = new List<string?>();
        var errorText = new Dictionary<string, string>(StringComparer.Ordinal);
        var keys = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var test in results.GetProperty("tests").EnumerateArray())
        {
            var name = test.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
            var suite = test.TryGetProperty("suite", out var su) && su.ValueKind == JsonValueKind.String ? su.GetString() ?? "" : "";
            var stableId = test.TryGetProperty("extra", out var extra) && extra.ValueKind == JsonValueKind.Object && extra.TryGetProperty("stableId", out var sid) && sid.ValueKind == JsonValueKind.String
                ? sid.GetString()!
                : ScenarioStableId.Compute(args.Suite, suite, name);
            entries.Add(new HistoryRosterEntry(stableId, name, suite, null));
            var status = test.TryGetProperty("status", out var stt) ? stt.GetString() : null;
            chars.Add(status switch { "passed" => HistoryFormat.Passed, "failed" => HistoryFormat.Failed, "skipped" => HistoryFormat.Skipped, _ => HistoryFormat.Unknown });
            var retries = test.TryGetProperty("retries", out var r) && r.ValueKind == JsonValueKind.Number ? r.GetInt32() : 0;
            attempts.Add(HistoryFormat.AttemptChar(retries > 0 ? retries + 1 : null));
            durations.Add(test.TryGetProperty("duration", out var d) && d.ValueKind == JsonValueKind.Number ? (int)Math.Round(d.GetDouble()) : null);
            var message = status == "failed" && test.TryGetProperty("message", out var m) && m.ValueKind == JsonValueKind.String ? FailureText.Truncate(FailureText.ClusterKey(m.GetString()), HistoryFormat.ErrorKeyLimit - 1) : null;
            errors.Add(message is null ? null : Key(message, keys, errorText));
        }

        var roster = HistoryRoster.Create(args.Suite, entries);
        return (roster, new HistoryRun
        {
            Id = args.RunId ?? $"ctrf:{(start ?? stop ?? at.ToUnixTimeMilliseconds()).ToString(CultureInfo.InvariantCulture)}:1",
            Generator = Commands.Version, Suite = args.Suite, Partial = null, At = at, Branch = args.Branch ?? Env("branchName"), Commit = Env("commit"),
            Provider = Env("buildName"), Url = Env("buildUrl"), Shards = 1, RosterHash = roster.Hash,
            Results = new string(chars.ToArray()), Attempts = new string(attempts.ToArray()), Durations = durations, Errors = errors, ErrorText = errorText
        });
    }

    private static IEnumerable<(HistoryRoster, HistoryRun)> ImportAllure(string input, Args args, TextWriter error)
    {
        var full = Path.GetFullPath(input);
        if (!Directory.Exists(full))
            throw new DirectoryNotFoundException($"--from-allure takes an allure-results directory: {input}");
        var files = FolderSweep.Files(full, "*-result.json").OrderBy(f => f, StringComparer.Ordinal).ToArray();

        var latest = new Dictionary<string, (JsonElement Result, int Attempts, long Stop)>(StringComparer.Ordinal);
        var documents = new List<JsonDocument>();
        var left = new List<string>();
        try
        {
            foreach (var file in files)
            {
                JsonDocument document;
                try
                {
                    document = JsonDocument.Parse(File.ReadAllText(file), AnyJson);
                }
                catch (JsonException exception)
                {
                    // The files are one run between them, which would be recorded without this test as if it were whole.
                    throw new FormatException($"{file} is damaged, and a run is not imported without one of its tests. {exception.Message}", exception);
                }
                documents.Add(document);
                var root = document.RootElement;
                if (!IsAllure(root))
                {
                    left.Add(file);
                    continue;
                }
                var key = root.TryGetProperty("historyId", out var h) && h.ValueKind == JsonValueKind.String ? h.GetString()!
                    : root.TryGetProperty("fullName", out var f) && f.ValueKind == JsonValueKind.String ? f.GetString()!
                    : root.TryGetProperty("name", out var nm) ? nm.GetString() ?? file : file;
                var stop = root.TryGetProperty("stop", out var sp) && sp.ValueKind == JsonValueKind.Number ? sp.GetInt64() : 0;
                if (latest.TryGetValue(key, out var existing))
                    latest[key] = stop >= existing.Stop ? (root, existing.Attempts + 1, stop) : (existing.Result, existing.Attempts + 1, existing.Stop);
                else
                    latest[key] = (root, 1, stop);
            }

            if (left.Count > 0)
                error.WriteLine($"left {left.Count} {(left.Count == 1 ? "file that is" : "files that are")} no Allure result: {CliInputs.FirstOf(left)}");
            if (latest.Count == 0)
                yield break;

            var entries = new List<HistoryRosterEntry>();
            var chars = new List<char>();
            var attempts = new List<char>();
            var durations = new List<int?>();
            var errors = new List<string?>();
            var errorText = new Dictionary<string, string>(StringComparer.Ordinal);
            var keys = new Dictionary<string, string>(StringComparer.Ordinal);
            long maxStop = 0;
            foreach (var (result, count, stop) in latest.Values.OrderBy(v => v.Result.TryGetProperty("start", out var st) && st.ValueKind == JsonValueKind.Number ? st.GetInt64() : 0))
            {
                maxStop = Math.Max(maxStop, stop);
                var name = result.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
                string? Label(string which) => result.TryGetProperty("labels", out var labels) && labels.ValueKind == JsonValueKind.Array
                    ? labels.EnumerateArray().Where(l => l.TryGetProperty("name", out var ln) && ln.GetString() == which).Select(l => l.TryGetProperty("value", out var lv) ? lv.GetString() : null).FirstOrDefault(v => !string.IsNullOrEmpty(v))
                    : null;
                var feature = Label("feature") ?? Label("suite") ?? "";
                entries.Add(new HistoryRosterEntry(ScenarioStableId.Compute(args.Suite, feature, name), name, feature, null));
                var status = result.TryGetProperty("status", out var stt) ? stt.GetString() : null;
                chars.Add(status switch { "passed" => HistoryFormat.Passed, "failed" or "broken" => HistoryFormat.Failed, "skipped" => HistoryFormat.Skipped, _ => HistoryFormat.Unknown });
                attempts.Add(HistoryFormat.AttemptChar(count > 1 ? count : null));
                var start = result.TryGetProperty("start", out var sta) && sta.ValueKind == JsonValueKind.Number ? sta.GetInt64() : 0;
                durations.Add(stop > start ? (int)Math.Min(int.MaxValue, stop - start) : null);
                var message = chars[^1] == HistoryFormat.Failed && result.TryGetProperty("statusDetails", out var details) && details.ValueKind == JsonValueKind.Object
                              && details.TryGetProperty("message", out var m) && m.ValueKind == JsonValueKind.String
                    ? FailureText.Truncate(FailureText.ClusterKey(m.GetString()), HistoryFormat.ErrorKeyLimit - 1) : null;
                errors.Add(message is null ? null : Key(message, keys, errorText));
            }

            var roster = HistoryRoster.Create(args.Suite, entries);
            var at = maxStop > 0 ? DateTimeOffset.FromUnixTimeMilliseconds(maxStop) : DateTimeOffset.UtcNow;
            yield return (roster, new HistoryRun
            {
                Id = args.RunId ?? $"allure:{maxStop.ToString(CultureInfo.InvariantCulture)}:1",
                Generator = Commands.Version, Suite = args.Suite, Partial = null, At = at, Branch = args.Branch, Commit = null, Provider = null, Url = null, Shards = 1,
                RosterHash = roster.Hash, Results = new string(chars.ToArray()), Attempts = new string(attempts.ToArray()), Durations = durations, Errors = errors, ErrorText = errorText
            });
        }
        finally
        {
            foreach (var document in documents) document.Dispose();
        }

        // Other tools name a file *-result.json too, and each of theirs was recorded as a scenario with no name.
        static bool IsAllure(JsonElement root) =>
            root.ValueKind == JsonValueKind.Object
            && (root.TryGetProperty("uuid", out _) || root.TryGetProperty("historyId", out _) || root.TryGetProperty("fullName", out _)
                || root.TryGetProperty("name", out _) && root.TryGetProperty("status", out _));
    }

    private static string Key(string text, Dictionary<string, string> keys, Dictionary<string, string> errorText)
    {
        if (!keys.TryGetValue(text, out var key))
        {
            key = "e" + (keys.Count + 1).ToString(CultureInfo.InvariantCulture);
            keys[text] = key;
            errorText[key] = text;
        }
        return key;
    }
}
