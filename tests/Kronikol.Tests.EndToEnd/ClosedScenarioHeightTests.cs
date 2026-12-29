using Microsoft.Playwright;

namespace Kronikol.Tests.EndToEnd;

/// <summary>
/// The height of closed scenarios (5.45.4, plans/BACK_LANDING_PLAN.md 4.6). The browser lays a scenario out only near the
/// window (<c>content-visibility: auto</c>) and counts the rest at a height: a placeholder until one is first drawn, and what
/// it was last drawn at from then on. So a list of closed ones stood at nearly three times its height until it was scrolled
/// through, and after Collapse all at the height it had open, in Safari with the rows drawn that tall, blank but for a title.
/// With the heights right the page grows or shrinks at once, so the fold buttons keep what is being read where it was.
/// </summary>
[Collection(PlaywrightCollections.Scenarios)]
public class ClosedScenarioHeightTests : PlaywrightTestBase
{
    public ClosedScenarioHeightTests(PlaywrightFixture fixture) : base(fixture) { }

    protected override int ViewportWidth => 1280;
    protected override int ViewportHeight => 700;

    /// <summary>A frame the page has painted, and with it the browser's own bookkeeping of what it skips. A page that paints none holds it for two seconds.</summary>
    private const string Painted = "const painted = () => Promise.race([new Promise(r => setTimeout(r, 2000)), new Promise(r => requestAnimationFrame(() => { const c = new MessageChannel(); c.port1.onmessage = r; c.port2.postMessage(0); }))]);";

    private async Task OpenLongAsync(IPage page, string fileName, string hash = "")
    {
        await page.GotoReportAsync(GenerateLongReport(fileName) + hash);
        await page.WaitForFunctionAsync("() => +(document.documentElement.getAttribute('data-kron-nav') || 0) > 0", null, new() { PollingInterval = 200, Timeout = 60000 });
    }

    [Theory]
    [InlineData("chromium")]
    [InlineData("firefox")]
    [InlineData("webkit")]
    public Task What_is_being_read_holds_still_as_the_closed_scenarios_round_it_are_drawn(string engine) => AnsweredAsync(() => InEngineAsync(engine, async page =>
    {
        // A closed scenario is a line, 46.5 px, and counted at 175 until 5.45.4: what was being read moved up to 500 px as the
        // ones round it were drawn, in every engine. It is also what moved under #235's reader between the note of their
        // place and their press.
        await OpenLongAsync(page, $"ClosedScenarios_{engine}.html");
        await page.EvaluateAsync("async () => {" + Painted + " document.querySelectorAll('details.feature').forEach(f => { f.open = true; }); await painted(); await painted(); }");
        var loaded = await HeightAsync(page);

        await ReadingHoldsStillAsync(page, screens: 8);
        await page.EvaluateAsync("() => { document.querySelectorAll('details.scenario').forEach(s => { s.style.contentVisibility = 'visible'; }); }");
        Assert.InRange(loaded / await HeightAsync(page), 0.97, 1.03);
    }));

    private static Task<double> HeightAsync(IPage page) => page.EvaluateAsync<double>("() => document.documentElement.scrollHeight");

    /// <summary>Reads on, most of a window at a time (up where <paramref name="screens"/> is negative): the scenario in the middle stays there as those round it are laid out.</summary>
    private static async Task ReadingHoldsStillAsync(IPage page, int screens)
    {
        var seen = await page.EvaluateAsync<double[]>("async screens => {" + Painted + """
                let most = 0, seen = 0;
                for (let i = 0; i < Math.abs(screens) && (screens > 0 || scrollY > 0); i++) {
                    scrollBy(0, Math.sign(screens) * innerHeight * 0.8);
                    const read = document.elementsFromPoint(innerWidth / 2, innerHeight / 2).map(e => e.closest('details.scenario')).find(Boolean);
                    if (!read) continue;
                    const top = read.getBoundingClientRect().top;
                    for (let k = 0; k < 4; k++) await painted();
                    most = Math.max(most, Math.abs(read.getBoundingClientRect().top - top));
                    seen++;
                }
                return [most, seen];
            }
            """, screens);
        Assert.True(seen[1] >= 4, $"premise: a scenario was in the middle of the window ({seen[1]} screens)");
        Assert.InRange(seen[0], 0, 8);
    }

    /// <summary>
    /// The scenarios of the page whose box is not their title's height and their own padding, and those of the ones on the
    /// screen, at six places down the page, whose title is not there to be pointed at.
    /// </summary>
    private static Task<string[]> WrongRowsAsync(IPage page) => page.EvaluateAsync<string[]>("async () => {" + Painted + """
            const wrong = [], name = s => s.querySelector('summary').textContent.trim().substring(0, 13);
            for (const s of document.querySelectorAll('details.scenario')) {
                const cs = getComputedStyle(s), own = parseFloat(cs.paddingTop) + parseFloat(cs.paddingBottom) + parseFloat(cs.borderBottomWidth) + parseFloat(cs.borderTopWidth);
                const extra = s.getBoundingClientRect().height - s.querySelector('summary').getBoundingClientRect().height - own;
                if (Math.abs(extra) > 2) wrong.push(name(s) + ' is ' + Math.round(extra) + ' px too tall');
            }
            for (let k = 1; k <= 6; k++) {
                scrollTo(0, k * document.documentElement.scrollHeight / 8);
                for (let i = 0; i < 6; i++) await painted();
                for (const s of document.querySelectorAll('details.scenario')) {
                    const r = s.getBoundingClientRect();
                    if (r.top < 160 || r.top > innerHeight - 60) continue;
                    const hit = document.elementFromPoint(r.left + 60, r.top + 22);
                    if (!hit || !hit.closest('summary') || hit.closest('details.scenario') !== s) wrong.push(name(s) + ' shows no title');
                }
            }
            return wrong;
        }
        """);

