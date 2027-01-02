using Kronikol.History;
using Kronikol.Reports;
using Kronikol.Tracking;

namespace Kronikol.Tests.History;

/// <summary>
/// What a run makes of a scenario more than one of its processes ran (#231, plans/HISTORY_READING_PLAN.md 5.4), and that everybody who lays them over
/// each other makes the same of it: a merge of the reports, <c>history record</c> over the fragments, and a run that amends the line it wrote itself.
/// </summary>
[Collection("DiagramsFetcher")]
public class RunProcessesTests : IDisposable
{
    private readonly ProcessWorld _w = new();

    public void Dispose()
    {
        _w.Dispose();
        GC.SuppressFinalize(this);
    }

    public static TheoryData<string, string, string> Runs => new()
    {
        // The tries: every failure, and the pass at the end.
        { "the failed one alone", "a=F, b=P | a=P", "a=P@2, b=P" },
        { "the whole suite again: a pass that ran again is a pass", "a=F, b=P | a=P, b=P", "a=P@2, b=P" },
        { "three processes", "a=F, b=P | a=F | a=P", "a=P@3, b=P" },
        { "the runner's own second try in the last", "a=F, b=P | a=P@2", "a=P@3, b=P" },
        { "a pass on a second try, run again and passed", "a=F | a=P | a=P", "a=P@2" },
        { "a pass and then a failure", "a=P, b=P | a=F", "a=F, b=P" },
        { "a pass, a failure and a pass", "a=P | a=F | a=P", "a=P@2" },
        { "still failing", "a=F, b=P | a=F", "a=F@2, b=P" },
        // A verdict is replaced only by a verdict.
        { "a failure and then a skip", "a=F, b=P | a=S, b=S, c=P", "a=F, b=P, c=P" },
        { "a skip and then either", "a=S, b=S | a=F, b=P", "a=F, b=P" },
        { "a skip between", "a=F | a=S | a=P", "a=P@2" },
        { "never run", "a=S, b=P | a=S", "a=S, b=P" },
        { "skipped after another's failure", "a=F, b=A | a=P, b=P", "a=P@2, b=P" },
        { "a pass with a bypassed step", "a=F, b=B | a=B, b=S", "a=B@2, b=B" },
        // Two rows that share an id.
        { "the one that failed, by its test", "x/1=P, x/2=F | x/2=P", "x=P, x=P@2" },
        { "the one that passed, by its test: the failure stays", "x/1=P, x/2=F, a=P | x/1=P, a=P", "x=P, x=F, a=P" },
        { "nothing says which: the failure stays", "x/1=P, x/2=F | x/?=P", "x=P, x=F" },
        { "nothing says which, and it failed again: one failure", "x/1=P, x/2=F | x/?=F", "x=P, x=F@2" },
        { "both, whatever they are called", "x/?=P, x/?=F | x/?=P, x/?=P", "x=P, x=P@2" },
        { "two failures, one of them run again", "x/1=F, x/2=F | x/2=P", "x=F, x=P@2" },
        { "another test of the id: the failure stays", "a=F, x/1=F | a=P, x/2=P", "a=P@2, x=F, x=P" },
        { "another test of the id, where only the process before showed that ids hold", "a=F, x/1=F | a=P | x/2=P", "a=P@2, x=F, x=P" },
        { "one of two that had passed, where another test shows that ids hold", "a=F, x/1=P, x/2=P | a=P, x/1=P", "a=P@2, x=P, x=P" },
        { "the one that had passed fails, and the other had", "a=F, x/1=P, x/2=F | a=P, x/1=F", "a=P@2, x=F, x=F" },
        { "each ran again by itself, the failed one first", "x/1=P, x/2=F | x/2=F | x/1=P", "x=P, x=F@2" },
        { "the one that had passed fails, and nothing else says whose id is whose", "x/1=P, x/2=F | x/1=F", "x=F, x=F" },
        { "one was skipped and the other failed, and the skipped one ran", "x/1=S, x/2=F | x/1=P", "x=P, x=F" },
        { "a retry of a retry, and nothing says which passed", "x/?=P, x/?=F | x/?=F | x/?=P", "x=P, x=F@2" },
        { "one skipped twice, and nothing says that the one that passed is the one that had failed", "x/?=S, x/?=F, k/?=P | x/?=S, x/?=P, k/?=P", "x=P, x=F, k=P" },
        // A step of its own.
        { "other scenarios", "a=F, b=P | c=P, d=P", "a=F, b=P, c=P, d=P" },
        { "what is not a test is each process's own", "a=F, t=N | a=P, t=N", "a=P@2, t=N, t=N" }
    };

