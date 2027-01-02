using System.Text.Json.Nodes;
using Kronikol.History;
using Kronikol.Reports;

namespace Kronikol.Tests.History;

/// <summary>
/// Each process of a run writes down the ones that wrote into its reports folder before it (#231, plans/HISTORY_READING_PLAN.md 5.1), in its
/// <c>Run.json</c>, its history fragment and its mergeable data file: what they failed, and where their files are kept. So nothing a reader of
/// the last one's files has to know depends on what a rotation kept, or on what a host switched off.
/// </summary>
[Collection("DiagramsFetcher")]
public class EarlierProcessTests : IDisposable
{
    private readonly ProcessWorld _w = new();

    public void Dispose()
    {
        _w.Dispose();
        GC.SuppressFinalize(this);
    }

    private static JsonObject Manifest(string reports) => JsonNode.Parse(File.ReadAllText(Path.Combine(reports, RunManifest.FileName)))!.AsObject();

    private static JsonObject Fragment(string reports) => JsonNode.Parse(File.ReadAllText(Path.Combine(reports, HistoryFormat.FragmentFileName)))!.AsObject();

    /// <summary>A host's own run id, on a provider Kronikol does not detect, which keeps <paramref name="keep"/> runs.</summary>
    private static Action<ReportConfigurationOptions> Build(string id, int keep = 0) => options => (options.HistoryRunId, options.KeepRuns) = (id, keep);

    [Fact]
    public void A_process_writes_down_the_ones_before_it_in_all_three_of_its_files()
    {
        var job = _w.Run("job", [new("a one", 'F', Id: "a", Error: "boom"), new("b one", 'F', Id: "b"), new("c one", Id: "c")]);
        _w.Run("job", [new("a one", Id: "a", Ms: 1100)], minute: 1);

        Assert.Equal(["runs/gh_1007_1 3 ran 2 failed 2 left: a one again, b one"], ProcessWorld.Before(job));
        var inTheData = ProcessWorld.Json(ProcessWorld.DataFileOf(job));
        Assert.Equal("earlierProcesses", inTheData.Select(p => p.Key).TakeWhile(key => key != "features").Last());
        var process = Assert.Single(inTheData["earlierProcesses"]!.AsArray())!;
        Assert.Equal("2026-12-08T09:00:00Z", process["at"]!.GetValue<string>());
        Assert.Equal((1, "boom", 2), (process["process"]!.GetValue<int>(), process["failures"]![0]!["error"]!.GetValue<string>(), process["failures"]![0]!["ranAgainBy"]!.GetValue<int>()));
        // What it has in common with this one is not said again, and what the next process counts from is in Run.json alone.
        Assert.All(["suite", "host", "report", "scenarioResults"], member => Assert.Null(process[member]));
        Assert.Equal(process.ToJsonString(), Assert.Single(Fragment(job)["earlierProcesses"]!.AsArray())!.ToJsonString());
        Assert.NotNull(Assert.Single(Manifest(job)["earlierProcesses"]!.AsArray())!["scenarioResults"]);
        Assert.Equal(2, Manifest(job)["process"]!.GetValue<int>());
    }

    [Fact]
    public void A_first_process_names_none_and_its_data_file_gains_no_key()
    {
        var job = _w.Run("job", [new("a one", 'F')]);

        Assert.All(["earlierProcesses", "processId"], member => Assert.False(ProcessWorld.Json(ProcessWorld.DataFileOf(job)).ContainsKey(member), member));
        Assert.False(Fragment(job).ContainsKey("earlierProcesses"));
        Assert.False(Manifest(job).ContainsKey("earlierProcesses"));
        // What the next one needs of it is there: another can follow under a CI run's id. And that it wrote another report before this one, where it did.
        Assert.All(ProcessWorld.ProcessMembers.Except(["earlierProcesses", "alsoReports"]), member => Assert.True(Manifest(job).ContainsKey(member), member));
        Assert.False(Manifest(job).ContainsKey("alsoReports"));
    }

