using Kronikol.Extensions.Redis;
using Kronikol.Tests.Tracking;

namespace Kronikol.Tests.Redis;

/// <summary>A call the Redis tracker leaves out of the scenario being served, because it cannot read the request (plans/TRACKER_VERDICTS_PLAN.md §5.3).</summary>
[Collection(LostCallCollection.Name)]
public class RedisLostCallTests
{
    private readonly string _service = $"Redis {Guid.NewGuid():N}";

    [Fact]
    [Trait(LostCallContract.Trait, LostCallContract.Value)]
    public Task A_call_left_out_of_the_scenario_being_served_is_said_and_one_it_is_told_to_skip_is_not() =>
        LostCallContract.AssertKept($"RedisTracker ({_service})", Call);

    private Task Call(bool tracksSetup)
    {
        new RedisTracker(new RedisTrackingDatabaseOptions { ServiceName = _service, TrackDuringSetup = tracksSetup }).LogRedisRequest("GET", "user:123", 0, null);
        return Task.CompletedTask;
    }
}
