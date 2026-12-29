using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Kronikol.ComponentDiagram;
using Kronikol.Constants;
using Kronikol.History;
using Kronikol.InternalFlow;
using Kronikol.Reports;
using Kronikol.Reports.Merge;
using Kronikol.Tracking;

namespace Kronikol.Tests.Reports.Merge;

/// <summary>
/// The page a merge draws is the page its run drew (plans/MERGE_AS_ONE_RUN_PLAN.md R1). A run's page and a merge's were written by two
/// calls of one method with fifty-odd parameters, most of them optional, so a page a merge drew lacked whatever its call had not been
/// taught: 16 options it was given, the line of a scenario that made no calls, the names of the background calls. One method turns the
/// options into a page now, for both.
/// </summary>
[Collection(WholeRunComparisonCollection.Name)]
public class MergedPageIsTheRunsPageTests : IDisposable
{
    private static readonly DateTime Start = new(2026, 12, 28, 10, 0, 0, DateTimeKind.Utc);
    private readonly string _dir = Directory.CreateTempSubdirectory("kronikol-merged-page").FullName;
    /// <summary>The page and the file of a run with none of the options set, which each of them is held against.</summary>
    private static (string Page, string File)? _plain;
    /// <summary>Whether the diagrams have more than calls in them: a step bar, and the assertion of the scenario that calls nothing.</summary>
    private bool _barsAndNotes = true;

    public void Dispose()
    {
        ForgetEveryRun();
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        GC.SuppressFinalize(this);
    }

    /// <summary>T2: with nothing set, a merge of one run's file is that run's page.</summary>
    [Fact]
    public void At_the_defaults_the_merged_page_is_the_runs_page()
    {
        AssertSamePage(_ => { });
    }

    /// <summary>T1: with every option that shapes a page away from its default, given to the run and to the merge.</summary>
    [Fact]
    public void With_every_page_option_set_the_merged_page_is_the_runs_page()
    {
        AssertSamePage(Everything);
    }

    /// <summary>
    /// T11: <c>kronikol merge</c> with nothing said draws the page its run drew, with every option set that a file can hold. A label's formatter is a
    /// function, and cannot travel.
    /// </summary>
    [Fact]
    public void The_command_told_nothing_draws_the_runs_page()
    {
        var (run, _) = Pages(o => { Everything(o); o.ComponentDiagramOptions!.RelationshipLabelFormatter = null; });

        AssertSame(run, ByTheCommand());
        AssertSame(Pages(_ => { }).Run, ByTheCommand());
    }

    /// <summary>A run none of whose diagrams could be drawn (a note width out of range), so that its flows have no link to open them.</summary>
    [Fact]
    public void A_run_whose_diagrams_failed_merges_into_the_same_page()
    {
        // Where no diagram is drawn a run's page still offers to hide the bars and the assertions of its log, which a file does not hold: not what this is about.
        _barsAndNotes = false;

        var (run, _) = AssertSamePage(o => o.DiagramNoteWrapWidth = 300);

        Assert.Contains("__iflowConfig", run, StringComparison.Ordinal);
        // The element, whose text begins with a brace, and not the script that names it in a comment.
        Assert.DoesNotContain("<script id=\"iflow-segments\" type=\"application/json\">{", run, StringComparison.Ordinal);
        Assert.Contains("<script id=\"iflow-segments\" type=\"application/json\">{", Pages(_ => { }).Run, StringComparison.Ordinal);
    }

    /// <summary>
    /// Each option that shapes a page, alone: all of them at once could hide one behind another, as a title set twice does. A merge was given the first
    /// nineteen and dropped them. (Lazy loading is of pictures, and a page drawn in the browser has none.)
    /// </summary>
    [Theory]
    [InlineData("TestRunReportTitle")]
    [InlineData("FixedNameForReceivingService")]
    [InlineData("ComponentDiagramOptions.Title")]
    [InlineData("CustomCss")]
    [InlineData("CustomLogoHtml")]
    [InlineData("CustomFaviconBase64")]
    [InlineData("InternalFlowPopupCustomStyleSheet")]
    [InlineData("GenerateComponentDiagram")]
    [InlineData("ComponentDiagramOptions.EmbedInTestRunReport")]
    [InlineData("ComponentDiagramOptions.ParticipantFilter")]
    [InlineData("MaxParameterColumns")]
    [InlineData("TitleizeParameterNames")]
    [InlineData("TitleWords")]
    [InlineData("SeparateBackgroundSteps")]
    [InlineData("CollapseRepeatedStepKeywords")]
    [InlineData("TestRunReportShowStepNumbers")]
    [InlineData("ShowNoInteractionsMarker")]
    [InlineData("GroupParameterizedTests")]
    [InlineData("HistoryShapeTemplates")]
    [InlineData("NotePayloadFormat")]
    [InlineData("FullSearchIndex")]
    [InlineData("RenderCollapsedSubStepsOnExpand")]
    [InlineData("BrowserRenderWorkers")]
    [InlineData("BrowserRenderCacheMegabytes")]
    [InlineData("BrowserFragmentMaxHeight")]
    [InlineData("TestRunReportToggleDefaults")]
    public void Each_option_shapes_a_merges_page_as_it_shapes_the_runs(string option)
    {
        var (run, _) = AssertSamePage(Single[option]);

        // T11: and told nothing, by the command, as the file says it. What a merge has is for the merge to say, and not for a run.
        if (option != "GenerateComponentDiagram")
            AssertSame(run, ByTheCommand());
        // The premise: the option changes the run's page at all, else the fact holds nothing.
        var plain = Plain();
        Assert.NotEqual(plain.Page, Comparable(run));

        // And given to the merge alone, over a file whose run was not told it, as --report-options does. What a run writes into its titles, and the names its
        // shapes go by, are the shards' own.
        if (option is not ("TitleWords" or "HistoryShapeTemplates"))
        {
            File.WriteAllText(Path.Combine(_dir, "run", "TestRunReport.json"), plain.File);
            AssertSame(run, Merged(Single[option]));
        }
    }

    /// <summary>A run told nothing: its page and its file, once for all of the facts.</summary>
    private (string Page, string File) Plain() =>
        _plain ??= (Comparable(Pages(_ => { }).Run), File.ReadAllText(Path.Combine(_dir, "run", "TestRunReport.json")));

