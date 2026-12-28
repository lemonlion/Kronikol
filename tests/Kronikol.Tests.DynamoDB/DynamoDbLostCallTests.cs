using Kronikol.Extensions.DynamoDB;
using Kronikol.Tests.Tracking;

namespace Kronikol.Tests.DynamoDB;

/// <summary>A call the DynamoDB handler leaves out of the scenario being served, because it cannot read the request (plans/TRACKER_VERDICTS_PLAN.md §5.3).</summary>
[Collection(LostCallCollection.Name)]
public class DynamoDbLostCallTests
{
    private readonly string _service = $"DynamoDB {Guid.NewGuid():N}";

    [Fact]
    [Trait(LostCallContract.Trait, LostCallContract.Value)]
    public Task A_call_left_out_of_the_scenario_being_served_is_said_and_one_it_is_told_to_skip_is_not() =>
        LostCallContract.AssertKept($"DynamoDbTrackingMessageHandler ({_service})", Call);

    private Task Call(bool tracksSetup) => Send(new DynamoDbTrackingMessageHandlerOptions { ServiceName = _service, TrackDuringSetup = tracksSetup });

    private static async Task Send(DynamoDbTrackingMessageHandlerOptions options)
    {
        using var invoker = new HttpMessageInvoker(new DynamoDbTrackingMessageHandler(options, new LostCallContract.Answering()));
        await invoker.SendAsync(new HttpRequestMessage(HttpMethod.Post, "https://dynamodb.us-east-1.amazonaws.com/")
        {
            Headers = { { "X-Amz-Target", "DynamoDB_20120810.GetItem" } },
            Content = new StringContent("""{"TableName": "Users", "Key": {"id": {"S": "123"}}}""")
        }, TestContext.Current.CancellationToken);
    }
}
