using Kronikol.Extensions.MySqlConnector;
using Kronikol.Tests.Tracking;
using MySqlConnector;
using Xunit;

namespace Kronikol.Tests.MySqlConnector;

/// <summary>A call a wrapped MySQL connection leaves out of the scenario being served, because it cannot read the request (plans/TRACKER_VERDICTS_PLAN.md §5.3).</summary>
[Collection(LostCallCollection.Name)]
public class MySqlLostCallTests
{
    private readonly string _service = $"MySQL {Guid.NewGuid():N}";

    [Fact]
    [Trait(LostCallContract.Trait, LostCallContract.Value)]
    public Task A_call_left_out_of_the_scenario_being_served_is_said_and_one_it_is_told_to_skip_is_not() =>
        LostCallContract.AssertKept($"TrackingMySqlConnection ({_service})", Call);

    private Task Call(bool tracksSetup)
    {
        using var inner = new MySqlConnection("Server=localhost;Port=1");
        using var connection = new TrackingMySqlConnection(inner, new MySqlTrackingOptions { ServiceName = _service, TrackDuringSetup = tracksSetup });
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT * FROM Orders";
        // The connection is closed, so the command fails, once it has been looked at.
        Record.Exception(() => command.ExecuteScalar());
        return Task.CompletedTask;
    }
}
