using System.Reflection;
using System.Text.Json;
using Kronikol.ComponentDiagram;
using Kronikol.Reports;

namespace Kronikol.Tests.Reports;

/// <summary>
/// The report options as data (plans/MERGE_AS_ONE_RUN_PLAN.md 6): which of them a mergeable file says, what each looks like there, what is read back,
/// and what a <c>--report-options</c> file is refused over.
/// </summary>
public class ReportOptionsDataTests
{
    // ─── Which options (T10, Appendix A) ────────────────────────

    /// <summary>In the file already: the diagrams, the flows, the names or a key of its own hold what they did.</summary>
    private static readonly string[] InTheFileAlready =
    [
        "RequestResponsePostProcessor", "RequestResponseMidProcessor", "ExcludedHeaders", "SeparateSetup", "HighlightSetup", "SetupHighlightColor", "FocusEmphasis", "FocusDeEmphasis", "PlantUmlTheme",
        "SequenceDiagramArrowColors", "SequenceDiagramParticipantColors", "CollapseConsecutiveIdenticalCalls", "CollapseThreshold", "MaxArrowsPerDiagram", "ServiceTypeOverrides", "GraphQlBodyFormat",
        "DiagramNoteWrapWidth", "InternalFlowTracking", "InternalFlowSpanGranularity", "InternalFlowActivitySources", "InternalFlowDiagramStyle", "InternalFlowNoDataBehavior", "InternalFlowShowFlameChart",
        "InternalFlowFlameChartPosition", "WholeTestFlowVisualization", "CapitaliseStepText", "CapitaliseTitles", "SuiteName", "ServiceId", "Parties", "PartiesFilePath", "HistoryShapeTemplates",
        "CompressTestRunReport", "CompressTestRunReportPayloads", "TestRunReportFullStepDetail",
    ];

    /// <summary>The run's or the job's own: where a run writes, what it uploads, what it says to its console, its history.</summary>
    private static readonly string[] TheRunsOwn =
    [
        "ReportsFolderPath", "HtmlTestRunReportFileName", "GenerateTestRunReport", "GenerateTestRunReportData", "GenerateTestRunReportSchema", "GenerateMergeableData", "TestRunReportDataFormat",
        "WriteRunSummaryToConsole", "WriteCiSummary", "WriteCiDebugSection", "PublishCiArtifacts", "CiArtifactName", "CiArtifactRetentionDays", "ActivitySourceDiscovery", "DiagnosticMode", "KeepRuns",
        "HistoryFilePath", "HistoryRunId", "HistoryWindow", "HistoryMinRuns", "HistoryDurations", "HistoryShapes", "HistoryErrorKeys", "HistoryFlakyRate", "HistorySlowerBy", "HistorySlowerMinMs",
        "HistoryAlternatingRuns", "HistoryCountRuns", "HistoryDegradedBy", "HistoryPartialThreshold", "HistoryPartialRun", "HistoryReordered", "HistoryBranch", "HistoryCompareBranch",
        "GenerateHistoryFragment", "WriteHistoryLedger",
    ];

    /// <summary>A renderer, which a merge does not have: its page is drawn in the browser.</summary>
    private static readonly string[] OfARenderer = ["DiagramFormat", "PlantUmlRendering", "PlantUmlImageFormat", "LocalDiagramRenderer", "LocalDiagramImageDirectory", "InlineSvgRendering"];

    private static readonly string[] ReadByNothing = ["InternalFlowDisplay", "InternalFlowTrigger", "InternalFlowContentStrategy", "InternalFlowFragmentsFolderName", "InlineBackgroundSteps"];

    [Fact]
    public void Every_report_option_travels_or_is_in_a_list_that_says_why_not()
    {
        string[] lists = [.. ReportOptionsData.Carried, "PlantUmlServerBaseUrl", "ExpectedTestCount", .. ReportOptionsData.OfTheMergeAlone, .. InTheFileAlready, .. TheRunsOwn, .. OfARenderer, .. ReadByNothing];

        Assert.Empty(lists.GroupBy(name => name).Where(g => g.Count() > 1).Select(g => g.Key));
        var options = Settable(typeof(ReportConfigurationOptions));
        Assert.True(options.Except(lists).ToList() is { Count: 0 } unplaced, $"Say of {string.Join(", ", options.Except(lists))} whether a merged report follows it: ReportOptionsData.Carried, or one of the lists here.");
        Assert.Empty(lists.Except(options));
    }

