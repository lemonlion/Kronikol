using Kronikol.Extensions.S3;
using Kronikol.Tests.Tracking;

namespace Kronikol.Tests.S3;

/// <summary>A call the S3 handler leaves out of the scenario being served, because it cannot read the request (plans/TRACKER_VERDICTS_PLAN.md §5.3).</summary>
[Collection(LostCallCollection.Name)]
public class S3LostCallTests
{
    private readonly string _service = $"S3 {Guid.NewGuid():N}";

    [Fact]
    [Trait(LostCallContract.Trait, LostCallContract.Value)]
    public Task A_call_left_out_of_the_scenario_being_served_is_said_and_one_it_is_told_to_skip_is_not() =>
        LostCallContract.AssertKept($"S3TrackingMessageHandler ({_service})", Call);

    private Task Call(bool tracksSetup) => Send(new S3TrackingMessageHandlerOptions { ServiceName = _service, TrackDuringSetup = tracksSetup });

    private static async Task Send(S3TrackingMessageHandlerOptions options)
    {
        using var invoker = new HttpMessageInvoker(new S3TrackingMessageHandler(options, new LostCallContract.Answering()));
        await invoker.SendAsync(new HttpRequestMessage(HttpMethod.Get, "https://my-bucket.s3.us-east-1.amazonaws.com/path/to/file.json"), TestContext.Current.CancellationToken);
    }
}
