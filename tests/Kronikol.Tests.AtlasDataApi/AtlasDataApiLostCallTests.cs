using Kronikol.Extensions.AtlasDataApi;
using Kronikol.Tests.Tracking;

namespace Kronikol.Tests.AtlasDataApi;

/// <summary>A call the Atlas Data API handler leaves out of the scenario being served, because it cannot read the request (plans/TRACKER_VERDICTS_PLAN.md §5.3).</summary>
[Collection(LostCallCollection.Name)]
public class AtlasDataApiLostCallTests
{
    private readonly string _service = $"Atlas {Guid.NewGuid():N}";

    [Fact]
    [Trait(LostCallContract.Trait, LostCallContract.Value)]
    public Task A_call_left_out_of_the_scenario_being_served_is_said_and_one_it_is_told_to_skip_is_not() =>
        LostCallContract.AssertKept($"AtlasDataApiTrackingMessageHandler ({_service})", Call);

    private Task Call(bool tracksSetup) => Send(new AtlasDataApiTrackingMessageHandlerOptions { ServiceName = _service, TrackDuringSetup = tracksSetup });

    private static async Task Send(AtlasDataApiTrackingMessageHandlerOptions options)
    {
        using var invoker = new HttpMessageInvoker(new AtlasDataApiTrackingMessageHandler(options, new LostCallContract.Answering()));
        await invoker.SendAsync(new HttpRequestMessage(HttpMethod.Post, "https://data.mongodb-api.com/app/myapp/endpoint/data/v1/action/insertOne")
        {
            Content = new StringContent("""{"dataSource":"C","database":"orders_db","collection":"orders","document":{"name":"x"}}""")
        }, TestContext.Current.CancellationToken);
    }
}
