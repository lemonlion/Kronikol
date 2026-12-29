using System.Globalization;
using System.Text.RegularExpressions;
using Kronikol.History;
using static Kronikol.Tests.History.RunIdentityWorld;
using static Kronikol.Tests.History.SuitesWorld;
using Merged = Kronikol.Tests.History.SuitesWorld.Merged;

namespace Kronikol.Tests.History;

/// <summary>
/// What a merged report and its readers say of each project is what that project's own report says (<see cref="MergedSuitesHistoryFacts"/>):
/// the merge, and the query over the file it wrote, with <c>--suite</c> and <c>--run</c>.
/// </summary>
public class MergedSuitesHistoryTests : MergedSuitesHistoryFacts
{
    // ─── Each project by its own runs (T9, T11) ────────────────

    [Theory]
    [MemberData(nameof(EveryStory))]
    public void The_merge_says_of_each_project_what_its_own_report_says(string story)
    {
        var (orders, payments) = SevenRuns(Stories[story].Ran);
        Assert.StartsWith(Stories[story].Says, orders.Line, StringComparison.Ordinal);
        Assert.Equal("nothing changed (against 6 earlier runs on main)", payments.Line);

        var merged = Merge();

        Assert.Equal([(Orders, orders.Line), (Payments, payments.Line)], merged.Suites.Select(s => (s.Suite, s.Line)));
        // A dependency is new to the project whose runs never made the call, and to no other.
        Assert.Empty(payments.Verdicts!.NewDependencies);
        Assert.Equal(story == "new-dependency" ? ["Caller>Pricing"] : [], orders.Verdicts!.NewDependencies);
        Assert.Equal(orders.Verdicts.NewDependencies.Select(pair => (pair, Orders)), merged.NewDependencies);
        Assert.Contains($"History <span class=\"history-summary-line\">{Stories[story].Says} (2 suites, each against 6 earlier runs on main)", merged.LabsPage, StringComparison.Ordinal);
        Assert.Contains($"History <span class=\"history-summary-line\">{Stories[story].Says} (2 suites, each against 6 earlier runs on main)", merged.Html, StringComparison.Ordinal);
    }

    /// <summary>
    /// Runs recorded by 5.42.0 and before were fingerprinted under rule 12, which reads of a data file's calls what it read of the run's own
    /// (#246). So a merge is compared with them, where it said that behaviour is compared from the next run and every merge until the packages
    /// were upgraded too said so again.
    /// </summary>
    [Theory]
    [InlineData("behaviour-changed")]
    [InlineData("quiet")]
    public void A_merge_is_compared_with_runs_from_before_rule_13(string story)
    {
        var (orders, _) = SevenRuns(Stories[story].Ran);
        var ledger = File.ReadAllText(_world.Ledger);
        Assert.Contains("\"shapeVersion\":13,", ledger, StringComparison.Ordinal);
        File.WriteAllText(_world.Ledger, ledger.Replace("\"shapeVersion\":13,", "\"shapeVersion\":12,", StringComparison.Ordinal));

        var merged = Merge();

        Assert.Equal(orders.Line, merged.LineOf(Orders));
        Assert.DoesNotContain("earlier rule", merged.LabsPage, StringComparison.Ordinal);
    }

