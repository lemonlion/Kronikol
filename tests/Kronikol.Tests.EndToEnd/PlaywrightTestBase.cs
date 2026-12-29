using Microsoft.Playwright;

namespace Kronikol.Tests.EndToEnd;

/// <summary>
/// Base class for all report-level Playwright tests.
/// Each test gets its own BrowserContext and Page (full isolation, parallel-safe).
/// Concrete test classes must apply [Collection("Playwright.Xxx")] to assign a parallel group.
/// </summary>
public abstract class PlaywrightTestBase : IAsyncLifetime
{
    private readonly PlaywrightFixture _fixture;
    private IBrowserContext _context = null!;
    protected IBrowserContext Context => _context;
    protected IPage Page { get; private set; } = null!;
    protected readonly string TempDir;
    protected static readonly string OutputDir = Path.Combine(
        Path.GetDirectoryName(typeof(PlaywrightTestBase).Assembly.Location)!,
        "PlaywrightOutput");

    protected virtual int ViewportWidth => 1920;
    protected virtual int ViewportHeight => 1080;

    /// <summary>
    /// How long a page's first internal-flow popup may take to draw its diagram: the budget a page's own diagrams get.
    /// The first activity diagram a page asks for waits for the engine's first use of that diagram type, where the
    /// next is drawn from the cache: measured on 2026-09-30 with two facts running, the first popup of a page drew in
    /// 4.4 to 14.7 s and the ones after it in 5 to 7 ms, and in full runs a popup fact waiting 30 s timed out.
    /// </summary>
    public const int PopupFirstDrawTimeout = 60000;

    /// <summary>How long a browser may take to open a context and a page.</summary>
    public const int PageOpenTimeout = 60000;

