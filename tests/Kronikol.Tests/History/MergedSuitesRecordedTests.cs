using System.Text.Json;
using Kronikol.History;
using Kronikol.Reports.Merge;
using static Kronikol.Tests.History.RunIdentityWorld;
using static Kronikol.Tests.History.SuitesWorld;
using Merged = Kronikol.Tests.History.SuitesWorld.Merged;

namespace Kronikol.Tests.History;

/// <summary>
/// Whose line is the run's own, a project at a time (<see cref="MergedSuitesHistoryFacts"/>, #230): a merge, its gate and its query say the same
/// before its runs are recorded and after. And a report need not be of one run: what the ledger has under another project's id is a project's past.
/// </summary>
public class MergedSuitesRecordedTests : MergedSuitesHistoryFacts
{
    // ─── Before and after the run is recorded (T13) ────────────

    public static TheoryData<string, bool, bool> EveryKindLibraryAndOrder
    {
        get
        {
            var data = new TheoryData<string, bool, bool>();
            foreach (var kind in Kinds)
                foreach (var saysItsRun in new[] { true, false })
                    foreach (var ordersFirst in new[] { true, false })
                        data.Add(kind, saysItsRun, ordersFirst);
            return data;
        }
    }

    /// <summary>
    /// No project's run is read as an earlier run of itself once it is in the ledger, wherever its id comes from, and whether the files
    /// say which runs they are or an older library wrote them. A test that has just broken would read as still failing, and the gate
    /// would pass it.
    /// </summary>
    [Theory]
    [MemberData(nameof(EveryKindLibraryAndOrder))]
    public void A_merge_reads_the_same_before_and_after_its_runs_are_recorded(string kind, bool saysItsRun, bool ordersFirst)
    {
        var (orders, payments) = SevenRuns(Stories["broke"].Ran, kind: kind, saysItsRun: saysItsRun);
        string[] inputs = ordersFirst ? [orders.Data, payments.Data] : [payments.Data, orders.Data];
        var env = Env(kind, 7);
        var before = _world.Merge(env, "before", inputs);
        var kept = Path.Combine(Directory.CreateDirectory(_world.In("kept")).FullName, "Combined.json");
        File.Copy(before.Data, kept);
        var gateBefore = _world.History(env, "gate", kept);
        var askedBefore = _world.Query(env, "history", kept);

        _world.Record(_world.In("r7"));

        var after = _world.Merge(env, "after", inputs);
        Assert.StartsWith("1 broke (against 6 earlier runs on ", before.LineOf(Orders), StringComparison.Ordinal);
        Assert.Equal(before.Suites, after.Suites);
        Assert.Equal(before.Digest, after.Digest);
        var gateAfter = _world.History(env, "gate", kept);
        foreach (var gate in new[] { gateBefore, gateAfter })
            Assert.True(gate.Exit == 1 && gate.Out.Contains("gate: FAILED (new-failures 1 > 0)", StringComparison.Ordinal), gate.ToString());
        var askedAfter = _world.Query(env, "history", kept);
        Assert.Equal(askedBefore.Lines("  Orders.Tests: "), askedAfter.Lines("  Orders.Tests: "));
        Assert.Equal(askedBefore.Lines("  Payments.Tests: "), askedAfter.Lines("  Payments.Tests: "));
        Assert.Equal(askedBefore.History, askedAfter.History);

        // Read again once a later run is recorded, it says what it said: each project's past ends at its own line, though off CI the
        // newest id the file has is the other project's.
        _world.Run(Orders, 8, "r8/orders", Stories["quiet"].Ran(8), kind);
        _world.Run(Payments, 8, "r8/payments", Quiet(8), kind, second: 40);
        _world.Record(_world.In("r8"));
        Assert.Equal(before.Suites, _world.Merge(env, "later", inputs).Suites);
        var askedLater = _world.Query(env, "history", kept);
        Assert.Equal(askedBefore.Lines("  Orders.Tests: "), askedLater.Lines("  Orders.Tests: "));
        Assert.Equal(askedBefore.Lines("  Payments.Tests: "), askedLater.Lines("  Payments.Tests: "));
        Assert.Equal(1, _world.History(env, "gate", kept).Exit);
    }

