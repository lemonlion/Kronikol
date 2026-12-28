using Kronikol.Extensions.BigQuery;
using Kronikol.Tests.Tracking;

namespace Kronikol.Tests.BigQuery;

/// <summary>A call the BigQuery handler leaves out of the scenario being served, because it cannot read the request (plans/TRACKER_VERDICTS_PLAN.md §5.3).</summary>
[Collection(LostCallCollection.Name)]
public class BigQueryLostCallTests
{
    private readonly string _service = $"BigQuery {Guid.NewGuid():N}";

    [Fact]
    [Trait(LostCallContract.Trait, LostCallContract.Value)]
    public Task A_call_left_out_of_the_scenario_being_served_is_said_and_one_it_is_told_to_skip_is_not() =>
        LostCallContract.AssertKept($"BigQueryTrackingMessageHandler ({_service})", Call);

    [Fact]
    public Task So_is_one_logged_by_hand() =>
        LostCallContract.AssertKept($"BigQueryTracker ({_service})", tracksSetup =>
        {
            new BigQueryTracker(new BigQueryTrackingMessageHandlerOptions { ServiceName = _service, TrackDuringSetup = tracksSetup })
                .LogRequest(new BigQueryOperationInfo(BigQueryOperation.Insert, "tabledata", "orders", "p", "d"), "{}");
            return Task.CompletedTask;
        });

    private Task Call(bool tracksSetup) => Send(new BigQueryTrackingMessageHandlerOptions { ServiceName = _service, TrackDuringSetup = tracksSetup });

    private static async Task Send(BigQueryTrackingMessageHandlerOptions options)
    {
        using var invoker = new HttpMessageInvoker(new BigQueryTrackingMessageHandler(options, new LostCallContract.Answering()));
        await invoker.SendAsync(new HttpRequestMessage(HttpMethod.Get, "https://bigquery.googleapis.com/bigquery/v2/projects/my-project/datasets/mydataset/tables/mytable"), TestContext.Current.CancellationToken);
    }
}
