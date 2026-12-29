using System.Runtime.CompilerServices;
using System.Text.Json;
using Kronikol.History;
using Kronikol.Tool;

namespace Kronikol.Tests.Tool;

/// <summary>
/// A ledger held to a size (plans/HISTORY_SIZE_PLAN.md 5.3, #246): <c>record --max-size</c> and <c>prune --max-size</c> write the
/// older lines smaller first, then drop what costs nobody a verdict: runs further back than a reader looks, branches gone
/// quiet, and only then the oldest runs of the suite that weighs most. No more of any than the size asks.
/// </summary>
public class HistoryLedgerSizeTests : IDisposable
{
    private const string Now = History.LedgerRuns.Now, Before = History.LedgerRuns.Before;
    private static readonly DateTimeOffset At = new(2026, 12, 27, 9, 0, 0, TimeSpan.Zero);
    private readonly string _dir = Directory.CreateTempSubdirectory("kronikol-ledger-size").FullName;
    private string Ledger => Path.Combine(_dir, "history.jsonl");

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    /// <summary>Run <paramref name="n"/> of a suite of <paramref name="scenarios"/>, each making a call of its own; <paramref name="variant"/> changes the calls.</summary>
    private static HistoryFragment Run(int n, string suite = "Suite", string branch = "main", int scenarios = 3, string generator = Now, string variant = "", string results = "")
    {
        var roster = HistoryRoster.Create(suite, Enumerable.Range(0, scenarios).Select(i => new HistoryRosterEntry(InteractionShape.Hash8(suite + i) + InteractionShape.Hash8(i + suite), $"{suite} scenario {i}", "Feature", null)).ToArray());
        var calls = Enumerable.Range(0, scenarios).Select(i => $"Caller>Api GET /{suite}/{i}{variant} 200").ToArray();
        var shapes = HistoryShapes.Create(calls);
        var index = shapes.Calls.Select((line, i) => (line, i)).ToDictionary(p => p.line, p => p.i, StringComparer.Ordinal);
        return new HistoryFragment(HistoryFormat.Version, roster, new HistoryRun
        {
            Id = $"gh:{n}:1", Suite = suite, Partial = false, At = At.AddHours(n), Branch = branch, Commit = "c" + n, Provider = "GitHubActions", Url = null, Shards = 1, RosterHash = roster.Hash,
            Results = results.PadRight(scenarios, 'P'), Attempts = new string('-', scenarios), Durations = calls.Select((_, i) => (int?)(100 + i)).ToArray(), Calls = calls.Select(_ => 1).ToArray(),
            ShapeSet = calls.Select(c => HistorySets.Fingerprint([c])).ToArray(), ShapeOrdered = calls.Select(InteractionShape.Hash8).ToArray(), ShapeVersion = InteractionShape.Version,
            ShapesHash = shapes.Hash, CallSets = calls.Select(c => (IReadOnlyList<int>?)[index[c]]).ToArray(), Errors = calls.Select(_ => (string?)null).ToArray(), Deps = ["Caller>Api"], Generator = generator
        }, shapes);
    }

    private void Append(HistoryFragment run) =>
        Assert.Equal(HistoryAppendOutcome.Appended, HistoryLedgerWriter.Append(Ledger, run.Roster, run.Run, run.Run.Generator!, shapes: run.Shapes).Outcome);

    /// <summary>Writes the run's fragment to a folder of its own and records it, with <paramref name="args"/> after the paths.</summary>
    private (string Output, string Error, int Exit) Record(IEnumerable<HistoryFragment> runs, params string[] args) => Record(_ => null, runs, args);

    private (string Output, string Error, int Exit) Record(Func<string, string?> getEnv, IEnumerable<HistoryFragment> runs, params string[] args)
    {
        var folder = Path.Combine(_dir, "in-" + Guid.NewGuid().ToString("N"));
        foreach (var run in runs)
        {
            var at = Path.Combine(folder, $"{run.Run.Suite}-{run.Run.Id.Replace(':', '_')}");
            Directory.CreateDirectory(at);
            File.WriteAllText(Path.Combine(at, HistoryFormat.FragmentFileName), HistoryFragment.Write(run.Roster, run.Run, run.Run.Generator!, run.Shapes));
        }
        var (output, error) = (new StringWriter(), new StringWriter());
        var exit = HistoryCommand.Run(["record", folder, "--history", Ledger, .. args], output, error, getEnv);
        return (output.ToString(), error.ToString(), exit);
    }

    private string Prune(params string[] args)
    {
        var (output, error) = (new StringWriter(), new StringWriter());
        Assert.True(HistoryCommand.Run(["prune", "--history", Ledger, .. args], output, error, _ => null) == 0, error.ToString());
        return output.ToString();
    }

    private HistoryLedger Read(int window = 0) => HistoryLedgerReader.Read(Ledger, window).Ledger!;
    private int[] RunsOf(string suite = "Suite", string? branch = null) =>
        Read().Runs(suite).Where(r => branch is null || r.Stream == branch).Select(r => int.Parse(r.Id.Split(':')[1])).ToArray();
    private long Size => new FileInfo(Ledger).Length;
    private static string Kb(double bytes) => (bytes / 1024).ToString("0.####", System.Globalization.CultureInfo.InvariantCulture) + "KB";

    private static string Reading(HistoryLedger ledger, string id)
    {
        var run = ledger.Runs("Suite").Single(r => r.Id == id);
        var read = HistoryAnalyzer.Analyse(ledger, ledger.Roster(run.RosterHash)!, run, new HistoryAnalysisOptions { MinRuns = 2 });
        return JsonSerializer.Serialize(new { read.RunsRecorded, read.Absent, Rows = read.Scenarios.Select(s => new { s.StableId, s.Name, s.Evidence, s.Series, Verdicts = s.Verdicts.Order() }) });
    }

    [Fact]
    public void A_ledger_under_its_size_is_only_added_to()
    {
        for (var n = 1; n <= 60; n++) Append(Run(n));
        var before = File.ReadAllBytes(Ledger);

        var (output, _, exit) = Record([Run(61)], "--max-size", "10MB");

        Assert.Equal(0, exit);
        Assert.DoesNotContain("held to", output, StringComparison.Ordinal);
        Assert.Equal(before, File.ReadAllBytes(Ledger)[..before.Length]);
        Assert.Equal(61, RunsOf().Length);
    }

    [Fact]
    public void Older_lines_are_written_smaller_before_any_run_goes()
    {
        for (var n = 1; n <= 30; n++) Append(Run(n, scenarios: 40, generator: Before, variant: n % 3 == 0 ? "x" : ""));
        var whole = Size;

        var (output, _, _) = Record([Run(31, scenarios: 40)], "--max-size", Kb(whole * 0.8));

        Assert.Equal(31, RunsOf().Length);
        Assert.Contains(": 30 lines written smaller; ", output, StringComparison.Ordinal);
        Assert.InRange(Size, 1, whole * 8 / 10);
        Assert.Empty(HistoryLedgerReader.Verify(Ledger));
    }

    /// <summary>A run with <c>HistoryShapes</c> off, or an import: nothing on its lines names a call.</summary>
    private static HistoryFragment Bare(HistoryFragment run) => run with
    {
        Shapes = null, Run = run.Run with { ShapeSet = null, ShapeOrdered = null, ShapesHash = null, CallSets = null, Calls = null, ShapeVersion = null, Deps = null }
    };

