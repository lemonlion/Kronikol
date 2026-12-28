using System.Reflection;
using System.Runtime.Versioning;
using System.Text;
using Kronikol.Ingestion;
using Kronikol.Reports;
using Kronikol.Tracking;

namespace Kronikol.Tests.Reports;

/// <summary>
/// Where what a run says at its end goes, and what in it a CI may act on (#177, <c>plans/CI_DELIVERY_PLAN.md</c> 5.1):
/// a process <c>vstest.console</c> started keeps to <see cref="Console.Out"/>, any other on CI writes to its real stdout, and
/// only Kronikol's own commands are commands. What reaches the caller of a real <c>dotnet test</c> or <c>dotnet run</c> is
/// <c>Kronikol.Tests.RunEnd</c>'s to say.
/// </summary>
[Collection("DiagramsFetcher")]
public class RunEndOutputTests : IDisposable
{
    private static readonly DateTime Start = new(2026, 1, 1, 10, 0, 0, DateTimeKind.Utc);

    private readonly string _dir = Directory.CreateTempSubdirectory("kronikol-run-end-").FullName;

    public RunEndOutputTests()
    {
        Directory.CreateDirectory(AgentTemp);
        DefaultDiagramsFetcher.Reset();
    }

    public void Dispose()
    {
        DefaultDiagramsFetcher.Reset();
        try { Directory.Delete(_dir, true); } catch { /* best effort */ }
    }

    private string AgentTemp => Path.Combine(_dir, "_temp");
    private string Reports => Path.Combine(_dir, "Reports");

    private string? Agent(string name) => name switch
    {
        "TF_BUILD" => "True", "BUILD_BUILDID" => "5000", "AGENT_TEMPDIRECTORY" => AgentTemp, "SYSTEM_HOSTTYPE" => "build", "KRONIKOL_HISTORY" => "off", _ => null
    };

    // ─── What this process is ─────────────────────────────────

    private static RunEndProcess Detect(string? entry, string[] arguments, string? depsFiles = null, string? baseDirectory = null, Func<string, Assembly?>? loaded = null) =>
        RunEndProcess.Detect(entry, arguments, depsFiles, baseDirectory ?? AppContext.BaseDirectory) with { LoadedAssembly = loaded ?? (_ => null) };

    /// <summary>The command lines a VSTest run starts each framework's process with, and those of a run that is the process's own (harness <c>results/process-facts.txt</c>).</summary>
    [Fact]
    public void A_process_under_vstest_is_told_by_how_it_was_started()
    {
        Assert.True(Detect("testhost", ["C:/s/testhost.dll", "--runtimeconfig", "x"]).InVsTest);
        Assert.True(Detect("testhost.x86", ["testhost.x86.dll"]).InVsTest);
        Assert.True(Detect("testhost.arm64", ["testhost.arm64.dll"]).InVsTest);
        Assert.True(Detect("Shop.Tests", ["C:/s/Shop.Tests.dll", "@@", "C:/temp/tmp1.tmp"]).InVsTest);
        Assert.True(Detect("Shop.Tests", ["C:/s/Shop.Tests.dll", "-automated", "-class", "X"]).InVsTest);

        Assert.False(Detect("Shop.Tests", ["C:/s/Shop.Tests.dll"]).InVsTest);
        Assert.False(Detect("Shop.Tests", ["C:/s/Shop.Tests.dll", "--server", "dotnettestcli", "--dotnet-test-pipe", "p"]).InVsTest);
        Assert.False(Detect("Kronikol.Tool", ["kronikol", "ingest", "captures"]).InVsTest);
        Assert.False(Detect(null, []).InVsTest);
        // Not everything that begins with the host's name is it.
        var named = Detect("TestHosting.Tests", ["C:/s/TestHosting.Tests.dll"]);
        Assert.Equal((false, "TestHosting.Tests"), (named.InVsTest, named.Project));
        Assert.False(Detect("TestHost.Tests", ["C:/s/TestHost.Tests.dll"]).InVsTest);

        Assert.True(Detect("Shop.Tests", ["C:/s/Shop.Tests.dll", "--server", "dotnettestcli", "--dotnet-test-pipe", "p"]).UnderDotnetTest);
        Assert.False(Detect("Shop.Tests", ["C:/s/Shop.Tests.dll"]).UnderDotnetTest);

        // MSBuild starts one where its platform is before 2 (TestingPlatformDotnetTestSupport).
        var throughMsBuild = Detect("Shop.Tests", ["C:/s/Shop.Tests.dll", "--internal-msbuild-node", "testingplatform.pipe.1"]);
        Assert.Equal((true, false, false), (throughMsBuild.UnderMsBuild, throughMsBuild.UnderDotnetTest, throughMsBuild.InVsTest));
        Assert.False(Detect("Shop.Tests", ["C:/s/Shop.Tests.dll"]).UnderMsBuild);

        Assert.True(Detect("Shop.Tests", ["C:/s/Shop.Tests.dll", "--ignore-exit-code", "2"]).IgnoresExitCode);
        Assert.False(Detect("Shop.Tests", ["C:/s/Shop.Tests.dll"]).IgnoresExitCode);
    }

