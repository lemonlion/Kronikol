using System.Net;
using System.Net.Http.Json;
namespace Orders.Api.Tests;
public class MessageHandlerTests : BaseFixture
{
    [Fact] public async Task Handles_the_message()
    {
        var response = await Client.PostAsJsonAsync("/messages", new { Kind = Environment.GetEnvironmentVariable("PROBE_BREAK") is "1" ? "bad" : "order" });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
    [Fact] public async Task Rejects_a_bad_message() =>
        Assert.Equal(HttpStatusCode.BadRequest, (await Client.PostAsJsonAsync("/messages", new { Kind = "bad" })).StatusCode);
}
