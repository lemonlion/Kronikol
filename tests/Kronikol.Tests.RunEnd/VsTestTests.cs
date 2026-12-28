using Kronikol.Tests.Reports;

namespace Kronikol.Tests.RunEnd;

/// <summary>
/// A run under VSTest, where <c>vstest.console</c> holds the test host's stdout and at its default verbosity keeps nearly all
/// a run says at its end (#177, <c>plans/CI_DELIVERY_PLAN.md</c> 2.1). Kronikol's logger, which the package's targets register
/// on a CI, prints it from <c>vstest.console</c>'s own process (5.2). Before there was one, only a failing MSTest run here handed
/// its CI anything.
/// </summary>
public class VsTestTests
{
    public static TheoryData<string, bool> Every
    {
        get
        {
            var data = new TheoryData<string, bool>();
            foreach (var fixture in new[] { "RunEnd.xUnit2", "RunEnd.xUnit3", "RunEnd.NUnit4", "RunEnd.MSTest" })
            {
                data.Add(fixture, false);
                data.Add(fixture, true);
            }
            return data;
        }
    }

    /// <summary>With the loggers a pipeline's test task adds, <c>--logger trx --results-directory</c>, here with a name of its own, which has to survive.</summary>
    [Theory]
    [MemberData(nameof(Every))]
    public void Azure_devops_is_handed_the_section_and_the_reports(string fixture, bool fail)
    {
        var results = Path.Combine(AppContext.BaseDirectory, "run-end-trx", fixture + (fail ? ".red" : ".green"));
        if (Directory.Exists(results))
            Directory.Delete(results, recursive: true);

        var run = RunEndLane.Test(fixture, Ci.AzureDevOps, fail, ["--logger", "trx;LogFileName=results.trx", "--results-directory", results]);

        Assert.True(run.ExitCode == (fail ? 1 : 0), run.ToString());
        Assert.True(run.Commands.Count == 2, run.ToString());
        Assert.Equal($"Kronikol - {fixture} net10.0", Assert.Single(run.Sections).Name);
        Assert.Equal(run.Read("CiSummary.md"), File.ReadAllText(run.Sections[0].Data));
        var upload = Assert.Single(run.Uploads);
        Assert.Equal($"TestReports-{fixture}-net10.0", upload.ArtifactName);
        Assert.True(File.Exists(Path.Combine(upload.Data, "TestRunReport.html")), run.ToString());
        // Heard, so the text says where the reports went.
        Assert.Contains($"in this build's `TestReports-{fixture}-net10.0` artifact", run.Read("CiSummary.md"));
        // Once, not on the console as well. A passing run says no more than that: a failing MSTest run shows its tests' own
        // output, which has the lines every run of the suite has.
        Assert.True(run.Pointers == 1 && (fail || !run.Output.Contains("Warning: ", StringComparison.Ordinal)), run.ToString());
        Assert.True(File.Exists(Path.Combine(results, "results.trx")), run.ToString());
    }

    [Theory]
    [MemberData(nameof(Every))]
    public void A_failing_github_run_is_annotated_and_a_passing_one_is_not(string fixture, bool fail)
    {
        var run = RunEndLane.Test(fixture, Ci.GitHub, fail, environment: e => e["RUN_END_SUMMARY"] = "0");

        Assert.True(run.ExitCode == (fail ? 1 : 0), run.ToString());
        Assert.True(run.Notices.Count == (fail ? 1 : 0), run.ToString());
        Assert.True(run.Pointers == 1, run.ToString());
        // The log's copy of the section, which `gh run view --log` shows and the job summary's file does not reach.
        Assert.True(run.Output.Split('\n').Count(l => l.Trim() == "## Debug this run") == (fail ? 1 : 0), run.ToString());
    }

    /// <summary>
    /// An xUnit v3 project under VSTest is a program of its own, but its adapter reads that program's stdout as messages: a
    /// line of anything else stops the run ("Test process did not return valid JSON"). With no logger the lines stay on the
    /// console, where the adapter keeps them.
    /// </summary>
    [Theory]
    [InlineData(Ci.AzureDevOps, false)]
    [InlineData(Ci.AzureDevOps, true)]
    [InlineData(Ci.GitHub, true)]
    public void With_no_logger_an_xunit_v3_run_writes_nothing_into_its_adapters_messages(Ci ci, bool fail)
    {
        var run = RunEndLane.Test("RunEnd.xUnit3", ci, fail, ["-p:KronikolTestLogger=false"]);

        Assert.True(run.ExitCode == (fail ? 1 : 0), run.ToString());
        Assert.DoesNotContain("valid JSON", run.Output);
        Assert.DoesNotContain("Catastrophic", run.Output);
        Assert.Empty(run.Commands);
        Assert.Empty(run.Notices);
        // The run wrote its reports, so its last words were said, wherever they went.
        Assert.NotNull(run.Read("Run.json"));
        Assert.Contains(fail ? "Failed!  - Failed:     1, Passed:     1" : "Passed!  - Failed:     0, Passed:     2", run.Output);
    }

