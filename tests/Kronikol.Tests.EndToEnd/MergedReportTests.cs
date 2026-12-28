using Microsoft.Playwright;

namespace Kronikol.Tests.EndToEnd;

/// <summary>
/// End-to-end tests for the combined report produced by `kronikol merge` (merging several mergeable
/// TestRunReport.json files from parallel runners into one TestRunReport.html).
/// </summary>
[Collection(PlaywrightCollections.Diagrams)]
public class MergedReportTests : PlaywrightTestBase
{
    public MergedReportTests(PlaywrightFixture fixture) : base(fixture) { }

    [Fact]
    public async Task Merged_report_shows_features_from_all_runners()
    {
        await Page.GotoReportAsync(GenerateMergedReport("MergedFeatures.html"));
        await Page.Locator("details.feature").First.WaitForAsync(new() { Timeout = 10000 });

        var bodyText = await Page.Locator("body").TextContentAsync();
        Assert.Contains("Order Feature", bodyText!);
        Assert.Contains("Payment Feature", bodyText!);
        Assert.Contains("Create order successfully", bodyText!);
        Assert.Contains("Process payment", bodyText!);
    }

    [Fact]
    public async Task Merged_report_counts_scenarios_across_runners()
    {
        await Page.GotoReportAsync(GenerateMergedReport("MergedCounts.html"));
        await Page.Locator("details.feature").First.WaitForAsync(new() { Timeout = 10000 });

        // Two features rendered (one per runner).
        Assert.Equal(2, await Page.Locator("details.feature").CountAsync());
        // Three scenarios total (2 from runner 1 + 1 from runner 2).
        Assert.Equal(3, await Page.Locator("details.scenario").CountAsync());
    }

    [Fact]
    public async Task Merged_report_renders_combined_component_diagram()
    {
        await Page.GotoReportAsync(GenerateMergedReport("MergedComponent.html"));

        await OpenReportTabAsync("components"); // 5.0.0: a tab of the report bar (plans/OPTION_C_PLAN.md S3)

        var svg = Page.Locator("#component-diagram [data-diagram-type='plantuml'] svg");
        await svg.WaitForAsync(new() { State = WaitForSelectorState.Visible, Timeout = 30000 });

        // The merged component diagram contains services contributed by both runners.
        var svgText = await svg.TextContentAsync();
        Assert.Contains("OrderService", svgText!);
        Assert.Contains("PaymentService", svgText!);
    }

    [Fact]
    public async Task Merged_report_preserves_step_parameter_table()
    {
        await Page.GotoReportAsync(GenerateMergedReport("MergedStepDetail.html"));
        await Page.Locator("details.feature").First.WaitForAsync(new() { Timeout = 10000 });

        await ExpandAllFeaturesAsync();
        await ExpandAllScenariosAsync();

        // The inline table-ref toggle and its backing parameter table survived the merge round-trip.
        var toggleBtn = Page.Locator("button.step-table-ref").First;
        await toggleBtn.WaitForAsync(new() { State = WaitForSelectorState.Visible, Timeout = 5000 });
        Assert.Contains("recipe", await toggleBtn.InnerTextAsync());

        var table = Page.Locator(".step-param-table[data-param='recipe']").First;
        await Expect(table).ToBeVisibleAsync();
        Assert.Contains("Plain Flour", await table.InnerTextAsync());
    }

    /// <summary>What its options say of a merged report is there to see (plans/MERGE_AS_ONE_RUN_PLAN.md T9): a merge took them and drew none of these.</summary>
    [Fact]
    public async Task Merged_report_shows_the_logo_the_css_and_the_step_numbers_it_is_given()
    {
        await Page.GotoReportAsync(GenerateMergedReport("MergedLook.html", new ReportConfigurationOptions
        {
            CustomLogoHtml = "<b id=\"shop-logo\">SHOP</b>",
            CustomCss = "#shop-logo { color: rgb(1, 2, 3); }",
            TestRunReportShowStepNumbers = true
        }));

        var logo = Page.Locator(".custom-logo #shop-logo");
        await Expect(logo).ToBeVisibleAsync();
        await Expect(logo).ToHaveCSSAsync("color", "rgb(1, 2, 3)");

        await ExpandAllFeaturesAsync();
        await ExpandAllScenariosAsync();
        var numbers = Page.Locator("details.scenario").Filter(new() { HasText = "Create order successfully" }).First.Locator(".step-number");
        await Expect(numbers.First).ToBeVisibleAsync();
        Assert.Equal(["1.", "2."], (await numbers.AllInnerTextsAsync()).Select(number => number.Trim()));
    }

    /// <summary>
    /// What a merge writes beside its report opens on its own (plans/MERGE_AS_ONE_RUN_PLAN.md T38): the specifications of both runners with their
    /// diagrams, and the component diagram's page.
    /// </summary>
    [Fact]
    public async Task Merged_specifications_and_component_diagram_open_and_draw()
    {
        var folder = GenerateMergedRunOutputs("MergedOutputs");

        await Page.GotoReportAsync(new Uri(Path.Combine(folder, "Specifications.html")).AbsoluteUri);
        await Page.Locator("details.feature").First.WaitForAsync(new() { Timeout = 10000 });
        Assert.Equal(3, await Page.Locator("details.scenario").CountAsync());
        var bodyText = await Page.Locator("body").TextContentAsync();
        Assert.Contains("Create order successfully", bodyText!);
        Assert.Contains("Process payment", bodyText!);
        await ExpandFirstScenarioWithDiagram();
        await Expect((await WaitForDiagramSvg()).First).ToBeVisibleAsync();

        await Page.GotoAsync(new Uri(Path.Combine(folder, "ComponentDiagram.html")).AbsoluteUri);
        var diagram = Page.Locator("#comp-diagram svg").First;
        await diagram.WaitForAsync(new() { State = WaitForSelectorState.Visible, Timeout = 30000 });
        var svgText = await diagram.TextContentAsync();
        Assert.Contains("OrderService", svgText!);
        Assert.Contains("PaymentService", svgText!);
    }

    [Fact]
    public async Task Merged_report_sequence_diagram_renders()
    {
        await Page.GotoReportAsync(GenerateMergedReport("MergedSeq.html"));
        await Page.Locator("details.feature").First.WaitForAsync(new() { Timeout = 10000 });
        await ExpandFirstScenarioWithDiagram();

        var svg = (await WaitForDiagramSvg()).First;
        var svgHtml = await svg.EvaluateAsync<string>("el => el.outerHTML");
        Assert.Contains("svg", svgHtml);
        Assert.True(svgHtml.Length > 100, "Merged report should render a real sequence diagram SVG.");
    }
}
