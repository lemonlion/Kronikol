using Kronikol.History;
using Kronikol.Reports;

namespace Kronikol.Tests.History;

/// <summary>
/// A process of a run that was killed while it wrote its files (#231, plans/HISTORY_READING_PLAN.md 5.1, 5.2), wherever it had got to: what it had written, and what it
/// had moved out of its way, is the run's, and what is not known of it is said.
/// </summary>
[Collection("DiagramsFetcher")]
public class ProcessesThatDiedTests : IDisposable
{
    private readonly ProcessWorld _w = new();

    public void Dispose()
    {
        _w.Dispose();
        GC.SuppressFinalize(this);
    }

    private string Job(string processes, double from = 0, string? report = null, bool finishes = true)
    {
        foreach (var (process, n) in ProcessWorld.Processes(processes).Select((process, n) => (process, n)))
            _w.Run("job/Reports", process, minute: from + n, report: report, finishes: finishes);
        return _w.In("job/Reports");
    }

    /// <summary>
    /// Two report names in one folder, and a process of one killed before its <c>Run.json</c>: the next one takes the other report for an earlier process than it was, as that names none but
    /// its own. Its report is there under another number than the list has, and what it failed is in the merge with its steps.
    /// </summary>
    [Fact]
    public void A_kept_report_of_another_number_than_the_list_has_is_that_process()
    {
        foreach (var (did, report, minute, wrote) in new[] { ("c=P", "Contract", 0, null), ("a=F, b=P", "Unit", 1, null), ("c=P", "Contract", 2, "data fragment other"), ("z=P", "Unit", 3, null) })
            _w.Run("job", ProcessWorld.Processes(did)[0], minute: minute, report: report, wrote: wrote);

        var merged = _w.Merge("out", _w.In("job"));

        Assert.Equal("a=F, b=P, c=P, z=P", Sorted(merged.Rows));
        Assert.NotNull(merged.Row("a").Steps);
        Assert.Empty(merged.Said.Warnings);
        // The two reports share one fragment, which the killed process wrote over: of this one a record has what the list says it failed, and says how many it passed.
        var recorded = _w.Record(7, _w.In("job"));
        Assert.Equal("a=F, c=P, z=P", Sorted(_w.Line(7)));
        Assert.Contains("  ! 1 scenario(s) an earlier process of this run passed are not in its line", recorded.Out, StringComparison.Ordinal);
    }

    private static string Sorted(string rows) => string.Join(", ", rows.Split(", ").Order(StringComparer.Ordinal));

    // ─── Its report and its fragment are there, and its Run.json is not ───

    [Theory]
    [InlineData("a=F, b=P", "c=P", "a=F, b=P, c=P", "a=F, c=P")]
    [InlineData("a=F, b=P", "a=P", "a=P@2, b=P", "a=P@2")]
    [InlineData("a=F, b=P", "a=P | c=P", "a=P@2, b=P, c=P", "c=P")]
    public void One_that_died_before_its_manifest_is_a_process_like_any_other(string died, string then, string expected, string alone)
    {
        var job = Job(died);
        File.Delete(Path.Combine(job, RunManifest.FileName));
        Job(then, from: 1);

        _w.Record(7, job);

        Assert.Equal((expected, expected, alone), (_w.Merge("out", job).Rows, _w.Line(7), _w.Merge("alone", _w.Alone(job, "artifact")).Rows));
    }