    /// <summary>And read again from the file it wrote, by the query and by the gate.</summary>
    [Theory]
    [MemberData(nameof(EveryStory))]
    public void A_merged_file_reads_as_each_projects_own_file_does(string story)
    {
        var (orders, payments) = SevenRuns(Stories[story].Ran);
        var merged = Merge().Data;

        var answer = Asked(merged);

        foreach (var (run, suite) in new[] { (orders, Orders), (payments, Payments) })
        {
            var own = Asked(Alone(run));
            var part = answer.GetProperty("history").GetProperty("suites").EnumerateArray().Single(s => s.GetProperty("suite").GetString() == suite);
            foreach (var key in new[] { "summary", "runsRecorded", "coldStart", "partial", "previousFullCount", "absent", "newDependencies", "counts" })
                Assert.Equal(own.GetProperty("history").GetProperty(key).GetRawText(), part.GetProperty(key).GetRawText());
            Assert.Equal(Rows(own), Rows(answer, suite));
            // A program asks for the suites the same way of a report of one: it has that one.
            var only = Assert.Single(own.GetProperty("history").GetProperty("suites").EnumerateArray());
            Assert.Equal((suite, own.GetProperty("history").GetProperty("summary").GetString()), (only.GetProperty("suite").GetString(), only.GetProperty("summary").GetString()));
            // One project of the report asked for by name is that project's report.
            var named = Asked(merged, "--suite", suite);
            Assert.Equal(own.GetProperty("history").GetProperty("summary").GetString(), named.GetProperty("history").GetProperty("summary").GetString());
            Assert.Equal(Rows(own), Rows(named));
        }

        // What is said of the whole is its projects' together: partial where one is, and the scenarios their last full runs had.
        var whole = answer.GetProperty("history");
        var parts = whole.GetProperty("suites").EnumerateArray().ToList();
        Assert.Equal(story == "partial", whole.GetProperty("partial").GetBoolean());
        Assert.Equal(parts.Sum(p => p.GetProperty("previousFullCount").GetInt32()), whole.GetProperty("previousFullCount").GetInt32());
        foreach (var count in whole.GetProperty("counts").EnumerateObject())
            Assert.Equal(parts.Sum(p => p.GetProperty("counts").TryGetProperty(count.Name, out var its) ? its.GetInt32() : 0), count.Value.GetInt32());
    }

    /// <summary>A report's features are sorted by name, so the projects' take turns in it, and each reading stands with its own scenario, of two rows with one id too.</summary>
    [Fact]
    public void Projects_whose_features_take_turns_keep_their_readings()
    {
        void Project(string suite, int run, int second, params (string Feature, Ran[] Ran)[] tests)
        {
            var built = tests.Select(t => SuitesWorld.Feature(t.Feature, At(run, second), t.Ran)).ToArray();
            _world.Run(suite, run, $"r{run}/{suite}", [.. built.Select(b => b.Feature)], [.. built.SelectMany(b => b.Calls)], second: second);
        }
        for (var run = 1; run <= 7; run++)
        {
            Project(Orders, run, 0, ("Audit", [new Ran("Writes a line")]), ("Refunds", [new Ran("Refunds one", Failed: run == 7)]));
            // A data-driven test given one row twice.
            Project(Payments, run, 40, ("Messages", [new Ran("Handles the message"), new Ran("Handles the message", Failed: run >= 5)]), ("Settlements", [new Ran("Settles")]));
            if (run < 7) _world.Record(_world.In($"r{run}"));
        }
        var merged = Merge();

        Assert.Equal(["Audit", "Messages", "Refunds", "Settlements"], merged.Features.Select(f => f.Name));
        Assert.Equal([("s2", "Handles the message", "failing"), ("s3", "Refunds one", "broke")],
            Asked(merged.Data).GetProperty("items").EnumerateArray().Select(row => (row.GetProperty("address").GetString()!, row.GetProperty("scenario").GetString()!, row.GetProperty("primary").GetString()!)).Order());
        var gate = _world.History(Seven, "gate", merged.Data).Out;
        Assert.Matches(@"new-failures: 1\r?\n  s3  Refunds › Refunds one  \[Orders\.Tests\]  broke", gate);
        Assert.Matches("Refunds one</a> <span class=\"feature-suite\">Orders\\.<wbr>Tests</span> <span class=\"history-verdict history-verdict-broke\"", merged.LabsPage);
    }

