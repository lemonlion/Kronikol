using System.Net;
using AwesomeAssertions;
using AwesomeAssertions.Execution;
using Kronikol.Tracking;

namespace Repro;

public class ShapesTests : BaseFixture
{
    [Fact]
    public void No_call_one_assertion()
    {
        var total = 2 + 2;
        total.Should().Be(4);
    }

    [Fact]
    public void No_call_failing_assertion()
    {
        var total = 2 + 2;
        total.Should().Be(5, "the test wants a failure");
    }

    [Fact]
    public async Task Multi_line_failure()
    {
        var response = await Client.GetAsync("/orders/5");
        var expected = new { id = 5, stock = "51 left", note = "x" };
        var actual = new { id = 5, stock = "50 left", note = "y" };
        actual.Should().BeEquivalentTo(expected);
    }

    [Fact]
    public async Task Markup_and_long_tokens()
    {
        var response = await Client.GetAsync("/orders/6");
        var markup = "<b>bold</b> **stars** //slashes// ~~x~~ [[link]] <&icon>";
        markup.Should().Contain("**stars** //slashes//");
        var longToken = new string('a', 300);
        longToken.Should().Be(new string('a', 299) + "b");
    }

    [Fact]
    public async Task Soft_assertions()
    {
        var response = await Client.GetAsync("/orders/7");
        using (new AssertionScope())
        {
            response.StatusCode.Should().Be(HttpStatusCode.Accepted);
            response.Headers.Should().BeEmpty();
        }
    }

    [Theory]
    [InlineData(8)]
    [InlineData(9)]
    public async Task A_row(int id)
    {
        var response = await Client.GetAsync($"/orders/{id}");
        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Assertions_from_parallel_tasks()
    {
        await Task.WhenAll(Enumerable.Range(10, 4).Select(async id =>
        {
            var response = await Client.GetAsync($"/orders/{id}");
            response.StatusCode.Should().Be(HttpStatusCode.OK);
        }));
    }

    [Fact]
    public async Task With_a_step_open_and_one_outside()
    {
        var before = 1;
        before.Should().Be(1);
        StepCollector.StartStep("When", "the order is read", null, null);
        var response = await Client.GetAsync("/orders/20");
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        StepCollector.CompleteStep(true);
        var after = 2;
        after.Should().Be(2);
    }
}