    /// <summary>Goes through the page from the top to its end, so that the browser lays every scenario out: half a window at a time, as a longer step can pass one by on a busy machine.</summary>
    private static Task ReadToTheEndAsync(IPage page) => page.EvaluateAsync("async () => {" + Painted + """
            scrollTo(0, 0);
            for (let i = 0; i < 400 && scrollY + innerHeight < document.documentElement.scrollHeight - 2; i++) { scrollBy(0, innerHeight * 0.5); await painted(); await painted(); }
            for (let i = 0; i < 6; i++) await painted();
        }
        """);

    private static async Task DrawEveryScenarioAsync(IPage page)
    {
        await ReadToTheEndAsync(page);
        await page.EvaluateAsync("async () => {" + Painted + " scrollTo(0, 0); for (let i = 0; i < 6; i++) await painted(); }");
    }

    private const string GivenAndOnTheScreen = "[...document.querySelectorAll('.kron-opened-at-once')].filter(s => { const r = s.getBoundingClientRect(); return r.bottom > 0 && r.top < innerHeight; }).map(s => s.querySelector('summary').textContent.trim())";

    /// <summary>The scenarios that stand at a height the page gave them, until the browser lays them out.</summary>
    private static Task<int> GivenAHeightAsync(IPage page) => page.Locator("details.scenario.kron-opened-at-once").CountAsync();

    [Theory]
    [InlineData("chromium", "in open features")]
    [InlineData("firefox", "in open features")]
    [InlineData("webkit", "in open features")]
    [InlineData("chromium", "in closed features")]
    [InlineData("webkit", "in closed features")]
    [InlineData("chromium", "hidden by the filter")]
    [InlineData("webkit", "hidden by the filter")]
    public Task Scenarios_closed_all_at_once_stand_at_their_titles_height_and_show_it(string engine, string standing) => AnsweredAsync(() => InEngineAsync(engine, async page =>
    {
        // most of them where the browser lays nothing out: what they had open is noted until they show again
        await OpenLongAsync(page, $"ClosedAtOnce_{engine}_{standing.Length}.html");
        await FoldAllAsync(page, "scenarios", expand: true);
        await DrawEveryScenarioAsync(page);

        if (standing == "in closed features") await FoldAllAsync(page, "features", expand: false);
        if (standing == "hidden by the filter") await FillSearchBar(page, "\"Scenario 04.2\"");
        await FoldAllAsync(page, "scenarios", expand: false);
        await TwoAnimationFramesAsync(page);
        await TwoAnimationFramesAsync(page);
        if (standing == "in closed features") await FoldAllAsync(page, "features", expand: true);
        if (standing == "hidden by the filter") await FillSearchBar(page, "");

        Assert.Equal(180, await page.Locator("details.scenario:not([open])").CountAsync());
        // they were laid out for real for a moment, and are the browser's to skip again: on 2,000 scenarios every action
        // after it took up to three times as long, and Safari's way to it slowed the others
        await TwoAnimationFramesAsync(page);
        await TwoAnimationFramesAsync(page);
        Assert.Equal(["auto block"], await page.EvaluateAsync<string[]>("() => [...new Set([...document.querySelectorAll('details.scenario')].map(s => { const c = getComputedStyle(s); return c.contentVisibility + ' ' + c.display; }))]"));
        Assert.Empty(await WrongRowsAsync(page));
    }));

    [Fact]
    public Task The_scenario_a_filter_opened_stands_at_its_titles_height_once_the_filter_is_emptied() => AnsweredAsync(async () =>
    {
        // one match is opened with its feature, drawn, and closed again as the filter is emptied from far below it
        await OpenLongAsync(Page, "ClosedByFilter.html");
        await FoldAllAsync(Page, "features", expand: true);
        await OpenFilterRowsAsync();
        await Page.Locator("#filtering-box #searchbar").FillAsync("\"Scenario 04.2\"");
        await Page.WaitForFunctionAsync("() => document.querySelectorAll('details.scenario[open]').length === 1", null, new() { PollingInterval = 200 });
        await Page.Locator("details.scenario[open]").ScrollIntoViewIfNeededAsync();
        await TwoAnimationFramesAsync(Page);

        await Page.EvaluateAsync("""
            () => {
                const s = document.querySelector('details.scenario[open]');
                s.style.marginTop = '4000px';   // off the screen as it is closed
            }
            """);
        await TwoAnimationFramesAsync(Page);
        await Page.Locator("#filtering-box #searchbar").FillAsync("");
        await Page.WaitForFunctionAsync("() => document.querySelectorAll('details.scenario[open]').length === 0", null, new() { PollingInterval = 200 });
        await Page.Locator("#filtering-box .filters-close").ClickAsync();
        Assert.Empty(await WrongRowsAsync(Page));
    });

