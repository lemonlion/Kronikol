using System.Diagnostics;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kronikol.ComponentDiagram;
using Kronikol.Constants;
using Kronikol.History;
using Kronikol.Reports;
using Kronikol.Reports.Merge;
using Kronikol.Tool;
using Kronikol.Tracking;

namespace Kronikol.Tests.Reports.Merge;

/// <summary>
/// A merge writes what a run writes (plans/MERGE_AS_ONE_RUN_PLAN.md R3): the Specifications, whole where each shard's describe a part, and the
/// component diagram's page. That a merged Specifications page is the run's is <see cref="MergedPageIsTheRunsPageTests"/>'.
/// </summary>
[Collection(WholeRunComparisonCollection.Name)]
public class MergeWritesWhatARunWritesTests : IDisposable
{
    private static readonly DateTime Start = new(2026, 12, 28, 9, 0, 0, DateTimeKind.Utc);
    private readonly string _dir = Directory.CreateTempSubdirectory("kronikol-merge-writes").FullName;

    public void Dispose()
    {
        ForgetEveryRun();
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        GC.SuppressFinalize(this);
    }

    // ─── The files ─────────────────────────────────────────────

    /// <summary>What a run writes that a merge does not, and why.</summary>
    private static readonly SortedDictionary<string, string> OfARunAlone = new(StringComparer.Ordinal)
    {
        ["DiagnosticReport.html"] = "what the process that ran the tests held in memory, for whoever asked it to say",
        ["History.run.json"] = "a run's own line for the ledger: kronikol history record folds the shards', and a merge is a drawing of runs already recorded",
        ["Run.json"] = "a run's note of its files, by which the next run moves them aside: a merge keeps no runs",
    };

    /// <summary>
    /// T30, the guard: every switch of an output on, so that one a later version adds is on as well, and is then written by a merge or in the list above
    /// with its reason. Six releases in a row a run wrote a file that nobody had taught a merge.
    /// </summary>
    [Fact]
    public void A_merge_of_one_shard_writes_the_files_its_run_wrote()
    {
        var note = Path.Combine(_dir, "note.txt");
        File.WriteAllText(note, "a note");
        var shard = Shard("everything", told: options =>
        {
            foreach (var output in typeof(ReportConfigurationOptions).GetProperties().Where(p => p.PropertyType == typeof(bool) && (p.Name.StartsWith("Generate", StringComparison.Ordinal) || p.Name.StartsWith("Write", StringComparison.Ordinal))))
                output.SetValue(options, output.Name != nameof(ReportConfigurationOptions.WriteRunSummaryToConsole));
            options.DiagnosticMode = true;
        }, tests: [new("Places an order", Attached: note), new("Attaches what is not there", Attached: Path.Combine(_dir, "gone.txt"))]);
        var run = Files(Path.GetDirectoryName(shard)!);

        var merge = Files(Merge([shard], "--schema", "--ci-summary", "-o", "TestRunReport.html").Folder);

        Assert.Equal([], merge.Except(run));
        Assert.Equal(OfARunAlone.Keys, run.Except(merge));
        // The premise: the run wrote the files this is about.
        foreach (var name in new[] { "Specifications.html", "Specifications.yml", "Specifications.md", "ComponentDiagram.html", "ctrf-report.json", "CiSummary.md", "TestRunReport.labs.html", "attachments/note.txt" })
            Assert.Contains(name, run);
    }

    /// <summary>With nothing asked for: the pages and the data a run writes unasked, from shards that wrote their data file alone.</summary>
    [Fact]
    public void Told_nothing_a_merge_describes_the_whole_suite()
    {
        var (folder, output, _) = Merge([Shard("a", tests: new Test("Places an order")), Shard("b", tests: new Test("Cancels an order"))]);

        Assert.Equal(["ComponentDiagram.html", "Specifications.html", "Specifications.yml"], Files(folder).Where(f => f.StartsWith("Spec", StringComparison.Ordinal) || f.StartsWith("Comp", StringComparison.Ordinal)));
        Assert.Equal(["Cancels an order", "Places an order"], Specified(folder));
        var page = ReportHtml.Read(Path.Combine(folder, "Specifications.html"));
        Assert.Contains("Places an order", page, StringComparison.Ordinal);
        Assert.Contains("Cancels an order", page, StringComparison.Ordinal);
        Assert.Contains("Orders API", Diagram(folder), StringComparison.Ordinal);
        Assert.DoesNotContain("pecification", output, StringComparison.Ordinal);
    }

