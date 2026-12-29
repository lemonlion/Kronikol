using Microsoft.Playwright;

namespace Kronikol.Tests.EndToEnd;

/// <summary>
/// The waits for a page to hold still. Each kept what it had last seen in the page, and the next one found it there: a page that had
/// not yet begun to move had, by that note, been still for long enough, and the wait was over before the scroll. A slow machine is
/// late like that: <c>BackForwardLandingTests.R45</c>, which turns the wheel down and up again, was red in every CI run after 5.42.1
/// and green on the machine it was written on.
/// </summary>
[Collection(PlaywrightCollections.Reports)]
public class HeldStillTests : BackForwardTestBase
{
    public HeldStillTests(PlaywrightFixture fixture) : base(fixture) { }

    private Task OpenTallPageAsync(string script = "") =>
        Page.SetContentAsync($"<html><body style=\"margin:0\"><div style=\"height:8000px\">tall</div><script>{script}</script></body></html>");

    private Task<double> ScrollYAsync() => Page.EvaluateAsync<double>("() => scrollY");

    private Task ScrollLateAsync(int to) => Page.EvaluateAsync($"() => {{ setTimeout(() => scrollTo(0, {to}), 300); }}");

    /// <summary>The second is later than the page has to hold still.</summary>
    [Theory]
    [InlineData(300)]
    [InlineData(900)]
    public async Task A_wheel_turned_again_is_waited_for_again(int lateMs)
    {
        await OpenTallPageAsync($"addEventListener('wheel', e => {{ e.preventDefault(); setTimeout(() => scrollBy(0, e.deltaY), {lateMs}); }}, {{ passive: false }});");

        await WheelAsync(900);
        Assert.Equal(900, await ScrollYAsync());
        await WheelAsync(-1200);
        Assert.Equal(0, await ScrollYAsync());
    }

    [Fact]
    public async Task A_wheel_the_page_has_no_room_for_is_not_waited_for()
    {
        await OpenTallPageAsync();

        await WheelAsync(-100);
        Assert.Equal(0, await ScrollYAsync());
        await Page.EvaluateAsync("() => scrollTo(0, document.documentElement.scrollHeight)");
        var end = await ScrollYAsync();
        await WheelAsync(100);
        Assert.Equal(end, await ScrollYAsync());
    }

    [Theory]
    [InlineData("the page of the test")]
    [InlineData("any page")]
    public async Task A_scroll_that_starts_late_is_waited_for_each_time(string wait)
    {
        await OpenTallPageAsync();
        foreach (var to in new[] { 700, 300, 2000 })
        {
            await ScrollLateAsync(to);
            await (wait == "any page" ? ScrollSettledAsync(Page) : WaitForScrollToSettleAsync());
            Assert.Equal(to, await ScrollYAsync());
        }
    }
}
