using System.Text.Json;
using Kronikol.ComponentDiagram;
using Kronikol.Tracking;
using static Kronikol.DefaultDiagramsFetcher;

namespace Kronikol.Reports.Merge;

/// <summary>
/// The in-memory form of an enriched "mergeable" test-run report, reconstructed from a JSON file
/// produced with <see cref="ReportConfigurationOptions.GenerateMergeableData"/> enabled.
/// Holds everything required to render a full HTML report — and to merge several such reports
/// (e.g. from parallel CI runners) into a single combined report.
/// </summary>
public sealed record MergeableReport
{
    /// <summary>The Kronikol version that produced the source report (informational).</summary>
    public string KronikolVersion { get; init; } = "";

    /// <summary>
    /// The suite the shard's <c>stableId</c>s were computed under. It has to travel, because a merge
    /// RECOMPUTES ids rather than copying them - so a merged report written without it carries the
    /// unscoped, pre-3.1.0 form even when every shard resolved a suite, and its ids then match neither
    /// its own shards nor a baseline promoted from it. Null where the report names none, and in a merge of
    /// several test projects' reports, where each feature carries its own and the ids are computed under that.
    /// </summary>
    public string? Suite { get; init; }

    /// <summary>Earliest start time across the contained run.</summary>
    public DateTime StartTime { get; init; }

    /// <summary>Latest end time across the contained run.</summary>
    public DateTime EndTime { get; init; }

    /// <summary>The features and their scenarios/steps.</summary>
    public Feature[] Features { get; init; } = [];

    /// <summary>Per-scenario diagram source (sequence/activity PlantUML), keyed by scenario id via <see cref="DiagramAsCode.TestRuntimeId"/>.</summary>
    public DiagramAsCode[] Diagrams { get; init; } = [];

    /// <summary>Aggregated component-diagram relationships extracted from the run's tracked traffic.</summary>
    public ComponentRelationship[] ComponentRelationships { get; init; } = [];

    /// <summary>Precomputed, self-contained internal-flow segment payloads keyed by segment id. A rendered report carries them
    /// gzipped in its <c>iflow-segments</c> element, which the popup decodes on its first opening; this file keeps them plain.</summary>
    public Dictionary<string, JsonElement> InternalFlowSegments { get; init; } = new();

    /// <summary>Precomputed, self-contained whole-test-flow fragments keyed by scenario id.</summary>
    public Dictionary<string, WholeTestFlowFragment> WholeTestFlow { get; init; } = new();

    /// <summary>The whole-test-flow visualization mode the source report was rendered with.</summary>
    public WholeTestFlowVisualization WholeTestVisualization { get; init; }

    /// <summary>CI metadata captured for the run, if any.</summary>
    public CiMetadata? CiMetadata { get; init; }

    /// <summary>
    /// What the shard's tests executed on, or null when the shard did not say - which is every shard
    /// written before this was carried, and every merge whose shards disagreed.
    /// </summary>
    /// <remarks>
    /// The reason this exists on the model at all: without it the shard's environment was discarded at
    /// parse and the merged file's was synthesised from the merging process, so a set of shards from
    /// ubuntu and windows merged on a third machine named the third and left no sign the other two had
    /// ever differed. It sits beside <see cref="CiMetadata"/> because they answer the same question -
    /// which run is this - and are the two things a downloaded report is identified by.
    /// </remarks>
    public RunEnvironment? Environment { get; init; }

    /// <summary>The run's declared service id (#190), or null when it declared none.</summary>
    public string? ServiceId { get; init; }

    /// <summary>The run's parties block (#190) as written, or null when the run declared nothing and so wrote none.</summary>
    public IReadOnlyList<Kronikol.Parties.Party>? Parties { get; init; }

    /// <summary>The run's HistoryShapeTemplates as its file records them (#192), or null when it recorded none.</summary>
    public IReadOnlyList<History.HistoryShapeTemplate>? ShapeTemplates { get; init; }

    /// <summary>
    /// The ids the contained runs are recorded under in the history ledger, the newest last (#230): the run's own for a shard, and every
    /// one of its runs' for a merge. Empty when the file does not say, which is every file an older Kronikol wrote.
    /// </summary>
    internal IReadOnlyList<string> RunIds { get; init; } = [];

