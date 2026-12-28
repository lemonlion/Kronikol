using Kronikol.Extensions.ServiceBus;
using Kronikol.Tests.Tracking;

namespace Kronikol.Tests.ServiceBus;

/// <summary>A call the Service Bus tracker leaves out of the scenario being served, because it cannot read the request (plans/TRACKER_VERDICTS_PLAN.md §5.3).</summary>
[Collection(LostCallCollection.Name)]
public class ServiceBusLostCallTests
{
    private readonly string _service = $"Service Bus {Guid.NewGuid():N}";

    [Fact]
    [Trait(LostCallContract.Trait, LostCallContract.Value)]
    public Task A_call_left_out_of_the_scenario_being_served_is_said_and_one_it_is_told_to_skip_is_not() =>
        LostCallContract.AssertKept($"ServiceBusTracker ({_service})", Call);

    private Task Call(bool tracksSetup)
    {
        new ServiceBusTracker(new ServiceBusTrackingOptions { ServiceName = _service, TrackDuringSetup = tracksSetup }).LogRequest(new ServiceBusOperationInfo(ServiceBusOperation.Send, "orders"), "hello");
        return Task.CompletedTask;
    }
}
