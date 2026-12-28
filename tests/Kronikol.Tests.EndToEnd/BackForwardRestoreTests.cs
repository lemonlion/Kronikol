using System.Text.RegularExpressions;
using Microsoft.Playwright;
using Kronikol.Reports;
using static Kronikol.DefaultDiagramsFetcher;

namespace Kronikol.Tests.EndToEnd;

/// <summary>
/// Putting the place back (5.2.0, plans/BACK_BUTTON_NAVIGATION_PLAN.md section 7.1, R1 to R14): the position Back lands
/// on in a long report in every engine, a tab opened again where the reader left it, the focus never left in a hidden
/// panel, a return from another page, a report inside a frame and inside an Azure DevOps style <c>&lt;iframe
/// srcdoc&gt;</c>, a page without tabs, the load order, the status line, the write budget WebKit enforces, and the defects
/// found on the way (S5, S6, S9, S11, S21).
/// </summary>
[Collection(PlaywrightCollections.Scenarios)]
public class BackForwardRestoreTests : BackForwardTestBase
{
    public BackForwardRestoreTests(PlaywrightFixture fixture) : base(fixture) { }

    protected override int ViewportWidth => 1280;
    protected override int ViewportHeight => 700;

    private string EverySection(string fileName) => ReportTestHelper.GenerateReportWithEverySection(TempDir, OutputDir, fileName);

    [Theory]
    [InlineData("chromium")]
    [InlineData("firefox")]
    [InlineData("webkit")]
    public Task R1_Back_lands_on_the_same_feature_far_down_a_long_report(string engine) => InEngineAsync(engine, async page =>
    {
        await OpenAsync(page, GenerateLongReport($"BackNav_R1_{engine}.html"));
        // a real interaction first: Firefox's Back does nothing on a page that has had none (plan fact 2)
        await page.Locator("h1").ClickAsync();
        var title = page.Locator("details.feature > summary", new() { HasTextString = "Feature 40" }).First;
        await title.ScrollIntoViewIfNeededAsync();
        await page.Mouse.MoveAsync(640, 400);
        await page.Mouse.WheelAsync(0, -120);
        await page.WaitForTimeoutAsync(600);
        var top = await title.EvaluateAsync<double>("s => s.getBoundingClientRect().top");

        await ActAsync(page, () => page.Locator("#tab-timeline").ClickAsync());
        await BackAsync(page);

        await StillInTheReportAsync(page, "Back from the Timeline tab");
        Assert.Equal("features", await SelectedTabAsync(page));
        Assert.InRange(await title.EvaluateAsync<double>("s => s.getBoundingClientRect().top") - top, -2, 2);
    });

    [Fact]
    public async Task R2_A_tab_clicked_again_opens_where_the_reader_left_it()
    {
        await Page.SetViewportSizeAsync(1280, 520);
        await OpenAsync(EverySection("BackNav_R2.html"));
        await ActAsync(() => Page.Locator("#tab-history").ClickAsync());
        await WheelAsync(220);
        var history = await Page.EvaluateAsync<double>("() => scrollY");
        Assert.True(history > 50, $"the History tab scrolls ({history})");

        await ActAsync(() => Page.Locator("#tab-features").ClickAsync());
        await WheelAsync(600);
        await ActAsync(() => Page.Locator("#tab-history").ClickAsync());

        Assert.InRange(await Page.EvaluateAsync<double>("() => scrollY") - history, -2, 2);
    }

    private const string FocusInHiddenPanel = "() => { const a = document.activeElement; return !!a && !!a.closest('[hidden]'); }";

    [Fact]
    public async Task R3_After_Back_or_Forward_the_focus_is_never_inside_a_hidden_panel()
    {
        await OpenAsync(EverySection("BackNav_R3.html"));
        await ActAsync(() => Page.Locator("#tab-history").ClickAsync());
        var link = Page.Locator("#history-section a.history-link").First;
        await link.FocusAsync();
        await ActAsync(() => Page.Locator("#tab-timeline").ClickAsync());

        await BackAsync();
        await StillInTheReportAsync("Back to the History tab");
        Assert.False(await Page.EvaluateAsync<bool>(FocusInHiddenPanel));
        // the Timeline tab was pressed to leave: the focus stays on the tab selected now
        Assert.Equal("#tab-history", await FocusedAsync());

        await ForwardAsync();
        Assert.Equal("timeline", await SelectedTabAsync());
        Assert.False(await Page.EvaluateAsync<bool>(FocusInHiddenPanel), "the History link the focus was on is hidden now");
    }

    [Fact]
    public async Task R4_Back_from_a_file_an_attachment_opened_puts_the_scenario_and_the_position_back()
    {
        var url = GenerateReportWithAttachments("BackNav_R4.html");
        await OpenAsync(url);
        var scenario = Page.Locator("details.scenario", new() { Has = Page.Locator("a.step-attachment") }).First;
        var sid = (await scenario.GetAttributeAsync("data-stable-id"))!;
        await OpenAsync(url, "#sid-" + sid);
        var file = Page.Locator("a.step-attachment").First;
        await file.ScrollIntoViewIfNeededAsync();
        await WaitForScrollToSettleAsync();
        var top = await file.EvaluateAsync<double>("a => a.getBoundingClientRect().top");

        // committed is enough: a text file's own load is not this test's, and on Linux Chromium it never came. The wait
        // starts before the click: started after it, it found the file's URL already there when the file came quickly,
        // and then waited for the load after all, since WaitForURLAsync waits for a load state when the URL matches
        var committed = Page.WaitForURLReportAsync(new Regex("files/"), new() { WaitUntil = WaitUntilState.Commit });
        await file.ClickAsync();
        await committed;
        await Page.GoBackReportAsync(new() { WaitUntil = WaitUntilState.Commit });
        await Page.Locator("details.feature").First.WaitForAsync();
        await SettledAsync(Page, 0);

        Assert.True(await IsOpenAsync($"details.scenario[data-stable-id='{sid}']"));
        Assert.InRange(await file.EvaluateAsync<double>("a => a.getBoundingClientRect().top") - top, -2, 2);
    }

    [Fact]
    public async Task R5_In_a_frame_Back_goes_through_the_reports_places_then_leaves_the_embedding_page()
    {
        var url = EverySection("BackNav_R5.html");
        var embed = Path.Combine(TempDir, "embed.html");
        File.WriteAllText(embed, $"<!DOCTYPE html><html><head><title>Embedding page</title></head><body style=\"margin:0\"><iframe src=\"{url}\" style=\"width:1260px;height:680px;border:0\"></iframe></body></html>");
        await Page.GotoReportAsync(BeforePage());
        await Page.GotoReportAsync(new Uri(embed).AbsoluteUri);
        var frame = Page.Frames.First(f => f.Url.Contains("BackNav_R5"));
        await frame.Locator("details.feature").First.WaitForAsync();
        await frame.WaitForFunctionAsync("() => !!document.documentElement.getAttribute('data-kron-nav')", null, new() { PollingInterval = 200, Timeout = 30000 });

        await frame.Locator("#tab-timeline").ClickAsync();
        await frame.WaitForFunctionAsync("() => location.hash === '#tab=timeline'", null, new() { PollingInterval = 200, Timeout = 10000 });

        // Playwright's GoBack waits for a top-level navigation the frame's entry never makes (plan fact 10)
        await Page.EvaluateAsync("() => history.back()");
        await frame.WaitForFunctionAsync("() => document.querySelector('.report-tab[aria-selected=\"true\"]').dataset.tab === 'features'",
            null, new() { PollingInterval = 200, Timeout = 10000 });
        Assert.Equal("Embedding page", await Page.TitleAsync());

        await Page.EvaluateAsync("() => history.back()");
        await Page.WaitForFunctionAsync($"() => document.title === '{BeforeTitle}'", null, new() { PollingInterval = 200, Timeout = 10000 });
    }