    /// <summary>The id a process gives itself is its own, in each file it writes and in what the next one writes down of it; another process of the run has another, the next run's in that folder as well.</summary>
    [Fact]
    public void A_process_goes_by_one_id_in_everything_that_says_which_it_was()
    {
        string IdOf(JsonObject file) => file["processId"]!.GetValue<string>();
        var job = _w.Run("job", [new("a one", 'F')]);
        var first = IdOf(Manifest(job));
        Assert.Matches("^[0-9a-f]{8}$", first);
        Assert.Equal(first, IdOf(Fragment(job)));

        // The same process, writing again.
        _w.Run("job", [new("a one", 'F')], sameProcess: true);
        Assert.Equal(first, IdOf(Manifest(job)));

        _w.Run("job", [new("b one")], minute: 1);
        var second = IdOf(Manifest(job));
        Assert.NotEqual(first, second);
        Assert.Equal(second, IdOf(Fragment(job)));
        Assert.All([Manifest(job), Fragment(job), ProcessWorld.Json(ProcessWorld.DataFileOf(job))], file => Assert.Equal(first, Assert.Single(file["earlierProcesses"]!.AsArray())!["id"]!.GetValue<string>()));
        Assert.Equal(4, new[] { first, second, IdOf(Manifest(_w.Run("job", [new("b one")], run: 8))), IdOf(Manifest(_w.Run("other", [new("a one", 'F')]))) }.Distinct().Count());
    }

    [Fact]
    public void A_run_whose_id_no_other_process_can_have_writes_nothing_of_it()
    {
        var job = _w.Run("job", [new("a one", 'F')], env: ProcessWorld.Nowhere);

        Assert.All(ProcessWorld.ProcessMembers, member => Assert.False(Manifest(job).ContainsKey(member), member));
        Assert.All(["processId", "report", "testIds"], member => Assert.False(Fragment(job).ContainsKey(member), member));
    }

    [Fact]
    public void A_second_report_written_by_one_process_is_no_second_process()
    {
        var job = _w.Run("job", [new("a one", 'F'), new("b one")]);
        _w.Run("job", [new("a one", 'F'), new("b one")], sameProcess: true);

        Assert.Empty(ProcessWorld.Before(job));
        // And the second report of a second process names the first, as its first one did.
        _w.Run("job", [new("c one")], minute: 1);
        _w.Run("job", [new("c one")], minute: 1, sameProcess: true);
        Assert.Equal(["runs/gh_1007_1 2 ran 1 failed 2 left: a one"], ProcessWorld.Before(job));
    }

    // ─── More failures than anybody reads ──────────────────────

    /// <summary>However many a process failed, the next may run the first hundred of them again, and the others are then all that is red of the run.</summary>
    [Fact]
    public void Every_failure_is_written_down_however_many_there_are()
    {
        var job = _w.Run("job", ProcessWorld.Processes("150*a=F, 50*b=F, 5*p=P")[0], env: ProcessWorld.Nowhere, set: Build("gh:1007:1"));
        _w.Run("job", ProcessWorld.Processes("150*a=P")[0], env: ProcessWorld.Nowhere, set: Build("gh:1007:1"), minute: 1);

        var merged = _w.Merge("out", _w.Alone(job, "alone"));

        Assert.Equal((150, 50, 0), Counted(merged.Rows));
        Assert.Contains("50 scenarios it failed are in the merged report without their steps, and 5 scenarios that it alone passed are missing", Assert.Single(merged.Said.Warnings), StringComparison.Ordinal);
        _w.Record(7, _w.TopFragment(job, "saved"));
        Assert.Equal((150, 50, 0), Counted(_w.Line(7)));

        static (int Recovered, int Failed, int Other) Counted(string rows) =>
            (rows.Split(", ").Count(r => r.EndsWith("=P@2", StringComparison.Ordinal)), rows.Split(", ").Count(r => r.EndsWith("=F", StringComparison.Ordinal)), rows.Split(", ").Count(r => r.EndsWith("=P", StringComparison.Ordinal)));
    }