    /// <summary>
    /// One that was killed with everything written but its <c>Run.json</c> hands on what it would have if it had finished: a test it skipped is still what the one before it left,
    /// and what it ran again of an earlier one is none of that one's any more.
    /// </summary>
    [Theory]
    [InlineData("a=F, z=P | a=S, y=P | a=P", "a=P@2, y=P, z=P")]
    [InlineData("a=F, z=P | a=S, y=P | c=P", "a=F, c=P, y=P, z=P")]
    [InlineData("a=F, z=P | y=P | a=P, y=P, z=P", "a=P@2, y=P, z=P")]
    [InlineData("a=F, b=F, z=P | a=P | b=S, y=F | b=P, y=P", "a=P@2, b=P@2, y=P@2, z=P")]
    [InlineData("a=F, x/1=F, x/2=P | a=S, x/1=S | x/1=P, x/2=P", "a=F, x=P, x=P@2")]
    [InlineData("x/?=F, x/?=P, z=P | x/?=S, y=P | x/?=P", "x=F, x=P, y=P, z=P")]
    public void One_that_died_before_its_manifest_hands_on_what_one_that_finished_does(string processes, string expected)
    {
        var all = ProcessWorld.Processes(processes);
        foreach (var folder in new[] { "died", "finished" })
            for (var n = 0; n < all.Length; n++)
                _w.Run(folder, all[n], minute: n, wrote: folder == "died" && n == all.Length - 2 ? "data fragment other" : null);

        Assert.Equal(ProcessWorld.Before(_w.In("finished")), ProcessWorld.Before(_w.In("died")));
        foreach (var folder in new[] { "finished", "died" })
        {
            var (job, alone) = (_w.In(folder), _w.Alone(_w.In(folder), folder + "-alone"));
            Assert.Equal((folder, expected), (folder, Sorted(_w.Merge(folder + "-out", job).Rows)));
            Assert.Equal((folder, ProcessWorld.Red(expected)), (folder, ProcessWorld.Red(_w.Merge(folder + "-out2", alone).Rows)));
            foreach (var command in new Action[] { () => _w.Record(7, job), () => _w.Import(job) })
            {
                command();
                Assert.Equal((folder, expected), (folder, Sorted(_w.Line(7))));
                File.Delete(_w.Ledger);
            }
        }
        // And there is nothing to say of the one that there is not of the other.
        Assert.Equal(_w.Merge("f", _w.In("finished-alone")).Said.Warnings.Length, _w.Merge("d", _w.In("died-alone")).Said.Warnings.Length);
    }

    /// <summary>The same where the folder keeps no runs, so that nothing but the fragment of the one that died says what the first left: a failure it skipped still stands.</summary>
    [Fact]
    public void What_a_process_that_died_skipped_is_none_of_its_own_where_nothing_is_kept()
    {
        static void Set(ReportConfigurationOptions options) => (options.HistoryRunId, options.KeepRuns) = ("build:7", 0);
        foreach (var (did, minute, wrote) in new[] { ("a=F, z=P", 0, null), ("a=S, y=P", 1, "data fragment other"), ("a=P", 2, null) })
            _w.Run("job", ProcessWorld.Processes(did)[0], minute: minute, env: ProcessWorld.Nowhere, set: Set, wrote: wrote);

        Assert.Equal("a=P@2", _w.Merge("out", _w.In("job")).Rows);
    }

    /// <summary>
    /// Where nothing is kept, a process that was killed between its data file and its fragment, or the other way round, leaves the file of the one before it beside its own: what
    /// either failed is handed on.
    /// </summary>
    [Theory]
    [InlineData("data")]
    [InlineData("fragment")]
    [InlineData("data fragment")]
    public void One_that_wrote_half_of_its_files_over_the_ones_before_it_is_known_by_that_half(string wrote)
    {
        static void Set(ReportConfigurationOptions options) => (options.HistoryRunId, options.KeepRuns) = ("build:7", 0);
        _w.Run("job", ProcessWorld.Processes("a=F")[0], env: ProcessWorld.Nowhere, set: Set);
        _w.Run("job", ProcessWorld.Processes("b=F, y=P")[0], minute: 1, env: ProcessWorld.Nowhere, set: Set, wrote: wrote);
        var job = _w.Run("job", ProcessWorld.Processes("c=P")[0], minute: 2, env: ProcessWorld.Nowhere, set: Set);

        Assert.Equal(["nowhere 1 ran 1 failed 1 left: a", "nowhere 2 ran 1 failed 2 left: b"], ProcessWorld.Before(job));
        _w.Record(7, job);
        Assert.Equal(("a=F, b=F, c=P", "a=F, b=F, c=P"), (_w.Merge("out", job).Rows, _w.Line("build:7")));
    }