    [Fact]
    public void Every_component_diagram_option_travels_or_is_in_the_list_that_says_why_not()
    {
        // The name of a file, two functions, and what only a run's own component page draws, from spans a file does not hold.
        string[] staying = ["FileName", "ParticipantFilter", "RelationshipLabelFormatter", "ShowRelationshipFlows", "RelationshipFlowStyle", "ShowSystemFlameChart", "LowCoverageThreshold", "MaxFlameChartTests"];

        Assert.Equal(Settable(typeof(ComponentDiagramOptions)).Order(), ReportOptionsData.CarriedOfComponentDiagram.Concat(staying).Order());
    }

    /// <summary>
    /// Every default a file leaves unsaid. One that changes makes a run of an earlier version, whose file says nothing of it, look different when it is
    /// merged: put the default it had in <see cref="ReportOptionsData.DefaultsThatChanged"/>, with the version that changed it, and correct it here.
    /// </summary>
    [Fact]
    public void Every_default_a_file_leaves_unsaid_is_the_one_it_was()
    {
        const string defaults = """
            browserFragmentMaxHeight 12000
            browserRenderCacheMegabytes 64
            browserRenderWorkers 4
            collapseRepeatedStepKeywords true
            componentDiagramOptions.arrowColorMode "DependencyType"
            componentDiagramOptions.dependencyColors null
            componentDiagramOptions.embedInTestRunReport true
            componentDiagramOptions.plantUmlTheme null
            componentDiagramOptions.title null
            customCss null
            customFaviconBase64 null
            customLogoHtml null
            dependencyColors null
            expectedTestCount null
            fixedNameForReceivingService null
            fullSearchIndex true
            generateCtrfReport false
            generateSpecificationsMarkdown false
            groupParameterizedTests true
            internalFlowHasDataBehavior "ShowLinkOnHover"
            internalFlowPopupCustomStyleSheet null
            lazyLoadDiagramImages true
            maxCiSummaryDiagrams 10
            maxParameterColumns 10
            notePayloadFormat "Yaml"
            payloadScrollLines 40
            renderCollapsedSubStepsOnExpand true
            separateBackgroundSteps false
            showNoInteractionsMarker true
            showReportDiagnosticsSection true
            showScenarioHistory false
            specificationsDataFormat "Yaml"
            specificationsShowStepNumbers true
            specificationsTitle "Service Specifications"
            testRunReportShowStepNumbers false
            testRunReportTitle null
            titleWords []
            titleizeParameterNames true
            """;

        // The two stand apart: every start state's own default is "as the built-in one", and the stylesheet's is a stylesheet.
        var held = ReportOptionsData.OfAReport.Where(leaf => !leaf.Path.Contains("ToggleDefaults.", StringComparison.Ordinal) && leaf.Path != "htmlSpecificationsCustomStyleSheet");
        Assert.Equal(defaults.ReplaceLineEndings("\n").Split('\n'), held.Select(leaf => $"{leaf.Path} {leaf.Default}").Order(StringComparer.Ordinal));
        Assert.All(ReportOptionsData.OfAReport.Where(leaf => leaf.Path.Contains("ToggleDefaults.", StringComparison.Ordinal)), leaf => Assert.Equal("null", leaf.Default));
    }

