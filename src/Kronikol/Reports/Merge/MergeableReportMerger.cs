using System.Globalization;
using Kronikol.ComponentDiagram;
using static Kronikol.DefaultDiagramsFetcher;

namespace Kronikol.Reports.Merge;

/// <summary>
/// Combines several <see cref="MergeableReport"/>s — typically produced by parallel CI runners each
/// executing a disjoint subset of the test suite — into a single report equivalent to one produced
/// had all tests run together.
/// <para>
/// Reports of several test projects merge as well (#152, plans/MERGED_SUITES_PLAN.md): each feature then says whose it is
/// (<see cref="Feature.Suite"/>), and what is compared, dropped, grouped and hashed goes by that. What the inputs do not agree on
/// stays off the merged report, as it does for shards.
/// </para>
/// </summary>
public static class MergeableReportMerger
{
    /// <summary>Merges the supplied reports into one. Throws if the sequence is empty.</summary>
    public static MergeableReport Merge(IReadOnlyList<MergeableReport> reports) => Merge(reports, ofOneRun: false);

    /// <summary>
    /// The processes of one run put together (#231, <see cref="RunsOwnProcesses"/>), each already without the scenarios another one's verdict stands
    /// for: nothing in them was supplied twice, and nothing ran in two shards, so two rows that look alike are both kept and nothing is said of them.
    /// </summary>
    internal static MergeableReport OfOneRun(IReadOnlyList<MergeableReport> processes) => Merge(processes, ofOneRun: true);

    private static MergeableReport Merge(IReadOnlyList<MergeableReport> reports, bool ofOneRun)
    {
        if (reports is null || reports.Count == 0)
            throw new ArgumentException("At least one report is required to merge.", nameof(reports));

        // Of every report given, the ones that add nothing included: a merge writes over none of them.
        var readFrom = reports.SelectMany(r => r.ReadFrom).Distinct(StringComparer.Ordinal).ToArray();
        // Whose each scenario is, said on its feature before anything is compared, dropped or grouped.
        reports = reports.Select(WithItsSuiteOnItsFeatures).ToArray();
        var what = new WhatTheyAre(reports);
        var suiteDiagnostics = ofOneRun ? [] : UnnamedDiagnostics(reports).ToArray();
        // A file an older version merged from several suites after all the others, wherever it was given: whatever it has of theirs is
        // a copy, and it is the copy that is renumbered and dropped.
        var order = Enumerable.Range(0, reports.Count).OrderBy(i => LostItsSuites(reports[i])).ToArray();
        reports = DisambiguateRuntimeIds(reports, order, ofOneRun, what);
        var (kept, duplicateDiagnostics) = ofOneRun ? (reports, []) : DropWhatWasAlreadySupplied(reports, order, what);
        var (incomplete, testsOf) = CountTheSuites(kept, ofOneRun, what, out reports);

        var interactions = reports.SelectMany(r => r.Interactions).ToArray();
        var serviceId = reports.Select(r => r.ServiceId).Distinct(StringComparer.Ordinal).Count() == 1 ? reports[0].ServiceId : null;
        var partyDiagnostics = new List<DiagnosticEntry>();
        var parties = MergeParties(reports, interactions, serviceId, partyDiagnostics);
        var templateDiagnostics = new List<DiagnosticEntry>();
        var shapeTemplates = MergeShapeTemplates(reports, templateDiagnostics);
        var (plantUmlServer, noPlantUmlServerBecause) = MergePlantUmlServer(reports);
        var (suite, features) = SuiteOfAll(MergeFeatures(reports), reports);
        // Whose runs the report is. A project whose filter left it no test is none of a report of another's: by its run the other's own last
        // one was no earlier run, and a test that had just broken passed the gate.
        var several = FeatureSuites.Several(features);
        var ran = several || features.Length == 0 ? reports : [.. reports.Where(report => SuitesIn(report).Contains(string.IsNullOrEmpty(suite) ? null : suite, StringComparer.Ordinal))];
        // A report that cannot say votes neither way on how a page looks, where on the server it keeps the pictures out.
        var optionsSet = ReportOptionsData.Agreed(reports.Select(r => r.OptionsSet), out var optionsDiffering);
        // One suite's number is not the whole's where there are several, and two suites of one size would agree on it.
        var testsOfItsSuites = testsOf.Values.Aggregate((int?)0, (together, tests) => together + tests);
        optionsSet?.Remove(ReportOptionsData.ExpectedTests);
        if (testsOfItsSuites is { } all)
            optionsSet?.Add(ReportOptionsData.ExpectedTests, all.ToString(CultureInfo.InvariantCulture));

        return new MergeableReport
        {
            KronikolVersion = reports[0].KronikolVersion,

            // The report's only where every feature is of one suite, as those of one run's shards are. Several have no single
            // answer, and one of them here would re-key every other suite's scenarios: each feature names its own instead.
            Suite = suite,

            StartTime = ran.Min(r => r.StartTime),
            EndTime = ran.Max(r => r.EndTime),
            Features = features,
            Diagrams = MergeDiagrams(reports),
            ComponentRelationships = MergeRelationships(reports, several),
            InternalFlowSegments = MergeMap(reports.Select(r => r.InternalFlowSegments)),
            WholeTestFlow = MergeMap(reports.Select(r => r.WholeTestFlow)),
            WholeTestVisualization = reports
                .Select(r => r.WholeTestVisualization)
                .FirstOrDefault(v => v != WholeTestFlowVisualization.None),
            CiMetadata = ReconcileCiMetadata(ran),
            RunIds = RunIdsOf(ran),
            // Of a suite whose shards were not all made by one Kronikol, one that says it is enough: what an id was does not depend on who says so.
            SuiteFoundSince = several ? null : ran.Select(report => report.PartOf(suite).FoundSince).FirstOrDefault(since => since is not null),
            Suites = several ? PartsOf(reports, testsOf) : [],

            // Only when every shard agrees, for the same reason `Suite` above is: there is no single
            // answer otherwise, and the merging machine's own environment is not one of the candidates.
            // A shard that recorded none contributes a null, which fails the test - that is deliberate,
            // since one shard's environment does not describe a shard that never said.
            Environment = reports.Select(r => r.Environment).Distinct().Count() == 1
                ? reports[0].Environment
                : null,
            // The traffic simply concatenates - no dedup here, because a request and its response
            // deliberately share one RequestResponseId. A scenario the merge was given twice has already
            // lost its second copy's traffic above, which is the only duplication there ever was.
            Interactions = interactions,
            // Kept only when every shard has the same one, a shard without one included, as Suite is (#190).
            ServiceId = serviceId,
            Parties = parties,
            ShapeTemplates = shapeTemplates,
            PlantUmlServer = plantUmlServer,
            NoPlantUmlServerBecause = noPlantUmlServerBecause,
            OptionsSet = optionsSet,
            // And those that the processes of one of them differ on, which that one has at their defaults already.
            OptionsDiffering = [.. optionsDiffering.Union(reports.SelectMany(r => r.OptionsDiffering), StringComparer.Ordinal).Order(StringComparer.Ordinal)],
            Incomplete = incomplete,
            TestsOfItsSuites = testsOfItsSuites,
            HoldsUnmarkedDefaults = reports.Any(r => r.HoldsUnmarkedDefaults),
            ReadFrom = readFrom,
            PutBack = [.. reports.SelectMany(r => r.PutBack)],
            NotGiven = [.. reports.SelectMany(r => r.NotGiven)],
            LacksTestsOf = [.. reports.SelectMany(r => r.LacksTestsOf).Distinct(StringComparer.Ordinal)],
            PayloadsCompressed = reports.Any(r => r.PayloadsCompressed),
            FileCompressed = reports.Any(r => r.FileCompressed),
            StepPaths = MergeByScenario(reports.Select(r => r.StepPaths)),
            // Each shard's own marks, carried: never recomputed over the merged calls (plans/WARM_UP_PLAN.md 4.3).
            WarmUp = MergeWarmUp(reports.Select(r => r.WarmUp)),
            Annotations = MergeByScenario(reports.Select(r => r.Annotations)),
            Diagnostics = [.. reports.SelectMany(r => r.Diagnostics), .. duplicateDiagnostics, .. ofOneRun ? [] : DisagreementDiagnostics(reports), .. suiteDiagnostics, .. partyDiagnostics, .. templateDiagnostics]
        };
    }

