using System.Net;
using Microsoft.Playwright;
using Kronikol.ComponentDiagram;
using Kronikol.Reports;
using Kronikol.Reports.Merge;
using Kronikol.Tracking;

namespace Kronikol.Tests.EndToEnd;

/// <summary>
/// The Suites row of a merged report's filters (#152, plans/MERGED_SUITES_PLAN.md 6): a chip shows one project's scenarios, a second adds
/// another's, and it goes with every other filter into the address, the session history, the count on Filters, Clear and Clear All. The
/// same is asked for with <c>suite:</c> in the filter field, in the search and in the Search tab's sidebar, and Sort puts each
/// project's features together.
/// </summary>
[Collection(PlaywrightCollections.Search)]
public class SuiteFilterTests : BackForwardTestBase
{
    private const string Orders = "Orders.Tests", Payments = "Payments, nightly & Co";
    private static readonly DateTime T0 = new(2026, 12, 1, 9, 0, 0, DateTimeKind.Utc);

    public SuiteFilterTests(PlaywrightFixture fixture) : base(fixture) { }

    protected override int ViewportWidth => 1400;
    protected override int ViewportHeight => 900;

    private static Scenario Test(string id, string name) => new() { Id = id, DisplayName = name, Duration = TimeSpan.FromMilliseconds(20), Result = ExecutionResult.Passed };

    private static Feature Of(string name, params Scenario[] scenarios) => new() { DisplayName = name, Scenarios = scenarios };

    private static IEnumerable<RequestResponseLog> Call(string testId, string service)
    {
        var (trace, pair, at) = (Guid.NewGuid(), Guid.NewGuid(), new DateTimeOffset(T0));
        var uri = new Uri($"http://{service.ToLowerInvariant()}/messages");
        yield return new RequestResponseLog(testId, testId, HttpMethod.Post, "", uri, [], service, "Caller", RequestResponseType.Request, trace, pair, false) { Timestamp = at };
        yield return new RequestResponseLog(testId, testId, HttpMethod.Post, "", uri, [], service, "Caller", RequestResponseType.Response, trace, pair, false, HttpStatusCode.OK) { Timestamp = at.AddMilliseconds(5) };
    }

    private MergeableReport Shard(string file, string? suite, string service, params Feature[] features)
    {
        var path = Path.Combine(TempDir, file);
        var ids = features.SelectMany(f => f.Scenarios).Select(s => s.Id).ToArray();
        File.WriteAllText(path, ReportGenerator.GenerateMergeableReportJson(features, T0, T0.AddMinutes(1), null,
            [new ComponentRelationship("Caller", service, "HTTP", new HashSet<string> { "POST /messages" }, ids.Length, ids.Length, "http")], null, null,
            WholeTestFlowVisualization.None, null, trackedLogs: [.. ids.SelectMany(id => Call(id, service))], suite: suite));
        return MergeableReportReader.ReadFile(path);
    }

    /// <summary>Orders with Messages (2) and Zebras (1), Payments with Apples (1) and Messages (1), and a project that names no suite with Messages (1).</summary>
    private async Task OpenMergedAsync(string fileName, string hash = "")
    {
        var merged = MergeableReportMerger.Merge(
        [
            Shard("orders.json", Orders, "OrdersApi", Of("Messages", Test("o1", "Handles the message"), Test("o2", "Rejects a bad message")), Of("Zebras", Test("o3", "Counts the zebras"))),
            Shard("payments.json", Payments, "PaymentsApi", Of("Messages", Test("p1", "Handles the message")), Of("Apples", Test("p2", "Weighs the apples"))),
            Shard("unnamed.json", null, "StockApi", Of("Messages", Test("u1", "Handles the message"))),
        ]);
        await OpenAsync(merged, fileName, hash);
    }

    private async Task OpenAsync(MergeableReport merged, string fileName, string hash = "")
    {
        var path = MergeableReportRenderer.Render(merged, Path.Combine(TempDir, fileName), "Combined");
        File.Copy(path, Path.Combine(OutputDir, fileName), true);
        await OpenAsync(new Uri(path).AbsoluteUri, hash);
        await OpenFilterRowsAsync();
    }

