using System.Runtime.CompilerServices;
using Kronikol.History;
using static Kronikol.Tests.History.RunIdentityWorld;

namespace Kronikol.Tests.History;

/// <summary>
/// A report is read as the run it is, whoever reads it and whenever (#230, plans/RUN_IDENTITY_PLAN.md). Until 5.35.2 a data file
/// did not say which run it was, so a merge, the gate, an import and the queries each worked out an id, and agreed with the
/// ledger only where the id could be computed again from GitHub Actions' or Azure DevOps' own variables. Anywhere else the run,
/// once recorded, was read as an earlier run of itself: a test that had just broken read as already failing, and the gate passed it.
/// </summary>
[Collection("DiagramsFetcher")]
public class RunIdentityTests : IDisposable
{
    private readonly RunIdentityWorld _world = new();

    public void Dispose()
    {
        _world.Dispose();
        GC.SuppressFinalize(this);
    }

    /// <summary>Every place an id comes from, for a report this Kronikol wrote and for one an older one did, which does not say its id.</summary>
    public static TheoryData<string, bool> EveryKindAndLibrary
    {
        get
        {
            var data = new TheoryData<string, bool>();
            foreach (var kind in Kinds)
            {
                data.Add(kind, false);
                data.Add(kind, true);
            }
            return data;
        }
    }

    private static readonly Ran Place = RunIdentityReadings.Place;
    private static readonly Ran Refund = RunIdentityReadings.Refund;

    private void Record(params string[] reports)
    {
        var said = _world.History(["record", .. reports]);
        Assert.True(said.Exit == 0, said.ToString());
    }

    // ─── A run read once it is in the ledger ───────────────────

    [Theory]
    [MemberData(nameof(EveryKindAndLibrary))]
    public void A_merge_reads_the_same_before_and_after_its_run_is_recorded(string kind, bool olderLibrary)
    {
        var merge = RunIdentityReadings.Of(kind, olderLibrary).Merge;

        Assert.Contains("1 broke, 1 fixed, 1 new, 1 behaviour changed, 1 absent (against 6 earlier runs", merge.Before.Said.History, StringComparison.Ordinal);
        Assert.Equal(merge.Before.Said.History, merge.After.Said.History);
        Assert.Equal(merge.Before.Digest, merge.After.Digest);
        // The page names the run where the report says which it is, and is then the same page to the byte.
        if (!olderLibrary)
            Assert.Equal(merge.Before.LabsPage, merge.After.LabsPage);
    }

    /// <summary>A merge has every call its shards made, so its page names the one that is new, whether or not the ledger holds the run (#246).</summary>
    [Fact]
    public void The_page_of_a_merge_names_the_call_that_is_new()
    {
        var merge = RunIdentityReadings.Of("gh", olderLibrary: false).Merge;

        Assert.All(new[] { merge.Before, merge.After }, read => Assert.Contains("1 in gh:9006:1 to 2 now; new: Shop Api&gt;Pricing GET /prices", read.LabsPage, StringComparison.Ordinal));
    }

    [Theory]
    [MemberData(nameof(EveryKindAndLibrary))]
    public void The_gate_fails_on_a_regression_before_and_after_the_run_is_recorded(string kind, bool olderLibrary)
    {
        var readings = RunIdentityReadings.Of(kind, olderLibrary);

        foreach (var gate in new[]
                 {
                     readings.GateOfTheMerge.Before, readings.GateOfTheMerge.After, readings.GateOfTheDataFile.Before, readings.GateOfTheDataFile.After,
                     readings.GateOfTheFolder
                 })
        {
            Assert.True(gate.Exit == 1, gate.ToString());
            Assert.Contains("gate: FAILED (new-failures 1 > 0)", gate.Out, StringComparison.Ordinal);
            Assert.Contains("(against 6 earlier runs", gate.History, StringComparison.Ordinal);
        }
    }

