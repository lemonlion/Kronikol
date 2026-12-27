using System.Diagnostics;
using System.Text;
using Kronikol.Tool;

namespace Kronikol.Tests.Tool;

/// <summary>
/// The <c>.ignore</c> block <c>kronikol init-agents</c> writes puts four files of the newest run in every reports folder
/// within reach of a content search, and changes nothing else about what a search finds: it brings in nothing more, and it
/// hides nothing (plans/AGENTS_IGNORE_PLAN.md).
///
/// <para><c>.ignore</c> outranks every <c>.gitignore</c>, so a rule in it that is too narrow leaves the reports hidden, and
/// one that is too wide hides source code from everybody who searches the repository. Until 5.35.3 the rules held only for
/// a test project at the repository's root, and the facts asked only about one, over a <c>.gitignore</c> of a few lines
/// (#218). So these lay out every place a run can put a report, under the <c>.gitignore</c> files repositories have.</para>
///
/// <para>Git answers for ripgrep, which no CI image carries: patterns given on git's command line outrank every
/// <c>.gitignore</c>, as <c>.ignore</c> does in ripgrep, and nothing here is committed, so git's untracked files are the ones
/// a search from the repository's root lists. The plan's harness holds the two lists equal, file for file, for every block
/// and <c>.gitignore</c> it compares.</para>
/// </summary>
public class InitAgentsIgnoreTests(InitAgentsIgnoreTests.Repositories repositories) : IClassFixture<InitAgentsIgnoreTests.Repositories>, IDisposable
{
    /// <summary>Every place a run can put its reports folder, by what puts it there.</summary>
    private static readonly string[] ReportsFolders =
    [
        "bin/Debug/net10.0/Reports",                                  // a project at the root
        "tests/X.Tests/bin/Debug/net10.0/Reports",                    // a project in a folder
        "services/a/test/A.Tests/bin/Release/net10.0/Reports",        // one further down
        "tests/Rid.Tests/bin/Release/net10.0/linux-x64/Reports",      // built for a runtime identifier
        "tests/Plat.Tests/bin/x64/Debug/net10.0/Reports",             // for a platform
        "tests/NoTfm.Tests/bin/Debug/Reports",                        // with no framework folder
        "tests/Cfg.Tests/bin/Staging/net10.0/Reports",                // in a configuration of its own
        "tests/Pub.Tests/bin/Release/net10.0/publish/Reports",        // published
        "tests/X.Tests/bin/Debug/net10.0/MyReports",                  // ReportsFolderPath = "MyReports"
        "tests/Dot.Tests/bin/Debug/net10.0/.logs/kronikol",           // ReportsFolderPath = ".logs/kronikol"
        "artifacts/bin/X.Tests/debug/Reports",                        // UseArtifactsOutput
        "services/b/artifacts/bin/B.Tests/release_net10.0/Reports",
        ".logs/kronikol",                                             // kronikol ingest -o .logs/kronikol
        ".logs/kronikol/orders",                                      // one folder a suite
        "e2e/web/.logs/kronikol"
    ];

    /// <summary>What a search is to find: the newest run's digest and instructions, at the top of each reports folder.</summary>
    private static readonly string[] Wanted =
        [.. from folder in ReportsFolders from file in new[] { "Failures.md", "Failures.jsonl", "CLAUDE.md", "AGENTS.md" } select $"{folder}/{file}"];

    /// <summary>What a build and a run leave around them, the runs before the newest among it: out of a search's reach
    /// before the block, and after it.</summary>
    private static readonly string[] Output =
    [
        .. from folder in ReportsFolders
           from file in new[] { "TestRunReport.krkl", "TestRunReport.html", "Run.json", "query.cs", "Specifications.md", "attachments/trace.txt",
               "runs/gh_1_1/TestRunReport.krkl", "runs/gh_1_1/Failures.md", "runs/gh_1_1/Failures.jsonl", "runs/.incoming-gh_2_1/Failures.md" }
           select $"{folder}/{file}",
        .. from folder in new[] { "bin/Debug/net10.0", "tests/X.Tests/bin/Debug/net10.0", "services/a/test/A.Tests/bin/Release/net10.0", "tests/Cfg.Tests/bin/Staging/net10.0", "tests/Plat.Tests/bin/x64/Debug/net10.0", "artifacts/bin/X.Tests/debug" }
           from file in new[] { "X.Tests.deps.json", "appsettings.json", "xunit.abstractions.xml", "refs/System.Runtime.xml", "runtimes/linux-x64/native/lib.txt", ".playwright/package/index.js" }
           select $"{folder}/{file}",
        "services/a/test/A.Tests/TestResults/a.trx", "services/a/test/A.Tests/TestResults/0a1b/coverage.cobertura.xml",
        "tests/X.Tests/bin/Debug/net10.0/TestResults/b.trx", "TestResults/c.trx", ".logs/other-tool/trace.txt",
        "tests/X.Tests/obj/Debug/net10.0/X.cs", "artifacts/obj/X.Tests/debug/X.cs", "artifacts/publish/X/debug/readme.txt", "artifacts/log/build.txt",
        "java/api/bin/main/application.yml", "tools/bin/node/lib/node_modules/npm/index.js"
    ];

