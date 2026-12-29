using System.Text.Json;
using Kronikol.History;
using Kronikol.Reports;
using Kronikol.Tool;

namespace Kronikol.Tests.Tool;

/// <summary>
/// The 3.10.0 maintenance verbs (plans/CROSS_RUN_HISTORY_PLAN.md §7.3, §7.4, §7.6): quarantine, rename
/// aliases, the doctor, and imports from reports the run did not write - other Kronikol reports, CTRF
/// documents, Allure results - so a team's existing history is not thrown away on day one.
/// </summary>
public class HistoryMaintenanceTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("kronikol-maint").FullName;

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
        GC.SuppressFinalize(this);
    }

    private string Ledger => Path.Combine(_dir, ".kronikol", "history.jsonl");

    private static (string Out, string Err, int Exit) Run(params string[] args)
    {
        var output = new StringWriter();
        var error = new StringWriter();
        var exit = HistoryCommand.Run(args, output, error, _ => null);
        return (output.ToString(), error.ToString(), exit);
    }

    private static HistoryRoster Roster(string suite, params (string Id, string Name)[] entries) =>
        HistoryRoster.Create(suite, entries.Select(e => new HistoryRosterEntry(e.Id, e.Name, "Checkout", null)).ToArray());

    private void Seed(HistoryRoster roster, params string[] results)
    {
        for (var i = 0; i < results.Length; i++)
            HistoryLedgerWriter.Append(Ledger, roster, new HistoryRun
            {
                Id = $"gh:{i + 1}:1", Suite = roster.Suite, Partial = false, At = new DateTimeOffset(2026, 9, 1, 0, 0, 0, TimeSpan.Zero).AddHours(i),
                Branch = "main", Commit = "c", Provider = "GitHubActions", Url = null, Shards = 1, RosterHash = roster.Hash,
                Results = results[i], Attempts = new string('-', results[i].Length),
                Errors = results[i].Select(r => r == 'F' ? "e1" : null).ToArray(),
                ErrorText = results[i].Contains('F') ? new Dictionary<string, string> { ["e1"] = "boom" } : new Dictionary<string, string>()
            }, "3.10.0");
    }

    // ─── quarantine ────────────────────────────────────────────

    [Fact]
    public void Quarantine_adds_lists_and_releases_entries_beside_the_ledger()
    {
        Seed(Roster("Suite", ("aaaabbbbccccdddd", "Pay")), "P");

        var added = Run("quarantine", "sid:aaaabbbbccccdddd", "--reason", "ticket 123", "--by", "me", "--until", "2026-12-31", "--history", Ledger);
        Assert.True(added.Exit == 0, added.Err);
        Assert.Contains("quarantined aaaabbbbccccdddd", added.Out);
        var file = JsonDocument.Parse(ReportHtml.Read(Path.Combine(_dir, ".kronikol", "quarantine.json"))).RootElement;
        var entry = Assert.Single(file.GetProperty("entries").EnumerateArray());
        Assert.Equal("ticket 123", entry.GetProperty("reason").GetString());
        Assert.Equal("2026-12-31", entry.GetProperty("until").GetString());

        // Released entries leave the file: the list is what is quarantined now, not a log of what was.
        var listed = Run("quarantine", "--list", "--history", Ledger);
        var released = Run("quarantine", "aaaabbbbccccdddd", "--release", "--history", Ledger);
        var empty = Run("quarantine", "--list", "--history", Ledger);

        Assert.Contains("ticket 123", listed.Out);
        Assert.True(released.Exit == 0, released.Err);
        Assert.Contains("released", released.Out);
        Assert.Contains("nothing is quarantined", empty.Out);
    }

    [Fact]
    public void Quarantine_needs_a_reason_and_a_real_id()
    {
        Seed(Roster("Suite", ("aaaabbbbccccdddd", "Pay")), "P");

        Assert.Equal(2, Run("quarantine", "aaaabbbbccccdddd", "--history", Ledger).Exit);
        Assert.Contains("--reason", Run("quarantine", "aaaabbbbccccdddd", "--history", Ledger).Err);
        Assert.Equal(2, Run("quarantine", "not-an-id", "--reason", "x", "--history", Ledger).Exit);
        Assert.Equal(2, Run("quarantine", "aaaabbbbccccdddd", "--reason", "x", "--until", "someday", "--history", Ledger).Exit);
    }

    // ─── rename ────────────────────────────────────────────────

    [Fact]
    public void Rename_records_an_alias_that_the_analysis_follows()
    {
        var old = Roster("Suite", ("0000000000000001", "Pay by card"));
        Seed(old, "F", "F", "F");

        var (output, error, exit) = Run("rename", "0000000000000001", "1111111111111111", "--history", Ledger);

        Assert.True(exit == 0, error);
        Assert.Contains("0000000000000001 → 1111111111111111", output);
        var aliases = HistoryAliases.Load(Path.Combine(_dir, ".kronikol", "aliases.json"));
        Assert.Equal("1111111111111111", aliases.Current("0000000000000001"));

        // The renamed scenario keeps its history: three failures before, failing now = always failing.
        var renamed = Roster("Suite", ("1111111111111111", "Pay by card"));
        var ledger = HistoryLedgerReader.Read(Ledger, 50).Ledger!;
        var verdicts = HistoryAnalyzer.Analyse(ledger, renamed, new HistoryRun
        {
            Id = "gh:9:1", Suite = "Suite", Partial = false, At = DateTimeOffset.UtcNow, Branch = "main", Commit = null, Provider = null, Url = null,
            Shards = 1, RosterHash = renamed.Hash, Results = "F", Attempts = "-"
        }, new HistoryAnalysisOptions(), aliases: aliases);
        Assert.Equal(HistoryVerdictKind.AlwaysFailing, verdicts.Scenarios[0].Primary);
    }

    [Fact]
    public void Record_suggests_renames_and_accepts_them_on_request()
    {
        // The previous full run had "Pay by card" under one id; the new fragment has the same feature
        // and name under another id and no longer has the old one. That is a rename, not a deletion
        // plus an addition, and saying so is what keeps the history attached.
        var old = Roster("Suite", ("0000000000000001", "Pay by card"), ("0000000000000002", "Refund"));
        Seed(old, "PP", "PP");
        var renamed = Roster("Suite", ("1111111111111111", "Pay by card"), ("0000000000000002", "Refund"));
        var directory = Path.Combine(_dir, "run");
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, HistoryFormat.FragmentFileName), HistoryFragment.Write(renamed, new HistoryRun
        {
            Id = "gh:9:1", Suite = "Suite", Partial = null, At = DateTimeOffset.UtcNow, Branch = "main", Commit = null, Provider = null, Url = null,
            Shards = 1, RosterHash = renamed.Hash, Results = "PP", Attempts = "--"
        }, "3.10.0"));

        var suggested = Run("record", directory, "--history", Ledger);
        Assert.True(suggested.Exit == 0, suggested.Err);
        Assert.Contains("1 scenario(s) look renamed", suggested.Out);
        Assert.Contains("--accept-renames", suggested.Out);
        Assert.False(File.Exists(Path.Combine(_dir, ".kronikol", "aliases.json")));

        File.Delete(Ledger);
        Seed(old, "PP", "PP");
        var accepted = Run("record", directory, "--history", Ledger, "--accept-renames");
        Assert.True(accepted.Exit == 0, accepted.Err);
        Assert.Contains("aliased 0000000000000001 → 1111111111111111", accepted.Out);
        Assert.Equal("1111111111111111", HistoryAliases.Load(Path.Combine(_dir, ".kronikol", "aliases.json")).Current("0000000000000001"));
    }

    // ─── doctor ────────────────────────────────────────────────

    private void SeedNoSuite(int n, string? by, params string[] names) => SeedNoSuite(n, by, oldest: null, names);

    private void SeedNoSuite(int n, string? by, string? oldest, string[] names)
    {
        var roster = HistoryRoster.Create(null, names.Select(name => new HistoryRosterEntry(ScenarioStableId.Compute(null, "Checkout", name), name, "Checkout", null)).ToArray());
        Assert.Equal(HistoryAppendOutcome.Appended, HistoryLedgerWriter.Append(Ledger, roster, new HistoryRun
        {
            Id = $"gh:{n}:1", Suite = null, Partial = false, At = new DateTimeOffset(2026, 9, 1, 0, 0, 0, TimeSpan.Zero).AddHours(n), Branch = "main", Commit = "c", Provider = "GitHubActions",
            Url = null, Shards = 1, RosterHash = roster.Hash, Results = new string('P', names.Length), Attempts = new string('-', names.Length), Generator = by, OldestGenerator = oldest
        }, "test").Outcome);
    }

    [Fact]
    public void Doctor_counts_only_the_runs_without_a_suite_that_a_name_would_help()
    {
        Run("init", "--history", Ledger);
        SeedNoSuite(1, null, "Pay");
        SeedNoSuite(2, "5.35.2", "Pay");

        var before = Run("doctor", "--history", Ledger);
        // An older Kronikol did not find every project's suite. Setting one now would start the project's history again; a newer package reads these.
        Assert.Contains("ok       2 runs recorded with no suite by a Kronikol that did not find every project's: read among their own suite's once their project runs on "
                        + $"{HistoryFormat.SuitesFoundSince} or later", before.Out, StringComparison.Ordinal);
        Assert.DoesNotContain("SuiteName", before.Out, StringComparison.Ordinal);
        Assert.Equal(0, before.Exit);

        SeedNoSuite(3, HistoryFormat.SuitesFoundSince.ToString(), "Pay");
        var since = Run("doctor", "--history", Ledger);
        Assert.Contains("ok       2 runs recorded with no suite by a Kronikol", since.Out, StringComparison.Ordinal);
        Assert.Contains("problem  1 run recorded with no suite, which shares its history with every other recorded with none: set ReportConfigurationOptions.SuiteName, or give the ingest its --suite",
            since.Out, StringComparison.Ordinal);
        Assert.Equal(1, since.Exit);

        // An ingest of this version, folded into one line with a project's run on the earlier package.
        SeedNoSuite(4, HistoryFormat.SuitesFoundSince.ToString(), oldest: "5.38.1", ["Pay", "Opens the shop"]);
        Assert.Contains("ok       3 runs recorded with no suite by a Kronikol", Run("doctor", "--history", Ledger).Out, StringComparison.Ordinal);
    }

    [Fact]
    public void Doctor_names_a_quarantine_from_before_the_suite_was_found()
    {
        Run("init", "--history", Ledger);
        var (then, now) = (ScenarioStableId.Compute(null, "Checkout", "Pay"), ScenarioStableId.Compute("Shop.Tests", "Checkout", "Pay"));
        SeedNoSuite(1, "5.35.2", "Pay");
        var roster = Roster("Shop.Tests", (now, "Pay"), ("aaaabbbbccccdddd", "Refund"));
        Assert.Equal(HistoryAppendOutcome.Appended, HistoryLedgerWriter.Append(Ledger, roster, new HistoryRun
        {
            Id = "gh:2:1", Suite = "Shop.Tests", Partial = false, At = new DateTimeOffset(2026, 9, 2, 0, 0, 0, TimeSpan.Zero), Branch = "main", Commit = "c", Provider = "GitHubActions",
            Url = null, Shards = 1, RosterHash = roster.Hash, Results = "PP", Attempts = "--", Aliases = new Dictionary<string, string> { [then] = now }, Generator = HistoryFormat.SuitesFoundSince.ToString()
        }, "test").Outcome);
        Run("quarantine", then, "--reason", "ticket 1", "--history", Ledger);
        Run("quarantine", "aaaabbbbccccdddd", "--reason", "ticket 2", "--history", Ledger);

        var said = Run("doctor", "--history", Ledger);

        Assert.Equal(0, said.Exit);
        Assert.Contains("ok       2 quarantined", said.Out, StringComparison.Ordinal);
        Assert.Contains($"ok       1 quarantined under an id from before the suite was found, which holds still: {then} is now {now} of Shop.Tests", said.Out, StringComparison.Ordinal);

        // Nothing where every entry is under the id of today.
        Run("quarantine", then, "--release", "--history", Ledger);
        Assert.DoesNotContain("holds still", Run("doctor", "--history", Ledger).Out, StringComparison.Ordinal);
    }

    [Fact]
    public void Rename_says_that_it_leaves_a_quarantine_behind()
    {
        // The gate tripped on the renamed test, and nothing had said why.
        Run("init", "--history", Ledger);
        Run("quarantine", "aaaabbbbccccdddd", "--reason", "ticket 2", "--history", Ledger);

        Assert.Contains("aaaabbbbccccdddd is quarantined, and 1111222233334444 is not", Run("rename", "aaaabbbbccccdddd", "1111222233334444", "--history", Ledger).Out, StringComparison.Ordinal);
        Assert.DoesNotContain("quarantined", Run("rename", "1111222233334444", "5555666677778888", "--history", Ledger).Out, StringComparison.Ordinal);
    }

    [Fact]
    public void Doctor_reports_a_healthy_ledger_and_what_it_holds()
    {
        Seed(Roster("Suite", ("aaaabbbbccccdddd", "Pay")), "P", "F", "P");
        File.WriteAllText(Path.Combine(_dir, ".gitattributes"), HistoryFormat.GitAttributesLine + "\n");

        var (output, error, exit) = Run("doctor", "--history", Ledger);

        Assert.True(exit == 0, error);
        Assert.Contains("ledger", output);
        Assert.Contains("1 suite", output);
        Assert.Contains("3 runs", output);
        Assert.Contains("merge=union", output);
        Assert.Contains("ok", output);
    }

    [Fact]
    public void Doctor_names_the_missing_attribute_the_damaged_line_and_the_expired_quarantine()
    {
        Seed(Roster("Suite", ("aaaabbbbccccdddd", "Pay")), "P");
        File.AppendAllText(Ledger, "{\"t\":\"run\",\"id\":\"torn");
        var quarantine = new HistoryQuarantineList();
        quarantine.Add("aaaabbbbccccdddd", "old", "me", new DateOnly(2026, 1, 1), new DateOnly(2026, 2, 1));
        quarantine.Save(Path.Combine(_dir, ".kronikol", "quarantine.json"));

        var (output, _, exit) = Run("doctor", "--history", Ledger);

        Assert.Equal(1, exit);
        Assert.Contains("merge=union", output);
        Assert.Contains("1 damaged line", output);
        Assert.Contains("expired", output);
    }

    [Fact]
    public void Doctor_names_what_an_interrupted_rotation_left_under_a_reports_directory()
    {
        Seed(Roster("Suite", ("aaaabbbbccccdddd", "Pay")), "P");
        File.WriteAllText(Path.Combine(_dir, ".gitattributes"), HistoryFormat.GitAttributesLine + "\n");
        var reports = Path.Combine(_dir, "Reports");
        var kept = Path.Combine(reports, "runs", "gh_1_1");
        Directory.CreateDirectory(kept);
        new Kronikol.Reports.RunManifest { Run = "gh:1:1", At = DateTimeOffset.UnixEpoch, Suite = "Suite", Scenarios = 3, Failed = 1 }.Write(kept);
        Directory.CreateDirectory(Path.Combine(reports, "runs", ".incoming-gh_2_1"));
        Directory.CreateDirectory(Path.Combine(reports, "runs", "no-manifest"));

        var healthy = Run("doctor", "--history", Ledger, _dir);
        var (output, _, exit) = Run("doctor", "--history", Ledger, reports);

        Assert.True(healthy.Exit == 0, healthy.Out);
        Assert.Equal(1, exit);
        Assert.Contains("1 run retained, the newest failing one gh_1_1 (1 failed)", output);
        Assert.Contains(".incoming-gh_2_1", output);
        Assert.Contains("no-manifest", output);
    }

    [Fact]
    public void Doctor_still_answers_for_a_reports_directory_when_history_is_switched_off()
    {
        // Kept runs have nothing to do with the ledger: KeepRuns works with history off, and a suite that
        // switched history off was told only that, with its reports directory never looked at (found by
        // asking it about a real one).
        var reports = Path.Combine(_dir, "Reports");
        var kept = Path.Combine(reports, "runs", "local_1");
        Directory.CreateDirectory(kept);
        new Kronikol.Reports.RunManifest { Run = "local:1", At = DateTimeOffset.UnixEpoch, Suite = "Suite", Scenarios = 3, Failed = 1 }.Write(kept);
        var output = new StringWriter();
        var error = new StringWriter();

        var exit = HistoryCommand.Run(["doctor", reports], output, error, name => name == HistoryFormat.EnvironmentVariable ? HistoryFormat.EnvironmentOff : null);

        Assert.True(exit == 0, output + error.ToString());
        Assert.Contains("1 run retained, the newest failing one local_1 (1 failed)", output.ToString());
        Assert.Contains("doctor: healthy", output.ToString());
    }

    [Theory]
    [MemberData(nameof(CultureRun.Data), MemberType = typeof(CultureRun))]
    public void Quarantine_prints_gregorian_dates_on_every_machine(string culture)
    {
        Seed(Roster("Suite", ("aaaabbbbccccdddd", "Pay")), "P");
        var before = DateTime.UtcNow.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

        var added = CultureRun.Under(culture, () => Run("quarantine", "sid:aaaabbbbccccdddd", "--reason", "ticket 123", "--until", "2026-12-31", "--history", Ledger));
        var listed = CultureRun.Under(culture, () => Run("quarantine", "--list", "--history", Ledger));
        var after = DateTime.UtcNow.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

        Assert.Contains("quarantined aaaabbbbccccdddd: ticket 123 until 2026-12-31 → ", added.Out);
        Assert.Contains("  until 2026-12-31", listed.Out);
        Assert.True(listed.Out.Contains($"  since {before}", StringComparison.Ordinal) || listed.Out.Contains($"  since {after}", StringComparison.Ordinal), listed.Out);
    }

    // ─── import ────────────────────────────────────────────────

    [Theory]
    [MemberData(nameof(CultureRun.Data), MemberType = typeof(CultureRun))]
    public void Import_prints_each_run_with_a_gregorian_time_on_every_machine(string culture)
    {
        var directory = Path.Combine(_dir, "old-run");
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "TestRunReport.json"), """
            {
              "kronikolVersion": "3.2.0", "formatVersion": 1, "suite": "Suite",
              "startTime": "2026-08-01T10:00:00Z", "endTime": "2026-08-01T10:05:00Z",
              "ciMetadata": { "provider": "GitHubActions", "branch": "main", "commitSha": "abc", "runId": "500", "runAttempt": "1" },
              "features": [ { "name": "Checkout", "labels": [], "scenarios": [
                { "id": "t0", "stableId": "aaaabbbbccccdddd", "name": "Pay", "result": "Passed", "durationSeconds": 1.5, "labels": [], "categories": [], "steps": [], "httpInteractions": [] }
              ] } ]
            }
            """);

        var (output, error, exit) = CultureRun.Under(culture, () => Run("import", directory, "--history", Ledger));

        Assert.True(exit == 0, error);
        Assert.Matches(@"imported   gh:500:1  Suite  1 scenarios  2026-08-01T10:0\d:00Z", output);
    }

    /// <summary>A file a report attached is no run to import, whatever its name. A retained run is, which is what import is for: <c>runs/</c> stays in.</summary>
    [Theory]
    [InlineData("attachments", new[] { "gh:500:1" })]
    [InlineData("runs/gh_499_1", new[] { "gh:499:1", "gh:500:1" })]
    public void Import_leaves_what_a_report_attached_and_reads_what_it_retained(string reserved, string[] imported)
    {
        var directory = Path.Combine(_dir, "with-reserved");
        var folder = Path.Combine(directory, reserved.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(folder);
        foreach (var (at, id) in new[] { (directory, "500"), (folder, "499") })
            File.WriteAllText(Path.Combine(at, "TestRunReport.json"), $$"""
                {
                  "kronikolVersion": "3.2.0", "formatVersion": 1, "suite": "Suite",
                  "startTime": "2026-08-01T10:00:00Z", "endTime": "2026-08-01T10:05:00Z",
                  "ciMetadata": { "provider": "GitHubActions", "branch": "main", "commitSha": "abc", "runId": "{{id}}", "runAttempt": "1" },
                  "features": [ { "name": "Checkout", "labels": [], "scenarios": [
                    { "id": "t0", "stableId": "aaaabbbbccccdddd", "name": "Pay", "result": "Passed", "durationSeconds": 1.5, "labels": [], "categories": [], "steps": [], "httpInteractions": [] }
                  ] } ]
                }
                """);

        var (_, error, exit) = Run("import", directory, "--history", Ledger);

        Assert.True(exit == 0, error);
        Assert.Equal(imported, HistoryLedgerReader.Read(Ledger, 50).Ledger!.Runs("Suite").Select(run => run.Id).Order());
    }

    [Fact]
    public void Import_of_ctrf_leaves_a_stray_file_under_attachments()
    {
        var directory = Path.Combine(_dir, "ctrf-attached");
        Directory.CreateDirectory(Path.Combine(directory, "attachments"));
        File.WriteAllText(Path.Combine(directory, "attachments", "notes.json"), "not json");
        File.WriteAllText(Path.Combine(directory, "ctrf-report.json"), """
            {
              "reportFormat": "CTRF", "specVersion": "0.0.0",
              "results": {
                "tool": { "name": "Other" },
                "summary": { "tests": 1, "passed": 1, "failed": 0, "pending": 0, "skipped": 0, "other": 0, "start": 1, "stop": 2 },
                "tests": [ { "name": "Refund", "suite": "Checkout", "status": "passed", "duration": 40 } ],
                "environment": { "branchName": "main", "commit": "abc1234", "buildNumber": "77" }
              }
            }
            """);

        var (_, error, exit) = Run("import", directory, "--from-ctrf", "--suite", "Suite", "--history", Ledger);

        Assert.True(exit == 0, error);
        Assert.Single(HistoryLedgerReader.Read(Ledger, 50).Ledger!.Runs("Suite"));
    }

    [Fact]
    public void Import_reads_a_kronikol_report_that_has_no_fragment()
    {
        var directory = Path.Combine(_dir, "old-run");
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "TestRunReport.json"), """
            {
              "kronikolVersion": "3.2.0", "formatVersion": 1, "suite": "Suite",
              "startTime": "2026-08-01T10:00:00Z", "endTime": "2026-08-01T10:05:00Z",
              "ciMetadata": { "provider": "GitHubActions", "branch": "main", "commitSha": "abc", "runId": "500", "runAttempt": "1" },
              "features": [ { "name": "Checkout", "labels": [], "scenarios": [
                { "id": "t0", "stableId": "aaaabbbbccccdddd", "name": "Pay", "result": "Failed", "durationSeconds": 1.5, "errorMessage": "boom", "labels": [], "categories": [], "steps": [], "httpInteractions": [] }
              ] } ]
            }
            """);

        var (output, error, exit) = Run("import", directory, "--history", Ledger);

        Assert.True(exit == 0, error);
        Assert.Contains("imported   gh:500:1", output);
        var run = Assert.Single(HistoryLedgerReader.Read(Ledger, 50).Ledger!.Runs("Suite"));
        Assert.Equal("F", run.Results);
        Assert.Equal([1500], run.Durations);
        Assert.Equal("main", run.Branch);
    }

    [Fact]
    public void Import_keeps_a_fragments_bridge_only_while_the_ledger_window_holds_its_rule()
    {
        // A fragment bridges every rule Kronikol keeps (#190 R0): record kept the ones the ledger's window holds, and until
        // #192 R1 import wrote them all.
        var directory = Path.Combine(_dir, "bridged-run");
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "TestRunReport.json"), """
            {
              "kronikolVersion": "5.16.1", "formatVersion": 1, "suite": "Suite",
              "startTime": "2026-08-01T10:00:00Z", "endTime": "2026-08-01T10:05:00Z",
              "ciMetadata": { "provider": "GitHubActions", "branch": "main", "commitSha": "abc", "runId": "500", "runAttempt": "1" },
              "features": [ { "name": "Checkout", "labels": [], "scenarios": [
                { "id": "t0", "stableId": "aaaabbbbccccdddd", "name": "Pay", "result": "Passed", "durationSeconds": 1.5, "labels": [], "categories": [], "steps": [], "httpInteractions": [] }
              ] } ]
            }
            """);
        var roster = HistoryRoster.Create("Suite", [new HistoryRosterEntry("aaaabbbbccccdddd", "Pay", "Checkout", null)]);
        var run = new HistoryRun
        {
            Id = "gh:500:1", Suite = "Suite", Partial = false, At = new DateTimeOffset(2026, 8, 1, 10, 5, 0, TimeSpan.Zero),
            Branch = "main", Commit = "abc", Provider = "GitHubActions", Url = null, Shards = 1, RosterHash = roster.Hash,
            Results = "P", Attempts = "-", Durations = [1500], Calls = [1], ShapeSet = ["aaaaaaaa"], ShapeOrdered = ["aaaaaaaa"],
            Errors = null, ErrorText = new Dictionary<string, string>(), Deps = ["Test>orders"], ShapeVersion = InteractionShape.Version,
            Bridge = new Dictionary<string, HistoryBridge> { ["6"] = new() { ShapeSet = ["bbbbbbbb"], ShapeOrdered = ["bbbbbbbb"] } }
        };
        File.WriteAllText(Path.Combine(directory, HistoryFormat.FragmentFileName), HistoryFragment.Write(roster, run, "5.16.1"));

        var (_, error, exit) = Run("import", directory, "--history", Ledger);

        Assert.True(exit == 0, error);
        Assert.Null(Assert.Single(HistoryLedgerReader.Read(Ledger, 50).Ledger!.Runs("Suite")).Bridge);
    }

    [Fact]
    public void Import_reads_ctrf_documents_and_keys_them_the_same_way_the_run_would()
    {
        var directory = Path.Combine(_dir, "ctrf");
        Directory.CreateDirectory(directory);
        var expected = ScenarioStableId.Compute("Suite", "Checkout", "Pay");
        File.WriteAllText(Path.Combine(directory, "ctrf-report.json"), """
            {
              "reportFormat": "CTRF", "specVersion": "0.0.0",
              "results": {
                "tool": { "name": "Other" },
                "summary": { "tests": 2, "passed": 1, "failed": 1, "pending": 0, "skipped": 0, "other": 0, "start": 1756720800000, "stop": 1756721100000 },
                "tests": [
                  { "name": "Pay", "suite": "Checkout", "status": "failed", "duration": 1500, "retries": 0, "flaky": false, "message": "boom" },
                  { "name": "Refund", "suite": "Checkout", "status": "passed", "duration": 40, "retries": 1, "flaky": true }
                ],
                "environment": { "branchName": "main", "commit": "abc1234", "buildNumber": "77" }
              }
            }
            """);

        var (output, error, exit) = Run("import", directory, "--from-ctrf", "--suite", "Suite", "--history", Ledger);

        Assert.True(exit == 0, error);
        Assert.Contains("imported   ctrf:", output);
        var ledger = HistoryLedgerReader.Read(Ledger, 50).Ledger!;
        var run = Assert.Single(ledger.Runs("Suite"));
        var roster = ledger.Roster(run.RosterHash)!;
        Assert.Equal(expected, roster.Ids[0]);
        Assert.Equal("FP", run.Results);
        Assert.Equal("-2", run.Attempts);
        Assert.Equal("main", run.Branch);
        Assert.Equal("boom", run.ErrorAt(0));
    }

    [Fact]
    public void Import_reads_allure_results_keeping_the_last_attempt_of_each_test()
    {
        var directory = Path.Combine(_dir, "allure-results");
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "a-result.json"), """
            { "uuid": "a", "historyId": "h1", "fullName": "Checkout.Pay", "name": "Pay", "status": "failed", "start": 1756720800000, "stop": 1756720801000,
              "labels": [ { "name": "suite", "value": "Checkout" } ], "statusDetails": { "message": "boom" } }
            """);
        File.WriteAllText(Path.Combine(directory, "b-result.json"), """
            { "uuid": "b", "historyId": "h1", "fullName": "Checkout.Pay", "name": "Pay", "status": "passed", "start": 1756720802000, "stop": 1756720803000,
              "labels": [ { "name": "suite", "value": "Checkout" } ] }
            """);
        File.WriteAllText(Path.Combine(directory, "c-result.json"), """
            { "uuid": "c", "historyId": "h2", "fullName": "Checkout.Refund", "name": "Refund", "status": "broken", "start": 1756720800000, "stop": 1756720805000,
              "labels": [ { "name": "feature", "value": "Refunds" } ] }
            """);

        var (output, error, exit) = Run("import", directory, "--from-allure", "--suite", "Suite", "--branch", "main", "--run-id", "allure:1", "--history", Ledger);

        Assert.True(exit == 0, error);
        Assert.Contains("imported   allure:1", output);
        var ledger = HistoryLedgerReader.Read(Ledger, 50).Ledger!;
        var run = Assert.Single(ledger.Runs("Suite"));
        var roster = ledger.Roster(run.RosterHash)!;
        Assert.Equal(2, roster.Count);
        var pay = roster.IndexOf(ScenarioStableId.Compute("Suite", "Checkout", "Pay"));
        var refund = roster.IndexOf(ScenarioStableId.Compute("Suite", "Refunds", "Refund"));
        Assert.True(pay >= 0 && refund >= 0);
        Assert.Equal('P', run.ResultAt(pay));
        Assert.Equal(2, run.AttemptAt(pay));
        Assert.Equal('F', run.ResultAt(refund));
        Assert.Equal("main", run.Branch);
    }

    // The audit of #165 (2026-10-15): a run keys a failure by FailureText.ClusterKey, which reads a Shouldly message's
    // check, and without the caller's source its expected value; the import keyed by the first line alone, so a ledger
    // holding both an imported run and a recorded one read the same failure as a new cause where they met.
    [Fact]
    public void Import_keys_a_failure_as_the_run_itself_would()
    {
        const string withSource = "result\n    should be\n5\n    but was\n3";
        const string withoutSource = "4\n    should be\n5\n    but was not";
        var ctrf = Path.Combine(_dir, "ctrf-keys");
        Directory.CreateDirectory(ctrf);
        File.WriteAllText(Path.Combine(ctrf, "ctrf-report.json"), """
            {
              "reportFormat": "CTRF", "specVersion": "0.0.0",
              "results": {
                "tool": { "name": "Other" },
                "summary": { "tests": 2, "passed": 0, "failed": 2, "pending": 0, "skipped": 0, "other": 0, "start": 1756720800000, "stop": 1756721100000 },
                "tests": [
                  { "name": "Pay", "suite": "Checkout", "status": "failed", "duration": 15, "message": "result\n    should be\n5\n    but was\n3" },
                  { "name": "Refund", "suite": "Checkout", "status": "failed", "duration": 15, "message": "4\n    should be\n5\n    but was not" }
                ]
              }
            }
            """);
        var allure = Path.Combine(_dir, "allure-keys");
        Directory.CreateDirectory(allure);
        File.WriteAllText(Path.Combine(allure, "a-result.json"), """
            { "uuid": "a", "historyId": "h1", "fullName": "Checkout.Pay", "name": "Pay", "status": "failed", "start": 1756720800000, "stop": 1756720801000,
              "labels": [ { "name": "suite", "value": "Checkout" } ], "statusDetails": { "message": "result\n    should be\n5\n    but was\n3" } }
            """);
        File.WriteAllText(Path.Combine(allure, "b-result.json"), """
            { "uuid": "b", "historyId": "h2", "fullName": "Checkout.Refund", "name": "Refund", "status": "failed", "start": 1756720800000, "stop": 1756720801000,
              "labels": [ { "name": "suite", "value": "Checkout" } ], "statusDetails": { "message": "4\n    should be\n5\n    but was not" } }
            """);

        var (_, ctrfError, ctrfExit) = Run("import", ctrf, "--from-ctrf", "--suite", "Ctrf", "--history", Ledger);
        var (_, allureError, allureExit) = Run("import", allure, "--from-allure", "--suite", "Allure", "--run-id", "allure:1", "--history", Ledger);

        Assert.True(ctrfExit == 0, ctrfError);
        Assert.True(allureExit == 0, allureError);
        var ledger = HistoryLedgerReader.Read(Ledger, 50).Ledger!;
        foreach (var suite in new[] { "Ctrf", "Allure" })
        {
            var run = Assert.Single(ledger.Runs(suite));
            var roster = ledger.Roster(run.RosterHash)!;
            var pay = roster.IndexOf(ScenarioStableId.Compute(suite, "Checkout", "Pay"));
            var refund = roster.IndexOf(ScenarioStableId.Compute(suite, "Checkout", "Refund"));
            Assert.Equal("result should be", run.ErrorAt(pay));
            Assert.Equal("should be 5", run.ErrorAt(refund));
            Assert.Equal(FailureText.ClusterKey(withSource), run.ErrorAt(pay));
            Assert.Equal(FailureText.ClusterKey(withoutSource), run.ErrorAt(refund));
        }
    }

    [Fact]
    public void Import_refuses_a_directory_with_nothing_it_understands()
    {
        var directory = Path.Combine(_dir, "empty");
        Directory.CreateDirectory(directory);

        Assert.Equal(2, Run("import", directory, "--history", Ledger).Exit);
        Assert.Equal(2, Run("import", directory, "--from-ctrf", "--from-allure", "--history", Ledger).Exit);
    }
}
