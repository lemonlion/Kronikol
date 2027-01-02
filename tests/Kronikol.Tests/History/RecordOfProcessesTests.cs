using Kronikol.History;
using Kronikol.Reports;

namespace Kronikol.Tests.History;

/// <summary>
/// <c>kronikol history record</c> over a run whose tests ran in several processes (#231, plans/HISTORY_READING_PLAN.md 5.4, 5.5): it reads what a process
/// wrote down of the ones before it as a merge does, so a process whose own fragment was not kept counts in the ledger too, and another suite or
/// target framework in the same folder is a leg and no retry; and one artifact in two folders is one shard.
/// </summary>
[Collection("DiagramsFetcher")]
public class RecordOfProcessesTests : IDisposable
{
    private readonly ProcessWorld _w = new();

    public void Dispose()
    {
        _w.Dispose();
        GC.SuppressFinalize(this);
    }

    /// <summary>The fragments of a folder alone, laid out as they were: what the history action saves of it.</summary>
    private string Saved(string reports, string to)
    {
        foreach (var file in Directory.EnumerateFiles(reports, HistoryFormat.FragmentFileName, SearchOption.AllDirectories))
        {
            var copy = Path.Combine(_w.In(to), Path.GetRelativePath(reports, file));
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            File.Copy(file, copy);
        }
        return _w.In(to);
    }

    // ─── T28: the fragments alone ──────────────────────────────

    [Fact]
    public void A_process_that_was_not_kept_counts_by_what_it_failed()
    {
        static void Set(ReportConfigurationOptions options) => (options.HistoryRunId, options.KeepRuns) = ("build:7", 0);
        _w.Baseline([new("a one"), new("b one"), new("c one"), new("d one")]);
        var job = _w.Run("job", [new("a one", 'F', Error: "boom"), new("b one", 'F'), new("c one")], env: ProcessWorld.Nowhere, set: Set);
        _w.Run("job", [new("b one", Ms: 1100), new("d one")], env: ProcessWorld.Nowhere, set: Set, minute: 1);
        Assert.False(Directory.Exists(Path.Combine(job, "runs")));

        var said = _w.Record(7, Saved(job, "saved"));

        Assert.Equal("a one=F, b one=P@2, d one=P", _w.Line("build:7"));
        Assert.Contains("2 attempts", said.Out, StringComparison.Ordinal);
        Assert.Contains("! 1 scenario(s) an earlier process of this run passed are not in its line", said.Out, StringComparison.Ordinal);
        var line = _w.RunOf("build:7");
        Assert.True(line.Partial);
        Assert.Equal("boom", line.ErrorAt(0));
        // What it called nobody knows, which is not the same as nothing.
        Assert.Equal("", line.ShapeSetAt(0));
        Assert.Null(line.CallsAt(0));
        Assert.Equal(0, line.CallsAt(1));
        // The merge of the same folder has the same scenarios.
        Assert.Equal("a one=F, b one=P@2, d one=P", _w.Merge("out", job).Rows);
    }

    /// <summary>The host's own threshold is in each fragment, and until 5.39.1 a run of two processes lost it: it was judged by the default, a tenth.</summary>
    [Fact]
    public void A_retried_run_is_judged_by_the_hosts_threshold()
    {
        static void MostOfIt(ReportConfigurationOptions options) => options.HistoryPartialThreshold = 0.6;
        _w.Baseline([new("a one"), new("b one"), new("c one"), new("d one")]);
        _w.Run("job", [new("a one", 'F'), new("b one")], set: MostOfIt);
        _w.Record(7, _w.Run("job", [new("a one")], minute: 1, set: MostOfIt));

        Assert.Equal("a one=P@2, b one=P", _w.Line(7));
        Assert.False(_w.RunOf("gh:1007:1").Partial);
    }