    [Theory]
    [InlineData("chromium")]
    [InlineData("firefox")]
    [InlineData("webkit")]
    public Task Scenarios_opened_again_all_at_once_count_at_the_height_they_had_open(string engine) => AnsweredAsync(() => InEngineAsync(engine, async page =>
    {
        // The browser has noted by then what each stands at closed, and it counted them at that: the page stood at half its
        // height, End stopped up to 3,600 px short of it, and going up it grew over the reader at every scenario
        await OpenLongAsync(page, $"OpenedAgain_{engine}.html");
        await FoldAllAsync(page, "scenarios", expand: true);
        await DrawEveryScenarioAsync(page);
        var open = await HeightAsync(page);
        await FoldAllAsync(page, "scenarios", expand: false);
        await DrawEveryScenarioAsync(page);
        Assert.InRange(await HeightAsync(page), 0, open * 0.6);

        await FoldAllAsync(page, "scenarios", expand: true);
        await WaitForStillAsync(page);
        Assert.InRange(await HeightAsync(page), open - 110, open + 110);
        // the End key goes through the page in a few frames, and what it passes is laid out a frame after it is on the screen
        await page.Mouse.ClickAsync(4, 400);
        await page.Keyboard.PressAsync("End");
        await WaitForStillAsync(page);
        Assert.InRange(await page.EvaluateAsync<double>("() => document.documentElement.scrollHeight - innerHeight - scrollY"), -2, 2);
        await ReadingHoldsStillAsync(page, screens: -8);
    }));

    [Theory]
    [InlineData("chromium")]
    [InlineData("webkit")]
    public Task Scenarios_a_filter_hid_as_all_closed_count_at_the_height_they_had_open(string engine) => AnsweredAsync(() => InEngineAsync(engine, async page =>
    {
        // One that is hidden has no height to ask for by then, those that were on the screen as the filter came on among them
        await OpenLongAsync(page, $"HiddenAsAllClosed_{engine}.html");
        await FoldAllAsync(page, "scenarios", expand: true);
        await DrawEveryScenarioAsync(page);
        var open = await HeightAsync(page);
        await page.EvaluateAsync("() => scrollTo(0, document.documentElement.scrollHeight / 2)");
        await WaitForStillAsync(page);
        await FillSearchBar(page, "\"Scenario 04.2\"");
        await page.WaitForFunctionAsync("() => [...document.querySelectorAll('details.scenario')].filter(s => s.getClientRects().length).length === 1", null, new() { PollingInterval = 200 });
        await FoldAllAsync(page, "scenarios", expand: false);
        await FillSearchBar(page, "");
        await page.WaitForFunctionAsync("() => [...document.querySelectorAll('details.feature')].filter(s => s.getClientRects().length).length === 60", null, new() { PollingInterval = 200 });
        await page.EvaluateAsync("() => scrollTo(0, 0)");
        await WaitForStillAsync(page);
        await FoldAllAsync(page, "scenarios", expand: true);
        await WaitForStillAsync(page);
        Assert.InRange(await HeightAsync(page), open - 110, open + 110);
    }));

    [Fact]
    public Task Scenarios_opened_again_with_their_features_closed_in_between_count_at_the_height_they_had_open() => AnsweredAsync(async () =>
    {
        // closed first with their features, open as they are, and then as they stand closed in them
        await OpenLongAsync(Page, "OpenedAgainInFeatures.html");
        await FoldAllAsync(Page, "scenarios", expand: true);
        await DrawEveryScenarioAsync(Page);
        var open = await HeightAsync(Page);
        foreach (var closing in new[] { new[] { "features", "scenarios" }, ["scenarios", "features"] })
        {
            foreach (var noun in closing)
            {
                await FoldAllAsync(Page, noun, expand: false);
                await WaitForStillAsync(Page);
            }
            await FoldAllAsync(Page, "scenarios", expand: true);
            await WaitForStillAsync(Page);
            Assert.Equal(0, await Page.Locator("details.feature:not([open])").CountAsync());
            Assert.InRange(await HeightAsync(Page), open - 110, open + 110);
        }
    });