    [Fact]
    public void A_suite_that_records_no_calls_is_written_smaller_too_before_any_run_goes()
    {
        // Its size is in the names, which every scenario list said again; a search for lines that name calls found none.
        for (var n = 1; n <= 30; n++) Append(Bare(Run(n, scenarios: 40 + n % 5, generator: Before)));
        using (var file = File.OpenRead(Ledger))
            Assert.False(HistoryLedgerConversion.HasLargerLines(file), "the suite's own Kronikol still needs the larger lines");
        Append(Bare(Run(31, scenarios: 40)));

        var (output, _, _) = Record([Bare(Run(32, scenarios: 40))], "--max-size", Kb(Size * 0.7));

        Assert.Contains("written smaller", output, StringComparison.Ordinal);
        Assert.Equal(Enumerable.Range(1, 32), RunsOf());
        Assert.Empty(HistoryLedgerReader.Verify(Ledger));
        using (var file = File.OpenRead(Ledger))
            Assert.False(HistoryLedgerConversion.HasLargerLines(file), "written smaller once is enough");
    }

    [Theory]
    [InlineData(2, ": 2 scenario lists written smaller; ")]
    [InlineData(1, " runs dropped: ")]
    public void Scenario_lists_from_before_the_upgrade_are_written_smaller_where_that_saves(int lists, string said)
    {
        // A list names its scenarios for as long as a run has it, and every run since the upgrade says only what it adds. Written
        // smaller, two lists say the names once; one alone would say its ids twice.
        for (var n = 1; n <= 2; n++) Append(Run(n, scenarios: lists == 1 ? 60 : 60 + n, generator: Before));
        for (var n = 3; n <= 62; n++) Append(Run(n, scenarios: lists == 1 ? 60 : 61 + n % 2));
        Prune("--window", "60");
        var text = File.ReadAllText(Ledger);
        Assert.DoesNotContain("callSets", text, StringComparison.Ordinal);
        Assert.Equal(lists, text.Split("\"names\":[\"Suite scenario 0\"").Length - 1);
        using (var file = File.OpenRead(Ledger))
            Assert.Equal(lists > 1, HistoryLedgerConversion.HasLargerLines(file));
        var before = Size;

        var (output, _, _) = Record([Run(63, scenarios: lists == 1 ? 60 : 61)], "--max-size", Kb(before));

        Assert.Contains(said, output, StringComparison.Ordinal);
        Assert.InRange(Size, 1, before);
        Assert.Equal((lists > 1, lists > 1), (output.Contains("written smaller", StringComparison.Ordinal), RunsOf()[0] == 3));
        Assert.Equal("Suite scenario 0", Read().Roster(Read().LatestRun("Suite")!.RosterHash)!.Names[0]);
        Assert.Empty(HistoryLedgerReader.Verify(Ledger));
        using (var file = File.OpenRead(Ledger))
            Assert.False(HistoryLedgerConversion.HasLargerLines(file));
    }

    [Fact]
    public void A_scenario_list_that_is_small_already_is_not_said_to_be_written_smaller()
    {
        // Two lists from before the upgrade, whose runs have left, and one since: the newest runs have all three.
        for (var n = 1; n <= 2; n++) Append(Run(n, scenarios: 60 + n, generator: Before));
        for (var n = 3; n <= 8; n++) Append(Run(n, scenarios: 61 + n % 3));
        Prune("--window", "6");
        Assert.Equal(3, Read().Rosters.Count);

        var (output, _, _) = Record([Run(9, scenarios: 61)], "--max-size", Kb(Size));

        Assert.Contains(": 2 scenario lists written smaller; ", output, StringComparison.Ordinal);
        Assert.Equal(Enumerable.Range(3, 7), RunsOf());
    }

    [Fact]
    public void Lines_that_would_grow_are_not_written_again()
    {
        // Two runs from before the upgrade that share no scenario, with an error and an attempt counted: each name is said once as it
        // is, and said in a line of its own it would have its id beside it a second time.
        static HistoryFragment One(int n, string generator, string id) =>
            Bare(History.LedgerRuns.Run(n, generator, new History.LedgerRuns.S(id, "Scenario " + id, "", generator == Before ? 'F' : 'P', '1', generator == Before ? "boom" : null)));
        Append(One(1, Before, "a"));
        Append(One(2, Before, "b"));
        for (var n = 3; n <= 6; n++) Append(One(n, Now, "c"));
        using (var file = File.OpenRead(Ledger))
            Assert.True(HistoryLedgerConversion.HasLargerLines(file), "there is something to try");
        var before = File.ReadAllLines(Ledger);

        var (output, _, _) = Record([One(7, Now, "c")], "--max-size", Kb(Size));

        Assert.Contains(": 1 run dropped: ", output, StringComparison.Ordinal);
        Assert.DoesNotContain("written smaller", output, StringComparison.Ordinal);
        Assert.Equal(before.Where(l => !l.Contains("\"gh:1:1\"", StringComparison.Ordinal) && !l.Contains("Scenario a", StringComparison.Ordinal)), File.ReadAllLines(Ledger)[..^2]);
        Assert.Equal(Enumerable.Range(2, 6), RunsOf());
    }

    [Fact]
    public void The_newest_run_reads_the_same_after_a_cut_to_its_window()
    {
        void Eighty()
        {
            File.Delete(Ledger);
            for (var n = 1; n <= 80; n++) Append(Run(n, scenarios: 6, variant: n % 7 == 0 ? "y" : "", results: n % 9 == 0 ? "PFP" : ""));
        }
        Eighty();
        var before = Reading(Read(), "gh:80:1");
        Append(Run(81, scenarios: 6));
        var next = Reading(Read(), "gh:81:1");

        // The newest run is read against the 50 before it, and the next one against 50 that end with it: 51 runs hold both.
        Eighty();
        Prune("--window", "51");
        Assert.Equal(Enumerable.Range(30, 51), RunsOf());
        Assert.Equal(before, Reading(Read(), "gh:80:1"));
        Append(Run(81, scenarios: 6));
        Assert.Equal(next, Reading(Read(), "gh:81:1"));

        // And that is the window a size keeps to, as long as it can.
        Eighty();
        var said = Prune("--max-size", Kb(Size * 0.7));
        Assert.Equal(Enumerable.Range(30, 51), RunsOf().TakeLast(51));
        Assert.Matches(@"held to [0-9.]+ MB: \d+ runs dropped: \d+ more than 50 back on their branch; ", said);
    }

    [Fact]
    public void A_run_again_reads_the_same_after_a_cut_to_its_window()
    {
        // Attempt 2 is read against what was there before attempt 1, so that one and the runs since take no place of its window.
        for (var n = 1; n <= 60; n++) Append(Run(n, results: n is 8 or 40 ? "F" : ""));
        Append(Run(61));
        var again = Run(60, results: "F");
        Append(again with { Run = again.Run with { Id = "gh:60:2", At = At.AddHours(62) } });
        var before = Reading(Read(), "gh:60:2");
        Assert.Contains("\"RunsRecorded\":50", before, StringComparison.Ordinal);
        var whole = File.ReadAllBytes(Ledger);

        // Held to ever less, until the next to go is one a reader looks back to.
        var kept = "";
        for (var limit = Size; ; limit -= 100)
        {
            using var file = File.OpenRead(Ledger);
            var cut = HistoryLedgerCut.Read(file, Now);
            if (cut.HoldTo(limit, HistoryLimit.DefaultWindow, new HashSet<string>()).InsideTheWindow > 0)
                break;
            kept = Written(cut);
        }
        File.WriteAllText(Ledger, kept);
        Assert.Equal((10, 53), (RunsOf()[0], RunsOf().Length));
        Assert.Equal(before, Reading(Read(), "gh:60:2"));

        // A window that is asked for is that many runs.
        File.WriteAllBytes(Ledger, whole);
        Prune("--window", "51");
        Assert.Equal(51, RunsOf().Length);
    }