    private string Tabless(string fileName)
    {
        // no durations, no component diagram, no history: a page with nothing beside its features has no tabs
        var features = new[]
        {
            new Feature
            {
                DisplayName = "Checkout",
                Scenarios = [.. Enumerable.Range(1, 6).Select(i => new Scenario
                {
                    Id = "t" + i, DisplayName = "Pay " + i, Result = i == 2 ? ExecutionResult.Failed : ExecutionResult.Passed,
                    ErrorMessage = i == 2 ? "declined" : null, Tags = [i % 2 == 0 ? "even" : "odd"],
                    Steps = [new ScenarioStep { Keyword = "Then", Text = "it pays", Status = i == 2 ? ExecutionResult.Failed : ExecutionResult.Passed }]
                })]
            }
        };
        var path = ReportGenerator.GenerateHtmlReport([], features, DateTime.UtcNow, DateTime.UtcNow, null,
            Path.Combine(TempDir, fileName), "Tabless Report", true, diagramFormat: DiagramFormat.PlantUml,
            plantUmlRendering: PlantUmlRendering.BrowserJs);
        File.Copy(path, Path.Combine(OutputDir, fileName), true);
        return new Uri(path).AbsoluteUri;
    }

    [Fact]
    public async Task R6_With_the_Features_tab_alone_a_chip_and_a_link_button_go_back_as_they_do_with_more_tabs()
    {
        // a page of features alone had no tabs until plans/SEARCH_PLAN.md F7; it has the bar with its Features tab now
        await OpenAsync(Tabless("BackNav_R6.html"));
        Assert.Equal(1, await Page.Locator(".report-tabs > .report-tab:not([hidden])").CountAsync());
        await OpenFilterRowsAsync();
        await Page.Locator(".filtering-box .tag-toggle[data-tag='odd']").ClickAsync();
        Assert.Equal("#tags=odd", await HashSoonAsync("#tags=odd"));

        await Page.EvaluateAsync("() => document.querySelectorAll('details.feature').forEach(f => f.open = true)");
        var scenario = Page.Locator("details.scenario").First;
        var id = (await scenario.GetAttributeAsync("id"))!;
        await ActAsync(() => scenario.Locator(":scope > summary a.scenario-link").ClickAsync());
        Assert.Equal($"#{id}&tags=odd", await HashSoonAsync($"#{id}&tags=odd"));

        await BackAsync();
        await StillInTheReportAsync("Back from the link button");
        Assert.Equal("#tags=odd", await HashAsync());
        await BackAsync();
        Assert.Equal("", await HashAsync());
        Assert.Equal("off", await Page.EvaluateAsync<string>("() => chip_state(find_chip('tag', 'odd'))"));
    }

    [Fact]
    public async Task R6_An_exported_page_goes_back_through_its_own_links()
    {
        // An exported Filtered HTML page is the head, a title and the features the filters left: no tabs, no bar and no
        // filters, so its scenarios' link buttons are what it navigates by, with the module its head copies (C1)
        await OpenAsync(GenerateLongReport("BackNav_R6_Export.html", "Scenario 02.1", "Scenario 03.2"));
        await OpenFilterRowsAsync();
        await Page.Locator(".status-toggle[data-status='Failed']").ClickAsync();
        var download = await Page.RunAndWaitForDownloadAsync(() =>
            Page.Locator("button.export-btn", new() { HasTextString = "Export Filtered HTML" }).ClickAsync());
        var export = Path.Combine(TempDir, "export_backnav.html");
        await download.SaveAsAsync(export);

        var errors = new List<string>();
        Page.PageError += (_, e) => errors.Add(e);
        await OpenAsync(new Uri(export).AbsoluteUri);
        Assert.Equal(0, await Page.Locator(".filtering-box, .report-tabs").CountAsync());
        await Page.EvaluateAsync("() => document.querySelectorAll('details.feature').forEach(f => f.open = true)");
        // a failing scenario, which the filter kept: the copy holds each feature whole, with the scenarios it hid still hidden
        var scenario = Page.Locator("details.scenario", new() { HasTextString = "Scenario 03.2" }).First;
        var id = (await scenario.GetAttributeAsync("id"))!;
        await ActAsync(() => scenario.Locator(":scope > summary a.scenario-link").ClickAsync());
        Assert.Equal("#" + id, await HashAsync());

        await BackAsync();
        await StillInTheReportAsync("Back in an exported page");
        Assert.Equal("", await HashAsync());
        Assert.Empty(errors);
    }

    [Fact]
    public async Task R7_With_the_Timeline_as_the_start_tab_a_sid_address_shows_its_scenario_clear_of_the_bar()
    {
        var url = ReportTestHelper.GenerateComponentTimelineToggleDefaultsReport(TempDir, OutputDir, "BackNav_R7.html",
            o => o.TestRunReportToggleDefaults.ScenarioTimelineVisible = true);
        await OpenAsync(url);
        Assert.Equal("timeline", await SelectedTabAsync());
        var sid = (await Page.Locator("details.scenario").Last.GetAttributeAsync("data-stable-id"))!;

        await OpenAsync(url, "#sid-" + sid);
        await WaitForScrollToSettleAsync();
        Assert.Equal("features", await SelectedTabAsync());
        var gap = await Page.EvaluateAsync<double>($$"""
            () => {
                const s = document.querySelector("details.scenario[data-stable-id='{{sid}}'] > summary").getBoundingClientRect();
                const bar = document.querySelector('.toolbar-row.report-nav').getBoundingClientRect();
                return s.top - bar.bottom;
            }
            """);
        Assert.True(gap >= -1, $"the scenario's title is {-gap} px under the bar");
        Assert.True(await SummaryIsOnScreenAsync($"details.scenario[data-stable-id='{sid}']"));
    }

    private string TwoOutlinesOfOneName(string fileName, bool failing = false)
    {
        Scenario Example(string id, string tier, ExecutionResult result) => new()
        {
            Id = id, DisplayName = "Discount applies", Result = result, Duration = TimeSpan.FromSeconds(1), OutlineId = "discount",
            ErrorMessage = result == ExecutionResult.Failed ? "the discount was not applied" : null,
            ExampleValues = new Dictionary<string, string> { ["tier"] = tier },
            ExampleFlatValues = new Dictionary<string, string> { ["tier"] = tier },
            Steps = [new ScenarioStep { Keyword = "Then", Text = "the discount applies", Status = result }]
        };
        var bad = failing ? ExecutionResult.Failed : ExecutionResult.Passed;
        var features = new[]
        {
            new Feature { DisplayName = "Pricing", Scenarios = [Example("p1", "gold", ExecutionResult.Passed), Example("p2", "silver", bad)] },
            new Feature { DisplayName = "Promotions", Scenarios = [Example("q1", "gold", bad), Example("q2", "bronze", ExecutionResult.Passed)] }
        };
        const string source = "@startuml\nactor \"Caller\" as caller\nparticipant \"Service\" as svc\ncaller -> svc : GET /api/test\nsvc --> caller : 200 OK\n@enduml\n";
        var diagrams = features.SelectMany(f => f.Scenarios).Select(s => new DiagramAsCode(s.Id, "", source)).ToArray();
        var path = ReportGenerator.GenerateHtmlReport(diagrams, features, DateTime.UtcNow, DateTime.UtcNow, null,
            Path.Combine(TempDir, fileName), "Outlines Report", true, diagramFormat: DiagramFormat.PlantUml,
            plantUmlRendering: PlantUmlRendering.BrowserJs, groupParameterizedTests: true);
        File.Copy(path, Path.Combine(OutputDir, fileName), true);
        return new Uri(path).AbsoluteUri;
    }

