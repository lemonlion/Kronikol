using System.Text.Json.Nodes;
using Kronikol.History;
using Kronikol.Reports;
using Kronikol.Reports.Merge;
using static Kronikol.Tests.History.RunIdentityWorld;

namespace Kronikol.Tests.History;

/// <summary>
/// The sequences an independent review of #230 broke it with (plans/RUN_IDENTITY_PLAN.md section 5.10), one a fact: each was a run
/// read, recorded or imported wrongly by code whose other facts all passed.
/// </summary>
[Collection("DiagramsFetcher")]
public class RunIdentityReviewTests : IDisposable
{
    private readonly RunIdentityWorld _world = new();

    public void Dispose()
    {
        _world.Dispose();
        GC.SuppressFinalize(this);
    }

    private static readonly Ran Place = RunIdentityReadings.Place;
    private static readonly Ran Refund = RunIdentityReadings.Refund;

    private Said Import(params string[] args) => _world.History(["import", .. args]);

    private void Record(params string[] reports) => Assert.Equal(0, _world.History(["record", .. reports]).Exit);

    private static void KeepsRuns(ReportConfigurationOptions options) => options.KeepRuns = 5;

    private void EmptyLedger() { if (File.Exists(_world.Ledger)) File.Delete(_world.Ledger); }

    /// <summary>
    /// A merge of two suites as Kronikol wrote it before #152: nothing in it says whose a feature is, and each scenario has the id it would have
    /// in no suite, which is another than in its run.
    /// </summary>
    private static string AsMergedBeforeAFeatureNamedItsSuite(string merged, params string[] without)
    {
        var features = MergeableReportReader.ReadFile(merged).Features;
        var root = JsonNode.Parse(ReportFile.Read(merged))!.AsObject();
        foreach (var key in (string[])["suites", .. without])
            root.Remove(key);
        foreach (var (written, feature) in root["features"]!.AsArray().Zip(features))
        {
            written!.AsObject().Remove("suite");
            foreach (var (scenario, read) in written["scenarios"]!.AsArray().Zip(feature.Scenarios))
                scenario!["stableId"] = ScenarioStableId.For(null, ScenarioStableId.FeatureKey(feature), read with { WrittenStableId = null });
        }
        File.Delete(merged);
        // Uncompressed, so under the one name a sweep of a folder knows such a file by.
        var older = Path.Combine(Path.GetDirectoryName(merged)!, "TestRunReport.json");
        File.WriteAllText(older, root.ToJsonString());
        return older;
    }

    /// <summary>A duration is read back to the tick: cut, 0.143 s came back as 0.1429999, and a merge was no longer what its shards hold.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_merge_is_its_shards_whatever_their_durations(bool olderLibrary)
    {
        var one = _world.Run("gitlab", 7, "all/one", [Place.Fails() with { Ms = 143 }, new Ran("A", Ms: 51), new Ran("B", Ms: 100.1234567)], second: 1);
        var two = _world.Run("gitlab", 7, "all/two", [Refund with { Ms = 43 }, new Ran("C", Ms: 71)], second: 9);
        Record(one, two);
        var recorded = _world.RunLines();
        EmptyLedger();
        // An older Kronikol's shards have their fragments; their merge says no id, and is of the run they say.
        if (olderLibrary) { AsAnOlderLibraryWroteIt(one); AsAnOlderLibraryWroteIt(two); }
        var merged = _world.Merge(_ => null, "merged", one, two).Data;
        Assert.Equal(!olderLibrary, RunIdsIn(merged).Length == 1);
        var durations = JsonNode.Parse(ReportFile.Read(merged))!["features"]!.AsArray().SelectMany(f => f!["scenarios"]!.AsArray()).Select(s => s!["durationSeconds"]!.GetValue<double>()).Order();
        Assert.Equal([0.043, 0.051, 0.071, 0.1001234, 0.143], durations.Select(d => Math.Round(d, 7)));

        var said = Import(_world.In("all"), merged);

        Assert.True(said.Exit == 0, said.ToString());
        Assert.Equal(recorded, _world.RunLines());
        Assert.Single(said.Lines("left out"));
    }

    /// <summary>A merge that an earlier Kronikol wrote has the durations it cut, a tick short of its shards'.</summary>
    [Fact]
    public void A_merge_that_cut_its_shards_durations_is_still_its_shards()
    {
        var one = _world.Run("gitlab", 7, "all/one", [Place.Fails() with { Ms = 143 }, new Ran("A", Ms: 51)], second: 1);
        var two = _world.Run("gitlab", 7, "all/two", [Refund with { Ms = 43 }], second: 9);
        var root = JsonNode.Parse(ReportFile.Read(_world.Merge(_ => null, "merged", one, two).Data))!;
        foreach (var scenario in root["features"]!.AsArray().SelectMany(f => f!["scenarios"]!.AsArray()))
            scenario!["durationSeconds"] = scenario["durationSeconds"]!.GetValue<double>() - 0.0000001;
        var merged = Path.Combine(Directory.CreateDirectory(_world.In("cut")).FullName, "TestRunReport.json");
        File.WriteAllText(merged, root.ToJsonString());

        Assert.Equal(0, Import(_world.In("all"), merged).Exit);

        Assert.Equal((3, 2), (Assert.Single(_world.Lines()).Results.Length, _world.Lines()[0].Shards));
    }

    /// <summary>A folder that is called runs is not one a rotation made unless its folders have the names a rotation gives.</summary>
    [Fact]
    public void Matrix_legs_below_a_folder_called_runs_are_shards()
    {
        _world.Run("gitlab", 7, "artifacts/runs/linux", [Place.Fails(), Refund], second: 1);
        _world.Run("gitlab", 7, "artifacts/runs/windows", [Place, Refund], second: 9);
        Record(_world.In("artifacts"));
        var recorded = Assert.Single(_world.Lines());
        Assert.Equal(("FPPP", "----", 2), (recorded.Results, recorded.Attempts, recorded.Shards));
        var line = _world.RunLines();
        EmptyLedger();

        Assert.Equal(0, Import(_world.In("artifacts")).Exit);

        Assert.Equal(line, _world.RunLines());
    }