    [Fact]
    public void Prune_keeps_the_window_of_each_branch()
    {
        // Two runs in three are of feature branches: kept by suite, the last 50 runs left main with 16 of its own.
        for (var n = 1; n <= 180; n++) Append(Run(n, branch: n % 3 == 0 ? "main" : "feature/" + n % 5));

        Prune("--window", "50");

        Assert.Equal(50, RunsOf(branch: "main").Length);
        Assert.Equal(180, RunsOf(branch: "main").Max());
    }

    [Fact]
    public void The_suites_of_one_run_are_not_idle_branches()
    {
        // The suites of a run are recorded one after another, so judged suite by suite all but the last had gone quiet.
        for (var n = 1; n <= 12; n++)
            foreach (var suite in new[] { "A", "B", "C" })
            {
                Append(Run(n, suite, "main", 10));
                if (n <= 4) Append(Run(100 + n, suite, "old/" + n, 10));
            }

        var (output, _, _) = Record([Run(13, "A", "main", 10), Run(13, "B", "main", 10), Run(13, "C", "main", 10)], "--max-size", Kb(Size * 0.9));

        Assert.Matches(@" runs dropped: \d+ of \d+ idle branches \(old/1, old/2", output);
        Assert.All(new[] { "A", "B", "C" }, s => Assert.Equal(13, RunsOf(s, "main").Length));
        // The longest without a run goes first, in every suite, and no more of them than the size asks.
        var left = new[] { "A", "B", "C" }.Select(s => Read().Runs(s).Select(r => r.Stream).Where(b => b != "main").Distinct().Order().ToArray()).ToArray();
        Assert.Equal(left[0], left[1]);
        Assert.Equal(left[1], left[2]);
        Assert.NotEmpty(left[0]);
        Assert.DoesNotContain("old/1", left[0]);
    }