    /// <summary>
    /// The contract tests' process was killed after its fragment, which took the place of the unit tests'. The next unit test process moves the report its first one wrote, and that
    /// folder is the first one's, whatever lies beside the report.
    /// </summary>
    [Theory]
    [InlineData("a=P", "a=P@2, z=P", "a=P@2, c=F")]
    [InlineData("z=P", "a=F, z=P", "a=F, c=F, z=P")]
    public void The_folder_a_report_is_moved_to_is_that_of_the_process_that_wrote_it(string retry, string expected, string recorded)
    {
        Job("a=F, z=P", report: "Unit");
        _w.Run("job/Reports", ProcessWorld.Processes("c=F")[0], minute: 1, report: "Contract", wrote: "fragment", set: options => options.HistoryPartialRun = true);
        var job = Job(retry, from: 2, report: "Unit");

        var kept = RunManifest.TryRead(Path.Combine(job, "runs", "gh_1007_1"))!;
        Assert.Equal((2, 1, new DateTimeOffset(ProcessWorld.EndOf(7)), null), (kept.Scenarios, kept.Failed, kept.At, kept.Partial));
        var merged = _w.Merge("out", job);
        Assert.Equal(expected, Sorted(merged.Rows));
        // The one that died was of another report, which is not there, and the merge says what it lacks.
        Assert.Contains("Contract", Assert.Single(merged.Said.Warnings), StringComparison.Ordinal);
        Assert.Contains("1 failed: c", merged.Said.Warnings[0], StringComparison.Ordinal);
        Assert.Contains(merged.Diagnostics, d => merged.Said.Warnings[0].EndsWith(d, StringComparison.Ordinal));
        // Of the unit tests' first process there is no fragment any more, whatever lies in the folder its report was moved to, and what it passed alone is in that report.
        var said = _w.Record(7, job);
        Assert.Equal(recorded, Sorted(_w.Line(7)));
        Assert.Equal(retry == "a=P", said.Out.Contains("that process wrote was not kept", StringComparison.Ordinal));
        Assert.DoesNotContain("which was not given", said.Out, StringComparison.Ordinal);
    }

    /// <summary>The same on a machine where each is a run of its own: the report says itself which one it is of, when it ended and what became of its tests.</summary>
    [Fact]
    public void The_folder_a_report_is_moved_to_is_that_of_the_run_that_wrote_it()
    {
        void Run(string report, string did, int n, string? wrote = null) => _w.Run("job", ProcessWorld.Processes(did)[0], minute: n, env: ProcessWorld.Nowhere, report: report, wrote: wrote,
            set: options => (options.HistoryRunId, options.KeepRuns, options.HistoryPartialRun) = ($"build:{n}", 3, wrote is not null));
        Run("Unit", "a=F, z=P", 1);
        Run("Contract", "c=F, d=P, e=P", 2, wrote: "fragment");
        Run("Unit", "a=P, z=P", 3);

        var kept = RunManifest.TryRead(Assert.Single(Directory.GetDirectories(_w.In("job", "runs"))))!;

        Assert.Equal(("build:1", 2, 1, null), (kept.Run, kept.Scenarios, kept.Failed, kept.Partial));
    }