    // ─── Whose a feature is ────────────────────────────────────

    /// <summary>A report with its suite on each of its features, but for those that name their own, as a merged file's of several suites do.</summary>
    private static MergeableReport WithItsSuiteOnItsFeatures(MergeableReport report) =>
        string.IsNullOrEmpty(report.Suite)
            ? report
            : report with { Features = [.. report.Features.Select(f => f.Suite is null ? f with { Suite = report.Suite } : f)] };

    /// <summary>
    /// The one suite all the features are of, given to the report and taken off them, so that a merge of one suite's shards is
    /// written as a run of it is; or none, and the features as they are.
    /// </summary>
    private static (string? Suite, Feature[] Features) SuiteOfAll(Feature[] features, IReadOnlyList<MergeableReport> reports)
    {
        var suites = features.Select(f => f.Suite).Distinct(StringComparer.Ordinal).ToArray();
        if (suites.Length > 1)
            return (null, features);
        var only = suites is [{ } named] ? named
            : reports.Select(r => r.Suite).Distinct(StringComparer.Ordinal).Count() == 1 ? reports[0].Suite : null;
        return (only, [.. features.Select(f => f.Suite is null ? f : f with { Suite = null })]);
    }

    /// <summary>The suites a report speaks for: its features', or its own where it holds none.</summary>
    private static IEnumerable<string?> SuitesIn(MergeableReport report) =>
        report.Features.Length > 0 ? report.Features.Select(f => f.Suite).Distinct(StringComparer.Ordinal) : [string.IsNullOrEmpty(report.Suite) ? null : report.Suite];

    /// <summary>What is true of each suite's own reports, as a merge of those alone would say it. One that holds several already says it of each.</summary>
    private static SuitePart[] PartsOf(IReadOnlyList<MergeableReport> reports, IReadOnlyDictionary<string, int?> testsOf) =>
        [.. reports.SelectMany(report => SuitesIn(report).Select(suite => (Suite: suite, Part: report.PartOf(suite), Report: report)))
            .GroupBy(its => its.Suite ?? "", StringComparer.Ordinal).Where(suite => suite.Any(its => its.Report.Features.Length > 0)).OrderBy(suite => suite.Key, StringComparer.Ordinal)
            .Select(suite =>
            {
                var its = suite.Select(of => of.Report with { StartTime = of.Part.StartTime, EndTime = of.Part.EndTime, CiMetadata = of.Part.CiMetadata, RunIds = of.Part.RunIds }).ToList();
                return new SuitePart(suite.First().Suite, its.Min(r => r.StartTime), its.Max(r => r.EndTime), ReconcileCiMetadata(its), RunIdsOf(its), testsOf.GetValueOrDefault(suite.Key),
                    suite.Select(of => of.Part.FoundSince).FirstOrDefault(since => since is not null), History.HistoryVersions.Oldest(suite.Select(of => of.Part.KronikolVersion)));
            })];

    /// <summary>
    /// Whether an older version merged the report from several suites (3.6.0 to 5.37.3). It wrote none and computed every id without
    /// one, and said so: that is what tells it from the report of a project that names no suite, whose tests are its own.
    /// </summary>
    private static bool LostItsSuites(MergeableReport report) =>
        string.IsNullOrEmpty(report.Suite)
        && report.Features.Any(f => f.Suite is null)
        && report.Diagnostics.Any(d => SaysItKeptNoSuite(d.Message));

    /// <summary>The diagnostic such a merge left, in the words every version that did used.</summary>
    internal static bool SaysItKeptNoSuite(string message) =>
        message.StartsWith("Merged ", StringComparison.Ordinal) && message.Contains(" different suites, so the merged report records none", StringComparison.Ordinal);

    /// <summary>The reports, each with the number it goes by in what the merge says of them: its file's place among those given (<see cref="MergeableReport.GivenAs"/>), which is the list the merge command has printed.</summary>
    private static IEnumerable<(MergeableReport Report, int Number)> Numbered(IReadOnlyList<MergeableReport> reports) => reports.Select((report, i) => (report, report.GivenAs ?? i + 1));

    /// <summary>How many files the reports are of.</summary>
    private static int FilesOf(IEnumerable<(MergeableReport Report, int Number)> numbered) => numbered.Select(one => one.Number).Distinct().Count();

    /// <summary>The reports as what begins a sentence on what they do not do alike: of one file they are the legs of its run.</summary>
    private static string Those(IReadOnlyList<MergeableReport> reports) => FilesOf(Numbered(reports)) is > 1 and var files ? $"Merged {files} reports that" : "The legs of the run";

    /// <summary>
    /// What is said of the reports that name no suite among some that do: by their place among those given, which is the list the merge
    /// command has printed. Their ids can meet another such project's, and their history is whatever was recorded without a suite.
    /// </summary>
    private static IEnumerable<DiagnosticEntry> UnnamedDiagnostics(IReadOnlyList<MergeableReport> reports)
    {
        if (!reports.Any(r => r.Features.Any(f => f.Suite is not null)))
            yield break;
        var unnamed = Numbered(reports).Where(x => x.Report.Features.Any(f => f.Suite is null) && !LostItsSuites(x.Report)).Select(x => x.Number).Distinct().ToList();
        if (unnamed.Count > 0)
            yield return new DiagnosticEntry(
                DiagnosticKind.Other,
                (unnamed.Count == 1
                    ? $"Report {unnamed[0]} names no suite, so the ids of its scenarios are computed without one and its history is what was recorded without one. "
                    : $"Reports {string.Join(", ", unnamed.SkipLast(1))} and {unnamed[^1]} name no suite, so the ids of their scenarios are computed without one and their history is what was recorded without one. ")
                + $"Set ReportConfigurationOptions.SuiteName in {(unnamed.Count == 1 ? "that project" : "each of those projects")}.");
    }