    [Theory]
    [MemberData(nameof(EveryKindAndLibrary))]
    public void A_data_file_alone_is_queried_as_its_run_before_and_after_the_run_is_recorded(string kind, bool olderLibrary)
    {
        var readings = RunIdentityReadings.Of(kind, olderLibrary);

        Assert.Contains("1 broke, 1 fixed, 1 new, 1 absent (against 6 earlier runs", readings.HistoryOfTheDataFile.Before.History, StringComparison.Ordinal);
        // The run's own line has the calls that the data file's reading goes without, so the changed behaviour comes with it.
        Assert.Contains("1 broke, 1 fixed, 1 new, 1 behaviour changed, 1 absent (against 6 earlier runs", readings.HistoryOfTheDataFile.After.History, StringComparison.Ordinal);
        Assert.Equal(readings.Reading.Folder, readings.Reading.DataFile);

        Assert.Contains("history: broke — passed in " + IdOf(kind, 6), readings.FailuresOfTheDataFile.Before.Out, StringComparison.Ordinal);
        Assert.Equal(readings.FailuresOfTheDataFile.Before.Lines("  history:"), readings.FailuresOfTheDataFile.After.Lines("  history:"));
    }

    [Theory]
    [MemberData(nameof(EveryKindAndLibrary))]
    public void The_gate_reads_the_behaviour_of_a_recorded_run_from_its_data_file_alone(string kind, bool olderLibrary)
    {
        var readings = RunIdentityReadings.Of(kind, olderLibrary);
        Assert.Contains("behaviour verdicts off", readings.GateOfTheDataFile.Before.Out, StringComparison.Ordinal);

        var gate = readings.GateOfTheDataFilesBehaviour;

        Assert.True(gate.Exit == 1, gate.ToString());
        Assert.Contains("behaviour-change: 1", gate.Out, StringComparison.Ordinal);
        Assert.DoesNotContain("behaviour verdicts off", gate.Out, StringComparison.Ordinal);
    }

    /// <summary>An imported run is read as itself under an id it was given, which neither its report nor its fragment says.</summary>
    [Theory]
    [MemberData(nameof(EveryKindAndLibrary))]
    public void A_run_imported_under_a_given_id_is_no_earlier_run_of_itself(string kind, bool olderLibrary)
    {
        foreach (var (which, history, gate) in RunIdentityReadings.Of(kind, olderLibrary).ReadOnceImportedUnderAGivenId)
        {
            Assert.True(history.History.Contains("1 broke, 1 fixed", StringComparison.Ordinal) && history.History.Contains("(against 6 earlier runs", StringComparison.Ordinal), which + ": " + history);
            Assert.True(gate.Exit == 1, which + ": " + gate);
        }
    }

    [Theory]
    [InlineData("gh")]
    [InlineData("gitlab")]
    [InlineData("local")]
    public void A_run_older_than_the_window_that_is_read_is_still_found(string kind)
    {
        for (var run = 1; run <= 6; run++)
            _world.Recorded(kind, run, RunIdentityReadings.Before(run));
        var reports = _world.Run(kind, 7, "run7", RunIdentityReadings.Seventh);
        Record(reports);
        for (var run = 8; run <= 14; run++)
            _world.Recorded(kind, run, [.. Steady(), Place.Fails(), Refund]);
        var says = _world.Copy(reports, "says");
        AsAnOlderLibraryWroteIt(reports);
        var saysNothing = _world.Copy(reports, "says-nothing");

        foreach (var dataFile in new[] { says, saysNothing })
        {
            var gate = _world.History(Env(kind, 7), "gate", dataFile, "--window", "3");
            Assert.Contains("1 broke, 1 fixed", gate.History, StringComparison.Ordinal);
            Assert.True(gate.Exit == 1, gate.ToString());
            Assert.Contains("1 behaviour changed", _world.Query(Env(kind, 7), "history", dataFile, "--window", "3").History, StringComparison.Ordinal);
        }
    }

    // ─── Shards ────────────────────────────────────────────────

    private static Ran[] ShardOne(bool broken) => [.. Steady("One", 6), broken ? Place.Fails() : Place];

    private static Ran[] ShardTwo(bool failing) => [.. Steady("Two", 6), failing ? Refund.Fails() : Refund];

