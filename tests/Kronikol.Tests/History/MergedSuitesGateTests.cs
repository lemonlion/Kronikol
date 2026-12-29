using System.Globalization;
using System.Text.RegularExpressions;
using Kronikol.History;
using Kronikol.Reports;
using Kronikol.Reports.Merge;
using static Kronikol.Tests.History.RunIdentityWorld;
using static Kronikol.Tests.History.SuitesWorld;
using Merged = Kronikol.Tests.History.SuitesWorld.Merged;

namespace Kronikol.Tests.History;

/// <summary>
/// The gate and the import of a merged report, project by project (<see cref="MergedSuitesHistoryFacts"/>), and what is true of one project's
/// run alone: the rules it was recorded under, the runs behind it, that it is partial or was slow, and that it names no suite.
/// </summary>
public class MergedSuitesGateTests : MergedSuitesHistoryFacts
{
    // ─── The gate (T10) ────────────────────────────────────────

    [Fact]
    public void The_gate_trips_on_what_is_new_to_the_project_it_is_in()
    {
        SevenRuns(run => [.. Steady(), run >= 2 ? Place.Fails() : Place], run => [.. Steady(), run == 7 ? Place.Fails() : Place]);

        var gate = _world.History(Seven, "gate", Merge().Data);

        Assert.True(gate.Exit == 1, gate.ToString());
        Assert.Contains("gate: FAILED (new-failures 1 > 0)", gate.Out, StringComparison.Ordinal);
        Assert.Matches(@"new-failures: 1\r?\n  s\d+  Messages › Place order  \[Payments\.Tests\]  broke — passed in gh:9006:1", gate.Out);
        Assert.Matches(@"already-failing: 1\r?\n  s\d+  Messages › Place order  \[Orders\.Tests\]  failing — failing since gh:9002:1", gate.Out);
        Assert.Contains("  Orders.Tests: 1 still failing (against 6 earlier runs on main)", gate.Out, StringComparison.Ordinal);
    }

    [Fact]
    public void The_gate_passes_a_failure_its_project_has_known_for_days()
    {
        SevenRuns(run => [.. Steady(), run >= 2 ? Place.Fails() : Place]);

        var gate = _world.History(Seven, "gate", Merge().Data);

        Assert.True(gate.Exit == 0, gate.ToString());
    }

    [Fact]
    public void A_quarantine_by_the_id_in_the_projects_own_report_holds_in_the_merged_one()
    {
        var (orders, _) = SevenRuns(Stories["broke"].Ran);
        Assert.Equal(0, _world.History("quarantine", IdIn(orders.Data, "Place order"), "--reason", "known").Exit);

        var gate = _world.History(Seven, "gate", Merge().Data);

        Assert.True(gate.Exit == 0, gate.ToString());
        Assert.Matches(@"quarantined: 1\r?\n  s\d+  Messages › Place order  \[Orders\.Tests\]", gate.Out);
    }

    /// <summary>
    /// A new project beside old ones has too few runs for the statistical verdicts, which holds its own back and nobody else's. Read
    /// once the run is recorded, when each project's own line gives its behaviour.
    /// </summary>
    [Theory]
    [InlineData(true, false, 1)]
    [InlineData(false, true, 0)]
    [InlineData(true, true, 1)]
    public void A_project_with_few_runs_holds_back_its_own_verdicts_alone(bool ordersChanged, bool stockChanged, int exit)
    {
        Ran[] Stock(int run) => run < 5 ? [] : Stories[stockChanged ? "behaviour-changed" : "quiet"].Ran(run);
        SevenRuns(Stories[ordersChanged ? "behaviour-changed" : "quiet"].Ran, Stock, paymentsSuite: "Stock.Tests");
        var merged = Merge().Data;
        _world.Record(_world.In("r7"));

        var gate = _world.History(Seven, "gate", merged, "--fail-on", "behaviour-change");

        Assert.True(gate.Exit == exit, gate.ToString());
        Assert.Contains("advisory: Stock.Tests: 2 runs recorded in the main stream", gate.Out, StringComparison.Ordinal);
        Assert.DoesNotContain("advisory: Orders.Tests", gate.Out, StringComparison.Ordinal);
        if (exit == 1)
            Assert.Contains("gate: FAILED (behaviour-change 1)", gate.Out, StringComparison.Ordinal);
        // The new project alone is what its own report is: nothing of it trips yet.
        Assert.Equal(0, _world.History(Seven, "gate", merged, "--fail-on", "behaviour-change", "--suite", "Stock.Tests").Exit);
    }

