namespace Kronikol.Tests.EndToEnd;

/// <summary>A page that answers nothing any more holds no test for ever (<see cref="PlaywrightTestBase.AnsweredAsync"/>).</summary>
[Collection(PlaywrightCollections.Reports)]
public class StandingStillTests : PlaywrightTestBase
{
    public StandingStillTests(PlaywrightFixture fixture) : base(fixture) { }

    private const string StandStill = "() => window.__never = new Promise(() => { })";

    [Fact]
    public async Task A_fact_whose_page_stands_still_is_run_once_more_on_a_page_of_its_own()
    {
        var pages = new List<Microsoft.Playwright.IPage>();
        await AnsweredAsync(async () =>
        {
            pages.Add(Page);
            if (pages.Count == 1) await Page.EvaluateAsync(StandStill);
            Assert.Equal(2, await Page.EvaluateAsync<int>("() => 1 + 1"));
        }, limitMs: 2000);
        Assert.Equal(2, pages.Count);
        Assert.NotSame(pages[0], pages[1]);
    }

    [Fact]
    public async Task One_whose_page_stands_still_again_fails_and_says_so()
    {
        var error = await Assert.ThrowsAsync<TimeoutException>(() => AnsweredAsync(() => Page.EvaluateAsync(StandStill), limitMs: 1000));
        Assert.Equal("The page stood still twice, for 1 s each time.", error.Message);
    }

    [Fact]
    public async Task A_fact_that_fails_fails_at_once()
    {
        var runs = 0;
        await Assert.ThrowsAsync<InvalidOperationException>(() => AnsweredAsync(() => { runs++; throw new InvalidOperationException("no"); }));
        Assert.Equal(1, runs);
    }
}
