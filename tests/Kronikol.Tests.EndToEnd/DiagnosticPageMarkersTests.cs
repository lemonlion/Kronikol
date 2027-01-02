using System.Net;
using Kronikol.Reports;
using Kronikol.Tracking;

namespace Kronikol.Tests.EndToEnd;

/// <summary>
/// What a person reads of a run's calls on its <c>DiagnosticReport.html</c> (#137, plans/MARKERS_IN_THE_LOG_PLAN.md). A step's bar, an
/// assertion's note and the Setup/Action boundary are logged beside the calls: they were painted as the entries of a service with no name,
/// often the largest, and a test that made no call was listed by its id, and listed again by name as one with no entries.
/// </summary>
[Collection(PlaywrightCollections.Reports)]
public class DiagnosticPageMarkersTests(PlaywrightFixture fixture) : PlaywrightTestBase(fixture)
{
    [Fact]
    public async Task A_runs_page_paints_its_services_and_tests_by_name_and_says_what_it_did_not_count()
    {
        await Page.GotoReportAsync(APageOfARun());

        // Every painted cell, so a service or a test without a name would be an empty one.
        Assert.Equal(["Orders | 4"], await PaintedRows("Entries per Service"));
        Assert.Equal(["An order is placed | 4"], await PaintedRows("Entries per Test (top 50)", leaveOut: 1));
        await Expect(Page.GetByText("4 total log entries across 1 distinct test ID(s).")).ToBeVisibleAsync();
        await Expect(Page.GetByText("Not counted: 9 diagram markers (6 step bars, 2 Setup/Action boundaries, 1 assertion note). They are logged to draw the diagrams and are not calls."))
            .ToBeVisibleAsync();

        var withNone = Page.Locator("h3", new() { HasTextString = "1 Scenario(s) with No Log Entries" }).Locator("xpath=following-sibling::ul[1]/li");
        Assert.Equal(["The menu is read"], await withNone.AllInnerTextsAsync());
    }

    /// <summary>The rows of the table under <paramref name="heading"/> as they are painted, but for the column <paramref name="leaveOut"/>: a test's id, which is another in each run.</summary>
    private async Task<string[]> PaintedRows(string heading, int? leaveOut = null)
    {
        var rows = Page.Locator("h3", new() { HasTextString = heading }).Locator("xpath=following-sibling::table[1]//tr[td]");
        var painted = new List<string>();
        foreach (var row in await rows.AllAsync())
            painted.Add(string.Join(" | ", (await row.Locator("td").AllInnerTextsAsync()).Where((_, column) => column != leaveOut)));
        return [.. painted];
    }

    /// <summary>A run of two tests of three steps each, written with the page on. One of them makes two calls and checks the answer.</summary>
    private string APageOfARun()
    {
        var folder = Path.Combine(TempDir, "run");
        var scenarios = new List<Scenario>();
        lock (ReportTestHelper.WholePipeline)
        {
            using var ownLog = RequestResponseLogger.IsolateForTests();
            DefaultDiagramsFetcher.Reset();
            foreach (var (name, calls) in new[] { ("An order is placed", true), ("The menu is read", false) })
            {
                var id = Guid.NewGuid().ToString();
                using (TestIdentityScope.Begin(name, id))
                {
                    foreach (var (keyword, text) in new[] { ("Given", "a basket"), ("When", "it is paid"), ("Then", "it ships") })
                    {
                        StepCollector.StartStep(id, keyword, text, null, null);
                        if (calls && keyword != "Then")
                            RequestResponseLogger.LogPair(name, id, HttpMethod.Post, new Uri("http://orders/api"), "Orders", "Test", "{}", "{}", HttpStatusCode.OK);
                        if (calls && keyword == "Then")
                            Track.That(() => { }, "total.Should().Be(3)");
                        StepCollector.CompleteStep(id, passed: true);
                    }
                }
                scenarios.Add(new Scenario { Id = id, DisplayName = name, Steps = StepCollector.GetSteps(id), Result = ExecutionResult.Passed });
            }

            ReportGenerator.CreateStandardReportsWithDiagrams([new Feature { DisplayName = "Orders", Scenarios = [.. scenarios] }], DateTime.UtcNow.AddSeconds(-5), DateTime.UtcNow,
                new ReportConfigurationOptions { ReportsFolderPath = folder, DiagnosticMode = true });
            DefaultDiagramsFetcher.Reset();
        }

        return new Uri(Path.Combine(folder, "DiagnosticReport.html")).AbsoluteUri;
    }
}
