using Kronikol.Tests.Reports;

namespace Kronikol.Tests.RunEnd;

/// <summary>
/// A test program that is its own process: TUnit, and any framework on Microsoft.Testing.Platform. Its stdout is the
/// step's under <c>dotnet run</c>, but the framework puts a writer of its own in <see cref="Console.Out"/>'s place and shows
/// what a passing run wrote there to nobody, so until 5.37.0 a green run handed the CI nothing
/// (<c>plans/CI_DELIVERY_PLAN.md</c> 5.1, T10).
/// </summary>
public class OwnProcessTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Run_directly_it_hands_azure_devops_its_section_and_its_reports(bool fail)
    {
        var run = RunEndLane.RunDirectly("RunEnd.TUnit", Ci.AzureDevOps, fail);

        Assert.True(run.ExitCode == (fail ? 2 : 0), run.ToString());
        Assert.True(run.Commands.Count == 2, run.ToString());
        Assert.Equal("Kronikol - RunEnd.TUnit net10.0", Assert.Single(run.Sections).Name);
        var upload = Assert.Single(run.Uploads);
        Assert.Equal("TestReports-RunEnd.TUnit-net10.0", upload.ArtifactName);
        Assert.True(File.Exists(Path.Combine(upload.Data, "TestRunReport.html")), run.ToString());
        // Heard, so the text says where the reports went.
        Assert.Contains("in this build's `TestReports-RunEnd.TUnit-net10.0` artifact", run.Read("CiSummary.md"));
        // One of each: the pointer is not on both the console and the stream below it.
        Assert.Single(run.Output.Split('\n'), l => l.Contains("Kronikol: reports written to ", StringComparison.Ordinal));
    }

    /// <summary>
    /// The .NET 10 SDK shows such a program's output only when it failed, so a green one is not heard; from the .NET 11 SDK
    /// on it is, where the platform is new enough. Either way the text claims no artifact it cannot know of.
    /// </summary>
    [Fact]
    public void Under_dotnet_test_a_failing_one_is_heard_and_a_passing_one_claims_nothing()
    {
        var red = RunEndLane.Test("RunEnd.TUnit", Ci.AzureDevOps, fail: true);
        Assert.True(red.Sections.Count == 1 && red.Uploads.Count == 1, red.ToString());
        Assert.Contains("in this build's `TestReports-RunEnd.TUnit-net10.0` artifact", red.Read("CiSummary.md"));

        var green = RunEndLane.Test("RunEnd.TUnit", Ci.AzureDevOps, fail: false);
        Assert.True(green.ExitCode == 0, green.ToString());
        Assert.NotNull(green.Read("CiSummary.md"));
        Assert.DoesNotContain("in this build's `", green.Read("CiSummary.md"));
        Assert.Contains("when the pipeline publishes that folder", green.Read("CiSummary.md"));
    }

    [Fact]
    public void Run_directly_it_annotates_a_failing_github_run_once()
    {
        var run = RunEndLane.RunDirectly("RunEnd.TUnit", Ci.GitHub, fail: true);

        Assert.True(run.Notices.Count == 1, run.ToString());
        Assert.StartsWith("1 failed of 2 scenarios. Reports in ", run.Notices[0].Data);
        Assert.Single(run.Output.Split('\n'), l => l.StartsWith("::notice ", StringComparison.Ordinal));
        Assert.Contains("## Debug this run", run.JobSummary);
    }

    [Fact]
    public void Run_directly_a_passing_one_says_where_its_reports_are_and_annotates_nothing()
    {
        var run = RunEndLane.RunDirectly("RunEnd.TUnit", Ci.GitHub, fail: false);

        Assert.True(run.Output.Split('\n').Count(l => l.StartsWith("Kronikol: reports written to ", StringComparison.Ordinal)) == 1, run.ToString());
        Assert.Empty(GitHubCommand.In(run.Output));
    }
}