    /// <summary>A program asks the whole whether there are runs enough to judge by: there are where one project has them, whoever else is new.</summary>
    [Theory]
    [InlineData(1, false)]
    [InlineData(5, true)]
    public void A_new_project_does_not_make_the_whole_new(int ordersSince, bool cold)
    {
        for (var run = ordersSince; run <= 6; run++)
        {
            _world.Run(Orders, run, $"r{run}/orders", Quiet(run));
            if (run >= 5) _world.Run(Payments, run, $"r{run}/payments", Quiet(run), second: 40);
            _world.Record(_world.In($"r{run}"));
        }
        _world.Run(Orders, 7, "r7/orders", Quiet(7));
        _world.Run(Payments, 7, "r7/payments", Quiet(7), second: 40);

        var history = Asked(Merge().Data).GetProperty("history");

        Assert.Equal(cold, history.GetProperty("coldStart").GetBoolean());
        Assert.Equal([cold, true], history.GetProperty("suites").EnumerateArray().Select(s => s.GetProperty("coldStart").GetBoolean()));
        // "Nothing changed" with too few runs to tell is no all-clear, and says so, as a report of one project does.
        Assert.Equal(cold ? "nothing changed (2 suites, each against 2 earlier runs on main; flakiness and duration verdicts need 5)" : "nothing changed (2 suites, against 2 to 6 earlier runs each on main)",
            history.GetProperty("summary").GetString());
        Assert.Contains(cold ? "scenarios read against 2 earlier run(s)" : "scenarios read against 2 to 6 earlier runs", _world.Query(Seven, "history", Merge().Data, "--flaky").Out, StringComparison.Ordinal);
    }

    /// <summary>What a program reads of a scenario that is not in the run says whose it is too: one that is gone, and one that was failing where it last ran.</summary>
    [Fact]
    public void A_row_about_a_scenario_that_did_not_run_says_whose_it_is()
    {
        SevenRuns(run => run < 7 ? [.. Steady(), Place, Track, new Ran("Old scenario")] : [.. Steady(), Place, Track], run => run < 7 ? [.. Steady(), Place.Fails(), Track] : [.. Steady("Steady", 2)]);

        var history = Asked(Merge().Data).GetProperty("history");

        string Whose(string list, string scenario) => Assert.Single(history.GetProperty(list).EnumerateArray(), row => row.GetProperty("scenario").GetString() == scenario).GetProperty("suite").GetString()!;
        Assert.Equal(Orders, Whose("absent", "Old scenario"));
        Assert.Equal(Payments, Whose("failingOutside", "Place order"));
    }

    /// <summary>A call that came after its test had ended is in no scenario, but it says which it came from, so it is still that project's.</summary>
    [Fact]
    public void A_call_that_came_late_is_of_the_project_whose_test_made_it()
    {
        var (orders, _) = SevenRuns(run => [.. Steady(), run == 7 ? Place with { Calls = ["POST /orders Orders", "GET /prices Pricing late"] } : Place, Track]);
        Assert.Equal(["Caller>Pricing"], orders.Verdicts!.NewDependencies);

        Assert.Equal([("Caller>Pricing", Orders)], Merge().NewDependencies);
    }

    /// <summary>A merge has the calls its shards made, and names a changed one as each shard's own report does, of one project's shards too.</summary>
    [Fact]
    public void A_merge_names_the_calls_that_changed()
    {
        ProjectRun changed = null!;
        for (var run = 1; run <= 7; run++)
        {
            changed = _world.Run(Orders, run, $"r{run}/orders-1", Stories["behaviour-changed"].Ran(run));
            _world.Run(Orders, run, $"r{run}/orders-2", [new Ran("Cancel order", Calls: "DELETE /orders Orders")], second: 20);
            if (run < 7)
                _world.Record(_world.In($"r{run}"));
        }
        var evidence = changed.Verdicts!.Scenarios.Single(s => s.Has(HistoryVerdictKind.BehaviourChanged)).Evidence;
        Assert.Contains("GET /stock", evidence, StringComparison.Ordinal);

        Assert.Contains(System.Net.WebUtility.HtmlEncode(evidence), Merge().LabsPage, StringComparison.Ordinal);
    }

