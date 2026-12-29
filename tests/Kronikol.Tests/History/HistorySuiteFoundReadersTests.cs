using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Kronikol.History;
using Kronikol.Ingestion;
using Kronikol.Reports;
using static Kronikol.Tests.History.RunIdentityWorld;

namespace Kronikol.Tests.History;

/// <summary>
/// The upgrade to a Kronikol that finds a project's suite, by every command that reads or writes a history (#194,
/// plans/SUITE_OF_A_RUN_PLAN.md §2.4 and 5.2): the runs before it by a release that found none, the one after it by this one, each
/// written by the generator itself. Unbridged, <c>gate</c> went from exit 0 to 1 over a failure the ledger had known for four runs.
/// </summary>
[Collection("DiagramsFetcher")]
public class HistorySuiteFoundReadersTests : IDisposable
{
    private const string Orders = "Orders.Tests";

    /// <summary>The release that wrote the runs from before: this one's lines name every scenario and call themselves, those of 5.38.0 say what a run adds (#246).</summary>
    private string Before { get; set; } = "5.35.2";
    private readonly RunIdentityWorld _world = new();

    public void Dispose() => _world.Dispose();

    private static readonly Ran Pay = new("Pays by card", Calls: "POST /orders Orders");
    private static readonly Ran[] Green = [.. Steady(count: 6), Pay];
    private static readonly Ran[] Red = [.. Steady(count: 6), Pay.Fails()];

    /// <summary>What VSTest's host shows of a project that references an API: this release finds its name, and none before did.</summary>
    private static RunSuite.Answer Host(string suite, bool before) =>
        RunSuite.Look(["Shop.Api", suite], before ? null : Path.Combine(AppContext.BaseDirectory, suite + ".deps.json"), "testhost", bundled: false);

    /// <summary>A run of a project that names no suite itself, by this release or by one from before suites were found.</summary>
    private string Run(int n, string folder, Ran[] ran, bool before = false, string suite = Orders, string kind = "gh", bool appends = false, Action<ReportConfigurationOptions>? configure = null,
        string? branch = null, int second = 0)
    {
        var lines = File.Exists(_world.Ledger) ? File.ReadAllLines(_world.Ledger).Length : 0;
        RunSuite.AnswerForTests.Value = Host(suite, before);
        try
        {
            var reports = _world.Run(kind, n, folder, ran, appends: appends, configure: options => { options.SuiteName = null; configure?.Invoke(options); },
                more: name => name == "GITHUB_REF_NAME" ? branch : null, second: second);
            if (before)
            {
                AsWrittenBefore(Path.Combine(reports, HistoryFormat.FragmentFileName));
                if (appends)
                    File.WriteAllLines(_world.Ledger, File.ReadAllLines(_world.Ledger).Select((line, i) => i < lines ? line : OfBefore(line)));
            }
            return reports;
        }
        finally { RunSuite.AnswerForTests.Value = null; }
    }

    private string OfBefore(string json) => Regex.Replace(json, "(\"generator\": ?\")[^\"]*\"", "${1}" + Before + "\"", RegexOptions.CultureInvariant);

    private void AsWrittenBefore(string fragment) => File.WriteAllText(fragment, OfBefore(File.ReadAllText(fragment)));

    /// <summary>Four runs recorded with no suite: Pays by card broke in the second and has failed since.</summary>
    private void FourFrom5352(string kind = "gh")
    {
        for (var n = 1; n <= 4; n++)
        {
            var reports = Run(n, "before", n == 1 ? Green : Red, before: true, kind: kind);
            Assert.Equal(0, _world.History("record", reports).Exit);
        }
        Assert.All(HistoryLedgerReader.Read(_world.Ledger, 0).Ledger!.Runs(null), run => Assert.Equal((null, Before), (run.Suite, run.Generator)));
    }

    private string Quarantined()
    {
        var id = ScenarioStableId.Compute(null, "Orders", "Pays by card");
        Assert.Equal(0, _world.History("quarantine", id, "--reason", "ticket 7", "--by", "team").Exit);
        return id;
    }

    /// <summary>The suite's last line again and again, as many runs of it as are asked for: what a ledger holds a while after the upgrade.</summary>
    private void AsManyRunsMore(int from, int count)
    {
        var ledger = HistoryLedgerReader.Read(_world.Ledger, 0).Ledger!;
        var line = ledger.LatestRun(Orders)! with { Aliases = null };
        for (var n = from; n < from + count; n++)
            Assert.Equal(HistoryAppendOutcome.Appended, HistoryLedgerWriter.Append(_world.Ledger, ledger.Roster(line.RosterHash)!, line with { Id = IdOf("gh", n), At = new DateTimeOffset(At(n)) }, "test",
                shapes: line.ShapesHash is { } hash ? ledger.Shapes(hash) : null).Outcome);
    }

    /// <summary>A report's data file with something else in it.</summary>
    private static string Rewritten(string folder, Action<JsonObject> change)
    {
        var path = DataFileOf(folder);
        var root = JsonNode.Parse(ReportFile.Read(path))!.AsObject();
        change(root);
        File.Delete(path);
        File.WriteAllText(Path.ChangeExtension(path, ".json"), root.ToJsonString());
        return folder;
    }

    private static Action<ReportConfigurationOptions> Under(string pattern) => options => options.HistoryShapeTemplates = [new HistoryShapeTemplate(pattern, "{n}")];

    private static string RuleOf(string pattern) => HistoryBridge.RuleKey(InteractionShape.Version, HistoryShapeRules.Create([new HistoryShapeTemplate(pattern, "{n}")])!.Hash);

    private static HistoryFragment FragmentOf(string reports) => HistoryFragment.Read(Path.Combine(reports, HistoryFormat.FragmentFileName));

    private IReadOnlyList<HistoryRun> Named => HistoryLedgerReader.Read(_world.Ledger, 0).Ledger!.Runs(Orders);

