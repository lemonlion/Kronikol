using System.Diagnostics;
using System.Text;
using Kronikol.Tests.Reports;

namespace Kronikol.Tests.RunEnd;

/// <summary>The CI a run believes it is on, by the variables that one sets.</summary>
public enum Ci { None, AzureDevOps, GitHub }

/// <summary>What one child run of a fixture left behind: what reached its caller, and the files it wrote.</summary>
public sealed class LaneRun
{
    public required string Name { get; init; }
    public required int ExitCode { get; init; }

    /// <summary>The caller's stdout, which a CI step reads for commands. Its stderr is read too, so it is kept with it.</summary>
    public required string Output { get; init; }

    public required string Reports { get; init; }

    /// <summary>GitHub's job summary file, as the run left it.</summary>
    public required string JobSummary { get; init; }

    internal IReadOnlyList<AgentCommand> Commands => AgentCommand.In(Output);
    internal IReadOnlyList<AgentCommand> Sections => Commands.Where(c => c.IsSection).ToArray();
    internal IReadOnlyList<AgentCommand> Uploads => Commands.Where(c => c.IsUpload).ToArray();
    internal IReadOnlyList<GitHubCommand> Notices => GitHubCommand.In(Output).Where(c => c.Name == "notice").ToArray();

    /// <summary>How many times the line that says where the reports are was printed.</summary>
    internal int Pointers => Output.Split('\n').Count(l => l.Contains("Kronikol: reports written to ", StringComparison.Ordinal));

    public string? Read(string file) => Path.Combine(Reports, file) is var path && File.Exists(path) ? File.ReadAllText(path) : null;

    public override string ToString() => $"{Name}: exit code {ExitCode}{Environment.NewLine}{Output}";
}

/// <summary>
/// The suites under <c>tests/Kronikol.Tests.RunEnd.Fixtures</c>, each built once and run as its users run it, in a child
/// process. What a run says at its end is about who holds the process's stdout, so nothing in this process can stand in for
/// it: only the caller of a real <c>dotnet test</c> or <c>dotnet run</c> sees what a CI step would.
/// </summary>
public static class RunEndLane
{
    private static readonly TimeSpan BuildTimeout = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan RunTimeout = TimeSpan.FromMinutes(5);

    private static readonly object Gate = new();
    private static readonly HashSet<string> Built = [];
    private static int s_runs;

    public static string RepositoryRoot { get; } = FindRepositoryRoot();

    private static string FixturesRoot => Path.Combine(RepositoryRoot, "tests", "Kronikol.Tests.RunEnd.Fixtures");

    /// <summary>Every fixture builds into one artifacts tree, so Kronikol builds once for all of them.</summary>
    private static string ArtifactsRoot { get; } = Path.Combine(AppContext.BaseDirectory, "run-end-fixtures");

    /// <summary>The folder a fixture is in: under VSTest, or on Microsoft.Testing.Platform, where <c>global.json</c> says so to <c>dotnet test</c>.</summary>
    public static string FolderOf(string fixture) =>
        new[] { "VsTest", "TestingPlatform" }.Select(kind => Path.Combine(FixturesRoot, kind, fixture)).Single(Directory.Exists);

    /// <summary><c>dotnet test</c> on the fixture's project, already built.</summary>
    public static LaneRun Test(string fixture, Ci ci, bool fail, string[]? arguments = null, Action<Dictionary<string, string>>? environment = null) =>
        Run(fixture, "test", ci, fail, ["test", ProjectArgument(fixture), Project(fixture), "--no-build", "--artifacts-path", ArtifactsRoot, .. arguments ?? []], environment);

    /// <summary>The same, on a copy of the fixture's output that <paramref name="change"/> has been at.</summary>
    public static LaneRun TestACopy(string fixture, Ci ci, Action<string> change)
    {
        Build(fixture);
        var copy = Path.Combine(ArtifactsRoot, "copies", $"{fixture}.{Interlocked.Increment(ref s_runs)}") + Path.DirectorySeparatorChar;
        if (Directory.Exists(copy))
            Directory.Delete(copy, recursive: true);
        foreach (var file in Directory.EnumerateFiles(OutputOf(fixture), "*", SearchOption.AllDirectories))
        {
            var to = Path.Combine(copy, Path.GetRelativePath(OutputOf(fixture), file));
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.Copy(file, to);
        }
        change(copy);
        return Test(fixture, ci, fail: false, [$"-p:OutDir={copy}"]);
    }

