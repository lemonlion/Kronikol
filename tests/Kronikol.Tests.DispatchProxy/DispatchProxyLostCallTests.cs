using Kronikol.Extensions.DispatchProxy;
using Kronikol.Tests.Tracking;
using Kronikol.Tracking;
using Microsoft.Extensions.DependencyInjection;

namespace Kronikol.Tests.DispatchProxy;

/// <summary>
/// A call a proxied service leaves out of the scenario being served, because the proxy cannot read the request
/// (plans/TRACKER_VERDICTS_PLAN.md §5.3). A proxy is no tracking component, so it is named by its service.
/// </summary>
[Collection(LostCallCollection.Name)]
public class DispatchProxyLostCallTests
{
    private readonly string _service = $"Kitchen {Guid.NewGuid():N}";

    [Fact]
    [Trait(LostCallContract.Trait, LostCallContract.Value)]
    public Task A_call_left_out_of_the_scenario_being_served_is_said_and_one_it_is_told_to_skip_is_not() =>
        LostCallContract.AssertKept($"TrackingProxy ({_service})", tracksSetup => Cook(new TrackingProxyOptions { ServiceName = _service, TrackDuringSetup = tracksSetup }));

    [Fact]
    public async Task One_kept_to_be_logged_later_is_not_left_out() =>
        Assert.Empty(await LostCallContract.SaidOf(() => Cook(new TrackingProxyOptions { ServiceName = _service, LogMode = TrackingLogMode.Deferred })));

    private static Task Cook(TrackingProxyOptions options)
    {
        var services = new ServiceCollection();
        services.ReplaceWithTracked<IKitchen>(new Kitchen(), options);
        services.BuildServiceProvider().GetRequiredService<IKitchen>().Cook();
        return Task.CompletedTask;
    }

    public interface IKitchen { string Cook(); }

    private sealed class Kitchen : IKitchen { public string Cook() => "toast"; }
}
