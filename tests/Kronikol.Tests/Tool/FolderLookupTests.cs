using System.Diagnostics;
using System.Security.AccessControl;
using System.Security.Principal;
using Kronikol.History;
using Kronikol.Ingestion;
using Kronikol.Reports;
using Kronikol.Tests.Compression;
using Kronikol.Tool;

namespace Kronikol.Tests.Tool;

/// <summary>
/// Looking for reports below a folder. The block <c>kronikol init-agents</c> writes sends an agent to
/// <c>kronikol query summary .</c> at a repository's root, so the walk meets whatever a repository holds: a container's data
/// folder that belongs to another user, workspace packages linked into each other's <c>node_modules</c>, a report two paths
/// lead to. Until 5.35.3 the first two ended every command that looks below a folder with an unhandled exception, and the
/// answer did not say which report it came from (plans/AGENTS_IGNORE_PLAN.md section 2.6, F5 to F7).
/// </summary>
public class FolderLookupTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("kronikol-lookup").FullName;
    private readonly List<string> _unlisted = [];

    private string Repository => Path.Combine(_root, "repository");

    // ─── Which report the answer is about ──────────────────────

    [Theory]
    [InlineData("query", "summary")]
    [InlineData("query", "failures")]
    [InlineData("ctrf")]
    [InlineData("card")]
    [InlineData("decode")]
    public void A_report_found_below_the_folder_is_named(params string[] command)
    {
        var report = Report("tests/A.Tests/bin/Debug/net10.0/Reports");

        var (exit, output, error) = Run([.. command, Repository]);

        Assert.True(exit == 0, error);
        Assert.NotEqual("", output);
        Assert.Equal($"Reading {report}, the only report under {Repository}", error.Trim());
    }

    [Fact]
    public void A_report_in_the_folder_given_is_read_without_a_word()
    {
        Report("tests/A.Tests/bin/Debug/net10.0/Reports");

        var (exit, _, error) = Run("query", "summary", Path.Combine(Repository, "tests", "A.Tests", "bin", "Debug", "net10.0", "Reports"));

        Assert.Equal(0, exit);
        Assert.Equal("", error);
    }

    [Fact]
    public void A_kept_run_found_below_the_folder_is_named_too()
    {
        var folder = Path.GetDirectoryName(Report("tests/A.Tests/bin/Debug/net10.0/Reports"))!;
        var kept = Path.Combine(folder, "runs", "gh_1_1");
        KrklReports.WriteKrkl(Path.Combine(_root, "source", "TestRunReport.json"), kept);
        new RunManifest { Run = "gh:1:1", At = DateTimeOffset.UnixEpoch, Failed = 1, Scenarios = 3, Files = ["TestRunReport.krkl"] }.Write(kept);

        var (exit, _, error) = Run("query", "failures", Repository, "--run", "last-failed");
        var (beside, _, quiet) = Run("query", "failures", folder, "--run", "last-failed");

        Assert.True(exit == 0, error);
        Assert.Equal($"Reading {Path.Combine(kept, "TestRunReport.krkl")}", error.Trim());
        Assert.True(beside == 0, quiet);
        Assert.Equal("", quiet);

        var data = RefuseListing("data/postgres");
        Assert.Contains($"Could not list {data}, ", Run("query", "failures", Repository, "--run", "last-failed").Error, StringComparison.Ordinal);
    }

    // ─── A folder this user may not list ───────────────────────

    [Theory]
    [InlineData("query", "summary")]
    [InlineData("query", "failures")]
    [InlineData("ctrf")]
    [InlineData("card")]
    [InlineData("decode")]
    public void A_folder_that_cannot_be_listed_is_named_and_the_lookup_goes_on(params string[] command)
    {
        Report("tests/A.Tests/bin/Debug/net10.0/Reports");
        var data = RefuseListing("data/postgres");

        var (exit, output, error) = Run([.. command, Repository]);

        Assert.True(exit == 0, error);
        Assert.NotEqual("", output);
        Assert.Contains($"Could not list {data}, so a report in it is not found.", error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(1, ", so a report in it is not found.")]
    [InlineData(2, " and 1 more folder, so a report in them is not found.")]
    [InlineData(3, " and 2 more folders, so a report in them is not found.")]
    public void Where_no_report_is_found_the_folders_that_could_not_be_listed_are_named_too(int refused, string rest)
    {
        Directory.CreateDirectory(Path.Combine(Repository, "src"));
        foreach (var folder in new[] { "data/redis", "data/zookeeper" }.Take(refused - 1))
            RefuseListing(folder);
        var data = RefuseListing("data/postgres");

        var (exit, output, error) = Run("query", "summary", Repository);

        Assert.Equal(2, exit);
        Assert.Equal("", output);
        // With no full stop after the folder: "under .." is not where it looked when it was given ".".
        Assert.Contains($"No TestRunReport.json or TestRunReport.krkl under {Repository}", error.ReplaceLineEndings("\n").Split('\n'));
        Assert.Contains($"Could not list {data}{rest}", error, StringComparison.Ordinal);
    }

    [Fact]
    public void The_refusal_is_what_json_leads_with_whatever_could_not_be_listed()
    {
        Directory.CreateDirectory(Path.Combine(Repository, "src"));
        RefuseListing("data/postgres");

        var (exit, output, _) = Run("query", "failures", Repository, "--json");

        Assert.Equal(2, exit);
        var error = System.Text.Json.JsonDocument.Parse(output).RootElement.GetProperty("error");
        Assert.Equal("noReport", error.GetProperty("kind").GetString());
        Assert.StartsWith("No TestRunReport.json", error.GetProperty("message").GetString(), StringComparison.Ordinal);
        Assert.StartsWith("Could not list", error.GetProperty("hint").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public void What_is_said_on_the_way_never_stands_in_for_the_error_in_json()
    {
        // A failure whose site names no message of its own: the envelope took the first line said, which a lookup from
        // above, or a report written both ways, makes a note about the file it reads.
        var folder = Path.GetDirectoryName(Report("tests/A.Tests/bin/Debug/net10.0/Reports"))!;
        File.Copy(Path.Combine(_root, "source", "TestRunReport.json"), Path.Combine(folder, "TestRunReport.json"));

        foreach (var given in new[] { Repository, folder })
        {
            var (exit, output, stderr) = Run("query", "failures", given, "--sort", "calls", "--json");

            Assert.Equal(2, exit);
            Assert.Contains("the newer.", stderr, StringComparison.Ordinal);
            var error = System.Text.Json.JsonDocument.Parse(output).RootElement.GetProperty("error");
            Assert.StartsWith("failures lists rows in the report's own order", error.GetProperty("message").GetString(), StringComparison.Ordinal);
            Assert.Contains("the newer.", error.GetProperty("hint").GetString(), StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// What gathers every piece below a folder cannot go on without one it may not see: the merged report, the replay or
    /// the export would read as whole. It refuses, as it did, but with a sentence where it gave a stack trace.
    /// </summary>
    [Theory]
    [InlineData("merge", "-o", "out.html")]
    [InlineData("ingest", "-o", "out")]
    [InlineData("ingest", "--spans", "", "-o", "out")]
    [InlineData("export", "--dry-run", "--out", "out.json")]
    public void What_gathers_every_piece_refuses_where_it_cannot_look(params string[] command)
    {
        File.Copy(Mergeable, Path.Combine(Directory.CreateDirectory(Path.Combine(Repository, "shard-1")).FullName, "TestRunReport.json"));
        File.WriteAllLines(Path.Combine(Repository, "calls.ndjson"), Capture());
        var data = RefuseListing("data/postgres");
        var output = Path.Combine(_root, command[^1]);

        // The spans are looked for below a folder too; the captures are then named, so that only they meet the refusal.
        var inputs = command[1] == "--spans" ? new[] { Path.Combine(Repository, "calls.ndjson"), "--spans", Repository, "-o" } : [Repository, .. command[1..^1]];
        var (exit, _, error) = Run([command[0], .. inputs, output]);

        Assert.Equal(1, exit);
        Assert.Contains(data, error, StringComparison.Ordinal);
        Assert.DoesNotContain("   at ", error, StringComparison.Ordinal);
        Assert.False(File.Exists(output) || Directory.Exists(output), "it wrote something all the same");
    }

    [Fact]
    public void A_gate_does_not_pass_over_a_folder_it_cannot_see_into()
    {
        // Another report may be in it, and an unreadable report is never a pass (the history action's gate.sh).
        var report = Report("tests/A.Tests/bin/Debug/net10.0/Reports");
        var ledger = Path.Combine(_root, "history.jsonl");
        Assert.Equal(0, Run("history", "import", report, "--history", ledger).Exit);
        var seen = Run("history", "gate", Repository, "--history", ledger);
        Assert.Contains("gate: ", seen.Output, StringComparison.Ordinal);
        Assert.Contains($"Reading {report}, the only report under {Repository}", seen.Error, StringComparison.Ordinal);
        var data = RefuseListing("data/postgres");

        var (exit, output, error) = Run("history", "gate", Repository, "--history", ledger);

        Assert.Equal(2, exit);
        Assert.DoesNotContain("gate: ", output, StringComparison.Ordinal);
        Assert.Contains($"Could not list {data}", error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("runs/gh_1_1")]
    [InlineData("baseline")]
    [InlineData("attachments")]
    public void A_folder_nothing_would_have_been_taken_from_stops_nothing(string folder)
    {
        File.Copy(Mergeable, Path.Combine(Directory.CreateDirectory(Path.Combine(Repository, "Reports")).FullName, "TestRunReport.json"));
        RefuseListing("Reports/" + folder);

        var (exit, _, error) = Run("merge", Repository, "-o", Path.Combine(_root, "out.html"));
        var (asked, _, said) = Run("query", "summary", Repository);

        Assert.True(exit == 0, error);
        Assert.True(asked == 0, said);
        Assert.DoesNotContain("Could not", error + said, StringComparison.Ordinal);
    }

    [Fact]
    public void A_history_record_folds_what_it_can_read_and_fails_for_the_folder_it_cannot()
    {
        var roster = HistoryRoster.Create("Suite", [new HistoryRosterEntry("a1", "Scenario a1", "Feature", null)]);
        var run = new HistoryRun
        {
            Id = "gh:1:1", Suite = "Suite", At = new DateTimeOffset(2026, 12, 27, 10, 0, 0, TimeSpan.Zero), Shards = 1,
            Partial = false, Branch = "main", Commit = null, Provider = null, Url = null, RosterHash = roster.Hash, Results = "P", Attempts = "-", Durations = [100], Errors = [null], ErrorText = new Dictionary<string, string>()
        };
        File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(Repository, "Reports")).FullName, HistoryFormat.FragmentFileName),
            HistoryFragment.Write(roster, run, "5.35.3"));
        var data = RefuseListing("data/postgres");

        // As it does for a fragment it cannot read.
        var (exit, output, error) = Run("history", "record", Repository, "--history", Path.Combine(_root, "history.jsonl"));

        Assert.Equal(1, exit);
        Assert.Contains("1 run(s) recorded", output, StringComparison.Ordinal);
        Assert.Contains($"Skipped {data}: ", error, StringComparison.Ordinal);
    }

    // ─── Links between folders ─────────────────────────────────

    [Fact]
    public void Packages_linked_into_each_other_are_walked_once()
    {
        var report = Report("packages/b/.logs/kronikol");
        Link("packages/a/node_modules/b", to: "packages/b");
        Link("packages/b/node_modules/a", to: "packages/a");

        var (exit, _, error) = Run("query", "summary", Repository);

        Assert.True(exit == 0, error);
        Assert.Equal($"Reading {report}, the only report under {Repository}", error.Trim());
    }

    [Fact]
    public void A_report_a_link_leads_to_as_well_is_one_report_under_its_own_path()
    {
        // An npm workspace: node_modules/e2e is a link to packages/e2e, and comes before it.
        Link("node_modules/e2e", to: "packages/e2e");
        var report = Report("packages/e2e/.logs/kronikol");

        var (exit, _, error) = Run("query", "summary", Repository);

        Assert.True(exit == 0, error);
        Assert.Equal($"Reading {report}, the only report under {Repository}", error.Trim());
    }

    [Fact]
    public void A_folder_only_a_link_leads_to_is_looked_in()
    {
        // Shards gathered by linking their folders together, the second through a link inside the first.
        var shards = Path.Combine(_root, "shards");
        foreach (var shard in new[] { "one", "two" })
            File.Copy(Mergeable, Path.Combine(Directory.CreateDirectory(Path.Combine(shards, shard, "Reports")).FullName, "TestRunReport.json"));
        Link("all/one", to: "../shards/one");
        LinkAt(Path.Combine(shards, "one", "next"), Path.Combine(shards, "two"));

        var error = new StringWriter();
        var found = MergeCommand.ResolveInputFiles([Path.Combine(Repository, "all")], error);

        Assert.Equal(
            [Path.Combine(Repository, "all", "one", "Reports", "TestRunReport.json"), Path.Combine(Repository, "all", "one", "next", "Reports", "TestRunReport.json")],
            found.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void A_link_back_up_to_what_holds_the_folder_given_is_not_followed()
    {
        // A package that names its repository as a dependency, asked about on its own.
        var report = Report("packages/app/.logs/kronikol");
        Report("packages/other/.logs/kronikol");
        Link("packages/app/node_modules/root", to: ".");
        var app = Path.Combine(Repository, "packages", "app");

        var (exit, _, error) = Run("query", "summary", app);

        Assert.True(exit == 0, error);
        Assert.Equal($"Reading {report}, the only report under {app}", error.Trim());
    }

    [Theory]
    [InlineData("runs")]
    [InlineData("baseline")]
    [InlineData("attachments")]
    public void A_link_into_a_folder_that_is_left_out_is_followed(string folder)
    {
        // runs/ holds earlier runs and is left out by its name, and what a link beside it leads to was asked for by its own.
        foreach (var shard in new[] { "a", "b" })
        {
            File.Copy(Mergeable, Path.Combine(Directory.CreateDirectory(Path.Combine(Repository, folder, shard)).FullName, "TestRunReport.json"));
            Link("shard-" + shard, to: $"{folder}/{shard}");
        }

        Assert.Equal([Path.Combine(Repository, "shard-a", "TestRunReport.json"), Path.Combine(Repository, "shard-b", "TestRunReport.json")],
            MergeCommand.ResolveInputFiles([Repository], new StringWriter()).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void A_folder_reached_through_a_link_is_read_as_it_is_by_its_own_path()
    {
        // The links below lead to where a folder is, so where the folder given is has to be known by the same path: until
        // it was, a report was several, and a history recorded every scenario twice.
        Report("packages/b/.logs/kronikol");
        Report("packages/other/.logs/kronikol");
        Link("packages/a/node_modules/b", to: "packages/b");
        Link("packages/b/node_modules/a", to: "packages/a");
        Link("packages/b/node_modules/root", to: ".");
        var via = Path.Combine(_root, "via");
        LinkAt(via, Repository);

        var all = MergeCommand.ResolveInputFiles([via], new StringWriter());
        var (exit, _, error) = Run("query", "summary", Path.Combine(via, "packages", "b"));

        Assert.Equal(2, all.Count);
        Assert.True(exit == 0, error);
        Assert.Equal($"Reading {Path.Combine(via, "packages", "b", ".logs", "kronikol", "TestRunReport.krkl")}, the only report under {Path.Combine(via, "packages", "b")}", error.Trim());
    }

    [Fact]
    public void A_link_that_leads_through_another_leads_to_the_same_folder()
    {
        // current is the release in use, and shared is reached through it.
        var report = Report("releases/42/shared/kronikol");
        Link("current", to: "releases/42");
        LinkAt(Path.Combine(Repository, "shared"), Path.Combine(Repository, "current", "shared"));

        var (exit, _, error) = Run("query", "summary", Repository);

        Assert.True(exit == 0, error);
        Assert.Equal($"Reading {report}, the only report under {Repository}", error.Trim());
    }

    [Fact]
    public void A_merge_refuses_to_write_over_an_input_a_link_leads_to()
    {
        var shard = Path.Combine(Directory.CreateDirectory(Path.Combine(Repository, "shard-2")).FullName, "TestRunReport.json");
        File.Copy(Mergeable, shard);
        Link("latest", to: "shard-2");
        var before = File.ReadAllBytes(shard);

        var (exit, _, error) = Run("merge", Repository, "-o", Path.Combine(Repository, "latest", "TestRunReport.html"));

        Assert.Equal(2, exit);
        Assert.Contains("which is one of the inputs", error, StringComparison.Ordinal);
        Assert.Equal(before, File.ReadAllBytes(shard));
    }

    // ─── Names the system tidies ───────────────────────────────

    [Theory]
    [InlineData("shard-2 ")]
    [InlineData("shard-2.")]
    public void A_folder_whose_name_ends_in_a_space_or_a_full_stop_is_read(string name)
    {
        // Windows drops both from a path it is given, so the folder is not there by the path it was listed with. Node, git
        // and WSL make such folders.
        File.Copy(Mergeable, Path.Combine(Directory.CreateDirectory(Path.Combine(Repository, "shard-1")).FullName, "TestRunReport.json"));
        var exact = (OperatingSystem.IsWindows() ? @"\\?\" : "") + Path.Combine(Repository, name);
        Directory.CreateDirectory(exact);
        File.Copy(Mergeable, Path.Combine(exact, "TestRunReport.json"));
        try
        {
            Assert.Equal(2, FolderSweep.Files(Repository, "TestRunReport.json").Count());
        }
        finally
        {
            Directory.Delete(exact, recursive: true); // Nor would the clean-up find it.
        }
    }

    [Fact]
    public void A_link_to_nothing_is_passed_over()
    {
        var report = Report("tests/A.Tests/bin/Debug/net10.0/Reports");
        Link("node_modules/gone", to: "packages/gone");
        Link("packages/of/one", to: "packages/of/gone/two"); // through the first, once that is there no more
        Directory.Delete(Path.Combine(Repository, "packages", "gone"));
        Directory.Delete(Path.Combine(Repository, "packages", "of", "gone"), recursive: true);

        var (exit, _, error) = Run("query", "summary", Repository);

        Assert.True(exit == 0, error);
        Assert.Equal($"Reading {report}, the only report under {Repository}", error.Trim());
    }

    [Theory]
    [InlineData("*")]
    [InlineData("*.json")]
    [InlineData("*-result.json")]
    [InlineData("History.run.json")]
    [InlineData("history.RUN.json")]
    public void Where_there_is_no_link_and_nothing_to_refuse_it_lists_what_the_framework_lists(string pattern)
    {
        foreach (var file in new[] { "a.json", "b.JSON", "x-result.json", "History.run.json", ".hidden/History.run.json", "one/two/three/x-result.json", "one/two/a.txt", "one/.dot.json", "empty/deep/c.jsonl" })
        {
            var path = Path.Combine(Repository, file.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, "");
        }

        // As the folder is spelled: relative, and with a separator at its end or not.
        foreach (var root in new[] { Repository, Repository + Path.DirectorySeparatorChar, Path.GetRelativePath(Directory.GetCurrentDirectory(), Repository) })
            Assert.Equal(Directory.EnumerateFiles(root, pattern, SearchOption.AllDirectories).Order(StringComparer.Ordinal),
                FolderSweep.Files(root, pattern).Order(StringComparer.Ordinal));
    }

    // ─── What these are made of ────────────────────────────────

    private static string Mergeable => Path.Combine(AppContext.BaseDirectory, "TestData", "Reports", "failing-with-steps.mergeable.json");

    private static (int Exit, string Output, string Error) Run(params string[] args)
    {
        var output = new StringWriter();
        var error = new StringWriter();
        var exit = Commands.Dispatch(args, output, error);
        return (exit, output.ToString(), error.ToString());
    }

    private string Report(string folder) =>
        KrklReports.WriteKrkl(KrklReports.WriteJson(Path.Combine(_root, "source")), Path.Combine(Repository, folder.Replace('/', Path.DirectorySeparatorChar)));

    private static string[] Capture()
    {
        var (request, response) = InteractionRecord.Pair("t1", "Places an order", "POST", "http://localhost:8081/orders", "Orders", "Test",
            requestTimestamp: new DateTimeOffset(2026, 12, 27, 10, 0, 0, TimeSpan.Zero), responseTimestamp: new DateTimeOffset(2026, 12, 27, 10, 0, 1, TimeSpan.Zero));
        return [request.ToJson(), response.ToJson()];
    }

    /// <summary>A folder this process may not list, as a container's data folder is; the fact is skipped where every folder may be (root).</summary>
    private string RefuseListing(string folder)
    {
        var path = Directory.CreateDirectory(Path.Combine(Repository, folder.Replace('/', Path.DirectorySeparatorChar))).FullName;
        _unlisted.Add(path);
        SetListing(path, refused: true);
        try
        {
            Directory.GetFileSystemEntries(path);
        }
        catch (UnauthorizedAccessException)
        {
            return path;
        }

        Assert.Skip("this process may list every folder (root)");
        return path;
    }

    private static void SetListing(string path, bool refused)
    {
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(path, refused ? UnixFileMode.None : UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            return;
        }

        var folder = new DirectoryInfo(path);
        var acl = folder.GetAccessControl();
        var rule = new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!, FileSystemRights.ListDirectory, AccessControlType.Deny);
        if (refused)
            acl.AddAccessRule(rule);
        else
            acl.RemoveAccessRule(rule);
        folder.SetAccessControl(acl);
    }

    private void Link(string link, string to) =>
        LinkAt(Path.GetFullPath(Path.Combine(Repository, link)), Path.GetFullPath(Path.Combine(Repository, to)));

    /// <summary>A link to a folder: relative where a symbolic link needs no privilege, as npm writes them, and a junction on Windows, where it does.</summary>
    private static void LinkAt(string link, string target)
    {
        Directory.CreateDirectory(target);
        var parent = Directory.CreateDirectory(Path.GetDirectoryName(link)!).FullName;
        if (!OperatingSystem.IsWindows())
        {
            Directory.CreateSymbolicLink(link, Path.GetRelativePath(parent, target));
            return;
        }

        using var process = Process.Start(new ProcessStartInfo("cmd", ["/c", "mklink", "/J", link, target]) { RedirectStandardOutput = true, RedirectStandardError = true })!;
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
    }

    public void Dispose()
    {
        foreach (var path in _unlisted)
            SetListing(path, refused: false);
        try { Directory.Delete(_root, recursive: true); } catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
        GC.SuppressFinalize(this);
    }
}