    [Theory]
    [MemberData(nameof(Runs))]
    public void One_answer_whoever_asks(string what, string processes, string expected)
    {
        Assert.NotEmpty(what);
        var minute = 0;
        foreach (var process in ProcessWorld.Processes(processes))
        {
            _w.Run("kept", process, run: 7, minute: minute);
            _w.Run("appends", process, run: 8, minute: minute++, recorded: true);
        }

        // The last report alone has not what the others passed, and what is red is the same.
        Assert.StartsWith("recorded", _w.Record(7, _w.In("kept")).Out, StringComparison.Ordinal);
        Assert.Equal((Merge: expected, Alone: ProcessWorld.Red(expected), Recorded: expected, Amended: expected),
            (_w.Merge("out", _w.In("kept")).Rows, ProcessWorld.Red(_w.Merge("alone", _w.Alone(_w.In("kept"), "artifact")).Rows), _w.Line(7), _w.Line(8)));
    }

    /// <summary>
    /// A large suite run whole again and again costs a pass over its scenarios each time, and not one for each of them: by the clock against a run a tenth
    /// its size, so that a crowded machine slows both.
    /// </summary>
    [Fact]
    public void Laying_a_large_run_costs_by_its_size()
    {
        static TimeSpan Of(int scenarios)
        {
            ProcessRow[] process = [.. Enumerable.Range(0, scenarios).Select(i => new ProcessRow("s" + i, "t" + i, i % 50 == 0 ? 'F' : 'P', null))];
            var best = TimeSpan.MaxValue;
            for (var time = 0; time < 3; time++)
            {
                var clock = System.Diagnostics.Stopwatch.StartNew();
                Assert.Equal(scenarios, RunProcesses.Lay([process, process, process]).Count);
                best = clock.Elapsed < best ? clock.Elapsed : best;
            }
            return best;
        }

        Of(1_000);
        var (small, large) = (Of(5_000), Of(50_000));

        // Ten times as many: ten times the work, and a hundred where each looks through all of them.
        Assert.True(large < small * 45, $"5,000 scenarios took {small.TotalMilliseconds:0.0} ms and 50,000 took {large.TotalMilliseconds:0.0} ms");
    }

    [Fact]
    public void A_pass_on_a_second_try_keeps_the_error_it_recovered_from()
    {
        _w.Run("job", [new("a", 'F', Id: "a", Error: "boom")]);
        _w.Run("job", [new("a", Id: "a")], minute: 1);
        _w.Run("job", [new("a", Id: "a")], minute: 2);
        _w.Record(7, _w.In("job"));

        Assert.Equal("boom", _w.RunOf("gh:1007:1").ErrorAt(0));
    }

