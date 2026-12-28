using Kronikol.History;
using Kronikol.Query;
using static Kronikol.Tests.History.RunIdentityWorld;

namespace Kronikol.Tests.History;

/// <summary>
/// The one rule a report's own lines of the ledger are found by, and the one the fragment beside it is believed by (#230,
/// plans/RUN_IDENTITY_PLAN.md 5.3, 5.4 and 5.6). A report that says which run it is goes by that. One an older Kronikol wrote does
/// not say, and a guess has to be a safe one: it takes the same scenarios with the same results, ended in the same second.
/// </summary>
[Collection("DiagramsFetcher")]
public class RunIdentityLookupTests : IDisposable
{
    private readonly RunIdentityWorld _world = new();

    public void Dispose()
    {
        _world.Dispose();
        GC.SuppressFinalize(this);
    }

    private static HistoryRoster Roster(params string[] ids) =>
        HistoryRoster.Create(Suite, ids.Select(id => new HistoryRosterEntry(id, "Scenario " + id, "Orders", null)).ToArray());

    private static HistoryRun Run(string id, HistoryRoster roster, string results, DateTime at, string[]? ids = null) => new()
    {
        Id = id, Ids = ids, Suite = Suite, Partial = false, At = new DateTimeOffset(at), Branch = null, Commit = null, Provider = null, Url = null, Shards = 1,
        RosterHash = roster.Hash, Results = results, Attempts = new string('-', results.Length)
    };

    private static HistoryLedger Ledger(int window, params (HistoryRoster Roster, HistoryRun Run)[] lines) =>
        HistoryLedgerReader.Parse(string.Join("\n",
            lines.Select(l => l.Roster).DistinctBy(r => r.Hash).Select(HistoryJson.RosterLine).Prepend(HistoryJson.HeaderLine("test")).Concat(lines.Select(l => HistoryJson.RunLine(l.Run)))), window).Ledger!;

    private static readonly HistoryRoster Three = Roster("a", "b", "c");

    /// <summary>A report of three scenarios that a tool read, off CI, under an id the tool minted.</summary>
    private static HistoryRun Report(string results = "PFP", string[]? ids = null) => Run(ids?[^1] ?? "local:20261207T100000Z:0badf00d", Three, results, At(7), ids);

    private static HistoryRun FoundIn((HistoryRoster, HistoryRun)[] lines, HistoryRun report, HistoryRoster? roster = null, int window = 50) =>
        ReportHistory.FoundIn(Ledger(window, lines), roster ?? Three, report);

    // ─── A report that does not say which run it is ────────────

    [Fact]
    public void It_is_the_run_that_holds_what_it_holds()
    {
        var found = FoundIn([(Three, Run("local:6", Three, "PPP", At(6))), (Three, Run("gitlab:9007:1", Three, "PFP", At(7))), (Three, Run("local:8", Three, "PFP", At(8)))], Report());

        Assert.Equal("gitlab:9007:1", found.Id);
        Assert.Equal(["gitlab:9007:1"], found.Ids);
    }

    /// <summary>A fold of shards puts scenarios in another order, and the rows that share an id among them.</summary>
    [Fact]
    public void It_is_that_run_in_whatever_order_the_line_has_its_scenarios()
    {
        var (reversed, rows, rowsFolded) = (Roster("c", "b", "a"), Roster("a", "b", "b", "b"), Roster("b", "a", "b", "b"));

        Assert.Equal("gitlab:9007:1", FoundIn([(reversed, Run("gitlab:9007:1", reversed, "SFP", At(7)))], Report("PFS")).Id);
        Assert.Equal("gitlab:9007:1", FoundIn([(rowsFolded, Run("gitlab:9007:1", rowsFolded, "FPSP", At(7)))], Run("local:7", rows, "PPSF", At(7)), rows).Id);
        // The same scenarios and the same count of each result, on other rows.
        Assert.Equal("local:7", FoundIn([(rowsFolded, Run("gitlab:9007:1", rowsFolded, "PFSP", At(7)))], Run("local:7", rows, "PPSF", At(7)), rows).Id);
    }