    [Theory]
    [InlineData("chromium")]
    [InlineData("firefox")]
    [InlineData("webkit")]
    public Task Scenarios_opened_right_after_they_were_closed_count_at_the_height_they_had_open(string engine) => AnsweredAsync(() => InEngineAsync(engine, async page =>
    {
        // a frame on, as on a page that stalls: the page still has them laid out as they closed, so the browser skips none of them
        await OpenLongAsync(page, $"OpenedRightAfter_{engine}.html");
        await FoldAllAsync(page, "scenarios", expand: true);
        await DrawEveryScenarioAsync(page);
        var open = await HeightAsync(page);
        for (var time = 0; time < 2; time++)
        {
            Assert.InRange(await page.EvaluateAsync<int>("async () => {" + Painted + """
                    const press = way => document.querySelector(`.fold-btn.fold-${way}[data-fold="scenarios"]`).click();
                    // (that frame can go by between two words of this script)
                    for (let tries = 0, still = 0; ; tries++) {
                        press('collapse');
                        await painted();
                        still = document.querySelectorAll('.kron-closed-at-once').length;
                        press('expand');
                        if (still || tries > 9) return still;
                        await new Promise(r => setTimeout(r, 400));
                    }
                }
                """), engine == "firefox" ? 0 : 100, 180);   // (a busy Firefox can leave a script no word between two frames)
            await WaitForStillAsync(page);
            Assert.Equal(0, await page.Locator("details.scenario:not([open])").CountAsync());
            Assert.InRange(await HeightAsync(page), open - 110, open + 110);
            // one on the screen goes by its own height: a section closed in it takes its room away
            Assert.Empty(await page.EvaluateAsync<string[]>("() => " + GivenAndOnTheScreen));
        }
    }));

    [Theory]
    [InlineData("chromium")]
    [InlineData("webkit")]
    public Task Scenarios_opened_for_the_first_time_count_as_ones_never_seen_and_then_at_their_own_height(string engine) => AnsweredAsync(() => InEngineAsync(engine, async page =>
    {
        // the list of closed ones has been read, so the browser has a height of each, and none that says how tall it is open
        await OpenLongAsync(page, $"OpenedFirst_{engine}.html");
        await FoldAllAsync(page, "features", expand: true);
        await DrawEveryScenarioAsync(page);
        Assert.Empty(await page.EvaluateAsync<string[]>("() => { document.querySelector('.fold-btn.fold-expand[data-fold=\"scenarios\"]').click(); return " + GivenAndOnTheScreen + "; }"));
        await WaitForStillAsync(page);
        var guessed = await HeightAsync(page);
        Assert.InRange(await GivenAHeightAsync(page), 100, 180);
        // on paper every one is laid out, and has no room under it
        await page.EmulateMediaAsync(new() { Media = Media.Print });
        Assert.Equal("0px", await page.EvaluateAsync<string>("() => getComputedStyle(document.querySelector('.kron-opened-at-once')).minHeight.replace('auto', '0px')"));
        await page.EmulateMediaAsync(new() { Media = Media.Screen });

        // Read to the end each has its own height, those that were on the screen as they opened too, and going back up it all holds still
        for (var pass = 0; pass < 3 && await GivenAHeightAsync(page) > 0; pass++) await ReadToTheEndAsync(page);
        Assert.Equal(0, await GivenAHeightAsync(page));
        await WaitForStillAsync(page);
        Assert.InRange(guessed / await HeightAsync(page), 0.9, 1.4);
        await ReadingHoldsStillAsync(page, screens: -80);
    }));

    private const string Foot = "document.querySelector('.toolbar-row.report-nav').getBoundingClientRect().bottom";
    private static string TopOf(string name) => $"[...document.querySelectorAll('details.feature, details.scenario')].find(c => c.querySelector('summary').textContent.includes('{name}')).querySelector('summary').getBoundingClientRect().top";

    [Theory]
    [InlineData("chromium")]
    [InlineData("firefox")]
    [InlineData("webkit")]
    public Task Collapse_all_brings_the_title_of_what_is_being_read_under_the_bar(string engine) => AnsweredAsync(() => InEngineAsync(engine, async page =>
    {
        await OpenLongAsync(page, $"CollapseKeepsPlace_{engine}.html");
        await FoldAllAsync(page, "scenarios", expand: true);
        await DrawEveryScenarioAsync(page);
        // the title of 40.2 has just gone under the bar, its step still shows
        for (var aim = 0; aim < 6; aim++)
        {
            await page.EvaluateAsync("() => scrollBy(0, " + TopOf("Scenario 40.2") + " - " + Foot + " + 34)");
            await WaitForStillAsync(page);
        }
        Assert.InRange(await page.EvaluateAsync<double>("() => " + TopOf("Scenario 40.2") + " - " + Foot), -36, -32);

        await FoldAllAsync(page, "scenarios", expand: false);
        await WaitForStillAsync(page);
        Assert.InRange(await page.EvaluateAsync<double>("() => " + TopOf("Scenario 40.2") + " - " + Foot), 0, 40);

        // its feature's title is above the window by then where the feature is taller than what shows; scrolled so that it is
        await page.EvaluateAsync("() => scrollBy(0, " + TopOf("Feature 40") + " - " + Foot + " + 80)");
        await WaitForStillAsync(page);
        await FoldAllAsync(page, "features", expand: false);
        await WaitForStillAsync(page);
        Assert.InRange(await page.EvaluateAsync<double>("() => " + TopOf("Feature 40") + " - " + Foot), 0, 40);
    }));