    /// <summary>
    /// A line claims one rule for its fingerprints. Two processes with patterns of their own reach one in common where they read a ledger that knows it, and
    /// none on a suite's first recorded run. Until 5.39.1 the line claimed the first one's for every row, so the next run read a change in what the other
    /// had run, with not one call changed. It claims the patterns most of its rows were made under, and the others have no fingerprint.
    /// </summary>
    [Theory]
    [InlineData("a=F, b=P, c=P | a=P", "{id}")]
    [InlineData("a=P | b=P, c=P", "{order}")]
    public void A_row_made_under_patterns_the_line_does_not_claim_has_no_fingerprint(string processes, string claims)
    {
        static HistoryShapeTemplate Pattern(string replacement) => new("[0-9]+", replacement);
        static IEnumerable<Did> Calling(IEnumerable<Did> did) => did.Select(d => d with { Calls = ["GET /orders/17 Svc"] });
        var (first, second) = (ProcessWorld.Processes(processes)[0], ProcessWorld.Processes(processes)[1]);
        _w.Run("run1", Calling(first), 1, set: o => o.HistoryShapeTemplates = [Pattern("{id}")]);
        _w.Record(1, _w.Run("run1", Calling(second), 1, minute: 1, set: o => o.HistoryShapeTemplates = [Pattern("{order}")]));

        var line = _w.RunOf("gh:1001:1");
        Assert.Equal(HistoryShapeRules.Create([Pattern(claims)])!.Hash, line.ShapeRules);
        Assert.Equal([true, false, false], line.ShapeSet!.Select(set => set.Length == 0));
        // The run after it, of the same calls, under either's patterns.
        foreach (var replacement in new[] { "{id}", "{order}" })
            Assert.Equal("", _w.Merge("out" + replacement[1], _w.Run("run2" + replacement[1], Calling(ProcessWorld.Processes("a=P, b=P, c=P")[0]), 2, set: o => o.HistoryShapeTemplates = [Pattern(replacement)])).Said.Verdicts);
    }

    /// <summary>A row whose test nothing names, as an older Kronikol's list has them, is the one a test with an id that no other goes by can be; and it is that test from then on.</summary>
    [Fact]
    public void A_test_that_no_other_row_goes_by_is_the_one_nothing_names()
    {
        Assert.Equal([0], RunProcesses.Over([new("x", [], 'P'), new("x", ["1"], 'F')], [new("x", "2", 'F', null)], idsHold: true));

        var rows = RunProcesses.Lay([[new("x", null, 'F', null)], [new("x", "1", 'F', null)], [new("x", "2", 'P', null), new("x", "1", 'P', null)]]);
        Assert.Equal([(2, 1, 3), (2, 0, 1)], rows.Select(row => (row.Process, row.Position, row.Attempt ?? 1)));
    }

    /// <summary>A failure put back without its calls has no fingerprint, and none under the patterns an earlier run of its suite had either.</summary>
    [Fact]
    public void Calls_that_nobody_knows_have_no_fingerprint_under_any_pattern()
    {
        Feature[] features = [new Feature { DisplayName = "Orders", Scenarios = [new Scenario { Id = "a", DisplayName = "a", Result = ExecutionResult.Failed, CallsUnknown = true }, new Scenario { Id = "b", DisplayName = "b" }] }];
        var call = new RequestResponseLog("b", "b", HttpMethod.Get, "", new Uri("http://shop/orders/7"), [], "Shop", "Tests", RequestResponseType.Request, Guid.NewGuid(), Guid.NewGuid(), false);
        var built = HistoryRunBuilder.Build(features, [call], ProcessWorld.Suite, null, DateTimeOffset.UnixEpoch, new HistoryBuildOptions(), "gh:1:1");

        var run = HistoryBridges.WithRules(built.Run, built.RawCalls, [new HistoryRule(InteractionShape.Version, HistoryShapeRules.Create([new HistoryShapeTemplate("[0-9]+", "{order}")]))]);

        var rule = Assert.Single(run.Bridge!).Key;
        Assert.Equal((true, false), (HistoryBridges.CellUnder(run, rule, 0, null).Set is "", HistoryBridges.CellUnder(run, rule, 1, null).Set is null or ""));
    }

