using System.Text.Json.Nodes;
using Kronikol.History;
using Kronikol.Reports;

namespace Kronikol.Tests.History;

/// <summary>
/// Which process of a run is which (#231, plans/HISTORY_READING_PLAN.md 5.1, 5.2). A merge, <c>history record</c> and <c>history import</c> are given the files of several
/// jobs of one run, in any combination, and each process has to count once: not at all, and a failure is lost; twice, and a test that recovered stays red.
/// Until its independent review the release told processes apart by the second they ended in, and two shards that ended together lost one's failure.
/// </summary>
[Collection("DiagramsFetcher")]
public class ProcessesToldApartTests : IDisposable
{
    private readonly ProcessWorld _w = new();

    public void Dispose()
    {
        _w.Dispose();
        GC.SuppressFinalize(this);
    }

    /// <summary>A host's own run id, on a provider Kronikol does not detect, which keeps <paramref name="keep"/> runs.</summary>
    private static Action<ReportConfigurationOptions> Build(string id, int keep = 0) => options => (options.HistoryRunId, options.KeepRuns) = (id, keep);

    /// <summary>The processes of a text, one after the other in one folder, a minute apart unless <paramref name="minutes"/> says when each ended.</summary>
    private string Job(string folder, string processes, bool keeps = true, double[]? minutes = null, string? suite = ProcessWorld.Suite, double from = 0)
    {
        var all = ProcessWorld.Processes(processes);
        for (var n = 0; n < all.Length; n++)
            _w.Run(folder, all[n], minute: minutes?[n] ?? from + n, suite: suite, env: keeps ? null : ProcessWorld.Nowhere, set: keeps ? null : Build("gh:1007:1"));
        return _w.In(folder);
    }

    private static string Sorted(string rows) => string.Join(", ", rows.Split(", ").Order(StringComparer.Ordinal));

    // ─── Two that ended in one second ──────────────────────────

    /// <summary>What one shard's two processes ran, what the other's did, whose first ended in the second that one's first did, what of the run is red, and how many passes nobody gave.</summary>
    public static TheoryData<string, string, string, int> EndedTogether => new()
    {
        { "a=F, b=P | c=P", "d=P, e=P", "a=F", 1 },
        { "a=F, b=P | c=P", "d=P, e=P, f=P", "a=F", 1 },
        { "a=F, b=P | c=P", "d=F, e=P | f=P", "a=F, d=F", 2 },
        { "a=F, b=P | c=P", "a=P, b=P, c=P", "a=F", 1 },
        { "a=P, b=P | c=P", "d=P, e=P", "", 2 }
    };

    [Theory]
    [MemberData(nameof(EndedTogether))]
    public void Two_shards_whose_first_processes_ended_together_lose_nothing_of_either(string one, string other, string red, int passes)
    {
        // The reports alone, as the wiki's recipe uploads them, and nothing kept of an earlier process.
        foreach (var (shard, processes) in new[] { ("one", one), ("other", other) })
        {
            var job = Job(shard, processes, keeps: false);
            _w.Alone(job, "reports/" + shard);
            _w.TopFragment(job, "fragments/" + shard);
        }

        var merged = _w.Merge("out", _w.In("reports"));

        Assert.Equal(red, ProcessWorld.Red(merged.Rows));
        Assert.Equal(passes, merged.Said.Warnings.Sum(w => w.Contains("2 scenarios that it alone passed", StringComparison.Ordinal) ? 2 : w.Contains("1 scenario that it alone passed", StringComparison.Ordinal) ? 1 : 0));
        var recorded = _w.Record(7, _w.In("fragments"));
        Assert.Equal(red, ProcessWorld.Red(_w.Line(7)));
        Assert.Contains($"! {passes} scenario(s) an earlier process of this run passed", recorded.Out, StringComparison.Ordinal);
        File.Delete(_w.Ledger);
        _w.Import(_w.In("reports"));
        Assert.Equal(red, ProcessWorld.Red(_w.Line(7)));
    }

    /// <summary>The same where the first one's report is gone and only its second process's names it: the other leg's, which looks like it, is not taken for it, and what it passed is missing.</summary>
    [Fact]
    public void A_leg_that_looks_like_a_missing_process_is_not_taken_for_it()
    {
        _w.Run("one", [new("a", 'F', Id: "a1", Ms: 1000), new("b", Id: "b1", Ms: 1000)]);
        _w.Alone(_w.Run("one", [new("c", Id: "c1")], minute: 1), "in/one");
        _w.Alone(_w.Run("other", [new("a", 'F', Id: "a1", Ms: 1100), new("b", 'S', Id: "b1", Ms: 0)]), "in/other");

        var merged = _w.Merge("out", _w.In("in"));

        Assert.Equal("a=F, a=F, b=S, c=P", Sorted(merged.Rows));
        Assert.Contains("1 scenario that it alone passed is missing", Assert.Single(merged.Said.Warnings), StringComparison.Ordinal);
    }