    /// <summary>
    /// A kept folder that was not there while the next processes ran, as something held it when it should have got its name, so that none of them names it. It is an older Kronikol's in one variant,
    /// which says no number either. It ran when its clock says, which is before them, and what one of them recovered has recovered.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_kept_folder_that_no_later_process_knew_of_is_still_of_an_earlier_one(bool older)
    {
        _w.Run("job", ProcessWorld.Processes("a=F, z=P")[0]);
        if (older)
            ProcessWorld.AsAnOlderLibraryWroteIt(_w.In("job"));
        Directory.Move(_w.In("job"), _w.In("held"));
        _w.Run("job", ProcessWorld.Processes("a=P")[0], minute: 1);
        // One that died before its Run.json, so that the next one works out from all that is kept what ran before it.
        _w.Run("job", ProcessWorld.Processes("c=P")[0], minute: 2, wrote: "data fragment other");
        Directory.Move(_w.In("held"), _w.In("job", "runs", "gh_1007_1-7"));
        var job = _w.Run("job", ProcessWorld.Processes("d=P")[0], minute: 3);

        Assert.Equal("d=P", _w.Merge("alone", _w.Alone(job, "artifact")).Rows);
        Assert.Equal("a=P@2, c=P, d=P, z=P", Sorted(_w.Merge("out", job).Rows));
        foreach (var command in new Action[] { () => _w.Record(7, job), () => _w.Import(job) })
        {
            command();
            Assert.Equal("a=P@2, c=P, d=P, z=P", Sorted(_w.Line(7)));
            File.Delete(_w.Ledger);
        }
    }

    /// <summary>One killed after its fragment and before its report: the report before it is read in its place, and the fragment beside that says what the merge lacks.</summary>
    [Fact]
    public void What_a_process_ran_that_left_its_fragment_alone_is_said()
    {
        Job("a=F, z=P");
        var job = _w.Run("job/Reports", ProcessWorld.Processes("b=F, y=P")[0], minute: 1, wrote: "fragment");
        _w.MergedOn = ProcessWorld.Gh(7);

        var merged = _w.Merge("out", job);

        Assert.Equal("a=F, z=P", merged.Rows);
        Assert.Contains("ran 2 scenarios, of which 1 failed: b", Assert.Single(merged.Said.Warnings), StringComparison.Ordinal);
        Assert.Contains(merged.Diagnostics, d => merged.Said.Warnings[0].EndsWith(d, StringComparison.Ordinal));
    }

    /// <summary>The other way round <c>record</c> has nothing to go by, and says that the last process there left it nothing.</summary>
    [Theory]
    [InlineData("data")]
    [InlineData("")]
    public void A_folder_whose_last_process_left_no_fragment_is_said_to_lack_it(string wrote)
    {
        Job("a=F, z=P");
        var job = _w.Run("job/Reports", ProcessWorld.Processes("b=F")[0], minute: 1, wrote: wrote);

        var said = _w.Record(7, job);

        Assert.Equal("a=F, z=P", _w.Line(7));
        Assert.Contains($"  ! {job} holds no {HistoryFormat.FragmentFileName} of its own", said.Out, StringComparison.Ordinal);
        // The kept run given by name is what was asked for.
        File.Delete(_w.Ledger);
        Assert.DoesNotContain("  ! ", _w.Record(7, Path.Combine(job, "runs", "gh_1007_1")).Out, StringComparison.Ordinal);
    }

    /// <summary>A folder that somebody moved to where a rotation would have put it holds its own all the same.</summary>
    [Fact]
    public void A_folder_that_looks_like_a_kept_one_does_not_lack_its_fragment()
    {
        Job("a=F, z=P");
        _w.Copied(Job("c=P", from: 1), "runs/gh_1007_1");

        Assert.DoesNotContain("  ! ", _w.Record(7, _w.In("runs")).Out, StringComparison.Ordinal);
    }

    [Fact]
    public void One_that_died_before_its_manifest_is_a_process_of_the_report_it_wrote()
    {
        // Two reports share the folder, and the unit tests' process is the one that died.
        Job("c=P", report: "Contract");
        var job = Job("a=F, b=P", from: 1, report: "Unit");
        File.Delete(Path.Combine(job, RunManifest.FileName));
        Job("c=P", from: 2, report: "Contract");
        Job("b=P", from: 3, report: "Unit");

        Assert.Equal("a=F, b=P", _w.Merge("alone", _w.Alone(job, "artifact", report: "Unit")).Rows);
        Assert.Equal("c=P", _w.Merge("other", _w.Alone(job, "contract", report: "Contract")).Rows);
    }

