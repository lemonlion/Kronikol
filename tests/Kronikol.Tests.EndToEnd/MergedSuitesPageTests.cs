using System.Text.RegularExpressions;
using Microsoft.Playwright;
using Kronikol.History;
using Kronikol.Reports;
using Kronikol.Reports.Merge;

namespace Kronikol.Tests.EndToEnd;

/// <summary>
/// The page of a merged report of several test projects (#152, plans/MERGED_SUITES_PLAN.md 5.5, T17 to T19): three projects each
/// have a feature Messages with a test Handles the message, so wherever the page names a feature it says whose it is, a link from a
/// project's own report opens that project's test, and the search, its suggestions and the CSV tell them apart. The page of one
/// project says nothing of it. What the markup holds without a browser is <c>MergedSuitesLabelsTests</c>'.
/// </summary>
[Collection(PlaywrightCollections.Reports)]
public class MergedSuitesPageTests : PlaywrightTestBase
{
    private const string Orders = "Orders.Tests", Payments = "Payments.Tests", Unnamed = "no suite";
    private static readonly DateTime T0 = new(2026, 12, 1, 9, 0, 0, DateTimeKind.Utc);

    public MergedSuitesPageTests(PlaywrightFixture fixture) : base(fixture) { }

    private static Scenario Test(string name, bool failed = false, int ms = 100) => new()
    {
        Id = Guid.NewGuid().ToString("N"), DisplayName = name, Duration = TimeSpan.FromMilliseconds(ms),
        Result = failed ? ExecutionResult.Failed : ExecutionResult.Passed, ErrorMessage = failed ? "Expected 201 but found 500" : null,
    };

    private static Feature Of(string name, params Scenario[] scenarios) => new() { DisplayName = name, Scenarios = scenarios };

    /// <summary>A project's data file and the page of its own run.</summary>
    private (string Data, string Page) Project(string folder, string? suite, params Feature[] features)
    {
        var target = Directory.CreateDirectory(Path.Combine(TempDir, folder)).FullName;
        var data = Path.Combine(target, "TestRunReport.json");
        File.WriteAllText(data, ReportGenerator.GenerateMergeableReportJson(features, T0, T0.AddMinutes(1), null, null, null, null,
            WholeTestFlowVisualization.None, null, suite: suite));
        var page = ReportGenerator.GenerateHtmlReport([], features, T0, T0.AddMinutes(1), null, Path.Combine(target, "TestRunReport.html"), folder, true,
            diagramFormat: DiagramFormat.PlantUml, plantUmlRendering: PlantUmlRendering.BrowserJs, suite: suite);
        return (data, new Uri(page).AbsoluteUri);
    }

    private static Feature[] OrdersTests(string prefix = "") =>
    [
        Of("Messages", Test(prefix + "Handles the message", failed: true, ms: 143), Test(prefix + "Rejects a bad message", ms: 90)),
        Of("Reorders", Test(prefix + "Places an order again", ms: 40)),
    ];

    private string Merge(string fileName, HistoryOf? history, params string[] data)
    {
        var merged = MergeableReportMerger.Merge([.. data.Select(MergeableReportReader.ReadFile)]);
        var path = MergeableReportRenderer.Render(merged, Path.Combine(TempDir, fileName), "Combined", new ReportConfigurationOptions { ShowScenarioHistory = history is not null },
            history?.Invoke(merged));
        File.Copy(path, Path.Combine(OutputDir, fileName), true);
        return new Uri(path).AbsoluteUri;
    }

    private delegate HistoryVerdicts HistoryOf(MergeableReport merged);

    /// <summary>Orders, Payments and a project that names no suite, merged.</summary>
    private string ThreeProjects(string fileName, HistoryOf? history = null) => Merge(fileName, history,
        Project("orders", Orders, OrdersTests()).Data,
        Project("payments", Payments, Of("Messages", Test("Handles the message", ms: 287))).Data,
        Project("unnamed", null, Of("Messages", Test("Handles the message", ms: 507))).Data);

    /// <summary>Orders' tests split over two runners, merged.</summary>
    private string OneProject(string fileName) => Merge(fileName, null,
        Project("orders-1", Orders, OrdersTests()).Data, Project("orders-2", Orders, Of("Messages", Test("Retries twice", ms: 30))).Data);

    private async Task OpenAsync(string url, int width = 1280, int height = 800)
    {
        await Page.SetViewportSizeAsync(width, height);
        await Page.GotoReportAsync(url);
        await Page.Locator("details.feature").First.WaitForAsync();
        await TwoAnimationFramesAsync(Page);
    }