    [Fact]
    public void Nothing_is_said_to_be_missing_of_failures_that_all_ran_again()
    {
        _w.Baseline([.. ProcessWorld.Processes("150*a=P, 15*p=P")[0]]);
        var job = _w.Run("job", ProcessWorld.Processes("150*a=F, 15*p=P")[0], env: ProcessWorld.Nowhere, set: Build("gh:1007:1"));
        _w.Run("job", ProcessWorld.Processes("150*a=P")[0], env: ProcessWorld.Nowhere, set: Build("gh:1007:1"), minute: 1);

        var merged = _w.Merge("out", _w.Alone(job, "alone"));

        var warning = Assert.Single(merged.Said.Warnings);
        Assert.EndsWith("and its report was not kept: 15 scenarios that it alone passed are missing.", warning, StringComparison.Ordinal);
        Assert.Equal("150 flaky", merged.Said.Verdicts);
    }

    // ─── T12: whatever is left of the one before ───────────────

    public static TheoryData<string> WaysToLoseIt => ["keep-runs-off", "digest-off", "fragment-off", "history-off", "data-file-alone"];

    [Theory]
    [MemberData(nameof(WaysToLoseIt))]
    public void What_a_process_failed_is_handed_on_whatever_is_left_of_it(string way)
    {
        Func<string, string?> env = name => (way, name) switch
        {
            ("keep-runs-off", RunRotation.EnvironmentVariable) => RunRotation.EnvironmentOff,
            ("history-off", HistoryFormat.EnvironmentVariable) => HistoryFormat.EnvironmentOff,
            _ => null
        };
        void Set(ReportConfigurationOptions options)
        {
            options.HistoryRunId = "build:7";
            if (way == "history-off") options.HistoryFilePath = null;
            options.GenerateFailuresDigest = way != "digest-off";
            options.GenerateHistoryFragment = way != "fragment-off";
        }
        var job = _w.Run("job", [new("a one", 'F'), new("b one")], env: env, set: Set);
        _w.Run("job", [new("c one")], env: env, set: Set, minute: 1);

        var kept = way == "keep-runs-off" ? "nowhere" : "runs/build_7";
        Assert.Equal([$"{kept} 2 ran 1 failed 2 left: a one"], ProcessWorld.Before(job));
        var merged = _w.Merge("out", way is "keep-runs-off" ? job : _w.Alone(job, "alone"));
        Assert.Equal("a one=F, c one=P", merged.Rows);
        Assert.Contains(way == "keep-runs-off" ? "was not kept" : "was not given to the merge", Assert.Single(merged.Said.Warnings), StringComparison.Ordinal);
    }

    [Fact]
    public void A_process_that_was_pruned_is_still_named_and_its_folders_name_leads_to_no_other()
    {
        // The newest run is kept and the newest that failed: here the first is neither, once the third has written.
        var job = _w.Run("job", [new("a one", 'F'), new("z one")], env: ProcessWorld.Nowhere, set: Build("build:7", keep: 1));
        _w.Run("job", [new("b one", 'F')], env: ProcessWorld.Nowhere, set: Build("build:7", keep: 1), minute: 1);
        _w.Run("job", [new("c one")], env: ProcessWorld.Nowhere, set: Build("build:7", keep: 1), minute: 2);
        Assert.Equal(["nowhere 2 ran 1 failed 2 left: a one", "runs/build_7-2 1 ran 1 failed 1 left: b one"], ProcessWorld.Before(job));

        // The fourth moves the third to the name the first had.
        _w.Run("job", [new("d one")], env: ProcessWorld.Nowhere, set: Build("build:7", keep: 1), minute: 3);
        Assert.Equal(["nowhere 2 ran 1 failed 2 left: a one", "runs/build_7-2 1 ran 1 failed 1 left: b one", "runs/build_7 1 ran 0 failed 1 left: "], ProcessWorld.Before(job));
        Assert.Equal("a one=F, b one=F, c one=P, d one=P", _w.Merge("out", job).Rows);
    }

