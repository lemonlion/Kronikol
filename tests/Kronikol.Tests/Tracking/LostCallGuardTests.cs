using System.Text.RegularExpressions;

namespace Kronikol.Tests.Tracking;

/// <summary>
/// The guard of #198 (plans/TRACKER_VERDICTS_PLAN.md §5.3), read from the source. A tracker looks a call's scenario up by
/// <c>TestInfoResolver.ResolveFor</c>, which says who lost the call when nothing resolves; one that uses the public lookup is on
/// <see cref="LooksItUpItself"/> with the reason, and where it can still give the call up it says so itself. And every extension that
/// looks a scenario up has a test project holding a contract fact (<see cref="LostCallContract"/>). A tracker added later that loses
/// calls and says nothing fails here.
/// </summary>
public partial class LostCallGuardTests
{
    private static readonly string RepoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));

    /// <summary>Files of the extensions that call the public lookup, each with why, and whether they note what they give up.</summary>
    private static readonly IReadOnlyDictionary<string, (bool Notes, string Why)> LooksItUpItself = new Dictionary<string, (bool, string)>
    {
        ["Kronikol.Extensions.CosmosDB/CosmosTrackingMessageHandler.cs"] = (true, "a call that resolves nothing may be its document's owner's"),
        ["Kronikol.Extensions.MongoDB/MongoDbTrackingSubscriber.cs"] = (true, "a command that resolves nothing may be its document's owner's, and a claim names its document in the reply"),
        ["Kronikol.Extensions.Kafka/KafkaTracker.cs"] = (true, "the scenario is read at the call, before it is known whether an entry is made, and maybe logged on another thread"),
        ["Kronikol.Extensions.Grpc/GrpcTrackingInterceptor.cs"] = (true, "a call its phase does not draw still carries its scenario to the next host"),
        ["Kronikol.Extensions.EventHubs/TrackingEventHubProducerClient.cs"] = (false, Stamps),
        ["Kronikol.Extensions.PubSub/TrackingPublisherClient.cs"] = (false, Stamps),
        ["Kronikol.Extensions.ServiceBus/TrackingServiceBusSender.cs"] = (false, Stamps),
        ["Kronikol.Extensions.MassTransit/TrackingPublishObserver.cs"] = (false, Stamps),
        ["Kronikol.Extensions.MassTransit/TrackingSendObserver.cs"] = (false, Stamps),
    };

    private const string Stamps = "it writes the scenario on the message; the tracker looks it up again for the call, and says if it is lost";

    /// <summary>The test project an extension's facts live in, where it is not the one named after it.</summary>
    private static readonly IReadOnlyDictionary<string, string> TestProjectOf = new Dictionary<string, string>
    {
        ["Kronikol.Extensions.ClickHouse.Driver"] = "Kronikol.Tests.ClickHouse",
    };

    [Fact]
    public void Every_extension_that_uses_the_public_lookup_is_listed_with_why()
    {
        var using_ = Extensions().Where(s => PublicLookup().IsMatch(s.Text)).ToArray();

        Assert.Equal(LooksItUpItself.Keys.Order(StringComparer.Ordinal), using_.Select(s => s.Path).Order(StringComparer.Ordinal));
        Assert.All(using_, s => Assert.True(LooksItUpItself[s.Path].Notes == s.Text.Contains("UnreadRequests.Note", StringComparison.Ordinal),
            $"{s.Path}: {(LooksItUpItself[s.Path].Notes ? "gives calls up and does not say so" : "is listed as saying nothing and does")}"));
    }

    [Fact]
    public void Every_extension_that_looks_a_scenario_up_has_a_contract_fact()
    {
        var tracking = Directory.GetDirectories(Path.Combine(RepoRoot, "src"), "Kronikol.Extensions.*").Select(d => Path.GetFileName(d)!)
            .Where(project => Extensions().Any(s => s.Path.StartsWith(project + "/", StringComparison.Ordinal) && LooksUp().IsMatch(s.Text)))
            .ToArray();
        var missing = tracking
            .Where(project => !HoldsAContractFact(TestProjectOf.GetValueOrDefault(project, "Kronikol.Tests." + project["Kronikol.Extensions.".Length..])))
            .ToArray();

        Assert.True(tracking.Length > 25, $"read {tracking.Length} extensions");
        Assert.True(missing.Length == 0,
            "These look a call's scenario up, and their test project holds no fact with [Trait(LostCallContract.Trait, LostCallContract.Value)]:\n" + string.Join("\n", missing));
    }

    private static bool HoldsAContractFact(string testProject)
    {
        var directory = Path.Combine(RepoRoot, "tests", testProject);
        return Sources(directory).Any(s => ContractTrait().IsMatch(s.Text))
            || Directory.EnumerateFiles(directory, "*.csproj").Any(p => File.ReadAllText(p).Contains("LostCallTests.cs", StringComparison.Ordinal));
    }

    private static IEnumerable<(string Path, string Text)> Extensions() =>
        Sources(Path.Combine(RepoRoot, "src")).Where(s => s.Path.StartsWith("Kronikol.Extensions.", StringComparison.Ordinal));

    private static IEnumerable<(string Path, string Text)> Sources(string directory) =>
        Directory.EnumerateFiles(directory, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Any(part => part is "bin" or "obj"))
            .Select(f => (Path.GetRelativePath(directory, f).Replace('\\', '/'), File.ReadAllText(f)));

    [GeneratedRegex(@"TestInfoResolver\.Resolve(?:WithSource)?\(")]
    private static partial Regex PublicLookup();

    // Its own lookup, one it inherits from the shared SQL tracker, or a proxy of the core's.
    [GeneratedRegex(@"TestInfoResolver\.Resolve|: SqlDiagnosticTracker\b|\bTrackingProxy<")]
    private static partial Regex LooksUp();

    [GeneratedRegex(@"\[Trait\(LostCallContract\.Trait, LostCallContract\.Value\)\]")]
    private static partial Regex ContractTrait();
}