    protected PlaywrightTestBase(PlaywrightFixture fixture)
    {
        _fixture = fixture;
        TempDir = Path.Combine(Path.GetTempPath(), "kronikol-pw-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(TempDir);
        Directory.CreateDirectory(OutputDir);
    }

    /// <summary>
    /// What a page said when it could not fetch its drawing engine, which comes from a CDN. It puts that text where its diagram
    /// would be, which many a wait here takes for a diagram drawn, so the test fails on whatever it looks for next and its log says
    /// nothing of the network. Four CI jobs failed with the signs of that on 2026-12-27 and 28.
    /// </summary>
    protected string? EngineOutage { get; private set; }

    public async ValueTask InitializeAsync() => await OpenContextAsync();

    private async Task OpenContextAsync()
    {
        (_context, var page) = await _fixture.OpenPageAsync(ViewportWidth, ViewportHeight);
        _context.Console += (_, said) =>
        {
            if (said.Type == "error" && said.Text.StartsWith("Kronikol: PlantUML engine unavailable: failed to load", StringComparison.Ordinal))
                EngineOutage ??= said.Text;
        };
        Page = page;
    }

    public async ValueTask DisposeAsync()
    {
        if (EngineOutage is not null && TestContext.Current.TestState?.Result == TestResult.Failed)
            TestContext.Current.TestOutputHelper?.WriteLine($"Look at the network first. A page of this test could not fetch its drawing engine, so it drew no diagram: {EngineOutage}");
        await _context.DisposeAsync();
        try { Directory.Delete(TempDir, true); } catch { /* best effort */ }
    }

    private bool _measuring;

    private sealed class OverBudgetException(string message) : Exception(message);

    /// <summary>
    /// Runs a fact that holds a time to a budget, and where it ran over, runs it again from the start on a page of its own, three
    /// times in all. The budgets scale by the run's contention (<see cref="ContentionScale"/>), whose median does not see one stall of
    /// the machine; a page that got slower is over every time.
    /// </summary>
    protected async Task WithinBudgetAsync(Func<Task> measure)
    {
        const int attempts = 3;
        var over = new List<string>();
        _measuring = true;
        while (true)
        {
            try
            {
                await measure();
                return;
            }
            catch (OverBudgetException e)
            {
                over.Add(e.Message);
                TestContext.Current.TestOutputHelper?.WriteLine($"over budget, {over.Count} of {attempts}: {e.Message}");
            }

            if (over.Count == attempts)
                Assert.Fail($"over budget {attempts} times of {attempts}: {string.Join("; ", over)}");
            await _context.DisposeAsync();
            await OpenContextAsync();
        }
    }

    /// <summary>
    /// Runs a fact that goes through a page by a long script, and where the page has not answered within <paramref name="limitMs"/>,
    /// once more from the start on a page of its own: a script has no time limit of its own, and one row held its CI lane until that
    /// was cancelled at an hour. On a busy Linux machine the page of 1 such row in 700 stood still in the middle of its script, a
    /// released report's as often as a new one's (2026-12-29). That was Chromium losing a wake-up of the threads that paint, which
    /// <see cref="SuiteChromium.DisableBestEffortTasks"/> now prevents; this stays for whatever else can hold a page.
    /// </summary>
    protected async Task AnsweredAsync(Func<Task> fact, int limitMs = 240000)
    {
        const string still = "The page stood still";
        async Task<bool> RunAsync() { await fact(); return true; }
        try
        {
            await WithinAsync(RunAsync(), limitMs, still);
            return;
        }
        catch (TimeoutException e) when (e.Message == still)
        {
            TestContext.Current.TestOutputHelper?.WriteLine($"{still} for {limitMs / 1000} s: once more on a page of its own.");
        }

        await _context.DisposeAsync();
        await OpenContextAsync();
        await WithinAsync(RunAsync(), limitMs, $"{still} twice, for {limitMs / 1000} s each time.");
    }

    /// <summary>Holds what took <paramref name="ms"/> to a budget times the run's contention, in a fact <see cref="WithinBudgetAsync"/> runs.</summary>
    protected void AssertWithinBudget(string what, double ms, double budgetMs, double stretch)
    {
        if (!_measuring)
            throw new InvalidOperationException("Hold a budget inside WithinBudgetAsync: one stall of the machine runs over it too.");
        if (!(ms <= budgetMs * stretch))
            throw new OverBudgetException($"{what} {ms:F0} ms (budget {budgetMs * stretch:F0} ms at stretch {stretch:F2})");
    }

    protected string GenerateReport(string fileName) =>
        ReportTestHelper.GenerateReport(TempDir, OutputDir, fileName);

    protected string GenerateLongReport(string fileName, params string[] failing) =>
        ReportTestHelper.GenerateLongReport(TempDir, OutputDir, fileName, failing: failing);

    /// <summary>
    /// Waits until the page has held one scroll offset for half a second. A smooth scroll passes through
    /// every offset on its way, so a check made while it runs can find its target on screen and pass
    /// on a scroll that then carries the target away.
    /// </summary>
    protected Task WaitForScrollToSettleAsync() => HeldStillAsync(Page, "scrollY", 500, 10000);

    /// <summary>
    /// Waits until <paramref name="read"/>, an expression the page works out, has given one value for <paramref name="stillMs"/>, over
    /// three looks at the least. Null is a page that is not ready. The time counts from this call: what an earlier wait saw says nothing
    /// of a page that has yet to begin to move (<see cref="HeldStillTests"/>).
    /// </summary>
    protected static Task HeldStillAsync(IPage page, string read, int stillMs, int timeoutMs) =>
        page.WaitForFunctionAsync(
            $$"""
            ([wait, still]) => {
                const seen = {{read}}, now = performance.now(), last = window.__heldStillFor;
                if (seen === null || !last || last.wait !== wait || last.seen !== seen) {
                    window.__heldStillFor = seen === null ? null : { wait, seen, since: now, looks: 1 };
                    return false;
                }
                return ++last.looks >= 3 && now - last.since >= still;
            }
            """,
            new object[] { Guid.NewGuid().ToString("N"), stillMs }, new() { PollingInterval = 200, Timeout = timeoutMs });

    /// <summary>
    /// Waits two animation frames, the time a change takes to reach layout and paint, and fails when they do not come
    /// within <paramref name="timeoutMs"/>. Playwright's evaluate has no timeout of its own, and a busy machine can stall
    /// a headless renderer's frames: awaited bare, two <c>requestAnimationFrame</c> callbacks held a test, and every test
    /// queued behind it in its collection, for ever (<see cref="AnimationFrameWaitTests"/>).
    /// </summary>
    internal static Task TwoAnimationFramesAsync(IPage page, int timeoutMs = 15000) =>
        WithinAsync(page.EvaluateAsync("() => new Promise(r => requestAnimationFrame(() => requestAnimationFrame(r)))"),
            timeoutMs, $"The page painted no animation frame within {timeoutMs} ms.");

    /// <summary>
    /// Opens a tab of the report bar (<c>features</c>, <c>timeline</c>, <c>components</c>, <c>history</c>,
    /// <c>diagnostics</c>) and waits for its panel to show. Since 5.0.0 those sections are tabs in place of the
    /// toolbar's Scenario Timeline and Component Diagram toggles and the sections above the features
    /// (plans/OPTION_C_PLAN.md S3).
    /// </summary>
    internal static async Task OpenReportTabAsync(IPage page, string key)
    {
        await page.Locator($"#tab-{key}").ClickAsync();
        await page.Locator($"#panel-{key}").WaitForAsync(new() { State = WaitForSelectorState.Visible });
    }

    /// <summary>Opens a tab of the report bar on the test's page (<see cref="OpenReportTabAsync(IPage, string)"/>).</summary>
    protected Task OpenReportTabAsync(string key) => OpenReportTabAsync(Page, key);

    /// <summary>
    /// Clicks the Features tools' expand or collapse button for <c>features</c> or <c>scenarios</c>. Since 5.0.0 each
    /// level has an icon pair in place of the 4.x Expand All button whose label flipped (plans/OPTION_C_PLAN.md S4). A
    /// button with nothing to do is dimmed with <c>aria-disabled</c>, which Playwright waits on before a click, so a
    /// level already as asked (expanding the scenarios opens their features too) is left as it is.
    /// </summary>
    internal static async Task FoldAllAsync(IPage page, string noun, bool expand)
    {
        var button = page.Locator($"button.fold-{(expand ? "expand" : "collapse")}[data-fold='{noun}']");
        if (await button.GetAttributeAsync("aria-disabled") == "true") return;
        await button.ClickAsync();
    }

    /// <summary>
    /// Opens the filter box, so a test can use a row's control there: since plans/SEARCH_PLAN.md F1 the box is hidden until
    /// the bar's Filters opens it, with every row showing (until then More filters folded the rows away on a desktop).
    /// Nothing to do once it is open, or on a page that has no box.
    /// </summary>
    internal static async Task OpenFilterRowsAsync(IPage page)
    {
        var box = page.Locator("#filtering-box");
        if (await box.CountAsync() == 0 || await box.IsVisibleAsync()) return;
        await page.Locator(".nav-filters-toggle").ClickAsync();
        await page.WaitForFunctionAsync("() => !document.getElementById('filtering-box').hidden", null, new() { PollingInterval = 200 });
    }

    protected Task OpenFilterRowsAsync() => OpenFilterRowsAsync(Page);

    /// <summary>
    /// Presses one of the filter box's exports, "Export Filtered HTML" or "Export Filtered CSV": the box is hidden until
    /// the bar's Filters opens it since plans/SEARCH_PLAN.md F3, so it is opened first, as a reader would.
    /// </summary>
    internal static async Task PressBoxExportAsync(IPage page, string name)
    {
        await OpenFilterRowsAsync(page);
        await page.Locator("button.export-btn", new() { HasTextString = name }).ClickAsync();
    }

    /// <summary>
    /// Opens a scenario's settings (5.0.0, plans/OPTION_C_PLAN.md S8): its payload controls sit in an options bar
    /// behind the gear of its diagrams, closed until it is pressed. <paramref name="scope"/> holds the scenario, or is
    /// null for the first scenario on the page that has settings. On a phone the gear on the section's title opens them,
    /// at a desktop width the one at the diagram's corner. Does nothing when they are open already.
    /// </summary>
    internal static async Task OpenScenarioSettingsAsync(IPage page, ILocator? scope = null)
    {
        var settings = (scope ?? page.Locator("body")).Locator(".scenario-settings").First;
        await settings.WaitForAsync(new() { State = WaitForSelectorState.Attached });
        if (await settings.EvaluateAsync<bool>("s => s.classList.contains('is-open')")) return;
        var phone = await page.EvaluateAsync<bool>("() => matchMedia('(max-width: 768px)').matches");
        await (phone
            ? settings.Locator("xpath=../summary/button[contains(concat(' ', @class, ' '), ' gear-in-summary ')]")
            : settings.Locator(".scenario-settings-gear")).ClickAsync();
    }

    protected Task OpenScenarioSettingsAsync(ILocator? scope = null) => OpenScenarioSettingsAsync(Page, scope);

    protected Task ExpandAllFeaturesAsync() => FoldAllAsync(Page, "features", expand: true);
    protected Task ExpandAllScenariosAsync() => FoldAllAsync(Page, "scenarios", expand: true);
    protected Task CollapseAllFeaturesAsync() => FoldAllAsync(Page, "features", expand: false);
    protected Task CollapseAllScenariosAsync() => FoldAllAsync(Page, "scenarios", expand: false);

    /// <summary>
    /// A new page, failing when the browser has not opened it within <paramref name="timeoutMs"/>: Playwright's
    /// NewPageAsync has no timeout of its own, and a browser that stopped answering held a test, and every test
    /// queued behind it, for ever (<see cref="BrowserStallTests"/>).
    /// </summary>
    internal static Task<IPage> OpenPageAsync(IBrowserContext context, int timeoutMs = PageOpenTimeout) =>
        WithinAsync(context.NewPageAsync(), timeoutMs, $"The browser opened no page within {timeoutMs} ms.");

    /// <inheritdoc cref="OpenPageAsync(IBrowserContext, int)"/>
    internal static Task<IPage> OpenPageAsync(IBrowser browser, BrowserNewPageOptions? options = null,
        int timeoutMs = PageOpenTimeout) =>
        WithinAsync(browser.NewPageAsync(TrustingTheMirror(browser, options ?? new(), o => o.IgnoreHTTPSErrors = true)), timeoutMs, $"The browser opened no page within {timeoutMs} ms.");

    /// <summary>A new context, failing as <see cref="OpenPageAsync(IBrowserContext, int)"/> does.</summary>
    internal static Task<IBrowserContext> OpenContextAsync(IBrowser browser, BrowserNewContextOptions? options = null,
        int timeoutMs = PageOpenTimeout) =>
        WithinAsync(browser.NewContextAsync(TrustingTheMirror(browser, options ?? new(), o => o.IgnoreHTTPSErrors = true)), timeoutMs, $"The browser opened no context within {timeoutMs} ms.");

    // The engine mirror's certificate is one Chromium is told to let through when it starts; Firefox and WebKit take that per
    // context. The page still checks the engine against its known hash.
    private static T TrustingTheMirror<T>(IBrowser browser, T options, Action<T> trust)
    {
        if (browser.BrowserType.Name != "chromium")
            trust(options);
        return options;
    }

    /// <summary>
    /// <paramref name="task"/>'s result, or a <see cref="TimeoutException"/> with <paramref name="failure"/> when it has
    /// not finished within <paramref name="timeoutMs"/>.
    /// </summary>
    internal static async Task<T> WithinAsync<T>(Task<T> task, int timeoutMs, string failure)
    {
        if (await Task.WhenAny(task, Task.Delay(timeoutMs)) != task)
        {
            // The call stays pending until its page or browser closes, and then fails; observe that failure here.
            _ = task.ContinueWith(t => t.Exception, TaskContinuationOptions.OnlyOnFaulted);
            throw new TimeoutException(failure);
        }
        return await task;
    }

    /// <summary>
    /// Whether the summary line of the first element <paramref name="selector"/> matches (or the element
    /// itself, when it has none) lies wholly inside the screen.
    /// </summary>
    protected Task<bool> SummaryIsOnScreenAsync(string selector) =>
        Page.Locator(selector).First.EvaluateAsync<bool>(
            """
            el => {
                const r = (el.querySelector(':scope > summary') || el).getBoundingClientRect();
                return r.top >= 0 && r.bottom <= innerHeight;
            }
            """);

    protected string GenerateReportWithWideDiagram(string fileName) =>
        ReportTestHelper.GenerateReportWithWideDiagram(TempDir, OutputDir, fileName);

    protected string GenerateReportWithWideNoteDiagram(string fileName) =>
        ReportTestHelper.GenerateReportWithWideNoteDiagram(TempDir, OutputDir, fileName);

    protected string GenerateReportWithEmbeddedComponentDiagram(string fileName) =>
        ReportTestHelper.GenerateReportWithEmbeddedComponentDiagram(TempDir, OutputDir, fileName);

    protected string GenerateMergedReport(string fileName, ReportConfigurationOptions? options = null) =>
        ReportTestHelper.GenerateMergedReport(TempDir, OutputDir, fileName, options);

    protected string GenerateMergedRunOutputs(string folder, params string[] suites) =>
        ReportTestHelper.GenerateMergedRunOutputs(TempDir, OutputDir, folder, suites);

    protected string GenerateComponentDiagramOfSuites(string folder, int suites) =>
        new Uri(ReportTestHelper.GenerateComponentDiagramOfSuites(TempDir, OutputDir, folder, suites)).AbsoluteUri;

    protected string GenerateReportWithStepTableToggle(string fileName) =>
        ReportTestHelper.GenerateReportWithStepTableToggle(TempDir, OutputDir, fileName);

    protected string GenerateReportWithRules(string fileName) =>
        ReportTestHelper.GenerateReportWithRules(TempDir, OutputDir, fileName);

    protected string GenerateReportWithBackground(string fileName) =>
        ReportTestHelper.GenerateReportWithBackground(TempDir, OutputDir, fileName);

    protected string GenerateReportWithSeparatedBackground(string fileName) =>
        ReportTestHelper.GenerateReportWithSeparatedBackground(TempDir, OutputDir, fileName);

    protected string GenerateReportWithAttachments(string fileName) =>
        ReportTestHelper.GenerateReportWithAttachments(TempDir, OutputDir, fileName);

    protected string GenerateReportWithCopiedAttachment(string fileName) =>
        ReportTestHelper.GenerateReportWithCopiedAttachment(TempDir, OutputDir, fileName);

    protected string GenerateReportWithScenarioImages(string fileName) =>
        ReportTestHelper.GenerateReportWithScenarioImages(TempDir, OutputDir, fileName);

    protected string GenerateReportWithAwkwardAttachmentNames(string fileName) =>
        ReportTestHelper.GenerateReportWithAwkwardAttachmentNames(TempDir, OutputDir, fileName);

    protected string GenerateReportWithComplexInlineParams(string fileName) =>
        ReportTestHelper.GenerateReportWithComplexInlineParams(TempDir, OutputDir, fileName);

    protected string ServePage(string html, [System.Runtime.CompilerServices.CallerMemberName] string? testName = null)
    {
        var path = Path.Combine(TempDir, $"{testName}.html");
        File.WriteAllText(path, html);
        var outputPath = Path.Combine(OutputDir, $"{testName}.html");
        File.WriteAllText(outputPath, html);
        return new Uri(path).AbsoluteUri;
    }

    /// <summary>
    /// The diagram's PAINTED display lines, rebuilt from the baselines its words share.
    /// PlantUML emits one <c>&lt;text&gt;</c> per word (spaces are their own elements), so
    /// <c>textContent</c> alone cannot tell "one line" from "two lines that happen to
    /// concatenate" — any assertion about a note's line structure has to go through this.
    /// </summary>
    protected Task<string[]> GetPaintedSvgLines(string svgSelector = "[data-diagram-type='plantuml'] svg")
        => Page.EvaluateAsync<string[]>(
            """
            sel => {
                const rows = {};
                document.querySelectorAll(sel + ' text').forEach(t => {
                    const y = Math.round(parseFloat(t.getAttribute('y') || '0'));
                    const x = parseFloat(t.getAttribute('x') || '0');
                    (rows[y] = rows[y] || []).push([x, t.textContent]);
                });
                return Object.keys(rows).sort((a, b) => a - b)
                    .map(y => rows[y].sort((a, b) => a[0] - b[0]).map(p => p[1]).join('').trim())
                    .filter(s => s.length);
            }
            """, svgSelector);

    protected async Task ExpandFirstScenarioWithDiagram()
    {
        await ExpandAllFeaturesAsync();
        await ExpandAllScenariosAsync();
    }

    protected async Task<ILocator> WaitForDiagramSvg(int timeoutMs = 20000)
    {
        // Force rendering — IntersectionObserver doesn't fire reliably in headless Chrome
        await Page.EvaluateAsync(
            "() => { if (window._renderDiagramsInContainer) window._renderDiagramsInContainer(document.body); }");

        // The first svg in DOM order may live in a hidden container (the embedded component diagram
        // section is display:none until toggled); wait for the first *visible* one — the worker path
        // renders hidden diagrams at the same time as visible ones, so a DOM-order `.First` would race.
        var svg = Page.Locator("[data-diagram-type='plantuml'] svg:visible");
        await svg.First.WaitForAsync(new() { State = WaitForSelectorState.Visible, Timeout = timeoutMs });
        return svg.First;
    }

    protected async Task DispatchContextMenu(ILocator element)
    {
        // Playwright's ClickAsync(Button=Right) doesn't reliably fire 'contextmenu' on SVG elements.
        // Dispatch the event via JavaScript instead.
        await element.EvaluateAsync("""
            (el) => {
                var rect = el.getBoundingClientRect();
                var e = new MouseEvent('contextmenu', {
                    bubbles: true, cancelable: true,
                    clientX: rect.left + rect.width / 2,
                    clientY: rect.top + rect.height / 2,
                    pageX: rect.left + rect.width / 2 + window.scrollX,
                    pageY: rect.top + rect.height / 2 + window.scrollY
                });
                el.dispatchEvent(e);
            }
        """);
    }

    protected async Task WaitForNoteElements()
    {
        await Page.WaitForFunctionAsync("""
            () => {
                var container = document.querySelector('[data-plantuml]');
                if (!container || container._noteRendering || window._plantumlRendering) return false;
                return document.querySelectorAll('.note-hover-rect').length > 0
                    && document.querySelectorAll('.note-toggle-icon').length > 0;
            }
        """, null, new() { Timeout = 15000, PollingInterval = 200 });
    }

    /// <summary>
    /// Runs <paramref name="body"/> on the test's Chromium page, or on a page of Playwright's own Firefox or WebKit
    /// (<see cref="LaunchAsync"/>, which skips the test where that browser is not installed).
    /// </summary>
    protected async Task InEngineAsync(string engine, Func<IPage, Task> body)
    {
        if (engine == "chromium") { await body(Page); return; }
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await LaunchAsync(playwright, engine);
        var page = await OpenPageAsync(browser, new BrowserNewPageOptions { ViewportSize = new() { Width = ViewportWidth, Height = ViewportHeight } });
        await body(page);
    }

    /// <summary>
    /// Playwright's own Firefox or WebKit. Where it does not start the test is skipped: CI installs Chromium alone, but for
    /// one lane, E2E (Firefox &amp; WebKit), which runs every test that has one of the two in its name or its row. That lane sets
    /// <see cref="EnginesRequired"/>, and there the test fails instead: until the lane came none of these tests had ever run
    /// in CI, and each run was green, so a fault only they could show (#235) was taken for a flake. Never an installed Chrome
    /// or Edge (CLAUDE.md).
    /// </summary>
    internal static async Task<IBrowser> LaunchAsync(IPlaywright playwright, string engine, BrowserTypeLaunchOptions? options = null)
    {
        var browser = engine switch
        {
            "firefox" => playwright.Firefox,
            "webkit" => playwright.Webkit,
            _ => throw new ArgumentOutOfRangeException(nameof(engine), engine, null)
        };
        try
        {
            options ??= new BrowserTypeLaunchOptions { Headless = true };
            options.Proxy ??= EngineMirror.Shared.Proxy;
            return await browser.LaunchAsync(options);
        }
        catch (PlaywrightException) when (Environment.GetEnvironmentVariable(EnginesRequired) != "true")
        {
            Assert.Skip($"{engine} is not installed here (CI's E2E (Firefox & WebKit) lane installs it)");
            throw;
        }
    }

    /// <summary>The environment variable under which a Firefox or WebKit that does not start fails its test.</summary>
    internal const string EnginesRequired = "KRONIKOL_ENGINES_REQUIRED";

    protected Task FillSearchBar(string query, bool toSearchTab = false) => FillSearchBar(Page, query, toSearchTab);

    /// <summary>
    /// Filters <paramref name="page"/> by <paramref name="query"/> as a reader does: opens the filter box where it is closed,
    /// types the query into its field (which filters as it is typed), presses Enter, which runs it at once, and closes the
    /// box again where it opened it. With <paramref name="toSearchTab"/> it searches instead, since a search is no filter
    /// (5.12.0): it opens the query builder, types the query and presses Enter, which runs the search to the Search tab; an
    /// empty query there takes the search away. The filter's query is read back from <c>#searchbar</c>, the search's from
    /// <c>search_query()</c>.
    /// </summary>
    protected static async Task FillSearchBar(IPage page, string query, bool toSearchTab = false)
    {
        if (toSearchTab)
        {
            await page.WaitForFunctionAsync("() => !!window.kronikol_search", null, new() { PollingInterval = 200 });
            if (!await page.EvaluateAsync<bool>("() => document.getElementById('search-dialog').open"))
                await page.EvaluateAsync("() => window.kronikol_search.open()");
            var input = page.Locator("#search-input");
            await input.FillAsync(query);
            await input.PressAsync("Enter");
            await page.WaitForFunctionAsync("() => !document.getElementById('search-dialog').open", null, new() { PollingInterval = 200 });
            return;
        }
        var wasClosed = await page.EvaluateAsync<bool>("() => { const b = document.getElementById('filtering-box'); return !!b && b.hidden; }");
        if (wasClosed) await OpenFilterRowsAsync(page);
        var field = page.Locator("#filtering-box #searchbar");
        await field.FillAsync(query);
        await field.PressAsync("Enter");
        if (wasClosed) await page.Locator("#filtering-box .filters-close").ClickAsync();
    }

    /// <summary>
    /// The zoom slider of the diagram <paramref name="box"/> (a <c>[data-diagram-type]</c> container). Since 5.7.0 every
    /// drawn diagram has one (<c>plans/ZOOM_EVERY_DIAGRAM_PLAN.md</c>), so the page's first slider is not always the
    /// slider of the diagram a test acts on: read it through the diagram.
    /// </summary>
    protected static ILocator ZoomSliderOf(ILocator box) =>
        box.Locator(":scope > .diagram-zoom-controls .diagram-zoom-slider");

    protected static ILocatorAssertions Expect(ILocator locator) =>
        Assertions.Expect(locator);

    protected static IPageAssertions Expect(IPage page) =>
        Assertions.Expect(page);
}
