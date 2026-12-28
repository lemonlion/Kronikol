using Kronikol.Ingestion;
using Kronikol.Reports;
using Microsoft.Playwright;

namespace Kronikol.Tests.EndToEnd;

/// <summary>
/// <c>plans/INGEST_STEP_TREE_PLAN.md</c> 8.3 (#240): the report page of an ingested run lists a grandchild under its child,
/// three levels deep, and marks a failing grandchild at its own depth, read from the page as drawn. Ingest kept one pointer,
/// the last top-level step, so a grandchild was listed beside its parent's other children. The input is probe J's shape: a
/// grandchild fails, and the producer marks its ancestors failed too, as Playwright does.
/// </summary>
[Collection(PlaywrightCollections.Reports)]
public class IngestedStepTreeTests(PlaywrightFixture fixture) : PlaywrightTestBase(fixture)
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 8, 10, 0, 0, TimeSpan.Zero);
    private const string Collapsible = "contains(concat(' ', @class, ' '), ' step-collapsible ')";
    private const string StepText = "span[contains(concat(' ', @class, ' '), ' step-text ')]";

    // A composite step by its own text, anywhere below the given path.
    private static string Composite(string text, string within = "") => $"{within}//details[{Collapsible}][summary/{StepText}[normalize-space(.)='{text}']]";

    [Fact]
    public async Task A_grandchild_is_listed_under_its_child_and_marked_failed_at_its_own_depth()
    {
        await Page.GotoReportAsync(Ingest());
        await Page.EvaluateAsync("() => document.querySelectorAll('details.feature, details.scenario, details.scenario-steps, details.step-collapsible').forEach(d => d.open = true)");

        var child = Composite("The child", Composite("the parent"));
        var grandchild = Page.Locator($"xpath={child}/div[contains(concat(' ', @class, ' '), ' sub-steps ')]/*[.//{StepText}[normalize-space(.)='The grandchild']]").First;
        await grandchild.WaitForAsync(new() { State = WaitForSelectorState.Visible });

        // Three levels: the grandchild's own list is its child's, which is in its parent's.
        Assert.Equal(2, await grandchild.EvaluateAsync<int>("el => { let n = 0; for (let p = el.parentElement; p; p = p.parentElement) if (p.classList.contains('sub-steps')) n++; return n; }"));
        // Its child's list holds it alone, and its parent's holds the child alone: nothing was flattened beside them.
        Assert.Equal(1, await Page.Locator($"xpath={child}/div[contains(concat(' ', @class, ' '), ' sub-steps ')]/*[.//{StepText}]").CountAsync());
        Assert.Equal(1, await Page.Locator($"xpath={Composite("the parent")}/div[contains(concat(' ', @class, ' '), ' sub-steps ')]/*[.//{StepText}]").CountAsync());

        // Failed at its own depth: its own status mark, the one beside its text, and the error under it.
        var status = grandchild.Locator($"xpath=.//span[contains(concat(' ', @class, ' '), ' step-status ')][following-sibling::{StepText}[normalize-space(.)='The grandchild']]").First;
        Assert.True(await status.IsVisibleAsync(), "The grandchild has no status mark of its own.");
        Assert.Contains("failed", (await status.GetAttributeAsync("class"))!.Split(' '));
        var error = Page.GetByText("boom in the grandchild", new() { Exact = true }).First;
        await error.WaitForAsync(new() { State = WaitForSelectorState.Visible });
    }

    /// <summary>Ingests probe J's records into a report of its own; returns the page's address.</summary>
    private string Ingest()
    {
        const string testId = "j-fail";
        InteractionRecord Half(string type, string path, double seconds) => new()
        {
            Type = type, Method = "GET", Uri = "http://svc/" + path, ServiceName = "svc", CallerName = "caller", TestId = testId,
            RequestResponseId = path, Timestamp = T0.AddSeconds(seconds), StatusCode = type == "Response" ? "200" : null,
        };
        TestRunRecord Step(string text, double seconds, double ms, string status, int? level = null, string? keyword = null, string? error = null) => new()
        {
            Event = "step", TestId = testId, Text = text, Keyword = keyword, Level = level, Status = status, Error = error,
            Timestamp = T0.AddSeconds(seconds), DurationMs = ms,
        };
        var options = IngestPipeline.DefaultOptions();
        options.ReportsFolderPath = Path.Combine(TempDir, "IngestedStepTree");
        options.GenerateComponentDiagram = false;
        options.WriteRunSummaryToConsole = false;

        // The whole pipeline memoises its diagrams process-wide, so it runs as every such fixture does: one at a time.
        IngestResult result;
        lock (ReportTestHelper.WholePipeline)
        result = IngestPipeline.Run(new IngestRequest
        {
            ClearExistingLogs = false,
            Interactions =
            [
                Half("Request", "parent-own", 1.5), Half("Response", "parent-own", 1.55),
                Half("Request", "child-own", 2.5), Half("Response", "child-own", 2.55),
                Half("Request", "in-grandchild", 3.5), Half("Response", "in-grandchild", 3.55),
                Half("Request", "child-after", 6), Half("Response", "child-after", 6.05),
            ],
            TestRecords =
            [
                new TestRunRecord { Event = "start", TestId = testId, TestName = "a level-2 step fails", Feature = "nested.spec.ts", Timestamp = T0 },
                Step("the parent", 1, 8000, "failed", keyword: "Given"),
                Step("the child", 2, 6000, "failed", level: 1),
                Step("the grandchild", 3, 2000, "failed", level: 2, error: "boom in the grandchild"),
                Step("the next", 10, 1000, "skipped", keyword: "When"),
                new TestRunRecord { Event = "end", TestId = testId, Status = "failed", Error = "boom in the grandchild", Timestamp = T0.AddSeconds(12) },
            ],
            Options = options,
        });

        Assert.True(result.Generated);
        File.Copy(result.TestRunReportHtml, Path.Combine(OutputDir, "IngestedStepTree.html"), true);
        return new Uri(result.TestRunReportHtml).AbsoluteUri;
    }
}