    /// <summary>A project for each of the names, with a feature Messages of as many tests as it is given.</summary>
    private Task OpenProjectsAsync(string fileName, params (string Suite, int Tests)[] projects) => OpenAsync(MergeableReportMerger.Merge([.. projects.Select((p, i) =>
        Shard($"p{i}.json", p.Suite, "Api" + i, Of("Messages", [.. Enumerable.Range(1, p.Tests).Select(n => Test($"p{i}-{n}", $"Handles message {n}"))])))]), fileName);

    private ILocator Chip(string suite) => Page.Locator(".filtering-box .suite-toggle", new() { HasTextString = suite });

    /// <summary>The scenarios on show, each with its project.</summary>
    private Task<string[]> ShownAsync() => Page.EvaluateAsync<string[]>("""
        () => Array.from(document.querySelectorAll('details.feature')).filter(f => f.style.display !== 'none')
            .flatMap(f => Array.from(f.querySelectorAll('details.scenario')).filter(s => s.style.display !== 'none')
                .map(s => (f.getAttribute('data-suite') || '-').substring(0, 6) + ' ' + f.querySelector('summary').firstChild.nodeValue.trim() + '/' + s.querySelector('.copy-scenario-name').getAttribute('data-scenario-name').split(' ')[0]))
        """);

    /// <summary>
    /// Whether a page holds several projects' features is asked at every key press and for every row of the Search tab's sidebar. A page of one project has no
    /// such feature to find, so looking for one walks the whole document: 380 ms of a search over 2,000 tests with 400 tags.
    /// </summary>
    [Fact]
    public async Task Whether_a_page_has_several_projects_is_read_once_and_not_looked_for_again()
    {
        var tests = Enumerable.Range(1, 40).Select(n => new Scenario { Id = $"t{n}", DisplayName = $"Handles message {n}", Duration = TimeSpan.FromMilliseconds(20), Result = ExecutionResult.Passed, Tags = [$"tag-{n}"] });
        var path = MergeableReportRenderer.Render(MergeableReportMerger.Merge([Shard("one.json", Orders, "OrdersApi", Of("Messages", [.. tests]))]), Path.Combine(TempDir, "SuiteFilter_One.html"), "One");
        await OpenAsync(new Uri(path).AbsoluteUri, "");
        await Page.EvaluateAsync("""
            () => { window.__asked = 0;
                ['querySelector', 'querySelectorAll'].forEach(name => {
                    const real = Document.prototype[name];
                    Document.prototype[name] = function (selector) { if (String(selector).includes('data-suite')) window.__asked++; return real.call(this, selector); };
                }); }
            """);

        await FillSearchBar("handles", toSearchTab: true);
        await Page.WaitForFunctionAsync("() => document.querySelectorAll('#panel-search .search-side-row').length > 10", null, new() { PollingInterval = 200 });

        Assert.Equal(0, await Page.EvaluateAsync<int>("() => window.__asked"));
    }

    /// <summary>In a report of one project suite: is no key, so the builder goes on offering what the words beside it find, and no list of projects.</summary>
    [Fact]
    public async Task In_a_report_of_one_project_the_builder_has_no_projects_to_offer()
    {
        var merged = MergeableReportMerger.Merge([Shard("text.json", Orders, "OrdersApi", Of("Messages", Test("t1", "Rejects a bad message"), Test("t2", "Handles the message")))]);
        await OpenAsync(new Uri(MergeableReportRenderer.Render(merged, Path.Combine(TempDir, "SuiteFilter_Text.html"), "One")).AbsoluteUri, "");

        Task<string[]> OptionsAsync() => Page.EvaluateAsync<string[]>("() => Array.from(document.querySelectorAll('#search-suggestions [role=option]')).map(o => o.getAttribute('aria-label'))");
        await Page.Locator("#search-button").ClickAsync();
        Assert.Equal(["status:", "tag:", "dep:", "feature:", "duration:", "is:happy"], (await OptionsAsync()).Where(o => o.EndsWith(", Narrow by", StringComparison.Ordinal)).Select(o => o.Split(',')[0]));
        await Page.Locator("#search-input").FillAsync("handles suite:");

        Assert.Equal(["Handles the message, Messages, Jump to"], (await OptionsAsync()).Where(o => o.EndsWith(", Jump to", StringComparison.Ordinal)));
    }

    private static readonly string[] OrdersTests = ["Orders Messages/Handles", "Orders Messages/Rejects", "Orders Zebras/Counts"];
    private static readonly string[] PaymentsTests = ["Paymen Apples/Weighs", "Paymen Messages/Handles"];

