using Microsoft.Playwright;
using Kronikol.Reports;

namespace Kronikol.Tests.EndToEnd;

[Collection(PlaywrightCollections.Scenarios)]
public class JumpToFailureTests : PlaywrightTestBase
{
    public JumpToFailureTests(PlaywrightFixture fixture) : base(fixture) { }

    [Fact]
    public async Task Jump_to_failure_scrolls_scenario_title_into_view()
    {
        await Page.GotoReportAsync(GenerateReport("JumpToFailureScroll.html"));

        var jumpBtn = Page.Locator("button.jump-to-failure");
        await jumpBtn.WaitForAsync(new() { State = WaitForSelectorState.Visible, Timeout = 5000 });
        await jumpBtn.ClickAsync();

        // Wait for smooth scroll to settle
        await Page.WaitForTimeoutAsync(1000);

        var failedSummary = Page.Locator("details.scenario[data-status='Failed'] > summary");
        var isInViewport = await failedSummary.EvaluateAsync<bool>("""
            el => {
                var rect = el.getBoundingClientRect();
                return rect.top >= 0 && rect.top < window.innerHeight;
            }
        """);

        Assert.True(isInViewport, "Failed scenario summary should be visible in viewport after jump-to-failure");
    }

    [Fact]
    public async Task Jump_to_failure_reaches_a_failure_far_down_a_long_report()
    {
        // The report above has two features, so every feature between the button and the failure had
        // been drawn. In a long report most have not: each counts as its 500 px content-visibility
        // placeholder, a smooth scroll aimed across them ends past the failure, at the bottom of the page
        // (StableIdDeepLinkTests has the same fault for a #sid- link).
        await Page.GotoReportAsync(GenerateLongReport("JumpToFailureFarDown.html", "Scenario 30.2"));

        await Page.Locator("button.jump-to-failure").ClickAsync();
        await WaitForScrollToSettleAsync();

        Assert.True(await SummaryIsOnScreenAsync("details.scenario[data-status='Failed']"),
            "The failure's title should be on screen once the page has stopped scrolling");
    }

    // Four failures, the first and the third slow and the others quick, with a test beside each that passes, each feature longer than the one before.
    private async Task OpenFailuresAsync(string fileName, string hash = "")
    {
        static Scenario Of(string id, string name, bool failed, string tag) => new() { Id = id, DisplayName = name, Tags = [tag], Duration = TimeSpan.FromMilliseconds(10 * (id[1] - '0')), Result = failed ? ExecutionResult.Failed : ExecutionResult.Passed, ErrorMessage = failed ? $"No {name}" : null };
        var features = Enumerable.Range(1, 4).Select(n => new Feature { DisplayName = $"Feature {n}", Scenarios = [Of($"p{n}", $"Passes {n}", false, "steady"), Of($"f{n}", $"Fails {n}", true, n % 2 == 1 ? "slow" : "quick")] }).ToArray();
        var path = ReportGenerator.GenerateHtmlReport([], features, DateTime.UtcNow, DateTime.UtcNow, null, Path.Combine(TempDir, fileName), "Failures", true,
            diagramFormat: DiagramFormat.PlantUml, plantUmlRendering: PlantUmlRendering.BrowserJs, suite: "");
        await Page.GotoReportAsync(new Uri(path).AbsoluteUri + hash);
        await Button.WaitForAsync();
    }

    private ILocator Button => Page.Locator("button.jump-to-failure");
    private ILocator Counter => Page.Locator("#failure-counter");
    private Task TagAsync(string tag) => Page.EvaluateAsync("tag => document.querySelector(`.tag-toggle[data-tag='${tag}']`).click()", tag);