    /// <summary>With the fragments of a Kronikol before 5.39.1 as well, which name their host and no process before them.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Another_target_framework_in_the_same_folder_is_a_leg(bool older)
    {
        var job = _w.Run("job", [new("a one", 'F'), new("b one")], host: "net8.0 linux x64");
        _w.Run("job", [new("a one"), new("b one")], minute: 1);
        if (older)
            ProcessWorld.AsAnOlderLibraryWroteIt(job);

        _w.Record(7, Saved(job, "saved"));

        // By host: net10.0's stand before net8.0's, in this run and in one that ends the other way round.
        Assert.Equal("a one=P, a one=F, b one=P, b one=P", _w.Line(7));
        Assert.Equal(2, _w.RunOf("gh:1007:1").Shards);
        var next = _w.Run("next", [new("a one"), new("b one")], run: 8, host: "net8.0 linux x64");
        _w.Run("next", [new("a one", 'F'), new("b one")], run: 8, minute: 1);
        if (older)
            ProcessWorld.AsAnOlderLibraryWroteIt(next);
        _w.Record(8, Saved(next, "saved8"));
        Assert.Equal("a one=F, a one=P, b one=P, b one=P", _w.Line(8));
    }

    [Fact]
    public void Another_suite_in_the_same_folder_is_a_run_of_its_own()
    {
        var job = _w.Run("job", [new("a one", 'F'), new("b one")], suite: "Alpha.Tests");
        _w.Run("job", [new("a one"), new("c one")], minute: 1, suite: "Beta.Tests");

        var said = _w.Record(7, Saved(job, "saved"));

        Assert.Equal("a one=F, b one=P", _w.Line(7, "Alpha.Tests"));
        Assert.Equal("a one=P, c one=P", _w.Line(7, "Beta.Tests"));
        Assert.DoesNotContain("left alone", said.Out, StringComparison.Ordinal);
    }

    [Fact]
    public void Two_runs_two_days_apart_are_two_whatever_their_id_says()
    {
        static void Set(ReportConfigurationOptions options) => (options.HistoryRunId, options.KeepRuns) = ("pipeline::1", 3);
        var job = _w.Run("job", [new("a one", 'F')], run: 7, env: ProcessWorld.Nowhere, set: Set);
        _w.Run("job", [new("a one")], run: 9, env: ProcessWorld.Nowhere, set: Set);

        _w.Record(9, job);

        Assert.Equal("a one=P", _w.Line("pipeline::1"));
    }

    [Fact]
    public void A_process_whose_own_fragment_is_there_as_well_is_counted_once()
    {
        // Two shards one after the other on an agent that keeps its workspace, each job saving its fragment.
        static void Set(ReportConfigurationOptions options) => (options.HistoryRunId, options.KeepRuns) = ("build:7", 0);
        var agent = _w.Run("agent", [new("a one", 'F'), new("b one")], env: ProcessWorld.Nowhere, set: Set);
        Saved(agent, "saved/shard1");
        _w.Run("agent", [new("c one")], env: ProcessWorld.Nowhere, set: Set, minute: 1);
        Saved(agent, "saved/shard2");

        _w.Record(7, _w.In("saved"));

        Assert.Equal("a one=F, b one=P, c one=P", _w.Line("build:7"));
    }

    /// <summary>A leg that failed nothing, and whose fragment nobody kept, has no line of its own to say so in: the run's line is not whole, and record says what it lacks.</summary>
    [Theory]
    [InlineData(ProcessWorld.Suite, "net8.0 linux x64", "! 2 scenario(s) an earlier process of this run passed are not in its line", true)]
    [InlineData("Alpha.Tests", "net10.0 linux x64", "! 2 scenario(s) an earlier process of this run passed are in no line: its suite is Alpha.Tests", false)]
    public void A_leg_that_failed_nothing_and_was_not_kept_is_said(string suite, string host, string said, bool partial)
    {
        static void Set(ReportConfigurationOptions options) => (options.HistoryRunId, options.KeepRuns) = ("gh:1007:1", 0);
        _w.Baseline([new("a one"), new("b one"), new("c one")]);
        _w.Run("job", [new("a one"), new("b one")], suite: suite, host: host, env: ProcessWorld.Nowhere, set: Set);
        var job = _w.Run("job", [new("a one"), new("b one"), new("c one")], minute: 1, env: ProcessWorld.Nowhere, set: Set);

        Assert.Contains(said, _w.Record(7, job).Out, StringComparison.Ordinal);
        Assert.Equal("a one=P, b one=P, c one=P", _w.Line(7));
        Assert.Equal(partial, _w.RunOf("gh:1007:1").Partial);
    }