    /// <summary>With history switched off there is no fragment either, and the report is all that such a process left.</summary>
    [Theory]
    [InlineData(true, "runs/gh_1007_1")]
    [InlineData(false, "nowhere")]
    public void One_that_left_nothing_but_its_report_is_known_by_that(bool keeps, string where)
    {
        void Off(ReportConfigurationOptions options) => (options.HistoryFilePath, options.HistoryRunId, options.KeepRuns) = (null, "gh:1007:1", keeps ? 3 : 0);
        static string? Env(string name) => name == HistoryFormat.EnvironmentVariable ? HistoryFormat.EnvironmentOff : null;
        _w.Run("job/Reports", ProcessWorld.Processes("a=F, b=P, x/1=P, x/2=F")[0], env: Env, set: Off);
        var job = _w.Run("job/Reports", ProcessWorld.Processes("x/2=P")[0], minute: 1, env: Env, set: Off);
        File.Delete(Path.Combine(job, RunManifest.FileName));
        Assert.False(File.Exists(Path.Combine(job, HistoryFormat.FragmentFileName)));
        _w.Run("job/Reports", ProcessWorld.Processes("c=P")[0], minute: 2, env: Env, set: Off);

        Assert.Equal([$"{where} 4 ran 2 failed 3 left: a, x again", $"{(keeps ? where + "-2" : where)} 1 ran 0 failed 1 left: "], ProcessWorld.Before(job));
        Assert.Equal((keeps ? "a=F, b=P, x=P, x=P@2, c=P" : "a=F, c=P", "a=F, c=P"), (_w.Merge("out", job).Rows, _w.Merge("alone", _w.Alone(job, "artifact")).Rows));
    }

    // ─── The files of the one before it are half way out ───────

    [Fact]
    public void One_that_died_between_moving_the_files_and_naming_their_folder_loses_nothing()
    {
        var job = Job("a=F, b=P");
        var staged = Directory.CreateDirectory(Path.Combine(job, "runs", ReportFolders.IncomingPrefix + "gh_1007_1")).FullName;
        foreach (var file in Directory.GetFiles(job))
            File.Move(file, Path.Combine(staged, Path.GetFileName(file)));
        Job("c=P", from: 2);

        Assert.Equal(["runs/gh_1007_1 2 ran 1 failed 2 left: a"], ProcessWorld.Before(job));
        Assert.Equal(("a=F, b=P, c=P", "a=F, c=P"), (_w.Merge("out", job).Rows, _w.Merge("alone", _w.Alone(job, "artifact")).Rows));
    }

    /// <summary>The last process a run is known to have had is the one that ran last, and not the one whose clock was ahead.</summary>
    [Fact]
    public void One_that_died_after_a_clock_went_back_hands_on_the_newest_process()
    {
        Job("a=F, b=P", from: 5);
        Job("a=P", from: 0);
        var job = Job("a=F", from: 6, finishes: false);
        Job("c=P", from: 7);

        Assert.Equal(["runs/gh_1007_1 2 ran 1 failed 1 left: a again", "runs/gh_1007_1-2 1 ran 0 failed 1 left: "], ProcessWorld.Before(job));
        Assert.Equal("a=P@2, b=P, c=P", _w.Merge("out", job).Rows);
    }

