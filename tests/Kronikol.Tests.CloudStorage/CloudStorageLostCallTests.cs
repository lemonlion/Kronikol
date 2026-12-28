using Kronikol.Extensions.CloudStorage;
using Kronikol.Tests.Tracking;

namespace Kronikol.Tests.CloudStorage;

/// <summary>A call the Cloud Storage handler leaves out of the scenario being served, because it cannot read the request (plans/TRACKER_VERDICTS_PLAN.md §5.3).</summary>
[Collection(LostCallCollection.Name)]
public class CloudStorageLostCallTests
{
    private readonly string _service = $"Cloud Storage {Guid.NewGuid():N}";

    [Fact]
    [Trait(LostCallContract.Trait, LostCallContract.Value)]
    public Task A_call_left_out_of_the_scenario_being_served_is_said_and_one_it_is_told_to_skip_is_not() =>
        LostCallContract.AssertKept($"CloudStorageTrackingMessageHandler ({_service})", Call);

    private Task Call(bool tracksSetup) => Send(new CloudStorageTrackingMessageHandlerOptions { ServiceName = _service, TrackDuringSetup = tracksSetup });

    private static async Task Send(CloudStorageTrackingMessageHandlerOptions options)
    {
        using var invoker = new HttpMessageInvoker(new CloudStorageTrackingMessageHandler(options, new LostCallContract.Answering()));
        await invoker.SendAsync(new HttpRequestMessage(HttpMethod.Get, "https://storage.googleapis.com/storage/v1/b/my-bucket/o/file.txt?alt=media"), TestContext.Current.CancellationToken);
    }
}