    /// <summary><c>dotnet test</c> on the fixture's assembly: no project, so none of its targets.</summary>
    public static LaneRun TestTheAssembly(string fixture, Ci ci, bool fail, string[] arguments) =>
        Run(fixture, "assembly", ci, fail, ["test", Path.Combine(OutputOf(fixture), fixture + ".dll"), .. arguments], null);

    /// <summary><c>dotnet test</c> on a solution of every fixture under VSTest, already built.</summary>
    public static LaneRun TestAll(Ci ci, bool fail)
    {
        foreach (var fixture in Directory.GetDirectories(Path.Combine(FixturesRoot, "VsTest")).Select(Path.GetFileName))
            Build(fixture!);
        return Run("RunEnd.xUnit2", "all", ci, fail, ["test", Path.Combine(FixturesRoot, "VsTest", "All.slnx"), "--no-build", "--artifacts-path", ArtifactsRoot],
            // A folder each: the four would write over one another's reports.
            environment => environment["RUN_END_REPORTS_EACH"] = "1");
    }

    /// <summary>Where a fixture is built to.</summary>
    public static string OutputOf(string fixture) => Path.Combine(ArtifactsRoot, "bin", fixture, "debug");

    /// <summary><c>dotnet run</c> on the fixture's project, already built: the test program is its own process.</summary>
    public static LaneRun RunDirectly(string fixture, Ci ci, bool fail, Action<Dictionary<string, string>>? environment = null) =>
        Run(fixture, "run", ci, fail, ["run", "--project", Project(fixture), "--no-build", "--artifacts-path", ArtifactsRoot], environment);

    /// <summary>On the testing platform <c>dotnet test</c> takes its project by name, and under VSTest by position; <c>-v:m</c> is what neither minds.</summary>
    private static string ProjectArgument(string fixture) => FolderOf(fixture).Contains("TestingPlatform", StringComparison.Ordinal) ? "--project" : "-v:m";

    private static string Project(string fixture) => Path.Combine(FolderOf(fixture), fixture + ".csproj");

    private static LaneRun Run(string fixture, string how, Ci ci, bool fail, string[] arguments, Action<Dictionary<string, string>>? change)
    {
        Build(fixture);

        var folder = Path.Combine(ArtifactsRoot, "runs", $"{fixture}.{how}.{ci}.{(fail ? "red" : "green")}.{Interlocked.Increment(ref s_runs)}");
        if (Directory.Exists(folder))
            Directory.Delete(folder, recursive: true);
        var temp = Directory.CreateDirectory(Path.Combine(folder, "_temp")).FullName;
        var jobSummary = Path.Combine(folder, "job-summary.md");
        var environment = new Dictionary<string, string>
        {
            // A run looks for its history ledger above its output, which here is the checkout itself.
            ["KRONIKOL_HISTORY"] = "off",
            ["RUN_END_REPORTS"] = Path.Combine(folder, "Reports"),
            ["RUN_END_FAIL"] = fail ? "1" : "0",
            ["RUN_END_SUMMARY"] = "1",
            ["RUN_END_UPLOAD"] = "1",
        };
        foreach (var (name, value) in ci switch
                 {
                     Ci.AzureDevOps => new Dictionary<string, string>
                     {
                         ["TF_BUILD"] = "True", ["BUILD_BUILDID"] = "5000", ["BUILD_SOURCESDIRECTORY"] = folder, ["SYSTEM_TEAMPROJECT"] = "Shop",
                         ["SYSTEM_TEAMFOUNDATIONSERVERURI"] = "https://dev.azure.com/acme/", ["SYSTEM_HOSTTYPE"] = "build", ["SYSTEM_STAGENAME"] = "__default",
                         ["SYSTEM_PHASENAME"] = "Job", ["SYSTEM_JOBNAME"] = "__default", ["SYSTEM_JOBATTEMPT"] = "1", ["AGENT_TEMPDIRECTORY"] = temp
                     },
                     Ci.GitHub => new Dictionary<string, string>
                     {
                         ["GITHUB_ACTIONS"] = "true", ["GITHUB_RUN_ID"] = "77", ["GITHUB_RUN_ATTEMPT"] = "1", ["GITHUB_REPOSITORY"] = "acme/shop",
                         ["GITHUB_SERVER_URL"] = "https://github.com", ["GITHUB_WORKSPACE"] = folder, ["GITHUB_STEP_SUMMARY"] = jobSummary,
                         ["GITHUB_OUTPUT"] = Path.Combine(folder, "output.txt")
                     },
                     _ => []
                 })
            environment[name] = value;
        change?.Invoke(environment);

        var (exitCode, output) = Dotnet(arguments, FolderOf(fixture), environment, RunTimeout);
        return new LaneRun
        {
            Name = Path.GetFileName(folder), ExitCode = exitCode, Output = output, Reports = environment["RUN_END_REPORTS"],
            JobSummary = File.Exists(jobSummary) ? File.ReadAllText(jobSummary) : ""
        };
    }