    [Fact]
    public async Task R8_Each_of_two_groups_of_one_name_is_reached_by_its_own_link()
    {
        await OpenAsync(TwoOutlinesOfOneName("BackNav_R8.html"));
        var groups = Page.Locator("details.scenario-parameterized");
        Assert.Equal(2, await groups.CountAsync());
        Assert.NotEqual(await groups.Nth(0).GetAttributeAsync("id"), await groups.Nth(1).GetAttributeAsync("id"));

        await Page.EvaluateAsync("() => document.querySelectorAll('details.feature').forEach(f => f.open = true)");
        await ActAsync(() => groups.Nth(1).Locator(":scope > summary a.scenario-link").ClickAsync());

        Assert.True(await Page.EvaluateAsync<bool>("""
            () => document.getElementById(location.hash.substring(1).split('&')[0]) === document.querySelectorAll('details.scenario-parameterized')[1]
            """), "the second group's link names the second group");
    }

    [Fact]
    public async Task R9_A_failure_clusters_link_to_an_example_row_shown_flat_selects_the_row_shown()
    {
        await OpenAsync(TwoOutlinesOfOneName("BackNav_R9.html", failing: true));
        await Page.EvaluateAsync("() => document.querySelectorAll('.failure-clusters, .failure-clusters details').forEach(d => d.open = true)");
        var link = Page.Locator("a.failure-cluster-scenario-link").First;
        await Expect(link).ToBeVisibleAsync();
        var href = (await link.GetAttributeAsync("href"))!;

        await ActAsync(() => link.ClickAsync());

        // The row selected is the link's own, in the copy on display: the flat table's row with the stable id of the grouped
        // row the link names (only the grouped copy has the id). It is not a table's first row, which each table starts with
        // selected, so the default selection cannot pass for it; 5.1.0's link selected the hidden grouped copy.
        Assert.Equal("ok", await Page.EvaluateAsync<string>("""
            href => {
                const named = document.getElementById(href.substring(1));
                const sid = named && named.getAttribute('data-stable-id');
                if (!sid) return 'the link names no row';
                const shown = Array.from(document.querySelectorAll('tr[data-stable-id="' + sid + '"]')).filter(r => r.getClientRects().length > 0);
                if (shown.length !== 1) return 'copies on display: ' + shown.length;
                const row = shown[0], box = row.getBoundingClientRect();
                if (!row.closest('table.param-table-flat')) return 'not the flat table';
                if (row.closest('table').querySelector('tbody tr') === row) return 'the first row: the test cannot tell';
                if (!row.classList.contains('row-active')) return 'not selected';
                return box.top >= 0 && box.bottom <= innerHeight ? 'ok' : 'off screen at ' + Math.round(box.top);
            }
            """, href));
    }

    [Fact]
    public async Task R10_The_arrow_keys_on_a_tab_leave_the_hidden_scenarios_alone()
    {
        await OpenAsync(EverySection("BackNav_R10.html"));
        await ActAsync(() => Page.Locator("#tab-timeline").ClickAsync());
        await Page.Locator("#tab-timeline").FocusAsync();

        await Page.Keyboard.PressAsync("ArrowDown");
        await Page.Keyboard.PressAsync("ArrowDown");
        await TwoAnimationFramesAsync(Page);

        Assert.Equal(0, await Page.Locator(".scenario-focused").CountAsync());
        Assert.Equal("timeline", await SelectedTabAsync());
    }

    [Theory]
    [InlineData("chromium")]
    [InlineData("webkit")]
    [InlineData("firefox")]
    public async Task R11_In_an_iframe_srcdoc_the_address_is_written_the_search_opens_its_match_and_Back_undoes_a_filter(string engine)
    {
        // How the Azure DevOps viewer extensions show an artifact: a relative address resolves against the embedding page
        // there, so every write until 5.2.0 threw SecurityError and stopped the search before it opened its match (S21).
        var url = GenerateLongReport($"BackNav_R11_{engine}.html", "Scenario 02.1");
        var html = File.ReadAllText(new Uri(url).LocalPath);
        var parent = Path.Combine(TempDir, $"viewer_{engine}.html");
        File.WriteAllText(parent, "<!DOCTYPE html><html><head><title>Viewer</title></head><body style=\"margin:0\"><iframe style=\"width:1260px;height:680px;border:0\" srcdoc=\""
            + System.Net.WebUtility.HtmlEncode(html) + "\"></iframe></body></html>");
        await using var server = LoopbackFileServer.Start(TempDir);

        await InEngineAsync(engine, async page =>
        {
            var errors = new List<string>();
            page.PageError += (_, e) => errors.Add(e);
            await page.GotoReportAsync(server.UrlOf($"viewer_{engine}.html"));
            var frame = page.Frames.First(f => f != page.MainFrame);
            await frame.Locator("details.feature").First.WaitForAsync(new() { Timeout = 60000 });
            await frame.WaitForFunctionAsync("() => !!document.documentElement.getAttribute('data-kron-nav')", null, new() { PollingInterval = 200, Timeout = 30000 });
            // the box opens with the bar's Filters (plans/SEARCH_PLAN.md F3), and its field filters the list
            await frame.Locator(".nav-filters-toggle").ClickAsync();
            await frame.Locator(".status-toggle[data-status='Failed']").ClickAsync();
            await frame.Locator("#filtering-box #searchbar").FillAsync("Scenario 02.1");
            await frame.Locator("#filtering-box #searchbar").PressAsync("Enter");

            var opened = frame.Locator("details.scenario", new() { HasTextString = "Scenario 02.1" }).First;
            await frame.WaitForFunctionAsync("() => [...document.querySelectorAll('details.scenario')].some(s => s.open && s.textContent.includes('Scenario 02.1'))",
                null, new() { PollingInterval = 200, Timeout = 10000 });
            Assert.Empty(errors);
            if (engine == "firefox") return;   // under an http parent Firefox forbids the write: no entry, and nothing thrown
            Assert.Equal("about:srcdoc#q=Scenario%2002.1&status=Failed", await frame.EvaluateAsync<string>("() => location.href"));

            await page.EvaluateAsync("() => history.back()");
            await frame.WaitForFunctionAsync("() => location.hash === '#status=Failed'", null, new() { PollingInterval = 200, Timeout = 10000 });
            Assert.True(await opened.IsVisibleAsync());
        });
    }

    [Fact]
    public async Task R12_The_status_line_names_the_tab_Back_brought_and_says_nothing_after_a_click()
    {
        await OpenAsync(EverySection("BackNav_R12.html"));
        await ActAsync(() => Page.Locator("#tab-history").ClickAsync());
        await ActAsync(() => Page.Locator("#tab-timeline").ClickAsync());
        var status = Page.Locator("[role='status'].kron-nav-status");
        Assert.Equal("", await status.TextContentAsync());

        await BackAsync();
        await StillInTheReportAsync("Back to the History tab");
        Assert.Equal("History tab", await status.TextContentAsync());

        await ActAsync(() => Page.Locator("#tab-components").ClickAsync());
        Assert.Equal("", await status.TextContentAsync());
    }