    /// <summary>An older tool's import left the run under an id of its own making, and the run was recorded after that.</summary>
    [Fact]
    public void A_report_that_says_its_id_is_no_earlier_run_of_itself_under_an_id_a_tool_made()
    {
        for (var run = 1; run <= 6; run++)
            _world.Recorded("gitlab", run, [.. Steady(), Place]);
        var reports = _world.Run("gitlab", 7, "run7", [.. Steady(), Place.Fails()]);
        var fragment = HistoryFragment.Parse(File.ReadAllText(Path.Combine(reports, HistoryFormat.FragmentFileName)));
        HistoryLedgerWriter.Append(_world.Ledger, fragment.Roster, fragment.Run with { Id = "local:20261207T100000Z:2141902c", Partial = false }, "5.35.2", shapes: fragment.Shapes);
        Record(reports);

        foreach (var report in new[] { reports, _world.Copy(reports, "copy") })
            Assert.Contains("1 broke (against 6 earlier runs", _world.History("gate", report).History, StringComparison.Ordinal);
    }

    [Fact]
    public void A_shard_that_cannot_be_read_fails_the_import()
    {
        _world.Run("gitlab", 7, "all/one", [Place], second: 1);
        var two = DataFileOf(_world.Run("gitlab", 7, "all/two", [Refund.Fails()], second: 9));
        var bytes = File.ReadAllBytes(two);
        File.WriteAllBytes(two, bytes[..(bytes.Length / 2)]);

        var said = Import(_world.In("all"));

        Assert.True(said.Exit == 1, said.ToString());
        Assert.Contains("1 run(s) imported, 0 already there, 1 failed", said.Out, StringComparison.Ordinal);
    }

    /// <summary>
    /// Two projects' runs and the merge of them. The merge was of neither suite, so it was refused as a merge of several runs; since #152 it says
    /// which run is whose, and each is in under its own suite, by the merge as by its own report.
    /// </summary>
    [Fact]
    public void A_merge_of_two_suites_runs_is_there_once_they_are()
    {
        var one = _world.Run("local", 7, "all/one", [Place], second: 1);
        var two = _world.Run("local", 7, "all/two", [Refund], second: 9, configure: o => o.SuiteName = "Stock.Tests");
        var merged = _world.Merge(_ => null, "merged", one, two).Data;

        var first = Import(merged);
        Assert.True(first.Exit == 0, first.ToString());
        Assert.Contains("2 run(s) imported, 0 already there, 0 failed →", first.Out, StringComparison.Ordinal);
        var said = Import(one, two, merged);

        Assert.True(said.Exit == 0, said.ToString());
        Assert.Contains("0 run(s) imported, 2 already there, 0 failed →", said.Out, StringComparison.Ordinal);
    }

    /// <summary>The window ended after the report, and the ledger holds runs from before it further back: those are its past.</summary>
    [Fact]
    public void A_report_older_than_its_window_is_read_against_the_runs_before_it()
    {
        for (var run = 1; run <= 8; run++)
            _world.Recorded("gh", run <= 4 ? run : run + 1, [.. Steady(), Place.Fails()]);
        var reports = _world.Run("gh", 5, "run5", [.. Steady(), Place.Fails()]);

        var gate = _world.History(Env("gh", 5), "gate", reports, "--window", "4");

        Assert.True(gate.Exit == 0, gate.ToString());
        Assert.Contains("1 always failing", gate.History, StringComparison.Ordinal);
        Assert.DoesNotContain("reads as a first run", gate.Out, StringComparison.Ordinal);
    }

    /// <summary>One job of two that failed is run again, and passes: the other still stands where the first attempt left it.</summary>
    [Fact]
    public void A_re_run_of_one_job_names_the_failure_that_stands_in_another()
    {
        for (var run = 1; run <= 6; run++)
            _world.Recorded("gh", run, [.. Steady(), Place, Refund]);
        Record(_world.Run("gh", 7, "one/a", [.. Steady(), Place.Fails()], second: 1), _world.Run("gh", 7, "one/b", [Refund.Fails(), new Ran("Other"), new Ran("Another")], second: 9));

        var again = _world.Run("gh", 7, "two/a", [.. Steady(), Place], attempt: 2, second: 40);

        Assert.Contains("1 scenario outside this partial run was failing when it last ran (gh:9007:1)", _world.Query(Env("gh", 7, 2), "history", again).Out, StringComparison.Ordinal);
    }

    [Fact]
    public void An_attempt_that_is_there_twice_is_one_attempt()
    {
        _world.Run("gitlab", 7, "a", [Place.Fails(), Refund], second: 1, configure: KeepsRuns);
        var reports = _world.Run("gitlab", 7, "a", [Place, Refund], second: 30, configure: KeepsRuns);
        foreach (var file in Directory.EnumerateFiles(reports, "*", SearchOption.AllDirectories).ToArray())
        {
            var copy = Path.Combine(_world.In("b"), Path.GetRelativePath(reports, file));
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            File.Copy(file, copy);
        }

        Assert.Equal(0, Import(reports, _world.In("b")).Exit);

        // The refund passed both times, which is no second try (#231).
        Assert.Equal(("PP", "2-"), (Assert.Single(_world.Lines()).Results, _world.Lines()[0].Attempts));
    }

    /// <summary>Two legs that ran the same scenarios go by where their fragments lie, which is not the order their reports' names give.</summary>
    [Fact]
    public void Shards_are_laid_together_in_the_order_a_record_lays_them()
    {
        _world.Run("gitlab", 7, "all", [Place.Fails(), Refund], second: 1);
        _world.Run("gitlab", 7, "all/Mac", [Place, Refund], second: 9);
        Record(_world.In("all"));
        var recorded = _world.RunLines();
        Assert.Equal("FPPP", Assert.Single(_world.Lines()).Results);
        EmptyLedger();

        Assert.Equal(0, Import(_world.In("all")).Exit);

        Assert.Equal(recorded, _world.RunLines());
    }

