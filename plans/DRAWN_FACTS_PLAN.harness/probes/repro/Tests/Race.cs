using System.Net;
using AwesomeAssertions;
using Kronikol.Tracking;

namespace Repro;

public class RaceTests : BaseFixture
{
    // 400 assertions made by 8 flows of one test at once, no calls
    [Fact]
    public async Task Assertions_at_once()
    {
        using var gate = new Barrier(8);
        await Task.WhenAll(Enumerable.Range(0, 8).Select(w => Task.Factory.StartNew(() =>
        {
            gate.SignalAndWait();
            for (var i = 0; i < 50; i++)
            {
                var number = w * 1000 + i;
                number.Should().BeGreaterThanOrEqualTo(0);
            }
        }, TaskCreationOptions.LongRunning)));
    }

    // The ordinary shape: 40 requests at once, each followed by its assertions
    [Theory]
    [InlineData(1)] [InlineData(2)] [InlineData(3)] [InlineData(4)] [InlineData(5)]
    public async Task Calls_and_assertions_at_once(int round)
    {
        await Task.WhenAll(Enumerable.Range(0, 40).Select(async i =>
        {
            var response = await Client.GetAsync($"/orders/{round * 100 + i}");
            response.StatusCode.Should().Be(HttpStatusCode.OK);
            var body = await response.Content.ReadAsStringAsync();
            body.Should().Contain("left");
        }));
    }
}
