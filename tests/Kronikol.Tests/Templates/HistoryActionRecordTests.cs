using System.Text.RegularExpressions;
using Kronikol.History;

namespace Kronikol.Tests.Templates;

/// <summary>
/// The history action's <c>record</c> phase (plans/HISTORY_ACTION_PLAN.md §4.5): in a job after every test job, the
/// run's fragments folded into the ledger on the data branch and pushed. It keeps a repository of its own under
/// <c>RUNNER_TEMP</c>, never rebases and never force-pushes: a lost race is recorded again on the branch as it now is,
/// and a refusal while the branch stands still is reported at once. Only <c>git ls-remote</c>'s exit 2 ("no such
/// branch") ever makes a new branch.
/// </summary>
public class HistoryActionRecordTests
{
    private static readonly Dictionary<string, string> FromWorkspace = new() { ["path"] = "." };

    /// <summary>A job of run <paramref name="run"/> whose workspace holds one fragment per suite, as its test projects wrote them.</summary>
    private static RunnerJob JobWithFragments(HistoryWorld world, long run, params string[] suites)
    {
        var job = world.Job(run);
        foreach (var suite in suites)
            HistoryFixtures.Fragment(Path.Combine(job.Workspace, "tests", suite, "bin", "Reports"), suite, $"gh:{run}:1", "PP");
        return job;
    }

    [Fact]
    public void The_first_record_makes_an_orphan_branch_with_a_readme_the_merge_attribute_and_the_ledger()
    {
        HistoryWorld.SkipWithoutBashOrGit();
        using var world = new HistoryWorld();

        var record = HistoryWorld.Record(JobWithFragments(world, 1, "A", "B"), FromWorkspace);

        Assert.True(record.Succeeded, record.ToString());
        Assert.Equal("true", record.Outputs["pushed"]);
        Assert.Equal("2", record.Outputs["recorded"]);
        Assert.Equal("0", record.Outputs["duplicates"]);
        Assert.Equal(world.Origin.Tip(HistoryWorld.Branch), record.Outputs["commit"]);
        Assert.Equal([".gitattributes", "README.md", "history.jsonl"], world.Origin.Files(HistoryWorld.Branch));
        Assert.Contains("history.jsonl merge=union", world.Origin.Show(HistoryWorld.Branch, ".gitattributes"), StringComparison.Ordinal);
        Assert.Equal([0], world.Origin.Parents(HistoryWorld.Branch));
        var ledger = world.Ledger();
        Assert.Equal(1, ledger.Headers);
        Assert.Equal(["gh:1:1 A", "gh:1:1 B"], ledger.RunKeys.Order());
        Assert.Equal(["Record run 1:1 (0123456) [skip ci]"], world.Origin.Messages(HistoryWorld.Branch));
        Assert.Equal(world.Origin.Show(HistoryWorld.Branch, "history.jsonl")!.Length.ToString(), record.Outputs["ledger-bytes"]);
        Assert.Empty(record.Warnings);
        Assert.Empty(record.Errors);
    }

    [Fact]
    public void A_later_run_adds_one_line_per_suite_in_one_commit_named_for_the_run()
    {
        HistoryWorld.SkipWithoutBashOrGit();
        using var world = new HistoryWorld();
        HistoryWorld.Record(JobWithFragments(world, 1, "A", "B"), FromWorkspace).MustSucceed();

        var record = HistoryWorld.Record(JobWithFragments(world, 2, "A", "B"), FromWorkspace);

        Assert.True(record.Succeeded, record.ToString());
        Assert.Equal("2", record.Outputs["recorded"]);
        Assert.Equal(["gh:1:1 A", "gh:1:1 B", "gh:2:1 A", "gh:2:1 B"], world.Ledger().RunKeys.Order());
        Assert.Equal(["Record run 2:1 (0123456) [skip ci]", "Record run 1:1 (0123456) [skip ci]"], world.Origin.Messages(HistoryWorld.Branch));
        Assert.Equal([1, 0], world.Origin.Parents(HistoryWorld.Branch));
    }

    [Fact]
    public void Recording_the_same_run_again_changes_nothing_and_succeeds()
    {
        HistoryWorld.SkipWithoutBashOrGit();
        using var world = new HistoryWorld();
        HistoryWorld.Record(JobWithFragments(world, 1, "A", "B"), FromWorkspace).MustSucceed();
        var tip = world.Origin.Tip(HistoryWorld.Branch);

        var again = HistoryWorld.Record(JobWithFragments(world, 1, "A", "B"), FromWorkspace);

        Assert.True(again.Succeeded, again.ToString());
        Assert.Equal("false", again.Outputs["pushed"]);
        Assert.Equal("0", again.Outputs["recorded"]);
        Assert.Equal("2", again.Outputs["duplicates"]);
        Assert.Equal(tip, world.Origin.Tip(HistoryWorld.Branch));
    }

    // ─── Races ──────────────────────────────────────────────────

    private const int Writers = 4;
    private const int Races = 3;

