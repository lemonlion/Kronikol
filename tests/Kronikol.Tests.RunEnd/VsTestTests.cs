namespace Kronikol.Tests.RunEnd;

/// <summary>
/// A run under VSTest, where <c>vstest.console</c> holds the test host's stdout (<c>plans/CI_DELIVERY_PLAN.md</c> 5.1).
/// </summary>
public class VsTestTests
{
    /// <summary>
    /// An xUnit v3 project under VSTest is a program of its own too, but its adapter reads that program's stdout as
    /// messages, a line of anything else stops the run ("Test process did not return valid JSON"), and a CI's variables are
    /// all that tells such a run from one started by hand.
    /// </summary>
    [Theory]
    [InlineData(Ci.AzureDevOps, false)]
    [InlineData(Ci.AzureDevOps, true)]
    [InlineData(Ci.GitHub, true)]
    public void An_xunit_v3_run_writes_nothing_into_its_adapters_messages(Ci ci, bool fail)
    {
        var run = RunEndLane.Test("RunEnd.xUnit3", ci, fail);

        Assert.True(run.ExitCode == (fail ? 1 : 0), run.ToString());
        Assert.DoesNotContain("valid JSON", run.Output);
        Assert.DoesNotContain("Catastrophic", run.Output);
        // The run wrote its reports, so its last words were said, wherever they went.
        Assert.NotNull(run.Read("Run.json"));
        Assert.Contains(fail ? "Failed!  - Failed:     1, Passed:     1" : "Passed!  - Failed:     0, Passed:     2", run.Output);
    }
}
