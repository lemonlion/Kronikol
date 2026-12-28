using Kronikol.Extensions.EventHubs;
using Kronikol.Tests.Tracking;

namespace Kronikol.Tests.EventHubs;

/// <summary>A call the Event Hubs tracker leaves out of the scenario being served, because it cannot read the request (plans/TRACKER_VERDICTS_PLAN.md §5.3).</summary>
[Collection(LostCallCollection.Name)]
public class EventHubsLostCallTests
{
    private readonly string _service = $"Event Hubs {Guid.NewGuid():N}";

    [Fact]
    [Trait(LostCallContract.Trait, LostCallContract.Value)]
    public Task A_call_left_out_of_the_scenario_being_served_is_said_and_one_it_is_told_to_skip_is_not() =>
        LostCallContract.AssertKept($"EventHubsTracker ({_service})", Call);

    private Task Call(bool tracksSetup)
    {
        new EventHubsTracker(new EventHubsTrackingOptions { ServiceName = _service, TrackDuringSetup = tracksSetup }).LogRequest(new EventHubsOperationInfo(EventHubsOperation.Send, "orders"), "hello");
        return Task.CompletedTask;
    }
}