    /// <summary>A press goes on from the failure last shown to the one after it in the page, also where a filter has hidden that one since.</summary>
    [Fact]
    public async Task A_press_goes_on_from_a_failure_the_filters_hide()
    {
        await OpenFailuresAsync("JumpToFailureHidden.html");
        await Button.ClickAsync();
        await Button.ClickAsync();
        await Expect(Counter).ToHaveTextAsync("(2/4)");

        await TagAsync("slow");
        await Expect(Counter).ToHaveTextAsync("(0/2)");
        await Button.ClickAsync();
        await Expect(Counter).ToHaveTextAsync("(2/2)");

        await TagAsync("slow");
        await Expect(Counter).ToHaveTextAsync("(3/4)");
        await Button.ClickAsync();
        await Expect(Counter).ToHaveTextAsync("(4/4)");
        await Button.ClickAsync();
        await Expect(Counter).ToHaveTextAsync("(1/4)");

        // A link to a test that passed is no failure: the count stays, and goes on from there.
        var passed = ScenarioStableId.For("", new Feature { DisplayName = "Feature 3" }, new Scenario { Id = "p3", DisplayName = "Passes 3" });
        await Page.EvaluateAsync("id => { location.hash = 'sid-' + id; }", passed);
        await Expect(Page.Locator($"[data-stable-id='{passed}']")).ToHaveAttributeAsync("open", "");
        await Expect(Counter).ToHaveTextAsync("(1/4)");
        await Button.ClickAsync();
        await Expect(Counter).ToHaveTextAsync("(2/4)");
    }

    /// <summary>A press goes by the order the features are sorted in, and so does the count, from the sort on.</summary>
    [Fact]
    public async Task The_count_is_by_the_order_the_features_are_sorted_in()
    {
        await OpenFailuresAsync("JumpToFailureSorted.html");
        await Button.ClickAsync();
        await Button.ClickAsync();
        await Expect(Counter).ToHaveTextAsync("(2/4)");
        // (a press counts once more as it ends, which is not what is asked here)
        await Page.WaitForFunctionAsync("() => document.documentElement.getAttribute('data-kron-nav') === '3'", null, new() { PollingInterval = 200 });

        await Page.Locator("#features-sort").SelectOptionAsync("duration");

        await Expect(Counter).ToHaveTextAsync("(3/4)");
        await Button.ClickAsync();
        await Expect(Counter).ToHaveTextAsync("(4/4)");
        await Expect(Page.Locator("details.scenario", new() { HasTextString = "Fails 1" })).ToHaveAttributeAsync("open", "");
    }

    /// <summary>A link to a failure that a filter hides, and the way it offers to show it: the count is at that failure.</summary>
    [Fact]
    public async Task A_failure_shown_by_clearing_the_filters_is_where_the_count_goes_on_from()
    {
        var third = ScenarioStableId.For("", new Feature { DisplayName = "Feature 3" }, new Scenario { Id = "f3", DisplayName = "Fails 3" });
        await OpenFailuresAsync("JumpToFailureLinked.html", $"#sid-{third}&tags=quick");
        await Expect(Counter).ToHaveTextAsync("(0/2)");

        await Page.Locator(".filtered-out-note button").First.ClickAsync();
        await Expect(Counter).ToHaveTextAsync("(3/4)");
        await Button.ClickAsync();
        await Expect(Counter).ToHaveTextAsync("(4/4)");
    }

    /// <summary>Where the filters show no failure the button says so, does nothing, and keeps the focus of who works with the keyboard.</summary>
    [Fact]
    public async Task With_no_failure_on_show_the_button_says_so()
    {
        await OpenFailuresAsync("JumpToFailureNone.html");
        await Button.FocusAsync();

        await TagAsync("steady");

        await Expect(Counter).ToHaveTextAsync("(0/0)");
        await Expect(Button).ToHaveAttributeAsync("title", "The filters show no failed scenario");
        await Expect(Button).ToHaveAttributeAsync("aria-disabled", "true");
        await Expect(Button).ToBeFocusedAsync();
        await Page.Keyboard.PressAsync("Enter");
        await Expect(Counter).ToHaveTextAsync("(0/0)");
        // Nor does it look like one to press.
        var colour = await Button.EvaluateAsync<string>("b => getComputedStyle(b).backgroundColor");
        await Button.HoverAsync();
        Assert.Equal(colour, await Button.EvaluateAsync<string>("b => getComputedStyle(b).backgroundColor"));

        await TagAsync("steady");
        await Expect(Button).ToHaveAttributeAsync("title", "Go to the next failed scenario; the count says which one of how many");
        await Page.Keyboard.PressAsync("Enter");
        await Expect(Counter).ToHaveTextAsync("(1/4)");
    }

