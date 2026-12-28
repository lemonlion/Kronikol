using Kronikol.Extensions.ClickHouse;
using Kronikol.Extensions.ClickHouse.Driver;
using Kronikol.Tests.ClickHouse.Fakes;
using Kronikol.Tests.Tracking;
using Xunit;

namespace Kronikol.Tests.ClickHouse;

/// <summary>A call a wrapped ClickHouse connection or client leaves out of the scenario being served, because it cannot read the request (plans/TRACKER_VERDICTS_PLAN.md §5.3).</summary>
[Collection(LostCallCollection.Name)]
public class ClickHouseLostCallTests
{
    private readonly string _service = $"ClickHouse {Guid.NewGuid():N}";

    [Fact]
    [Trait(LostCallContract.Trait, LostCallContract.Value)]
    public Task A_call_left_out_of_the_scenario_being_served_is_said_and_one_it_is_told_to_skip_is_not() =>
        LostCallContract.AssertKept($"TrackingClickHouseConnection ({_service})", Call);

    [Fact]
    [Trait(LostCallContract.Trait, LostCallContract.Value)]
    public Task So_is_one_through_the_drivers_client() =>
        LostCallContract.AssertKept($"TrackingClickHouseClient ({_service})", tracksSetup => new FakeClickHouseClient()
            .WithClickHouseDriverTestTracking(new ClickHouseTrackingOptions { ServiceName = _service, TrackDuringSetup = tracksSetup })
            .InsertBinaryAsync("orders", ["id"], [[1u]], cancellationToken: TestContext.Current.CancellationToken));

    private Task Call(bool tracksSetup)
    {
        using var inner = new FakeDbConnection();
        using var connection = new TrackingClickHouseConnection(inner, new ClickHouseTrackingOptions { ServiceName = _service, TrackDuringSetup = tracksSetup });
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT * FROM Orders";
        // The connection is closed, so the command fails, once it has been looked at.
        Record.Exception(() => command.ExecuteScalar());
        return Task.CompletedTask;
    }
}