    /// <summary>
    /// The suites the reports hold a part of, and how many tests each suite has, by its name, or null where none of its reports says. Each is held against its
    /// own number: counted together, one with a test to spare made up for one that lacked some (plans/MERGE_AS_ONE_RUN_PLAN.md 7). A scenario
    /// counts once, however many of the reports ran it, as a shard and its re-run are not two of the suite's shards; rows of one report that share a name
    /// are as many tests as they are rows, as its run counted them. Reports that name no suite are told apart by the number they give, and are one here,
    /// under an empty name.
    /// </summary>
    /// <param name="reports">The reports, each scenario of theirs once for each time it ran, and each feature with its suite.</param>
    /// <param name="ofOneRun">
    /// Whether they are the processes of one run (<see cref="OfOneRun"/>): each of their rows is then a test of its own, two that look alike included, and their
    /// suite has as many as the largest number any of them gives.
    /// </param>
    /// <param name="marked">The same reports, with every scenario an earlier one of them had run already marked as such (<see cref="Scenario.RanAgain"/>).</param>
    private static (IReadOnlyList<(string? Suite, int Held, int Expected)> Incomplete, IReadOnlyDictionary<string, int?> TestsOf) CountTheSuites(IReadOnlyList<MergeableReport> reports, bool ofOneRun, WhatTheyAre whatTheyAre, out IReadOnlyList<MergeableReport> marked)
    {
        var parts = reports.SelectMany(report => SuitesIn(report).Select(suite => (Suite: suite, Number: report.PartOf(suite).ExpectedTests, Features: report.Features.Where(f => string.Equals(f.Suite, suite, StringComparison.Ordinal)).ToList()))).ToList();
        // The largest any report of the suite gives: one of an older Kronikol gives none, and one from another platform may have fewer tests.
        var said = parts.Where(part => part.Suite is not null || ofOneRun).GroupBy(part => part.Suite ?? "", StringComparer.Ordinal).ToDictionary(suite => suite.Key, suite => suite.Max(part => part.Number), StringComparer.Ordinal);
        if (ofOneRun)
        {
            marked = reports;
            return ([], said);
        }
        var incomplete = new List<(string?, int, int)>();
        var testsOf = new Dictionary<string, int?>(StringComparer.Ordinal);
        var again = new HashSet<Scenario>(ReferenceEqualityComparer.Instance);

        foreach (var suite in parts.GroupBy(part => (part.Suite, Tests: part.Suite is { } name ? said[name] : part.Number)))
        {
            var held = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var part in suite)
            {
                var here = new Dictionary<string, int>(StringComparer.Ordinal);
                foreach (var feature in part.Features)
                    foreach (var scenario in feature.Scenarios.Where(s => s is { NotATest: false, RanAgain: false }))
                    {
                        var what = whatTheyAre.Of(part.Suite, feature, scenario);
                        if ((here[what] = here.GetValueOrDefault(what) + 1) <= held.GetValueOrDefault(what))
                            again.Add(scenario);
                    }
                foreach (var (what, rows) in here)
                    held[what] = Math.Max(rows, held.GetValueOrDefault(what));
            }

            var its = suite.Key.Suite ?? "";
            testsOf[its] = testsOf.TryGetValue(its, out var others) ? others + suite.Key.Tests : suite.Key.Tests;
            if (suite.Key.Tests is { } tests && held.Values.Sum() is var holds && holds < tests)
                incomplete.Add((suite.Key.Suite, holds, tests));
        }

