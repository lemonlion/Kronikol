using Kronikol.History;
using Kronikol.Tool;

namespace Kronikol.Tests.Tool;

/// <summary>
/// <c>kronikol history</c>: the bookkeeping over the ledger (plans/CROSS_RUN_HISTORY_PLAN.md §6.5, §7.7).
/// Every verb resolves the ledger the same way and says where it looked when nothing is there, and
/// <c>record</c> is what turns a CI run's fragments into one line without losing a shard.
/// </summary>
public class HistoryCommandTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("kronikol-history-cmd").FullName;

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
        GC.SuppressFinalize(this);
    }

    private string Ledger => Path.Combine(_dir, "ledger", "history.jsonl");

    private static (string Out, string Err, int Exit) Run(Func<string, string?>? env, params string[] args)
    {
        var output = new StringWriter();
        var error = new StringWriter();
        var exit = HistoryCommand.Run(args, output, error, env ?? (_ => null));
        return (output.ToString(), error.ToString(), exit);
    }

    private static HistoryRoster Roster(string suite, params string[] ids) =>
        HistoryRoster.Create(suite, ids.Select(id => new HistoryRosterEntry(id, "Scenario " + id, "Feature", null)).ToArray());

    private static HistoryRun RunLine(HistoryRoster roster, string id, string results, bool? partial = null) => new()
    {
        Id = id, Suite = roster.Suite, Partial = partial, At = new DateTimeOffset(2026, 9, 12, 10, 0, 0, TimeSpan.Zero),
        Branch = "main", Commit = "abc1234", Provider = "GitHubActions", Url = null, Shards = 1, RosterHash = roster.Hash,
        Results = results, Attempts = new string('-', results.Length), Durations = results.Select(_ => (int?)100).ToArray(),
        Calls = results.Select(_ => 1).ToArray(), ShapeSet = results.Select(_ => "aaaaaaaa").ToArray(), ShapeOrdered = results.Select(_ => "aaaaaaaa").ToArray(),
        Errors = results.Select(r => r == 'F' ? "e1" : null).ToArray(),
        ErrorText = results.Contains('F') ? new Dictionary<string, string> { ["e1"] = "boom" } : new Dictionary<string, string>(),
        Deps = ["Test>orders"]
    };

    private string WriteFragment(string folder, HistoryRoster roster, HistoryRun run)
    {
        var directory = Path.Combine(_dir, folder);
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, HistoryFormat.FragmentFileName);
        File.WriteAllText(path, HistoryFragment.Write(roster, run, "3.9.0"));
        return directory;
    }

    // ─── record ────────────────────────────────────────────────

    [Fact]
    public void Record_reads_a_changed_id_rule_as_neither_a_rename_nor_a_partial_run()
    {
        // Kronikol's own aliases (#192 R1, Q15): a change to what an id is computed from writes the old ids on the run's line,
        // so record suggests no rename for them and does not read the run as missing every scenario.
        HistoryRoster Named(params string[] ids) =>
            HistoryRoster.Create("Suite", ids.Select((id, i) => new HistoryRosterEntry(id, "Pay " + i, "Checkout", null)).ToArray());
        var before = Named("0ld1", "0ld2");
        for (var n = 1; n <= 3; n++)
            Assert.Equal(0, Run(null, "record", WriteFragment("before" + n, before, RunLine(before, $"gh:{n}:1", "PP")), "--history", Ledger).Exit);
        var after = Named("new1", "new2");
        var line = RunLine(after, "gh:4:1", "PP") with { Aliases = new Dictionary<string, string> { ["0ld1"] = "new1", ["0ld2"] = "new2" } };

        var (output, error, exit) = Run(null, "record", WriteFragment("after", after, line), "--history", Ledger);

        Assert.True(exit == 0, error);
        Assert.DoesNotContain("look renamed", output, StringComparison.Ordinal);
        Assert.False(HistoryLedgerReader.Read(Ledger, 50).Ledger!.LatestRun("Suite")!.Partial);
    }

    [Fact]
    public void Record_keeps_a_fragments_bridge_only_while_the_ledger_window_holds_its_rule()
    {
        // #190 R0: a fragment bridges every rule Kronikol keeps, since it cannot know the ledger it is folded into.
        var roster = Roster("Suite", "a1");
        var bridgeShapes = HistoryShapes.Create(["Caller>localhost:443 GET /v1/prices 200"]);
        var bridged = RunLine(roster, "gh:2:1", "P") with
        {
            ShapeVersion = InteractionShape.Version,
            Bridge = new Dictionary<string, HistoryBridge>
            {
                ["6"] = new() { ShapeSet = ["bbbbbbbb"], ShapeOrdered = ["bbbbbbbb"], ShapesHash = bridgeShapes.Hash, CallSets = [[0]], Shapes = bridgeShapes }
            }
        };

        HistoryLedgerWriter.Append(Ledger, roster, RunLine(roster, "gh:1:1", "P") with { ShapeVersion = 6 }, "test");
        var (_, error, exit) = Run(null, "record", WriteFragment("old", roster, bridged), "--history", Ledger);

        Assert.True(exit == 0, error);
        Assert.Equal(["6"], HistoryLedgerReader.Read(Ledger, 50).Ledger!.Runs("Suite")[^1].Bridge!.Keys);
        Assert.Empty(HistoryLedgerReader.Verify(Ledger));

        var other = Path.Combine(_dir, "other", "history.jsonl");
        HistoryLedgerWriter.Append(other, roster, RunLine(roster, "gh:1:1", "P") with { ShapeVersion = InteractionShape.Version }, "test");
        (_, error, exit) = Run(null, "record", WriteFragment("new", roster, bridged), "--history", other);

        Assert.True(exit == 0, error);
        Assert.Null(HistoryLedgerReader.Read(other, 50).Ledger!.Runs("Suite")[^1].Bridge);
        Assert.Empty(HistoryLedgerReader.Verify(other));
    }

    [Fact]
    public void Record_names_the_kronikol_that_wrote_a_fragment_on_its_line()
    {
        // #192 R1: a run line names the Kronikol that recorded it. A fragment written before R1 has no such member on its
        // run, only the fragment's own generator, which the line takes.
        var roster = Roster("Suite", "a1");

        var (_, error, exit) = Run(null, "record", WriteFragment("older", roster, RunLine(roster, "gh:1:1", "P")), "--history", Ledger);

        Assert.True(exit == 0, error);
        Assert.Equal("3.9.0", HistoryLedgerReader.Read(Ledger, 50).Ledger!.LatestRun("Suite")!.Generator);
    }

    [Fact]
    public void Record_warns_when_a_fragment_is_newer_than_the_tool()
    {
        // The History action installs the tool its folder's VERSION file names: a consumer who upgrades the package and not
        // the folder folds a newer Kronikol's fragment with an older tool.
        var roster = Roster("Suite", "a1");
        var directory = Path.Combine(_dir, "newer");
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, HistoryFormat.FragmentFileName), HistoryFragment.Write(roster, RunLine(roster, "gh:1:1", "P"), "99.0.0"));

        var (output, error, exit) = Run(null, "record", directory, "--history", Ledger);

        Assert.True(exit == 0, error);
        Assert.Contains("recorded", output, StringComparison.Ordinal);
        Assert.Contains("! a fragment newer than this tool, folded as this tool reads it: 1 written by Kronikol 99.0.0", error, StringComparison.Ordinal);
        Assert.DoesNotContain("newer than this tool", Run(null, "record", WriteFragment("same", roster, RunLine(roster, "gh:2:1", "P")), "--history", Ledger).Err, StringComparison.Ordinal);
    }

    [Fact]
    public void Record_keeps_the_bridges_a_pull_requests_target_needs()
    {
        // 3.9 (BUG 3 of the plan's map): record kept the bridges of its run's own stream's window alone, where a run made
        // in process keeps those of the streams it is read against too. A pull request's first run has no stream of its
        // own yet, and its target's runs are under rule 6.
        var roster = Roster("Suite", "a1");
        HistoryLedgerWriter.Append(Ledger, roster, RunLine(roster, "gh:1:1", "P") with { ShapeVersion = 6 }, "test");
        var bridged = RunLine(roster, "gh:2:1", "P") with
        {
            Branch = "feature/menu",
            ShapeVersion = InteractionShape.Version,
            Bridge = new Dictionary<string, HistoryBridge> { ["6"] = new() { ShapeSet = ["bbbbbbbb"], ShapeOrdered = ["bbbbbbbb"] } }
        };
        Func<string, string?> pullRequest = name => name switch { "GITHUB_ACTIONS" => "true", "GITHUB_BASE_REF" => "main", _ => null };

        var (_, error, exit) = Run(pullRequest, "record", WriteFragment("pr", roster, bridged), "--history", Ledger);

        Assert.True(exit == 0, error);
        Assert.Equal(["6"], HistoryLedgerReader.Read(Ledger, 50).Ledger!.Runs("Suite")[^1].Bridge!.Keys);
    }

    [Fact]
    public void Record_says_when_the_shards_of_a_run_were_fingerprinted_under_different_rules()
    {
        // The fold rebuilds the run line field by field, and took the rule from the first shard that had
        // one. For a version that is harmless; for a hash of consumer rules, eight shards configured
        // differently would have folded into one line claiming one rule.
        var a = Roster("Suite", "id1");
        var b = Roster("Suite", "id2");
        WriteFragment("shard1", a, RunLine(a, "gh:7:1", "P") with { ShapeVersion = InteractionShape.Version, ShapeRules = "11112222" });
        WriteFragment("shard2", b, RunLine(b, "gh:7:1", "P") with { ShapeVersion = InteractionShape.Version });

        var (output, error, exit) = Run(null, "record", _dir, "--history", Ledger);

        Assert.True(exit == 0, error);
        Assert.Contains("fingerprinted under different templating rules", output);
        var folded = HistoryLedgerReader.Read(Ledger, 50).Ledger!.Runs("Suite").Single();
        Assert.Equal("PP", folded.Results);
        Assert.Null(folded.ShapeSet);
        Assert.Null(folded.ShapeRules);
    }

    [Fact]
    public void Record_folds_the_shards_of_one_run_into_one_line()
    {
        var shard1 = WriteFragment("shard1", Roster("Suite", "id1", "id2"), RunLine(Roster("Suite", "id1", "id2"), "gh:7:1", "PP"));
        var shard2 = WriteFragment("shard2", Roster("Suite", "id3"), RunLine(Roster("Suite", "id3"), "gh:7:1", "F"));
        WriteFragment("other", Roster("Suite", "id1", "id2", "id3"), RunLine(Roster("Suite", "id1", "id2", "id3"), "gh:6:1", "PPP"));

        var (output, error, exit) = Run(null, "record", _dir, "--history", Ledger);

        Assert.True(exit == 0, error);
        Assert.Contains("recorded   gh:7:1", output);
        Assert.Contains("from 2 shards", output);
        Assert.Contains("2 run(s) recorded", output);
        var ledger = HistoryLedgerReader.Read(Ledger, 50).Ledger!;
        var runs = ledger.Runs("Suite");
        Assert.Equal(2, runs.Count);
        var folded = runs.Single(r => r.Id == "gh:7:1");
        Assert.Equal(2, folded.Shards);
        Assert.Equal("PPF", folded.Results);
        Assert.Equal(3, ledger.Roster(folded.RosterHash)!.Count);
        _ = (shard1, shard2);
    }

    // ── Attempts (plans/EVIDENCE_SURVIVES_A_RERUN_PLAN.md F13/F15) ──
    // A retry extension re-runs the failed tests in a new process, in the same reports directory, under
    // the same CI run id. Once earlier attempts are kept under runs/, record finds both fragments: they
    // are attempts of each other, not shards, and the retried scenario must not become two.

    [Fact]
    public void Record_reads_a_retained_attempt_of_the_same_run_as_an_attempt_not_as_a_shard()
    {
        var full = Roster("Suite", "id1", "id2", "id3");
        var retried = Roster("Suite", "id2");
        // The reports directory: the retry's fragment on top, the first attempt retained beneath it.
        WriteFragment("Reports", retried, RunLine(retried, "gh:7:1", "P") with { At = new DateTimeOffset(2026, 9, 12, 10, 0, 30, TimeSpan.Zero) });
        WriteFragment(Path.Combine("Reports", "runs", "gh_7_1"), full, RunLine(full, "gh:7:1", "PFP"));

        var (output, error, exit) = Run(null, "record", Path.Combine(_dir, "Reports"), "--history", Ledger);

        Assert.True(exit == 0, error);
        Assert.Contains("1 run(s) recorded", output);
        Assert.Contains("2 attempts", output);
        var ledger = HistoryLedgerReader.Read(Ledger, 50).Ledger!;
        var run = Assert.Single(ledger.Runs("Suite"));
        Assert.Equal("PPP", run.Results);
        Assert.Equal("-2-", run.Attempts);
        Assert.Equal(1, run.Shards);
        Assert.Equal([0, 0, 0], ledger.Roster(run.RosterHash)!.Slots);
        Assert.Equal("boom", run.ErrorAt(1));
    }

    /// <summary>The kept runs given on their own, the run on top not among them: the attempts of one run are still attempts of it.</summary>
    [Fact]
    public void Record_reads_the_attempts_it_is_given_without_the_run_on_top_as_attempts()
    {
        var full = Roster("Suite", "id1", "id2", "id3");
        var retried = Roster("Suite", "id2");
        WriteFragment(Path.Combine("Reports", "runs", "gh_7_1"), full, RunLine(full, "gh:7:1", "PFP"));
        WriteFragment(Path.Combine("Reports", "runs", "gh_7_1-2"), retried, RunLine(retried, "gh:7:1", "P") with { At = new DateTimeOffset(2026, 9, 12, 10, 0, 30, TimeSpan.Zero) });
        WriteFragment(Path.Combine("Reports", "runs", "gh_6_1"), full, RunLine(full, "gh:6:1", "PPP") with { At = new DateTimeOffset(2026, 9, 11, 10, 0, 0, TimeSpan.Zero) });

        var (output, error, exit) = Run(null, "record", Path.Combine(_dir, "Reports", "runs"), "--history", Ledger);

        Assert.True(exit == 0, error);
        Assert.Contains("gh:7:1  Suite  3 scenarios, 2 attempts", output);
        var runs = HistoryLedgerReader.Read(Ledger, 50).Ledger!.Runs("Suite").ToDictionary(r => r.Id);
        Assert.Equal(["gh:6:1", "gh:7:1"], runs.Keys.Order());
        Assert.Equal(("PPP", "-2-", 1), (runs["gh:7:1"].Results, runs["gh:7:1"].Attempts, runs["gh:7:1"].Shards));
        Assert.Equal(("PPP", "---"), (runs["gh:6:1"].Results, runs["gh:6:1"].Attempts));
    }

    [Fact]
    public void Record_leaves_a_retained_run_of_another_id_alone()
    {
        var roster = Roster("Suite", "id1", "id2");
        WriteFragment("Reports", roster, RunLine(roster, "gh:8:1", "PP"));
        WriteFragment(Path.Combine("Reports", "runs", "gh_7_1"), roster, RunLine(roster, "gh:7:1", "PF"));

        var (output, error, exit) = Run(null, "record", Path.Combine(_dir, "Reports"), "--history", Ledger);

        Assert.True(exit == 0, error);
        var ledger = HistoryLedgerReader.Read(Ledger, 50).Ledger!;
        var run = Assert.Single(ledger.Runs("Suite"));
        Assert.Equal("gh:8:1", run.Id);
    }

    // An interrupted rotation leaves runs/.incoming-<name>/, never a retained run whatever it holds
    // (ReportFolders.IncomingPrefix; kronikol history doctor names it). A rotation that failed and could
    // not delete its copy leaves the run on top in it a second time, which record folded as an earlier
    // attempt: one run of one failure became two attempts (plans/HISTORY_ACTION_PLAN.md F17).

    [Fact]
    public void Record_leaves_a_staged_rotation_alone()
    {
        var roster = Roster("Suite", "id1", "id2");
        WriteFragment("Reports", roster, RunLine(roster, "gh:7:1", "PF"));
        WriteFragment(Path.Combine("Reports", "runs", ".incoming-gh_7_1"), roster, RunLine(roster, "gh:7:1", "PF"));

        var (output, error, exit) = Run(null, "record", Path.Combine(_dir, "Reports"), "--history", Ledger);

        Assert.True(exit == 0, error);
        var run = Assert.Single(HistoryLedgerReader.Read(Ledger, 50).Ledger!.Runs("Suite"));
        Assert.Equal(("PF", "--"), (run.Results, run.Attempts));
        Assert.Contains("1 fragment(s) of an unfinished rotation left alone", output);
        Assert.Contains("from 1 fragment(s)", output);
    }

    [Fact]
    public void Record_reads_a_staged_rotation_it_is_given_by_name()
    {
        // What a sweep finds, never what it is given, as merge does: a person may fold what doctor named.
        var roster = Roster("Suite", "id1");
        var staged = WriteFragment(Path.Combine("Reports", "runs", ".incoming-gh_6_1"), roster, RunLine(roster, "gh:6:1", "F"));

        var (output, error, exit) = Run(null, "record", staged, "--history", Ledger);

        Assert.True(exit == 0, error);
        Assert.Equal("gh:6:1", Assert.Single(HistoryLedgerReader.Read(Ledger, 50).Ledger!.Runs("Suite")).Id);
        Assert.DoesNotContain("unfinished rotation", output);
    }

    [Fact]
    public void Record_of_only_a_staged_rotation_finds_nothing_and_says_why()
    {
        var roster = Roster("Suite", "id1");
        WriteFragment(Path.Combine("Reports", "runs", ".incoming-gh_6_1"), roster, RunLine(roster, "gh:6:1", "F"));

        var (output, error, exit) = Run(null, "record", Path.Combine(_dir, "Reports"), "--history", Ledger);

        Assert.Equal(2, exit);
        Assert.Contains("1 fragment(s) of an unfinished rotation left alone", output);
        Assert.Contains("No History.run.json found", error);
        Assert.False(File.Exists(Ledger));
    }

    [Fact]
    public void Record_still_folds_shards_that_each_kept_an_attempt()
    {
        // Two shards of one run, in two directories; the second shard's failing scenario was retried.
        var shardOne = Roster("Suite", "id1", "id2");
        var shardTwo = Roster("Suite", "id3", "id4");
        var retried = Roster("Suite", "id4");
        WriteFragment(Path.Combine("a", "Reports"), shardOne, RunLine(shardOne, "gh:7:1", "PP"));
        WriteFragment(Path.Combine("b", "Reports"), retried, RunLine(retried, "gh:7:1", "P") with { At = new DateTimeOffset(2026, 9, 12, 10, 0, 30, TimeSpan.Zero) });
        WriteFragment(Path.Combine("b", "Reports", "runs", "gh_7_1"), shardTwo, RunLine(shardTwo, "gh:7:1", "PF"));

        var (output, error, exit) = Run(null, "record", _dir, "--history", Ledger);

        Assert.True(exit == 0, error);
        var ledger = HistoryLedgerReader.Read(Ledger, 50).Ledger!;
        var run = Assert.Single(ledger.Runs("Suite"));
        Assert.Equal(2, run.Shards);
        Assert.Equal("PPPP", run.Results);
        Assert.Equal("---2", run.Attempts);
        Assert.Equal([0, 0, 0, 0], ledger.Roster(run.RosterHash)!.Slots);
    }

    [Fact]
    public void Record_is_idempotent_and_says_which_runs_were_already_there()
    {
        WriteFragment("run", Roster("Suite", "id1"), RunLine(Roster("Suite", "id1"), "gh:1:1", "P"));
        Run(null, "record", _dir, "--history", Ledger);

        var (output, error, exit) = Run(null, "record", _dir, "--history", Ledger);

        Assert.True(exit == 0, error);
        Assert.Contains("duplicate  gh:1:1", output);
        Assert.Single(HistoryLedgerReader.Read(Ledger, 50).Ledger!.Runs("Suite"));
    }

    [Fact]
    public void Record_resolves_partial_against_the_ledger_not_per_shard()
    {
        // Each shard alone lacks most of the suite; folded they are the whole of it. A run that is
        // genuinely a subset of the previous full run is marked partial.
        WriteFragment("full", Roster("Suite", "id1", "id2", "id3"), RunLine(Roster("Suite", "id1", "id2", "id3"), "gh:1:1", "PPP"));
        Run(null, "record", Path.Combine(_dir, "full"), "--history", Ledger);
        WriteFragment("s1", Roster("Suite", "id1", "id2"), RunLine(Roster("Suite", "id1", "id2"), "gh:2:1", "PP"));
        WriteFragment("s2", Roster("Suite", "id3"), RunLine(Roster("Suite", "id3"), "gh:2:1", "P"));
        WriteFragment("one", Roster("Suite", "id1"), RunLine(Roster("Suite", "id1"), "gh:3:1", "P"));

        var (output, error, exit) = Run(null, "record", Path.Combine(_dir, "s1"), Path.Combine(_dir, "s2"), Path.Combine(_dir, "one"), "--history", Ledger);

        Assert.True(exit == 0, error);
        var runs = HistoryLedgerReader.Read(Ledger, 50).Ledger!.Runs("Suite");
        Assert.False(runs.Single(r => r.Id == "gh:2:1").Partial);
        Assert.True(runs.Single(r => r.Id == "gh:3:1").Partial);
        Assert.Contains("gh:3:1", output.Split('\n').Single(l => l.Contains("partial", StringComparison.Ordinal)));
    }

    [Fact]
    public void Record_with_nothing_to_fold_says_so()
    {
        Directory.CreateDirectory(Path.Combine(_dir, "empty"));

        var (_, error, exit) = Run(null, "record", Path.Combine(_dir, "empty"), "--history", Ledger);

        Assert.Equal(2, exit);
        Assert.Contains(HistoryFormat.FragmentFileName, error);
        Assert.False(File.Exists(Ledger));
    }

    [Fact]
    public void A_fragment_from_a_newer_format_is_refused_rather_than_folded()
    {
        var directory = Path.Combine(_dir, "newer");
        Directory.CreateDirectory(directory);
        var text = HistoryFragment.Write(Roster("Suite", "id1"), RunLine(Roster("Suite", "id1"), "gh:1:1", "P"), "9.0.0")
            .Replace("\"historyFormatVersion\": 1", "\"historyFormatVersion\": 99", StringComparison.Ordinal);
        File.WriteAllText(Path.Combine(directory, HistoryFormat.FragmentFileName), text);

        var (_, error, exit) = Run(null, "record", directory, "--history", Ledger);

        Assert.Equal(1, exit);
        Assert.Contains("99", error);
        Assert.False(File.Exists(Ledger));
    }

    // ─── resolution ────────────────────────────────────────────

    [Fact]
    public void The_ledger_is_found_above_the_input_when_nothing_names_it()
    {
        Directory.CreateDirectory(Path.Combine(_dir, ".kronikol"));
        var reports = WriteFragment(Path.Combine("tests", "X", "bin", "Reports"), Roster("Suite", "id1"), RunLine(Roster("Suite", "id1"), "gh:1:1", "P"));

        var (output, error, exit) = Run(null, "record", reports);

        Assert.True(exit == 0, error);
        Assert.Contains(Path.Combine(_dir, ".kronikol", "history.jsonl"), output);
        Assert.True(File.Exists(Path.Combine(_dir, ".kronikol", "history.jsonl")));
    }

    [Fact]
    public void The_environment_variable_names_the_ledger()
    {
        var reports = WriteFragment("reports", Roster("Suite", "id1"), RunLine(Roster("Suite", "id1"), "gh:1:1", "P"));

        var (_, error, exit) = Run(name => name == "KRONIKOL_HISTORY" ? Ledger : null, "record", reports);

        Assert.True(exit == 0, error);
        Assert.True(File.Exists(Ledger));
    }

    [Fact]
    public void History_switched_off_in_the_environment_is_refused_unless_a_ledger_is_named()
    {
        var reports = WriteFragment("reports", Roster("Suite", "id1"), RunLine(Roster("Suite", "id1"), "gh:1:1", "P"));

        var refused = Run(name => name == "KRONIKOL_HISTORY" ? "off" : null, "record", reports);
        var named = Run(name => name == "KRONIKOL_HISTORY" ? "off" : null, "record", reports, "--history", Ledger);

        Assert.Equal(2, refused.Exit);
        Assert.Contains("--history", refused.Err);
        Assert.Equal(0, named.Exit);
    }

    [Fact]
    public void Nothing_found_names_the_variable_the_flag_and_init()
    {
        var (_, error, exit) = Run(null, "show", "--history", Path.Combine(_dir, "nowhere", "history.jsonl"));

        Assert.Equal(2, exit);
        Assert.Contains("kronikol history init", error);
    }

    // ─── init ──────────────────────────────────────────────────

    [Fact]
    public void Init_creates_the_ledger_and_the_merge_attribute_and_is_idempotent()
    {
        var (output, error, exit) = Run(null, "init", "--history", Path.Combine(_dir, ".kronikol", "history.jsonl"));

        Assert.True(exit == 0, error);
        Assert.Contains("created", output);
        Assert.StartsWith("{\"t\":\"header\",\"historyFormatVersion\":1", File.ReadAllText(Path.Combine(_dir, ".kronikol", "history.jsonl")));
        var attributes = File.ReadAllText(Path.Combine(_dir, ".gitattributes"));
        Assert.Contains(HistoryFormat.GitAttributesLine, attributes);

        var again = Run(null, "init", "--history", Path.Combine(_dir, ".kronikol", "history.jsonl"));
        Assert.Equal(0, again.Exit);
        Assert.Contains("exists", again.Out);
        Assert.Contains("present", again.Out);
        Assert.Equal(1, File.ReadAllText(Path.Combine(_dir, ".gitattributes")).Split("merge=union").Length - 1);
    }

    [Fact]
    public void Init_keeps_an_existing_gitattributes_file_intact()
    {
        File.WriteAllText(Path.Combine(_dir, ".gitattributes"), "* text=auto\n*.cs text diff=csharp");

        var (_, error, exit) = Run(null, "init", "--history", Path.Combine(_dir, ".kronikol", "history.jsonl"));

        Assert.True(exit == 0, error);
        var attributes = File.ReadAllText(Path.Combine(_dir, ".gitattributes"));
        Assert.StartsWith("* text=auto\n*.cs text diff=csharp\n", attributes);
        Assert.EndsWith(HistoryFormat.GitAttributesLine + "\n", attributes);
    }

    // ─── show / verify / prune / compact ───────────────────────

    private void Seed(int runs, string suite = "Suite")
    {
        var roster = Roster(suite, "id1", "id2");
        for (var i = 1; i <= runs; i++)
            HistoryLedgerWriter.Append(Ledger, roster, RunLine(roster, $"gh:{i}:1", i % 2 == 0 ? "PF" : "PP") with { Branch = i % 3 == 0 ? "feature/x" : "main" }, "3.9.0");
    }

    [Fact]
    public void Show_lists_each_suite_with_its_runs_streams_and_last_run()
    {
        Seed(6);
        Seed(2, "Other");

        var (output, error, exit) = Run(null, "show", "--history", Ledger);

        Assert.True(exit == 0, error);
        Assert.Contains("suite    Other", output);
        Assert.Contains("suite    Suite", output);
        Assert.Contains("runs   6 in the window of 50", output);
        Assert.Contains("main (4)", output);
        Assert.Contains("feature/x (2)", output);
        Assert.Contains("last   gh:6:1", output);
        Assert.Contains("2 scenarios: 1 passed, 1 failed", output);

        var filtered = Run(null, "show", "--history", Ledger, "--suite", "Other");
        Assert.DoesNotContain("suite    Suite", filtered.Out);
        Assert.Contains("suite    Other", filtered.Out);
    }

    [Fact]
    public void Verify_reports_findings_and_exits_1_or_says_the_ledger_is_sound()
    {
        Seed(2);
        var clean = Run(null, "verify", "--history", Ledger);
        Assert.Equal(0, clean.Exit);
        Assert.Contains("no findings", clean.Out);

        File.AppendAllText(Ledger, "{\"t\":\"run\",\"id\":\"gh:9:1\",\"suite\":\"Suite\",\"partial\":false,\"at\":\"2026-09-12T10:00:00Z\",\"branch\":\"main\",\"commit\":null,\"provider\":null,\"url\":null,\"shards\":1,\"roster\":\"0000000000000000\",\"results\":\"PP\",\"attempts\":\"--\"}\n");
        var damaged = Run(null, "verify", "--history", Ledger);
        Assert.Equal(1, damaged.Exit);
        Assert.Contains("gh:9:1", damaged.Out);
        Assert.Contains("not in the file", damaged.Out);
    }

    [Fact]
    public void Prune_and_compact_rewrite_the_ledger_and_say_what_changed()
    {
        Seed(6);

        // Four runs of main and two of a feature branch: the last two of each, as a run on either looks back at its own.
        var pruned = Run(null, "prune", "--history", Ledger, "--window", "2");
        Assert.True(pruned.Exit == 0, pruned.Err);
        Assert.Contains("2 run(s) dropped, 4 kept (the last 2 per suite and branch)", pruned.Out);
        Assert.Equal(["gh:3:1", "gh:4:1", "gh:5:1", "gh:6:1"], HistoryLedgerReader.Read(Ledger, 50).Ledger!.Runs("Suite").Select(r => r.Id));

        var compacted = Run(null, "compact", "--history", Ledger, "--window", "1");
        Assert.True(compacted.Exit == 0, compacted.Err);
        Assert.Contains("4 run(s) kept", compacted.Out);
        Assert.Equal(4, HistoryLedgerReader.Read(Ledger, 50).Ledger!.Runs("Suite").Count);
    }

    [Fact]
    public void An_unknown_verb_and_a_bad_window_are_usage_errors()
    {
        Assert.Equal(2, Run(null, "frobnicate").Exit);
        Assert.Contains("kronikol history", Run(null, "frobnicate").Err);
        Assert.Equal(2, Run(null, "prune", "--history", Ledger, "--window", "many").Exit);
        Assert.Equal(2, Run(null, "show", "--history", Ledger, "--bogus").Exit);
    }

    [Fact]
    public void The_command_is_in_the_table_with_its_usage()
    {
        var output = new StringWriter();
        var error = new StringWriter();

        var exit = Commands.Dispatch(["history", "--help"], output, error);

        Assert.Equal(0, exit);
        Assert.StartsWith("kronikol history", output.ToString());
        Assert.Contains("record", output.ToString());
    }
}
