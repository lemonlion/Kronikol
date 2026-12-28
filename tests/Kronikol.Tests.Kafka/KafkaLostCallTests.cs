using Confluent.Kafka;
using Kronikol.Extensions.Kafka;
using Kronikol.Tests.Tracking;
using Kronikol.Tracking;

namespace Kronikol.Tests.Kafka;

/// <summary>
/// A call the Kafka tracker leaves out of the scenario being served, because it cannot read the request
/// (plans/TRACKER_VERDICTS_PLAN.md §5.3). It reads the scenario at the call, before it knows whether it records one.
/// </summary>
[Collection(LostCallCollection.Name)]
public class KafkaLostCallTests
{
    private readonly string _service = $"Kafka {Guid.NewGuid():N}";

    [Fact]
    [Trait(LostCallContract.Trait, LostCallContract.Value)]
    public Task A_call_left_out_of_the_scenario_being_served_is_said_and_one_it_is_told_to_skip_is_not() =>
        LostCallContract.AssertKept($"KafkaTracker ({_service})", tracksSetup => Produce(new KafkaTrackingOptions { ServiceName = _service, TrackDuringSetup = tracksSetup }));

    [Fact]
    public async Task One_of_a_kind_it_does_not_track_would_not_have_been_recorded_anyway() =>
        Assert.Empty(await LostCallContract.SaidOf(() => Produce(new KafkaTrackingOptions { ServiceName = _service, TrackProduce = false })));

    /// <summary>What a call missed is read as it is made, whether or not it turns out to matter: one that found its scenario missed nothing.</summary>
    [Fact]
    public async Task One_that_found_its_scenario_is_left_out_of_none()
    {
        await LostCallContract.Serve(async () =>
        {
            using (TestIdentityScope.Begin("An order is placed", "order-1"))
                await Produce(new KafkaTrackingOptions { ServiceName = _service });
        });

        Assert.DoesNotContain(UnreadRequests.All, l => l.Tracker.Contains(_service, StringComparison.Ordinal));
    }

    /// <summary>A message that names no scenario, handled by a tracker of the suite's own consumer while a request is served.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task One_consumed_for_as_long_as_it_is_handled_is_said_where_its_kind_is_tracked(bool tracked)
    {
        var said = await LostCallContract.SaidOf(() =>
        {
            using (new KafkaTracker(new KafkaTrackingOptions { ServiceName = _service, TrackConsume = tracked }).TrackConsume(new ConsumeResult<string, string> { Topic = "orders", Message = Order })) { }
            return Task.CompletedTask;
        });

        Assert.Equal(tracked ? 1 : 0, said.Length);
    }

    [Fact]
    public async Task One_logged_on_the_producers_own_thread_is_still_the_scenarios_whose_request_was_being_served_when_it_was_made()
    {
        var options = new KafkaTrackingOptions { ServiceName = _service };
        var inner = new FakeProducer<string, string>();
        var pollThread = ExecutionContext.Capture()!;

        var said = await LostCallContract.SaidOf(() =>
        {
            new TrackingKafkaProducer<string, string>(inner, new KafkaTracker(options), options).Produce("orders", Order);
            inner.Deliver(0, new DeliveryReport<string, string> { TopicPartitionOffset = new("orders", 0, 1), Status = PersistenceStatus.Persisted }, pollThread);
            return Task.CompletedTask;
        });

        Assert.Contains($"KafkaTracker ({_service}", Assert.Single(said), StringComparison.Ordinal);
    }

    private static Message<string, string> Order => new() { Key = "k", Value = "v" };

    private static Task Produce(KafkaTrackingOptions options)
    {
        new KafkaTracker(options).LogProduce(new KafkaOperationInfo(KafkaOperation.Produce, "orders"), "hello");
        return Task.CompletedTask;
    }
}