    /// <summary>Source in folders that carry the same names, which git keeps: an AWS CDK app's entry point, a Rust or a
    /// Node program, a feature folder.</summary>
    private static readonly string[] Source =
        ["infra/bin/app.ts", "rust/src/bin/tool.rs", "web/cli/bin/cli.js", "src/App/Features/TestResults/GetTestResults.cs", "src/App/Program.cs"];

    /// <summary><c>dotnet new gitignore</c>'s, GitHub's Visual Studio template (which ignores what is in <c>bin</c>, not
    /// <c>bin</c>), a few lines by hand, and one <c>.gitignore</c> in each project folder.</summary>
    public static TheoryData<string> GitIgnores => ["dotnet-new", "visualstudio", "by-hand", "per-project"];

    [Theory]
    [MemberData(nameof(GitIgnores))]
    public void A_search_reaches_the_newest_run_of_every_reports_folder(string gitIgnore)
    {
        Assert.Empty(Wanted.Except(repositories.Searchable(gitIgnore, Block())));
    }

    [Theory]
    [MemberData(nameof(GitIgnores))]
    public void It_brings_nothing_else_within_reach(string gitIgnore)
    {
        // Not the report itself, tens of megabytes; not the runs before it, whose failures are old; not the build output.
        var brought = repositories.Searchable(gitIgnore, Block()).Except(repositories.Searchable(gitIgnore, []));

        Assert.Empty(brought.Except(Wanted));
    }

    [Theory]
    [MemberData(nameof(GitIgnores))]
    public void It_hides_nothing_a_search_found_before(string gitIgnore)
    {
        var before = repositories.Searchable(gitIgnore, []);
        Assert.Subset(before.ToHashSet(), Source.ToHashSet()); // else there is nothing here to hide

        Assert.Empty(before.Except(repositories.Searchable(gitIgnore, Block())));
    }

    [Theory]
    [InlineData("tests/X.Tests/bin/Debug/net10.0/Reports/attachments")]
    [InlineData("tests/X.Tests/bin/Debug/net10.0/Reports/runs")]
    [InlineData("tests/X.Tests/bin/Debug/net10.0/Reports/runs/gh_1_1")]
    [InlineData("e2e/web/.logs/kronikol/attachments")]
    [InlineData("e2e/web/.logs/kronikol/runs")]
    [InlineData("artifacts/log")]
    public void A_search_of_such_a_folder_by_its_name_finds_what_it_did(string folder)
    {
        // A .gitignore's bin/ keeps a search from walking into bin, and says nothing of one that starts inside it. A rule in
        // .ignore speaks about every file below it, wherever the search starts, so what is only to be kept out of a search
        // of the repository is kept out as a folder.
        foreach (var gitIgnore in GitIgnores.Select(row => row.Data))
        {
            var before = repositories.Searchable(gitIgnore, [], folder);

            Assert.NotEmpty(before);
            Assert.Empty(before.Except(repositories.Searchable(gitIgnore, Block(), folder)));
        }
    }