    /// <summary>What tells one process from another, each thing by itself; and what a file does not say tells nothing.</summary>
    [Fact]
    public void Two_processes_are_one_where_everything_that_is_said_of_them_is()
    {
        var mark = new ProcessMark("gh:1:1", DateTimeOffset.UnixEpoch, "Shop.Tests", "net10.0 linux x64", 2, ProcessMark.HashOf([("a", true), ("b", false)])) { Took = ProcessMark.TookOf([("a", 5), ("b", null)]), Id = "1" };

        Assert.All([mark with { }, mark with { ResultsHash = null }, mark with { Host = null }, mark with { Host = "net10.0 linux" }, mark with { ResultsHash = ProcessMark.HashOf([("b", false), ("a", true)]) },
                mark with { Took = null }, mark with { Took = ProcessMark.TookOf([("b", 0), ("a", 5)]) }, mark with { Id = null }],
            other => Assert.True(mark.IsOne(other), other.ToString()));
        Assert.All([mark with { Run = "gh:1:2" }, mark with { At = mark.At.AddSeconds(1) }, mark with { Suite = null }, mark with { Host = "net8.0 linux x64" }, mark with { Scenarios = 3 },
            mark with { ResultsHash = ProcessMark.HashOf([("a", false), ("b", true)]) }, mark with { ResultsHash = ProcessMark.HashOf([("a", true), ("c", false)]) },
            // That nothing took any time is something that is said.
            mark with { Took = ProcessMark.TookOf([("a", 0), ("b", null)]) }, mark with { Took = ProcessMark.TookOf([("a", 5), ("b", 1)]) }, mark with { Id = "2" }], other => Assert.False(mark.IsOne(other), other.ToString()));
        // A capture that is ingested again is written by another process.
        Assert.Equal((true, false), (mark.IsWrittenAgain(mark with { Id = "2" }), mark.IsWrittenAgain(mark with { Id = "2", ResultsHash = null })));
    }

    /// <summary>
    /// Which of the files a command was given a process counts with, where several folders have one that looks like it. One folder at two points of its run shares what is before both, and there it
    /// counts once; two jobs' folders share nothing, and there it is two. The id a process gave itself says it for certain, either way.
    /// </summary>
    [Fact]
    public void What_looks_alike_in_two_folders_is_one_process_where_one_folder_knows_the_other()
    {
        static ProcessMark Mark(string test, int minute = 0, string? id = null) => new("gh:1:1", DateTimeOffset.UnixEpoch.AddMinutes(minute), "Shop.Tests", null, 1, ProcessMark.HashOf([(test, true)])) { Id = id };
        static (ProcessMark, EarlierProcess, bool) Named(ProcessMark mark, int? ranAgainBy = null) =>
            (mark, new EarlierProcess { At = mark.At, Scenarios = 1, Failed = 1, PassedAlone = 0, Failures = [new EarlierFailure("a", null, "Orders", "a", null, RanAgainBy: ranAgainBy)] }, true);
        var (given, second, third, other) = (new ProcessesGiven(), new object(), new object(), new object());

        // One job's folder after its second step and after its third, and another job's whose first step failed what that one's had, in the same second.
        given.Add(second, Mark("b", 1), [Mark("a")], []);
        given.Add(third, Mark("c", 2), [Mark("a"), Mark("b", 1)], []);
        given.Add(other, Mark("d", 2), [Mark("a")], []);
        Assert.Equal((false, true, false), (given.IsElsewhere(Mark("a"), second), given.IsElsewhere(Mark("a"), third), given.IsElsewhere(Mark("a"), other)));
        // What is on top of a folder counts there.
        Assert.True(given.IsElsewhere(Mark("b", 1), third));
        given.Remove(Mark("a"), second);
        Assert.False(given.IsElsewhere(Mark("a"), third));

        // And what was on top of it is what is on top of its copy.
        given.Add(new object(), Mark("d", 2), [Mark("a")], []);
        var copy = new object();
        given.Add(copy, Mark("d", 2), [Mark("a")], []);
        Assert.True(given.IsElsewhere(Mark("a"), copy));

        // Where the files are gone and the lists are left, the one that knows most of it speaks for it, and each job for its own.
        given = new ProcessesGiven();
        given.Add(second, Mark("b", 1), [], [Named(Mark("a"))]);
        given.Add(third, Mark("c", 2), [], [Named(Mark("a"), ranAgainBy: 3), Named(Mark("b", 1))]);
        given.Add(other, Mark("d", 2), [], [Named(Mark("a"))]);
        Assert.Equal((false, true, true), (given.SpeaksFor(Mark("a"), second), given.SpeaksFor(Mark("a"), third), given.SpeaksFor(Mark("a"), other)));
        Assert.True(given.SpeaksFor(Mark("a"), new object()));

        // By their ids: the two reports of one process know nothing of each other, and two jobs' processes are two, whatever the folders seem to say.
        given = new ProcessesGiven();
        given.Add(second, Mark("b", 1), [Mark("a", id: "1")], []);
        given.Add(other, Mark("d", 1), [Mark("a", id: "1")], []);
        given.Add(third, Mark("c", 2), [Mark("a", id: "3"), Mark("b", 1)], []);
        Assert.Equal((false, true, false), (given.IsElsewhere(Mark("a", id: "1"), second), given.IsElsewhere(Mark("a", id: "1"), other), given.IsElsewhere(Mark("a", id: "3"), third)));
    }