    /// <summary>
    /// Off CI each process of a sharded run goes by an id of its own and appends its own line as it ends, so there is no moment
    /// before the record, and a merge of the two is two lines of the ledger. Neither is an earlier run of it.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Two_local_shards_are_no_earlier_runs_of_their_merge(bool secondEndsFirst)
    {
        for (var run = 1; run <= 6; run++)
        {
            _world.Recorded("local", run, ShardOne(false), second: 1);
            _world.Recorded("local", run, ShardTwo(run >= 5), second: 9);
        }
        string Shard(bool one, int second) => _world.Run("local", 7, one ? "run7/one" : "run7/two", one ? ShardOne(true) : ShardTwo(false), second: second, appends: true);
        if (secondEndsFirst) { Shard(false, 1); Shard(true, 9); }
        else { Shard(true, 1); Shard(false, 9); }

        var merged = _world.Merge(_ => null, "merged", _world.In("run7"));

        Assert.Contains("1 broke, 1 fixed (against 12 earlier runs on local)", merged.Said.History, StringComparison.Ordinal);
        Assert.Equal(1, _world.History("gate", merged.Data).Exit);
        Assert.Contains("1 broke, 1 fixed (against 12 earlier runs on local)", _world.Query(_ => null, "history", merged.Data).History, StringComparison.Ordinal);
    }

    /// <summary>A read of the ledger keeps the run's own lines besides the window, so what the analysis compares is all in it: a second read costs as much again.</summary>
    [Fact]
    public void A_merge_of_two_recorded_runs_takes_one_read_of_the_ledger()
    {
        for (var run = 1; run <= 55; run++)
            _world.Recorded("local", run, ShardOne(false));
        _world.Run("local", 60, "run/one", ShardOne(true), second: 1, appends: true);
        _world.Run("local", 60, "run/two", ShardTwo(false), second: 9, appends: true);
        var reloads = new StrongBox<int>();
        HistoryLedger.ReloadCounter.Value = reloads;
        try
        {
            var merged = _world.Merge(_ => null, "merged", _world.In("run"));
            foreach (var said in new[] { merged.Said, _world.Query(_ => null, "history", merged.Data), _world.History("gate", merged.Data) })
                Assert.Contains("(against 50 earlier runs on local)", said.History, StringComparison.Ordinal);
        }
        finally { HistoryLedger.ReloadCounter.Value = null; }

        Assert.Equal(0, reloads.Value);
    }

    /// <summary>
    /// One of two local shards run again alone: the first try of that shard is an earlier run, and the other shard, whichever
    /// process appended its line first, is not. Read to the first of the run's own lines, the first try counted in one order
    /// and not in the other.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_local_shard_run_again_alone_reads_the_same_whichever_process_ended_first(bool secondEndsFirst)
    {
        for (var run = 1; run <= 6; run++)
        {
            _world.Recorded("local", run, ShardOne(false), second: 1);
            _world.Recorded("local", run, ShardTwo(false), second: 9);
        }
        void One(int second) => _world.Run("local", 7, "run7/one", ShardOne(true), second: second, appends: true);
        void Two(int second) => _world.Run("local", 7, "run7/two", ShardTwo(false), second: second, appends: true);
        if (secondEndsFirst) { Two(1); One(9); }
        else { One(1); Two(9); }
        One(40);

        var merged = _world.Merge(_ => null, "merged", _world.In("run7"));

        Assert.Contains("1 still failing (against 13 earlier runs on local)", merged.Said.History, StringComparison.Ordinal);
    }

    /// <summary>
    /// A shard left over from an older run is in the merge, and the run is still today's: what has failed since is failing. Read to the
    /// first of its own lines, or by the first file's CI variables, it went back to the older shard's day.
    /// </summary>
    [Theory]
    [InlineData("local")]
    [InlineData("gh")]
    public void An_older_shard_left_in_a_merge_does_not_take_the_run_back_to_its_day(string kind)
    {
        for (var run = 1; run <= 4; run++)
            _world.Recorded(kind, run, [.. ShardOne(false), .. ShardTwo(false)]);
        var older = _world.Run(kind, 5, "older", ShardTwo(false), second: 1);
        Record(older);
        for (var run = 6; run <= 8; run++)
            _world.Recorded(kind, run, [.. ShardOne(true), .. ShardTwo(false)]);
        var today = _world.Run(kind, 9, "today", ShardOne(true));

        var early = _world.Merge(Env(kind, 9), "merged", older, today).Said.History;
        Record(today);
        var late = _world.Merge(Env(kind, 9), "merged", today, older).Said.History;

        Assert.Contains("1 still failing", early, StringComparison.Ordinal);
        Assert.DoesNotContain("broke", early, StringComparison.Ordinal);
        Assert.Equal(early, late);
    }

