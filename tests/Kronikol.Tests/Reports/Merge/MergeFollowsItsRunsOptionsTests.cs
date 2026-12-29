using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kronikol.ComponentDiagram;
using Kronikol.Reports;
using Kronikol.Reports.Merge;
using Kronikol.Tool;
using Kronikol.Tracking;

namespace Kronikol.Tests.Reports.Merge;

/// <summary>
/// What a merge does with the options its reports carry (plans/MERGE_AS_ONE_RUN_PLAN.md 6.2): follows the ones they agree on, says which they differ on,
/// and obeys the caller over both. That the page is then the run's page is <see cref="MergedPageIsTheRunsPageTests"/>'; what the options look like in the
/// file is <see cref="ReportOptionsDataTests"/>'.
/// </summary>
[Collection("DiagramsFetcher")]
public class MergeFollowsItsRunsOptionsTests : IDisposable
{
    private static readonly DateTime Start = new(2026, 12, 28, 9, 0, 0, DateTimeKind.Utc);
    private readonly string _dir = Directory.CreateTempSubdirectory("kronikol-merge-options").FullName;

    public void Dispose()
    {
        DefaultDiagramsFetcher.Reset();
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        GC.SuppressFinalize(this);
    }

    // ─── Agreed, and not ───────────────────────────────────────

    /// <summary>T12: one report differs on one option, so that one is at its default, the others are kept, and whoever can settle it is told which it is.</summary>
    [Fact]
    public void An_option_the_reports_differ_on_is_left_at_its_default_and_named()
    {
        var shards = new[] { Shard("a", o => { Look(o); o.TestRunReportTitle = "Orders tests"; }), Shard("b", o => { Look(o); o.TestRunReportTitle = "Payments tests"; }), Shard("c", Look) };

        var (page, output, _) = Merge(shards);

        Assert.Contains("SHOP-LOGO", page, StringComparison.Ordinal);
        Assert.Contains(".shop-probe{color:#010203}", page, StringComparison.Ordinal);
        Assert.Contains("<title>Test Run Report</title>", page, StringComparison.Ordinal);
        Assert.Contains("The reports differ on 1 report option, left at its default: testRunReportTitle. Set it with --report-options.", output, StringComparison.Ordinal);
    }

    [Fact]
    public void Reports_that_agree_are_said_nothing_of()
    {
        var (page, output, _) = Merge([Shard("a", Look), Shard("b", Look)]);

        Assert.Contains("SHOP-LOGO", page, StringComparison.Ordinal);
        Assert.DoesNotContain("differ", output, StringComparison.Ordinal);
    }

    /// <summary>The number of a suite's tests is that suite's own, and nothing for anybody to settle.</summary>
    [Fact]
    public void Reports_that_differ_on_how_many_tests_they_expect_are_said_nothing_of()
    {
        var (_, output, _) = Merge([Shard("a", o => o.ExpectedTestCount = () => 5), Shard("b", _ => { })]);

        Assert.DoesNotContain("differ", output, StringComparison.Ordinal);
    }

    /// <summary>What the specifications look like is asked for as the report's look is, and not of somebody who wants none.</summary>
    [Fact]
    public void Reports_that_differ_on_their_specifications_are_said_so()
    {
        var shards = new[] { Shard("a", o => o.SpecificationsTitle = "Orders"), Shard("b", o => o.SpecificationsToggleDefaults.FeaturesExpanded = true) };

        Assert.Contains("The reports differ on 2 report options, left at their defaults: specificationsTitle, specificationsToggleDefaults.featuresExpanded.", Merge(shards).Output, StringComparison.Ordinal);
        Assert.DoesNotContain("differ", Merge(shards, "--no-specifications").Output, StringComparison.Ordinal);
    }