    [Fact]
    public async Task R13_In_WebKit_a_hundred_and_fifty_clicks_on_one_chip_and_a_held_arrow_key_throw_nothing()
    {
        // WebKit throws SecurityError from the 101st write within ten seconds; Playwright switches Chromium's and Firefox's
        // limits off, so WebKit is the one engine a breach of the write budget shows in (plan fact 7)
        await InEngineAsync("webkit", async page =>
        {
            var errors = new List<string>();
            page.PageError += (_, e) => errors.Add(e);
            await OpenAsync(page, GenerateLongReport("BackNav_R13.html"));
            await page.Locator(".nav-filters-toggle").ClickAsync();
            var chip = page.Locator(".filtering-box .tag-toggle[data-tag='area-03']");
            // one click, then 150 in one task: a burst no reader's clicks reach in Playwright's time, past WebKit's limit
            // unless the page writes within its budget, and the address then holds the chip's last state (151 clicks: in)
            await chip.ClickAsync();
            await page.EvaluateAsync("() => { const c = document.querySelector(\".filtering-box .tag-toggle[data-tag='area-03']\"); for (let i = 0; i < 150; i++) c.click(); }");
            await page.Locator("#tab-features").FocusAsync();
            for (var i = 0; i < 60; i++) await page.Keyboard.PressAsync("ArrowRight");
            var selected = await SelectedTabAsync(page);

            Assert.Empty(errors);
            await page.WaitForFunctionAsync("t => location.hash === '#tags=area-03' + (t === 'features' ? '' : '&tab=' + t) || location.hash === '#tab=' + t + '&tags=area-03'",
                selected, new() { PollingInterval = 200, Timeout = 15000 });
        });
    }

    [Fact]
    public async Task R15_A_link_to_a_scenario_taller_than_the_window_shows_its_title_under_the_bar()
    {
        // 5.2.0: every link centred its scenario but a failure cluster's, which went to its top; one taller than the window
        // had its title above it. Now centred, or from its top when it is taller than the window below the bar.
        var features = new[]
        {
            new Feature
            {
                DisplayName = "Checkout",
                Scenarios = [.. Enumerable.Range(1, 3).Select(i => new Scenario
                {
                    Id = "tall" + i, DisplayName = "Pay " + i, Result = ExecutionResult.Passed, Duration = TimeSpan.FromMilliseconds(20 * i),
                    Steps = [.. Enumerable.Range(1, i == 2 ? 150 : 2).Select(s => new ScenarioStep { Keyword = "And", Text = $"step {s} passes", Status = ExecutionResult.Passed })]
                })]
            }
        };
        var path = ReportGenerator.GenerateHtmlReport([], features, DateTime.UtcNow, DateTime.UtcNow, null,
            Path.Combine(TempDir, "BackNav_R15.html"), "Tall Report", true, diagramFormat: DiagramFormat.PlantUml,
            plantUmlRendering: PlantUmlRendering.BrowserJs);
        File.Copy(path, Path.Combine(OutputDir, "BackNav_R15.html"), true);
        var url = new Uri(path).AbsoluteUri;
        await OpenAsync(url);
        var tall = Page.Locator("details.scenario", new() { HasTextString = "Pay 2" }).First;
        var sid = (await tall.GetAttributeAsync("data-stable-id"))!;
        await Page.EvaluateAsync("() => document.querySelectorAll('details.feature, details.scenario').forEach(d => d.open = true)");
        Assert.True(await tall.EvaluateAsync<double>("d => d.getBoundingClientRect().height") > ViewportHeight,
            "the scenario is taller than the window");

        await ActAsync(() => Page.GotoReportAsync(url + "#sid-" + sid));
        await WaitForScrollToSettleAsync();

        var gap = await Page.EvaluateAsync<double>($$"""
            () => {
                const s = document.querySelector("details.scenario[data-stable-id='{{sid}}'] > summary").getBoundingClientRect();
                const bar = document.querySelector('.toolbar-row.report-nav');
                return s.top - (bar ? bar.getBoundingClientRect().bottom : 0);
            }
            """);
        Assert.True(gap >= -1 && gap < 80, $"the title is {gap} px below the bar's edge");
    }

    [Fact]
    public async Task R14_The_search_writes_at_once_on_Enter_so_Back_right_after_it_undoes_the_search()
    {
        await OpenAsync(GenerateLongReport("BackNav_R14.html"));
        // typed into the query builder and run with Enter, which takes the builder's own entry (plans/SEARCH_PLAN.md 4.3)
        await Page.Locator("#search-button").ClickAsync();
        await Page.Locator("#search-input").PressSequentiallyAsync("Scenario 07");
        await Page.Locator("#search-input").PressAsync("Enter");
        await Page.WaitForFunctionAsync("() => location.hash.indexOf('search=Scenario') >= 0", null, new() { PollingInterval = 200 });

        await BackAsync();
        await StillInTheReportAsync("Back right after Enter");
        Assert.Equal("", await Page.EvaluateAsync<string>("() => search_query()"));
        Assert.Equal("", await HashAsync());
    }

    [Fact]
    public async Task R14_The_filter_field_writes_at_once_on_Enter_so_Back_right_after_it_undoes_the_filter()
    {
        await OpenAsync(GenerateLongReport("BackNav_R14_Field.html"));
        await OpenFilterRowsAsync();
        // the field waits 300 ms after a key and Enter runs it at once (5.2.0); the field is back in the box in 5.12.0
        await Page.Locator("#filtering-box #searchbar").PressSequentiallyAsync("Scenario 07");
        await Page.Locator("#filtering-box #searchbar").PressAsync("Enter");
        await Page.WaitForFunctionAsync("() => location.hash.indexOf('q=Scenario') >= 0", null, new() { PollingInterval = 200 });

        await BackAsync();
        await StillInTheReportAsync("Back right after Enter");
        Assert.Equal("", await Page.Locator("#searchbar").InputValueAsync());
        Assert.Equal("", await HashAsync());
    }

    /// <summary>
    /// Two scenarios whose diagrams have one structure, so the engine gives their elements the same ids, after a scenario
    /// with no diagram (the page draws the first scenario's diagrams as it opens, and orders scenarios by name). The service
    /// has a name long enough for its participant's head to reach across the middle of the window.
    /// </summary>
    private string TwoDiagramsOfOneShape(string fileName)
    {
        var service = "The orders service that answers every question about an order " + new string('·', 40);
        DiagramApiReports.Scenario Ordered(string id, string name, int at) => new(id, name,
            [.. Enumerable.Range(0, 6).SelectMany(k => DiagramApiReports.Call(id, at + k, "GET", $"/api/orders/{k}", DiagramApiReports.Body(id + k, 3), service))]);
        return DiagramApiReports.Write(TempDir, OutputDir, fileName,
            [new("first", "1 No diagram", []), Ordered("above", "2 Diagram above", 0), Ordered("below", "3 Diagram below", 5)]);
    }

