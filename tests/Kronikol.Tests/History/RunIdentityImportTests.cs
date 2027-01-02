using System.Runtime.CompilerServices;
using Kronikol.History;
using Kronikol.Reports;
using static Kronikol.Tests.History.RunIdentityWorld;

namespace Kronikol.Tests.History;

/// <summary>
/// <c>kronikol history import</c> makes runs of reports as <c>kronikol history record</c> makes them of fragments (#230,
/// plans/RUN_IDENTITY_PLAN.md 5.5): the shards of one run are one line, a run kept under <c>runs/</c> with the id of the one on top is
/// an earlier attempt of it, and a run the ledger holds already is a duplicate under whatever id it holds it. Until 5.35.2 each
/// report was a run of its own: a run recorded under a host's id went in a second time under another, a second shard with a CI id was
/// called a duplicate of the first, and of a retry that passed it kept the failure.
/// </summary>
[Collection("DiagramsFetcher")]
public class RunIdentityImportTests : IDisposable
{
    private readonly RunIdentityWorld _world = new();

    public void Dispose()
    {
        _world.Dispose();
        GC.SuppressFinalize(this);
    }

    public static TheoryData<string, bool> EveryKindAndLibrary => RunIdentityTests.EveryKindAndLibrary;

    private static readonly Ran Place = RunIdentityReadings.Place;
    private static readonly Ran Refund = RunIdentityReadings.Refund;

    private static Ran[] ShardOne => [.. Steady("One", 6), Place.Fails()];
    private static Ran[] ShardTwo => [.. Steady("Two", 6), Refund];

    private static void KeepsRuns(ReportConfigurationOptions options) => options.KeepRuns = 5;

    private (string One, string Two) Shards(string kind, string folder = "run7") =>
        (_world.Run(kind, 7, folder + "/one", ShardOne, second: 1), _world.Run(kind, 7, folder + "/two", ShardTwo, second: 9));

    private Said Import(params string[] args) => _world.History(["import", .. args]);

    private static void WithoutFragments(string folder)
    {
        foreach (var file in Directory.EnumerateFiles(folder, HistoryFormat.FragmentFileName, SearchOption.AllDirectories).ToArray())
            File.Delete(file);
    }

    // ─── One run, one line ─────────────────────────────────────

    [Theory]
    [InlineData("gh", false)]
    [InlineData("gh", true)]
    [InlineData("ado", true)]
    [InlineData("gitlab", false)]
    public void Shards_reports_imported_together_are_one_run(string kind, bool olderLibrary)
    {
        var (one, two) = Shards(kind);
        if (olderLibrary) { AsAnOlderLibraryWroteIt(one); AsAnOlderLibraryWroteIt(two); }
        _world.Copy(one, "copies/one");
        _world.Copy(two, "copies/two");

        var said = Import(_world.In("copies"));

        Assert.True(said.Exit == 0, said.ToString());
        var line = Assert.Single(_world.Lines());
        Assert.Equal((IdOf(kind, 7), 2, 14, 1), (line.Id, line.Shards, line.Results.Length, line.Results.Count(r => r == HistoryFormat.Failed)));
        Assert.Contains($"imported   {IdOf(kind, 7)}  {Suite}  14 scenarios from 2 shards  2026-12-07T10:00:09Z", said.Out, StringComparison.Ordinal);
        Assert.Contains("1 run(s) imported, 0 already there, 0 failed", said.Out, StringComparison.Ordinal);
    }

    public static TheoryData<string> Folders =>
        ["one run", "one run of an older Kronikol", "two shards", "a retry that passes", "a retry that fails again the same way", "a retry of the failed test alone", "two shards, one of them retried",
         "a retry on a clock that was set back", "three attempts",
         "two shards templated by rules the ledger's runs were not"];

