using Microsoft.Playwright;
using Kronikol.Reports;

namespace Kronikol.Tests.EndToEnd;

/// <summary>
/// A landing stays where it was put (5.42.1, plans/BACK_LANDING_PLAN.md R2): a link, a reload, a Back or a return brings the
/// reader to a place, and the page round it is still to be laid out and drawn, by the browser within frames and by the
/// diagram engine within seconds. The page holds the place until the reader moves. <see cref="BackForwardRestoreTests"/> has
/// what is saved, and the shorter landings.
/// </summary>
[Collection(PlaywrightCollections.Scenarios)]
public class BackForwardLandingTests : BackForwardTestBase
{
    public BackForwardLandingTests(PlaywrightFixture fixture) : base(fixture) { }

    protected override int ViewportWidth => 1280;
    protected override int ViewportHeight => 700;

    /// <summary>
    /// A report of scenarios with a diagram each, several times the window's height, closed as a report writes them; <paramref name="but"/>
    /// changes some.
    /// </summary>
    private string TallDiagrams(string fileName, int partHeight = Kronikol.Constants.TrackingDefaults.BrowserFragmentMaxHeight, bool open = false, int scenarios = 12, bool wide = false,
        Func<DiagramApiReports.Scenario, DiagramApiReports.Scenario>? but = null) =>
        DiagramApiReports.Write(TempDir, OutputDir, fileName,
            [.. Enumerable.Range(1, scenarios).Select(s => new DiagramApiReports.Scenario($"t{s:00}", $"Scenario {s:00}",
                // wide: nine services side by side, and one long line in the outermost one's note, so its part is wider than the rest
                // (in a long report only the 25th's is tall: the rest are there for their rows)
                [.. Enumerable.Range(0, scenarios > 25 && s != 25 ? 1 : wide ? 18 : 7).SelectMany(k => DiagramApiReports.Call($"t{s:00}", s * 20 + k, "GET", $"/api/orders/{s}/{k}",
                    DiagramApiReports.Body($"s{s}k{k}", 8).Replace(wide && k == 8 ? $"value 8 of s{s}k{k}" : "\0", string.Join(' ', Enumerable.Repeat("tray", 26))),
                    wide ? $"Service {k % 9 + 1} API" : "Orders API"))])).Select(s => but?.Invoke(s) ?? s)],
            ResolvedToggleDefaults.BuiltIn with { FeaturesExpanded = open, ScenariosExpanded = open }, partHeight);

    /// <summary>The drawn text nearest the middle of the window, and where it stands: what the reader is reading.</summary>
    private static async Task<(string Text, double Top)> ReadingAsync(IPage page)
    {
        var read = await page.EvaluateAsync<string[]>("""
            () => {
                const mid = innerHeight / 2, s = [...document.querySelectorAll('details.scenario')].find(s => { const r = s.getBoundingClientRect(); return r.top <= mid && r.bottom > mid; });
                if (!s) return ['no scenario at the middle of the window', '0'];
                let best = null;
                for (const t of s.querySelectorAll('svg text')) {
                    const r = t.getBoundingClientRect(), d = Math.abs((r.top + r.bottom) / 2 - mid);
                    if (r.height && t.textContent.trim().length > 3 && (!best || d < best.d)) best = { d, text: t.textContent.trim(), top: r.top };
                }
                return [s.querySelector('summary').textContent.trim().substring(0, 11) + ', ' + (best ? best.text : 'no diagram drawn'), '' + (best ? best.top : 0)];
            }
            """);
        return (read[0], double.Parse(read[1], System.Globalization.CultureInfo.InvariantCulture));
    }

    private static Task DrawnAndStillAsync(IPage page) => page.WaitForFunctionAsync("""
        () => {
            const k = scrollY + '|' + document.documentElement.scrollHeight, now = performance.now(), last = window.__drawnStill;
            if (window._plantumlRendering || !last || last.k !== k) { window.__drawnStill = { k, since: now }; return false; }
            return now - last.since >= 800;
        }
        """, null, new() { PollingInterval = 200, Timeout = 60000 });

    /// <summary>The linked scenario's title, and the height of the one above it, written down as the link puts it: by the end of the arrival a slow machine has drawn the diagram.</summary>
    private const string WhereTheLinkPutsIt = """
        (() => {
            const into = Element.prototype.scrollIntoView;
            Element.prototype.scrollIntoView = function (o) {
                const done = into.call(this, o);
                if (window.__put === undefined && this.matches('details.scenario'))
                    window.__put = [this.querySelector(':scope > summary').getBoundingClientRect().top, this.previousElementSibling.getBoundingClientRect().height];
                return done;
            };
        })();
        """;

    /// <summary>
    /// No diagram but the report's first is drawn before <c>__draw()</c>, however fast the machine, or a load with <c>draw</c> in
    /// the session's storage: the page draws one once the browser tells it that the diagram is near the window.
    /// </summary>
    private const string DrawnOnceTold = """
        (() => {
            const Watch = window.IntersectionObserver, untold = [];
            let draw = !!sessionStorage.getItem('draw');
            window.IntersectionObserver = class extends Watch {
                constructor(tell, options) { super((entries, watch) => { if (draw) tell(entries, watch); else untold.push(() => tell(entries, watch)); }, options); }
            };
            window.__draw = () => { draw = true; untold.splice(0).forEach(tell => tell()); };
        })();
        """;

