using System.Net;
using Kronikol.Extensions.MongoDB;
using Kronikol.Tests.Tracking;
using Kronikol.Tracking;
using Microsoft.AspNetCore.Http;
using MongoDB.Bson;
using MongoDB.Driver;
using MongoDB.Driver.Core.Clusters;
using MongoDB.Driver.Core.Connections;
using MongoDB.Driver.Core.Events;
using MongoDB.Driver.Core.Servers;

namespace Kronikol.Tests.MongoDB;

/// <summary>
/// A command the MongoDB subscriber leaves out of the scenario being served, because it cannot read the request
/// (plans/TRACKER_VERDICTS_PLAN.md §5.3). A command that names a document may still be its owner's, and a claim by filter names
/// its document only in the reply, so it is said once neither found a scenario.
/// </summary>
[Collection(LostCallCollection.Name)]
public class MongoDbLostCallTests
{
    private readonly string _service = $"MongoDB {Guid.NewGuid():N}";

    [Fact]
    [Trait(LostCallContract.Trait, LostCallContract.Value)]
    public Task A_call_left_out_of_the_scenario_being_served_is_said_and_one_it_is_told_to_skip_is_not() =>
        LostCallContract.AssertKept($"MongoDbTrackingSubscriber ({_service})", tracksSetup => Run(new() { ServiceName = _service, TrackDuringSetup = tracksSetup }, Find));

    [Fact]
    public async Task One_on_a_document_a_scenario_wrote_is_that_scenarios_and_not_left_out()
    {
        Owned("loan-1");

        Assert.Empty(await LostCallContract.SaidOf(() => Run(ByOwner, FindOf("loan-1"))));
        Assert.Single(await LostCallContract.SaidOf(() => Run(ByOwner, FindOf("loan-2"))));
    }

    /// <summary>A document the scenario being served wrote itself leads to it, for that one command: the next is left out all the same.</summary>
    [Fact]
    public async Task One_found_by_its_own_scenarios_document_excuses_nothing() =>
        Assert.Single(await LostCallContract.SaidOf(async () =>
        {
            var (name, id) = TestInfoResolver.Resolve(new HttpContextAccessor(), (Func<(string Name, string Id)>?)null)!.Value;
            TestCorrelationStore.Correlate(CorrelationKeys.Mongo(_service, "loan-1"), name, id);
            await Run(ByOwner, FindOf("loan-1"));
            await Run(ByOwner, FindOf("loan-2"));
        }));

    [Theory]
    [InlineData("loan-1", 0)]
    [InlineData("loan-2", 1)]
    [InlineData(null, 1)]
    public async Task A_claim_by_filter_is_left_out_when_its_reply_names_no_scenarios_document(string? claimed, int said)
    {
        Owned("loan-1");
        BsonValue value = claimed is null ? BsonNull.Value : new BsonDocument("_id", claimed);

        Assert.Equal(said, (await LostCallContract.SaidOf(() => Run(ByOwner, Claim, new BsonDocument { { "value", value }, { "ok", 1.0 } }))).Length);
    }

    [Fact]
    public async Task A_claim_by_filter_that_failed_is_left_out_as_it_took_nothing() =>
        Assert.Single(await LostCallContract.SaidOf(() =>
        {
            var subscriber = new MongoDbTrackingSubscriber(ByOwner);
            subscriber.OnCommandStarted(Started(Claim));
            subscriber.OnCommandFailed(new CommandFailedEvent(Claim.GetElement(0).Name, Database, new MongoException("no answer"), 1L, 1, Connection, TimeSpan.Zero));
            return Task.CompletedTask;
        }));

    [Fact]
    public async Task One_a_summarised_subscriber_never_draws_would_not_have_been_recorded_anyway() =>
        Assert.Empty(await LostCallContract.SaidOf(() => Run(new() { ServiceName = _service, Verbosity = MongoDbTrackingVerbosity.Summarised, IgnoredCommands = [] }, new BsonDocument("validate", "loans"))));

    private static readonly DatabaseNamespace Database = new("app");
    private static readonly ConnectionId Connection = new(new ServerId(new ClusterId(), new DnsEndPoint("localhost", 27017)));
    private static readonly BsonDocument Find = new("find", "loans");
    private static readonly BsonDocument Claim = new() { { "findAndModify", "loans" }, { "query", new BsonDocument("status", "waiting") } };

    private MongoDbTrackingOptions ByOwner => new() { ServiceName = _service, AttributeByDocumentOwner = true };

    private static BsonDocument FindOf(string id) => new() { { "find", "loans" }, { "filter", new BsonDocument("_id", id) } };

    private void Owned(string id) => TestCorrelationStore.Correlate(CorrelationKeys.Mongo(_service, id), "A loan is taken out", Guid.NewGuid().ToString());

    private static CommandStartedEvent Started(BsonDocument command) => new(command.GetElement(0).Name, command, Database, 1L, 1, Connection);

    private static Task Run(MongoDbTrackingOptions options, BsonDocument command, BsonDocument? reply = null)
    {
        var subscriber = new MongoDbTrackingSubscriber(options);
        subscriber.OnCommandStarted(Started(command));
        subscriber.OnCommandSucceeded(new CommandSucceededEvent(command.GetElement(0).Name, reply ?? new BsonDocument("ok", 1.0), Database, 1L, 1, Connection, TimeSpan.Zero));
        return Task.CompletedTask;
    }
}