    [Theory]
    [InlineData("gh", "5.35.2")]
    [InlineData("gh", "5.38.1")]
    [InlineData("local", "5.35.2")]
    [InlineData("local", "5.38.1")]
    [InlineData("gitlab", "5.35.2")]
    public void A_failure_the_ledger_knows_is_no_new_one_when_the_suite_is_found(string kind, string before)
    {
        Before = before;
        FourFrom5352(kind);
        var reports = Run(5, "run5", Red, kind: kind);
        var dataFile = _world.Copy(reports, "copy");
        var env = Env(kind, 5);

        // The run's own reading of itself, in its digest, with the ids it was given now.
        Assert.Equal(Orders, RootOf(DataFileOf(reports), "suite")!.GetValue<string>());
        Assert.Contains("failing since", File.ReadAllText(Path.Combine(reports, "Failures.md")), StringComparison.Ordinal);

        foreach (var recorded in new[] { false, true })
        {
            if (recorded)
            {
                var record = _world.History("record", reports);
                Assert.Equal(0, record.Exit);
                Assert.DoesNotContain("renamed", record.Out, StringComparison.Ordinal);
                Assert.DoesNotContain("partial", record.Out, StringComparison.Ordinal);
            }
            // With the run's fragment beside the report, and with the report alone, which does not say what its ids were.
            foreach (var report in new[] { reports, dataFile })
            {
                var gate = _world.History(env, "gate", report);
                Assert.True(gate.Exit == 0, gate.ToString());
                Assert.Contains("new-failures: 0", gate.Out, StringComparison.Ordinal);
                Assert.Contains("already-failing: 1", gate.Out, StringComparison.Ordinal);
                Assert.Contains("1 still failing (4 runs recorded", gate.Out, StringComparison.Ordinal);
                Assert.Contains("1 still failing", _world.Query(env, "history", report).History, StringComparison.Ordinal);
                Assert.Contains("failing since", _world.Query(env, "failures", report).Out, StringComparison.Ordinal);
            }
        }

        var line = Assert.Single(Named);
        Assert.Equal((false, 7), (line.Partial, line.Aliases!.Count));
        Assert.Empty(HistoryLedgerReader.Verify(_world.Ledger));
    }

    [Fact]
    public void A_scenario_quarantined_before_the_suite_was_found_still_is()
    {
        FourFrom5352();
        Quarantined();
        var reports = Run(5, "run5", Red);
        var dataFile = _world.Copy(reports, "copy");

        foreach (var recorded in new[] { false, true })
        {
            if (recorded) Assert.Equal(0, _world.History("record", reports).Exit);
            foreach (var report in new[] { reports, dataFile })
            {
                var gate = _world.History(Env("gh", 5), "gate", report);
                Assert.True(gate.Exit == 0, gate.ToString());
                Assert.Contains("quarantined: 1", gate.Out, StringComparison.Ordinal);
                Assert.Contains("new-failures: 0", gate.Out, StringComparison.Ordinal);
            }
        }
    }

    [Fact]
    public void A_run_that_fixes_the_test_reads_across_both_kinds_of_line()
    {
        FourFrom5352();
        foreach (var n in new[] { 5, 6 })
            Assert.Equal(0, _world.History("record", Run(n, "after", Red)).Exit);

        var reports = Run(7, "run7", Green);

        var said = _world.Query(Env("gh", 7), "history", reports);
        Assert.Contains("1 fixed (against 6 earlier runs on main)", said.Out, StringComparison.Ordinal);
        Assert.Contains("PFFFFFP", said.Out, StringComparison.Ordinal);
        // Its earlier ids are on the first line that needed them and on no other.
        Assert.Equal(0, _world.History("record", reports).Exit);
        Assert.Equal([7, 0, 0], Named.Select(run => run.Aliases?.Count ?? 0));
    }

    [Fact]
    public void An_imported_report_reads_and_writes_what_a_recorded_run_does()
    {
        FourFrom5352();
        var fifth = _world.Copy(Run(5, "run5", Red), "copy5");
        var sixth = _world.Copy(Run(6, "run6", Green), "copy6");

        var import = _world.History("import", fifth, sixth);

        Assert.True(import.Exit == 0, import.ToString());
        Assert.Contains("2 run(s) imported", import.Out, StringComparison.Ordinal);
        Assert.DoesNotContain("partial", import.Out, StringComparison.Ordinal);
        Assert.Equal([(false, 7), (false, 0)], Named.Select(run => (run.Partial, run.Aliases?.Count ?? 0)));
        // A later run reads both kinds, the imported among them.
        var broken = _world.Query(Env("gh", 7), "history", Run(7, "run7", Red)).Out;
        Assert.Contains("PFFFFPF", broken, StringComparison.Ordinal);
        Assert.Contains("against 6 earlier runs on main", broken, StringComparison.Ordinal);
    }

    [Fact]
    public void A_report_alone_of_a_suite_that_always_had_a_name_reads_its_own_runs()
    {
        // Another project of the same tests recorded without a suite: an xUnit v3 project beside an xUnit v2 one. A report without its
        // fragment cannot say that its ids never were those, and the lines of its suite do.
        FourFrom5352();
        var named = Run(5, "xunit3-1", Green, suite: "Orders.XUnit3.Tests", configure: options => options.SuiteName = "Orders.XUnit3.Tests");
        Assert.Equal(0, _world.History("record", named).Exit);
        var next = _world.Copy(Run(6, "xunit3-2", Red, suite: "Orders.XUnit3.Tests", configure: options => options.SuiteName = "Orders.XUnit3.Tests"), "copy");

        var gate = _world.History(Env("gh", 6), "gate", next);

        Assert.Equal(1, gate.Exit);
        Assert.Contains("1 broke (1 run recorded", gate.Out, StringComparison.Ordinal);
    }

    [Fact]
    public void A_report_alone_reads_its_past_when_a_branch_ran_on_the_new_version_first()
    {
        // The branch had no run to say earlier ids for, so its line said none, and the suite was taken for one that always had a name.
        FourFrom5352();
        Assert.Equal(0, _world.History("record", Run(5, "onbranch", Red, branch: "upgrade")).Exit);
        var report = _world.Copy(Run(6, "run6", Red), "copy");

        var gate = _world.History(Env("gh", 6), "gate", report);

        Assert.True(gate.Exit == 0, gate.ToString());
        Assert.Contains("1 still failing (4 runs recorded", gate.Out, StringComparison.Ordinal);
    }

    [Fact]
    public void A_report_alone_of_a_project_that_had_its_name_once_before_reads_its_past()
    {
        // 5.35.2 found the name of a project that references nothing, and lost it with the first reference.
        Assert.Equal(0, _world.History("record", Run(1, "before", Green, before: true, configure: options => options.SuiteName = Orders)).Exit);
        for (var n = 2; n <= 4; n++)
            Assert.Equal(0, _world.History("record", Run(n, "before", n == 2 ? Green : Red, before: true)).Exit);
        var report = _world.Copy(Run(5, "run5", Red), "copy");

        var gate = _world.History(Env("gh", 5), "gate", report);

        Assert.True(gate.Exit == 0, gate.ToString());
        Assert.Contains("1 still failing (4 runs recorded", gate.Out, StringComparison.Ordinal);
    }