    /// <summary>
    /// That a framework's ids hold can show only in the last process, by a test it ran that the first one had run too. The one between ran another row of the test that had
    /// failed, and took it for that.
    /// </summary>
    [Fact]
    public void What_shows_that_two_tests_are_two_can_come_after_both()
    {
        var minute = 0;
        foreach (var process in ProcessWorld.Processes("a=P, x/1=F | x/2=P | a=P"))
            _w.Run("job", process, minute: minute++);
        var job = _w.In("job");

        Assert.Equal(["runs/gh_1007_1 2 ran 1 failed 1 left: x", "runs/gh_1007_1-2 1 ran 0 failed 1 left: "], ProcessWorld.Before(job));
        _w.Record(7, job);
        Assert.Equal(("a=P, x=F, x=P", "a=P, x=F, x=P", "x=F, a=P"), (_w.Merge("out", job).Rows, _w.Line(7), _w.Merge("alone", _w.Alone(job, "artifact")).Rows));
        // And what had been taken for run again can run again after all.
        _w.Run("job", ProcessWorld.Processes("x/1=P")[0], minute: minute);
        Assert.Equal(["runs/gh_1007_1 2 ran 1 failed 0 left: x again", "runs/gh_1007_1-2 1 ran 0 failed 1 left: ", "runs/gh_1007_1-3 1 ran 0 failed 1 left: "], ProcessWorld.Before(job));
    }

    /// <summary>The failure that seemed to have run again is what shows that it had not: it runs now, under its own id.</summary>
    [Fact]
    public void A_failure_that_seemed_to_have_run_again_says_by_its_own_id_that_it_had_not()
    {
        var minute = 0;
        foreach (var process in ProcessWorld.Processes("x/1=F | x/2=P | x/1=P"))
            _w.Run("job", process, minute: minute++);

        Assert.Equal(["runs/gh_1007_1 1 ran 1 failed 0 left: x again", "runs/gh_1007_1-2 1 ran 0 failed 1 left: "], ProcessWorld.Before(_w.In("job")));
        Assert.Equal("x=P@2, x=P", _w.Merge("out", _w.In("job")).Rows);
    }

    /// <summary>With the first process's files gone nothing but its list says that ids hold, and that the test skipped now is not the one that failed.</summary>
    [Fact]
    public void A_test_that_is_skipped_is_not_the_one_beside_it_that_failed()
    {
        _w.Run("job", ProcessWorld.Processes("x/1=S, x/2=F, k=P")[0]);
        var job = _w.Run("job", ProcessWorld.Processes("x/1=S, k=P")[0], minute: 1);
        _w.Record(7, _w.TopFragment(job, "saved"));

        Assert.Equal(("x=F, x=S, k=P", "x=F, x=S, k=P"), (_w.Merge("alone", _w.Alone(job, "artifact")).Rows, _w.Line(7)));
    }

    [Fact]
    public void A_failure_that_is_known_to_have_run_again_is_left_out_where_the_process_that_ran_it_is_not_here()
    {
        ProcessRow[] first = [new("a", "1", 'F', null, RanAgain: true), new("b", "2", 'F', null, RanAgain: false)];
        ProcessRow[] last = [new("c", "3", 'P', null)];

        Assert.Equal([(0, 1), (1, 0)], RunProcesses.Lay([first, last]).Select(row => (row.Process, row.Position)));

        var named = new EarlierProcess
        {
            At = DateTimeOffset.UnixEpoch, Failed = 2,
            Failures = [new("a", "1", "f", "a", null, RanAgainBy: 2), new("b", "2", "f", "b", null)]
        };
        (string, string?, char)[] rows = [("a", "1", 'F'), ("b", "2", 'F'), ("c", "3", 'F'), ("d", "4", 'P')];
        Assert.Equal([true, false, null, null], named.RanAgain(rows, allAreHere: false));
        Assert.Equal([null, false, null, null], named.RanAgain(rows, allAreHere: true));
    }