    /// <summary>A program that runs tests has a framework of its own loaded; one that only writes a report has not.</summary>
    [Theory]
    [InlineData("Microsoft.Testing.Platform", true)]
    [InlineData("xunit.v3.core", true)]
    [InlineData("Kronikol", false)]
    public void A_test_program_is_told_by_the_framework_in_it(string loaded, bool runsTests)
    {
        Assert.Equal(runsTests, Detect("Shop", ["C:/s/Shop.dll"], loaded: name => name == loaded ? typeof(RunEndOutputTests).Assembly : null).RunsTests);
    }

    [Fact]
    public void The_project_is_the_test_program_or_the_one_vstest_started_its_host_on()
    {
        File.WriteAllText(Path.Combine(_dir, "Shop.Tests.dll"), "");
        File.WriteAllText(Path.Combine(_dir, "Other.Tests.dll"), "");
        string Deps(params string[] names) => string.Join(';', names.Select(n => Path.Combine(_dir, n)));

        Assert.Equal("Shop.Tests", Detect("Shop.Tests", ["x"], Deps("Other.Tests.deps.json"), _dir).Project);
        // The first of two: the second is another project's, copied here with its output.
        Assert.Equal("Shop.Tests", Detect("testhost", ["x"], Deps("Shop.Tests.deps.json", "Other.Tests.deps.json", "Microsoft.NETCore.App.deps.json"), _dir).Project);
        // No file of the application's own (GenerateDependencyFile off), so the first is the shared framework's.
        Assert.Null(Detect("testhost", ["x"], Deps("Microsoft.NETCore.App.deps.json"), _dir).Project);
        Assert.Null(Detect("testhost", ["x"], null, _dir).Project);
        Assert.Null(Detect("testhost", ["x"], ";", _dir).Project);
        // The tool ran nobody's tests.
        File.WriteAllText(Path.Combine(_dir, "Kronikol.Tool.dll"), "");
        Assert.Null(Detect("Kronikol.Tool", ["kronikol"], Deps("Kronikol.Tool.deps.json"), _dir).Project);
        Assert.Null(Detect("Kronikol.Tool", ["kronikol"], Deps("Kronikol.Tool.deps.json"), _dir).Framework);
    }

