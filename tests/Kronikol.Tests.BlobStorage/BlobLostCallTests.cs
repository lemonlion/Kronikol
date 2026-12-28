using Kronikol.Extensions.BlobStorage;
using Kronikol.Tests.Tracking;

namespace Kronikol.Tests.BlobStorage;

/// <summary>A call the Blob Storage handler leaves out of the scenario being served, because it cannot read the request (plans/TRACKER_VERDICTS_PLAN.md §5.3).</summary>
[Collection(LostCallCollection.Name)]
public class BlobLostCallTests
{
    private readonly string _service = $"Blob Storage {Guid.NewGuid():N}";

    [Fact]
    [Trait(LostCallContract.Trait, LostCallContract.Value)]
    public Task A_call_left_out_of_the_scenario_being_served_is_said_and_one_it_is_told_to_skip_is_not() =>
        LostCallContract.AssertKept($"BlobTrackingMessageHandler ({_service})", Call);

    private Task Call(bool tracksSetup) => Send(new BlobTrackingMessageHandlerOptions { ServiceName = _service, TrackDuringSetup = tracksSetup });

    private static async Task Send(BlobTrackingMessageHandlerOptions options)
    {
        using var invoker = new HttpMessageInvoker(new BlobTrackingMessageHandler(options, new LostCallContract.Answering()));
        await invoker.SendAsync(new HttpRequestMessage(HttpMethod.Get, "https://account.blob.core.windows.net/mycontainer/myblob.txt"), TestContext.Current.CancellationToken);
    }
}