    /// <summary>Of a report and a copy of its data file the one with its fragment stays, whichever is called what: the copy has no calls to give the line.</summary>
    [Theory]
    [InlineData("a-copy")]
    [InlineData("z-copy")]
    public void Of_a_report_and_its_copy_the_one_with_the_calls_stays(string copy)
    {
        var reports = _world.Run("gitlab", 7, "all/reports", [Place, Refund]);
        _world.Copy(reports, "all/" + copy);

        Assert.Single(ImportsAsItRecords(_world.In("all")).Lines("left out"));
    }

    /// <summary>One after the other, one while the other ran, or both from the same second to the same second.</summary>
    [Theory]
    [InlineData(1, 30)]
    [InlineData(5, 20)]
    [InlineData(9, 30)]
    public void Two_legs_whose_tests_took_no_time_are_two_shards(int second, int lasts)
    {
        // They call nothing either, so nothing in one says that it is not the other.
        Ran[] quick = [new("Version", Ms: 0), new("Menu", Ms: 0)];
        _world.Run("gitlab", 7, "all/linux", quick, second: second, lasts: lasts);
        _world.Run("gitlab", 7, "all/windows", quick, second: 9);

        var said = Import(_world.In("all"));

        Assert.Empty(said.Lines("left out"));
        Assert.Equal((4, 2), (Assert.Single(_world.Lines()).Results.Length, _world.Lines()[0].Shards));
    }

    /// <summary>A later attempt recorded first, as one record of both can: it tested the same commit, and is no run before this one.</summary>
    [Fact]
    public void A_later_attempt_recorded_first_is_no_earlier_run()
    {
        for (var run = 1; run <= 6; run++)
            _world.Recorded("gh", run, [.. Steady(), Place.Fails()]);
        Record(_world.Run("gh", 7, "second", [.. Steady(), Place], attempt: 2, second: 40));
        var first = _world.Run("gh", 7, "first", [.. Steady(), Place.Fails()]);
        Record(first);

        Assert.Contains("1 always failing (against 6 earlier runs on main)", _world.History(Env("gh", 7), "gate", first).History, StringComparison.Ordinal);
    }

    /// <summary>
    /// A fragment that is there and is not read is said to be there, and what is wrong with it only as far as it is known: another
    /// run's, one shard's of a merge that was written over it, or one that cannot be read.
    /// </summary>
    [Fact]
    public void A_fragment_that_is_not_the_reports_is_not_said_to_be_missing()
    {
        for (var run = 1; run <= 6; run++)
            _world.Recorded("local", run, [Place]);
        _world.Run("local", 7, "reports", [Place]);
        var reports = _world.Run("local", 8, "reports", [Place.Fails()], configure: o => o.GenerateHistoryFragment = false);
        var shard = _world.Run("gitlab", 9, "shard", [Place], second: 1);
        File.Copy(_world.Merge(_ => null, "merged", shard, _world.Run("gitlab", 9, "other", [Refund], second: 9)).Data, DataFileOf(shard), overwrite: true);
        var cut = _world.Run("gitlab", 10, "cut", [Place]);
        var fragment = Path.Combine(cut, HistoryFormat.FragmentFileName);
        File.WriteAllText(fragment, File.ReadAllText(fragment)[..300]);

        // Until #152 a suite the report does not name was looked up all the same, and its fragment was said to be of another.
        Assert.Equal(2, _world.History("gate", shard, "--suite", "Other").Exit);
        foreach (var (report, says) in new[] { (reports, "is not this report's"), (shard, "is not this report's"), (cut, "cannot be read") })
        {
            Assert.Contains($"the History.run.json beside the report {says}, behaviour verdicts off", _world.History("gate", report).Out, StringComparison.Ordinal);
            Assert.Contains($"! the History.run.json beside the report {says} — behaviour verdicts are off", _world.Query(_ => null, "history", report).Out, StringComparison.Ordinal);
        }
    }

    // ─── The second review ─────────────────────────────────────

    /// <summary>What an import writes of a folder is what a record of its fragments writes.</summary>
    private Said ImportsAsItRecords(string folder)
    {
        Record(folder);
        var recorded = _world.RunLines();
        EmptyLedger();
        var said = Import(folder);
        Assert.True(said.Exit == 0, said.ToString());
        Assert.Equal(recorded, _world.RunLines());
        return said;
    }

    /// <summary>A second process of one leg ran one quick test again, and another leg has that test with that result: it is not that leg's.</summary>
    [Fact]
    public void A_retry_of_one_quick_test_stays_with_the_leg_it_ran_in()
    {
        var quick = new Ran("Version", Ms: 0);
        _world.Run("gitlab", 7, "all/linux", [Place.Fails(), Refund, quick.Fails()], second: 1, configure: KeepsRuns);
        _world.Run("gitlab", 7, "all/linux", [quick], second: 5, lasts: 2, configure: KeepsRuns);
        _world.Run("gitlab", 7, "all/windows", [Place, Refund, quick], second: 9);

        ImportsAsItRecords(_world.In("all"));

        Assert.Equal((6, 1, 2), (Assert.Single(_world.Lines()).Results.Length, _world.Lines()[0].Results.Count(r => r == HistoryFormat.Failed), _world.Lines()[0].Shards));
    }

    /// <summary>What says that one report is a part of another is a call they share, or durations that no second run would repeat; no time at all says nothing.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    [InlineData(0.004)]
    public void A_smaller_leg_of_quick_tests_is_a_shard(double ms)
    {
        Ran[] quick = [new("Version", Failed: true, Ms: ms), new("Menu", Ms: ms)];
        _world.Run("gitlab", 7, "all/linux", [Place, .. quick], second: 9);
        _world.Run("gitlab", 7, "all/windows", quick, second: 5, lasts: 20);

        Assert.Empty(ImportsAsItRecords(_world.In("all")).Lines("left out"));
    }

