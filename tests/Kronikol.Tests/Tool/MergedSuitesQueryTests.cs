using System.Text.Json;
using System.Text.RegularExpressions;
using Kronikol.Reports;
using Kronikol.Tests.History;
using static Kronikol.Tests.History.SuitesWorld;
using Said = Kronikol.Tests.History.RunIdentityWorld.Said;

namespace Kronikol.Tests.Tool;

/// <summary>
/// <c>kronikol query</c> over a merged report of several test projects says whose each scenario is, on every row that names one, and a
/// diff matches each project's scenarios by the ids they have in its own report (#152, plans/MERGED_SUITES_PLAN.md 5.5, 5.7). Over a
/// report of one project nothing is said that was not.
/// </summary>
public class MergedSuitesQueryTests : IDisposable
{
    private readonly SuitesWorld _world = new();

    public void Dispose()
    {
        _world.Dispose();
        GC.SuppressFinalize(this);
    }

    private static readonly DateTime Start = new(2026, 12, 1, 9, 0, 0, DateTimeKind.Utc);

    private static Scenario S(string name, bool failed = false, double ms = 100, string? id = null) => new()
    {
        Id = id ?? Guid.NewGuid().ToString("N"), DisplayName = name, Duration = TimeSpan.FromMilliseconds(ms),
        Result = failed ? ExecutionResult.Failed : ExecutionResult.Passed, ErrorMessage = failed ? "Expected 201 but found 500" : null,
        Steps = [new ScenarioStep { Keyword = "When", Text = "the message is sent", Status = failed ? ExecutionResult.Failed : ExecutionResult.Passed }]
    };

    private string Shard(string folder, string? suite, params Scenario[] scenarios)
    {
        var path = Path.Combine(Directory.CreateDirectory(_world.In("shards", folder)).FullName, "TestRunReport.json");
        File.WriteAllText(path, ReportGenerator.GenerateMergeableReportJson([new Feature { DisplayName = "Messages", Scenarios = scenarios }], Start, Start.AddMinutes(1), null, null, null, null,
            WholeTestFlowVisualization.None, null, suite: suite));
        return path;
    }

    private string Merge(string to, params string[] inputs) => _world.Merge(_ => null, to, inputs).Data;

    private Said Query(params string[] args) => _world.Query(_ => null, args);

    private JsonElement[] Items(params string[] args) => [.. JsonDocument.Parse(Query([.. args, "--json"]).Out).RootElement.GetProperty("items").EnumerateArray()];

    // Two projects that each have a scenario of one name, under one runtime id, and one that names no suite.
    private (string Merged, string Orders, string Payments, string Unnamed) Three()
    {
        var orders = Shard("orders", Orders, S("Handles the message", failed: true, ms: 143, id: "t-1"), S("Rejects a bad message", ms: 90));
        var payments = Shard("payments", Payments, S("Handles the message", ms: 287, id: "t-1"));
        var unnamed = Shard("unnamed", null, S("Handles the message", ms: 507));
        return (Merge("out", orders, payments, unnamed), orders, payments, unnamed);
    }

    private string One() => Merge("one", Shard("one-1", Orders, S("Handles the message", failed: true, ms: 143, id: "t-1")), Shard("one-2", Orders, S("Rejects a bad message", ms: 90)));

    // ─── Rows (T20) ────────────────────────────────────────────

    // s0 the unnamed project's, s1 and s2 Orders', s3 Payments'.
    public static TheoryData<string, string> Rows => new()
    {
        { "summary", @"(?m)^Messages  \[no suite\]  1 passed\r?\nMessages  \[Orders\.Tests\]  1 passed, 1 FAILED\r?\nMessages  \[Payments\.Tests\]  1 passed\r?$" },
        { "summary", @"(?m)^Failed:\r?\n  s1  Handles the message  \[Orders\.Tests\]  — Expected 201" },
        { "summary", @"(?m)^Slowest:\r?\n  s0  0\.51s  Handles the message  \[no suite\]\r?\n  s3  0\.29s  Handles the message  \[Payments\.Tests\]" },
        { "scenarios", @"(?m)^s1 .*calls  Handles the message  \[Orders\.Tests\]\r?$" },
        { "scenarios", @"(?m)^s0 .*calls  Handles the message  \[no suite\]\r?$" },
        { "failures", @"(?m)^s1  Messages › Handles the message  \[Orders\.Tests\]\r?$" },
        { "repro", @"(?m)^s1  Messages › Handles the message  \[Orders\.Tests\]  \[Failed\]\r?$" },
        { "steps s3", @"(?m)^s3  Messages › Handles the message  \[Payments\.Tests\]  \[Passed\]" },
        { "flow s3", @"(?m)^s3  Handles the message  \[Payments\.Tests\]  \[Passed\]" },
        { "compare s1 s3", @"(?m)^s1 Handles the message  \[Orders\.Tests\]  \[Failed\].*\r?\ns3 Handles the message  \[Payments\.Tests\]  \[Passed\]" },
        { "grep Handles", @"(?m)^s1 +name +Messages › Handles the message  \[Orders\.Tests\]\r?\ns3 +name +Messages › Handles the message  \[Payments\.Tests\]" },
        { "sizes", @"(?m)^s1 .*Messages / Handles the message  \[Orders\.Tests\]\r?$" },
    };