        marked = again.Count == 0 ? reports
            : [.. reports.Select(report => report.Features.Any(f => f.Scenarios.Any(again.Contains))
                ? report with { Features = [.. report.Features.Select(f => f with { Scenarios = [.. f.Scenarios.Select(s => again.Contains(s) ? s with { RanAgain = true } : s)] })] }
                : report)];
        return (incomplete, testsOf);
    }

    /// <summary>
    /// The PlantUML server every report names, or none and why. The address of a CI summary's picture holds the diagram's source, captured
    /// bodies and all, so the server is never a guess (plans/MERGE_AS_ONE_RUN_PLAN.md 2.7): one report that does not say, from an older
    /// Kronikol, may be the one whose run was given a server of its own because its bodies must not leave the building.
    /// </summary>
    private static (string? Server, string? Because) MergePlantUmlServer(IReadOnlyList<MergeableReport> reports)
    {
        var silent = FilesOf(Numbered(reports).Where(one => one.Report.PlantUmlServer is null));
        if (silent > 0)
            return (null, SaysNoPlantUmlServer(silent, FilesOf(Numbered(reports))));
        var servers = reports.Select(r => r.PlantUmlServer!).Distinct(StringComparer.Ordinal).ToList();
        return servers.Count == 1
            ? (servers[0], null)
            : (null, $"the reports' runs use {servers.Count} different PlantUML servers ({string.Join(", ", servers.Select(s => s.Length > 0 ? s : "none"))})");
    }

    /// <summary>Why a summary of <paramref name="reports"/> reports has no pictures where <paramref name="silent"/> of them do not say which server their run uses.</summary>
    internal static string SaysNoPlantUmlServer(int silent = 1, int reports = 1) =>
        (reports == 1 ? "the report does not say which PlantUML server its run uses"
            : silent == 1 ? $"1 of {reports} reports does not say which PlantUML server its run uses"
            : $"{silent} of {reports} reports do not say which PlantUML server their run uses")
        + $" (a mergeable report says it since Kronikol {PlantUmlServerSaidSince})";

    /// <summary>The release that began to write <see cref="MergeableReport.PlantUmlServer"/>.</summary>
    internal const string PlantUmlServerSaidSince = "5.37.1";

    /// <summary>
    /// The shards' HistoryShapeTemplates (#192, plan 4.5): kept when every shard records the same ones, and none otherwise,
    /// said by a diagnostic naming the shards of each set, as <c>history record</c>'s fold blanks a run whose shards were
    /// fingerprinted under different rules. A shard that records none counts as a set of its own: its run had no rules, or
    /// was made before a report could say.
    /// </summary>
    private static IReadOnlyList<History.HistoryShapeTemplate>? MergeShapeTemplates(IReadOnlyList<MergeableReport> reports, List<DiagnosticEntry> diagnostics)
    {
        var sets = Numbered(reports)
            .Select(one => (one.Number, Rules: one.Report.ShapeTemplates ?? []))
            .GroupBy(x => string.Join("\n", x.Rules.Select(t => t.Pattern + "\u001f" + t.Placeholder)), StringComparer.Ordinal)
            .ToList();
        if (sets.Count == 1)
            return sets[0].First().Rules is { Count: > 0 } agreed ? agreed : null;

        var described = sets.Select(set =>
        {
            var numbers = set.Select(x => x.Number).Distinct().ToList();
            var who = numbers.Count == 1
                ? $"report {numbers[0]} records"
                : $"reports {string.Join(", ", numbers.SkipLast(1))} and {numbers[^1]} record";
            var rules = set.First().Rules;
            return rules.Count == 0
                ? $"{who} none"
                : $"{who} {rules.Count} {(rules.Count == 1 ? "rule" : "rules")} ({History.HistoryShapeRules.Create(rules)?.Hash})";
        });
        diagnostics.Add(new DiagnosticEntry(DiagnosticKind.Other,
            $"{Those(reports)} do not record the same HistoryShapeTemplates, so the merged report records none, "
            + "and a query of it templates a route by the built-in rules only: " + string.Join("; ", described) + "."));
        return null;
    }

    /// <summary>
    /// The shards' parties blocks as one (#190, plans/PARTY_IDENTITY_PLAN.md §5.6), or null when no shard declared
    /// anything. A field the shards that list a party agree on is kept; one they disagree on is left out, and a kind
    /// they disagree on is unknown, each said by a <see cref="DiagnosticKind.PartyDisagreement"/> naming the shards. What
    /// a shard declared or observed stays so; what it inferred is inferred again over the merged calls.
    /// </summary>
    private static IReadOnlyList<Kronikol.Parties.Party>? MergeParties(IReadOnlyList<MergeableReport> reports, Tracking.RequestResponseLog[] interactions, string? serviceId, List<DiagnosticEntry> diagnostics)
    {
        var declaring = Numbered(reports).Where(x => x.Report.Parties is not null).ToList();
        if (declaring.Count == 0)
            return null;

        var calls = Kronikol.Parties.PartiesReport.CallsOf(interactions).ToList();
        var named = new HashSet<string>(calls.SelectMany(c => new[] { c.Caller, c.Service }), StringComparer.Ordinal);
        var descriptors = new List<Kronikol.Parties.PartyDescriptor>();
        var observed = new List<Kronikol.Parties.TestClientObservation>();
        var unknown = new HashSet<string>(StringComparer.Ordinal);
        foreach (var name in declaring.SelectMany(x => x.Report.Parties!).Select(p => p.Name).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal))
        {
            if (!named.Contains(name))
                continue;
            var rows = declaring.SelectMany(x => x.Report.Parties!.Where(p => p.Name == name).Select(p => (x.Number, Row: p))).ToList();

            string? Agreed(string field, Func<Kronikol.Parties.Party, string?> value)
            {
                var said = rows.Where(r => value(r.Row) is not null).GroupBy(r => value(r.Row)!, StringComparer.Ordinal).ToList();
                if (said.Count <= 1)
                    return said.Count == 1 ? said[0].Key : null;
                diagnostics.Add(new DiagnosticEntry(DiagnosticKind.PartyDisagreement,
                    $"Merged reports do not agree on the {field} of \"{name}\", so the merged report leaves it out: "
                    + string.Join("; ", said.Select(g => g.Select(r => r.Number).Distinct().ToList() is var numbers ? $"{(numbers.Count == 1 ? "report" : "reports")} {string.Join(", ", numbers)} say \"{g.Key}\"" : "")) + "."));
                return null;
            }

            var id = Agreed("id", p => p.Id);
            var note = Agreed("note", p => p.Note);
            var known = rows.Where(r => r.Row.KindSource is Kronikol.Parties.PartyKindSource.Declared or Kronikol.Parties.PartyKindSource.Observed).ToList();
            var kind = known.Count == 0 ? null : Agreed("kind", p => known.Any(r => ReferenceEquals(r.Row, p)) ? Kronikol.Parties.PartiesReport.KindName(p.Kind) : null);
            if (known.Count > 0 && kind is null)
                unknown.Add(name);

            Kronikol.Parties.PartyKind? declaredKind = null;
            if (kind is not null && Kronikol.Parties.PartiesFile.TryParseKind(kind, out var parsedKind))
            {
                if (known.All(r => r.Row.KindSource == Kronikol.Parties.PartyKindSource.Observed) && parsedKind is Kronikol.Parties.PartyKind.Test or Kronikol.Parties.PartyKind.UnderTest)
                    observed.Add(parsedKind == Kronikol.Parties.PartyKind.Test ? new(name, [], null) : new("", [name], null));
                else
                    declaredKind = parsedKind;
            }
            if (id is not null || note is not null || declaredKind is not null)
                descriptors.Add(new Kronikol.Parties.PartyDescriptor(name) { Id = id, Kind = declaredKind, Note = note });
        }

        // The shards said what their own checks found; the merged table is resolved again only for its rows.
        var table = Kronikol.Parties.PartyResolver.Resolve(calls, new Kronikol.Parties.PartyDeclarations(serviceId, descriptors, [], []), new Kronikol.Parties.PartyObservations(observed));
        return table.Parties.Select(p => unknown.Contains(p.Name) ? p with { Kind = Kronikol.Parties.PartyKind.Unknown, KindSource = null } : p).ToList();
    }

    /// <summary>The shards' warm-up marks, unioned: a call's id is a Guid and a scenario's is unique once
    /// <see cref="DisambiguateRuntimeIds"/> has run, so the first entry wins as it does for every side table.</summary>
    private static WarmUpResult MergeWarmUp(IEnumerable<WarmUpResult> sources)
    {
        var calls = new Dictionary<Guid, WarmUpMark>();
        var scenarios = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var source in sources)
        {
            foreach (var (id, mark) in source.Calls)
                calls.TryAdd(id, mark);
            foreach (var (id, ms) in source.ScenarioMs)
                scenarios.TryAdd(id, ms);
        }
        return calls.Count == 0 && scenarios.Count == 0 ? WarmUpResult.None : new WarmUpResult(calls, scenarios);
    }

    /// <summary>A shard's marks without the scenarios the merge dropped, and without those scenarios' calls.</summary>
    private static WarmUpResult WithoutScenarios(WarmUpResult warmUp, Tracking.RequestResponseLog[] interactions, HashSet<string> dropped)
    {
        if (warmUp.Calls.Count == 0 && warmUp.ScenarioMs.Count == 0)
            return warmUp;
        var droppedCalls = interactions.Where(i => dropped.Contains(i.TestId)).Select(i => i.RequestResponseId).ToHashSet();
        return new WarmUpResult(
            warmUp.Calls.Where(e => !droppedCalls.Contains(e.Key)).ToDictionary(e => e.Key, e => e.Value),
            warmUp.ScenarioMs.Where(e => !dropped.Contains(e.Key)).ToDictionary(e => e.Key, e => e.Value, StringComparer.Ordinal));
    }

    /// <summary>
    /// Unions per-scenario side tables. Runtime ids are unique across the merge once
    /// <see cref="DisambiguateRuntimeIds"/> has run, so a collision is two entries for one scenario and
    /// the first wins, matching how the scenarios themselves merge.
    /// </summary>
    private static IReadOnlyDictionary<string, T> MergeByScenario<T>(IEnumerable<IReadOnlyDictionary<string, T>> sources)
    {
        var merged = new Dictionary<string, T>(StringComparer.Ordinal);
        foreach (var source in sources)
            foreach (var entry in source)
                merged.TryAdd(entry.Key, entry.Value);
        return merged;
    }

    /// <summary>
    /// Groups features by display name so a feature split across multiple runners is recombined into
    /// one, with its scenarios concatenated, and two features whose lanes made their names by the name
    /// their ids key on, so two shards that spell one differently (one with <c>TitleWords</c>, one without)
    /// are one feature too. Suite by suite: two projects' features of one name are two features. Nothing is
    /// deduplicated here: <see cref="DropWhatWasAlreadySupplied"/> has already removed every scenario the
    /// merge was given twice, together with everything hung off it.
    /// </summary>
    /// <remarks>
    /// In the order a single report puts its features (ReportGenerator orders them by name with the same comparer), so a merged
    /// report hands out anchors and addresses as each shard's own did; those of one name by their suites. Every writer sorts them by
    /// name again and leaves equals where they are, so all of them agree on what an address names.
    /// </remarks>
    private static Feature[] MergeFeatures(IReadOnlyList<MergeableReport> reports) =>
    [
        .. reports.SelectMany(r => r.Features).GroupBy(f => f.Suite ?? "", StringComparer.Ordinal)
            .SelectMany(MergeFeaturesOfOneSuite)
            .OrderBy(f => f.DisplayName, StringComparer.CurrentCulture).ThenBy(f => f.Suite ?? "", StringComparer.Ordinal)
    ];

    private static IEnumerable<Feature> MergeFeaturesOfOneSuite(IEnumerable<Feature> features)
    {
        var byName = new Dictionary<string, Feature>(StringComparer.Ordinal);
        // Only names a lane made (plans/TITLES_AS_WRITTEN_PLAN.md 4.5): two Gherkin titles that differ only in case are
        // two features with one key.
        var byKey = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var feature in features)
        {
            var name = byName.ContainsKey(feature.DisplayName) || !feature.NameGenerated
                || !byKey.TryGetValue(ScenarioStableId.FeatureKey(feature), out var paired)
                ? feature.DisplayName
                : paired;
            if (feature.NameGenerated)
                byKey.TryAdd(ScenarioStableId.FeatureKey(feature), name);
            if (!byName.TryGetValue(name, out var existing))
            {
                byName[name] = feature;
                continue;
            }

            // The tags both halves give the feature stay the feature's; each half's others move onto its own scenarios,
            // so no scenario gains or loses a tag (plans/TAGS_PLAN.md §4.13, F22): the tests NDJSON lane lifts per
            // shard the tags that shard's scenarios share, and the first shard's set held tags another's lacked.
            var shared = ScenarioTags.Shared([existing.Tags, feature.Tags]);
            byName[name] = existing with
            {
                NameGenerated = existing.NameGenerated && feature.NameGenerated,
                Scenarios = [.. WithFeatureTags(existing.Scenarios, existing.Tags, shared), .. WithFeatureTags(feature.Scenarios, feature.Tags, shared)],
                Endpoint = existing.Endpoint ?? feature.Endpoint,
                SourceFile = existing.SourceFile ?? feature.SourceFile,
                Description = existing.Description ?? feature.Description,
                Tags = shared.Length > 0 ? shared : null
            };
        }

        return byName.Values;
    }

    /// <summary>
    /// A half's scenarios, each given the tags its feature had that the merged feature does not keep, ahead of its own,
    /// so its effective tags hold what they held.
    /// </summary>
    internal static IEnumerable<Scenario> WithFeatureTags(Scenario[] scenarios, string[]? featureTags, string[] kept)
    {
        var moved = (featureTags ?? []).Except(kept, ScenarioTags.Comparer).ToArray();
        return moved.Length == 0 ? scenarios : scenarios.Select(s => s with { Tags = ScenarioTags.Merge(moved, s.Tags) });
    }

    /// <summary>
    /// Drops every scenario the merge has already been given, and every shard that had nothing else.
    /// </summary>
    /// <remarks>
    /// <para>Scenarios used to be deduplicated where the features were unioned, and only there. The
    /// second copy's traffic, diagrams and component-diagram counts were not: the same shard supplied
    /// twice - a CI artifact downloaded into two folders, yesterday's merged file left in the directory
    /// being merged, the merge's own output fed back in - kept one scenario and gave it every interaction
    /// twice, two identical diagrams, and a component diagram reading "16 calls across 6 tests" where the
    /// run made 8 across 3. Nothing said so. Dropping the copy in one place, with everything keyed to it,
    /// is what makes the rest of the merge a plain concatenation.</para>
    ///
    /// <para>What tells a copy from a second run is the scenario's content, not its runtime id. The id
    /// looked like the obvious key and the invariant written beside it said "a scenario id belongs to
    /// exactly one shard, so a collision means the same runner's output was supplied twice". That is
    /// false for the frameworks most likely to be sharded: NUnit's id is a per-process sequential counter
    /// (this repository's own NUnit report contains <c>"id": "0-1002"</c>), so every shard process mints
    /// the same ids for entirely different tests, and a shard whose test failed merged green.</para>
    ///
    /// <para>And the content includes how the run ENDED. Two shards that both ran one scenario - an
    /// overlapping partition, a failed shard re-run beside its first attempt - are two runs, with
    /// different results or (almost always) different durations, and both are kept: first-wins would
    /// hide whichever one failed. A copy has the same result, timing and message, because it is the same
    /// bytes. Retries inside one shard differ by attempt, and stay, as they do in the single-run report.
    /// </para>
    ///
    /// <para>And whose it is: two projects' scenarios of one name are two scenarios (#152). A file an older version merged from several
    /// suites does not say (<see cref="LostItsSuites"/>), so what it holds is a copy of any other report's scenario that is the same but
    /// for the suite (<see cref="OthersScenarios"/>).</para>
    /// </remarks>
    /// <param name="reports">The reports, as they were given.</param>
    /// <param name="order">The places of the reports, in the order they are looked at.</param>
    private static (IReadOnlyList<MergeableReport> Kept, IReadOnlyList<DiagnosticEntry> Diagnostics) DropWhatWasAlreadySupplied(
        IReadOnlyList<MergeableReport> reports, IReadOnlyList<int> order, WhatTheyAre whatTheyAre)
    {
        // The report that first supplied each scenario: a report's own two rows that look alike are two rows, as its run wrote
        // them, and only a later report's copy is one already supplied.
        var keptOf = new Dictionary<string, int>(StringComparer.Ordinal);
        // The tries of it that a copy knew of: one that an older Kronikol merged, and that comes first, knew of none before the last process's.
        var triesOf = new Dictionary<string, int>(StringComparer.Ordinal);
        var shardsThatRan = new Dictionary<string, HashSet<int>>(StringComparer.Ordinal);
        var kept = new MergeableReport?[reports.Count];
        var dropped = 0;
        var skippedShards = 0;
        // Of the scenarios that name no suite: those that ran in more than one report, and those dropped with nothing but their name and
        // result to say that they are copies. Two projects that name none may each have one.
        var unnamedRanTwice = false;
        var unnamedAndUntimed = 0;
        // The scenarios only an older version's merge has, by what they are without a suite.
        var onlyInAnOlderMerge = new HashSet<string>(StringComparer.Ordinal);

        foreach (var index in order)
        {
            var report = reports[index];
            var others = LostItsSuites(report) ? new OthersScenarios(kept.OfType<MergeableReport>()) : null;
            var heldHere = new Dictionary<string, int>(StringComparer.Ordinal);
            var survivors = 0;
            var (droppedTimed, droppedUnnamedAndUntimed) = (false, 0);
            var survivorIds = new HashSet<string>(StringComparer.Ordinal);
            var duplicateIds = new HashSet<string>(StringComparer.Ordinal);
            var features = new List<Feature>(report.Features.Length);

            foreach (var feature in report.Features)
            {
                var scenarios = new List<Scenario>(feature.Scenarios.Length);
                foreach (var scenario in feature.Scenarios)
                {
                    var identity = Identity(whatTheyAre.Of(report.Suite, feature, scenario), scenario);
                    // As many as the fullest report held, whichever comes first: a copy adds none, and a report's own look-alike rows stay.
                    var held = heldHere[identity] = heldHere.GetValueOrDefault(identity) + 1;
                    // Of an older merge's, each of the others' is a copy of one: two projects' look-alikes are two.
                    if (others is not null && feature.Suite is null ? others.Take(feature, scenario) : held <= keptOf.GetValueOrDefault(identity))
                    {
                        duplicateIds.Add(scenario.Id);
                        if (scenario.Attempt is > 1 and var tries)
                            triesOf[identity] = Math.Max(tries, triesOf.GetValueOrDefault(identity));
                        if (scenario.Duration is { Ticks: > 0 })
                            droppedTimed = true;
                        else if (feature.Suite is null && others is null)
                            droppedUnnamedAndUntimed++;
                        continue;
                    }
                    keptOf[identity] = held;

                    scenarios.Add(scenario);
                    survivors++;
                    survivorIds.Add(scenario.Id);

                    // A scenario that is not a test is each shard's own (an ingest folds the traffic it could not attribute),
                    // so two of them are no test that ran twice.
                    if (scenario.NotATest)
                        continue;
                    var what = whatTheyAre.Of(report.Suite, feature, scenario);
                    if (!shardsThatRan.TryGetValue(what, out var shards))
                        shardsThatRan[what] = shards = [];
                    unnamedRanTwice |= shards.Add(index) && shards.Count > 1 && feature.Suite is null && others is null;
                    if (feature.Suite is null && others?.Ran(feature, scenario) == true)
                        onlyInAnOlderMerge.Add(what);
                }

                if (scenarios.Count == feature.Scenarios.Length)
                    features.Add(feature);
                else if (scenarios.Count > 0)
                    features.Add(feature with { Scenarios = scenarios.ToArray() });
            }

            if (duplicateIds.Count == 0)
            {
                kept[index] = report;
                continue;
            }

            dropped += report.Features.Sum(f => f.Scenarios.Length) - survivors;
            // Where one that took time went with them, the report is the same run's output.
            if (!droppedTimed)
                unnamedAndUntimed += droppedUnnamedAndUntimed;
            if (survivors == 0)
            {
                // The whole shard had been seen: its relationships, its diagnostics, everything. It is
                // the same runner's output twice, and the second time contributes nothing.
                skippedShards++;
                continue;
            }

            // Everything on the side travels by runtime id. Within one shard two scenarios can share an
            // id (a retry under NUnit), so an id a survivor still uses is left alone - stripping it would
            // take the survivor's own calls with it.
            kept[index] = Without(report, features.ToArray(), duplicateIds);
        }

        if (triesOf.Count > 0)
            foreach (var index in order)
                if (kept[index] is { } report)
                    kept[index] = report with
                    {
                        Features = [.. report.Features.Select(f => f with { Scenarios = [.. f.Scenarios.Select(s =>
                            triesOf.TryGetValue(Identity(whatTheyAre.Of(report.Suite, f, s), s), out var tries) && tries > (s.Attempt ?? 1) ? s with { Attempt = tries } : s)] })]
                    };

        var diagnostics = new List<DiagnosticEntry>();
        if (dropped > 0)
            diagnostics.Add(new DiagnosticEntry(
                DiagnosticKind.Other,
                $"{dropped} scenario(s) were supplied twice with the same result and timing - the same runner's output given to the merge more than once - and were counted once"
                + (skippedShards > 0 ? $"; {skippedShards} shard(s) contained nothing else and were skipped." : ".")
                + (unnamedAndUntimed > 0
                    ? $" {unnamedAndUntimed} of them took no time and name no suite, so they may also be the tests of different projects, which the merge cannot tell apart: set ReportConfigurationOptions.SuiteName in each."
                    : "")));

        var overlapping = shardsThatRan.Count(entry => entry.Value.Count > 1 || onlyInAnOlderMerge.Contains(entry.Key));
        if (overlapping > 0)
            diagnostics.Add(new DiagnosticEntry(
                DiagnosticKind.Other,
                $"{overlapping} scenario(s) ran in more than one shard with different results or timings; every run of them is kept, "
                + "so the merged report holds more scenarios than the suite. Shards of one run should partition it."
                + (unnamedRanTwice
                    ? " Those that name no suite may also be the tests of different projects, which the merge cannot tell apart: set ReportConfigurationOptions.SuiteName in each."
                    : "")));

        return ([.. kept.OfType<MergeableReport>()], diagnostics);
    }

    /// <summary>
    /// The other reports' scenarios without their suites, for telling a copy in a file an older version merged from several suites
    /// (<see cref="LostItsSuites"/>).
    /// </summary>
    private sealed class OthersScenarios
    {
        private readonly Dictionary<string, int> _left = new(StringComparer.Ordinal);
        private readonly HashSet<string> _named = new(StringComparer.Ordinal);

        public OthersScenarios(IEnumerable<MergeableReport> reports)
        {
            foreach (var feature in reports.SelectMany(r => r.Features))
            foreach (var scenario in feature.Scenarios)
            {
                var identity = WithoutASuite(feature, scenario);
                _left[identity] = _left.GetValueOrDefault(identity) + 1;
                if (feature.Suite is not null && !scenario.NotATest)
                    _named.Add(ScenarioStableId.Under(null, feature, scenario));
            }
        }

        /// <summary>By the id it comes to without a suite, as such a version computed every id, and not by the one it was written with.</summary>
        private static string WithoutASuite(Feature feature, Scenario scenario) => Identity(ScenarioStableId.Under(null, feature, scenario), scenario);

        /// <summary>Takes the scenario that this one is a copy of, once each; false where none is left.</summary>
        public bool Take(Feature feature, Scenario scenario)
        {
            var identity = WithoutASuite(feature, scenario);
            if (_left.GetValueOrDefault(identity) == 0)
                return false;
            _left[identity]--;
            return true;
        }

        /// <summary>Whether a project that names its suite ran the scenario, whatever came of it.</summary>
        public bool Ran(Feature feature, Scenario scenario) => _named.Contains(ScenarioStableId.Under(null, feature, scenario));
    }

    /// <summary>
    /// A report with the features given, and without everything kept beside the scenarios <paramref name="dropped"/> names: the one place that takes a
    /// scenario out of a report, for a copy the merge was given twice as for one another process of its run ran again. Everything on the side
    /// travels by runtime id, and within one report two scenarios can share one (a retry under NUnit), so an id a scenario that stays still uses is
    /// left alone: stripping it would take that one's own calls with it.
    /// </summary>
    internal static MergeableReport Without(MergeableReport report, Feature[] features, HashSet<string> dropped)
    {
        dropped.ExceptWith(features.SelectMany(f => f.Scenarios).Select(s => s.Id));
        if (dropped.Count == 0)
            return report with { Features = features };
        // An expired call sits under no scenario and names the one it came from (until 4.16.3 a copy's were kept).
        var stay = report.Interactions.Where(i => !dropped.Contains(i.TestId) && !(i.ExpiredFromTestId is { } from && dropped.Contains(from))).ToArray();
        return report with
        {
            Features = features,
            Interactions = stay,
            Diagrams = report.Diagrams.Where(d => !dropped.Contains(d.TestRuntimeId)).ToArray(),
            StepPaths = report.StepPaths.Where(e => !dropped.Contains(e.Key)).ToDictionary(e => e.Key, e => e.Value, StringComparer.Ordinal),
            WarmUp = WithoutScenarios(report.WarmUp, report.Interactions, dropped),
            Annotations = report.Annotations.Where(e => !dropped.Contains(e.Key)).ToDictionary(e => e.Key, e => e.Value, StringComparer.Ordinal),
            WholeTestFlow = report.WholeTestFlow.Where(e => !dropped.Contains(e.Key)).ToDictionary(e => e.Key, e => e.Value, StringComparer.Ordinal),
            ComponentRelationships = WithoutTheirCalls(report, stay)
            // The internal-flow map stays whole: a segment that stays can name one that would leave as the one that holds its flow
            // (InternalFlowHtmlGenerator.StoreFlowsOnce), and a popup would then open on nothing.
        };
    }

    /// <summary>
    /// The report's relationships less what the calls that leave it had added to them. The counts are the run's own, made under a
    /// participant filter no file records, so they are reduced and never made again: an edge the filter left out is not there to reduce. Until 5.47.1 a
    /// scenario the merge dropped as a copy left its calls in the counts, and the diagram said "6 calls across 6 tests" over a file of 4 (#231).
    /// </summary>
    /// <param name="report">The report.</param>
    /// <param name="stay">Its calls that stay.</param>
    private static ComponentRelationship[] WithoutTheirCalls(MergeableReport report, Tracking.RequestResponseLog[] stay)
    {
        if (report.ComponentRelationships.Length == 0 || stay.Length == report.Interactions.Length)
            return report.ComponentRelationships;
        // A merge of several suites has a row for each one's calls (#153). One that an earlier version made has a row for them all, and a report of one suite names it on none.
        var suites = report.ComponentRelationships.All(edge => edge.Suite is null) ? null
            : report.Features.SelectMany(f => f.Scenarios.Select(s => (s.Id, Suite: f.Suite ?? ""))).DistinctBy(s => s.Id).ToDictionary(s => s.Id, s => s.Suite, StringComparer.Ordinal);
        var (had, has) = (Of(report.Interactions), Of(stay));
        return report.ComponentRelationships
            .Select(edge => had.GetValueOrDefault(KeyOf(edge, edge.Suite ?? "")) is not { } before ? edge
                : has.GetValueOrDefault(KeyOf(edge, edge.Suite ?? "")) is not { } after ? edge with { CallCount = edge.CallCount - before.CallCount, TestCount = edge.TestCount - before.TestCount, Methods = [.. edge.Methods.Except(before.Methods)] }
                : edge with { CallCount = edge.CallCount - before.CallCount + after.CallCount, TestCount = edge.TestCount - before.TestCount + after.TestCount, Methods = [.. edge.Methods.Except(before.Methods.Except(after.Methods))] })
            .Where(edge => edge.CallCount > 0).ToArray();

        static (string, string, string, string) KeyOf(ComponentRelationship edge, string suite) => (edge.Caller, edge.Service, edge.Protocol, suite);
        Dictionary<(string, string, string, string), ComponentRelationship> Of(IEnumerable<Tracking.RequestResponseLog> calls) =>
            calls.GroupBy(call => suites?.GetValueOrDefault(call.TestId) ?? "").SelectMany(suite => ComponentDiagramGenerator.ExtractRelationships(suite).Select(edge => (Key: KeyOf(edge, suite.Key), edge)))
                .ToDictionary(edge => edge.Key, edge => edge.edge);
    }

    /// <summary>
    /// Gives every distinct scenario a runtime id that is unique across the whole merge, rewriting the
    /// side tables that are keyed by it.
    /// </summary>
    /// <remarks>
    /// <para>Everything hung off a scenario travels by its runtime id: its captured traffic, its step
    /// paths, its annotations and its diagrams. A runtime id is a per-PROCESS value - NUnit's is a
    /// sequential counter, and <see cref="ScenarioStableId"/>'s own documentation says the id "varies by
    /// test framework and can be randomised" - so two shards routinely mint the same one for different
    /// tests. Once the merge stopped deleting the second of those, both survived under one id and each
    /// of them acquired ALL of both scenarios' calls.</para>
    ///
    /// <para>Renumbering loses little. The runtime id has no meaning outside the process that minted it, and
    /// <c>stableId</c>, which every cross-run comparison uses, is computed from the scenario's content and is
    /// untouched. Since 5.23.0 <c>kronikol query</c> takes the id as <c>id:&lt;id&gt;</c> (#184) and prints it on
    /// every scenario row, so a renamed scenario answers to <c>id:&lt;id&gt;#N</c>; a refused <c>id:</c> names the
    /// renamed ones, and a host checks its own run's report, whose ids are as its framework minted them. Only
    /// genuine collisions are renumbered - a scenario whose id is not already taken keeps it - so the
    /// ordinary merge, and every report written by a framework with globally unique ids, is unchanged.
    /// </para>
    /// </remarks>
    /// <param name="reports">The reports, as they were given.</param>
    /// <param name="order">The places of the reports, in the order they claim their ids.</param>
    /// <param name="ofOneRun">Whether they are the processes of one run (<see cref="OfOneRun"/>), which have no copies among them.</param>
    /// <param name="whatTheyAre">What each scenario of them is.</param>
    private static IReadOnlyList<MergeableReport> DisambiguateRuntimeIds(IReadOnlyList<MergeableReport> reports, IReadOnlyList<int> order, bool ofOneRun, WhatTheyAre whatTheyAre)
    {
        // Which identity claimed each id first. A second claim by the SAME identity is the same scenario
        // arriving twice and keeps the id; a second claim by a different one is the collision.
        var owner = new Dictionary<string, string>(StringComparer.Ordinal);
        var rewritten = reports.ToArray();
        var collisions = 0;

        foreach (var index in order)
        {
            var report = reports[index];
            var renames = new Dictionary<string, string>(StringComparer.Ordinal);

            foreach (var feature in report.Features)
            foreach (var scenario in feature.Scenarios)
            {
                // The processes of one run have no copies among them, so one id in two of them is two scenarios, however alike.
                var identity = ofOneRun ? index.ToString(CultureInfo.InvariantCulture) : Identity(whatTheyAre.Of(report.Suite, feature, scenario), scenario);
                if (!owner.TryGetValue(scenario.Id, out var taken))
                {
                    owner[scenario.Id] = identity;
                    continue;
                }

                if (string.Equals(taken, identity, StringComparison.Ordinal))
                    continue;

                var fresh = $"{scenario.Id}#{++collisions}";
                while (owner.ContainsKey(fresh))
                    fresh = $"{scenario.Id}#{++collisions}";

                owner[fresh] = identity;
                renames[scenario.Id] = fresh;
            }

            if (renames.Count > 0)
                rewritten[index] = Rename(report, renames);
        }

        return rewritten;
    }

    /// <summary>One shard with some of its scenario ids rewritten, in the scenario and in every side table keyed by it.</summary>
    private static MergeableReport Rename(MergeableReport report, Dictionary<string, string> renames)
    {
        string Id(string id) => renames.TryGetValue(id, out var fresh) ? fresh : id;

        return report with
        {
            Features = report.Features
                .Select(f => f with { Scenarios = f.Scenarios.Select(s => renames.TryGetValue(s.Id, out var fresh) ? s with { Id = fresh } : s).ToArray() })
                .ToArray(),
            // expiredFrom names a scenario too: an expired call follows its own shard's scenario, which until 4.7.3
            // kept the old id and was counted against the other shard's.
            Interactions = report.Interactions
                .Select(i => i with { TestId = Id(i.TestId), ExpiredFromTestId = i.ExpiredFromTestId is { } from ? Id(from) : null })
                .ToArray(),
            Diagrams = report.Diagrams.Select(d => d with { TestRuntimeId = Id(d.TestRuntimeId) }).ToArray(),
            StepPaths = report.StepPaths.ToDictionary(e => Id(e.Key), e => e.Value, StringComparer.Ordinal),
            // A mark names its scenario too: the page lists a scenario's calls in its tooltips by it, so a mark left on the
            // old id was listed under the other shard's scenario, and the renamed one listed none (until 4.16.3).
            WarmUp = report.WarmUp.Calls.Count == 0 && report.WarmUp.ScenarioMs.Count == 0
                ? report.WarmUp
                : new WarmUpResult(
                    report.WarmUp.Calls.ToDictionary(e => e.Key, e => e.Value with { ScenarioId = Id(e.Value.ScenarioId) }),
                    report.WarmUp.ScenarioMs.ToDictionary(e => Id(e.Key), e => e.Value, StringComparer.Ordinal)),
            Annotations = report.Annotations.ToDictionary(e => Id(e.Key), e => e.Value, StringComparer.Ordinal),
            InternalFlowSegments = report.InternalFlowSegments.ToDictionary(e => Id(e.Key), e => e.Value, StringComparer.Ordinal),
            WholeTestFlow = report.WholeTestFlow.ToDictionary(e => Id(e.Key), e => e.Value, StringComparer.Ordinal)
        };
    }

    /// <summary>
    /// What a scenario IS: the value <see cref="ScenarioStableId"/> hashes, under the suite its feature or its
    /// shard names. The suite is part of it because two suites can each hold an "Orders / Place order" and
    /// those are two scenarios, not one that ran twice.
    /// <para>
    /// By what its report says of it, and not by the id it was written with: a merge by an older Kronikol worked each id out again, and came to another where a file cannot hold all that the
    /// id is made of. A failure that was put back from what a later process wrote down of it (#231) is known by its id alone, and is the scenario that another report has under that.
    /// </para>
    /// </summary>
    private sealed class WhatTheyAre(IReadOnlyList<MergeableReport> reports)
    {
        private readonly Lazy<Dictionary<string, string>> _byWrittenId = new(() => reports
            .SelectMany(report => report.Features.SelectMany(f => f.Scenarios.Where(s => !s.CallsUnknown && s.WrittenStableId is { Length: > 0 }).Select(s => (Written: s.WrittenStableId!, Is: Said(report.Suite, f, s)))))
            .DistinctBy(s => s.Written, StringComparer.Ordinal).ToDictionary(s => s.Written, s => s.Is, StringComparer.Ordinal));

        private static string Said(string? suite, Feature feature, Scenario scenario) => ScenarioStableId.Under(ScenarioStableId.SuiteOf(suite, feature), feature, scenario);

        public string Of(string? suite, Feature feature, Scenario scenario) =>
            scenario is not { CallsUnknown: true, WrittenStableId: { Length: > 0 } written } ? Said(suite, feature, scenario) : _byWrittenId.Value.GetValueOrDefault(written, written);
    }

    /// <summary>
    /// What a scenario is AND how its run went - the key that tells "the same run twice" from "two runs of
    /// the same scenario". Two shards that both ran a scenario differ in result, duration or
    /// message, almost always in the duration alone; a copy of one shard differs in none of them. Nor need the two know
    /// of as many tries of it: a merge by an older Kronikol has none that an earlier process of the run made. Where a
    /// scenario took no time its tries are what is left to go by. A failure
    /// put back from what a later process wrote down of it has no duration, and its id says whose it is.
    /// </summary>
    private static string Identity(string whatItIs, Scenario scenario) =>
        string.Join((char)31,
            whatItIs,
            scenario.Duration is { Ticks: > 0 } ? "" : scenario.Attempt?.ToString(CultureInfo.InvariantCulture) ?? "",
            scenario.Result.ToString(),
            ComparedTicks(scenario.Duration),
            scenario.ErrorMessage ?? "",
            scenario.CallsUnknown ? scenario.Id : "");

    /// <summary>
    /// A duration as every copy of its scenario has it. Until 5.36.5 a merge read one duration in nineteen a tick short and wrote
    /// it on so, and a merge of that one could cut it again. Both sides are cut here as those versions cut, until nothing more
    /// comes off, so that a file they merged is still told as a copy of its shards however often it was merged.
    /// </summary>
    private static string ComparedTicks(TimeSpan? duration)
    {
        if (duration is not { } value)
            return "";

        while ((long)(value.TotalSeconds * TimeSpan.TicksPerSecond) is var cut && cut != value.Ticks)
            value = TimeSpan.FromTicks(cut);
        return value.Ticks.ToString(CultureInfo.InvariantCulture);
    }

    private static DiagramAsCode[] MergeDiagrams(IReadOnlyList<MergeableReport> reports)
    {
        var seen = new HashSet<(string, string)>();
        var result = new List<DiagramAsCode>();
        foreach (var d in reports.SelectMany(r => r.Diagrams))
            if (seen.Add((d.TestRuntimeId, d.CodeBehind)))
                result.Add(d);
        return result.ToArray();
    }

    /// <summary>
    /// Re-aggregates component relationships across reports. Runners execute disjoint test subsets, so
    /// call counts and test counts sum exactly; method sets are unioned.
    /// </summary>
    /// <remarks>
    /// A shard's relationships are the counts its own run computed, under its own participant filter,
    /// and cannot be recomputed here from the traffic without that filter - which is why they are summed
    /// rather than rebuilt. The sum is exact once <see cref="DropWhatWasAlreadySupplied"/> has removed
    /// every shard that was the same runner's output twice: that was the case in which one label read
    /// "16 calls across 6 tests" for a run that made 8 across 3.
    /// </remarks>
    private static ComponentRelationship[] MergeRelationships(IReadOnlyList<MergeableReport> reports, bool several) =>
        // A row for each suite, where there are several: added together here, nothing could tell again whose a call was (#153). A file that an earlier version merged
        // from several has no suite on its rows, and is not given one.
        ComponentRelationship.Summed(reports.SelectMany(report => report.ComponentRelationships.Select(rel => rel with { Suite = !several ? null : rel.Suite ?? (string.IsNullOrEmpty(report.Suite) ? null : report.Suite) })));

    private static Dictionary<string, T> MergeMap<T>(IEnumerable<Dictionary<string, T>> maps)
    {
        // First wins, matching MergeByScenario and matching how the scenarios themselves merge. This was
        // last-wins, so one surviving scenario could take its verdict, steps and annotations from the
        // first shard and its internal-flow segment and whole-test flow from the second - a chimera of
        // two runs under one id, with no rule saying which half came from where. Ids are unique across
        // disjoint runners and DisambiguateRuntimeIds now makes that true even when the frameworks
        // disagree, so in practice nothing collides; where something does, one shard is better than two.
        var result = new Dictionary<string, T>();
        foreach (var map in maps)
            foreach (var kvp in map)
                result.TryAdd(kvp.Key, kvp.Value);
        return result;
    }

    /// <summary>
    /// What the merge itself has to report about the merge: that the shards did not agree on the
    /// environment or the CI run, so the merged file records none, or the first.
    /// </summary>
    /// <remarks>
    /// Dropping the key is the honest answer, but silence is only honest if a reader can find out why
    /// nothing was said. The distinct environments go in the message rather than into a widened
    /// <c>environment</c> value, which keeps that key's declared shape - an object of exactly os and
    /// runtime - and so needs no format version bump. A shard that recorded none is listed as such,
    /// because "one shard did not say" is the reason as often as "they ran on different machines".
    /// </remarks>
    private static IEnumerable<DiagnosticEntry> DisagreementDiagnostics(IReadOnlyList<MergeableReport> reports)
    {
        var environments = reports.Select(r => r.Environment).Distinct().ToArray();
        if (environments.Length > 1)
        {
            var described = environments.Select(e => e is null ? "(not recorded)" : $"{e.Os} / {e.Runtime}");

            yield return new DiagnosticEntry(
                DiagnosticKind.Other,
                $"{Those(reports)} do not agree on the environment, so the merged report records none. "
                + "Seen: " + string.Join("; ", described) + ".");
        }

        // Run identity, same argument. The first shard's commit and branch were taken for the whole
        // merge with nothing said, so a merge of artifacts from two builds looked like one build.
        var runs = reports.Select(r => r.CiMetadata)
            .Where(m => m is not null)
            .Select(m => $"{m!.CommitSha ?? "(no commit)"}@{m.Branch ?? "(no branch)"}")
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        if (runs.Length > 1)
            yield return new DiagnosticEntry(
                DiagnosticKind.Other,
                $"Merged reports from {runs.Length} different CI runs; the merged report records the first. "
                + "Seen: " + string.Join("; ", runs) + ".");
    }

    /// <summary>
    /// Picks the first report that captured CI metadata. Runners in the same workflow share repository,
    /// branch and commit, so the first non-null record represents the combined run; when they do not,
    /// <see cref="DisagreementDiagnostics"/> says so.
    /// </summary>
    private static CiMetadata? ReconcileCiMetadata(IReadOnlyList<MergeableReport> reports) =>
        reports.Select(r => r.CiMetadata).FirstOrDefault(m => m is not null);

    /// <summary>
    /// The ids the shards' runs are recorded under (#230), each once, the run that ended last at the end: a merged report is all of
    /// those runs, and its history ends at the newest. A shard that does not say, from an older Kronikol, counts under the id its CI
    /// variables give, which tells the shards of a re-run from those it did not run again. Where no shard says and they all give one
    /// id there is nothing to add: the merged file's own CI variables give it too, and where the host had set an id of its own a reader
    /// can still look for the run by what it holds.
    /// </summary>
    private static IReadOnlyList<string> RunIdsOf(IReadOnlyList<MergeableReport> reports)
    {
        var ids = reports
            .Select(report => (report.EndTime, Ids: report.RunIds.Count > 0 ? report.RunIds
                : History.HistoryRunBuilder.CiRunId(report.CiMetadata) is { } given ? [given] : (IReadOnlyList<string>)[]))
            .Where(report => report.Ids.Count > 0)
            // By name where two ended together, so that the order the files were given in decides nothing.
            .OrderBy(report => report.EndTime).ThenBy(report => report.Ids[^1], StringComparer.Ordinal)
            .SelectMany(report => report.Ids)
            .ToList();
        var newestLast = ids.Where((id, i) => ids.LastIndexOf(id) == i).ToArray();
        return newestLast.Length == 1 && reports.All(report => report.RunIds.Count == 0) ? [] : newestLast;
    }
}