    /// <summary>
    /// A data-driven test is one failure to go to, whatever the number of its rows that failed, and from any tab a press shows the first of them, in
    /// the table on show where its rows stand in two.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_data_driven_test_is_one_failure_and_its_first_failed_row_is_shown_from_any_tab(bool twoTables)
    {
        await OpenRowsAsync("JumpToFailureRows.html", twoTables, Row("amount", false), Row("iban", true), Row("qty", true));
        await Expect(Counter).ToHaveTextAsync("(0/1)");
        await Expect(Page.Locator("table.param-test-table")).ToHaveCountAsync(twoTables ? 2 : 1);

        await OpenReportTabAsync("timeline");
        await Button.ClickAsync();

        await Expect(Counter).ToHaveTextAsync("(1/1)");
        await Expect(Page.Locator(".report-tab[data-tab='features']")).ToHaveAttributeAsync("aria-selected", "true");
        await Expect(Page.Locator("tr.row-active", new() { HasTextString = "iban" }).First).ToBeVisibleAsync();
    }

    /// <summary>In a long table the row that failed can stand far below the card's title, with nothing but passed rows on the screen: a press and the row's own link show the row.</summary>
    [Fact]
    public async Task A_failed_row_far_down_a_long_table_is_on_the_screen()
    {
        await OpenRowsAsync("JumpToFailureLongTable.html", false, [.. Enumerable.Range(1, 60).Select(n => Row($"v{n:00}", n == 46))]);

        await Button.ClickAsync();

        await Expect(Page.Locator("tr.row-active", new() { HasTextString = "v46" })).ToBeInViewportAsync();
        var linked = await Context.NewPageAsync();
        await linked.GotoReportAsync(Page.Url);
        await Expect(linked.Locator("tr.row-active", new() { HasTextString = "v46" })).ToBeInViewportAsync();
    }

    private static Scenario Row(string value, bool failed) => new()
    {
        Id = value, DisplayName = $"Rejects input [field: {value}]", OutlineId = "Rejects input", ExampleValues = new Dictionary<string, string> { ["field"] = value },
        Duration = TimeSpan.FromMilliseconds(10), Result = failed ? ExecutionResult.Failed : ExecutionResult.Passed, ErrorMessage = failed ? "No" : null
    };

    private async Task OpenRowsAsync(string fileName, bool twoTables, params Scenario[] rows)
    {
        if (twoTables)
            foreach (var row in rows)
                row.ExampleFlatValues = row.ExampleValues;
        var path = ReportGenerator.GenerateHtmlReport([], [new Feature { DisplayName = "Validation", Scenarios = rows }], DateTime.UtcNow, DateTime.UtcNow, null,
            Path.Combine(TempDir, fileName), "Rows", true, diagramFormat: DiagramFormat.PlantUml, plantUmlRendering: PlantUmlRendering.BrowserJs,
            toggleDefaults: ResolvedToggleDefaults.BuiltIn with { ParameterTableView = ParameterTableView.Grouped }, suite: "");
        await Page.GotoReportAsync(new Uri(path).AbsoluteUri);
    }

    /// <summary>A scenario that is no test, as a stack's start-up is none, is no failure of the run's: it is not counted, and no press goes to it.</summary>
    [Fact]
    public async Task What_is_no_test_is_no_failure_to_go_to()
    {
        var path = ReportGenerator.GenerateHtmlReport([], [new Feature { DisplayName = "Stack", Scenarios = [
                new Scenario { Id = "up", DisplayName = "Start-up", Result = ExecutionResult.Failed, NotATest = true, ErrorMessage = "Port taken" },
                Row("folds", true) with { NotATest = true }, Row("seeds", true) with { NotATest = true },
                new Scenario { Id = "t1", DisplayName = "Takes an order", Tags = ["orders"], Duration = TimeSpan.FromMilliseconds(10), Result = ExecutionResult.Failed, ErrorMessage = "No" }] }],
            DateTime.UtcNow, DateTime.UtcNow, null, Path.Combine(TempDir, "JumpToFailureNoTest.html"), "Start-up", true, diagramFormat: DiagramFormat.PlantUml, plantUmlRendering: PlantUmlRendering.BrowserJs, suite: "");
        await Page.GotoReportAsync(new Uri(path).AbsoluteUri);
        await Expect(Counter).ToHaveTextAsync("(0/1)");

        await Button.ClickAsync();
        await Expect(Counter).ToHaveTextAsync("(1/1)");
        await Expect(Page.Locator("details.scenario[open]")).ToHaveCountAsync(1);
        await Expect(Page.Locator("details.scenario[open] > summary")).ToContainTextAsync("Takes an order");
    }