    [Theory]
    [InlineData("chromium", "reload", "whole")]
    [InlineData("chromium", "another page", "whole")]
    [InlineData("chromium", "reload", "parts")]
    [InlineData("chromium", "reload", "wide parts")]
    [InlineData("chromium", "reload twice", "whole")]
    [InlineData("firefox", "reload", "whole")]
    [InlineData("firefox", "reload", "wide parts")]
    [InlineData("webkit", "reload", "whole")]
    [InlineData("webkit", "another page", "parts")]
    public Task R19_A_page_loaded_again_returns_to_the_middle_of_the_tall_diagram_the_reader_was_in(string engine, string by, string drawn) => InEngineAsync(engine, async page =>
    {
        // Until 5.42.1 the entry named the diagram's box, which is a few lines tall until it is drawn, so the place far down
        // it was where the next scenarios stood, and the diagram, above the window by then, was never drawn at all. The
        // report runs on for twice the window's height below the scenario, all of it closed, so the page can scroll that far
        var url = TallDiagrams($"BackNav_R19_{engine}_{by.Length}_{drawn.Length}.html", drawn == "whole" ? Kronikol.Constants.TrackingDefaults.BrowserFragmentMaxHeight : 600,
            scenarios: 60, wide: drawn == "wide parts");
        await OpenAsync(page, url);
        var sid = (await page.Locator("details.scenario").Nth(24).GetAttributeAsync("data-stable-id"))!;
        await OpenAsync(page, url, "#sid-" + sid);
        await page.Mouse.ClickAsync(4, 400);
        var box = page.Locator($"details.scenario[data-stable-id='{sid}'] .plantuml-browser").First;
        await box.Locator("svg").First.WaitForAsync(new() { State = WaitForSelectorState.Attached, Timeout = 60000 });
        await DrawnAndStillAsync(page);
        var height = await box.EvaluateAsync<double>("b => { const r = b.getBoundingClientRect(); scrollBy(0, r.top + r.height * 0.7 - innerHeight / 2); return r.height; }");
        Assert.True(height > ViewportHeight * 1.5, $"premise: the diagram is taller than the window ({height})");
        if (drawn == "wide parts")
        {
            // as they are first drawn, the zoom brings parts of different widths to one level
            var widths = await box.EvaluateAsync<double[]>("b => [...b.querySelectorAll('.puml-fragment svg')].map(s => parseFloat(s.getAttribute('width')))");
            Assert.True(widths.Length > 1 && widths.Max() - widths.Min() > 40 && widths.Max() > ViewportWidth, $"premise: wide parts of different widths ({string.Join(", ", widths)})");
        }
        await DrawnAndStillAsync(page);
        var reading = await ReadingAsync(page);
        Assert.StartsWith("Scenario 25, ", reading.Text);

        if (by == "reload") await page.ReloadAsync();
        else if (by == "reload twice")
        {
            // the second while the diagram the first landed in is still to be drawn, however fast the machine
            for (var attempt = 1; ; attempt++)
            {
                await page.ReloadAsync();
                await page.Locator("details.feature").First.WaitForAsync();
                await SettledAsync(page, 0);
                if (!await box.EvaluateAsync<bool>("b => !!b.querySelector('svg')")) break;
                Assert.True(attempt < 6, "premise: a reload landed before the diagram was drawn");
            }
            await page.ReloadAsync();
        }
        else
        {
            await page.GotoReportAsync(BeforePage());
            await page.GoBackReportAsync(new() { WaitUntil = WaitUntilState.Commit });
        }
        await page.Locator("details.feature").First.WaitForAsync();
        await SettledAsync(page, 0);
        await page.WaitForFunctionAsync("sid => !!document.querySelector(`details.scenario[data-stable-id='${sid}'] .plantuml-browser svg`)", sid, new() { PollingInterval = 200, Timeout = 30000 });
        await DrawnAndStillAsync(page);

        var again = await ReadingAsync(page);
        Assert.Equal(reading.Text, again.Text);
        Assert.InRange(again.Top - reading.Top, -1, 1);
    });

    [Theory]
    [InlineData("chromium")]
    [InlineData("firefox")]
    [InlineData("webkit")]
    public Task R20_A_link_to_a_scenario_holds_it_while_the_open_diagrams_above_it_are_drawn(string engine) => InEngineAsync(engine, async page =>
    {
        // every scenario open: until 5.42.1 the landing was aimed again for ten frames, and the diagram above it, drawn
        // after those, pushed the scenario off the screen
        var url = TallDiagrams($"BackNav_R20_{engine}.html", open: true);
        await OpenAsync(page, url);
        var sid = (await page.Locator("details.scenario").Nth(7).GetAttributeAsync("data-stable-id"))!;
        await page.AddInitScriptAsync(WhereTheLinkPutsIt);
        await OpenAsync(page, url, "#sid-" + sid);
        var title = page.Locator($"details.scenario[data-stable-id='{sid}'] > summary");
        var put = await page.EvaluateAsync<double[]>("() => window.__put");
        var top = put[0];
        Assert.InRange(top, 0, ViewportHeight);

        await page.WaitForFunctionAsync("sid => { const s = document.querySelector(`details.scenario[data-stable-id='${sid}']`).previousElementSibling; return !!s.querySelector('.plantuml-browser svg'); }",
            sid, new() { PollingInterval = 200, Timeout = 60000 });
        await DrawnAndStillAsync(page);
        var above = await title.EvaluateAsync<double>("s => s.parentElement.previousElementSibling.getBoundingClientRect().height");
        Assert.InRange(await title.EvaluateAsync<double>("s => s.getBoundingClientRect().top") - top, -2, 2);
        Assert.True(above - put[1] > 200, $"premise: the scenario above grew after the landing ({put[1]} then {above} px)");

        // the reader's first press lets the landing go, and moves nothing; nor is anything left on the scenario it had laid
        // out, which an export would carry
        await page.Mouse.ClickAsync(4, 400);
        await TwoAnimationFramesAsync(page);
        await TwoAnimationFramesAsync(page);
        Assert.InRange(await title.EvaluateAsync<double>("s => s.getBoundingClientRect().top") - top, -2, 2);
        Assert.Equal("", await title.EvaluateAsync<string>("s => s.parentElement.getAttribute('style') || ''"));
    });

