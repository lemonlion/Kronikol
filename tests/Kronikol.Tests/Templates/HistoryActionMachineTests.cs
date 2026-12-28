using System.Text;

namespace Kronikol.Tests.Templates;

/// <summary>
/// The machine the history action runs on (plans/HISTORY_ACTION_MACHINE_PLAN.md, #185): a git that does not read
/// <c>GIT_CONFIG_COUNT</c>, which git does from 2.31 on, a machine without a program the scripts call, and one that holds
/// credentials of its own or would have a person asked for one. On each the action does its work with the job's token
/// alone, or says what is missing and not something else.
/// </summary>
public class HistoryActionMachineTests
{
    private const string WrongToken = "a-token-the-server-does-not-know";

    /// <summary>Debian 11's, and the last without <c>init -b</c> and a filter on a first fetch.</summary>
    public static TheoryData<string> OldGits => new("2.30.2", "2.27.0");

    private static readonly Dictionary<string, string> Here = new() { ["path"] = "." };

    private static RunnerJob JobWithFragment(HistoryWorld world, long run)
    {
        var job = world.Job(run);
        HistoryFixtures.Fragment(Path.Combine(job.Workspace, "Reports"), "A", $"gh:{run}:1", "PP");
        return job;
    }

    /// <summary>An origin whose ledger holds one run, recorded by the machine's own git.</summary>
    private static HistoryWorld WorldWithALedger(bool anyoneReads = false)
    {
        var world = new HistoryWorld(http: true, anyoneReads: anyoneReads);
        HistoryWorld.Record(JobWithFragment(world, 1), Here).MustSucceed();
        return world;
    }

    private static MachineConfig Machine(HistoryWorld world) => new(Path.Combine(world.Root, "machine"));

    /// <summary>A machine with an identity of its own for the server in every place git or curl looks for one.</summary>
    private static MachineConfig MachineWithAnotherIdentity(HistoryWorld world, RunnerJob job) =>
        Machine(world).StoreCredential(world.ServerUrl, HttpOrigin.OtherUser, HttpOrigin.OtherPassword)
            .Header(world.ServerUrl + "/" + BareOrigin.Repository.Split('/')[0], GitOriginTests.Basic(HttpOrigin.OtherUser, HttpOrigin.OtherPassword))
            .CredentialInTheUrlAndInNetrc(world.ServerUrl, job.Home, HttpOrigin.OtherUser, HttpOrigin.OtherPassword);

    private static void AssertBothPhasesWorkOnTheTokenAlone(HistoryWorld world, RunnerJob job)
    {
        var before = world.Http!.Requests.Count;

        var read = HistoryWorld.Read(job);
        var record = HistoryWorld.Record(job, Here);

        Assert.Equal("true", read.Outputs["found"]);
        Assert.Empty(read.Warnings);
        Assert.True(record.Succeeded, record.ToString());
        Assert.Equal(["gh:1:1 A", "gh:2:1 A"], world.Ledger().RunKeys);
        // The bytes the tool wrote are the bytes pushed: no line ending was converted on the way.
        Assert.Equal(world.Origin.Show(HistoryWorld.Branch, "history.jsonl")!.Length.ToString(), record.Outputs["ledger-bytes"]);
        var requests = world.Http.Requests.Skip(before).ToList();
        Assert.NotEmpty(requests);
        Assert.All(requests, r => Assert.Equal((1, "token"), (r.AuthorizationHeaders, r.Who)));
    }

    // ─── A machine with credentials and settings of its own ─────

    [Fact]
    public void Nothing_the_machine_holds_for_the_server_is_sent_in_place_of_the_token()
    {
        // Git takes the header of the longest URL that matches, so one for the server lost to one for the owner.
        HistoryWorld.SkipWithoutBashOrGit();
        using var world = WorldWithALedger();
        var job = JobWithFragment(world, 2);
        job.GitConfigGlobal = MachineWithAnotherIdentity(world, job).Path;

        AssertBothPhasesWorkOnTheTokenAlone(world, job);
    }