    [Fact]
    public void The_framework_is_the_one_the_project_was_built_for()
    {
        Assert.Equal("net10.0", Detect("Shop.Tests", ["x"], loaded: name => name == "Shop.Tests" ? new Built(".NETCoreApp,Version=v10.0") : null).Framework);
        Assert.Equal("net8.0", Detect("Shop.Tests", ["x"], loaded: _ => new Built(".NETCoreApp,Version=v8.0")).Framework);
        Assert.Equal("netcoreapp3.1", Detect("Shop.Tests", ["x"], loaded: _ => new Built(".NETCoreApp,Version=v3.1")).Framework);
        // net10.0-windows, which a project can build beside net10.0.
        Assert.Equal("net10.0-windows7.0", Detect("Shop.Tests", ["x"], loaded: _ => new Built(".NETCoreApp,Version=v10.0", "Windows7.0")).Framework);
        // Nothing says it: the runtime this process is on.
        var runtime = $"net{Environment.Version.Major}.{Environment.Version.Minor}";
        Assert.Equal(runtime, Detect("Shop.Tests", ["x"], loaded: _ => null).Framework);
        Assert.Equal(runtime, Detect("Shop.Tests", ["x"], loaded: _ => new Built("written by hand")).Framework);
        // Read when it is asked for, since a host runs before it has loaded the project's assembly.
        Assembly? project = null;
        var host = Detect("Shop.Tests", ["x"], loaded: _ => project);
        Assert.Equal(runtime, host.Framework);
        project = new Built(".NETCoreApp,Version=v8.0");
        Assert.Equal("net8.0", host.Framework);
        // And this suite's own, read from the process it is.
        Assert.Equal(("Kronikol.Tests", "net10.0"), (RunEndProcess.Current.Project, RunEndProcess.Current.Framework));
    }

    /// <summary>An assembly that says what it was built for.</summary>
    private sealed class Built(string framework, string? platform = null) : Assembly
    {
        public override object[] GetCustomAttributes(Type attributeType, bool inherit) =>
            attributeType == typeof(TargetFrameworkAttribute) ? new TargetFrameworkAttribute[] { new(framework) }
            : attributeType == typeof(TargetPlatformAttribute) ? platform is null ? new TargetPlatformAttribute[] { } : new TargetPlatformAttribute[] { new(platform) }
            : (object[])Array.CreateInstance(attributeType, 0);
    }

    // ─── What is known to reach the step ─────────────────────────

    [Fact]
    public void What_reaches_the_step_is_known_only_where_the_stdout_is_the_steps()
    {
        var own = new RunEndProcess();
        // Under vstest.console a failing MSTest run's lines arrive and nobody else's do, and nothing here can tell.
        Assert.False(RunEndOutput.For(Agent, own with { InVsTest = true }).Reaches(failed: true));
        Assert.False(RunEndOutput.For(Agent, own with { InVsTest = true }).Reaches(failed: false));
        Assert.True(RunEndOutput.For(Agent, own).Reaches(failed: true));
        Assert.True(RunEndOutput.For(Agent, own).Reaches(failed: false));
        // The .NET 10 SDK shows a testing-platform program's output when it failed, and drops it when it passed.
        Assert.True(RunEndOutput.For(Agent, own with { UnderDotnetTest = true }).Reaches(failed: true));
        Assert.False(RunEndOutput.For(Agent, own with { UnderDotnetTest = true }).Reaches(failed: false));
        // A run told to pass over a failure's exit code is a passing one to it, by its command line or by the platform's variable.
        Assert.False(RunEndOutput.For(Agent, own with { UnderDotnetTest = true, IgnoresExitCode = true }).Reaches(failed: true));
        Assert.False(RunEndOutput.For(name => name == "TESTINGPLATFORM_EXITCODE_IGNORE" ? "2" : Agent(name), own with { UnderDotnetTest = true }).Reaches(failed: true));
        Assert.True(RunEndOutput.For(Agent, own with { IgnoresExitCode = true }).Reaches(failed: true));
        // MSBuild puts it in a log file either way, unless the project says not to.
        Assert.False(RunEndOutput.For(Agent, own with { UnderMsBuild = true }).Reaches(failed: true));
        Assert.False(RunEndOutput.For(Agent, own with { UnderMsBuild = true }).Reaches(failed: false));
        Assert.True(RunEndOutput.To(_ => { }).Reaches(failed: false));
    }