    /// <summary>One whose files were kept and that nobody handed over is said to be there, and not to be gone.</summary>
    [Theory]
    [InlineData(true, "is in runs/gh_1007_1, which was not given")]
    [InlineData(false, "was not kept")]
    public void Where_the_missing_fragment_is_is_said(bool kept, string said)
    {
        var job = _w.Run("job", [new("a one", 'F'), new("b one")], env: kept ? null : ProcessWorld.Nowhere, set: o => { if (!kept) (o.HistoryRunId, o.KeepRuns) = ("gh:1007:1", 0); });
        _w.Run("job", [new("c one")], minute: 1, env: kept ? null : ProcessWorld.Nowhere, set: o => { if (!kept) (o.HistoryRunId, o.KeepRuns) = ("gh:1007:1", 0); });

        Assert.Contains(said, _w.Record(7, _w.TopFragment(job, "saved")).Out, StringComparison.Ordinal);
    }

    [Fact]
    public void A_process_that_two_fragments_name_and_nobody_gave_counts_once()
    {
        // Three shards one after the other on an agent that keeps its workspace, of which the first one's upload is missing.
        static void Set(ReportConfigurationOptions options) => (options.HistoryRunId, options.KeepRuns) = ("gh:1007:1", 0);
        var agent = _w.Run("agent", [new("a one", 'F'), new("b one")], env: ProcessWorld.Nowhere, set: Set);
        _w.Run("agent", [new("c one")], env: ProcessWorld.Nowhere, set: Set, minute: 1);
        _w.TopFragment(agent, "saved/shard2");
        _w.Run("agent", [new("d one")], env: ProcessWorld.Nowhere, set: Set, minute: 2);
        _w.TopFragment(agent, "saved/shard3");

        Assert.Contains("! 1 scenario(s) an earlier process of this run passed", _w.Record(7, _w.In("saved")).Out, StringComparison.Ordinal);
        Assert.Equal("a one=F, c one=P, d one=P", _w.Line(7));
    }

    /// <summary>The unit tests' report and the contract tests', which have a test in common and share the folder's one fragment: one's pass is no second try of the other's failure.</summary>
    [Fact]
    public void Another_reports_process_is_no_try_of_this_one()
    {
        var job = _w.Run("job", [new("a one", 'F', Id: "a"), new("b one", Id: "b")], report: "Unit");
        _w.Run("job", [new("a one", Id: "a")], minute: 1, report: "Contract");

        _w.Record(7, job);

        Assert.Equal("a one=F, a one=P", string.Join(", ", _w.Line(7).Split(", ").Order(StringComparer.Ordinal)));
        // Nor is one's failure what became of the other's pass, which its own second process left where it was kept.
        var other = _w.Run("other", [new("a one", Id: "a"), new("b one", Id: "b")], run: 8, report: "Unit");
        _w.Run("other", [new("b one", Id: "b")], run: 8, minute: 1, report: "Unit");
        _w.Run("other", [new("a one", 'F', Id: "a")], run: 8, minute: 2, report: "Contract");
        _w.Record(8, other);
        Assert.Equal("a one=F, a one=P, b one=P", string.Join(", ", _w.Line(8).Split(", ").Order(StringComparer.Ordinal)));
    }

    /// <summary>A host that keeps durations out of its history. Its fragments say nothing of how long a test took, which is not that it took no time, and they are their processes' all the same.</summary>
    [Fact]
    public void A_fragment_without_durations_is_its_processes_all_the_same()
    {
        static void Without(ReportConfigurationOptions options) => options.HistoryDurations = false;
        _w.Run("job", ProcessWorld.Processes("a=F, b=P")[0], set: Without);
        var job = _w.Run("job", ProcessWorld.Processes("a=P")[0], minute: 1, set: Without);

        foreach (var command in new Func<ProcessWorld.Said>[] { () => _w.Record(7, job), () => _w.Import(job) })
        {
            command();
            Assert.Equal(("a=P@2, b=P", 1), (_w.Line(7), _w.RunOf("gh:1007:1").Shards));
            File.Delete(_w.Ledger);
        }
        // And its report, which says how long each test took, is the same process's as the fragment beside it.
        var merged = _w.Merge("out", job);
        Assert.Equal("a=P@2, b=P", merged.Rows);
        Assert.Empty(merged.Said.Warnings);
    }