    // ─── A job run again on GitHub Actions ─────────────────────

    /// <summary>Six recorded runs of two shards on GitHub Actions, and the seventh's first attempt recorded: the first shard broke.</summary>
    /// <returns>The folder of the second shard, which "Re-run failed jobs" does not run again.</returns>
    private string FirstAttempt(bool bothFailed = false)
    {
        for (var run = 1; run <= 6; run++)
            _world.Recorded("gh", run, [.. ShardOne(false), .. ShardTwo(false)]);
        var steady = _world.Run("gh", 7, "attempt1/two", ShardTwo(bothFailed), second: 9);
        Record(_world.Run("gh", 7, "attempt1/one", ShardOne(true), second: 1), steady);
        return steady;
    }

    /// <summary>
    /// "Re-run failed jobs": the merge job runs again too, and downloads the other shard's artifact from the first attempt, so
    /// the merged run is of two attempts. It took its id from whichever file sorted first, and read <c>broke</c> in one order
    /// and <c>still failing</c>, which the gate passes, in the other.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_merge_of_two_attempts_reads_the_same_whichever_file_comes_first(bool olderLibrary)
    {
        var steady = FirstAttempt();
        var again = _world.Run("gh", 7, "attempt2/one", ShardOne(true), attempt: 2, second: 40);
        if (olderLibrary) { AsAnOlderLibraryWroteIt(steady); AsAnOlderLibraryWroteIt(again); }
        var env = Env("gh", 7, 2);

        foreach (var recorded in new[] { false, true })
        {
            if (recorded) Record(again);
            foreach (var inputs in new[] { new[] { steady, again }, new[] { again, steady } })
            {
                var merged = _world.Merge(env, "merged", inputs);
                Assert.Contains("1 broke (against 6 earlier runs on main)", merged.Said.History, StringComparison.Ordinal);
                var gate = _world.History(env, "gate", merged.Data);
                Assert.True(gate.Exit == 1, gate.ToString());
                Assert.Contains("1 broke (against 6 earlier runs on main)", _world.Query(env, "history", merged.Data).History, StringComparison.Ordinal);
            }
        }
    }

    /// <summary>The re-run passes: a report that says the test passed is not read by the first attempt's line, which says it failed.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_report_is_read_by_its_own_results_and_not_by_those_of_a_line_with_its_id(bool olderLibrary)
    {
        var steady = FirstAttempt();
        var again = _world.Run("gh", 7, "attempt2/one", ShardOne(false), attempt: 2, second: 40);
        if (olderLibrary) { AsAnOlderLibraryWroteIt(steady); AsAnOlderLibraryWroteIt(again); }
        var env = Env("gh", 7, 2);

        foreach (var inputs in new[] { new[] { steady, again }, new[] { again, steady } })
        {
            var merged = _world.Merge(env, "merged", inputs).Data;
            var history = _world.Query(env, "history", merged);
            Assert.DoesNotContain("broke", history.Out, StringComparison.Ordinal);
            Assert.DoesNotContain("failing", history.Out, StringComparison.Ordinal);
            Assert.Equal(0, _world.History(env, "gate", merged).Exit);
        }
    }

    /// <summary>
    /// A re-run tests the commit its first attempt tested, so the first attempt is no run before it: with it counted, running a
    /// red gate again turned it green with nothing fixed (plans/HISTORY_ACTION_PLAN.md F10, its Q6).
    /// </summary>
    [Theory]
    [InlineData("the failed shard alone, gated in its own folder")]
    [InlineData("every shard")]
    [InlineData("every shard, all of which had failed")]
    public void A_re_run_fails_the_gate_on_a_failure_its_first_attempt_recorded(string rerun)
    {
        var allFailed = rerun == "every shard, all of which had failed";
        FirstAttempt(bothFailed: allFailed);
        var env = Env("gh", 7, 2);
        var gated = _world.Run("gh", 7, "attempt2/one", ShardOne(true), attempt: 2, second: 40);
        if (rerun != "the failed shard alone, gated in its own folder")
            gated = _world.Merge(env, "merged", gated, _world.Run("gh", 7, "attempt2/two", ShardTwo(allFailed), attempt: 2, second: 45)).Data;

        var gate = _world.History(env, "gate", gated);

        Assert.True(gate.Exit == 1, gate.ToString());
        Assert.Contains($"{(allFailed ? 2 : 1)} broke", gate.History, StringComparison.Ordinal);
        Assert.Contains("(against 6 earlier runs on main)", gate.History, StringComparison.Ordinal);
    }