    /// <summary>The files a run has to be asked for are written where the reports agree on them, and in the form they agree on.</summary>
    [Fact]
    public void What_the_runs_asked_for_a_merge_writes_where_they_agree()
    {
        static void Asked(ReportConfigurationOptions options)
        {
            options.GenerateSpecificationsMarkdown = options.GenerateCtrfReport = true;
            options.SpecificationsDataFormat = DataFormat.Xml;
            options.SpecificationsTitle = "What the shop does";
        }
        var (a, b, plain) = (Shard("a", Asked, tests: new Test("Places an order")), Shard("b", Asked, tests: new Test("Cancels an order")), Shard("c", tests: new Test("Returns an order")));

        var (folder, _, _) = Merge([a, b]);
        Assert.Contains("<Title>What the shop does</Title>", File.ReadAllText(Path.Combine(folder, "Specifications.xml")), StringComparison.Ordinal);
        Assert.StartsWith("# What the shop does", File.ReadAllText(Path.Combine(folder, "Specifications.md")), StringComparison.Ordinal);
        Assert.Contains("<title>What the shop does</title>", ReportHtml.Read(Path.Combine(folder, "Specifications.html")), StringComparison.Ordinal);
        using (var ctrf = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, "ctrf-report.json"))))
            Assert.Equal(["Cancels an order", "Places an order"], ctrf.RootElement.GetProperty("results").GetProperty("tests").EnumerateArray().Select(t => t.GetProperty("name").GetString()!.Split(" > ")[^1]).Order(StringComparer.Ordinal));

        var (partly, output, _) = Merge([a, b, plain]);
        Assert.Equal(["Specifications.html", "Specifications.yml"], Files(partly).Where(f => f.StartsWith("Spec", StringComparison.Ordinal)));
        Assert.False(File.Exists(Path.Combine(partly, "ctrf-report.json")));
        Assert.Contains("The reports differ on 4 report options, left at their defaults: generateCtrfReport, generateSpecificationsMarkdown, specificationsDataFormat, specificationsTitle.", output, StringComparison.Ordinal);
        // Not asked of somebody who wants none of them.
        Assert.Contains("The reports differ on 1 report option, left at its default: generateCtrfReport.", Merge([a, b, plain], "--no-specifications").Output, StringComparison.Ordinal);
    }

    /// <summary>
    /// The component diagram's page is drawn from the counts the reports have of their connections, and not from their calls: a run whose filter left a
    /// service out leaves it out of the merge.
    /// </summary>
    [Fact]
    public void The_component_diagrams_page_is_drawn_from_the_merged_connections()
    {
        var shards = new[] { Shard("a", o => o.ComponentDiagramOptions = new ComponentDiagramOptions { ParticipantFilter = p => p != "Telemetry" }, tests: new Test("Places an order", AlsoCalls: "Telemetry")), Shard("b", tests: new Test("Cancels an order")) };

        var page = Diagram(Merge(shards).Folder);

        Assert.Contains("GET - 2 calls across 2 tests", page.Replace("\\n", " ", StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.DoesNotContain("Telemetry", page, StringComparison.Ordinal);
    }

    /// <summary>Reports that agree on a colour of the diagram and not on its title give a page with the title of one that was given none.</summary>
    [Fact]
    public void A_diagram_nobody_agreed_a_title_for_has_the_default_one()
    {
        Action<ReportConfigurationOptions> Titled(string title) => o => o.ComponentDiagramOptions = new ComponentDiagramOptions { Title = title, DependencyColors = new() { [DependencyCategories.SqlServer] = "#123456" } };

        var folder = Merge([Shard("a", Titled("Orders"), tests: new Test("Places an order", AlsoCalls: "Orders DB")), Shard("b", Titled("Payments"), tests: new Test("Pays for one"))]).Folder;
        var html = File.ReadAllText(Path.Combine(folder, "ComponentDiagram.html"));

        Assert.Contains("<title>Component Diagram</title>", html, StringComparison.Ordinal);
        Assert.Contains("title Component Diagram", Diagram(folder), StringComparison.Ordinal);
        Assert.Contains("#123456", Diagram(folder), StringComparison.Ordinal);
        Assert.Contains("<title>Orders</title>", File.ReadAllText(Path.Combine(Merge([Shard("c", Titled("Orders"), tests: new Test("Returns one"))]).Folder, "ComponentDiagram.html")), StringComparison.Ordinal);
    }

    // ─── Blank ─────────────────────────────────────────────────

    /// <summary>T32: a run's own rule. One test that failed, or that never said how it ended, and the merge cannot say that the system does what they describe.</summary>
    [Theory]
    [InlineData(ExecutionResult.Failed, false, "1 of 3 scenario(s) failed")]
    [InlineData(ExecutionResult.Passed, true, "1 of 3 scenario(s) have no verdict, only a default")]
    public void One_shard_that_cannot_vouch_for_them_leaves_the_specifications_blank(ExecutionResult result, bool defaulted, string why)
    {
        var asked = (ReportConfigurationOptions o) => { o.GenerateSpecificationsMarkdown = true; };
        var good = Shard("good", asked, tests: [new("Places an order"), new("Cancels an order")]);
        var bad = Shard("bad", asked, tests: new Test("Returns an order", result, Defaulted: defaulted));

        var (folder, output, _) = Merge([good, bad]);

        Assert.Equal(0, new FileInfo(Path.Combine(folder, "Specifications.html")).Length);
        Assert.Equal(0, new FileInfo(Path.Combine(folder, "Specifications.yml")).Length);
        // The markdown is for whoever is looking into the failure, in a run as in a merge.
        Assert.Contains("### Returns an order", File.ReadAllText(Path.Combine(folder, "Specifications.md")), StringComparison.Ordinal);
        Assert.Contains($"Specifications.html and Specifications.yml are blank: {why}, and the specification is only published from a green run.", output, StringComparison.Ordinal);

        // The mark is in the merged file too, and a merge of that one is as blank.
        Assert.Equal(0, new FileInfo(Path.Combine(Merge([Path.Combine(folder, "Combined.json"), Shard("more", asked, tests: new Test("Asks for a receipt"))]).Folder, "Specifications.yml")).Length);
        Assert.DoesNotContain("blank", Merge([good]).Output, StringComparison.Ordinal);
        Assert.NotEmpty(Specified(Merge([good]).Folder));
    }

    /// <summary>Every run of a scenario counts, and not only the one that is described: a re-run that failed leaves them blank.</summary>
    [Theory]
    [InlineData(ExecutionResult.Passed, ExecutionResult.Failed)]
    [InlineData(ExecutionResult.Failed, ExecutionResult.Passed)]
    public void A_scenario_that_failed_in_one_of_its_runs_blanks_them(ExecutionResult first, ExecutionResult second)
    {
        var (folder, output, _) = Merge([Shard("first", tests: new Test("Places an order", first)), Shard("second", tests: new Test("Places an order", second, Seconds: 2))]);

        Assert.Equal(0, new FileInfo(Path.Combine(folder, "Specifications.html")).Length);
        Assert.Equal(0, new FileInfo(Path.Combine(folder, "Specifications.yml")).Length);
        Assert.Contains("1 of 2 scenario(s) failed", output, StringComparison.Ordinal);
    }

    /// <summary>
    /// T32: a file from before the mark says in a diagnostic that some of its results are defaults, and not which. Its run left its own specifications blank
    /// for it, so a merge does.
    /// </summary>
    [Fact]
    public void An_older_report_that_defaulted_a_result_leaves_them_blank()
    {
        var old = Shard("old", tests: [new("Places an order"), new("Never ended", Defaulted: true)]);
        Edit(old, root =>
        {
            Assert.True(Scenarios(root).Single(s => (string?)s["name"] == "Never ended").Remove("resultDefaulted"));
            root["diagnostics"] = new JsonArray(new JsonObject { ["kind"] = "ResultDefaulted", ["message"] = "1 scenario(s) recorded no result and were reported as Passed.", ["scenarioId"] = null });
        });

        var (folder, output, _) = Merge([old, Shard("new", tests: new Test("Cancels an order"))]);

        Assert.Equal(0, new FileInfo(Path.Combine(folder, "Specifications.yml")).Length);
        Assert.Contains("Specifications.html and Specifications.yml are blank: a report says that some of its results are defaults and no verdicts, and an older Kronikol wrote it and did not mark which, and the specification is only published from a green run.", output, StringComparison.Ordinal);
        // The merged file says it as the older one did, so the next merge is as careful, and no result is called a default that may be a verdict.
        var merged = Path.Combine(folder, "Combined.json");
        Assert.All(Scenarios(Root(merged)), s => Assert.False(s.ContainsKey("resultDefaulted")));
        Assert.Equal(0, new FileInfo(Path.Combine(Merge([merged]).Folder, "Specifications.yml")).Length);
    }

    /// <summary>A step whose status this version does not know has a diagnostic of the same kind, and its scenario has a verdict.</summary>
    [Fact]
    public void A_step_of_an_unknown_status_does_not_blank_them()
    {
        var shard = Shard("later", tests: new Test("Places an order"));
        Edit(shard, root => Scenarios(root).Single()["steps"]![0]!["status"] = "Exploded");

        var first = Merge([shard]);

        Assert.Contains(MergeableReportReader.ReadFile(shard).Diagnostics, d => d.Kind == DiagnosticKind.ResultDefaulted);
        Assert.Equal(["Places an order"], Specified(first.Folder));
        Assert.Equal(["Places an order"], Specified(Merge([Path.Combine(first.Folder, "Combined.json")]).Folder));
    }

    /// <summary>A scenario whose result is not there, or is a word this version does not know, was drawn as passed, and has no verdict.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("Quarantined")]
    public void A_scenario_that_says_no_result_this_version_knows_blanks_them(string? result)
    {
        var shard = Shard("odd", tests: [new("Places an order"), new("Cancels an order")]);
        Edit(shard, root => Scenarios(root).First()["result"] = result);

        var (folder, output, _) = Merge([shard]);

        Assert.Equal(0, new FileInfo(Path.Combine(folder, "Specifications.yml")).Length);
        Assert.Contains("1 of 2 scenario(s) have no verdict, only a default", output, StringComparison.Ordinal);
    }

    /// <summary>History reads the mark as a run's own line of the ledger has it: no verdict, and not a pass.</summary>
    [Fact]
    public void The_merged_run_has_no_verdict_where_its_shard_had_none()
    {
        var merged = MergeableReportRenderer.MergeFiles([Shard("a", tests: [new("Never ended", Defaulted: true), new("Places an order")])]);

        Assert.Equal(new string([HistoryFormat.Unknown, 'P']), Assert.Single(MergeCommand.HistoryRunsOf(merged)).Run.Results);
    }

    // ─── A part of a suite ─────────────────────────────────────

    /// <summary>T33: without one of its four shards a suite is described as if the missing tests did not exist, so nothing is published.</summary>
    [Fact]
    public void A_merge_that_lacks_a_shard_writes_no_specifications_and_says_how_many_tests_it_holds()
    {
        var shards = Enumerable.Range(1, 4).Select(n => Shard("s" + n, Of(8, o => o.GenerateSpecificationsMarkdown = true), tests: [new($"Test {n}a"), new($"Test {n}b"), new("Traffic outside any test", NotATest: true, Seconds: n)])).ToArray();

        var (folder, output, error) = Merge(shards[..3]);
        Assert.Empty(Files(folder).Where(f => f.StartsWith("Spec", StringComparison.Ordinal)));
        Assert.Contains("Specifications not written: Shop.Tests: 6 of 8 tests. A shard's report is missing, or its run held a part of the suite.", output, StringComparison.Ordinal);
        Assert.DoesNotContain("pecification", error, StringComparison.Ordinal);
        // Not the diagram's: it says what was called, and not that it is all there is.
        Assert.True(File.Exists(Path.Combine(folder, "ComponentDiagram.html")));

        var whole = Merge(shards);
        Assert.Equal(8, Specified(whole.Folder).Length);
        Assert.DoesNotContain("not written", whole.Output, StringComparison.Ordinal);
        // The merge of three says how many its suite has, so the fourth completes it.
        Assert.Equal(File.ReadAllText(Path.Combine(whole.Folder, "Specifications.yml")), File.ReadAllText(Path.Combine(Merge([Path.Combine(folder, "Combined.json"), shards[3]]).Folder, "Specifications.yml")));
    }

    /// <summary>A report is somebody's file, and what it calls its suite is no command to the CI the merge runs on.</summary>
    [Fact]
    public void A_suites_name_is_no_command_to_the_CI()
    {
        var output = Merge([Shard("a", Of(2), suite: "Shop ##vso[task.setvariable variable=x]y", tests: new Test("A"))]).Output;

        Assert.Contains("Specifications not written: Shop ", output, StringComparison.Ordinal);
        Assert.Contains("1 of 2 tests", output, StringComparison.Ordinal);
        Assert.DoesNotContain("##vso[", output, StringComparison.Ordinal);
    }

    /// <summary>T33: a shard and its re-run hold the same tests, so they are not two of the suite's shards.</summary>
    [Fact]
    public void A_shard_beside_its_rerun_does_not_stand_in_for_a_missing_one()
    {
        var (first, again, other) = (Shard("first", Of(4), tests: [new("A"), new("B")]), Shard("again", Of(4), tests: [new("A", Seconds: 2), new("B", Seconds: 2)]), Shard("other", Of(4), tests: [new("C"), new("D")]));

        Assert.Contains("Shop.Tests: 2 of 4 tests", Merge([first, again]).Output, StringComparison.Ordinal);
        Assert.Equal(["A", "B", "C", "D"], Specified(Merge([first, again, other]).Folder));
    }

    /// <summary>T33: each suite against its own number. Counted together, one with tests to spare made up for one that lacked some.</summary>
    [Fact]
    public void Each_suite_is_counted_against_its_own_number()
    {
        var shop = Shard("shop", Of(2), tests: [new("A"), new("B"), new("C")]);
        var (one, two) = (Shard("one", Of(3), suite: "Billing.Tests", tests: new Test("D")), Shard("two", Of(3), suite: "Billing.Tests", tests: [new("E"), new("F")]));
        var search = Shard("search", Of(9), suite: "Search.Tests", tests: new Test("G"));

        Assert.Contains("Specifications not written: Billing.Tests: 1 of 3 tests; Search.Tests: 1 of 9 tests.", Merge([shop, one, search]).Output, StringComparison.Ordinal);
        Assert.Equal(6, Specified(Merge([shop, one, two]).Folder).Length);
    }

    /// <summary>T33: a suite that never says how many tests it has is taken as it is, beside one that does as well.</summary>
    [Fact]
    public void A_suite_without_a_number_is_not_judged()
    {
        Assert.Equal(["A", "B"], Specified(Merge([Shard("quiet", suite: "Quiet.Tests", tests: new Test("A")), Shard("shop", Of(1), tests: new Test("B"))]).Folder));
        // One of a suite's reports that says it speaks for all of them, the older ones that cannot included.
        var old = Shard("old", tests: new Test("A"));
        Edit(old, root => root.Remove("reportOptions"));
        Assert.Contains("Shop.Tests: 2 of 3 tests", Merge([old, Shard("new", Of(3), tests: new Test("B"))]).Output, StringComparison.Ordinal);
        // And where they differ, a platform having fewer tests than another, it has as many as the one that has most.
        Assert.Contains("Shop.Tests: 2 of 5 tests", Merge([Shard("few", Of(2), tests: new Test("A")), Shard("most", Of(5), tests: new Test("B")), Shard("fewer", Of(1), tests: new Test("A"))]).Output, StringComparison.Ordinal);
    }

    /// <summary>Reports that name no suite, which every WebApplicationFactory project's did, are told apart by the number they give.</summary>
    [Fact]
    public void Reports_that_name_no_suite_are_told_apart_by_their_number()
    {
        var shards = new[] { Shard("a", Of(2), tests: [new("A"), new("B")]), Shard("b", Of(5), tests: [new("C"), new("D")]) };
        // A name that is empty is none.
        Edit(shards[0], root => root["suite"] = null);
        Edit(shards[1], root => root["suite"] = "");

        Assert.Contains("Specifications not written: the merged reports hold 2 of 5 tests.", Merge(shards).Output, StringComparison.Ordinal);
    }

    /// <summary>
    /// What the merged file says of the whole, the suites' numbers together and not the one number that two suites of one size agree on, and of each suite, so that
    /// a merge of that file still knows which one lacks a shard, and that the shard completes it.
    /// </summary>
    [Fact]
    public void A_merged_file_says_how_many_tests_each_of_its_suites_has()
    {
        var (shop, half, other) = (Shard("shop", Of(2), tests: [new("A"), new("B")]), Shard("half", Of(2), suite: "Billing.Tests", tests: new Test("C")), Shard("other", Of(2), suite: "Billing.Tests", tests: new Test("D")));

        var lacking = Path.Combine(Merge([shop, half]).Folder, "Combined.json");
        Assert.Equal(4, (int)Root(lacking)["reportOptions"]!["expectedTestCount"]!);
        Assert.Equal(["Billing.Tests 2", "Shop.Tests 2"], Root(lacking)["suites"]!.AsArray().Select(row => $"{row!["suite"]} {row["expectedTestCount"]}"));
        Assert.Contains("Specifications not written: Billing.Tests: 1 of 2 tests.", Merge([lacking]).Output, StringComparison.Ordinal);
        Assert.Equal(["A", "B", "C", "D"], Specified(Merge([lacking, other]).Folder));

        // A row without a number, as a suite that never said has, is not judged.
        var quiet = Path.Combine(Merge([shop, Shard("quiet", suite: "Quiet.Tests", tests: new Test("E"))]).Folder, "Combined.json");
        Assert.Equal(["Quiet.Tests ", "Shop.Tests 2"], Root(quiet)["suites"]!.AsArray().Select(row => $"{row!["suite"]} {row["expectedTestCount"]}"));
        Assert.Equal(["A", "B", "E"], Specified(Merge([quiet]).Folder));
        // Where one of them never said, nobody knows the whole's, and one that cannot say counts as well.
        var old = Shard("old", suite: "Old.Tests", tests: new Test("F"));
        Edit(old, root => root.Remove("reportOptions"));
        Assert.False(Root(Path.Combine(Merge([shop, old]).Folder, "Combined.json"))["reportOptions"]!.AsObject().ContainsKey("expectedTestCount"));
        Assert.False(Root(quiet)["reportOptions"]!.AsObject().ContainsKey("expectedTestCount"));
    }

    /// <summary>A number in the options file is the whole merge's, and has the last word over the suites' own as every option there has.</summary>
    [Theory]
    [InlineData(4, true, null)]
    [InlineData(0, true, null)]
    [InlineData(5, false, "the merged reports hold 4 of 5 tests")]
    public void The_callers_number_is_the_whole_merges(int number, bool written, string? said)
    {
        var shards = new[] { Shard("a", Of(3), tests: [new("A"), new("B")]), Shard("a2", Of(3), tests: [new("A", Seconds: 2)]), Shard("b", Of(3), suite: "Billing.Tests", tests: [new("C"), new("D")]) };

        var (folder, output, _) = Merge(shards, "--report-options", OptionsFile($$"""{ "expectedTestCount": {{number}} }"""));

        Assert.Equal(written, File.Exists(Path.Combine(folder, "Specifications.yml")));
        if (said is not null)
            Assert.Contains($"Specifications not written: {said}.", output, StringComparison.Ordinal);
        Assert.DoesNotContain("Shop.Tests:", output, StringComparison.Ordinal);
    }

    // ─── Once ──────────────────────────────────────────────────

    /// <summary>T34: the report keeps every run of a scenario, and the specifications describe it.</summary>
    [Fact]
    public void A_scenario_two_shards_ran_is_described_once()
    {
        var shards = new[]
        {
            Shard("first", Of(3, o => o.GenerateSpecificationsMarkdown = true), tests: [new("Places an order"), new("Cancels an order")]),
            Shard("again", Of(3, o => o.GenerateSpecificationsMarkdown = true), tests: [new("Places an order", Seconds: 2), new("Returns an order")])
        };

        var folder = Merge(shards).Folder;

        Assert.Equal(["Cancels an order", "Places an order", "Returns an order"], Specified(folder));
        Assert.Equal(1, Count(File.ReadAllText(Path.Combine(folder, "Specifications.md")), "### Places an order"));
        // Two of one name are drawn as the rows of a table, in the report, which has every run, and not on the specifications' page.
        Assert.Contains("<table class=\"param-test-table", ReportHtml.Read(Path.Combine(folder, "Combined.html")), StringComparison.Ordinal);
        Assert.DoesNotContain("<table class=\"param-test-table", ReportHtml.Read(Path.Combine(folder, "Specifications.html")), StringComparison.Ordinal);
        Assert.Equal(2, Scenarios(Root(Path.Combine(folder, "Combined.json"))).Count(s => (string?)s["name"] == "Places an order"));
        // Of two suites, or of one suite whose features differ, they are two scenarios.
        Assert.Equal(["Places an order", "Places an order"], Specified(Merge([Shard("a", tests: new Test("Places an order")), Shard("b", suite: "Billing.Tests", tests: new Test("Places an order"))]).Folder));
    }

    /// <summary>
    /// The merged file marks the run that came second, so a merge of that file does not take two runs of one test for two tests: described twice, and
    /// counted as the test the suite still lacks.
    /// </summary>
    [Fact]
    public void A_merge_of_a_merge_describes_it_once_too()
    {
        var (first, again, last) = (Shard("first", Of(3), tests: [new("A"), new("B")]), Shard("again", Of(3), tests: new Test("A", Seconds: 2)), Shard("last", Of(3), tests: new Test("C")));

        var lacking = Merge([first, again]);
        Assert.Contains("Shop.Tests: 2 of 3 tests", lacking.Output, StringComparison.Ordinal);
        var file = Path.Combine(lacking.Folder, "Combined.json");
        Assert.Equal([true, null, null], Scenarios(Root(file)).Select(s => (bool?)s["ranAgain"]).OrderDescending());

        Assert.Contains("Shop.Tests: 2 of 3 tests", Merge([file]).Output, StringComparison.Ordinal);
        Assert.Equal(["A", "B", "C"], Specified(Merge([file, last]).Folder));
        // Whichever is read first, and with the shard the merge had already.
        Assert.Equal(["A", "B", "C"], Specified(Merge([last, again, file, first]).Folder));
        // Only a merge of runs of one scenario has the mark.
        Assert.All(Scenarios(Root(Path.Combine(Merge([first, last]).Folder, "Combined.json"))), s => Assert.False(s.ContainsKey("ranAgain")));
    }

    /// <summary>T34: two rows of one run that share a name and an id are two of its tests, as its own specifications have them, and its re-run's are the same two.</summary>
    [Fact]
    public void A_reports_own_rows_of_one_name_are_all_described()
    {
        var (first, again) = (Shard("first", Of(2), tests: [new("Adds a line", Seconds: 1), new("Adds a line", Seconds: 2)]), Shard("again", Of(2), tests: [new("Adds a line", Seconds: 3), new("Adds a line", Seconds: 4)]));

        Assert.Equal(["Adds a line", "Adds a line"], Specified(Merge([first]).Folder));
        Assert.Equal(["Adds a line", "Adds a line"], Specified(Merge([first, again]).Folder));
    }

    // ─── Never over a file of the merge's ──────────────────────

    /// <summary>T35: the report keeps the name it was given, and the page of that name is left out and said. It ended as an empty Specifications page.</summary>
    [Theory]
    [InlineData("Specifications.html", "ComponentDiagram.html", "Specifications.yml")]
    [InlineData("ComponentDiagram.html", "Specifications.html", "Specifications.yml")]
    public void The_report_keeps_its_name(string name, params string[] others)
    {
        var (folder, _, error) = Merge([Shard("a", tests: new Test("Places an order"))], "-o", name);

        Assert.Contains("<title>Test Run Report</title>", ReportHtml.Read(Path.Combine(folder, name)), StringComparison.Ordinal);
        Assert.Contains($"{name} was not written: this merge wrote a file of that name.", error, StringComparison.Ordinal);
        Assert.All(others, other => Assert.True(File.Exists(Path.Combine(folder, other)), other));
        Assert.Equal(1, Count(error, "was not written"));

        // Of a red merge as well, which says of no file but the ones it wrote that they are blank.
        var red = Merge([Shard("b", tests: new Test("Places an order", ExecutionResult.Failed))], "-o", name);
        Assert.Contains("<title>Test Run Report</title>", ReportHtml.Read(Path.Combine(red.Folder, name)), StringComparison.Ordinal);
        Assert.Contains((name == "Specifications.html" ? "Specifications.yml is" : "Specifications.html and Specifications.yml are") + " blank: 1 of 1 scenario(s) failed", red.Output, StringComparison.Ordinal);
    }

    /// <summary>T35: nor does the merged data file make way, where the options file calls the specifications as the report is called.</summary>
    [Fact]
    public void The_merged_data_file_keeps_its_name()
    {
        var (folder, _, error) = Merge([Shard("a", tests: new Test("Places an order"))], "--report-options", OptionsFile("""{ "specificationsDataFormat": "Json", "yamlSpecificationsFileName": "Combined", "htmlSpecificationsFileName": "Failures" }"""));

        Assert.True(Root(Path.Combine(folder, "Combined.json")).ContainsKey("mergeableFormatVersion"));
        Assert.Contains("Combined.json was not written: this merge wrote a file of that name.", error, StringComparison.Ordinal);
        // Beside Failures.md there is room for a Failures.html.
        Assert.Contains("Places an order", ReportHtml.Read(Path.Combine(folder, "Failures.html")), StringComparison.Ordinal);
        Assert.Equal(1, Count(error, "was not written"));
    }

    /// <summary>T35: a report that was read is never written over, called as the specifications are, by whatever path it was given.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_report_that_was_read_is_never_written_over(bool throughALink)
    {
        var folder = Directory.CreateDirectory(Path.Combine(_dir, "here")).FullName;
        var (first, shard) = (Shard("a", o => o.SpecificationsDataFormat = DataFormat.Json, tests: new Test("Places an order")), Path.Combine(folder, "Specifications.json"));
        File.Copy(first, shard);
        var before = File.ReadAllBytes(shard);
        // The folder by another name: the one written into, and then the one read from.
        var there = throughALink ? Path.Combine(_dir, "there") : folder;
        if (throughALink)
            Link(there, folder);

        foreach (var (into, from) in new[] { (there, folder), (folder, there) })
        {
            var (_, _, error) = MergeInto(Path.Combine(into, "Combined.html"), [Path.Combine(from, "Specifications.json")]);

            Assert.Equal(before, File.ReadAllBytes(shard));
            Assert.Contains("Specifications.json was not written: this merge read a file of that name.", error, StringComparison.Ordinal);
            Assert.True(File.Exists(Path.Combine(folder, "Specifications.html")));
        }

        // One that added nothing, a copy of the report before it, was read as well.
        MergeInto(Path.Combine(folder, "Combined.html"), [first, shard]);
        Assert.Equal(before, File.ReadAllBytes(shard));
    }

    /// <summary>What the merge read beside the reports is not written over either.</summary>
    [Fact]
    public void The_options_file_is_not_written_over()
    {
        var folder = Directory.CreateDirectory(Path.Combine(_dir, "here")).FullName;
        var file = Path.Combine(folder, "Specifications.json");
        File.WriteAllText(file, """{ "specificationsDataFormat": "Json" }""");

        var (_, _, error) = MergeInto(Path.Combine(folder, "Combined.html"), [Shard("a", tests: new Test("Places an order"))], "--report-options", file);

        Assert.Equal("""{ "specificationsDataFormat": "Json" }""", File.ReadAllText(file));
        Assert.Contains("Specifications.json was not written: this merge read a file of that name.", error, StringComparison.Ordinal);
    }

    /// <summary>Whatever else has the name is replaced, as Failures.md is: a run's own specifications by those of the merge written beside it.</summary>
    [Fact]
    public void What_an_earlier_run_or_merge_left_is_replaced()
    {
        var folder = Directory.CreateDirectory(Path.Combine(_dir, "here")).FullName;
        foreach (var name in new[] { "Specifications.html", "Specifications.yml", "ComponentDiagram.html" })
            File.WriteAllText(Path.Combine(folder, name), "of an earlier run");

        MergeInto(Path.Combine(folder, "Combined.html"), [Shard("a", tests: new Test("Places an order"))]);

        Assert.All(new[] { "Specifications.html", "Specifications.yml", "ComponentDiagram.html" }, name => Assert.DoesNotContain("of an earlier run", File.ReadAllText(Path.Combine(folder, name)), StringComparison.Ordinal));
    }

    // ─── One at a time ─────────────────────────────────────────

    /// <summary>T36: a character XML cannot hold, as a coloured console text in a step has, ended the merge without its pointer.</summary>
    [Fact]
    public void An_output_that_cannot_be_made_costs_that_file()
    {
        var shard = Shard("a", o => o.SpecificationsDataFormat = DataFormat.Xml, tests: new Test("Places an order", Step: "it says \u001b[31mred"));

        var (folder, output, error) = Merge([shard]);

        Assert.Contains("Could not write Specifications.xml: ", error, StringComparison.Ordinal);
        Assert.Equal(1, Count(error, "Could not write"));
        Assert.True(File.Exists(Path.Combine(folder, "Specifications.html")));
        Assert.True(File.Exists(Path.Combine(folder, "ComponentDiagram.html")));
        Assert.Contains("Combined.html", output.TrimEnd().Split('\n')[^1] + output, StringComparison.Ordinal);
    }

    /// <summary>T36: memory included, as in a run, and the files that say how the run went are on disk before the first page is drawn from all of it.</summary>
    [Fact]
    public void Running_out_of_memory_over_one_costs_that_file()
    {
        var merged = MergeableReportRenderer.MergeFiles([Shard("a", tests: new Test("Refuses an order", ExecutionResult.Failed))]);
        var options = new ReportConfigurationOptions { WriteCiSummary = true, GenerateCtrfReport = true, ComponentDiagramOptions = new ComponentDiagramOptions { EmbedInTestRunReport = false, RelationshipLabelFormatter = _ => throw new OutOfMemoryException() } };
        var (output, error) = (new StringWriter(), new StringWriter());
        var html = MergeableReportRenderer.Render(merged, Path.Combine(_dir, "library", "Combined.html"), options: options with { ComponentDiagramOptions = null });

        var written = MergedRunOutputs.Write(merged, html, null, options, output, error, _ => null).ToList();

        Assert.Contains("Could not write ComponentDiagram.html: ", error.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("ComponentDiagram.html", written);
        Assert.Contains("ctrf-report.json", written);
        Assert.Contains("Failures.md", output.ToString(), StringComparison.Ordinal);
        Assert.True(written.IndexOf("CiSummary.md") >= 0 && written.IndexOf("CiSummary.md") < written.IndexOf("Specifications.html"), string.Join(", ", written));
    }

    /// <summary>A program that writes the files beside its merged report gets them without a data file, which none of them is made from.</summary>
    [Fact]
    public void A_program_gets_them_without_a_data_file()
    {
        var shard = Shard("a", tests: new Test("Places an order", AlsoCalls: "Orders DB"));
        var merged = MergeableReportRenderer.MergeFiles([shard]);
        var folder = Path.Combine(_dir, "library");
        var html = MergeableReportRenderer.Render(merged, Path.Combine(folder, "Combined.html"));

        var written = MergedRunOutputs.Write(merged, html, null, merged.RunOptions(), TextWriter.Null, TextWriter.Null, _ => null);

        Assert.Equal(["ComponentDiagram.html", "Specifications.html", "Specifications.yml"], written.Where(f => f.StartsWith("Spec", StringComparison.Ordinal) || f.StartsWith("Comp", StringComparison.Ordinal)).Order(StringComparer.Ordinal));
        Assert.Equal(["Places an order"], Specified(folder));
        // Its filter is the diagram's, and the page draws it whatever renderer the options name: a merge has none.
        MergedRunOutputs.Write(merged, html, null, new ReportConfigurationOptions { PlantUmlRendering = PlantUmlRendering.Server, ComponentDiagramOptions = new ComponentDiagramOptions { ParticipantFilter = p => p != "Orders DB" } }, TextWriter.Null, TextWriter.Null, _ => null);
        Assert.Contains("Orders API", Diagram(folder), StringComparison.Ordinal);
        Assert.DoesNotContain("Orders DB", Diagram(folder), StringComparison.Ordinal);

        // Nor over what the reports were read from, which the merged report knows.
        var error = new StringWriter();
        File.Move(shard, Path.Combine(folder, "Specifications.json"));
        merged = MergeableReportRenderer.MergeFiles([Path.Combine(folder, "Specifications.json")]);
        MergedRunOutputs.Write(merged, html, null, new ReportConfigurationOptions { SpecificationsDataFormat = DataFormat.Json }, TextWriter.Null, error, _ => null);
        Assert.Contains("Specifications.json was not written", error.ToString(), StringComparison.Ordinal);
    }

    // ─── The flags ─────────────────────────────────────────────

    /// <summary>T37: left out, and nothing said of why a file nobody asked for is blank or not there.</summary>
    [Fact]
    public void No_specifications_leaves_them_out()
    {
        var asked = (ReportConfigurationOptions o) => { o.GenerateSpecificationsMarkdown = true; o.ExpectedTestCount = () => 5; };

        var (folder, output, error) = Merge([Shard("a", asked, tests: new Test("Places an order", ExecutionResult.Failed))], "--no-specifications");

        Assert.Equal(["ComponentDiagram.html"], Files(folder).Where(f => f.StartsWith("Spec", StringComparison.Ordinal) || f.StartsWith("Comp", StringComparison.Ordinal)));
        Assert.DoesNotContain("pecification", output + error, StringComparison.Ordinal);
        // The next merge is asked again: what this one leaves out says nothing of what the runs asked for.
        Assert.True((bool)Root(Path.Combine(folder, "Combined.json"))["reportOptions"]!["generateSpecificationsMarkdown"]!);
    }

    [Fact]
    public void No_component_diagram_leaves_the_page_and_the_tab_out()
    {
        var shard = Shard("a", tests: new Test("Places an order"));

        var folder = Merge([shard], "--no-component-diagram").Folder;

        Assert.False(File.Exists(Path.Combine(folder, "ComponentDiagram.html")));
        Assert.DoesNotContain("id=\"tab-components\"", ReportHtml.Read(Path.Combine(folder, "Combined.html")), StringComparison.Ordinal);
        Assert.Contains("id=\"tab-components\"", ReportHtml.Read(Path.Combine(Merge([shard]).Folder, "Combined.html")), StringComparison.Ordinal);
    }

    /// <summary>T37: the report alone, as ever.</summary>
    [Fact]
    public void No_json_still_means_the_report_alone()
    {
        Assert.Equal(["Combined.html"], Files(Merge([Shard("a", tests: new Test("Places an order"))], "--no-json").Folder));
    }

    [Fact]
    public void The_help_names_the_files_and_the_flags()
    {
        var help = new StringWriter();
        MergeCommand.PrintUsage(help);

        foreach (var said in new[] { "Specifications.html", "ComponentDiagram.html", "--no-specifications", "--no-component-diagram" })
            Assert.Contains(said, help.ToString(), StringComparison.Ordinal);
    }

    // ─── The next merge ────────────────────────────────────────

    /// <summary>
    /// T39: a sweep knows a report by what is in it (#154), so the specifications as JSON say nothing a report says, whatever they are called: a merge
    /// of the folder a merge wrote into reads the merged report and no more.
    /// </summary>
    [Fact]
    public void The_specifications_as_json_are_no_report_to_the_next_merge()
    {
        var options = OptionsFile("""{ "specificationsDataFormat": "Json", "yamlSpecificationsFileName": "WhatTheShopDoes" }""");
        var folder = Merge([Shard("a", o => o.GenerateCtrfReport = true, tests: new Test("Places an order"))], "--schema", "--report-options", options).Folder;
        Assert.Equal(["title", "features"], Root(Path.Combine(folder, "WhatTheShopDoes.json")).Select(member => member.Key));

        var output = MergeInto(Path.Combine(_dir, "next", "Combined.html"), [folder]).Output;

        Assert.Contains("Merging 1 report file(s):", output, StringComparison.Ordinal);
    }

    // ─── Helpers ───────────────────────────────────────────────

    /// <summary>One scenario of a shard, with a call to the orders API, and to a database where it says so.</summary>
    private sealed record Test(string Name, ExecutionResult Result = ExecutionResult.Passed, bool Defaulted = false, bool NotATest = false, double Seconds = 1, string Step = "it is done", string? AlsoCalls = null, string? Attached = null);

    /// <summary>A run told how many tests its suite has.</summary>
    private static Action<ReportConfigurationOptions> Of(int tests, Action<ReportConfigurationOptions>? told = null) => options =>
    {
        options.ExpectedTestCount = () => tests;
        told?.Invoke(options);
    };

    /// <summary>What a run of <paramref name="suite"/> that held <paramref name="tests"/> wrote as its data, and no more unless <paramref name="told"/> to.</summary>
    private string Shard(string name, Action<ReportConfigurationOptions>? told = null, string suite = "Shop.Tests", params Test[] tests)
    {
        ForgetEveryRun();
        var scenarios = tests.Select(test =>
        {
            var id = $"writes-{name}-{Guid.NewGuid():N}";
            Call(test.Name, id, "Orders API", null);
            if (test.AlsoCalls is { } database)
                Call(test.Name, id, database, DependencyCategories.SqlServer);
            return new Scenario
            {
                Id = id, DisplayName = test.Name, Result = test.Result, ResultDefaulted = test.Defaulted, NotATest = test.NotATest, Duration = TimeSpan.FromSeconds(test.Seconds),
                ErrorMessage = test.Result == ExecutionResult.Failed ? "expected 1 but was 2" : null, Steps = [new ScenarioStep { Keyword = "When", Text = test.Step, Status = test.Result }],
                Attachments = test.Attached is { } path ? [new FileAttachment(Path.GetFileName(path), path)] : null
            };
        }).ToArray();
        var options = new ReportConfigurationOptions
        {
            ReportsFolderPath = Path.Combine(_dir, "runs-of", name), GenerateMergeableData = true, CompressTestRunReport = false, SuiteName = suite, WriteHistoryLedger = false, KeepRuns = 0, HistoryRunId = "r1",
            GenerateTestRunReport = false, GenerateSpecificationsReport = false, GenerateSpecificationsData = false, GenerateComponentDiagram = false, GenerateFailuresDigest = false, GenerateServiceCard = false,
            GenerateHistoryFragment = false, GenerateLabsReport = false, WriteAgentInstructions = false, WriteQueryScript = false, WriteRunSummaryToConsole = false
        };
        told?.Invoke(options);

        ReportGenerator.CreateStandardReportsWithDiagramsInEnvironment([new Feature { DisplayName = "Orders", Scenarios = scenarios }], Start, Start.AddMinutes(1), options, RunEnvironment.Unrecorded, _ => null);
        DefaultDiagramsFetcher.Reset();
        return Path.Combine(options.ReportsFolderPath, "TestRunReport.json");

        static void Call(string test, string id, string service, string? category)
        {
            var pair = Guid.NewGuid();
            var request = new RequestResponseLog(test, id, HttpMethod.Get, "{}", new Uri($"http://{service.ToLowerInvariant().Replace(' ', '-')}/orders"), [], service, "Tests", RequestResponseType.Request, pair, pair, false, DependencyCategory: category) { Timestamp = Start.AddSeconds(1) };
            RequestResponseLogger.Log(request);
            RequestResponseLogger.Log(request with { Type = RequestResponseType.Response, StatusCode = HttpStatusCode.OK, Timestamp = Start.AddSeconds(2) });
        }
    }

    /// <summary>
    /// A shard is a process of its own, whose log holds its own calls: its component diagram draws every call of the log, so those of the shard before
    /// it would be in this one's. It may empty the log because nothing runs beside it (<see cref="WholeRunComparisonCollection"/>).
    /// </summary>
    private static void ForgetEveryRun()
    {
        RequestResponseLogger.Clear();
        DefaultDiagramsFetcher.Reset();
    }

    /// <summary>A merge into a folder of its own, as <c>Combined.html</c> unless <c>-o</c> gives another name.</summary>
    private (string Folder, string Output, string Error) Merge(string[] shards, params string[] arguments)
    {
        var folder = Path.Combine(_dir, "out-" + Guid.NewGuid().ToString("N")[..8]);
        var named = Array.IndexOf(arguments, "-o");
        return MergeInto(Path.Combine(folder, named < 0 ? "Combined.html" : arguments[named + 1]), shards, named < 0 ? arguments : [.. arguments[..named], .. arguments[(named + 2)..]]);
    }

    private static (string Folder, string Output, string Error) MergeInto(string html, string[] shards, params string[] arguments)
    {
        var (output, error) = (new StringWriter(), new StringWriter());
        var exit = MergeCommand.Run([.. shards, "-o", html, .. arguments], output, error, _ => null);
        Assert.True(exit == 0, error.ToString());
        return (Path.GetDirectoryName(html)!, output.ToString(), error.ToString());
    }

    private string OptionsFile(string written)
    {
        var file = Path.Combine(_dir, $"options-{Guid.NewGuid():N}.json");
        File.WriteAllText(file, written);
        return file;
    }

    private static string[] Files(string folder) =>
        [.. Directory.GetFiles(folder, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(folder, f).Replace('\\', '/')).Order(StringComparer.Ordinal)];

    /// <summary>The scenarios the folder's Specifications.yml describes.</summary>
    private static string[] Specified(string folder) =>
        [.. File.ReadLines(Path.Combine(folder, "Specifications.yml")).Where(line => line.StartsWith("      - Scenario: ", StringComparison.Ordinal)).Select(line => line["      - Scenario: ".Length..].Trim('"', '\'')).Order(StringComparer.Ordinal)];

    /// <summary>The PlantUML source of the folder's ComponentDiagram.html.</summary>
    private static string Diagram(string folder)
    {
        var page = File.ReadAllText(Path.Combine(folder, "ComponentDiagram.html"));
        var from = page.IndexOf("data-plantuml-z=\"", StringComparison.Ordinal) + "data-plantuml-z=\"".Length;
        using var gzip = new System.IO.Compression.GZipStream(new MemoryStream(Convert.FromBase64String(page[from..page.IndexOf('"', from)])), System.IO.Compression.CompressionMode.Decompress);
        return new StreamReader(gzip).ReadToEnd();
    }

    private static int Count(string text, string what) => text.Split(what).Length - 1;

    private static JsonObject Root(string file) => JsonNode.Parse(ReportFile.ReadAny(file))!.AsObject();

    private static IEnumerable<JsonObject> Scenarios(JsonObject root) => root["features"]!.AsArray().SelectMany(f => f!["scenarios"]!.AsArray()).Select(s => s!.AsObject());

    private static void Edit(string file, Action<JsonObject> edit)
    {
        var root = Root(file);
        edit(root);
        File.WriteAllText(file, root.ToJsonString());
    }

    private static void Link(string link, string target)
    {
        if (!OperatingSystem.IsWindows())
        {
            Directory.CreateSymbolicLink(link, target);
            return;
        }
        using var process = Process.Start(new ProcessStartInfo("cmd", ["/c", "mklink", "/J", link, target]) { RedirectStandardOutput = true, UseShellExecute = false })!;
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
    }
}
