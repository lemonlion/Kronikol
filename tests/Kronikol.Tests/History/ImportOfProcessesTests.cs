using Kronikol.History;
using Kronikol.Reports;

namespace Kronikol.Tests.History;

/// <summary>
/// <c>kronikol history import</c> over reports whose run took several processes (#231, plans/HISTORY_READING_PLAN.md 5.4): it makes of them the line that
/// <c>history record</c> makes of the fragments and a merge of the reports, what a report writes down of a process that is not there included.
/// </summary>
[Collection("DiagramsFetcher")]
public class ImportOfProcessesTests : IDisposable
{
    private readonly ProcessWorld _w = new();

    public void Dispose()
    {
        _w.Dispose();
        GC.SuppressFinalize(this);
    }

    private static void NotKept(ReportConfigurationOptions options) => (options.HistoryRunId, options.KeepRuns) = ("gh:1007:1", 0);

    private string Job(string processes, string? suite = ProcessWorld.Suite, double from = 0, bool keeps = false, string host = "net10.0 linux x64", string folder = "job")
    {
        foreach (var (process, n) in ProcessWorld.Processes(processes).Select((process, n) => (process, n)))
            _w.Run(folder, process, minute: from + n, suite: suite, host: host, env: keeps ? null : ProcessWorld.Nowhere, set: keeps ? null : NotKept);
        return _w.In(folder);
    }

    /// <summary>What each of the three makes of one folder, whole or its reports alone.</summary>
    [Theory]
    [InlineData("a=P, b=F | c=P", false, "b=F, c=P")]
    [InlineData("a=P, b=F | b=P", false, "b=P@2")]
    [InlineData("a=F, b=F | b=P | c=P", false, "a=F, c=P")]
    [InlineData("a=P, b=F | b=P", true, "a=P, b=P@2")]
    [InlineData("x/1=S, x/2=F | x/1=P", true, "x=P, x=F")]
    public void A_line_made_of_the_reports_is_the_one_made_of_the_fragments(string processes, bool keeps, string expected)
    {
        var job = Job(processes, keeps: keeps);
        _w.Record(7, job);
        var recorded = (_w.Line(7), _w.RunOf("gh:1007:1").Partial);
        File.Delete(_w.Ledger);
        // Its reports alone, which is what is left of a run nobody recorded.
        foreach (var fragment in Directory.EnumerateFiles(job, HistoryFormat.FragmentFileName, SearchOption.AllDirectories).ToList())
            File.Delete(fragment);

        var said = _w.Import(job);

        Assert.Equal(expected, _w.Line(7));
        Assert.Equal(recorded, (_w.Line(7), _w.RunOf("gh:1007:1").Partial));
        Assert.Equal(expected, _w.Merge("out", job).Rows);
        Assert.Equal(!keeps, said.Out.Contains("scenario(s) an earlier process of this run passed", StringComparison.Ordinal));
    }

    [Fact]
    public void What_another_suites_process_failed_is_imported_under_that_suite()
    {
        Job("a=F, b=P", suite: "Alpha.Tests");
        var job = Job("c=P, d=P", from: 1);

        var said = _w.Import(job);

        Assert.Equal(("a=F", "c=P, d=P"), (_w.Line(7, "Alpha.Tests"), _w.Line(7)));
        Assert.True(_w.RunOf("gh:1007:1", "Alpha.Tests").Partial);
        Assert.Contains("2 run(s) imported", said.Out, StringComparison.Ordinal);
        // Two projects' features of one name stand by their projects' names.
        Assert.Equal("a=F, c=P, d=P", _w.Merge("out", job).Rows);
    }

    /// <summary>
    /// A test that never ended, on a host that has such reported as failed, is a failure to the process that wrote it down and a result nobody knows in a line: the process is known in
    /// its report all the same, so what it ran is counted once and a retry of it is one.
    /// </summary>
    [Fact]
    public void A_process_with_a_test_that_never_ended_is_known_in_its_report()
    {
        var job = Job("a=F, k=X, z=P | a=P", keeps: true);
        _w.Record(7, job);
        var recorded = _w.Line(7);
        File.Delete(_w.Ledger);
        foreach (var fragment in Directory.EnumerateFiles(job, HistoryFormat.FragmentFileName, SearchOption.AllDirectories).ToList())
            File.Delete(fragment);

        var said = _w.Import(job);

        Assert.Equal("a=P@2, k=?, z=P", recorded);
        Assert.Equal(recorded, _w.Line(7));
        Assert.DoesNotContain("  ! ", said.Out, StringComparison.Ordinal);
    }

    /// <summary>One whose own report is there as well, wherever that is, is that report's.</summary>
    [Fact]
    public void A_process_whose_own_report_is_there_is_imported_once()
    {
        _w.Alone(Job("a=F, b=P", suite: "Alpha.Tests"), "in/alpha");
        _w.Alone(Job("c=P, d=P", from: 1), "in/shop");

        _w.Import(_w.In("in"));

        Assert.Equal(("a=F, b=P", "c=P, d=P"), (_w.Line(7, "Alpha.Tests"), _w.Line(7)));
    }