    /// <summary>
    /// One project of the report is judged as the whole gate judges it, row by row: also where two rows share an id, of which the second
    /// failed, and the project stands second in the report, so that no row's place is its place in its own run.
    /// </summary>
    [Fact]
    public void The_gate_of_one_project_gives_each_row_the_verdict_the_whole_gate_gives_it()
    {
        var twice = new Ran("Handles the message", Ms: 100);
        SevenRuns(Stories["quiet"].Ran, run => [twice, run == 7 ? twice.Fails() with { Ms = 200 } : twice with { Ms = 200 }, Track]);
        var merged = Merge().Data;
        var second = "s" + (FeaturesOf(merged)[0].Scenarios.Length + 1).ToString(CultureInfo.InvariantCulture);

        var whole = _world.History(Seven, "gate", merged);
        var one = _world.History(Seven, "gate", merged, "--suite", Payments);

        foreach (var gate in new[] { whole, one })
        {
            Assert.True(gate.Exit == 1, gate.ToString());
            Assert.Contains($"new-failures: 1", gate.Out, StringComparison.Ordinal);
            Assert.Contains($"  {second}  Messages › Handles the message  [Payments.Tests]  broke", gate.Out, StringComparison.Ordinal);
        }
        Assert.Contains("history: 1 broke (against 6 earlier runs on main)", one.Out, StringComparison.Ordinal);
        Assert.Equal(0, _world.History(Seven, "gate", merged, "--suite", Orders).Exit);

        // Its own pass rate too: two of its three passed, sixteen of the report's seventeen.
        Assert.Contains("pass rate 0.94", whole.Out, StringComparison.Ordinal);
        Assert.Contains("pass rate 0.67", one.Out, StringComparison.Ordinal);
        Assert.Equal(1, _world.History(Seven, "gate", merged, "--suite", Payments, "--max-new-failures", "1", "--min-pass-rate", "0.9").Exit);
        Assert.Equal(0, _world.History(Seven, "gate", merged, "--max-new-failures", "1", "--min-pass-rate", "0.9").Exit);
    }

    // ─── Import (T12) ──────────────────────────────────────────

    [Fact]
    public void An_import_of_a_merged_report_records_a_run_a_project()
    {
        var (orders, payments) = (_world.Run(Orders, 1, "r1/orders", Stories["quiet"].Ran(1)), _world.Run(Payments, 1, "r1/payments", Quiet(1)));
        var merged = _world.Merge(Env("gh", 1), "out", _world.In("r1")).Data;

        var import = _world.History("import", merged);

        Assert.True(import.Exit == 0, import.ToString());
        Assert.Contains("imported   gh:9001:1  Orders.Tests  14 scenarios", import.Out, StringComparison.Ordinal);
        Assert.Contains("imported   gh:9001:1  Payments.Tests  14 scenarios", import.Out, StringComparison.Ordinal);
        Assert.Contains("2 run(s) imported, 0 already there, 0 failed", import.Out, StringComparison.Ordinal);
        // Each is the run its own project's next one is read against.
        Assert.Contains("(1 run recorded in the main stream", _world.Run(Orders, 2, "r2/orders", Stories["quiet"].Ran(2)).Line, StringComparison.Ordinal);
        Assert.Contains("(1 run recorded in the main stream", _world.Run(Payments, 2, "r2/payments", Quiet(2)).Line, StringComparison.Ordinal);
        // And neither is recorded again, by the merge or by the project's own report.
        Assert.Contains("0 run(s) imported, 2 already there", _world.History("import", merged).Out, StringComparison.Ordinal);
        Assert.Contains("0 run(s) imported, 2 already there", _world.History("import", Alone(orders), Alone(payments)).Out, StringComparison.Ordinal);
    }

    /// <summary>The merged report beside the reports it was made of adds nothing to them, project by project.</summary>
    [Fact]
    public void A_merged_report_beside_its_shards_is_imported_as_they_are()
    {
        _world.Run(Orders, 1, "r1/orders", Stories["quiet"].Ran(1));
        _world.Run(Payments, 1, "r1/payments", Quiet(1));
        _world.Merge(Env("gh", 1), "r1/merged", _world.In("r1"));

        var import = _world.History("import", _world.In("r1"));

        Assert.True(import.Exit == 0, import.ToString());
        Assert.Contains("2 run(s) imported, 0 already there, 0 failed", import.Out, StringComparison.Ordinal);
        Assert.Contains("imported   gh:9001:1  Orders.Tests  14 scenarios  ", import.Out, StringComparison.Ordinal);
        Assert.Contains("imported   gh:9001:1  Payments.Tests  14 scenarios  ", import.Out, StringComparison.Ordinal);
    }