    [Theory]
    [MemberData(nameof(Rows))]
    public void A_row_that_names_a_scenario_says_whose_it_is(string verb, string row)
    {
        var (merged, _, _, _) = Three();
        var parts = verb.Split(' ');

        var said = Query([parts[0], merged, .. parts[1..]]);

        Assert.True(said.Exit == 0, said.ToString());
        Assert.Matches(row, said.Out);
    }

    [Theory]
    [InlineData("summary")]
    [InlineData("scenarios")]
    [InlineData("failures")]
    [InlineData("repro")]
    [InlineData("steps s0")]
    [InlineData("flow s0")]
    [InlineData("compare s0 s1")]
    [InlineData("grep Handles")]
    [InlineData("sizes")]
    public void A_report_of_one_project_says_nothing_of_it(string verb)
    {
        var parts = verb.Split(' ');

        var said = Query([parts[0], One(), .. parts[1..]]);

        Assert.True(said.Exit == 0, said.ToString());
        Assert.DoesNotContain("[Orders.Tests]", said.Out, StringComparison.Ordinal);
        Assert.DoesNotContain("no suite", said.Out, StringComparison.Ordinal);
    }

    /// <summary>A program need not know which kind of report it reads: the member is there in both.</summary>
    [Theory]
    [InlineData("summary", null)]
    [InlineData("scenarios", null)]
    [InlineData("failures", null)]
    [InlineData("repro", null)]
    public void A_row_of_json_names_the_suite_in_every_report(string verb, string? _)
    {
        var (merged, _, _, _) = Three();
        string?[] expected = verb is "failures" or "repro" ? [Orders] : verb == "summary" ? [null, Orders, Payments] : [null, Orders, Orders, Payments];

        Assert.Equal(expected, Items(verb, merged).Select(row => row.GetProperty("suite").GetString()));
        Assert.All(Items(verb, One()), row => Assert.Equal(Orders, row.GetProperty("suite").GetString()));
        var unnamed = Merge("alone", _world.In("shards", "unnamed", "TestRunReport.json"));
        Assert.All(Items(verb, unnamed), row => Assert.Equal(JsonValueKind.Null, row.GetProperty("suite").ValueKind));
    }

    // ─── --suite on the verbs that list scenarios (plans/MERGED_SUITES_PLAN.md 6) ──

    private string[] Addresses(params string[] args) => [.. Items(args).Select(row => row.GetProperty("address").GetString()!)];

    [Fact]
    public void A_listing_of_one_project_is_its_scenarios_under_the_reports_addresses()
    {
        var (merged, _, _, _) = Three();

        Assert.Equal(["s1", "s2"], Addresses("scenarios", merged, "--suite", Orders));
        Assert.Equal(["s3"], Addresses("scenarios", merged, "--suite", Payments));
        Assert.Equal(["s0"], Addresses("scenarios", merged, "--suite", "(no suite)"));
        Assert.Equal(["s2"], Addresses("scenarios", merged, "--suite", Orders, "--result", "Passed"));
        Assert.Equal(["s1"], Addresses("failures", merged, "--suite", Orders));
        Assert.Equal(["s1"], Addresses("repro", merged, "--suite", Orders));
        Assert.Empty(Addresses("failures", merged, "--suite", Payments));
        Assert.Equal("2", Query("scenarios", merged, "--suite", Orders, "--count").Out.Trim());
        Assert.Equal("0", Query("failures", merged, "--suite", Payments, "--count").Out.Trim());
        // What is said of the run is said of the project that was asked for.
        Assert.Contains("1 scenarios, all passed", Query("failures", merged, "--suite", Payments).Out, StringComparison.Ordinal);
        Assert.Contains("nothing failed", Query("repro", merged, "--suite", Payments).Out, StringComparison.Ordinal);
        Assert.Contains("2 scenarios in the suite", Query("scenarios", merged, "--suite", Orders, "--grep", "nothing has this name").Out, StringComparison.Ordinal);
    }