    [Fact]
    public void A_quarantine_from_before_holds_when_no_run_from_before_is_read_any_more()
    {
        FourFrom5352();
        Quarantined();
        Assert.Equal(0, _world.History("record", Run(5, "after", Green)).Exit);
        AsManyRunsMore(6, 51);
        var reports = Run(60, "run60", Red);
        var dataFile = _world.Copy(reports, "copy");

        foreach (var recorded in new[] { false, true })
        {
            if (recorded) Assert.Equal(0, _world.History("record", reports).Exit);
            foreach (var report in new[] { reports, dataFile })
            {
                var gate = _world.History(Env("gh", 60), "gate", report);
                Assert.True(gate.Exit == 0, $"{(recorded ? "recorded" : "not recorded")}, {report}: {gate}");
                Assert.Contains("quarantined: 1", gate.Out, StringComparison.Ordinal);
            }
        }
        Assert.Contains("quarantined", _world.Query(Env("gh", 60), "history").Out, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("previous", "gh:9004:1")]
    [InlineData("last-failed", "gh:9004:1")]
    [InlineData("gh:9003:1", "gh:9003:1")]
    public void An_earlier_run_is_found_from_a_report_whichever_way_it_was_recorded(string asked, string run)
    {
        FourFrom5352();
        var reports = Run(5, "run5", Green);
        Assert.Equal(0, _world.History("record", reports).Exit);

        var said = _world.Query(Env("gh", 5), "history", reports, "--run", asked);

        Assert.True(said.Exit == 0, said.ToString());
        Assert.Contains($"run {run}", said.Out, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_ledger_that_holds_another_projects_runs_too_needs_a_suite_named(bool alwaysNamed)
    {
        // One suite has a name, and the runs without one are another project's, whose last three failed: answering for the named one said that
        // nothing had changed.
        FourFrom5352();
        var contracts = Run(5, "contracts", [new Ran("Keeps the contract"), new Ran("Keeps the other contract")], suite: "Contracts.Tests",
            configure: options => { if (alwaysNamed) options.SuiteName = "Contracts.Tests"; });
        Assert.Equal(0, _world.History("record", contracts).Exit);

        var said = _world.Query(Env("gh", 5), "history");

        Assert.Equal(2, said.Exit);
        Assert.Contains("name one with --suite", said.ToString(), StringComparison.Ordinal);
        Assert.Contains("Contracts.Tests", said.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void What_this_tool_imports_without_a_suite_is_no_run_from_before()
    {
        // Doctor called it a run of an older Kronikol and said that all was well, and a project of the same tests read it as its past.
        var ctrf = _world.In("ctrf.json");
        Directory.CreateDirectory(_world.Root);
        File.WriteAllText(ctrf, """{"reportFormat":"CTRF","results":{"tool":{"name":"jest"},"summary":{"start":1764576000000,"stop":1764576001000},"tests":[{"name":"adds","status":"passed","duration":5}]}}""");
        Assert.Equal(0, _world.History("import", ctrf, "--from-ctrf").Exit);
        var allure = Directory.CreateDirectory(_world.In("allure-results")).FullName;
        File.WriteAllText(Path.Combine(allure, "1-result.json"), """{"name":"adds","historyId":"h1","status":"passed","start":1764576000000,"stop":1764576001000}""");
        Assert.Equal(0, _world.History("import", allure, "--from-allure").Exit);
        RunSuite.AnswerForTests.Value = RunSuite.Look(["Shop.Api", "Other.Tests"], null, "testhost", bundled: false);
        string reports;
        try { reports = _world.Run("gh", 1, "none", Red, configure: options => options.SuiteName = null); }
        finally { RunSuite.AnswerForTests.Value = null; }
        Assert.Equal(0, _world.History("import", _world.Copy(reports, "copy")).Exit);

        Assert.Contains("3 runs recorded with no suite, which share their history", _world.History("doctor").Out, StringComparison.Ordinal);
        Assert.Contains("0 runs recorded", _world.Query(Env("gh", 2), "history", Run(2, "orders", Red)).Out, StringComparison.Ordinal);

        // A report an older Kronikol wrote is one, whoever imports it.
        Assert.Equal(0, _world.History("import", Rewritten(_world.Copy(Run(3, "older", Red, before: true), "older-copy"), root => root["kronikolVersion"] = Before)).Exit);
        Assert.Contains("1 run recorded with no suite by a Kronikol that did not find", _world.History("doctor").Out, StringComparison.Ordinal);
    }

    [Fact]
    public void Doctor_does_not_say_that_an_entry_holds_which_has_lapsed_or_was_made_again()
    {
        FourFrom5352();
        Quarantined();
        Assert.Equal(0, _world.History("record", Run(5, "run5", Green)).Exit);
        Assert.Contains("which holds still", _world.History("doctor").Out, StringComparison.Ordinal);

        var before = HistoryQuarantineList.Load(HistoryQuarantineList.PathBeside(_world.Ledger));
        before.Add(before.Entries[0].StableId, "ticket 7", "team", new DateOnly(2026, 1, 1), new DateOnly(2026, 1, 2));
        before.Save(HistoryQuarantineList.PathBeside(_world.Ledger));
        Assert.DoesNotContain("which holds still", _world.History("doctor").Out, StringComparison.Ordinal);

        Quarantined();
        Assert.Equal(0, _world.History("quarantine", ScenarioStableId.Compute(Orders, "Orders", "Pays by card"), "--reason", "ticket 8").Exit);
        Assert.DoesNotContain("which holds still", _world.History("doctor").Out, StringComparison.Ordinal);
    }

    [Fact]
    public void Doctor_names_every_test_a_quarantine_from_before_is_of()
    {
        // One id was the test of that name of either project. Told of one of them, a person who made the entry again freed the other.
        var id = ScenarioStableId.Compute(null, "Orders", "Pays by card");
        foreach (var before in new[] { true, false })
            foreach (var (suite, second) in new[] { (Orders, 0), ("Payments.Tests", 5) })
                Run(before ? 1 : 2, suite + before, suite == Orders ? Green : [Pay, new Ran("Retries twice"), new Ran("Refunds a payment")], before: before, suite: suite, kind: "local", appends: true, second: second);
        Quarantined();

        var doctor = _world.History("doctor").Out;

        foreach (var suite in new[] { Orders, "Payments.Tests" })
            Assert.Contains(ScenarioStableId.Compute(suite, "Orders", "Pays by card"), doctor.Split('\n').Single(line => line.Contains(id, StringComparison.Ordinal)), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void A_report_says_that_no_release_before_found_its_suite(bool mergeable, bool compressed)
    {
        // Whoever has the file alone reads the runs from before by this. Until it was written each reader worked it out from the ledger, and got it
        // wrong where that held anything else.
        string? Said(string folder, bool before = false, string? name = null) => RootOf(DataFileOf(Run(before ? 1 : 2, folder, Red, before: before, configure: options =>
        {
            options.SuiteName = name;
            options.GenerateMergeableData = mergeable;
            options.CompressTestRunReport = compressed;
        })), "suiteFoundSince")?.GetValue<string>();

        Assert.Equal(HistoryFormat.SuitesFoundSince.ToString(), Said("found"));
        Assert.Null(Said("set", name: Orders));
        Assert.Null(Said("before", before: true));
    }

    [Fact]
    public void The_schema_says_what_the_member_means()
    {
        var folder = Run(1, "schema", Green, configure: options => options.GenerateTestRunReportSchema = true);
        var properties = JsonNode.Parse(File.ReadAllText(Directory.GetFiles(folder, "*.schema.json").Single()))!["properties"]!;

        Assert.Equal("string", properties["suiteFoundSince"]!["type"]!.GetValue<string>());
        Assert.Equal("string", properties["suites"]!["items"]!["properties"]!["suiteFoundSince"]!["type"]!.GetValue<string>());
        Assert.DoesNotContain("suiteFoundSince", properties["suites"]!["items"]!["required"]!.AsArray().Select(name => name!.GetValue<string>()));
    }

    [Theory]
    [InlineData("a-basket", "b-orders")]
    [InlineData("b-basket", "a-orders")]
    public void A_merge_of_reports_of_two_versions_keeps_each_projects_past(string basketIn, string ordersIn)
    {
        // Basket always had a name and is on the earlier package still. A merged file says one Kronikol, the first input's, and by that one no
        // project's suite was newly found: the merged gate tripped over a known failure, in every run, as what trips it is not recorded.
        Ran[] basket = [new Ran("Fills the basket"), new Ran("Empties the basket")];
        void FromBefore(string folder) => Rewritten(folder, root => root["kronikolVersion"] = Before);
        string Basket(int n, string folder)
        {
            var reports = Run(n, folder, basket, before: true, suite: "Basket.Tests", configure: options => options.SuiteName = "Basket.Tests");
            FromBefore(reports);
            return reports;
        }
        for (var n = 1; n <= 4; n++)
            Assert.Equal(0, _world.History("record", Basket(n, $"run{n}/basket"), Run(n, $"run{n}/orders", n == 1 ? Green : Red, before: true)).Exit);
        Basket(5, "run5/" + basketIn);
        Run(5, "run5/" + ordersIn, Red);

        foreach (var recorded in new[] { false, true })
        {
            if (recorded) Assert.Equal(0, _world.History("record", _world.In("run5")).Exit);
            var merged = _world.Merge(Env("gh", 5), "merged" + recorded, _world.In("run5"));
            Assert.Contains("1 still failing", merged.Said.Out, StringComparison.Ordinal);
            var gate = _world.History(Env("gh", 5), "gate", merged.Folder);
            Assert.True(gate.Exit == 0, gate.ToString());
            Assert.Contains("already-failing: 1", gate.Out, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void An_imported_merge_says_of_each_project_which_kronikol_ran_it()
    {
        // Orders is upgraded, and its report is the first of the merge. Payments is not, and its line was taken for one that this version recorded
        // without a suite: lost to it once it is upgraded too, and a problem to the doctor.
        Ran[] payments = [new Ran("Retries twice"), new Ran("Refunds a payment"), new Ran("Charges a card")];
        for (var n = 1; n <= 3; n++)
        {
            Run(n, $"run{n}/a-orders", Red);
            var reports = Run(n, $"run{n}/b-payments", n == 1 ? payments : [payments[0].Fails(), .. payments[1..]], before: true, suite: "Payments.Tests");
            Rewritten(reports, root => root["kronikolVersion"] = Before);
            var merged = _world.Merge(Env("gh", n), $"merged{n}", _world.In($"run{n}"));
            Assert.Equal(0, _world.History(Env("gh", n), "import", merged.Folder).Exit);
        }

        Assert.All(HistoryLedgerReader.Read(_world.Ledger, 0).Ledger!.Runs(null), run => Assert.Equal(Before, run.Generator));
        Assert.DoesNotContain("problem  ", _world.History("doctor").Out.Split('\n').Where(line => line.Contains("no suite", StringComparison.Ordinal)));
        var gate = _world.History(Env("gh", 4), "gate", Run(4, "run4/payments", [payments[0].Fails(), .. payments[1..]], suite: "Payments.Tests"));
        Assert.True(gate.Exit == 0, gate.ToString());
        Assert.Contains("already-failing: 1", gate.Out, StringComparison.Ordinal);
    }

    [Fact]
    public void A_project_that_had_its_name_with_another_runner_reads_its_past_on_a_report_alone()
    {
        // `dotnet test` recorded it without a suite and `dotnet run`, whose process is the test program, with one: that line was taken for a sign
        // that the project always had a name, and nothing was known of it. Its history begins with that line.
        FourFrom5352();
        Assert.Equal(0, _world.History("record", Run(5, "by-itself", Red, before: true, configure: options => options.SuiteName = Orders)).Exit);

        var reports = Run(6, "run6", Red);

        foreach (var report in new[] { reports, _world.Copy(reports, "copy") })
        {
            var gate = _world.History(Env("gh", 6), "gate", report);
            Assert.True(gate.Exit == 0, gate.ToString());
            Assert.Contains("1 run recorded in the main stream", gate.Out, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void A_suite_set_in_the_commit_of_the_upgrade_starts_again_whoever_reads_the_run()
    {
        // The run and the gate with its fragment read nothing from before, and a gate on the report alone, or on a merge of it, all of it.
        FourFrom5352();
        var reports = Run(5, "run5", Red, configure: options => options.SuiteName = Orders);

        foreach (var report in new[] { reports, _world.Copy(reports, "copy"), _world.Merge(Env("gh", 5), "merged", reports).Folder })
        {
            var gate = _world.History(Env("gh", 5), "gate", report);
            Assert.Contains("0 runs recorded", gate.Out, StringComparison.Ordinal);
            Assert.Equal(1, gate.Exit);
        }
    }

    [Fact]
    public void A_quarantine_from_before_holds_on_a_report_alone_once_the_line_that_said_whose_it_was_is_gone()
    {
        FourFrom5352();
        Quarantined();
        Assert.Equal(0, _world.History("record", Run(5, "after", Green)).Exit);
        AsManyRunsMore(6, 51);
        // An earlier tool's prune: this one's says for the suite what the line that goes said.
        Assert.Equal(0, _world.History("prune").Exit);
        File.WriteAllLines(_world.Ledger, File.ReadAllLines(_world.Ledger).Where(line => !HistoryJson.IsPrunedLine(line)));
        Assert.DoesNotContain(File.ReadAllLines(_world.Ledger), HistoryJson.HasAliases);
        var reports = Run(60, "run60", Red);

        foreach (var report in new[] { reports, _world.Copy(reports, "copy"), _world.Merge(Env("gh", 60), "merged", reports).Folder })
        {
            var gate = _world.History(Env("gh", 60), "gate", report);
            Assert.True(gate.Exit == 0, gate.ToString());
            Assert.Contains("quarantined: 1", gate.Out, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void A_test_is_released_by_the_id_every_report_shows()
    {
        // The entry was made under the id the test had before the suite was found. Told to release the one it has, the command said that it was not
        // quarantined, and the entry went on hiding the next break.
        FourFrom5352();
        Quarantined();
        Assert.Equal(0, _world.History("record", Run(5, "run5", Green)).Exit);
        var id = ScenarioStableId.Compute(Orders, "Orders", "Pays by card");

        var released = _world.History("quarantine", id, "--release");

        Assert.Contains($"released {id}", released.Out, StringComparison.Ordinal);
        Assert.Contains("nothing is quarantined", _world.History("quarantine", "--list").Out, StringComparison.Ordinal);
        Assert.Equal(0, _world.History("record", Run(6, "run6", Green)).Exit);
        Assert.Contains("quarantined: 0", _world.History(Env("gh", 7), "gate", Run(7, "run7", Red)).Out, StringComparison.Ordinal);
        Assert.Contains("was not quarantined", _world.History("quarantine", id, "--release").Out, StringComparison.Ordinal);
    }

    [Fact]
    public void A_test_is_released_by_the_id_every_report_shows_once_the_ledger_has_been_pruned()
    {
        // The line that said which id was whose had gone: the entry stayed, and went on hiding every break of the test.
        FourFrom5352();
        Quarantined();
        Assert.Equal(0, _world.History("record", Run(5, "run5", Green)).Exit);
        AsManyRunsMore(6, 51);
        Assert.Equal(0, _world.History("prune").Exit);
        var id = ScenarioStableId.Compute(Orders, "Orders", "Pays by card");

        Assert.Contains($"is now {id} of {Orders}", _world.History("doctor").Out, StringComparison.Ordinal);
        Assert.Contains($"released {id}", _world.History("quarantine", id, "--release").Out, StringComparison.Ordinal);
        Assert.Contains("nothing is quarantined", _world.History("quarantine", "--list").Out, StringComparison.Ordinal);
        Assert.Equal(1, _world.History(Env("gh", 60), "gate", Run(60, "run60", Red)).Exit);
    }

    [Fact]
    public void An_entry_the_ledger_does_not_know_is_named_when_nothing_was_released()
    {
        // A ledger begun anew says nothing of the ids from before, and the run that is quarantined does.
        FourFrom5352();
        var before = Quarantined();
        File.Delete(_world.Ledger);
        Assert.Equal(0, _world.History("record", Run(5, "run5", Green)).Exit);
        var id = ScenarioStableId.Compute(Orders, "Orders", "Pays by card");

        var said = _world.History("quarantine", id, "--release").Out;

        Assert.Contains($"{id} was not quarantined", said, StringComparison.Ordinal);
        Assert.Contains(before, said, StringComparison.Ordinal);
        // One that is of another test the ledger knows is not it.
        Assert.Equal(0, _world.History("quarantine", before, "--release").Exit);
        Assert.Equal(0, _world.History("quarantine", id, "--reason", "ticket 8").Exit);
        Assert.Equal("feedfeedfeedfeed was not quarantined", _world.History("quarantine", "feedfeedfeedfeed", "--release").Out.Trim());
    }

    [Theory]
    [InlineData("local")]
    [InlineData("gh")]
    public void Releasing_a_test_leaves_the_one_of_its_name_set_aside_in_a_project_not_upgraded_yet(string kind)
    {
        // That one has the id the entry was made under still. The entry went, and the project's gate failed on its quarantined test.
        Ran[] payments = [Pay.Fails(), new Ran("Retries twice"), new Ran("Refunds a payment"), new Ran("Charges a card"), new Ran("Sends a receipt")];
        for (var n = 1; n <= 2; n++)
        {
            var reports = new[] { Run(n, "orders" + n, Green, before: n == 1, kind: kind), Run(n, "payments" + n, payments, before: true, suite: "Payments.Tests", kind: kind, second: 5) };
            Assert.Equal(0, _world.History(["record", .. reports]).Exit);
        }
        var before = Quarantined();
        var id = ScenarioStableId.Compute(Orders, "Orders", "Pays by card");

        var released = _world.History("quarantine", id, "--release").Out;

        Assert.Contains($"released {id}", released, StringComparison.Ordinal);
        Assert.Contains("without a suite", released, StringComparison.Ordinal);
        Assert.Contains($"{before}  ticket 7  by team", _world.History("quarantine", "--list").Out, StringComparison.Ordinal);
        Assert.DoesNotContain(id, _world.History("doctor").Out, StringComparison.Ordinal);
        Assert.Contains("quarantined: 1", _world.History(Env(kind, 3), "gate", Run(3, "payments3", payments, before: true, suite: "Payments.Tests", kind: kind)).Out, StringComparison.Ordinal);
        var gate = _world.History(Env(kind, 3), "gate", Run(3, "orders3", Red, kind: kind));
        Assert.True(gate.Exit == 1, gate.ToString());
        // Said again it is not, and once the other project has its suite the entry is of its test alone.
        Assert.Contains("was not quarantined", _world.History("quarantine", id, "--release").Out, StringComparison.Ordinal);
        Assert.Equal(0, _world.History("record", Run(4, "payments4", payments, suite: "Payments.Tests", kind: kind)).Exit);
        var others = ScenarioStableId.Compute("Payments.Tests", "Orders", "Pays by card");
        Assert.Contains($"released {others}", _world.History("quarantine", others, "--release").Out, StringComparison.Ordinal);
        Assert.Contains("nothing is quarantined", _world.History("quarantine", "--list").Out, StringComparison.Ordinal);
    }

    [Fact]
    public void Releasing_a_test_leaves_the_one_of_its_name_set_aside_that_was_on_one_line_with_it()
    {
        // The project that has its suite since reads that line, and the only one there is. It holds the test once more than that project explains.
        Ran[] payments = [Pay.Fails(), new Ran("Retries twice"), new Ran("Refunds a payment"), new Ran("Charges a card"), new Ran("Sends a receipt")];
        Assert.Equal(0, _world.History("record", Run(1, "orders1", Green, before: true), Run(1, "payments1", payments, before: true, suite: "Payments.Tests", second: 5)).Exit);
        Assert.Equal(0, _world.History("record", Run(2, "orders2", Green)).Exit);
        var before = Quarantined();
        var id = ScenarioStableId.Compute(Orders, "Orders", "Pays by card");

        var released = _world.History("quarantine", id, "--release").Out;

        Assert.Contains($"released {id}", released, StringComparison.Ordinal);
        Assert.Contains("without a suite", released, StringComparison.Ordinal);
        Assert.Contains($"{before}  ticket 7  by team", _world.History("quarantine", "--list").Out, StringComparison.Ordinal);
    }

    [Fact]
    public void Releasing_a_test_of_one_project_leaves_the_others_of_its_name_set_aside()
    {
        // One id was the test of that name of either project.
        foreach (var before in new[] { true, false })
            foreach (var (suite, second) in new[] { (Orders, 0), ("Payments.Tests", 5) })
                Run(before ? 1 : 2, suite + before, suite == Orders ? Green : [Pay, new Ran("Retries twice"), new Ran("Refunds a payment")], before: before, suite: suite, kind: "local", appends: true, second: second);
        Quarantined();
        var (orders, payments) = (ScenarioStableId.Compute(Orders, "Orders", "Pays by card"), ScenarioStableId.Compute("Payments.Tests", "Orders", "Pays by card"));

        var released = _world.History("quarantine", orders, "--release").Out;

        Assert.Contains($"{payments} of Payments.Tests", released, StringComparison.Ordinal);
        var list = _world.History("quarantine", "--list").Out;
        Assert.Contains($"{payments}  ticket 7  by team", list, StringComparison.Ordinal);
        Assert.Single(list.Trim().Split('\n'));
    }

    [Fact]
    public void A_rename_says_that_an_entry_from_before_stays_behind()
    {
        FourFrom5352();
        var before = Quarantined();
        Assert.Equal(0, _world.History("record", Run(5, "run5", Green)).Exit);
        var (id, renamed) = (ScenarioStableId.Compute(Orders, "Orders", "Pays by card"), ScenarioStableId.Compute(Orders, "Orders", "Pays with a card"));

        Assert.Contains($"{id} is quarantined, and {renamed} is not", _world.History("rename", id, renamed).Out, StringComparison.Ordinal);
        Assert.Contains($"released {id}", _world.History("quarantine", id, "--release").Out, StringComparison.Ordinal);
        Assert.DoesNotContain(before, _world.History("quarantine", "--list").Out, StringComparison.Ordinal);
    }

    [Fact]
    public void A_report_alone_of_a_new_project_takes_nothing_from_anothers()
    {
        // The runs there are, and their quarantine, are another project's, which shares one test name with it.
        FourFrom5352();
        Quarantined();
        var reports = Run(5, "contracts", [new Ran("Keeps the contract"), new Ran("Keeps the other contract"), Pay.Fails()], suite: "Contracts.Tests");

        foreach (var report in new[] { reports, _world.Copy(reports, "copy") })
        {
            var gate = _world.History(Env("gh", 5), "gate", report);

            Assert.Equal(1, gate.Exit);
            Assert.Contains("0 runs recorded", gate.Out, StringComparison.Ordinal);
            Assert.Contains("quarantined: 0", gate.Out, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void A_report_alone_from_before_is_read_as_the_release_that_wrote_it_read_it()
    {
        // It names its suite, so its suite was set by hand or was found then: either way it never was one of the runs without one.
        FourFrom5352();
        var report = Rewritten(_world.Copy(Run(5, "run5", Red, configure: options => options.SuiteName = Orders), "copy"), root => root["kronikolVersion"] = Before);

        Assert.Contains("0 runs recorded", _world.History(Env("gh", 5), "gate", report).Out, StringComparison.Ordinal);
    }

    [Fact]
    public void A_merge_of_reports_from_before_is_read_as_they_are()
    {
        // The same of shards a release from before wrote, whatever merges them.
        FourFrom5352();
        var report = Rewritten(_world.Copy(Run(5, "run5", Red, configure: options => options.SuiteName = Orders), "copy"), root => root["kronikolVersion"] = Before);

        Assert.Contains("0 runs recorded", _world.Merge(Env("gh", 5), "merged", report).Said.Out, StringComparison.Ordinal);
    }

    [Fact]
    public void A_scenario_whose_id_does_not_come_out_of_the_file_is_the_only_one_without_a_past()
    {
        FourFrom5352();
        var report = Rewritten(_world.Copy(Run(5, "run5", Red), "copy"), root => root["features"]![0]!["scenarios"]![0]!["stableId"] = "0123456789abcdef");

        var gate = _world.History(Env("gh", 5), "gate", report);

        Assert.True(gate.Exit == 0, gate.ToString());
        Assert.Contains("already-failing: 1", gate.Out, StringComparison.Ordinal);
        Assert.Contains("1 still failing, 1 new (4 runs recorded", _world.Query(Env("gh", 5), "history", report).Out, StringComparison.Ordinal);
    }

    [Fact]
    public void A_report_read_under_another_suites_name_is_refused()
    {
        FourFrom5352();
        var report = _world.Copy(Run(5, "run5", Red), "copy");

        Assert.Contains("4 runs recorded", _world.Query(Env("gh", 5), "history", report, "--suite", Orders).Out, StringComparison.Ordinal);
        var other = _world.Query(Env("gh", 5), "history", report, "--suite", "Contracts.Tests");
        Assert.Equal(2, other.Exit);
        Assert.Contains("No suite Contracts.Tests", other.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void A_merge_of_several_projects_reads_each_ones_runs_from_before()
    {
        // `history record` laid the two into one line while neither had a suite. The merge has them apart, and says no more than their own
        // reports do of what their ids were.
        Ran[] contracts = [new Ran("Keeps the contract"), new Ran("Keeps the other contract")];
        for (var n = 1; n <= 5; n++)
        {
            Run(n, $"run{n}/orders", n == 1 ? Green : Red, before: n < 5);
            Run(n, $"run{n}/contracts", contracts, before: n < 5, suite: "Contracts.Tests");
            if (n < 5) Assert.Equal(0, _world.History("record", _world.In($"run{n}")).Exit);
        }

        foreach (var recorded in new[] { false, true })
        {
            if (recorded) Assert.Equal(0, _world.History("record", _world.In("run5")).Exit);
            var merged = _world.Merge(Env("gh", 5), "merged" + recorded, _world.In("run5/orders"), _world.In("run5/contracts"));
            Assert.Contains("1 still failing", merged.Said.Out, StringComparison.Ordinal);
            Assert.Contains("each against 4 earlier runs", merged.Said.Out, StringComparison.Ordinal);

            var gate = _world.History(Env("gh", 5), "gate", merged.Folder);
            Assert.True(gate.Exit == 0, gate.ToString());
            Assert.Contains("new-failures: 0", gate.Out, StringComparison.Ordinal);
            Assert.Contains("already-failing: 1", gate.Out, StringComparison.Ordinal);

            var asked = _world.Query(Env("gh", 5), "history", merged.Folder).Out;
            Assert.Contains("Orders.Tests: 1 still failing (4 runs recorded", asked, StringComparison.Ordinal);
            Assert.Contains("Contracts.Tests: nothing changed (4 runs recorded", asked, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("record")]
    [InlineData("import")]
    [InlineData("the run itself")]
    public void A_scenario_renamed_before_the_upgrade_keeps_its_past_whoever_writes_its_line(string writer)
    {
        FourFrom5352();
        var renamed = ScenarioStableId.Compute(null, "Orders", "Pays with a card");
        Assert.Equal(0, _world.History("rename", ScenarioStableId.Compute(null, "Orders", "Pays by card"), renamed).Exit);

        var reports = Run(5, "run5", [.. Steady(count: 6), new Ran("Pays with a card", Failed: true, Calls: "POST /orders Orders")], appends: writer == "the run itself");
        var dataFile = _world.Copy(reports, "copy");

        Assert.Contains("failing since", File.ReadAllText(Path.Combine(reports, "Failures.md")), StringComparison.Ordinal);
        Assert.Equal(0, _world.History(Env("gh", 5), "gate", reports).Exit);
        Assert.Contains("1 still failing (4 runs recorded", _world.Query(Env("gh", 5), "history", dataFile).Out, StringComparison.Ordinal);
        if (writer != "the run itself")
            Assert.DoesNotContain("renamed", _world.History(writer, writer == "import" ? dataFile : reports).Out, StringComparison.Ordinal);
        // No run was recorded under the new name and no suite, so this line is the only one to say what became of it.
        Assert.Contains(renamed, Assert.Single(Named).Aliases!.Keys);
    }

    [Fact]
    public void A_suite_that_was_set_says_nothing_of_earlier_ids()
    {
        FourFrom5352();

        var reports = Run(5, "run5", Red, configure: options => options.SuiteName = Orders);

        Assert.Null(HistoryFragment.Read(Path.Combine(reports, HistoryFormat.FragmentFileName)).Run.Aliases);
        Assert.Contains("0 runs recorded", _world.Query(Env("gh", 5), "history", reports).Out, StringComparison.Ordinal);
    }

    [Fact]
    public void A_job_that_appends_to_the_ledger_itself_does_the_same()
    {
        for (var n = 1; n <= 3; n++)
            Run(n, "before", n == 1 ? Green : Red, before: true, appends: true);
        for (var n = 4; n <= 5; n++)
            Run(n, "after", Red, appends: true);

        Assert.Equal([(false, 7), (false, 0)], Named.Select(run => (run.Partial, run.Aliases?.Count ?? 0)));
        Assert.Contains("1 still failing (against 5 earlier runs on main)", _world.Query(Env("gh", 6), "history", Run(6, "run6", Red)).Out, StringComparison.Ordinal);
    }

    [Fact]
    public void A_run_that_found_its_past_needs_no_raw_calls_in_its_fragment()
    {
        // They are for a run whose ledger holds none of its suite's, and were most of the file (#246).
        FourFrom5352();

        Assert.Null(FragmentOf(Run(5, "run5", Red, configure: Under("[0-9]+"))).RawCalls);
        Assert.NotNull(FragmentOf(Run(5, "other", Red, suite: "Contracts.Tests", configure: options =>
        {
            Under("[0-9]+")(options);
            options.SuiteName = "Contracts.Tests";
        })).RawCalls);
        // Its suite is newly found too, and the runs without one are all another project's.
        Assert.NotNull(FragmentOf(Run(5, "new", [new Ran("Keeps the contract"), new Ran("Keeps the other contract")], suite: "Contracts.Tests", configure: Under("[0-9]+"))).RawCalls);
    }

    [Fact]
    public void The_patterns_of_the_runs_from_before_are_bridged()
    {
        // The upgrade that also edits a templating rule: the runs before it were fingerprinted under the old one, which only they record.
        Ran[] ran = [.. Steady(count: 6), new Ran("Reads order", Calls: "GET /orders/a1 Orders")];
        for (var n = 1; n <= 2; n++)
            Assert.Equal(0, _world.History("record", Run(n, "before", ran, before: true, configure: Under("a[0-9]"))).Exit);

        Ran[] then = [.. ran[..^1], ran[^1] with { Calls = ["GET /orders/a1 Orders", "DELETE /orders/a1 Orders"] }];
        var changed = Run(3, "run3", then, configure: Under("a[0-9]+"));

        Assert.Contains("1 behaviour changed", _world.Query(Env("gh", 3), "history", changed).Out, StringComparison.Ordinal);

        // A job that has no ledger leaves it to whoever reads its fragment, with the calls to do it from.
        var alone = Run(3, "alone", then, configure: options =>
        {
            Under("a[0-9]+")(options);
            options.HistoryFilePath = _world.In("nowhere", "history.jsonl");
        });
        Assert.NotNull(FragmentOf(alone).RawCalls);
        Assert.Contains("1 behaviour changed", _world.Query(Env("gh", 3), "history", alone).Out, StringComparison.Ordinal);
        Assert.Equal(0, _world.History("record", alone).Exit);
        Assert.Contains(RuleOf("a[0-9]"), Assert.Single(Named).Bridge!.Keys);
    }

    [Theory]
    [InlineData("record")]
    [InlineData("query")]
    [InlineData("gate")]
    [InlineData("merge")]
    [InlineData("import")]
    public void The_patterns_of_runs_from_before_are_bridged_most_of_whose_tests_were_renamed(string reader)
    {
        // Two tests of three: that those runs are this project's says the file beside the ledger. The run itself had no ledger, so its reader bridges it.
        Ran order = new("Reads order", Calls: "GET /orders/a1 Orders");
        for (var n = 1; n <= 2; n++)
            Assert.Equal(0, _world.History("record", Run(n, "before", [new Ran("Opens"), new Ran("Closes"), order], before: true, configure: Under("a[0-9]"))).Exit);
        foreach (var name in new[] { "Opens", "Closes" })
            Assert.Equal(0, _world.History("rename", ScenarioStableId.Compute(null, "Orders", name), ScenarioStableId.Compute(null, "Orders", name + " the shop")).Exit);
        var reports = Run(3, "run3", [new Ran("Opens the shop"), new Ran("Closes the shop"), order with { Calls = ["GET /orders/a1 Orders", "DELETE /orders/a1 Orders"] }], configure: options =>
        {
            Under("a[0-9]+")(options);
            options.HistoryFilePath = _world.In("nowhere", "history.jsonl");
        });

        if (reader is "record" or "import")
        {
            Assert.Equal(0, _world.History(reader, reports).Exit);
            Assert.Contains(RuleOf("a[0-9]"), Assert.Single(Named).Bridge?.Keys ?? []);
            return;
        }
        Assert.Contains(reader == "gate" ? "behaviour-change: 1" : "1 behaviour changed", (reader switch
        {
            "query" => _world.Query(Env("gh", 3), "history", reports),
            "gate" => _world.History(Env("gh", 3), "gate", reports),
            _ => _world.Merge(Env("gh", 3), "merged", reports).Said
        }).Out, StringComparison.Ordinal);
    }

    [Fact]
    public void A_prune_leaves_a_suites_line_the_calls_it_has_under_the_patterns_of_the_runs_from_before()
    {
        // Those runs have no suite, and no other line of this one's was made under their patterns: what the line says under them is needed for as long as they are read.
        Ran order = new("Reads order", Calls: "GET /orders/a12 Orders");
        Ran[] before = [.. Steady(count: 6), order], after = [.. Steady(count: 6), order with { Calls = ["GET /orders/a12 Orders", "DELETE /orders/a12 Orders"] }];
        for (var n = 1; n <= 2; n++)
            Assert.Equal(0, _world.History("record", Run(n, "before", before, before: true, configure: Under("a[0-9]"))).Exit);
        Assert.Equal(0, _world.History("record", Run(3, "run3", after, configure: Under("a[0-9]+"))).Exit);
        for (var n = 4; n <= 6; n++)
            Assert.Equal(0, _world.History("record", Run(n, "contracts", [new Ran("Keeps the contract")], suite: "Contracts.Tests")).Exit);
        string Told() => _world.Query(_ => null, "history", "--history", _world.Ledger, "--suite", Orders, "--run", IdOf("gh", 3)).Out;
        var told = Told();
        Assert.Contains("1 behaviour changed", told, StringComparison.Ordinal);
        Assert.Contains("DELETE /orders/{n}{n}", told, StringComparison.Ordinal);

        Assert.Equal(0, _world.History("prune", "--window", "2").Exit);

        Assert.Equal(2, HistoryLedgerReader.Read(_world.Ledger, 0).Ledger!.Runs("Contracts.Tests").Count);
        Assert.Equal(told, Told());
    }

    [Fact]
    public void The_patterns_of_another_projects_runs_are_none_of_this_ones()
    {
        Assert.Equal(0, _world.History("record", Run(1, "orders", Green, before: true, configure: Under("a[0-9]"))).Exit);
        Assert.Equal(0, _world.History("record", Run(2, "contracts", [new Ran("Keeps the contract"), new Ran("Keeps the other contract")], before: true, suite: "Contracts.Tests", configure: Under("b[0-9]"))).Exit);

        var bridged = FragmentOf(Run(3, "run3", Green, configure: Under("c[0-9]"))).Run.Bridge!.Keys;

        Assert.Contains(RuleOf("a[0-9]"), bridged);
        Assert.DoesNotContain(RuleOf("b[0-9]"), bridged);
    }

    [Fact]
    public void The_patterns_of_runs_no_reader_looks_at_any_more_are_not_bridged()
    {
        // Every set of patterns a project ever had was fingerprinted under at the end of each of its runs, for as long as those lines were in
        // the file.
        Assert.Equal(0, _world.History("record", Run(1, "before", Green, before: true, configure: Under("a[0-9]"))).Exit);
        Assert.Equal(0, _world.History("record", Run(2, "after", Green, configure: Under("b[0-9]"))).Exit);
        AsManyRunsMore(3, 48);
        Assert.Contains(RuleOf("a[0-9]"), FragmentOf(Run(60, "run60", Green, configure: Under("c[0-9]"))).Run.Bridge!.Keys);

        AsManyRunsMore(51, 1);

        var bridged = FragmentOf(Run(61, "run61", Green, configure: Under("c[0-9]"))).Run.Bridge!.Keys;
        Assert.DoesNotContain(RuleOf("a[0-9]"), bridged);
        Assert.Contains(RuleOf("b[0-9]"), bridged);
    }

    // ── Saying it ──────────────────────────────────────────────

    private static string[] Diagnostics(string reports) =>
        [.. RootOf(DataFileOf(reports), "diagnostics")?.AsArray().Select(d => $"{d!["kind"]}: {d["message"]}") ?? []];

    [Fact]
    public void A_run_with_a_history_and_no_suite_says_so_once()
    {
        string Unfound(string folder, Action<ReportConfigurationOptions>? configure = null, Func<string, string?>? env = null)
        {
            RunSuite.AnswerForTests.Value = RunSuite.Look(["Shop.Api", Orders], null, "testhost", bundled: false);
            try { return _world.Run("gh", 1, folder, Green, configure: options => { options.SuiteName = null; configure?.Invoke(options); }, more: env); }
            finally { RunSuite.AnswerForTests.Value = null; }
        }

        var said = Assert.Single(Diagnostics(Unfound("none")), d => d.Contains("no suite was found", StringComparison.Ordinal));
        Assert.StartsWith("Other: no suite was found for this run: its output folder holds 2 .deps.json files and testhost was started with none of them", said, StringComparison.Ordinal);
        Assert.Contains("SuiteName", said, StringComparison.Ordinal);

        // Not where there is one, nor with history off, nor for a run nobody says a test project made.
        Assert.DoesNotContain(Diagnostics(Unfound("set", options => options.SuiteName = "Mine")), d => d.Contains("no suite", StringComparison.Ordinal));
        Assert.DoesNotContain(Diagnostics(Unfound("off", options => options.HistoryFilePath = null, name => name == HistoryFormat.EnvironmentVariable ? HistoryFormat.EnvironmentOff : null)), d => d.Contains("no suite", StringComparison.Ordinal));
        Assert.DoesNotContain(Diagnostics(Unfound("nowhere", options => options.HistoryFilePath = null)), d => d.Contains("no suite", StringComparison.Ordinal));
        Assert.DoesNotContain(Diagnostics(Run(2, "found", Green)), d => d.Contains("no suite", StringComparison.Ordinal));
    }

    [Fact]
    public void An_ingest_without_a_suite_is_not_told_to_find_one()
    {
        // A capture does not say which test project it is of, and nobody can tell from the folder of whatever ingests it.
        RunSuite.AnswerForTests.Value = RunSuite.Look(["Kronikol.Tool"], null, "Kronikol.Tool", bundled: false);
        try
        {
            IngestPipeline.Run(new IngestRequest
            {
                TestRecords = [new TestRunRecord { Event = "start", TestId = "t1", TestName = "Pays", Feature = "Orders", Timestamp = At(1) }, new TestRunRecord { Event = "end", TestId = "t1", Status = "passed", Timestamp = At(1, 1) }],
                Options = new ReportConfigurationOptions { ReportsFolderPath = _world.In("ingest"), HistoryFilePath = _world.Ledger, GenerateTestRunReport = false, GenerateLabsReport = false, GenerateSpecificationsReport = false, WriteRunSummaryToConsole = false }
            });
        }
        finally { RunSuite.AnswerForTests.Value = null; }

        Assert.Null(RootOf(DataFileOf(_world.In("ingest")), "suite"));
        Assert.DoesNotContain(Diagnostics(_world.In("ingest")), d => d.Contains("no suite", StringComparison.Ordinal));
    }
}