    /// <summary>
    /// "They are in this build's artifact" was said whenever the option was on, in a file a pipeline step posts exactly where
    /// the upload was not heard.
    /// </summary>
    [Fact]
    public void The_text_names_the_artifact_only_where_the_upload_was_heard()
    {
        var lines = new List<string>();
        Run(failing: true, o => { o.PublishCiArtifacts = true; }, RunEndOutput.To(lines.Add));
        var upload = Assert.Single(AgentCommand.In(string.Join('\n', lines)), c => c.IsUpload);
        var heard = File.ReadAllText(Path.Combine(Reports, "CiSummary.md"));
        Assert.Contains($" in this build's `{upload.ArtifactName}` artifact", heard);
        Assert.Contains($"kronikol query failures {upload.ArtifactName}", heard);

        using (new ThreadScopedConsole())
            Run(failing: true, o => { o.PublishCiArtifacts = true; }, RunEndOutput.For(Agent, new RunEndProcess { InVsTest = true }));
        var unheard = File.ReadAllText(Path.Combine(Reports, "CiSummary.md"));
        Assert.DoesNotContain("in this build's `", unheard);
        Assert.Contains(" in this build's artifacts when the pipeline publishes that folder", unheard);
    }

    // ─── Whose stdout it is ───────────────────────────────────

    [Fact]
    public void Under_vstest_and_off_ci_the_lines_go_to_the_console()
    {
        foreach (var output in new[] { RunEndOutput.For(Agent, new RunEndProcess { InVsTest = true }), RunEndOutput.For(_ => null, new RunEndProcess()) })
        {
            using var console = new ThreadScopedConsole();
            output.Say("said");
            output.Command("##vso[task.complete]");
            Assert.Equal("said\n##vso[task.complete]\n", console.Text.ReplaceLineEndings("\n"));
        }
    }

    /// <summary>
    /// A test framework puts a writer of its own in <see cref="Console.Out"/>'s place, and on CI a test program writes past
    /// it. Any other program that writes a report, a host of <see cref="IngestPipeline"/> say, may have put one there itself,
    /// to keep its stdout for what it prints there, and means Kronikol's lines too.
    /// </summary>
    [Fact]
    public void A_program_that_runs_no_tests_says_where_its_output_goes()
    {
        var host = RunEndOutput.For(Agent, new RunEndProcess { LoadedAssembly = _ => null });
        using var console = new ThreadScopedConsole();

        host.Say("said");
        host.Command("##vso[task.complete]");

        Assert.Equal("said\n##vso[task.complete]\n", console.Text.ReplaceLineEndings("\n"));
        Assert.True(host.Reaches(failed: false));
    }

    /// <summary><c>kronikol ingest</c> is such a program: what the library says inside it arrives on its stdout, in order with what the command says.</summary>
    [Fact]
    public void An_ingests_commands_arrive_on_its_stdout()
    {
        var captures = Path.Combine(_dir, "captures");
        Directory.CreateDirectory(captures);
        File.WriteAllLines(Path.Combine(captures, "tests.ndjson"),
        [
            """{"event":"start","testId":"0af7651916cd43dd8448eb211c80319c","testName":"Pay","feature":"Checkout","timestamp":"2026-01-01T10:00:00Z"}""",
            """{"event":"end","testId":"0af7651916cd43dd8448eb211c80319c","status":"failed","error":"boom","durationMs":1000,"timestamp":"2026-01-01T10:00:01Z"}""",
        ]);
        File.WriteAllText(Path.Combine(captures, "calls.ndjson"),
            """{"type":"Request","testId":"0af7651916cd43dd8448eb211c80319c","method":"GET","uri":"http://shop/cart","serviceName":"Shop","callerName":"Tests","requestResponseId":"11111111-1111-1111-1111-111111111111","timestamp":"2026-01-01T10:00:00.5Z"}""" + "\n");
        var environment = Templates.ChildProcess.BaseEnvironment(_dir, _dir, Path.Combine(_dir, "gitconfig"));
        foreach (var name in new[] { "TF_BUILD", "BUILD_BUILDID", "AGENT_TEMPDIRECTORY", "KRONIKOL_HISTORY" })
            environment[name] = Agent(name)!;

        var result = Templates.ChildProcess.Run(Templates.ChildProcess.DotnetExecutable,
            [Templates.ChildProcess.ToolDll, "ingest", Path.Combine(captures, "calls.ndjson"), "--tests", Path.Combine(captures, "tests.ndjson"), "-o", Reports], environment, _dir);

        Assert.True(result.ExitCode == 0, result.Stdout + result.Stderr);
        var section = Assert.Single(AgentCommand.In(result.Stdout));
        Assert.True(section.IsSection);
        Assert.Equal("Kronikol - ingested report", section.Name);
        Assert.Equal(File.ReadAllText(Path.Combine(Reports, "CiSummary.md")), File.ReadAllText(section.Data));
        // The command is a line of its own, after the log's copy of the section and before the command's own last words.
        var lines = result.Stdout.ReplaceLineEndings("\n").Split('\n');
        var command = Array.FindIndex(lines, l => l.StartsWith("##vso[", StringComparison.Ordinal));
        Assert.True(Array.IndexOf(lines, "## Debug this run") is >= 0 and var log && log < command, result.Stdout);
        Assert.True(Array.FindIndex(lines, l => l.StartsWith("Replayed ", StringComparison.Ordinal)) > command, result.Stdout);
    }