    [Fact]
    public void A_process_that_died_after_it_moved_the_one_before_it_loses_nothing_of_that_one()
    {
        var job = _w.Run("job", [new("a one", 'F'), new("b one")]);
        _w.Run("job", [new("a one")], minute: 1, finishes: false);
        _w.Run("job", [new("c one")], minute: 2);

        Assert.Equal(["runs/gh_1007_1 2 ran 1 failed 2 left: a one"], ProcessWorld.Before(job));
        Assert.Equal("a one=F, b one=P, c one=P", _w.Merge("out", job).Rows);
    }

    [Fact]
    public void A_process_that_died_before_its_manifest_is_known_by_its_fragment()
    {
        var job = _w.Run("job", [new("a one", 'F'), new("b one")]);
        File.Delete(Path.Combine(job, RunManifest.FileName));
        _w.Run("job", [new("c one")], minute: 1);

        Assert.Equal(["runs/gh_1007_1 2 ran 1 failed 2 left: a one"], ProcessWorld.Before(job));
    }

    [Fact]
    public void A_process_on_an_older_Kronikol_is_known_by_its_fragment()
    {
        var job = _w.Run("job", [new("a one", 'F', Id: "a"), new("b one", Id: "b")]);
        ProcessWorld.AsAnOlderLibraryWroteIt(job);
        _w.Run("job", [new("b one", Id: "b", Ms: 1100)], minute: 1);

        Assert.Equal(["runs/gh_1007_1 2 ran 1 failed 1 left: a one"], ProcessWorld.Before(job));
    }

    /// <summary>One of an older Kronikol, which names no process, ran between two that do: what the first failed is handed on past it, with what the older one ran again of it.</summary>
    [Theory]
    [InlineData("a=F, z=P | c=P | d=P", "a=F, d=P", "a=F, z=P, c=P, d=P")]
    [InlineData("a=F, z=P | a=P | d=P", "d=P", "a=P@2, z=P, d=P")]
    [InlineData("a=F, z=P | b=F | a=P", "a=P@2, b=F", "a=P@2, z=P, b=F")]
    public void A_process_of_an_older_Kronikol_hides_none_before_it(string processes, string alone, string expected)
    {
        var all = ProcessWorld.Processes(processes);
        for (var n = 0; n < all.Length; n++)
        {
            _w.Run("job", all[n], minute: n);
            if (n == 1)
                ProcessWorld.AsAnOlderLibraryWroteIt(_w.In("job"), lastAlone: true);
        }

        Assert.Equal(2, ProcessWorld.Before(_w.In("job")).Length);
        Assert.Equal(alone, string.Join(", ", _w.Merge("alone", _w.Alone(_w.In("job"), "artifact")).Rows.Split(", ").Order(StringComparer.Ordinal)));
        Assert.Equal(expected, _w.Merge("out", _w.In("job")).Rows);
        _w.Record(7, _w.In("job"));
        Assert.Equal(expected, _w.Line(7));
    }

    /// <summary>
    /// One of the processes was an older Kronikol's, whose fragment has no ids of the framework's: that its test is another than the one before or after it nobody can say, whatever a
    /// later process shows of ids. And before 5.36.4 it did not name its host either.
    /// </summary>
    [Theory]
    [InlineData("t=F, z=P | t=P | t=P, q=P", 0, false, "t=P@2, z=P, q=P")]
    [InlineData("t=F, z=P | t=P", 0, true, "t=P@2, z=P")]
    [InlineData("t=F, z=P | t=P | z=P, q=P", 1, false, "t=P@2, z=P, q=P")]
    public void A_failure_that_an_older_Kronikols_process_had_or_recovered_ran_again(string processes, int older, bool namesNoHost, string expected)
    {
        var all = ProcessWorld.Processes(processes);
        for (var n = 0; n < all.Length; n++)
        {
            _w.Run("job", all[n], minute: n);
            if (n == older)
                ProcessWorld.AsAnOlderLibraryWroteIt(_w.In("job"), lastAlone: true, namesNoHost: namesNoHost);
        }
        var job = _w.In("job");

        Assert.Equal(expected, _w.Merge("out", job).Rows);
        Assert.Equal("", ProcessWorld.Red(_w.Merge("alone", _w.Alone(job, "artifact")).Rows));
        foreach (var command in new Action[] { () => _w.Record(7, job), () => _w.Import(job) })
        {
            command();
            Assert.Equal(expected, _w.Line(7));
            File.Delete(_w.Ledger);
        }
    }

