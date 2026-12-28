using Kronikol.Extensions.MassTransit;
using Kronikol.Tests.Tracking;

namespace Kronikol.Tests.MassTransit;

/// <summary>A call the MassTransit tracker leaves out of the scenario being served, because it cannot read the request (plans/TRACKER_VERDICTS_PLAN.md §5.3).</summary>
[Collection(LostCallCollection.Name)]
public class MassTransitLostCallTests
{
    private readonly string _service = $"MassTransit {Guid.NewGuid():N}";

    [Fact]
    [Trait(LostCallContract.Trait, LostCallContract.Value)]
    public Task A_call_left_out_of_the_scenario_being_served_is_said_and_one_it_is_told_to_skip_is_not() =>
        LostCallContract.AssertKept($"MassTransitTracker ({_service})", Call);

    private Task Call(bool tracksSetup)
    {
        new MassTransitTracker(new MassTransitTrackingOptions { ServiceName = _service, TrackDuringSetup = tracksSetup }).LogSend(new MassTransitOperationInfo(MassTransitOperation.Send, "OrderCreated", new Uri("rabbitmq://localhost/orders")), null);
        return Task.CompletedTask;
    }
}