    /// <summary>What a process that died had written down of the ones before it holds where one of those is gone since: that one had run a failure again, and nothing else says so.</summary>
    [Fact]
    public void What_a_dead_process_says_of_the_ones_before_it_holds_where_one_of_them_is_gone()
    {
        _w.Run("job", ProcessWorld.Processes("a=F, z=P")[0]);
        _w.Run("job", ProcessWorld.Processes("a=P")[0], minute: 1);
        _w.Run("job", ProcessWorld.Processes("c=P")[0], minute: 2, wrote: "fragment");
        Directory.Delete(_w.In("job", "runs", "gh_1007_1-2"), recursive: true);
        var job = _w.Run("job", ProcessWorld.Processes("d=P")[0], minute: 3);

        Assert.Equal("d=P", _w.Merge("out", _w.Alone(job, "alone")).Rows);
        Assert.Contains("a again", ProcessWorld.Before(job)[0], StringComparison.Ordinal);
    }

    /// <summary>One that died after its report and before its fragment, where nothing is kept: the fragment beside that report is the process's before it, whose failure the report says has passed.</summary>
    [Fact]
    public void A_report_over_an_earlier_processes_fragment_ran_after_it()
    {
        void Run(string processes, int minute, string? wrote = null) => _w.Run("job", [.. ProcessWorld.Processes(processes)[0].Select(did => did with { Ms = 1000 + minute * 100 })], minute: minute, wrote: wrote,
            env: ProcessWorld.Nowhere, set: options => (options.HistoryRunId, options.KeepRuns) = ("gh:1007:1", 0));
        Run("a=F, z=P", 0);
        Run("a=P", 1, wrote: "data");
        Run("c=P", 2);

        Assert.Equal("c=P", _w.Merge("out", _w.Alone(_w.In("job"), "alone")).Rows);
    }

    // ─── Two reports in one folder ─────────────────────────────

    /// <summary>One of two reports in a folder lost its last process, so its report is kept beneath and none is on top: the other's being there does not say that it ran.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_report_whose_last_process_left_none_is_read_from_the_one_kept(bool otherRunsAfter)
    {
        if (!otherRunsAfter)
            Job("c=P", report: "Contract");
        Job("a=F, b=P", from: 1, report: "Unit");
        var job = Job("a=P", from: 2, report: "Unit", finishes: false);
        if (otherRunsAfter)
            Job("c=P", from: 3, report: "Contract");

        var merged = _w.Merge("out", job);

        Assert.Equal("a=F, b=P, c=P", Sorted(merged.Rows));
        var warning = Assert.Single(merged.Said.Warnings);
        Assert.Contains("holds no Unit report", warning, StringComparison.Ordinal);
        Assert.Contains(Path.Combine("runs", "gh_1007_1", "Unit"), warning, StringComparison.Ordinal);
        Assert.Contains(merged.Diagnostics, d => warning.EndsWith(d, StringComparison.Ordinal));
        // One report given by name is that one, whatever its folder kept of another.
        Assert.Equal("c=P", _w.Merge("named", ProcessWorld.DataFileOf(job, "Contract")).Rows);
    }

    /// <summary>A fragment of an older Kronikol does not say which report its process wrote: where that died before its <c>Run.json</c>, it is the one that is there, and no try of another.</summary>
    [Fact]
    public void A_dead_process_of_an_older_Kronikol_is_one_of_the_report_it_left()
    {
        _w.Run("job", ProcessWorld.Processes("a=F, b=P")[0], report: "Unit");
        var fragment = _w.In("job", HistoryFormat.FragmentFileName);
        var root = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(fragment))!.AsObject();
        foreach (var member in new[] { "processId", "report", "testIds", "resultsHash" })
            root.Remove(member);
        File.WriteAllText(fragment, root.ToJsonString());
        File.Delete(_w.In("job", RunManifest.FileName));

        var job = _w.Run("job", ProcessWorld.Processes("c=P")[0], minute: 1);