    /// <summary>
    /// SEARCH_PLAN B10: the place under the bar was saved as an element's id and its index among the page's elements of
    /// that id, and a drawn diagram's elements carry the engine's ids, the same in every diagram (<c>part2-head</c>), so a
    /// diagram drawn above the place since put that index on another diagram, and Back landed there.
    /// </summary>
    [Fact]
    public async Task Back_returns_to_the_diagram_it_left_after_a_diagram_above_it_draws()
    {
        var url = TwoDiagramsOfOneShape("BackNav_B10.html");
        await OpenAsync(url);
        var below = Page.Locator("details.scenario", new() { HasTextString = "Diagram below" }).First;
        var sid = (await below.GetAttributeAsync("data-stable-id"))!;
        await OpenAsync(url, "#sid-" + sid);
        await Page.WaitForFunctionAsync(
            "sid => { const s = document.querySelector(`details.scenario[data-stable-id='${sid}']`), c = s && s.querySelector('.plantuml-browser');"
            + " return !!c && !!c.querySelector('svg g.participant-head') && !c._noteRendering && !window._plantumlRendering; }",
            sid, new() { PollingInterval = 200, Timeout = 60000 });
        var above = Page.Locator("details.scenario", new() { HasTextString = "Diagram above" }).First;
        Assert.False(await above.EvaluateAsync<bool>("s => !!s.querySelector('.plantuml-browser svg')"), "premise: the diagram above is not drawn");

        // the head of the second participant of the diagram below just under the bar, across the middle of the window
        var head = below.Locator(".plantuml-browser svg g.participant-head").Nth(1);
        // (the bar's foot once it is pinned: near the page's top it stands lower until the page is scrolled)
        await head.EvaluateAsync("""
            h => {
                const bar = document.querySelector('.toolbar-row.report-nav').getBoundingClientRect().height;
                window.scrollBy(0, h.getBoundingClientRect().top - bar + 5);
            }
            """);
        await WaitForScrollToSettleAsync();
        var under = await head.EvaluateAsync<string>("""
            h => {
                const bar = document.querySelector('.toolbar-row.report-nav').getBoundingClientRect().bottom;
                const hit = document.elementFromPoint(innerWidth / 2, bar + 2), r = h.getBoundingClientRect();
                return hit && h.contains(hit) ? 'the head' : (hit ? hit.localName + '.' + (hit.getAttribute('class') || '') : 'nothing')
                    + ' at ' + Math.round(innerWidth / 2) + ',' + Math.round(bar + 2) + '; the head at ' + [r.left, r.top, r.right, r.bottom].map(Math.round).join(',');
            }
            """);
        Assert.True(under == "the head", "premise: the participant's head is the element under the bar in the middle of the window: " + under);
        var top = await head.EvaluateAsync<double>("h => h.getBoundingClientRect().top");

        await ActAsync(() => Page.Locator("#tab-timeline").ClickAsync());
        // while the reader is on another tab, the scenario above is opened and its diagram drawn
        await above.EvaluateAsync("s => { s.open = true; window._renderDiagramsInContainer(s); }");
        await above.Locator(".plantuml-browser svg g.participant-head").Nth(1).WaitForAsync(new() { State = WaitForSelectorState.Attached, Timeout = 60000 });
        await BackAsync();

        await StillInTheReportAsync("Back after the diagram above was drawn");
        Assert.Equal("features", await SelectedTabAsync());
        Assert.InRange(await head.EvaluateAsync<double>("h => h.getBoundingClientRect().top") - top, -2, 2);
    }

    /// <summary>
    /// #235: something above what the reader reads grows after they stopped scrolling, and moves it down the window while the
    /// page's scroll holds still, as anything does in Safari 26 and older, which anchor no scroll. Chromium and Firefox
    /// anchor over most changes, so the feature gets padding, one they do not. Answers where it stands then, the pointer waiting on
    /// <paramref name="pointAt"/>: noting the place, the move and the answer are one call, so a press after it comes as soon
    /// after the reader stopped as a press can. What grows, by <paramref name="by"/> px, is behind the bar, its foot
    /// <paramref name="above"/> px above the bar's.
    /// </summary>
    private static async Task<double> MovedUnderAStillScrollAsync(IPage page, ILocator? pointAt = null, string grows = "Scenario 08.1", string read = "Scenario 08.3", int above = 6, int by = 76)
    {
        await page.EvaluateAsync("""
            ([grows, read]) => {
                const all = [...document.querySelectorAll('details.feature, details.scenario')], named = n => all.find(s => s.querySelector('summary').textContent.includes(n));
                window.__grows = named(grows); window.__read = named(read);
                window.__grows.scrollIntoView();
            }
            """, new[] { grows, read });
        await ScrollSettledAsync(page);
        if (pointAt is not null)
        {
            // the tab stands still in the bar once the page is scrolled
            var at = (await pointAt.BoundingBoxAsync())!;
            await page.Mouse.MoveAsync(at.X + at.Width / 2, at.Y + at.Height / 2);
        }
        var still = await page.EvaluateAsync<double[]>("""
            async ([above, by]) => {
                scrollBy(0, window.__grows.getBoundingClientRect().bottom - document.querySelector('.toolbar-row.report-nav').getBoundingClientRect().height + above);
                // until the page has noted where the reader stopped
                const noted = () => { const k = history.state && history.state.kronikol; return !!k && !!k.scroll && k.scroll.y === Math.round(scrollY); };
                for (const until = performance.now() + 10000; !noted();) {
                    if (performance.now() > until) throw new Error('the page never noted where the reader stopped');
                    await new Promise(r => setTimeout(r, 20));
                }
                const y = scrollY, top = window.__read.getBoundingClientRect().top;
                window.__grows.closest('details.feature').style.paddingTop = by + 'px';
                const now = window.__read.getBoundingClientRect().top;
                return [now - top, scrollY - y, now];
            }
            """, new[] { above, by });
        Assert.True(still[0] > 40 && Math.Abs(still[1]) < 1, $"premise: what is read moved ({still[0]} px) while the scroll held still ({still[1]} px)");
        return still[2];
    }

    private static Task<double> ReadTopAsync(IPage page, string read = "Scenario 08.3") => page.EvaluateAsync<double>(
        "read => [...document.querySelectorAll('details.feature, details.scenario')].find(s => s.querySelector('summary').textContent.includes(read)).getBoundingClientRect().top", read);

    private static Task OpenEveryFeatureAsync(IPage page) => page.EvaluateAsync("() => document.querySelectorAll('details.feature').forEach(f => f.open = true)");

    [Theory]
    [InlineData("chromium")]
    [InlineData("firefox")]
    [InlineData("webkit")]
    public Task R17_Back_lands_where_the_press_was_when_the_page_moved_after_the_reader_stopped_scrolling(string engine) => InEngineAsync(engine, async page =>
    {
        await OpenAsync(page, GenerateLongReport($"BackNav_R17_{engine}.html"));
        await page.Mouse.ClickAsync(4, 400);
        await OpenEveryFeatureAsync(page);
        var top = await MovedUnderAStillScrollAsync(page, page.Locator("#tab-timeline"));
        await ActAsync(page, async () => { await page.Mouse.DownAsync(); await page.Mouse.UpAsync(); });

        await BackAsync(page);
        await StillInTheReportAsync(page, "Back from the Timeline tab");
        Assert.InRange(await ReadTopAsync(page) - top, -2, 2);
    });

