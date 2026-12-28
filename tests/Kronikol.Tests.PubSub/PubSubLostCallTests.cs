using Kronikol.Extensions.PubSub;
using Kronikol.Tests.Tracking;

namespace Kronikol.Tests.PubSub;

/// <summary>A call the Pub/Sub tracker leaves out of the scenario being served, because it cannot read the request (plans/TRACKER_VERDICTS_PLAN.md §5.3).</summary>
[Collection(LostCallCollection.Name)]
public class PubSubLostCallTests
{
    private readonly string _service = $"Pub/Sub {Guid.NewGuid():N}";

    [Fact]
    [Trait(LostCallContract.Trait, LostCallContract.Value)]
    public Task A_call_left_out_of_the_scenario_being_served_is_said_and_one_it_is_told_to_skip_is_not() =>
        LostCallContract.AssertKept($"PubSubTracker ({_service})", Call);

    private Task Call(bool tracksSetup)
    {
        new PubSubTracker(new PubSubTrackingOptions { ServiceName = _service, TrackDuringSetup = tracksSetup }).LogRequest(new PubSubOperationInfo(PubSubOperation.Publish, "orders"), "hello");
        return Task.CompletedTask;
    }
}