    [Theory]
    [InlineData("another result")]
    [InlineData("another scenario")]
    [InlineData("one scenario more")]
    [InlineData("one scenario fewer")]
    [InlineData("a second later")]
    [InlineData("a second earlier")]
    [InlineData("an id GitHub Actions gives")]
    [InlineData("an id Azure DevOps gives")]
    public void It_is_no_other_run(string difference)
    {
        var (four, two, other) = (Roster("a", "b", "c", "d"), Roster("a", "b"), Roster("a", "b", "x"));
        (HistoryRoster, HistoryRun) line = difference switch
        {
            "another result" => (Three, Run("gitlab:9007:1", Three, "PFF", At(7))),
            "another scenario" => (other, Run("gitlab:9007:1", other, "PFP", At(7))),
            "one scenario more" => (four, Run("gitlab:9007:1", four, "PFPP", At(7))),
            "one scenario fewer" => (two, Run("gitlab:9007:1", two, "PF", At(7))),
            "a second later" => (Three, Run("gitlab:9007:1", Three, "PFP", At(7, 1))),
            "a second earlier" => (Three, Run("gitlab:9007:1", Three, "PFP", At(7, -1))),
            // Had the report been that run, its own CI variables would have given the id.
            "an id GitHub Actions gives" => (Three, Run("gh:9007:1", Three, "PFP", At(7))),
            _ => (Three, Run("ado:9007:1", Three, "PFP", At(7)))
        };

        var report = Report();
        Assert.Same(report, FoundIn([line], report));
    }

    /// <summary>
    /// A line says that a result was defaulted, or was no test's; the report gives the result it was given. Those agree, and take
    /// nothing from the results that are verdicts.
    /// </summary>
    [Theory]
    [InlineData("P?P", "PFP", true)]
    [InlineData("PNP", "PPP", true)]
    [InlineData("???", "PFS", true)]
    [InlineData("P?F", "PFP", false)]
    public void A_result_the_line_calls_no_verdict_agrees_with_what_the_report_gives(string line, string report, bool found)
    {
        Assert.Equal(found, FoundIn([(Three, Run("gitlab:9007:1", Three, line, At(7)))], Report(report)).Id == "gitlab:9007:1");
    }

    [Fact]
    public void Rows_that_share_an_id_are_matched_whichever_of_them_has_no_verdict()
    {
        var rows = Roster("a", "a");

        Assert.Equal("gitlab:9007:1", FoundIn([(rows, Run("gitlab:9007:1", rows, "?S", At(7)))], Run("local:7", rows, "SP", At(7)), rows).Id);
        Assert.Equal("local:7", FoundIn([(rows, Run("gitlab:9007:1", rows, "?S", At(7)))], Run("local:7", rows, "FP", At(7)), rows).Id);
    }

    /// <summary>An import by an older tool can have left the run in the ledger a second time, under the id its CI variables give, or one it minted.</summary>
    [Theory]
    [InlineData("gitlab", false)]
    [InlineData("gitlab", true)]
    [InlineData("gh-custom", false)]
    [InlineData("gh-custom", true)]
    public void It_is_every_line_that_holds_its_run(string kind, bool importedFirst)
    {
        for (var run = 1; run <= 6; run++)
            _world.Recorded(kind, run, RunIdentityReadings.Before(run));
        var reports = _world.Run(kind, 7, "run7", RunIdentityReadings.Seventh);
        AsAnOlderLibraryWroteIt(reports);
        var fragment = HistoryFragment.Parse(File.ReadAllText(Path.Combine(reports, HistoryFormat.FragmentFileName)));
        var second = kind == "gitlab" ? "local:20261207T100000Z:2141902c" : "gh:9007:1";
        void Append(string id) => Assert.Equal(HistoryAppendOutcome.Appended,
            HistoryLedgerWriter.Append(_world.Ledger, fragment.Roster, fragment.Run with { Id = id, Partial = false }, "5.35.2", shapes: fragment.Shapes).Outcome);
        foreach (var id in importedFirst ? [second, IdOf(kind, 7)] : new[] { IdOf(kind, 7), second })
            Append(id);

        var dataFile = _world.Copy(reports, "copy");

        Assert.Contains("1 broke, 1 fixed, 1 new, 1 behaviour changed, 1 absent (against 6 earlier runs", _world.Query(Env(kind, 7), "history", dataFile).History, StringComparison.Ordinal);
        Assert.Equal(1, _world.History(Env(kind, 7), "gate", dataFile).Exit);
    }