    [Theory]
    [InlineData("chromium")]
    [InlineData("firefox")]
    [InlineData("webkit")]
    public Task R18_The_browsers_own_Back_and_Forward_return_to_where_the_page_stood_not_to_where_the_reader_last_stopped_scrolling(string engine) => InEngineAsync(engine, async page =>
    {
        await OpenAsync(page, GenerateLongReport($"BackNav_R18_{engine}.html"));
        await page.Mouse.ClickAsync(4, 400);
        await ActAsync(page, () => page.Locator("#tab-timeline").ClickAsync());
        await ActAsync(page, () => page.Locator("#tab-features").ClickAsync());
        await OpenEveryFeatureAsync(page);
        var top = await MovedUnderAStillScrollAsync(page);

        // no press and no key in the page says the reader is leaving
        await BackAsync(page);
        Assert.Equal("timeline", await SelectedTabAsync(page));
        await ForwardAsync(page);
        Assert.Equal("features", await SelectedTabAsync(page));
        Assert.InRange(await ReadTopAsync(page) - top, -2, 2);
    });

    [Theory]
    [InlineData("chromium", false)]
    [InlineData("firefox", false)]
    [InlineData("webkit", false)]
    [InlineData("chromium", true)]
    public Task R25_A_reload_returns_to_where_the_page_stood_not_to_where_the_reader_last_stopped_scrolling(string engine, bool betweenTwoFeatures) => InEngineAsync(engine, async page =>
    {
        // As R18, with the browser's own Reload: it says nothing to the page beforehand either. The features stay closed, as
        // the page loads them, and the one that grows ends behind the bar still, as the page loaded again has it at its own
        // height. The place is read just under the bar's foot. In the gap between two features that is a point of the whole
        // list's, and until 5.37.2 the place was kept by the list's top, above everything that had changed height.
        await OpenAsync(page, GenerateLongReport($"BackNav_R25_{engine}_{betweenTwoFeatures}.html"));
        await page.Mouse.ClickAsync(4, 400);
        var top = await MovedUnderAStillScrollAsync(page, grows: "Feature 20", read: "Feature 22", above: 66, by: betweenTwoFeatures ? 56 : 46);
        Assert.Equal(betweenTwoFeatures, await page.EvaluateAsync<bool>(
            "() => !document.elementFromPoint(innerWidth / 2, document.querySelector('.toolbar-row.report-nav').getBoundingClientRect().bottom + 2).closest('details.feature')"));

        await page.ReloadAsync();
        await page.Locator("details.feature").First.WaitForAsync();
        await SettledAsync(page, 0);
        await ScrollSettledAsync(page);
        Assert.InRange(await ReadTopAsync(page, "Feature 22") - top, -2, 2);
    });

    [Theory]
    [InlineData("chromium")]
    [InlineData("firefox")]
    [InlineData("webkit")]
    public Task R22_A_reload_while_the_page_still_scrolls_returns_to_where_it_stood(string engine) => InEngineAsync(engine, async page =>
    {
        // The page notes where the reader stopped 150 ms after the last scroll, and what it writes as it goes comes too late
        // for a reload in Chromium and Firefox: they read the entry before the unload. Until 5.37.2 the reader was back at the
        // top. The page goes on scrolling, a pixel to and fro, until the reload takes it, so no note comes first however slowly
        // it goes.
        await OpenAsync(page, GenerateLongReport($"BackNav_R22_{engine}.html"));
        await page.Mouse.ClickAsync(4, 400);
        const string top = "document.querySelectorAll('details.feature')[20].getBoundingClientRect().top";
        await page.EvaluateAsync($$"""
            () => {
                window.__before = true;
                scrollTo(0, 1200);
                sessionStorage.setItem('was', {{top}});
                let by = 1;
                (function glide() { scrollBy(0, by = -by); requestAnimationFrame(glide); })();
                setTimeout(() => location.reload(), 100);
            }
            """);
        await page.WaitForFunctionAsync("() => !window.__before && !!document.querySelector('details.feature')", null, new() { PollingInterval = 200, Timeout = 60000 });
        await SettledAsync(page, 0);
        await ScrollSettledAsync(page);

        var was = await page.EvaluateAsync<double>("() => +sessionStorage.getItem('was')");
        Assert.True(was > 0 && was < ViewportHeight, $"premise: the feature was on the screen ({was} px)");
        Assert.InRange(await page.EvaluateAsync<double>("() => " + top) - was, -2, 2);
    });

    [Fact]
    public async Task R23_Back_from_a_filter_used_right_after_a_scroll_returns_to_where_the_press_was()
    {
        // A filter changes the page before it adds its entry. Until 5.37.2 the place was read again then, when the page had
        // scrolled within the last 150 ms: off the filtered page, for the entry of the page before it. The press and what it
        // does are in the scroll's own event, as a click that stops a page still gliding is.
        await OpenAsync(GenerateLongReport("BackNav_R23.html"));
        await Page.Mouse.ClickAsync(4, 400);
        const string top = "document.querySelectorAll('details.feature')[20].getBoundingClientRect().top";
        await Page.EvaluateAsync($$"""
            () => {
                const chip = document.querySelector(".filtering-box .tag-toggle[data-tag='area-40']");
                addEventListener('scroll', () => {
                    window.__was = {{top}};
                    chip.dispatchEvent(new PointerEvent('pointerdown', { bubbles: true }));
                    chip.click();
                }, { once: true });
                scrollTo(0, 1200);
            }
            """);
        await Page.WaitForFunctionAsync("() => decodeURIComponent(location.hash).includes('area-40')", null, new() { PollingInterval = 200, Timeout = 15000 });
        Assert.Equal(1, await Page.Locator("details.feature:visible").CountAsync());

        await BackAsync();
        Assert.Equal(60, await Page.Locator("details.feature:visible").CountAsync());
        Assert.InRange(await Page.EvaluateAsync<double>("() => " + top + " - window.__was"), -2, 2);
    }

    [Fact]
    public async Task R26_A_click_no_press_announced_right_after_a_scroll_leaves_from_where_the_page_stands()
    {
        // A screen reader scrolls to a control and clicks it, with no press and no key before, so nothing has read the place
        // since the page scrolled: it is read as the click leaves
        await OpenAsync(GenerateLongReport("BackNav_R26.html"));
        await Page.Mouse.ClickAsync(4, 400);
        const string top = "document.querySelectorAll('details.feature')[20].getBoundingClientRect().top";
        await Page.EvaluateAsync($$"""
            () => {
                addEventListener('scroll', () => { window.__was = {{top}}; document.getElementById('tab-timeline').click(); }, { once: true });
                scrollTo(0, 1200);
            }
            """);
        await Page.WaitForFunctionAsync("() => location.hash.includes('timeline')", null, new() { PollingInterval = 200, Timeout = 15000 });

        await BackAsync();
        await StillInTheReportAsync("Back from the Timeline tab");
        Assert.InRange(await Page.EvaluateAsync<double>("() => window.__was"), 1, ViewportHeight);
        Assert.InRange(await Page.EvaluateAsync<double>("() => " + top + " - window.__was"), -2, 2);
    }

