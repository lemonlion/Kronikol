using Kronikol.Extensions.SNS;
using Kronikol.Tests.Tracking;

namespace Kronikol.Tests.SNS;

/// <summary>A call the SNS handler leaves out of the scenario being served, because it cannot read the request (plans/TRACKER_VERDICTS_PLAN.md §5.3).</summary>
[Collection(LostCallCollection.Name)]
public class SnsLostCallTests
{
    private readonly string _service = $"SNS {Guid.NewGuid():N}";

    [Fact]
    [Trait(LostCallContract.Trait, LostCallContract.Value)]
    public Task A_call_left_out_of_the_scenario_being_served_is_said_and_one_it_is_told_to_skip_is_not() =>
        LostCallContract.AssertKept($"SnsTrackingMessageHandler ({_service})", Call);

    private Task Call(bool tracksSetup) => Send(new SnsTrackingMessageHandlerOptions { ServiceName = _service, TrackDuringSetup = tracksSetup });

    private static async Task Send(SnsTrackingMessageHandlerOptions options)
    {
        using var invoker = new HttpMessageInvoker(new SnsTrackingMessageHandler(options, new LostCallContract.Answering()));
        await invoker.SendAsync(new HttpRequestMessage(HttpMethod.Post, "https://sns.us-east-1.amazonaws.com/")
        {
            Headers = { { "X-Amz-Target", "AmazonSimpleNotificationService.Publish" } },
            Content = new StringContent("""{"TopicArn": "arn:aws:sns:us-east-1:123456789012:orders", "Message": "hello"}""")
        }, TestContext.Current.CancellationToken);
    }
}