    [Fact]
    public async Task A_chip_shows_its_projects_scenarios_and_a_second_one_adds_its_own()
    {
        await OpenMergedAsync("SuiteFilter_Chips.html");
        Assert.Equal(6, (await ShownAsync()).Length);

        await Chip(Orders).ClickAsync();
        Assert.Equal(OrdersTests, (await ShownAsync()).Order(StringComparer.Ordinal));
        await Expect(Chip(Orders)).ToHaveAttributeAsync("aria-pressed", "true");
        Assert.Contains("3 of 6 scenarios", await Page.Locator(".filter-readout").TextContentAsync(), StringComparison.Ordinal);
        await Expect(Page.Locator(".nav-filters-toggle .filters-count")).ToHaveTextAsync("1");

        await Chip(Payments).ClickAsync();
        Assert.Equal([.. OrdersTests, .. PaymentsTests], (await ShownAsync()).Order(StringComparer.Ordinal));
        await Chip(Orders).ClickAsync();
        Assert.Equal(PaymentsTests, (await ShownAsync()).Order(StringComparer.Ordinal));

        // The project that names none has a chip too, and Alt and a right-click have no third state to go to.
        await Chip(Payments).ClickAsync();
        await Chip("No suite").ClickAsync(new() { Modifiers = [KeyboardModifier.Alt] });
        Assert.Equal(["- Messages/Handles"], await ShownAsync());
    }

    [Fact]
    public async Task The_choice_is_in_the_address_and_in_Back_and_Forward()
    {
        await OpenMergedAsync("SuiteFilter_Address.html");

        await Chip(Orders).ClickAsync();
        Assert.Equal("#suites=Orders.Tests", await HashSoonAsync("#suites=Orders.Tests"));
        await Chip(Payments).ClickAsync();
        const string both = "#suites=Orders.Tests,Payments%2C%20nightly%20%26%20Co";
        Assert.Equal(both, await HashSoonAsync(both));

        await BackAsync();
        Assert.Equal(OrdersTests, (await ShownAsync()).Order(StringComparer.Ordinal));
        await BackAsync();
        Assert.Equal(6, (await ShownAsync()).Length);
        await ForwardAsync();
        await ForwardAsync();
        Assert.Equal([.. OrdersTests, .. PaymentsTests], (await ShownAsync()).Order(StringComparer.Ordinal));
    }

    /// <summary>A comma in a project's name stays in it, and the project that names none has its own word.</summary>
    [Fact]
    public async Task A_link_opens_the_view_it_was_copied_from()
    {
        await OpenMergedAsync("SuiteFilter_Link.html", "#suites=Payments%2C%20nightly%20%26%20Co,__none__&status=Passed");

        Assert.Equal(["- Messages/Handles", .. PaymentsTests], (await ShownAsync()).Order(StringComparer.Ordinal));
        await Expect(Page.Locator(".nav-filters-toggle .filters-count")).ToHaveTextAsync("3");
    }

    /// <summary>
    /// A link to a project's tests, opened on a merge that has no report of it, showed every other project's as if they were its own. It shows none, and
    /// the row says which project was asked for until it is taken off.
    /// </summary>
    [Fact]
    public async Task A_link_to_a_project_the_report_does_not_hold_shows_none_and_names_it()
    {
        await OpenMergedAsync("SuiteFilter_Absent.html", "#suites=Stock.Tests");

        Assert.Empty(await ShownAsync());
        await Expect(Chip("Stock.Tests")).ToHaveAttributeAsync("aria-pressed", "true");
        await Expect(Chip("Stock.Tests")).ToHaveAttributeAsync("title", "This report holds no test of Stock.Tests. Click: off.");
        Assert.Equal("Stock.<wbr>Tests", await Chip("Stock.Tests").InnerHTMLAsync());
        await Expect(Page.Locator(".nav-filters-toggle .filters-count")).ToHaveTextAsync("1");
        await Expect(Page.Locator(".filters-empty")).ToBeVisibleAsync();
        // It is no project to suggest.
        await Page.Locator("#search-button").ClickAsync();
        await Page.Locator("#search-input").FillAsync("suite:");
        Assert.Equal(3, await Page.Locator("#search-suggestions .search-option-value").CountAsync());
        await Page.Keyboard.PressAsync("Escape");
        // with one it does hold, that one's
        await Chip(Orders).ClickAsync();
        Assert.Equal(OrdersTests, (await ShownAsync()).Order(StringComparer.Ordinal));

        // It goes as it is taken off, and who works with the keyboard stays in the row.
        await Chip("Stock.Tests").FocusAsync();
        await Page.Keyboard.PressAsync("Enter");
        await Expect(Chip("Stock.Tests")).ToHaveCountAsync(0);
        await Expect(Chip(Orders)).ToBeFocusedAsync();
        Assert.Equal("#suites=Orders.Tests", await HashSoonAsync("#suites=Orders.Tests"));
        await BackAsync();
        await BackAsync();
        Assert.Empty(await ShownAsync());
        await Expect(Chip("Stock.Tests")).ToHaveCountAsync(1);
        await Page.Locator(".suite-filters .group-clear").ClickAsync();
        Assert.Equal(6, (await ShownAsync()).Length);
        await Expect(Chip("Stock.Tests")).ToHaveCountAsync(0);
    }