    /// <summary>A result the runner never gave is no verdict, in a fragment as in a data file: the failure before it stands, and nothing stands beside that.</summary>
    [Fact]
    public void A_retry_whose_result_the_runner_never_gave_recovers_nothing()
    {
        foreach (var (folder, run) in new[] { ("kept", 7), ("appends", 8) })
        {
            _w.Run(folder, [new("a", 'F', Id: "a"), new("b", Id: "b")], run: run, recorded: run == 8);
            _w.Run(folder, [new("a", Id: "a") { With = s => s.ResultDefaulted = true }], run: run, minute: 1, recorded: run == 8);
        }
        _w.Record(7, _w.In("kept"));

        Assert.Equal(("a=F, b=P", "a=F, b=P"), (_w.Line(7), _w.Line(8)));
        Assert.Equal(("a=F, b=P", "a=F"), (_w.Merge("out", _w.In("kept")).Rows, _w.Merge("alone", _w.Alone(_w.In("kept"), "artifact")).Rows));
    }

    /// <summary>
    /// Random runs whose every test is known, laid over each other by what the files hold: with ids that hold from process to process the answer is the
    /// truth, and with ids minted anew it never has fewer failures than the truth has.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_failure_is_never_lost(bool idsHold)
    {
        for (var seed = 1; seed <= 4000; seed++)
        {
            var random = new Random(seed);
            var tests = Enumerable.Range(0, random.Next(1, 7)).Select(n => (Id: "s" + random.Next(0, 4), Test: "t" + n)).ToArray();
            var truth = new Dictionary<string, (char Result, int Failures)>();
            var processes = new List<ProcessRow[]>();
            for (var process = random.Next(2, 5); process > 0; process--)
            {
                // One test every process runs says whether the ids hold: until something does, two tests of one id, one a process, look like one.
                var ran = tests.Where(_ => random.Next(3) > 0).Select(t => (t.Id, t.Test, Result: "PPFFSB"[random.Next(6)])).Append((Id: "steady", Test: "steady", Result: 'P')).ToArray();
                processes.Add([.. ran.Select(r => new ProcessRow(r.Id, idsHold ? r.Test : Guid.NewGuid().ToString("N"), r.Result, null))]);
                foreach (var (_, test, result) in ran)
                {
                    var (was, failures) = truth.GetValueOrDefault(test, ('S', 0));
                    truth[test] = RunProcesses.IsVerdict(result) || !RunProcesses.IsVerdict(was) ? (result, failures + (result == 'F' ? 1 : 0)) : (was, failures);
                }
            }

            var rows = RunProcesses.Lay(processes).Select(row => (Row: processes[row.Process][row.Position], row.Attempt)).ToArray();

            string Failed(IEnumerable<(string Id, char Result)> of) => string.Join(" ", of.Where(r => r.Result == 'F').GroupBy(r => r.Id).OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => $"{g.Key}x{g.Count()}"));
            var ended = tests.Where(t => truth.ContainsKey(t.Test)).Select(t => (t.Id, truth[t.Test].Result)).ToArray();
            if (idsHold)
            {
                Assert.True(Failed(ended) == Failed(rows.Select(r => (r.Row.Id, r.Row.Result))), $"seed {seed}: {Text(processes)} gives {Failed(rows.Select(r => (r.Row.Id, r.Row.Result)))}, and not {Failed(ended)}");
                foreach (var (row, attempt) in rows.Where(r => RunProcesses.IsVerdict(r.Row.Result)))
                    Assert.True(truth[row.Test!].Failures + (row.Result == 'F' ? 0 : 1) == (attempt ?? 1), $"seed {seed}: {Text(processes)} gives {row.Test} {attempt}");
            }
            else
                foreach (var alike in ended.GroupBy(r => r.Id))
                {
                    // As many again as ran before are taken for the same ones, so where no process ran them all the count can mislead: the plan's limit too.
                    if (alike.Count() > processes.Max(p => p.Count(r => r.Id == alike.Key && RunProcesses.IsVerdict(r.Result))))
                        continue;
                    Assert.True(rows.Count(r => r.Row.Id == alike.Key && r.Row.Result == 'F') >= Math.Min(1, alike.Count(r => r.Result == 'F')), $"seed {seed}: {Text(processes)} loses a failure of {alike.Key}");
                }
        }