    /// <summary>What the facts above rest on: two runs told the same have the same page, so that a page which differs says the option is on it.</summary>
    [Fact]
    public void Two_runs_told_the_same_have_the_same_page()
    {
        AssertSame(Pages(_ => { }).Run, Pages(_ => { }).Run);
    }

    /// <summary>T3: a filter the shards were not written with, given to the merge alone, draws what a run given it draws.</summary>
    [Fact]
    public void A_participant_filter_given_to_the_merge_alone_filters_as_a_runs_does()
    {
        Action<ReportConfigurationOptions> filtered = Single["ComponentDiagramOptions.ParticipantFilter"];

        var (_, merged) = Pages(_ => { }, filtered);

        var run = Pages(filtered).Run;
        Assert.Equal(ComponentsTab(run), ComponentsTab(merged));
        // One it leaves out is called and the other calls.
        Assert.DoesNotContain("Telemetry", ComponentsTab(merged), StringComparison.Ordinal);
        Assert.DoesNotContain("Caller", ComponentsTab(merged), StringComparison.Ordinal);
        // The Filtered view was lost with the filter: the connections it left out had no known scenarios.
        Assert.Contains("aria-label=\"Show\"", ComponentsTab(merged), StringComparison.Ordinal);
    }

    /// <summary>What a page offers to hide is there to hide in the diagrams of a merge as in its run's.</summary>
    [Fact]
    public void A_merged_page_offers_the_toggles_its_runs_page_offers()
    {
        var (run, merged) = Pages(_ => { });

        var offered = Toggles(run);
        Assert.Equal(offered, Toggles(merged));
        foreach (var toggle in new[] { "assertions", "steps", "databases", "events", "setup" })
            Assert.Contains(toggle, offered);
        Assert.Contains("class=\"note-format-select\"", merged, StringComparison.Ordinal);
        Assert.Contains("class=\"note-width-select\"", merged, StringComparison.Ordinal);

        static string[] Toggles(string html) => Regex.Matches(Body(html), "<button class=\"details-radio-btn toggle-btn[^>]*data-toggle=\"([^\"]+)\"").Select(m => m.Groups[1].Value).Distinct().ToArray();
    }

    /// <summary>T4: the line for a scenario without calls is on that scenario and on no other. A merge had it on none.</summary>
    [Fact]
    public void The_scenario_that_called_nothing_says_so_and_no_other_does()
    {
        var (run, merged) = Pages(_ => { });

        Assert.Equal([Silent], SaidToHaveCalledNothing(merged));
        Assert.Equal([Silent], SaidToHaveCalledNothing(run));
    }

    /// <summary>
    /// T4: what the file holds of a scenario decides. A shard written before 3.1.0, or before 3.29.0 with internal-flow tracking off, has the
    /// diagram and not the calls, and a diagram that draws a call is proof of one. Calls are, without a diagram.
    /// </summary>
    [Theory]
    [InlineData("httpInteractions")]
    [InlineData("diagrams")]
    // With neither, nothing in the file says that the failing one called anything. (The one with internal flow shows that, and a table of rows says nothing where no row has a diagram, in a run's page as in a merge's.)
    [InlineData("httpInteractions diagrams", "Refuses a missing order")]
    public void A_scenario_with_a_diagram_or_with_calls_is_not_said_to_have_called_nothing(string leftOut, params string[] alsoSaid)
    {
        Assert.Equal([.. alsoSaid, Silent], SaidToHaveCalledNothing(MergedWithout(leftOut, _ => true)));
    }

    /// <summary>T4 for the rows of a table: a row without a diagram says it called nothing where the file has no call of it, and not where it has.</summary>
    [Theory]
    [InlineData("diagrams", false)]
    [InlineData("diagrams httpInteractions", true)]
    public void A_row_without_a_diagram_says_it_called_nothing_where_the_file_has_no_call_of_it(string leftOut, bool said)
    {
        var names = SaidToHaveCalledNothing(MergedWithout(leftOut, id => id.EndsWith("-row-b", StringComparison.Ordinal)));

        Assert.Equal(said ? ["Reads an order", Silent] : [Silent], names);
    }

    /// <summary>The page a merge draws of a file whose scenarios, those <paramref name="of"/> picks by id, lack <paramref name="members"/>.</summary>
    private string MergedWithout(string members, Func<string, bool> of)
    {
        var options = Options(_ => { });
        Run(options, _ => { });
        var file = Path.Combine(options.ReportsFolderPath, "TestRunReport.json");
        var root = JsonNode.Parse(File.ReadAllText(file))!;
        var edited = root["features"]!.AsArray().SelectMany(f => f!["scenarios"]!.AsArray()).Where(s => of(s!["id"]!.GetValue<string>())).ToList();
        Assert.NotEmpty(edited);
        foreach (var scenario in edited)
            foreach (var member in members.Split(' '))
                Assert.True(scenario!.AsObject().Remove(member), $"a scenario has no {member}");
        File.WriteAllText(file, root.ToJsonString());
        return Merged(_ => { });
    }

    /// <summary>What counts as a call drawn: the arrows of a diagram as they are written, and none of what a note, a bar or a name says.</summary>
    [Theory]
    [InlineData("caller -> orders: POST: /orders", true)]
    [InlineData("caller -[#E74C3C]> orders: POST: /orders", true)]
    [InlineData("orders --> caller: 201 Created", true)]
    [InlineData("orders -[#E74C3C]-> caller: 201 Created", true)]
    [InlineData("note left\na -> b: a body\nend note\ncaller -> orders: GET: /", true)]
    [InlineData("hnote across <<stepDelimiter>> #black:<color:white>Given a -> b\ncaller -> orders: GET: /", true)]
    [InlineData("note left\na -> b: a body\nend note", false)]
    [InlineData("note<<eventNote>> right\na -> b\nend note", false)]
    [InlineData("hnote across <<assertionNote>> #lightgreen\nx --> y\nend note", false)]
    [InlineData("hnote across\nx --> y\nendhnote", false)]
    [InlineData("rnote over orders\nx --> y\nendrnote\ncaller -> orders: GET: /", true)]
    [InlineData("hnote across <<stepDelimiter>> #black:<color:white>Given a -> b", false)]
    [InlineData("hnote across <<stepDelimiter>><<stepBody>>: When a -> b\\n\\n|= a -> b |", false)]
    [InlineData("participant \"a -> b\" as orders\ntitle a -> b\nautonumber", false)]
    [InlineData("", false)]
    public void A_diagram_draws_a_call_where_it_has_an_arrow(string lines, bool draws)
    {
        Assert.Equal(draws, MergeableReportRenderer.DrawsACall("@startuml\n" + lines + "\n@enduml"));
        Assert.Equal(draws, MergeableReportRenderer.DrawsACall(("@startuml\n" + lines + "\n@enduml").Replace("\n", "\r\n", StringComparison.Ordinal)));
    }