    /// <summary>
    /// Two reports share the folder, so that a third process of one wrote over the second's: what that one ran again of the first is known by its word alone, and holds though the
    /// other report names it too.
    /// </summary>
    [Theory]
    [InlineData("a=P", "c=P, z=P", true)]
    [InlineData("a=F", "a=F@2, c=P, z=P", false)]
    public void What_a_process_that_two_reports_name_ran_again_did(string second, string expected, bool lacks)
    {
        foreach (var (did, report, minute) in new[] { ("a=F, z=P", "Unit", 0), (second, "Unit", 1), ("c=P", "Contract", 2), ("z=P", "Unit", 3), ("c=P", "Contract", 4) })
            _w.Run("job", ProcessWorld.Processes(did)[0], minute: minute, report: report);

        var said = _w.Import(_w.In("job"));

        Assert.Equal(expected, Sorted(_w.Line(7)));
        // And that is all that is missing: both reports on top are there, and what the kept one passed ran again.
        Assert.Equal(lacks, said.Out.Contains("! 1 scenario(s) an earlier process of this run passed are not in its line", StringComparison.Ordinal));
        Assert.Equal(lacks, said.Out.Contains("  ! ", StringComparison.Ordinal));
    }

    /// <summary>One of an older Kronikol has no number, and ran when its clock says.</summary>
    [Fact]
    public void An_older_Kronikols_process_ran_when_its_clock_says()
    {
        _w.Run("job", ProcessWorld.Processes("s=P")[0]);
        _w.Run("job", ProcessWorld.Processes("t=P")[0], minute: 1, suite: "Alpha.Tests");
        _w.Run("job", ProcessWorld.Processes("t=F")[0], minute: 2, suite: "Alpha.Tests");
        ProcessWorld.AsAnOlderLibraryWroteIt(_w.In("job"), lastAlone: true);
        _w.Run("job", ProcessWorld.Processes("s=P")[0], minute: 3);

        _w.Import(_w.In("job"));

        Assert.Equal(("t=F", "s=P"), (_w.Line(7, "Alpha.Tests"), _w.Line(7)));
    }

    /// <summary>The last process of one of two reports died before it wrote anything: what an earlier one failed is in the list of the one that is kept, and nowhere else.</summary>
    [Fact]
    public void What_the_kept_report_of_a_name_that_is_not_on_top_writes_down_is_imported()
    {
        foreach (var (did, report, minute, wrote) in new[] { ("a=F, z=P", "Alone", 0, null), ("u=P", "Unit", 1, null), ("z=P", "Alone", 2, null), ("z=P", "Alone", 3, "") })
            _w.Run("job", ProcessWorld.Processes(did)[0], minute: minute, report: report, wrote: wrote);

        _w.Import(_w.In("job"));

        Assert.Equal("a=F, u=P, z=P", Sorted(_w.Line(7)));
        Assert.Equal("a=F, u=P, z=P", Sorted(_w.Merge("out", _w.In("job")).Rows));
    }

    /// <summary>The data file a run writes by default is no merge's, and an import reads it: it names the processes before it as the other does.</summary>
    [Fact]
    public void A_standard_data_file_given_alone_names_the_processes_before_it()
    {
        static void Standard(ReportConfigurationOptions options) => options.GenerateMergeableData = false;
        _w.Run("job", ProcessWorld.Processes("a=F, z=P")[0], set: Standard);
        Assert.False(ProcessWorld.Json(ProcessWorld.DataFileOf(_w.In("job"))).ContainsKey("earlierProcesses"));
        _w.Run("job", ProcessWorld.Processes("c=P")[0], minute: 1, set: Standard);

        var said = _w.Import(_w.Alone(_w.In("job"), "artifact"));

        Assert.Equal("a=F, c=P", _w.Line(7));
        Assert.Contains("! 1 scenario(s) an earlier process of this run passed", said.Out, StringComparison.Ordinal);
    }

    private static string Sorted(string rows) => string.Join(", ", rows.Split(", ").Order(StringComparer.Ordinal));

    /// <summary>
    /// A process that was killed after its fragment and before its report: what it ran is in the fragment, and in the line, as it is in the one that is made of the fragments. So where nothing is
    /// kept of an earlier process, whose report then stands beside that fragment.
    /// </summary>
    [Theory]
    [InlineData("a=P, z=P", "q=F", "a=P, q=F, z=P", true)]
    [InlineData("a=F, z=P", "a=P", "a=P@2, z=P", true)]
    [InlineData("a=P, z=P", "a=F", "a=F, z=P", true)]
    [InlineData("a=F, z=P", "a=P", "a=P@2, z=P", false)]
    public void What_a_process_left_no_report_of_is_imported_from_its_fragment(string first, string last, string expected, bool keeps)
    {
        void Run(Did[] did, int minute, string? wrote = null) =>
            _w.Run("job", did, minute: minute, wrote: wrote, env: keeps ? null : ProcessWorld.Nowhere, set: keeps ? null : options => (options.HistoryRunId, options.KeepRuns) = ("gh:1007:1", 0));
        Run(ProcessWorld.Processes(first)[0], 0);
        Run([.. ProcessWorld.Processes(last)[0].Select(did => did with { Ms = 1100 })], 1, wrote: "fragment");

        if (keeps)
        {
            _w.Record(7, _w.In("job"));
            Assert.Equal(expected, Sorted(_w.Line(7)));
            File.Delete(_w.Ledger);
        }
        _w.Import(_w.In("job"));
        Assert.Equal(expected, Sorted(_w.Line(7)));
        Assert.Equal(1, _w.RunOf("gh:1007:1").Shards);
    }