    /// <summary>Two legs of tests that call nothing began and ended together, and are told apart by how long each test took.</summary>
    [Fact]
    public void Two_legs_whose_tests_call_nothing_are_told_apart_by_how_long_they_took()
    {
        _world.Run("gitlab", 7, "all/linux", [new Ran("A", Ms: 41.2831), new Ran("B", Ms: 97.1047)], second: 9);
        _world.Run("gitlab", 7, "all/windows", [new Ran("A", Ms: 44.9102), new Ran("B", Ms: 90.3315)], second: 9);

        Assert.Empty(ImportsAsItRecords(_world.In("all")).Lines("left out"));

        Assert.Equal((4, 2), (Assert.Single(_world.Lines()).Results.Length, _world.Lines()[0].Shards));
    }

    /// <summary>
    /// Tests that take no time and call nothing say nothing of whose run they are of, and how the reports lie to each other does: a copy is the
    /// same file, and a merge of two shards is the two of them, from the first one's start to the last one's end.
    /// </summary>
    [Fact]
    public void A_copy_and_a_merge_of_tests_that_took_no_time_are_known_by_how_they_lie()
    {
        Ran[] quick = [new("A", Ms: 0), new("B", Ms: 0)];
        var one = _world.Run("gitlab", 7, "all/one", quick, second: 1);
        var two = _world.Run("gitlab", 7, "all/two", [new("C", Ms: 0)], second: 9);
        _world.Copy(one, "all/copy");
        var merged = _world.Merge(_ => null, "merged", one, two).Data;

        var said = Import(_world.In("all"), merged);

        Assert.True(said.Exit == 0, said.ToString());
        Assert.Equal(2, said.Lines("left out").Length);
        Assert.Equal((3, 2), (Assert.Single(_world.Lines()).Results.Length, _world.Lines()[0].Shards));
    }

    /// <summary>
    /// What a rotation kept of an earlier Kronikol's runs is known without the id: by the time in the folder's name, where the id was minted
    /// off CI, by its <c>Run.json</c>, and else by there being a report on top.
    /// </summary>
    [Theory]
    [InlineData("local", true)]
    [InlineData("local", false)]
    [InlineData("gitlab", true)]
    [InlineData("gitlab", false)]
    public void An_older_kept_run_is_none_of_the_run_on_top(string kind, bool withItsManifest)
    {
        _world.Run(kind, 6, "reports", [Place.Fails(), Refund], configure: KeepsRuns);
        var reports = _world.Run(kind, 7, "reports", [Place, Refund], configure: KeepsRuns);
        foreach (var folder in Directory.GetDirectories(Path.Combine(reports, "runs")).Append(reports))
        {
            AsAnOlderLibraryWroteIt(folder);
            File.Delete(Path.Combine(folder, HistoryFormat.FragmentFileName));
            if (!withItsManifest) File.Delete(Path.Combine(folder, RunManifest.FileName));
        }

        var said = Import(reports, "--run-id", "release:7");

        Assert.True(said.Exit == 0, said.ToString());
        Assert.Equal(("release:7", "PP", 1), (Assert.Single(_world.Lines()).Id, _world.Lines()[0].Results, _world.Lines()[0].Shards));
        Assert.Contains("1 kept report(s) of other runs left alone (under runs/)", said.Out, StringComparison.Ordinal);
    }

    /// <summary>The kept runs by themselves, with nothing on top of them: a given id names the newest.</summary>
    [Fact]
    public void An_older_kept_run_is_none_of_the_newer_one_beside_it()
    {
        Ran[][] ran = [[Place.Fails(), Refund], [Place, Refund.Fails()], [Place, Refund]];
        for (var run = 5; run <= 7; run++)
            _world.Run("local", run, "reports", ran[run - 5], configure: KeepsRuns);
        var kept = Directory.GetDirectories(_world.In("reports", "runs"));
        Assert.Equal(2, kept.Length);
        foreach (var folder in kept)
        {
            AsAnOlderLibraryWroteIt(folder);
            File.Delete(Path.Combine(folder, HistoryFormat.FragmentFileName));
            File.Delete(Path.Combine(folder, RunManifest.FileName));
            // The name ends in a hash of the machine and the folder the run was made in, which are not the ones it is read in.
            Directory.Move(folder, folder[..^8] + "0badf00d");
        }

        var said = Import(_world.In("reports", "runs"), "--run-id", "release:6");

        Assert.True(said.Exit == 0, said.ToString());
        Assert.Equal(("release:6", "PF", 1), (Assert.Single(_world.Lines()).Id, _world.Lines()[0].Results, _world.Lines()[0].Shards));
        Assert.Contains("1 kept report(s) of other runs left alone (under runs/)", said.Out, StringComparison.Ordinal);
    }

    /// <summary>A report no history can be made of, from before a scenario had a stable id, is said by its path, and is no failure.</summary>
    [Fact]
    public void A_report_from_before_stable_ids_is_left_out_and_said()
    {
        _world.Run("gitlab", 7, "all/new", [Place]);
        var old = _world.Run("gitlab", 1, "all/old", [Place], configure: o => { o.CompressTestRunReport = false; o.GenerateHistoryFragment = false; });
        var root = JsonNode.Parse(File.ReadAllText(DataFileOf(old)))!;
        foreach (var scenario in root["features"]!.AsArray().SelectMany(f => f!["scenarios"]!.AsArray()))
            scenario!.AsObject().Remove("stableId");
        File.WriteAllText(DataFileOf(old), root.ToJsonString());

        var said = Import(_world.In("all"));

        Assert.True(said.Exit == 0, said.ToString());
        Assert.Contains($"Skipped {DataFileOf(old)}: it carries no stableIds", said.Err, StringComparison.Ordinal);
        Assert.Equal([IdOf("gitlab", 7)], _world.Ids());
    }