    [Theory]
    [InlineData("wheel")]
    [InlineData("found in the page")]
    [InlineData("hidden by the page")]
    [InlineData("a script, in the first frames")]
    public async Task R21_A_reader_who_moves_on_right_after_a_landing_is_not_brought_back(string by)
    {
        var url = TallDiagrams($"BackNav_R21_{by.Length}.html", open: true);
        await OpenAsync(url);
        var sid = (await Page.Locator("details.scenario").Nth(7).GetAttributeAsync("data-stable-id"))!;
        if (by.StartsWith("a script", StringComparison.Ordinal))
        {
            // the browser scrolls by itself in those frames only where the address names an element of the page (R24), as
            // #sid- does not
            await Page.AddInitScriptAsync("""
                (function wait() {
                    requestAnimationFrame(!window._landing ? wait : () => { scrollTo(0, 0); window.__moved = true; });
                })();
                """);
            await OpenAsync(url, "#sid-" + sid);
            await Page.WaitForFunctionAsync("() => window.__moved", null, new() { PollingInterval = 200 });
            await Page.WaitForTimeoutAsync(300);
            await DrawnAndStillAsync(Page);
            Assert.Equal(0, await Page.EvaluateAsync<double>("() => scrollY"));
            return;
        }
        await OpenAsync(url, "#sid-" + sid);
        var title = Page.Locator($"details.scenario[data-stable-id='{sid}'] > summary");
        var top = await title.EvaluateAsync<double>("s => s.getBoundingClientRect().top");

        if (by == "hidden by the page")
        {
            // what the landing holds shows no more, and nothing pressed: it has no place to be put back to
            await DrawnAndStillAsync(Page);
            var y = await Page.EvaluateAsync<double>("() => scrollY");
            await title.EvaluateAsync("s => { s.parentElement.style.display = 'none'; }");
            await Page.WaitForTimeoutAsync(300);
            await DrawnAndStillAsync(Page);
            Assert.InRange(await Page.EvaluateAsync<double>("() => scrollY") - y, -2, 2);
            return;
        }
        if (by == "wheel")
        {
            await Page.Mouse.MoveAsync(640, 500);
            await Page.Mouse.WheelAsync(0, 900);
        }
        // a scroll no script of the page made and no wheel or key announced, as find in page scrolls to what it found
        else await Page.Locator("details.scenario").Nth(1).EvaluateAsync("s => s.scrollIntoView()");
        await Page.WaitForTimeoutAsync(300);
        await DrawnAndStillAsync(Page);

        Assert.True(Math.Abs(await title.EvaluateAsync<double>("s => s.getBoundingClientRect().top") - top) > 200, "the page was brought back to the landing");
    }

    [Theory]
    [InlineData("chromium")]
    [InlineData("firefox")]
    [InlineData("webkit")]
    public Task R24_A_reload_at_an_address_that_names_a_scenario_returns_to_where_the_reader_was(string engine) => InEngineAsync(engine, async page =>
    {
        // #scenario-<slug>, which a failure cluster's link and a scenario's link button write, is the id of the scenario's own
        // element, so the browser scrolls to it by itself as the page loads, after the page has put the reader where they were.
        // (#sid-<id>, the History tab's, names no element.)
        await OpenAsync(page, GenerateLongReport($"BackNav_R24_{engine}.html"));
        var named = page.Locator("details.scenario", new() { HasText = "Scenario 10.2" }).First;
        var (id, sid) = ((await named.GetAttributeAsync("id"))!, (await named.GetAttributeAsync("data-stable-id"))!);
        var url = await page.EvaluateAsync<string>("() => location.href.replace(/#.*$/, '')");
        const string title = "[...document.querySelectorAll('details.scenario')].find(s => s.querySelector('summary').textContent.includes('Scenario 10.2')).querySelector('summary').getBoundingClientRect().top";

        // the link itself lands where one by stable id does, and is held there
        await OpenAsync(page, url, "#sid-" + sid);
        await ScrollSettledAsync(page);
        var landing = await page.EvaluateAsync<double>("() => " + title);
        await OpenAsync(page, url, "#" + id);
        await ScrollSettledAsync(page);
        Assert.InRange(await page.EvaluateAsync<double>("() => " + title) - landing, -2, 2);

        await page.Mouse.ClickAsync(4, 400);
        const string read = "document.querySelectorAll('details.feature')[34].getBoundingClientRect().top";
        await page.EvaluateAsync("() => scrollBy(0, " + read + " - innerHeight / 2)");
        await ScrollSettledAsync(page);
        var top = await page.EvaluateAsync<double>("() => " + read);
        Assert.InRange(top, 0, ViewportHeight);

        await page.ReloadAsync();
        await page.Locator("details.feature").First.WaitForAsync();
        await SettledAsync(page, 0);
        await ScrollSettledAsync(page);
        Assert.InRange(await page.EvaluateAsync<double>("() => " + read) - top, -2, 2);
    });