    [Theory]
    [InlineData("chromium", "Scenario 40.1", "scenarios")]
    [InlineData("firefox", "Scenario 40.1", "scenarios")]
    [InlineData("webkit", "Scenario 40.1", "scenarios")]
    [InlineData("chromium", "Feature 40", "features")]
    [InlineData("firefox", "Feature 40", "features")]
    [InlineData("webkit", "Feature 40", "features")]
    [InlineData("chromium", "Feature 40", "scenarios")]
    public Task Expand_all_keeps_the_first_title_below_the_bar_where_it_is(string engine, string read, string expanded) => AnsweredAsync(() => InEngineAsync(engine, async page =>
    {
        // Far down, with nothing above it drawn yet: each closed scenario or feature above grows as it opens. With the features
        // closed, the title of a scenario in one has a box all the same, and was taken for the one being read.
        await OpenLongAsync(page, $"ExpandKeepsPlace_{engine}_{read.Length}_{expanded}.html");
        if (read.StartsWith("Scenario", StringComparison.Ordinal)) await FoldAllAsync(page, "features", expand: true);
        await page.EvaluateAsync("name => [...document.querySelectorAll('details.feature, details.scenario')].find(s => s.querySelector('summary').textContent.includes(name)).scrollIntoView()", read);
        await WaitForStillAsync(page);
        var top = await page.EvaluateAsync<double>("() => " + TopOf(read));
        Assert.InRange(top, 0, ViewportHeight);

        await FoldAllAsync(page, expanded, expand: true);
        await WaitForStillAsync(page);
        Assert.Equal(0, await page.Locator(expanded == "features" ? "details.feature:not([open])" : "details.scenario:not([open])").CountAsync());
        Assert.InRange(await page.EvaluateAsync<double>("() => " + TopOf(read)) - top, -2, 2);
    }));

    [Fact]
    public Task Collapse_all_takes_the_last_pixels_of_a_feature_for_the_end_of_it_and_not_for_what_is_read() => AnsweredAsync(async () =>
    {
        // the end of feature 40, the last pixels of a scenario that is open, is still under the bar, and 41's title is the first thing below it
        await OpenLongAsync(Page, "CollapseSliver.html");
        await FoldAllAsync(Page, "scenarios", expand: true);
        for (var aim = 0; aim < 4; aim++)
        {
            await Page.EvaluateAsync("() => { const f = [...document.querySelectorAll('details.feature')][39].getBoundingClientRect(); scrollBy(0, f.bottom - " + Foot + " - 10); }");
            await WaitForStillAsync(Page);
        }
        Assert.InRange(await Page.EvaluateAsync<double>("() => [...document.querySelectorAll('details.feature')][39].getBoundingClientRect().bottom - " + Foot), 8, 12);
        var top = await Page.EvaluateAsync<double>("() => " + TopOf("Feature 41"));

        await FoldAllAsync(Page, "features", expand: false);
        await WaitForStillAsync(Page);
        Assert.InRange(await Page.EvaluateAsync<double>("() => " + TopOf("Feature 41")) - top, -2, 2);
    });

    [Theory]
    [InlineData("scenarios", 14, "Scenario 40.1")]
    [InlineData("scenarios", 22, "Scenario 40.2")]
    [InlineData("features", 10, "Feature 40")]
    [InlineData("features", 24, "Feature 41")]
    public Task Expand_all_keeps_the_first_title_that_can_be_read(string expanded, int above, string read) => AnsweredAsync(async () =>
    {
        // The row of 40.1, or of feature 40, starts this far above the bar's foot. At the first of each two its title shows, at the
        // second the bar covers it and the row's end alone is below the bar: kept where it was, it opened there and pushed what the
        // reader saw first off the window. (A feature's words start 11 px further down their row than a scenario's.)
        await OpenLongAsync(Page, $"ExpandCovered_{expanded}_{above}.html");
        if (expanded == "scenarios") await FoldAllAsync(Page, "features", expand: true);
        var row = expanded == "scenarios" ? Row("40.1") : "document.querySelectorAll('details.feature')[39]";
        for (var aim = 0; aim < 4; aim++)
        {
            await Page.EvaluateAsync("above => scrollBy(0, " + row + ".getBoundingClientRect().top - " + Foot + " + above)", above);
            await WaitForStillAsync(Page);
        }
        Assert.True(await Page.EvaluateAsync<bool>("() => " + row + ".contains(document.elementFromPoint(innerWidth / 2, " + Foot + " + 20))"), "premise: it is what stands under the bar");
        var top = await Page.EvaluateAsync<double>("() => " + TopOf(read));

        await FoldAllAsync(Page, expanded, expand: true);
        await WaitForStillAsync(Page);
        Assert.InRange(await Page.EvaluateAsync<double>("() => " + TopOf(read)) - top, -2, 2);
    });

    private static string Row(string number) => $"[...document.querySelectorAll('details.scenario')].find(s => s.querySelector('summary').textContent.includes('Scenario {number}'))";