    /// <summary>T16: a report from an older Kronikol cannot say, so the others decide. (On the server of a CI summary's pictures it keeps them out.)</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_report_that_cannot_say_votes_neither_way(bool saysTheServerAlone)
    {
        var old = Shard("old", _ => { });
        Edit(old, root =>
        {
            if (saysTheServerAlone)
                root["reportOptions"]!.AsObject().Remove("recordedBy");
            else
                root.Remove("reportOptions");
        });

        var (page, output, _) = Merge([Shard("a", Look), old, Shard("b", Look)]);

        Assert.Contains("SHOP-LOGO", page, StringComparison.Ordinal);
        Assert.DoesNotContain("differ", output, StringComparison.Ordinal);
    }

    /// <summary>A merge of reports none of which can say draws at the defaults, and its file does not claim to know.</summary>
    [Fact]
    public void Reports_none_of_which_can_say_merge_as_they_did()
    {
        var shards = new[] { Shard("a", Look), Shard("b", Look) };
        foreach (var shard in shards)
            Edit(shard, root => root.Remove("reportOptions"));

        var (page, _, file) = Merge(shards);

        Assert.DoesNotContain("SHOP-LOGO", page, StringComparison.Ordinal);
        Assert.False(Root(file).ContainsKey("reportOptions"));
    }

    /// <summary>
    /// Files of 5.37.1 to 5.38 name the server and cannot say the rest. Neither can their merge, which must not claim to: a newer report merged with it
    /// decides.
    /// </summary>
    [Fact]
    public void A_merge_that_knows_the_server_alone_says_the_server_alone()
    {
        var shards = new[] { Shard("a", _ => { }), Shard("b", _ => { }) };
        foreach (var shard in shards)
            Edit(shard, root => root["reportOptions"]!.AsObject().Remove("recordedBy"));

        var merged = Merge(shards).File;

        Assert.Equal(["plantUmlServerBaseUrl"], Root(merged)["reportOptions"]!.AsObject().Select(member => member.Key));
        Assert.Contains("SHOP-LOGO", Merge([merged, Shard("c", Look)]).Page, StringComparison.Ordinal);
    }

    /// <summary>T20: reports that agree on a diagram colour and not on the diagram's title.</summary>
    [Fact]
    public void An_agreed_colour_does_not_title_the_report()
    {
        Action<ReportConfigurationOptions> Diagram(string title) => o => o.ComponentDiagramOptions = new ComponentDiagramOptions { Title = title, DependencyColors = new() { ["HttpApi"] = "#123456" } };

        var (page, output, _) = Merge([Shard("a", Diagram("Orders")), Shard("b", Diagram("Payments"))]);

        Assert.Contains("<title>Test Run Report</title>", page, StringComparison.Ordinal);
        Assert.Contains("componentDiagramOptions.title", output, StringComparison.Ordinal);
        Assert.DoesNotContain("dependencyColors", output, StringComparison.Ordinal);
    }

    /// <summary>T18: a report of a later version, with options, members and values this one does not know.</summary>
    [Fact]
    public void What_a_later_version_says_and_this_one_does_not_know_is_passed_over()
    {
        var shard = Shard("a", Look);
        Edit(shard, root =>
        {
            var said = root["reportOptions"]!.AsObject();
            said["recordedBy"] = "9.0.0";
            said["anOptionOfALaterVersion"] = "x";
            said["notePayloadFormat"] = "Toml";
            said["payloadScrollLines"] = 7;
        });

        var (page, _, _) = Merge([shard]);

        Assert.Contains("SHOP-LOGO", page, StringComparison.Ordinal);
    }

    /// <summary>T22: a shard told to write its data file alone says nothing of what the merge is for.</summary>
    [Fact]
    public void Shards_told_to_write_their_data_file_alone_merge_into_every_file()
    {
        var folder = Path.GetDirectoryName(Merge([Shard("a", _ => { }), Shard("b", _ => { })]).File)!;

        foreach (var name in new[] { "Combined.html", "Combined.json", "Failures.md", "CLAUDE.md", "AGENTS.md", "service.json", "query.cs", "Specifications.html", "Specifications.yml", "ComponentDiagram.html" })
            Assert.True(File.Exists(Path.Combine(folder, name)), name);
        Assert.Contains("id=\"tab-components\"", ReportHtml.Read(Path.Combine(folder, "Combined.html")), StringComparison.Ordinal);
    }