    /// <summary>
    /// The release that was the first to find the report's one suite (<c>suiteFoundSince</c>, #194): then its project's runs from before have no
    /// suite, and its scenarios' ids were computed without one. Null where a suite was always found or was set, and for a report of several,
    /// whose <see cref="Suites"/> each say it.
    /// </summary>
    internal string? SuiteFoundSince { get; init; }

    /// <summary>
    /// The suites of a report that holds several, by name: whose runs each one's part is from, which the members above say of all of them
    /// together. Empty for a report of one suite, whose runs those are.
    /// </summary>
    internal IReadOnlyList<SuitePart> Suites { get; init; } = [];

    /// <summary>
    /// What the report says of the runs one suite's features are from: the suite's own part, or the report's own word where it is of one suite.
    /// One of several that has no part, in a file somebody edited, does not say its run: the root's ids are other suites' as well.
    /// </summary>
    internal SuitePart PartOf(string? suite) =>
        Suites.FirstOrDefault(part => string.Equals(part.Suite, suite, StringComparison.Ordinal))
        ?? (Suites.Count == 0 && (Suite is not null || !FeatureSuites.Several(Features))
            ? new SuitePart(suite, StartTime, EndTime, CiMetadata, RunIds, ReportOptionsData.ExpectedTestsOf(OptionsSet), SuiteFoundSince, KronikolVersion)
            : new SuitePart(suite, StartTime, EndTime, null, []));

    /// <summary>
    /// The PlantUML server the run's CI summary asks for its pictures (<see cref="ReportConfigurationOptions.PlantUmlServerBaseUrl"/>), empty
    /// when it asks none, and null when the file does not say, which is every file an older Kronikol wrote. A merge has the one its
    /// reports agree on, and null, with <see cref="NoPlantUmlServerBecause"/>, where they do not.
    /// </summary>
    internal string? PlantUmlServer { get; init; }

    /// <summary>Why the merged reports have no one <see cref="PlantUmlServer"/>, as a clause.</summary>
    internal string? NoPlantUmlServerBecause { get; init; }

    /// <summary>
    /// The options the run was given that are not at their defaults (<see cref="ReportOptionsData"/>), by path: a merge's, the ones its reports agree
    /// on. Null when the file does not say, which is every file written before 5.41.0.
    /// </summary>
    internal IReadOnlyDictionary<string, string>? OptionsSet { get; init; }

    /// <summary>The options the merged reports differ on, each left at its default.</summary>
    internal IReadOnlyList<string> OptionsDiffering { get; init; } = [];

    /// <summary>
    /// What the report's run was told its report looks like, as far as the file says: its titles, its look, its start states. Of a merged report, what
    /// its reports agree on, option by option; one they differ on is at its default. <see cref="MergeableReportRenderer.Render"/> draws with these
    /// when it is given no options, so change what you want on them and pass them on. New ones each time.
    /// </summary>
    public ReportConfigurationOptions RunOptions()
    {
        var options = ReportOptionsData.Apply(OptionsSet ?? new Dictionary<string, string>(), new ReportConfigurationOptions());
        if (PlantUmlServer is not null)
            options.PlantUmlServerBaseUrl = PlantUmlServer;
        return options;
    }

    /// <summary>
    /// The processes of the run that wrote this report into the same folder before the one whose report it is, oldest first, as the file names them
    /// (#231). A merge puts them back (<see cref="RunsOwnProcesses"/>), and writes none of its own: the merged report is the run.
    /// </summary>
    internal IReadOnlyList<EarlierProcess> EarlierProcesses { get; init; } = [];

    /// <summary>
    /// The place of the file the report is of among those a merge was given, the first 1, by which the merge names it: one file can be several reports to it, as the legs of a run that wrote into one
    /// folder are. Null where nobody split one, and a report's place is its own.
    /// </summary>
    internal int? GivenAs { get; init; }

    /// <summary>What a merge put back from the reports kept beneath the ones it was given, in words, for whoever ran it.</summary>
    internal IReadOnlyList<string> PutBack { get; init; } = [];

    /// <summary>What a merge knows of the runs it was given and does not have, in words: an earlier process whose report was not kept, or not given.</summary>
    internal IReadOnlyList<string> NotGiven { get; init; } = [];

    /// <summary>
    /// The suites whose runs ran scenarios that <see cref="NotGiven"/> says the merge has not, by name, null for one that names none. Such a suite's part is then known not to be
    /// whole, and what is missing was not removed from the suite, where the other suites' are as whole as ever. The file says it as <c>partial</c>, of each suite it holds, to whoever
    /// reads the merged report later. One can be among them that the merge has nothing of.
    /// </summary>
    internal IReadOnlyList<string?> LacksTestsOf { get; init; } = [];