    // ─── T14: a day ────────────────────────────────────────────

    [Fact]
    public void Two_runs_two_days_apart_are_two_runs_whatever_their_id_says()
    {
        // $CI_PIPELINE_ID is empty on a developer's machine, and every run there has one id.
        var job = _w.Run("job", [new("a one", 'F'), new("b one")], run: 7, env: ProcessWorld.Nowhere, set: Build("pipeline::1", keep: 3));
        _w.Run("job", [new("b one")], run: 9, env: ProcessWorld.Nowhere, set: Build("pipeline::1", keep: 3));

        Assert.True(Directory.Exists(Path.Combine(job, "runs", "pipeline__1")));
        Assert.Empty(ProcessWorld.Before(job));
        var merged = _w.Merge("out", job);
        Assert.Equal("b one=P", merged.Rows);
        Assert.Empty(merged.Said.Warnings);
        // And as an older Kronikol left the folder, whose report says nothing either way.
        ProcessWorld.AsAnOlderLibraryWroteIt(job);
        Assert.Equal("b one=P", _w.Merge("older", job).Rows);
    }

    // ─── What ran again ────────────────────────────────────────

    [Fact]
    public void A_skip_is_no_second_run()
    {
        var job = _w.Run("job", [new("a one", 'F'), new("b one"), new("c one", 'S')]);
        _w.Run("job", [new("a one", 'S'), new("b one", 'S'), new("c one", 'S'), new("d one", 'S')], minute: 1);

        Assert.Equal(["runs/gh_1007_1 3 ran 1 failed 2 left: a one"], ProcessWorld.Before(job));
        // Nor is it the second process's to hand on: what it skipped that had a result stands as the first left it.
        _w.Run("job", [new("e one")], minute: 2);
        Assert.Equal(["runs/gh_1007_1 3 ran 1 failed 2 left: a one", "runs/gh_1007_1-2 4 ran 0 failed 2 left: "], ProcessWorld.Before(job));
        var merged = _w.Merge("out", _w.Alone(job, "alone"));
        Assert.Equal("a one=F, e one=P", merged.Rows);
        Assert.Contains(": 1 scenario it failed is in the merged report without its steps, and 1 scenario that it alone passed is missing.", merged.Said.Warnings[0], StringComparison.Ordinal);
        Assert.Contains(": 2 scenarios that it alone skipped are missing.", merged.Said.Warnings[1], StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("second", "", " again")]  // the one that failed
    [InlineData("first", "", "")]         // the one that passed: the failure stands
    [InlineData(null, "", "")]            // nothing says which
    [InlineData(null, "both", " again")]  // both, whatever they are called
    public void Rows_that_share_an_id_are_told_apart_by_the_frameworks(string? ranAgain, string both, string failure)
    {
        var job = _w.Run("job", [new("same", Id: "first"), new("same", 'F', Id: "second"), new("other", Id: "other")]);
        _w.Run("job", both.Length > 0 ? [new("same"), new("same")] : [new("same", Id: ranAgain), new("other", Id: ranAgain is null ? null : "other")], minute: 1);

        Assert.Equal([$"runs/gh_1007_1 3 ran 1 failed 1 left: same{failure}"], ProcessWorld.Before(job));
    }

    /// <summary>
    /// A test that never ended, on a host that has such reported as failed: its own report is red over it, so it is among what the process failed. The ledger holds that nobody
    /// knows how it ended, whichever file says so.
    /// </summary>
    [Fact]
    public void A_test_that_never_ended_and_is_reported_as_failed_is_a_failure_that_is_named()
    {
        _w.Run("job", ProcessWorld.Processes("a=F, k=X, z=P")[0]);
        var job = _w.Run("job", ProcessWorld.Processes("a=P")[0], minute: 1);

        Assert.Equal(["runs/gh_1007_1 3 ran 2 failed 2 left: a again, k"], ProcessWorld.Before(job));
        var whole = _w.Merge("out", job);
        Assert.Equal("a=P@2, k=F, z=P", whole.Rows);
        Assert.Empty(whole.Said.Warnings);
        Assert.Equal("a=P@2, k=F", _w.Merge("alone", _w.Alone(job, "artifact")).Rows);
        _w.Record(7, _w.TopFragment(job, "saved"));
        Assert.Equal("a=P@2, k=?", _w.Line(7));
        File.Delete(_w.Ledger);
        _w.Record(7, job);
        Assert.Equal("a=P@2, k=?, z=P", _w.Line(7));

        // It is a failure until a test of a later process ends, and no skip takes its place.
        _w.Run("job", ProcessWorld.Processes("k=S")[0], minute: 2);
        Assert.Equal("a=P@2, k=F, z=P", _w.Merge("skipped", job).Rows);
        _w.Run("job", ProcessWorld.Processes("k=P")[0], minute: 3);
        Assert.Equal(("a=P@2, k=P@2, z=P", "k=P@2"), (_w.Merge("passed", job).Rows, _w.Merge("alone2", _w.Alone(job, "artifact2")).Rows));
    }

    /// <summary>The same in the ledger a run writes itself, whose line does not say that the test was reported as failed.</summary>
    [Fact]
    public void A_test_that_never_ended_goes_over_its_own_row_of_the_line()
    {
        _w.Run("job", ProcessWorld.Processes("a=F, k=X, z=P")[0], recorded: true);
        _w.Run("job", ProcessWorld.Processes("k=P")[0], minute: 1, recorded: true);

        Assert.Equal("a=F, k=P, z=P", _w.Line(7));
    }

    // ─── T31: how much ─────────────────────────────────────────

    /// <summary>A run in which everything fails names every test, since nobody knows yet which of them the next process runs again, and stays a file a rotation can read.</summary>
    [Fact]
    public void Fifteen_hundred_failures_are_all_named_in_half_a_megabyte()
    {
        var failures = Enumerable.Range(1, 1500).Select(n => new Did($"test {n:D4}", 'F', Id: $"t{n}", Ms: 1, Error: new string('x', 5000))).ToArray();
        var job = _w.Run("job", failures);
        _w.Run("job", [new("other")], minute: 1);

        Assert.InRange(new FileInfo(Path.Combine(job, RunManifest.FileName)).Length, 1, 500_000);
        var process = Assert.Single(Manifest(job)["earlierProcesses"]!.AsArray())!;
        Assert.Equal((1500, 0), (process["failed"]!.GetValue<int>(), process["passedAlone"]!.GetValue<int>()));
        var named = process["failures"]!.AsArray();
        Assert.Equal(1500, named.Count);
        // The first of the error, and of the first thousand by name.
        Assert.Equal("test 0001", named[0]!["name"]!.GetValue<string>());
        Assert.InRange(named[EarlierProcess.MaxErrors - 1]!["error"]!.GetValue<string>().Length, 1, EarlierProcess.ErrorLimit + 1);
        Assert.Null(named[EarlierProcess.MaxErrors]!["error"]);
        var merged = _w.Merge("out", _w.Alone(job, "alone"));
        Assert.Equal(1500, merged.Rows.Split(", ").Count(row => row.EndsWith("=F", StringComparison.Ordinal)));
        Assert.EndsWith("was not given to the merge: 1500 scenarios it failed are in the merged report without their steps. Give the merge Run.json and runs/ with the report.", Assert.Single(merged.Said.Warnings), StringComparison.Ordinal);
    }

    // ─── What reaches the ledger ───────────────────────────────

    [Fact]
    public void A_host_that_keeps_error_text_out_of_the_ledger_keeps_it_out_of_the_fragment()
    {
        static void NoText(ReportConfigurationOptions options) => options.HistoryErrorKeys = false;
        var job = _w.Run("job", [new("a one", 'F', Error: "secret 42")], set: NoText);
        _w.Run("job", [new("b one")], set: NoText, minute: 1);

        Assert.DoesNotContain("secret", File.ReadAllText(Path.Combine(job, HistoryFormat.FragmentFileName)), StringComparison.Ordinal);
        Assert.StartsWith("#", Fragment(job)["earlierProcesses"]![0]!["failures"]![0]!["error"]!.GetValue<string>(), StringComparison.Ordinal);
    }

    /// <summary>What a process saw of the folder when it began is held for its later reports, which can be of another run.</summary>
    [Fact]
    public void A_process_that_goes_on_to_write_another_run_names_none_of_the_first_ones()
    {
        var job = _w.Run("job", [new("a one", 'F'), new("b one")]);
        _w.Run("job", [new("a one")], minute: 1);
        Assert.Single(ProcessWorld.Before(job));

        _w.Run("job", [new("c one")], minute: 2, env: ProcessWorld.Gh(8), sameProcess: true);

        Assert.Empty(ProcessWorld.Before(job));
    }

    /// <summary>What a process has in common with the file it is written in is left out, so one that had no suite says that it had none.</summary>
    [Fact]
    public void A_process_without_a_suite_is_none_of_the_files_own()
    {
        var before = new EarlierProcess { At = DateTimeOffset.UnixEpoch, Suite = null, Report = "TestRunReport", Host = "net10.0 linux x64", Scenarios = 1 };
        var file = System.Text.Json.JsonSerializer.SerializeToElement(new { earlierProcesses = EarlierProcess.Json([before], "TestRunReport", "Shop.Tests", "net10.0 linux x64") });

        var read = Assert.Single(EarlierProcess.Parse(file, "TestRunReport", "Shop.Tests", "net10.0 linux x64"));
        Assert.Null(read.Suite);
        Assert.Equal((before.Report, before.Host), (read.Report, read.Host));
    }

    // ─── T20: the schema ───────────────────────────────────────

    /// <summary>Both keys a data file gains, with every member they can have, in both forms of the file, and in a merge that put a failure back without its steps.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_schema_holds_for_the_file_of_a_later_process_and_for_a_merge_of_it(bool compressed)
    {
        void Form(ReportConfigurationOptions options) => options.CompressTestRunReport = compressed;
        _w.Run("job", [new("a", 'F', Id: "a", Attempt: 2, Error: "boom"), new("b", Id: "b")], host: "net8.0 linux x64", suite: null, set: Form);
        _w.Run("job", [new("a", 'F', Id: "a"), new("x", 'F', Id: "x1"), new("x", Id: "x2")], minute: 1, set: Form);
        var job = _w.Run("job", [new("a", Id: "a")], minute: 2, set: Form);
        var file = ProcessWorld.DataFileOf(job);
        var schema = ReportGenerator.GenerateTestRunReportSchema($"EarlierProcess_{Guid.NewGuid():N}.schema.json", DataFormat.Json);

        var named = ProcessWorld.Json(file)["earlierProcesses"]!.AsArray();
        Assert.Equal(["at", "directory", "failed", "failures", "host", "id", "passedAlone", "process", "resultsHash", "scenarios", "suite", "timesHash"], named[0]!.AsObject().Select(member => member.Key).Order(StringComparer.Ordinal));
        Assert.Equal(["attempt", "error", "feature", "name", "ranAgainBy", "stableId", "testId"],
            named.SelectMany(process => process!["failures"]!.AsArray()).SelectMany(failure => failure!.AsObject().Select(member => member.Key)).Distinct().Order(StringComparer.Ordinal));
        Assert.Empty(Reports.SchemaValidationTests.Validate(schema, file));

        var merged = _w.Merge("out", _w.Alone(job, "alone"));
        Assert.All(["\"callsUnknown\"", "\"partial\""], member => Assert.Contains(member, ReportFile.Read(merged.Data), StringComparison.Ordinal));
        Assert.Empty(Reports.SchemaValidationTests.Validate(schema, merged.Data));
    }
}
