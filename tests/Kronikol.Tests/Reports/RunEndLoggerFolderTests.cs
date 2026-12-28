using System.Text;
using Kronikol.Reports;

namespace Kronikol.Tests.Reports;

/// <summary>
/// What a run does when Kronikol's VSTest logger listens (#177, <c>plans/CI_DELIVERY_PLAN.md</c> 5.1, rule 1): it leaves its
/// last lines in the folder the logger named, which prints them from the process the step hears. That a real
/// <c>dotnet test</c> brings the two together is <c>Kronikol.Tests.RunEnd</c>'s to say.
/// </summary>
[Collection("DiagramsFetcher")]
public class RunEndLoggerFolderTests : IDisposable
{
    private static readonly DateTime Start = new(2026, 1, 1, 10, 0, 0, DateTimeKind.Utc);

    private readonly string _dir = Directory.CreateTempSubdirectory("kronikol-logger-folder-").FullName;

    public RunEndLoggerFolderTests()
    {
        foreach (var folder in new[] { AgentTemp, Logger, Output })
            Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(Output, "Shop.Tests.dll"), "");
        File.WriteAllLines(Path.Combine(Logger, "sources"), ["Pay.Tests.dll", "Shop.Tests.dll"]);
        DefaultDiagramsFetcher.Reset();
    }

    public void Dispose()
    {
        DefaultDiagramsFetcher.Reset();
        try { Directory.Delete(_dir, true); } catch { /* best effort */ }
    }

    private string AgentTemp => Path.Combine(_dir, "_temp");
    private string Reports => Path.Combine(_dir, "Reports");

    /// <summary>The folder the logger made.</summary>
    private string Logger => Path.Combine(_dir, "logger");

    /// <summary>Where the test project was built to.</summary>
    private string Output => Path.Combine(_dir, "bin");

    /// <summary>A test host of a run the logger is in.</summary>
    private RunEndProcess Host => new() { InVsTest = true, BaseDirectory = Output };

    private Func<string, string?> Env(bool azureDevOps = true) => name => name switch
    {
        "KRONIKOL_RUN_END" => Logger, "KRONIKOL_HISTORY" => "off",
        "TF_BUILD" when azureDevOps => "True", "SYSTEM_HOSTTYPE" when azureDevOps => "build", "BUILD_BUILDID" when azureDevOps => "5000", "AGENT_TEMPDIRECTORY" when azureDevOps => AgentTemp,
        _ => null
    };

    /// <summary>What the logger would print, a file after the other.</summary>
    private string[] Left => Directory.GetFiles(Logger, "*.txt").Order(StringComparer.Ordinal).SelectMany(f => File.ReadAllLines(f, Encoding.UTF8)).ToArray();

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_lines_go_to_the_loggers_folder_and_nowhere_else(bool onCi)
    {
        using var console = new ThreadScopedConsole();
        var output = RunEndOutput.For(Env(onCi), Host);

        output.Say("one\n::error::two");
        output.Command("##vso[task.complete]Köln");
        output.Command("::notice title=Kronikol::1 failed");

        // Broken where text would be a command, and a command as it is, since the logger tells them apart by how a line starts.
        Assert.Equal(["one", ": :error::two", "##vso[task.complete]Köln", "::notice title=Kronikol::1 failed"], Left);
        Assert.Equal("", console.Text);
        Assert.True(output.Reaches(failed: true) && output.Reaches(failed: false));
    }

    /// <summary>
    /// A program a test starts inherits the variable, and is no test host of the run. Nor is there a logger where its folder
    /// does not say which run it is for.
    /// </summary>
    [Theory]
    [InlineData("another program")]
    [InlineData("no sources")]
    [InlineData("no folder")]
    [InlineData("no name in it")]
    public void A_process_the_logger_does_not_know_keeps_its_lines(string which)
    {
        var process = Host;
        switch (which)
        {
            case "another program": process = process with { BaseDirectory = AgentTemp }; break;
            case "no sources": File.Delete(Path.Combine(Logger, "sources")); break;
            case "no folder": Directory.Delete(Logger, recursive: true); break;
            case "no name in it": File.WriteAllText(Path.Combine(Logger, "sources"), "\n\n"); break;
        }
        using var console = new ThreadScopedConsole();

        var output = RunEndOutput.For(Env(), process);
        output.Say("said");

        Assert.Equal("said\n", console.Text.ReplaceLineEndings("\n"));
        Assert.False(output.Reaches(failed: true));
        Assert.False(Directory.Exists(Logger) && Left.Length > 0);
    }

    /// <summary>The reports of one run are written on several threads, and two runs of one process may be.</summary>
    [Fact]
    public void Lines_written_at_once_stay_whole()
    {
        var line = new string('x', 400);
        var outputs = new[] { RunEndOutput.For(Env(), Host), RunEndOutput.For(Env(), Host) };

        Parallel.For(0, 400, new ParallelOptions { MaxDegreeOfParallelism = 8 }, i => outputs[i % 2].Command($"##vso[task.x]{i} {line} {i}"));

        Assert.Equal(Enumerable.Range(0, 400).Select(i => $"##vso[task.x]{i} {line} {i}").Order(StringComparer.Ordinal), Left.Order(StringComparer.Ordinal));
        Assert.Equal(2, Directory.GetFiles(Logger, "*.txt").Length);
    }

    /// <summary>A folder that goes away under the run, as when the run is cancelled, costs the way to the step and not the line.</summary>
    [Fact]
    public void A_line_that_cannot_be_left_there_is_printed()
    {
        using var console = new ThreadScopedConsole();
        var output = RunEndOutput.For(Env(), Host);
        Directory.Delete(Logger, recursive: true);

        output.Say("said");

        Assert.Equal("said\n", console.Text.ReplaceLineEndings("\n"));
    }

    [Fact]
    public void A_whole_run_is_handed_over_and_its_text_says_so()
    {
        string console;
        using (var scoped = new ThreadScopedConsole())
        {
            Run(failing: true, RunEndOutput.For(Env(), Host));
            console = scoped.Text;
        }

        var commands = AgentCommand.In(string.Join('\n', Left));
        Assert.Equal((1, 1), (commands.Count(c => c.IsSection), commands.Count(c => c.IsUpload)));
        Assert.Contains($"in this build's `{commands.Single(c => c.IsUpload).ArtifactName}` artifact", File.ReadAllText(Path.Combine(Reports, "CiSummary.md")));
        Assert.Contains(Left, l => l.StartsWith("Kronikol: ", StringComparison.Ordinal));
        Assert.DoesNotContain("##vso[", console);
        Assert.DoesNotContain("Kronikol: ", console);
        Assert.DoesNotContain("OptionNotApplied", ReportFile.ReadAny(Path.Combine(Reports, "TestRunReport.json")));
    }

    // ─── No logger ───────────────────────────────────────────

    /// <summary>
    /// Under VSTest with no logger nothing here can tell whether the agent hears a command, and mostly it does not. The run
    /// says so where the reports folder carries it, and what to do.
    /// </summary>
    [Fact]
    public void A_run_nobody_may_hear_says_so_in_its_report()
    {
        string console;
        using (var scoped = new ThreadScopedConsole())
        {
            Run(failing: true, RunEndOutput.For(name => name == "KRONIKOL_RUN_END" ? null : Env()(name), Host));
            console = scoped.Text;
        }

        var report = ReportFile.ReadAny(Path.Combine(Reports, "TestRunReport.json"));
        Assert.Contains("OptionNotApplied", report);
        // With a colon: vstest.console, which Azure DevOps' VSTest task runs, takes "--logger kronikol" for a logger with no name and
        // a test file called kronikol, and stops. This form is right in every one of them.
        Assert.Contains("--logger:kronikol", report);
        Assert.DoesNotContain("--logger kronikol", report);
        // A failing MSTest run's lines arrive, and there the commands are heard and a warning beside them would be wrong.
        Assert.Equal(2, AgentCommand.In(console).Count);
        Assert.DoesNotContain("--logger:kronikol", console);
    }

    [Fact]
    public void A_run_with_nothing_to_hand_over_says_nothing_about_it()
    {
        using var console = new ThreadScopedConsole();
        Run(failing: false, RunEndOutput.For(name => name == "KRONIKOL_RUN_END" ? null : Env()(name), Host), _ => { });

        Assert.DoesNotContain("OptionNotApplied", ReportFile.ReadAny(Path.Combine(Reports, "TestRunReport.json")));
    }

    // ─── What the logger prints in ───────────────────────────────

    /// <summary>
    /// The console is <c>vstest.console</c>'s, and its encoding need not be the test host's: xUnit v3's program sets UTF-8 for
    /// itself. The names in a command are settled for the one that prints them.
    /// </summary>
    [Fact]
    public void Names_are_settled_for_the_loggers_console()
    {
        File.WriteAllText(Path.Combine(Logger, "encoding"), "20127");
        Assert.Equal(20127, RunEndOutput.For(Env(), Host).PrintsIn.CodePage);
        File.WriteAllText(Path.Combine(Logger, "encoding"), "65001");
        Assert.Equal(65001, RunEndOutput.For(Env(), Host).PrintsIn.CodePage);
        File.WriteAllText(Path.Combine(Logger, "encoding"), "437");
        Assert.Equal("é_", RunEndStdout.Encodable("éЖ", RunEndOutput.For(Env(), Host).PrintsIn));

        // A code page .NET has nothing for: the letters every console has.
        File.WriteAllText(Path.Combine(Logger, "encoding"), "65000");
        Assert.Equal("_", RunEndStdout.Encodable("é", RunEndOutput.For(Env(), Host).PrintsIn));
        Assert.True(RunEndOutput.For(Env(), Host).Reaches(failed: false));

        // Unsaid or nonsense: this process's own.
        File.WriteAllText(Path.Combine(Logger, "encoding"), "none");
        Assert.Equal(Console.OutputEncoding.CodePage, RunEndOutput.For(Env(), Host).PrintsIn.CodePage);
        File.Delete(Path.Combine(Logger, "encoding"));
        Assert.Equal(Console.OutputEncoding.CodePage, RunEndOutput.For(Env(), Host).PrintsIn.CodePage);
    }

    [Fact]
    public void A_runs_names_are_what_the_logger_will_print()
    {
        File.WriteAllText(Path.Combine(Logger, "encoding"), "20127");

        using (new ThreadScopedConsole())
            Run(failing: false, RunEndOutput.For(Env(), Host), o => { o.PublishCiArtifacts = true; o.WriteCiSummary = true; o.CiArtifactName = "Отчёты"; });

        var upload = Assert.Single(AgentCommand.In(string.Join('\n', Left)), c => c.IsUpload);
        Assert.StartsWith("______-Kronikol.Tests-net10.0-", upload.ArtifactName);
        Assert.Contains($"in this build's `{upload.ArtifactName}` artifact", File.ReadAllText(Path.Combine(Reports, "CiSummary.md")));
    }

    private void Run(bool failing, RunEndOutput output, Action<ReportConfigurationOptions>? configure = null)
    {
        var options = new ReportConfigurationOptions
        {
            ReportsFolderPath = Reports, InternalFlowTracking = false, GenerateComponentDiagram = false,
            GenerateSpecificationsReport = false, GenerateSpecificationsData = false, GenerateTestRunReport = false,
        };
        (configure ?? (o => (o.WriteCiSummary, o.PublishCiArtifacts) = (true, true)))(options);
        var scenario = new Scenario
        {
            Id = "logger-folder-" + Guid.NewGuid().ToString("N"), DisplayName = "Pay", Result = failing ? ExecutionResult.Failed : ExecutionResult.Passed,
            ErrorMessage = failing ? "Assert.Equal() Failure" : null
        };
        DefaultDiagramsFetcher.Reset();
        ReportGenerator.CreateStandardReportsWithDiagramsInEnvironment([new Feature { DisplayName = "Checkout", Scenarios = [scenario] }],
            Start, Start.AddMinutes(1), options, RunEnvironment.Unrecorded, Env(), runEnd: output);
    }
}