    /// <summary>
    /// The line under the id its CI variables give is its run's whatever that line holds, a fold of every shard or the results of a retry, and
    /// so is the one an import under a given id left of the report alone.
    /// </summary>
    [Fact]
    public void It_is_the_line_its_ci_gives_beside_the_one_that_holds_what_it_holds()
    {
        var four = Roster("a", "b", "c", "d");
        (HistoryRoster, HistoryRun)[] lines = [(four, Run("gh:9007:1", four, "PFPP", At(7))), (Three, Run("release:7", Three, "PFP", At(7)))];
        var shard = Run("gh:9007:1", Three, "PFP", At(7)) with { CiId = "gh:9007:1" };

        foreach (var recordedFirst in new[] { true, false })
        {
            var found = FoundIn(recordedFirst ? lines : [.. lines.Reverse()], shard);

            Assert.Equal(recordedFirst ? "gh:9007:1" : "release:7", found.Id);
            Assert.Equal(["gh:9007:1", "release:7"], found.Ids!.Order(StringComparer.Ordinal));
        }
    }

    /// <summary>A run far back is found by the index of every line, and only a line that ended in its second is read again.</summary>
    [Fact]
    public void Looking_for_a_run_the_read_let_go_parses_no_line_of_another_second()
    {
        var ledger = Ledger(5, [.. Enumerable.Range(1, 60).Select(n => (Three, Run("host:" + n, Three, "PFP", At(n))))]);

        var found = ReportHistory.FoundIn(ledger, Three, Report());

        Assert.Equal("host:7", found.Id);
        Assert.Equal(1, ledger.LinesParsedOnDemand);
    }

    // ─── A report that says which runs it is ───────────────────

    [Fact]
    public void One_that_says_is_believed_where_the_ledger_has_a_line_of_it()
    {
        // Two frameworks' runs: one second, the same scenarios, the same results.
        var lines = new[] { (Three, Run("build:77:net8.0", Three, "PFP", At(7))), (Three, Run("build:77:net10.0", Three, "PFP", At(7))) };

        var report = Report(ids: ["build:77:net10.0"]);
        Assert.Same(report, FoundIn(lines, report));

        var merge = Report(ids: ["build:77:net10.0", "build:78:net10.0"]);
        Assert.Same(merge, FoundIn(lines, merge));
    }

    [Fact]
    public void One_whose_ids_no_line_has_was_imported_under_another()
    {
        var found = FoundIn([(Three, Run("release:7", Three, "PFP", At(7)))], Report(ids: ["gh:9007:1", "gh:9007:2"]));

        Assert.Equal("release:7", found.Id);
        Assert.Equal(["release:7", "gh:9007:1", "gh:9007:2"], found.Ids);
    }

    // ─── Where a run's history ends ────────────────────────────

    /// <summary>At the line of the newest of its ids, the last it says; its other lines are left out where they stand.</summary>
    [Theory]
    [InlineData("a b", "1 2 3 4 5")]
    [InlineData("b a", "1 2 3 4")]
    [InlineData("b unrecorded", "1 2 3 4 a 5")]
    [InlineData("unrecorded b", "1 2 3 4 a 5")]
    [InlineData("unrecorded", "1 2 3 4 a 5 b")]
    public void A_history_ends_at_the_newest_of_the_runs_ids_without_its_others(string ids, string expected)
    {
        var order = new[] { "1", "2", "3", "4", "a", "5", "b" };
        var ledger = Ledger(50, [.. order.Select((id, i) => (Three, Run(id, Three, "PPP", At(i + 1))))]);
        var said = ids.Split(' ');

        var prior = ledger.PriorRuns(Report(ids: said), HistoryRun.LocalStream, 50);

        Assert.Equal(expected.Split(' '), prior.Select(r => r.Id));
    }