    [Fact]
    public void The_answer_says_whose_each_line_is()
    {
        SevenRuns(Stories["broke"].Ran, run => [.. Quiet(run), .. run == 7 ? [new Ran("New scenario")] : Array.Empty<Ran>()]);
        var merged = Merge();

        var said = _world.Query(Seven, "history", merged.Data);

        Assert.Contains("history: 1 broke, 1 new (2 suites, each against 6 earlier runs on main)", said.Out, StringComparison.Ordinal);
        Assert.Contains("  Orders.Tests: 1 broke (against 6 earlier runs on main)", said.Out, StringComparison.Ordinal);
        Assert.Contains("  Payments.Tests: 1 new (against 6 earlier runs on main)", said.Out, StringComparison.Ordinal);
        Assert.Matches(@"(?m)^s\d+  Messages › Place order  \[Orders\.Tests\]\r?$", said.Out);
        Assert.Matches(@"(?m)^s\d+  Messages › New scenario  \[Payments\.Tests\]\r?$", said.Out);
        Assert.Matches(@"(?m)^s\d+  Messages › Place order  \[Orders\.Tests\]\r?$", _world.Query(Seven, "failures", merged.Data).Out);
        Assert.Contains("  history: broke — passed in gh:9006:1", _world.Query(Seven, "failures", merged.Data).Out, StringComparison.Ordinal);
        Assert.Contains("<tr class=\"labs-feature\"><th colspan=\"4\">Messages (Orders.Tests)</th></tr>", merged.LabsPage, StringComparison.Ordinal);
        // The digest, the log and the page's list.
        Assert.Contains("**History:** 1 broke, 1 new (2 suites, each against 6 earlier runs on main)", merged.Digest, StringComparison.Ordinal);
        Assert.Contains("History: **broke** — passed in gh:9006:1", merged.Digest, StringComparison.Ordinal);
        Assert.Contains("history: 1 broke, 1 new (2 suites, each against 6 earlier runs on main)", merged.Said.Out, StringComparison.Ordinal);
        Assert.Matches("Place order</a> <span class=\"feature-suite\">Orders\\.<wbr>Tests</span> <span class=\"history-verdict history-verdict-broke\"", merged.LabsPage);
    }

    /// <summary>One scenario is of one project, so its view is that project's: the runs behind it, its calls, and what to ask next.</summary>
    [Fact]
    public void One_scenario_is_read_in_its_own_project()
    {
        var (orders, payments) = SevenRuns(Stories["broke"].Ran, run => run >= 3 ? Quiet(run) : []);
        var merged = Merge().Data;
        // Recorded, so that each project's own line is found and has its calls.
        _world.Record(_world.In("r7"));
        var rows = FeaturesOf(merged).SelectMany(f => f.Scenarios.Select(s => (f.Suite, s.Name))).ToList();

        foreach (var (suite, own, earlier) in new[] { (Orders, orders, 6), (Payments, payments, 4) })
        {
            var address = "s" + rows.IndexOf((suite, "Place order")).ToString(CultureInfo.InvariantCulture);
            var said = _world.Query(Seven, "history", merged, address, "--calls");

            Assert.Contains($"\n{address}  Messages › Place order  [{suite}]  sid:{IdIn(own.Data, "Place order")}", said.Out, StringComparison.Ordinal);
            Assert.Contains($"stream: main · {earlier} earlier run(s) in the window", said.Out, StringComparison.Ordinal);
            Assert.Contains(suite == Orders ? "POST /orders" : "POST /payments", said.Out, StringComparison.Ordinal);
            Assert.DoesNotContain(suite == Orders ? "/payments" : "/orders", said.Out, StringComparison.Ordinal);
            var bySid = _world.Query(Seven, "history", merged, "--sid", IdIn(own.Data, "Place order"), "--calls");
            Assert.Equal(said.Out, bySid.Out);
        }
    }

    // ─── --suite and --run (T11) ───────────────────────────────

    [Fact]
    public void A_suite_the_report_does_not_hold_is_refused_and_those_it_holds_are_named()
    {
        SevenRuns(Stories["broke"].Ran);
        var merged = Merge().Data;

        foreach (var said in new[] { _world.Query(Seven, "history", merged, "--suite", "Stock.Tests"), _world.History(Seven, "gate", merged, "--suite", "Stock.Tests") })
        {
            Assert.Equal(2, said.Exit);
            Assert.Contains("No suite Stock.Tests in Combined.json. It holds: Orders.Tests, Payments.Tests.", said.Err, StringComparison.Ordinal);
        }
    }