    /// <summary>Off CI each project's process is a run of its own, and the merged report says whose each is: a line a project, as its own report gives.</summary>
    [Fact]
    public void A_merge_of_two_projects_runs_off_CI_is_imported_a_run_a_project()
    {
        var (orders, payments) = (_world.Run(Orders, 1, "r1/orders", Stories["quiet"].Ran(1), "local"), _world.Run(Payments, 1, "r1/payments", Quiet(1), "local", second: 40));
        var merged = _world.Merge(_ => null, "out", _world.In("r1")).Data;

        var import = _world.History("import", merged);

        Assert.True(import.Exit == 0, import.ToString());
        Assert.Contains($"imported   {orders.Run.Id}  Orders.Tests  14 scenarios  2026-12-01T10:00:00Z", import.Out, StringComparison.Ordinal);
        Assert.Contains($"imported   {payments.Run.Id}  Payments.Tests  14 scenarios  2026-12-01T10:00:40Z", import.Out, StringComparison.Ordinal);
        Assert.Contains("0 run(s) imported, 2 already there", _world.History("import", Alone(orders), Alone(payments)).Out, StringComparison.Ordinal);
    }

    /// <summary>
    /// A ledger held to a size lets a run go a project at a time (#246). What the project had in it is then in no line, and the line the other
    /// project has of that CI run is no place to look for it.
    /// </summary>
    [Fact]
    public void A_merge_of_runs_one_of_which_a_project_has_left_the_ledger_with_is_still_one_more_copy_of_them()
    {
        foreach (var run in new[] { 1, 2 })
        {
            // A test of its own in each, without which the merge is of one of them.
            _world.Run(Orders, run, $"r{run}/orders", [.. Stories["quiet"].Ran(run), new Ran($"Only in run {run}")]);
            _world.Run(Payments, run, $"r{run}/payments", Quiet(run), second: 40);
            _world.Record(_world.In($"r{run}"));
        }
        var merged = _world.Merge(Env("gh", 2), "out", _world.In("r1"), _world.In("r2")).Data;
        var whole = _world.History("import", merged);
        Assert.True(whole.Exit == 0 && Assert.Single(whole.Lines("not imported")).Contains("a merge of 2 runs of Orders.Tests", StringComparison.Ordinal), whole.ToString());

        var size = new FileInfo(_world.Ledger).Length - 1;
        Assert.Equal(0, _world.History("prune", "--max-size", (size / 1024.0).ToString("0.####", System.Globalization.CultureInfo.InvariantCulture) + "KB").Exit);
        var left = HistoryLedgerReader.Read(_world.Ledger, 0).Ledger!;
        Assert.Equal([IdOf("gh", 2)], left.Runs(Orders).Select(r => r.Id));
        Assert.Equal([IdOf("gh", 1), IdOf("gh", 2)], left.Runs(Payments).Select(r => r.Id));

        var again = _world.History("import", merged);

        Assert.True(again.Exit == 0, again.ToString());
        Assert.DoesNotContain("in no line of those runs", again.Out, StringComparison.Ordinal);
    }

