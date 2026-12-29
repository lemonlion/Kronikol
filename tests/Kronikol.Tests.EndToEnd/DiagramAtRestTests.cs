namespace Kronikol.Tests.EndToEnd;

/// <summary>
/// A part is drawn first and sized a frame later, or later still when it is far from the window. The waits looked for every part
/// drawn and nothing left to size, which is also true in the frame between the two. On 2026-12-29 a fact that counts what a
/// toggle resizes counted the first drawing's last part instead (run 52560668007; 5 rounds of 154 on a busy machine).
/// </summary>
[Collection(PlaywrightCollections.Zoom)]
public class DiagramAtRestTests : PlaywrightTestBase
{
    public DiagramAtRestTests(PlaywrightFixture fixture) : base(fixture) { }

    /// <summary>Every frame a second late once <c>window.__slow</c> is set, so the frame between is longer than a poll and a slow machine.</summary>
    private const string SlowFrames = """
        const next = window.requestAnimationFrame.bind(window), waiting = new Map();
        let last = 0;
        window.requestAnimationFrame = f => {
            const id = ++last;
            waiting.set(id, f);
            setTimeout(() => next(t => { const g = waiting.get(id); waiting.delete(id); if (g) g(t); }), window.__slow ? 1000 : 0);
            return id;
        };
        window.cancelAnimationFrame = id => { waiting.delete(id); };
        """;

    [Fact]
    public async Task A_diagram_whose_last_part_has_just_been_drawn_is_waited_for_until_that_part_is_sized()
    {
        await Page.AddInitScriptAsync(SlowFrames);
        await Page.SetViewportSizeAsync(2400, 400);
        await Page.GotoReportAsync(ReportTestHelper.GenerateReportWithDiagramInParts(TempDir, OutputDir, "AtRest.html", LinedUpPartsTests.EdgeSource(), 900));
        await Page.Locator("details.feature").First.WaitForAsync();
        await ExpandFirstScenarioWithDiagram();
        await Page.EvaluateAsync("() => window._renderDiagramsInContainer(document.body)");
        await ZoomFacts.WaitForSliderAsync(Page, 0);

        // the last part as the engine has just drawn it, and the slider asked for in the next frame, as the page does then
        var far = await Page.EvaluateAsync<bool>("""
            () => {
                window.__slow = true;
                const c = document.querySelector("[data-diagram-type='plantuml']");
                const part = Array.from(c.querySelectorAll(':scope > .puml-fragment')).pop(), svg = part.querySelector(':scope > svg');
                const drawn = svg.cloneNode(true);
                drawn.removeAttribute('style');
                svg.replaceWith(drawn);
                requestAnimationFrame(() => window._addZoomButton(part));
                return part.getBoundingClientRect().top > 2 * innerHeight;
            }
            """);
        Assert.True(far, "premise: the last part is far from the window, so it is sized after the ones near it");

        await ZoomFacts.WaitForSliderAsync(Page, 0);

        Assert.Equal("sized", await Page.EvaluateAsync<string>("""
            () => {
                const c = document.querySelector("[data-diagram-type='plantuml']");
                const bare = Array.from(c.querySelectorAll(':scope > .puml-fragment > svg')).filter(s => !s.style.width).length;
                return c._zoomPending || bare ? `${bare} part(s) without a size, more to size: ${!!c._zoomPending}` : 'sized';
            }
            """));
    }
}