        Assert.Equal(["nowhere 2 ran 1 failed 2 left: a"], ProcessWorld.Before(job));
        Assert.False(ProcessWorld.Json(ProcessWorld.DataFileOf(job)).ContainsKey("earlierProcesses"));
    }

    /// <summary>What is on top without a <c>Run.json</c> is not always what ran last: here the other report's second process took that away and died, and its first is kept.</summary>
    [Fact]
    public void What_a_dead_process_left_on_top_is_not_taken_for_the_last_one()
    {
        Job("u=F", report: "Unit");
        Job("a=F, b=P", from: 1);
        Job("a=P", from: 2, finishes: false);
        var job = Job("v=P", from: 3, report: "Unit");

        Assert.Equal(["runs/gh_1007_1-2 1 ran 1 failed 1 left: u", "runs/gh_1007_1 2 ran 1 failed 2 left: a"], ProcessWorld.Before(job));
        _w.Record(7, job);
        Assert.Equal(("a=F, b=P, u=F, v=P", "a=F, b=P, u=F, v=P"), (Sorted(_w.Line(7)), Sorted(_w.Merge("out", job).Rows)));
    }

    [Fact]
    public void Two_reports_whose_last_processes_left_none_are_both_read_from_the_ones_kept()
    {
        Job("c=F, d=P", report: "Contract");
        Job("c=P", from: 1, report: "Contract", finishes: false);
        Job("a=F, b=P", from: 2, report: "Unit");
        var job = Job("a=P", from: 3, report: "Unit", finishes: false);
        _w.MergedOn = ProcessWorld.Gh(7);

        var merged = _w.Merge("out", job);

        Assert.Equal("a=F, b=P, c=F, d=P", Sorted(merged.Rows));
        Assert.Equal(["Contract", "Unit"], merged.Said.Warnings.Select(w => w.Contains("Unit.", StringComparison.Ordinal) ? "Unit" : "Contract").Order(StringComparer.Ordinal));
    }

    /// <summary>A report that a step of the job gave another name is its run's last one all the same, and <c>Run.json</c> still says that it was written.</summary>
    [Fact]
    public void A_report_that_was_renamed_where_it_stood_is_not_missing()
    {
        Job("a=F, b=P");
        var job = Job("a=P", from: 1);
        var data = ProcessWorld.DataFileOf(job);
        File.Move(data, Path.Combine(job, "shard-1" + Path.GetExtension(data)));

        var merged = _w.Merge("out", job);

        // And what is kept beneath it goes by the name it had.
        Assert.Equal("a=P@2, b=P", merged.Rows);
        Assert.Empty(merged.Said.Warnings);
    }

    /// <summary>An upload that lacks the report of one name, beside one of another: the report before it is read in its place, though <c>Run.json</c> says that it was written.</summary>
    [Fact]
    public void A_report_that_was_not_uploaded_beside_one_of_another_name_is_missing()
    {
        Job("c=P", report: "Contract");
        Job("a=F, z=P", from: 1, report: "Unit");
        var job = Job("a=F", from: 2, report: "Unit");
        File.Delete(ProcessWorld.DataFileOf(job, "Unit"));

        var merged = _w.Merge("out", job);

        Assert.Equal("a=F, c=P, z=P", Sorted(merged.Rows));
        Assert.Contains("holds no Unit report, though its Run.json lists one", Assert.Single(merged.Said.Warnings), StringComparison.Ordinal);
    }

    /// <summary>On a machine that keeps its workspace the report kept of another run, or of a report nobody writes any more, is not this run's.</summary>
    [Fact]
    public void A_report_kept_of_another_run_beside_one_of_this_never_stands_in()
    {
        static void Keeps(ReportConfigurationOptions options) => options.KeepRuns = 3;
        _w.Run("job/Reports", [new("a", 'F')], run: 5, report: "Unit", set: Keeps);
        _w.Run("job/Reports", [new("a")], run: 6, report: "Unit", set: Keeps, finishes: false);
        var job = _w.Run("job/Reports", [new("c")], run: 7, report: "Contract", set: Keeps);

        var merged = _w.Merge("out", job);

        Assert.Equal("c=P", merged.Rows);
        Assert.Empty(merged.Said.Warnings);
    }
}
