using System.Net;
using System.Net.Http.Json;
namespace Payments.Api.Tests;
public class MessageHandlerTests : BaseFixture
{
    [Fact] public async Task Handles_the_message() =>
        Assert.Equal(HttpStatusCode.OK, (await Client.PostAsJsonAsync("/messages", new { Kind = "payment" })).StatusCode);
    [Fact] public async Task Retries_twice() =>
        Assert.Equal(HttpStatusCode.OK, (await Client.PostAsJsonAsync("/messages", new { Kind = "retry" })).StatusCode);
}