    [Theory]
    [InlineData("chromium")]
    [InlineData("firefox")]
    [InlineData("webkit")]
    public Task R32_Back_from_an_address_the_browser_followed_itself_returns_to_where_the_page_stood(string engine) => InEngineAsync(engine, async page =>
    {
        // Typed into the address bar while the page still scrolls: Firefox and WebKit have gone to the scenario by the time the
        // page hears of it, and until 5.37.2 the place it stood at then was kept as the one it had left
        await OpenAsync(page, GenerateLongReport($"BackNav_R32_{engine}.html"));
        await page.Mouse.ClickAsync(4, 400);
        await OpenEveryFeatureAsync(page);
        const string top = "document.querySelectorAll('details.feature')[10].getBoundingClientRect().top";
        await page.EvaluateAsync("() => scrollBy(0, " + top + " - 300)");
        await ScrollSettledAsync(page);
        var n = await CountAsync(page);
        await page.EvaluateAsync($$"""
            () => {
                const far = [...document.querySelectorAll('details.scenario')].find(s => s.querySelector('summary').textContent.includes('Scenario 50.1'));
                addEventListener('scroll', () => { sessionStorage.setItem('was', {{top}}); location.hash = '#' + far.id; }, { once: true });
                scrollBy(0, 40);
            }
            """);
        await SettledAsync(page, n);
        await ScrollSettledAsync(page);
        Assert.True(await page.EvaluateAsync<double>("() => " + top) < -2000, "premise: the browser went to the scenario");

        await BackAsync(page);
        // the last place noted is the one from when the reader last stopped, 40 px before
        Assert.InRange(await page.EvaluateAsync<double>("() => " + top + " - sessionStorage.getItem('was')"), -42, 42);
    });

    [Fact]
    public async Task R27_Typing_in_the_search_builder_reads_no_place_from_the_page_behind_it()
    {
        // The builder is modal, so no point of the page answers while it is open, and each reading asked for sixty before it
        // gave up: 70 ms a key on a report of 2,000 scenarios, which until 5.37.2 was one key a second at most
        await OpenAsync(GenerateLongReport("BackNav_R27.html"));
        await WheelAsync(900);
        const string top = "document.querySelectorAll('details.feature')[20].getBoundingClientRect().top";
        var was = await Page.EvaluateAsync<double>("() => " + top);
        await Page.Keyboard.PressAsync("/");
        await Page.WaitForFunctionAsync("() => document.getElementById('search-dialog').open", null, new() { PollingInterval = 200 });
        await Page.EvaluateAsync("""
            () => {
                const at = document.elementsFromPoint;
                window.__asked = 0;
                document.elementsFromPoint = function () { window.__asked++; return at.apply(document, arguments); };
            }
            """);
        await Page.Keyboard.TypeAsync("bakes");
        Assert.Equal("bakes", await Page.Locator("#search-input").InputValueAsync());
        Assert.Equal(0, await Page.EvaluateAsync<int>("() => window.__asked"));

        // the place the builder was opened at is its entry's, so a reload with it open returns there, also when something above
        // has another height by then
        await Page.EvaluateAsync("() => { document.querySelector('details.feature').style.paddingBottom = '100px'; }");
        await TwoAnimationFramesAsync(Page);
        await Page.ReloadAsync();
        await Page.Locator("details.feature").First.WaitForAsync(new() { State = WaitForSelectorState.Attached });
        await SettledAsync(Page, 0);
        await ScrollSettledAsync(Page);
        Assert.InRange(await Page.EvaluateAsync<double>("() => " + top) - was, -2, 2);
    }

    [Fact]
    public async Task R28_Back_from_a_filter_pressed_while_the_page_still_glides_returns_to_where_the_click_was()
    {
        // A press is a moment, and a page gliding on from the wheel has scrolled by its end, when the filter is used: the place
        // of the press no longer holds, and by the time the entry is left the filter has changed the page
        await OpenAsync(GenerateLongReport("BackNav_R28.html"));
        await WheelAsync(900);
        await Page.Locator(".nav-filters-toggle").ClickAsync();
        var chip = Page.Locator(".filtering-box .tag-toggle[data-tag='area-12']");
        // in the box that opens in the pinned bar, which stands still however the page scrolls
        await chip.ScrollIntoViewIfNeededAsync();
        await ScrollSettledAsync(Page);
        var at = (await chip.BoundingBoxAsync())!;
        await Page.EvaluateAsync("""
            () => {
                addEventListener('click', () => {
                    const foot = document.querySelector('.toolbar-row.report-nav').getBoundingClientRect().bottom;
                    window.__read = [...document.querySelectorAll('details.feature')].find(f => f.getBoundingClientRect().top >= foot);
                    window.__was = window.__read.getBoundingClientRect().top;
                }, { capture: true, once: true });
                (function glide() { if (window.__read) return; scrollBy(0, 9); requestAnimationFrame(glide); })();
            }
            """);
        await Page.Mouse.MoveAsync(at.X + at.Width / 2, at.Y + at.Height / 2);
        await Page.Mouse.DownAsync();
        await Page.WaitForTimeoutAsync(80);
        await Page.Mouse.UpAsync();
        await Page.WaitForFunctionAsync("() => decodeURIComponent(location.hash).includes('area-12')", null, new() { PollingInterval = 200, Timeout = 15000 });
        Assert.Equal(1, await Page.Locator("details.feature:visible").CountAsync());

        await BackAsync();
        Assert.Equal(60, await Page.Locator("details.feature:visible").CountAsync());
        Assert.InRange(await Page.EvaluateAsync<double>("() => window.__read.getBoundingClientRect().top - window.__was"), -2, 2);
    }

    [Fact]
    public Task R29_A_reload_while_the_last_one_still_puts_the_page_back_keeps_the_place() => InEngineAsync("chromium", async page =>
    {
        // A page loaded again can be too short for the place at first, its scenarios and diagrams still to come, and stands
        // short of it. A second reload in those frames took that for the place. The page is made too short by hiding its last
        // features as it scrolls to the place.
        await OpenAsync(page, GenerateLongReport("BackNav_R29.html"));
        await page.Mouse.ClickAsync(4, 400);
        const string top = "document.querySelectorAll('details.feature')[50].getBoundingClientRect().top";
        await page.EvaluateAsync("() => scrollBy(0, " + top + " - 300)");
        await ScrollSettledAsync(page);
        var was = await page.EvaluateAsync<double>("() => " + top);
        Assert.InRange(was, 0, ViewportHeight);

        await page.AddInitScriptAsync("""
            (() => {
                if (sessionStorage.getItem('again')) return;
                const to = window.scrollTo;
                window.scrollTo = function () {
                    if (!sessionStorage.getItem('again') && document.querySelector('details.feature')) {
                        sessionStorage.setItem('again', 'asked');
                        [...document.querySelectorAll('details.feature')].slice(52).forEach(f => { f.style.display = 'none'; });
                        requestAnimationFrame(() => { sessionStorage.setItem('again', '' + document.querySelectorAll('details.feature')[50].getBoundingClientRect().top); location.reload(); });
                    }
                    return to.apply(this, arguments);
                };
            })();
            """);
        await page.EvaluateAsync("() => { location.reload(); }");
        await page.WaitForFunctionAsync("() => +sessionStorage.getItem('again') > 0 && document.querySelectorAll('details.feature:not([style*=none])').length === 60 && +(document.documentElement.getAttribute('data-kron-nav') || 0) > 0",
            null, new() { PollingInterval = 200, Timeout = 60000 });
        await ScrollSettledAsync(page);

        var between = await page.EvaluateAsync<double>("() => +sessionStorage.getItem('again')");
        Assert.True(between - was > 50, $"premise: the page stood short of the place as it was reloaded again ({between} for {was})");
        Assert.InRange(await page.EvaluateAsync<double>("() => " + top) - was, -2, 2);
    });