    /// <summary>T6: with the diagram left out, nothing of it is on the page, its source among the internal-flow links included.</summary>
    [Theory]
    [InlineData("GenerateComponentDiagram")]
    [InlineData("ComponentDiagramOptions.EmbedInTestRunReport")]
    public void A_merge_told_to_leave_the_component_diagram_out_has_no_Components_tab(string option)
    {
        var merged = Pages(_ => { }, Single[option]).Merged;

        Assert.DoesNotContain("id=\"tab-components\"", merged, StringComparison.Ordinal);
        Assert.DoesNotContain("component-diagram-model", merged, StringComparison.Ordinal);
        Assert.Contains("id=\"tab-components\"", Pages(_ => { }).Merged, StringComparison.Ordinal);
    }

    /// <summary>T5: the file says a parameterised test has no flattened values, and the merge's reader filled them in.</summary>
    [Fact]
    public void A_parameterised_test_has_one_table_and_two_where_the_run_wrote_flattened_values()
    {
        var merged = Pages(_ => { }).Merged;

        // One for each of the two tests that have rows.
        Assert.Equal(2, Count(merged, "<table class=\"param-test-table"));
        Assert.DoesNotContain("param-table-flat", Body(merged), StringComparison.Ordinal);

        var flattened = Pages(_ => { }, features: features =>
        {
            foreach (var row in features.SelectMany(f => f.Scenarios).Where(s => s.ExampleValues is not null))
                row.ExampleFlatValues = new Dictionary<string, string>(row.ExampleValues!) { ["order.lines"] = "2" };
        });
        Assert.Equal(3, Count(flattened.Merged, "<table class=\"param-test-table"));
        Assert.Equal(Comparable(flattened.Run), Comparable(flattened.Merged));
    }

    /// <summary>T7: the calls of no scenario are named by the rules the shards recorded, whatever the merge itself is given.</summary>
    [Fact]
    public void The_background_calls_are_named_by_the_rules_the_merged_file_carries()
    {
        var calls = BackgroundCalls(Pages(Single["HistoryShapeTemplates"], _ => { }).Merged);

        // Both calls in one row under the rule's name, which no built-in rule gives: those make it /warmup/{n}.
        Assert.Equal(1, Count(calls, "/while-the-host-starts"));
        Assert.DoesNotContain("/warmup/", calls, StringComparison.Ordinal);
    }

    /// <summary>A merge has its diagrams' sources and no pictures of them, so its page draws in the browser whatever it is given.</summary>
    [Theory]
    [InlineData(PlantUmlRendering.NodeJs)]
    [InlineData(PlantUmlRendering.Server)]
    [InlineData(PlantUmlRendering.Local)]
    public void A_merge_draws_in_the_browser_whatever_renderer_it_is_given(PlantUmlRendering rendering)
    {
        _ = Pages(_ => { });

        Assert.Equal(Comparable(Merged(_ => { })), Comparable(Merged(o => o.PlantUmlRendering = rendering)));
    }

    /// <summary>The options a caller hands in are the caller's: neither a run nor a merge writes into them.</summary>
    [Fact]
    public void Neither_a_run_nor_a_merge_changes_the_options_it_is_given()
    {
        var options = Options(o => { o.DependencyColors = new() { ["SqlServer"] = "#123456" }; o.PlantUmlRendering = PlantUmlRendering.Local; o.LocalDiagramRenderer = (_, _) => "<svg></svg>"u8.ToArray(); });
        var before = options with { ComponentDiagramOptions = options.ComponentDiagramOptions! with { } };

        Run(options, _ => { });
        MergeableReportRenderer.Render(new MergeableReport { ComponentRelationships = [new("Caller", "Orders", "HTTP", ["GET"], 1, 1, null)] }, Path.Combine(_dir, "Merged.html"), options: options);

        Assert.Equal(before, options with { ComponentDiagramOptions = before.ComponentDiagramOptions });
        Assert.Null(options.ComponentDiagramOptions!.DependencyColors);
        Assert.False(options.InlineSvgRendering);
    }

    /// <summary>T8: a run that held a part of its tests switched the Specifications off in the caller's object, and the next run's with it.</summary>
    [Fact]
    public void A_partial_runs_options_write_the_specifications_of_the_whole_run_after_it()
    {
        var options = Options(o => { o.ExpectedTestCount = () => 5; o.GenerateSpecificationsReport = true; o.GenerateSpecificationsData = true; o.GenerateSpecificationsMarkdown = true; });

        Run(options, features => features[0].Scenarios = features[0].Scenarios[..3]);
        Assert.Empty(Directory.GetFiles(options.ReportsFolderPath, "Specifications.*"));

        Run(options, Green);
        Assert.Equal(3, Directory.GetFiles(options.ReportsFolderPath, "Specifications.*").Length);
    }

