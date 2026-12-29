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

    /// <summary>A merge of two test projects (plans/MERGE_AS_ONE_RUN_PLAN.md T43): the whole diagram, and under it each project's own, which its link leads to.</summary>
    [Fact]
    public async Task Merged_component_diagram_draws_the_whole_and_each_suite()
    {
        var folder = GenerateMergedRunOutputs("MergedSuites", "Orders.Tests", "Payments.Tests");

        await Page.GotoAsync(new Uri(Path.Combine(folder, "ComponentDiagram.html")).AbsoluteUri);

        Assert.Equal(["Orders.Tests", "Payments.Tests"], await Page.Locator("h2").AllInnerTextsAsync());
        await Draws("#comp-diagram", ["OrderService", "PaymentService"], []);
        await Page.Locator(".suites a").Filter(new() { HasText = "Payments.Tests" }).ClickAsync();
        await Draws("#comp-diagram-2", ["PaymentService"], ["OrderService"]);
        await Expect(Page.Locator("h2").Nth(1)).ToBeInViewportAsync();
        await Page.Locator(".suites a").Filter(new() { HasText = "Orders.Tests" }).ClickAsync();
        await Draws("#comp-diagram-1", ["OrderService", "Database"], ["PaymentService"]);

        async Task Draws(string diagram, string[] with, string[] without)
        {
            // Drawn when it comes into view, as the report's diagrams are.
            await Page.Locator(diagram).ScrollIntoViewIfNeededAsync();
            var svg = Page.Locator(diagram + " svg").First;
            await svg.WaitForAsync(new() { State = WaitForSelectorState.Visible, Timeout = 30000 });
            var text = await svg.TextContentAsync();
            Assert.All(with, service => Assert.Contains(service, text!));
            Assert.All(without, service => Assert.DoesNotContain(service, text!));
        }
    }

    /// <summary>
    /// A suite's link leads to its diagram, and so does an address that names one. The page draws a diagram as it comes near the window, so those above the
    /// heading are drawn after the jump and each pushed it further down: the link of the last of ten suites left the reader at the eighth. Of forty suites most
    /// are not drawn yet when an address opens the page, and there the browser moves it too: by its own scroll anchoring, and at a reload to the place the reader
    /// had, in a page of other heights by then.
    /// </summary>
    [Theory]
    [InlineData("link", 12)]
    [InlineData("link", 7)]
    [InlineData("address", 40)]
    [InlineData("address", 7)]
    [InlineData("reload", 27)]
    public async Task A_suite_stays_where_its_link_or_its_address_brought_the_reader(string by, int suite)
    {
        await LandOnASuiteAsync($"SuiteLanding_{by}_{suite}", by, suite);

        var at = await HeadingAsync(suite);
        // At the top of the window, or as near to it as the page's end allows: the last suite's diagram is lower than a window.
        Assert.True(Math.Abs(at.Top) <= 2 || (at.AtTheEnd && at.Top > 0 && at.Top < at.Window), $"the heading of suite {suite} is {at.Top} px down a window of {at.Window}, and the page's end is {(at.AtTheEnd ? "" : "not ")}reached");
        await Expect(Page.Locator($"#comp-diagram-{suite} svg").First).ToBeInViewportAsync();
    }

    /// <summary>The heading is held until the reader moves, and no longer: what is drawn above them after that leaves them where they went.</summary>
    [Theory]
    [InlineData("wheel")]
    [InlineData("key")]
    [InlineData("scroll")]
    [InlineData("back")]
    public async Task A_reader_who_moves_on_from_a_suite_is_not_brought_back(string how)
    {
        await LandOnASuiteAsync($"SuiteLanding_{how}", how == "back" ? "link" : "address", 7);
        var landed = await Page.EvaluateAsync<double>("window.scrollY");

        if (how == "wheel")
            await Page.Mouse.WheelAsync(0, -300);
        else if (how == "key")
            for (var press = 0; press < 6; press++)
                await Page.Keyboard.PressAsync("ArrowUp");
        else if (how == "back")
            await Page.GoBackAsync();
        else // a scroll bar's, or a find in the page's: no press comes before it
            await Page.EvaluateAsync("window.scrollBy(0, -300)");
        await Page.WaitForFunctionAsync("landed => Math.abs(window.scrollY - landed) > 100", landed, new() { PollingInterval = 200, Timeout = 10000 });
        await StillAsync();
        var before = await HeadingAsync(7);
        await Page.EvaluateAsync("() => { const above = document.createElement('div'); above.style.height = '400px'; document.querySelector('.suites').after(above); }");
        await StillAsync();

        var after = await HeadingAsync(7);
        Assert.True(before.Top > 100, $"the reader moved, and the heading is {before.Top} px down");
        // Back leads to the top of the page, where what grows is in the window. Anywhere else it is above the window, and the reader sees nothing move.
        if (how == "back")
            Assert.True(before.Scrolled <= 2 && after.Scrolled <= 2, $"Back led {before.Scrolled} px down the page, and the reader was {after.Scrolled} px down after something grew");
        else
            Assert.True(Math.Abs(after.Top - before.Top) <= 2, $"the heading stood {before.Top} px down where the reader had gone, and {after.Top} after something grew above it");
    }

    /// <summary>Let go at the press itself: a diagram drawn between it and the scroll it makes would take the reader back, and end the scroll.</summary>
    [Theory]
    [InlineData("new WheelEvent('wheel')")]
    [InlineData("new Event('touchmove')")]
    [InlineData("new KeyboardEvent('keydown')")]
    public async Task The_readers_first_press_lets_the_heading_go(string press)
    {
        await LandOnASuiteAsync($"SuiteLanding_{press.Split('\'')[1]}", "address", 7);

        // With no scroll anchoring of the browser's, which would hide whether the page still holds the heading.
        await Page.EvaluateAsync("press => { window.dispatchEvent(eval(press)); document.documentElement.style.overflowAnchor = 'none'; const above = document.createElement('div'); above.style.height = '400px'; document.querySelector('.suites').after(above); }", press);
        await StillAsync();

        // Pushed down by what grew, and by whatever is drawn now that it comes into the window. Held, it would stand at the top.
        var top = (await HeadingAsync(7)).Top;
        Assert.True(top >= 400, $"the heading is {top} px down");
        // Nothing is held any more, so the next press is none of the page's business: a zoom by the wheel keeps the anchoring off for as long as it lasts.
        Assert.Equal("none", await Page.EvaluateAsync<string>("press => { window.dispatchEvent(eval(press)); return document.documentElement.style.overflowAnchor; }", press));
    }

    private async Task LandOnASuiteAsync(string folder, string by, int suite)
    {
        var page = GenerateComponentDiagramOfSuites(folder, suite > 12 ? 40 : 12);
        // A laptop's window: in a higher one the last suites are all drawn at once, and nothing moves the heading for long.
        await Page.SetViewportSizeAsync(1280, 720);
        await Page.GotoAsync(by == "link" ? page : $"{page}#{Uri.EscapeDataString($"suite-Project{suite:00}.Prüfung.Tests")}");
        await Page.Locator(".plantuml-browser svg").First.WaitForAsync(new() { State = WaitForSelectorState.Attached, Timeout = 30000 });
        if (by == "link")
            await Page.Locator(".suites a").Nth(suite - 1).ClickAsync();
        await StillAsync();
        if (by != "reload")
            return;
        await Page.Mouse.WheelAsync(0, -700);
        await StillAsync();
        await Page.ReloadAsync();
        await StillAsync();
    }

    /// <summary>Until every diagram near the window is drawn and the page has been one height for a second.</summary>
    private Task StillAsync() => Page.WaitForFunctionAsync("""
        () => {
            const near = [...document.querySelectorAll('.plantuml-browser')].filter(d => { const r = d.getBoundingClientRect(); return r.bottom > -200 && r.top < innerHeight + 200; });
            const now = document.documentElement.scrollHeight + ' ' + window.scrollY, was = window.kronikolTestStill || {};
            window.kronikolTestStill = { now, times: was.now === now && near.every(d => d.querySelector('svg')) ? was.times + 1 : 0 };
            return window.kronikolTestStill.times >= 5;
        }
        """, null, new() { PollingInterval = 200, Timeout = 30000 });

    private sealed record Heading(double Top, double Window, bool AtTheEnd, double Scrolled);

    private async Task<Heading> HeadingAsync(int suite)
    {
        var at = await Page.EvaluateAsync<double[]>("n => [document.querySelectorAll('h2')[n - 1].getBoundingClientRect().top, innerHeight, document.documentElement.scrollHeight - innerHeight - window.scrollY, window.scrollY]", suite);
        return new Heading(at[0], at[1], at[2] <= 2, at[3]);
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
