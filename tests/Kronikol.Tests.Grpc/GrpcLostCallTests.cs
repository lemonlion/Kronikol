using Kronikol.Extensions.Grpc;
using Kronikol.Tests.Tracking;

namespace Kronikol.Tests.Grpc;

/// <summary>
/// A call the gRPC interceptor leaves out of the scenario being served, because it cannot read the request
/// (plans/TRACKER_VERDICTS_PLAN.md §5.3). It looks the scenario up before it asks whether the phase is tracked.
/// </summary>
[Collection(LostCallCollection.Name)]
public class GrpcLostCallTests
{
    private readonly string _service = $"Orders {Guid.NewGuid():N}";

    [Theory]
    [Trait(LostCallContract.Trait, LostCallContract.Value)]
    [MemberData(nameof(CallKinds.All), MemberType = typeof(CallKinds))]
    public Task A_call_left_out_of_the_scenario_being_served_is_said_and_one_it_is_told_to_skip_is_not(CallKind kind) =>
        LostCallContract.AssertKept($"GrpcTrackingInterceptor ({_service})", tracksSetup =>
            CallKinds.InvokeAsync(new GrpcTrackingInterceptor(new GrpcTrackingOptions { ServiceName = _service, TrackDuringSetup = tracksSetup }), kind));
}