    [Theory]
    [InlineData(null, "ingested report")]
    [InlineData(" shop-e2e ", "shop-e2e")]
    public void An_ingests_section_and_artifact_are_not_named_for_the_process_that_ran_it(string? suite, string title)
    {
        var options = IngestPipeline.DefaultOptions();
        options.ReportsFolderPath = Reports;
        options.GenerateComponentDiagram = false;
        options.GenerateTestRunReport = false;
        options.SuiteName = suite;
        options.WriteCiSummary = true;
        options.PublishCiArtifacts = true;

        using var console = new ThreadScopedConsole();
        IngestPipeline.Run(new IngestRequest
        {
            TestRecords = [new TestRunRecord { Event = "end", TestId = "0af7651916cd43dd8448eb211c80319c", TestName = "Pay", Status = "passed", DurationMs = 5, Timestamp = Start }],
            Options = options
        }, Agent);

        var commands = AgentCommand.In(console.Text);
        Assert.Equal($"Kronikol - {title}", Assert.Single(commands, c => c.IsSection).Name);
        Assert.Equal("TestReports-" + title.Replace(' ', '-'), Assert.Single(commands, c => c.IsUpload).ArtifactName);
    }

    /// <summary>Whoever hands the generator a collector prints what is in it, as <c>kronikol ingest</c> does, so the run does not say it a second time.</summary>
    [Fact]
    public void An_ingest_leaves_the_reason_nothing_was_handed_over_to_its_host()
    {
        var options = IngestPipeline.DefaultOptions();
        options.ReportsFolderPath = Reports;
        options.GenerateComponentDiagram = false;
        options.GenerateTestRunReport = false;
        options.WriteCiSummary = true;

        using var console = new ThreadScopedConsole();
        var result = IngestPipeline.Run(new IngestRequest
        {
            TestRecords = [new TestRunRecord { Event = "end", TestId = "0af7651916cd43dd8448eb211c80319c", TestName = "Pay", Status = "passed", DurationMs = 5, Timestamp = Start }],
            Options = options
        }, name => name == "AGENT_TEMPDIRECTORY" ? null : Agent(name));

        Assert.Contains("AGENT_TEMPDIRECTORY is not set", Assert.Single(result.Diagnostics, d => d.Kind == DiagnosticKind.OptionNotApplied).Message);
        Assert.DoesNotContain("AGENT_TEMPDIRECTORY", console.Text);
    }

    // ─── What is a command, and what is text (T11) ───────────────────

    /// <summary>
    /// What a text may quote, each under a name of its own. The runner of this repository's own CI reads <c>##[error]</c> anywhere in
    /// a line, a test's name included, so the text itself is no part of a name.
    /// </summary>
    private static readonly Dictionary<string, string> Quotes = new()
    {
        ["an agent command"] = "##vso[task.setvariable variable=x]y",
        ["an agent command at the end of a warning"] = "Warning: 1 HTTP client(s) sent requests and none reached the handler. In front of it: ##vso[task.setvariable variable=x]y.",
        ["an agent command in capitals"] = "text ##VSO[task.complete result=Succeeded]",
        ["an agent command after a third hash"] = "###vso[task.complete]",
        ["an agent command in an agent command"] = "##vso[##vso[task.complete]",
        ["a log command"] = "##[error]x",
        ["a log command inside a line"] = "a ##[error]x",
        ["two log commands"] = "##[warning file=a]x ##[error]y",
        ["a workflow command"] = "::error::x",
        ["a workflow command after blanks"] = "   ::error::x",
        ["a workflow command after a tab"] = "\t::error file=a.cs,line=1::x",
        ["a workflow command after other blanks"] = "\u00A0\u2003::warning::x",
        ["a workflow command on the second line"] = "first\n::error::x",
        ["a workflow command after a Windows line end"] = "first\r\n  ::error::x",
        ["a workflow command after a carriage return"] = "first\r::error::x",
        ["two workflow commands after empty lines"] = "a\n\n\n::notice title=T::x\n::error::y",
        ["a mask"] = "::add-mask::e",
        ["a workflow command after a next-line character"] = "a\n\u0085::error::x",
    };