    /// <summary>Two legs of a matrix that failed the same tests and ended together: how long they took tells them apart, where the files of both are there.</summary>
    [Fact]
    public void Two_legs_that_failed_the_same_tests_in_one_second_are_two()
    {
        _w.Run("in/one", [new("a", 'F', Id: "a1", Ms: 1000), new("b", 'F', Id: "b1", Ms: 1000)]);
        _w.Run("in/one", [new("c", Id: "c1")], minute: 1);
        _w.Run("in/other", [new("a", 'F', Id: "a1", Ms: 1100), new("b", 'F', Id: "b1", Ms: 1200)]);

        Assert.Equal("a=F, a=F, b=F, b=F, c=P", Sorted(_w.Merge("out", _w.In("in")).Rows));
        _w.Record(7, _w.In("in"));
        Assert.Equal("a=F, a=F, b=F, b=F, c=P", Sorted(_w.Line(7)));
        File.Delete(_w.Ledger);
        _w.Import(_w.In("in"));
        Assert.Equal("a=F, a=F, b=F, b=F, c=P", Sorted(_w.Line(7)));
    }

    /// <summary>A merge is merged again with the report of another shard: one that ended when the first one's process did, or that ran the same tests to the same end two minutes later.</summary>
    [Theory]
    [InlineData("d=P, e=P", 0, "a=F, c=P, d=P, e=P")]
    [InlineData("a=F, b=P", 2, "a=F, a=F, b=P, c=P")]
    public void A_merge_of_a_merge_loses_nothing_of_a_shard_that_looks_like_another(string other, double minute, string expected)
    {
        var first = _w.Merge("first", _w.Alone(Job("one", "a=F, b=P | c=P"), "alone"));

        Assert.Equal(expected, Sorted(_w.Merge("second", first.Folder, _w.Alone(Job("other", other, from: minute), "alone-other")).Rows));
    }

    /// <summary>Two legs of a matrix whose last steps skipped everything, in one second: nothing tells those apart, and what tells the legs apart is what the steps before them ran.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Two_shards_whose_last_processes_look_alike_are_two(bool alone)
    {
        foreach (var (shard, processes) in new[] { ("one", "x=F, y=P, z=P | x=S, y=S, z=S"), ("other", "x=P, y=F, z=P | x=S, y=S, z=S") })
            _ = alone ? _w.Alone(Job(shard, processes), "in/" + shard) : _w.Copied(Job(shard, processes), "in/" + shard);

        Assert.Equal("x=F, y=F", ProcessWorld.Red(_w.Merge("out", _w.In("in")).Rows));
    }

    /// <summary>
    /// The same of files an older Kronikol wrote, which name no process before their own, read by a tool that was upgraded first: what lies beneath the two says that they are two. A copy of
    /// one, with what lies beneath it or without, is a copy still.
    /// </summary>
    [Theory]
    [InlineData("x=S, y=S, z=S", false)]
    [InlineData("i=S, j=S", false)]
    [InlineData("x=S, y=S, z=S", true)]
    [InlineData("i=S, j=S", true)]
    public void Two_shards_of_an_older_Kronikol_whose_last_processes_look_alike_are_two(string last, bool saysItsRun)
    {
        foreach (var (shard, first) in new[] { ("one", "x=F, y=P, z=P"), ("other", "x=P, y=F, z=P") })
        {
            ProcessWorld.AsAnOlderLibraryWroteIt(Job(shard, $"{first} | {last}"), saysItsRun: saysItsRun);
            _w.Copied(_w.In(shard), "in/" + shard);
        }
        _w.Copied(_w.In("one"), "in/one-again");
        Directory.Delete(Path.Combine(_w.Copied(_w.In("other"), "in/other-again"), "runs"), recursive: true);

        // And nothing of a copy is a row of its own.
        var (own, skipped) = ("x=F, x=P, y=F, y=P, z=P", last.StartsWith('i') ? ", i=S, j=S" : "");
        Assert.Equal(Sorted(own + skipped), Sorted(_w.Merge("out", _w.In("in")).Rows));
        foreach (var command in new Action[] { () => _w.Record(7, _w.In("in")), () => _w.Import(_w.In("in")) })
        {
            command();
            Assert.Equal(Sorted(own + ", z=P" + skipped + skipped), Sorted(_w.Line(7)));
            File.Delete(_w.Ledger);
        }
    }