    /// <summary>
    /// The run itself reads as its gate does, so its digest says what its first attempt's said. Each attempt is still a line of the
    /// ledger, and the next run reads them both: a failure they share is failing there.
    /// </summary>
    [Fact]
    public void Every_attempt_is_recorded_and_the_next_run_reads_them_all()
    {
        for (var run = 1; run <= 6; run++)
            _world.Recorded("gh", run, ShardOne(false));
        var first = _world.Run("gh", 7, "attempt1", ShardOne(true));
        Record(first);
        var second = _world.Run("gh", 7, "attempt2", ShardOne(true), attempt: 2, second: 40);
        Record(second);
        var next = _world.Run("gh", 8, "next", ShardOne(true));

        foreach (var attempt in new[] { first, second })
        {
            var digest = File.ReadAllText(Path.Combine(attempt, "Failures.md"));
            Assert.Contains("**broke**", digest, StringComparison.Ordinal);
            Assert.DoesNotContain("**failing**", digest, StringComparison.Ordinal);
        }
        Assert.Equal(["gh:9006:1", "gh:9007:1", "gh:9007:2"], _world.Ids()[^3..]);
        var history = _world.Query(Env("gh", 8), "history", next);
        Assert.Contains("1 still failing (against 8 earlier runs on main)", history.History, StringComparison.Ordinal);
        Assert.Contains("failing since gh:9007:1", history.Out, StringComparison.Ordinal);
        Assert.Equal(0, _world.History(Env("gh", 8), "gate", next).Exit);
    }

    /// <summary>
    /// The first attempt is no run before the second, and still says what the suite holds: the one shard that ran again is a part of
    /// it, on a branch whose first run this is as much as on any other, in the run's own reading and on its line.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_shard_that_ran_again_is_a_part_of_the_run_its_first_attempt_was(bool firstRunOfItsBranch)
    {
        if (!firstRunOfItsBranch)
            _world.Recorded("gh", 6, [.. ShardOne(false), .. ShardTwo(false)]);
        Record(_world.Run("gh", 7, "attempt1/one", ShardOne(true), second: 1), _world.Run("gh", 7, "attempt1/two", ShardTwo(false), second: 9));

        var again = _world.Run("gh", 7, "attempt2/one", ShardOne(true), attempt: 2, second: 40);
        var reading = _world.Query(Env("gh", 7, 2), "history", again);
        Record(again);

        Assert.Contains("this run is partial: 7 scenarios, the last full run had 14", reading.Out, StringComparison.Ordinal);
        Assert.True(_world.Lines()[^1].Partial);
        // A third time, the same shard: the second attempt was a part itself, and says no more of what the suite holds.
        var third = _world.Run("gh", 7, "attempt3/one", ShardOne(true), attempt: 3, second: 50);
        Assert.Contains("the last full run had 14", _world.Query(Env("gh", 7, 3), "history", third).Out, StringComparison.Ordinal);
        // Every shard again is the whole run again.
        Record(_world.Run("gh", 7, "attempt4", [.. ShardOne(true), .. ShardTwo(false)], attempt: 4, second: 55));
        Assert.False(_world.Lines()[^1].Partial);
    }