    public static TheoryData<string> Quoted => [.. Quotes.Keys];

    [Theory]
    [MemberData(nameof(Quoted))]
    public void Whatever_text_quotes_it_is_never_a_command(string what)
    {
        var text = Quotes[what];
        // The premise: as it stands, one CI or the other acts on it.
        Assert.True(GitHubCommand.In(text).Count > 0 || AgentCommand.In(text.Replace("##VSO", "##vso", StringComparison.Ordinal)).Count > 0, "the oracles act on none of it");

        var lines = new List<string>();
        RunEndOutput.To(lines.Add).Say(text);

        var said = Assert.Single(lines);
        Assert.Empty(GitHubCommand.In(said));
        Assert.Empty(AgentCommand.In(said.Replace("##VSO", "##vso", StringComparison.Ordinal)));
        // Still readable: blanks were added, and nothing else.
        Assert.Equal(text.Replace(" ", ""), said.Replace(" ", ""));
    }

    [Theory]
    [InlineData("Kronikol: reports written to /s/Reports")]
    [InlineData("std::vector and Foo::Bar, then a :: b")]
    [InlineData("a : b\n: c\n # d ## e")]
    [InlineData("")]
    public void Text_that_quotes_none_is_left_alone(string text)
    {
        Assert.Equal(text, RunEndOutput.BreakCommands(text));
    }

    [Fact]
    public void A_command_is_written_as_it_is()
    {
        var lines = new List<string>();
        RunEndOutput.To(lines.Add).Command("::notice title=Kronikol::1 failed");

        Assert.Equal(["::notice title=Kronikol::1 failed"], lines);
    }

    /// <summary>The counts are printed on every run and stay in the tests' own output; a warning goes where the pointer goes.</summary>
    [Fact]
    public void A_runs_warnings_are_said_and_its_counts_are_printed()
    {
        // A request nobody answered, which every run warns of.
        RequestResponseLogger.Log(new RequestResponseLog("Pay", "run-end-unpaired-" + Guid.NewGuid().ToString("N"), HttpMethod.Get, null, new Uri("http://shop/cart"), [],
            "Shop", "Tests", RequestResponseType.Request, Guid.NewGuid(), Guid.NewGuid(), false));
        var lines = new List<string>();
        string console;
        using (var scoped = new ThreadScopedConsole())
        {
            Run(failing: false, _ => { }, RunEndOutput.To(lines.Add), env: name => name == "KRONIKOL_HISTORY" ? "off" : null);
            console = scoped.Text;
        }

        Assert.Contains("Report diagnostics: ", console);
        Assert.DoesNotContain("Warning:", console);
        Assert.Contains(lines, l => l.StartsWith("Warning: ", StringComparison.Ordinal) && l.Contains("unpaired request(s)", StringComparison.Ordinal));
        Assert.DoesNotContain(lines, l => l.StartsWith("Report diagnostics", StringComparison.Ordinal));
        Assert.StartsWith("Kronikol: reports written to ", lines[^1]);
    }