    /// <summary>Its own lines take no place in the window, so a report is read against as many earlier runs as a run is.</summary>
    [Fact]
    public void A_window_is_filled_with_earlier_runs_and_not_with_the_runs_own()
    {
        var ledger = Ledger(4, [.. new[] { "1", "2", "3", "4", "a", "b" }.Select((id, i) => (Three, Run(id, Three, "PPP", At(i + 1))))]);

        Assert.Equal(["2", "3", "4"], ledger.PriorRuns(Report(ids: ["a", "b"]), HistoryRun.LocalStream, 3).Select(r => r.Id));
    }

    // ─── The fragment beside a report ──────────────────────────

    /// <summary>
    /// A run that writes no fragment leaves the one before it where the runs are not kept; a run whose data file could not be written
    /// leaves the report before it. The one was read as the other, and a regression passed the gate.
    /// </summary>
    [Theory]
    [InlineData("an earlier run", false)]
    [InlineData("an earlier run", true)]
    [InlineData("a later run", false)]
    [InlineData("a later run", true)]
    [InlineData("another step of the same job", false)]
    [InlineData("another step of the same job", true)]
    public void Another_runs_fragment_beside_a_report_is_not_read(string whose, bool olderLibrary)
    {
        var kind = whose == "another step of the same job" ? "gh" : "local";
        for (var run = 1; run <= 6; run++)
            _world.Recorded(kind, run, [.. Steady(), Place]);
        void WritesNone(ReportConfigurationOptions options) => options.GenerateHistoryFragment = false;
        var reports = _world.Run(kind, 8, "reports", [.. Steady(), Place.Fails()], configure: WritesNone);
        var other = _world.Run(kind, whose == "an earlier run" ? 7 : whose == "a later run" ? 9 : 8, "other", [.. Steady(), Place]);
        File.Copy(Path.Combine(other, HistoryFormat.FragmentFileName), Path.Combine(reports, HistoryFormat.FragmentFileName));
        if (olderLibrary) AsAnOlderLibraryWroteIt(reports);

        var gate = _world.History(Env(kind, 8), "gate", reports);

        Assert.True(gate.Exit == 1, gate.ToString());
        Assert.Contains("1 broke (against 6 earlier runs", gate.History, StringComparison.Ordinal);
        Assert.Contains("1 broke (against 6 earlier runs", _world.Query(Env(kind, 8), "history", reports).History, StringComparison.Ordinal);
    }

    private static readonly Ran Place = RunIdentityReadings.Place;

    /// <summary>With the report's own results it is still the run before: taken for the report's, that run would be no earlier one, and its calls the report's.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void An_earlier_runs_fragment_with_the_same_results_is_still_that_runs(bool olderLibrary)
    {
        for (var run = 1; run <= 6; run++)
            _world.Recorded("local", run, [.. Steady(), Place]);
        Assert.Equal(0, _world.History("record", _world.Run("local", 7, "reports", [.. Steady(), Place])).Exit);
        var reports = _world.Run("local", 8, "reports", [.. Steady(), Place with { Calls = ["DELETE /orders/1 Orders"] }], configure: o => o.GenerateHistoryFragment = false);
        Assert.Equal(IdOf("local", 7), HistoryFragment.Parse(File.ReadAllText(Path.Combine(reports, HistoryFormat.FragmentFileName))).Run.Id);
        if (olderLibrary) AsAnOlderLibraryWroteIt(reports);

        var history = _world.Query(_ => null, "history", reports);

        Assert.Contains("(against 7 earlier runs on local)", history.History, StringComparison.Ordinal);
        Assert.Contains("behaviour verdicts are off", history.Out, StringComparison.Ordinal);
    }