    /// <summary>A pipeline that tests what a change affects merges one project's report some days, and asks for the other's.</summary>
    [Fact]
    public void Another_projects_suite_is_refused_over_a_report_of_one()
    {
        var (_, payments) = SevenRuns(Stories["broke"].Ran);
        var alone = _world.Merge(Seven, "alone", payments.Data).Data;

        foreach (var said in new[] { _world.Query(Seven, "history", alone, "--suite", Orders), _world.History(Seven, "gate", alone, "--suite", Orders) })
        {
            Assert.Equal(2, said.Exit);
            Assert.Contains("No suite Orders.Tests in Combined.json. It holds: Payments.Tests.", said.Err, StringComparison.Ordinal);
        }
        Assert.Equal(0, _world.Query(Seven, "history", alone, "--suite", Payments).Exit);
        Assert.Equal(0, _world.History(Seven, "gate", alone, "--suite", Payments).Exit);
    }

    /// <summary>What <c>--suite</c> is for otherwise: a report that names no suite is looked up under the one given.</summary>
    [Fact]
    public void A_report_that_names_no_suite_is_looked_up_under_the_one_given()
    {
        for (var run = 1; run <= 6; run++)
            _world.Record(_world.Run(null, run, $"r{run}", Quiet(run)).Folder);
        var run7 = _world.Run(null, 7, "r7", Quiet(7));
        var unnamed = Alone(run7);

        Assert.Contains("(against 6 earlier runs on main)", _world.Query(Seven, "history", unnamed).Out, StringComparison.Ordinal);
        Assert.Contains("0 runs recorded in the main stream", _world.Query(Seven, "history", unnamed, "--suite", Orders).Out, StringComparison.Ordinal);
        Assert.Contains("(against 6 earlier runs on main)", _world.Query(Seven, "history", unnamed, "--suite", "(no suite)").Out, StringComparison.Ordinal);
        // Its own fragment is then of another suite, and is not used.
        Assert.Contains("the History.run.json beside the report is of another suite than --suite names", _world.History(Seven, "gate", run7.Data, "--suite", Orders).Out, StringComparison.Ordinal);
        Assert.DoesNotContain("the History.run.json beside", _world.History(Seven, "gate", run7.Data, "--suite", "(no suite)").Out, StringComparison.Ordinal);
    }

    /// <summary>
    /// A project that names no suite is asked for by the name the lists give it, and is then its own report as the others are: by a query
    /// of the merged file, of an earlier run and of the ledger alone, by the gate and by <c>history show</c>.
    /// </summary>
    [Theory]
    [InlineData("(no suite)")]
    [InlineData("no suite")]
    [InlineData("")]
    public void The_project_that_names_no_suite_is_asked_for_as_it_is_listed(string name)
    {
        var (_, payments) = SevenRuns(Stories["broke"].Ran, Stories["failing"].Ran, paymentsSuite: null);
        var merged = Merge().Data;

        var asked = _world.Query(Seven, "history", merged, "--suite", name);

        Assert.Contains($"history: {payments.Line}", asked.Out, StringComparison.Ordinal);
        Assert.Matches(@"(?m)^s\d+  Messages › Place order  \[no suite\]\r?$", asked.Out);
        Assert.DoesNotContain("[Orders.Tests]", asked.Out, StringComparison.Ordinal);
        Assert.Contains("history: 1 broke (4 runs recorded in the main stream", _world.Query(Seven, "history", merged, "--run", "gh:9005:1", "--suite", name).Out, StringComparison.Ordinal);
        // Its test has failed since the fifth run; the one that broke today is Orders'.
        Assert.Equal(1, _world.History(Seven, "gate", merged).Exit);
        Assert.Equal(0, _world.History(Seven, "gate", merged, "--suite", name).Exit);

        Assert.Contains("name one with --suite: Orders.Tests, (no suite)", _world.Query(Seven, "history").Err, StringComparison.Ordinal);
        Assert.Contains("history: 1 still failing (against 5 earlier runs on main)", _world.Query(Seven, "history", "--suite", name).Out, StringComparison.Ordinal);
        var show = _world.History("show", "--suite", name).Out;
        Assert.Contains("suite    (no suite)", show, StringComparison.Ordinal);
        Assert.DoesNotContain(Orders, show, StringComparison.Ordinal);
    }