    /// <summary>A project whose job was run again is there with its second attempt, though the ledger has only its first, and the other with its first.</summary>
    [Fact]
    public void Each_project_says_which_attempt_of_it_the_report_holds()
    {
        var (first, payments) = SevenRuns(Stories["broke"].Ran);
        _world.Record(first.Folder, payments.Folder);
        var again = _world.Run(Orders, 7, "again/orders", Stories["quiet"].Ran(7), attempt: 2, second: 300);
        var env = Env("gh", 7, attempt: 2);

        var merged = _world.Merge(env, "merged", again.Data, payments.Data);

        // The attempt that failed is no earlier run of the one that passed, so nothing is fixed.
        Assert.Equal("nothing changed (against 6 earlier runs on main)", merged.LineOf(Orders));
        var suites = JsonDocument.Parse(_world.Query(env, "history", merged.Data, "--json").Out).RootElement.GetProperty("history").GetProperty("suites").EnumerateArray();
        Assert.Equal([(Orders, IdOf("gh", 7, attempt: 2)), (Payments, IdOf("gh", 7))], suites.Select(s => (s.GetProperty("suite").GetString()!, s.GetProperty("runId").GetString()!)));
    }

    /// <summary>
    /// Each project's last artifact need not be of one run. A project is read where the run it is from was recorded, though a later run of
    /// it is in the ledger under the other id the report has, with the same results too: a test that broke then is no standing failure.
    /// </summary>
    [Theory]
    [InlineData("quiet")]
    [InlineData("failing")]
    public void A_report_of_two_runs_reads_each_project_where_its_own_run_was(string since)
    {
        var (orders, _) = SevenRuns(Stories["broke"].Ran);
        _world.Record(_world.In("r7"));
        ProjectRun payments = null!;
        foreach (var run in new[] { 8, 9 })
        {
            _world.Run(Orders, run, $"r{run}/orders", [.. Stories[since].Ran(run).Select(r => r with { Ms = r.Ms + run })]);
            payments = _world.Run(Payments, run, $"r{run}/payments", [.. Quiet(run).Select(r => r with { Ms = r.Ms + run })], second: 40);
            _world.Record(_world.In($"r{run}"));
        }

        var merged = _world.Merge(Env("gh", 9), "merged", orders.Data, payments.Data);

        Assert.Equal("1 broke (against 6 earlier runs on main)", orders.Line);
        Assert.Equal("nothing changed (against 8 earlier runs on main)", payments.Line);
        Assert.Equal([(Orders, orders.Line), (Payments, payments.Line)], merged.Suites.Select(s => (s.Suite, s.Line)));

        // The run Orders' report is from is an earlier one of Payments', so a question about it says whose it means.
        var asked = _world.Query(Env("gh", 9), "history", merged.Data, "--run", orders.Run.Id);
        Assert.True(asked.Exit == 2, asked.ToString());
        Assert.Contains("name it with --suite: Orders.Tests, Payments.Tests", asked.Err, StringComparison.Ordinal);
        Assert.Contains("history: 1 broke (against 6 earlier runs on main)", _world.Query(Env("gh", 9), "history", merged.Data, "--run", orders.Run.Id, "--suite", Orders).Out, StringComparison.Ordinal);
        // The whole goes by the run that ended last, in its trend as well.
        var ledger = HistoryLedgerReader.Read(_world.Ledger, 50).Ledger!;
        var whole = HistorySuites.Analyse(ledger, Kronikol.Tool.MergeCommand.HistoryRunsOf(MergeableReportReader.ReadFile(merged.Data), ledger), new HistoryAnalysisOptions());
        Assert.Equal((payments.Run.Id, payments.Run.Id), (whole.RunId, whole.Runs[^1].RunId));
    }

    /// <summary>A project whose filter left it no test is in the merge with its run and nothing else, and that is no run of the project that did run.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_report_with_no_test_in_it_says_nothing_of_another_projects_run(bool emptyFirst)
    {
        for (var run = 1; run <= 2; run++)
            _world.Record(_world.Run(Orders, run, $"r{run}/orders", [.. Steady(), run == 1 ? Place.Fails() : Place, Track]).Folder);
        var empty = _world.Run(Payments, 2, "r2/payments", [], [], second: 40, branch: "feature");
        var orders = _world.Run(Orders, 3, "r3/orders", [.. Steady(), Place.Fails(), Track]);
        var env = Env("gh", 3);

        var merged = _world.Merge(env, "merged", emptyFirst ? [empty.Data, orders.Data] : [orders.Data, empty.Data]);

        Assert.Contains("history: " + orders.Line, merged.Said.Out, StringComparison.Ordinal);
        var gate = _world.History(env, "gate", merged.Data);
        Assert.Equal(1, gate.Exit);
        Assert.Contains("broke — passed in gh:9002:1", gate.Out, StringComparison.Ordinal);
        // Nor in a merge of that one with a report in which the project had tests.
        var again = _world.Merge(env, "again", merged.Data, _world.Run(Payments, 3, "r3/payments", Quiet(3), second: 40).Data);
        Assert.Equal(orders.Line, again.LineOf(Orders));
        // One of its own shards that a filter left empty is a run of it all the same.
        var shard = _world.Run(Orders, 3, "r3/orders-2", [], [], attempt: 2, second: 20);
        Assert.Equal(["gh:9003:1", "gh:9003:2"], ReportFile.Items(_world.Merge(env, "shards", orders.Data, shard.Data).Root, "runIds").Select(id => id.GetString()));
    }