    /// <summary>Two steps of one job share an id, and the line the first one left has the second's scenarios, in its order, with other results.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_line_with_the_reports_id_and_other_results_is_not_read_in_its_place(bool olderLibrary)
    {
        for (var run = 1; run <= 6; run++)
            _world.Recorded("gh", run, [.. Steady(), Place]);
        Assert.Equal(0, _world.History("record", _world.Run("gh", 7, "first", [.. Steady(), Place], second: 1)).Exit);
        var second = _world.Run("gh", 7, "second", [.. Steady(), Place.Fails()], second: 30);
        if (olderLibrary) AsAnOlderLibraryWroteIt(second);
        var dataFile = _world.Copy(second, "copy");

        var gate = _world.History(Env("gh", 7), "gate", dataFile);

        Assert.True(gate.Exit == 1, gate.ToString());
        Assert.Contains("1 broke (against 6 earlier runs on main)", gate.History, StringComparison.Ordinal);
        Assert.Contains("1 broke (against 6 earlier runs on main)", _world.Query(Env("gh", 7), "history", dataFile).History, StringComparison.Ordinal);
    }

    /// <summary>A run's own fragment is its own whatever its line says of a result that was no verdict, and in whatever way its report says its id.</summary>
    [Theory]
    [InlineData("gh", false)]
    [InlineData("gh", true)]
    [InlineData("gitlab", false)]
    [InlineData("gitlab", true)]
    public void A_runs_own_fragment_is_read(string kind, bool olderLibrary)
    {
        var reports = _world.Run(kind, 7, "reports", [Place, new Ran("Refund order"), new Ran("Cancel order")]);
        if (olderLibrary) AsAnOlderLibraryWroteIt(reports);
        var path = Path.Combine(reports, HistoryFormat.FragmentFileName);
        var fragment = File.ReadAllText(path);
        Assert.Contains("\"results\": \"PPP\"", fragment, StringComparison.Ordinal);

        foreach (var results in new[] { "PPP", "?PP", "NP?" })
        {
            File.WriteAllText(path, fragment.Replace("\"results\": \"PPP\"", $"\"results\": \"{results}\"", StringComparison.Ordinal));
            using var index = ReportScanner.Scan(DataFileOf(reports));
            Assert.True(ReportHistory.TryBuild(index, null, TextWriter.Null, out _, out var run, out var fromFragment));
            Assert.True(fromFragment, results);
            Assert.Equal((IdOf(kind, 7), results), (run.Id, run.Results));
        }
    }

    /// <summary>
    /// The line of a run folded from shards has its scenarios in an order of its own. A merged report, which has no fragment, is read by
    /// that line scenario by scenario: the one whose calls changed is named, and no other.
    /// </summary>
    [Fact]
    public void A_merged_report_is_read_by_its_runs_line_whatever_order_that_has()
    {
        var track = new Ran("Track order", Calls: "GET /orders/1 Orders");
        for (var run = 1; run <= 6; run++)
            _world.Recorded("gitlab", run, [.. Steady(), track, RunIdentityReadings.Place]);
        var one = _world.Run("gitlab", 7, "one", [.. Steady(), track with { Calls = ["GET /orders/1 Orders", "GET /prices Pricing"] }], second: 1);
        var two = _world.Run("gitlab", 7, "two", [RunIdentityReadings.Place], second: 9);
        Assert.Equal(0, _world.History("record", one, two).Exit);
        var merged = _world.Merge(_ => null, "merged", one, two).Data;
        Assert.False(File.Exists(Path.Combine(Path.GetDirectoryName(merged)!, HistoryFormat.FragmentFileName)));

        var changed = _world.Reading(_ => null, merged).Split(Environment.NewLine).Where(row => row.Contains("behaviour", StringComparison.Ordinal));

        Assert.StartsWith("Track order: ", Assert.Single(changed), StringComparison.Ordinal);
    }
}
