using Kronikol.Extensions.Bigtable;
using Kronikol.Tests.Tracking;

namespace Kronikol.Tests.Bigtable;

/// <summary>A call the Bigtable tracker leaves out of the scenario being served, because it cannot read the request (plans/TRACKER_VERDICTS_PLAN.md §5.3).</summary>
[Collection(LostCallCollection.Name)]
public class BigtableLostCallTests
{
    private readonly string _service = $"Bigtable {Guid.NewGuid():N}";

    [Fact]
    [Trait(LostCallContract.Trait, LostCallContract.Value)]
    public Task A_call_left_out_of_the_scenario_being_served_is_said_and_one_it_is_told_to_skip_is_not() =>
        LostCallContract.AssertKept($"BigtableTracker ({_service})", Call);

    private Task Call(bool tracksSetup)
    {
        Tracker(tracksSetup).LogRequest(ReadRows, null);
        return Task.CompletedTask;
    }

    private static readonly BigtableOperationInfo ReadRows = new(BigtableOperation.ReadRows, "projects/p/instances/i/tables/orders");

    private BigtableTracker Tracker(bool tracksSetup) => new(new BigtableTrackingOptions { ServiceName = _service, TrackDuringSetup = tracksSetup });
}
