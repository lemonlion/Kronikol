using Kronikol.Extensions.StorageQueues;
using Kronikol.Tests.Tracking;

namespace Kronikol.Tests.StorageQueues;

/// <summary>A call the Storage Queues handler leaves out of the scenario being served, because it cannot read the request (plans/TRACKER_VERDICTS_PLAN.md §5.3).</summary>
[Collection(LostCallCollection.Name)]
public class StorageQueueLostCallTests
{
    private readonly string _service = $"Storage Queues {Guid.NewGuid():N}";

    [Fact]
    [Trait(LostCallContract.Trait, LostCallContract.Value)]
    public Task A_call_left_out_of_the_scenario_being_served_is_said_and_one_it_is_told_to_skip_is_not() =>
        LostCallContract.AssertKept($"StorageQueueTrackingMessageHandler ({_service})", Call);

    private Task Call(bool tracksSetup) => Send(new StorageQueueTrackingMessageHandlerOptions { ServiceName = _service, TrackDuringSetup = tracksSetup });

    private static async Task Send(StorageQueueTrackingMessageHandlerOptions options)
    {
        using var invoker = new HttpMessageInvoker(new StorageQueueTrackingMessageHandler(options, new LostCallContract.Answering()));
        await invoker.SendAsync(new HttpRequestMessage(HttpMethod.Get, "https://account.queue.core.windows.net/my-queue/messages"), TestContext.Current.CancellationToken);
    }
}