    /// <summary>
    /// Two legs of a matrix whose first steps fail the same tests at once, as a fixture that throws has it, in one second: nothing that they ran tells them apart, and no time does. One leg's
    /// retry passes them, the other's second step runs others, or skips these, and what that one failed stands: in every reader, by every set of files that says it, and by an older Kronikol's.
    /// </summary>
    [Theory]
    [InlineData("c=P", 0, false)]
    [InlineData("a=S, b=S", 0, false)]
    [InlineData("c=P", 5, false)]
    [InlineData("c=P", 0, true)]
    [InlineData("a=S, b=S", 0, true)]
    [InlineData("c=P", 0, true, true)]
    public void A_leg_that_recovered_hides_nothing_of_one_whose_first_process_looks_the_same(string second, int ms, bool older, bool saysItsRun = false)
    {
        foreach (var (leg, processes) in new[] { ("one", "a=P, b=P"), ("other", second) })
        {
            _w.Run(leg, [new("a", 'F', Id: "a1", Ms: ms), new("b", 'F', Id: "b1", Ms: ms)]);
            var job = _w.Run(leg, [.. ProcessWorld.Processes(processes)[0].Select(did => did with { Ms = did.Result == 'S' ? 0 : 1000 })], minute: 1);
            if (older)
                ProcessWorld.AsAnOlderLibraryWroteIt(job, saysItsRun: saysItsRun);
            _w.Copied(job, "in/" + leg);
            _w.Alone(job, "alone/" + leg);
        }

        var rows = "a=F, a=P@2, b=F, b=P@2" + (second == "c=P" ? ", c=P" : "");
        Assert.Equal(rows, Sorted(_w.Merge("out", _w.In("in")).Rows));
        if (!older)
            Assert.Equal(rows, Sorted(_w.Merge("out-alone", _w.In("alone")).Rows));
        foreach (var command in new Action[] { () => _w.Record(7, _w.In("in")), () => _w.Import(_w.In("in")) })
        {
            command();
            Assert.Equal(rows, Sorted(_w.Line(7)));
            File.Delete(_w.Ledger);
        }
    }

    /// <summary>Nor does a merge that was made before of the other leg's report alone lose what it had put back, where the first leg's report is merged with it.</summary>
    [Fact]
    public void A_failure_an_earlier_merge_put_back_is_struck_by_no_other_legs_report()
    {
        foreach (var (leg, second) in new[] { ("one", "a=P"), ("other", "c=P") })
        {
            _w.Run(leg, [new("a", 'F', Id: "a1", Ms: 0)]);
            _w.Run(leg, ProcessWorld.Processes(second)[0], minute: 1);
        }

        var first = _w.Merge("first", _w.Alone(_w.In("other"), "alone"));
        Assert.Equal("a=F, c=P", Sorted(first.Rows));
        Assert.Equal("a=F, a=P@2, c=P", Sorted(_w.Merge("second", first.Folder, _w.In("one")).Rows));
        // Its own report says it with its steps, and once.
        Assert.Equal("a=F, c=P", Sorted(_w.Merge("third", first.Folder, _w.In("other")).Rows));
    }

    /// <summary>A step that passes its tests on one leg and skips them on another, which has no environment for them, in one second: as many tests, and none of them failed on either.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_leg_that_skipped_what_another_passed_takes_none_of_its_passes(bool older)
    {
        _w.Run("in/one", [new("a", Id: "a1"), new("b", Id: "b1")]);
        var one = _w.Run("in/one", [new("c", Id: "c1")], minute: 1);
        var other = _w.Run("in/other", [new("a", 'S', Id: "a1", Ms: 0), new("b", 'S', Id: "b1", Ms: 0)]);
        foreach (var job in older ? new[] { one, other } : [])
            ProcessWorld.AsAnOlderLibraryWroteIt(job);

        const string rows = "a=P, a=S, b=P, b=S, c=P";
        Assert.Equal(rows, Sorted(_w.Merge("out", _w.In("in")).Rows));
        foreach (var command in new Action[] { () => _w.Record(7, _w.In("in")), () => _w.Import(_w.In("in")) })
        {
            command();
            Assert.Equal(rows, Sorted(_w.Line(7)));
            File.Delete(_w.Ledger);
        }
        if (older)
            return;
        // And of the reports alone it is said that the passes are missing, where the other leg's skips looked like them.
        _w.Alone(one, "alone/one");
        _w.Alone(other, "alone/other");
        var merged = _w.Merge("out-alone", _w.In("alone"));
        Assert.Equal("a=S, b=S, c=P", Sorted(merged.Rows));
        Assert.Contains("2 scenarios that it alone passed are missing", Assert.Single(merged.Said.Warnings), StringComparison.Ordinal);
    }

    /// <summary>Reports of several jobs that somebody collected into one folder: the one that looks like another's first process is no try of that one.</summary>
    [Fact]
    public void A_report_collected_beside_another_jobs_is_no_earlier_process_of_it()
    {
        _w.Run("one", [new("a", 'F', Id: "a1", Ms: 0)]);
        _w.Run("one", [new("a", Id: "a1")], minute: 1);
        _w.Run("other", [new("a", 'F', Id: "a1", Ms: 0)]);
        Directory.CreateDirectory(_w.In("flat"));
        foreach (var job in new[] { "one", "other" })
            File.Copy(ProcessWorld.DataFileOf(_w.In(job)), _w.In("flat", job + ".krkl"));

        Assert.Equal("a=F", ProcessWorld.Red(_w.Merge("out", _w.In("flat")).Rows));
        _w.Import(_w.In("flat"));
        Assert.Equal("a=F", ProcessWorld.Red(_w.Line(7)));
    }

    // ─── One given twice ───────────────────────────────────────

