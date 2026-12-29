using System.Reflection;
using Kronikol.History;
using Kronikol.Reports;
using Kronikol.Tracking;

namespace Kronikol.Tests.History;

/// <summary>
/// A suite that Kronikol finds where it found none until now keeps its history (#194, plans/SUITE_OF_A_RUN_PLAN.md 5.2 to 5.4): the
/// suite is the key of a ledger's lines and part of every scenario's id, so finding it moved both at once.
/// </summary>
public class HistorySuiteFoundTests : IDisposable
{
    private const string Suite = "Orders.Tests";
    private readonly string _dir = Directory.CreateTempSubdirectory("kronikol-suite-found").FullName;
    private string Ledger => Path.Combine(_dir, "history.jsonl");

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private static Feature[] Features(string results, params string[] names) =>
    [
        new Feature
        {
            DisplayName = "Messages",
            Scenarios = names.Select((name, i) => new Scenario
            {
                Id = "t" + i, DisplayName = name, Result = results[i] == 'F' ? ExecutionResult.Failed : ExecutionResult.Passed,
                ErrorMessage = results[i] == 'F' ? "boom" : null, Duration = TimeSpan.FromMilliseconds(100)
            }).ToArray()
        }
    ];

    private CiMetadata Ci(int n, string branch = "main", int attempt = 1) =>
        new(CiEnvironment.GitHubActions, n.ToString(), branch, "abc" + _commitOf(n), null, "x/y", (9000 + n).ToString(), attempt.ToString());