    // ─── What the caller says ──────────────────────────────────

    /// <summary>T13: the file has the last word over the reports, and the title's flag over the file.</summary>
    [Fact]
    public void The_file_beats_the_reports_and_the_flag_beats_the_file()
    {
        var shards = new[] { Shard("a", o => { Look(o); o.TestRunReportTitle = "Agreed"; }), Shard("b", o => { Look(o); o.TestRunReportTitle = "Agreed"; }) };
        var file = OptionsFile("""
            {
              // as a person writes one
              "testRunReportTitle": "From the file",
              "customLogoHtml": "<b>FILE-LOGO</b>",
              "generateComponentDiagram": false,
            }
            """);

        Assert.Contains("<title>Agreed</title>", Merge(shards).Page, StringComparison.Ordinal);

        var told = Merge(shards, "--report-options", file).Page;
        Assert.Contains("<title>From the file</title>", told, StringComparison.Ordinal);
        Assert.Contains("FILE-LOGO", told, StringComparison.Ordinal);
        Assert.DoesNotContain("SHOP-LOGO", told, StringComparison.Ordinal);
        // What it does not name is still the reports'.
        Assert.Contains(".shop-probe{color:#010203}", told, StringComparison.Ordinal);
        Assert.DoesNotContain("id=\"tab-components\"", told, StringComparison.Ordinal);

        var titled = Merge(shards, "--report-options", file, "-t", "From the flag");
        Assert.Contains("<title>From the flag</title>", titled.Page, StringComparison.Ordinal);
        Assert.Equal("From the flag", Root(titled.File)["reportOptions"]!["testRunReportTitle"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("--report-options")]
    [InlineData("-t")]
    public void What_the_caller_settles_is_not_asked_of_the_caller(string flag)
    {
        var shards = new[] { Shard("a", o => o.TestRunReportTitle = "Orders"), Shard("b", o => o.TestRunReportTitle = "Payments") };

        var (page, output, _) = Merge(shards, flag, flag == "-t" ? "Shop" : OptionsFile("""{ "testRunReportTitle": "Shop" }"""));

        Assert.Contains("<title>Shop</title>", page, StringComparison.Ordinal);
        Assert.DoesNotContain("differ", output, StringComparison.Ordinal);
    }

    /// <summary>T13: everything wrong with the file is said at once, before a report is read, and nothing is written.</summary>
    [Theory]
    [InlineData("""{ "testRunReportTitel": "x", "payloadScrollLines": 7 }""", "testRunReportTitel is no report option", "payloadScrollLines is 7")]
    [InlineData("[]", "one JSON object")]
    [InlineData("null", "one JSON object")]
    [InlineData("{ not json", "are not valid JSON")]
    [InlineData(null, "Could not read the report options")]
    public void An_options_file_that_cannot_be_followed_is_refused(string? written, params string[] said)
    {
        var file = written is null ? Path.Combine(_dir, "nowhere.json") : OptionsFile(written);
        var into = Path.Combine(_dir, "refused");
        var error = new StringWriter();

        // An input that is no report would fail with exit 1 if it were read.
        var exit = MergeCommand.Run([Path.Combine(_dir, "no-report-here"), "-o", Path.Combine(into, "Combined.html"), "--report-options", file], TextWriter.Null, error, _ => null);

        Assert.Equal(2, exit);
        Assert.All(said, words => Assert.Contains(words, error.ToString(), StringComparison.Ordinal));
        Assert.False(Directory.Exists(into));
    }

    [Fact]
    public void The_flag_wants_a_file()
    {
        var error = new StringWriter();

        Assert.Equal(2, MergeCommand.Run(["a.json", "--report-options"], TextWriter.Null, error, _ => null));
        Assert.Contains("Missing value for --report-options", error.ToString(), StringComparison.Ordinal);
    }

    /// <summary>T21 with the file: the server it names is asked, the public one included, which the reports would not have asked.</summary>
    [Theory]
    [InlineData("https://plantuml.com/plantuml", "https://plantuml.com/plantuml")]
    [InlineData("https://ann:s3cret@other.example", "https://other.example")]
    [InlineData("", "")]
    public void The_summary_asks_the_server_the_file_names(string named, string recorded)
    {
        var shards = new[] { Shard("a", o => o.PlantUmlServerBaseUrl = "https://plantuml.corp.example"), Shard("b", o => o.PlantUmlServerBaseUrl = "https://two.corp.example") };

        var (_, output, file) = Merge(shards, "--ci-summary", "--report-options", OptionsFile($$"""{ "plantUmlServerBaseUrl": "{{named}}" }"""));

        var summary = File.ReadAllText(Path.Combine(Path.GetDirectoryName(file)!, "CiSummary.md"));
        if (named.Length > 0)
            Assert.Contains($"![diagram]({named}/svg/", summary, StringComparison.Ordinal);
        else
            Assert.DoesNotContain("![diagram]", summary, StringComparison.Ordinal);
        Assert.DoesNotContain("without pictures", summary, StringComparison.Ordinal);
        Assert.DoesNotContain("PlantUML server", output, StringComparison.Ordinal);
        // The next merge asks it too, and an artifact people download holds no password.
        Assert.Equal(recorded, Root(file)["reportOptions"]!["plantUmlServerBaseUrl"]!.GetValue<string>());
    }

    /// <summary>The files beside the report follow the options too: the runs' for the CI summary, and the caller's switches.</summary>
    [Fact]
    public void The_files_beside_the_report_follow_them()
    {
        var shards = new[] { Shard("a", o => o.MaxCiSummaryDiagrams = 1), Shard("b", o => o.MaxCiSummaryDiagrams = 1) };

        var folder = Path.GetDirectoryName(Merge(shards, "--ci-summary").File)!;
        Assert.Equal(1, File.ReadAllText(Path.Combine(folder, "CiSummary.md")).Split("![diagram](").Length - 1);

        var file = OptionsFile("""{ "generateFailuresDigest": false, "writeAgentInstructions": false, "writeQueryScript": false, "generateServiceCard": false, "generateLabsReport": false, "generateSpecificationsReport": false, "generateSpecificationsData": false, "generateComponentDiagram": false }""");
        folder = Path.GetDirectoryName(Merge(shards, "--report-options", file).File)!;
        Assert.Equal(["Combined.html", "Combined.json"], Directory.GetFiles(folder).Select(Path.GetFileName).Order());
    }

    // ─── What the merged file says ─────────────────────────────

    /// <summary>T14: a merge of a merge and a third report has the options of the merge of the three, and what the flags of the first set.</summary>
    [Fact]
    public void A_merge_of_a_merge_looks_as_the_merge_of_all_of_them()
    {
        var (a, b, c) = (Shard("a", Look), Shard("b", Look), Shard("c", o => { Look(o); o.TestRunReportShowStepNumbers = true; }));

        var first = Merge([a, b]).File;
        Assert.Equal(Said(Merge([a, b, c]).File), Said(Merge([first, c]).File));

        var told = Merge([a, b], "-t", "Shop", "--report-options", OptionsFile("""{ "customCss": ".from-the-file{}" }""")).File;
        var again = Merge([told]);
        Assert.Contains("<title>Shop</title>", again.Page, StringComparison.Ordinal);
        Assert.Contains(".from-the-file{}", again.Page, StringComparison.Ordinal);
        Assert.Contains("SHOP-LOGO", again.Page, StringComparison.Ordinal);
        Assert.Equal(Said(told), Said(again.File));

        static string Said(string file) => Root(file)["reportOptions"]!.ToJsonString();
    }

    /// <summary>What the flags say is recorded where no report could say anything as well.</summary>
    [Fact]
    public void A_merge_of_older_reports_records_what_it_was_told()
    {
        var shard = Shard("a", _ => { });
        Edit(shard, root => root.Remove("reportOptions"));

        var said = Root(Merge([shard], "-t", "Shop").File)["reportOptions"]!.AsObject();

        Assert.Equal("Shop", said["testRunReportTitle"]!.GetValue<string>());
        Assert.True(said.ContainsKey("recordedBy"));
        Assert.False(said.ContainsKey("plantUmlServerBaseUrl"));
    }

    // ─── What a run's file says ────────────────────────────────

    /// <summary>T15: at the defaults, who recorded it and the server; and what the caller gave, not what the run made of it.</summary>
    [Fact]
    public void A_runs_file_says_what_the_run_was_told()
    {
        Assert.Equal(["recordedBy", "plantUmlServerBaseUrl"], Root(Shard("plain", _ => { }))["reportOptions"]!.AsObject().Select(member => member.Key));

        // A shard has a part of the tests: the run switches the Specifications off for itself, and says what it was asked for.
        var asked = 0;
        var said = Root(Shard("part", o => { o.GenerateSpecificationsMarkdown = true; o.ExpectedTestCount = () => { asked++; return 7; }; o.DependencyColors = new() { ["SQL"] = "#123456" }; o.ComponentDiagramOptions = new ComponentDiagramOptions { Title = "Shop" }; }))["reportOptions"]!.AsObject();

        Assert.True(said["generateSpecificationsMarkdown"]!.GetValue<bool>());
        Assert.Equal(7, said["expectedTestCount"]!.GetValue<int>());
        Assert.Equal(1, asked);
        // The run fills its diagram's colours in from its own; the file says them once, where they were given.
        Assert.Equal("""{"title":"Shop"}""", said["componentDiagramOptions"]!.ToJsonString());
        Assert.Matches(@"^\d+\.\d+\.\d+$", said["recordedBy"]!.GetValue<string>());
    }

    /// <summary>T17: a compressed file leaves nulls out, and no theme is still told from the default one.</summary>
    [Fact]
    public void A_compressed_file_says_the_same()
    {
        var file = Shard("k", o => { Look(o); o.HtmlSpecificationsCustomStyleSheet = null; o.CompressTestRunReport = true; });

        var options = MergeableReportReader.ReadFile(file).RunOptions();

        Assert.EndsWith(".krkl", file, StringComparison.Ordinal);
        Assert.Equal("", options.HtmlSpecificationsCustomStyleSheet);
        Assert.Equal("<b>SHOP-LOGO</b>", options.CustomLogoHtml);
    }

    /// <summary>T19: a file with every option set passes the schema this version writes beside it.</summary>
    [Fact]
    public void A_file_with_every_option_set_passes_its_schema()
    {
        var shard = Shard("a", Look);
        Edit(shard, root => root["reportOptions"] = JsonSerializer.SerializeToNode(ReportOptionsData.ToData(ReportOptionsData.OfAReport.ToDictionary(leaf => leaf.Path, leaf => leaf.Path == "expectedTestCount" ? "7" : "\"x\""), "https://plantuml.corp.example", "5.41.0")));
        var schema = Path.Combine(_dir, "Report.schema.json");
        File.Move(ReportGenerator.GenerateTestRunReportSchema($"Options_{Guid.NewGuid():N}.schema.json", DataFormat.Json), schema);

        Assert.Empty(SchemaValidationTests.Validate(schema, shard));
        Edit(shard, root => root["reportOptions"]!["expectedTestCount"] = "seven");
        Assert.NotEmpty(SchemaValidationTests.Validate(schema, shard));
    }

    // ─── For a program ─────────────────────────────────────────

    [Fact]
    public void A_program_that_gives_no_options_gets_its_runs_look_and_can_change_it()
    {
        var merged = MergeableReportRenderer.MergeFiles([Shard("a", o => { Look(o); o.PlantUmlServerBaseUrl = "https://plantuml.corp.example"; }), Shard("b", o => { Look(o); o.PlantUmlServerBaseUrl = "https://plantuml.corp.example"; })]);

        Assert.Contains("SHOP-LOGO", Page(null), StringComparison.Ordinal);
        Assert.DoesNotContain("SHOP-LOGO", Page(new ReportConfigurationOptions()), StringComparison.Ordinal);

        var options = merged.RunOptions();
        Assert.Equal("https://plantuml.corp.example", options.PlantUmlServerBaseUrl);
        options.CustomCss = ".changed{}";
        options.TestRunReportToggleDefaults.FeaturesExpanded = true;
        var changed = Page(options);
        Assert.Contains("SHOP-LOGO", changed, StringComparison.Ordinal);
        Assert.Contains(".changed{}", changed, StringComparison.Ordinal);
        // They are the caller's: the report's own are as they were.
        Assert.Equal(".shop-probe{color:#010203}", merged.RunOptions().CustomCss);
        Assert.Null(merged.RunOptions().TestRunReportToggleDefaults.FeaturesExpanded);

        string Page(ReportConfigurationOptions? given) => ReportHtml.Read(MergeableReportRenderer.Render(merged, Path.Combine(_dir, "Library.html"), options: given));
    }

    // ─── kronikol ingest ───────────────────────────────────────

    /// <summary>#111's second ask: a setting without a flag, for a report whose suite is not .NET. A flag of its own beats the file.</summary>
    [Fact]
    public void An_ingest_takes_the_same_file()
    {
        var captures = Path.Combine(_dir, "calls.ndjson");
        File.WriteAllText(captures, """
            {"testId":"t1","testName":"Places an order","serviceName":"Orders","callerName":"Tests","method":"POST","uri":"http://orders/api/orders","type":"Request","timestamp":"2026-12-28T09:00:01Z","traceId":"6b1f9b1e-0000-0000-0000-000000000001","requestResponseId":"6b1f9b1e-0000-0000-0000-000000000002"}
            {"testId":"t1","testName":"Places an order","serviceName":"Orders","callerName":"Tests","method":"POST","uri":"http://orders/api/orders","type":"Response","statusCode":"201","timestamp":"2026-12-28T09:00:02Z","traceId":"6b1f9b1e-0000-0000-0000-000000000001","requestResponseId":"6b1f9b1e-0000-0000-0000-000000000002"}
            """);
        var file = OptionsFile("""{ "testRunReportTitle": "From the file", "customLogoHtml": "<b>FILE-LOGO</b>", "generateComponentDiagram": false, "showReportDiagnosticsSection": false }""");

        var page = Ingest("--report-options", file);
        Assert.Contains("<title>From the file</title>", page, StringComparison.Ordinal);
        Assert.Contains("FILE-LOGO", page, StringComparison.Ordinal);
        Assert.DoesNotContain("id=\"tab-components\"", page, StringComparison.Ordinal);
        Assert.Contains("id=\"tab-components\"", Ingest(), StringComparison.Ordinal);
        Assert.Contains("<title>From the flag</title>", Ingest("-t", "From the flag", "--report-options", file), StringComparison.Ordinal);

        var error = new StringWriter();
        Assert.Equal(2, IngestCommand.Run([captures, "-o", Path.Combine(_dir, "refused"), "--report-options", OptionsFile("""{ "featuresExpanded": true }""")], TextWriter.Null, error));
        Assert.Contains("(is it testRunReportToggleDefaults.featuresExpanded?)", error.ToString(), StringComparison.Ordinal);
        Assert.False(Directory.Exists(Path.Combine(_dir, "refused")));

        string Ingest(params string[] arguments)
        {
            var folder = Path.Combine(_dir, "ingest-" + Guid.NewGuid().ToString("N")[..8]);
            var said = new StringWriter();
            var exit = IngestCommand.Run([captures, "-o", folder, .. arguments], TextWriter.Null, said);
            Assert.True(exit == 0, said.ToString());
            return ReportHtml.Read(Path.Combine(folder, "TestRunReport.html"));
        }
    }

    [Theory]
    [InlineData("merge")]
    [InlineData("ingest")]
    public void The_help_of_both_commands_says_it(string command)
    {
        var help = new StringWriter();
        if (command == "merge")
            MergeCommand.PrintUsage(help);
        else
            IngestCommand.PrintUsage(help);

        Assert.Contains("--report-options <file>", help.ToString(), StringComparison.Ordinal);
    }

    // ─── Helpers ───────────────────────────────────────────────

    /// <summary>What one suite's shards share.</summary>
    private static void Look(ReportConfigurationOptions options)
    {
        options.CustomLogoHtml = "<b>SHOP-LOGO</b>";
        options.CustomCss = ".shop-probe{color:#010203}";
    }

    private string OptionsFile(string written)
    {
        var file = Path.Combine(_dir, $"options-{Guid.NewGuid():N}.json");
        File.WriteAllText(file, written);
        return file;
    }

    private static JsonObject Root(string file) => JsonNode.Parse(ReportFile.ReadAny(file))!.AsObject();

    private static void Edit(string file, Action<JsonObject> edit)
    {
        var root = Root(file);
        edit(root);
        File.WriteAllText(file, root.ToJsonString());
    }

    private (string Page, string Output, string File) Merge(string[] shards, params string[] arguments)
    {
        var folder = Path.Combine(_dir, "out-" + Guid.NewGuid().ToString("N")[..8]);
        var output = new StringWriter();
        var error = new StringWriter();
        var exit = MergeCommand.Run([.. shards, "-o", Path.Combine(folder, "Combined.html"), .. arguments], output, error, _ => null);
        Assert.True(exit == 0, error.ToString());
        return (ReportHtml.Read(Path.Combine(folder, "Combined.html")), output.ToString() + error, Path.Combine(folder, "Combined.json"));
    }

    /// <summary>One scenario with one call, written by a run told <paramref name="told"/>, and to write its data file alone.</summary>
    private string Shard(string name, Action<ReportConfigurationOptions> told)
    {
        var testId = $"options-{name}-{Guid.NewGuid():N}";
        var pair = Guid.NewGuid();
        foreach (var (type, at) in new[] { (RequestResponseType.Request, 1), (RequestResponseType.Response, 2) })
            RequestResponseLogger.Log(new RequestResponseLog("Place order " + name, testId, HttpMethod.Post, "{}", new Uri("http://orders/api/orders"), [], "Orders", "Tests",
                type, pair, pair, false, type == RequestResponseType.Response ? HttpStatusCode.Created : null) { Timestamp = Start.AddSeconds(at) });
        Feature[] features =
        [
            new Feature { DisplayName = "Orders " + name, Scenarios = [new Scenario { Id = testId, DisplayName = "Place order " + name, Result = ExecutionResult.Passed, Duration = TimeSpan.FromSeconds(1), Steps = [new ScenarioStep { Keyword = "When", Text = "it is placed" }] }] }
        ];
        var options = new ReportConfigurationOptions
        {
            ReportsFolderPath = Path.Combine(_dir, name), GenerateMergeableData = true, CompressTestRunReport = false, SuiteName = "Options.Tests",
            GenerateTestRunReport = false, GenerateSpecificationsReport = false, GenerateSpecificationsData = false, GenerateComponentDiagram = false, GenerateFailuresDigest = false, GenerateServiceCard = false,
            GenerateHistoryFragment = false, GenerateLabsReport = false, WriteAgentInstructions = false, WriteQueryScript = false, WriteRunSummaryToConsole = false
        };
        told(options);

        DefaultDiagramsFetcher.Reset();
        ReportGenerator.CreateStandardReportsWithDiagramsInEnvironment(features, Start, Start.AddMinutes(1), options, RunEnvironment.Unrecorded, _ => null);
        DefaultDiagramsFetcher.Reset();
        return Path.Combine(options.ReportsFolderPath, options.CompressTestRunReport ? "TestRunReport.krkl" : "TestRunReport.json");
    }
}
