using Kronikol.Extensions.SQS;
using Kronikol.Tests.Tracking;

namespace Kronikol.Tests.SQS;

/// <summary>A call the SQS handler leaves out of the scenario being served, because it cannot read the request (plans/TRACKER_VERDICTS_PLAN.md §5.3).</summary>
[Collection(LostCallCollection.Name)]
public class SqsLostCallTests
{
    private readonly string _service = $"SQS {Guid.NewGuid():N}";

    [Fact]
    [Trait(LostCallContract.Trait, LostCallContract.Value)]
    public Task A_call_left_out_of_the_scenario_being_served_is_said_and_one_it_is_told_to_skip_is_not() =>
        LostCallContract.AssertKept($"SqsTrackingMessageHandler ({_service})", Call);

    private Task Call(bool tracksSetup) => Send(new SqsTrackingMessageHandlerOptions { ServiceName = _service, TrackDuringSetup = tracksSetup });

    private static async Task Send(SqsTrackingMessageHandlerOptions options)
    {
        using var invoker = new HttpMessageInvoker(new SqsTrackingMessageHandler(options, new LostCallContract.Answering()));
        await invoker.SendAsync(new HttpRequestMessage(HttpMethod.Post, "https://sqs.us-east-1.amazonaws.com/123456789012/orders")
        {
            Headers = { { "X-Amz-Target", "AmazonSQS.SendMessage" } },
            Content = new StringContent("""{"QueueUrl": "https://sqs.us-east-1.amazonaws.com/123456789012/orders", "MessageBody": "hello"}""")
        }, TestContext.Current.CancellationToken);
    }
}