    [Theory]
    [MemberData(nameof(OldGits))]
    public void An_old_git_uses_the_token_and_nothing_of_the_machines(string version)
    {
        HistoryWorld.SkipWithoutBashOrGit();
        using var world = WorldWithALedger();
        var job = JobWithFragment(world, 2);
        var machine = MachineWithAnotherIdentity(world, job).RefusingHooks().ConvertsLineEndings();
        var stored = File.ReadAllText(machine.StoreFile);
        job.GitConfigGlobal = machine.Path;
        StandInMachine.OldGit(job, version);

        AssertBothPhasesWorkOnTheTokenAlone(world, job);

        Assert.Equal(stored, File.ReadAllText(machine.StoreFile));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("2.30.2")]
    public void A_wrong_token_is_named_as_one_whatever_the_git(string? version)
    {
        HistoryWorld.SkipWithoutBashOrGit();
        using var world = WorldWithALedger();
        var machine = Machine(world).StoreCredential(world.ServerUrl, HttpOrigin.OtherUser, HttpOrigin.OtherPassword);
        var stored = File.ReadAllText(machine.StoreFile);
        var job = JobWithFragment(world, 2);
        job.GitConfigGlobal = machine.Path;
        job.Github["token"] = WrongToken;
        if (version is not null)
            StandInMachine.OldGit(job, version);
        var before = world.Http!.Requests.Count;

        var read = HistoryWorld.Read(job);
        var record = HistoryWorld.Record(job, Here);

        Assert.Contains("Authentication failed", Assert.Single(read.Warnings), StringComparison.Ordinal);
        Assert.Contains("Authentication failed", Assert.Single(record.Errors), StringComparison.Ordinal);
        Assert.DoesNotContain(world.Http.Requests.Skip(before), r => r.Who == HttpOrigin.OtherUser);
        Assert.Equal(stored, File.ReadAllText(machine.StoreFile));
    }

    [Theory]
    [InlineData(WrongToken)]
    [InlineData("")]
    public void An_askpass_program_of_the_machines_is_never_asked(string token)
    {
        // Git asks one before it looks at GIT_TERMINAL_PROMPT, and a real one opens a window and waits.
        HistoryWorld.SkipWithoutBashOrGit();
        using var world = WorldWithALedger();
        var machine = Machine(world).AskPass();
        var job = JobWithFragment(world, 2);
        job.GitConfigGlobal = machine.Path;
        job.Github["token"] = token;

        var read = HistoryWorld.Read(job);
        var record = HistoryWorld.Record(job, Here);

        Assert.Contains("Authentication failed", Assert.Single(read.Warnings), StringComparison.Ordinal);
        Assert.Contains(token.Length == 0 ? "the token is empty" : "Authentication failed", Assert.Single(record.Errors), StringComparison.Ordinal);
        Assert.False(File.Exists(machine.AskedFile), "the machine's askpass program was asked for a credential");
    }