    /// <summary>Four fold jobs of four workflow runs finishing together, each with its own workspace and two suites' fragments.</summary>
    private static async Task RaceAsync(HistoryWorld world, long firstRun)
    {
        var jobs = Enumerable.Range(0, Writers).Select(i => JobWithFragments(world, firstRun + i, "A", "B")).ToList();
        using var start = new Barrier(Writers);
        var records = await Task.WhenAll(jobs.Select(job => Task.Run(() =>
        {
            start.SignalAndWait();
            return HistoryWorld.Record(job, FromWorkspace);
        })));

        foreach (var record in records)
            Assert.True(record.Succeeded, record.ToString());
    }

    private static void AssertEveryRunOnce(HistoryWorld world, params long[] runs)
    {
        var ledger = world.Ledger();
        Assert.Equal(runs.SelectMany(run => new[] { $"gh:{run}:1 A", $"gh:{run}:1 B" }).Order(), ledger.RunKeys.Order());
        Assert.Equal(0, ledger.DuplicateRosterLines);
        Assert.Equal(1, ledger.Headers);
    }

    [Fact]
    public async Task Writers_racing_on_an_existing_branch_all_land_once()
    {
        HistoryWorld.SkipWithoutBashOrGit();
        for (var race = 0; race < Races; race++)
        {
            using var world = new HistoryWorld();
            HistoryWorld.Record(JobWithFragments(world, 1, "A", "B"), FromWorkspace).MustSucceed();

            await RaceAsync(world, 2);

            AssertEveryRunOnce(world, 1, 2, 3, 4, 5);
        }
    }

    [Fact]
    public async Task Writers_racing_on_a_first_run_all_land_once_with_no_duplicate_roster_line()
    {
        HistoryWorld.SkipWithoutBashOrGit();
        for (var race = 0; race < Races; race++)
        {
            using var world = new HistoryWorld();

            await RaceAsync(world, 1);

            AssertEveryRunOnce(world, 1, 2, 3, 4);
            // Every writer made its own orphan root, and exactly one of them survives.
            Assert.Equal(1, world.Origin.Parents(HistoryWorld.Branch).Count(p => p == 0));
        }
    }

    // ─── Refusals ───────────────────────────────────────────────

    [Fact]
    public void A_push_refused_while_the_branch_stands_still_fails_at_once_naming_the_refusal()
    {
        HistoryWorld.SkipWithoutBashOrGit();
        using var world = new HistoryWorld();
        HistoryWorld.Record(JobWithFragments(world, 1, "A"), FromWorkspace).MustSucceed();
        world.Origin.RefusePushesTo(HistoryWorld.Branch, "push declined due to repository rule violations");

        var record = HistoryWorld.Record(JobWithFragments(world, 2, "A"), FromWorkspace);

        Assert.False(record.Succeeded);
        Assert.Contains(record.Errors, e => e.Contains("push declined due to repository rule violations", StringComparison.Ordinal));
        Assert.Equal(1, world.Origin.Refusals);
    }

    [Fact]
    public void A_refused_first_push_fails_at_once_too()
    {
        HistoryWorld.SkipWithoutBashOrGit();
        using var world = new HistoryWorld();
        world.Origin.RefusePushesTo(HistoryWorld.Branch, "creating this branch is restricted");

        var record = HistoryWorld.Record(JobWithFragments(world, 1, "A"), FromWorkspace);

        Assert.False(record.Succeeded);
        Assert.Contains(record.Errors, e => e.Contains("creating this branch is restricted", StringComparison.Ordinal));
        Assert.Equal(1, world.Origin.Refusals);
        Assert.Null(world.Origin.Tip(HistoryWorld.Branch));
    }

    [Fact]
    public void A_read_only_token_fails_at_once_naming_the_refusal()
    {
        HistoryWorld.SkipWithoutBashOrGit();
        using var world = new HistoryWorld(http: true);
        HistoryWorld.Record(JobWithFragments(world, 1, "A"), FromWorkspace).MustSucceed();
        var job = JobWithFragments(world, 2, "A");
        job.Github["token"] = HttpOrigin.ReadOnlyToken;
        var before = world.Http!.Requests.Count;

        var record = HistoryWorld.Record(job, FromWorkspace);

        Assert.False(record.Succeeded);
        Assert.Contains(record.Errors, e => e.Contains("403", StringComparison.Ordinal));
        Assert.Equal(1, world.Http.Requests.Skip(before).Count(r => r.Status == 403));
        Assert.Equal(["gh:1:1 A"], world.Ledger().RunKeys);
    }

    [Fact]
    public void An_unreachable_origin_is_an_error_and_never_a_new_branch()
    {
        HistoryWorld.SkipWithoutBashOrGit();
        using var world = new HistoryWorld();
        var job = JobWithFragments(world, 1, "A");
        job.Github["server_url"] = new Uri(Path.Combine(world.Root, "no-such-server")).AbsoluteUri.TrimEnd('/');
        var trace = Path.Combine(world.Root, "trace2.json");
        job.Env["GIT_TRACE2_EVENT"] = trace;

        var record = HistoryWorld.Record(job, FromWorkspace);

        Assert.False(record.Succeeded);
        Assert.Contains(record.Errors, e => e.Contains("exit 128", StringComparison.Ordinal));
        // Nothing was committed or pushed: a remote that cannot be read is never taken for an empty one.
        Assert.DoesNotMatch(new Regex("\"argv\":\\[[^\\]]*\"(push|commit)\""), File.Exists(trace) ? File.ReadAllText(trace) : "");
    }