    /// <summary>Whatever two reports hold, CI variables that give two runs make them reports of two runs.</summary>
    [Fact]
    public void A_report_of_one_ci_run_is_never_another_ones()
    {
        var one = _world.Run("gh", 7, "all/one", [Place, Refund]);
        var root = JsonNode.Parse(ReportFile.Read(DataFileOf(one)))!.AsObject();
        root["ciMetadata"]!["runId"] = "9001";
        root.Remove("runIds");
        Directory.CreateDirectory(_world.In("all/two"));
        File.WriteAllText(_world.In("all/two", "TestRunReport.json"), root.ToJsonString());

        var said = Import(_world.In("all"));

        Assert.True(said.Exit == 0, said.ToString());
        Assert.Equal(["gh:9001:1", "gh:9007:1"], _world.Ids().Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// An earlier Kronikol's merge says no id. It is the run of the shards beside it, all of them or not, where it holds what they hold;
    /// under an id of its own the run read it as an earlier one, and the gate passed what had broken.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void An_older_merge_is_the_run_of_the_shards_beside_it(bool everyShard)
    {
        for (var run = 1; run <= 6; run++)
            _world.Recorded("gitlab", run, [.. Steady(), Place, Refund]);
        var one = _world.Run("gitlab", 7, "all/one", [.. Steady(), Place.Fails()], second: 1);
        var two = _world.Run("gitlab", 7, everyShard ? "all/two" : "two", [Refund], second: 5);
        AsAnOlderLibraryWroteIt(one);
        AsAnOlderLibraryWroteIt(two);
        var merged = _world.Merge(_ => null, "merged", one, two).Data;
        Assert.Empty(RunIdsIn(merged));

        var said = Import(_world.In("all"), merged);

        Assert.True(said.Exit == 0, said.ToString());
        Assert.Single(said.Lines("left out"));
        var line = Assert.Single(_world.Lines(), l => l.At > At(6));
        Assert.Equal((IdOf("gitlab", 7), 14, everyShard ? 2 : 1), (line.Id, line.Results.Length, line.Shards));
        foreach (var history in new[] { one, merged }.Select(report => _world.History("gate", report).History))
        {
            Assert.StartsWith("history: 1 broke", history, StringComparison.Ordinal);
            Assert.Contains("(against 6 earlier runs", history, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// A merge with one shard's own report gone is still a merge of the other. A call is one run's alone, however little its test took, and a
    /// duration known to the microsecond as good as that. Three in whole milliseconds say a little too little, and that the two began and
    /// ended together says the rest.
    /// </summary>
    [Theory]
    [InlineData("a call")]
    [InlineData("a duration")]
    [InlineData("when it ran")]
    public void A_merge_without_one_of_its_shards_is_known_by_what_the_other_has(string by)
    {
        Ran[] ran = by switch
        {
            "a call" => [new("A", Ms: 0, Calls: "GET /menu Menu")],
            "a duration" => [new("A", Ms: 41.2831)],
            _ => [new("A", Ms: 157), new("B", Ms: 37), new("C", Ms: 87)]
        };
        var one = _world.Run("gitlab", 7, "all/one", ran, second: 9);
        var gone = by == "when it ran" ? _world.Run("gitlab", 7, "gone", [new Ran("D", Ms: 0)], second: 5, lasts: 10) : _world.Run("gitlab", 7, "gone", [new Ran("D", Ms: 0)], second: 1);
        var merged = _world.Merge(_ => null, "merged", one, gone).Data;

        var said = Import(_world.In("all"), merged);

        Assert.True(said.Exit == 0, said.ToString());
        Assert.Single(said.Lines("left out"));
        Assert.Equal((ran.Length + 1, 1), (Assert.Single(_world.Lines()).Results.Length, _world.Lines()[0].Shards));
    }

    /// <summary>Two runs days apart can take the same whole milliseconds in every test. A part of a run ran while it did.</summary>
    [Fact]
    public void An_older_run_that_took_as_long_as_a_later_one_is_no_part_of_it()
    {
        foreach (var run in new[] { 6, 7 })
            AsAnOlderLibraryWroteIt(_world.Copy(_world.Run("local", run, $"run{run}", [new Ran("A"), new Ran("B"), new Ran("C"), new Ran("D")]), $"all/run{run}"));

        var said = Import(_world.In("all"));

        Assert.True(said.Exit == 0, said.ToString());
        Assert.Equal([At(6), At(7)], _world.Lines().Select(l => l.At.UtcDateTime));
    }

    /// <summary>A merge says its run where one of its shards did, and the shard that did not, its fragment gone, is of that run too.</summary>
    [Fact]
    public void An_older_shard_is_the_run_of_the_merge_beside_it()
    {
        var one = _world.Run("gitlab", 7, "one", [Place], second: 1);
        var two = _world.Run("gitlab", 7, "two", [Refund.Fails()], second: 9);
        AsAnOlderLibraryWroteIt(two);
        var merged = _world.Merge(_ => null, "merged", one, two).Data;
        Assert.Equal([IdOf("gitlab", 7)], RunIdsIn(merged));

        var said = Import(merged, _world.Copy(two, "alone"));

        Assert.True(said.Exit == 0, said.ToString());
        Assert.Single(said.Lines("left out"));
        Assert.Equal((IdOf("gitlab", 7), 2), (Assert.Single(_world.Lines()).Id, _world.Lines()[0].Results.Length));
    }

    /// <summary>Off CI each shard is a run of its own, and what an earlier Kronikol merged of them says none of their ids.</summary>
    [Fact]
    public void An_older_merge_of_several_runs_is_known_by_the_reports_beside_it()
    {
        var one = _world.Run("local", 7, "all/one", [Place.Fails(), new Ran("A", Ms: 51.5)], second: 1);
        var two = _world.Run("local", 7, "all/two", [Refund], second: 9);
        AsAnOlderLibraryWroteIt(one);
        AsAnOlderLibraryWroteIt(two);
        var merged = _world.Merge(_ => null, "merged", one, two).Data;

        var said = Import(_world.In("all"), merged);

        Assert.True(said.Exit == 0, said.ToString());
        Assert.Equal([IdOf("local", 7, second: 1), IdOf("local", 7, second: 9)], _world.Ids());
        Assert.Contains($"not imported  {merged}: a merge of 2 runs ({IdOf("local", 7, second: 1)}, {IdOf("local", 7, second: 9)})", said.Out, StringComparison.Ordinal);
    }

    /// <summary>The attempts of one GitHub run have CI variables that differ in the attempt alone, and an earlier Kronikol's merge of two says one of them.</summary>
    [Fact]
    public void An_older_merge_of_two_attempts_is_neither_of_them()
    {
        var one = _world.Run("gh", 7, "all/one", [Place.Fails(), Refund], second: 1);
        var two = _world.Run("gh", 7, "all/two", [new Ran("Menu", Calls: "GET /menu Menu")], attempt: 2, second: 40);
        AsAnOlderLibraryWroteIt(one);
        AsAnOlderLibraryWroteIt(two);
        var root = JsonNode.Parse(ReportFile.Read(_world.Merge(_ => null, "merged", one, two).Data))!.AsObject();
        root.Remove("runIds");
        var merged = Path.Combine(Directory.CreateDirectory(_world.In("older")).FullName, "TestRunReport.json");
        File.WriteAllText(merged, root.ToJsonString());

        var said = Import(_world.In("all"), merged);

        Assert.True(said.Exit == 0, said.ToString());
        Assert.Contains($"not imported  {merged}: a merge of 2 runs (gh:9007:1, gh:9007:2)", said.Out, StringComparison.Ordinal);
        Assert.Equal([("gh:9007:1", 2), ("gh:9007:2", 1)], _world.Lines().Select(l => (l.Id, l.Results.Length)));
    }

    /// <summary>Three shards and two merges of two of them each: what one merge has in common with the other is still its shard's.</summary>
    [Fact]
    public void Two_merges_that_share_a_shard_are_both_their_shards()
    {
        var one = _world.Run("gitlab", 7, "all/one", [Place.Fails()], second: 1);
        var two = _world.Run("gitlab", 7, "all/two", [Refund, new Ran("Menu", Calls: "GET /menu Menu")], second: 5);
        var three = _world.Run("gitlab", 7, "all/three", [new Ran("Track", Calls: "GET /orders/1 Orders"), new Ran("List", Calls: "GET /orders Orders")], second: 9);
        Record(_world.In("all"));
        var recorded = _world.RunLines();
        EmptyLedger();

        var said = Import(_world.In("all"), _world.Merge(_ => null, "first", one, two).Data, _world.Merge(_ => null, "second", one, three).Data);

        Assert.True(said.Exit == 0, said.ToString());
        Assert.Equal(2, said.Lines("left out").Length);
        Assert.Equal(recorded, _world.RunLines());
    }

    /// <summary>The ledger holds it under the id its CI variables give, where its data file was imported, and under its <c>HistoryRunId</c>.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_run_under_the_id_its_ci_gives_and_under_its_own_is_one_run(bool olderLibrary)
    {
        for (var run = 1; run <= 6; run++)
            _world.Recorded("gh-custom", run, [.. Steady(), Place]);
        var reports = _world.Run("gh-custom", 7, "run7", [.. Steady(), Place.Fails()]);
        if (olderLibrary) AsAnOlderLibraryWroteIt(reports);
        var alone = _world.Copy(reports, "alone");
        // What an import by a tool that does not read the key adds, or this one's of a report without it.
        var fragment = HistoryFragment.Parse(File.ReadAllText(Path.Combine(reports, HistoryFormat.FragmentFileName)));
        HistoryLedgerWriter.Append(_world.Ledger, fragment.Roster, fragment.Run with { Id = IdOf("gh", 7), Partial = false }, "5.35.2", shapes: fragment.Shapes);

        foreach (var recorded in new[] { false, true })
        {
            if (recorded) Record(reports);
            foreach (var report in new[] { reports, alone })
                Assert.Contains("1 broke (against 6 earlier runs", _world.History("gate", report).History, StringComparison.Ordinal);
        }
    }

    /// <summary>What a run is compared with is no run of the folder's, as for a record.</summary>
    [Fact]
    public void An_import_leaves_the_baseline_alone()
    {
        var baseline = _world.Run("gitlab", 6, "main", [Place.Fails(), Refund]);
        var reports = _world.Run("gitlab", 7, "reports", [Place, Refund]);
        _world.Copy(baseline, "reports/baseline");

        Assert.Equal(0, Import(reports, "--run-id", "release:7").Exit);
        Assert.Equal(("release:7", "PP"), (Assert.Single(_world.Lines()).Id, _world.Lines()[0].Results));

        EmptyLedger();
        Assert.Equal(0, Import(reports).Exit);
        Assert.Equal([IdOf("gitlab", 7)], _world.Ids());
    }

    /// <summary>A pipeline's shards numbered from 1, below a folder called runs: a rotation numbers the second run of an id 2, and none 1.</summary>
    [Fact]
    public void Shards_numbered_below_a_folder_called_runs_are_shards()
    {
        void Run(string folder, Ran[] ran, int second) => _world.Run("gitlab", 7, folder, ran, second: second, configure: o => o.HistoryRunId = "9007");
        Run("art/runs/9007-1", [Place.Fails(), Refund], 1);
        Run("art/runs/9007-2", [Place, Refund], 9);
        Run("art/runs/9007-3", [Place, Refund], 17);

        ImportsAsItRecords(_world.In("art"));

        Assert.Equal(("9007", 6, "------", 3), (Assert.Single(_world.Lines()).Id, _world.Lines()[0].Results.Length, _world.Lines()[0].Attempts, _world.Lines()[0].Shards));
    }

    /// <summary>Below the report of its own run a folder is an earlier attempt of it, whatever somebody called it.</summary>
    [Fact]
    public void A_folder_below_the_report_of_its_run_is_an_attempt_whatever_it_is_called()
    {
        _world.Run("gitlab", 7, "art", [Place, Refund], second: 31);
        _world.Run("gitlab", 7, "art/runs/first-try", [Place.Fails(), Refund], second: 1);

        ImportsAsItRecords(_world.In("art"));

        Assert.Equal(("PP", "2-", 1), (Assert.Single(_world.Lines()).Results, _world.Lines()[0].Attempts, _world.Lines()[0].Shards));
    }

    /// <summary>A given id names every report that no rotation kept, wherever the folder is that they lie in.</summary>
    [Fact]
    public void A_given_id_takes_the_legs_of_a_folder_called_runs()
    {
        _world.Run("local", 7, "art/runs/linux", [Place.Fails(), Refund], second: 1);
        _world.Run("local", 7, "art/runs/windows", [Place, Refund], second: 9);

        var said = Import(_world.In("art"), "--run-id", "build:77");

        Assert.True(said.Exit == 0, said.ToString());
        Assert.Equal((4, 1, 2), (Assert.Single(_world.Lines()).Results.Length, _world.Lines()[0].Results.Count(r => r == HistoryFormat.Failed), _world.Lines()[0].Shards));
        Assert.DoesNotContain("left alone", said.Out, StringComparison.Ordinal);
    }

    /// <summary>What a leg below a folder called runs kept of its first attempt is that leg's, by record and import alike.</summary>
    [Fact]
    public void A_leg_below_a_folder_called_runs_keeps_its_own_attempts()
    {
        _world.Run("gitlab", 7, "art/runs/linux", [Place.Fails(), Refund], second: 1, configure: KeepsRuns);
        _world.Run("gitlab", 7, "art/runs/linux", [Place], second: 31, configure: KeepsRuns);
        _world.Run("gitlab", 7, "art/runs/windows", [Place, Refund], second: 9, configure: KeepsRuns);

        ImportsAsItRecords(_world.In("art"));

        var line = Assert.Single(_world.Lines());
        Assert.Equal((4, 0, 2, 1), (line.Results.Length, line.Results.Count(r => r == HistoryFormat.Failed), line.Shards, line.Attempts.Count(a => a == '2')));
    }

    /// <summary>A leg of another run below a report's own runs is left alone by a record, with what the leg kept, and said. An import takes every run it finds.</summary>
    [Fact]
    public void A_leg_below_another_runs_report_is_no_run_to_a_record_and_one_to_an_import()
    {
        _world.Run("gitlab", 8, "art", [Place, Refund]);
        _world.Run("gitlab", 7, "art/runs/linux", [Place.Fails(), Refund], second: 1, configure: KeepsRuns);
        _world.Run("gitlab", 7, "art/runs/linux", [Place], second: 31, configure: KeepsRuns);

        var recorded = _world.History("record", _world.In("art"));

        Assert.True(recorded.Exit == 0, recorded.ToString());
        Assert.Contains("2 retained fragment(s) of other runs left alone (under runs/)", recorded.Out, StringComparison.Ordinal);
        Assert.Equal([IdOf("gitlab", 8)], _world.Ids());

        EmptyLedger();
        Assert.Equal(0, Import(_world.In("art")).Exit);
        Assert.Equal([(IdOf("gitlab", 7), "PP", "2-"), (IdOf("gitlab", 8), "PP", "--")], _world.Lines().Select(l => (l.Id, l.Results, l.Attempts)));
    }

    [Fact]
    public void A_report_with_no_scenario_does_not_stop_an_import()
    {
        _world.Run("gitlab", 1, "all/one", [Place]);
        _world.Run("gitlab", 2, "all/two", [Refund], configure: o => o.CompressTestRunReport = false);
        var empty = JsonNode.Parse(File.ReadAllText(DataFileOf(_world.In("all/two"))))!.AsObject();
        empty["features"] = new JsonArray();
        empty["runIds"] = new JsonArray(IdOf("gitlab", 3));
        empty["endTime"] = "2026-12-03T10:00:00Z";
        Directory.CreateDirectory(_world.In("all/three"));
        File.WriteAllText(_world.In("all/three", "TestRunReport.json"), empty.ToJsonString());

        var said = Import(_world.In("all"));

        Assert.True(said.Exit == 0, said.ToString());
        Assert.Equal([IdOf("gitlab", 1), IdOf("gitlab", 2), IdOf("gitlab", 3)], _world.Ids());
    }

    /// <summary>A report from before the ledger began is recorded into it: its line is the last one, and the runs in front of it still ran after it.</summary>
    [Fact]
    public void An_old_report_reads_the_same_once_it_is_in_a_ledger_that_began_later()
    {
        for (var run = 5; run <= 7; run++)
            _world.Recorded("gh", run, [.. Steady(), Place.Fails()]);
        var old = _world.Run("gh", 1, "old", [.. Steady(), Place.Fails()]);

        var before = _world.History(Env("gh", 1), "gate", old);
        Record(old);
        var after = _world.History(Env("gh", 1), "gate", old);

        Assert.Contains("reads as a first run", before.Out, StringComparison.Ordinal);
        Assert.Equal(before, after);
        Assert.Equal(1, after.Exit);
    }

    /// <summary>A merge of two attempts is refused for the reports of them. One shard of it is not among those, and nothing else has its failure.</summary>
    [Fact]
    public void A_refused_merge_that_alone_holds_a_shard_is_no_success()
    {
        var one = _world.Run("gh", 7, "all/one", [Place], second: 1);
        var two = _world.Run("gh", 7, "all/two", [new Ran("Menu")], attempt: 2, second: 40);
        var lost = _world.Run("gh", 7, "lost", [Refund.Fails()], second: 5);
        var merged = _world.Merge(_ => null, "merged", one, two, lost).Data;

        var without = Import(_world.In("all"), merged);
        Assert.True(without.Exit == 1, without.ToString());
        Assert.Contains("1 scenario of it is in no line of those runs: Refund order", without.Out, StringComparison.Ordinal);

        EmptyLedger();
        var with = Import(_world.In("all"), merged, lost);
        Assert.True(with.Exit == 0, with.ToString());
    }

    /// <summary>
    /// A title can change while its scenario's id does not, and a scenario of a ledger's smaller lines is called what its newest run calls it.
    /// The scenarios of a merge have the ids they have in the runs, but for those of a merge of two suites from before #152, which said of
    /// neither which scenarios are its own.
    /// </summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void A_folder_with_a_merge_is_imported_again_after_a_title_in_it_changed(bool twoSuites, bool olderMerge)
    {
        var place = new Ran("Place an Order") { Key = "place" };
        var one = _world.Run("local", 7, "all/one", [place, Refund], second: 1);
        var two = _world.Run("local", 7, "all/two", [new Ran("List"), new Ran("Cancel")], second: 9, configure: options => options.SuiteName = twoSuites ? "Shop.Other" : options.SuiteName);
        var merged = _world.Merge(_ => null, "all/merged", one, two).Data;
        if (olderMerge) merged = AsMergedBeforeAFeatureNamedItsSuite(merged);
        Record(one, two);
        var first = Import(_world.In("all"));
        Assert.True(first.Exit == 0, first.ToString());
        // Refused as one line of either: a merge of one suite's two runs, and one that does not say whose its runs are.
        Assert.True(first.Out.Contains($"not imported  {merged}: a merge of 2 runs (", StringComparison.Ordinal) == (!twoSuites || olderMerge), first.ToString());

        Record(_world.Run("local", 8, "later", [place with { Name = "Place an order" }, Refund, new Ran("Export")]));
        var ledger = HistoryLedgerReader.Read(_world.Ledger, 0).Ledger!;
        Assert.All(ledger.Runs(RunIdentityWorld.Suite).Where(run => ledger.Roster(run.RosterHash)!.Count > 2 || !twoSuites), run => Assert.DoesNotContain("Place an Order", ledger.Roster(run.RosterHash)!.Names));

        var again = Import(_world.In("all"));
        Assert.True(again.Exit == 0, again.ToString());
        Assert.DoesNotContain("in no line of those runs", again.Out, StringComparison.Ordinal);
    }

    /// <summary>What a scenario's id is made of is read from the merge again, and a file that cannot be read that way is judged by its names alone.</summary>
    [Fact]
    public void A_merge_that_cannot_be_read_again_does_not_end_the_import()
    {
        var place = new Ran("Place an Order") { Key = "place" };
        var one = _world.Run("local", 7, "one", [place, Refund], second: 1);
        var two = _world.Run("local", 7, "two", [new Ran("List"), new Ran("Cancel")], second: 9, configure: options => options.SuiteName = "Shop.Other");
        var merged = AsMergedBeforeAFeatureNamedItsSuite(_world.Merge(_ => null, "merged", one, two).Data, "mergeableFormatVersion", "componentRelationships");
        Record(one, two);
        Record(_world.Run("local", 8, "later", [place with { Name = "Place an order" }, Refund]));

        var said = Import(merged);

        Assert.True(said.Exit == 1, said.ToString());
        Assert.Contains("1 scenario of it is in no line of those runs: Place an Order", said.Out, StringComparison.Ordinal);
    }

    /// <summary>Two attempts in one record go in as they ran, whatever their folders are called.</summary>
    [Fact]
    public void Runs_recorded_together_go_in_in_the_order_they_ended()
    {
        _world.Run("gh", 7, "art/job-try-1", [Place.Fails(), Refund], second: 1);
        _world.Run("gh", 7, "art/job-again", [Place, Refund], attempt: 2, second: 40);

        Record(_world.In("art"));

        Assert.Equal(["gh:9007:1", "gh:9007:2"], _world.Ids());
    }

    /// <summary>The attempts of a run are in the order of their numbers, whichever a ledger got first.</summary>
    [Fact]
    public void The_newest_attempt_is_the_one_with_the_highest_number()
    {
        _world.Recorded("gh", 6, [Place, Refund, new Ran("Menu")]);
        _world.Recorded("gh", 7, [Place.Fails(), new Ran("Menu", Failed: true), Refund], attempt: 2, second: 20);
        _world.Recorded("gh", 7, [Place.Fails(), new Ran("Menu", Failed: true), Refund.Fails()], attempt: 1, second: 1);
        var third = _world.Run("gh", 7, "third", [Place], attempt: 3, second: 40);

        var said = _world.Query(Env("gh", 7, 3), "history", third).Out;

        Assert.Contains("1 scenario outside this partial run was failing when it last ran (gh:9007:2)", said, StringComparison.Ordinal);
    }

    /// <summary>The digest of a pull request's run reads it as the run did, against the branch the pull request targets.</summary>
    [Fact]
    public void The_failures_of_a_pull_request_are_read_against_its_target()
    {
        for (var run = 1; run <= 3; run++)
            _world.Recorded("gh", run, [Place]);
        Func<string, string?> pullRequest = name => name switch
        {
            "GITHUB_REF_NAME" => "5/merge",
            "GITHUB_BASE_REF" => "main",
            "GITHUB_EVENT_NAME" => "pull_request",
            _ => Env("gh", 4)(name)
        };
        var reports = _world.Run("gh", 4, "pr", [Place.Fails()], more: pullRequest);

        Assert.Contains("history: broke — passed in gh:9003:1", _world.Query(pullRequest, "failures", reports).Out, StringComparison.Ordinal);
    }
}