    /// <summary>The count on Filters is of the controls, and Back can put one back that had changed nothing on show.</summary>
    [Fact]
    public async Task The_count_on_Filters_follows_Back_where_the_same_tests_stay_on_show()
    {
        await OpenMergedAsync("SuiteFilter_Count.html");
        var count = Page.Locator(".nav-filters-toggle .filters-count");
        await Page.Locator(".filtering-box .status-toggle[data-status='Passed']").ClickAsync();
        await Expect(count).ToHaveTextAsync("1");
        Assert.Equal("#status=Passed", await HashSoonAsync("#status=Passed"));

        await BackAsync();

        Assert.Equal(6, (await ShownAsync()).Length);
        await Expect(count).ToBeHiddenAsync();
    }

    /// <summary>With one project's tests on show, its failures are the ones to go through; until now the counter went through every other's behind the filter.</summary>
    [Fact]
    public async Task Next_Failure_goes_through_the_failures_on_show()
    {
        static Scenario Fails(string id, string name) => Test(id, name) with { Result = ExecutionResult.Failed, ErrorMessage = $"No {name}" };
        await OpenAsync(MergeableReportMerger.Merge(
        [
            Shard("orders.json", Orders, "OrdersApi", Of("Messages", Fails("o1", "Handles the message"), Test("o2", "Rejects a bad message"), Fails("o3", "Retries twice"))),
            Shard("payments.json", Payments, "PaymentsApi", Of("Messages", Test("p1", "Handles the message"))),
            Shard("stock.json", "Stock.Tests", "StockApi", Of("Messages", Fails("s1", "Handles the message"))),
        ]), "SuiteFilter_Failures.html");
        var (next, counter) = (Page.Locator(".jump-to-failure"), Page.Locator("#failure-counter"));
        await Expect(counter).ToHaveTextAsync("(0/3)");

        await Chip(Orders).ClickAsync();
        await Expect(counter).ToHaveTextAsync("(0/2)");
        foreach (var at in new[] { "(1/2)", "(2/2)", "(1/2)" })
        {
            await next.ClickAsync();
            await Expect(counter).ToHaveTextAsync(at);
        }

        // Payments has none, and the button says so where it stands
        await Chip(Payments).ClickAsync();
        await Chip(Orders).ClickAsync();
        await Expect(counter).ToHaveTextAsync("(0/0)");
        await Expect(next).ToHaveAttributeAsync("aria-disabled", "true");

        await Chip(Payments).ClickAsync();
        await Expect(counter).ToHaveTextAsync("(1/3)");
        await Expect(next).ToHaveAttributeAsync("aria-disabled", "false");
    }

    [Fact]
    public async Task Clear_and_Clear_All_take_it_off()
    {
        await OpenMergedAsync("SuiteFilter_Clear.html");
        var clear = Page.Locator(".suite-filters .group-clear");
        await Expect(clear).ToBeHiddenAsync();

        await Chip(Orders).ClickAsync();
        await Chip(Payments).ClickAsync();
        await clear.ClickAsync();
        Assert.Equal(6, (await ShownAsync()).Length);
        await Expect(clear).ToBeHiddenAsync();
        Assert.Equal("", await HashSoonAsync(""));

        await Chip(Orders).ClickAsync();
        await Page.Locator(".filtering-box button.export-btn", new() { HasTextString = "Clear All" }).ClickAsync();
        Assert.Equal(6, (await ShownAsync()).Length);
        await Expect(Chip(Orders)).ToHaveAttributeAsync("aria-pressed", "false");
    }