    /// <summary>The commit a CI run is of: one of its own, or the same for two workflows that run side by side.</summary>
    private Func<int, int> _commitOf = n => n;
    private void TwoWorkflows() => _commitOf = n => (n + 1) / 2;
    private static DateTimeOffset At(int n) => new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero).AddHours(n);

    /// <summary>A release from before suites were found, whose lines name every scenario and call themselves, and this one.</summary>
    protected virtual string Before => "5.35.2";
    private static readonly string Now = HistoryFormat.SuitesFoundSince.ToString();

    private static HistoryBuildOptions Options(bool newlyFound, bool? partial = null) =>
        new() { Durations = true, Partial = partial, EarlierIds = newlyFound ? [ScenarioStableId.WithNoSuite] : [] };

    private HistoryBuildResult Built(string? suite, int n, string results, string[] names, bool newlyFound, string branch = "main", bool? partial = null, int attempt = 1,
        RequestResponseLog[]? logs = null) =>
        By(HistoryRunBuilder.Build(Features(results, names), logs ?? [], suite, Ci(n, branch, attempt), At(n), Options(newlyFound, partial)));

    /// <summary>What wrote the run: a release from before suites were found, where it has none.</summary>
    private HistoryBuildResult By(HistoryBuildResult built) => built with { Run = built.Run with { Generator = built.Run.Suite is null ? Before : Now } };

    private HistoryLedger Held(int window = 50) => HistoryLedgerReader.Read(Ledger, window).Ledger!;

    /// <summary>Records a run as <c>history record</c> and a run in process do: the line has what a reader of it needs of its bridges and its earlier ids.</summary>
    private void Append(HistoryBuildResult built, bool? partial, string? by, HistoryAliases? aliases = null, params string[] against)
    {
        var line = Held().For(built.Run, built.Roster, aliases).LineOf(built.Run, [built.Run.Stream, .. against], 50, aliases) with { Partial = partial, Generator = by };
        Assert.Equal(HistoryAppendOutcome.Appended, HistoryLedgerWriter.Append(Ledger, built.Roster, line, "test", shapes: built.Shapes).Outcome);
    }

    private void Record(string? suite, int n, string results, string[] names, bool newlyFound = false, string branch = "main", bool partial = false, string? by = null, int attempt = 1,
        HistoryAliases? aliases = null) =>
        Append(Built(suite, n, results, names, newlyFound, branch, partial, attempt), partial, by ?? (suite is null ? Before : Now), aliases);

    /// <summary>What <c>merge=union</c> leaves of a run line that is on both sides of a merge.</summary>
    private void LeftTwice() => File.AppendAllText(Ledger, File.ReadAllLines(Ledger)[^1] + "\n");

    private HistoryVerdicts Read(int n, string results, string[] names, bool newlyFound = true, HistoryQuarantineList? quarantine = null, HistoryAliases? aliases = null,
        string branch = "main", string? against = null, int window = 50, int attempt = 1, string? suite = Suite)
    {
        var (roster, run) = Built(suite, n, results, names, newlyFound, branch, attempt: attempt);
        return HistoryAnalyzer.Analyse(Held(window), roster, run, new HistoryAnalysisOptions { Window = window, MinRuns = 2, Branch = against }, quarantine, aliases);
    }

    private HistoryBuildResult Local(string? suite, int n, string results, string[] names, string folder, bool newlyFound = false) =>
        By(HistoryRunBuilder.Build(Features(results, names), [], suite, null, At(n), Options(newlyFound), HistoryRunBuilder.RunId(null, At(n), folder)));

    private void RecordLocal(string? suite, int n, string results, string[] names, string folder, bool? partial = false, bool newlyFound = false) =>
        Append(Local(suite, n, results, names, folder, newlyFound), partial, suite is null ? Before : Now);

    private HistoryVerdicts ReadLocal(int n, string results, string[] names, string folder, string? suite = Suite, int window = 50, bool newlyFound = true,
        HistoryQuarantineList? quarantine = null, HistoryAliases? aliases = null)
    {
        var (roster, run) = Local(suite, n, results, names, folder, newlyFound);
        return HistoryAnalyzer.Analyse(Held(window), roster, run, new HistoryAnalysisOptions { Window = window, MinRuns = 2 }, quarantine, aliases);
    }

    private static string Unscoped(string name) => ScenarioStableId.Compute(null, "Messages", name);
    private static string[] RunIds(HistoryVerdicts verdicts) => verdicts.Runs.SkipLast(1).Select(run => run.RunId).ToArray();
    private static string Local(int n, string folder) => HistoryRunBuilder.RunId(null, At(n), folder);
    private static readonly string[] Orders = ["Handles the message", "Rejects a bad message", "Stores the order"];
    private static readonly string[] Payments = ["Handles the message", "Retries twice", "Refunds a payment"];

    // ── One project ────────────────────────────────────────────

    [Fact]
    public void The_runs_from_before_are_in_the_lines_their_release_writes()
    {
        Record(null, 1, "FPP", Orders);

        var isSmaller = HistoryVersions.Reads(Before, HistoryFormat.SmallerLinesSince);
        Assert.Equal(isSmaller, File.ReadAllText(Ledger).Contains("{\"t\":\"scenarios\"", StringComparison.Ordinal));
        Assert.Equal(isSmaller ? "" : "---", Assert.Single(Held().Runs(null)).Attempts);
    }

    [Fact]
    public void A_suite_found_since_reads_the_runs_its_project_recorded_without_one()
    {
        Record(null, 1, "PPP", Orders);
        Record(null, 2, "FPP", Orders);
        Record(null, 3, "FPP", Orders);

        var verdicts = Read(4, "FPP", Orders);

        Assert.Equal(3, verdicts.RunsRecorded);
        Assert.False(verdicts.Partial);
        Assert.Contains(HistoryVerdictKind.Failing, verdicts.Scenarios[0].Verdicts);
        Assert.Contains("failing since gh:9002:1", verdicts.Scenarios[0].Evidence, StringComparison.Ordinal);
        Assert.DoesNotContain(verdicts.Scenarios, s => s.Has(HistoryVerdictKind.New));
        Assert.Empty(verdicts.Absent);
    }

    [Fact]
    public void A_suite_that_always_had_a_name_reads_its_own_runs_alone()
    {
        // The same names recorded by another project whose suite was not found: this one says no earlier ids, so there is nothing to bridge.
        Record(null, 1, "FFF", Orders);

        Assert.Equal(0, Read(2, "PPP", Orders, newlyFound: false).RunsRecorded);
        var (roster, run) = Built(Suite, 2, "PPP", Orders, newlyFound: false);
        var ledger = Held();
        Assert.Same(ledger, ledger.For(run, roster));
    }

    [Fact]
    public void A_project_that_had_a_name_before_it_had_a_reference_keeps_both_parts_of_its_history()
    {
        // Named while it referenced nothing, without a suite from its first project reference on, named again by this version.
        Record(Suite, 1, "PPP", Orders, by: Before);
        Record(null, 2, "PPP", Orders);
        Record(null, 3, "FPP", Orders);
        Record(null, 4, "FPP", Orders);

        var verdicts = Read(5, "FPP", Orders);

        Assert.Equal(["gh:9001:1", "gh:9002:1", "gh:9003:1", "gh:9004:1"], RunIds(verdicts));
        Assert.Contains("failing since gh:9003:1", verdicts.Scenarios[0].Evidence, StringComparison.Ordinal);
    }

    [Fact]
    public void Earlier_runs_of_a_project_that_grew_are_whole_runs_still()
    {
        Record(null, 1, "PPP", Orders);
        Record(null, 2, "PPP", Orders);

        var verdicts = Read(3, "PPPPP", [.. Orders, "Cancels the order", "Archives the order"]);

        Assert.All(verdicts.Runs, run => Assert.False(run.Partial));
        Assert.Equal(2, verdicts.Count(HistoryVerdictKind.New));
    }

    [Fact]
    public void A_partial_run_from_before_is_told_from_the_whole_ones_beside_it()
    {
        // Judged again in order, against the suite's own whole run before it wherever that is, a named one included.
        RecordLocal(Suite, 1, "PPP", Orders, "orders");
        RecordLocal(null, 2, "P", Orders[..1], "orders", partial: false);
        RecordLocal(null, 3, "PPP", Orders, "orders", partial: true);

        var verdicts = ReadLocal(4, "PPP", Orders, "orders");

        Assert.Equal([false, true, false, false], verdicts.Runs.Select(run => run.Partial));
        Assert.Equal(3, verdicts.PreviousFullCount);
    }

    [Fact]
    public void A_run_called_partial_against_a_line_that_has_left_the_window_is_whole()
    {
        // The other project had its suite first, so this one's runs, alone on their lines from then on, lacked half of the last whole one.
        for (var n = 1; n <= 4; n++)
            Record(null, n, "PPP", Orders, partial: true);
        Record(null, 5, "P", Orders[..1], partial: true);

        Assert.Equal([false, false, false, false, true, false], Read(6, "PPP", Orders).Runs.Select(run => run.Partial));
    }

    [Fact]
    public void What_was_said_of_a_run_stands_only_where_no_other_project_is_in_the_file()
    {
        // The earlier package held each of these against the last whole run, another project's, further back than a reader looks. The ones that have
        // a test less are smaller than those before them, and stayed partial ones for a window: a gate read them against runs long gone.
        string[] twelve = [.. Enumerable.Range(1, 12).Select(i => $"Handles message {i}")];
        RecordLocal(null, 1, "PPP", Payments, "payments");
        for (var n = 2; n <= 7; n++)
            RecordLocal(null, n, new string('P', n < 5 ? 12 : 11), n < 5 ? twelve : twelve[..11], "orders", partial: true);

        var verdicts = ReadLocal(8, new string('P', 11), twelve[..11], "orders", window: 6);

        Assert.Equal(7, verdicts.Runs.Count);
        Assert.All(verdicts.Runs, run => Assert.False(run.Partial));
        Assert.Equal(11, verdicts.PreviousFullCount);
    }

    [Fact]
    public void A_run_that_lacks_a_test_of_the_projects_own_last_whole_run_stays_partial()
    {
        // As many tests as that run, one of them another: a small project's deleted test. What the recorder said of it was said against this project's.
        string[] replaced = [.. Orders[..2], "Cancels the order"];
        RecordLocal(null, 1, "PPP", Orders, "orders");
        RecordLocal(null, 2, "PPP", replaced, "orders", partial: true);

        Assert.Equal([false, true, true], ReadLocal(3, "PPP", replaced, "orders").Runs.Select(run => run.Partial));
    }

    [Fact]
    public void Two_runs_of_one_test_in_a_row_are_both_partial()
    {
        // The second holds what the first held, and still not what the project holds. Another project's run was in front of them.
        RecordLocal(null, 1, "PPP", Orders, "orders");
        RecordLocal(null, 2, "P", Payments[..1], "payments");
        RecordLocal(null, 3, "P", Orders[..1], "orders");
        RecordLocal(null, 4, "P", Orders[..1], "orders");

        Assert.Equal([false, true, true, false], ReadLocal(5, "PPP", Orders, "orders").Runs.Select(run => run.Partial));
    }

    [Fact]
    public void A_line_a_merge_left_twice_is_one_run_of_either_kind()
    {
        Record(null, 1, "FPP", Orders);
        LeftTwice();
        Record(Suite, 2, "FPP", Orders, newlyFound: true);
        LeftTwice();

        Assert.Equal(["gh:9001:1", "gh:9002:1"], RunIds(Read(3, "FPP", Orders)));
    }

    [Fact]
    public void A_test_a_project_holds_twice_keeps_both_results()
    {
        // Repeated data in a theory: two scenarios of one id, told apart by their order.
        string[] rows = ["Handles the message", "Handles the message", "Stores the order"];
        Record(null, 1, "PFP", rows);

        Assert.Equal(["PP", "FF", "PP"], Read(2, "PFP", rows).Scenarios.Select(s => s.Series));
    }

    [Fact]
    public void The_suites_runs_are_as_many_of_both_kinds_as_the_read_kept()
    {
        for (var n = 1; n <= 3; n++)
            Record(null, n, "PPP", Orders);
        Record(Suite, 4, "PPP", Orders, newlyFound: true);
        var (roster, run) = Built(Suite, 5, "PPP", Orders, newlyFound: true);

        Assert.Equal(["gh:9002:1", "gh:9003:1", "gh:9004:1"], Held(window: 3).For(run, roster).Runs(Suite).Select(r => r.Id));
    }

    [Fact]
    public void A_scenario_quarantined_or_renamed_under_its_old_id_still_is()
    {
        Record(null, 1, "FPP", Orders);
        var quarantine = new HistoryQuarantineList();
        quarantine.Add(Unscoped("Handles the message"), "ticket 123", "me", new DateOnly(2026, 11, 1), null);
        var aliases = new HistoryAliases();
        aliases.Add(Unscoped("Rejects a bad message"), Unscoped("Refuses a bad message"));

        var verdicts = Read(2, "FPP", ["Handles the message", "Refuses a bad message", "Stores the order"], quarantine: quarantine, aliases: aliases);

        Assert.True(verdicts.Scenarios[0].Has(HistoryVerdictKind.Quarantined));
        Assert.Equal(2, verdicts.Scenarios[1].Points.Count);
        Assert.False(verdicts.Partial);
        Assert.Empty(verdicts.Absent);
    }

    [Fact]
    public void A_rename_made_since_reaches_the_runs_from_before()
    {
        // Old id to new id by the run, new id to the renamed one by the alias file.
        Record(null, 1, "PFP", Orders);
        Record(Suite, 2, "PFP", Orders, newlyFound: true);
        string[] renamed = ["Handles the message", "Refuses a bad message", "Stores the order"];
        var aliases = new HistoryAliases();
        aliases.Add(ScenarioStableId.Compute(Suite, "Messages", "Rejects a bad message"), ScenarioStableId.Compute(Suite, "Messages", "Refuses a bad message"));

        var verdicts = Read(3, "PFP", renamed, aliases: aliases);

        Assert.Equal(3, verdicts.Scenarios[1].Points.Count);
        Assert.Contains(HistoryVerdictKind.AlwaysFailing, verdicts.Scenarios[1].Verdicts);
        Assert.False(verdicts.Partial);
        Assert.Empty(verdicts.Absent);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void The_rows_of_a_test_renamed_since_keep_their_results_apart(bool andBack, bool besideAnother)
    {
        // Two scenarios of one id, told apart by their order, as many as this run has of it by the name it has now. Fewer, and one of them could
        // be the other project's in the line.
        string[] rows = ["Handles the message", "Handles the message", "Stores the order"], renamed = ["Takes the message", "Takes the message", "Stores the order"];
        string Id(string name) => ScenarioStableId.Compute(Suite, "Messages", name);
        RecordFolded(1, besideAnother ? [Built(null, 1, "PFP", rows, false), Built(null, 1, "PPP", ["Bills", "Refunds", "Reminds"], false)] : [Built(null, 1, "PFP", rows, false)]);
        Record(Suite, 2, "PFP", rows, newlyFound: true);
        var aliases = new HistoryAliases();
        aliases.Add(Id("Handles the message"), Id("Takes the message"));
        if (andBack) aliases.Add(Id("Takes the message"), Id("Handles the message"));

        Assert.Equal(["PPP", "FFF", "PPP"], Read(3, "PFP", andBack ? rows : renamed, aliases: aliases).Scenarios.Select(s => s.Series));
    }

    [Fact]
    public void A_run_read_back_without_its_ids_takes_them_from_its_own_line()
    {
        Record(null, 1, "PPP", Orders);
        Record(null, 2, "FPP", Orders);
        Record(Suite, 3, "FPP", Orders, newlyFound: true);

        Assert.Equal(["gh:9001:1", "gh:9002:1"], RunIds(Read(3, "FPP", Orders, newlyFound: false)));
    }

    [Fact]
    public void A_re_run_on_the_new_version_is_an_attempt_of_the_run_from_before()
    {
        // A floating package version: attempt 1 of the CI run had no suite, attempt 2 has one. They tested one commit.
        Record(null, 1, "PPP", Orders);
        Record(null, 2, "FPP", Orders);

        var verdicts = Read(2, "FPP", Orders, attempt: 2);

        Assert.Equal(["gh:9001:1"], RunIds(verdicts));
        Assert.Equal(3, verdicts.PreviousFullCount);
        Assert.Contains(HistoryVerdictKind.Broke, verdicts.Scenarios[0].Verdicts);
    }

    [Fact]
    public void A_quiet_branch_is_read_as_far_back_as_a_busy_one()
    {
        // The suite's kept lines are all another branch's by now, the line that says the earlier ids among those let go.
        Record(null, 1, "PPP", Orders);
        Record(null, 2, "FPP", Orders);
        Record(Suite, 3, "FPP", Orders, newlyFound: true);
        for (var n = 4; n < 12; n++)
            Record(Suite, n, "PPP", Orders, newlyFound: true, branch: "busy");

        var verdicts = Read(12, "FPP", Orders, newlyFound: false, window: 5);

        Assert.Equal(["gh:9001:1", "gh:9002:1", "gh:9003:1"], RunIds(verdicts));
        Assert.Contains("failing since gh:9002:1", verdicts.Scenarios[0].Evidence, StringComparison.Ordinal);
    }

    [Fact]
    public void The_window_is_the_newest_of_both_kinds_together()
    {
        for (var n = 1; n <= 4; n++)
            Record(null, n, "PPP", Orders);
        Record(Suite, 5, "PPP", Orders, newlyFound: true);
        Record(Suite, 6, "PPP", Orders, newlyFound: true);

        Assert.Equal(["gh:9004:1", "gh:9005:1", "gh:9006:1"], RunIds(Read(7, "PPP", Orders, window: 3)));
        Assert.Equal(["gh:9005:1", "gh:9006:1"], RunIds(Read(7, "PPP", Orders, window: 2)));
    }

    // ── Several projects ───────────────────────────────────────

    [Fact]
    public void Another_projects_run_that_shares_a_name_is_not_read()
    {
        // What two projects of one repository did to each other: Payments, which never failed, read "fixed" and "flaky".
        Record(null, 1, "FPP", Orders);
        Record(null, 2, "PPP", Payments);

        var verdicts = Read(3, "FPP", Orders);

        Assert.Equal(1, verdicts.RunsRecorded);
        Assert.Contains(HistoryVerdictKind.AlwaysFailing, verdicts.Scenarios[0].Verdicts);
    }

    [Fact]
    public void On_CI_a_small_projects_run_is_not_read_by_a_larger_one_that_has_most_of_its_names()
    {
        // Two of the small one's three tests are the larger one's too, by name. That is most of the line, and little of the project.
        string[] larger = [.. Orders, "Starts", "Survives a restart", "Reads its settings"];
        Record(null, 1, "FFP", ["Handles the message", "Starts", "Retries twice"]);
        Record(null, 2, "PPPPPP", larger);

        Assert.Equal(["gh:9002:1"], RunIds(Read(3, "PPPPPP", larger)));
    }

    [Fact]
    public void A_filtered_run_on_CI_is_told_by_the_whole_one_before_it()
    {
        // The project had its first run after the upgrade. The one test of this run is in the line of another project from before too.
        Record(null, 1, "FPP", Payments);
        Record(Suite, 2, "PPP", Orders, newlyFound: true);

        Assert.Equal(["gh:9002:1"], RunIds(Read(3, "P", Orders[..1])));
    }

    [Fact]
    public void On_CI_a_re_run_of_the_jobs_that_failed_is_read_though_it_holds_few_tests()
    {
        // The test passed when its job was run again. Without that line it reads as failing since the run before, and its break passes the gate.
        Record(null, 1, "FPP", Orders);
        Record(null, 1, "P", Orders[..1], partial: true, attempt: 2);

        var verdicts = Read(2, "FPP", Orders);

        Assert.Equal(["gh:9001:1", "gh:9001:2"], RunIds(verdicts));
        Assert.True(verdicts.Scenarios[0].Has(HistoryVerdictKind.Broke));
        Assert.False(verdicts.Scenarios[0].Has(HistoryVerdictKind.Failing));
        Assert.Equal([false, true, false], verdicts.Runs.Select(run => run.Partial));
    }

    [Fact]
    public void On_CI_a_projects_first_runs_are_read_however_much_it_has_grown_since()
    {
        for (var n = 1; n <= 3; n++)
            Record(null, n, n == 1 ? "P" : "F", Orders[..1]);
        string[] seven = [.. Orders, "Survives a restart", "Reads its settings", "Writes its log", "Stops in time"];

        Assert.Contains("failing since gh:9002:1", Read(4, "FPPPPPP", seven).Scenarios[0].Evidence, StringComparison.Ordinal);
    }

    [Fact]
    public void On_CI_a_run_of_a_few_tests_another_project_has_too_is_not_this_ones()
    {
        // A smoke project in a workflow of its own, whose one test has the name of one of this project's. Read as this one's, its failures
        // made a test that had never failed a flaky one, and the first real break of a flaky test does not trip the gate. Its own first run on
        // the new version says that the line can be its.
        for (var n = 1; n <= 7; n++)
            if (n % 2 == 1) Record(null, n, "PPP", Orders);
            else Record(null, n, n % 4 == 0 ? "F" : "P", Orders[..1]);
        Record("Smoke.Tests", 8, "P", Orders[..1], newlyFound: true);

        var verdicts = Read(9, "FPP", Orders);

        Assert.Equal(["gh:9001:1", "gh:9003:1", "gh:9005:1", "gh:9007:1"], RunIds(verdicts));
        Assert.Equal([HistoryVerdictKind.Broke], verdicts.Scenarios[0].Verdicts);
    }

    [Fact]
    public void A_line_that_holds_no_test_is_nobodys_run()
    {
        // Every test of another project filtered out: three such lines ended this project's cold start.
        Record(null, 1, "PPP", Orders);
        for (var n = 2; n <= 4; n++)
            Record(null, n, "", []);

        Assert.Equal(["gh:9001:1"], RunIds(Read(5, "PPP", Orders)));
    }

    /// <summary>What <c>history record</c> adds for one CI run of several projects, each on so many legs of a matrix.</summary>
    private void RecordLegs(int n, int legs, bool upgraded, params (string Suite, string Results, string[] Names)[] projects)
    {
        var fragments = Enumerable.Range(0, legs).SelectMany(_ => projects).Select(p => Built(upgraded ? p.Suite : null, n, p.Results, p.Names, newlyFound: upgraded))
            .Select(built => new HistoryFragment(HistoryFormat.Version, built.Roster, built.Run)).ToList();
        foreach (var folded in HistoryFold.Fold(fragments))
        {
            var line = (File.Exists(Ledger) ? Held().For(folded.Run, folded.Roster).LineOf(folded.Run, [folded.Run.Stream], 50, null) : folded.Run) with { Partial = false };
            Assert.Equal(HistoryAppendOutcome.Appended, HistoryLedgerWriter.Append(Ledger, folded.Roster, line, "test").Outcome);
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void A_matrix_of_several_projects_keeps_its_past_once_its_run_is_recorded(int legs)
    {
        // A recorded run holds a test once for each leg. Counted so, a project of three legs was three times its size, and no run from before
        // held half of it: a gate behind the record step went red over a failure the ledger had known for three runs.
        string[] four = [.. Orders, "Cancels the order"];
        for (var n = 1; n <= 5; n++)
            RecordLegs(n, legs, upgraded: n == 5, (Suite, n == 1 ? "PPPP" : "FPPP", four), ("Payments.Tests", "PPP", ["Retries twice", "Refunds a payment", "Charges a card"]));

        foreach (var run in new[] { 5, 6 })
        {
            var verdicts = Read(run, "FPPP", four);

            Assert.Equal(["gh:9001:1", "gh:9002:1", "gh:9003:1", "gh:9004:1", .. run == 6 ? ["gh:9005:1"] : Array.Empty<string>()], RunIds(verdicts));
            Assert.Contains("failing since gh:9002:1", verdicts.Scenarios[0].Evidence, StringComparison.Ordinal);
        }
    }

    // ── A run that still has no suite ──────────────────────────

    private static readonly string[] Ingested = ["Opens the shop", "Pays in the shop", "Leaves the shop"];

    /// <summary>One CI run of a project and of an ingest that names no suite, as <c>history record</c> adds it: one line of both, while neither has one.</summary>
    private void RecordBoth(int n, string orders, bool upgraded, string[]? ingested = null, bool ingestIsPartial = false, string[]? has = null)
    {
        ingested ??= Ingested;
        var project = Built(upgraded ? Suite : null, n, orders, has ?? Orders, newlyFound: upgraded);
        var ingest = Built(null, n, new string('P', ingested.Length), ingested, newlyFound: false);
        foreach (var folded in HistoryFold.Fold([new HistoryFragment(HistoryFormat.Version, project.Roster, project.Run), new HistoryFragment(HistoryFormat.Version, ingest.Roster, ingest.Run with { Generator = Now })]))
            Append(new HistoryBuildResult(folded.Roster, folded.Run, folded.Shapes), folded.Run.Suite is null && ingestIsPartial, folded.Run.Generator);
    }

    [Fact]
    public void A_run_that_still_has_no_suite_is_whole_once_the_project_beside_it_has_its_own()
    {
        // The ingest's run, alone now, lacked half of the last whole one: for a window of runs it read as a partial one, and the test that failed
        // in the project as one that fails outside it.
        for (var n = 1; n <= 3; n++)
            RecordBoth(n, n == 3 ? "FPP" : "PPP", upgraded: false);
        RecordBoth(4, "FPP", upgraded: true);

        var verdicts = Read(5, "PFP", Ingested, newlyFound: false, suite: null);

        Assert.False(verdicts.Partial);
        Assert.Equal(3, verdicts.PreviousFullCount);
        Assert.Empty(verdicts.Absent);
        Assert.Empty(verdicts.FailingOutside);
        Assert.Equal(["gh:9001:1", "gh:9002:1", "gh:9003:1", "gh:9004:1"], RunIds(verdicts));
        Assert.Equal(["PPPPP", "PPPPF", "PPPPP"], verdicts.Scenarios.Select(s => s.Series));
        Assert.All(verdicts.Runs, run => Assert.False(run.Partial));
    }

    [Fact]
    public void A_run_without_a_suite_that_was_judged_against_a_line_of_several_is_judged_again()
    {
        // The project's first line on the new version says whose the other tests of the run before were, and `record` can add the ingest's first.
        RecordBoth(1, "PPP", upgraded: false);
        RecordBoth(2, "PPP", upgraded: true, ingestIsPartial: true);

        Assert.Equal([false, false, false], Read(3, "PPP", Ingested, newlyFound: false, suite: null).Runs.Select(run => run.Partial));
        // Nor is it one where that line has left the window, and only what was judged against it is read.
        Assert.Equal([false, false], Read(3, "PPP", Ingested, newlyFound: false, suite: null, window: 1).Runs.Select(run => run.Partial));
    }

    [Fact]
    public void A_run_that_still_has_no_suite_is_whole_beside_a_project_that_deleted_tests_with_its_upgrade()
    {
        // A suite says the ids of the tests it has. Those it deleted in the commit of the upgrade were nobody's, so the ingest's, for a window of runs.
        for (var n = 1; n <= 3; n++)
            RecordBoth(n, "PPP", upgraded: false);
        void IsWhole(int n)
        {
            var verdicts = Read(n, "PPP", Ingested, newlyFound: false, suite: null);
            Assert.All(verdicts.Runs, run => Assert.False(run.Partial));
            Assert.Equal((3, 0), (verdicts.PreviousFullCount, verdicts.Absent.Count));
        }
        RecordBoth(4, "PP", upgraded: true, has: Orders[..2], ingestIsPartial: true);
        IsWhole(5);
        RecordBoth(5, "PP", upgraded: true, has: Orders[..2]);
        IsWhole(6);
        // One that runs a part of its tests is a partial one still, and by its own: a line it is alone on says what it has.
        Assert.True(Read(6, "P", Ingested[..1], newlyFound: false, suite: null).Partial);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_run_that_still_has_no_suite_is_not_of_a_project_that_has_most_of_its_tests_too(bool all)
    {
        // What a template puts into each service, with a test of its own or without. A suite that had most of a run's tests was taken for the run's
        // own project, found on another branch, and nothing of that suite's was left out of the lines from before.
        string[] template = ["Responds", "Serves the docs", "Checks its health"], smoke = all ? template : [.. template, "Smokes"];
        string[] orders = [.. Enumerable.Range(1, 10).Select(i => $"Handles message {i}"), .. template];
        for (var n = 1; n <= 3; n++)
            RecordFolded(n, Built(null, n, "F" + new string('P', 12), orders, false), Built(null, n, new string('P', smoke.Length), smoke, false));
        Record(Suite, 4, "F" + new string('P', 12), orders, newlyFound: true);

        // In the run of CI in which that suite was found, and in the next: there the line of this one says that it was partial, as an earlier Kronikol judged it.
        HistoryVerdicts Alone(int run) => Read(run, new string('P', smoke.Length), smoke, newlyFound: false, suite: null);
        var first = Alone(4);
        Record(null, 4, new string('P', smoke.Length), smoke, partial: true);
        var second = Alone(5);

        Assert.All(first.Runs.Concat(second.Runs), run => Assert.False(run.Partial));
        Assert.Equal((3, 4), (first.RunsRecorded, second.RunsRecorded));
        Assert.Empty(first.FailingOutside.Concat(second.FailingOutside));
        Assert.Empty(second.Absent);
    }

    [Fact]
    public void A_run_that_still_has_no_suite_is_not_of_a_project_in_another_workflow_that_has_most_of_its_tests()
    {
        // Three tests of four, and never in one run of CI. Each run of this one was partial beside the other's in front of it.
        TwoWorkflows();
        string[] template = ["Responds", "Serves the docs", "Checks its health"], smoke = [.. template, "Smokes"], orders = [.. Enumerable.Range(1, 10).Select(i => $"Handles message {i}"), .. template];
        for (var n = 1; n <= 4; n++)
            Record(null, n, new string('P', n % 2 == 1 ? 13 : 4), n % 2 == 1 ? orders : smoke, partial: n % 2 == 0);
        Record(Suite, 5, new string('P', 13), orders, newlyFound: true);

        var verdicts = Read(6, "PPPP", smoke, newlyFound: false, suite: null);

        Assert.Equal((false, 4), (verdicts.Partial, verdicts.PreviousFullCount));
    }

    [Fact]
    public void A_run_that_still_has_no_suite_is_whole_after_a_prune()
    {
        // What said which tests were the other project's was its first line, and that went before the lines it was needed for.
        for (var n = 1; n <= 3; n++)
            RecordBoth(n, "FPP", upgraded: false);
        for (var n = 4; n <= 8; n++)
            Record(Suite, n, "FPP", Orders, newlyFound: true);

        HistoryLedgerWriter.Prune(Ledger, 3, "test");
        var verdicts = Read(9, "PPP", Ingested, newlyFound: false, suite: null);

        Assert.Equal((false, 3), (verdicts.Partial, verdicts.PreviousFullCount));
        Assert.Empty(verdicts.FailingOutside);
    }

    [Fact]
    public void A_run_that_still_has_no_suite_does_not_read_the_runs_of_a_project_that_has_its_own()
    {
        RecordLocal(null, 1, "PPP", Ingested, "shop");
        RecordLocal(null, 2, "FFF", Orders, "orders");
        // Until that project has run on the new version nothing says whose they are.
        Assert.Equal([Local(1, "shop"), Local(2, "orders")], RunIds(ReadLocal(4, "PPP", Ingested, "shop", suite: null, newlyFound: false)));

        RecordLocal(Suite, 3, "FFF", Orders, "orders", newlyFound: true);

        Assert.Equal([Local(1, "shop")], RunIds(ReadLocal(4, "PPP", Ingested, "shop", suite: null, newlyFound: false)));
    }

    [Fact]
    public void A_test_both_have_is_read_as_it_was_by_the_one_without_a_suite()
    {
        string[] shared = [Orders[0], .. Ingested];
        for (var n = 1; n <= 2; n++)
            RecordBoth(n, "PPP", upgraded: false, shared);
        RecordBoth(3, "PPP", upgraded: true, shared);

        var verdicts = Read(4, "FPPP", shared, newlyFound: false, suite: null);

        Assert.Equal(["PPPF", "PPPP", "PPPP", "PPPP"], verdicts.Scenarios.Select(s => s.Series));
        Assert.Equal([HistoryVerdictKind.Broke], verdicts.Scenarios[0].Verdicts);
        Assert.Empty(verdicts.Absent.Where(a => Orders[1..].Contains(a.Name)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_test_both_had_that_the_one_without_a_suite_renamed_keeps_its_past_there(bool hasRunSince)
    {
        string[] shared = [Orders[0], .. Ingested], renamed = ["Takes the message", .. Ingested];
        for (var n = 1; n <= 2; n++)
            RecordBoth(n, "PPP", upgraded: false, shared);
        if (hasRunSince) RecordBoth(3, "PPP", upgraded: true, renamed);
        else Record(Suite, 3, "PPP", Orders, newlyFound: true);

        var verdicts = Read(4, "FPPP", renamed, newlyFound: false, suite: null, aliases: Renamed(Orders[0], "Takes the message"));

        Assert.Equal(hasRunSince ? "PPPF" : "PPF", verdicts.Scenarios[0].Series);
        Assert.Equal([HistoryVerdictKind.Broke], verdicts.Scenarios[0].Verdicts);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_test_this_run_leaves_out_is_read_on_a_line_of_several_by_what_a_line_of_its_own_says(bool isRenamed)
    {
        // One test of the ingest is run, and another failed when it last ran, beside a project that has its own suite since. That the test is the ingest's says
        // the line it was alone on, on another branch, perhaps under the name it has been given there.
        string[] alone = isRenamed ? [Ingested[0], "Pays at the till", Ingested[2]] : Ingested;
        Record(null, 1, "PPP", alone, branch: "till");
        RecordFolded(2, Built(null, 2, "PPP", Orders, false), Built(null, 2, "PFP", Ingested, false));
        Record(Suite, 3, "PPP", Orders, newlyFound: true);

        var verdicts = Read(4, "P", Ingested[..1], newlyFound: false, suite: null, aliases: isRenamed ? Renamed(Ingested[1], "Pays at the till") : null);

        Assert.Equal((true, 3), (verdicts.Partial, verdicts.PreviousFullCount));
        Assert.Equal([(Ingested[1], "gh:9002:1")], verdicts.FailingOutside.Select(test => (test.Name, test.RunId)));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public void A_project_on_the_earlier_package_reads_what_it_did(int tests)
    {
        // Its suite was found on another branch, or before the upgrade was taken back, so its tests are a suite's by now: its own.
        Record(null, 1, "PPP", Orders);
        Record(null, 2, "FPF", Orders);
        Record(Suite, 3, "FPF", Orders, newlyFound: true);

        var verdicts = Read(4, "FPF"[..tests], Orders[..tests], newlyFound: false, suite: null);

        Assert.Equal(["gh:9001:1", "gh:9002:1"], RunIds(verdicts));
        Assert.Equal(tests == 1, verdicts.Partial);
        Assert.Equal(3, verdicts.PreviousFullCount);
        Assert.Contains("failing since gh:9002:1", verdicts.Scenarios[0].Evidence, StringComparison.Ordinal);
        Assert.Equal(tests == 1 ? ["Stores the order"] : Array.Empty<string>(), verdicts.FailingOutside.Select(o => o.Name));
    }

    [Fact]
    public void A_ledger_no_suite_was_found_for_is_read_as_it_is()
    {
        Record(null, 1, "PPP", Orders);
        Record("Payments.Tests", 2, "PPP", Payments);
        var (roster, run) = Built(null, 3, "PPP", Ingested, newlyFound: false);
        var ledger = Held();

        Assert.Same(ledger, ledger.For(run, roster));
    }

    // ── Copies of a test on one line ───────────────────────────

    /// <summary>What <c>history record</c> adds for one CI run, the reports of each shard in a folder behind the one before it: a line for each suite, or one for all that have none.</summary>
    private void RecordFolded(int n, params HistoryBuildResult[] shards)
    {
        foreach (var folded in HistoryFold.Fold(shards.Select((shard, i) => new HistoryFragment(HistoryFormat.Version, shard.Roster, shard.Run, shard.Shapes) { Place = $"run{n}/shard{i}" })))
        {
            var line = File.Exists(Ledger) ? Held().For(folded.Run, folded.Roster).LineOf(folded.Run, [folded.Run.Stream], 50, null) : folded.Run;
            Assert.Equal(HistoryAppendOutcome.Appended, HistoryLedgerWriter.Append(Ledger, folded.Roster, line with { Partial = false }, "test", shapes: folded.Shapes).Outcome);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_project_on_two_frameworks_reads_its_legs_as_it_would_have_under_a_name(bool upgradedBefore)
    {
        // A line holds each test once a leg, and a leg's own run once. Taken for another project's test of the name, whatever the legs did not agree
        // on was unknown, which is just the runs that failed, and no line said how long a test took or what it called.
        HistoryBuildResult Leg(int n, string results, bool upgraded) => Built(upgraded ? Suite : null, n, results, Orders, newlyFound: upgraded);
        for (var n = 1; n <= 4; n++)
            RecordFolded(n, Leg(n, n == 1 ? "PPP" : "FPP", false), Leg(n, "PPP", false));
        if (upgradedBefore) RecordFolded(5, Leg(5, "FPP", true), Leg(5, "PPP", true));

        var verdicts = Read(6, "FPP", Orders);

        Assert.Equal(upgradedBefore ? "PFFFFF" : "PFFFF", verdicts.Scenarios[0].Series);
        Assert.Contains("failing since gh:9002:1", verdicts.Scenarios[0].Evidence, StringComparison.Ordinal);
        Assert.Equal(100, verdicts.Scenarios[1].Points[0].DurationMs);
    }

    [Fact]
    public void The_legs_of_a_job_are_told_by_how_often_nearly_every_test_is_there()
    {
        // Two projects, each on two frameworks, and one test on one of those alone. Nothing says yet what the other project has.
        string[] twelve = [.. Enumerable.Range(1, 12).Select(i => $"Handles message {i}")], others = ["Bills", "Refunds", "Reminds"];
        for (var n = 1; n <= 3; n++)
            RecordFolded(n, Built(null, n, (n == 1 ? "P" : "F") + new string('P', 11), twelve, false), Built(null, n, new string('P', 11), twelve[..11], false),
                Built(null, n, "PPP", others, false), Built(null, n, "PPP", others, false));

        var verdicts = Read(4, "F" + new string('P', 11), twelve);

        Assert.Equal(["PFFF", .. Enumerable.Repeat("PPPP", 11)], verdicts.Scenarios.Select(s => s.Series));
        Assert.Contains("failing since gh:9002:1", verdicts.Scenarios[0].Evidence, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_row_taken_away_leaves_the_others_of_its_name_their_past(bool besideAnother)
    {
        // Three rows that print alike, and two of them now. Beside another project that is known once that one has run on this version and says
        // that the name was none of its.
        string[] rows = [.. Orders, "Price (order: Order)", "Price (order: Order)", "Price (order: Order)"];
        for (var n = 1; n <= 3; n++)
            RecordFolded(n, besideAnother ? [Built(null, n, n == 1 ? "PPPPPP" : "PPPPFP", rows, false), Built(null, n, "PPP", ["Bills", "Refunds", "Reminds"], false)] : [Built(null, n, n == 1 ? "PPPPPP" : "PPPPFP", rows, false)]);
        if (besideAnother) Record("Billing.Tests", 4, "PPP", ["Bills", "Refunds", "Reminds"], newlyFound: true);

        var verdicts = Read(5, "PPPPF", rows[..5]);

        Assert.Equal(["PPPP", "PFFF"], verdicts.Scenarios.Skip(3).Select(s => s.Series));
    }

    [Fact]
    public void A_leg_that_runs_fewer_tests_is_a_leg_still()
    {
        // Seven of eleven tests on both, and one deleted with the upgrade, which is nobody's then. What the legs did not agree on was unknown, and a flaky
        // test read as a broken one for as long as a line from before was in the window. No other project ever wrote to the ledger.
        string[] names = [.. Enumerable.Range(1, 12).Select(i => $"Handles message {i}")];
        for (var n = 1; n <= 4; n++)
            RecordFolded(n, Built(null, n, (n % 2 == 0 ? "F" : "P") + new string('P', 11), names, false), Built(null, n, "PPPPPPP", names[..7], false));

        var flaky = Read(5, "F" + new string('P', 10), names[..11]).Scenarios[0];

        Assert.Equal("PFPFF", flaky.Series);
        Assert.Contains(HistoryVerdictKind.Flaky, flaky.Verdicts);
    }

    [Fact]
    public void A_line_of_one_project_is_its_own_whichever_of_its_tests_another_has_too()
    {
        // Each has a workflow of its own. The other one says that it had three of these tests, one of which this project deleted with its upgrade: so it had been
        // on the line, by one test, and the two they still share were neither's. None of the other nine it had is there.
        TwoWorkflows();
        string[] shared = ["Handles the message", "Retries the message", "Logs the message"];
        string[] orders = [.. Enumerable.Range(1, 9).Select(i => $"Order {i}"), .. shared], payments = [.. shared, .. Enumerable.Range(1, 6).Select(i => $"Payment {i}")];
        for (var n = 1; n <= 6; n++)
            Record(null, n, n % 2 == 1 ? new string('P', 12) : (n > 2 ? "F" : "P") + new string('P', 8), n % 2 == 1 ? orders : payments);
        Record(Suite, 7, new string('P', 12), orders, newlyFound: true);

        var verdicts = Read(8, "F" + new string('P', 7), [.. shared[..2], .. payments[3..]], suite: "Payments.Tests");

        Assert.Equal(["gh:9002:1", "gh:9004:1", "gh:9006:1"], RunIds(verdicts));
        Assert.Equal("PFFF", verdicts.Scenarios[0].Series);
        Assert.Contains("failing since gh:9004:1", verdicts.Scenarios[0].Evidence, StringComparison.Ordinal);
    }

    [Fact]
    public void A_small_project_in_a_workflow_of_its_own_reads_its_runs_though_a_larger_one_has_its_tests()
    {
        // The larger one's own runs say that it had both tests, and none of its others is on these lines.
        TwoWorkflows();
        string[] smoke = ["Responds", "Serves the docs"], orders = [.. Orders, .. smoke];
        for (var n = 1; n <= 6; n++)
            Record(null, n, n % 2 == 1 ? "PPPPP" : n > 2 ? "FP" : "PP", n % 2 == 1 ? orders : smoke);
        Record(Suite, 7, "PPPPP", orders, newlyFound: true);

        var known = Read(8, "FP", smoke, suite: "A.Smoke.Tests");
        Assert.Equal(["gh:9002:1", "gh:9004:1", "gh:9006:1"], RunIds(known));
        Assert.Contains("failing since gh:9004:1", known.Scenarios[0].Evidence, StringComparison.Ordinal);

        Record("A.Smoke.Tests", 8, "FP", smoke, newlyFound: true);
        Assert.Equal(["gh:9001:1", "gh:9003:1", "gh:9005:1", "gh:9007:1"], RunIds(Read(9, "PPPFP", orders)));
    }

    [Fact]
    public void Two_tests_of_three_that_are_there_twice_are_no_second_leg()
    {
        // Both projects have them, from one template, and nothing says so yet.
        string[] template = ["Responds", "Serves the docs"], orders = [.. template, "Orders"], returns = [.. template, "Returns"];
        for (var n = 1; n <= 3; n++)
            RecordFolded(n, Built(null, n, n == 1 ? "PPP" : "FPP", orders, false), Built(null, n, "PPP", returns, false));

        Assert.Equal(["P??F", "PPPP", "PPPP"], Read(4, "FPP", orders).Scenarios.Select(s => s.Series));
    }

    [Fact]
    public void A_project_that_ran_on_the_same_commit_has_no_part_in_the_run_of_another_workflow()
    {
        // Three tests of five have the names of three of the other project's, and that one has not run on the new version yet: its runs held most of this
        // project's tests, and were read as its own.
        TwoWorkflows();
        string[] template = ["Responds", "Serves the docs", "Checks its health"], orders = [.. template, "Orders", "Cancels"], returns = [.. template, "Returns", "Refunds", "Reminds"];
        for (var n = 1; n <= 6; n++)
            Record(null, n, n % 2 == 1 ? "PPPPP" : "FPPPPP", n % 2 == 1 ? orders : returns);

        var verdicts = Read(7, "FPPPP", orders);

        Assert.Equal(["gh:9001:1", "gh:9003:1", "gh:9005:1"], RunIds(verdicts));
        Assert.Equal([HistoryVerdictKind.Broke], verdicts.Scenarios[0].Verdicts);
        Assert.Equal(["gh:9002:1", "gh:9004:1", "gh:9006:1"], RunIds(Read(8, "FPPPPP", returns, suite: "Returns.Tests")));
    }

    [Fact]
    public void A_run_without_a_suite_of_a_commit_the_suite_ran_on_is_another_projects()
    {
        // Each has a workflow of its own, and Returns is upgraded first. What has no suite on its commits from then on is Orders', which has three of its four tests by name,
        // and fails one of them all along: a break of Returns' own passed for that.
        TwoWorkflows();
        string[] template = ["Responds", "Serves the docs", "Checks its health"], returns = [.. template, "Returns an order"], orders = [.. template, .. Orders];
        for (var n = 1; n <= 8; n++)
            Record(n % 2 == 1 && n >= 5 ? "Returns.Tests" : null, n, n % 2 == 1 ? "PPPP" : "FPPPPP", n % 2 == 1 ? returns : orders, newlyFound: n % 2 == 1 && n >= 5);

        var broke = Read(9, "FPPP", returns, suite: "Returns.Tests");

        Assert.Equal(["gh:9001:1", "gh:9003:1", "gh:9005:1", "gh:9007:1"], RunIds(broke));
        Assert.Equal([HistoryVerdictKind.Broke], broke.Scenarios[0].Verdicts);
        // Nor is the one of the commit it is upgraded with, which is recorded a minute before.
        Record(null, 10, "FPPPPP", orders);
        Assert.Equal(["gh:9001:1", "gh:9003:1", "gh:9005:1", "gh:9007:1"], RunIds(Read(9, "FPPP", returns, suite: "Returns.Tests")));
    }

    [Fact]
    public void A_projects_own_runs_of_the_commit_it_got_its_suite_on_are_still_its_own()
    {
        // One commit, run every night, on a package whose version floats.
        _commitOf = _ => 1;
        for (var n = 1; n <= 3; n++)
            Record(null, n, n == 1 ? "PPP" : "FPP", Orders);
        Record(Suite, 4, "FPP", Orders, newlyFound: true);

        var verdicts = Read(5, "FPP", Orders);

        Assert.Equal(["gh:9001:1", "gh:9002:1", "gh:9003:1", "gh:9004:1"], RunIds(verdicts));
        Assert.Contains("failing since gh:9002:1", verdicts.Scenarios[0].Evidence, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_small_project_whose_every_test_a_larger_one_has_is_known_by_the_runs_that_hold_just_its_own(bool onOneCommit)
    {
        // In a workflow of its own, beside the larger one's or on other commits, and upgraded a commit after it. It passed for one copied from the other since: its known failure was a
        // new one, and its runs were read as the larger one's.
        if (onOneCommit) TwoWorkflows();
        string[] smoke = ["Responds", "Serves the docs"], orders = [.. Enumerable.Range(1, 10).Select(i => $"Handles message {i}"), .. smoke];
        for (var n = 1; n <= 6; n++)
            Record(n == 6 ? Suite : null, n, n % 2 == 0 ? new string('P', 12) : n == 1 ? "PP" : "FP", n % 2 == 0 ? orders : smoke, newlyFound: n == 6);

        var known = Read(7, "FP", smoke, suite: "A.Smoke.Tests");
        Assert.Equal(["gh:9001:1", "gh:9003:1", "gh:9005:1"], RunIds(known));
        Assert.Contains("failing since gh:9003:1", known.Scenarios[0].Evidence, StringComparison.Ordinal);

        Record("A.Smoke.Tests", 7, "FP", smoke, newlyFound: true);
        Assert.Equal(["gh:9002:1", "gh:9004:1", "gh:9006:1"], RunIds(Read(8, new string('P', 12), orders)));
    }

    [Fact]
    public void One_run_of_a_few_tests_does_not_make_a_project_copied_since_one_that_was_there()
    {
        // Somebody ran two of Orders' tests by themselves, once. The project made later has just those two, by name.
        string[] smoke = ["Responds", "Serves the docs"], orders = [.. Orders, .. smoke];
        for (var n = 1; n <= 4; n++)
            Record(n == 4 ? Suite : null, n, n == 2 ? "FP" : "PPPPP", n == 2 ? smoke : orders, newlyFound: n == 4, partial: n == 2);
        Record("A.Smoke.Tests", 5, "PP", smoke, newlyFound: true);

        Assert.Null(Held().LatestRun("A.Smoke.Tests")!.Aliases);
        Assert.Equal(4, Read(6, "PPPPP", orders).RunsRecorded);
    }

    [Fact]
    public void A_small_project_of_a_job_of_three_is_known_once_the_third_has_said_what_was_its()
    {
        // The larger one of the same names was upgraded first, so it has a line of its own beside the one without a suite, which holds the small one's tests still. That those are not the
        // third project's is known once that one has run on this version too.
        string[] smoke = ["Responds", "Serves the docs"], orders = [.. Orders, .. smoke], billing = ["Bills", "Refunds", "Reminds"];
        for (var n = 1; n <= 4; n++)
            RecordFolded(n, Built(null, n, n == 1 ? "PP" : "FP", smoke, false), Built(n == 4 ? Suite : null, n, "PPPPP", orders, newlyFound: n == 4), Built(null, n, "PPP", billing, false));
        RecordFolded(5, Built(Suite, 5, "PPPPP", orders, newlyFound: true), Built("Billing.Tests", 5, "PPP", billing, newlyFound: true));

        var known = Read(5, "FP", smoke, suite: "A.Smoke.Tests");

        Assert.Equal("P??FF", known.Scenarios[0].Series);
        Assert.Contains("failing since gh:9004:1", known.Scenarios[0].Evidence, StringComparison.Ordinal);
    }

    [Fact]
    public void A_suite_has_no_claim_to_a_line_of_a_run_it_has_a_line_of()
    {
        // Three of Orders' four tests have the names of all of the other's, so of a line with just those three it could be either's, but not where Orders ran beside it under its name.
        string[] template = ["Responds", "Serves the docs", "Checks its health"], orders = [.. template, "Orders"];
        for (var n = 1; n <= 5; n++)
            RecordFolded(n, Built(n >= 4 ? Suite : null, n, "PPPP", orders, newlyFound: n >= 4), Built(null, n, n < 4 ? "PPP" : "FPP", template, false));
        Record("Health.Tests", 6, "FPP", template, newlyFound: true);

        var known = Read(7, "FPP", template, suite: "Health.Tests");

        Assert.Equal("PPPFFFF", known.Scenarios[0].Series);
        Assert.Contains("failing since gh:9004:1", known.Scenarios[0].Evidence, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(6)]
    [InlineData(4)]
    public void A_larger_project_has_no_claim_to_the_run_of_a_small_one_beside_its_own(int upgradedAt)
    {
        // Four of Orders' six tests have the names of all of the other's. Each commit has a run of either, so the one that holds just the four is none of Orders', whether that one has its
        // name yet or not.
        TwoWorkflows();
        string[] health = ["Responds", "Serves the docs", "Checks its health", "Says its version"], orders = [.. health, "Orders", "Cancels"];
        for (var n = 1; n <= 6; n++)
            Record(n % 2 == 0 && n >= upgradedAt ? Suite : n == 5 ? "Health.Tests" : null, n, n % 2 == 0 ? "PPPPPP" : n == 1 ? "PPPP" : "FPPP", n % 2 == 0 ? orders : health,
                newlyFound: n % 2 == 0 && n >= upgradedAt || n == 5);

        var known = Read(7, "FPPP", health, suite: "Health.Tests");

        Assert.Equal(["gh:9001:1", "gh:9003:1", "gh:9005:1"], RunIds(known));
        Assert.Contains("failing since gh:9003:1", known.Scenarios[0].Evidence, StringComparison.Ordinal);
        Assert.Equal(["gh:9002:1", "gh:9004:1", "gh:9006:1"], RunIds(Read(8, "PPPPPP", orders)));
    }

    [Fact]
    public void A_line_that_holds_a_projects_tests_twice_is_not_both_its_own_because_another_ran_elsewhere()
    {
        // Three projects of one template in a job. Orders has its name first and a line of its own from then on. The other two are twice on the line that is left, and one of them, which fails,
        // is never upgraded: nobody says that it is there.
        string[] template = ["Responds", "Serves the docs", "Checks its health"], orders = [.. template, "Orders"];
        for (var n = 1; n <= 6; n++)
            RecordFolded(n, Built(n >= 4 ? Suite : null, n, "PPPP", orders, newlyFound: n >= 4), Built(n == 6 ? "Health.Tests" : null, n, "PPP", template, newlyFound: n == 6), Built(null, n, "FPP", template, false));

        Assert.Equal("?????PP", Read(7, "PPP", template, suite: "Health.Tests").Scenarios[0].Series);
    }

    [Fact]
    public void A_run_of_a_commit_that_holds_just_what_another_suite_had_may_still_be_that_ones()
    {
        // One commit, run every night on a package whose version floats: Orders' run from the night before the upgrade has no suite, and its run of the night after has one. The project copied
        // from it since has the same tests, and was not there.
        _commitOf = n => n < 3 ? 1 : n;
        Record(null, 1, "FPP", Orders);
        Record(Suite, 2, "FPP", Orders, newlyFound: true);
        Record(SqlServer, 3, "PPP", Orders, newlyFound: true);

        Assert.Null(Held().LatestRun(SqlServer)!.Aliases);
        Assert.Equal(["gh:9003:1"], RunIds(Read(4, "PPP", Orders, suite: SqlServer)));
        Assert.Equal(["gh:9001:1", "gh:9002:1"], RunIds(Read(5, "FPP", Orders)));
    }

    [Fact]
    public void A_ledger_with_another_projects_runs_on_the_suites_own_commits_needs_a_suite_named()
    {
        // The other one has a workflow of its own and no suite yet, and none but tests whose names this project has too.
        TwoWorkflows();
        for (var n = 1; n <= 6; n++)
            Record(n % 2 == 1 && n >= 3 ? Suite : null, n, n % 2 == 1 ? "PPP" : "F", n % 2 == 1 ? Orders : Orders[..1], newlyFound: n % 2 == 1 && n >= 3, partial: n % 2 == 0);

        Assert.Equal(2, Ask().Exit);
        Assert.Equal(["gh:9001:1", "gh:9002:1", "gh:9003:1", "gh:9005:1"], RunIds(Read(7, "PPP", Orders)));
    }

    [Theory]
    [InlineData("run-1", "run-2", 0)]
    [InlineData("gh:9001:1", "gh:9001:2", 1)]
    public void Two_runs_of_one_commit_are_told_apart_by_their_ids_whoever_gave_them(string one, string other, int read)
    {
        // On a CI whose runs the host names, all of them passed for one. A second attempt is the same run, which is no run beside it.
        string[] template = ["Responds", "Serves the docs"], returns = [.. template, "Returns an order"], orders = [.. template, "Orders", "Cancels"];
        void Ran(string id, string[] names, string results)
        {
            var built = By(HistoryRunBuilder.Build(Features(results, names), [], null, Ci(1), At(1), Options(newlyFound: false), id));
            Assert.Equal(HistoryAppendOutcome.Appended, HistoryLedgerWriter.Append(Ledger, built.Roster, built.Run with { Id = id }, "test").Outcome);
        }
        Ran(one, returns, "PPP");
        Ran(other, orders, "FPPP");

        Assert.Equal(1 + read, Read(2, "PPP", returns, suite: "Returns.Tests").RunsRecorded);
    }

    [Fact]
    public void What_else_is_on_a_line_is_no_third_projects_that_had_its_name_in_that_run()
    {
        // Health is made with the two tests a template puts into each service. Returns, never upgraded, has them too, and one by the name of the one Billing has. Orders and Billing have their
        // names when that line is written: nobody says whose the test is, so nobody says that the line holds Health's tests alone.
        string[] health = ["Responds", "Serves the docs"], orders = [.. Orders, .. health], billing = ["Bills"], returns = [.. health, "Bills"];
        for (var n = 1; n <= 3; n++)
            RecordFolded(n, Built(n == 3 ? Suite : null, n, "PPPPP", orders, newlyFound: n == 3), Built(n == 3 ? "Billing.Tests" : null, n, "P", billing, newlyFound: n == 3), Built(null, n, "PPP", returns, false));
        Record("Health.Tests", 4, "PP", health, newlyFound: true);

        Assert.Null(Held().LatestRun("Health.Tests")!.Aliases);
    }

    [Fact]
    public void The_second_of_two_projects_of_the_same_tests_reads_its_runs_beside_the_named_ones_of_the_first()
    {
        // One against each database, in one job. The line without a suite is the second one's from the run on in which the first one has its own.
        for (var n = 1; n <= 5; n++)
            RecordFolded(n, Built(n >= 4 ? Suite : null, n, "PPP", Orders, newlyFound: n >= 4), Built(null, n, n < 3 ? "PPP" : "FPP", Orders, false));

        var known = Read(6, "FPP", Orders, suite: SqlServer);

        Assert.Equal("PP?FFF", known.Scenarios[0].Series);
        Assert.Contains("failing since gh:9004:1", known.Scenarios[0].Evidence, StringComparison.Ordinal);
    }

    [Fact]
    public void A_name_an_older_Kronikol_found_says_nothing_of_the_other_runs_of_that_commit()
    {
        // Its tests are run twice on each commit: by their own program, where an older Kronikol found the suite, and in a job with another project under `dotnet test`, where it did not.
        TwoWorkflows();
        Record(Suite, 1, "PPP", Orders, by: Before);
        RecordFolded(2, Built(null, 2, "FPP", Orders, false), Built(null, 2, "PPP", ["Bills", "Refunds", "Reminds"], false));
        Record(Suite, 3, "FPP", Orders, newlyFound: true);

        Assert.Equal(["gh:9001:1", "gh:9002:1", "gh:9003:1"], RunIds(Read(5, "FPP", Orders)));
    }

    [Fact]
    public void Two_projects_of_the_same_tests_that_one_commit_upgraded_were_both_there()
    {
        // Each runs when its own files change, so no two runs from before are of one commit. What says that neither was copied from the other since is the commit that moved the package of both.
        _commitOf = n => n == 6 ? 5 : n;
        for (var n = 1; n <= 4; n++)
            Record(null, n, n % 2 == 1 ? "PPP" : "FPP", Orders);
        Record(Suite, 5, "PPP", Orders, newlyFound: true);
        Record(SqlServer, 6, "FPP", Orders, newlyFound: true);

        Assert.Equal(3, Held().LatestRun(SqlServer)!.Aliases!.Count);
        Assert.Equal(["gh:9005:1"], RunIds(Read(7, "PPP", Orders)));
    }

    [Fact]
    public void A_line_added_to_a_ledger_that_is_held_open_says_who_was_elsewhere()
    {
        // As `history record` and an import do: the runs of a repository are read and added one after the other, by one reading of the file.
        TwoWorkflows();
        string[] health = ["Responds", "Serves the docs", "Checks its health", "Says its version"], orders = [.. health, "Orders", "Cancels"];
        for (var n = 1; n <= 3; n++)
            Record(null, n, n % 2 == 0 ? "PPPPPP" : "FPPP", n % 2 == 0 ? orders : health);
        var (its, run) = Built("Health.Tests", 5, "FPPP", health, newlyFound: true);
        using var session = HistoryLedgerSession.Open(Ledger, "test", HistoryLockBudget.Patient);
        string[] Reads() => RunIds(HistoryAnalyzer.Analyse(session.Ledger, its, run, new HistoryAnalysisOptions { Window = 50, MinRuns = 2 }));
        Assert.Equal(["gh:9001:1", "gh:9003:1"], Reads());

        var other = Built(Suite, 4, "PPPPPP", orders, newlyFound: true);
        Assert.Equal(HistoryAppendOutcome.Appended, session.Add(other.Roster, session.Ledger.For(other.Run, other.Roster).LineOf(other.Run, [other.Run.Stream], 50, null) with { Partial = false }, other.Shapes).Outcome);

        Assert.Equal(["gh:9001:1", "gh:9003:1"], Reads());
    }

    [Fact]
    public void Two_workflows_of_one_project_on_one_commit_are_both_its_own()
    {
        // All of its tests in one, and one of them alone in the other.
        TwoWorkflows();
        for (var n = 1; n <= 4; n++)
            Record(null, n, n % 2 == 1 ? "FPP" : "F", n % 2 == 1 ? Orders : Orders[..1], partial: n % 2 == 0);

        Assert.Equal(["gh:9001:1", "gh:9002:1", "gh:9003:1", "gh:9004:1"], RunIds(Read(5, "FPP", Orders)));
    }

    [Fact]
    public void The_legs_of_a_project_are_its_own_beside_one_that_runs_once()
    {
        // An upgrade is one commit for both, so nothing says yet what the other project has. Counted over its tests too the job had one leg, and a
        // failure on that leg which the ledger had known for two runs tripped the leg's own gate.
        for (var n = 1; n <= 3; n++)
            RecordFolded(n, Built(null, n, n == 1 ? "PPP" : "FPP", Orders, false), Built(null, n, "PPP", Orders, false), Built(null, n, "PPP", ["Bills", "Refunds", "Reminds"], false));

        var verdicts = Read(4, "FPP", Orders);

        Assert.Equal(["PFFF", "PPPP", "PPPP"], verdicts.Scenarios.Select(s => s.Series));
        Assert.Contains("failing since gh:9002:1", verdicts.Scenarios[0].Evidence, StringComparison.Ordinal);
    }

    [Fact]
    public void A_small_project_is_seen_in_the_lines_it_shares_by_the_second_copy_of_its_tests()
    {
        // Every test of it, what a template puts into each service, has the name of one of this project's. Both say so by now. Held not to have been
        // there, its failures were this project's, and a test that had just broken read as a flaky one.
        string[] smoke = ["Responds", "Serves the docs"], orders = [.. Enumerable.Range(1, 10).Select(i => $"Handles message {i}"), .. smoke];
        for (var n = 1; n <= 5; n++)
            RecordFolded(n, Built(n == 5 ? "A.Smoke.Tests" : null, n, n is 1 or 5 ? "PP" : "FP", smoke, newlyFound: n == 5),
                Built(n == 5 ? Suite : null, n, new string('P', 12), orders, newlyFound: n == 5));

        var broke = Read(6, new string('P', 10) + "FP", orders).Scenarios[10];

        Assert.Equal("P???PF", broke.Series);
        Assert.Equal([HistoryVerdictKind.Broke], broke.Verdicts);
        // In a line of its own the same test is this project's, whatever else has one of its name.
        Record(null, 6, new string('P', 10) + "FP", orders, branch: "alone");
        Assert.Equal("FP", Read(7, new string('P', 12), orders, branch: "alone").Scenarios[10].Series);
    }

    [Fact]
    public void A_leg_added_with_the_upgrade_is_none_the_lines_from_before_had()
    {
        // A name each of two projects has is twice on a line from before, as often as the one that runs on two legs holds it now.
        for (var n = 1; n <= 3; n++)
            RecordFolded(n, Built(null, n, "PPP", Orders, false), Built(null, n, "FPP", Payments, false));
        var (roster, run, _) = HistoryFold.Fold([.. Enumerable.Range(0, 2).Select(_ => Built(Suite, 4, "FPP", Orders, newlyFound: true)).Select(leg => new HistoryFragment(HistoryFormat.Version, leg.Roster, leg.Run))]).Single();

        var shared = HistoryAnalyzer.Analyse(Held(), roster, run, new HistoryAnalysisOptions { Window = 50, MinRuns = 2 }).Scenarios.Where(s => s.Name == Orders[0]).ToList();

        Assert.All(shared, s => Assert.Equal("???F", s.Series));
    }

    [Fact]
    public void Both_copies_of_a_test_are_another_projects_that_ran_on_two_legs()
    {
        // This one got a test of that name with its upgrade. Each leg of the other explains a copy, and none is left that may have been this one's.
        string[] billing = ["Bills", "Refunds", "Reminds", "Responds"];
        HistoryBuildResult Billing(int n) => Built(n == 4 ? "Billing.Tests" : null, n, "PPPP", billing, newlyFound: n == 4);
        for (var n = 1; n <= 3; n++)
            RecordFolded(n, Built(null, n, "PPP", Orders, false), Billing(n), Billing(n));
        RecordFolded(4, Billing(4), Billing(4));

        var verdicts = Read(5, "PPPF", [.. Orders, "Responds"]);

        Assert.Equal(["PPPP", "PPPP", "PPPP", "???F"], verdicts.Scenarios.Select(s => s.Series));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_shared_test_one_of_two_projects_deleted_with_the_upgrade_is_not_the_others_twice_over(bool known)
    {
        // A suite says the ids of the tests it has, so nobody says that the deleted one was its. The rest of the line is known to be either's, and both copies
        // were taken for this project's: another's failures made a break `flaky`, and another's passes a known failure new.
        string[] orders = [Orders[1], Orders[2]];
        for (var n = 1; n <= 3; n++)
            RecordFolded(n, Built(null, n, n == 1 || known ? "PPP" : "FPP", Orders, false), Built(null, n, n == 1 || !known ? "PPP" : "FPP", Payments, false));
        RecordFolded(4, Built(Suite, 4, "PP", orders, newlyFound: true), Built("Payments.Tests", 4, known ? "FPP" : "PPP", Payments, newlyFound: true));

        var shared = Read(5, "FPP", Payments, suite: "Payments.Tests").Scenarios[0];

        Assert.Equal(known ? "P??FF" : "P??PF", shared.Series);
        Assert.Equal([known ? HistoryVerdictKind.Failing : HistoryVerdictKind.Broke], shared.Verdicts);
    }

    // ── A run two projects can claim ───────────────────────────

    private const string SqlServer = "Orders.SqlServer.Tests";

    /// <summary>A run of a project with a workflow of its own on CI, or in a folder of its own off CI.</summary>
    private void RecordAlone(bool onCi, string? suite, int n, string results, string[] names, string folder)
    {
        if (onCi) Record(suite, n, results, names, newlyFound: suite is not null);
        else RecordLocal(suite, n, results, names, folder, newlyFound: suite is not null);
    }

    private HistoryVerdicts ReadAlone(bool onCi, int n, string results, string[] names, string folder, string suite = Suite) =>
        onCi ? Read(n, results, names, suite: suite) : ReadLocal(n, results, names, folder, suite);

    private static string AloneId(bool onCi, int n, string folder) => onCi ? $"gh:{9000 + n}:1" : Local(n, folder);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_run_two_projects_have_as_good_a_claim_to_is_neithers(bool onCi)
    {
        // The same tests against two databases, in workflows of their own, or in folders that are gone since. Nothing in a run says which it
        // is of, and as soon as both have run on the new version their own runs say that either may be meant.
        TwoWorkflows();
        for (var n = 1; n <= 4; n++)
        {
            RecordAlone(onCi, null, 2 * n - 1, "PPP", Orders, "old postgres");
            RecordAlone(onCi, null, 2 * n, n % 2 == 0 ? "FPP" : "PPP", Orders, "old sql server");
        }
        RecordAlone(onCi, Suite, 9, "PPP", Orders, "postgres");
        RecordAlone(onCi, SqlServer, 10, "PPP", Orders, "sql server");

        var verdicts = ReadAlone(onCi, 11, "PPP", Orders, "postgres");

        Assert.Equal([AloneId(onCi, 9, "postgres")], RunIds(verdicts));
        Assert.Equal([HistoryVerdictKind.Stable], verdicts.Scenarios[0].Verdicts);
        Assert.Equal([AloneId(onCi, 10, "sql server")], RunIds(ReadAlone(onCi, 12, "PPP", Orders, "sql server", SqlServer)));
    }

    [Fact]
    public void Two_projects_of_the_same_tests_built_into_one_folder_read_neithers_runs_from_before()
    {
        for (var n = 1; n <= 4; n++)
            RecordLocal(null, n, n % 2 == 0 ? "FPP" : "PPP", Orders, "out");
        RecordLocal(Suite, 5, "PPP", Orders, "out", newlyFound: true);
        RecordLocal(SqlServer, 6, "PPP", Orders, "out", newlyFound: true);

        Assert.Equal([Local(5, "out")], RunIds(ReadLocal(7, "PPP", Orders, "out")));
    }

    [Fact]
    public void A_claim_reaches_through_a_rename_of_the_project_that_makes_it()
    {
        // The other project renamed a test before the upgrade, so its runs since say the id of the new name alone. The run from before the
        // rename is its as much as this project's.
        RecordLocal(null, 1, "FPP", Orders, "old sql server");
        string[] renamed = ["Takes the message", .. Orders[1..]];
        var aliases = Renamed("Handles the message", "Takes the message");
        var (other, its) = Local(SqlServer, 2, "FPP", renamed, "sql server", newlyFound: true);
        Append(new HistoryBuildResult(other, its, null), false, Now, aliases);
        RecordLocal(Suite, 3, "PPP", Orders, "postgres", newlyFound: true);

        Assert.Equal([Local(3, "postgres")], RunIds(ReadLocal(4, "PPP", Orders, "postgres", aliases: aliases)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_project_copied_from_another_since_takes_none_of_its_runs_away(bool isPruned)
    {
        // Its tests are the other's, against another database. Asked what it would read were there no other suite, it said that the runs from before may be its,
        // and by the rule above they were neither's from then on: a flaky test of the first one read as a broken one.
        for (var n = 1; n <= 4; n++)
            Record(null, n, n == 2 ? "FPP" : "PPP", Orders);
        for (var n = 5; n <= 6; n++)
            Record(Suite, n, "PPP", Orders, newlyFound: true);
        if (isPruned) HistoryLedgerWriter.Prune(Ledger, 6, "test");
        for (var n = 7; n <= 8; n++)
            Record(SqlServer, n, "PPP", Orders, newlyFound: true);

        Assert.All(Held().Runs(SqlServer), run => Assert.Null(run.Aliases));
        Assert.Equal(6, Read(9, "FPP", Orders).RunsRecorded);
        Assert.Equal(["gh:9007:1", "gh:9008:1"], RunIds(Read(9, "PPP", Orders, suite: SqlServer)));
        Assert.Null(Read(9, "FPP", Orders, suite: SqlServer, quarantine: SetAside((Unscoped(Orders[0]), "ticket 123"))).Scenarios[0].Quarantine);
    }

    [Fact]
    public void A_copy_whose_first_run_on_a_branch_is_beside_the_originals_was_made_since_all_the_same()
    {
        // The upgrade ran on a pull request first. On main both run on the new version from one commit on, and the copy was not there before.
        for (var n = 1; n <= 3; n++)
            Record(null, n, n == 2 ? "FPP" : "PPP", Orders);
        Record(Suite, 4, "PPP", Orders, newlyFound: true, branch: "pr/1");
        _commitOf = n => n is 5 or 6 ? 5 : n;
        Record(SqlServer, 5, "PPP", Orders, newlyFound: true);

        Assert.Null(Held().LatestRun(SqlServer)!.Aliases);
        Assert.Equal(3, Read(6, "FPP", Orders).RunsRecorded);
    }

    [Fact]
    public void A_run_of_a_few_tests_is_not_a_copys_because_it_is_not_a_whole_one_of_the_original()
    {
        // As small a part of the one as of the other. That the original had more tests than those says nothing.
        string[] names = [.. Enumerable.Range(1, 10).Select(i => $"Handles message {i}")];
        Record(null, 1, "PPPPPPPPPP", names);
        Record(null, 2, "FPP", names[..3], partial: true);
        Record(Suite, 3, "PPPPPPPPPP", names, newlyFound: true);

        Assert.Equal(0, Read(4, "FPPPPPPPPP", names, suite: SqlServer).RunsRecorded);
        Assert.Equal(3, Read(4, "FPPPPPPPPP", names).RunsRecorded);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_project_upgraded_after_one_of_the_same_tests_says_its_ids_and_keeps_its_quarantine(bool onOneCommit)
    {
        // In a workflow of its own. Either a run of it without a suite stands behind the first one that has one; or none does, and there were two runs without one of
        // one commit.
        if (onOneCommit) TwoWorkflows();
        foreach (var n in onOneCommit ? new[] { 1, 2, 3, 4, 5, 7 } : [1, 3, 5, 6, 7, 8])
            Record(n is 5 or 7 ? Suite : null, n, "PPP", Orders, newlyFound: n is 5 or 7);
        var quarantine = SetAside((Unscoped(Orders[0]), "ticket 123"));

        Assert.Equal("ticket 123", Read(10, "FPP", Orders, suite: SqlServer, quarantine: quarantine).Scenarios[0].Quarantine?.Reason);
        Record(SqlServer, 10, "FPP", Orders, newlyFound: true);

        Assert.Equal(3, Held().LatestRun(SqlServer)!.Aliases!.Count);
        Assert.Equal(["gh:9005:1", "gh:9007:1"], RunIds(Read(11, "PPP", Orders)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_project_that_always_had_a_name_reads_no_run_without_one_once_it_gets_a_reference(bool isRecorded)
    {
        // An earlier Kronikol finds none for it from then on, so its runs say what its ids were. A project of the same tests, not upgraded yet, ran beside it.
        TwoWorkflows();
        for (var n = 1; n <= 8; n++)
            Record(n % 2 == 1 ? Suite : null, n, n % 2 == 1 || n > 6 ? "PPP" : "FPP", Orders, by: n % 2 == 1 && n > 4 ? Now : Before);
        if (isRecorded) Record(Suite, 9, "PPP", Orders, newlyFound: true);

        var broke = Read(11, "FPP", Orders);

        Assert.DoesNotContain(broke.Runs, run => run.RunId is "gh:9002:1" or "gh:9004:1" or "gh:9006:1");
        Assert.Equal([HistoryVerdictKind.Broke], broke.Scenarios[0].Verdicts);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_run_is_the_projects_that_has_more_of_it(bool onCi)
    {
        // Two thirds of either project's tests are the other's too, by name. Each has a third that tells its runs.
        string[] component = [.. Orders[..2], "Answers without a database"], integration = [.. Orders[..2], "Survives a restart"];
        for (var n = 1; n <= 2; n++)
        {
            RecordAlone(onCi, null, 2 * n - 1, "PPP", component, "old component");
            RecordAlone(onCi, null, 2 * n, "FFF", integration, "old integration");
        }
        RecordAlone(onCi, Suite, 5, "PPP", component, "component");
        RecordAlone(onCi, SqlServer, 6, "FFF", integration, "integration");

        Assert.Equal([AloneId(onCi, 1, "old component"), AloneId(onCi, 3, "old component"), AloneId(onCi, 5, "component")], RunIds(ReadAlone(onCi, 7, "PPP", component, "component")));
        Assert.Equal([AloneId(onCi, 2, "old integration"), AloneId(onCi, 4, "old integration"), AloneId(onCi, 6, "integration")],
            RunIds(ReadAlone(onCi, 8, "FFF", integration, "integration", SqlServer)));
    }

    [Fact]
    public void On_CI_a_small_project_whose_tests_a_larger_one_has_too_is_not_read_the_larger_ones_runs()
    {
        // The smoke project's side of it: every run of the larger one holds the one test it has.
        TwoWorkflows();
        for (var n = 1; n <= 2; n++)
        {
            Record(null, 2 * n - 1, "FPP", Orders);
            Record(null, 2 * n, "P", Orders[..1]);
        }
        Record(Suite, 5, "FPP", Orders, newlyFound: true);
        Record("Smoke.Tests", 6, "P", Orders[..1], newlyFound: true);

        Assert.DoesNotContain("gh:9001:1", RunIds(Read(7, "P", Orders[..1], suite: "Smoke.Tests")));
        Assert.Equal(["gh:9001:1", "gh:9003:1", "gh:9005:1"], RunIds(Read(8, "FPP", Orders)));
    }

    [Fact]
    public void A_test_two_projects_of_one_line_have_has_no_result_there_when_the_line_holds_it_once()
    {
        // On CI a project that writes the ledger itself lays its results over the line of the project before it, as a retry does over its own.
        string[] four = [.. Orders, "Cancels the order"];
        var orders = Built(null, 1, "PPPP", four, newlyFound: false);
        var payments = Built(null, 1, "FP", Payments[..2], newlyFound: false);
        Assert.Equal(HistoryAppendOutcome.Appended, HistoryLedgerWriter.Append(Ledger, orders.Roster, orders.Run, "test").Outcome);
        Assert.Equal(HistoryAppendOutcome.Amended, HistoryLedgerWriter.Amend(Ledger, payments.Roster, payments.Run with { At = payments.Run.At.AddMinutes(1) }, "test").Outcome);
        Record("Payments.Tests", 2, "PP", Payments[..2], newlyFound: true);

        var verdicts = Read(3, "PPPP", four);

        Assert.Equal(["gh:9001:1"], RunIds(verdicts));
        Assert.Equal(["?P", "PP", "PP", "PP"], verdicts.Scenarios.Select(s => s.Series));
    }

    private HistoryFoldedRun Folded(int n, string orders, string payments, string[]? asOrders = null, string[]? asPayments = null)
    {
        // `history record` folds the fragments of one CI run that have no suite into one line.
        var one = Built(null, n, orders, asOrders ?? Orders, newlyFound: false);
        var other = Built(null, n, payments, asPayments ?? Payments, newlyFound: false);
        return Assert.Single(HistoryFold.Fold([new HistoryFragment(HistoryFormat.Version, one.Roster, one.Run), new HistoryFragment(HistoryFormat.Version, other.Roster, other.Run)]));
    }

    [Fact]
    public void A_line_folded_from_several_projects_gives_each_its_own_part()
    {
        var folded = Folded(1, "PFP", "PPP");
        Assert.Equal(HistoryAppendOutcome.Appended, HistoryLedgerWriter.Append(Ledger, folded.Roster, folded.Run with { Partial = true }, "test").Outcome);

        var verdicts = Read(2, "PFP", Orders);

        Assert.False(verdicts.Partial);
        Assert.Equal(1, verdicts.RunsRecorded);
        Assert.Contains(HistoryVerdictKind.AlwaysFailing, verdicts.Scenarios[1].Verdicts);
        Assert.Empty(verdicts.Absent);
        // Both projects hold "Handles the message", and the line does not say which position is whose. Both passed, so this project's did.
        Assert.Equal([HistoryVerdictKind.Stable], verdicts.Scenarios[0].Verdicts);
        Assert.Equal('P', verdicts.Scenarios[0].Points[0].Result);
        Assert.Null(verdicts.Scenarios[0].Points[0].DurationMs);
        Assert.Equal(3, verdicts.Runs[0].Total);
        // What was said of the line as a whole was said of both.
        Assert.False(verdicts.Runs[0].Partial);
    }

    [Fact]
    public void A_shared_test_that_passed_in_one_project_and_failed_in_the_other_has_no_result_there()
    {
        var folded = Folded(1, "PPP", "FPP");
        Assert.Equal(HistoryAppendOutcome.Appended, HistoryLedgerWriter.Append(Ledger, folded.Roster, folded.Run, "test").Outcome);

        var shared = Read(2, "PPP", Orders).Scenarios[0];

        Assert.Equal('?', shared.Points[0].Result);
        Assert.False(shared.Has(HistoryVerdictKind.Fixed));
        Assert.False(shared.Has(HistoryVerdictKind.New));
    }

    [Fact]
    public void A_projects_own_retry_keeps_its_result()
    {
        var first = Built(null, 1, "FPP", Orders, newlyFound: false);
        var retry = Built(null, 1, "P", [Orders[0]], newlyFound: false);
        Assert.Equal(HistoryAppendOutcome.Appended, HistoryLedgerWriter.Append(Ledger, first.Roster, first.Run, "test").Outcome);
        Assert.Equal(HistoryAppendOutcome.Amended, HistoryLedgerWriter.Amend(Ledger, retry.Roster, retry.Run with { At = retry.Run.At.AddMinutes(1) }, "test").Outcome);

        var point = Read(2, "PPP", Orders).Scenarios[0].Points[0];

        Assert.Equal(('P', 2), (point.Result, point.Attempt));
    }

    [Fact]
    public void One_deleted_test_does_not_make_a_projects_own_retries_unknown()
    {
        // Three tests, one of them gone with the upgrade: what is left of the line is this project's, its retry too.
        var three = Enumerable.Range(1, 3).Select(i => $"Does thing {i:00}").ToArray();
        var first = Built(null, 1, "FPP", three, newlyFound: false);
        var retry = Built(null, 1, "F", three[..1], newlyFound: false);
        Assert.Equal(HistoryAppendOutcome.Appended, HistoryLedgerWriter.Append(Ledger, first.Roster, first.Run, "test").Outcome);
        Assert.Equal(HistoryAppendOutcome.Amended, HistoryLedgerWriter.Amend(Ledger, retry.Roster, retry.Run with { At = retry.Run.At.AddMinutes(1) }, "test").Outcome);

        var point = Read(2, "FP", three[..2]).Scenarios[0].Points[0];

        Assert.Equal(('F', 2), (point.Result, point.Attempt));
    }

    [Fact]
    public void A_run_without_a_suite_is_nobody_elses_history_when_this_version_recorded_it()
    {
        // This version finds every project's suite: what it records without one is an ingest's, or a runner's it does not know.
        Record(null, 1, "PPP", Orders, by: "5.35.2+abc");
        Record(null, 2, "FFF", Orders, by: Now + "+def");

        var verdicts = Read(3, "PPP", Orders);

        Assert.Equal(["gh:9001:1"], RunIds(verdicts));
        Assert.DoesNotContain(verdicts.Scenarios, s => s.Has(HistoryVerdictKind.Fixed));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_run_folded_with_an_ingests_of_this_version_is_one_from_before_still(bool ingestEndedLast)
    {
        // The tool is upgraded before the test projects are. What it ingests has no suite, as a run of a project on the earlier package has none, so
        // the two are one line, which names the Kronikol of one of them, and the oldest beside it.
        for (var n = 1; n <= 3; n++)
        {
            var project = Built(null, n, n == 1 ? "PPP" : "FPP", Orders, newlyFound: false);
            var ingest = Built(null, n, "PP", ["Opens the shop", "Pays in the shop"], newlyFound: false);
            var folded = Assert.Single(HistoryFold.Fold([new HistoryFragment(HistoryFormat.Version, project.Roster, project.Run),
                new HistoryFragment(HistoryFormat.Version, ingest.Roster, ingest.Run with { Generator = Now, At = ingest.Run.At.AddMinutes(ingestEndedLast ? 1 : -1) })]));
            Assert.True(HistoryLedger.IsFromBeforeSuitesWereFound(folded.Run));
            Assert.Equal(HistoryAppendOutcome.Appended, HistoryLedgerWriter.Append(Ledger, folded.Roster, folded.Run, "test").Outcome);
        }

        var verdicts = Read(4, "FPP", Orders);

        Assert.Equal(["gh:9001:1", "gh:9002:1", "gh:9003:1"], RunIds(verdicts));
        Assert.Contains("failing since gh:9002:1", verdicts.Scenarios[0].Evidence, StringComparison.Ordinal);
        Assert.Empty(verdicts.Absent);
    }

    [Fact]
    public void What_changed_of_a_scenarios_calls_is_named_across_the_upgrade()
    {
        static RequestResponseLog[] Calls(params string[] paths) => [.. paths.SelectMany(path =>
        {
            var (trace, pair, uri) = (Guid.NewGuid(), Guid.NewGuid(), new Uri("http://shop/" + path));
            return new[]
            {
                new RequestResponseLog("t0", "t0", HttpMethod.Get, "", uri, [], "Shop", "Tests", RequestResponseType.Request, trace, pair, false),
                new RequestResponseLog("t0", "t0", HttpMethod.Get, "", uri, [], "Shop", "Tests", RequestResponseType.Response, trace, pair, false, System.Net.HttpStatusCode.OK)
            };
        })];
        for (var n = 1; n <= 2; n++)
            Append(Built(null, n, "PPP", Orders, newlyFound: false, logs: Calls("menu", "stock")), false, Before);
        var (roster, run, shapes) = Built(Suite, 3, "PPP", Orders, newlyFound: true, logs: Calls("menu", "prices"));

        var scenario = HistoryAnalyzer.Analyse(Held(), roster, run, new HistoryAnalysisOptions { Window = 50, MinRuns = 2 }, shapes: shapes).Scenarios[0];

        Assert.Equal([HistoryVerdictKind.BehaviourChanged], scenario.Verdicts);
        Assert.Contains("GET /prices", Assert.Single(scenario.NewCalls), StringComparison.Ordinal);
        Assert.Contains("GET /stock", Assert.Single(scenario.GoneCalls), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("", true)]
    [InlineData("3.9.0", true)]
    [InlineData("5.37.0", true)]
    [InlineData("5.37.0+870e20dd", true)]
    [InlineData("5.35.2-rc.1", true)]
    [InlineData("somebody else's", true)]
    [InlineData("99.0.0", false)]
    [InlineData("99.0.0-beta.1+abc", false)]
    public void Who_wrote_a_line_says_whether_a_suite_could_have_been_missed(string? generator, bool before)
    {
        Assert.Equal(before, HistoryLedger.IsFromBeforeSuitesWereFound(generator));
        Assert.False(HistoryLedger.IsFromBeforeSuitesWereFound(Now));

        var line = Built(null, 1, "PPP", Orders, newlyFound: false).Run with { Generator = generator is "" ? null : generator };
        Assert.Equal(before, HistoryLedger.IsFromBeforeSuitesWereFound(line));
        Assert.Equal(before ? line.RosterHash : null, HistoryJson.PeekRosterFromBefore(HistoryJson.RunLine(line)));
        // Of a folded run it is the oldest that says so, where the line names one, and an empty name is one that nobody gave.
        var folded = line with { Generator = Now, OldestGenerator = generator ?? "" };
        Assert.Equal(before, HistoryLedger.IsFromBeforeSuitesWereFound(folded));
        Assert.Equal(before ? line.RosterHash : null, HistoryJson.PeekRosterFromBefore(HistoryJson.RunLine(folded)));
    }

    [Fact]
    public void This_version_is_none_that_could_have_missed_a_suite()
    {
        // The number of the release that finds every project's suite is written down before the release has it. Were that one lower, a line
        // it records with no suite, an ingest's, would be read as a project's from before.
        var version = typeof(HistoryLedger).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion;

        Assert.False(HistoryLedger.IsFromBeforeSuitesWereFound(version), $"this is {version}, and HistoryFormat.SuitesFoundSince says {HistoryFormat.SuitesFoundSince}");
    }

    [Fact]
    public void A_run_without_a_suite_is_another_projects_when_the_suite_has_a_line_of_the_same_run()
    {
        // One CI run, two projects, one of them on the new version already; they share every name.
        Record(Suite, 1, "PPP", Orders, newlyFound: true);
        Record(null, 1, "FFF", Orders);
        Record(null, 0, "PPP", Orders);

        var verdicts = Read(2, "PPP", Orders);

        Assert.Equal(["gh:9001:1", "gh:9000:1"], RunIds(verdicts));
        Assert.DoesNotContain(verdicts.Scenarios, s => s.Has(HistoryVerdictKind.Fixed));
    }

    [Fact]
    public void A_run_without_a_suite_is_another_projects_when_it_is_the_run_being_read()
    {
        // The same, while this project's run is still being generated: the one on the old version has written its line already.
        Record(null, 1, "PPP", Orders);
        Record(null, 2, "FFF", Orders);
        Assert.Equal(["gh:9001:1"], RunIds(Read(2, "PPP", Orders)));

        // Nor does it end this project's history: what was recorded after it, by a job that took longer, is before this run all the same.
        Record(Suite, 3, "PPP", Orders, newlyFound: true);
        Assert.Equal(["gh:9001:1", "gh:9003:1"], RunIds(Read(2, "PPP", Orders)));
    }

    [Fact]
    public void A_teammates_runs_in_a_committed_ledger_are_still_read()
    {
        RecordLocal(null, 1, "PPP", Orders, "mine");
        RecordLocal(null, 2, "FPP", Orders, "a teammate's");
        RecordLocal(null, 3, "FPP", Orders, "a teammate's");
        RecordLocal(null, 4, "FPP", Payments, "another project of mine");

        var verdicts = ReadLocal(5, "FPP", Orders, "mine");

        Assert.Equal([Local(1, "mine"), Local(2, "a teammate's"), Local(3, "a teammate's")], RunIds(verdicts));
        Assert.Contains(HistoryVerdictKind.Failing, verdicts.Scenarios[0].Verdicts);
    }

    [Fact]
    public void Off_CI_a_folder_is_one_projects_whatever_a_run_there_held()
    {
        // Their last whole run is this project's as it is now, so what the same folder recorded before is too: a run with a test deleted
        // since, and a run of that test alone.
        RecordLocal(null, 1, "PPPP", ["Handles the message", "Rejects a bad message", "Sends a fax", "Stores the order"], "a teammate's");
        RecordLocal(null, 2, "P", ["Sends a fax"], "a teammate's");
        RecordLocal(null, 3, "PPP", Orders, "a teammate's");
        // And one that is another project's by its last whole run stays so for the one test in it that both have.
        RecordLocal(null, 4, "FPP", Payments, "another project of theirs");
        RecordLocal(null, 5, "F", Payments[..1], "another project of theirs");

        var verdicts = ReadLocal(6, "PPP", Orders, "mine");

        Assert.Equal([Local(1, "a teammate's"), Local(2, "a teammate's"), Local(3, "a teammate's")], RunIds(verdicts));
        Assert.All(verdicts.Scenarios, s => Assert.Equal([HistoryVerdictKind.Stable], s.Verdicts));
    }

    [Fact]
    public void Off_CI_a_projects_runs_are_told_from_those_of_one_that_shares_most_of_its_names()
    {
        string[] functional = ["Handles the message", "Rejects a bad message", "Survives a restart"];
        RecordLocal(null, 1, "PPP", Orders, "component");
        RecordLocal(null, 2, "FFF", functional, "functional");
        RecordLocal(null, 3, "PPP", Orders, "component");
        RecordLocal(null, 4, "FFF", functional, "functional");

        var verdicts = ReadLocal(5, "PPP", Orders, "component");

        Assert.Equal([Local(1, "component"), Local(3, "component")], RunIds(verdicts));
        Assert.All(verdicts.Scenarios, s => Assert.Equal([HistoryVerdictKind.Stable], s.Verdicts));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Off_CI_a_folder_where_another_suite_has_run_since_is_that_suites(bool found)
    {
        // Two projects of the same tests, one against each database: only the folder tells their runs apart, and since the other one was
        // upgraded its lines say whose that folder is, whether its suite was found then or set by hand, which says nothing of earlier ids.
        RecordLocal(null, 1, "PPP", Orders, "on postgres");
        RecordLocal(null, 2, "FFF", Orders, "on sql server");
        RecordLocal(SqlServer, 3, "FFF", Orders, "on sql server", newlyFound: found);

        Assert.Equal([Local(1, "on postgres")], RunIds(ReadLocal(4, "PPP", Orders, "on postgres")));
    }

    [Fact]
    public void Off_CI_a_folder_where_this_suite_has_run_since_is_this_suites()
    {
        // The teammate upgraded first. What their folder recorded before is this project's, whole, though half of its tests are gone.
        string[] then = ["Handles the message", "Sends a fax", "Prints a label"];
        RecordLocal(null, 1, "PPP", then, "a teammate's");
        RecordLocal(Suite, 2, "PPP", Orders, "a teammate's", newlyFound: true);

        Assert.Equal([Local(1, "a teammate's"), Local(2, "a teammate's")], RunIds(ReadLocal(3, "PPP", Orders, "mine")));
    }

    [Fact]
    public void Off_CI_a_folder_that_holds_none_of_the_projects_tests_is_not_its_own()
    {
        // Two projects built into one output folder: the first run of one of them is not read against the other's.
        RecordLocal(null, 1, "FF", ["Retries twice", "Refunds a payment"], "out");

        Assert.Empty(RunIds(ReadLocal(2, "PPP", Orders, "out")));
    }

    [Fact]
    public void On_a_CI_nobody_knows_a_run_is_told_by_its_scenarios_as_each_has_a_machine_of_its_own()
    {
        // A run id there ends in a hash of its machine and folder as one off CI does, and no two are alike. A project that changed a fifth of its tests with
        // the upgrade was told from its own runs by them, and none after it ever came from one of their folders: its history was gone for good. Nor is it only
        // the runs of before it grew that are its.
        string[] names = [.. Enumerable.Range(1, 10).Select(i => $"Handles message {i}")], renamed = [.. names[..8], "Takes message 9", "Takes message 10"];
        for (var n = 1; n <= 6; n++)
            RecordLocal(null, n, (n < 3 ? "P" : "F") + new string('P', n < 3 ? 6 : 9), n < 3 ? names[..7] : names, "machine" + n);

        foreach (var run in new[] { 7, 8 })
        {
            var verdicts = ReadLocal(run, "F" + new string('P', 9), renamed, "machine" + run);

            Assert.Equal(run - 1, verdicts.RunsRecorded);
            Assert.Contains($"failing since {Local(3, "machine3")}", verdicts.Scenarios[0].Evidence, StringComparison.Ordinal);
            RecordLocal(Suite, run, "F" + new string('P', 9), renamed, "machine" + run, newlyFound: true);
        }
    }

    [Fact]
    public void A_run_in_the_projects_own_folder_is_whole_its_own_though_every_other_was_in_a_folder_of_its_own()
    {
        // A ledger the repository holds, of five clones that each ran once, and of this one: folders say whose a run is after all, whatever it held.
        for (var n = 1; n <= 5; n++)
            RecordLocal(null, n, "PPP", Orders, "clone" + n);
        RecordLocal(null, 6, "PFPP", [Orders[0], "Deleted since", "Deleted too", "Deleted as well"], "here", partial: true);

        var verdicts = ReadLocal(7, "PPP", Orders, "here");

        Assert.Equal((6, Local(6, "here"), 4), (verdicts.RunsRecorded, verdicts.Runs[^2].RunId, verdicts.Runs[^2].Total));
    }

    [Fact]
    public void A_folder_that_moved_with_the_upgrade_is_known_by_most_of_what_it_held()
    {
        // Another framework, another output folder, and a fifth of the tests changed in the same commit. No run comes from the old folder any more.
        string[] names = [.. Enumerable.Range(1, 10).Select(i => $"Handles message {i}")], changed = [.. names[..8], "Takes message 9", "Takes message 10"];
        for (var n = 1; n <= 3; n++)
        {
            RecordLocal(null, 2 * n - 1, (n == 1 ? "P" : "F") + new string('P', 9), names, "net8.0");
            RecordLocal(null, 2 * n, "PPPPPP", [.. names[..2], "Bills", "Refunds", "Reminds", "Charges"], "billing");
        }

        foreach (var run in new[] { 7, 8 })
        {
            var verdicts = ReadLocal(run, "F" + new string('P', 9), changed, "net10.0");
            Assert.Equal(run == 7 ? 3 : 4, verdicts.RunsRecorded);
            Assert.Contains($"failing since {Local(3, "net8.0")}", verdicts.Scenarios[0].Evidence, StringComparison.Ordinal);
            RecordLocal(Suite, run, "F" + new string('P', 9), changed, "net10.0", newlyFound: true);
        }
    }

    [Fact]
    public void One_test_run_alone_after_the_upgrade_is_still_a_partial_run()
    {
        // The IDE's way: the first run of the new version is one test. Whole runs in front of it were recorded as partial, against another project's.
        RecordLocal(null, 1, "PPP", Payments, "payments");
        RecordLocal(null, 2, "PPP", Orders, "orders", partial: true);
        RecordLocal(null, 3, "PPP", Orders, "orders", partial: true);

        var verdicts = ReadLocal(4, "P", [Orders[0]], "orders");

        Assert.True(verdicts.Partial);
        Assert.Equal(3, verdicts.PreviousFullCount);
        Assert.Equal(2, verdicts.RunsRecorded);
    }

    [Fact]
    public void One_test_run_alone_in_a_new_folder_still_finds_the_runs_that_hold_it()
    {
        // A fresh clone of a repository with a committed ledger: this run's folder has no runs, and it knows of no test but its own.
        RecordLocal(null, 1, "PPP", Orders, "a teammate's");
        RecordLocal(null, 2, "FPP", Orders, "a teammate's");

        var verdicts = ReadLocal(3, "F", [Orders[0]], "mine");

        Assert.True(verdicts.Partial);
        Assert.Contains(HistoryVerdictKind.Failing, verdicts.Scenarios[0].Verdicts);
    }

    [Fact]
    public void A_teammates_folder_is_told_by_its_last_whole_run()
    {
        // One test was run there last, which says little of whose it is.
        RecordLocal(null, 1, "PPP", Orders, "a teammate's");
        RecordLocal(null, 2, "F", Orders[..1], "a teammate's");

        Assert.Equal("PFP", ReadLocal(3, "PPP", Orders, "mine").Scenarios[0].Series);
    }

    [Fact]
    public void What_two_suites_recorded_in_one_folder_says_nothing_of_other_folders()
    {
        // The other project's tests are no part of this one for having been run where both are built.
        RecordLocal(null, 1, "PPP", Payments, "out");
        RecordLocal("Payments.Tests", 2, "PPP", Payments, "out", newlyFound: true);
        RecordLocal(null, 3, "FPP", Payments, "their payments");
        RecordLocal(null, 4, "PPP", Orders, "out");

        Assert.Equal([Local(4, "out")], RunIds(ReadLocal(5, "PPP", Orders, "out")));
    }

    [Fact]
    public void Most_of_a_projects_tests_run_alone_in_a_new_folder_find_the_runs_that_hold_them()
    {
        RecordLocal(null, 1, "PPP", Orders, "a teammate's");
        RecordLocal(null, 2, "FPP", Orders, "a teammate's");
        RecordLocal(null, 3, "FPP", Orders, "another teammate's");

        var verdicts = ReadLocal(4, "FP", Orders[..2], "mine");

        Assert.True(verdicts.Partial);
        Assert.Equal(3, verdicts.RunsRecorded);
        Assert.Contains(HistoryVerdictKind.Failing, verdicts.Scenarios[0].Verdicts);

        // The next filter, with the first one's line behind it, finds them too.
        RecordLocal(Suite, 4, "FP", Orders[..2], "mine", partial: true, newlyFound: true);
        Assert.Equal(4, ReadLocal(5, "P", Orders[1..2], "mine").RunsRecorded);
    }

    [Fact]
    public void A_test_two_projects_have_run_alone_in_a_new_folder_finds_neithers_runs()
    {
        // Either folder could be this project's. No history says nothing false, and the first whole run tells them apart.
        RecordLocal(null, 1, "FPP", Orders, "their orders");
        RecordLocal(null, 2, "PPP", Payments, "their payments");

        Assert.Empty(RunIds(ReadLocal(3, "P", Orders[..1], "mine")));
        Assert.Equal([Local(1, "their orders")], RunIds(ReadLocal(3, "PPP", Orders, "mine")));
    }

    [Fact]
    public void Off_CI_a_project_is_told_from_a_larger_one_that_has_all_its_tests()
    {
        // The contract's tests, in a project of their own and in one that has more besides. The first has runs of its own to know itself by,
        // in its folder and, from a new clone, in the folder of the old one.
        string[] more = [.. Orders, "Survives a restart", "Reads its settings", "Writes its log", "Stops in time"];
        RecordLocal(null, 1, "FFFPPPP", more, "the larger");
        RecordLocal(null, 2, "PPP", Orders, "the contract");
        RecordLocal(null, 3, "FFFPPPP", more, "the larger");

        Assert.Equal([Local(2, "the contract")], RunIds(ReadLocal(4, "PPP", Orders, "the contract")));
        Assert.Equal([Local(2, "the contract")], RunIds(ReadLocal(4, "PPP", Orders, "a new clone")));
    }

    [Fact]
    public void Off_CI_a_project_is_told_from_a_smaller_one_whose_tests_are_all_its_own()
    {
        // Half of this project's tests, in a project of their own, which had run last.
        string[] six = [.. Orders, "Survives a restart", "Reads its settings", "Writes its log"];
        RecordLocal(null, 1, "PPPPPP", six, "orders");
        RecordLocal(null, 2, "FPP", Orders, "the contract");

        var verdicts = ReadLocal(3, "FPPPPP", six, "orders");

        Assert.Equal([Local(1, "orders")], RunIds(verdicts));
        Assert.Equal([HistoryVerdictKind.Broke], verdicts.Scenarios[0].Verdicts);
    }

    [Fact]
    public void A_few_tests_under_names_they_have_no_more_do_not_make_a_folder_two_projects()
    {
        // Written, run alone while it had another name, and then again.
        RecordLocal(null, 1, "PPP", Orders, "orders");
        RecordLocal(null, 2, "F", ["Cancels it"], "orders", partial: true);
        RecordLocal(null, 3, "F", ["Cancels an order"], "orders", partial: true);
        RecordLocal(null, 4, "P", Orders[..1], "orders", partial: true);

        Assert.Equal(4, ReadLocal(5, "PPPP", [.. Orders, "Cancels the order"], "orders").RunsRecorded);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Two_projects_built_into_one_folder_are_told_apart_before_either_has_a_name(bool ordersFirst)
    {
        // They run in turn, so the folder holds the other's runs after one of this project's, and those hold mostly other tests.
        for (var n = 1; n <= 8; n++)
            if (n % 2 == 1 == ordersFirst) RecordLocal(null, n, "PPP", Orders, "out");
            else RecordLocal(null, n, n % 4 < 2 ? "FPP" : "PPP", Payments, "out");

        var verdicts = ReadLocal(9, "PPP", Orders, "out");

        Assert.Equal(Enumerable.Range(1, 8).Where(n => n % 2 == 1 == ordersFirst).Select(n => Local(n, "out")), RunIds(verdicts));
        Assert.False(verdicts.Partial);
        Assert.All(verdicts.Scenarios, s => Assert.Equal([HistoryVerdictKind.Stable], s.Verdicts));
    }

    [Fact]
    public void A_project_most_of_whose_tests_were_replaced_keeps_what_its_folder_holds()
    {
        // The same folder, and runs of mostly other tests in it: but before this project's, not among them.
        RecordLocal(null, 1, "PPPP", ["Handles the message", "Sends a fax", "Prints a label", "Rings a bell"], "mine");
        RecordLocal(null, 2, "FPPP", ["Handles the message", "Sends a fax", "Prints a label", "Rings a bell"], "mine");
        string[] now = [.. Orders, "Cancels the order"];
        RecordLocal(null, 3, "FPPP", now, "mine");

        var verdicts = ReadLocal(4, "FPPP", now, "mine");

        Assert.Equal([Local(1, "mine"), Local(2, "mine"), Local(3, "mine")], RunIds(verdicts));
        Assert.Contains("failing since " + Local(2, "mine"), verdicts.Scenarios[0].Evidence, StringComparison.Ordinal);
    }

    [Fact]
    public void A_test_run_alone_again_first_thing_after_the_upgrade_finds_the_whole_runs_after_the_first_time()
    {
        // Written, run alone, then with the others: by this run's one test the others look like another project's in the same folder.
        RecordLocal(null, 1, "P", Orders[..1], "orders", partial: true);
        RecordLocal(null, 2, "PPP", Orders, "orders");
        RecordLocal(null, 3, "FPP", Orders, "orders");

        var verdicts = ReadLocal(4, "F", Orders[..1], "orders");

        Assert.Equal((3, true), (verdicts.RunsRecorded, verdicts.Partial));
        Assert.Contains("failing since " + Local(3, "orders"), verdicts.Scenarios[0].Evidence, StringComparison.Ordinal);
    }

    [Fact]
    public void A_new_test_run_alone_first_thing_after_the_upgrade_is_a_partial_run()
    {
        // No run in the folder holds it, and the folder is this project's all the same. Recorded as a whole run it was what the next one was
        // read against, which then did not say that a test was gone.
        string[] twelve = [.. Enumerable.Range(1, 12).Select(i => $"Does thing {i:00}")];
        for (var n = 1; n <= 3; n++)
            RecordLocal(null, n, new string('P', 12), twelve, "orders");

        var alone = ReadLocal(4, "P", ["Does a new thing"], "orders");
        Assert.True(alone.Partial);
        Assert.Equal((3, 12), (alone.RunsRecorded, alone.PreviousFullCount));

        RecordLocal(Suite, 4, "P", ["Does a new thing"], "orders", partial: true, newlyFound: true);
        Assert.Equal(["Does thing 12"], ReadLocal(5, new string('P', 12), [.. twelve[..11], "Does a new thing"], "orders").Absent.Select(a => a.Name));
    }

    [Theory]
    [InlineData(0.5, true)]
    [InlineData(0.5, false)]
    [InlineData(1.0, true)]
    [InlineData(1.0, false)]
    public void What_the_host_calls_a_partial_run_has_no_say_in_whose_a_run_is(double threshold, bool onCi)
    {
        // A host that lets a whole run lack half of its tests, or all of them.
        string[] orders = Orders[..2], payments = threshold == 1.0 ? Payments[1..] : Payments[..2];
        for (var n = 1; n <= 3; n++)
        {
            RecordAlone(onCi, null, 2 * n - 1, "PP", orders, "orders");
            RecordAlone(onCi, null, 2 * n, "FP", payments, "payments");
        }
        var (roster, run) = onCi ? Built(Suite, 7, "PP", orders, newlyFound: true) : Local(Suite, 7, "PP", orders, "orders", newlyFound: true);

        var verdicts = HistoryAnalyzer.Analyse(Held(), roster, run, new HistoryAnalysisOptions { MinRuns = 2, PartialThreshold = threshold });

        Assert.Equal(new[] { 1, 3, 5 }.Select(n => AloneId(onCi, n, "orders")), RunIds(verdicts));
        Assert.Empty(verdicts.Absent);
    }

    [Theory]
    [InlineData(false, 6)]
    [InlineData(true, 11)]
    public void What_the_host_said_of_a_run_stands_in_a_ledger_of_one_project(bool partial, int count)
    {
        // `HistoryPartialRun`: four of ten tests deleted, and said to be a whole run; one of twelve left out, and said to be none. No other
        // project's run was ever in front of these, so there is nothing to judge again.
        string[] twelve = [.. Enumerable.Range(1, 12).Select(i => $"Does thing {i:00}")];
        RecordLocal(null, 1, new string('P', partial ? 12 : 10), partial ? twelve : twelve[..10], "orders");
        RecordLocal(null, 2, new string('P', count), twelve[..count], "orders", partial: partial);

        var verdicts = ReadLocal(3, new string('P', count), twelve[..count], "orders");

        Assert.Equal([false, partial], verdicts.Runs.SkipLast(1).Select(run => run.Partial));
        Assert.Equal(partial ? 1 : 0, verdicts.Absent.Count);
    }

    [Fact]
    public void A_run_judged_against_a_line_that_held_one_test_of_another_project_is_judged_again()
    {
        // One test of eleven was another's, which is next to none. The run after it lacked that one and one of its own: two of eleven, and of its own one of ten.
        string[] ten = [.. Enumerable.Range(1, 10).Select(i => $"Does thing {i:00}")];
        RecordFolded(1, Built(null, 1, new string('P', 10), ten, false), Built(null, 1, "P", ["Bills"], false));
        Record(null, 2, new string('P', 9), ten[..9], partial: true);

        Assert.Equal([false, false, false], Read(3, new string('P', 10), ten).Runs.Select(run => run.Partial));
    }

    [Fact]
    public void Off_CI_a_run_of_one_test_two_projects_have_does_not_say_whose_its_folder_is()
    {
        // All there is of another project in a folder of its own, and in the one two projects are built into: a test this one has too.
        RecordLocal(null, 1, "PPP", Orders, "mine");
        RecordLocal(null, 2, "F", Payments[..1], "their payments");
        Assert.Equal([Local(1, "mine")], RunIds(ReadLocal(3, "PPP", Orders, "mine")));
        Assert.Equal([Local(1, "mine")], RunIds(ReadLocal(3, "P", Orders[..1], "mine")));

        RecordLocal(null, 4, "PPP", Orders, "out");
        RecordLocal(null, 5, "F", Payments[..1], "out");
        RecordLocal("Payments.Tests", 6, "FPP", Payments, "out", newlyFound: true);
        Assert.Equal([Local(1, "mine"), Local(4, "out")], RunIds(ReadLocal(7, "PPP", Orders, "out")));
    }

    [Fact]
    public void Tests_deleted_since_do_not_hide_a_projects_runs_from_a_new_folder()
    {
        // A third of what the teammate's folder last held is gone, which is more than a whole run may lack.
        RecordLocal(null, 1, "PPPP", [.. Orders, "Sends a fax"], "a teammate's");
        RecordLocal(null, 2, "FPP", Payments, "another project of theirs");

        Assert.Equal([Local(1, "a teammate's")], RunIds(ReadLocal(3, "PPP", Orders, "mine")));
    }

    [Fact]
    public void A_repository_of_many_projects_is_read_a_whole_window_back()
    {
        // Six projects' lines in turn: the window is this project's runs, not a window of everybody's.
        string[][] projects = [.. Enumerable.Range(0, 5).Select(p => new[] { "Handles the message", $"Does {p}", $"Also does {p}" }), Orders];
        for (var n = 0; n < 48; n++)
            RecordLocal(null, n + 1, n is 5 ? "FPP" : "PPP", projects[n % 6], "project " + n % 6);

        var verdicts = ReadLocal(60, "PPP", Orders, "project 5", window: 10);

        Assert.Equal(8, verdicts.RunsRecorded);
        Assert.Equal("FPPPPPPPP", verdicts.Scenarios[0].Series);
    }

    // ── What the ledger's line says ────────────────────────────

    [Fact]
    public void The_earlier_ids_go_on_one_line_of_a_stream()
    {
        Record(null, 1, "PPP", Orders);
        Record(Suite, 2, "PPP", Orders, newlyFound: true);
        Record(Suite, 3, "PPP", Orders, newlyFound: true);
        Record(Suite, 4, "PPPP", [.. Orders, "Cancels the order"], newlyFound: true);

        var runs = Held().Runs(Suite);

        Assert.Equal(Orders.Select(Unscoped).Order(StringComparer.Ordinal), runs[0].Aliases!.Keys.Order(StringComparer.Ordinal));
        Assert.Null(runs[1].Aliases);
        // A scenario added since was in no run recorded without a suite, so no reader needs what its id would have been.
        Assert.Null(runs[2].Aliases);
        // And a run read back from the ledger, whose own line has none, still reads what came before the name.
        Assert.Equal(2, HistoryAnalyzer.Analyse(Held(), Held().Roster(runs[1].RosterHash)!, runs[1], new HistoryAnalysisOptions { Window = 50, MinRuns = 2 }).RunsRecorded);
    }

    [Fact]
    public void What_a_filtered_first_run_could_not_say_the_next_one_does()
    {
        Record(null, 1, "PPP", Orders);
        Record(Suite, 2, "P", Orders[..1], newlyFound: true, partial: true);
        Record(Suite, 3, "PPP", Orders, newlyFound: true);

        var runs = Held().Runs(Suite);

        Assert.Equal([Unscoped(Orders[0])], runs[0].Aliases!.Keys);
        Assert.Equal(Orders[1..].Select(Unscoped).Order(StringComparer.Ordinal), runs[1].Aliases!.Keys.Order(StringComparer.Ordinal));
        Assert.Empty(Read(4, "PPP", Orders, newlyFound: false).Absent);
    }

    [Fact]
    public void No_ids_are_written_where_no_run_went_without_a_suite()
    {
        Record(Suite, 1, "PPP", Orders, newlyFound: true);
        Record(Suite, 2, "PPP", Orders, newlyFound: true);
        // Nor for another project's: Payments, on the old version still.
        Record(null, 3, "PPP", Payments);
        Record(Suite, 4, "PPP", Orders, newlyFound: true);

        Assert.All(Held().Runs(Suite), run => Assert.Null(run.Aliases));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void A_project_made_since_from_a_template_says_no_ids_that_were_anothers(int legs)
    {
        // Its few tests have the names of some of Orders'. Asked what it would read were there no other suite, it took Orders' runs for its own and
        // said that its tests had had those ids. A line is believed, so Orders' quarantine hid its breaks, for good.
        string[] template = ["Responds", "Serves the docs"], orders = [.. Orders, .. template], returns = [.. template, "Returns an order"];
        for (var n = 1; n <= 4; n++)
            RecordFolded(n, [.. Enumerable.Range(0, legs).Select(_ => Built(n == 4 ? Suite : null, n, "PPPPP", orders, newlyFound: n == 4))]);
        for (var n = 5; n <= 7; n++)
            Record("Returns.Tests", n, "PPP", returns, newlyFound: true);

        var broke = Read(8, "FPP", returns, suite: "Returns.Tests", quarantine: SetAside((Unscoped("Responds"), "flaky upstream"))).Scenarios[0];

        Assert.All(Held().Runs("Returns.Tests"), run => Assert.Null(run.Aliases));
        Assert.Null(broke.Quarantine);
        Assert.Equal([HistoryVerdictKind.Broke], broke.Verdicts);
    }

    [Fact]
    public void A_project_made_in_the_commit_of_the_upgrade_says_no_ids_that_were_anothers()
    {
        // It has run beside Orders since that one's suite was found, and never before. What the lines from before hold twice is on both legs of Orders, and no copy is left for it.
        string[] template = ["Responds", "Serves the docs"], orders = [.. Orders, .. template];
        HistoryBuildResult Leg(int n) => Built(n == 4 ? Suite : null, n, "PPPPP", orders, newlyFound: n == 4);
        for (var n = 1; n <= 3; n++)
            RecordFolded(n, Leg(n), Leg(n));
        RecordFolded(4, Leg(4), Leg(4), Built("Returns.Tests", 4, "PPP", [.. template, "Returns an order"], newlyFound: true));

        Assert.Equal(5, Held().LatestRun(Suite)!.Aliases!.Count);
        Assert.Null(Held().LatestRun("Returns.Tests")!.Aliases);
    }

    [Fact]
    public void The_second_copy_of_a_test_on_another_projects_line_is_that_ones_other_leg()
    {
        // Orders ran on one framework at first, on two since, and once only the tests a template put into both projects. Returns has a workflow of its own, and one commit upgraded both.
        _commitOf = n => n == 6 ? 5 : n;
        string[] template = ["Responds", "Serves the docs"], orders = [.. Orders, .. template], returns = [.. template, "Returns an order"];
        HistoryBuildResult Leg(int n, string[] names) => Built(n == 5 ? Suite : null, n, new string('P', names.Length), names, newlyFound: n == 5);
        RecordFolded(1, Leg(1, orders), Leg(1, orders));
        RecordFolded(10, Leg(10, orders));
        Record(null, 2, "FPP", returns);
        RecordFolded(3, Leg(3, template), Leg(3, template));
        Record(null, 4, "FPP", returns);
        RecordFolded(5, Leg(5, orders), Leg(5, orders));

        Assert.Equal(["gh:9002:1", "gh:9004:1"], RunIds(Read(6, "FPP", returns, suite: "Returns.Tests")));
    }

    [Fact]
    public void A_test_a_project_got_since_says_no_id_that_was_anothers()
    {
        // Returns was there before, and says what the id of its own test was. The template's tests it got later, and Orders had those names all along.
        string[] template = ["Responds", "Serves the docs"], orders = [.. Orders, .. template], returns = ["Returns an order", .. template];
        Record(null, 1, "P", returns[..1]);
        for (var n = 2; n <= 5; n++)
            Record(n == 5 ? Suite : null, n, "PPPPP", orders, newlyFound: n == 5);
        Record("Returns.Tests", 6, "P", returns[..1], newlyFound: true);
        Record("Returns.Tests", 7, "PPP", returns, newlyFound: true);

        var broke = Read(8, "PFP", returns, suite: "Returns.Tests", quarantine: SetAside((Unscoped("Responds"), "flaky upstream"))).Scenarios[1];

        Assert.Equal([Unscoped("Returns an order")], Held().Runs("Returns.Tests").SelectMany(run => run.Aliases?.Keys ?? []));
        Assert.Null(broke.Quarantine);
    }

    [Fact]
    public void A_project_made_since_reads_no_run_of_a_few_tests_another_had_under_its_names()
    {
        // Two tests of twelve, run alone: as much of Returns as there could be, and so small a part of Orders that this had no better claim to them.
        string[] template = ["Responds", "Serves the docs"], orders = [.. Enumerable.Range(1, 10).Select(i => $"Handles message {i}"), .. template];
        Record(null, 1, new string('P', 12), orders);
        Record(null, 2, "FP", template, partial: true);
        Record(Suite, 3, new string('P', 12), orders, newlyFound: true);

        Assert.Equal(0, Read(4, "FPP", [.. template, "Returns an order"], suite: "Returns.Tests").RunsRecorded);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_copy_more_of_one_test_does_not_put_a_project_made_since_on_a_line(bool ofAnIngest)
    {
        // An ingest that has no suite has a test of that name as well; or the line is of one test alone, on the two legs that the whole runs show.
        string[] orders = [.. Orders, "Responds", "Serves the docs"], returns = ["Responds", "Serves the docs", "Returns an order"];
        for (var n = 1; n <= 4; n++)
        {
            var (suite, names) = (n == 4 ? Suite : null, ofAnIngest || n != 2 ? orders : ["Responds"]);
            var leg = Built(suite, n, new string('P', names.Length), names, newlyFound: n == 4);
            RecordFolded(n, ofAnIngest ? [leg, Built(null, n, "PP", ["Responds", "Opens the shop"], false)] : [leg, leg]);
        }
        Record("Returns.Tests", 5, "PPP", returns, newlyFound: true);

        Assert.Null(Held().LatestRun("Returns.Tests")!.Aliases);
    }

    [Fact]
    public void A_project_that_was_there_before_says_its_ids_whoever_said_them_first()
    {
        // The small one of a job has no test the other has not, and is upgraded after it. The line holds each of its tests twice: one copy is its.
        string[] smoke = ["Responds", "Serves the docs"], orders = [.. Orders, .. smoke];
        for (var n = 1; n <= 4; n++)
            RecordFolded(n, Built(null, n, "PP", smoke, false), Built(n == 4 ? Suite : null, n, "PPPPP", orders, newlyFound: n == 4));
        Record("A.Smoke.Tests", 5, "PP", smoke, newlyFound: true);

        Assert.Equal(smoke.Select(Unscoped).Order(StringComparer.Ordinal), Held().LatestRun("A.Smoke.Tests")!.Aliases!.Keys.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void A_branch_made_since_carries_no_earlier_ids_and_the_one_that_upgrades_does()
    {
        Record(null, 1, "PPP", Orders);
        HistoryRun LineOf(HistoryBuildResult built) => Held().For(built.Run, built.Roster).LineOf(built.Run, [built.Run.Stream, "main"], 50, null);

        Assert.Equal(3, LineOf(Built(Suite, 2, "PPP", Orders, newlyFound: true, "upgrade")).Aliases!.Count);

        Record(Suite, 3, "PPP", Orders, newlyFound: true);
        Assert.Null(LineOf(Built(Suite, 4, "PPP", Orders, newlyFound: true, "later")).Aliases);
    }

    [Fact]
    public void Ids_that_changed_for_another_reason_stay_on_the_line_that_needs_them()
    {
        // What a later release changes an id's computation to is written by the same rule (#192 R1, Q15), whichever suite.
        const string Old = "01d0000000000001";
        var roster = HistoryRoster.Create(Suite, [new HistoryRosterEntry(Old, "Pays", "Messages", null)]);
        Assert.Equal(HistoryAppendOutcome.Appended, HistoryLedgerWriter.Append(Ledger, roster, Built(Suite, 1, "P", ["Pays"], newlyFound: false).Run with { RosterHash = roster.Hash }, "test").Outcome);
        var (_, now) = Built(Suite, 2, "P", ["Pays"], newlyFound: false);
        var changed = now with { Aliases = new Dictionary<string, string> { [Old] = "new", ["01d0000000000002"] = "never recorded" } };

        Assert.Equal([Old], Held().LineOf(changed, ["main"], 50, null).Aliases!.Keys);

        // Once in a ledger, whichever branch's line says it: what an id was is the same for all of them.
        var pullRequest = Built(Suite, 3, "P", ["Pays"], newlyFound: false, "pr/1");
        Append(pullRequest with { Run = pullRequest.Run with { Aliases = new Dictionary<string, string> { [Old] = pullRequest.Roster.Ids[0] } } }, false, Now);
        var second = Built(Suite, 4, "P", ["Pays"], newlyFound: false, "pr/1");
        Assert.Null(Held().LineOf(second.Run with { Aliases = changed.Aliases }, ["pr/1", "main"], 50, null).Aliases);
        // And whoever reads that second run against main, whose lines say nothing of it, knows it from there.
        Assert.Equal("PP", HistoryAnalyzer.Analyse(Held(), second.Roster, second.Run, new HistoryAnalysisOptions { Branch = "main" }).Scenarios[0].Series);
    }

    [Fact]
    public void The_first_line_of_a_suite_says_the_ids_of_every_branch()
    {
        // The upgrade was pushed to a branch before it was merged. That branch has no run from before, and main has: nothing said what main's
        // ids were when the test was renamed by the id of that run's report, and main's next run read a known failure as a new one.
        Record(null, 1, "PPP", Orders);
        Record(null, 2, "FPP", Orders);
        Record(Suite, 3, "FPP", Orders, newlyFound: true, branch: "upgrade");
        Assert.Equal(3, Held().Runs(Suite)[0].Aliases?.Count);
        var aliases = new HistoryAliases();
        aliases.Add(ScenarioStableId.Compute(Suite, "Messages", Orders[0]), ScenarioStableId.Compute(Suite, "Messages", "Takes the message"));

        var verdicts = Read(4, "FPP", ["Takes the message", .. Orders[1..]], aliases: aliases);

        Assert.Equal(["gh:9001:1", "gh:9002:1"], RunIds(verdicts));
        Assert.Contains("failing since gh:9002:1", verdicts.Scenarios[0].Evidence, StringComparison.Ordinal);
        // And main's first line has nothing to add.
        Record(Suite, 5, "FPP", Orders, newlyFound: true);
        Assert.Null(Held().Runs(Suite)[1].Aliases);
    }

    [Fact]
    public void Ids_are_not_written_for_runs_no_reader_looks_at_any_more()
    {
        for (var n = 1; n <= 3; n++)
            Record(null, n, "PPP", Orders);
        for (var n = 4; n <= 6; n++)
            Record(Suite, n, "PPP", Orders);
        var built = Built(Suite, 7, "PPP", Orders, newlyFound: true);
        int Said(int window) => Held().For(built.Run, built.Roster).LineOf(built.Run, ["main"], window, null).Aliases?.Count ?? 0;

        Assert.Equal((3, 0), (Said(4), Said(3)));
        // A line a merge left twice is one run of the window.
        LeftTwice();
        Assert.Equal((3, 0), (Said(4), Said(3)));
    }

    [Fact]
    public void Ids_are_written_for_a_quiet_branch_however_many_runs_another_has_had_since()
    {
        // Each branch has a window of its own.
        Record(null, 1, "PPP", Orders, branch: "release");
        for (var n = 2; n <= 6; n++)
            Record(Suite, n, "PPP", Orders);
        var built = Built(Suite, 7, "PPP", Orders, newlyFound: true);

        Assert.Equal(3, Held().For(built.Run, built.Roster).LineOf(built.Run, ["main"], 3, null).Aliases?.Count);
    }

    // ── Who else reads it ──────────────────────────────────────

    [Fact]
    public void A_pull_request_reads_the_branch_it_targets_as_that_branch_was_recorded()
    {
        // The pull request that brings the new version: its own stream is empty, main's lines have no suite.
        Record(null, 1, "PPP", Orders);
        Record(null, 2, "PFP", Orders);

        var verdicts = Read(3, "PFP", Orders, branch: "upgrade", against: "main");
        Assert.Equal(2, verdicts.RunsRecorded);
        Assert.Contains(HistoryVerdictKind.Failing, verdicts.Scenarios[1].Verdicts);

        // Recorded, and merged: the target's next run reads the target's own lines, not the pull request's.
        Append(Built(Suite, 3, "PFP", Orders, newlyFound: true, "upgrade"), false, Now, null, "main");
        Assert.Equal(["gh:9001:1", "gh:9002:1"], RunIds(Read(4, "PFP", Orders)));
        // A report of the pull request read later, which does not say its ids itself: its own line does.
        Assert.Equal(2, Read(3, "PFP", Orders, newlyFound: false, branch: "upgrade", against: "main").RunsRecorded);
    }

    [Fact]
    public void A_ledger_of_one_project_still_needs_no_suite_named()
    {
        Record(null, 1, "PPP", Orders);
        Record(null, 2, "FPP", Orders);
        Record(Suite, 3, "FPP", Orders, newlyFound: true);

        Assert.Equal(0, Ask().Exit);
        Assert.Contains("failing since gh:9002:1", Ask().Out, StringComparison.Ordinal);
        var previous = Ask("--run", "previous");
        Assert.Equal(0, previous.Exit);
        Assert.Contains("run gh:9002:1", previous.Out, StringComparison.Ordinal);
        Assert.Contains("broke", previous.Out, StringComparison.Ordinal);
        Assert.Contains("run gh:9001:1", Ask("--run", "9001").Out, StringComparison.Ordinal);
        // Asked for by name it is the same history.
        Assert.Contains("run gh:9002:1", Ask("--suite", Suite, "--run", "previous").Out, StringComparison.Ordinal);
    }

    [Fact]
    public void A_ledger_whose_lines_hold_another_projects_tests_too_needs_a_suite_named()
    {
        // The other project has not run on the new version, so its suite is not in the file, and its results are.
        var folded = Folded(1, "PPP", "FPP");
        Assert.Equal(HistoryAppendOutcome.Appended, HistoryLedgerWriter.Append(Ledger, folded.Roster, folded.Run, "test").Outcome);
        Record(Suite, 2, "PPP", Orders, newlyFound: true);

        Assert.Equal(2, Ask().Exit);
        Assert.Equal(0, Ask("--suite", Suite).Exit);
    }

    [Fact]
    public void A_run_this_version_recorded_without_a_suite_still_needs_one_named()
    {
        Record(null, 1, "PPP", Orders);
        Record(Suite, 2, "PPP", Orders, newlyFound: true);
        Record(null, 3, "PPP", Payments, by: Now);

        var (exit, text) = Ask();

        Assert.Equal(2, exit);
        Assert.Contains("name one with --suite", text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_ledger_with_a_run_of_another_project_of_the_same_tests_needs_a_suite_named()
    {
        // Not upgraded yet, and in one run of CI with the suite: so its line is none of this project's, whatever it holds.
        Record(null, 1, "PPP", Orders);
        Record(Suite, 2, "PPP", Orders, newlyFound: true);
        Record(null, 2, "FPP", Orders);

        Assert.Equal(2, Ask().Exit);
        Assert.Equal(0, Ask("--suite", Suite).Exit);
    }

    [Fact]
    public void The_runs_without_a_suite_are_told_without_the_tests_of_a_project_that_has_its_own()
    {
        for (var n = 1; n <= 3; n++)
            RecordBoth(n, n == 3 ? "FPP" : "PPP", upgraded: false);
        RecordBoth(4, "FPP", upgraded: true);

        var (exit, text) = Ask("--suite", HistorySuites.Name(null));

        Assert.Equal(0, exit);
        Assert.Contains("run gh:9004:1", text, StringComparison.Ordinal);
        Assert.DoesNotContain(Orders[0], text, StringComparison.Ordinal);
        Assert.DoesNotContain("partial", text, StringComparison.Ordinal);
        Assert.Contains("run gh:9003:1", Ask("--suite", HistorySuites.Name(null), "--run", "previous").Out, StringComparison.Ordinal);
    }

    [Fact]
    public void Asked_without_a_report_the_newest_run_is_the_projects_whichever_kind_of_line_it_is_on()
    {
        // The upgrade was taken back, or somebody else has not taken it yet: the newest run is on a line without a suite, and fails.
        Record(null, 1, "PPP", Orders);
        Record(Suite, 2, "PPP", Orders, newlyFound: true);
        Record(null, 3, "FPP", Orders);

        var (exit, text) = Ask();

        Assert.Equal(0, exit);
        Assert.Contains("run gh:9003:1", text, StringComparison.Ordinal);
        Assert.Contains("1 broke", text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_run_from_before_asked_for_by_name_is_partial_by_its_own_project()
    {
        // The line of both projects was a partial one, as one of them did not run. This one did, whole.
        string[] four = [.. Orders, "Cancels the order"];
        RecordFolded(1, Built(null, 1, "PPPP", four, false), Built(null, 1, "PPP", ["Bills", "Refunds", "Reminds"], false));
        var folded = HistoryFold.Fold([.. new[] { Built(null, 2, "PPPP", four, false), Built(null, 2, "P", ["Bills"], false) }.Select(shard => new HistoryFragment(HistoryFormat.Version, shard.Roster, shard.Run))]).Single();
        Assert.Equal(HistoryAppendOutcome.Appended, HistoryLedgerWriter.Append(Ledger, folded.Roster, folded.Run with { Partial = true }, "test").Outcome);
        Record(Suite, 3, "PPPP", four, newlyFound: true);

        var asked = Ask("--suite", Suite, "--run", "gh:9002:1");

        Assert.Equal(0, asked.Exit);
        Assert.DoesNotContain("partial", asked.Out, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("previous")]
    [InlineData("gh:9002:1")]
    public void A_run_from_before_asked_for_by_name_is_judged_as_the_runs_after_it_are_told_of_it(string asked)
    {
        // The other project has its suite since, so this one is alone on its line, and lacked half of the last whole one.
        RecordFolded(1, Built(null, 1, "PPP", Orders, false), Built(null, 1, "PPP", ["Bills", "Refunds", "Reminds"], false));
        Record(null, 2, "FPP", Orders, partial: true);
        Record(Suite, 3, "FPP", Orders, newlyFound: true);

        var (exit, text) = Ask("--suite", Suite, "--run", asked);

        Assert.Equal(0, exit);
        Assert.Contains("run gh:9002:1", text, StringComparison.Ordinal);
        Assert.Contains("1 broke", text, StringComparison.Ordinal);
        Assert.DoesNotContain("partial", text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_partial_run_from_before_asked_for_by_name_is_partial_beside_another_project_too()
    {
        // The second of two in a row, so that the last whole run is not the one in front of it.
        RecordFolded(1, Built(null, 1, "PPP", Orders, false), Built(null, 1, "PPP", ["Bills", "Refunds", "Reminds"], false));
        Record(null, 2, "P", Orders[..1], partial: true);
        Record(null, 3, "P", Orders[..1], partial: true);
        Record(Suite, 4, "PPP", Orders, newlyFound: true);

        Assert.Contains("this run is partial", Ask("--suite", Suite, "--run", "gh:9003:1").Out, StringComparison.Ordinal);
    }

    [Fact]
    public void What_the_host_said_of_a_run_from_before_is_said_when_it_is_asked_for_by_name()
    {
        // One of twelve left out, and called partial by `HistoryPartialRun`. No other project is in the file.
        string[] twelve = [.. Enumerable.Range(1, 12).Select(i => $"Handles message {i}")];
        Record(null, 1, new string('P', 12), twelve);
        Record(null, 2, new string('P', 11), twelve[..11], partial: true);
        Record(Suite, 3, new string('P', 12), twelve, newlyFound: true);

        Assert.Contains("this run is partial", Ask("--suite", Suite, "--run", "gh:9002:1").Out, StringComparison.Ordinal);
    }

    [Fact]
    public void A_small_run_from_before_does_not_make_a_ledger_of_one_project_two()
    {
        Record(null, 1, "PPP", Orders);
        Record(null, 2, "P", Orders[..1], partial: true);
        Record(Suite, 3, "PPP", Orders, newlyFound: true);

        Assert.Equal(0, Ask().Exit);
    }

    [Fact]
    public void A_scenario_of_a_run_from_before_is_found_by_the_id_its_report_showed()
    {
        Record(null, 1, "PPP", Orders);
        Record(null, 2, "FPP", Orders);
        Record(Suite, 3, "FPP", Orders, newlyFound: true);

        foreach (var run in new[] { "gh:9002:1", "gh:9003:1" })
        {
            var (exit, text) = Ask("--run", run, "--sid", Unscoped(Orders[0]));
            Assert.True(exit == 0, text);
            Assert.Contains(Orders[0], text, StringComparison.Ordinal);
        }
        Assert.Equal(2, Ask("--run", "gh:9002:1", "--sid", "0123456789abcdef").Exit);
    }

    private (int Exit, string Out) Ask(params string[] args)
    {
        var (@out, error) = (new StringWriter(), new StringWriter());
        return (Kronikol.Query.QueryCommand.Run(["history", "--history", Ledger, .. args], @out, error), @out.ToString() + error);
    }

    // ── Renames ────────────────────────────────────────────────

    /// <summary>What <c>kronikol history rename</c> writes while neither project has a suite: every project's test of that name has the id.</summary>
    private static HistoryAliases Renamed(string from, string to)
    {
        var aliases = new HistoryAliases();
        aliases.Add(Unscoped(from), Unscoped(to));
        return aliases;
    }

    private static readonly string[] PaymentsRenamed = ["Takes the message", .. Payments[1..]];

    [Fact]
    public void A_test_renamed_in_one_project_is_not_renamed_in_another_that_has_one_of_its_name()
    {
        RecordLocal(null, 1, "PPP", Orders, "orders");
        RecordLocal(null, 2, "PPP", Payments, "payments");
        RecordLocal(null, 3, "FPP", Orders, "orders");
        var aliases = Renamed("Handles the message", "Takes the message");
        var quarantine = new HistoryQuarantineList();
        quarantine.Add(Unscoped("Handles the message"), "ticket 123", "me", new DateOnly(2026, 11, 1), null);

        var orders = ReadLocal(4, "FPP", Orders, "orders", quarantine: quarantine, aliases: aliases);
        var payments = ReadLocal(5, "PPP", PaymentsRenamed, "payments", "Payments.Tests", quarantine: quarantine, aliases: aliases);

        Assert.Equal("PFF", orders.Scenarios[0].Series);
        Assert.Contains(HistoryVerdictKind.Failing, orders.Scenarios[0].Verdicts);
        Assert.Empty(orders.Absent);
        Assert.Equal("PP", payments.Scenarios[0].Series);
        Assert.Empty(payments.Absent);
        // Set aside before either had a suite, under the one id both had: the test that still has the name is. A rename never moved one.
        Assert.Equal("ticket 123", orders.Scenarios[0].Quarantine?.Reason);
        Assert.Null(payments.Scenarios[0].Quarantine);
    }

    [Fact]
    public void A_line_folded_after_a_rename_says_whose_each_of_the_two_tests_is()
    {
        var before = Folded(1, "FPP", "PPP");
        Assert.Equal(HistoryAppendOutcome.Appended, HistoryLedgerWriter.Append(Ledger, before.Roster, before.Run, "test").Outcome);
        var after = Folded(2, "FPP", "PPP", asPayments: PaymentsRenamed);
        Assert.Equal(HistoryAppendOutcome.Appended, HistoryLedgerWriter.Append(Ledger, after.Roster, after.Run, "test").Outcome);
        var aliases = Renamed("Handles the message", "Takes the message");

        var orders = Read(3, "FPP", Orders, aliases: aliases);
        var payments = Read(3, "PPP", PaymentsRenamed, aliases: aliases, suite: "Payments.Tests");

        // The first line holds one name twice, and does not say which failed. The second holds both names.
        Assert.Equal("?FF", orders.Scenarios[0].Series);
        Assert.Equal("?PP", payments.Scenarios[0].Series);
        Assert.Equal(100, payments.Scenarios[0].Points[1].DurationMs);
        Assert.Equal(3, payments.Runs[1].Total);

        // Renamed once more: the second line holds the name in between, and still Orders' first one.
        aliases.Add(Unscoped("Takes the message"), Unscoped("Accepts the message"));
        Assert.Equal("?PP", Read(3, "PPP", ["Accepts the message", .. Payments[1..]], aliases: aliases, suite: "Payments.Tests").Scenarios[0].Series);
        Assert.Equal("?FF", Read(3, "FPP", Orders, aliases: aliases).Scenarios[0].Series);
    }

    [Fact]
    public void A_renamed_test_that_fails_outside_a_run_is_called_what_it_was_called_last()
    {
        // The two lines hold the same tests, by the ids those have now, and differ in a name.
        string[] renamed = ["Takes the message", .. Orders[1..]];
        RecordLocal(null, 1, "FPP", Orders, "orders");
        RecordLocal(null, 2, "FPP", renamed, "orders");
        var (roster, run) = Local(Suite, 3, "P", Orders[1..2], "orders", newlyFound: true);
        var ledger = Held().For(run, roster, Renamed("Handles the message", "Takes the message"));

        // Asked as a run in process asks, before its verdicts.
        Assert.True(ledger.HasLinesOf(Suite));

        Assert.Equal("Takes the message", Assert.Single(HistoryAnalyzer.Analyse(ledger, roster, run, new HistoryAnalysisOptions { MinRuns = 2 }).FailingOutside).Name);
    }

    [Fact]
    public void A_test_renamed_with_the_upgrade_is_known_by_its_new_name_to_a_run_without_it()
    {
        // No run was recorded with the new name and no suite, so only the first line of the suite can say what that id is now. It has to, or
        // a run of other tests reads the renamed one as failing still under the name it had.
        var aliases = Renamed("Handles the message", "Takes the message");
        string[] renamed = ["Takes the message", .. Orders[1..]];
        Record(null, 1, "FPP", Orders);
        Record(Suite, 2, "PPP", renamed, newlyFound: true, aliases: aliases);

        var verdicts = Read(3, "P", renamed[1..2], aliases: aliases);

        Assert.True(verdicts.Partial);
        Assert.Equal(["gh:9001:1", "gh:9002:1"], RunIds(verdicts));
        Assert.Empty(verdicts.FailingOutside);
    }

    [Theory]
    [InlineData("orders", false)]
    [InlineData(null, false)]
    [InlineData("orders", true)]
    [InlineData(null, true)]
    public void A_name_given_up_by_a_rename_and_taken_by_a_new_test_is_each_ones_in_its_time(string? folder, bool bothReports)
    {
        // "Handles the message" was renamed "Takes the message", and later a new test had the old name.
        string[] renamed = ["Takes the message", .. Orders[1..]];
        string[] both = ["Handles the message", .. renamed];
        void Ran(int n, string results, string[] names)
        {
            if (folder is null) Record(null, n, results, names);
            else RecordLocal(null, n, results, names, folder);
        }
        Ran(1, "FPP", Orders);
        Ran(2, "FPP", renamed);
        Ran(3, "PFPP", both);
        var aliases = Renamed("Handles the message", "Takes the message");
        if (bothReports)
        {
            // The rename was written after the upgrade: the old id from a report before it, and the new one from one after.
            aliases = new HistoryAliases();
            aliases.Add(Unscoped("Handles the message"), ScenarioStableId.Compute(Suite, "Messages", "Takes the message"));
        }

        var verdicts = folder is null ? Read(4, "PFPP", both, aliases: aliases) : ReadLocal(4, "PFPP", both, folder, aliases: aliases);

        Assert.Equal("PP", verdicts.Scenarios[0].Series);
        Assert.Equal("FFFF", verdicts.Scenarios[1].Series);
        Assert.Empty(verdicts.Absent);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Renames_of_two_projects_that_follow_one_another_are_each_ones_own(bool onCi)
    {
        // Payments gave up "Handles the message" for "Takes the message". Orders then renamed a test of its own to the name that was free: in
        // the file its id leads on to Payments', and its own runs say that it stops before.
        string[] accepts = ["Accepts the message", .. Orders[1..]];
        RecordAlone(onCi, null, 1, "PPP", accepts, "orders");
        RecordAlone(onCi, null, 2, "FPP", accepts, "orders");
        RecordAlone(onCi, null, 3, "PPP", Payments, "payments");
        RecordAlone(onCi, null, 4, "PPP", PaymentsRenamed, "payments");
        var aliases = Renamed("Handles the message", "Takes the message");
        aliases.Add(Unscoped("Accepts the message"), Unscoped("Handles the message"));

        var verdicts = onCi ? Read(5, "FPP", Orders, aliases: aliases) : ReadLocal(5, "FPP", Orders, "orders", aliases: aliases);

        Assert.Equal([AloneId(onCi, 1, "orders"), AloneId(onCi, 2, "orders")], RunIds(verdicts));
        Assert.Equal("PFF", verdicts.Scenarios[0].Series);
        Assert.False(verdicts.Partial);
        Assert.Empty(verdicts.Absent);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_test_renamed_and_renamed_back_keeps_its_history(bool onCi)
    {
        RecordAlone(onCi, null, 1, "PPP", Orders, "orders");
        RecordAlone(onCi, null, 2, "FPP", ["Takes the message", .. Orders[1..]], "orders");
        RecordAlone(onCi, null, 3, "FPP", ["Takes the message", .. Orders[1..]], "orders");
        var aliases = Renamed("Handles the message", "Takes the message");
        aliases.Add(Unscoped("Takes the message"), Unscoped("Handles the message"));

        var verdicts = onCi ? Read(4, "FPP", Orders, aliases: aliases) : ReadLocal(4, "FPP", Orders, "orders", aliases: aliases);

        Assert.Equal("PFFF", verdicts.Scenarios[0].Series);
        Assert.False(verdicts.Partial);
        Assert.Empty(verdicts.Absent);
    }

    // ── Quarantine ─────────────────────────────────────────────

    [Fact]
    public void A_quarantine_made_again_ends_when_it_says_so()
    {
        // The entry from before had no end, and held again once the one made in its place had lapsed.
        for (var n = 1; n <= 3; n++)
            Record(null, n, "PPP", Orders);
        Record(Suite, 4, "PPP", Orders, newlyFound: true);
        var list = SetAside((Unscoped(Orders[0]), "before"));
        list.Add(ScenarioStableId.Compute(Suite, "Messages", Orders[0]), "until the queue is fixed", null, new DateOnly(2026, 11, 1), new DateOnly(2026, 12, 2));

        Assert.Equal("until the queue is fixed", Read(5, "FPP", Orders, quarantine: list).Scenarios[0].Quarantine?.Reason);
        Assert.Null(Read(24 * 5, "FPP", Orders, quarantine: list).Scenarios[0].Quarantine);
    }

    private static HistoryQuarantineList SetAside(params (string Id, string Reason)[] entries)
    {
        var quarantine = new HistoryQuarantineList();
        foreach (var (id, reason) in entries)
            quarantine.Add(id, reason, "me", new DateOnly(2026, 11, 1), null);
        return quarantine;
    }

    [Fact]
    public void A_quarantine_is_of_the_test_that_has_the_name_and_not_of_one_that_gave_it_up()
    {
        // Before the upgrade "Pays" was renamed "Pays by card", a new test took the name "Pays", and was set aside. The renamed one breaks: the
        // gate must see it, and must not trip on the other.
        string[] both = ["Pays by card", "Pays", .. Orders[1..]];
        Record(null, 1, "PPP", ["Pays", .. Orders[1..]]);
        Record(null, 2, "PPPP", both);
        var aliases = Renamed("Pays", "Pays by card");

        var verdicts = Read(3, "FFPP", both, quarantine: SetAside((Unscoped("Pays"), "ticket 123")), aliases: aliases);

        Assert.Equal([HistoryVerdictKind.Broke], verdicts.Scenarios[0].Verdicts);
        Assert.Equal("ticket 123", verdicts.Scenarios[1].Quarantine?.Reason);
    }

    [Fact]
    public void A_quarantine_does_not_follow_a_rename_into_a_run_without_the_test_that_has_the_name_now()
    {
        // No upgrade in this one: a shard, or a filtered run, of a suite that always had its name.
        var aliases = new HistoryAliases();
        aliases.Add(ScenarioStableId.Compute(Suite, "Messages", "Pays"), ScenarioStableId.Compute(Suite, "Messages", "Pays by card"));
        Record(Suite, 1, "PPPP", ["Pays by card", "Pays", .. Orders[1..]]);

        var verdicts = Read(2, "FP", ["Pays by card", Orders[1]], newlyFound: false, quarantine: SetAside((ScenarioStableId.Compute(Suite, "Messages", "Pays"), "ticket 123")), aliases: aliases);

        Assert.Equal([HistoryVerdictKind.Broke], verdicts.Scenarios[0].Verdicts);
    }

    [Fact]
    public void A_quarantine_from_before_holds_for_as_long_as_a_line_of_the_suite_says_whose_it_is()
    {
        // The first line of the suite does, and is far behind the runs that are read. The run read is the ledger's own line of it, which says no
        // ids, as `query history` without a report and the gate on a report without its fragment read it.
        Record(null, 1, "PPP", Orders);
        for (var n = 2; n <= 6; n++)
            Record(Suite, n, "PPP", Orders, newlyFound: true);

        var verdicts = Read(7, "FPP", Orders, newlyFound: false, window: 2, quarantine: SetAside((Unscoped(Orders[0]), "ticket 123")));

        Assert.Equal(2, verdicts.RunsRecorded);
        Assert.Equal("ticket 123", verdicts.Scenarios[0].Quarantine?.Reason);
        Assert.Equal(2, verdicts.Scenarios.Count(s => s.Quarantine is null));
    }

    [Fact]
    public void A_quarantine_from_before_holds_after_a_prune_beside_a_branch_on_the_earlier_package()
    {
        // The test was made after the branch was cut. The suite's first line, which said that the entry was its, went, and the lines from before that
        // stayed never had the test.
        string[] four = [.. Orders, "Cancels the order"];
        Record(null, 1, "PPPP", four);
        for (var n = 2; n <= 6; n++)
            Record(Suite, n, "PPPP", four, newlyFound: true);
        for (var n = 7; n <= 8; n++)
            Record(null, n, "PPP", Orders, branch: "release");

        HistoryLedgerWriter.Prune(Ledger, 2, "test");

        Assert.Equal("ticket 123", Read(9, "PPPF", four, quarantine: SetAside((Unscoped("Cancels the order"), "ticket 123"))).Scenarios[3].Quarantine?.Reason);
    }

    [Fact]
    public void A_quarantine_under_the_id_a_scenario_has_now_is_the_one_that_counts()
    {
        var (roster, run) = Built(Suite, 1, "FPP", Orders, newlyFound: true);
        var quarantine = SetAside((roster.Ids[0], "the new ticket"));
        quarantine.Add(Unscoped(Orders[0]), "the old ticket", "me", new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 2));
        string? Ticket(int day) => HistoryAnalyzer.Analyse(HistoryLedger.Empty, roster, run, new HistoryAnalysisOptions(), quarantine, today: new DateOnly(2026, 11, day)).Scenarios[0].Quarantine?.Reason;

        Assert.Equal("the new ticket", Ticket(2));
        Assert.True(quarantine.Release(roster.Ids[0]));
        Assert.Equal("the old ticket", Ticket(2));
        // One that has lapsed is no quarantine, under whichever id.
        Assert.Null(Ticket(3));
    }

    // ── Positions ──────────────────────────────────────────────

    [Fact]
    public void Everything_a_line_says_of_a_position_goes_with_the_position()
    {
        // A list a later release adds to the line is by position too: this fails until Keeping carries it.
        string[] kept = ["Durations", "Calls", "ShapeSet", "ShapeOrdered", "CallSets", "Errors"];
        string[] ofTheRun = ["ShapeTemplates", "Deps", "Unknown", "Ids"];
        Assert.Equal(kept.Concat(ofTheRun).Order(), typeof(HistoryRun).GetProperties(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
            .Where(p => p.PropertyType.IsGenericType && p.PropertyType.GetGenericTypeDefinition() == typeof(IReadOnlyList<>)).Select(p => p.Name).Order());
        Assert.Equal(new[] { "CallSets", "Calls", "ShapeOrdered", "ShapeSet" }.Order(), typeof(HistoryBridge).GetProperties()
            .Where(p => p.PropertyType.IsGenericType && p.PropertyType.GetGenericTypeDefinition() == typeof(IReadOnlyList<>)).Select(p => p.Name).Order());

        var built = Built(null, 1, "PFP", Orders, newlyFound: false);
        var line = built.Run with
        {
            Calls = [1, 2, 3], ShapeSet = ["a", "b", "c"], ShapeOrdered = ["d", "e", "f"], CallSets = [[0], [1], [2]], Attempts = "123",
            Bridge = new Dictionary<string, HistoryBridge> { ["9"] = new() { ShapeSet = ["x", "y", "z"], ShapeOrdered = ["u", "v", "w"], CallSets = [[3], [4], [5]], Calls = [4, 5, 6] } }
        };

        var two = line.Keeping([2, 1]);

        Assert.Equal(("PF", "32"), (two.Results, two.Attempts));
        Assert.Equal([3, 2], two.Calls!);
        Assert.Equal(["c", "b"], two.ShapeSet!);
        Assert.Equal(["f", "e"], two.ShapeOrdered!);
        Assert.Equal([1], two.CallSetAt(1)!);
        Assert.Equal("boom", two.ErrorAt(1));
        Assert.Null(two.ErrorAt(0));
        Assert.Equal(["z", "y"], two.Bridge!["9"].ShapeSet!);
        Assert.Equal(["w", "v"], two.Bridge["9"].ShapeOrdered!);
        Assert.Equal([5], two.Bridge["9"].CallSets![0]);
        Assert.Equal([6, 5], two.Bridge["9"].Calls!);
        Assert.Equal(line, line.Keeping([0, 1, 2]) with { Durations = line.Durations, Calls = line.Calls, ShapeSet = line.ShapeSet, ShapeOrdered = line.ShapeOrdered, CallSets = line.CallSets, Errors = line.Errors, Bridge = line.Bridge });

        // A position whose result alone is known keeps that, and nothing one project's.
        var unsure = line.Keeping([0, 1], new Dictionary<int, char> { [1] = '?' });
        Assert.Equal("P?", unsure.Results);
        Assert.Equal(('-', null, null, null), (unsure.Attempts[1], unsure.DurationAt(1), unsure.ErrorAt(1), unsure.CallsAt(1) is 0 ? null : unsure.CallsAt(1)));
        Assert.Equal("", unsure.ShapeSetAt(1));
    }

    // ── Prune ──────────────────────────────────────────────────

    [Fact]
    public void Prune_leaves_no_run_to_be_read_in_front_of_a_hole()
    {
        // Runs with a suite and without one are pruned each by a window of their own. Of this branch two runs that passed stayed, and the first two after them
        // went, which failed: the runs of a suite are read behind those without one, and a break in front of the hole was one the ledger had known.
        for (var n = 1; n <= 3; n++)
            Record(null, n, "PPP", Orders, branch: "release");
        for (var n = 4; n <= 7; n++)
            Record(Suite, n, "FPP", Orders, newlyFound: true, branch: "release");
        Record(null, 8, "PPP", Orders);

        HistoryLedgerWriter.Prune(Ledger, 2, "test");

        foreach (var newlyFound in new[] { true, false })
            Assert.Equal(["gh:9006:1", "gh:9007:1"], RunIds(Read(11, "FPP", Orders, branch: "release", newlyFound: newlyFound)));
        // They stay in the file, as a project on the earlier package may read them; and nothing went from the other branch.
        Assert.Equal(["gh:9002:1", "gh:9003:1", "gh:9008:1"], Held().Runs(null).Select(run => run.Id));
        Assert.Equal(["gh:9008:1"], RunIds(Read(11, "FPP", Orders)));
        // And a branch that has not taken the upgrade yet goes on from there.
        Record(null, 11, "FPP", Orders, branch: "release");
        Assert.Equal(["gh:9006:1", "gh:9007:1", "gh:9011:1"], RunIds(Read(12, "FPP", Orders, branch: "release")));
    }

    [Fact]
    public void A_ledger_held_to_a_size_says_what_the_runs_it_let_go_did()
    {
        for (var n = 1; n <= 3; n++)
            Record(null, n, "FPP", Orders);
        for (var n = 4; n <= 12; n++)
            Record(Suite, n, "PPP", Orders, newlyFound: true);
        using var source = new MemoryStream(File.ReadAllBytes(Ledger));
        var cut = HistoryLedgerCut.Read(source, "test");
        var bytes = cut.Size * 3 / 4;

        var held = cut.HoldTo(bytes, 2, new HashSet<string>());

        using var target = new MemoryStream();
        cut.Write(target);
        Assert.Equal(cut.Size, target.Length);
        Assert.InRange(target.Length, 1, bytes);
        Assert.InRange(held.Runs, 4, 10);
        File.WriteAllBytes(Ledger, target.ToArray());
        Assert.All(RunIds(Read(13, "PPP", Orders)), id => Assert.InRange(int.Parse(id[3..7]), 9005, 9012));
        Assert.Equal(3, Held().EarlierIds().Count);
        Assert.Empty(HistoryLedgerReader.Verify(Ledger));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Prune_leaves_a_line_a_project_on_the_earlier_package_still_reads(bool isUpgradedToo)
    {
        // Orders has a window of runs of its own. Of the lines it was folded into, Payments has no other, whether it is upgraded by now or not.
        for (var n = 1; n <= 3; n++)
            RecordFolded(n, Built(null, n, "PPP", Orders, false), Built(null, n, n == 1 ? "PPP" : "FPP", Payments, false));
        for (var n = 4; n <= 7; n++)
            Record(Suite, n, "PPP", Orders, newlyFound: true);
        if (isUpgradedToo) Record("Payments.Tests", 8, "FPP", Payments, newlyFound: true);

        HistoryLedgerWriter.Prune(Ledger, 3, "test");

        Assert.Equal(["gh:9001:1", "gh:9002:1", "gh:9003:1"], Held().Runs(null).Select(run => run.Id));
        Assert.Equal(isUpgradedToo ? "P??FF" : "P??F", Read(9, "FPP", Payments, suite: "Payments.Tests").Scenarios[0].Series);
    }

    [Fact]
    public void Prune_leaves_the_runs_of_a_project_on_the_earlier_package_all_of_whose_tests_another_has()
    {
        // In a workflow of its own, three runs of two tests that Orders has too. By their tests they are Orders' runs of a few, and the last this project has.
        for (var n = 1; n <= 6; n++)
            Record(null, n, n % 2 == 0 ? "FP" : "PPP", n % 2 == 0 ? Orders[..2] : Orders);
        for (var n = 7; n <= 11; n++)
            Record(Suite, n, "PPP", Orders, newlyFound: true);

        HistoryLedgerWriter.Prune(Ledger, 3, "test");

        Assert.Equal(["gh:9004:1", "gh:9005:1", "gh:9006:1"], Held().Runs(null).Select(run => run.Id));
        Assert.Equal(["gh:9009:1", "gh:9010:1", "gh:9011:1"], RunIds(Read(12, "PPP", Orders)));
    }

    [Fact]
    public void Prune_says_for_each_suite_where_its_history_begins_and_what_its_ids_were()
    {
        for (var n = 1; n <= 3; n++)
            Record(null, n, "PPP", Orders);
        for (var n = 4; n <= 8; n++)
            Record(Suite, n, "PPP", Orders, newlyFound: true);
        string[] Said() => [.. File.ReadAllLines(Ledger).Where(line => line.Contains("\"t\":\"pruned\"", StringComparison.Ordinal))];
        void SaysIt(string from)
        {
            using var line = System.Text.Json.JsonDocument.Parse(Assert.Single(Said()));
            var suite = Assert.Single(line.RootElement.GetProperty("suites").EnumerateArray());
            Assert.Equal((Suite, from), (suite.GetProperty("suite").GetString(), suite.GetProperty("from").GetProperty("main").GetString()));
            Assert.Equal(Orders.Select(Unscoped).Order(StringComparer.Ordinal), suite.GetProperty("aliases").EnumerateObject().Select(id => id.Name));
            Assert.Empty(HistoryLedgerReader.Verify(Ledger));
            Assert.Equal(0, Held().Stats.OtherLines);
        }

        HistoryLedgerWriter.Prune(Ledger, 4, "test");
        SaysIt("gh:9005:1");
        // Written again, it is said once; and a prune that takes nothing out leaves what the one before it said.
        HistoryLedgerWriter.Prune(Ledger, 3, "test");
        SaysIt("gh:9006:1");
        HistoryLedgerWriter.Prune(Ledger, 10, "test");
        SaysIt("gh:9006:1");
        HistoryLedgerWriter.Compact(Ledger, 10, "test");
        SaysIt("gh:9006:1");

        // A run says no ids again that the ledger still says, and one of the suite is found by the id it had.
        Record(Suite, 9, "PPP", Orders, newlyFound: true);
        Assert.Null(Held().LatestRun(Suite)!.Aliases);
        Assert.Contains((Unscoped(Orders[0]), ScenarioStableId.Compute(Suite, "Messages", Orders[0]), Suite), Held().EarlierIds());
        // The file is one project's still, of which the runs without a suite are the past.
        Assert.Equal(0, Ask().Exit);
    }

    [Fact]
    public void Two_prunes_of_two_branches_begin_a_history_with_the_later_of_them()
    {
        // What `merge=union` leaves of a ledger that was pruned on either side. A run without a suite came between, from a branch that was merged later.
        for (var n = 1; n <= 10; n++)
            Record(n is <= 3 or 6 ? null : Suite, n, "PPP", Orders, newlyFound: n is not (<= 3 or 6));
        var whole = File.ReadAllLines(Ledger);
        string Pruned(int window)
        {
            File.WriteAllLines(Ledger, whole);
            HistoryLedgerWriter.Prune(Ledger, window, "test");
            return File.ReadAllLines(Ledger).Single(line => line.Contains("\"t\":\"pruned\"", StringComparison.Ordinal));
        }
        string[] both = [Pruned(5), Pruned(4)];
        File.WriteAllLines(Ledger, [whole[0], .. both, .. whole[1..]]);

        Assert.Equal([4, 5, 7, 8, 9, 10], RunIds(Read(11, "PPP", Orders)).Select(id => int.Parse(id[3..7]) - 9000));
    }

    [Fact]
    public void Prune_leaves_a_ledger_whose_suites_always_had_their_names_as_it_did()
    {
        for (var n = 1; n <= 5; n++)
            Record(Suite, n, "PPP", Orders);

        HistoryLedgerWriter.Prune(Ledger, 3, "test");

        Assert.Equal(3, Held().Runs(Suite).Count);
        Assert.DoesNotContain("pruned", File.ReadAllText(Ledger), StringComparison.Ordinal);
    }

    [Fact]
    public void Prune_keeps_a_window_of_each_project_whichever_kind_of_line_its_runs_are_on()
    {
        for (var n = 1; n <= 12; n++)
            RecordLocal(null, n, "PPP", n % 2 == 1 ? Orders : Payments, n % 2 == 1 ? "orders" : "payments");
        RecordLocal(Suite, 13, "PPP", Orders, "orders", newlyFound: true);
        RecordLocal(Suite, 14, "PPP", Orders, "orders", newlyFound: true);

        // Payments has no suite yet, so its runs are the last of those without one, as before.
        HistoryLedgerWriter.Prune(Ledger, 4, "test");

        Assert.Equal([Local(9, "orders"), Local(11, "orders"), Local(13, "orders"), Local(14, "orders")], RunIds(ReadLocal(20, "PPP", Orders, "orders")));
        Assert.Equal([Local(10, "payments"), Local(12, "payments")], RunIds(ReadLocal(20, "PPP", Payments, "payments", "Payments.Tests")));
        Assert.Equal([Local(9, "orders"), Local(10, "payments"), Local(11, "orders"), Local(12, "payments")], Held().Runs(null).Select(run => run.Id));
    }

    // ── What it costs ──────────────────────────────────────────

    [Fact]
    public void A_reading_of_what_the_window_kept_reads_nothing_again()
    {
        for (var n = 1; n <= 6; n++)
            Record(null, n, "PPP", Orders);
        var ledger = Held();
        var (roster, run) = Built(Suite, 7, "PPP", Orders, newlyFound: true);
        var reloads = new System.Runtime.CompilerServices.StrongBox<int>();
        HistoryLedger.ReloadCounter.Value = reloads;
        try
        {
            Assert.Equal(6, HistoryAnalyzer.Analyse(ledger, roster, run, new HistoryAnalysisOptions { Window = 50, MinRuns = 2 }).RunsRecorded);
            Assert.Equal((0, 0), (reloads.Value, ledger.LinesParsedOnDemand));

            // And what it let go, once: the source is read again one time for a request, for the suite's lines and those without one together.
            var short_ = Held(3);
            Assert.Equal(6, short_.For(run, roster).PriorRuns(run, "main", 50).Count);
            Assert.Equal((1, 3), (reloads.Value, short_.LinesParsedOnDemand));
        }
        finally { HistoryLedger.ReloadCounter.Value = null; }
    }

    [Fact]
    public void A_run_from_before_looked_for_by_when_it_ended_is_the_one_line_read_again()
    {
        // A report that does not say its run's id is found by the second its run ended in, however far back (#230).
        for (var n = 1; n <= 6; n++)
            Record(null, n, "PPP", Orders);
        var ledger = Held(1);
        var (roster, run) = Built(Suite, 7, "PPP", Orders, newlyFound: true);

        Assert.Equal("gh:9002:1", Assert.Single(ledger.For(run, roster).EndedInTheSecondOf(Suite, At(2))).Id);
        Assert.Equal(1, ledger.LinesParsedOnDemand);
    }

    [Fact]
    public void A_suite_with_a_window_of_its_own_asks_nothing_of_the_runs_from_before()
    {
        Record(null, 1, "PPP", Orders);
        for (var n = 2; n <= 5; n++)
            Record(Suite, n, "PPP", Orders, newlyFound: true);
        var ledger = Held(3);
        var (roster, run) = Built(Suite, 6, "PPP", Orders, newlyFound: true);
        var view = ledger.For(run, roster);

        Assert.Equal(3, view.PriorRuns(run, "main", 3).Count);

        Assert.Equal((0, 0), (view.PartsJudged, ledger.LinesParsedOnDemand));
        Assert.Equal(4 + 1, view.PriorRuns(run, "main", 50).Count);
        Assert.Equal(1, view.PartsJudged);
    }

    [Fact]
    public void The_ids_of_a_scenario_are_looked_up_and_not_searched_for()
    {
        // Every scenario's earlier ids were found by reading every alias: nothing for a handful of renames, quadratic for a whole suite.
        var aliases = new HistoryAliases();
        for (var i = 0; i < 2000; i++)
            aliases.Add("old" + i, "new" + i);
        aliases.Add("older0", "old0");

        for (var i = 0; i < 2000; i++)
            Assert.Equal(i == 0 ? ["new0", "old0", "older0"] : ["new" + i, "old" + i], aliases.AllIdsOf("new" + i));

        Assert.InRange(aliases.Looked, 2000, 3 * 2000);
        // One that is mapped anew leaves its old place.
        aliases.Add("old1", "new2");
        Assert.Equal(["new1"], aliases.AllIdsOf("new1"));
        Assert.Equal(["new2", "old2", "old1"], aliases.AllIdsOf("new2"));
        // A circle ends.
        aliases.Add("new2", "old1");
        Assert.Equal(["new2", "old2", "old1"], aliases.AllIdsOf("new2"));
    }
}

/// <summary>
/// The same where the release from before writes the smaller lines (#246), which say only what a run adds: what a scenario is called and which calls
/// a fingerprint stands for are on lines of their own, and errors there were none of and attempts nobody counted on none.
/// </summary>
public sealed class HistorySuiteFoundInSmallerLinesTests : HistorySuiteFoundTests
{
    protected override string Before => "5.38.1";
}