    [Fact]
    public Task Expand_all_does_not_take_the_line_under_a_feature_for_what_is_read() => AnsweredAsync(async () =>
    {
        // the last pixel of a feature is its own border, and stood just where the page is asked what is there
        await OpenLongAsync(Page, "ExpandBorder.html");
        await FoldAllAsync(Page, "features", expand: true);
        var next = 0;
        for (var f = 30; f < 50 && next == 0; f++)
        {
            for (var aim = 0; aim < 3; aim++)
            {
                await Page.EvaluateAsync("f => scrollBy(0, document.querySelectorAll('details.feature')[f].getBoundingClientRect().bottom - " + Foot + " - 20.5)", f);
                await WaitForStillAsync(Page);
            }
            if (await Page.EvaluateAsync<bool>("f => document.elementFromPoint(innerWidth / 2, " + Foot + " + 20) === document.querySelectorAll('details.feature')[f]", f)) next = f + 2;
        }
        Assert.True(next > 0, "premise: a feature ends on the line that is asked for");
        var top = await Page.EvaluateAsync<double>("() => " + TopOf($"Feature {next}"));

        await FoldAllAsync(Page, "scenarios", expand: true);
        await WaitForStillAsync(Page);
        Assert.InRange(await Page.EvaluateAsync<double>("() => " + TopOf($"Feature {next}")) - top, -2, 2);
    });

    [Theory]
    [InlineData("chromium", "scenarios")]
    [InlineData("firefox", "scenarios")]
    [InlineData("webkit", "scenarios")]
    [InlineData("chromium", "features")]
    public Task Collapse_all_in_a_frame_leaves_the_page_round_it_where_it_is(string engine, string collapsed) => AnsweredAsync(() => InEngineAsync(engine, async page =>
    {
        // As a CI's page shows a report. It was scrolled down to the frame's top, and a title was under the pointer in place of the
        // button. (Served, as WebKit lets no frame scroll the page round it where the two are files.)
        var name = $"CollapseInAFrame_{engine}_{collapsed}.html";
        GenerateLongReport(name);
        File.WriteAllText(Path.Combine(TempDir, "around.html"), $"<!DOCTYPE html><html><head><title>Viewer</title></head><body style=\"margin:0\"><div style=\"height:260px\">Build 1234</div><iframe src=\"{name}\" style=\"width:1260px;height:660px;border:0\"></iframe><div style=\"height:1500px\">The rest of it</div></body></html>");
        await using var server = LoopbackFileServer.Start(TempDir);
        await page.GotoReportAsync(server.UrlOf("around.html"));
        var frame = page.Frames.Single(f => f != page.MainFrame);
        await frame.WaitForFunctionAsync("() => +(document.documentElement.getAttribute('data-kron-nav') || 0) > 0", null, new() { PollingInterval = 200, Timeout = 60000 });
        await frame.EvaluateAsync("async () => {" + Painted + """
                document.querySelector('.fold-btn.fold-expand[data-fold="scenarios"]').click();
                for (let i = 0; i < 6; i++) { scrollBy(0, @Row.getBoundingClientRect().top - @Foot + 60); for (let k = 0; k < 6; k++) await painted(); }
            }
            """.Replace("@Row", Row("40.2")).Replace("@Foot", Foot));
        await page.EvaluateAsync("() => scrollTo(0, 100)");
        await TwoAnimationFramesAsync(page);
        Assert.InRange(await frame.EvaluateAsync<double>("() => " + TopOf("Scenario 40.2") + " - " + Foot), -60, -30);

        await frame.EvaluateAsync("async noun => {" + Painted + " document.querySelector(`.fold-btn.fold-collapse[data-fold=\"${noun}\"]`).click(); for (let k = 0; k < 12; k++) await painted(); }", collapsed);
        Assert.Equal(100, await page.EvaluateAsync<double>("() => scrollY"));
        Assert.InRange(await frame.EvaluateAsync<double>("() => " + TopOf(collapsed == "features" ? "Feature 40" : "Scenario 40.2") + " - " + Foot), 0, 40);
    }));

    [Theory]
    [InlineData(1280, 1)]
    [InlineData(390, 2)]
    public Task A_closed_scenario_counts_at_one_line_of_its_title_and_at_two_on_a_phone(int width, int lines) => AnsweredAsync(async () =>
    {
        // most titles take two there: at one, each row above the reader was a line taller than it had counted
        await Page.SetViewportSizeAsync(width, 844);
        await OpenLongAsync(Page, $"ClosedOnAPhone_{width}.html");
        await FoldAllAsync(Page, "features", expand: true);
        await TwoAnimationFramesAsync(Page);
        Assert.Equal(lines, await Page.EvaluateAsync<double>("""
            () => {
                const s = document.querySelectorAll('details.scenario')[120], cs = getComputedStyle(s), px = k => parseFloat(cs[k]);
                const words = s.getBoundingClientRect().height - px('paddingTop') - px('paddingBottom') - px('borderTopWidth') - px('borderBottomWidth');
                return words / (parseFloat(getComputedStyle(document.documentElement).getPropertyValue('--kron-fs-body')) * 1.5);
            }
            """), 2);
    });