    /// <summary>It goes with the other filters: a scenario shows where every one of them leaves it.</summary>
    [Fact]
    public async Task It_combines_with_the_filter_field_and_suite_colon_is_the_same_question()
    {
        await OpenMergedAsync("SuiteFilter_Field.html");

        await Chip(Orders).ClickAsync();
        await FillSearchBar("handles");
        Assert.Equal(["Orders Messages/Handles"], await ShownAsync());
        await Chip(Orders).ClickAsync();
        Assert.Equal(3, (await ShownAsync()).Length);

        await FillSearchBar("suite:payments");
        Assert.Equal(PaymentsTests, (await ShownAsync()).Order(StringComparer.Ordinal));
        await FillSearchBar("-suite:payments -suite:\"no suite\"");
        Assert.Equal(OrdersTests, (await ShownAsync()).Order(StringComparer.Ordinal));
        await Expect(Page.Locator("#searchbar")).Not.ToHaveClassAsync("kron-q-bad");
    }

    [Fact]
    public async Task The_search_suggests_and_counts_the_projects()
    {
        await OpenMergedAsync("SuiteFilter_Search.html");
        await Page.Locator("#search-button").ClickAsync();
        Task<string[]> Options() => Page.EvaluateAsync<string[]>("() => Array.from(document.querySelectorAll('#search-suggestions [role=option]')).map(o => o.getAttribute('aria-label'))");

        Assert.Contains("suite:, The test project the scenario is from, Narrow by", await Options());
        await Page.Locator("#search-input").FillAsync("suite:");
        Assert.Equal(["suite:Orders.Tests, 3 scenarios, Suites", "suite:\"Payments, nightly & Co\", 2 scenarios, Suites", "suite:\"no suite\", 1 scenario, Suites"],
            (await Options()).Where(o => o.EndsWith(", Suites", StringComparison.Ordinal)));

        await FillSearchBar("handles", toSearchTab: true);
        var facet = Page.Locator("#panel-search .search-side-link", new() { HasTextString = "Orders.Tests" });
        await facet.ClickAsync();
        await Page.WaitForFunctionAsync("() => search_query() === 'handles suite:Orders.Tests' && document.querySelectorAll('#panel-search .search-result').length === 1", null, new() { PollingInterval = 200 });
        Assert.Equal("Orders.Tests", await Page.Locator("#panel-search .search-result-head .feature-suite").TextContentAsync());
    }

    private Task<string[]> SidebarAsync() => Page.EvaluateAsync<string[]>("""
        () => { const heading = Array.from(document.querySelectorAll('#panel-search .search-side-heading')).find(h => h.textContent === 'Suites');
            return heading ? Array.from(heading.nextElementSibling.querySelectorAll('.search-side-link')).map(b => b.querySelector('.search-side-name').textContent + ' ' + b.querySelector('.search-side-count').textContent + (b.getAttribute('aria-pressed') === 'true' ? ' on' : '')) : []; }
        """);

    private Task QueryAsync(string query, int results) => Page.WaitForFunctionAsync(
        "([query, results]) => search_query() === query && document.querySelectorAll('#panel-search .search-result').length === results", new object[] { query, results }, new() { PollingInterval = 200 });