    /// <summary>Makes one run in the folder, in one of the shapes a run leaves there.</summary>
    private string Make(string what)
    {
        const string kind = "gitlab";
        var folder = _world.In("reports");
        void At(string where, Ran[] ran, int second, Action<ReportConfigurationOptions>? configure = null) => _world.Run(kind, 7, where, ran, second: second, configure: configure ?? KeepsRuns);
        switch (what)
        {
            case "one run":
                At("reports", ShardOne, 1);
                break;
            case "one run of an older Kronikol":
                // Before 5.17.0 a fragment named the Kronikol that wrote it, and its run's line did not.
                At("reports", ShardOne, 1);
                var path = Path.Combine(folder, HistoryFormat.FragmentFileName);
                var fragment = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!.AsObject();
                fragment["generator"] = "5.9.1";
                Assert.True(fragment["run"]!.AsObject().Remove("generator"));
                File.WriteAllText(path, fragment.ToJsonString());
                break;
            case "two shards":
                Shards(kind, "reports");
                break;
            case "a retry that passes":
                At("reports", ShardOne, 1);
                At("reports", [.. Steady("One", 6), Place], 30);
                break;
            case "a retry that fails again the same way":
                At("reports", ShardOne, 1);
                At("reports", ShardOne, 30);
                break;
            case "a retry on a clock that was set back":
                At("reports", ShardOne, 30);
                At("reports", [.. Steady("One", 6), Place], 1);
                break;
            case "three attempts":
                At("reports", ShardOne, 1);
                At("reports", [Place.Fails()], 30);
                At("reports", [Place], 50);
                break;
            case "a retry of the failed test alone":
                At("reports", ShardOne, 1);
                At("reports", [Place], 30);
                break;
            case "two shards, one of them retried":
                At("reports/one", ShardOne, 1);
                At("reports/one", [Place], 30);
                At("reports/two", ShardTwo, 9);
                break;
            case "two shards templated by rules the ledger's runs were not":
                // The runs before were recorded under other rules, which a run that never saw the ledger could not bridge: its raw
                // calls are in its fragment for whoever adds its line (#192 R1).
                for (var run = 1; run <= 3; run++)
                {
                    _world.Run(kind, run, "earlier/" + run, [.. ShardOne, .. ShardTwo], configure: o => o.HistoryShapeTemplates = [new("(?<=/menu).*", "")]);
                    Assert.Equal(0, _world.History("record", _world.In("earlier/" + run)).Exit);
                }
                Action<ReportConfigurationOptions> unseen = o =>
                {
                    o.HistoryFilePath = _world.In("elsewhere", "history.jsonl");
                    o.HistoryShapeTemplates = [new("(?<=/orders).*", "{order}")];
                };
                At("reports/one", ShardOne, 1, unseen);
                At("reports/two", ShardTwo, 9, unseen);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(what), what, null);
        }
        return folder;
    }

    /// <summary>
    /// The whole line, to the byte: its results and attempts, how many shards, what it calls and what it is bridged to. From the data
    /// files alone it has the results and the tries, and no calls to compare.
    /// </summary>
    [Theory]
    [MemberData(nameof(Folders))]
    public void An_import_of_a_folder_writes_the_line_a_record_of_it_does(string what)
    {
        var folder = Make(what);
        var before = File.Exists(_world.Ledger) ? File.ReadAllText(_world.Ledger) : null;
        void StartOver()
        {
            if (before is null) File.Delete(_world.Ledger);
            else File.WriteAllText(_world.Ledger, before);
        }
        Assert.Equal(0, _world.History("record", folder).Exit);
        var (recordedLines, recorded) = (_world.RunLines(), _world.Lines()[^1]);

        StartOver();
        var said = Import(folder);
        Assert.True(said.Exit == 0, said.ToString());
        Assert.Equal(recordedLines, _world.RunLines());
        if (what.Contains("retr", StringComparison.Ordinal) || what == "three attempts")
            Assert.Contains(what == "three attempts" ? ", 3 attempts" : ", 2 attempts", said.Out, StringComparison.Ordinal);

        StartOver();
        WithoutFragments(folder);
        Assert.Equal(0, Import(folder).Exit);
        var line = _world.Lines()[^1];
        Assert.Equal((recorded.Id, recorded.Results, recorded.Attempts, recorded.Shards, recorded.RosterHash, recorded.Partial, recorded.At),
            (line.Id, line.Results, line.Attempts, line.Shards, line.RosterHash, line.Partial, line.At));
    }

    /// <summary>What a back-fill is for: a kept run of another id is a run of its own, the older first.</summary>
    [Fact]
    public void A_kept_run_of_another_id_is_a_run_of_its_own()
    {
        _world.Run("gitlab", 6, "reports", ShardOne, configure: KeepsRuns);
        _world.Run("gitlab", 7, "reports", ShardOne, configure: KeepsRuns);

        var said = Import(_world.In("reports"));

        Assert.True(said.Exit == 0, said.ToString());
        Assert.Equal([IdOf("gitlab", 6), IdOf("gitlab", 7)], _world.Ids());
        Assert.All(_world.Lines(), line => Assert.DoesNotContain('2', line.Attempts));
    }

    /// <summary>A copy a failed rotation left is the run on top a second time, and no attempt of it, as a record reads it.</summary>
    [Fact]
    public void A_rotation_left_unfinished_is_left_alone_and_said()
    {
        var reports = _world.Run("gitlab", 7, "reports", ShardOne);
        var staged = Directory.CreateDirectory(Path.Combine(reports, "runs", ReportFolders.IncomingPrefix + "gitlab_9007_1")).FullName;
        foreach (var file in new[] { DataFileOf(reports), Path.Combine(reports, HistoryFormat.FragmentFileName) })
            File.Copy(file, Path.Combine(staged, Path.GetFileName(file)));

        var said = Import(reports);

        Assert.True(said.Exit == 0, said.ToString());
        Assert.DoesNotContain('2', Assert.Single(_world.Lines()).Attempts);
        Assert.Contains("1 report(s) of an unfinished rotation left alone", said.Out, StringComparison.Ordinal);
    }

    // ─── A merged report beside its shards ─────────────────────

    /// <summary>What goes is the merge, whether the shards have their fragments or not: they have the calls, or no less than it has.</summary>
    [Fact]
    public void A_merged_report_beside_its_shards_adds_nothing_and_is_said()
    {
        var (one, two) = Shards("gitlab", "all");
        var merged = _world.Merge(_ => null, "all/merged", one, two).Data;
        foreach (var dataFilesAlone in new[] { false, true })
        {
            if (dataFilesAlone) WithoutFragments(_world.In("all"));
            if (File.Exists(_world.Ledger)) File.Delete(_world.Ledger);
            Assert.Equal(0, Import(one, two).Exit);
            var without = _world.RunLines();
            File.Delete(_world.Ledger);

            var said = Import(_world.In("all"));

            Assert.True(said.Exit == 0, said.ToString());
            Assert.Equal(without, _world.RunLines());
            Assert.Equal([$"left out   {merged}: its 14 scenarios are in the other reports of {IdOf("gitlab", 7)}"], said.Lines("left out"));
        }
    }

    [Fact]
    public void A_merged_report_that_has_more_than_the_shards_beside_it_is_the_run()
    {
        var (one, two) = Shards("gitlab");
        var merged = _world.Merge(_ => null, "merged", one, two).Data;
        foreach (var beside in new[] { one, _world.Copy(one, "copy") })
        {
            if (File.Exists(_world.Ledger)) File.Delete(_world.Ledger);

            var said = Import(merged, beside);

            Assert.True(said.Exit == 0, said.ToString());
            var line = Assert.Single(_world.Lines());
            Assert.Equal((14, 1), (line.Results.Length, line.Shards));
            Assert.Equal([$"left out   {DataFileOf(beside)}: its 7 scenarios are in the other reports of {IdOf("gitlab", 7)}"], said.Lines("left out"));
        }
    }

    /// <summary>A copy of a run's report is the run once more, and what it kept of its first attempt is not lost with it.</summary>
    [Fact]
    public void A_copy_of_a_report_leaves_its_attempts_where_they_were()
    {
        _world.Run("gitlab", 7, "a/reports", ShardOne, second: 1, configure: KeepsRuns);
        var reports = _world.Run("gitlab", 7, "a/reports", [.. Steady("One", 6), Place], second: 30, configure: KeepsRuns);
        var merged = _world.Merge(_ => null, "merged", reports, _world.Run("gitlab", 7, "two", ShardTwo, second: 9)).Data;

        // Beside a copy of the second attempt, and beside a merge of it with a shard that is not there.
        foreach (var (beside, scenarios) in new[] { (_world.Copy(reports, "z/copy"), 7), (_world.Copy(reports, "A/copy"), 7), (merged, 14) })
        {
            if (File.Exists(_world.Ledger)) File.Delete(_world.Ledger);

            var said = Import(reports, beside);

            Assert.True(said.Exit == 0, said.ToString());
            var line = Assert.Single(_world.Lines());
            // The one that failed first took two tries. The six that passed both times took one: until 5.47.1 each of them read as a pass on a retry (#231).
            Assert.Equal((scenarios, new string('P', scenarios), 1), (line.Results.Length, line.Results, line.Attempts.Count(a => a == '2')));
            Assert.Single(said.Lines("left out"));
        }
    }

    /// <summary>A merge written beside the run's own report is a second report on top, and the kept attempts are the run's, not the merge's.</summary>
    [Fact]
    public void A_merge_in_its_runs_own_folder_takes_no_attempt_from_it()
    {
        _world.Run("gitlab", 7, "reports", ShardOne, second: 1, configure: KeepsRuns);
        var reports = _world.Run("gitlab", 7, "reports", [Place], second: 30, configure: KeepsRuns);
        Assert.Equal(0, _world.History("record", reports).Exit);
        var recorded = _world.RunLines();
        File.Delete(_world.Ledger);
        var merged = Path.Combine(reports, "Combined.krkl");
        File.Copy(_world.Merge(_ => null, "merged", reports).Data, merged);

        var said = Import(reports);

        Assert.True(said.Exit == 0, said.ToString());
        Assert.Equal(recorded, _world.RunLines());
        // It holds the run, what the first attempt alone ran included (#231), and so nothing the two attempts do not.
        Assert.Equal([$"left out   {merged}: its 7 scenarios are in the other reports of {IdOf("gitlab", 7)}"], said.Lines("left out"));
    }

    /// <summary>The legs of a matrix run the same tests: neither is a copy of the other, though every result is the same.</summary>
    [Fact]
    public void Two_legs_of_a_matrix_are_two_shards()
    {
        Ran[] Leg(double faster) => [.. ShardTwo.Select(r => r with { Ms = r.Ms - faster })];
        _world.Run("gitlab", 7, "legs/linux", Leg(0), second: 1);
        _world.Run("gitlab", 7, "legs/windows", Leg(1.5), second: 9);
        WithoutFragments(_world.In("legs"));

        var said = Import(_world.In("legs"));

        Assert.Empty(said.Lines("left out"));
        Assert.Equal((14, 2), (Assert.Single(_world.Lines()).Results.Length, _world.Lines()[0].Shards));
    }

    /// <summary>
    /// One leg runs a part of what another does. A merge has its shards' durations as they are, and ran when they did: this one took
    /// its own time, or the same time and ran later.
    /// </summary>
    [Theory]
    [InlineData(1, 1.5)]
    [InlineData(9, 0)]
    public void A_leg_that_runs_a_part_of_anothers_tests_is_a_shard(int second, double slower)
    {
        _world.Run("gitlab", 7, "legs/linux", ShardTwo, second: 1);
        _world.Run("gitlab", 7, "legs/smoke", [Refund with { Ms = Refund.Ms + slower }], second: second);

        var said = Import(_world.In("legs"));

        Assert.Empty(said.Lines("left out"));
        Assert.Equal((8, 2), (Assert.Single(_world.Lines()).Results.Length, _world.Lines()[0].Shards));
    }

    /// <summary>A folder kept for months: an older Kronikol's run of one test, as quick as it is in a later run of them all.</summary>
    [Fact]
    public void A_run_of_one_quick_test_is_no_part_of_a_later_run()
    {
        AsAnOlderLibraryWroteIt(_world.Run("local", 3, "kept/three", [Refund with { Ms = 0 }]));
        WithoutFragments(_world.In("kept"));
        _world.Run("local", 7, "kept/seven", [.. ShardOne, Refund with { Ms = 0 }]);

        var said = Import(_world.In("kept"));

        Assert.Empty(said.Lines("left out"));
        Assert.Equal([(At(3), 1), (At(7), 8)], _world.Lines().Select(l => (l.At.UtcDateTime, l.Results.Length)));
    }

    [Fact]
    public void One_report_named_twice_is_one_report()
    {
        var reports = _world.Run("gitlab", 7, "reports", ShardOne);

        var said = Import(reports, DataFileOf(reports));

        Assert.True(said.Exit == 0, said.ToString());
        Assert.Equal(7, Assert.Single(_world.Lines()).Results.Length);
        Assert.DoesNotContain("left out", said.Out, StringComparison.Ordinal);
    }

    // ─── A run the ledger holds ────────────────────────────────

    [Theory]
    [MemberData(nameof(EveryKindAndLibrary))]
    public void A_recorded_run_is_a_duplicate_under_the_id_the_ledger_holds_it_under(string kind, bool olderLibrary)
    {
        var (dataFile, merge, ids, ledgerChanged) = RunIdentityReadings.Of(kind, olderLibrary).Import;

        foreach (var said in new[] { dataFile, merge })
        {
            Assert.True(said.Exit == 0, said.ToString());
            Assert.Contains($"duplicate  {IdOf(kind, 7)}  ", said.Out, StringComparison.Ordinal);
        }
        Assert.Equal(IdOf(kind, 7), ids[^1]);
        Assert.Equal(7, ids.Length);
        Assert.False(ledgerChanged);
    }

    [Theory]
    [MemberData(nameof(EveryKindAndLibrary))]
    public void A_run_id_that_is_given_is_the_lines_whatever_the_report_says_and_the_ledger_holds(string kind, bool olderLibrary)
    {
        var (said, ids) = RunIdentityReadings.Of(kind, olderLibrary).ImportUnderAGivenId;

        Assert.True(said.Exit == 0, said.ToString());
        Assert.Equal([IdOf(kind, 7), RunIdentityReadings.GivenId], ids[^2..]);
    }

    /// <summary>
    /// One project built for two frameworks is two runs of a suite, and their hosts can end in one second with the same results.
    /// Each says its own id, or has its fragment, so neither is taken for the other.
    /// </summary>
    [Fact]
    public void Two_frameworks_runs_that_ended_in_one_second_both_go_in()
    {
        string[] frameworks = ["net10.0", "net8.0"];
        foreach (var framework in frameworks)
            _world.Run("local", 7, "all/" + framework, ShardOne, configure: o => o.HistoryRunId = "build:77:" + framework);
        void BothGoIn()
        {
            var said = Import(_world.In("all"));
            Assert.True(said.Exit == 0, said.ToString());
            Assert.Equal(["build:77:net10.0", "build:77:net8.0"], _world.Ids().Order(StringComparer.Ordinal));
            File.Delete(_world.Ledger);
            // And one after the other, the first in the ledger when the second comes.
            foreach (var framework in frameworks)
                Assert.Contains($"imported   build:77:{framework}  ", Import(_world.In("all", framework)).Out, StringComparison.Ordinal);
            File.Delete(_world.Ledger);
        }

        BothGoIn();
        foreach (var framework in frameworks)
        {
            var dataFile = _world.Copy(_world.In("all", framework), "kept/" + framework);
            AsAnOlderLibraryWroteIt(_world.In("all", framework));
            Assert.NotEmpty(dataFile);
        }
        // An older Kronikol's reports, each with its fragment.
        BothGoIn();
        Directory.Delete(_world.In("all"), recursive: true);
        Directory.Move(_world.In("kept"), _world.In("all"));
        // This one's data files alone.
        BothGoIn();
    }

    /// <summary>
    /// The id names one run, the one on top: the folder's earlier runs are none of it. The oldest of them went in under it, and the
    /// run on top was called its duplicate.
    /// </summary>
    [Fact]
    public void A_run_id_that_is_given_with_a_folder_is_the_run_on_tops()
    {
        _world.Run("local", 5, "reports", ShardOne, configure: KeepsRuns);
        _world.Run("local", 6, "reports", ShardOne, configure: KeepsRuns);
        var reports = _world.Run("local", 7, "reports", ShardTwo, configure: KeepsRuns);
        foreach (var olderLibrary in new[] { false, true })
        {
            if (olderLibrary)
            {
                foreach (var folder in Directory.GetDirectories(Path.Combine(reports, "runs")).Append(reports))
                    AsAnOlderLibraryWroteIt(folder);
                WithoutFragments(reports);
                File.Delete(_world.Ledger);
            }

            var said = Import(reports, "--run-id", "release:7");

            Assert.True(said.Exit == 0, said.ToString());
            var line = Assert.Single(_world.Lines());
            Assert.Equal(("release:7", new string('P', 7), At(7)), (line.Id, line.Results, line.At.UtcDateTime));
            Assert.Contains("2 kept report(s) of other runs left alone (under runs/)", said.Out, StringComparison.Ordinal);
        }

        // The runs it keeps, given on their own: the newest of them is the one that is named.
        File.Delete(_world.Ledger);
        Assert.Equal(0, Import(Path.Combine(reports, "runs"), "--run-id", "release:6").Exit);
        Assert.Equal(("release:6", At(6)), (Assert.Single(_world.Lines()).Id, _world.Lines()[0].At.UtcDateTime));
    }

    // ─── A merge of several runs ───────────────────────────────

    [Fact]
    public void A_merge_of_several_runs_is_not_imported_and_says_which_they_are()
    {
        var (one, two) = Shards("local");
        var merged = _world.Merge(_ => null, "merged", one, two).Data;
        var (first, second) = (IdOf("local", 7, second: 1), IdOf("local", 7, second: 9));

        var alone = Import(merged);
        Assert.Equal(1, alone.Exit);
        Assert.Contains($"not imported  {merged}: a merge of 2 runs ({first}, {second}). Import the reports of the runs themselves, or name the one line it is to be with --run-id.", alone.Out, StringComparison.Ordinal);
        // Nor is a file made for a ledger that then has nothing in it, or the folder that turns history on for whatever runs below it.
        Assert.False(File.Exists(_world.Ledger) || Directory.Exists(Path.GetDirectoryName(_world.Ledger)), "nothing was to be written");

        // Beside its shards it is only a third copy of what they say.
        var together = Import(merged, one, two);
        Assert.True(together.Exit == 0, together.ToString());
        Assert.Contains("2 run(s) imported, 0 already there, 0 failed, 1 not imported", together.Out, StringComparison.Ordinal);
        Assert.Equal([first, second], _world.Ids());

        var again = Import(merged);
        Assert.True(again.Exit == 0, again.ToString());

        var named = Import(merged, "--run-id", "local:whole:7");
        Assert.True(named.Exit == 0, named.ToString());
        Assert.Equal((14, "local:whole:7"), (_world.Lines()[^1].Results.Length, _world.Ids()[^1]));

        // Its runs have left the ledger since: they were recorded, and there is no line to ask whether the merge holds more.
        Assert.Equal(0, _world.History("prune", "--window", "1").Exit);
        Assert.Equal(["local:whole:7"], _world.Ids());
        var left = Import(merged);
        Assert.True(left.Exit == 0, left.ToString());
        Assert.Contains("0 run(s) imported, 0 already there, 0 failed, 1 not imported", left.Out, StringComparison.Ordinal);
    }

    /// <summary>What a run that left the ledger had is not there to be asked, and one that never came is still missing.</summary>
    [Fact]
    public void A_merge_of_a_run_that_left_the_ledger_and_one_that_never_came_is_no_success()
    {
        var (one, two) = Shards("local");
        var merged = _world.Merge(_ => null, "merged", one, two).Data;
        Assert.Equal(0, Import(one).Exit);
        _world.Recorded("local", 9, ShardOne);
        Assert.Equal(0, _world.History("prune", "--window", "1").Exit);
        Assert.Equal([IdOf("local", 9)], _world.Ids());

        var without = Import(merged);
        Assert.True(without.Exit == 1, without.ToString());

        Assert.Equal(0, Import(two).Exit);
        var with = Import(merged);
        Assert.True(with.Exit == 0, with.ToString());
    }

    // ─── A ledger that starts later ────────────────────────────

    /// <summary>Whether a line is partial is judged by what its stream last held, and an old report has no other stream to be judged by.</summary>
    [Fact]
    public void A_filtered_run_among_old_reports_is_still_partial_in_a_ledger_that_starts_later()
    {
        for (var run = 8; run <= 9; run++)
            _world.Recorded("gitlab", run, [.. ShardOne, .. ShardTwo]);
        _world.Run("gitlab", 3, "old/filtered", [Place]);

        var said = Import(_world.In("old"));

        Assert.True(said.Exit == 0, said.ToString());
        Assert.True(_world.Lines()[^1].Partial);
    }

    // ─── What it costs ─────────────────────────────────────────

    /// <summary>
    /// Each run is judged by the ledger as the run before it left it, and that is held open and added to, so it is read once. Read again
    /// for every question, a back-fill into a large ledger took as many reads as it had questions, and then one for each run it added.
    /// </summary>
    [Fact]
    public void An_import_reads_the_ledger_once_however_many_runs_it_adds()
    {
        for (var run = 1; run <= 2; run++)
            _world.Recorded("gitlab", run, ShardOne);
        var two = File.ReadAllText(_world.Ledger);
        for (var run = 3; run <= 5; run++)
            _world.Run("gitlab", run, "old/" + run, ShardOne);

        foreach (var olderLibrary in new[] { false, true })
        {
            if (olderLibrary)
            {
                foreach (var folder in Directory.GetDirectories(_world.In("old")))
                    AsAnOlderLibraryWroteIt(folder);
                WithoutFragments(_world.In("old"));
                File.WriteAllText(_world.Ledger, two);
            }
            var reads = new StrongBox<int>();
            HistoryLedger.ReadCounter.Value = reads;
            try { Assert.Contains("3 run(s) imported", Import(_world.In("old")).Out, StringComparison.Ordinal); }
            finally { HistoryLedger.ReadCounter.Value = null; }

            Assert.Equal(1, reads.Value);
        }
    }
}