    /// <summary>One project's shards off CI are runs of their own, and a merge of several runs of a project is not one line (#230). The other project is.</summary>
    [Fact]
    public void A_project_whose_part_is_of_several_runs_is_not_imported()
    {
        var shards = new[] { 0, 1 }.Select(half => _world.Run(Orders, 1, $"r1/orders-{half}", Stories["quiet"].Ran(1)[(half * 7)..(half * 7 + 7)], "local", second: half * 20)).ToArray();
        var payments = _world.Run(Payments, 1, "r1/payments", Quiet(1), "local", second: 40);
        var merged = _world.Merge(_ => null, "out", _world.In("r1")).Data;

        var import = _world.History("import", merged);

        Assert.True(import.Exit == 1, import.ToString());
        Assert.Contains($"a merge of 2 runs of Orders.Tests ({shards[0].Run.Id}, {shards[1].Run.Id})", Assert.Single(import.Lines("not imported")), StringComparison.Ordinal);
        Assert.Contains($"imported   {payments.Run.Id}  Payments.Tests", import.Out, StringComparison.Ordinal);
        Assert.Contains("1 run(s) imported, 0 already there, 0 failed, 1 not imported", import.Out, StringComparison.Ordinal);

        // With the runs themselves in the ledger it is one more copy of them; with one of them gone it is not.
        var withThem = _world.History("import", merged, shards[0].Data, shards[1].Data);
        Assert.True(withThem.Exit == 0, withThem.ToString());
        File.Delete(_world.Ledger);
        var withOne = _world.History("import", merged, shards[0].Data);
        Assert.True(withOne.Exit == 1, withOne.ToString());

        // Named, it is a line a project.
        File.Delete(_world.Ledger);
        var named = _world.History("import", merged, "--run-id", "release:1");
        Assert.Contains("imported   release:1  Orders.Tests", named.Out, StringComparison.Ordinal);
        Assert.Contains("imported   release:1  Payments.Tests", named.Out, StringComparison.Ordinal);
    }

    /// <summary>What was left out of the ledger is looked for among that project's own lines: the other has tests of the same names under the same ids.</summary>
    [Fact]
    public void What_an_import_leaves_out_is_not_found_in_another_projects_line()
    {
        var shards = new[] { 0, 1 }.Select(half => _world.Run(Orders, 1, $"r1/orders-{half}", Stories["quiet"].Ran(1)[(half * 7)..(half * 7 + 7)], attempt: half + 1, second: half * 20)).ToArray();
        ProjectRun[] payments = [_world.Run(Payments, 1, "r1/payments", Quiet(1), second: 40), _world.Run(Payments, 1, "r1/payments-again", Quiet(1), attempt: 2, second: 60)];
        var merged = _world.Merge(_ => null, "out", shards[0].Data, shards[1].Data, payments[1].Data).Data;

        var import = _world.History("import", merged, payments[0].Data, payments[1].Data);

        Assert.Contains("a merge of 2 runs of Orders.Tests", import.Out, StringComparison.Ordinal);
        Assert.True(import.Exit == 1, import.ToString());
    }

    /// <summary>A suite the report does not hold: one line says it, and none that there was no report.</summary>
    [Fact]
    public void An_import_for_a_suite_the_report_does_not_hold_is_refused()
    {
        var payments = _world.Run(Payments, 1, "r1/payments", Quiet(1));

        var import = _world.History("import", Alone(payments), "--suite", Orders);

        Assert.Equal(1, import.Exit);
        Assert.Equal("No suite Orders.Tests in TestRunReport.json. It holds: Payments.Tests.", import.Err.Trim());
    }

    // ─── What a project's lines were made under (T14) ──────────

    /// <summary>Projects differ in their HistoryShapeTemplates, so the merged file records none, and each is still compared under the rules its own lines were made by.</summary>
    [Fact]
    public void A_projects_route_templates_make_no_false_change()
    {
        void Templates(ReportConfigurationOptions options) => options.HistoryShapeTemplates.Add(new HistoryShapeTemplate(@"(?<=/orders/)[a-z]+", "{code}"));
        for (var run = 1; run <= 7; run++)
        {
            _world.Run(Orders, run, $"r{run}/orders", [.. Steady(), Place with { Calls = [$"GET /orders/{new string((char)('a' + run), 3)} Orders"] }], configure: Templates);
            _world.Run(Payments, run, $"r{run}/payments", Quiet(run), second: 40);
            if (run < 7)
                _world.Record(_world.In($"r{run}"));
        }

        var merged = Merge();

        Assert.Contains(merged.Diagnostics, d => d.Contains("do not record the same HistoryShapeTemplates", StringComparison.Ordinal));
        Assert.Equal([(Orders, "nothing changed (against 6 earlier runs on main)"), (Payments, "nothing changed (against 6 earlier runs on main)")], merged.Suites.Select(s => (s.Suite, s.Line)));
    }

    // ─── The trend (T15) ───────────────────────────────────────