    [Theory]
    [InlineData("chromium")]
    [InlineData("firefox")]
    [InlineData("webkit")]
    public Task Only_the_scenarios_the_browser_has_laid_out_are_laid_out_again(string engine) => AnsweredAsync(() => InEngineAsync(engine, async page =>
    {
        // It has noted a height of no other. Collapse all took a third of a second on 2,000 open scenarios with all of them laid
        // out again, and 8 ms without. The one a link opened is among them, though the page had it laid out itself.
        await OpenLongAsync(page, $"CollapseCost_{engine}.html");
        var sid = await page.Locator("details.scenario", new() { HasText = "Scenario 50.2" }).First.GetAttributeAsync("data-stable-id");
        await OpenLongAsync(page, $"CollapseCost_{engine}.html", "#sid-" + sid);
        await WaitForStillAsync(page);
        await page.Mouse.ClickAsync(4, 400);
        await page.EvaluateAsync("() => scrollTo(0, 0)");
        await WaitForStillAsync(page);
        await FoldAllAsync(page, "scenarios", expand: true);
        Assert.InRange(await GivenAHeightAsync(page), 1, 120);
        await page.EvaluateAsync("async () => {" + Painted + " for (let i = 0; i < 4; i++) { scrollBy(0, innerHeight * 0.9); await painted(); await painted(); } }");
        await WaitForStillAsync(page);

        var marked = await page.EvaluateAsync<int[]>("""
            () => {
                const all = [...document.querySelectorAll('details.scenario')], open = all.filter(s => s.open).length;
                document.querySelector('.fold-btn.fold-collapse[data-fold="scenarios"]').click();
                const marks = all.filter(s => s.classList.contains('kron-closed-at-once'));
                return [open, marks.length, marks.some(s => s.querySelector('summary').textContent.includes('Scenario 50.2')) ? 1 : 0];
            }
            """);
        Assert.Equal(180, marked[0]);
        Assert.InRange(marked[1], 10, 90);
        Assert.Equal(1, marked[2]);
        await TwoAnimationFramesAsync(page);
        await TwoAnimationFramesAsync(page);
        Assert.Empty(await WrongRowsAsync(page));
    }));

    [Fact]
    public Task A_scenario_on_the_screen_as_all_close_has_its_height_when_all_open_again() => AnsweredAsync(async () =>
    {
        // the browser has not skipped it since it opened, and so has said nothing of it
        await OpenLongAsync(Page, "OnTheScreenAsAllClose.html");
        await FoldAllAsync(Page, "features", expand: true);
        await Page.EvaluateAsync("() => scrollBy(0, " + TopOf("Scenario 40.2") + " - 300)");
        await WaitForStillAsync(Page);
        await FoldAllAsync(Page, "scenarios", expand: true);
        await WaitForStillAsync(Page);
        var height = "() => " + Row("40.2") + ".getBoundingClientRect().height";
        var open = await Page.EvaluateAsync<double>(height);

        await FoldAllAsync(Page, "scenarios", expand: false);
        await Page.EvaluateAsync("() => scrollTo(0, 0)");
        await WaitForStillAsync(Page);
        await FoldAllAsync(Page, "scenarios", expand: true);
        await WaitForStillAsync(Page);
        Assert.InRange(await Page.EvaluateAsync<double>(height), open - 2, open + 2);
    });

    [Fact]
    public Task A_scenario_that_comes_on_the_screen_goes_by_its_own_height_whether_or_not_the_browser_has_said_so() => AnsweredAsync(async () =>
    {
        // Chromium leaves out one that it skips and lays out again at once: a mark stayed on one in some 200 random steps
        await OpenLongAsync(Page, "NotSaid.html");
        await FoldAllAsync(Page, "features", expand: true);
        await DrawEveryScenarioAsync(Page);
        await Page.EvaluateAsync("() => addEventListener('contentvisibilityautostatechange', e => e.stopImmediatePropagation(), true)");
        await FoldAllAsync(Page, "scenarios", expand: true);
        Assert.InRange(await GivenAHeightAsync(Page), 100, 180);
        await Page.EvaluateAsync("async () => {" + Painted + " for (let i = 0; i < 6; i++) { scrollBy(0, innerHeight * 0.5); await painted(); await painted(); } }");
        await WaitForStillAsync(Page);
        Assert.InRange(await Page.EvaluateAsync<double>("() => scrollY"), 1000, 4000);
        Assert.Empty(await Page.EvaluateAsync<string[]>("() => " + GivenAndOnTheScreen));
    });

    [Fact]
    public Task Only_what_is_laid_out_is_watched_for_its_height() => AnsweredAsync(async () =>
    {
        // the browser looks at each one watched in every frame
        await Page.AddInitScriptAsync("""
            const Real = window.ResizeObserver, watched = window.__watched = new Set();
            window.ResizeObserver = class extends Real {
                observe(el, options) { if (el.matches('details.scenario')) watched.add(el); super.observe(el, options); }
                unobserve(el) { watched.delete(el); super.unobserve(el); }
            };
            """);
        await OpenLongAsync(Page, "WatchedScenarios.html");
        await FoldAllAsync(Page, "scenarios", expand: true);
        await ReadToTheEndAsync(Page);
        await WaitForStillAsync(Page);
        Assert.InRange(await Page.EvaluateAsync<int>("() => window.__watched.size"), 1, 60);
    });