    /// <summary>Whether the merge is known not to hold all that the suite's runs ran.</summary>
    internal bool LacksSomeOf(string? suite) => LacksTestsOf.Contains(string.IsNullOrEmpty(suite) ? null : suite, StringComparer.Ordinal);

    /// <summary>
    /// Every captured interaction in the contained run, keyed to its scenario by
    /// <see cref="RequestResponseLog.TestId"/>. Empty for a file written before 3.1.0, which carried
    /// no traffic at all - the merged report could then be read but not debugged, and every
    /// interaction-shaped <c>kronikol query</c> verb came back empty.
    /// </summary>
    /// <remarks>
    /// These are the real interactions only: the diagram markers (step delimiters, assertion notes,
    /// the Setup/Action boundary) are dropped at write time and never round-trip, which is why
    /// <see cref="StepPaths"/> and <see cref="Annotations"/> are carried explicitly rather than
    /// re-derived - the derivation reads the markers.
    /// </remarks>
    public RequestResponseLog[] Interactions { get; init; } = [];

    /// <summary>
    /// Which step each interaction happened under, per scenario id, positionally aligned with that
    /// scenario's entries in <see cref="Interactions"/>. A null entry means the interaction could not
    /// be attributed.
    /// </summary>
    public IReadOnlyDictionary<string, List<string?>> StepPaths { get; init; } =
        new Dictionary<string, List<string?>>(StringComparer.Ordinal);

    /// <summary>
    /// The calls the run's first-call warm-up slowed down and each scenario's share of it, as the run that wrote the file
    /// found them (plans/WARM_UP_PLAN.md 4.3). Carried, never recomputed: a merge of shards from several processes would
    /// judge one process's first call against another's, and a shard written before the marks carries none.
    /// </summary>
    internal WarmUpResult WarmUp { get; init; } = WarmUpResult.None;

    /// <summary>Diagnostics the run recorded - notably <see cref="DiagnosticKind.ResultDefaulted"/>,
    /// without which a scenario defaulted to Passed is indistinguishable from a real pass.</summary>
    public IReadOnlyList<DiagnosticEntry> Diagnostics { get; init; } = [];

    /// <summary>
    /// Whether some of the results are defaults and no verdicts and the file cannot say which: one from before scenarios had the mark
    /// (<see cref="Scenario.ResultDefaulted"/>), whose diagnostics say it for all of them. Of a merge, whether one of its reports is such a one.
    /// </summary>
    internal bool HoldsUnmarkedDefaults { get; init; }

    /// <summary>The files the report was read from, every one of a merge's: a merge writes beside its report, and never over what it read.</summary>
    internal IReadOnlyList<string> ReadFrom { get; init; } = [];

    /// <summary>The suites the merged reports hold a part of: the suite, how many of its tests they hold and how many it has.</summary>
    internal IReadOnlyList<(string? Suite, int Held, int Expected)> Incomplete { get; init; } = [];

    /// <summary>
    /// How many tests the suites of the merged reports have together, as their runs said (<see cref="ReportConfigurationOptions.ExpectedTestCount"/>), or
    /// null where one of them never did.
    /// </summary>
    internal int? TestsOfItsSuites { get; init; }

    /// <summary>
    /// Whether the report held a payload written compressed (#85): a merge whose shards did is written compressed
    /// too, since a reader that cannot read such a shard cannot read the run anyway, and a merge of uncompressed
    /// shards stays readable by the tools that read them.
    /// </summary>
    internal bool PayloadsCompressed { get; init; }

    /// <summary>
    /// Whether the file the report was read from was compressed whole (a <c>.krkl</c>, or zstd or gzip): a merge of such a
    /// shard writes its data file compressed too, so that a merged report never loses ground against its shards
    /// (plans/REPORT_FORMAT_PLAN.md 4.3).
    /// </summary>
    internal bool FileCompressed { get; init; }

    /// <summary>Exported diagram annotations per scenario id.</summary>
    internal IReadOnlyDictionary<string, List<ReportGenerator.ScenarioAnnotation>> Annotations { get; init; } =
        new Dictionary<string, List<ReportGenerator.ScenarioAnnotation>>(StringComparer.Ordinal);
}