    [Fact]
    public void The_assertions_of_one_project_are_its_own()
    {
        Scenario Asserts(string id, bool failed) => S("Handles the message", failed: failed, id: id) with
        {
            Steps = [new ScenarioStep { Keyword = "Then", Text = $"the status is 201 in {id}", Status = failed ? ExecutionResult.Failed : ExecutionResult.Passed, IsAssertion = true }]
        };
        var merged = Merge("asserted", Shard("a", Orders, Asserts("o", failed: true)), Shard("b", Payments, Asserts("p", failed: false)));

        Assert.Equal([Orders, Payments], Items("assertions", merged).Select(row => row.GetProperty("suite").GetString()));
        Assert.Equal([Payments], Items("assertions", merged, "--suite", Payments).Select(row => row.GetProperty("suite").GetString()));
        // It said "nothing failed", of a run whose other suite did (#206).
        Assert.Contains($"nothing of {Payments} failed, and 1 scenario of the other suites did", Query("assertions", merged, "--suite", Payments, "--failed").Out, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("scenarios")]
    [InlineData("failures")]
    [InlineData("repro")]
    [InlineData("assertions")]
    public void A_project_the_report_does_not_hold_is_refused_naming_those_it_does(string verb)
    {
        var (merged, orders, _, unnamed) = Three();

        foreach (var (report, holds) in new[] { (merged, "(no suite), Orders.Tests, Payments.Tests"), (orders, Orders), (unnamed, "(no suite)") })
        {
            var said = Query(verb, report, "--suite", "Stock.Tests");
            Assert.Equal(2, said.Exit);
            Assert.Contains($"No suite Stock.Tests in {Path.GetFileName(report)}. It holds: {holds}.", said.Err, StringComparison.Ordinal);
        }
        Assert.Equal(0, Query(verb, orders, "--suite", Orders).Exit);
        // One asked for by its address has to be the project's.
        var another = Query(verb, merged, "s3", "--suite", Orders);
        Assert.Equal(2, another.Exit);
        Assert.Contains("s3 is a scenario of Payments.Tests, and --suite Orders.Tests was asked for.", another.Err, StringComparison.Ordinal);
        Assert.Equal(0, Query(verb, merged, "s1", "--suite", Orders).Exit);
    }

    /// <summary>
    /// Two projects' tests can have one id, as a host that counts them gives it, and a merge numbers the later one. Beside --suite the id is that project's
    /// own, as its own report has it; until then the answer was that several scenarios have it.
    /// </summary>
    [Fact]
    public void A_test_id_is_looked_up_in_the_project_asked_for()
    {
        var (merged, _, _, _) = Three();

        Assert.Contains("2 scenarios answer to id t-1", Query("scenarios", merged, "id:t-1").Err, StringComparison.Ordinal);
        foreach (var verb in new[] { "scenarios", "failures", "repro" })
            Assert.Equal(["s1"], Addresses(verb, merged, "id:t-1", "--suite", Orders));
        Assert.Equal(["s3"], Addresses("scenarios", merged, "id:t-1", "--suite", Payments));
        Assert.Equal(0, Query("assertions", merged, "id:t-1", "--suite", Payments).Exit);

        // One the project does not have is refused as before: as another's, or as nobody's.
        Assert.Contains("2 scenarios answer to id t-1", Query("scenarios", merged, "id:t-1", "--suite", "(no suite)").Err, StringComparison.Ordinal);
        Assert.Contains("No scenario with id t-9", Query("scenarios", merged, "id:t-9", "--suite", Orders).Err, StringComparison.Ordinal);
    }

    /// <summary>What a listing of one project says to ask next is of that project, and can be pasted: a shell ends a command at an ampersand.</summary>
    [Fact]
    public void What_to_ask_next_is_of_the_project_asked_for()
    {
        const string research = "R&D.Tests";
        var merged = Merge("research", Shard("a", research, S("Test 1")), Shard("b", Orders, S("Test 1", failed: true)));

        Assert.Contains("1 scenarios, all passed · next: scenarios --suite \"R&D.Tests\"", Query("failures", merged, "--suite", research).Out, StringComparison.Ordinal);
        Assert.Contains("next: failures --suite \"R&D.Tests\" · scenarios --suite \"R&D.Tests\"", Query("repro", merged, "--suite", research).Out, StringComparison.Ordinal);
        Assert.DoesNotContain("services", Query("failures", merged, "--suite", research).Out, StringComparison.Ordinal);
        // Without it, as before.
        Assert.Contains("all passed · next: scenarios · services", Query("failures", Merge("green", Shard("c", research, S("Test 1")))).Out, StringComparison.Ordinal);
    }

    /// <summary>The next page is asked for in the same project.</summary>
    [Fact]
    public void The_next_page_of_one_project_is_that_projects()
    {
        var merged = Merge("paged", Shard("a", Orders, [.. Enumerable.Range(1, 5).Select(i => S($"Test {i}"))]), Shard("b", Payments, S("Test 1")));
        var root = JsonDocument.Parse(Query("scenarios", merged, "--suite", Orders, "--limit", "2", "--json").Out).RootElement;

        string[] next = [.. root.GetProperty("next").EnumerateArray().Skip(1).Select(a => a.GetString()!)];

        Assert.Contains("--suite", next);
        Assert.Equal(["s2", "s3"], JsonDocument.Parse(Query(next).Out).RootElement.GetProperty("items").EnumerateArray().Select(row => row.GetProperty("address").GetString()));
        Assert.Equal(5, root.GetProperty("total").GetInt32());
    }

    /// <summary>One id that fits several scenarios is answered with the list of them, which has to tell them apart.</summary>
    [Fact]
    public void The_list_of_what_an_id_fits_says_whose_each_is()
    {
        var (merged, _, _, _) = Three();

        var byId = Query("steps", merged, "id:t-1");

        Assert.Equal(2, byId.Exit);
        Assert.Matches(@"(?m)^  s1  id:t-1  Handles the message  \[Orders\.Tests\]  \[Failed\]\r?$", byId.Err);
        Assert.Matches(@"(?m)^  s3  id:t-1#1  Handles the message  \[Payments\.Tests\]  \[Passed\]\r?$", byId.Err);

        var twice = Merge("twice", Shard("a", Orders, S("Handles the message", ms: 143)), Shard("b", Orders, S("Handles the message", ms: 287)), Shard("c", Payments, S("Handles the message", ms: 287)));
        var bySid = Query("steps", twice, "sid:" + ScenarioStableId.Compute(Orders, "Messages", "Handles the message"));
        Assert.Equal(2, bySid.Exit);
        Assert.Equal(2, Regex.Matches(bySid.Err, @"(?m)^  s\d  Handles the message  \[Orders\.Tests\]  \[Passed\]\r?$").Count);
    }

    /// <summary>The script the skill has for a machine with no tool numbers and names them as the tool does.</summary>
    [Fact]
    public void The_skills_script_says_it_too()
    {
        Assert.SkipWhen(!PythonProbe.IsAvailable, "no python on PATH");
        var script = Path.Combine(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..")), "templates", "skills", "kronikol-test-debugging", "scripts", "query.py");
        var (merged, _, _, _) = Three();

        var summary = PythonProbe.Run(script, "summary", merged);
        Assert.Matches(@"(?m)^Messages  \[no suite\]  1 passed\r?\nMessages  \[Orders\.Tests\]  1 passed, 1 FAILED\r?\nMessages  \[Payments\.Tests\]  1 passed\r?$", summary.ToString());
        Assert.Matches(@"(?m)^  s1  Handles the message  \[Orders\.Tests\]", summary.ToString());
        Assert.Matches(@"(?m)^s1  Messages › Handles the message  \[Orders\.Tests\]\r?$", PythonProbe.Run(script, "failures", merged).ToString());
        Assert.Matches(@"(?m)^s3  Messages › Handles the message  \[Payments\.Tests\]  \[Passed\]", PythonProbe.Run(script, "steps", merged, "s3").ToString());
        var one = One();
        foreach (var said in new[] { PythonProbe.Run(script, "summary", one), PythonProbe.Run(script, "failures", one), PythonProbe.Run(script, "steps", one, "s0") })
            Assert.DoesNotContain("[Orders.Tests]", said.ToString(), StringComparison.Ordinal);
    }

    // ─── Diff (T21) ────────────────────────────────────────────

    /// <summary>Yesterday both projects ran, today one: what it changed is found, and the other's absence is one line and not a list of lost tests.</summary>
    [Fact]
    public void A_diff_against_a_merge_of_more_projects_matches_those_that_ran()
    {
        var (_, orders, payments, _) = Three();
        var yesterday = Merge("yesterday", orders, payments);
        var now = Shard("now", Orders, S("Handles the message", ms: 150), S("Rejects a bad message", failed: true, ms: 95));

        foreach (var today in new[] { now, Merge("today", now) })
        {
            var diff = Query("diff", yesterday, today);

            Assert.True(diff.Exit == 0, diff.ToString());
            Assert.Contains("! 1 suite of the old report is not in the new one, so its scenarios read as gone: Payments.Tests (1)", diff.Out, StringComparison.Ordinal);
            Assert.Matches(@"(?m)^  BROKE s1 Rejects a bad message +Expected 201 but found 500\r?$", diff.Out);
            Assert.Matches(@"(?m)^  fixed s0 Handles the message\r?$", diff.Out);
            Assert.Matches(@"(?m)^Gone \(1\):\r?\n  Handles the message  \[Payments\.Tests\]\r?$", diff.Out);
        }

        var back = Query("diff", now, yesterday);
        Assert.Contains("! 1 suite of the new report is not in the old one, so its scenarios read as new: Payments.Tests (1)", back.Out, StringComparison.Ordinal);
        Assert.Matches(@"(?m)^New \(1\):\r?\n  s2 Handles the message  \[Payments\.Tests\] \[Passed\]\r?$", back.Out);
        Assert.Matches(@"(?m)^  BROKE s0 Handles the message  \[Orders\.Tests\] +Expected 201 but found 500\r?$", back.Out);
        Assert.Equal([Orders, Orders, Payments], Items("diff", now, yesterday).Select(row => row.GetProperty("suite").GetString()).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// A project whose SuiteName was set between the two is gone from one and new in the other, with a test that broke under New. It may be two
    /// projects with tests of the same names, so the diff says what it may be and does not refuse.
    /// </summary>
    [Fact]
    public void A_diff_says_where_a_project_may_have_changed_its_name()
    {
        var orders = Shard("orders", Orders, S("Handles the message", ms: 143));
        var yesterday = Merge("yesterday", orders, Shard("billing", "Billing.Tests", S("Handles the message", ms: 287), S("Retries twice", ms: 90)));
        var today = Merge("today", orders, Shard("payments", Payments, S("Handles the message", ms: 280, failed: true), S("Retries twice", ms: 95)));

        var diff = Query("diff", yesterday, today);

        Assert.True(diff.Exit == 0, diff.ToString());
        Assert.Contains("! Billing.Tests of the old report and Payments.Tests of the new one have 2 test names in common: if that is one project whose SuiteName changed, a test of it that broke is listed under New as [Failed], not as BROKE",
            diff.Out, StringComparison.Ordinal);
        Assert.Matches(@"(?m)^  s\d Handles the message  \[Payments\.Tests\] \[Failed\]\r?$", diff.Out);
        // Two projects with nothing in common are not one.
        var other = Query("diff", yesterday, Merge("other", orders, Shard("stock", "Stock.Tests", S("Counts the stock"))));
        Assert.Contains("1 suite of the new report is not in the old one", other.Out, StringComparison.Ordinal);
        Assert.DoesNotContain("in common", other.Out, StringComparison.Ordinal);
        // One that had no suite then is known by the ids its scenarios would have without one (#194).
        var found = Query("diff", Merge("before", orders, Shard("unnamed", null, S("Handles the message", ms: 287), S("Retries twice", ms: 90))), today);
        Assert.Contains("the scenarios of Payments.Tests are matched by the ids they would have without it", found.Out, StringComparison.Ordinal);
        Assert.Contains("Broken (1)", found.Out, StringComparison.Ordinal);
        Assert.DoesNotContain("in common", found.Out, StringComparison.Ordinal);
    }

    /// <summary>The report of a project that names no suite is no older merge: another project's tests are new beside it, whatever they are called.</summary>
    [Fact]
    public void A_diff_against_a_project_that_names_no_suite_is_not_refused()
    {
        var unnamed = Shard("unnamed", null, S("Handles the message", ms: 287));

        var diff = Query("diff", unnamed, Merge("two", unnamed, Shard("orders", Orders, S("Handles the message", ms: 143))));

        Assert.True(diff.Exit == 0, diff.ToString());
        Assert.Matches(@"(?m)^New \(1\):\r?\n  s\d Handles the message  \[Orders\.Tests\] \[Passed\]\r?$", diff.Out);
    }

    /// <summary>A diff asks for the suites once a scenario: worked out each time, two merges of 10,000 took 39 s for 3.</summary>
    [Fact]
    public void The_suites_a_report_holds_are_worked_out_once()
    {
        using var index = Kronikol.Query.ReportScanner.Scan(Three().Merged);

        Assert.Equal([null, Orders, Payments], index.Suites);
        Assert.Same(index.Suites, index.Suites);
    }

    [Fact]
    public void A_diff_of_two_merges_of_the_same_projects_says_nothing_of_suites()
    {
        var (merged, orders, payments, unnamed) = Three();

        var diff = Query("diff", merged, Merge("again", orders, payments, unnamed));

        Assert.Contains("no change in results, timings or tracked calls", diff.Out, StringComparison.Ordinal);
        Assert.DoesNotContain("of the old report", diff.Out, StringComparison.Ordinal);
        Assert.DoesNotContain("of the new report", diff.Out, StringComparison.Ordinal);
    }

    private static string Old(string name) => Path.Combine(AppContext.BaseDirectory, "TestData", "MergedSuites", name + ".json");

    /// <summary>
    /// A merge that an older version wrote of several projects computed every id without a suite, so a baseline kept from before the
    /// upgrade matches nothing of the projects that have one. The refusal names them: as New and Gone, a test that broke today would be
    /// listed as a new one.
    /// </summary>
    [Fact]
    public void A_merged_baseline_from_before_the_upgrade_is_refused_once_naming_the_suites()
    {
        var today = Merge("today", Old("orders"), Old("payments"));
        var diff = Query("diff", Old("merged"), today);

        Assert.True(diff.Exit == 2, diff.ToString());
        Assert.Contains("Cannot match the scenarios of Orders.Tests, Payments.Tests: the old report was merged from several suites by an older Kronikol, which computed their ids without a suite.", diff.Err, StringComparison.Ordinal);

        // With the project that names no suite its ids are as they were, and the others' are still not.
        var withUnnamed = Query("diff", Old("merged"), Merge("three", Old("orders"), Old("payments"), Old("unnamed")));
        Assert.True(withUnnamed.Exit == 2, withUnnamed.ToString());
        Assert.Contains("Cannot match the scenarios of Orders.Tests, Payments.Tests:", withUnnamed.Err, StringComparison.Ordinal);

        // A project's own report beside that baseline, and the baseline as the new side.
        Assert.Equal(2, Query("diff", Old("merged"), Old("orders")).Exit);
        Assert.Contains("the new report was merged from several suites by an older Kronikol", Query("diff", Old("orders"), Old("merged")).Err, StringComparison.Ordinal);
        // The unnamed project alone is compared as it always was, and a new project whose tests that baseline has no name of is new.
        Assert.Equal(0, Query("diff", Old("merged"), Old("unnamed")).Exit);
        var other = Query("diff", Old("merged"), Merge("other", Old("unnamed"), Shard("stock", "Stock.Tests", S("Counts the stock"))));
        Assert.True(other.Exit == 0, other.ToString());
        Assert.Matches(@"(?m)^  s\d Counts the stock  \[Stock\.Tests\] \[Passed\]\r?$", other.Out);
    }

    /// <summary>Two reports of one suite each are refused as they were, and a merge of several says which it holds.</summary>
    [Fact]
    public void A_diff_that_matches_nothing_names_every_suite()
    {
        var (_, orders, payments, _) = Three();

        var diff = Query("diff", Merge("both", orders, payments), Shard("stock", "Stock.Tests", S("Handles the message")));

        Assert.True(diff.Exit == 2, diff.ToString());
        Assert.Contains("old: Orders.Tests, Payments.Tests, new: Stock.Tests.", diff.Err, StringComparison.Ordinal);
    }
}
