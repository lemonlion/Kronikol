using Kronikol.Extensions.Elasticsearch;
using Kronikol.Tests.Tracking;

namespace Kronikol.Tests.Elasticsearch;

/// <summary>A call the Elasticsearch handler leaves out of the scenario being served, because it cannot read the request (plans/TRACKER_VERDICTS_PLAN.md §5.3).</summary>
[Collection(LostCallCollection.Name)]
public class ElasticsearchLostCallTests
{
    private readonly string _service = $"Elasticsearch {Guid.NewGuid():N}";

    [Fact]
    [Trait(LostCallContract.Trait, LostCallContract.Value)]
    public Task A_call_left_out_of_the_scenario_being_served_is_said_and_one_it_is_told_to_skip_is_not() =>
        LostCallContract.AssertKept($"ElasticsearchTrackingCallbackHandler ({_service})", Call);

    [Fact]
    public async Task One_whose_operation_is_excluded_would_not_have_been_recorded_anyway() =>
        Assert.Empty(await LostCallContract.SaidOf(() =>
        {
            Search(new ElasticsearchTrackingOptions { ServiceName = _service, ExcludedOperations = [ElasticsearchOperation.Search] });
            return Task.CompletedTask;
        }));

    private Task Call(bool tracksSetup)
    {
        Search(new ElasticsearchTrackingOptions { ServiceName = _service, TrackDuringSetup = tracksSetup });
        return Task.CompletedTask;
    }

    private static void Search(ElasticsearchTrackingOptions options) =>
        new ElasticsearchTrackingCallbackHandler(options).LogOperation("POST", new Uri("http://localhost:9200/orders/_search"), statusCode: 200, null, null);
}
