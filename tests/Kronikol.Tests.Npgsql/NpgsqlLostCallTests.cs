using Kronikol.Extensions.Npgsql;
using Kronikol.Tests.Tracking;
using Npgsql;
using Xunit;

namespace Kronikol.Tests.Npgsql;

/// <summary>A call a wrapped Npgsql connection leaves out of the scenario being served, because it cannot read the request (plans/TRACKER_VERDICTS_PLAN.md §5.3).</summary>
[Collection(LostCallCollection.Name)]
public class NpgsqlLostCallTests
{
    private readonly string _service = $"PostgreSQL {Guid.NewGuid():N}";

    [Fact]
    [Trait(LostCallContract.Trait, LostCallContract.Value)]
    public Task A_call_left_out_of_the_scenario_being_served_is_said_and_one_it_is_told_to_skip_is_not() =>
        LostCallContract.AssertKept($"TrackingNpgsqlConnection ({_service})", Call);

    private Task Call(bool tracksSetup)
    {
        using var inner = new NpgsqlConnection("Host=localhost;Port=1");
        using var connection = new TrackingNpgsqlConnection(inner, new NpgsqlTrackingOptions { ServiceName = _service, TrackDuringSetup = tracksSetup });
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT * FROM Orders";
        // The connection is closed, so the command fails, once it has been looked at.
        Record.Exception(() => command.ExecuteScalar());
        return Task.CompletedTask;
    }
}