    // ─── With an older tool: the host's file limit ──────────────

    /// <summary>
    /// The tool built with these tests, answering as one from before <c>--max-size</c> does: its usage does not name the option,
    /// and given it, it exits 2. <paramref name="prune"/> is a shell command to run in place of its <c>history prune</c>.
    /// </summary>
    private static Dictionary<string, string> AnOlderTool(HistoryWorld world, string? prune = null)
    {
        var tool = Path.Combine(world.Root, "older.sh");
        File.WriteAllText(tool, "for given in \"$@\"; do [ \"$given\" != --max-size ] || { echo 'Unknown option: --max-size' >&2; exit 2; }; done\n"
            + $"if [ \"$1 $2\" = 'history --help' ]; then {ChildProcess.ToolCommand} \"$@\" | grep -v -e --max-size; exit 0; fi\n"
            + (prune is null ? "" : $"if [ \"$1 $2\" = 'history prune' ]; then {prune} fi\n")
            + $"exec {ChildProcess.ToolCommand} \"$@\"\n");
        return new() { ["path"] = ".", ["tool-command"] = $"bash \"{ChildProcess.Slashes(tool)}\"" };
    }

    /// <summary>
    /// A data branch whose ledger holds <paramref name="runs"/> runs of suite A, gh:1:1 up, and a job of the run after them.
    /// The origin takes no file over <paramref name="limit"/> of that ledger's size, and the job is told the same limit, as
    /// a job on github.com is told 100 MiB.
    /// </summary>
    private static (RunnerJob Job, string Seeded, int Size, int Limit) AtTheHostsLimit(HistoryWorld world, int runs, double limit)
    {
        var file = Path.Combine(world.Root, "seed", "history.jsonl");
        HistoryFixtures.Ledger(file, "A", Enumerable.Repeat("PP", runs).ToArray());
        var text = File.ReadAllText(file);
        var seeded = world.Origin.Commit(HistoryWorld.Branch, new Dictionary<string, string>
        {
            ["history.jsonl"] = text, [".gitattributes"] = "history.jsonl merge=union text eol=lf\n"
        });
        var bytes = (int)(text.Length * limit);
        world.Origin.RefuseFilesOver(bytes);
        var job = JobWithFragments(world, runs + 1, "A");
        job.Env["KH_FILE_LIMIT"] = bytes.ToString();
        return (job, seeded, text.Length, bytes);
    }

    private static string[] Keys(int from, int to) => Enumerable.Range(from, to - from + 1).Select(run => $"gh:{run}:1 A").ToArray();

    [Fact]
    public void A_ledger_past_the_hosts_file_limit_keeps_its_last_runs_and_records_again()
    {
        HistoryWorld.SkipWithoutBashOrGit();
        using var world = new HistoryWorld();
        // GitHub refuses a push that holds a file over 100 MiB, and from then on no run is recorded (#246).
        var (job, seeded, _, limit) = AtTheHostsLimit(world, runs: 60, limit: 1.0);

        var record = HistoryWorld.Record(job, AnOlderTool(world));

        Assert.True(record.Succeeded, record.ToString());
        Assert.Equal(0, world.Origin.Refusals);
        Assert.Equal(Keys(12, 61), world.Ledger().RunKeys);
        Assert.Equal("1", record.Outputs["recorded"]);
        var written = world.Origin.Show(HistoryWorld.Branch, "history.jsonl")!;
        Assert.InRange(written.Length, 1, limit);
        Assert.Equal(written.Length.ToString(), record.Outputs["ledger-bytes"]);
        // It says what stays, and which commit still holds the rest: the branch's history keeps every line.
        var warning = Assert.Single(record.Warnings);
        Assert.Contains("older than max-ledger-mb", Assert.Single(record.Notices), StringComparison.Ordinal);
        Assert.Equal("0", record.Outputs["dropped"]);
        Assert.Contains("100 MiB", warning, StringComparison.Ordinal);
        Assert.Contains("the last 50 runs of each suite", warning, StringComparison.Ordinal);
        Assert.Contains(seeded, warning, StringComparison.Ordinal);
    }

    [Fact]
    public void A_ledger_under_the_hosts_limit_is_left_as_it_is()
    {
        HistoryWorld.SkipWithoutBashOrGit();
        using var world = new HistoryWorld();
        var (job, _, _, _) = AtTheHostsLimit(world, runs: 60, limit: 1.2);

        var record = HistoryWorld.Record(job, AnOlderTool(world));

        Assert.True(record.Succeeded, record.ToString());
        Assert.Equal(Keys(1, 61), world.Ledger().RunKeys);
        Assert.Empty(record.Warnings);
    }