    /// <summary>A host's own id numbers nothing Kronikol can read, and one run's number can begin another's.</summary>
    [Theory]
    [InlineData("gh:7:1", "gh:7:2", true)]
    [InlineData("gh:7:9", "gh:7:10", true)]
    [InlineData("gh:7:10", "gh:7:9", false)]
    [InlineData("gh:7:2", "gh:7:2", false)]
    [InlineData("gh:7:2", "gh:7:1", false)]
    [InlineData("gh:70:1", "gh:7:2", false)]
    [InlineData("gh:7:1", "gh:70:2", false)]
    [InlineData("custom:7:1", "custom:7:2", false)]
    [InlineData("ado:7:1", "ado:7:2", false)]
    [InlineData("gh:7:1:one", "gh:7:2:one", false)]
    [InlineData("gh:7:one", "gh:7:2", false)]
    [InlineData("gh:7:1", "gh:7:two", false)]
    [InlineData("gh:7:", "gh:7:2", false)]
    [InlineData(null, "gh:7:2", false)]
    public void Only_an_earlier_attempt_of_the_same_github_run_is_one(string? earlier, string run, bool expected)
    {
        Assert.Equal(expected, HistoryRunBuilder.IsEarlierAttempt(earlier, run));
    }

    // ─── A run the ledger holds no line for ────────────────────

    [Theory]
    [InlineData("gh", false)]
    [InlineData("gh", true)]
    [InlineData("gitlab", false)]
    [InlineData("gitlab", true)]
    [InlineData("local", false)]
    public void A_report_older_than_everything_the_ledger_keeps_reads_as_a_first_run_and_says_why(string kind, bool olderLibrary)
    {
        var reports = _world.Run(kind, 1, "old", [.. Steady(), Place.Fails(), Refund]);
        if (olderLibrary) AsAnOlderLibraryWroteIt(reports);
        for (var run = 3; run <= 9; run++)
            _world.Recorded(kind, run, [.. Steady(), Place, Refund.Fails(), new Ran("Old scenario")]);
        var env = Env(kind, 1);
        var why = $"this run ended before {IdOf(kind, 3)} (2026-12-03), the oldest run of the {(kind == "gh" ? "main" : "local")} stream it could be read against, so it reads as a first run";
        var dataFile = _world.Copy(reports, "copy");

        var gate = _world.History(env, "gate", dataFile);
        var history = _world.Query(env, "history", dataFile);
        List<string> saying = [gate.History, history.History];
        if (!olderLibrary)
            saying.Add(_world.Merge(env, "merged", reports).Said.History);

        foreach (var said in saying)
        {
            Assert.Contains(why, said, StringComparison.Ordinal);
            Assert.DoesNotContain("fixed", said, StringComparison.Ordinal);
            Assert.DoesNotContain("absent", said, StringComparison.Ordinal);
        }
        // Nothing there can say that its failure is an old one, so the gate counts it as new, as it does over an empty ledger.
        Assert.True(gate.Exit == 1, gate.ToString());
        Assert.Contains("new-failures: 1", gate.Out, StringComparison.Ordinal);
    }

    /// <summary>A pruned ledger holds no line for a run it once held, which is then a run from before what is kept.</summary>
    [Theory]
    [InlineData("gh")]
    [InlineData("gitlab")]
    public void A_report_whose_line_was_pruned_reads_as_a_first_run(string kind)
    {
        for (var run = 1; run <= 2; run++)
            _world.Recorded(kind, run, [.. Steady(), Place.Fails()]);
        var reports = _world.Run(kind, 3, "run3", [.. Steady(), Place.Fails()]);
        Record(reports);
        for (var run = 4; run <= 9; run++)
            _world.Recorded(kind, run, [.. Steady(), Place]);
        Assert.Contains("1 always failing", _world.Query(Env(kind, 3), "history", reports).History, StringComparison.Ordinal);

        Assert.Equal(0, _world.History("prune", "--window", "4").Exit);

        Assert.Contains($"this run ended before {IdOf(kind, 6)}", _world.Query(Env(kind, 3), "history", reports).History, StringComparison.Ordinal);
    }

