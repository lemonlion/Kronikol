using Kronikol.Extensions.CosmosDB;
using Kronikol.Tests.Tracking;
using Kronikol.Tracking;

namespace Kronikol.Tests.CosmosDB;

/// <summary>A call the Cosmos DB handler leaves out of the scenario being served, because it cannot read the request (plans/TRACKER_VERDICTS_PLAN.md §5.3).</summary>
[Collection(LostCallCollection.Name)]
public class CosmosLostCallTests
{
    private readonly string _service = $"Cosmos DB {Guid.NewGuid():N}";

    [Fact]
    [Trait(LostCallContract.Trait, LostCallContract.Value)]
    public Task A_call_left_out_of_the_scenario_being_served_is_said_and_one_it_is_told_to_skip_is_not() =>
        LostCallContract.AssertKept($"CosmosTrackingMessageHandler ({_service})", Call);

    /// <summary>The document's owner is found for that one call, which says nothing of the next.</summary>
    [Fact]
    public async Task One_on_a_document_a_scenario_wrote_is_that_scenarios_and_not_left_out()
    {
        TestCorrelationStore.Correlate(CorrelationKeys.Cosmos(_service, "order-1"), "An order is placed", Guid.NewGuid().ToString());
        var options = new CosmosTrackingMessageHandlerOptions { ServiceName = _service, AttributeByDocumentOwner = true };

        Assert.Empty(await LostCallContract.SaidOf(() => Send(options)));
        Assert.Single(await LostCallContract.SaidOf(() => Send(options, "order-2")));
    }

    private Task Call(bool tracksSetup) => Send(new CosmosTrackingMessageHandlerOptions { ServiceName = _service, TrackDuringSetup = tracksSetup });

    private static async Task Send(CosmosTrackingMessageHandlerOptions options, string document = "order-1")
    {
        using var invoker = new HttpMessageInvoker(new CosmosTrackingMessageHandler(options, new LostCallContract.Answering()));
        await invoker.SendAsync(new HttpRequestMessage(HttpMethod.Get, $"https://account.documents.azure.com/dbs/mydb/colls/orders/docs/{document}"), TestContext.Current.CancellationToken);
    }
}