    private Task<string[]> TextsAsync(string selector) => Page.EvaluateAsync<string[]>(
        "sel => Array.from(document.querySelectorAll(sel)).filter(e => e.getClientRects().length).map(e => e.textContent.replace(/\\s+/g, ' ').trim())", selector);

    // ─── Whose a feature is ────────────────────────────────────

    [Fact]
    public async Task Every_place_that_names_a_feature_shows_whose_it_is()
    {
        await OpenAsync(ThreeProjects("SuitesNamed.html"));

        Assert.Equal([Unnamed, Orders, Payments, Orders], await TextsAsync("details.feature > summary .feature-suite"));
        // Beside the name, on its line, and quieter than it.
        var drawn = await Page.EvaluateAsync<double[]>("""
            () => {
                const summary = document.querySelectorAll('details.feature > summary')[1], label = summary.querySelector('.feature-suite');
                const name = document.createRange(); name.selectNodeContents(summary.firstChild);
                const n = name.getBoundingClientRect(), l = label.getBoundingClientRect();
                return [l.left - n.right, Math.abs((l.top + l.bottom) / 2 - (n.top + n.bottom) / 2), parseFloat(getComputedStyle(summary).fontSize) - parseFloat(getComputedStyle(label).fontSize),
                    getComputedStyle(summary).color === getComputedStyle(label).color ? 1 : 0];
            }
            """);
        Assert.InRange(drawn[0], 4, 20);
        Assert.InRange(drawn[1], 0, 6);
        Assert.True(drawn[2] > 0, $"the label is {drawn[2]} px smaller than the name");
        Assert.Equal(0, drawn[3]);

        await Page.Locator(".view-switch .view-btn[data-view='summary']").ClickAsync();
        await Page.Locator("#features-table-view").WaitForAsync(new() { State = WaitForSelectorState.Visible });
        Assert.Equal([$"Messages {Unnamed}", $"Messages {Orders}", $"Messages {Payments}", $"Reorders {Orders}"], await TextsAsync("#features-table-view tbody tr td:first-child"));
    }

