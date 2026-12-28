using Kronikol.Constants;
using Kronikol.Reports;
using Kronikol.Tracking;
using Microsoft.AspNetCore.Http;

namespace Kronikol.Tests.Tracking;

/// <summary>
/// Holds the facts that read what a run lost. That is kept for the process, beside the registry of trackers that many tests clear,
/// so they run after every parallel collection, one at a time. Linked with the contract below.
/// </summary>
[Xunit.CollectionDefinition(Name, DisableParallelization = true)]
public sealed class LostCallCollection
{
    public const string Name = "LostCall";
}

/// <summary>
/// The contract every tracker keeps for a call it leaves out of a scenario because it cannot read the request being served
/// (#198, plans/TRACKER_VERDICTS_PLAN.md §5.3): the run warns of it, naming the tracker and the scenario, and says nothing of a
/// call the tracker would not have recorded anyway. Each tracker's test project holds a fact with
/// <c>[Trait(LostCallContract.Trait, LostCallContract.Value)]</c> that makes a call through the shipped tracker;
/// <c>LostCallGuardTests</c> fails the build for a tracker whose project holds none. Linked into every tracker's test project.
/// </summary>
internal static class LostCallContract
{
    public const string Trait = "Contract";
    public const string Value = "LostCall";

    /// <summary>
    /// The call <paramref name="tracker"/>, given no accessor, makes in the setup of the scenario being served is said to be left
    /// out of it, and the same call by one told not to track the setup is not. Either way the tracker saw it: one that counts a
    /// call only once its options let it through reads as a tracker nothing reached. And one that found a scenario once is not among
    /// those that never do (<see cref="AssertKnownToFindOne"/>).
    /// </summary>
    /// <param name="call">Makes the call, by a tracker whose <c>TrackDuringSetup</c> is the argument.</param>
    public static async Task AssertKept(string tracker, Func<bool, Task> call)
    {
        var said = Xunit.Assert.Single(await SaidOf(() => call(true)));
        Xunit.Assert.StartsWith($"Warning: {tracker} left calls out of 1 scenario(s) (", said, StringComparison.Ordinal);
        Xunit.Assert.EndsWith("the tracker holds no IHttpContextAccessor to read it with.", said, StringComparison.Ordinal);

        Xunit.Assert.Empty(await SaidOf(() => call(false)));
        Xunit.Assert.DoesNotContain(TrackingComponentRegistry.GetUnusedComponents(), c => c.ComponentName == tracker);
        await AssertKnownToFindOne(tracker, () => call(true));
    }

    /// <summary>The run lists <paramref name="tracker"/> among those that found no scenario for any call until it finds one, in a scope here.</summary>
    public static async Task AssertKnownToFindOne(string tracker, Func<Task> call)
    {
        // What the process has noted so far goes with it.
        TrackingComponentRegistry.Clear();
        await call();
        Xunit.Assert.Contains(Lines(), l => l.Contains($"1 tracker(s) found no scenario for any call: {tracker}.", StringComparison.Ordinal));
        using (TestIdentityScope.Begin("An order is placed", "order-1"))
            await call();
        Xunit.Assert.DoesNotContain(Lines(), l => l.Contains("found no scenario", StringComparison.Ordinal));
    }

    private static string[] Lines() => ReportDiagnostics.Analyse([], [new Feature { DisplayName = "Invites" }], includeSourceDiscovery: false, internalFlowTracking: false);

    /// <summary>The run's warnings that name the scenario a host was serving, in its setup, while <paramref name="call"/> ran.</summary>
    public static async Task<string[]> SaidOf(Func<Task> call)
    {
        var scenario = await Serve(call);
        return Lines()
            .Where(line => line.StartsWith("Warning:", StringComparison.Ordinal) && line.Contains(scenario, StringComparison.Ordinal))
            .ToArray();
    }

    /// <summary>
    /// Runs <paramref name="call"/> as a host does while it serves a request of a scenario's setup, and returns the scenario's
    /// name. The method is async so that what it sets in its flow is undone when it returns.
    /// </summary>
    public static async Task<string> Serve(Func<Task> call)
    {
        var scenario = $"An invite is read {Guid.NewGuid():N}";
        var context = new DefaultHttpContext();
        context.Request.Headers[TestTrackingHttpHeaders.CurrentTestNameHeader] = scenario;
        context.Request.Headers[TestTrackingHttpHeaders.CurrentTestIdHeader] = Guid.NewGuid().ToString();
        new HttpContextAccessor().HttpContext = context;
        TestPhaseContext.Current = TestPhase.Setup;
        await call();
        return scenario;
    }

    /// <summary>An inner handler that answers every request with an empty object.</summary>
    public sealed class Answering : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent("{}"), RequestMessage = request });
    }
}