    [Fact]
    public Task A_scenario_skipped_before_its_height_was_heard_of_is_asked_for_it() => AnsweredAsync(async () =>
    {
        // near the window for a frame alone, as the End key goes by: on a busy machine the page heard of no height for 1 to 4 of 180
        await Page.AddInitScriptAsync("""
            const Real = window.ResizeObserver;
            window.ResizeObserver = class extends Real {
                observe(el, options) { if (!el.matches('details.scenario') || el.classList.contains('kron-closed-at-once')) super.observe(el, options); }
            };
            """);
        await OpenLongAsync(Page, "NotHeardOf.html");
        await FoldAllAsync(Page, "scenarios", expand: true);
        await DrawEveryScenarioAsync(Page);
        var open = await HeightAsync(Page);
        await FoldAllAsync(Page, "scenarios", expand: false);
        await WaitForStillAsync(Page);
        await FoldAllAsync(Page, "scenarios", expand: true);
        await WaitForStillAsync(Page);
        Assert.InRange(await HeightAsync(Page), open - 110, open + 110);
    });

    [Fact]
    public Task A_browser_that_does_not_say_what_it_lays_out_is_left_to_its_own_count() => AnsweredAsync(async () =>
    {
        // Safari 17 and Firefox 124: a height given to a scenario there would stay on it, whatever becomes of it
        await Page.AddInitScriptAsync("delete window.oncontentvisibilityautostatechange; delete Window.prototype.oncontentvisibilityautostatechange;");
        await OpenLongAsync(Page, "NotToldOfLayout.html");
        await FoldAllAsync(Page, "scenarios", expand: true);
        await ReadToTheEndAsync(Page);
        await FoldAllAsync(Page, "scenarios", expand: false);
        await WaitForStillAsync(Page);
        await FoldAllAsync(Page, "scenarios", expand: true);
        Assert.Equal(180, await Page.Locator("details.scenario[open]").CountAsync());
        Assert.Equal(0, await GivenAHeightAsync(Page));
    });

    [Fact]
    public Task At_the_top_of_the_page_the_fold_buttons_keep_the_top() => AnsweredAsync(async () =>
    {
        // nothing above the first feature opens or closes, and what grows above it later belongs to the top as well
        await OpenLongAsync(Page, "FoldAtTheTop.html");
        await FoldAllAsync(Page, "features", expand: true);
        await TwoAnimationFramesAsync(Page);
        await Page.EvaluateAsync("() => { document.querySelector('.report-tabs').style.paddingTop = '200px'; }");
        await WaitForStillAsync(Page);
        Assert.Equal(0, await Page.EvaluateAsync<double>("() => scrollY"));
    });

    [Fact]
    public Task The_fold_buttons_measure_what_is_at_the_bar_and_not_every_card_above_it() => AnsweredAsync(async () =>
    {
        // a box read in a card the browser skips lays that one out: from the end of a report of 2,000 scenarios a press took 22 s
        await OpenLongAsync(Page, "FoldCost.html");
        await FoldAllAsync(Page, "features", expand: true);
        await Page.EvaluateAsync("() => scrollTo(0, document.documentElement.scrollHeight)");
        await WaitForStillAsync(Page);

        var read = await Page.EvaluateAsync<int[]>("async () => {" + Painted + """
                const rect = Element.prototype.getBoundingClientRect, read = [];
                for (const [noun, way] of [['scenarios', 'expand'], ['scenarios', 'collapse'], ['features', 'collapse'], ['features', 'expand']]) {
                    // (a button with nothing to do is dimmed, and lit again a frame after the other was pressed)
                    await painted(); await painted();
                    let boxes = 0;
                    Element.prototype.getBoundingClientRect = function () { boxes++; return rect.apply(this, arguments); };
                    document.querySelector(`.fold-btn.fold-${way}[data-fold="${noun}"]`).click();
                    Element.prototype.getBoundingClientRect = rect;
                    read.push(boxes);
                }
                // open scenarios in closed features: a height asked for there would lay each out
                await painted(); await painted();
                document.querySelector('.fold-btn.fold-expand[data-fold="scenarios"]').click(); await painted(); await painted();
                document.querySelector('.fold-btn.fold-collapse[data-fold="features"]').click(); await painted(); await painted();
                const style = window.getComputedStyle;
                let styles = 0;
                window.getComputedStyle = function (el) { if (el.matches('details.scenario')) styles++; return style.apply(window, arguments); };
                document.querySelector('.fold-btn.fold-collapse[data-fold="scenarios"]').click();
                window.getComputedStyle = style;
                return [...read, 1 + styles];
            }
            """);
        Assert.All(read, boxes => Assert.InRange(boxes, 1, 30));
        Assert.Equal(1, read[^1]);
    });

    private static Task WaitForStillAsync(IPage page) => HeldStillAsync(page, "scrollY + '|' + document.documentElement.scrollHeight", 500, 30000);
}