    /// <summary>
    /// The Specifications page describes the tests: what the one place that writes both pages has of their run is on the report alone, and each page
    /// has its own stylesheet and its own say on step numbers.
    /// </summary>
    [Fact]
    public void The_specifications_page_has_nothing_of_the_run_on_it()
    {
        var options = Options(o => o.GenerateSpecificationsReport = true);
        Run(options, Green, name => name switch { "GITHUB_ACTIONS" => "true", "GITHUB_REF_NAME" => "a-branch-of-its-own", "GITHUB_RUN_NUMBER" => "4711", _ => null });
        var report = HtmlReportFile.ReadPlain(Path.Combine(options.ReportsFolderPath, "TestRunReport.html"));
        var specifications = HtmlReportFile.ReadPlain(Path.Combine(options.ReportsFolderPath, "Specifications.html"));

        foreach (var ofTheRun in new[] { "a-branch-of-its-own", "id=\"tab-components\"", "id=\"component-diagram-model\"", "class=\"background-calls", "id=\"tab-diagnostics\"" })
        {
            Assert.Contains(ofTheRun, report, StringComparison.Ordinal);
            Assert.DoesNotContain(ofTheRun, specifications, StringComparison.Ordinal);
        }
        foreach (var ofTheSpecifications in new[] { "class=\"step-number\"", "#6d28d9" })
        {
            Assert.Contains(ofTheSpecifications, specifications, StringComparison.Ordinal);
            Assert.DoesNotContain(ofTheSpecifications, report, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// The Specifications page of a merge is the one its run wrote (R3), with nothing set, with every option set that a file can hold, and for each option that is
    /// that page's alone.
    /// </summary>
    [Theory]
    [InlineData("")]
    [InlineData("everything")]
    [InlineData("SpecificationsTitle")]
    [InlineData("HtmlSpecificationsCustomStyleSheet")]
    [InlineData("SpecificationsShowStepNumbers")]
    [InlineData("SpecificationsToggleDefaults")]
    public void The_merged_specifications_page_is_the_runs(string set)
    {
        var (run, merged) = SpecificationPages(set);

        AssertSame(run, merged);
        // The premise: the page has the run's scenarios on it, and the option changes it.
        Assert.Contains("Refuses a missing order", run, StringComparison.Ordinal);
        if (set.Length > 0)
            Assert.NotEqual(_plainSpecifications ??= Comparable(SpecificationPages("").Run), Comparable(run));
    }

    /// <summary>
    /// T31: a suite run whole, and the same suite over four shards, merged. The specifications as data and as Markdown are the same bytes, and so is the
    /// component diagram's page; the Specifications page has the same elements.
    /// </summary>
    [Fact]
    public void Four_shards_merge_into_the_specifications_and_the_diagram_of_the_whole_run()
    {
        // In the run's order, which a tie of the timeline and the lines of the diagram follow; two of the cuts are through the rows of one test.
        string[] tests = ["create", "row-a", "row-b", "named-c", "named-d", "fails", "silent"];
        string[][] shards = [["create", "row-a"], ["row-b", "named-c"], ["named-d", "fails"], ["silent"]];
        var whole = Suite("whole", tests);
        var files = shards.Select((held, i) => Path.Combine(Suite("shard-" + i, held), "TestRunReport.json")).ToArray();
        // The premise: together they hold each test once, and a shard writes no specifications of its own.
        Assert.Equal(tests, shards.SelectMany(held => held));
        Assert.All(files, file => Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(file)!, "Specifications.*")));

        var merged = Path.Combine(_dir, "merged-shards");
        var error = new StringWriter();
        Assert.True(Kronikol.Tool.MergeCommand.Run([.. files, "-o", Path.Combine(merged, "TestRunReport.html")], TextWriter.Null, error, _ => null) == 0, error.ToString());

        foreach (var name in new[] { "Specifications.yml", "Specifications.md", "ComponentDiagram.html" })
        {
            Assert.NotEmpty(File.ReadAllText(Path.Combine(whole, name)));
            Assert.Equal(File.ReadAllText(Path.Combine(whole, name)), File.ReadAllText(Path.Combine(merged, name)));
        }
        AssertSame(HtmlReportFile.ReadPlain(Path.Combine(whole, "Specifications.html")), HtmlReportFile.ReadPlain(Path.Combine(merged, "Specifications.html")));

        string Suite(string name, string[] held)
        {
            var options = Options(o =>
            {
                Everything(o);
                Described(o);
                o.ReportsFolderPath = Path.Combine(_dir, name);
                o.GenerateComponentDiagram = o.GenerateSpecificationsReport = o.GenerateSpecificationsData = o.GenerateSpecificationsMarkdown = true;
                o.ComponentDiagramOptions!.RelationshipLabelFormatter = null;
                // The message for a call without a flow counts the spans of the process that ran the tests, and each shard is one of its own.
                o.InternalFlowNoDataBehavior = InternalFlowNoDataBehavior.HideLink;
                o.ExpectedTestCount = () => tests.Length;
            });
            Run(options, Green, held: held);
            return options.ReportsFolderPath;
        }
    }

    /// <summary>The Specifications page a run writes, told <paramref name="set"/>, and the one <c>kronikol merge</c> writes of its file, told nothing.</summary>
    private (string Run, string Merged) SpecificationPages(string set)
    {
        var options = Options(o =>
        {
            o.GenerateSpecificationsReport = true;
            if (set == "everything")
            {
                Everything(o);
                Described(o);
                o.ComponentDiagramOptions!.RelationshipLabelFormatter = null;
            }
            else if (set.Length > 0)
                OfTheSpecifications[set](o);
        });
        Run(options, Green);
        var run = HtmlReportFile.ReadPlain(Path.Combine(options.ReportsFolderPath, "Specifications.html"));
        ByTheCommand();
        return (run, HtmlReportFile.ReadPlain(Path.Combine(_dir, "command", "Specifications.html")));
    }

    private static string? _plainSpecifications;

    /// <summary>What the Specifications page has of its own.</summary>
    private static readonly Dictionary<string, Action<ReportConfigurationOptions>> OfTheSpecifications = new()
    {
        ["SpecificationsTitle"] = o => o.SpecificationsTitle = "What the shop does",
        ["HtmlSpecificationsCustomStyleSheet"] = o => o.HtmlSpecificationsCustomStyleSheet = ".specified{color:#010203}",
        ["SpecificationsShowStepNumbers"] = o => o.SpecificationsShowStepNumbers = false,
        ["SpecificationsToggleDefaults"] = o =>
        {
            o.SpecificationsToggleDefaults.HeadersShown = true;
            o.SpecificationsToggleDefaults.FeaturesExpanded = true;
            // Another tab than the run report's, whose popups are the ones the file has.
            o.SpecificationsToggleDefaults.InternalFlowTab = InternalFlowTab.FlameChart;
        },
    };

    private static void Described(ReportConfigurationOptions o)
    {
        foreach (var set in OfTheSpecifications.Values)
            set(o);
        o.SpecificationsToggleDefaults.InternalFlowTab = InternalFlowTab.Activity;
    }

    /// <summary>
    /// Every parameter of the page writer is one <see cref="ReportGenerator.WritePage"/> gives it. An optional parameter nobody passes
    /// compiles, which is how a merged page came to lack what its run's had, eight releases in a row.
    /// </summary>
    [Fact]
    public void The_one_place_that_writes_a_page_gives_every_parameter()
    {
        var source = File.ReadAllText(Path.Combine(RepositoryRoot(), "src", "Kronikol", "Reports", "ReportGenerator.cs"));
        var from = source.IndexOf("internal static string WritePage(", StringComparison.Ordinal);
        var call = source[from..source.IndexOf(");\n", from, StringComparison.Ordinal)];
        var parameters = typeof(ReportGenerator).GetMethod(nameof(ReportGenerator.GenerateHtmlReportCore), System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.GetParameters();
        string[] elsewhere =
        [
            // the first seven, by place
            "diagrams", "features", "startRunTime", "endRunTime", "stylesheet", "fileName", "title",
            // componentDiagram holds it
            "componentDiagramPlantUml"
        ];

        var missing = parameters.Select(p => p.Name!).Except(elsewhere).Where(name => !Regex.IsMatch(call, $@"\b{name}: ")).ToList();

        Assert.True(parameters.Length > 50, "the writer was not found");
        Assert.True(missing.Count == 0, "WritePage gives the page no " + string.Join(", ", missing));
        // and nobody else writes a page of their own
        Assert.Equal(3, Regex.Matches(source, @"\bGenerateHtmlReportCore\(").Count);
        Assert.DoesNotContain("GenerateHtmlReportCore", File.ReadAllText(Path.Combine(RepositoryRoot(), "src", "Kronikol", "Reports", "Merge", "MergeableReportRenderer.cs")), StringComparison.Ordinal);
    }

    private static string RepositoryRoot()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "Kronikol.sln")))
            folder = folder.Parent;
        return folder?.FullName ?? throw new InvalidOperationException("the repository was not found above " + AppContext.BaseDirectory);
    }

    // ─── The options ───────────────────────────────────────────

    private static readonly Dictionary<string, Action<ReportConfigurationOptions>> Single = new()
    {
        ["TestRunReportTitle"] = o => o.TestRunReportTitle = "Orders tests",
        ["FixedNameForReceivingService"] = o => { o.ComponentDiagramOptions = null; o.FixedNameForReceivingService = "Orders"; },
        ["ComponentDiagramOptions.Title"] = o => o.ComponentDiagramOptions!.Title = "Orders architecture",
        ["CustomCss"] = o => o.CustomCss = ".probe{color:#010203}",
        ["CustomLogoHtml"] = o => o.CustomLogoHtml = "<b>LOGO</b>",
        ["CustomFaviconBase64"] = o => o.CustomFaviconBase64 = "UFJPQkU=",
        ["InternalFlowPopupCustomStyleSheet"] = o => o.InternalFlowPopupCustomStyleSheet = ".iflow-popup{color:#010203}",
        ["GenerateComponentDiagram"] = o => o.GenerateComponentDiagram = false,
        ["ComponentDiagramOptions.EmbedInTestRunReport"] = o => o.ComponentDiagramOptions!.EmbedInTestRunReport = false,
        ["ComponentDiagramOptions.ParticipantFilter"] = o => o.ComponentDiagramOptions!.ParticipantFilter = p => p is not ("Telemetry" or "Caller"),
        ["MaxParameterColumns"] = o => o.MaxParameterColumns = 1,
        ["TitleizeParameterNames"] = o => o.TitleizeParameterNames = false,
        ["TitleWords"] = o => o.TitleWords = ["PostgreSQL", "APIVersion"],
        ["SeparateBackgroundSteps"] = o => o.SeparateBackgroundSteps = true,
        ["CollapseRepeatedStepKeywords"] = o => o.CollapseRepeatedStepKeywords = false,
        ["TestRunReportShowStepNumbers"] = o => o.TestRunReportShowStepNumbers = true,
        ["ShowNoInteractionsMarker"] = o => o.ShowNoInteractionsMarker = false,
        ["GroupParameterizedTests"] = o => o.GroupParameterizedTests = false,
        ["HistoryShapeTemplates"] = o => o.HistoryShapeTemplates.Add(new HistoryShapeTemplate(@"/warmup/\d+", "/while-the-host-starts")),
        ["NotePayloadFormat"] = o => o.NotePayloadFormat = NotePayloadFormat.Json,
        ["FullSearchIndex"] = o => o.FullSearchIndex = false,
        ["RenderCollapsedSubStepsOnExpand"] = o => o.RenderCollapsedSubStepsOnExpand = false,
        ["BrowserRenderWorkers"] = o => o.BrowserRenderWorkers = 1,
        ["BrowserRenderCacheMegabytes"] = o => o.BrowserRenderCacheMegabytes = 7,
        ["BrowserFragmentMaxHeight"] = o => o.BrowserFragmentMaxHeight = 1234,
        ["TestRunReportToggleDefaults"] = o =>
        {
            o.TestRunReportToggleDefaults.HeadersShown = true;
            o.TestRunReportToggleDefaults.FeaturesExpanded = true;
            o.TestRunReportToggleDefaults.ScenariosExpanded = true;
            o.TestRunReportToggleDefaults.TagFilterMode = FilterCombinationMode.And;
            o.TestRunReportToggleDefaults.BackgroundStepsOpen = true;
            o.TestRunReportToggleDefaults.InternalFlowTab = InternalFlowTab.FlameChart;
        },
    };

    /// <summary>Every option that shapes a page, away from its default at once.</summary>
    private static void Everything(ReportConfigurationOptions o)
    {
        foreach (var (name, set) in Single)
            if (name is not ("GenerateComponentDiagram" or "ComponentDiagramOptions.EmbedInTestRunReport" or "FixedNameForReceivingService" or "ShowNoInteractionsMarker" or "GroupParameterizedTests"))
                set(o);
        o.DependencyColors = new() { [DependencyCategories.SqlServer] = "#123456" };
        o.ComponentDiagramOptions!.ArrowColorMode = ArrowColorMode.Performance;
        o.ComponentDiagramOptions.RelationshipLabelFormatter = r => "calls " + r.Service;
        o.PayloadScrollLines = 12;
        o.InternalFlowHasDataBehavior = InternalFlowHasDataBehavior.ShowLink;
        o.ShowReportDiagnosticsSection = false;
        // Settled when the shard is written, and carried by its diagrams, its flows and its texts.
        o.SeparateSetup = true;
        o.PlantUmlTheme = "plain";
        o.DiagramNoteWrapWidth = 900;
        o.InternalFlowNoDataBehavior = InternalFlowNoDataBehavior.ShowMessage;
    }

    private ReportConfigurationOptions Options(Action<ReportConfigurationOptions> set)
    {
        var options = new ReportConfigurationOptions
        {
            ReportsFolderPath = Path.Combine(_dir, "run"), SuiteName = "Shop.Tests", GenerateMergeableData = true, CompressTestRunReport = false, WriteHistoryLedger = false,
            GenerateHistoryFragment = false, GenerateSpecificationsReport = false, GenerateSpecificationsData = false, WriteQueryScript = false, WriteAgentInstructions = false,
            GenerateServiceCard = false, WriteRunSummaryToConsole = false, GenerateFailuresDigest = false, GenerateLabsReport = false, HistoryRunId = "r1", KeepRuns = 0,
            // What a merge says of history it reads from the ledger it is given, and this one is given none.
            EmbedHistoryInReport = false,
            InternalFlowSpanGranularity = InternalFlowSpanGranularity.Full, ComponentDiagramOptions = new ComponentDiagramOptions()
        };
        set(options);
        return options;
    }

    // ─── The two pages ─────────────────────────────────────────

    private (string Run, string Merged) AssertSamePage(Action<ReportConfigurationOptions> set)
    {
        var pages = Pages(set);
        AssertSame(pages.Run, pages.Merged);
        return pages;
    }

    private static void AssertSame(string one, string other)
    {
        var (run, merged) = (Comparable(one).Split('\n'), Comparable(other).Split('\n'));
        var at = Enumerable.Range(0, Math.Max(run.Length, merged.Length)).FirstOrDefault(i => run.ElementAtOrDefault(i) != merged.ElementAtOrDefault(i), -1);
        if (at < 0)
            return;
        var (left, right) = (run.ElementAtOrDefault(at) ?? "(nothing)", merged.ElementAtOrDefault(at) ?? "(nothing)");
        var from = Math.Max(0, left.Zip(right).TakeWhile(pair => pair.First == pair.Second).Count() - 80);
        Assert.Fail($"the pages part at element {at} of {run.Length} and {merged.Length}, character {from}:\n  run:    {Shown(left, from)}\n  merged: {Shown(right, from)}\n  after:  {Shown(run.ElementAtOrDefault(at - 1) ?? "", 0)}");
    }

    private static string Shown(string element, int from) =>
        element.Length <= from ? "(its end)" : element[from..Math.Min(element.Length, from + 400)];

    /// <summary>The page a run writes with <paramref name="set"/>, and the one a merge of its file draws, given the same options or <paramref name="merge"/>.</summary>
    private (string Run, string Merged) Pages(Action<ReportConfigurationOptions> set, Action<ReportConfigurationOptions>? merge = null, Action<Feature[]>? features = null)
    {
        var options = Options(set);
        Run(options, features ?? (_ => { }));
        return (HtmlReportFile.ReadPlain(Path.Combine(options.ReportsFolderPath, "TestRunReport.html")), Merged(merge ?? set));
    }

    /// <summary>The page a merge of the last run's file draws, given options of its own.</summary>
    private string Merged(Action<ReportConfigurationOptions> set)
    {
        var options = Options(set);
        return HtmlReportFile.ReadPlain(MergeableReportRenderer.Render(MergeableReportRenderer.MergeFiles([Path.Combine(options.ReportsFolderPath, "TestRunReport.json")]),
            Path.Combine(_dir, "merged", "TestRunReport.html"), options: options));
    }

    /// <summary>
    /// A run is a process of its own: its page offers a toggle for whatever a call of its process drew, and says what it found among them. This process
    /// has drawn for thousands of tests, so the class passed alone and failed in the suite without this. It may empty the log because nothing runs
    /// beside it (<see cref="WholeRunComparisonCollection"/>).
    /// </summary>
    private static void ForgetEveryRun()
    {
        RequestResponseLogger.Clear();
        DefaultDiagramsFetcher.Reset();
    }

    /// <summary>The page <c>kronikol merge</c> draws of the last run's file, given nothing but the file.</summary>
    private string ByTheCommand(params string[] arguments)
    {
        var output = Path.Combine(_dir, "command", "TestRunReport.html");
        var error = new StringWriter();
        var exit = Kronikol.Tool.MergeCommand.Run([Path.Combine(_dir, "run", "TestRunReport.json"), "-o", output, .. arguments], TextWriter.Null, error, _ => null);
        Assert.True(exit == 0, error.ToString());
        return HtmlReportFile.ReadPlain(output);
    }

    private void Run(ReportConfigurationOptions options, Action<Feature[]> change, Func<string, string?>? environment = null, string[]? held = null)
    {
        ForgetEveryRun();
        var features = Model(_barsAndNotes, held);
        change(features);
        ReportGenerator.CreateStandardReportsWithDiagramsInEnvironment(features, Start, Start.AddSeconds(2), options, RunEnvironment.Unrecorded, environment ?? (_ => null));
        DefaultDiagramsFetcher.Reset();
    }

    /// <summary>
    /// A page as its elements, one a line, with what it holds compressed opened: every diagram's source under its id, and the popups' data.
    /// A whole-test flow's source stands with its element, wherever the page keeps it: a run's page keeps it with the other diagrams' sources,
    /// and a file, which has no page yet, in the element itself, so a merge's page does too.
    /// Two pages compare as what a reader's browser gets, not as how each happened to be packed.
    /// </summary>
    private static string Comparable(string html)
    {
        var flows = new Dictionary<string, string>(StringComparer.Ordinal);
        var unpacked = Regex.Replace(html, "<script id=\"puml-data\" type=\"application/json\">(.*?)</script>", m =>
        {
            var sources = JsonDocument.Parse(m.Groups[1].Value).RootElement.EnumerateObject().Select(e => (e.Name, Source: OneLine(Inflate(e.Value.GetString()!)))).ToList();
            foreach (var (name, source) in sources.Where(s => s.Name.StartsWith("iflow-puml-whole-", StringComparison.Ordinal)))
                flows[name] = source;
            return "\n" + string.Join("\n", sources.Where(s => !flows.ContainsKey(s.Name)).Select(s => $"{s.Name}: {s.Source}"));
        }, RegexOptions.Singleline);
        unpacked = Regex.Replace(unpacked, "(<div class=\"plantuml-browser iflow-diagram\" id=\"(iflow-puml-whole-[^\"]+)\")( data-plantuml-z=\"([^\"]+)\")?([^>]*>)",
            m => $"{m.Groups[1].Value}{m.Groups[5].Value}\n{(m.Groups[4].Success ? OneLine(Inflate(m.Groups[4].Value)) : flows[m.Groups[2].Value])}\n");
        unpacked = Opened(unpacked);
        // Where the page was written, which the Diagnostics tab says.
        unpacked = Regex.Replace(unpacked, @"kronikol-merged-page[A-Za-z0-9.]+", "kronikol-merged-page");
        return string.Join("\n", Regex.Split(unpacked, @"(?=<)|\n").Select(t => t.Trim()).Where(t => t.Length > 0));
    }

    /// <summary>
    /// Whatever is left compressed, opened, and what that holds compressed too: the search index, the map of the flows and the diagrams in it. Left
    /// packed, the random ids inside made two runs told the same differ, and a fact that asks whether an option changes the page proved nothing.
    /// </summary>
    private static string Opened(string text) =>
        Regex.Replace(text.Replace("\\u002B", "+", StringComparison.Ordinal), "H4sI[A-Za-z0-9+/=]{20,}", m => Opened(OneLine(Inflate(m.Value))));

    private static string OneLine(string text) => text.Replace("\r", "\\r").Replace("\n", "\\n").Replace("<", "&lt;");

    private static string Inflate(string text)
    {
        using var gzip = new GZipStream(new MemoryStream(Convert.FromBase64String(text)), CompressionMode.Decompress);
        return new StreamReader(gzip).ReadToEnd();
    }

    /// <summary>The one scenario of <see cref="Model"/> that made no call.</summary>
    private const string Silent = "Validates in memory";

    /// <summary>The scenarios, by name, that a page says made no calls.</summary>
    private static string[] SaidToHaveCalledNothing(string html) =>
        Regex.Split(html, "<details class=\"scenario(?=[ \"])").Skip(1).Where(scenario => scenario.Contains("data-no-interactions", StringComparison.Ordinal))
            .Select(scenario => WebUtility.HtmlDecode(Regex.Match(scenario, "data-scenario-name=\"([^\"]*)\"").Groups[1].Value)).ToArray();

    private static int Count(string text, string what) => text.Split(what).Length - 1;

    private static string Body(string html) => html[html.IndexOf("<body", StringComparison.Ordinal)..];

    private static string ComponentsTab(string html)
    {
        var from = html.IndexOf("id=\"component-diagram\"", StringComparison.Ordinal);
        Assert.True(from > 0, "the page has no Components tab");
        return html[from..html.IndexOf("</script>", html.IndexOf("id=\"component-diagram-model\"", from, StringComparison.Ordinal), StringComparison.Ordinal)];
    }

    private static string BackgroundCalls(string html)
    {
        var from = html.IndexOf("class=\"background-calls", StringComparison.Ordinal);
        Assert.True(from > 0, "the page has no Background calls section");
        return html[from..html.IndexOf("</details>", from, StringComparison.Ordinal)];
    }

    // ─── The run ───────────────────────────────────────────────

    private static void Green(Feature[] features)
    {
        foreach (var scenario in features.SelectMany(f => f.Scenarios))
        {
            scenario.Result = ExecutionResult.Passed;
            scenario.ErrorMessage = null;
        }
    }

    /// <summary>
    /// A run with each thing a page can hold: spans, a parameterised test, a failure, a scenario without calls and a call of no scenario. Or a shard of it, with the
    /// tests <paramref name="held"/> names and the calls they made.
    /// </summary>
    private static Feature[] Model(bool barsAndNotes, string[]? held = null)
    {
        // The same ids every time: a run starts with nothing in the log, and the page's search index is made of what they are in. The trace is the
        // run's own, as the spans of the runs before it stay in the process's store.
        var pairs = 0;
        var trace = ActivityTraceId.CreateRandom();
        var caller = new ActivityContext(trace, ActivitySpanId.CreateFromString("b7ad6b7169203331"), ActivityTraceFlags.Recorded);
        using var source = new ActivitySource("MergedPage");
        using var listener = new ActivityListener { ShouldListenTo = s => s.Name == source.Name, Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded };
        ActivitySource.AddActivityListener(listener);

        const string json = "{\"orderId\":1,\"customer\":{\"name\":\"Ada\",\"tier\":\"gold\"},\"lines\":[{\"sku\":\"a\",\"qty\":2}]}";
        Span("SELECT orders", 5, 6);
        Span("Publish order", 14, 4);
        Call("create", "Caller", "Orders", HttpMethod.Post, "http://orders/orders", HttpStatusCode.Created, json, 0, spans: true, phase: TestPhase.Setup);
        Call("create", "Orders", "Orders DB", "Insert", "sql://orders-db/orders", "OK", null, 40, DependencyCategories.SqlServer);
        Call("create", "Orders", "Telemetry", HttpMethod.Post, "http://telemetry/v1", HttpStatusCode.OK, null, 80);
        Call("create", "Orders", "Stock", HttpMethod.Get, "http://stock/stock/1", HttpStatusCode.OK, json, 120);
        // A When bar, which ends a setup, and a broker: with the note, the database and the payloads, one of everything a page has a toggle for.
        if (barsAndNotes && Holds("create"))
            DefaultTrackingDiagramOverride.InsertPlantUml(Id("create"), "hnote across <<stepDelimiter>> #black:<color:white>When the order is placed", DiagramMarkerKind.Step);
        Call("create", "Orders", "Orders queue", "Send", "servicebus://orders-queue/orders", "OK", json, 160, DependencyCategories.ServiceBus);
        foreach (var row in new[] { "a", "b" })
            Call("row-" + row, "Caller", "Orders", HttpMethod.Get, "http://orders/orders/" + row, HttpStatusCode.OK, json, 200);
        foreach (var name in new[] { "c", "d" })
            Call("named-" + name, "Caller", "Orders", HttpMethod.Put, "http://orders/lines/" + name, HttpStatusCode.OK, json, 230);
        Call("fails", "Caller", "Orders", HttpMethod.Get, "http://orders/orders/404", HttpStatusCode.InternalServerError, json, 260);

        // The one that calls nothing asserts something, so it has a diagram, with a note in it and no call.
        if (barsAndNotes && Holds("silent"))
            DefaultTrackingDiagramOverride.InsertPlantUml(Id("silent"), "hnote across <<assertionNote>> #lightgreen\n\u2713 a -> b is refused\nend note", DiagramMarkerKind.Assertion);

        Scenario Row(string value) => new()
        {
            Id = Id("row-" + value), DisplayName = $"Reads an order (orderKey: {value}, api_version: 2)", Result = ExecutionResult.Passed, Duration = TimeSpan.FromMilliseconds(20),
            OutlineId = "Reads an order", ExampleValues = new() { ["orderKey"] = value, ["api_version"] = "2" }, Steps = [Step("Given", "an order " + value), Step("When", "it is read")]
        };
        Scenario Named(string value) => new()
        {
            Id = Id("named-" + value), DisplayName = $"Adds a line (sku: {value})", Result = ExecutionResult.Passed, Duration = TimeSpan.FromMilliseconds(20), Steps = [Step("When", "a line is added")]
        };
        Feature[] features =
        [
            new Feature
            {
                DisplayName = "Orders API", Tags = ["orders"], Scenarios =
                [
                    new Scenario
                    {
                        Id = Id("create"), DisplayName = "Creates an order in postgresql", IsHappyPath = true, Result = ExecutionResult.Passed, Duration = TimeSpan.FromMilliseconds(200), Tags = ["smoke"],
                        BackgroundSteps = [Step("Given", "a clean database")],
                        Steps = [Step("Given", "a customer"), Step("Given", "a basket"), Step("When", "the order is placed", sub: [.. Enumerable.Range(1, 30).Select(line => Step("When", $"the client posts line {line} of the basket"))]), Step("Then", "it is created")]
                    },
                    Row("a"), Row("b"),
                    // A test with arguments whose framework says nothing of them: its rows are told by their names.
                    Named("c"), Named("d"),
                    new Scenario
                    {
                        Id = Id("fails"), DisplayName = "Refuses a missing order", Result = ExecutionResult.Failed, Duration = TimeSpan.FromMilliseconds(30), ErrorMessage = "Expected 404 but got 500",
                        ErrorStackTrace = "at X()", BackgroundSteps = [Step("Given", "a clean database")], Steps = [Step("When", "it is read"), Step("Then", "404 comes back", ExecutionResult.Failed)]
                    },
                    new Scenario { Id = Id("silent"), DisplayName = "Validates in memory", Result = ExecutionResult.Passed, Duration = TimeSpan.FromMilliseconds(2), Steps = [Step("Then", "nothing is called")] }
                ]
            }
        ];
        // A call that carried a scenario's identity after the scenario had ended: the host's own, of no scenario.
        features[0].Scenarios[0].EndedAt = new DateTimeOffset(Start.AddMilliseconds(500));
        Call("create", "Orders", "Stock", HttpMethod.Get, "http://stock/warmup/77", HttpStatusCode.OK, null, 600, inherited: true);
        Call("create", "Orders", "Stock", HttpMethod.Get, "http://stock/warmup/78", HttpStatusCode.OK, null, 700, inherited: true);
        features[0].Scenarios = [.. features[0].Scenarios.Where(s => Holds(s.Id[2..]))];
        return features;

        static string Id(string test) => "t-" + test;

        bool Holds(string test) => held is null || held.Contains(test);

        static ScenarioStep Step(string keyword, string text, ExecutionResult result = ExecutionResult.Passed, ScenarioStep[]? sub = null) =>
            new() { Keyword = keyword, Text = text, Status = result, Duration = TimeSpan.FromMilliseconds(3), SubSteps = sub };

        void Span(string name, int at, int ms)
        {
            var span = source.StartActivity(name, ActivityKind.Internal, caller)!;
            span.SetStartTime(Start.AddMilliseconds(at));
            span.SetEndTime(Start.AddMilliseconds(at + ms));
            span.Stop();
            InternalFlowSpanStore.Add(span);
        }

        void Call(string test, string from, string to, object method, string uri, object? code, string? body, int at, string? category = null, bool spans = false, TestPhase phase = TestPhase.Action, bool inherited = false)
        {
            // Counted whether or not the shard holds the test, so that a call has the id it has in the whole run.
            var (traceId, pair) = (new Guid(++pairs, 0, 1, new byte[8]), new Guid(pairs, 0, 2, new byte[8]));
            if (!Holds(test))
                return;
            OneOf<HttpMethod, string> verb = method is HttpMethod http ? http : (string)method;
            OneOf<HttpStatusCode, string>? status = code is HttpStatusCode number ? number : code is string text ? text : null;
            (string, string?)[] headers = [("Content-Type", "application/json"), ("X-Correlation-Id", "abc")];
            var request = new RequestResponseLog(test, Id(test), verb, body, new Uri(uri), headers, to, from, RequestResponseType.Request, traceId, pair, false, DependencyCategory: category)
            {
                Timestamp = Start.AddMilliseconds(at), Phase = phase, ActivityTraceId = spans ? trace.ToString() : null, ActivitySpanId = spans ? caller.SpanId.ToString() : null,
                AttributionSource = inherited ? AttributionSource.TestContext : null
            };
            RequestResponseLogger.Log(request);
            RequestResponseLogger.Log(request with { Type = RequestResponseType.Response, StatusCode = status, Timestamp = Start.AddMilliseconds(at + 30), ActivityTraceId = null, ActivitySpanId = null });
        }
    }
}