    [Theory]
    [InlineData("tests/X.Tests/bin/Debug/net10.0")]
    [InlineData("tests/X.Tests/bin/Debug/net10.0/Reports")]
    public void A_search_started_on_the_way_to_a_report_finds_the_four_files_and_no_others(string folder)
    {
        // The limit of it: no rule keeps X.Tests.deps.json out of a search of the repository and in one of its own folder.
        // rg -u reads no rules, which the block and the wiki say.
        var wanted = Wanted.Where(file => file.StartsWith(folder + "/", StringComparison.Ordinal)).Order(StringComparer.Ordinal).ToArray();

        Assert.NotEmpty(wanted);
        Assert.NotEmpty(repositories.Searchable("dotnet-new", [], folder).Except(wanted));
        Assert.Equal(wanted, repositories.Searchable("dotnet-new", Block(), folder).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void It_cannot_tell_a_folder_git_ignores_from_one_it_keeps_and_leaves_the_files_directly_in_one_alone()
    {
        // A rule sees a file's name, not what git does with it, so one of the two has to give way in each case. Of 482
        // public .NET repositories 8 keep code in a folder named bin, 11 of its 12 files directly in it, and a build
        // writes no file there but always a folder down (plans/AGENTS_IGNORE_PLAN.md section 2.2).
        var repository = repositories.Small("[Bb]in/\nartifacts/\n!/tools/bin/\n",
            ["artifacts/build.txt", "legacy/bin/Old.xml", "tools/bin/run.sh", "tools/bin/lib/deep.sh"]);

        Assert.Equal(["tools/bin/lib/deep.sh", "tools/bin/run.sh"], repositories.List(repository, []));
        Assert.Equal(["artifacts/build.txt", "legacy/bin/Old.xml", "tools/bin/run.sh"], repositories.List(repository, Block()));
    }

    [Fact]
    public void Every_rule_holds_at_any_depth()
    {
        // A pattern with a slash in it holds only in the .ignore's own folder unless it opens with **/ (#218).
        var rules = Block();

        Assert.NotEmpty(rules);
        Assert.DoesNotContain(rules, rule => !rule.TrimStart('!').StartsWith("**/", StringComparison.Ordinal));
    }

    [Fact]
    public void A_repositorys_own_rules_win_over_the_block()
    {
        // The last rule that matches decides, so a new block goes above them: below, it brought the vendored SQL back and
        // hid the notes again.
        const string own = "# ours: nobody wants the vendored SQL in a search, and everybody the notes\nvendor/bin/\n!/bin/notes/\n!/bin/notes/**\n";
        File.WriteAllText(Ignore, own);
        var repository = repositories.Small("/bin/\n", ["bin/Debug/net10.0/Reports/Failures.md", "bin/notes/plan.md", "src/Program.cs", "vendor/bin/schema.sql"]);

        var rules = Block();

        Assert.Equal(["bin/Debug/net10.0/Reports/Failures.md", "bin/notes/plan.md", "src/Program.cs"], repositories.List(repository, rules));
        Assert.EndsWith(own, File.ReadAllText(Ignore), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("# ours\nvendor/bin/\n")]
    [InlineData("vendor/bin/")]
    [InlineData("# ours\r\nvendor/bin/\r\n")]
    [InlineData("vendor/bin/\r\n*.lock")]
    public void Running_it_twice_changes_nothing_the_second_time(string? already)
    {
        if (already is not null)
            File.WriteAllText(Ignore, already);
        Block();
        var first = File.ReadAllBytes(Ignore);

        var output = new StringWriter();
        InitAgentsCommand.Run([_dir], output, new StringWriter());

        // On Windows a new file was written with one CRLF among its LFs, so the second run rewrote it and said "updated".
        Assert.Contains("unchanged .ignore", output.ToString(), StringComparison.Ordinal);
        Assert.Equal(first, File.ReadAllBytes(Ignore));

        // One line ending throughout, the file's own.
        var text = Encoding.UTF8.GetString(first);
        Assert.Equal(already?.Contains('\r') is true ? text.Split('\n').Length - 1 : 0, text.Split("\r\n").Length - 1);
        Assert.Contains(already ?? "", text, StringComparison.Ordinal);
    }

    [Fact]
    public void An_older_block_is_replaced_where_it_stands()
    {
        File.WriteAllText(Ignore, "# ours\n!vendor/generated/**\n\n# kronikol:begin\nwhat-an-older-tool-wrote/\n# kronikol:end\n\n# ours too\n*.lock\n");

        var rules = Block();

        Assert.Equal("!vendor/generated/**", rules[0]);
        Assert.Equal("*.lock", rules[^1]);
        Assert.DoesNotContain("what-an-older-tool-wrote/", rules);
        Assert.Equal(1, File.ReadAllLines(Ignore).Count(line => line == "# kronikol:begin"));
    }

    [Fact]
    public void Git_does_not_read_it()
    {
        // The whole reason this is safe to write: a search reaches the digest, and nothing becomes committable by it.
        var repository = repositories.Small("[Bb]in/\n", ["bin/Debug/net10.0/Reports/Failures.md", "src/Program.cs"]);
        Assert.Equal(0, InitAgentsCommand.Run([repository], new StringWriter(), new StringWriter()));

        var untracked = repositories.List(repository, []);

        Assert.Contains(".ignore", untracked);
        Assert.DoesNotContain(untracked, file => file.StartsWith("bin/", StringComparison.Ordinal));
    }

    private readonly string _dir = Directory.CreateTempSubdirectory("kronikol-ignore").FullName;

    private string Ignore => Path.Combine(_dir, ".ignore");

    /// <summary>The rules of the <c>.ignore</c> the command writes, in order.</summary>
    private string[] Block()
    {
        var error = new StringWriter();
        Assert.True(InitAgentsCommand.Run([_dir], new StringWriter(), error) == 0, error.ToString());
        return [.. File.ReadAllLines(Ignore).Where(line => line.Length > 0 && !line.StartsWith('#'))];
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
        GC.SuppressFinalize(this);
    }

    /// <summary>One repository per <c>.gitignore</c>, laid out once for the class: the files are the same for every fact, and
    /// only the rules asked about change.</summary>
    public sealed class Repositories : IDisposable
    {
        private readonly string _root = Directory.CreateTempSubdirectory("kronikol-ignore-repos").FullName;
        private readonly Dictionary<string, string> _repositories = [];

        public IReadOnlyList<string> Searchable(string gitIgnore, IReadOnlyList<string> rules, string? start = null)
        {
            string repository;
            lock (_repositories)
            {
                if (!_repositories.TryGetValue(gitIgnore, out repository!))
                    _repositories[gitIgnore] = repository = LayOut(gitIgnore);
            }

            return List(repository, rules, start);
        }

        /// <summary>A repository of its own, for the fact whose files are not in the shared one.</summary>
        public string Small(string gitIgnore, string[] files)
        {
            var repository = Directory.CreateDirectory(Path.Combine(_root, Guid.NewGuid().ToString("N"))).FullName;
            Git(repository, ["init", "-q"]);
            Write(repository, ".gitignore", gitIgnore);
            foreach (var file in files)
                Write(repository, file, "x");
            return repository;
        }

        /// <summary>
        /// What a search lists: the files git calls untracked and not ignored, under these rules. ripgrep asks of a file whether a
        /// rule matches it or a folder between it and the folder the search starts in, never whether one matches that folder or
        /// those above; so for git, which does ask, the way down to <paramref name="start"/> is opened by name.
        /// </summary>
        public IReadOnlyList<string> List(string repository, IReadOnlyList<string> rules, string? start = null)
        {
            var arguments = new List<string> { "-c", "core.ignoreCase=false", "-c", "core.quotePath=false", "-c", "core.excludesFile=", "ls-files", "--others", "--exclude-standard" };
            foreach (var rule in rules)
                arguments.AddRange(["-x", rule]);
            if (start is not null)
            {
                for (var at = start.IndexOf('/'); at >= 0; at = start.IndexOf('/', at + 1))
                    arguments.AddRange(["-x", $"!/{start[..at]}/"]);
                arguments.AddRange(["-x", $"!/{start}/", "--", start]);
            }

            return [.. Git(repository, arguments).Split('\n', StringSplitOptions.RemoveEmptyEntries).Where(file => !file.EndsWith(".gitignore", StringComparison.Ordinal))];
        }

        private string LayOut(string gitIgnore)
        {
            var repository = Directory.CreateDirectory(Path.Combine(_root, gitIgnore)).FullName;
            Git(repository, ["init", "-q"]);
            foreach (var file in Wanted.Concat(Output).Concat(Source))
                Write(repository, file, "x");

            // The folders git keeps are kept as each .gitignore lets a repository keep them.
            const string keepFolders = "!/infra/bin/\n!/rust/src/bin/\n!/web/cli/bin/\n!/src/App/Features/TestResults/\n";
            const string keepContents = "!/infra/bin/*\n!/rust/src/bin/*\n!/web/cli/bin/*\n!/src/App/Features/TestResults/\n";
            switch (gitIgnore)
            {
                case "dotnet-new":
                    Write(repository, ".gitignore", Template("dotnet-new") + "\n.logs/\n" + keepFolders);
                    break;
                case "visualstudio":
                    Write(repository, ".gitignore", Template("visualstudio") + "\n.logs/\n" + keepContents);
                    break;
                case "by-hand":
                    Write(repository, ".gitignore", "bin/\nobj/\nTestResults/\nartifacts/\n.logs/\n" + keepFolders);
                    break;
                case "per-project":
                    Write(repository, ".gitignore", "/bin/\n/TestResults/\n/artifacts/\n/.logs/\n");
                    foreach (var folder in new[] { "tests", "services", "java", "tools", "e2e" })
                        Write(repository, folder + "/.gitignore", Template("dotnet-new") + "\n.logs/\n");
                    break;
            }

            return repository;
        }

        private static void Write(string repository, string file, string text)
        {
            var path = Path.Combine(repository, file.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, text);
        }

        private static string Template(string name) =>
            File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "TestData", "AgentsIgnore", name + ".gitignore")).ReplaceLineEndings("\n");

        private static string Git(string directory, IReadOnlyList<string> arguments)
        {
            var start = new ProcessStartInfo("git") { WorkingDirectory = directory, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8 };
            foreach (var argument in arguments)
                start.ArgumentList.Add(argument);
            using var process = Process.Start(start)!;
            var error = process.StandardError.ReadToEndAsync();
            var output = process.StandardOutput.ReadToEnd();
            process.WaitForExit();
            Assert.True(process.ExitCode == 0, error.GetAwaiter().GetResult());
            return output;
        }

        public void Dispose()
        {
            try { Directory.Delete(_root, recursive: true); } catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
        }
    }
}