    /// <summary>
    /// <see cref="ReportConfigurationOptions.InternalFlowTracking"/> is on unless switched off, so a suite that records no spans is
    /// told so by every run it has. It is that run's count of spans, and no news for a CI's log.
    /// </summary>
    [Fact]
    public void A_run_with_no_spans_says_nothing_of_them()
    {
        var lines = new List<string>();
        string console;
        using (var scoped = new ThreadScopedConsole())
        {
            Run(failing: false, o => o.InternalFlowTracking = true, RunEndOutput.To(lines.Add), env: name => name == "KRONIKOL_HISTORY" ? "off" : null);
            console = scoped.Text;
        }

        // Its line is one or the other, as other facts of this process have left spans or have not.
        Assert.Contains("InternalFlowSpanStore", console);
        Assert.DoesNotContain(lines, l => l.Contains("InternalFlowSpanStore", StringComparison.Ordinal));
        Assert.StartsWith("Kronikol: reports written to ", lines[^1]);
    }

    [Theory]
    [InlineData("Report diagnostics: 40 log entries across 3 test(s).", false)]
    [InlineData("InternalFlowSpanStore: 12 span(s).", false)]
    [InlineData("Warning: InternalFlowSpanStore has 0 spans — activity diagrams will be empty.", false)]
    [InlineData("Warning: 2 unpaired request(s) detected (no matching response with same RequestResponseId).", true)]
    // Somebody handed an ingest a file of spans, and it held none.
    [InlineData("Warning: no spans were supplied to the ingest — activity diagrams will be empty.", true)]
    public void Only_a_warning_about_this_run_is_news(string line, bool news)
    {
        Assert.Equal(news, ReportDiagnostics.IsNews(line));
    }

    // ─── A write that fails (T12) ─────────────────────────────

    [Fact]
    public void A_line_that_cannot_be_written_costs_the_line_and_not_the_run()
    {
        using var console = new ThreadScopedConsole();
        var broken = RunEndOutput.To(_ => throw new IOException("the pipe has been ended"));

        broken.Say("said ##[error]x");
        broken.Command("##vso[task.complete]");
        // It is tried once more, on the console.
        Assert.Equal("said # #[error]x\n##vso[task.complete]\n", console.Text.ReplaceLineEndings("\n"));

        Run(failing: true, o => { o.WriteCiSummary = true; o.PublishCiArtifacts = true; }, broken);
        Assert.NotNull(RunManifest.TryRead(Reports));
        Assert.DoesNotContain("OutputFailure", ReportFile.ReadAny(Path.Combine(Reports, "TestRunReport.json")));
    }

    /// <summary>The counts are printed past the isolation the CI writes have, so a console that was closed under the run ended it before its <c>Run.json</c>.</summary>
    [Fact]
    public void A_console_that_is_gone_does_not_end_the_run()
    {
        using (new ThreadScopedConsole(closed: true))
            Run(failing: true, o => o.WriteCiSummary = true, RunEndOutput.For(Agent, new RunEndProcess { InVsTest = true }));

        Assert.NotNull(RunManifest.TryRead(Reports));
        Assert.True(File.Exists(Path.Combine(Reports, "CiSummary.md")));
    }

    // ─── One write (RunEndStdout) ─────────────────────────────

    /// <summary>
    /// A console whose code page has no such character prints a <c>?</c>. In a command's name that is a character no Windows
    /// file name may hold, over which the agent fails the step.
    /// </summary>
    [Theory]
    [InlineData("name=Магазин.Tests]C:/a", "name=_______.Tests]C:/a")]
    [InlineData("name=Köln]x", "name=K_ln]x")]
    [InlineData("a😀b", "a_b")]
    [InlineData("plain", "plain")]
    public void A_character_the_console_cannot_carry_is_an_underscore_in_a_command(string text, string ascii)
    {
        Assert.Equal(ascii, OnALine(text, Encoding.ASCII));
        Assert.Equal(text, OnALine(text, new UTF8Encoding(false)));
    }

    /// <summary>What is written for a command, without the line break on either side of it: GitHub's runner wants it at the start of a line, and a framework's progress may have left one open.</summary>
    private static string OnALine(string command, Encoding encoding)
    {
        var written = RunEndStdout.OnALineOfItsOwn(command, encoding);
        Assert.StartsWith(Environment.NewLine, written);
        Assert.EndsWith(Environment.NewLine, written);
        return written[Environment.NewLine.Length..^Environment.NewLine.Length];
    }