    [Fact]
    public void Every_suites_trunk_and_a_named_branch_stay()
    {
        // Two services in one ledger, one on main and one on develop, which ran once on main; and a branch asked to stay.
        for (var n = 1; n <= 20; n++) Append(Run(n, "Shop", "develop", 10));
        Append(Run(21, "Shop", "main", 10));
        Append(Run(22, "Shop", "release/1", 10));
        Append(Run(23, "Shop", "feature/x", 10));
        for (var n = 30; n <= 50; n++) Append(Run(n, "Till", "main", 10));

        Record([Run(51, "Till", "main", 10)], "--max-size", Kb(Size * 0.97), "--keep-branch", "release/1");

        Assert.Equal(20, RunsOf("Shop", "develop").Length);
        Assert.Single(RunsOf("Shop", "release/1"));
        Assert.Empty(RunsOf("Shop", "feature/x"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_pull_requests_target_stays(bool pullRequest)
    {
        // The run is read against its target, which had been quiet longest.
        Append(Run(1, branch: "develop", scenarios: 10));
        for (var n = 2; n <= 5; n++) Append(Run(n, branch: "old/" + n, scenarios: 10));
        for (var n = 6; n <= 20; n++) Append(Run(n, scenarios: 10));

        Record(name => !pullRequest ? null : name switch { "GITHUB_ACTIONS" => "true", "GITHUB_EVENT_NAME" => "pull_request", "GITHUB_BASE_REF" => "develop", _ => null },
            [Run(21, branch: "feature/x", scenarios: 10)], "--max-size", Kb(Size * 0.95));

        Assert.Equal(pullRequest ? 1 : 0, RunsOf(branch: "develop").Length);
        Assert.Empty(RunsOf(branch: "old/2"));
        Assert.Equal([21], RunsOf(branch: "feature/x"));
        Assert.Equal(15, RunsOf(branch: "main").Length);
    }

    [Fact]
    public void A_finished_release_branch_is_not_the_trunk_for_having_more_runs()
    {
        // Both fill the window once cut to it, and only one of them still runs.
        for (var n = 1; n <= 70; n++) Append(Run(n, branch: "release/1"));
        for (var n = 71; n <= 130; n++) Append(Run(n));
        using var file = new FileStream(Ledger, FileMode.Open, FileAccess.Read);
        var cut = HistoryLedgerCut.Read(file, Now);

        var held = cut.HoldTo((long)(file.Length * 0.6), 51, new HashSet<string>());

        Assert.Equal(["release/1"], held.IdleBranches);
        Assert.Equal((19 + 9, 51, 0), (held.PastTheWindow, held.Idle, held.InsideTheWindow));
        Assert.Equal(51, cut.RunsLeft);
    }

    [Theory]
    [InlineData(3, ": 7 runs dropped: 3 of 3 idle branches (old/1, old/2, old/3), 4 a reader looks back to (Suite on main down to 1); ")]
    [InlineData(5, ": 9 runs dropped: 5 of 5 idle branches (old/1, old/2, old/3, …), 4 a reader looks back to (Suite on main down to 1); ")]
    public void The_branches_that_went_are_counted_and_the_three_longest_idle_named(int branches, string said)
    {
        for (var n = 1; n <= branches; n++) Append(Run(n, branch: "old/" + n));
        for (var n = 10; n <= 13; n++) Append(Run(n));

        var (output, _, _) = Record([Run(14)], "--max-size", "1KB");

        Assert.Contains(said, output, StringComparison.Ordinal);
    }

    [Fact]
    public void A_large_suite_makes_its_own_room()
    {
        for (var n = 1; n <= 40; n++)
        {
            Append(Run(n, "Large", "main", 300));
            foreach (var small in Enumerable.Range(0, 5)) Append(Run(n, "Small" + small, "main", 3));
        }

        var (output, _, _) = Record([Run(41, "Large", "main", 300)], "--max-size", Kb(Size * 0.7));

        Assert.InRange(RunsOf("Large").Length, 2, 39);
        Assert.All(Enumerable.Range(0, 5), i => Assert.Equal(40, RunsOf("Small" + i).Length));
        Assert.Contains($"Large on main down to {RunsOf("Large").Length}", output, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0.9)]
    [InlineData(0.5)]
    [InlineData(0.2)]
    public void What_a_run_frees_is_counted_to_the_entry(double share)
    {
        for (var n = 1; n <= 70; n++) Append(Run(n, scenarios: 5 + n % 4, variant: n % 5 == 0 ? "v" + n : "", branch: n % 6 == 0 ? "b" + n : "main"));
        var limit = (long)(Size * share);
        using var file = new FileStream(Ledger, FileMode.Open, FileAccess.Read);
        var cut = HistoryLedgerCut.Read(file, Now);
        Assert.Equal(file.Length, cut.Size);

        cut.HoldTo(limit, 51, new HashSet<string>());

        using var written = new MemoryStream();
        cut.Write(written);
        // The size it stopped at is the size it writes, and one run fewer dropped would not have fitted.
        Assert.Equal(cut.Size, written.Length);
        Assert.InRange(written.Length, 1, limit);
        Assert.InRange(limit - written.Length, 0, 3000);
    }

    /// <summary>What the cut writes, which weighs what it said.</summary>
    private static string Written(HistoryLedgerCut cut)
    {
        using var written = new MemoryStream();
        cut.Write(written);
        Assert.Equal(cut.Size, written.Length);
        return System.Text.Encoding.UTF8.GetString(written.ToArray());
    }

    [Fact]
    public void A_byte_that_is_no_text_is_weighed_as_it_is_written()
    {
        // Read as a reader reads it, one byte is a mark of three when it is written back.
        for (var n = 1; n <= 4; n++) Append(Run(n, branch: n % 2 == 0 ? "main" : "cafX"));
        File.WriteAllBytes(Ledger, System.Text.Encoding.Latin1.GetBytes(File.ReadAllText(Ledger).Replace("cafX", "caf\u00E9", StringComparison.Ordinal)));

        using var file = File.OpenRead(Ledger);
        Assert.Contains("caf\uFFFD", Written(HistoryLedgerCut.Read(file, Now)), StringComparison.Ordinal);
    }

    [Fact]
    public void A_line_that_loses_some_of_its_entries_is_weighed_without_them_and_their_commas()
    {
        // The first run's lines say what six scenarios are called and call, and the second run uses the first three of them.
        Append(Run(1, scenarios: 6));
        Append(Run(2, scenarios: 3));
        using (var file = new FileStream(Ledger, FileMode.Open, FileAccess.Read))
        {
            var cut = HistoryLedgerCut.Read(file, Now);
            cut.KeepTheLast(1);
            Assert.True(cut.Size < file.Length);
            Assert.DoesNotContain("Suite scenario 5", Written(cut), StringComparison.Ordinal);
        }

        // And entries nobody uses from the start, which a tool that does not know these lines leaves when it drops a run.
        File.WriteAllLines(Ledger, File.ReadAllLines(Ledger).Where(l => !l.Contains("\"gh:1:1\"", StringComparison.Ordinal)));
        using var left = new FileStream(Ledger, FileMode.Open, FileAccess.Read);
        var text = Written(HistoryLedgerCut.Read(left, Now));
        Assert.DoesNotContain("Suite scenario 5", text, StringComparison.Ordinal);
        Assert.Contains("Suite scenario 2", text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_line_somebody_put_spaces_in_is_kept_whole()
    {
        // What stands between two entries is written with them, so a line cut by the entry would not weigh what it was counted for.
        Append(Run(1, scenarios: 6));
        Append(Run(2, scenarios: 3));
        var lines = File.ReadAllLines(Ledger);
        var at = Array.FindIndex(lines, l => l.StartsWith("{\"t\":\"scenarios\"", StringComparison.Ordinal));
        lines[at] = lines[at].Replace("\",\"", "\", \"", StringComparison.Ordinal);
        File.WriteAllLines(Ledger, lines);

        using var file = File.OpenRead(Ledger);
        var cut = HistoryLedgerCut.Read(file, Now);
        cut.KeepTheLast(1);

        var text = Written(cut);
        Assert.Contains(lines[at] + "\n", text, StringComparison.Ordinal);
        Assert.DoesNotContain("\"gh:1:1\",\"suite\"", text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_list_of_the_runs_that_left_that_says_more_than_this_Kronikol_knows_stays_as_it_is()
    {
        for (var n = 5; n <= 7; n++) Append(Run(n));
        // As a later Kronikol may write it, with what this one would lose if it took the ids into a list of its own.
        const string newer = "{\"t\":\"dropped\",\"ids\":[\"gh:1:1\",\"gh:2:1\"],\"why\":[\"size\",\"window\"]}";
        File.AppendAllText(Ledger, newer + "\n");

        Prune("--window", "2");

        var lines = File.ReadAllLines(Ledger);
        Assert.Contains(newer, lines);
        Assert.Equal("{\"t\":\"dropped\",\"ids\":[\"gh:5:1\"]}", lines[^1]);
        Assert.Equal(["gh:1:1", "gh:2:1", "gh:5:1"], Read().Dropped.Ids);
        foreach (var gone in new[] { 2, 5 })
            Assert.Contains($"dropped    gh:{gone}:1", Record([Run(gone)]).Output, StringComparison.Ordinal);
    }

    [Fact]
    public void Compact_keeps_the_error_text_of_the_last_runs_of_every_suite_and_branch()
    {
        foreach (var (n, suite, branch) in new[] { (1, "Suite", "main"), (2, "Suite", "main"), (3, "Suite", "release"), (4, "Suite", "release"), (5, "Other", "main") })
            Append(History.LedgerRuns.Run(n, Now, suite, branch, History.LedgerRuns.A with { Result = 'F', Error = "boom " + n }));

        HistoryLedgerWriter.Compact(Ledger, 1, Now);

        Assert.Equal([null, "boom 2", null, "boom 4"], Read().Runs("Suite").Select(r => r.ErrorAt(0)));
        Assert.Equal(["boom 5"], Read().Runs("Other").Select(r => r.ErrorAt(0)));
    }

    [Fact]
    public void No_more_runs_go_than_the_size_asks()
    {
        for (var n = 1; n <= 80; n++) Append(Run(n, scenarios: 10));
        var weight = File.ReadAllLines(Ledger)[^1].Length + 1;
        var limit = Size - weight * 5 / 2;

        // Two and a half runs' worth is three runs, though 29 are further back than a reader looks; the names of three take a little more.
        Prune("--max-size", Kb(limit));

        Assert.Equal(Enumerable.Range(4, 77), RunsOf());

        // Under it there is nothing to do, and not a byte is written again.
        var bytes = File.ReadAllBytes(Ledger);
        Assert.Contains("nothing to do", Prune("--max-size", "1MB"), StringComparison.Ordinal);
        Assert.Equal(bytes, File.ReadAllBytes(Ledger));
    }

    [Fact]
    public void The_run_being_recorded_counts_too()
    {
        for (var n = 1; n <= 60; n++) Append(Run(n, scenarios: 10));
        var limit = Size + 100;

        Record([Run(61, scenarios: 10)], "--max-size", Kb(limit));

        Assert.InRange(Size, 1, limit);
        Assert.Equal(61, RunsOf()[^1]);
    }

    [Fact]
    public void A_renamed_scenario_is_found_by_the_name_the_ledger_gives_it()
    {
        // Its roster line holds ids alone, and what they were called is a line of its own.
        Append(Run(1));
        var run = Run(2);
        var roster = HistoryRoster.Create("Suite", run.Roster.Entries().Select((e, i) => i == 1 ? e with { StableId = "feedfacefeedface" } : e).ToArray());

        var (output, _, _) = Record([run with { Roster = roster, Run = run.Run with { RosterHash = roster.Hash } }]);

        Assert.Contains($"{run.Roster.Ids[1]}", output, StringComparison.Ordinal);
        Assert.Contains("feedfacefeedface", output, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("1MB")]
    [InlineData("1KB")]
    public void A_ledger_a_shell_saved_in_another_encoding_is_recorded_to_in_utf8(string? size)
    {
        // Windows PowerShell's `>` saves what a command prints as UTF-16, and a line added behind that in UTF-8 is read by nobody.
        for (var n = 1; n <= 5; n++) Append(Run(n));
        File.WriteAllText(Ledger, File.ReadAllText(Ledger), System.Text.Encoding.Unicode);

        var (output, _, exit) = Record([Run(6)], size is null ? [] : ["--max-size", size]);

        Assert.True(exit == 0 && output.Contains("1 run(s) recorded", StringComparison.Ordinal), output);
        Assert.Equal((byte)'{', File.ReadAllBytes(Ledger)[0]);
        Assert.Equal(size == "1KB" ? [6] : [1, 2, 3, 4, 5, 6], RunsOf());
        Assert.Empty(HistoryLedgerReader.Verify(Ledger));
        Assert.False(File.Exists(Ledger + ".new"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("\r\n\r\n")]
    public void A_file_with_no_line_in_it_becomes_a_ledger(string nothing)
    {
        File.WriteAllText(Ledger, nothing);

        Record([Run(1)], "--max-size", "50MB");

        Assert.StartsWith("{\"t\":\"header\"", File.ReadAllText(Ledger), StringComparison.Ordinal);
        Assert.Empty(HistoryLedgerReader.Verify(Ledger));
    }

    [Fact]
    public void A_file_that_is_no_ledger_is_not_held_to_a_size()
    {
        var notes = "# Notes\n\n" + new string('x', 5000) + "\n";
        File.WriteAllText(Ledger, notes);

        var error = new StringWriter();
        Assert.Equal(1, HistoryCommand.Run(["prune", "--history", Ledger, "--max-size", "1KB"], new StringWriter(), error, _ => null));

        Assert.Contains("holds no line of a ledger", error.ToString(), StringComparison.Ordinal);
        Assert.Equal(notes, File.ReadAllText(Ledger));
    }

    [Fact]
    public void Runs_recorded_together_see_each_other()
    {
        Record([Run(1), Run(2)]);

        Assert.Equal(["header", "scenarios", "roster", "sets", "run", "run"], File.ReadLines(Ledger).Select(l => JsonDocument.Parse(l).RootElement.GetProperty("t").GetString()));
    }

    [Theory]
    [InlineData("feature/x", false)]
    [InlineData("main", true)]
    public void A_run_is_partial_against_the_last_full_run_of_its_own_branch(string between, bool wasPartial)
    {
        // Ten scenarios on main, then a run of four that is another branch's, or main's own and partial itself.
        Append(Run(1, scenarios: 10));
        var four = Run(2, branch: between, scenarios: 4);
        Append(four with { Run = four.Run with { Partial = wasPartial } });
        var eight = Run(3, scenarios: 8);

        Record([eight with { Run = eight.Run with { Partial = null } }]);

        Assert.True(Read().LatestRun("Suite")!.Partial);
    }

    [Fact]
    public void The_rules_a_run_is_bridged_to_are_those_the_reader_finds()
    {
        HistoryShapeTemplate[] first = [new(@"tenant\d+", "{tenant}")], second = [new(@"cust\d+", "{cust}")];
        for (var n = 1; n <= 70; n++)
        {
            var templates = n <= 10 ? first : second;
            var run = Run(n, branch: n is 5 or > 60 ? "release" : "main");
            Append(run with { Run = run.Run with { ShapeTemplates = templates, ShapeRules = HistoryShapeRules.Create(templates)!.Hash, ShapeVersion = n % 2 == 0 ? InteractionShape.Version : 9 } });
        }
        using var file = new FileStream(Ledger, FileMode.Open, FileAccess.Read, FileShare.Read);

        static string[] Named(IEnumerable<HistoryRule> rules) => rules.Select(r => $"{r.Version} {r.Patterns?.Hash}").Order().ToArray();
        var index = HistoryLedgerIndex.Read(file).Ledger.RulesOf("Suite");

        Assert.Equal(Named(Read(50).RulesOf("Suite")), Named(index));
        // The first templates are more than fifty runs back on main, and on the release branch within reach.
        Assert.Contains($"9 {HistoryShapeRules.Create(first)!.Hash}", Named(index));
        Assert.DoesNotContain($"{InteractionShape.Version} {HistoryShapeRules.Create(first)!.Hash}", Named(index));
    }

    [Fact]
    public void A_run_is_bridged_to_the_rules_of_its_window_and_to_none_from_further_back()
    {
        // The next run looks back to 50: rule 9 was last used by the third of 53, and rule 10 by the fourth.
        for (var n = 1; n <= 53; n++)
            Append(Run(n) is var run && n <= 4 ? run with { Run = run.Run with { ShapeVersion = n <= 3 ? 9 : 10 } } : run);
        var next = Run(54);

        Record([next with { Run = next.Run with { Bridge = new[] { "9", "10", "11" }.ToDictionary(rule => rule, _ => new HistoryBridge()) } }]);

        Assert.Equal(["10"], Read().Runs("Suite")[^1].Bridge!.Keys);
    }

    [Fact]
    public void The_newest_thousand_that_left_are_remembered()
    {
        var dropped = new HistoryDropped();
        for (var n = 1; n <= 1005; n++) dropped.Add($"gh:{n}:1", n);
        dropped.Add("gh:7:1", 3);

        Assert.Equal([false, true, true], new[] { 5, 6, 1005 }.Select(n => dropped.Contains($"gh:{n}:1")));
        Assert.Equal(1000, JsonDocument.Parse(dropped.Line!).RootElement.GetProperty("ids").GetArrayLength());
        Assert.Equal(dropped.Line!.Length + 1, dropped.Bytes);
        Assert.Equal((null, 0), (new HistoryDropped().Line, new HistoryDropped().Bytes));

        // The suites of a run go one by one, and it is as new as the last of its lines.
        dropped.Add("gh:6:1", 2000);
        Assert.Equal(("gh:7:1", "gh:6:1", 1000), (dropped.Ids.First(), dropped.Ids.Last(), dropped.Ids.Count));
        dropped.Add("gh:6:1", 1);
        Assert.Equal("gh:6:1", dropped.Ids.Last());
        Assert.Equal(dropped.Line!.Length + 1, dropped.Bytes);
    }

    [Fact]
    public void The_newest_that_left_are_remembered_and_not_the_last_to_go()
    {
        // Whole branches go after the runs past the window, though they are older: 1,100 pull requests since finished, then 200 runs of main.
        var index = HistoryLedgerIndex.Read(new MemoryStream());
        var lines = new List<string> { HistoryJson.HeaderLine(Now) };
        for (var n = 1; n <= 1300; n++)
        {
            var run = Run(n, branch: n <= 1100 ? "pr/" + n : "main");
            foreach (var line in HistoryLedgerWriter.LinesOf(run.Roster, run.Run, run.Shapes, index))
            {
                lines.Add(line);
                index.Add(line);
            }
        }
        File.WriteAllLines(Ledger, lines);

        Prune("--max-size", "30KB");

        var kept = RunsOf(branch: "main");
        Assert.Equal((51, 1300), (kept.Length, kept[^1]));
        var left = Read().Dropped.Ids.Select(id => int.Parse(id.Split(':')[1])).ToArray();
        Assert.Equal(Enumerable.Range(kept[0] - 1000, 1000), left);
        // A later cut's are newer still.
        for (var n = 1301; n <= 1303; n++) Append(Run(n));
        Prune("--window", "50");
        Assert.Equal((kept[0] - 996, 1253), (int.Parse(Read().Dropped.Ids.First().Split(':')[1]), int.Parse(Read().Dropped.Ids.Last().Split(':')[1])));
    }

    [Fact]
    public void The_newest_run_of_every_suite_and_the_branch_recorded_always_stay()
    {
        // Whatever the size: each suite's trunk keeps its newest, and so does the branch the run being recorded is on.
        for (var n = 1; n <= 3; n++) Append(Run(n, scenarios: 20));
        Append(Run(4, "Once", scenarios: 20));

        Record([Run(5, branch: "feature/x", scenarios: 20)], "--max-size", "1KB");

        Assert.Equal([3], RunsOf(branch: "main"));
        Assert.Equal([5], RunsOf(branch: "feature/x"));
        Assert.Equal([4], RunsOf("Once"));
    }

    [Fact]
    public void The_newest_run_always_stays()
    {
        Append(Run(1, scenarios: 200));

        var (output, _, exit) = Record([Run(2, scenarios: 200)], "--max-size", "1KB");

        Assert.Equal(0, exit);
        Assert.Equal([2], RunsOf());
        Assert.True(Size > 1024);
        Assert.Contains("as far as it goes: 1 run dropped: 1 a reader looks back to (Suite on main down to 1); ", output, StringComparison.Ordinal);
    }

    [Fact]
    public void A_suite_that_was_never_recorded_is_not_refused_for_what_another_of_its_run_lost()
    {
        // Each suite is recorded by a job of its own. Another run comes in between, and the size takes the branch of the first.
        for (var n = 1; n <= 10; n++) Append(Run(n, "A", scenarios: 20));
        Append(Run(11, "A", "feature/x", scenarios: 20));
        Append(Run(10, "B", scenarios: 5));
        Record([Run(12, "A", scenarios: 20)], "--max-size", Kb(Size * 0.98));
        Assert.DoesNotContain(11, RunsOf("A"));
        Assert.True(Read().Dropped.Contains("gh:11:1"));

        Assert.Contains("1 run(s) recorded", Record([Run(11, "B", "feature/x", scenarios: 5)]).Output, StringComparison.Ordinal);
        Assert.Equal([10, 11], RunsOf("B"));

        // Nor does it matter for the suite that had it: its branch has gone whole, so there is no newer run it would stand behind.
        Assert.Contains("1 run(s) recorded", Record([Run(11, "A", "feature/x", scenarios: 20)]).Output, StringComparison.Ordinal);
        Assert.Contains("already there", Record([Run(11, "A", "feature/x", scenarios: 20)]).Output, StringComparison.Ordinal);
    }

    [Fact]
    public void A_late_suite_of_a_run_is_read_against_its_own_past_when_another_suite_of_it_has_left()
    {
        for (var n = 1; n <= 11; n++) Append(Run(n, "A", scenarios: 40));
        for (var n = 1; n <= 10; n++) Append(Run(n, "B", scenarios: 5));
        Record([Run(12, "A", scenarios: 40)], "--max-size", "1KB");
        Assert.Equal([12], RunsOf("A"));
        Assert.Equal([10], RunsOf("B"));
        Assert.True(Read().Dropped.Contains("gh:11:1"));

        // The list names runs and not their suites. What left is older than all there is of its suite and branch, and this one is not.
        var late = Run(11, "B", scenarios: 5);
        Assert.Equal(1, ReadAgain(late).RunsRecorded);
        Assert.Contains("1 run(s) recorded", Record([late]).Output, StringComparison.Ordinal);
        Assert.Equal([10, 11], RunsOf("B"));

        var gone = ReadAgain(Run(5, "B", scenarios: 5));
        Assert.Equal(0, gone.RunsRecorded);
        Assert.Contains("dropped    gh:5:1", Record([Run(5, "B", scenarios: 5)]).Output, StringComparison.Ordinal);
    }

    [Fact]
    public void A_command_waits_out_a_long_rewrite_by_another()
    {
        // A ledger of 93 MB is written smaller in ten seconds, and longer on a busy machine: past what a test run waits at its end.
        Append(Run(1));
        var other = new FileStream(Ledger, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        HistoryLock.InPlaceOfWaiting.Value = tried => { if (tried == 2000) other.Dispose(); };
        try
        {
            Assert.Equal(0, Record([Run(2)]).Exit);
        }
        finally
        {
            HistoryLock.InPlaceOfWaiting.Value = null;
            other.Dispose();
        }
        Assert.Equal([1, 2], RunsOf());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_writer_that_waits_for_a_ledger_whose_folder_goes_makes_it_again(bool command)
    {
        // The one that holds it made the file and its folder, adds nothing, and takes both back.
        var path = Path.Combine(_dir, "made", "history.jsonl");
        var other = HistoryLedgerSession.Open(path, Now);
        HistoryLock.InPlaceOfWaiting.Value = tried => { if (tried == 3) other.Dispose(); };
        try
        {
            if (command)
                using (var session = HistoryLedgerSession.Open(path, Now))
                {
                    session.Add(Run(1).Roster, Run(1).Run, Run(1).Shapes);
                    session.Save();
                }
            else
                Assert.Equal(HistoryAppendOutcome.Appended, HistoryLedgerWriter.Append(path, Run(1).Roster, Run(1).Run, Now, shapes: Run(1).Shapes).Outcome);
        }
        finally
        {
            HistoryLock.InPlaceOfWaiting.Value = null;
        }
        Assert.Single(HistoryLedgerReader.Read(path, 0).Ledger!.Runs("Suite"));
    }

    [Fact]
    public void Prune_to_no_size_drops_nothing()
    {
        for (var n = 1; n <= 60; n++) Append(Run(n));

        Assert.Contains("0 sets no limit", Prune("--max-size", "0"), StringComparison.Ordinal);
        Assert.Equal(60, RunsOf().Length);
        Prune("--max-size", "0", "--window", "20");
        Assert.Equal(20, RunsOf().Length);
    }

    [Fact]
    public void A_fragment_whose_run_names_another_scenario_list_is_not_recorded()
    {
        var run = Run(2);
        var (output, error, exit) = Record([Run(1), run with { Run = run.Run with { RosterHash = "0000000000000000" } }]);

        Assert.Equal(1, exit);
        Assert.Contains("1 run(s) recorded, 0 already there, 1 failed", output, StringComparison.Ordinal);
        Assert.Contains("names scenario list 0000000000000000 and holds " + run.Roster.Hash, error, StringComparison.Ordinal);
        Assert.Equal([1], RunsOf());
        Assert.Empty(HistoryLedgerReader.Verify(Ledger));
    }

    [Theory]
    [InlineData("past the window")]
    [InlineData("inside the window")]
    public void A_dropped_run_recorded_again_is_refused(string step)
    {
        // A `history` job re-run for a run whose line is gone: appended again it is the last of its suite, and the next is read against it.
        var runs = Enumerable.Range(1, step == "past the window" ? 60 : 10).Select(n => Run(n, scenarios: 20)).ToList();
        foreach (var run in runs) Append(run);
        Record([Run(99, scenarios: 20)], "--max-size", Kb(Size * (step == "past the window" ? 0.95 : 0.9)));
        Assert.DoesNotContain(1, RunsOf());

        var (output, _, exit) = Record([runs[0]]);

        Assert.Equal(0, exit);
        Assert.Contains("dropped    gh:1:1", output, StringComparison.Ordinal);
        Assert.Equal(99, RunsOf()[^1]);
        // One never recorded is not refused, however old, and whatever its clock said.
        Assert.Contains("1 run(s) recorded", Record([Run(77, scenarios: 20) is var late ? late with { Run = late.Run with { At = At.AddYears(-3) } } : late]).Output, StringComparison.Ordinal);
        Assert.Empty(HistoryLedgerReader.Verify(Ledger));
    }

    /// <summary>What a report of <paramref name="run"/> says when it is read against the ledger as it stands.</summary>
    private HistoryVerdicts ReadAgain(HistoryFragment run, string? against = null) =>
        HistoryAnalyzer.Analyse(Read(50), run.Roster, run.Run, new HistoryAnalysisOptions { MinRuns = 1, Branch = against }, shapes: run.Shapes);

    [Theory]
    [InlineData("held to a size")]
    [InlineData("pruned")]
    [InlineData("started later")]
    public void A_report_older_than_the_ledger_has_no_past_in_it(string how)
    {
        // A later run renamed a scenario and broke another. Read against it, the report of run 3 said that one was gone and one new.
        var third = Run(3, scenarios: 20);
        for (var n = 1; n <= 60; n++)
            if (how != "started later" || n > 10)
                Append(n == 3 ? third : Run(n, scenarios: n > 30 ? 12 : 20, results: n > 30 ? "F" : "", variant: n > 30 ? "x" : ""));
        if (how == "pruned") Prune("--window", "20");
        if (how == "held to a size") Record([Run(61, scenarios: 12)], "--max-size", Kb(Size * 0.6));
        Assert.DoesNotContain(3, RunsOf());

        var read = ReadAgain(third);

        Assert.Equal((0, true, 0), (read.RunsRecorded, read.ColdStart, read.Absent.Count));
        Assert.All(read.Scenarios, s => Assert.Equal((HistoryVerdictKind.Stable, 0), (s.Primary, s.RunsSeen)));
        Assert.Contains($"this run ended before {Read().Runs("Suite")[0].Id} (", read.ColdStartMessage, StringComparison.Ordinal);
    }

    [Fact]
    public void A_run_whose_line_a_merge_brought_back_is_read_where_it_stands()
    {
        // One branch dropped three runs and the other still has them: `merge=union` leaves their lines, and the list of those that left.
        for (var n = 1; n <= 4; n++) Append(Run(n, results: n == 2 ? "F" : ""));
        var whole = File.ReadAllText(Ledger);
        Prune("--window", "1");
        File.WriteAllText(Ledger, whole + File.ReadAllLines(Ledger)[^1] + "\n");
        Assert.Equal((4, true), (RunsOf().Length, Read().Dropped.Contains("gh:3:1")));

        var third = ReadAgain(Run(3));

        Assert.Equal((2, false), (third.RunsRecorded, third.ColdStart));
        Assert.True(third.Scenarios[0].Has(HistoryVerdictKind.Fixed));
        Assert.Contains("already there", Record([Run(3)]).Output, StringComparison.Ordinal);
    }

    [Fact]
    public void A_run_that_left_the_ledger_is_read_against_what_ended_before_it_on_another_branch_and_nothing_on_its_own()
    {
        // The clock of the machine that ran 6 is a day behind, so by the clocks alone the report of run 5 had a run before it on its branch.
        for (var n = 1; n <= 4; n++) Append(Run(n, results: n == 4 ? "F" : ""));
        var fifth = Run(5, branch: "feature/x");
        Append(fifth);
        var sixth = Run(6, branch: "feature/x");
        Append(sixth with { Run = sixth.Run with { At = At.AddDays(-1) } });
        Append(Run(7, branch: "feature/x"));
        for (var n = 8; n <= 9; n++) Append(Run(n));
        Prune("--window", "4");
        Append(Run(10, branch: "feature/x"));
        Prune("--window", "3");
        Assert.Equal([6, 7, 10], RunsOf(branch: "feature/x"));
        Assert.Equal([4, 8, 9], RunsOf(branch: "main"));

        var own = ReadAgain(fifth);
        Assert.Equal(0, own.RunsRecorded);
        Assert.Equal("this run has left the ledger, which keeps no run of the feature/x stream from before it, so it reads as a first run", own.ColdStartMessage);
        var against = ReadAgain(fifth, "main");
        Assert.Equal((1, "gh:4:1"), (against.RunsRecorded, against.Scenarios[0].Points[0].RunId));
        Assert.True(against.Scenarios[0].Has(HistoryVerdictKind.Fixed));
    }

    [Fact]
    public void Query_history_says_when_the_run_asked_for_has_left_the_ledger()
    {
        for (var n = 1; n <= 4; n++) Append(Run(n));
        Prune("--window", "2");

        string Asked(string run)
        {
            var error = new StringWriter();
            Assert.NotEqual(0, Kronikol.Query.QueryCommand.Run(["history", "--history", Ledger, "--suite", "Suite", "--run", run], new StringWriter(), error, _ => null));
            return error.ToString();
        }

        Assert.Contains("Run gh:1:1 was recorded and has left the ledger since", Asked("gh:1:1"), StringComparison.Ordinal);
        Assert.Contains("No run matching gh:77:1 among the 2 run(s)", Asked("gh:77:1"), StringComparison.Ordinal);
    }

    [Fact]
    public void Record_reads_the_ledger_once_however_many_suites()
    {
        for (var n = 1; n <= 5; n++)
            foreach (var suite in Enumerable.Range(0, 18)) Append(Run(n, "S" + suite, generator: suite % 2 == 0 ? Now : Before));
        var alone = Path.Combine(_dir, "alone.jsonl");
        File.Copy(Ledger, alone);
        var runs = Enumerable.Range(0, 18).Select(suite => Run(6, "S" + suite, variant: suite % 3 == 0 ? "z" : "", generator: suite % 2 == 0 ? Now : Before)).ToList();
        var reads = new StrongBox<int>();
        var reloads = new StrongBox<int>();
        (HistoryLedger.ReadCounter.Value, HistoryLedger.ReloadCounter.Value) = (reads, reloads);

        var (output, _, _) = Record(runs);

        (HistoryLedger.ReadCounter.Value, HistoryLedger.ReloadCounter.Value) = (null, null);
        Assert.Equal((1, 0), (reads.Value, reloads.Value));
        Assert.Contains("18 run(s) recorded", output, StringComparison.Ordinal);
        // The lines are those of a record suite by suite, in the order the folder gives them.
        foreach (var run in runs.OrderBy(r => $"{r.Run.Suite}-gh_6_1", StringComparer.Ordinal))
            Assert.Equal(HistoryAppendOutcome.Appended, HistoryLedgerWriter.Append(alone, run.Roster, run.Run, run.Run.Generator!, shapes: run.Shapes).Outcome);
        Assert.Equal(File.ReadAllLines(alone), File.ReadAllLines(Ledger));
    }

    [Fact]
    public async Task Two_records_at_once_lose_nothing()
    {
        for (var n = 1; n <= 60; n++) Append(Run(n, scenarios: 10));
        var size = Kb(Size * 1.05);

        var said = await Task.WhenAll(Enumerable.Range(0, 6).Select(i => Task.Run(() => Record([Run(100 + i, scenarios: 10), Run(100 + i, "Other", scenarios: 10)], "--max-size", size))));

        Assert.All(said, s => Assert.True(s.Exit == 0, s.Error));
        Assert.Equal([100, 101, 102, 103, 104, 105], RunsOf().Where(n => n >= 100).Order());
        Assert.Equal([100, 101, 102, 103, 104, 105], RunsOf("Other").Order());
        Assert.Empty(HistoryLedgerReader.Verify(Ledger));
    }

    [Fact]
    public void A_rewrite_cut_short_leaves_a_whole_copy_and_every_writer_says_so()
    {
        for (var n = 1; n <= 60; n++) Append(Run(n));
        HistoryLedgerWriter.BeforeWritingOver.Value = () => throw new OperationCanceledException("killed");
        Assert.Throws<OperationCanceledException>(() => HistoryLedgerWriter.Prune(Ledger, 10, Now));
        HistoryLedgerWriter.BeforeWritingOver.Value = null;

        // The copy is what the rewrite would have left, and the ledger may be torn: nobody writes over either.
        Assert.Equal(10, HistoryLedgerReader.Read(Ledger + ".new", 0).Ledger!.Runs("Suite").Count);
        var before = File.ReadAllBytes(Ledger);
        foreach (var verb in new[] { "prune", "compact" })
        {
            var error = new StringWriter();
            Assert.Equal(1, HistoryCommand.Run([verb, "--history", Ledger], new StringWriter(), error, _ => null));
            Assert.Contains("history.jsonl.new", error.ToString(), StringComparison.Ordinal);
        }
        Assert.Equal(1, Record([Run(61)]).Exit);
        Assert.Equal(HistoryAppendOutcome.Failed, HistoryLedgerWriter.Append(Ledger, Run(61).Roster, Run(61).Run, Now, shapes: Run(61).Shapes).Outcome);
        Assert.Equal(HistoryAppendOutcome.Failed, HistoryLedgerWriter.Amend(Ledger, Run(60).Roster, Run(60).Run with { At = At.AddYears(1) }, Now, shapes: Run(60).Shapes).Outcome);
        Assert.Equal(before, File.ReadAllBytes(Ledger));
        foreach (var verb in new[] { "doctor", "verify" })
        {
            var said = new StringWriter();
            Assert.Equal(1, HistoryCommand.Run([verb, "--history", Ledger], said, new StringWriter(), _ => null));
            Assert.Contains("history.jsonl.new", said.ToString(), StringComparison.Ordinal);
        }

        // Put back as it says, everything works again.
        File.Move(Ledger + ".new", Ledger, overwrite: true);
        Assert.Equal(0, Record([Run(61)]).Exit);
        Assert.Equal(11, RunsOf().Length);
    }

    [Fact]
    public void A_rewrite_that_fails_before_its_copy_is_whole_leaves_nothing_behind()
    {
        for (var n = 1; n <= 3; n++) Append(Run(n));
        var before = File.ReadAllBytes(Ledger);
        using (var stream = new FileStream(Ledger, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            Assert.Throws<IOException>(() => HistoryLedgerWriter.WriteOver(stream, Ledger, target =>
            {
                target.Write(new byte[10_000]);
                throw new IOException("There is not enough space on the disk.");
            }));

        Assert.Equal([Ledger], Directory.GetFiles(_dir));
        Assert.Equal(before, File.ReadAllBytes(Ledger));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_session_that_adds_nothing_takes_back_every_folder_it_made(bool others)
    {
        // A folder of that name turns history on for whatever runs below it, so none is left for nothing.
        var path = Path.Combine(_dir, "made", ".kronikol", "history.jsonl");
        if (others) Directory.CreateDirectory(Path.Combine(_dir, "made"));

        using (HistoryLedgerSession.Open(path, Now)) { }

        Assert.Equal(others ? [Path.Combine(_dir, "made")] : [], Directory.GetFileSystemEntries(_dir, "*", SearchOption.AllDirectories));
    }

    [Theory]
    [InlineData(true, false, 1)]
    [InlineData(true, true, 1)]
    [InlineData(false, false, 5)]
    public void A_full_disk_is_said_at_once_and_not_waited_for_as_a_lock_is(bool full, bool quota, int tries)
    {
        // A rewrite needs room for a copy of the ledger. Tried two hundred times, a full disk read as another writer that would not let go.
        var failure = quota ? new IOException("Not enough quota is available.", OperatingSystem.IsWindows() ? unchecked((int)0x8007050F) : OperatingSystem.IsMacOS() ? 69 : 122)
            : full ? new IOException("There is not enough space on the disk.", OperatingSystem.IsWindows() ? unchecked((int)0x80070070) : 28)
            : new IOException("The process cannot access the file.", OperatingSystem.IsWindows() ? unchecked((int)0x80070020) : 11);
        var tried = 0;

        var thrown = Assert.ThrowsAny<Exception>(() => HistoryLock.Retry<int>(new HistoryLockBudget(5, 1), () => { tried++; throw failure; }));

        Assert.Equal(tries, tried);
        Assert.Equal(full, ReferenceEquals(failure, thrown));
    }

    // ─── A large ledger, and a run in process ───────────────────

    /// <summary>Makes the ledger weigh <paramref name="megabytes"/> and a little, by a line of a kind no Kronikol knows, which every reader passes over.</summary>
    private void Weigh(int megabytes) => File.AppendAllText(Ledger, "{\"t\":\"padding\",\"x\":\"" + new string('x', megabytes * 1048576) + "\"}\n");

    private HistoryRunContext InProcess(int n) => HistoryRunContext.Create(
        [new Kronikol.Reports.Feature { DisplayName = "Feature", Scenarios = [new Kronikol.Reports.Scenario { Id = "t1", DisplayName = "One", Result = Kronikol.Reports.ExecutionResult.Passed }] }], [], "Suite",
        new Kronikol.Reports.CiMetadata(Kronikol.Reports.CiEnvironment.GitHubActions, n.ToString(), "main", "abc1234", null, "o/r", n.ToString(), "1"), At.AddHours(n),
        new ReportConfigurationOptions { HistoryFilePath = Ledger }, _dir, Now, _ => null, _dir)!;

    [Theory]
    [InlineData(50, true)]
    [InlineData(40, false)]
    public void From_fifty_megabytes_everyone_who_writes_a_ledger_says_how_to_hold_it_to_a_size(int megabytes, bool large)
    {
        Append(Run(1));
        Weigh(megabytes);

        Assert.Equal(large, Record([Run(2)]).Output.Contains("--max-size 50MB", StringComparison.Ordinal));
        var doctor = new StringWriter();
        HistoryCommand.Run(["doctor", "--history", Ledger], doctor, new StringWriter(), _ => null);
        Assert.Equal(large, doctor.ToString().Contains("--max-size 50MB", StringComparison.Ordinal));

        // A run in process drops nothing by itself. It says so in its diagnostics.
        var collector = new Kronikol.Reports.ReportDiagnosticsCollector();
        using (Kronikol.Reports.ReportDiagnosticsScope.Begin(collector))
            Assert.Equal(HistoryAppendOutcome.Appended, InProcess(3).Append()!.Outcome);
        Assert.Equal(large ? 1 : 0, collector.Entries.Count(e => e.Kind == Kronikol.Reports.DiagnosticKind.HistoryLedgerLarge && e.Message.Contains("kronikol history prune --max-size 50MB", StringComparison.Ordinal)));
        Assert.Equal([1, 2, 3], RunsOf());
    }

    [Fact]
    public void A_run_whose_line_was_dropped_is_no_trouble_to_a_run_in_process()
    {
        Assert.Equal(HistoryAppendOutcome.Appended, InProcess(1).Append()!.Outcome);
        Append(Run(2));
        Prune("--window", "1");
        var collector = new Kronikol.Reports.ReportDiagnosticsCollector();

        using (Kronikol.Reports.ReportDiagnosticsScope.Begin(collector))
            Assert.Equal(HistoryAppendOutcome.Dropped, InProcess(1).Append()!.Outcome);

        Assert.DoesNotContain(collector.Entries, e => e.Kind == Kronikol.Reports.DiagnosticKind.HistoryUnavailable);
        Assert.Equal([2], RunsOf());
    }

    [Fact]
    public void A_window_of_none_is_no_window_to_hold_a_size_by()
    {
        Append(Run(1));
        var before = File.ReadAllBytes(Ledger);

        foreach (var verb in new[] { new[] { "prune" }, ["record", _dir] })
        {
            var error = new StringWriter();
            Assert.Equal(2, HistoryCommand.Run([.. verb, "--history", Ledger, "--max-size", "1KB", "--window", "0"], new StringWriter(), error, _ => null));
            Assert.Contains("--window of 1 or more", error.ToString(), StringComparison.Ordinal);
        }
        Assert.Equal(before, File.ReadAllBytes(Ledger));
        // By itself it keeps every run, as it always has.
        Assert.Contains("0 run(s) dropped, 1 kept", Prune("--window", "0"), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("50MB", 52428800L)]
    [InlineData("50", 52428800L)]
    [InlineData(" 0.5 mb", 524288L)]
    [InlineData("900KB", 921600L)]
    [InlineData("1GB", 1073741824L)]
    [InlineData("0", 0L)]
    [InlineData("-1", null)]
    [InlineData("many", null)]
    [InlineData("", null)]
    [InlineData("50TB", null)]
    public void A_size_is_read_as_a_person_writes_one(string text, long? bytes) => Assert.Equal(bytes, HistoryCommand.ParseSize(text));
}