    private static string[] Settable(Type type) =>
        type.GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => p.CanWrite).Select(p => p.Name).ToArray();

    // ─── Out and back ──────────────────────────────────────────

    public static TheoryData<string> EveryOption => new(ReportOptionsData.OfAReport.Select(leaf => leaf.Path));

    [Theory]
    [MemberData(nameof(EveryOption))]
    public void Every_option_a_file_can_say_is_read_back_as_it_was(string path)
    {
        var leaf = ReportOptionsData.OfAReport.Single(l => l.Path == path);
        var options = Set(new ReportConfigurationOptions(), leaf);

        var set = Written(options);

        Assert.Contains(path, set.Keys);
        // Nothing beside it, but the title a component diagram's options bring with them.
        Assert.Empty(set.Keys.Except([path, "componentDiagramOptions.title"]));
        Assert.Equal(set, Written(ReportOptionsData.Apply(set, new ReportConfigurationOptions())));
        Assert.Equal(JsonSerializer.Serialize(leaf.Get(options)), JsonSerializer.Serialize(leaf.Get(ReportOptionsData.Apply(set, new ReportConfigurationOptions()))));
    }

    [Fact]
    public void All_of_them_at_once_are_read_back_as_they_were()
    {
        var options = new ReportConfigurationOptions();
        foreach (var leaf in ReportOptionsData.OfAReport)
            Set(options, leaf);

        var set = Written(options);

        Assert.Equal(ReportOptionsData.OfAReport.Length, set.Count);
        Assert.Equal(set, Written(ReportOptionsData.Apply(set, new ReportConfigurationOptions())));
    }

    [Fact]
    public void A_run_at_the_defaults_says_who_recorded_it_and_nothing_more()
    {
        Assert.Empty(ReportOptionsData.NotAtDefault(new ReportConfigurationOptions()));
        Assert.Equal("""{"recordedBy":"5.39.0","plantUmlServerBaseUrl":"https://plantuml.com/plantuml"}""",
            JsonSerializer.Serialize(ReportOptionsData.ToData(ReportOptionsData.NotAtDefault(new ReportConfigurationOptions()), "https://plantuml.com/plantuml", "5.39.0")));
    }

    /// <summary>T17: no theme on the Specifications page is a null, which a compressed file leaves out, so it is said as an empty text.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void No_stylesheet_is_told_from_the_default_one(string? none)
    {
        var set = Written(new ReportConfigurationOptions { HtmlSpecificationsCustomStyleSheet = none });

        Assert.Equal(["htmlSpecificationsCustomStyleSheet"], set.Keys);
        Assert.Equal("", ReportOptionsData.Apply(set, new ReportConfigurationOptions()).HtmlSpecificationsCustomStyleSheet);
    }

    /// <summary>A run that is given component diagram options is titled by them, whatever they say: "Component Diagram - Test Run Report".</summary>
    [Fact]
    public void Component_diagram_options_with_nothing_set_still_say_their_title()
    {
        var set = Written(new ReportConfigurationOptions { ComponentDiagramOptions = new ComponentDiagramOptions() });

        Assert.Equal(["componentDiagramOptions.title"], set.Keys);
        Assert.Equal("Component Diagram - Test Run Report", ReportGenerator.GetTestRunReportTitle(ReportOptionsData.Apply(set, new ReportConfigurationOptions())));
    }

    /// <summary>T20: one agreed colour makes options to hold it, and they must not bring a title nobody agreed on.</summary>
    [Fact]
    public void One_agreed_colour_brings_no_title()
    {
        var options = ReportOptionsData.Apply(new Dictionary<string, string> { ["componentDiagramOptions.arrowColorMode"] = "\"Performance\"" }, new ReportConfigurationOptions());

        Assert.Equal("Test Run Report", ReportGenerator.GetTestRunReportTitle(options));
        Assert.Equal(ArrowColorMode.Performance, options.ComponentDiagramOptions!.ArrowColorMode);
    }

    /// <summary>A page takes such a value for the default, and the run's data file is not lost over it.</summary>
    [Fact]
    public void A_number_that_is_no_member_of_its_enum_is_left_out()
    {
        var set = ReportOptionsData.NotAtDefault(new ReportConfigurationOptions { NotePayloadFormat = (NotePayloadFormat)77, CustomCss = ".a{}" });

        Assert.Equal(["customCss"], set.Keys);
    }

    // ─── A report of another version ───────────────────────────

    /// <summary>T18: what a later version writes and this one does not know is passed over, and the rest is read.</summary>
    [Fact]
    public void What_this_version_does_not_know_is_passed_over()
    {
        var set = ReportOptionsData.OfReport(Root("""
            { "recordedBy": "9.1.0", "customCss": ".a{}", "anOptionOfALaterVersion": true, "notePayloadFormat": "Toml", "payloadScrollLines": 7, "maxParameterColumns": "many",
              "titleWords": { "a": 1 }, "componentDiagramOptions": { "title": "Shop", "aLaterOne": 3 }, "aLaterObject": { "customCss": ".b{}" }, "browserRenderWorkers": null }
            """));

        Assert.Equal(new Dictionary<string, string> { ["componentDiagramOptions.title"] = "\"Shop\"", ["customCss"] = "\".a{}\"" }, set!);
    }

    /// <summary>T16's premise: a file of 5.37.1 to 5.38 has the key, with the server alone, and says nothing of the rest.</summary>
    [Theory]
    [InlineData("""{ "plantUmlServerBaseUrl": "https://plantuml.corp.example" }""")]
    [InlineData("""{ "recordedBy": 5, "customCss": ".a{}" }""")]
    [InlineData("7")]
    [InlineData("null")]
    public void A_file_that_does_not_say_who_recorded_them_says_no_options(string written)
    {
        Assert.Null(ReportOptionsData.OfReport(Root(written)));
        Assert.Null(ReportOptionsData.OfReport(JsonDocument.Parse("{}").RootElement));
    }

    /// <summary>A default that changes keeps its old value for a run of a version that had it, where the file leaves it unsaid.</summary>
    [Theory]
    [InlineData("5.40.2", """{ "recordedBy": "5.40.2" }""", "\"Json\"")]
    [InlineData("6.0.0", """{ "recordedBy": "6.0.0" }""", null)]
    [InlineData("6.1.0+abc", """{ "recordedBy": "6.1.0+abc" }""", null)]
    [InlineData("said", """{ "recordedBy": "5.40.2", "notePayloadFormat": "Yaml" }""", "\"Yaml\"")]
    [InlineData("no version", """{ "recordedBy": "unknown" }""", null)]
    public void An_unsaid_option_has_the_default_of_the_version_that_recorded_it(string by, string written, string? read)
    {
        _ = by;
        var set = ReportOptionsData.OfReport(Root(written), [("6.0.0", "notePayloadFormat", "\"Json\"")]);

        Assert.Equal(read, set!.GetValueOrDefault("notePayloadFormat"));
    }

    // ─── What reports agree on ─────────────────────────────────

    [Fact]
    public void Reports_agree_option_by_option_and_one_that_cannot_say_votes_neither_way()
    {
        Dictionary<string, string> one = new() { ["customCss"] = "\"a\"", ["testRunReportTitle"] = "\"Orders\"" }, two = new() { ["customCss"] = "\"a\"", ["testRunReportTitle"] = "\"Payments\"" }, three = new() { ["customCss"] = "\"a\"" };

        var agreed = ReportOptionsData.Agreed([one, null, two], out var differing);
        Assert.Equal(new Dictionary<string, string> { ["customCss"] = "\"a\"" }, agreed!);
        Assert.Equal(["testRunReportTitle"], differing);

        // One at its default differs from one that is not.
        ReportOptionsData.Agreed([one, three], out differing);
        Assert.Equal(["testRunReportTitle"], differing);

        Assert.Null(ReportOptionsData.Agreed([null, null], out differing));
        Assert.Empty(differing);
        Assert.Empty(ReportOptionsData.Agreed([new Dictionary<string, string>()], out _)!);
    }

    // ─── The file --report-options names ───────────────────────

    [Theory]
    [InlineData("""{ "testRunReportTitel": "Shop" }""", "testRunReportTitel is no report option this version reads")]
    [InlineData("""{ "TestRunReportTitle": "Shop" }""", "(is it testRunReportTitle?)")]
    [InlineData("""{ "featuresExpanded": true }""", "(is it testRunReportToggleDefaults.featuresExpanded?)")]
    [InlineData("""{ "testRunReportToggleDefaults": { "featureExpanded": true } }""", "testRunReportToggleDefaults.featureExpanded is no report option")]
    [InlineData("""{ "testRunReportToggleDefaults": true }""", "testRunReportToggleDefaults is an object of options, and true is none")]
    [InlineData("""{ "notePayloadFormat": "Toml" }""", "notePayloadFormat is \"Toml\", and takes \"Json\" or \"Yaml\"")]
    [InlineData("""{ "notePayloadFormat": 1 }""", "takes \"Json\" or \"Yaml\"")]
    [InlineData("""{ "payloadScrollLines": 7 }""", "payloadScrollLines is 7, and takes 0 or 10 to 1000")]
    [InlineData("""{ "maxParameterColumns": "many" }""", "takes a whole number")]
    [InlineData("""{ "fullSearchIndex": "no" }""", "takes true or false")]
    [InlineData("""{ "customCss": 7 }""", "takes a text")]
    [InlineData("""{ "titleWords": "PostgreSQL" }""", "takes a list of texts")]
    [InlineData("""{ "dependencyColors": ["#123456"] }""", "takes an object of texts")]
    [InlineData("""{ "specificationsTitle": null }""", "specificationsTitle is null, and takes a text")]
    [InlineData("""{ "htmlSpecificationsFileName": "a/b" }""", "takes a file's name without its extension")]
    [InlineData("""{ "htmlSpecificationsFileName": " " }""", "takes a file's name without its extension")]
    [InlineData("""{ "reportsFolderPath": "Reports" }""", "reportsFolderPath is no report option this version reads")]
    [InlineData("[]", "it is one JSON object")]
    [InlineData("null", "it is one JSON object")]
    public void What_the_file_says_that_cannot_be_done_is_refused_by_name(string written, string said)
    {
        var refused = new List<string>();

        var set = ReportOptionsData.OfOptionsFile(JsonDocument.Parse(written).RootElement, refused.Add);

        Assert.Empty(set);
        Assert.Contains(said, Assert.Single(refused), StringComparison.Ordinal);
    }

    [Fact]
    public void The_file_may_set_what_no_report_decides()
    {
        foreach (var name in ReportOptionsData.OfTheMergeAlone.Append("PlantUmlServerBaseUrl"))
        {
            var leaf = ReportOptionsData.OfAnOptionsFile.Single(l => l.Path == JsonNamingPolicy.CamelCase.ConvertName(name));
            Assert.DoesNotContain(ReportOptionsData.OfAReport, l => l.Path == leaf.Path);
            var value = leaf.Type == typeof(bool) ? leaf.Default == "true" ? "false" : "true" : "\"Other\"";

            var set = ReportOptionsData.OfOptionsFile(JsonDocument.Parse($"{{ \"{leaf.Path}\": {value} }}").RootElement, said => Assert.Fail(said));

            Assert.Equal(value, JsonSerializer.Serialize(leaf.Get(ReportOptionsData.Apply(set, new ReportConfigurationOptions()))));
        }
    }

    /// <summary>A null takes an option back to its default, where that is one: a title the runs agree on can be left out.</summary>
    [Fact]
    public void A_null_takes_an_option_back()
    {
        var set = ReportOptionsData.OfOptionsFile(JsonDocument.Parse("""{ "testRunReportTitle": null, "htmlSpecificationsCustomStyleSheet": null }""").RootElement, said => Assert.Fail(said));

        var options = ReportOptionsData.Apply(set, new ReportConfigurationOptions { TestRunReportTitle = "Agreed" });
        Assert.Null(options.TestRunReportTitle);
        Assert.Equal("", options.HtmlSpecificationsCustomStyleSheet);
    }

    // ─── Helpers ───────────────────────────────────────────────

    private static JsonElement Root(string options) => JsonDocument.Parse($"{{ \"reportOptions\": {options} }}").RootElement;

    /// <summary>What a reader of the file a run with <paramref name="options"/> writes is told, by way of its JSON.</summary>
    private static SortedDictionary<string, string> Written(ReportConfigurationOptions options) =>
        ReportOptionsData.OfReport(Root(JsonSerializer.Serialize(ReportOptionsData.ToData(ReportOptionsData.NotAtDefault(options), "", "5.39.0"))))!;

    /// <summary>The option at a value that is not its default.</summary>
    private static ReportConfigurationOptions Set(ReportConfigurationOptions options, ReportOptionsData.Leaf leaf)
    {
        var type = Nullable.GetUnderlyingType(leaf.Type) ?? leaf.Type;
        object value = type.IsEnum ? Enum.GetValues(type).Cast<object>().First(v => $"\"{v}\"" != leaf.Default)
            : type == typeof(bool) ? leaf.Default != "true"
            : type == typeof(int) ? 77
            : type == typeof(string) ? "<b>\"Ærø\" & 'co'</b>\n.a{}"
            : type == typeof(Dictionary<string, string>) ? new Dictionary<string, string> { ["SqlServer"] = "#123456" }
            : leaf.Path == "titleWords" ? leaf.Type.IsArray ? new[] { "PostgreSQL" } : new List<string> { "PostgreSQL" }
            : throw new NotSupportedException(leaf.Path + ": " + type);
        leaf.Set(options, value);
        return options;
    }
}