    [Fact]
    public void A_report_that_has_a_suite_does_not_hold_the_one_without_a_name()
    {
        var (orders, _) = SevenRuns(Stories["broke"].Ran);

        var asked = _world.Query(Seven, "history", orders.Data, "--suite", "(no suite)");

        Assert.Equal(2, asked.Exit);
        Assert.Contains("No suite (no suite) in TestRunReport.json. It holds: Orders.Tests.", asked.Err, StringComparison.Ordinal);
    }

    [Fact]
    public void An_earlier_run_of_the_report_is_an_earlier_run_of_one_project()
    {
        SevenRuns(Stories["failing"].Ran);
        var merged = Merge().Data;

        var asked = _world.Query(Seven, "history", merged, "--run", "gh:9005:1");
        Assert.Equal(2, asked.Exit);
        Assert.Contains("Combined.json holds 2 suites", asked.Err, StringComparison.Ordinal);
        Assert.Contains("--suite: Orders.Tests, Payments.Tests", asked.Err, StringComparison.Ordinal);

        Assert.Contains("history: 1 broke (4 runs recorded in the main stream", _world.Query(Seven, "history", merged, "--run", "gh:9005:1", "--suite", Orders).Out, StringComparison.Ordinal);
        Assert.Contains("history: nothing changed (4 runs recorded in the main stream", _world.Query(Seven, "history", merged, "--run", "gh:9005:1", "--suite", Payments).Out, StringComparison.Ordinal);
    }

    /// <summary>A line that says what to ask next is followed as it is printed, also about a project that names no suite.</summary>
    [Theory]
    [InlineData("--failing", Orders)]
    [InlineData("--failing", null)]
    [InlineData("--flaky", Orders)]
    [InlineData("--regressed", Orders)]
    [InlineData("--new", Orders)]
    [InlineData(null, Orders)]
    [InlineData(null, null)]
    public void Every_next_question_is_answered_as_it_is_printed(string? filter, string? ordersSuite)
    {
        // Orders re-ran two of its tests, and what it left out was failing; Payments' test failed two runs ago.
        SevenRuns(run => run < 7 ? [.. Steady(), Place.Fails(), Track] : [.. Steady("Steady", 2)], run => [.. Steady(), run == 5 ? Place.Fails() : Place, Track], ordersSuite);
        var merged = Merge().Data;

        var said = _world.Query(Seven, ["history", merged, .. filter is null ? Array.Empty<string>() : [filter]]);

        Assert.True(said.Exit == 0, said.ToString());
        var asked = Regex.Matches(said.Out, @"next: history ([^\r\n]+)").Select(m => m.Groups[1].Value).ToList();
        if (filter is "--failing" or "--regressed" or null)
            Assert.Contains(asked, next => next.Contains("--run", StringComparison.Ordinal));
        Said Follow(string next)
        {
            var answer = _world.Query(Seven, ["history", merged, .. Regex.Matches(next, "\"([^\"]*)\"|\\S+").Select(m => m.Groups[1].Success ? m.Groups[1].Value : m.Value)]);
            Assert.True(answer.Exit == 0, next + Environment.NewLine + answer);
            return answer;
        }
        foreach (var next in asked)
        {
            // And what the answer says to ask: an earlier run is one project's, so each question about it names whose.
            var answer = Follow(next).Out;
            foreach (Match after in Regex.Matches(answer, @"next: history ((?!·)[^\r\n]+)"))
                Follow(after.Groups[1].Value);
            if (Regex.Match(answer, @"history (--run [^\r\n]*?--sid) <id> for one in full") is { Success: true } inFull)
                Assert.Contains("next: history --run", Follow($"{inFull.Groups[1].Value} {Regex.Match(answer, "(?m)^sid:([0-9a-f]{16})").Groups[1].Value}").Out, StringComparison.Ordinal);
        }
    }
}