    [Fact]
    public async Task R30_A_place_at_a_rules_title_is_kept_by_the_rule_not_by_its_feature()
    {
        // neither a rule nor a feature has an id, and the place went by the feature's top, far above the second rule's title
        var path = ReportGenerator.GenerateHtmlReport([],
            [
                new Feature
                {
                    DisplayName = "Orders",
                    Scenarios = [.. Enumerable.Range(0, 60).Select(i => new Scenario
                    {
                        Id = $"r{i}", DisplayName = $"Order {i:00}", Result = ExecutionResult.Passed, Rule = $"Rule {i / 20 + 1}", Duration = TimeSpan.FromMilliseconds(10),
                        Steps = [new ScenarioStep { Keyword = "Then", Text = "it is taken", Status = ExecutionResult.Passed }]
                    })]
                }
            ],
            DateTime.UtcNow, DateTime.UtcNow, null, Path.Combine(TempDir, "BackNav_R30.html"), "Rules", true,
            diagramFormat: DiagramFormat.PlantUml, plantUmlRendering: PlantUmlRendering.BrowserJs);
        await OpenAsync(new Uri(path).AbsoluteUri);
        await OpenEveryFeatureAsync(Page);
        const string top = "document.querySelectorAll('details.rule')[1].getBoundingClientRect().top";
        const string offTheFoot = top + " - document.querySelector('.toolbar-row.report-nav').getBoundingClientRect().height + 4";
        // again and again, as the scenarios it passes are drawn at their own height and move the title
        for (var aim = 0; aim < 8 && Math.Abs(await Page.EvaluateAsync<double>("() => " + offTheFoot)) > 1; aim++)
        {
            await Page.EvaluateAsync("() => scrollBy(0, " + offTheFoot + ")");
            await ScrollSettledAsync(Page);
        }
        Assert.InRange(await Page.EvaluateAsync<double>("() => " + offTheFoot), -1, 1);
        var was = await Page.EvaluateAsync<double>("() => " + top);

        await ActAsync(() => Page.Locator("#tab-timeline").ClickAsync());
        // the rule above it changes height meanwhile
        await Page.EvaluateAsync("() => { document.querySelectorAll('details.rule')[0].style.paddingBottom = '120px'; }");
        await BackAsync();
        Assert.InRange(await Page.EvaluateAsync<double>("() => " + top) - was, -2, 2);
    }

    [Theory]
    [InlineData("chromium")]
    [InlineData("firefox")]
    public Task R31_A_report_in_a_frame_its_page_hides_keeps_its_place_as_it_goes(string engine) => InEngineAsync(engine, async page =>
    {
        // As a viewer hides an artifact behind another tab of its own. A frame with display: none has no boxes and says it
        // stands at the top (in Firefox it has no height either; WebKit leaves it as it was), and that was written as the place
        var url = GenerateLongReport($"BackNav_R31_{engine}.html");
        var embed = Path.Combine(TempDir, "embed-hidden.html");
        File.WriteAllText(embed, $"<!DOCTYPE html><html><head><title>Embedding page</title></head><body style=\"margin:0\"><iframe src=\"{url}\" style=\"width:1260px;height:680px;border:0\"></iframe></body></html>");
        await page.GotoReportAsync(new Uri(embed).AbsoluteUri);
        var frame = page.Frames.Single(f => f != page.MainFrame);
        await frame.WaitForFunctionAsync("() => +(document.documentElement.getAttribute('data-kron-nav') || 0) > 0", null, new() { PollingInterval = 200, Timeout = 60000 });
        await frame.EvaluateAsync("() => scrollTo(0, 1200)");
        await frame.WaitForFunctionAsync("() => { const k = history.state && history.state.kronikol; return !!k && !!k.scroll && k.scroll.y === 1200; }", null, new() { PollingInterval = 200, Timeout = 15000 });
        const string place = "() => JSON.stringify(history.state.kronikol.scroll.at)";
        var was = await frame.EvaluateAsync<string>(place);
        Assert.StartsWith("{", was);

        await page.EvaluateAsync("() => { document.querySelector('iframe').style.display = 'none'; }");
        await frame.WaitForFunctionAsync("() => !document.documentElement.getClientRects().length", null, new() { PollingInterval = 200 });
        await frame.EvaluateAsync("() => { window.dispatchEvent(new PageTransitionEvent('pagehide', { persisted: false })); }");
        Assert.Equal(was, await frame.EvaluateAsync<string>(place));
    });

    [Theory]
    [InlineData("chromium")]
    [InlineData("firefox")]
    [InlineData("webkit")]
    public Task R16_Back_lands_on_the_same_scenario_after_the_features_above_it_were_drawn(string engine) => InEngineAsync(engine, async page =>
    {
        // A link far down a long report lands with every scenario above it undrawn, each counted at its placeholder height
        // (content-visibility: auto). Scrolled up through, they are drawn at their own, so the pixel position the entry
        // saved no longer holds the scenario: Back finds it by its element and its distance below the bar (plan fact 4).
        // The features are opened for it: from 5.2.1 a feature card is laid out even far from the screen (the sort places
        // the cards in a flex column), so a closed one no longer counts at a placeholder's height
        var url = GenerateLongReport($"BackNav_R16_{engine}.html");
        await OpenAsync(page, url);
        var sid = (await page.Locator("details.scenario", new() { HasTextString = "Scenario 40.1" }).First.GetAttributeAsync("data-stable-id"))!;
        await OpenAsync(page, url, "#sid-" + sid);
        // a real interaction first, on the page's margin, which moves nothing: Firefox's Back does nothing on a page that
        // has had none (plan fact 2)
        await page.Mouse.ClickAsync(4, 400);
        // opening every feature adds no entry to the session history
        await page.Locator(".fold-btn.fold-expand[data-fold='features']").First.ClickAsync();
        var scenario = page.Locator($"details.scenario[data-stable-id='{sid}']");
        var link = page.Locator("details.scenario", new() { HasTextString = "Scenario 40.2" }).First.Locator(":scope > summary a.scenario-link");
        await InViewAndStillAsync(page, link);
        // where the page stands as the link is pressed: a link the bar covers is scrolled into the open by the click
        // itself, after any reading made before it, and Back rightly returns to where the click was
        await scenario.EvaluateAsync(
            "s => addEventListener('pointerdown', () => { window.__atClick = { top: s.getBoundingClientRect().top, y: scrollY }; }, { capture: true, once: true })");

        await ActAsync(page, () => link.ClickAsync());
        var top = await page.EvaluateAsync<double>("() => window.__atClick.top");
        var before = await page.EvaluateAsync<double>("() => window.__atClick.y");
        // up through every feature above, half a window at a time, two frames for each, so they are drawn
        for (var step = 0; step < 1000; step++)
        {
            var y = await page.EvaluateAsync<double>("() => { scrollTo(0, Math.max(0, scrollY - innerHeight / 2)); return scrollY; }");
            await TwoAnimationFramesAsync(page);
            if (y <= 0) break;
        }

        await BackAsync(page);
        await StillInTheReportAsync(page, "Back after the features above were drawn");
        Assert.InRange(await scenario.EvaluateAsync<double>("s => s.getBoundingClientRect().top") - top, -2, 2);
        // the features drawn moved the scenario up the page, so the pixel position alone would land elsewhere
        Assert.True(before - await page.EvaluateAsync<double>("() => scrollY") > 200,
            $"the scenario moved up the page as the features above it were drawn ({before} then {await page.EvaluateAsync<double>("() => scrollY")})");
    });
}