    [Fact]
    public void Off_ci_nothing_is_added_unless_it_is_asked_for()
    {
        var quiet = RunEndLane.Test("RunEnd.NUnit4", Ci.None, fail: false);
        Assert.True(quiet.ExitCode == 0 && quiet.Pointers == 0, quiet.ToString());

        // As a pipeline's variable or a developer's shell gives it: MSBuild reads the environment.
        var asked = RunEndLane.Test("RunEnd.NUnit4", Ci.None, fail: false, environment: e => e["KronikolTestLogger"] = "true");
        Assert.True(asked.ExitCode == 0 && asked.Pointers == 1, asked.ToString());
    }

    /// <summary>
    /// VSTest stops a test run over a logger it cannot find: "Could not find a test logger with AssemblyQualifiedName, URI or
    /// FriendlyName 'kronikol'", and no test runs. So the logger is not registered where it might not be found.
    /// </summary>
    [Fact]
    public void The_tests_run_where_the_logger_could_not_be_found()
    {
        // An output that was built before the package had a logger, tested with no build.
        var gone = RunEndLane.TestACopy("RunEnd.NUnit4", Ci.AzureDevOps, output => File.Delete(Path.Combine(output, "Kronikol.TestLogger.dll")));
        Assert.True(gone.ExitCode == 0 && gone.Output.Contains("Passed!  - Failed:     0, Passed:     2"), gone.ToString());
        Assert.Empty(gone.Commands);

        // Settings that say where VSTest looks, which is not beside the test assembly.
        var settings = Path.Combine(AppContext.BaseDirectory, "explicit.runsettings");
        File.WriteAllText(settings, $"""
            <RunSettings>
              <RunConfiguration>
                <TestAdapterLoadingStrategy>Explicit,DefaultRuntimeProviders</TestAdapterLoadingStrategy>
                <TestAdaptersPaths>{Path.Combine(RunEndLane.OutputOf("RunEnd.NUnit4"), "NUnit3.TestAdapter.dll")}</TestAdaptersPaths>
              </RunConfiguration>
            </RunSettings>
            """);
        var elsewhere = RunEndLane.Test("RunEnd.NUnit4", Ci.AzureDevOps, fail: false, ["--settings", settings]);
        Assert.True(elsewhere.ExitCode == 0 && elsewhere.Output.Contains("Passed!  - Failed:     0, Passed:     2"), elsewhere.ToString());
        Assert.Empty(elsewhere.Commands);

        // The premise: named by hand, it stops this very run.
        var stopped = RunEndLane.Test("RunEnd.NUnit4", Ci.AzureDevOps, fail: false, ["--settings", settings, "--logger", "kronikol"]);
        Assert.True(stopped.ExitCode != 0 && stopped.Output.Contains("Could not find a test logger"), stopped.ToString());
    }

    /// <summary>Tested without its project no target runs, and the logger, which lies beside the assembly, is named by hand.</summary>
    [Fact]
    public void An_assembly_tested_by_itself_takes_the_logger_by_name()
    {
        var run = RunEndLane.TestTheAssembly("RunEnd.xUnit2", Ci.AzureDevOps, fail: false, ["--logger", "kronikol"]);

        Assert.True(run.ExitCode == 0 && run.Sections.Count == 1 && run.Uploads.Count == 1, run.ToString());
    }

    /// <summary>
    /// The projects of a solution are tested side by side, each by a <c>vstest.console</c> of its own, on one stdout. A command
    /// that another's text cuts in two names a file that is not there, and the agent fails the step over it.
    /// </summary>
    [Fact]
    public void Projects_tested_side_by_side_do_not_cut_each_others_commands()
    {
        var run = RunEndLane.TestAll(Ci.AzureDevOps, fail: false);

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.True(run.Sections.Count == 4 && run.Uploads.Count == 4, run.ToString());
        Assert.All(run.Commands, c => Assert.True(File.Exists(c.Data) || Directory.Exists(c.Data), c.Data));
        Assert.Equal(4, run.Uploads.Select(u => u.ArtifactName).Distinct().Count());
    }
}