    [Theory]
    [InlineData("chromium")]
    [InlineData("firefox")]
    [InlineData("webkit")]
    public Task R29_A_reload_while_the_last_one_still_puts_the_page_back_keeps_the_place(string engine) => InEngineAsync(engine, async page =>
    {
        // A page loaded again can be too short for the place at first, its scenarios and diagrams still to come, and stands
        // short of it. A second reload in those frames took that for the place. The page is made too short by hiding its last
        // features as it scrolls to the place.
        await OpenAsync(page, GenerateLongReport($"BackNav_R29_{engine}.html"));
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

    [Theory]
    [InlineData("chromium", "Back")]
    [InlineData("firefox", "Back")]
    [InlineData("webkit", "Back")]
    [InlineData("chromium", "Back, the one above growing at the press")]
    [InlineData("chromium", "reload")]
    public Task R34_A_scenario_left_before_the_diagrams_above_it_were_drawn_is_there_on_the_way_back(string engine, string by) => InEngineAsync(engine, async page =>
    {
        // What stands under the bar as a link lands is mostly the scenario above the link's. The place was kept by that one, and
        // its own diagram, drawn once the reader was back, pushed the link's scenario off the screen.
        var url = TallDiagrams($"BackNav_R34_{engine}_{by.Length}.html", open: true);
        await OpenAsync(page, url);
        var sid = (await page.Locator("details.scenario").Nth(7).GetAttributeAsync("data-stable-id"))!;
        await page.AddInitScriptAsync(WhereTheLinkPutsIt);
        await page.AddInitScriptAsync(DrawnOnceTold);
        await OpenAsync(page, url, "#sid-" + sid);
        var title = page.Locator($"details.scenario[data-stable-id='{sid}'] > summary");
        var top = (await page.EvaluateAsync<double[]>("() => window.__put"))[0];
        Assert.InRange(top, 0, ViewportHeight);

        if (by == "reload")
        {
            await page.EvaluateAsync("() => sessionStorage.setItem('draw', 'yes')");
            await page.ReloadAsync();
            await page.Locator("details.feature").First.WaitForAsync();
            await SettledAsync(page, 0);
        }
        else
        {
            if (by == "Back") await ActAsync(page, () => page.Locator("#tab-timeline").ClickAsync());
            // in one go: what grows right at the press has pushed the scenario down, and the page is still to make up for it
            else await ActAsync(page, () => title.EvaluateAsync("""
                s => {
                    const top = s.getBoundingClientRect().top, tab = document.getElementById('tab-timeline');
                    s.parentElement.previousElementSibling.style.paddingBottom = '300px';
                    window.__grown = s.getBoundingClientRect().top - top;
                    tab.dispatchEvent(new PointerEvent('pointerdown', { bubbles: true }));
                    tab.click();
                }
                """));
            Assert.False(await title.EvaluateAsync<bool>("s => !!s.parentElement.previousElementSibling.querySelector('.plantuml-browser svg')"), "premise: left before the diagram above was drawn");
            if (by != "Back") Assert.InRange(await page.EvaluateAsync<double>("() => window.__grown"), 200, 400);
            await BackAsync(page);
            await page.EvaluateAsync("() => window.__draw()");
        }

        await page.WaitForFunctionAsync("sid => !!document.querySelector(`details.scenario[data-stable-id='${sid}']`).previousElementSibling.querySelector('.plantuml-browser svg')",
            sid, new() { PollingInterval = 200, Timeout = 60000 });
        await DrawnAndStillAsync(page);
        Assert.InRange(await title.EvaluateAsync<double>("s => s.getBoundingClientRect().top") - top, -2, 2);
    });

    [Theory]
    [InlineData("chromium")]
    [InlineData("firefox")]
    [InlineData("webkit")]
    public Task R33_Reload_after_reload_the_page_stands_where_it_stood(string engine) => InEngineAsync(engine, async page =>
    {
        // The report's rows are not whole pixels high, so most places stand at a fraction of one. Until 5.42.1 a place was kept
        // to the whole pixel, and WebKit, which scrolls by whole pixels and cuts off what is over, stood one further up the
        // page after each reload.
        await OpenAsync(page, GenerateLongReport($"BackNav_R33_{engine}.html"));
        await page.Mouse.ClickAsync(4, 400);
        await page.EvaluateAsync("() => scrollTo(0, 800)");
        var over = 0.0;
        for (var step = 0; step < 40 && over == 0; step++)
        {
            await TwoAnimationFramesAsync(page);
            over = await page.EvaluateAsync<double>("""
                () => {
                    const bar = document.querySelector('.toolbar-row.report-nav'), line = bar.getBoundingClientRect().height + (parseFloat(getComputedStyle(bar).top) || 0);
                    const at = [...document.querySelectorAll('details.feature')].map(f => f.getBoundingClientRect()).find(r => r.top < line + 2 && r.bottom > line + 2);
                    const over = at ? at.top - line - Math.floor(at.top - line) : 0;
                    if (over >= 0.5 && over < 0.99) return over;
                    scrollBy(0, 47);
                    return 0;
                }
                """);
        }
        Assert.True(over >= 0.5, "premise: a place half a pixel or more over a whole one");
        await ScrollSettledAsync(page);
        const string top = "document.querySelectorAll('details.feature')[24].getBoundingClientRect().top";
        var was = await page.EvaluateAsync<double>("() => " + top);

        for (var reload = 0; reload < 3; reload++)
        {
            await page.ReloadAsync();
            await page.Locator("details.feature").First.WaitForAsync();
            await SettledAsync(page, 0);
            await ScrollSettledAsync(page);
        }

        Assert.InRange(await page.EvaluateAsync<double>("() => " + top) - was, -0.5, 0.5);
    });

    [Fact]
    public async Task R35_The_room_of_the_diagram_the_reader_was_in_is_kept_until_it_is_drawn_again()
    {
        // A diagram's box is a few lines tall until it is drawn. The reader, back in the middle of it, would see the scenarios
        // after it, and the page move as each of its parts was drawn.
        var url = TallDiagrams("BackNav_R35.html", 600, scenarios: 60);
        await OpenAsync(url);
        var sid = (await Page.Locator("details.scenario").Nth(24).GetAttributeAsync("data-stable-id"))!;
        await OpenAsync(url, "#sid-" + sid);
        await Page.Mouse.ClickAsync(4, 400);
        var box = Page.Locator($"details.scenario[data-stable-id='{sid}'] .plantuml-browser").First;
        await box.Locator("svg").First.WaitForAsync(new() { State = WaitForSelectorState.Attached, Timeout = 60000 });
        await DrawnAndStillAsync(Page);
        await box.EvaluateAsync("b => { const r = b.getBoundingClientRect(); scrollBy(0, r.top + r.height * 0.7 - innerHeight / 2); }");
        await DrawnAndStillAsync(Page);
        const string topAndHeight = "b => { const r = b.getBoundingClientRect(); return [r.top, r.height]; }";
        var was = await box.EvaluateAsync<double[]>(topAndHeight);
        Assert.True(was[1] > ViewportHeight * 1.5, $"premise: the diagram is taller than the window ({was[1]})");

        await Page.AddInitScriptAsync(DrawnOnceTold);
        await Page.AddInitScriptAsync("(() => { const now = Date.now; let on = 0; Date.now = () => now() + on; window.__later = ms => { on += ms; }; })();");
        // The second reload comes while the diagram is still to be drawn, and has only the room it was given to go by. Nor is
        // that given up with time: a diagram far above the window may never be drawn, and the page would move under the reader.
        for (var step = 0; step < 3; step++)
        {
            if (step < 2)
            {
                await Page.ReloadAsync();
                await Page.Locator("details.feature").First.WaitForAsync();
                await SettledAsync(Page, 0);
            }
            else
            {
                await Page.EvaluateAsync("() => window.__later(120000)");
                await Page.WaitForTimeoutAsync(400);
            }
            Assert.Equal(0, await box.Locator("svg").CountAsync());
            var kept = await box.EvaluateAsync<double[]>(topAndHeight);
            Assert.InRange(kept[0] - was[0], -1, 1);
            Assert.InRange(kept[1] - was[1], -1, 1);
        }

        // and given up once it is drawn: a toggle can make it shorter
        await Page.EvaluateAsync("() => window.__draw()");
        await box.Locator("svg").First.WaitForAsync(new() { State = WaitForSelectorState.Attached, Timeout = 60000 });
        await DrawnAndStillAsync(Page);
        var drawn = await box.EvaluateAsync<double[]>(topAndHeight);
        Assert.InRange(drawn[0] - was[0], -1, 1);
        Assert.InRange(drawn[1] - was[1], -1, 1);
        Assert.Equal("", await box.EvaluateAsync<string>("b => b.style.minHeight"));
    }

    [Theory]
    [InlineData("a link, the diagrams in wide parts", false)]
    [InlineData("a row of the Summary", false)]
    [InlineData("a match in an error taller than the window", false)]
    [InlineData("a match in an error", true)]
    public async Task R36_Whatever_brought_the_reader_there_the_place_is_held(string by, bool leaves)
    {
        // as R20's link is. A diagram in wide parts is zoomed as each is first drawn, which would give the browser's own
        // anchoring back under the landing. leaves: by one tab and back by the other, before anything is drawn, from a place
        // that has no address but its scenario's.
        var error = "Expected the soup\nbut got pickles\n" + (by.EndsWith("window", StringComparison.Ordinal) ? string.Concat(Enumerable.Range(3, 60).Select(n => $"line {n}\n")) : "") + "at the counter";
        var url = TallDiagrams($"BackNav_R36_{by.Length}.html", by.StartsWith("a link", StringComparison.Ordinal) ? 600 : Kronikol.Constants.TrackingDefaults.BrowserFragmentMaxHeight, open: true,
            wide: by.StartsWith("a link", StringComparison.Ordinal),
            but: s => string.CompareOrdinal(s.Id, "t08") < 0 ? s : s with { Feature = "Returns", Error = s.Id == "t08" && by.StartsWith("a match", StringComparison.Ordinal) ? error : null });
        await Page.AddInitScriptAsync(DrawnOnceTold);
        await OpenAsync(url);
        var scenario = Page.Locator("details.scenario").Nth(7);
        var landed = scenario.Locator(":scope > summary");
        if (by.StartsWith("a link", StringComparison.Ordinal)) await OpenAsync(url, "#sid-" + await scenario.GetAttributeAsync("data-stable-id"));
        else if (by == "a row of the Summary")
        {
            await ActAsync(() => Page.Locator(".view-switch > .view-btn[data-view='summary']").ClickAsync());
            await ActAsync(() => Page.Locator(".feature-summary-table tbody tr").Nth(1).ClickAsync());
            landed = Page.Locator("details.feature").Nth(1).Locator(":scope > summary");
        }
        else
        {
            await FillSearchBar("pickles", toSearchTab: true);
            await ActAsync(() => Page.Locator("#panel-search .search-result .search-line").First.ClickAsync());
            landed = scenario.Locator("details.failure-result pre");
            await Page.WaitForFunctionAsync("() => !!document.activeElement.closest('details.failure-result')", null, new() { PollingInterval = 200 });
        }
        var above = Page.Locator("details.scenario").Nth(6);
        const string topOf = "e => e.getBoundingClientRect().top", heightOf = "e => e.getBoundingClientRect().height";
        var (top, height) = (await landed.EvaluateAsync<double>(topOf), await above.EvaluateAsync<double>(heightOf));
        if (leaves)
        {
            await ActAsync(() => Page.Locator("#tab-timeline").ClickAsync());
            await ActAsync(() => Page.Locator("#tab-features").ClickAsync());
        }

        await Page.EvaluateAsync("() => window.__draw()");
        await Page.WaitForFunctionAsync("() => !!document.querySelectorAll('details.scenario')[6].querySelector('.plantuml-browser svg')", null, new() { PollingInterval = 200, Timeout = 60000 });
        await DrawnAndStillAsync(Page);
        Assert.InRange(await landed.EvaluateAsync<double>(topOf) - top, -2, 2);
        Assert.True(await above.EvaluateAsync<double>(heightOf) - height > 200, "premise: the scenario above grew after the landing");
        // off as long as the page holds the place: with it on, one run in five landed 3,056 px away
        Assert.Equal("none", await Page.EvaluateAsync<string>("() => getComputedStyle(document.documentElement).overflowAnchor"));
    }

    [Theory]
    [InlineData("a click")]
    [InlineData("the keyboard")]
    public async Task R37_The_scenario_opened_above_a_landing_opens_where_the_reader_pressed_it(string by)
    {
        // A landing is held by scrolling the page by what grows above it. Held through the press, the title the reader has
        // just pressed would go up out of the window by the height of what it opened.
        var url = TallDiagrams($"BackNav_R37_{by.Length}.html");
        await OpenAsync(url);
        var sid = (await Page.Locator("details.scenario").Nth(7).GetAttributeAsync("data-stable-id"))!;
        await OpenAsync(url, "#sid-" + sid);
        await DrawnAndStillAsync(Page);
        var above = Page.Locator("details.scenario").Nth(6);
        var title = above.Locator(":scope > summary");
        var top = await title.EvaluateAsync<double>("s => s.getBoundingClientRect().top");
        Assert.InRange(top, 100, ViewportHeight - 60);

        if (by == "a click") await title.ClickAsync();
        else
        {
            await title.EvaluateAsync("s => s.focus({ preventScroll: true })");
            await Page.Keyboard.PressAsync("Enter");
        }
        await above.Locator(".plantuml-browser svg").First.WaitForAsync(new() { State = WaitForSelectorState.Attached, Timeout = 60000 });
        await DrawnAndStillAsync(Page);

        Assert.True(await above.EvaluateAsync<double>("s => s.getBoundingClientRect().height") > ViewportHeight, "premise: what it opened is taller than the window");
        Assert.InRange(await title.EvaluateAsync<double>("s => s.getBoundingClientRect().top") - top, -2, 2);
    }

    [Fact]
    public async Task R38_A_diagram_drawn_again_at_another_height_is_left_as_far_down_it_as_it_was()
    {
        // the reader had closed its notes; a page loaded again draws it as the report starts
        var url = TallDiagrams("BackNav_R38.html", scenarios: 60);
        await OpenAsync(url);
        var sid = (await Page.Locator("details.scenario").Nth(24).GetAttributeAsync("data-stable-id"))!;
        await OpenAsync(url, "#sid-" + sid);
        var scenario = Page.Locator($"details.scenario[data-stable-id='{sid}']");
        var box = scenario.Locator(".plantuml-browser").First;
        await box.Locator("svg").First.WaitForAsync(new() { State = WaitForSelectorState.Attached, Timeout = 60000 });
        await DrawnAndStillAsync(Page);
        var open = await box.EvaluateAsync<double>("b => b.getBoundingClientRect().height");
        await OpenScenarioSettingsAsync(scenario);
        await scenario.Locator(".details-radio-btn[data-state='collapsed']").ClickAsync();
        await DrawnAndStillAsync(Page);
        // how far down it the report's bar stands, and its height
        const string stands = "b => { const r = b.getBoundingClientRect(); return [(document.querySelector('.toolbar-row.report-nav').getBoundingClientRect().bottom - r.top) / r.height, r.height]; }";
        await box.EvaluateAsync("b => { const r = b.getBoundingClientRect(); scrollBy(0, r.top + r.height * 0.6 - document.querySelector('.toolbar-row.report-nav').getBoundingClientRect().bottom); }");
        await DrawnAndStillAsync(Page);
        var was = await box.EvaluateAsync<double[]>(stands);
        Assert.InRange(was[0], 0.5, 0.7);
        Assert.True(open - was[1] > 300, $"premise: with its notes closed the diagram is shorter ({was[1]} for {open})");

        await Page.ReloadAsync();
        await Page.Locator("details.feature").First.WaitForAsync();
        await SettledAsync(Page, 0);
        await box.Locator("svg").First.WaitForAsync(new() { State = WaitForSelectorState.Attached, Timeout = 60000 });
        await DrawnAndStillAsync(Page);

        var stood = await box.EvaluateAsync<double[]>(stands);
        Assert.InRange(stood[1] - open, -2, 2);
        Assert.InRange(stood[0] - was[0], -0.005, 0.005);
    }

    [Theory]
    [InlineData("chromium")]
    [InlineData("firefox")]
    [InlineData("webkit")]
    public Task R39_A_reload_near_the_end_of_the_page_returns_to_the_place_once_there_is_room_for_it_again(string engine) => InEngineAsync(engine, async page =>
    {
        // the last scenario but one, its title at the top of the window: until its diagram is drawn again, the page ends
        // above where it has to stand
        var url = TallDiagrams($"BackNav_R39_{engine}.html");
        await OpenAsync(page, url);
        var sid = (await page.Locator("details.scenario").Nth(10).GetAttributeAsync("data-stable-id"))!;
        await OpenAsync(page, url, "#sid-" + sid);
        await page.Mouse.ClickAsync(4, 400);
        var title = page.Locator($"details.scenario[data-stable-id='{sid}'] > summary");
        const string drawn = "sid => !!document.querySelector(`details.scenario[data-stable-id='${sid}'] .plantuml-browser svg`)", topOf = "s => s.getBoundingClientRect().top";
        await page.WaitForFunctionAsync(drawn, sid, new() { PollingInterval = 200, Timeout = 60000 });
        await DrawnAndStillAsync(page);
        await title.EvaluateAsync("s => scrollBy(0, s.getBoundingClientRect().top - document.querySelector('.toolbar-row.report-nav').getBoundingClientRect().bottom - 10)");
        await DrawnAndStillAsync(page);
        var top = await title.EvaluateAsync<double>(topOf);
        Assert.InRange(top, 0, 200);

        await page.ReloadAsync();
        await page.Locator("details.feature").First.WaitForAsync();
        await SettledAsync(page, 0);
        await page.WaitForFunctionAsync(drawn, sid, new() { PollingInterval = 200, Timeout = 60000 });
        await DrawnAndStillAsync(page);
        Assert.InRange(await title.EvaluateAsync<double>(topOf) - top, -2, 2);
    });

    [Theory]
    [InlineData("chromium", true)]
    [InlineData("firefox", true)]
    [InlineData("webkit", true)]
    [InlineData("chromium", false)]
    [InlineData("webkit", false)]
    public Task R40_A_page_grown_too_short_for_a_moment_is_not_the_readers_scroll(string engine, bool longerAtOnce) => InEngineAsync(engine, async page =>
    {
        // As a page is loaded its scenarios shrink to their size while its diagrams are drawn. Where it grows too short for
        // where it stands, the browser takes it up to its end, which looked like the reader's going elsewhere. By the time the
        // browser says so the page can be longer again, and stand nowhere near its end.
        var url = GenerateLongReport($"BackNav_R40_{engine}_{longerAtOnce}.html");
        var name = longerAtOnce ? "Scenario 60.3" : "Scenario 40.2";
        await OpenAsync(page, url);
        await OpenAsync(page, url, "#sid-" + await page.Locator("details.scenario", new() { HasText = name }).First.GetAttributeAsync("data-stable-id"));
        await ScrollSettledAsync(page);
        const string stands = "name => [[...document.querySelectorAll('details.scenario')].find(s => s.querySelector('summary').textContent.includes(name)).querySelector('summary').getBoundingClientRect().top, document.documentElement.scrollHeight - innerHeight - scrollY]";
        var was = await page.EvaluateAsync<double[]>(stands, name);
        Assert.InRange(was[0], 0, ViewportHeight);
        Assert.True(longerAtOnce ? was[1] < 3 : was[1] > 300, $"premise: the page stands at its end, or well above it ({was[1]} px)");

        // Feature 50 goes and comes back taller, in one go; or all that follows the scenario's feature goes, for a while
        await page.EvaluateAsync("""
            at_once => {
                const all = [...document.querySelectorAll('details.feature')], some = at_once ? [all[49]] : all.slice(40), y = scrollY;
                some.forEach(f => { f.style.display = 'none'; });
                window.__cut = y - (document.documentElement.scrollHeight, scrollY);
                if (at_once) some.forEach(f => { f.style.display = ''; f.style.paddingBottom = '300px'; });
                else setTimeout(() => { some.forEach(f => { f.style.display = ''; }); }, 300);
            }
            """, longerAtOnce);
        await page.WaitForTimeoutAsync(500);
        await ScrollSettledAsync(page);
        Assert.True(await page.EvaluateAsync<double>("() => window.__cut") > 10, "premise: the browser took the page up");
        Assert.InRange((await page.EvaluateAsync<double[]>(stands, name))[0] - was[0], -2, 2);
    });

    [Theory]
    [InlineData("an address typed in")]
    [InlineData("found in the page")]
    public async Task R41_A_reader_who_goes_up_from_the_end_of_the_page_is_not_brought_back(string by)
    {
        // what the browser does where a page grows too short for its place (R40) looks the same but for the page's height, which
        // an address with a filter changes as well
        var url = GenerateLongReport($"BackNav_R41_{by.Length}.html");
        await OpenAsync(url);
        await OpenAsync(url, "#sid-" + await Page.Locator("details.scenario", new() { HasText = "Scenario 60.3" }).First.GetAttributeAsync("data-stable-id"));
        await ScrollSettledAsync(Page);
        Assert.InRange(await Page.EvaluateAsync<double>("() => document.documentElement.scrollHeight - innerHeight - scrollY"), -2, 2);

        if (by == "found in the page")
        {
            var y = await Page.EvaluateAsync<double>("() => { scrollBy(0, -400); return scrollY; }");
            await ScrollSettledAsync(Page);
            Assert.InRange(await Page.EvaluateAsync<double>("() => scrollY") - y, -200, 200);
            return;
        }
        // the filter leaves the scenario held, and a page of another height that is still taller than the window
        var height = await Page.EvaluateAsync<double>("() => document.documentElement.scrollHeight");
        await ActAsync(() => Page.EvaluateAsync("() => { location.hash = '#q=' + encodeURIComponent('\"Scenario 60.3\" || \"Scenario 2\"'); }"));
        await ScrollSettledAsync(Page);
        await Expect(Page.Locator("details.scenario", new() { HasText = "Scenario 60.3" }).First).ToBeVisibleAsync();
        Assert.InRange(await Page.EvaluateAsync<double>("() => document.documentElement.scrollHeight"), ViewportHeight + 300, height - 300);
        Assert.InRange(await Page.EvaluateAsync<double>("() => document.querySelector('.toolbar-row.report-nav').getBoundingClientRect().bottom - document.getElementById('panel-features').getBoundingClientRect().top"), -2, 2);
    }

    [Theory]
    [InlineData("chromium")]
    [InlineData("firefox")]
    [InlineData("webkit")]
    public Task R42_A_reader_who_scrolls_on_as_the_diagram_is_drawn_is_not_thrown_back(string engine) => InEngineAsync(engine, async page =>
    {
        // The scenario a landing had laid out is given back to the browser, which counts it at the height it last noted until
        // it has drawn it. In the frame a diagram is drawn that is the height from before, and the page, at its end, went up by
        // the difference.
        var url = GenerateLongReport($"BackNav_R42_{engine}.html");
        await OpenAsync(page, url);
        await OpenAsync(page, url, "#sid-" + await page.Locator("details.scenario", new() { HasText = "Scenario 60.3" }).First.GetAttributeAsync("data-stable-id"));
        await ScrollSettledAsync(page);
        var stood = await page.EvaluateAsync<double[]>("""
            () => {
                const drawn = document.createElement('div'), y = scrollY;
                drawn.style.height = '900px';
                [...document.querySelectorAll('details.scenario')].find(s => s.querySelector('summary').textContent.includes('Scenario 60.3')).append(drawn);
                scrollBy(0, 400);
                return [scrollY - y, scrollY];
            }
            """);
        Assert.InRange(stood[0], 350, 450);
        await page.WaitForTimeoutAsync(300);
        await ScrollSettledAsync(page);
        Assert.InRange(await page.EvaluateAsync<double>("() => scrollY") - stood[1], -2, 2);
    });

    [Theory]
    [InlineData("chromium")]
    [InlineData("firefox")]
    [InlineData("webkit")]
    public Task R43_A_reload_far_down_a_scenario_of_many_steps_returns_to_the_step(string engine) => InEngineAsync(engine, async page =>
    {
        // The browser lays the scenario out only near the window and counts it at a line or two until then. The place, thousands
        // of pixels below its title, stood among the scenarios after it, with the scenario itself too far above to be laid out.
        var features = Enumerable.Range(1, 30).Select(f => new Feature
        {
            DisplayName = $"Feature {f:00}",
            Scenarios = [.. Enumerable.Range(1, 3).Select(s => new Scenario
            {
                Id = $"f{f}s{s}", DisplayName = $"Scenario {f:00}.{s}", Result = ExecutionResult.Passed,
                Steps = [.. Enumerable.Range(1, (f, s) == (20, 2) ? 300 : 40).Select(k => new ScenarioStep { Keyword = "Then", Text = $"tray {k:000} of {f:00}.{s} bakes", Status = ExecutionResult.Passed })]
            })]
        }).ToArray();
        var path = ReportGenerator.GenerateHtmlReport([], features, DateTime.UtcNow, DateTime.UtcNow, null, Path.Combine(TempDir, $"BackNav_R43_{engine}.html"), "Bakery", true,
            toggleDefaults: ResolvedToggleDefaults.BuiltIn with { FeaturesExpanded = true, ScenariosExpanded = true });
        File.Copy(path, Path.Combine(OutputDir, Path.GetFileName(path)), true);
        await OpenAsync(page, new Uri(path).AbsoluteUri);
        await page.Mouse.ClickAsync(4, 400);
        // by its title, so the browser lays it out: until then its steps have boxes, but not where a reader could see them
        await page.Locator("details.scenario", new() { HasText = "Scenario 20.2" }).First.EvaluateAsync("s => s.scrollIntoView()");
        await ScrollSettledAsync(page);
        const string step = "[...document.querySelectorAll('.step')].find(s => s.textContent.includes('tray 280 of 20.2'))", top = step + ".getBoundingClientRect().top";
        const string shows = "() => { const s = " + step + ", r = s.getBoundingClientRect(); return s.contains(document.elementFromPoint(r.left + 30, r.top + r.height / 2)); }";
        for (var aim = 0; aim < 3; aim++)
        {
            await page.EvaluateAsync("() => scrollBy(0, " + top + " - innerHeight / 2)");
            await ScrollSettledAsync(page);
        }
        var was = await page.EvaluateAsync<double>("() => " + top);
        Assert.InRange(was, 100, ViewportHeight - 100);
        Assert.True(await page.EvaluateAsync<bool>(shows), "premise: the step is on the screen");
        Assert.True(await page.Locator("details.scenario", new() { HasText = "Scenario 20.2" }).First.EvaluateAsync<double>("s => s.getBoundingClientRect().top") < -5 * ViewportHeight, "premise: the scenario's title is far above the window");

        await page.ReloadAsync();
        await page.Locator("details.feature").First.WaitForAsync();
        await SettledAsync(page, 0);
        await ScrollSettledAsync(page);
        Assert.InRange(await page.EvaluateAsync<double>("() => " + top) - was, -2, 2);
        Assert.True(await page.EvaluateAsync<bool>(shows), "the step has its place and other scenarios are shown there");
    });

    [Theory]
    [InlineData("chromium", "at once")]
    [InlineData("webkit", "at once")]
    [InlineData("chromium", "while away")]
    public Task R44_A_phone_turned_on_its_side_still_shows_what_the_link_led_to(string engine, string turned) => InEngineAsync(engine, async page =>
    {
        // A short scenario lands in the middle of the window. Held at that height in a window half as high, its title stood at
        // the very end of it, and what showed was the scenarios above.
        await page.SetViewportSizeAsync(390, 844);
        var url = GenerateLongReport($"BackNav_R44_{engine}_{turned.Length}.html");
        await OpenAsync(page, url);
        var named = page.Locator("details.scenario", new() { HasText = "Scenario 30.2" }).First;
        var sid = await named.GetAttributeAsync("data-stable-id");
        if (turned == "at once") await OpenAsync(page, url, "#sid-" + sid);
        else await ActAsync(page, () => page.EvaluateAsync("hash => { location.hash = hash; }", "#sid-" + sid));
        await ScrollSettledAsync(page);
        const string stands = "s => { const t = s.querySelector('summary').getBoundingClientRect(); return [t.top, t.bottom, document.querySelector('.toolbar-row.report-nav').getBoundingClientRect().bottom]; }";
        var was = await named.EvaluateAsync<double[]>(stands);
        Assert.InRange(was[0], 300, 450);

        // (the browser's own Back and Forward, which no press announces to the page)
        if (turned == "while away") await BackAsync(page);
        await page.SetViewportSizeAsync(844, 390);
        if (turned == "while away") await ForwardAsync(page);
        await ScrollSettledAsync(page);
        var side = await named.EvaluateAsync<double[]>(stands);
        Assert.InRange(side[0], side[2], 300);

        await page.SetViewportSizeAsync(390, 844);
        await ScrollSettledAsync(page);
        Assert.InRange((await named.EvaluateAsync<double[]>(stands))[0] - was[0], -2, 2);
    });

    [Theory]
    [InlineData("the header grows")]
    [InlineData("a phone turned on its side")]
    public async Task R45_A_reader_at_the_top_of_the_page_is_returned_to_the_top(string later)
    {
        // The place is kept by the first thing under the bar that has an address, there the first feature, half a window down.
        // Held to that, the page scrolled down by whatever came to stand above it.
        await Page.SetViewportSizeAsync(390, 844);
        await OpenAsync(GenerateLongReport($"BackNav_R45_{later.Length}.html"));
        await WheelAsync(900);
        await WheelAsync(-1200);
        Assert.Equal(0, await Page.EvaluateAsync<double>("() => scrollY"));

        await Page.ReloadAsync();
        await Page.Locator("details.feature").First.WaitForAsync();
        await SettledAsync(Page, 0);
        await ScrollSettledAsync(Page);
        if (later == "the header grows") await Page.EvaluateAsync("() => { document.querySelector('.report-tabs').style.paddingTop = '200px'; }");
        else await Page.SetViewportSizeAsync(844, 390);
        await Page.WaitForTimeoutAsync(300);
        await ScrollSettledAsync(Page);
        Assert.Equal(0, await Page.EvaluateAsync<double>("() => scrollY"));
    }

    [Fact]
    public async Task R46_A_report_shorter_than_the_window_until_its_diagram_is_drawn_is_not_at_its_top()
    {
        // Loaded again, the page cannot scroll until the diagram is there. A second reload then finds it at its very top, which
        // is not the place.
        await Page.SetViewportSizeAsync(1280, 1000);
        var url = TallDiagrams("BackNav_R46.html", scenarios: 3);
        await OpenAsync(url);
        await OpenAsync(url, "#sid-" + await Page.Locator("details.scenario").Nth(1).GetAttributeAsync("data-stable-id"));
        var title = Page.Locator("details.scenario").Nth(1).Locator(":scope > summary");
        var svg = Page.Locator("details.scenario").Nth(1).Locator(".plantuml-browser svg").First;
        await svg.WaitForAsync(new() { State = WaitForSelectorState.Attached, Timeout = 60000 });
        await DrawnAndStillAsync(Page);
        await Page.Mouse.ClickAsync(4, 400);
        // (twice: the bar is pinned to the window only once the page has scrolled past it)
        for (var aim = 0; aim < 2; aim++)
        {
            await title.EvaluateAsync("s => scrollBy(0, s.getBoundingClientRect().top - document.querySelector('.toolbar-row.report-nav').getBoundingClientRect().bottom - 10)");
            await DrawnAndStillAsync(Page);
        }
        var top = await title.EvaluateAsync<double>("s => s.getBoundingClientRect().top");
        Assert.InRange(top, 0, 200);

        await Page.AddInitScriptAsync(DrawnOnceTold);
        for (var reload = 0; reload < 2; reload++)
        {
            await Page.ReloadAsync();
            await Page.Locator("details.feature").First.WaitForAsync();
            await SettledAsync(Page, 0);
            Assert.True(await Page.EvaluateAsync<double>("() => scrollY") == 0, "premise: the page cannot scroll yet");
        }
        await Page.EvaluateAsync("() => window.__draw()");
        await svg.WaitForAsync(new() { State = WaitForSelectorState.Attached, Timeout = 60000 });
        await DrawnAndStillAsync(Page);
        Assert.InRange(await title.EvaluateAsync<double>("s => s.getBoundingClientRect().top") - top, -2, 2);
    }

    [Theory]
    [InlineData("a landing let go")]
    [InlineData("the filter box opened")]
    public async Task R47_What_comes_in_the_middle_of_a_zoom_leaves_the_browsers_anchoring_off(string between)
    {
        // The zoom keeps the reader's place itself, from the change to the frame after, with the browser's own anchoring off.
        // Whoever else had it off in between gave it back too early, and both would have made up for what the zoom changed.
        var url = TallDiagrams($"BackNav_R47_{between.Length}.html", scenarios: 3);
        await OpenAsync(url);
        await OpenAsync(url, "#sid-" + await Page.Locator("details.scenario").Nth(1).GetAttributeAsync("data-stable-id"));
        var box = Page.Locator("details.scenario").Nth(1).Locator("[data-diagram-type='plantuml']").First;
        await box.Locator("svg").First.WaitForAsync(new() { State = WaitForSelectorState.Attached, Timeout = 60000 });
        await DrawnAndStillAsync(Page);
        if (between != "a landing let go") await Page.Mouse.ClickAsync(4, 400);

        var states = await ZoomSliderOf(box).EvaluateAsync<string[]>("""
            async (slider, between) => {
                const state = () => getComputedStyle(document.documentElement).overflowAnchor + (window._landing ? ', held' : ''), states = [state()];
                slider.value = String(Number(slider.value) - 20);
                slider.dispatchEvent(new Event('input', { bubbles: true }));
                if (between === 'a landing let go') window.dispatchEvent(new WheelEvent('wheel'));
                else {
                    // it gives the anchoring back in the next frame, and the zoom once that frame is painted
                    document.querySelector('.nav-filters-toggle').click();
                    await Promise.race([new Promise(r => requestAnimationFrame(r)), new Promise(r => setTimeout(r, 2000))]);
                }
                states.push(state());
                await new Promise(r => setTimeout(r, 500));
                states.push(state());
                return states;
            }
            """, between);
        Assert.Equal([between == "a landing let go" ? "none, held" : "auto", "none", "auto"], states);
    }
}