        static string Text(List<ProcessRow[]> processes) => string.Join(" | ", processes.Select(p => string.Join(", ", p.Select(r => $"{r.Id}/{r.Test?[..2]}={r.Result}"))));
    }

    /// <summary>
    /// The same runs written down process by process, as the files hold them, and read with some of the files gone. What failed is what fails with all of them, no failure
    /// more and none less, whether the framework's ids hold or not, since a process works out what it ran again as the reader does. What a gone one passed is not there, or as
    /// one that is here left it, and the run then says that it lacks something.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void With_files_gone_a_run_fails_what_it_fails_whole(bool idsHold)
    {
        const string run = "gh:1007:1", suite = ProcessWorld.Suite, host = "net10.0 linux x64", report = "TestRunReport";
        for (var seed = 1; seed <= 3000; seed++)
        {
            var random = new Random(seed);
            var tests = Enumerable.Range(0, random.Next(1, 7)).Select(n => (Name: "s" + random.Next(0, 4), Test: "t" + n)).ToArray();
            // One test that every process runs says whether the ids hold: until something does, two tests of one id, one a process, look like one.
            (string, string, char)[] steady = idsHold ? [("steady", "steady", 'P')] : [];
            var (fragments, processes) = (new List<HistoryFragment>(), new List<(string Name, string Test, char Result)[]>());
            RunManifest? last = null;
            for (var (k, count) = (0, random.Next(2, 6)); k < count; k++)
            {
                // The clock says nothing of the order they ran in.
                var at = DateTimeOffset.UnixEpoch.AddDays(20_000).AddMinutes(random.Next(0, 3));
                processes.Add([.. tests.Where(_ => random.Next(3) > 0).Select(t => (t.Name, t.Test, "PPFFSB"[random.Next(6)])), .. steady]);
                Feature[] features = [new Feature { DisplayName = "Orders", Scenarios = [.. processes[k].Select(r => new Scenario
                {
                    Id = idsHold ? r.Test : Guid.NewGuid().ToString("N"), DisplayName = r.Name, ErrorMessage = r.Result == 'F' ? "boom" : null,
                    Result = r.Result switch { 'F' => ExecutionResult.Failed, 'S' => ExecutionResult.Skipped, 'B' => ExecutionResult.Bypassed, _ => ExecutionResult.Passed }
                })] }];
                var before = EarlierProcess.Before(last, run, at);
                last = RanProcess.Of(run, at, report, suite, host, features).After(before);
                Assert.Equal((processes[k].Length, processes[k].Count(r => r.Result == 'F'), k + 1), (last.Scenarios, last.Failed, last.Process));
                var built = HistoryRunBuilder.Build(features, [], suite, null, at, new HistoryBuildOptions(), run);
                fragments.Add(HistoryFragment.Parse(HistoryFragment.Write(built.Roster, built.Run, "5.39.1", built.Shapes, null, host, built.TestKeys, last.EarlierProcesses, report, last.ResultsHash, null)));
                // One that died before its Run.json hands on by its fragment what it would have by that. The first of an error is the same where that is short.
                Assert.Equal(last.ToJson(), (RanProcess.Of(fragments[^1]) with { KronikolVersion = null }).After(before).ToJson());
            }
            var here = Enumerable.Range(0, fragments.Count).Where(k => k == fragments.Count - 1 || random.Next(2) == 0).ToHashSet();

            var legs = RunLegs.Of(fragments[^1], fragments.SkipLast(1).Where((_, k) => here.Contains(k)), new ProcessesGiven(), fragments[^1]);
            var leg = Assert.Single(legs.Legs).Fragment;
            var read = Enumerable.Range(0, leg.Roster.Count).Select(i => (Name: leg.Roster.Names[i], Result: leg.Run.ResultAt(i), Tries: leg.Run.AttemptAt(i) ?? 1)).ToList();
            var whole = RunProcesses.Lay([.. fragments.Select(f => (IReadOnlyList<ProcessRow>)[.. Enumerable.Range(0, f.Roster.Count).Select(i => new ProcessRow(f.Roster.Names[i], f.TestKeys![i], f.Run.ResultAt(i), null))])])
                .Select(row => (row.Process, Name: fragments[row.Process].Roster.Names[row.Position], Result: fragments[row.Process].Run.ResultAt(row.Position))).ToList();

            string Said() => $"seed {seed}: {string.Join(" | ", processes.Select((process, k) => (here.Contains(k) ? "" : "(gone) ") + string.Join(", ", process.Select(r => $"{r.Name}/{r.Test}={r.Result}"))))} reads {Text(read.Select(r => $"{r.Name}={r.Result}@{r.Tries}"))}";
            static string Text(IEnumerable<string> rows) => string.Join(" ", rows.Order(StringComparer.Ordinal));
            Assert.True(Text(whole.Where(r => r.Result == 'F').Select(r => r.Name)) == Text(read.Where(r => r.Result == 'F').Select(r => r.Name)), $"{Said()}, and fails {Text(whole.Where(r => r.Result == 'F').Select(r => r.Name))}");
            Assert.Equal(legs.Lacking.Count > 0 ? true : null, leg.Run.Partial);
            foreach (var name in read.Select(r => r.Name).Distinct())
                Assert.True(read.Count(r => r.Name == name) <= whole.Count(r => r.Name == name), $"{Said()}, with a row of {name} too many");
            if (!idsHold)
                continue;

            Assert.True(legs.Lacking.Count > 0 == whole.Exists(row => row.Result != 'F' && !here.Contains(row.Process)), Said() + (legs.Lacking.Count > 0 ? ", and lacks something" : ", and lacks nothing"));
            // Each test by itself: its last verdict; and where a gone process gave that, and it is no failure, what is known besides, from the ones that are here and of what the gone
            // ones failed, unless that is a failure, which is over.
            var expected = tests.Append((Name: "steady", Test: "steady")).Select(t => (t.Name, Ran: Enumerable.Range(0, processes.Count).SelectMany(k => processes[k].Where(r => r.Test == t.Test).Select(r => (Process: k, r.Result))).ToList()))
                .Where(t => t.Ran.Count > 0).Select(t =>
                {
                    var stands = Last(t.Ran);
                    var tries = t.Ran.Count(r => r.Result == 'F') + (stands.Result is 'P' or 'B' ? 1 : 0);
                    if (here.Contains(stands.Process) || stands.Result == 'F')
                        return (t.Name, (char?)stands.Result, Tries: Math.Max(1, tries));
                    var known = t.Ran.Where(r => here.Contains(r.Process) || r.Result == 'F').ToList();
                    return (t.Name, known.Count == 0 || Last(known).Result == 'F' ? null : Last(known).Result, Tries: 0);
                }).Where(t => t.Item2 is not null).ToList();
            Assert.True(Text(expected.Select(t => $"{t.Name}={t.Item2}")) == Text(read.Select(r => $"{r.Name}={r.Result}")), $"{Said()}, and not {Text(expected.Select(t => $"{t.Name}={t.Item2}"))}");
            if (here.Count == fragments.Count)
                Assert.True(Text(expected.Select(t => $"{t.Name}={t.Item2}@{t.Tries}")) == Text(read.Select(r => $"{r.Name}={r.Result}@{r.Tries}")), $"{Said()}, and not {Text(expected.Select(t => $"{t.Name}={t.Item2}@{t.Tries}"))}");

            static (int Process, char Result) Last(List<(int Process, char Result)> ran) => ran.Exists(r => RunProcesses.IsVerdict(r.Result)) ? ran.FindLast(r => RunProcesses.IsVerdict(r.Result)) : ran[^1];
        }
    }
}