    /// <summary>
    /// The clocks of two machines differ, so one run of the window that seems to have ended after this one is its past all the
    /// same: the order is the ledger's, and only a window that ended after it altogether is none of its past.
    /// </summary>
    [Fact]
    public void A_run_being_generated_is_read_against_a_run_that_a_fast_clock_stamped_after_it()
    {
        for (var run = 1; run <= 3; run++)
            _world.Recorded("gh", run, [.. Steady(), Place]);
        _world.Recorded("gh", 5, [.. Steady(), Place], second: 8);

        var reports = _world.Run("gh", 5, "now", [.. Steady(), Place.Fails()], second: 0, configure: o => o.HistoryRunId = "gh:9006:1");

        Assert.Contains("passed in gh:9005:1", File.ReadAllText(Path.Combine(reports, "Failures.md")), StringComparison.Ordinal);
        Assert.Contains("1 broke", _world.Query(_ => null, "history", reports).History, StringComparison.Ordinal);
    }

    // ─── A line left twice, and a line left half written ───────

    /// <summary><c>merge=union</c> can leave one run's line on both sides of a merge. It is one run, where it was first.</summary>
    [Fact]
    public void A_line_left_twice_counts_once_everywhere()
    {
        _world.Recorded("gh", 1, [.. Steady(), Place]);
        _world.Recorded("gh", 2, [.. Steady(), Place]);
        _world.Recorded("gh", 3, [.. Steady(), Place.Fails()]);
        var third = File.ReadLines(_world.Ledger).Last();
        _world.Recorded("gh", 4, [.. Steady(), Place.Fails()]);
        File.AppendAllText(_world.Ledger, third + "\n");
        var reports = _world.Run("gh", 5, "run5", [.. Steady(), Place.Fails()]);
        var place = Array.FindIndex([.. Steady(), Place], r => r.Name == Place.Name);

        var scenario = _world.Query(Env("gh", 5), "history", reports, $"s{place}");
        Assert.True(scenario.Exit == 0, scenario.ToString());
        Assert.Contains("failing since: gh:9003:1", scenario.Out, StringComparison.Ordinal);
        var history = _world.Query(Env("gh", 5), "history", reports);
        Assert.Contains("1 still failing (4 runs recorded in the main stream", history.History, StringComparison.Ordinal);
        Assert.Contains("PPFFF", history.Out, StringComparison.Ordinal);
        Assert.Contains("runs   4 in the window", _world.History("show").Out, StringComparison.Ordinal);
        // It takes no other run's place in a window either.
        Assert.Contains("4 runs recorded", _world.Query(Env("gh", 5), "history", reports, "--window", "4").History, StringComparison.Ordinal);

        foreach (var rewrite in new[] { "compact", "prune" })
        {
            var kept = File.ReadAllText(_world.Ledger);
            Assert.Equal(0, _world.History(rewrite).Exit);
            Assert.Equal(["gh:9001:1", "gh:9002:1", "gh:9003:1", "gh:9004:1"], _world.RunLines().Select(l => HistoryJson.Peek(l).Id));
            Assert.Equal(0, _world.History("verify").Exit);
            File.WriteAllText(_world.Ledger, kept);
        }
    }

    /// <summary>
    /// A killed writer, or a full disk, can leave a line half written. Every reader skips it, so it is no record of the run: it was
    /// taken for one, and the run could never be recorded again.
    /// </summary>
    [Fact]
    public void A_run_whose_line_was_left_half_written_is_recorded_again_and_read_by_its_whole_line()
    {
        for (var run = 1; run <= 2; run++)
            _world.Recorded("gh", run, [.. Steady(), Place]);
        var reports = _world.Run("gh", 3, "run3", [.. Steady(), Place.Fails()]);
        Record(reports);
        var lines = File.ReadAllLines(_world.Ledger);
        var whole = lines[^1];
        File.WriteAllText(_world.Ledger, string.Join("\n", lines[..^1]) + "\n" + whole[..(whole.Length / 2)]);

        var said = _world.History("record", reports);

        Assert.Contains("recorded   gh:9003:1", said.Out, StringComparison.Ordinal);
        Assert.Equal(["gh:9001:1", "gh:9002:1", "gh:9003:1"], _world.Ids());
        Assert.Contains("duplicate  gh:9003:1", _world.History("record", reports).Out, StringComparison.Ordinal);
        _world.Recorded("gh", 4, [.. Steady(), Place.Fails()]);
        var next = _world.Run("gh", 5, "run5", [.. Steady(), Place.Fails()]);
        Assert.Contains("failing since gh:9003:1", _world.Query(Env("gh", 5), "history", next).Out, StringComparison.Ordinal);
    }
}