    /// <summary>
    /// Projects tested side by side share one stdout: a text that went there in two pieces could have another's between them.
    /// And the framework's own writer, which it goes past, may be closed by then.
    /// </summary>
    [Fact]
    public void A_text_is_one_write_whatever_became_of_the_consoles_writer()
    {
        var stdout = new Writes();
        var text = new string('x', 10_000) + "\n" + new string('y', 10_000);
        using (new ThreadScopedConsole(closed: true))
            RunEndStdout.WriteOnce(text, () => stdout);

        Assert.Equal(text, Console.OutputEncoding.GetString(Assert.Single(stdout.All)));
    }

    private sealed class Writes : MemoryStream
    {
        public List<byte[]> All { get; } = [];
        public override void Write(byte[] buffer, int offset, int count) => All.Add(buffer[offset..(offset + count)]);
        public override void Write(ReadOnlySpan<byte> buffer) => All.Add(buffer.ToArray());
    }

    [Fact]
    public void Half_a_surrogate_pair_is_carried_by_no_encoding()
    {
        var half = "a" + (char)0xD83D;

        Assert.Equal("a_", OnALine(half, Encoding.ASCII));
        Assert.Equal("a_", OnALine(half, new UTF8Encoding(false)));
    }

    // ─── Names ─────────────────────────────────────────────

    [Fact]
    public void A_long_name_is_cut_and_stays_its_own()
    {
        var first = AzureDevOpsHandoff.ArtifactNameOf("TestReports", ["Contoso." + new string('a', 150) + ".Tests", "net10.0"], ["Linux"], 1);
        var second = AzureDevOpsHandoff.ArtifactNameOf("TestReports", ["Contoso." + new string('a', 150) + ".Tests", "net10.0"], ["Windows"], 1);

        Assert.Equal((120, 120), (first.Length, second.Length));
        Assert.NotEqual(first, second);
        Assert.StartsWith("TestReports-Contoso.aaa", first);
        Assert.Equal(first, AzureDevOpsHandoff.ArtifactNameOf("TestReports", ["Contoso." + new string('a', 150) + ".Tests", "net10.0"], ["Linux"], 1));

        Assert.Equal(120, AzureDevOpsHandoff.SectionName([new string('b', 300)], [], 1).Length);
    }

    [Fact]
    public void A_process_whose_project_is_not_known_is_named_for_its_suite()
    {
        var before = RunEndProcess.Current;
        try
        {
            RunEndProcess.Current = before with { Project = null };
            Assert.Equal(["shop"], AzureDevOpsHandoff.TitleOfThisRun(" shop "));
            Assert.Equal(["tests"], AzureDevOpsHandoff.TitleOfThisRun(null));
            Assert.Equal(["tests"], AzureDevOpsHandoff.TitleOfThisRun(" "));
        }
        finally
        {
            RunEndProcess.Current = before;
        }
        Assert.Equal(["Kronikol.Tests", "net10.0"], AzureDevOpsHandoff.TitleOfThisRun("shop"));
    }

    // ─── Helpers ───────────────────────────────────────────

    private void Run(bool failing, Action<ReportConfigurationOptions> configure, RunEndOutput output, Func<string, string?>? env = null)
    {
        var options = new ReportConfigurationOptions
        {
            ReportsFolderPath = Reports, InternalFlowTracking = false, GenerateComponentDiagram = false,
            GenerateSpecificationsReport = false, GenerateSpecificationsData = false, GenerateTestRunReport = false,
        };
        configure(options);
        var scenario = new Scenario
        {
            Id = "run-end-" + Guid.NewGuid().ToString("N"), DisplayName = "Pay", Result = failing ? ExecutionResult.Failed : ExecutionResult.Passed,
            ErrorMessage = failing ? "Assert.Equal() Failure" : null
        };
        DefaultDiagramsFetcher.Reset();
        ReportGenerator.CreateStandardReportsWithDiagramsInEnvironment([new Feature { DisplayName = "Checkout", Scenarios = [scenario] }],
            Start, Start.AddMinutes(1), options, RunEnvironment.Unrecorded, env ?? Agent, runEnd: output);
    }
}