    /// <summary>A report can start with its rules closed, and a failure in one was opened where nobody saw it.</summary>
    [Fact]
    public async Task A_failure_in_a_closed_rule_is_shown()
    {
        var path = ReportGenerator.GenerateHtmlReport([], [new Feature { DisplayName = "Orders", Scenarios = [new Scenario { Id = "t1", DisplayName = "Takes an order", Rule = "An order is taken once", Duration = TimeSpan.FromMilliseconds(10), Result = ExecutionResult.Failed, ErrorMessage = "No" }] }],
            DateTime.UtcNow, DateTime.UtcNow, null, Path.Combine(TempDir, "JumpToFailureRule.html"), "Rules", true, diagramFormat: DiagramFormat.PlantUml, plantUmlRendering: PlantUmlRendering.BrowserJs,
            toggleDefaults: ResolvedToggleDefaults.BuiltIn with { RulesOpen = false }, suite: "");
        await Page.GotoReportAsync(new Uri(path).AbsoluteUri);

        await Button.ClickAsync();

        await Expect(Counter).ToHaveTextAsync("(1/1)");
        await Expect(Page.Locator("details.scenario > summary")).ToBeInViewportAsync();
    }

    [Fact]
    public async Task Jump_to_failure_counter_updates()
    {
        await Page.GotoReportAsync(GenerateReport("JumpToFailureCounter.html"));

        var jumpBtn = Page.Locator("button.jump-to-failure");
        await jumpBtn.WaitForAsync(new() { State = WaitForSelectorState.Visible, Timeout = 5000 });

        var counter = Page.Locator("#failure-counter");
        var text = await counter.TextContentAsync();
        Assert.Contains("0/", text!);

        // Use JS dispatch because Playwright click may be intercepted by fixed-position overlay
        await Page.EvaluateAsync("() => document.querySelector('button.jump-to-failure').click()");

        // Wait for the counter to update (the click handler updates textContent)
        await Page.WaitForFunctionAsync("""
            () => {
                var c = document.getElementById('failure-counter');
                return c && c.textContent.includes('1/');
            }
        """, null, new() { Timeout = 5000, PollingInterval = 200 });

        text = await counter.TextContentAsync();
        Assert.Contains("1/", text!);
    }

    [Fact]
    public async Task Jump_to_failure_opens_feature_and_scenario()
    {
        await Page.GotoReportAsync(GenerateReport("JumpToFailureOpens.html"));

        var jumpBtn = Page.Locator("button.jump-to-failure");
        await jumpBtn.WaitForAsync(new() { State = WaitForSelectorState.Visible, Timeout = 5000 });

        // Use JS dispatch because Playwright click may be intercepted by fixed-position overlay
        await Page.EvaluateAsync("() => document.querySelector('button.jump-to-failure').click()");

        // Wait for the scenario to open
        await Page.WaitForFunctionAsync("""
            () => {
                var s = document.querySelector('details.scenario[data-status="Failed"]');
                return s && s.hasAttribute('open');
            }
        """, null, new() { Timeout = 5000, PollingInterval = 200 });

        var scenario = Page.Locator("details.scenario[data-status='Failed']");
        Assert.True(await scenario.GetAttributeAsync("open") is not null, "Failed scenario should be open");

        var feature = Page.Locator("details.feature:has(details.scenario[data-status='Failed'])");
        Assert.True(await feature.GetAttributeAsync("open") is not null, "Parent feature should be open");
    }
}
