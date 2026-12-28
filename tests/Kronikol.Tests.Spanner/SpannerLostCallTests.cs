using Google.Cloud.Spanner.V1;
using Google.Protobuf;
using Grpc.Core;
using Grpc.Core.Interceptors;
using Kronikol.Extensions.Spanner;
using Kronikol.Tests.Tracking;

namespace Kronikol.Tests.Spanner;

/// <summary>A call the Spanner tracker leaves out of the scenario being served, because it cannot read the request (plans/TRACKER_VERDICTS_PLAN.md §5.3).</summary>
[Collection(LostCallCollection.Name)]
public class SpannerLostCallTests
{
    private readonly string _service = $"Spanner {Guid.NewGuid():N}";

    [Fact]
    [Trait(LostCallContract.Trait, LostCallContract.Value)]
    public Task A_call_left_out_of_the_scenario_being_served_is_said_and_one_it_is_told_to_skip_is_not() =>
        LostCallContract.AssertKept($"SpannerTracker ({_service})", Call);

    [Fact]
    public Task So_is_one_the_interceptor_sees_which_tells_its_tracker_of_those_it_passes_on() =>
        LostCallContract.AssertKept($"SpannerTracker ({_service})", async tracksSetup =>
        {
            var interceptor = new SpannerTrackingInterceptor(new SpannerTrackingOptions { ServiceName = _service, TrackDuringSetup = tracksSetup });
            await interceptor.AsyncUnaryCall(Sql, Context<ResultSet>(MethodType.Unary), (_, _) =>
                new AsyncUnaryCall<ResultSet>(Task.FromResult(new ResultSet()), Task.FromResult(new Metadata()), () => Status.DefaultSuccess, () => [], () => { }));
            interceptor.AsyncServerStreamingCall(Sql, Context<PartialResultSet>(MethodType.ServerStreaming), (_, _) =>
                new AsyncServerStreamingCall<PartialResultSet>(null!, Task.FromResult(new Metadata()), () => Status.DefaultSuccess, () => [], () => { }));
        });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void An_operation_it_leaves_out_is_one_it_saw(bool streaming)
    {
        var interceptor = new SpannerTrackingInterceptor(new SpannerTrackingOptions { ServiceName = _service, ExcludedOperations = [SpannerOperation.Query] });
        if (streaming)
            interceptor.AsyncServerStreamingCall(Sql, Context<PartialResultSet>(MethodType.ServerStreaming), (_, _) =>
                new AsyncServerStreamingCall<PartialResultSet>(null!, Task.FromResult(new Metadata()), () => Status.DefaultSuccess, () => [], () => { }));
        else
            interceptor.AsyncUnaryCall(Sql, Context<ResultSet>(MethodType.Unary), (_, _) =>
                new AsyncUnaryCall<ResultSet>(Task.FromResult(new ResultSet()), Task.FromResult(new Metadata()), () => Status.DefaultSuccess, () => [], () => { }));

        Assert.Equal(1, Assert.Single(Kronikol.Tracking.TrackingComponentRegistry.GetRegisteredComponents(), c => c.ComponentName == $"SpannerTracker ({_service})").InvocationCount);
    }

    private static readonly ExecuteSqlRequest Sql = new() { Sql = "SELECT * FROM Orders", Session = "projects/p/instances/i/databases/d/sessions/s" };

    private static ClientInterceptorContext<ExecuteSqlRequest, TResponse> Context<TResponse>(MethodType type) where TResponse : class =>
        new(new Method<ExecuteSqlRequest, TResponse>(type, "google.spanner.v1.Spanner", type == MethodType.Unary ? "ExecuteSql" : "ExecuteStreamingSql",
            Marshallers.Create<ExecuteSqlRequest>(m => m.ToByteArray(), _ => default!), Marshallers.Create<TResponse>(m => ((IMessage)m).ToByteArray(), _ => default!)), null, new CallOptions());

    private Task Call(bool tracksSetup)
    {
        new SpannerTracker(new SpannerTrackingOptions { ServiceName = _service, TrackDuringSetup = tracksSetup }).LogRequest(new SpannerOperationInfo(SpannerOperation.Query, "Orders"), "SELECT * FROM Orders");
        return Task.CompletedTask;
    }
}
