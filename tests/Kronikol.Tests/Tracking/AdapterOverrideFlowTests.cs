using System.Text.RegularExpressions;
using Kronikol.ReqNRoll;
using Kronikol.Tests.Tool;
using Kronikol.Tracking;

namespace Kronikol.Tests.Tracking;

/// <summary>
/// Each adapter's <c>TrackingDiagramOverride</c> finds its test by the framework itself, so in work done on a flow of its own, as a
/// cached fetch is (#214), it has to ask where the caller was, as a tracker's lookup is asked (<see cref="CallersFlowTests"/>).
/// </summary>
[Collection("DiagramsFetcher")]
public class AdapterOverrideFlowTests
{
    [Fact]
    public Task An_adapters_override_finds_its_test_in_work_done_elsewhere() => Task.Run(async () =>
    {
        var id = "override-" + Guid.NewGuid().ToString("N");
        ReqNRollTestContext.CurrentTestInfo = ("A scenario", id);
        var flow = CallersFlow.Capture(null);
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        ThreadPool.UnsafeQueueUserWorkItem(_ =>
        {
            try
            {
                flow.Resume();
                TrackingDiagramOverride.InsertPlantUml("note across: from a fetch");
                done.SetResult();
            }
            catch (Exception e)
            {
                done.SetException(e);
            }
        }, null);
        await done.Task;

        Assert.Contains(RequestResponseLogger.RequestAndResponseLogs, l => l.TestId == id && l.PlantUml?.Contains("from a fetch", StringComparison.Ordinal) == true);
    });

    /// <summary>The other frameworks' tests cannot be run from here; each reads its framework in one place.</summary>
    [Fact]
    public void Every_adapters_override_asks_its_framework_by_CallersFlow()
    {
        var src = Path.Combine(BuiltTool.RepoRoot, "src");
        var lookups = Directory.EnumerateFiles(src, "TrackingDiagramOverride.cs", SearchOption.AllDirectories)
            .Where(f => !Regex.IsMatch(f, @"[\\/](bin|obj)[\\/]"))
            .Where(f => Path.GetFileName(Path.GetDirectoryName(f)) != "Kronikol") // the core's is told the test's id
            .ToDictionary(f => Path.GetFileName(Path.GetDirectoryName(f)!), f => Regex.Match(File.ReadAllText(f), @"static string\?? GetTestId\(\).*", RegexOptions.Singleline).Value);

        Assert.Equal(["Kronikol.BDDfy.xUnit3", "Kronikol.LightBDD.Core", "Kronikol.MSTest", "Kronikol.NUnit4", "Kronikol.ReqNRoll.Core", "Kronikol.TUnit", "Kronikol.xUnit2", "Kronikol.xUnit3"],
            lookups.Keys.Order(StringComparer.Ordinal));
        Assert.All(lookups, l => Assert.Contains("CallersFlow.Ask(", l.Value, StringComparison.Ordinal));
    }
}