    /// <summary>A row of the sidebar is one project and counts its own, where another's name begins with it, holds a comma or a quote.</summary>
    [Fact]
    public async Task A_row_of_the_sidebar_is_one_projects()
    {
        await OpenProjectsAsync("SuiteFilter_Sidebar.html", ("Shop.Tests", 3), ("Shop.Tests.EndToEnd", 2), ("Payments, nightly", 1), ("Say \"it\"", 1));

        await FillSearchBar("handles", toSearchTab: true);
        await QueryAsync("handles", 7);
        Assert.Equal(["Shop.Tests 3", "Shop.Tests.EndToEnd 2", "Payments, nightly 1", "Say \"it\" 1"], await SidebarAsync());

        foreach (var (suite, written, results) in new[] { ("Shop.Tests", "Shop.Tests", 3), ("Payments, nightly", "\"Payments, nightly\"", 1), ("Say \"it\"", "\"Say it\"", 1) })
        {
            var row = Page.Locator("#panel-search .search-side-link", new() { Has = Page.GetByText(suite, new() { Exact = true }) });
            await row.ClickAsync();
            await QueryAsync($"handles suite:{written}", results);
            Assert.Equal([$"{suite} {results} on"], await SidebarAsync());
            await row.ClickAsync();
            await QueryAsync("handles", 7);
        }

        // Several are one row, with what they keep.
        await FillSearchBar("handles suite:shop.tests.endtoend,payments", toSearchTab: true);
        await QueryAsync("handles suite:shop.tests.endtoend,payments", 3);
        Assert.Equal(["shop.tests.endtoend,payments 3 on", "Shop.Tests.EndToEnd 2", "Payments, nightly 1"], await SidebarAsync());
    }