    [Fact]
    public void When_fifty_runs_do_not_fit_the_window_is_halved_until_they_do()
    {
        HistoryWorld.SkipWithoutBashOrGit();
        using var world = new HistoryWorld();
        var (job, _, _, limit) = AtTheHostsLimit(world, runs: 60, limit: 0.5);

        var record = HistoryWorld.Record(job, AnOlderTool(world));

        Assert.True(record.Succeeded, record.ToString());
        Assert.Equal(Keys(37, 61), world.Ledger().RunKeys);
        Assert.InRange(world.Origin.Show(HistoryWorld.Branch, "history.jsonl")!.Length, 1, limit);
        Assert.Contains("the last 25 runs of each suite", Assert.Single(record.Warnings), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(137, 0, false)]
    [InlineData(0, 0, false)]
    [InlineData(137, 3000, false)]
    [InlineData(137, 0, true)]
    public void A_prune_that_dies_partway_never_reaches_the_branch(int exit, int leaves, bool overTheLimit)
    {
        HistoryWorld.SkipWithoutBashOrGit();
        using var world = new HistoryWorld();
        // Close enough to the limit to prune, and either still under it or past it with the new run.
        var (job, seeded, _, _) = AtTheHostsLimit(world, runs: 60, limit: overTheLimit ? 1.0 : 1.04);
        // Every prune released before 5.42.0 empties the file before it writes it again, and this one is killed before or while it does.
        var record = HistoryWorld.Record(job, AnOlderTool(world, prune: "while [ $# -gt 0 ] && [ \"$1\" != --history ]; do shift; done; "
            + "file=$(cygpath -u \"$2\" 2> /dev/null || printf '%s' \"$2\"); "
            + $"head -c {leaves} \"$file\" > \"$file.part\"; cat \"$file.part\" > \"$file\"; exit {exit};"));

        Assert.Contains(record.Warnings, w => w.Contains("could not shorten it", StringComparison.Ordinal));
        if (overTheLimit)
        {
            Assert.False(record.Succeeded);
            Assert.Contains(record.Errors, e => e.Contains("exceeds GitHub's file size limit", StringComparison.Ordinal));
            Assert.Equal(seeded, world.Origin.Tip(HistoryWorld.Branch));
            Assert.Equal(Keys(1, 60), world.Ledger().RunKeys);
        }
        else
        {
            Assert.True(record.Succeeded, record.ToString());
            Assert.Equal(Keys(1, 61), world.Ledger().RunKeys);
        }
    }

    [Fact]
    public void A_first_record_too_large_for_the_host_says_no_commit_holds_the_rest()
    {
        HistoryWorld.SkipWithoutBashOrGit();
        using var world = new HistoryWorld();
        var job = world.Job(3);
        for (var run = 1; run <= 3; run++)
            HistoryFixtures.Fragment(Path.Combine(job.Workspace, "Reports" + run), "A", $"gh:{run}:1", "PP");
        // The header, one roster and about two of the three runs.
        var alone = Path.Combine(world.Root, "alone", "history.jsonl");
        HistoryFixtures.Ledger(alone, "A", "PP", "PP", "PP");
        var limit = (int)(new FileInfo(alone).Length * 0.9);
        world.Origin.RefuseFilesOver(limit);
        job.Env["KH_FILE_LIMIT"] = limit.ToString();

        var record = HistoryWorld.Record(job, AnOlderTool(world));

        Assert.True(record.Succeeded, record.ToString());
        Assert.Equal(["gh:3:1 A"], world.Ledger().RunKeys);
        var warning = Assert.Single(record.Warnings);
        Assert.Contains("the last run of each suite", warning, StringComparison.Ordinal);
        Assert.Contains("first record", warning, StringComparison.Ordinal);
        Assert.DoesNotContain("absent", warning, StringComparison.Ordinal);
    }

    [Fact]
    public void A_ledger_no_prune_can_shorten_is_pushed_without_a_word_of_shortening_it()
    {
        HistoryWorld.SkipWithoutBashOrGit();
        // What this record writes where nothing limits it, so the limit here stands just above it.
        using var unlimited = new HistoryWorld();
        var bytes = int.Parse(HistoryWorld.Record(JobWithFragments(unlimited, 1, "A"), FromWorkspace).Outputs["ledger-bytes"]);
        using var world = new HistoryWorld();
        // One run of one suite, near the limit and under it: there is nothing older to drop.
        var limit = (int)(bytes * 1.03);
        world.Origin.RefuseFilesOver(limit);
        var job = JobWithFragments(world, 1, "A");
        job.Env["KH_FILE_LIMIT"] = limit.ToString();

        var record = HistoryWorld.Record(job, AnOlderTool(world));

        Assert.True(record.Succeeded, record.ToString());
        Assert.Equal(["gh:1:1 A"], world.Ledger().RunKeys);
        Assert.Empty(record.Warnings);
    }

    [Fact]
    public void Recording_the_same_run_again_near_the_limit_still_changes_nothing()
    {
        HistoryWorld.SkipWithoutBashOrGit();
        using var world = new HistoryWorld();
        var (_, seeded, _, _) = AtTheHostsLimit(world, runs: 60, limit: 1.0);
        var job = JobWithFragments(world, 60, "A");
        job.Env["KH_FILE_LIMIT"] = "1000";

        var record = HistoryWorld.Record(job, AnOlderTool(world));

        Assert.True(record.Succeeded, record.ToString());
        Assert.Equal("false", record.Outputs["pushed"]);
        Assert.Equal(seeded, world.Origin.Tip(HistoryWorld.Branch));
        Assert.Empty(record.Warnings);
    }

    // ─── Held to a size ─────────────────────────────────────────

    /// <summary>A number of bytes as <c>max-ledger-mb</c> takes it.</summary>
    private static string Megabytes(double bytes) => (bytes / 1048576).ToString("0.######", System.Globalization.CultureInfo.InvariantCulture);

    private static Dictionary<string, string> HeldTo(double bytes) => new() { ["path"] = ".", ["max-ledger-mb"] = Megabytes(bytes) };

    [Fact]
    public void A_ledger_over_its_size_loses_what_no_run_looks_back_to_and_says_where_it_is()
    {
        HistoryWorld.SkipWithoutBashOrGit();
        using var world = new HistoryWorld();
        // Past what the origin takes with one run more: from then on no run was recorded (#246).
        var (job, seeded, size, limit) = AtTheHostsLimit(world, runs: 60, limit: 1.0);

        var record = HistoryWorld.Record(job, HeldTo(size * 0.95));

        Assert.True(record.Succeeded, record.ToString());
        Assert.Equal(0, world.Origin.Refusals);
        var left = world.Ledger().RunKeys;
        Assert.InRange(left.Count, 51, 60);
        Assert.Equal(Keys(62 - left.Count, 61), left);
        Assert.InRange(int.Parse(record.Outputs["ledger-bytes"]), 1, (int)(size * 0.95));
        Assert.Equal((61 - left.Count).ToString(), record.Outputs["dropped"]);
        Assert.Empty(record.Warnings);
        Assert.Empty(record.Notices);
        var summary = job.Summary.ToString();
        Assert.Contains($"{61 - left.Count} runs dropped: {61 - left.Count} more than 50 back on their branch", summary, StringComparison.Ordinal);
        Assert.Contains($"`git show {seeded}:history.jsonl`", summary, StringComparison.Ordinal);

        // That run's job again, though its line is gone: it is not recorded as the newest, and nothing is pushed.
        var tip = world.Origin.Tip(HistoryWorld.Branch);
        var again = HistoryWorld.Record(JobWithFragments(world, 1, "A"), HeldTo(size * 0.95));
        Assert.True(again.Succeeded, again.ToString());
        Assert.Equal(("0", "1", "false"), (again.Outputs["recorded"], again.Outputs["duplicates"], again.Outputs["pushed"]));
        Assert.Equal(tip, world.Origin.Tip(HistoryWorld.Branch));
    }

    [Fact]
    public void A_ledger_under_its_size_drops_nothing_and_fifty_is_the_size_unless_told()
    {
        HistoryWorld.SkipWithoutBashOrGit();
        using var world = new HistoryWorld();
        var (job, _, _, _) = AtTheHostsLimit(world, runs: 60, limit: 1.2);
        var seen = Path.Combine(world.Root, "seen.txt");
        var tool = Path.Combine(world.Root, "seen.sh");
        File.WriteAllText(tool, $"printf '%s\\n' \"$*\" >> \"{ChildProcess.Slashes(seen)}\"\nexec {ChildProcess.ToolCommand} \"$@\"\n");

        var record = HistoryWorld.Record(job, new Dictionary<string, string> { ["path"] = ".", ["tool-command"] = $"bash \"{ChildProcess.Slashes(tool)}\"" });

        Assert.True(record.Succeeded, record.ToString());
        Assert.Equal(Keys(1, 61), world.Ledger().RunKeys);
        Assert.Equal("0", record.Outputs["dropped"]);
        Assert.DoesNotContain("over its size", job.Summary.ToString(), StringComparison.Ordinal);
        Assert.Contains("--max-size 50MB", File.ReadAllLines(seen).Single(l => l.StartsWith("history record", StringComparison.Ordinal)), StringComparison.Ordinal);
    }

    [Fact]
    public void Zero_never_drops_and_the_warning_says_what_would()
    {
        HistoryWorld.SkipWithoutBashOrGit();
        using var world = new HistoryWorld();
        var (job, _, _, _) = AtTheHostsLimit(world, runs: 60, limit: 1.2);

        var record = HistoryWorld.Record(job, new Dictionary<string, string> { ["path"] = ".", ["max-ledger-mb"] = "0", ["warn-ledger-mb"] = "0.001" });

        Assert.True(record.Succeeded, record.ToString());
        Assert.Equal(Keys(1, 61), world.Ledger().RunKeys);
        Assert.Contains("max-ledger-mb", Assert.Single(record.Warnings), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("50MB")]
    [InlineData("-1")]
    [InlineData("1.2.3")]
    [InlineData(".")]
    [InlineData("96")]
    public void A_size_that_is_none_or_past_the_hosts_stops_the_phase_before_it_records(string size)
    {
        HistoryWorld.SkipWithoutBashOrGit();
        using var world = new HistoryWorld();

        var record = HistoryWorld.Record(JobWithFragments(world, 1, "A"), new Dictionary<string, string> { ["path"] = ".", ["max-ledger-mb"] = size });

        Assert.False(record.Succeeded);
        Assert.Contains($"max-ledger-mb is '{size}'", Assert.Single(record.Errors), StringComparison.Ordinal);
        Assert.Null(world.Origin.Tip(HistoryWorld.Branch));
    }

    [Theory]
    [InlineData("trunk", "trunk", null, true)]
    [InlineData("main", null, null, true)]
    [InlineData("main", null, "octo/code", false)]
    public void The_branch_the_code_is_on_never_goes_whole(string branch, string? inTheEvent, string? codeIn, bool stays)
    {
        HistoryWorld.SkipWithoutBashOrGit();
        using var world = new HistoryWorld();
        // The code's branch ran once, before four others, and "busy" is what the suite runs on most.
        world.Origin.Commit("main", new Dictionary<string, string> { ["README.md"] = "code\n" });
        var file = Path.Combine(world.Root, "seed", "history.jsonl");
        var roster = HistoryFixtures.Roster("A", HistoryFixtures.Ids(2));
        var run = 0;
        foreach (var on in new[] { branch, "old/1", "old/2", "old/3", "old/4" }.Concat(Enumerable.Repeat("busy", 20)))
            HistoryLedgerWriter.Append(file, roster, HistoryFixtures.Run(roster, $"gh:{++run}:1", "PP", branch: on), "5.36.0");
        var text = File.ReadAllText(file);
        world.Origin.Commit(HistoryWorld.Branch, new Dictionary<string, string> { ["history.jsonl"] = text });
        var job = world.Job(99);
        HistoryFixtures.Fragment(Path.Combine(job.Workspace, "Reports"), "A", "gh:99:1", "PP", branch: "busy");
        if (inTheEvent is not null) job.Github["event.repository.default_branch"] = inTheEvent;
        // A ledger another repository's code is recorded in: its default branch says nothing of this one's.
        if (codeIn is not null) job.Github["repository"] = codeIn;

        var record = HistoryWorld.Record(job, new Dictionary<string, string> { ["path"] = ".", ["repository"] = BareOrigin.Repository, ["max-ledger-mb"] = Megabytes(text.Length * 0.93) });

        Assert.True(record.Succeeded, record.ToString());
        Assert.NotEqual("0", record.Outputs["dropped"]);
        Assert.Equal(stays, world.Ledger().RunKeys.Contains("gh:1:1 A"));
        Assert.Equal(21, world.Ledger().Runs.Count(r => r.GetProperty("branch").GetString() == "busy"));
    }

    // ─── The machine's configuration ────────────────────────────

    [Fact]
    public void A_machine_hook_does_not_stop_the_data_commit()
    {
        HistoryWorld.SkipWithoutBashOrGit();
        using var world = new HistoryWorld();
        var job = JobWithFragments(world, 1, "A");
        job.GitConfigGlobal = new MachineConfig(Path.Combine(world.Root, "machine")).RefusingHooks().Path;

        var record = HistoryWorld.Record(job, FromWorkspace);

        Assert.True(record.Succeeded, record.ToString());
        Assert.Equal(["gh:1:1 A"], world.Ledger().RunKeys);
    }

    [Fact]
    public void A_machine_that_cannot_sign_fails_naming_gits_message()
    {
        HistoryWorld.SkipWithoutBashOrGit();
        using var world = new HistoryWorld();
        var job = JobWithFragments(world, 1, "A");
        job.GitConfigGlobal = new MachineConfig(Path.Combine(world.Root, "machine")).SignsWithoutAKey().Path;

        var record = HistoryWorld.Record(job, FromWorkspace);

        Assert.False(record.Succeeded);
        Assert.Contains(record.Errors, e => e.Contains("gpg failed to sign", StringComparison.Ordinal));
        Assert.Null(world.Origin.Tip(HistoryWorld.Branch));
    }

    [Fact]
    public void A_machine_that_converts_line_endings_still_writes_the_ledger_as_the_tool_wrote_it()
    {
        HistoryWorld.SkipWithoutBashOrGit();
        using var world = new HistoryWorld();
        var job = JobWithFragments(world, 1, "A");
        job.GitConfigGlobal = new MachineConfig(Path.Combine(world.Root, "machine")).ConvertsLineEndings().Path;
        HistoryWorld.Record(job, FromWorkspace).MustSucceed();

        var second = JobWithFragments(world, 2, "A");
        second.GitConfigGlobal = job.GitConfigGlobal;
        var record = HistoryWorld.Record(second, FromWorkspace);

        Assert.True(record.Succeeded, record.ToString());
        Assert.DoesNotContain("\r", world.Origin.Show(HistoryWorld.Branch, "history.jsonl"), StringComparison.Ordinal);
        Assert.Equal(["gh:1:1 A", "gh:2:1 A"], world.Ledger().RunKeys);
    }

    [Fact]
    public void A_copy_of_the_folder_checked_out_with_autocrlf_runs()
    {
        HistoryWorld.SkipWithoutBashOrGit();
        using var world = new HistoryWorld();
        // A consumer copies the folder into .github/actions/, and a Windows runner checks it out with core.autocrlf=true.
        var consumer = Path.Combine(world.Root, "consumer");
        BareOrigin.Git(world.Root, "init", "-q", "-b", "main", consumer);
        CopyTree(HistoryWorld.Folder, Path.Combine(consumer, ".github", "actions", "kronikol-history"));
        BareOrigin.Git(consumer, "add", "-A");
        BareOrigin.Git(consumer, "commit", "-q", "-m", "copy the history action");
        var checkout = Path.Combine(world.Root, "checkout");
        BareOrigin.Git(world.Root, "-c", "core.autocrlf=true", "clone", "-q", consumer, checkout);
        var copy = Path.Combine(checkout, ".github", "actions", "kronikol-history");
        Assert.All(Directory.EnumerateFiles(Path.Combine(copy, "scripts")), script => Assert.DoesNotContain("\r", File.ReadAllText(script), StringComparison.Ordinal));

        var record = HistoryWorld.Record(JobWithFragments(world, 1, "A"), FromWorkspace, folder: copy);

        Assert.True(record.Succeeded, record.ToString());
        Assert.Equal(["gh:1:1 A"], world.Ledger().RunKeys);
    }

    private static void CopyTree(string from, string to)
    {
        foreach (var file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(to, Path.GetRelativePath(from, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }
    }

    // ─── Guards ─────────────────────────────────────────────────

    [Fact]
    public void A_pull_request_run_is_not_recorded_unless_asked()
    {
        HistoryWorld.SkipWithoutBashOrGit();
        using var world = new HistoryWorld();
        var job = JobWithFragments(world, 1, "A");
        job.Github["event_name"] = "pull_request";

        var record = HistoryWorld.Record(job, FromWorkspace);

        Assert.True(record.Succeeded, record.ToString());
        Assert.Equal("0", record.Outputs["recorded"]);
        Assert.Equal("false", record.Outputs["pushed"]);
        Assert.Contains(record.Notices, n => n.Contains("record-pull-requests", StringComparison.Ordinal));
        Assert.Null(world.Origin.Tip(HistoryWorld.Branch));
    }

    [Fact]
    public void A_pull_request_target_run_is_not_recorded_unless_asked_either()
    {
        HistoryWorld.SkipWithoutBashOrGit();
        using var world = new HistoryWorld();
        var job = JobWithFragments(world, 1, "A");
        job.Github["event_name"] = "pull_request_target";

        var record = HistoryWorld.Record(job, FromWorkspace);

        Assert.True(record.Succeeded, record.ToString());
        Assert.Null(world.Origin.Tip(HistoryWorld.Branch));
    }

    [Fact]
    public void A_pull_request_run_is_recorded_under_its_own_stream_when_asked()
    {
        HistoryWorld.SkipWithoutBashOrGit();
        using var world = new HistoryWorld();
        var job = world.Job(1, eventName: "pull_request", refName: "42/merge");
        HistoryFixtures.Fragment(Path.Combine(job.Workspace, "Reports"), "A", "gh:1:1", "PP", branch: "42/merge");

        var record = HistoryWorld.Record(job, new Dictionary<string, string> { ["path"] = ".", ["record-pull-requests"] = "true" });

        Assert.True(record.Succeeded, record.ToString());
        Assert.Equal("42/merge", Assert.Single(world.Ledger().Runs).GetProperty("branch").GetString());
    }

    [Fact]
    public void Record_refuses_the_default_branch()
    {
        HistoryWorld.SkipWithoutBashOrGit();
        using var world = new HistoryWorld();
        var main = world.Origin.Tip("main");

        var record = HistoryWorld.Record(JobWithFragments(world, 1, "A"), new Dictionary<string, string> { ["path"] = ".", ["branch"] = "main" });

        Assert.False(record.Succeeded);
        Assert.Contains(record.Errors, e => e.Contains("default branch", StringComparison.Ordinal));
        Assert.Equal(main, world.Origin.Tip("main"));
    }

    // ─── What it folds ──────────────────────────────────────────

    [Fact]
    public void Record_folds_a_workspace_path_without_artifacts()
    {
        HistoryWorld.SkipWithoutBashOrGit();
        using var world = new HistoryWorld();
        var job = JobWithFragments(world, 1, "A");
        // A rotation a killed run left half-done, holding this run's own id: read as a kept attempt, it would fold in.
        HistoryFixtures.Fragment(Path.Combine(job.Workspace, "tests", "A", "bin", "Reports", "runs", ".incoming-gh_1_1"), "A", "gh:1:1", "FF",
            at: new DateTimeOffset(2026, 9, 29, 9, 0, 0, TimeSpan.Zero));

        var record = HistoryWorld.Record(job, FromWorkspace);

        Assert.True(record.Succeeded, record.ToString());
        Assert.Empty(job.Artifacts.Names);
        var line = Assert.Single(world.Ledger().Runs);
        Assert.Equal(("PP", "--"), (line.GetProperty("results").GetString(), line.GetProperty("attempts").GetString()));
        // The tool leaves such a folder out as well, and one pinned with `version` may be older than that: it is not handed one.
        var handed = Directory.EnumerateFiles(Path.Combine(job.Temp, "kronikol-history-fold"), "*", SearchOption.AllDirectories);
        Assert.DoesNotContain(".incoming-", Assert.Single(handed), StringComparison.Ordinal);
    }

    [Fact]
    public void Without_fragments_there_is_nothing_to_record_and_that_is_a_notice()
    {
        HistoryWorld.SkipWithoutBashOrGit();
        using var world = new HistoryWorld();

        var record = HistoryWorld.Record(world.Job(1));

        Assert.True(record.Succeeded, record.ToString());
        Assert.Equal("false", record.Outputs["pushed"]);
        Assert.Contains(record.Notices, n => n.Contains("History.run.json", StringComparison.Ordinal));
        Assert.Null(world.Origin.Tip(HistoryWorld.Branch));
    }

    [Fact]
    public void Shards_of_one_run_downloaded_from_several_artifacts_fold_into_one_line_per_suite()
    {
        HistoryWorld.SkipWithoutBashOrGit();
        using var world = new HistoryWorld();
        var ids = HistoryFixtures.Ids(4);
        var shard1 = world.Job(7, job: "shard1");
        var shard2 = world.Job(7, job: "shard2");
        HistoryFixtures.Fragment(Path.Combine(shard1.Workspace, "Reports"), "A", "gh:7:1", "PP", ids[..2]);
        HistoryFixtures.Fragment(Path.Combine(shard2.Workspace, "Reports"), "A", "gh:7:1", "PF", ids[2..]);
        HistoryWorld.Save(shard1).MustSucceed();
        HistoryWorld.Save(shard2).MustSucceed();

        var record = HistoryWorld.Record(world.Job(7, job: "history"));

        Assert.True(record.Succeeded, record.ToString());
        var line = Assert.Single(world.Ledger().Runs);
        Assert.Equal(2, line.GetProperty("shards").GetInt32());
        Assert.Equal(4, line.GetProperty("results").GetString()!.Length);
    }

    [Fact]
    public void A_retry_inside_one_job_is_folded_as_an_attempt()
    {
        HistoryWorld.SkipWithoutBashOrGit();
        using var world = new HistoryWorld();
        var job = world.Job(7);
        var reports = Path.Combine(job.Workspace, "Reports");
        HistoryFixtures.Fragment(reports, "A", "gh:7:1", "PPP", at: new DateTimeOffset(2026, 9, 29, 10, 0, 30, TimeSpan.Zero));
        HistoryFixtures.Fragment(Path.Combine(reports, "runs", "gh_7_1"), "A", "gh:7:1", "PFP", at: new DateTimeOffset(2026, 9, 29, 10, 0, 0, TimeSpan.Zero));
        HistoryWorld.Save(job).MustSucceed();

        var record = HistoryWorld.Record(world.Job(7, job: "history"));

        Assert.True(record.Succeeded, record.ToString());
        var line = Assert.Single(world.Ledger().Runs);
        Assert.Equal("PPP", line.GetProperty("results").GetString());
        Assert.Contains("2 attempts", record.Log, StringComparison.Ordinal);
    }

    [Fact]
    public void A_rerun_records_its_attempt_and_leaves_the_first_attempts_line_alone()
    {
        HistoryWorld.SkipWithoutBashOrGit();
        using var world = new HistoryWorld();
        var first = world.Job(7, attempt: 1);
        HistoryFixtures.Fragment(Path.Combine(first.Workspace, "Reports"), "A", "gh:7:1", "PF");
        HistoryWorld.Save(first).MustSucceed();
        HistoryWorld.Record(world.Job(7, attempt: 1, job: "history")).MustSucceed();

        var rerun = world.Job(7, attempt: 2);
        HistoryFixtures.Fragment(Path.Combine(rerun.Workspace, "Reports"), "A", "gh:7:2", "PP");
        HistoryWorld.Save(rerun).MustSucceed();
        var record = HistoryWorld.Record(world.Job(7, attempt: 2, job: "history"));

        Assert.True(record.Succeeded, record.ToString());
        Assert.Equal(["gh:7:1 A", "gh:7:2 A"], world.Ledger().RunKeys);
        Assert.Equal("1", record.Outputs["recorded"]);
        Assert.Equal("1", record.Outputs["duplicates"]);
    }

    // ─── What it reports ────────────────────────────────────────

    [Fact]
    public void The_summary_names_the_recorded_runs_and_the_ledgers_size()
    {
        HistoryWorld.SkipWithoutBashOrGit();
        using var world = new HistoryWorld();
        var job = JobWithFragments(world, 1, "A", "B");

        var record = HistoryWorld.Record(job, FromWorkspace);

        Assert.True(record.Succeeded, record.ToString());
        var summary = job.Summary.ToString();
        Assert.Contains("gh:1:1", summary, StringComparison.Ordinal);
        Assert.Contains("suite A", summary, StringComparison.Ordinal);
        Assert.Contains("suite B", summary, StringComparison.Ordinal);
        Assert.Contains(record.Outputs["ledger-bytes"] + " bytes", summary, StringComparison.Ordinal);
        Assert.Contains(record.Outputs["commit"][..7], summary, StringComparison.Ordinal);
    }

    [Fact]
    public void A_ledger_over_the_threshold_is_a_warning()
    {
        HistoryWorld.SkipWithoutBashOrGit();
        using var world = new HistoryWorld();

        var record = HistoryWorld.Record(JobWithFragments(world, 1, "A"), new Dictionary<string, string> { ["path"] = ".", ["warn-ledger-mb"] = "0.0001" });

        Assert.True(record.Succeeded, record.ToString());
        var warning = Assert.Single(record.Warnings);
        Assert.Contains(record.Outputs["ledger-bytes"], warning, StringComparison.Ordinal);
        Assert.Contains("0.0001 MB", warning, StringComparison.Ordinal);
        // What it is heading for, and how far off that is (#246): the warning named neither until the push was refused.
        Assert.Contains("GitHub refuses a push that holds a file over 100 MiB", warning, StringComparison.Ordinal);
        Assert.Contains((104857600 - int.Parse(record.Outputs["ledger-bytes"])).ToString(), warning, StringComparison.Ordinal);
    }
}
