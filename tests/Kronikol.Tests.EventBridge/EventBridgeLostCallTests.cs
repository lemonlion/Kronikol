using Kronikol.Extensions.EventBridge;
using Kronikol.Tests.Tracking;

namespace Kronikol.Tests.EventBridge;

/// <summary>A call the EventBridge handler leaves out of the scenario being served, because it cannot read the request (plans/TRACKER_VERDICTS_PLAN.md §5.3).</summary>
[Collection(LostCallCollection.Name)]
public class EventBridgeLostCallTests
{
    private readonly string _service = $"EventBridge {Guid.NewGuid():N}";

    [Fact]
    [Trait(LostCallContract.Trait, LostCallContract.Value)]
    public Task A_call_left_out_of_the_scenario_being_served_is_said_and_one_it_is_told_to_skip_is_not() =>
        LostCallContract.AssertKept($"EventBridgeTrackingMessageHandler ({_service})", Call);

    [Fact]
    public async Task One_whose_operation_is_excluded_would_not_have_been_recorded_anyway() =>
        Assert.Empty(await LostCallContract.SaidOf(() => Send(new EventBridgeTrackingMessageHandlerOptions { ServiceName = _service, ExcludedOperations = [EventBridgeOperation.PutEvents] })));

    private Task Call(bool tracksSetup) => Send(new EventBridgeTrackingMessageHandlerOptions { ServiceName = _service, TrackDuringSetup = tracksSetup });

    private static async Task Send(EventBridgeTrackingMessageHandlerOptions options)
    {
        using var invoker = new HttpMessageInvoker(new EventBridgeTrackingMessageHandler(options, new LostCallContract.Answering()));
        await invoker.SendAsync(new HttpRequestMessage(HttpMethod.Post, "https://events.us-east-1.amazonaws.com/")
        {
            Headers = { { "X-Amz-Target", "AWSEvents.PutEvents" } },
            Content = new StringContent("""{"Entries": [{"Source": "shop", "DetailType": "OrderPlaced", "Detail": "{}", "EventBusName": "orders-bus"}]}""")
        }, TestContext.Current.CancellationToken);
    }
}
