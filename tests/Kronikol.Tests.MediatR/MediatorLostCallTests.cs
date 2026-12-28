using Kronikol.Extensions.MediatR;
using Kronikol.Tests.Tracking;
using MediatR;
using Microsoft.Extensions.DependencyInjection;

namespace Kronikol.Tests.MediatR;

/// <summary>A request the mediator's proxy leaves out of the scenario being served, because it cannot read the request (plans/TRACKER_VERDICTS_PLAN.md §5.3).</summary>
[Collection(LostCallCollection.Name)]
public class MediatorLostCallTests
{
    private readonly string _service = $"Application {Guid.NewGuid():N}";

    [Fact]
    [Trait(LostCallContract.Trait, LostCallContract.Value)]
    public Task A_call_left_out_of_the_scenario_being_served_is_said_and_one_it_is_told_to_skip_is_not() =>
        LostCallContract.AssertKept($"TrackingProxy ({_service})", tracksSetup =>
        {
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddMediatR(cfg => cfg.RegisterServicesFromAssemblyContaining<PingHandler>());
            services.TrackMediatorForDiagrams(new MediatorTrackingOptions { ServiceName = _service, TrackDuringSetup = tracksSetup });
            return Record.ExceptionAsync(() => services.BuildServiceProvider().GetRequiredService<IMediator>()
                .Send(new Refuse(new InvalidOperationException("The kitchen is closed.")), TestContext.Current.CancellationToken)).AsTask();
        });
}