    /// <summary>Kept runs given by name with nothing on top of them: the one that ran last stands for the others, whatever its clock said.</summary>
    [Fact]
    public void Of_kept_runs_the_last_is_the_one_that_ran_last()
    {
        var job = _w.Run("job", [new("a one", 'F'), new("b one")], minute: 5);
        _w.Run("job", [new("a one", Ms: 1100)], minute: 0);
        _w.Run("job", [new("c one")], minute: 6);
        string[] kept = [Path.Combine(job, "runs", "gh_1007_1"), Path.Combine(job, "runs", "gh_1007_1-2")];

        _w.Record(7, kept);
        Assert.Equal("a one=P@2, b one=P", _w.Line(7));
        File.Delete(_w.Ledger);
        _w.Import(kept);
        Assert.Equal("a one=P@2, b one=P", _w.Line(7));
    }

    /// <summary>The last process was an older Kronikol's, whose fragment does not say which report it wrote: it is the next try of the ones beneath it all the same.</summary>
    [Fact]
    public void A_last_process_of_an_older_Kronikol_is_a_try_like_any_other()
    {
        foreach (var (did, minute) in new[] { ("a=F, z=P", 0), ("b=F", 1), ("a=P", 2) })
            _w.Run("job", ProcessWorld.Processes(did)[0], minute: minute);
        ProcessWorld.AsAnOlderLibraryWroteIt(_w.In("job"), lastAlone: true);

        _w.Record(7, _w.In("job"));
        Assert.Equal(("a=P@2, z=P, b=F", 1), (_w.Line(7), _w.RunOf("gh:1007:1").Shards));
        File.Delete(_w.Ledger);
        _w.Import(_w.In("job"));
        Assert.Equal(("a=P@2, z=P, b=F", 1), (_w.Line(7), _w.RunOf("gh:1007:1").Shards));
    }

    // ─── T24: copies ───────────────────────────────────────────

    [Fact]
    public void One_artifact_in_two_folders_is_one_shard()
    {
        var job = _w.Run("job", [new("a one", 'F'), new("b one")]);
        _w.Run("job", [new("a one"), new("c one")], minute: 1);
        // The first copy in path order lost its runs/ on the way: the one that has them is read.
        File.Copy(Path.Combine(job, HistoryFormat.FragmentFileName), Path.Combine(Directory.CreateDirectory(_w.In("artifacts", "first")).FullName, HistoryFormat.FragmentFileName));
        _w.Copied(job, "artifacts/second");
        _w.Run("artifacts/other", [new("d one")]);

        var said = _w.Record(7, _w.In("artifacts"));

        Assert.Equal("a one=P@2, b one=P, c one=P, d one=P", _w.Line(7));
        Assert.Equal(2, _w.RunOf("gh:1007:1").Shards);
        Assert.Contains($"left out   {Path.Combine(_w.In("artifacts", "first"), HistoryFormat.FragmentFileName)}", said.Out, StringComparison.Ordinal);
    }

    [Fact]
    public void Two_shards_that_differ_in_anything_are_two()
    {
        _w.Run("artifacts/first", [new("a one", Ms: 5)]);
        _w.Run("artifacts/second", [new("a one", Ms: 6)]);

        var said = _w.Record(7, _w.In("artifacts"));

        Assert.Equal("a one=P, a one=P", _w.Line(7));
        Assert.DoesNotContain("left out", said.Out, StringComparison.Ordinal);
    }

    [Fact]
    public void A_jobs_fragment_that_lies_under_another_folders_runs_as_well_is_still_that_jobs()
    {
        // The second job found the first one's folder on its runner, so its rotation kept the first one's files beneath its own.
        var runner = _w.Run("runner", [new("a one", 'F', Id: "a"), new("b one", Id: "b")]);
        _w.Copied(runner, "artifacts/first");
        _w.Run("runner", [new("a one", Id: "a", Ms: 1100)], minute: 1);
        _w.Copied(runner, "artifacts/second");

        _w.Record(7, _w.In("artifacts"));

        // What failed in the first job failed: beneath the second's it reads as retried there, which is the plan's stated limit. What the first alone ran is
        // the first's, and counts there, as it does in a merge of the two.
        Assert.Equal("a one=F, a one=P@2, b one=P", _w.Line(7));
        Assert.Equal("a one=F, a one=P@2, b one=P", string.Join(", ", _w.Merge("out", _w.In("artifacts")).Rows.Split(", ").Order(StringComparer.Ordinal)));
    }
}