    [Fact]
    public void With_an_empty_token_record_pushes_as_nobody_else()
    {
        // A secret that is not set, or that this event is not given, is empty. git then used what the machine's .netrc or a
        // rewritten URL holds for the server, and the job was green.
        HistoryWorld.SkipWithoutBashOrGit();
        using var world = WorldWithALedger();
        var job = JobWithFragment(world, 2);
        job.GitConfigGlobal = MachineWithAnotherIdentity(world, job).Path;
        job.Github["token"] = "";
        var before = world.Http!.Requests.Count;

        var record = HistoryWorld.Record(job, Here);

        Assert.False(record.Succeeded);
        Assert.Contains("the token is empty", Assert.Single(record.Errors), StringComparison.Ordinal);
        Assert.Equal(before, world.Http.Requests.Count);
        Assert.Equal(["gh:1:1 A"], world.Ledger().RunKeys);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("2.30.2")]
    public void A_server_the_machine_rewrites_the_URL_to_is_not_sent_the_token(string? version)
    {
        HistoryWorld.SkipWithoutBashOrGit();
        using var world = WorldWithALedger();
        var elsewhere = world.ServerUrl.Replace("127.0.0.1", "localhost", StringComparison.Ordinal) + "/";
        var job = JobWithFragment(world, 2);
        job.GitConfigGlobal = Machine(world).Set($"url.{elsewhere}.insteadOf", world.ServerUrl + "/").Path;
        if (version is not null)
            StandInMachine.OldGit(job, version);
        var before = world.Http!.Requests.Count;

        var read = HistoryWorld.Read(job);

        Assert.Equal("false", read.Outputs["found"]);
        var requests = world.Http.Requests.Skip(before).ToList();
        Assert.NotEmpty(requests);
        Assert.All(requests, r => Assert.Equal((0, null), (r.AuthorizationHeaders, r.Who)));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("2.30.2")]
    public void A_URL_rewritten_within_the_server_is_sent_the_token(string? version)
    {
        HistoryWorld.SkipWithoutBashOrGit();
        using var world = WorldWithALedger();
        var job = JobWithFragment(world, 2);
        job.Github["repository"] = "renamed/app";
        job.GitConfigGlobal = Machine(world).Set($"url.{world.ServerUrl}/octo/.insteadOf", world.ServerUrl + "/renamed/").Path;
        foreach (var name in new[] { ".netrc", "_netrc" })
            File.WriteAllText(Path.Combine(job.Home, name), $"machine 127.0.0.1 login {HttpOrigin.OtherUser} password {HttpOrigin.OtherPassword}\n");
        if (version is not null)
            StandInMachine.OldGit(job, version);

        AssertBothPhasesWorkOnTheTokenAlone(world, job);
    }

    [Fact]
    public void A_proxys_password_still_comes_from_the_machines_askpass_program()
    {
        // Nothing listens there: git asks for the password before it connects. With GIT_ASKPASS emptied it could not.
        HistoryWorld.SkipWithoutBashOrGit();
        using var world = WorldWithALedger();
        var machine = Machine(world).AskPass().Set("http.proxy", "http://svc@127.0.0.1:1");
        var job = world.Job(2);
        job.GitConfigGlobal = machine.Path;

        Assert.Equal("false", HistoryWorld.Read(job).Outputs["found"]);

        Assert.True(File.Exists(machine.AskedFile), "the machine's askpass program was not asked for the proxy's password");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("2.30.2")]
    public void What_the_job_gives_git_in_its_environment_stays(string? version)
    {
        // The settings are added to those the job sets for every git it runs, in the variable each git reads.
        HistoryWorld.SkipWithoutBashOrGit();
        using var world = WorldWithALedger();
        var job = JobWithFragment(world, 2);
        job.Github["repository"] = "renamed/app";
        var (key, value) = ($"url.{world.ServerUrl}/octo/.insteadOf", world.ServerUrl + "/renamed/");
        if (version is null)
        {
            (job.Env["GIT_CONFIG_COUNT"], job.Env["GIT_CONFIG_KEY_0"], job.Env["GIT_CONFIG_VALUE_0"]) = ("1", key, value);
        }
        else
        {
            job.Env["GIT_CONFIG_PARAMETERS"] = $"'{key}={value}'";
            StandInMachine.OldGit(job, version);
        }

        AssertBothPhasesWorkOnTheTokenAlone(world, job);
    }

    [Fact]
    public void A_server_that_takes_no_filter_is_read_all_the_same()
    {
        // git keeps the filter of a fetch that failed, so the one after it asked for the same.
        HistoryWorld.SkipWithoutBashOrGit();
        using var world = WorldWithALedger();
        BareOrigin.Git(world.Origin.GitDir, "config", "uploadpackfilter.allow", "false");
        var job = world.Job(2);

        var read = HistoryWorld.Read(job);

        Assert.True(read.Outputs["found"] == "true", read.ToString());
        Assert.Equal(world.Origin.Show(HistoryWorld.Branch, "history.jsonl"), File.ReadAllText(job.Env["KRONIKOL_HISTORY"]));
    }

