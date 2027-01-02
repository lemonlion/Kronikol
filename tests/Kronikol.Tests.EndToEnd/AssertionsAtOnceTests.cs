using Kronikol.PlantUml;
using Kronikol.Reports;
using Kronikol.Tracking;
using Microsoft.Playwright;

namespace Kronikol.Tests.EndToEnd;

/// <summary>
/// Assertions two flows of one test make at the same moment, read on the page (#206). Each is two records in the log, and theirs
/// interleave: the diagram drew the first one's note and ignored the other's, so a failure could be on no page at all.
/// </summary>
[Collection(PlaywrightCollections.Reports)]
public class AssertionsAtOnceTests(PlaywrightFixture fixture) : PlaywrightTestBase(fixture)
{
    [Fact]
    public async Task Every_assertion_made_at_once_is_drawn_and_so_is_a_call_logged_among_them()
    {
        const int passing = 6;
        var id = "assertions-at-once-" + Guid.NewGuid().ToString("N");
        using (TestIdentityScope.Begin("Assertions at once", id))
        {
            for (var i = 0; i < passing; i++)
                Track.AssertionPassed($"order{i}.Should().Be({i})");
            Track.AssertionFailed("total.Should().Be(5)", "Expected total to be 5, but found 4.");
            RequestResponseLogger.LogPair("Assertions at once", id, HttpMethod.Get, new Uri("http://orders/between"), "Orders Api", "Test", statusCode: System.Net.HttpStatusCode.OK);
        }
        var logs = RequestResponseLogger.RequestAndResponseLogs.Where(log => log.TestId == id).ToArray();
        // As the flows write them: every first half, the call, then every second half.
        var atOnce = logs.OrderBy(log => log.IsOverrideStart ? 0 : log.IsOverrideEnd ? 2 : 1).ToArray();
        Assert.Equal(2 * (passing + 1) + 2, atOnce.Length);

        await Page.GotoReportAsync(Generate(id, atOnce));
        await ExpandFirstScenarioWithDiagram();
        var svg = await WaitForDiagramSvg();

        var texts = await svg.Locator("text").AllTextContentsAsync();
        Assert.Equal(passing, texts.Count(t => t.Contains('✓')));
        Assert.Equal(1, texts.Count(t => t.Contains('✗')));
        Assert.Contains(texts, t => t.Contains("/between", StringComparison.Ordinal));
        // Each in its own box of the colour that says how it ended.
        Assert.Equal(passing, await svg.Locator($"polygon[fill='{Track.PassColor.ToUpperInvariant()}']").CountAsync());
        Assert.Equal(1, await svg.Locator($"polygon[fill='{Track.FailColor.ToUpperInvariant()}']").CountAsync());
    }

    private string Generate(string id, RequestResponseLog[] logs)
    {
        var diagrams = PlantUmlCreator.GetPlantUmlImageTagsPerTestId(logs, clientSideSplitting: true)
            .SelectMany(test => test.PlantUmls.Select(p => new DefaultDiagramsFetcher.DiagramAsCode(id, "", p.PlainText))).ToArray();
        Feature[] features =
        [
            new Feature { DisplayName = "Assertions", Scenarios = [new Scenario { Id = id, DisplayName = "Assertions at once", Result = ExecutionResult.Failed }] }
        ];
        const string fileName = "AssertionsAtOnce.html";
        var path = ReportGenerator.GenerateHtmlReport(diagrams, features, DateTime.UtcNow, DateTime.UtcNow, null,
            Path.Combine(TempDir, fileName), "Assertions", true, diagramFormat: DiagramFormat.PlantUml, plantUmlRendering: PlantUmlRendering.BrowserJs);
        File.Copy(path, Path.Combine(OutputDir, fileName), true);
        return new Uri(path).AbsoluteUri;
    }
}