    /// <summary>The runs of the pass-rate card, oldest first: what each ring's tooltip says, and whether it is drawn as partial.</summary>
    private static string[] Trend(string page)
    {
        var newest = Regex.Match(page, "<div class=\"history-rings-scroll history-order-oldest-first\">(.*?)<div class=\"history-chart\">", RegexOptions.Singleline).Groups[1].Value;
        return [.. Regex.Matches(newest, "<div class=\"history-ring([^\"]*)\" role=\"listitem\" title=\"([^\"]*)\">")
            .Select(m => Regex.Replace(m.Groups[2].Value.Replace("&#183;", "·", StringComparison.Ordinal), @" · \d{4}-\d\d-\d\d \d\d:\d\d( · [0-9a-z]+)?", "") + (m.Groups[1].Value.Contains("history-run-partial", StringComparison.Ordinal) ? " (drawn partial)" : ""))];
    }

    /// <summary>
    /// A run of the whole is the runs that share an id, as the jobs of a CI run do. One that a project already recorded is missing from is
    /// partial; the runs from before a project existed are whole.
    /// </summary>
    [Fact]
    public void The_trend_adds_up_the_projects_runs_of_one_CI_run()
    {
        for (var run = 1; run <= 7; run++)
        {
            _world.Run(Orders, run, $"r{run}/orders", [Place, Track, .. Steady(count: 2)]);
            // Payments is new in the fourth run, and its job did not run in the sixth.
            if (run is 4 or 5 or 7)
                _world.Run(Payments, run, $"r{run}/payments", [run == 5 ? Place.Fails() : Place, Track], second: 40);
            if (run < 7)
                _world.Record(_world.In($"r{run}"));
        }
        string[] expected =
        [
            "gh:9001:1 · 4 passed, 0 failed of 4", "gh:9002:1 · 4 passed, 0 failed of 4", "gh:9003:1 · 4 passed, 0 failed of 4", "gh:9004:1 · 6 passed, 0 failed of 6",
            "gh:9005:1 · 5 passed, 1 failed of 6", "gh:9006:1 · 4 passed, 0 failed of 4 · partial (drawn partial)", "gh:9007:1 · 6 passed, 0 failed of 6"
        ];

        Assert.Equal(expected, Trend(Merge().LabsPage));

        // A line that git's union merge left twice is one run.
        var lines = File.ReadAllLines(_world.Ledger).ToList();
        var twice = lines.FindIndex(l => l.Contains("\"gh:9002:1\"", StringComparison.Ordinal));
        lines.Insert(twice + 1, lines[twice]);
        File.WriteAllLines(_world.Ledger, lines);
        Assert.Equal(expected, Trend(Merge("again").LabsPage));
    }

    /// <summary>
    /// A project that runs more often has a window of fewer days. Before its oldest run in there nothing is known of it, so nothing is drawn of
    /// the whole: a run of the others alone would look like one.
    /// </summary>
    [Fact]
    public void The_trend_goes_back_no_further_than_every_projects_window()
    {
        var shards = new List<string>();
        for (var run = 1; run <= 7; run++)
        {
            // Payments is tested on every second push.
            ProjectRun[] ran = [_world.Run(Orders, run, $"r{run}/orders", [Place, Track]), .. run % 2 == 1 ? [_world.Run(Payments, run, $"r{run}/payments", [Place, Track], second: 40)] : Array.Empty<ProjectRun>()];
            if (run < 7)
                _world.Record(_world.In($"r{run}"));
            else
                shards.AddRange(ran.Select(r => r.Data));
        }
        var ledger = HistoryLedgerReader.Read(_world.Ledger, 50).Ledger!;
        var suites = Kronikol.Tool.MergeCommand.HistoryRunsOf(MergeableReportMerger.Merge([.. shards.Select(MergeableReportReader.ReadFile)]), ledger);
        string[] Drawn(int window) => [.. HistorySuites.Analyse(ledger, suites, new HistoryAnalysisOptions { Branch = "main", Window = window }).Runs.Select(r => r.RunId)];

        Assert.Equal(["gh:9004:1", "gh:9005:1", "gh:9006:1", "gh:9007:1"], Drawn(3));
        // Where no window is full, every run there is is known.
        Assert.Equal(7, Drawn(50).Length);
    }

    [Fact]
    public void Where_no_two_projects_share_a_run_there_is_no_trend_of_the_whole()
    {
        SevenRuns(Stories["broke"].Ran, kind: "local");

        var merged = _world.Merge(_ => null, "out", _world.In("r7"));

        Assert.Contains("1 broke (2 suites, each against 6 earlier runs on local)", merged.LabsPage, StringComparison.Ordinal);
        Assert.DoesNotContain("<div class=\"history-charts\">", merged.LabsPage, StringComparison.Ordinal);
    }

