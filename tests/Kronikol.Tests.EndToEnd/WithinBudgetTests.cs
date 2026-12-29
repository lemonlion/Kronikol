namespace Kronikol.Tests.EndToEnd;

/// <summary>
/// A budget is scaled by the median of the run's contention probe, which one stall of the machine does not move. On 2026-12-28 a
/// toggle that runs no task over 66 ms ran one of 299 ms on a CI runner, against 239 (run 52389214295), and main was red over it. So
/// what ran over is measured again: a page that got slower is over every time, a stall is not.
/// </summary>
[Collection(PlaywrightCollections.Reports)]
public class WithinBudgetTests : PlaywrightTestBase
{
    public WithinBudgetTests(PlaywrightFixture fixture) : base(fixture) { }

    [Fact]
    public async Task What_ran_over_once_is_measured_again_on_a_page_of_its_own()
    {
        var pages = new List<Microsoft.Playwright.IPage>();

        await WithinBudgetAsync(() =>
        {
            pages.Add(Page);
            AssertWithinBudget("a toggle ran a task of", pages.Count == 1 ? 299 : 66, 200, 1.2);
            return Task.CompletedTask;
        });

        Assert.Equal(2, pages.Distinct().Count());
        Assert.True(pages[0].IsClosed);
        await Page.SetContentAsync("<p>open</p>");
    }

    [Fact]
    public async Task What_ran_over_three_times_fails_with_all_three()
    {
        var times = 0;

        var error = await Assert.ThrowsAnyAsync<Exception>(() => WithinBudgetAsync(() =>
        {
            AssertWithinBudget("a toggle ran a task of", 300 + ++times, 200, 1.2);
            return Task.CompletedTask;
        }));

        Assert.Equal(3, times);
        Assert.All([301, 302, 303], ms => Assert.Contains($"a toggle ran a task of {ms} ms (budget 240 ms at stretch 1.20)", error.Message));
    }

    [Fact]
    public async Task Any_other_failure_is_not_measured_again()
    {
        var times = 0;

        await Assert.ThrowsAsync<InvalidDataException>(() => WithinBudgetAsync(() =>
        {
            times++;
            throw new InvalidDataException();
        }));

        Assert.Equal(1, times);
    }

    [Fact]
    public void A_budget_is_held_only_where_it_can_be_measured_again() =>
        Assert.Throws<InvalidOperationException>(() => AssertWithinBudget("a toggle ran a task of", 1, 200, 1));
}