    /// <summary>An assembly's name can be long, and a page that scrolls sideways hides what is at its right edge.</summary>
    [Fact]
    public async Task A_long_suite_name_does_not_widen_the_page_on_a_phone()
    {
        const string suite = "Contoso.Enterprise.FulfilmentAndLogistics.OrderManagement.MessageHandlers.Api.Component.Tests";
        var url = Merge("SuitesPhone.html", null, Project("long", suite, OrdersTests()).Data, Project("payments", Payments, Of("Messages", Test("Handles the message"))).Data);
        await OpenAsync(url, 390, 800);

        Assert.Equal(suite, (await TextsAsync("details.feature > summary .feature-suite"))[0]);
        Assert.True(await Page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth <= window.innerWidth"), "the page scrolls sideways");
        var right = await Page.EvaluateAsync<double>("() => Math.max(...Array.from(document.querySelectorAll('.feature-suite')).filter(e => e.getClientRects().length).map(e => e.getBoundingClientRect().right))");
        Assert.True(right <= 390, $"a suite's name ends at {right} px of 390");
    }

    // ─── A link from a project's own report (T18) ──────────────

    /// <summary>A table's column gets as narrow as its words allow, and a name that may break anywhere allows everything: "Shop.Ac counts.Ap i".</summary>
    [Fact]
    public async Task On_a_phone_a_suites_name_goes_on_after_a_dot_and_no_word_of_its_table_is_cut()
    {
        const string accounts = "Shop.Accounts.Api.ComponentTests", billing = "Shop.Billing.Api.ComponentTests";
        await OpenAsync(Merge("SuitesPhoneTables.html", AgainstEarlierRuns, Project("accounts", accounts, OrdersTests()).Data, Project("billing", billing, Of("Messages", Test("Handles the message"))).Data), 390, 800);

        // Every piece of a name up to a dot, and every word, that stands on two lines.
        Task<string[]> CutAsync(string cells) => Page.EvaluateAsync<string[]>("""
            sel => {
                const cut = [];
                for (const cell of document.querySelectorAll(sel)) {
                    const walker = document.createTreeWalker(cell, NodeFilter.SHOW_TEXT);
                    for (let node = walker.nextNode(); node; node = walker.nextNode())
                        for (const word of node.data.matchAll(/[^\s.]+\.?/g)) {
                            const range = document.createRange(); range.setStart(node, word.index); range.setEnd(node, word.index + word[0].length);
                            if (new Set(Array.from(range.getClientRects()).map(r => Math.round(r.top))).size > 1) cut.push(word[0]);
                        }
                }
                return cut;
            }
            """, cells);

        await Page.Locator(".view-switch .view-btn[data-view='summary']").ClickAsync();
        await Page.Locator("#features-table-view").WaitForAsync(new() { State = WaitForSelectorState.Visible });
        Assert.Equal($"Messages {accounts}", (await TextsAsync("#features-table-view tbody tr td:first-child"))[0]);
        Assert.Empty(await CutAsync("#features-table-view tbody tr td:first-child"));

        await OpenReportTabAsync("history");
        Assert.Equal([accounts, billing], await TextsAsync(".history-suites tbody td:first-child"));
        Assert.Empty(await CutAsync(".history-suites th, .history-suites td"));
        // Where a table is wider than the card, the table scrolls and not the page.
        Assert.Equal("auto", await Page.Locator(".history-suites").EvaluateAsync<string>("t => getComputedStyle(t.parentElement).overflowX"));
        Assert.True(await Page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth <= window.innerWidth"), "the page scrolls sideways");
    }

    [Fact]
    public async Task A_link_from_a_projects_own_report_opens_that_projects_test()
    {
        var own = new Dictionary<string, string>
        {
            [Orders] = Project("orders", Orders, OrdersTests()).Page,
            [Payments] = Project("payments", Payments, Of("Messages", Test("Handles the message", ms: 287))).Page,
        };
        var merged = ThreeProjects("SuitesLinks.html");

        foreach (var (suite, page) in own)
        {
            await Page.GotoReportAsync(page);
            await Page.Locator("details.feature").First.WaitForAsync();
            var link = (await Page.Locator(".timeline-label", new() { HasTextString = "Handles the message" }).First.GetAttributeAsync("href"))!;
            Assert.StartsWith("#sid-", link, StringComparison.Ordinal);

            await Page.GotoReportAsync(merged + link);
            await Page.WaitForFunctionAsync("sid => document.querySelector(`details.scenario[data-stable-id='${sid}']`)?.open === true", link["#sid-".Length..], new() { PollingInterval = 200 });

            Assert.Equal([suite], await Page.EvaluateAsync<string[]>("() => Array.from(document.querySelectorAll('details.scenario[open]')).map(s => s.closest('details.feature').getAttribute('data-suite'))"));
        }
    }

    // ─── The search ────────────────────────────────────────────

    private async Task SearchAsync(string query, int results)
    {
        await FillSearchBar(query, toSearchTab: true);
        await Page.WaitForFunctionAsync("n => document.querySelectorAll('#panel-search .search-result:not(.search-nothing)').length === n && !document.querySelector('#panel-search .search-progress:not([hidden])')",
            results, new() { PollingInterval = 200 });
    }

    [Fact]
    public async Task A_search_result_says_whose_it_is_and_a_suites_name_is_nothing_to_find()
    {
        await OpenAsync(ThreeProjects("SuitesSearch.html"));

        await SearchAsync("handles", 3);
        string[] suites = [Unnamed, Orders, Payments];
        Assert.Equal(suites.Select(s => $"Messages{s} / Handles the message"),
            (await TextsAsync("#panel-search .search-result-head")).Select(t => Regex.Replace(t, @"^\W+|\s*\d+ ms$", "")));

        // Three features of one name are three cards, each with its own.
        await Page.Locator("#panel-search .search-side-link", new() { HasTextString = "Features" }).First.ClickAsync();
        await Page.Locator("#panel-search .search-feature").First.WaitForAsync();
        Assert.Equal(suites.Select(s => $"Messages{s}"), await TextsAsync("#panel-search .search-feature .search-result-head"));

        // Held by the projects' names alone.
        await FillSearchBar("payments", toSearchTab: true);
        await Page.Locator("#panel-search .search-nothing").WaitForAsync();
        await OpenReportTabAsync("features");
        await FillSearchBar("payments");
        await Page.WaitForFunctionAsync("() => Array.from(document.querySelectorAll('details.scenario')).every(s => s.style.display === 'none')", null, new() { PollingInterval = 200 });
    }

    /// <summary>Two features of one name are two cards, so the rest of one's tests is shown without the other's.</summary>
    [Fact]
    public async Task The_rest_of_what_matched_in_a_feature_is_shown_for_one_projects_alone()
    {
        static Feature Seven() => Of("Messages", [.. Enumerable.Range(1, 7).Select(n => Test($"Handles message {n}"))]);
        await OpenAsync(Merge("SuitesMore.html", null, Project("orders", Orders, Seven()).Data, Project("payments", Payments, Seven()).Data));
        // Ten results a page.
        await SearchAsync("handles", 10);
        await Page.Locator("#panel-search .search-side-link", new() { HasTextString = "Features" }).First.ClickAsync();
        var cards = Page.Locator("#panel-search .search-feature");
        await cards.First.WaitForAsync();

        await cards.First.Locator(".search-lines-more").ClickAsync();
        await Page.WaitForFunctionAsync("() => document.querySelectorAll('#panel-search .search-feature-row').length > 10", null, new() { PollingInterval = 200 });

        var rows = await Page.EvaluateAsync<int[]>("() => Array.from(document.querySelectorAll('#panel-search .search-feature')).map(c => c.querySelectorAll('.search-feature-row').length)");
        Assert.Equal(new[] { 7, 5 }, rows);
        Assert.Equal(["Show less", "Show 2 more"], await TextsAsync("#panel-search .search-feature .search-lines-more"));
    }

    private async Task<string[]> SuggestedAsync(string typed)
    {
        if (!await Page.EvaluateAsync<bool>("() => document.getElementById('search-dialog').open"))
            await Page.Locator("#search-button").ClickAsync();
        await Page.Locator("#search-input").FillAsync(typed);
        return await Page.EvaluateAsync<string[]>("() => Array.from(document.querySelectorAll('#search-suggestions [role=option]')).map(o => o.getAttribute('aria-label'))");
    }

    [Fact]
    public async Task The_search_box_tells_the_projects_features_apart()
    {
        await OpenAsync(ThreeProjects("SuitesBuilder.html"));

        var jump = await SuggestedAsync("message");
        Assert.Equal([$"Handles the message, Messages ({Unnamed}), Jump to", $"Handles the message, Messages ({Orders}), Jump to", $"Rejects a bad message, Messages ({Orders}), Jump to", $"Handles the message, Messages ({Payments}), Jump to",
            $"Messages, {Unnamed} · 1 scenario, Jump to", $"Messages, {Orders} · 2 scenarios, Jump to", $"Messages, {Payments} · 1 scenario, Jump to"],
            jump.Where(o => o.EndsWith(", Jump to", StringComparison.Ordinal)));

        static string[] Features(string[] options) => [.. options.Where(o => o.EndsWith(", Features", StringComparison.Ordinal))];
        Assert.Equal([$"feature:\"Messages ({Unnamed})\", 1 scenario, Features", $"feature:\"Messages ({Orders})\", 2 scenarios, Features", $"feature:\"Messages ({Payments})\", 1 scenario, Features"],
            Features(await SuggestedAsync("feature:mes")));
        Assert.Equal([$"feature:\"Messages ({Orders})\", 2 scenarios, Features"], Features(await SuggestedAsync("feature:\"messages (ord")));
        // The one whose name holds the word, and none for its suite's.
        Assert.Equal([$"feature:\"Reorders ({Orders})\", 1 scenario, Features"], Features(await SuggestedAsync("feature:orders")));
        Assert.Empty(Features(await SuggestedAsync("feature:payments")));

        // The value chosen is read as it is written.
        await SuggestedAsync("feature:mes");
        await Page.Locator("#search-suggestions [role='option']", new() { HasTextString = Payments }).ClickAsync();
        await Page.Locator("#search-input").PressAsync("Enter");
        await Page.WaitForFunctionAsync("() => document.querySelectorAll('#panel-search .search-result').length === 1", null, new() { PollingInterval = 200 });
        Assert.Equal([Payments], await TextsAsync("#panel-search .search-result-head .feature-suite"));
    }

    /// <summary>What begins a word of a feature's name comes before what is inside one, and a word of its suite's name is no word of it.</summary>
    [Fact]
    public async Task A_suggestion_is_ranked_by_the_features_name_and_not_by_its_projects()
    {
        await OpenAsync(Merge("SuitesRank.html", null, Project("orders", Orders, OrdersTests()).Data, Project("payments", Payments, Of("Small orders", Test("Takes a small order"))).Data));

        Assert.Equal([$"feature:\"Small orders ({Payments})\", 1 scenario, Features", $"feature:\"Reorders ({Orders})\", 1 scenario, Features"],
            (await SuggestedAsync("feature:orders")).Where(o => o.EndsWith(", Features", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task Search_in_this_feature_searches_the_one_projects()
    {
        await OpenAsync(ThreeProjects("SuitesScoped.html"));
        // The reader is in Orders' Messages: the arrow keys picked a test of it.
        await Page.Locator("details.feature[data-suite='Orders.Tests'] > summary").First.ClickAsync();
        await Page.EvaluateAsync("() => document.querySelector(\"details.feature[data-suite='Orders.Tests'] details.scenario\").classList.add('scenario-focused')");

        var options = await SuggestedAsync("message");
        Assert.Contains($"feature:\"Messages ({Orders})\" message, Search in this feature", options);
        await Page.Locator("#search-suggestions .search-option-scope").ClickAsync();
        await Page.WaitForFunctionAsync("() => document.querySelectorAll('#panel-search .search-result').length === 2", null, new() { PollingInterval = 200 });

        Assert.Equal([Orders, Orders], await TextsAsync("#panel-search .search-result-head .feature-suite"));
    }

    // ─── The CSV (T19) ─────────────────────────────────────────

    private async Task<string[]> ExportCsvAsync()
    {
        var download = await Page.RunAndWaitForDownloadAsync(() => PressBoxExportAsync(Page, "Export Filtered CSV"));
        var path = Path.Combine(TempDir, $"export_{Guid.NewGuid():N}.csv");
        await download.SaveAsAsync(path);
        return (await File.ReadAllTextAsync(path)).Split('\n');
    }

    [Fact]
    public async Task The_CSV_has_whose_each_test_is_in_a_column_after_the_others()
    {
        await OpenAsync(ThreeProjects("SuitesCsv.html"));

        Assert.Equal(
        [
            "Feature,Scenario,Status,Duration,Suite",
            "\"Messages\",\"Handles the message\",\"Passed\",\"507\",\"\"",
            "\"Messages\",\"Handles the message\",\"Failed\",\"143\",\"Orders.Tests\"",
            "\"Messages\",\"Rejects a bad message\",\"Passed\",\"90\",\"Orders.Tests\"",
            "\"Messages\",\"Handles the message\",\"Passed\",\"287\",\"Payments.Tests\"",
            "\"Reorders\",\"Places an order again\",\"Passed\",\"40\",\"Orders.Tests\"",
        ], await ExportCsvAsync());

        await FillSearchBar($"feature:\"Messages ({Payments})\"");
        await Page.WaitForFunctionAsync("() => Array.from(document.querySelectorAll('details.scenario')).filter(s => s.style.display !== 'none').length === 1", null, new() { PollingInterval = 200 });
        Assert.Equal(["Feature,Scenario,Status,Duration,Suite", "\"Messages\",\"Handles the message\",\"Passed\",\"287\",\"Payments.Tests\""], await ExportCsvAsync());
        Assert.EndsWith("status, duration in milliseconds and suite", await Page.Locator("button.export-btn", new() { HasTextString = "CSV" }).GetAttributeAsync("title"), StringComparison.Ordinal);
    }

    // ─── The sort ──────────────────────────────────────────────

    /// <summary>By the feature's name, whosever it is: with the suite read as part of it, one project's "Messages API" stood between two projects' "Messages".</summary>
    [Fact]
    public async Task Sorting_by_feature_keeps_the_features_of_one_name_together()
    {
        await OpenAsync(Merge("SuitesSort.html", null,
            Project("alpha", "Alpha.Tests", Of("Messages", Test("Handles the message")), Of("Messages API", Test("Answers"))).Data,
            Project("zeta", "Zeta.Tests", Of("Messages", Test("Handles the message"))).Data));

        await Page.Locator("#features-sort").SelectOptionAsync(new SelectOptionValue { Label = "Feature A–Z" });
        Assert.Equal(["Messages Alpha.Tests", "Messages Zeta.Tests", "Messages API Alpha.Tests"], await TextsAsync("details.feature > summary"));

        await Page.Locator(".view-switch .view-btn[data-view='summary']").ClickAsync();
        await Page.Locator("#features-table-view").WaitForAsync(new() { State = WaitForSelectorState.Visible });
        await Page.Locator("#features-table-view th", new() { HasTextString = "Feature" }).First.ClickAsync();
        var sorted = (await TextsAsync("#features-table-view tbody tr td:first-child")).Select(name => name[..name.LastIndexOf(' ')]).ToArray();
        Assert.True(sorted is ["Messages", "Messages", "Messages API"] or ["Messages API", "Messages", "Messages"], string.Join(", ", sorted));
    }

    // ─── The History tab ───────────────────────────────────────

    /// <summary>Six earlier runs of each project, all passed, and this one, in which Orders' test failed.</summary>
    private HistoryVerdicts AgainstEarlierRuns(MergeableReport merged)
    {
        var ledger = Path.Combine(TempDir, "ledger-" + Guid.NewGuid().ToString("N")[..8], "history.jsonl");
        var at = new DateTimeOffset(merged.EndTime);
        var (runs, row) = (new Dictionary<string, (List<Feature> Features, List<int> Rows)>(), 0);
        foreach (var feature in merged.Features)
        {
            if (!runs.TryGetValue(feature.Suite ?? "", out var its)) runs[feature.Suite ?? ""] = its = ([], []);
            its.Features.Add(feature);
            its.Rows.AddRange(Enumerable.Range(row, feature.Scenarios.Length));
            row += feature.Scenarios.Length;
        }
        var suites = new List<SuiteRun>();
        foreach (var (suite, its) in runs)
        {
            var built = HistoryRunBuilder.Build([.. its.Features], [], suite.Length > 0 ? suite : null, null, at, new HistoryBuildOptions(), "e2e:99:1");
            var count = built.Run.Results.Length;
            for (var i = 0; i < 6; i++)
                Assert.Equal(HistoryAppendOutcome.Appended, HistoryLedgerWriter.Append(ledger, built.Roster, built.Run with
                {
                    Id = $"e2e:{i + 1}:1", At = at.AddHours(i - 6), Results = new string('P', count), Errors = new string?[count], ErrorText = new Dictionary<string, string>(),
                }, "5.37.0").Outcome);
            suites.Add(new SuiteRun(new HistoryFragment(HistoryFormat.Version, built.Roster, built.Run, built.Shapes), its.Rows));
        }
        return HistorySuites.Analyse(HistoryLedgerReader.Read(ledger, 50).Ledger!, suites, new HistoryAnalysisOptions { MinRuns = 3 });
    }

    [Fact]
    public async Task The_history_says_what_each_projects_own_report_says_and_its_rows_go_to_that_projects_test()
    {
        await OpenAsync(ThreeProjects("SuitesHistory.html", AgainstEarlierRuns));
        await OpenReportTabAsync("history");

        Assert.Equal(["(no suite) | 1 passed | nothing changed (against 6 earlier runs on local)", $"{Orders} | 2 passed, 1 failed | 1 broke (against 6 earlier runs on local)", $"{Payments} | 1 passed | nothing changed (against 6 earlier runs on local)"],
            await Page.EvaluateAsync<string[]>("() => Array.from(document.querySelectorAll('.history-suites tbody tr')).filter(r => r.getClientRects().length).map(r => Array.from(r.cells).map(c => c.textContent.trim()).join(' | '))"));
        var broke = Page.Locator("#panel-history a[href^='#sid-']", new() { HasTextString = "Handles the message" }).First;
        await broke.ClickAsync();
        await Page.WaitForFunctionAsync("() => document.querySelectorAll('details.scenario[open]').length === 1", null, new() { PollingInterval = 200 });
        Assert.Equal(Orders, await Page.Locator("details.scenario[open]").EvaluateAsync<string>("s => s.closest('details.feature').getAttribute('data-suite')"));
    }

    // ─── One project ───────────────────────────────────────────

    [Fact]
    public async Task A_page_of_one_project_names_no_suite()
    {
        await OpenAsync(OneProject("SuitesOne.html"));

        Assert.Equal(2, await Page.Locator("details.feature").CountAsync());
        var options = await SuggestedAsync("message");
        Assert.Contains("Messages, 3 scenarios, Jump to", options);
        Assert.Contains("Handles the message, Messages, Jump to", options);
        Assert.Contains("feature:Messages, 3 scenarios, Features", await SuggestedAsync("feature:mes"));
        await Page.Keyboard.PressAsync("Escape");
        await SearchAsync("handles", 1);
        Assert.Equal(0, await Page.Locator(".feature-suite").CountAsync());
        await OpenReportTabAsync("features");
        Assert.Equal("Feature,Scenario,Status,Duration", (await ExportCsvAsync())[0]);
        Assert.EndsWith("status and duration in milliseconds", await Page.Locator("button.export-btn", new() { HasTextString = "CSV" }).GetAttributeAsync("title"), StringComparison.Ordinal);
    }
}