    // ─── An old git ─────────────────────────────────────────────

    [Fact]
    public void An_old_git_reads_a_public_repository()
    {
        // It did before anything here changed, with no credential at all.
        HistoryWorld.SkipWithoutBashOrGit();
        using var world = WorldWithALedger(anyoneReads: true);
        var job = world.Job(2);
        StandInMachine.OldGit(job, "2.30.2");

        var read = HistoryWorld.Read(job);

        Assert.Equal("true", read.Outputs["found"]);
        Assert.Equal(world.Origin.Show(HistoryWorld.Branch, "history.jsonl"), File.ReadAllText(job.Env["KRONIKOL_HISTORY"]));
    }

    [Fact]
    public void An_old_git_puts_the_token_on_no_command_line_in_no_file_and_in_no_output()
    {
        HistoryWorld.SkipWithoutBashOrGit();
        using var world = WorldWithALedger();
        var secrets = new[] { HttpOrigin.Token, Convert.ToBase64String(Encoding.UTF8.GetBytes("x-access-token:" + HttpOrigin.Token)) };
        var trace = Path.Combine(world.Root, "trace2.json");
        var job = JobWithFragment(world, 2);
        job.Env["GIT_TRACE2_EVENT"] = trace;
        StandInMachine.OldGit(job, "2.30.2");

        var runs = new[] { HistoryWorld.Read(job), HistoryWorld.Record(job, Here) };

        Assert.All(runs, run => Assert.True(run.Succeeded, run.ToString()));
        var traced = File.ReadAllText(trace);
        Assert.Contains("\"push\"", traced, StringComparison.Ordinal);
        Assert.All(secrets, s => Assert.DoesNotContain(s, traced, StringComparison.Ordinal));
        Assert.All(runs.SelectMany(run => run.Log.Split('\n')).Where(l => !l.StartsWith("::add-mask::", StringComparison.Ordinal)),
            line => Assert.All(secrets, s => Assert.DoesNotContain(s, line, StringComparison.Ordinal)));
        Assert.All(Directory.EnumerateFiles(job.Temp, "*", SearchOption.AllDirectories),
            file => Assert.All(secrets, s => Assert.DoesNotContain(s, File.ReadAllText(file, Encoding.Latin1), StringComparison.Ordinal)));
    }