    /// <summary>A file somebody edited may not say a project's runs. It is then not said to be recorded, where the root's ids, the other project's too, would let a new failure pass.</summary>
    [Theory]
    [InlineData("none")]
    [InlineData("one")]
    [InlineData("null")]
    public void A_project_whose_runs_the_file_does_not_say_is_never_passed_by_anothers(string left)
    {
        for (var run = 1; run <= 2; run++)
        {
            _world.Run(Orders, run, $"r{run}/orders", Stories["quiet"].Ran(run));
            _world.Run(Payments, run, $"r{run}/payments", [.. Steady(), run == 1 ? Place.Fails() : Place, Track], second: 40);
            _world.Record(_world.In($"r{run}"));
        }
        var payments = _world.Run(Payments, 3, "r3/payments", [.. Steady(), Place.Fails(), Track], second: 40);
        var merged = _world.Merge(Env("gh", 3), "merged", _world.In("r2", "orders", "TestRunReport.json"), payments.Data).Data;
        var file = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(merged))!.AsObject();
        if (left == "none") file.Remove("suites");
        else if (left == "null") file["suites"] = null;
        else file["suites"]!.AsArray().RemoveAt(1);
        File.WriteAllText(merged, file.ToJsonString());

        Assert.Equal(1, _world.History(Env("gh", 3), "gate", merged).Exit);
        Assert.Equal(1, _world.History(Env("gh", 3), "gate", _world.Merge(Env("gh", 3), "again", merged).Data).Exit);
    }

    /// <summary>
    /// A pipeline that tests what a change affects merges the other projects' last reports. The project it tested ran in that earlier run too, and
    /// that is its past: left out as one of the report's own runs, it took with it the pass before the failure, and the gate let a test through
    /// that had just broken.
    /// </summary>
    [Theory]
    [InlineData("gh")]
    [InlineData("ado")]
    [InlineData("gitlab")]
    [InlineData("local")]
    public void The_run_another_projects_report_is_from_is_a_projects_past(string kind)
    {
        ProjectRun orders = null!;
        for (var run = 1; run <= 2; run++)
        {
            orders = _world.Run(Orders, run, $"r{run}/orders", Stories["quiet"].Ran(run), kind);
            _world.Run(Payments, run, $"r{run}/payments", [.. Steady(), run == 1 ? Place.Fails() : Place, Track], kind, second: 40);
            _world.Record(_world.In($"r{run}"));
        }
        var payments = _world.Run(Payments, 3, "r3/payments", [.. Steady(), Place.Fails(), Track], kind, second: 40);
        var env = Env(kind, 3);

        foreach (var recorded in new[] { false, true })
        {
            if (recorded)
                _world.Record(payments.Folder);
            var merged = _world.Merge(env, "merged", orders.Data, payments.Data);
            Assert.Equal([(Orders, orders.Line), (Payments, payments.Line)], merged.Suites.Select(s => (s.Suite, s.Line)));
            var gate = _world.History(env, "gate", merged.Data);
            Assert.Equal(1, gate.Exit);
            Assert.Contains($"Place order  [Payments.Tests]  broke — passed in {IdOf(kind, 2, second: 40)}", gate.Out, StringComparison.Ordinal);
        }
    }

    /// <summary>"Re-run failed jobs" that fails the same way: the second attempt is not in the ledger, and what the first did, its calls and its times, is not said of it.</summary>
    [Fact]
    public void A_second_attempt_with_the_firsts_results_is_not_read_as_the_first()
    {
        var (first, payments) = SevenRuns(run => [.. Steady(), run == 7 ? Place.Fails() : Place, run == 7 ? Track with { Ms = 6000, Calls = ["GET /orders Orders", "GET /prices Pricing"] } : Track]);
        _world.Record(first.Folder, payments.Folder);
        var again = _world.Run(Orders, 7, "again/orders", [.. Steady(), Place.Fails(), Track], attempt: 2, second: 300);
        var env = Env("gh", 7, attempt: 2);

        var merged = _world.Merge(env, "merged", again.Data, payments.Data);

        Assert.Equal([(Orders, again.Line), (Payments, payments.Line)], merged.Suites.Select(s => (s.Suite, s.Line)));
        Assert.Contains("behaviour-change: 0", _world.History(env, "gate", merged.Data, "--fail-on", "behaviour-change").Out, StringComparison.Ordinal);
        Assert.Contains("behaviour-change: 1", _world.History(Seven, "gate", _world.Merge(Seven, "firsts", first.Data, payments.Data).Data, "--fail-on", "behaviour-change").Out, StringComparison.Ordinal);
        var track = IdIn(again.Data, "Track order");
        Assert.Contains("duration: 100 ms", _world.Query(env, "history", merged.Data, "--sid", track).Out, StringComparison.Ordinal);
    }

    /// <summary>A push to a branch that tests one project merges the others' last reports, which are main's: each is read on the branch its own run was on.</summary>
    [Fact]
    public void Each_project_is_read_on_the_branch_its_own_run_was_on()
    {
        ProjectRun orders = null!, payments = null!;
        for (var run = 1; run <= 7; run++)
        {
            if (run < 7)
                orders = _world.Run(Orders, run, $"r{run}/orders", Stories["quiet"].Ran(run));
            // Broken on the branch since its fifth run, and never on main.
            payments = _world.Run(Payments, run, $"r{run}/payments", [.. Steady(), run >= 5 ? Place.Fails() : Place, Track], second: 40, branch: "feature");
            _world.Run(Payments, 20 + run, $"r{run}/payments-main", Quiet(run));
            if (run < 7)
                _world.Record(_world.In($"r{run}"));
        }

        foreach (var paymentsFirst in new[] { false, true })
        {
            var merged = _world.Merge(_ => null, "merged", paymentsFirst ? [payments.Data, orders.Data] : [orders.Data, payments.Data]);

            Assert.Equal("1 still failing (against 6 earlier runs on feature)", payments.Line);
            Assert.Equal([(Orders, orders.Line), (Payments, payments.Line)], merged.Suites.Select(s => (s.Suite, s.Line)));
            Assert.Equal(0, _world.History(_ => null, "gate", merged.Data).Exit);
        }
    }

    /// <summary>One project's job was run again: the merge holds one project's second attempt and the other's first, in either order.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void One_projects_job_run_again_changes_nothing_for_the_other(bool ordersFirst)
    {
        var (first, payments) = SevenRuns(Stories["broke"].Ran);
        _world.Record(first.Folder, payments.Folder);
        var again = _world.Run(Orders, 7, "again/orders", Stories["broke"].Ran(7), attempt: 2, second: 300);
        string[] inputs = ordersFirst ? [again.Data, payments.Data] : [payments.Data, again.Data];
        var env = Env("gh", 7, attempt: 2);

        foreach (var recorded in new[] { false, true })
        {
            if (recorded)
                _world.Record(again.Folder);
            var merged = _world.Merge(env, "merged", inputs);
            Assert.Equal("1 broke (against 6 earlier runs on main)", merged.LineOf(Orders));
            Assert.Equal("nothing changed (against 6 earlier runs on main)", merged.LineOf(Payments));
            Assert.Equal(1, _world.History(env, "gate", merged.Data).Exit);
        }
    }

    /// <summary>A project in two shards, each a process with an id of its own off CI: both are its own lines, and neither is its past.</summary>
    [Fact]
    public void Every_shard_of_a_project_is_its_own_run_off_CI()
    {
        Ran[] Half(int run, int half) => Stories["broke"].Ran(run)[(half * 7)..(half * 7 + 7)];
        for (var run = 1; run <= 7; run++)
        {
            _world.Run(Orders, run, $"r{run}/orders-1", Half(run, 0), "local");
            _world.Run(Orders, run, $"r{run}/orders-2", Half(run, 1), "local", second: 20);
            _world.Run(Payments, run, $"r{run}/payments", Quiet(run), "local", second: 40);
            if (run < 7)
                _world.Record(_world.In($"r{run}"));
        }
        var before = _world.Merge(_ => null, "before", _world.In("r7"));
        _world.Record(_world.In("r7"));
        var after = _world.Merge(_ => null, "after", _world.In("r7"));

        Assert.StartsWith("1 broke", before.LineOf(Orders), StringComparison.Ordinal);
        Assert.Equal(before.Suites, after.Suites);
        Assert.Equal(1, _world.History(_ => null, "gate", after.Data).Exit);
    }
}