    // ─── What is true of one project's run (T23) ───────────────

    [Fact]
    public void What_is_said_of_a_run_is_said_of_the_project_it_is_true_of()
    {
        // Orders ran two of its tests; every test of Payments took three times as long as usual.
        SevenRuns(run => run < 7 ? [.. Steady(), Place, Track] : [Place, Track], run => [.. Quiet(run).Select(r => r with { Ms = run == 7 ? r.Ms * 30 : r.Ms * 10 })]);
        var merged = Merge();

        Assert.Equal([$"2 passed · partial, the last full run had 14", "14 passed · degraded: passing scenarios took 3.0× their usual"], merged.Suites.Select(s => s.Run));
        foreach (var said in new[] { _world.Query(Seven, "history", merged.Data).Out, _world.History(Seven, "gate", merged.Data).Out })
            Assert.Matches(@"(?m)^(advisory: )?Payments\.Tests: .*degraded: passing scenarios took 3\.0× their usual", said);
        Assert.Matches(@"(?m)^Orders\.Tests: this run is partial: 2 scenarios, the last full run had 14", _world.Query(Seven, "history", merged.Data).Out);
        Assert.DoesNotMatch(@"(?m)^this run is", _world.Query(Seven, "history", merged.Data).Out);
        Assert.DoesNotMatch(@"(?m)^Payments\.Tests: this run is partial", _world.Query(Seven, "history", merged.Data).Out);
    }

    // ─── A project without a suite (T16, T24) ──────────────────

    /// <summary>It is read against the runs recorded without one, as its own report is, and no other project's are among them.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_project_without_a_suite_is_read_apart_from_those_with_one(bool ordersNamed)
    {
        var (orders, payments) = SevenRuns(Stories["broke"].Ran, Stories["fixed"].Ran, ordersSuite: ordersNamed ? Orders : null, paymentsSuite: ordersNamed ? null : Payments);

        var merged = Merge();

        Assert.Equal(
            ordersNamed ? [("(no suite)", payments.Line), (Orders, orders.Line)] : [("(no suite)", orders.Line), (Payments, payments.Line)],
            merged.Suites.Select(s => (s.Suite, s.Line)).OrderBy(s => s.Suite, StringComparer.Ordinal));
        Assert.StartsWith("1 broke (against 6", orders.Line, StringComparison.Ordinal);
        Assert.StartsWith("1 fixed (against 6", payments.Line, StringComparison.Ordinal);
        var gate = _world.History(Seven, "gate", merged.Data);
        Assert.Matches($@"new-failures: 1\r?\n  s\d+  Messages › Place order  \[{(ordersNamed ? "Orders\\.Tests" : "no suite")}\]  broke", gate.Out);
    }

    /// <summary>
    /// Six runs from when no suite was found for any project, and two since each has one: a project that has its suite is read by the two,
    /// as its own report is, by every reader. By the six, a test that has failed for three runs is one that broke today, every day.
    /// </summary>
    [Fact]
    public void Runs_recorded_without_a_suite_are_no_named_projects()
    {
        Ran[] Fails(int run) => [.. Steady(), run >= 7 ? Place.Fails() : Place, Track];
        for (var run = 1; run <= 9; run++)
        {
            _world.Run(run <= 6 ? null : Orders, run, $"r{run}/orders", Fails(run));
            _world.Run(run <= 6 ? null : Payments, run, $"r{run}/payments", Quiet(run).Select(r => r with { Name = "Payments " + r.Name }), second: 40);
            if (run < 9)
                _world.Record(_world.In($"r{run}"));
        }
        var env = Env("gh", 9);

        var merged = _world.Merge(env, "out", _world.In("r9"));

        Assert.StartsWith("1 always failing (2 runs recorded in the main stream", merged.LineOf(Orders), StringComparison.Ordinal);
        Assert.Contains("1 always failing (2 suites, each against 2 earlier runs on main; flakiness and duration verdicts need 5)", merged.LabsPage, StringComparison.Ordinal);
        Assert.Contains("  Orders.Tests: 1 always failing (2 runs recorded in the main stream", _world.Query(env, "history", merged.Data).Out, StringComparison.Ordinal);
        Assert.Equal(0, _world.History(env, "gate", merged.Data).Exit);
    }
}