    [Fact]
    public void What_a_phase_quotes_of_git_leaves_the_header_out()
    {
        // The runner masks what it knows, and a message cut to a length can end inside what it would have masked.
        HistoryWorld.SkipWithoutBashOrGit();
        using var world = WorldWithALedger();
        var job = JobWithFragment(world, 2);
        StandInMachine.PushFailsWithTheHeaderInItsTrace(job);

        var record = HistoryWorld.Record(job, Here);

        var error = Assert.Single(record.Errors);
        Assert.Contains("the remote end hung up unexpectedly", error, StringComparison.Ordinal);
        Assert.DoesNotContain("Authorization", error, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(Convert.ToBase64String(Encoding.UTF8.GetBytes("x-access-token:" + HttpOrigin.Token))[..24], error, StringComparison.Ordinal);
    }

    [Fact]
    public void An_old_git_in_a_directory_with_a_quote_in_its_name_hears_every_setting()
    {
        // The settings of an old git are quoted in one variable, and the path of the hooks is one of them.
        HistoryWorld.SkipWithoutBashOrGit();
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Git for Windows' bash hands git no path that holds a quote, whatever the action does");
        using var world = WorldWithALedger();
        var job = JobWithFragment(world, 2);
        job.GitConfigGlobal = Machine(world).RefusingHooks().Path;
        StandInMachine.OldGit(job, "2.30.2");
        job.Temp = Path.Combine(job.Root, "o'brien's temp");
        Directory.CreateDirectory(job.Temp);

        AssertBothPhasesWorkOnTheTokenAlone(world, job);
    }

    // ─── A machine without something, or with something broken ──

    [Fact]
    public void Without_git_record_says_so_and_does_not_blame_the_branch_name()
    {
        HistoryWorld.SkipWithoutBashOrGit();
        using var world = new HistoryWorld();
        var job = JobWithFragment(world, 1);
        StandInMachine.Without(job, "git");

        var record = HistoryWorld.Record(job, Here);

        Assert.False(record.Succeeded);
        var error = Assert.Single(record.Errors);
        Assert.Contains("git: command not found", error, StringComparison.Ordinal);
        Assert.DoesNotContain("branch name", error, StringComparison.Ordinal);
    }

    [Fact]
    public void A_machine_whose_git_configuration_does_not_parse_is_named_by_both_phases()
    {
        HistoryWorld.SkipWithoutBashOrGit();
        using var world = new HistoryWorld();
        var job = JobWithFragment(world, 1);
        job.GitConfigGlobal = Path.Combine(world.Root, "broken.gitconfig");
        File.WriteAllText(job.GitConfigGlobal, "this is not a git configuration\n");

        var read = HistoryWorld.Read(job);
        var record = HistoryWorld.Record(job, Here);

        Assert.True(read.Succeeded, read.ToString());
        Assert.Contains("broken.gitconfig", Assert.Single(read.Warnings), StringComparison.Ordinal);
        Assert.False(record.Succeeded);
        var error = Assert.Single(record.Errors);
        Assert.Contains("broken.gitconfig", error, StringComparison.Ordinal);
        Assert.DoesNotContain("branch name", error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("0.0001")]
    [InlineData("0.0001MB")]
    public void Without_awk_the_SDK_is_found_and_a_large_ledger_is_warned_of(string warnLedgerMb)
    {
        // .NET's own images on Azure Linux have no awk, and the phases said they had no .NET 10 SDK.
        HistoryWorld.SkipWithoutBashOrGit();
        using var world = new HistoryWorld();
        var job = JobWithFragment(world, 1);
        job.BinDirectories.Add(HistoryActionToolTests.StubDotnet(world, "10.0.100").Bin);
        StandInMachine.Without(job, "awk");

        var record = HistoryWorld.Record(job, new Dictionary<string, string> { ["path"] = ".", ["tool-command"] = "", ["warn-ledger-mb"] = warnLedgerMb });

        Assert.True(record.Succeeded, record.ToString());
        Assert.Equal(["gh:1:1 A"], world.Ledger().RunKeys);
        Assert.Contains(warnLedgerMb, Assert.Single(record.Warnings), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("[url \"http://127.0.0.1:1/\"]\n\tinsteadOf = {server}/\n")]
    [InlineData("this is not a git configuration\n")]
    public void The_jobs_checkout_configures_none_of_the_actions_git(string checkoutConfiguration)
    {
        // The README: "None of it uses the job's checkout". One set up for private submodules sent record's ls-remote
        // somewhere else than its fetch and its push, and one git cannot read stopped it.
        HistoryWorld.SkipWithoutBashOrGit();
        using var world = WorldWithALedger();
        var job = JobWithFragment(world, 2);
        BareOrigin.Git(job.Workspace, "init", "-q");
        File.AppendAllText(Path.Combine(job.Workspace, ".git", "config"), checkoutConfiguration.Replace("{server}", world.ServerUrl, StringComparison.Ordinal));

        var read = HistoryWorld.Read(job);
        var record = HistoryWorld.Record(job, Here);
        // The guard for the branch people merge into asks the same remote.
        var onMain = HistoryWorld.Record(job, new Dictionary<string, string> { ["path"] = ".", ["branch"] = "main" });

        Assert.Equal("true", read.Outputs["found"]);
        Assert.True(record.Succeeded, record.ToString());
        Assert.Equal(["gh:1:1 A", "gh:2:1 A"], world.Ledger().RunKeys);
        Assert.Contains("default branch", Assert.Single(onMain.Errors), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("gitdir:runner-temp/", "2.13")]
    [InlineData("hasconfig:remote.*.url:{server}/**", "2.36")]
    public void What_the_machine_sets_for_its_repositories_reaches_every_question(string condition, string since)
    {
        // A machine can set its proxy by where a repository is, or by its remote. Git hears neither outside a repository,
        // and record asked from there once. A rewrite stands in for the proxy: without it this server has no such repository.
        HistoryWorld.SkipWithoutBashOrGit();
        Assert.SkipWhen(GitProbe.Version < Version.Parse(since), $"git knows this condition from {since} on");
        using var world = WorldWithALedger();
        var job = JobWithFragment(world, 2);
        job.Github["repository"] = "renamed/app";
        var set = new MachineConfig(Path.Combine(world.Root, "by-condition")).Set($"url.{world.ServerUrl}/octo/.insteadOf", world.ServerUrl + "/renamed/");
        job.GitConfigGlobal = Machine(world)
            .Set($"includeIf.{condition.Replace("{server}", world.ServerUrl, StringComparison.Ordinal)}.path", ChildProcess.Slashes(set.Path)).Path;

        AssertBothPhasesWorkOnTheTokenAlone(world, job);
        var onMain = HistoryWorld.Record(job, new Dictionary<string, string> { ["path"] = ".", ["branch"] = "main" });
        Assert.Contains("default branch", Assert.Single(onMain.Errors), StringComparison.Ordinal);
    }

    [Fact]
    public void What_the_machine_sets_for_its_first_branch_does_not_reach_the_ledgers_commit()
    {
        // record's repository starts on the data branch, as init -b had it. On main it would get what the machine sets
        // for main: here a signature it has no key for.
        HistoryWorld.SkipWithoutBashOrGit();
        using var world = WorldWithALedger();
        var job = JobWithFragment(world, 2);
        var onMain = new MachineConfig(Path.Combine(world.Root, "on-main")).SignsWithoutAKey();
        job.GitConfigGlobal = Machine(world).Set("init.defaultBranch", "main").Set("includeIf.onbranch:main.path", ChildProcess.Slashes(onMain.Path)).Path;

        AssertBothPhasesWorkOnTheTokenAlone(world, job);
    }

    [Fact]
    public void A_repository_git_cannot_start_is_named_by_both_phases()
    {
        HistoryWorld.SkipWithoutBashOrGit();
        using var world = new HistoryWorld();
        var job = JobWithFragment(world, 1);
        job.Env["GIT_DEFAULT_HASH"] = "no-such-hash";

        var read = HistoryWorld.Read(job);
        var record = HistoryWorld.Record(job, Here);

        Assert.True(read.Succeeded, read.ToString());
        Assert.Contains("no-such-hash", Assert.Single(read.Warnings), StringComparison.Ordinal);
        Assert.False(record.Succeeded);
        Assert.Contains("no-such-hash", Assert.Single(record.Errors), StringComparison.Ordinal);
    }

    [Fact]
    public void A_folder_the_machine_holds_open_does_not_cost_the_run()
    {
        // After a lost race record starts again in a new repository. Where the old one could not be deleted the phase
        // ended there, and the run was not recorded.
        HistoryWorld.SkipWithoutBashOrGit();
        using var world = new HistoryWorld();
        HistoryWorld.Record(JobWithFragment(world, 1), Here).MustSucceed();
        var before = world.Origin.Tip(HistoryWorld.Branch)!;
        HistoryWorld.Record(JobWithFragment(world, 2), Here).MustSucceed();
        var theirs = world.Origin.Tip(HistoryWorld.Branch)!;
        BareOrigin.Git(world.Origin.GitDir, "update-ref", "refs/heads/theirs", theirs);
        BareOrigin.Git(world.Origin.GitDir, "update-ref", "refs/heads/" + HistoryWorld.Branch, before);
        var job = JobWithFragment(world, 3);
        StandInMachine.LosesTheFirstRace(job, world.Origin, theirs);
        StandInMachine.HoldsFolders(job);

        var record = HistoryWorld.Record(job, Here);

        Assert.True(record.Succeeded, record.ToString());
        Assert.Contains("on attempt 2", record.Log, StringComparison.Ordinal);
        Assert.Equal(["gh:1:1 A", "gh:2:1 A", "gh:3:1 A"], world.Ledger().RunKeys);
    }

    [Fact]
    public void Phases_run_twice_in_a_job_whose_folders_the_machine_holds_open_work_both_times()
    {
        HistoryWorld.SkipWithoutBashOrGit();
        using var world = new HistoryWorld();
        HistoryWorld.Record(JobWithFragment(world, 1), Here).MustSucceed();
        var job = JobWithFragment(world, 2);
        StandInMachine.HoldsFolders(job);

        ActionRun[] reads = [HistoryWorld.Read(job), HistoryWorld.Read(job)];
        ActionRun[] records = [HistoryWorld.Record(job, Here), HistoryWorld.Record(job, Here)];

        Assert.All(reads, read => Assert.Equal(("true", 0), (read.Outputs["found"], read.Warnings.Count)));
        Assert.All(records, record => Assert.True(record.Succeeded, record.ToString()));
        Assert.Equal(["1", "0"], records.Select(record => record.Outputs["recorded"]));
        Assert.Equal(["gh:1:1 A", "gh:2:1 A"], world.Ledger().RunKeys);
    }

    [Fact]
    public void A_program_that_fetches_in_the_phases_repositories_changes_nothing()
    {
        // Both phases found the branch's tip through FETCH_HEAD, which is whatever was fetched there last. read then said
        // that the branch held no ledger yet.
        HistoryWorld.SkipWithoutBashOrGit();
        using var world = WorldWithALedger();
        var job = JobWithFragment(world, 2);
        StandInMachine.HasAnEditorThatFetches(job);

        AssertBothPhasesWorkOnTheTokenAlone(world, job);
    }

    // ─── What is said ───────────────────────────────────────────

    [Theory]
    [InlineData(null, "the read phase could not read it")]
    [InlineData("off", "KRONIKOL_HISTORY is off")]
    [InlineData("nowhere/history.jsonl", "nowhere/history.jsonl")]
    public void A_gate_without_a_ledger_says_why_there_is_none(string? named, string why)
    {
        // It said "there is no ledger yet" of one that was there, and that read could not reach.
        HistoryWorld.SkipWithoutBashOrGit();
        using var world = WorldWithALedger();
        var job = world.Job(2);
        job.Github["token"] = WrongToken;
        HistoryFixtures.Report(Path.Combine(job.Workspace, "Reports"), "A", 2, "PP");
        Assert.Equal("false", HistoryWorld.Read(job).Outputs["found"]);
        if (named is not null)
            job.Env["KRONIKOL_HISTORY"] = named;

        var gate = HistoryWorld.Gate(job, new Dictionary<string, string> { ["reports"] = "Reports", ["test-outcome"] = "success" });

        Assert.Equal("no-ledger", gate.Outputs["result"]);
        var notice = Assert.Single(gate.Notices);
        Assert.DoesNotContain("no ledger yet", notice, StringComparison.Ordinal);
        Assert.Contains(why, notice, StringComparison.Ordinal);
    }

    [Fact]
    public void The_readme_says_what_the_machine_needs()
    {
        var needs = File.ReadAllText(Path.Combine(HistoryWorld.Folder, "README.md")).ReplaceLineEndings("\n").Split("\n## ")
            .Single(section => section.StartsWith("What the machine needs\n", StringComparison.Ordinal));
        Assert.All(["**bash,**", "**git 2.18 or later,**", "**A .NET 10 SDK,**", "`container:`", "`ubuntu-slim`"], need => Assert.Contains(need, needs, StringComparison.Ordinal));
    }
}