    private static void Build(string fixture)
    {
        lock (Gate)
        {
            if (Built.Contains(fixture))
                return;

            var (exitCode, output) = Dotnet(["build", Project(fixture), "--artifacts-path", ArtifactsRoot, "--disable-build-servers", "-nodeReuse:false"],
                FolderOf(fixture), [], BuildTimeout);
            if (exitCode != 0)
                throw new InvalidOperationException($"Building the {fixture} fixture failed with exit code {exitCode}.{Environment.NewLine}{output}");
            Built.Add(fixture);
        }
    }

    private static (int ExitCode, string Output) Dotnet(IEnumerable<string> arguments, string workingDirectory, Dictionary<string, string> environment, TimeSpan timeout)
    {
        var start = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = new UTF8Encoding(false),
            StandardErrorEncoding = new UTF8Encoding(false),
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var argument in arguments)
            start.ArgumentList.Add(argument);

        // The child is on the CI this lane says and no other: on GitHub Actions it would otherwise append its CI summary to
        // this job's. Nor does it hear from a `dotnet test` around this one.
        foreach (var name in start.Environment.Keys.ToArray())
        {
            if (new[] { "GITHUB_", "KRONIKOL_", "VSTEST_", "MSBUILD", "RUN_END_", "AGENT_", "BUILD_", "SYSTEM_" }.Any(p => name.StartsWith(p, StringComparison.OrdinalIgnoreCase))
                || name.Equals("CI", StringComparison.OrdinalIgnoreCase) || name.Equals("TF_BUILD", StringComparison.OrdinalIgnoreCase))
                start.Environment.Remove(name);
        }
        start.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
        start.Environment["DOTNET_NOLOGO"] = "1";
        start.Environment["MSBUILDDISABLENODEREUSE"] = "1";
        foreach (var (name, value) in environment)
            start.Environment[name] = value;

        var output = new StringBuilder();
        using var process = new Process { StartInfo = start };
        process.OutputDataReceived += (_, e) => { if (e.Data is not null) lock (output) output.Append(e.Data).Append('\n'); };
        process.ErrorDataReceived += (_, e) => { if (e.Data is not null) lock (output) output.Append(e.Data).Append('\n'); };
        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        if (!process.WaitForExit(timeout))
        {
            try { process.Kill(entireProcessTree: true); } catch { /* best effort */ }
            throw new TimeoutException($"dotnet {string.Join(' ', start.ArgumentList)} did not finish in {timeout}.{Environment.NewLine}{output}");
        }
        process.WaitForExit();

        lock (output)
            return (process.ExitCode, output.ToString());
    }

    private static string FindRepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Kronikol.sln")))
                return directory.FullName;
        }

        throw new InvalidOperationException($"No Kronikol.sln above {AppContext.BaseDirectory}.");
    }
}