    /// <summary>One artifact in two folders, the whole folder beside its data file, or an earlier upload beside a later one: a retried test is one test.</summary>
    [Theory]
    [InlineData(true, true)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void One_report_given_twice_is_read_once(bool firstWhole, bool secondWhole)
    {
        _w.Baseline([new("a"), new("b")]);
        var job = Job("job", "a=F, b=P | a=P");
        foreach (var (whole, to) in new[] { (firstWhole, "in/first"), (secondWhole, "in/second") })
            _ = whole ? _w.Copied(job, to) : _w.Alone(job, to);

        var merged = _w.Merge("out", _w.In("in"));

        Assert.Equal(firstWhole || secondWhole ? "a=P@2, b=P" : "a=P@2", merged.Rows);
        Assert.Equal("1 flaky", merged.Said.Verdicts);
        Assert.Contains(merged.Diagnostics, d => d.Contains("supplied twice", StringComparison.Ordinal));
    }

    /// <summary>
    /// One capture ingested again, into the folder it went into or into another: one run written twice and no second try, to the process that writes it again, to the ledger both
    /// wrote their line into, and to every command.
    /// </summary>
    [Theory]
    [InlineData(true, "job")]
    [InlineData(true, "other")]
    [InlineData(false, "job")]
    [InlineData(false, "other")]
    public void A_run_that_is_written_again_is_one_run(bool onCi, string again)
    {
        foreach (var folder in new[] { "job", again, again })
            _w.Run(folder, ProcessWorld.Processes("a=F, b=P")[0], env: onCi ? null : ProcessWorld.Nowhere, recorded: true);
        var id = RunManifest.TryRead(_w.In(again))!.Run;
        string[] folders = [.. new[] { "job", again }.Distinct().Select(folder => _w.In(folder))];

        Assert.Empty(ProcessWorld.Before(_w.In(again)));
        Assert.Equal(("a=F, b=P", 1), (_w.Line(id), _w.RunOf(id).Shards));
        foreach (var command in new Func<ProcessWorld.Said>[] { () => _w.Record(7, folders), () => _w.Import(folders) })
        {
            File.Delete(_w.Ledger);
            Assert.DoesNotMatch("[0-9] attempts", command().Out);
            Assert.Equal(("a=F, b=P", 1), (_w.Line(id), _w.RunOf(id).Shards));
        }
        var merged = _w.Merge("out", folders);
        Assert.Equal("a=F, b=P", merged.Rows);
        Assert.Empty(merged.Said.Warnings);
    }

    /// <summary>With history off nothing beside a run whose id is its own says which tests it ran, and its being of one second and one size says that it is the same.</summary>
    [Fact]
    public void A_run_that_is_written_again_with_history_off_is_one_run()
    {
        static string? Off(string name) => name == HistoryFormat.EnvironmentVariable ? HistoryFormat.EnvironmentOff : null;
        for (var time = 0; time < 2; time++)
            _w.Run("job", ProcessWorld.Processes("a=F, b=P")[0], env: Off, set: options => options.HistoryFilePath = null);

        Assert.Empty(ProcessWorld.Before(_w.In("job")));
        Assert.DoesNotContain("process", File.ReadAllText(Path.Combine(_w.In("job"), RunManifest.FileName)), StringComparison.Ordinal);
        var merged = _w.Merge("out", _w.In("job"));
        Assert.Equal("a=F, b=P", merged.Rows);
        Assert.Empty(merged.Said.Warnings);
    }

    /// <summary>Two shards of one second whose tests ended alike took each their own time.</summary>
    [Fact]
    public void Two_folders_that_ended_alike_are_two_shards_of_the_line()
    {
        _w.Run("one", [new("a", Ms: 1000), new("b", Ms: 1000)], recorded: true);
        _w.Run("other", [new("a", Ms: 1100), new("b", Ms: 1000)], recorded: true);

        Assert.Equal(("a=P, a=P, b=P, b=P", 2), (_w.Line(7), _w.RunOf("gh:1007:1").Shards));
    }

    /// <summary>A process that writes a second report into the folder, under another name: its <c>Run.json</c> and its fragment take the place of the first one's, so they name that.</summary>
    [Fact]
    public void The_first_of_two_reports_that_one_process_wrote_is_named_by_the_second()
    {
        _w.Run("job", ProcessWorld.Processes("a=F, b=P")[0], report: "Unit", recorded: true);
        var job = _w.Run("job", ProcessWorld.Processes("c=P")[0], report: "Contract", sameProcess: true, recorded: true);

        Assert.Equal(["nowhere 2 ran 1 failed 2 left: a"], ProcessWorld.Before(job));
        Assert.Equal("a=F, b=P, c=P", Sorted(_w.Line(7)));
        Assert.Equal("a=F, b=P, c=P", Sorted(_w.Merge("both", job).Rows));

        // The unit tests' second process writes over the first one's report, which the Run.json on top does not list.
        _w.Run("job", ProcessWorld.Processes("b=P")[0], minute: 1, report: "Unit");
        File.Delete(_w.Ledger);
        _w.Record(7, job);
        Assert.Equal(("a=F, b=P", "a=F, b=P, c=P"), (Sorted(_w.Line(7)), Sorted(_w.Merge("out", job).Rows)));
    }

    /// <summary>One run drawn twice, under two names, and none of its tests ran twice.</summary>
    [Fact]
    public void A_run_that_is_written_under_two_names_is_one_run()
    {
        _w.Run("job", ProcessWorld.Processes("a=F, b=P")[0], report: "Unit", recorded: true);
        var job = _w.Run("job", ProcessWorld.Processes("a=F, b=P")[0], minute: 0.1, report: "Full", sameProcess: true, recorded: true);

        Assert.Empty(ProcessWorld.Before(job));
        Assert.Equal(("a=F, b=P", 1), (_w.Line(7), _w.RunOf("gh:1007:1").Shards));
        File.Delete(_w.Ledger);
        _w.Record(7, job);
        Assert.Equal(("a=F, b=P", 1), (_w.Line(7), _w.RunOf("gh:1007:1").Shards));
    }

    /// <summary>
    /// A host that writes each of its runs as two reports, and a runner that runs again what failed: the second process is a retry of the first one's under either name, in the line they
    /// write themselves, in the files of the last, and to whoever has one of its two reports alone. What the first passed alone is in that line; nothing of its files is kept, as the second one's
    /// first report is not the one that <c>Run.json</c> lists.
    /// </summary>
    [Theory]
    [InlineData("a=F, z=P | a=P", "a=P@2, z=P", "a=P@2")]
    [InlineData("a=F, z=P | c=P", "a=F, c=P, z=P", "a=F, c=P")]
    public void A_later_process_of_a_run_that_is_written_under_two_names_comes_after_both(string processes, string expected, string without)
    {
        foreach (var (process, n) in ProcessWorld.Processes(processes).Select((process, n) => (process, n)))
            foreach (var report in new[] { "Full", "Short" })
                _w.Run("job", [.. process.Select(did => did with { Ms = 1000 + n * 100 })], minute: n + (report == "Short" ? 0.05 : 0), report: report, sameProcess: report == "Short", recorded: true);
        var job = _w.In("job");

        Assert.Equal((expected, 1), (Sorted(_w.Line(7)), _w.RunOf("gh:1007:1").Shards));
        foreach (var merged in new[] { _w.Merge("out-full", _w.Alone(job, "alone/full", "Full")), _w.Merge("out-short", _w.Alone(job, "alone/short", "Short")), _w.Merge("out", job) })
        {
            Assert.Equal(without, Sorted(merged.Rows));
            Assert.Contains("1 scenario that it alone passed is missing", Assert.Single(merged.Said.Warnings), StringComparison.Ordinal);
        }
        foreach (var command in new Func<ProcessWorld.Said>[] { () => _w.Record(7, job), () => _w.Import(job) })
        {
            File.Delete(_w.Ledger);
            Assert.Contains("! 1 scenario(s) an earlier process of this run passed", command().Out, StringComparison.Ordinal);
            Assert.Equal((without, 1), (Sorted(_w.Line(7)), _w.RunOf("gh:1007:1").Shards));
        }
    }

    /// <summary>And so is the one after that: each hands on under which names the ones before it wrote.</summary>
    [Fact]
    public void A_third_process_of_a_run_that_is_written_under_two_names_comes_after_the_first()
    {
        foreach (var (process, n) in ProcessWorld.Processes("a=F | c=P | a=P").Select((process, n) => (process, n)))
            foreach (var report in new[] { "Full", "Short" })
                _w.Run("job", [.. process.Select(did => did with { Ms = 1000 + n * 100 })], minute: n, report: report, sameProcess: report == "Short", recorded: true);

        Assert.Equal("a=P@2, c=P", Sorted(_w.Line(7)));
        foreach (var report in new[] { "Full", "Short" })
            Assert.Equal("a=P@2", _w.Merge("out-" + report, _w.Alone(_w.In("job"), "alone/" + report, report)).Rows);
    }

    /// <summary>One that writes one of the two reports alone comes after the first by that report's name, which need not be the one the first had last.</summary>
    [Theory]
    [InlineData("Full")]
    [InlineData("Short")]
    public void A_later_process_that_writes_one_of_two_reports_comes_after_the_one_that_wrote_both(string report)
    {
        foreach (var name in new[] { "Full", "Short" })
            _w.Run("job", ProcessWorld.Processes("a=F")[0], report: name, sameProcess: name == "Short");
        _w.Run("job", [new("a", Id: "a1", Ms: 1100)], minute: 1, report: report);

        _w.Record(7, _w.In("job"));

        Assert.Equal("a=P@2", _w.Line(7));
    }

    // ─── A report beside the one that names it, or given alone ─

    /// <summary>
    /// A step gave its report another name, so that the next would not write over it, or the next could not and took another name itself: it stands in the folder of the one that
    /// names it, and is an earlier process of its run.
    /// </summary>
    [Theory]
    [InlineData("a=F, z=P | a=P", "a=P@2, z=P")]
    [InlineData("a=F, z=P | a=F | a=P, c=P", "a=P@3, c=P, z=P")]
    [InlineData("a=F, z=P | c=P", "a=F, c=P, z=P")]
    public void A_report_beside_the_one_that_names_it_is_an_earlier_process(string processes, string expected)
    {
        var all = processes.Split(" | ");
        for (var n = 0; n < all.Length; n++)
        {
            var data = ProcessWorld.DataFileOf(Job("job", all[n], from: n));
            if (n < all.Length - 1)
                File.Move(data, Path.Combine(_w.In("job"), $"step{n + 1}.krkl"));
        }

        var merged = _w.Merge("out", _w.In("job"));

        Assert.Equal(expected, Sorted(merged.Rows));
        Assert.Empty(merged.Said.Warnings);
        _w.Record(7, _w.In("job"));
        Assert.Equal(expected, Sorted(_w.Line(7)));
        File.Delete(_w.Ledger);
        _w.Import(_w.In("job"));
        Assert.Equal(expected, Sorted(_w.Line(7)));
    }

    /// <summary>
    /// Each step's report in a folder of its own. Two jobs of a matrix that ran one after the other on a machine that keeps its workspace leave the same, and there the first one's
    /// failure is no earlier try of the second one's pass, so it counts as it is: the plan's stated limit.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_report_given_in_a_folder_of_its_own_counts_as_it_is(bool besideItsManifest)
    {
        for (var n = 0; n < 2; n++)
            _w.Alone(Job("job", n == 0 ? "a=F, z=P" : "a=P", from: n), $"in/step{n + 1}");
        // The later one's folder says that it is that one's own, and the earlier one's report is in another.
        if (besideItsManifest)
            File.Copy(_w.In("job", RunManifest.FileName), _w.In("in", "step2", RunManifest.FileName));

        Assert.Equal("a=F, a=P, z=P", Sorted(_w.Merge("out", _w.In("in")).Rows));
    }

    /// <summary>
    /// A process that is nowhere, and that two reports name: one written before some of what it ran was run again, which it had failed or passed, and one after. The later one knows, whichever is
    /// given first.
    /// </summary>
    [Theory]
    [InlineData("a=F, z=P | c=P | a=P", "a", "b", "a=P@2, c=P")]
    [InlineData("a=F, z=P | c=P | a=P", "b", "a", "a=P@2, c=P")]
    [InlineData("a=F, y=P, z=P | c=P | y=P", "a", "b", "a=F, c=P, y=P")]
    [InlineData("a=F, y=P, z=P | c=P | y=P", "b", "a", "a=F, c=P, y=P")]
    public void Of_two_that_name_a_missing_process_the_one_that_knows_more_speaks_for_it(string processes, string earlier, string later, string expected)
    {
        foreach (var (did, minute, to) in ProcessWorld.Processes(processes).Zip(new[] { 0, 1, 2 }, new[] { null, earlier, later }))
        {
            var job = _w.Run("job", did, minute: minute, env: ProcessWorld.Nowhere, set: Build("gh:1007:1"));
            if (to is null)
                continue;
            _w.Alone(job, "reports/" + to);
            _w.TopFragment(job, "fragments/" + to);
        }

        var merged = _w.Merge("out", _w.In("reports"));

        Assert.Equal(expected, Sorted(merged.Rows));
        Assert.Contains("1 scenario that it alone passed is missing", Assert.Single(merged.Said.Warnings), StringComparison.Ordinal);
        foreach (var command in new Func<ProcessWorld.Said>[] { () => _w.Record(7, _w.In("fragments")), () => _w.Import(_w.In("reports")) })
        {
            Assert.Contains("! 1 scenario(s) an earlier process of this run passed", command().Out, StringComparison.Ordinal);
            Assert.Equal(expected, Sorted(_w.Line(7)));
            File.Delete(_w.Ledger);
        }
    }

    /// <summary>
    /// Two jobs that went on from one folder, each with a process of its own. What a process of that folder recovered, whose files are in neither, has recovered in both.
    /// </summary>
    [Fact]
    public void What_a_process_that_is_nowhere_ran_again_stands_in_none_of_the_folders_that_name_it()
    {
        var folder = Job("folder", "a=F, z=P | a=P");
        foreach (var (job, did) in new[] { ("in/one", "c=P"), ("in/other", "d=P") })
        {
            _w.Copied(folder, job);
            Job(job, did, from: 2);
            Directory.Delete(Path.Combine(_w.In(job), "runs", "gh_1007_1-2"), recursive: true);
        }

        Assert.Equal("c=P, d=P, z=P", Sorted(_w.Merge("out", _w.In("in")).Rows));
        _w.Record(7, _w.In("in"));
        Assert.Equal("c=P, d=P, z=P", Sorted(_w.Line(7)));
        File.Delete(_w.Ledger);
        _w.Import(_w.In("in"));
        Assert.Equal("c=P, d=P, z=P", Sorted(_w.Line(7)));
    }

    [Fact]
    public void Another_suites_process_that_was_given_by_itself_is_counted_there()
    {
        // Job A's runner is job B's, which found A's folder there: B's upload holds A's report beneath its own.
        var runner = Job("runner", "a=F, b=P", suite: "Alpha.Tests");
        _w.Copied(runner, "in/one");
        Job("runner", "c=P, d=P", from: 1);
        _w.Copied(runner, "in/other");

        var said = _w.Record(7, _w.In("in"));

        Assert.Equal(("a=F, b=P", "c=P, d=P"), (_w.Line(7, "Alpha.Tests"), _w.Line(7)));
        Assert.Equal(1, _w.RunOf("gh:1007:1", "Alpha.Tests").Shards);
        Assert.DoesNotContain("  ! ", said.Out, StringComparison.Ordinal);
        Assert.Equal("a=F, b=P, c=P, d=P", Sorted(_w.Merge("out", _w.In("in")).Rows));
    }

    // ─── A clock that goes back, or stands still ───────────────

    public static TheoryData<string, double[], string> Clocks => new()
    {
        { "a=F, b=P | a=P | c=P", [5, 0, 6], "a=P@2, b=P, c=P" },
        { "a=P, b=P | a=F | c=P", [5, 0, 6], "a=F, b=P, c=P" },
        { "a=F, b=P | a=P | c=P", [0, 0, 1], "a=P@2, b=P, c=P" },
        { "a=P, b=P | a=F | c=P", [0, 0, 0], "a=F, b=P, c=P" },
        { "a=F, b=P | a=F | a=P", [5, 3, 0], "a=P@3, b=P" }
    };

    /// <summary>The processes say in which order they ran, which no clock does that was set back between two of them.</summary>
    [Theory]
    [MemberData(nameof(Clocks))]
    public void The_order_the_processes_ran_in_is_not_the_clocks(string processes, double[] minutes, string expected)
    {
        var job = Job("job", processes, minutes: minutes);

        Assert.Equal(["runs/gh_1007_1", "runs/gh_1007_1-2"], ProcessWorld.Before(job).Select(said => said.Split(' ')[0]));
        Assert.Equal(expected, _w.Merge("out", job).Rows);
        _w.Record(7, job);
        Assert.Equal(expected, _w.Line(7));
        Assert.Equal(ProcessWorld.Red(expected), ProcessWorld.Red(_w.Merge("alone", _w.Alone(job, "artifact")).Rows));
        Assert.Equal(_w.Merge("one", Job("one-alone", processes.Split(" | ")[0])).Rows, _w.Merge("first", Path.Combine(job, "runs", "gh_1007_1")).Rows);
        // The second process's kept report, given by itself, is the run as that one left it.
        var second = string.Join(" | ", processes.Split(" | ")[..2]);
        Assert.Equal(_w.Merge("two", Job("two-alone", second)).Rows, _w.Merge("kept", Path.Combine(job, "runs", "gh_1007_1-2")).Rows);
    }

    /// <summary>The same in the ledger a run writes itself, where a line that ended later than the run is another process's all the same.</summary>
    [Theory]
    [InlineData("a=P, b=P | a=F", "a=F, b=P")]
    [InlineData("a=F, b=P | a=P", "a=P@2, b=P")]
    public void A_run_goes_over_its_own_line_whatever_the_clock_says(string processes, string expected)
    {
        var all = ProcessWorld.Processes(processes);
        _w.Run("job", all[0], minute: 5, recorded: true);
        _w.Run("job", all[1], minute: 0, recorded: true);

        Assert.Equal(expected, _w.Line(7));
    }

    // ─── What is another leg, or another run ───────────────────

    /// <summary>Another target framework is a leg of the run and no second try, to a run that writes its own line as to <c>record</c> and to a merge.</summary>
    [Theory]
    [InlineData("8:a=F, b=P | 10:a=P, b=P", "a=F, a=P, b=P, b=P")]
    [InlineData("8:a=F, b=P | 10:a=F, b=P | 8:a=P", "a=F, a=P@2, b=P, b=P")]
    [InlineData("8:a=P | 10:a=F | 10:a=P | 8:a=F", "a=F, a=P@2")]
    [InlineData("8:x/1=F, x/2=P | 10:x/1=P, x/2=F | 8:x/1=P", "x=F, x=P, x=P, x=P@2")]
    [InlineData("8:a/?=F | 10:a/?=P | 8:a/?=P", "a=P, a=P@2")]
    [InlineData("8:a=P | 10:b=P | 10:a=S", "a=P, a=S, b=P")]
    public void A_run_that_writes_its_own_line_takes_no_other_frameworks_result_for_its_own(string processes, string expected)
    {
        var minute = 0;
        foreach (var process in processes.Split(" | "))
        {
            // No two processes take the same time, or a merge drops one's row as a copy of the other's.
            var (host, did) = ($"net{process.Split(':')[0]}.0 linux x64", ProcessWorld.Processes(process.Split(':')[1])[0].Select(d => d with { Ms = 1000 + minute }).ToArray());
            _w.Run("kept", did, minute: minute, host: host);
            _w.Run("appends", did, run: 8, minute: minute++, host: host, recorded: true);
        }

        _w.Record(7, _w.In("kept"));
        Assert.Equal((expected, expected, expected), (Sorted(_w.Merge("out", _w.In("kept")).Rows), Sorted(_w.Line(7)), Sorted(_w.Line(8))));
    }

    /// <summary>Two target frameworks of one project write their reports into two folders and their lines into one ledger, and end when they end.</summary>
    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 0)]
    public void Another_folders_process_is_a_shard_of_the_line(double first, double second)
    {
        _w.Run("net8.0/Reports", [new("a", 'F'), new("b")], minute: first, host: "net8.0 linux x64", recorded: true);
        _w.Run("net10.0/Reports", [new("a"), new("b")], minute: second, recorded: true);

        Assert.Equal("a=F, a=P, b=P, b=P", Sorted(_w.Line(7)));
        Assert.Equal(2, _w.RunOf("gh:1007:1").Shards);
    }

    /// <summary>Two steps that each run a half of the suite are the whole of it, in the line the second writes over the first's as in the one record writes.</summary>
    [Fact]
    public void Two_halves_of_a_suite_are_no_partial_run()
    {
        _w.Baseline([new("a"), new("b"), new("c"), new("d")]);
        foreach (var (folder, run, recorded) in new[] { ("kept", 7, false), ("appends", 8, true) })
        {
            _w.Run(folder, [new("a"), new("b")], run: run, recorded: recorded);
            Assert.True(!recorded || _w.RunOf("gh:1008:1").Partial == true);
            _w.Run(folder, [new("c"), new("d")], run: run, minute: 1, recorded: recorded);
        }
        _w.Record(7, _w.In("kept"));

        Assert.Equal((false, false), (_w.RunOf("gh:1007:1").Partial, _w.RunOf("gh:1008:1").Partial));
    }

    [Fact]
    public void A_run_of_two_days_later_with_the_same_id_takes_the_lines_place()
    {
        _w.Run("job", [new("a", 'F'), new("old", 'F')], run: 5, env: ProcessWorld.Nowhere, set: Build("dev"), recorded: true);
        _w.Run("job", [new("a")], run: 7, env: ProcessWorld.Nowhere, set: Build("dev"), recorded: true);

        Assert.Equal("a=P", _w.Line("dev"));
    }

    /// <summary>A CI provider gives an id to one run and never again, so what goes by it is one run, however long a step of it took or waited.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_steps_of_a_CI_run_are_one_run_however_far_apart_they_ended(bool older)
    {
        var job = _w.Run("job", ProcessWorld.Processes("a=F, z=P")[0], recorded: true);
        _w.Run("job", ProcessWorld.Processes("c=P")[0], minute: 3000, recorded: true);
        Assert.Equal("a=F, c=P, z=P", Sorted(_w.Line(7)));
        if (older)
            ProcessWorld.AsAnOlderLibraryWroteIt(job);

        Assert.Equal("a=F, c=P, z=P", Sorted(_w.Merge("out", job).Rows));
        File.Delete(_w.Ledger);
        _w.Record(7, job);
        Assert.Equal("a=F, c=P, z=P", Sorted(_w.Line(7)));
        File.Delete(_w.Ledger);
        _w.Import(job);
        Assert.Equal("a=F, c=P, z=P", Sorted(_w.Line(7)));
    }

    /// <summary>The day is for an id a host builds itself, which is empty where its variable is: one that looks like a provider's and has no number is such a one.</summary>
    [Theory]
    [InlineData("gh:18273645:1", true)]
    [InlineData("ado:18273:1", true)]
    [InlineData("gh::1", false)]
    [InlineData("gh:$(Build.BuildId):1", false)]
    [InlineData("ado::1", false)]
    [InlineData("gh:18273645", false)]
    [InlineData("build:18273645:1", false)]
    [InlineData("local:20261208T090000Z:0a1b2c3d", false)]
    public void Only_a_providers_own_id_is_one_runs_for_good(string id, bool forGood)
    {
        var at = new DateTimeOffset(ProcessWorld.EndOf(7));

        Assert.Equal((true, forGood), (EarlierProcess.IsOneRun(id, at, at.AddHours(23)), EarlierProcess.IsOneRun(id, at.AddHours(25), at)));
    }

    /// <summary>With <c>Run.json</c> or without, two runs of one id two days apart are two: a kept one that is given by name is read, and is no earlier process of the other.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_kept_report_of_another_day_that_is_given_by_name_is_read(bool withManifests)
    {
        _w.Run("job", [new("a", 'F'), new("z")], run: 5, env: ProcessWorld.Nowhere, set: Build("dev", keep: 3));
        var job = _w.Run("job", [new("a")], run: 7, env: ProcessWorld.Nowhere, set: Build("dev", keep: 3));
        if (!withManifests)
            foreach (var manifest in Directory.EnumerateFiles(job, RunManifest.FileName, SearchOption.AllDirectories).ToList())
                File.Delete(manifest);

        Assert.Equal("a=F, a=P, z=P", Sorted(_w.Merge("out", Path.Combine(job, "runs", "dev"), job).Rows));
        Assert.Equal("a=P", _w.Merge("top", job).Rows);
    }

    [Fact]
    public void A_shards_own_report_beside_an_earlier_merge_that_put_its_failure_back_is_read_once()
    {
        // Step 1's upload, and what a merge of step 2's made of it.
        var job = Job("job", "a=F, b=P");
        _w.Alone(job, "in/step1");
        Job("job", "c=P", from: 1);
        _w.Copied(_w.Merge("merged", _w.Alone(job, "step2")).Folder, "in/merged");

        var again = _w.Merge("out", _w.In("in"));

        Assert.Equal("a=F, b=P, c=P", Sorted(again.Rows));
        Assert.NotNull(again.Row("a").Steps);
    }
}