    /// <summary>The same of a process of another project than the one whose report is kept there: its run is a line of its own.</summary>
    [Fact]
    public void A_process_of_another_project_that_left_its_fragment_alone_is_imported()
    {
        _w.Run("job", ProcessWorld.Processes("a=P, z=P")[0], suite: "Alpha.Tests");
        _w.Run("job", ProcessWorld.Processes("t=F")[0], minute: 1, wrote: "fragment");

        foreach (var command in new[] { () => _w.Record(7, _w.In("job")), () => _w.Import(_w.In("job")) })
        {
            command();
            Assert.Equal(("a=P, z=P", "t=F"), (_w.Line(7, "Alpha.Tests"), _w.Line(7)));
            File.Delete(_w.Ledger);
        }
        // Where one project is asked for, the other's is left alone.
        _w.Import(_w.In("job"), "--suite", "Alpha.Tests");
        Assert.Equal("a=P, z=P", _w.Line(7, "Alpha.Tests"));
        Assert.Empty(HistoryLedgerReader.Read(_w.Ledger, 0).Ledger!.Runs(ProcessWorld.Suite));
    }

    /// <summary>Nor is what such a process ran taken for what another leg's did, which passed the same test in the same time: here it is the pass that ends a failure.</summary>
    [Fact]
    public void A_fragment_that_was_left_alone_is_none_of_another_legs_reports()
    {
        _w.Run("in/one", [new("a", 'F', Id: "a1"), new("z", Id: "z1")]);
        _w.Run("in/one", [new("a", Id: "a1", Ms: 500)], minute: 1, wrote: "fragment");
        _w.Run("in/other", [new("a", Id: "a1", Ms: 500), new("z", Id: "z1", Ms: 900)], minute: 2);

        _w.Import(_w.In("in"));

        Assert.Equal("a=P, a=P@2, z=P, z=P", Sorted(_w.Line(7)));
    }

    /// <summary>A report whose fragment is gone, of a test that took half a millisecond: by the time it took the process is known, and the report says that in seconds.</summary>
    [Fact]
    public void A_time_of_half_a_millisecond_is_the_same_in_a_report_as_in_its_run()
    {
        // In seconds, times a thousand, this one comes to a little less than the half.
        Did Half(string name, char result) => new(name, result, Id: name) { With = scenario => scenario.Duration = TimeSpan.FromTicks(5_005_000) };
        _w.Run("job", [Half("a", 'F'), Half("z", 'P')]);
        _w.Run("job", [new("a", Id: "a")], minute: 1);
        foreach (var fragment in Directory.GetFiles(_w.In("job"), HistoryFormat.FragmentFileName, SearchOption.AllDirectories))
            File.Delete(fragment);

        _w.Import(_w.In("job"));

        Assert.Equal("a=P@2, z=P", Sorted(_w.Line(7)));
    }

    /// <summary>
    /// Two projects that write one report name into one folder, and the retry of the first is not among the files. What it ran again the other project's report says, which is on top: so the
    /// first one's line is the one <c>record</c> and a merge come to.
    /// </summary>
    [Theory]
    [InlineData("t=F, z=P", "t=P", "z=P", true)]
    [InlineData("t=P, z=P", "t=F", "t=F, z=P", false)]
    public void A_report_kept_beneath_another_projects_is_read_with_what_that_one_knows_of_it(string first, string second, string expected, bool lacks)
    {
        _w.Run("job", ProcessWorld.Processes(first)[0]);
        _w.Run("job", [.. ProcessWorld.Processes(second)[0].Select(did => did with { Ms = 1100 })], minute: 1);
        _w.Run("job", [new("m")], minute: 2, suite: "Alpha.Tests");
        Directory.Delete(_w.In("job", "runs", "gh_1007_1-2"), recursive: true);

        foreach (var command in new[] { () => _w.Record(7, _w.In("job")), () => _w.Import(_w.In("job")) })
        {
            command();
            Assert.Equal((expected, lacks, "m=P", false), (Sorted(_w.Line(7)), _w.RunOf("gh:1007:1").Partial, _w.Line(7, "Alpha.Tests"), _w.RunOf("gh:1007:1", "Alpha.Tests").Partial));
            File.Delete(_w.Ledger);
        }
    }

    [Fact]
    public void Another_target_frameworks_failures_are_a_leg()
    {
        Job("a=F, b=P", host: "net8.0 linux x64");
        var job = Job("a=P, b=P", from: 1);

        _w.Import(job);

        Assert.Equal("a=F, a=P, b=P", string.Join(", ", _w.Line(7).Split(", ").Order(StringComparer.Ordinal)));
    }
}