    /// <summary>Names that begin alike differ at their ends, so none is cut where it is chosen by: a chip, a row of the sidebar, a suggestion.</summary>
    [Theory]
    [InlineData(1400)]
    [InlineData(390)]
    public async Task A_long_name_is_read_to_its_end(int width)
    {
        const string start = "Contoso.Commerce.Fulfilment.WarehouseManagement.", oneWord = "ContosoCommerceFulfilmentWarehouseManagementReturnsIntegrationTests";
        await Page.SetViewportSizeAsync(width, 800);
        await OpenProjectsAsync($"SuiteFilter_Long_{width}.html", (start + "Orders.Component.Tests", 2), (start + "Orders.Integration.Tests", 1), (start + "Payments.Component.Tests", 1), (oneWord, 1));
        // An element is cut where what it holds is wider or higher than it is.
        Task<string[]> CutAsync(string selector) => Page.EvaluateAsync<string[]>(
            "sel => { const all = Array.from(document.querySelectorAll(sel)).filter(e => e.getClientRects().length); return all.length < 3 ? ['only ' + all.length + ' of ' + sel] : all.filter(e => e.scrollWidth > e.clientWidth + 1 || e.scrollHeight > e.clientHeight + 2).map(e => e.textContent); }", selector);

        Assert.Empty(await CutAsync(".filtering-box .suite-toggle"));

        await Page.Locator("#search-button").ClickAsync();
        await Page.Locator("#search-input").FillAsync("suite:");
        Assert.Empty(await CutAsync("#search-suggestions .search-option-value .search-option-label"));
        Assert.Empty(await CutAsync("#search-suggestions .search-option-value .search-option-detail"));
        // Where a name takes two lines it goes on after a dot, as on its card, and never inside a word: the lines of the names with dots, but each one's last.
        Task<string[]> LinesAsync(string selector) => Page.EvaluateAsync<string[]>("""
            selector => Array.from(document.querySelectorAll(selector)).filter(name => name.textContent.includes('.')).flatMap(name => {
                const lines = []; let top = null, line = '';
                const walk = document.createTreeWalker(name, NodeFilter.SHOW_TEXT);
                while (walk.nextNode()) for (let i = 0; i < walk.currentNode.length; i++) {
                    const r = document.createRange(); r.setStart(walk.currentNode, i); r.setEnd(walk.currentNode, i + 1);
                    const y = Math.round(r.getBoundingClientRect().top);
                    if (top !== null && Math.abs(y - top) > 4) { lines.push(line); line = ''; }
                    top = y; line += walk.currentNode.data[i];
                }
                return lines;
            })
            """, selector);
        Assert.All(await LinesAsync("#search-suggestions .search-option-value .search-option-label"), line => Assert.EndsWith(".", line, StringComparison.Ordinal));
        await Page.Keyboard.PressAsync("Escape");

        await FillSearchBar("handles", toSearchTab: true);
        await QueryAsync("handles", 5);
        if (width > 1000)
        {
            Assert.Empty(await CutAsync("#panel-search .search-side-name"));
            var lines = await LinesAsync("#panel-search .search-side-name.wraps");
            Assert.NotEmpty(lines);
            Assert.All(lines, line => Assert.EndsWith(".", line, StringComparison.Ordinal));
        }
        Assert.True(await Page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth <= window.innerWidth"), "the page scrolls sideways");
    }

    /// <summary>Two names that differ in the case of a letter are two projects.</summary>
    [Fact]
    public async Task Sort_by_suite_keeps_two_projects_apart_whose_names_differ_in_case_alone()
    {
        await OpenAsync(MergeableReportMerger.Merge(
        [
            Shard("upper.json", "Orders.Tests", "OrdersApi", Of("Apples", Test("u1", "Weighs")), Of("Cherries", Test("u2", "Weighs"))),
            Shard("lower.json", "orders.tests", "StockApi", Of("Bananas", Test("l1", "Weighs")), Of("Dates", Test("l2", "Weighs"))),
        ]), "SuiteFilter_SortCase.html");

        await Page.Locator("#features-sort").SelectOptionAsync("suite");

        Assert.Equal(["Orders.Tests Apples", "Orders.Tests Cherries", "orders.tests Bananas", "orders.tests Dates"], await Page.EvaluateAsync<string[]>("""
            () => Array.from(document.querySelectorAll('#report-content > details.feature')).sort((a, b) => (parseInt(a.style.order, 10) || 0) - (parseInt(b.style.order, 10) || 0))
                .map(f => f.getAttribute('data-suite') + ' ' + f.querySelector('summary').firstChild.nodeValue.trim())
            """));

        // A query tells no case, so to the search the two are one: one row, which counts what its click keeps.
        await FillSearchBar("weighs", toSearchTab: true);
        await QueryAsync("weighs", 4);
        Assert.Equal(["Orders.Tests 4"], (await SidebarAsync()).Select(row => row.Replace("orders.tests", "Orders.Tests", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task Sort_by_suite_puts_each_projects_features_together()
    {
        await OpenMergedAsync("SuiteFilter_Sort.html");
        Task<string[]> Order() => Page.EvaluateAsync<string[]>("""
            () => Array.from(document.querySelectorAll('#report-content > details.feature')).sort((a, b) => (parseInt(a.style.order, 10) || 0) - (parseInt(b.style.order, 10) || 0))
                .map(f => (f.getAttribute('data-suite') || '-').substring(0, 6) + ' ' + f.querySelector('summary').firstChild.nodeValue.trim())
            """);
        Assert.Equal(["Paymen Apples", "- Messages", "Orders Messages", "Paymen Messages", "Orders Zebras"], await Order());

        await Page.Locator("#features-sort").SelectOptionAsync("suite");

        Assert.Equal(["Orders Messages", "Orders Zebras", "Paymen Apples", "Paymen Messages", "- Messages"], await Order());
        await Page.Locator("#features-sort").SelectOptionAsync("order");
        Assert.Equal(["Paymen Apples", "- Messages", "Orders Messages", "Paymen Messages", "Orders Zebras"], await Order());
    }

    /// <summary>What #153 asks for: with one project chosen, the Components tab's Filtered view draws what that project's tests called.</summary>
    [Fact]
    public async Task The_component_diagram_of_one_project_is_a_chip_away()
    {
        await OpenMergedAsync("SuiteFilter_Components.html");
        await Chip(Payments).ClickAsync();
        await OpenReportTabAsync("components");
        await Page.Locator("#panel-components button", new() { HasTextString = "Filtered" }).First.ClickAsync();

        await Page.WaitForFunctionAsync("""
            () => {
                const svg = document.querySelector("#component-diagram [data-diagram-type='plantuml'] svg");
                const text = svg ? svg.textContent : '';
                return text.includes('PaymentsApi') && !text.includes('OrdersApi') && !text.includes('StockApi');
            }
            """, null, new() { Timeout = 30000, PollingInterval = 200 });
    }

    [Fact]
    public async Task On_a_phone_the_row_wraps_inside_the_page()
    {
        await OpenMergedAsync("SuiteFilter_Phone.html");
        await Page.SetViewportSizeAsync(390, 800);
        await OpenFilterRowsAsync();

        Assert.True(await Page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth <= window.innerWidth"), "the page scrolls sideways");
        var chips = await Page.EvaluateAsync<double[][]>("() => Array.from(document.querySelectorAll('.suite-toggle')).map(c => { const r = c.getBoundingClientRect(); return [r.right, r.height]; })");
        Assert.All(chips, c => Assert.True(c[0] <= 390 && c[1] >= 36, $"a chip ends at {c[0]} px and is {c[1]} px high"));
    }
}
