using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using Kronikol.Sql;
using Microsoft.AspNetCore.Http;

namespace Kronikol.Tracking;

/// <summary>The scenario a request being served names, where a tracker looked for a call's scenario and could not read it.</summary>
/// <param name="HeldAnAccessor">Whether the tracker holds an accessor, which then saw no request.</param>
internal readonly record struct UnreadRequest(string TestName, string TestId, bool HeldAnAccessor);

/// <summary>
/// The calls left out of a scenario because their tracker could not read the request the host was serving, which names it
/// (#198). It is the one loss an accessor explains, noted where the tracker gives the call up: whether a tracker holds an
/// accessor says only how it was wired. Scenarios are counted and not calls, as a tracker may look a call's scenario up more
/// than once.
/// </summary>
internal static class UnreadRequests
{
    /// <param name="Tracker">What a reader knows the tracker by, its component name where it has one.</param>
    /// <param name="HeldAnAccessor">Whether it holds an accessor, which then saw no request.</param>
    /// <param name="AsAHostStarted">Whether a host was built earlier in the request (<see cref="AHostIsBuilt"/>).</param>
    /// <param name="Scenarios">The scenarios calls were left out of, by id and name.</param>
    internal sealed record Loss(string Tracker, bool HeldAnAccessor, bool AsAHostStarted, IReadOnlyList<(string Id, string Name)> Scenarios);

    /// <summary>What the lookups of all the trackers of one name came to.</summary>
    private sealed class Lookups(string tracker, bool isAComponent)
    {
        public readonly string Tracker = tracker;
        public readonly bool IsAComponent = isAComponent;
        public bool FoundOne;
        public bool FoundNone;
    }

    // The accessor ASP.NET Core gives out is a view of one static AsyncLocal, so any instance sees the request a flow is
    // serving, where the host registers one. This one says why a call is about to be left out, and never whose the call is: a
    // tracker given no accessor resolves as it always has (plans/MONGODB_ACCESSOR_OPTION_PLAN.md Q3).
    private static readonly HttpContextAccessor AnyRequest = new();

    // By the tracker itself, so that a call does not cost its name.
    private static readonly ConditionalWeakTable<ITrackingComponent, Lookups> OfTracker = new();

    private static ConcurrentDictionary<string, Lookups> _lookups = new(StringComparer.Ordinal);
    private static ConcurrentDictionary<(string Tracker, bool Held, bool AsAHostStarted, string TestId), string> _left = new();
    private static ConcurrentDictionary<string, bool> _hostBuiltIn = new(StringComparer.Ordinal);

    /// <summary>
    /// The scenario the request being served names; null where none is served, or it names none. With background calls captured a
    /// host stamps nobody's identity on what it sends, so a request can name that.
    /// </summary>
    public static (string Name, string Id)? ScenarioServed =>
        ServedRequest.Of(AnyRequest)?.Scenario is { } scenario && scenario.Id != TestIdentityScope.UnknownTestId ? scenario : null;

    /// <summary>
    /// What a lookup that found no scenario could not read. Null when it found one, when the tracker's own accessor saw the
    /// request, which then names none, and when no request that names a scenario is being served. And null in a flow the suite
    /// detached, a hosted service's or a consumer's: started in the middle of a request, it still sees that one, and is nobody's.
    /// </summary>
    public static UnreadRequest? MissedBy(TestIdentity? resolved, IHttpContextAccessor? given) =>
        resolved is not { IsAttributed: true } && !TestIdentityScope.IsDetached && ServedRequest.Of(given) is null && ScenarioServed is { } scenario
            ? new UnreadRequest(scenario.Name, scenario.Id, given is not null)
            : null;

    /// <summary>
    /// Notes what the lookup for a call of <paramref name="tracker"/>'s came to, and the call as left out of the scenario being
    /// served when it is about to be, and hands <paramref name="resolved"/> back. For a tracker that would have recorded the call:
    /// one its options skip is not left out by the lookup.
    /// </summary>
    public static TestIdentity? NoteFor(ITrackingComponent tracker, TestIdentity? resolved, IHttpContextAccessor? given)
    {
        Note(tracker, resolved, MissedBy(resolved, given));
        return resolved;
    }

    /// <summary>The same for what is no component, known by <paramref name="tracker"/>.</summary>
    public static void NoteFor(string tracker, TestIdentity? resolved, IHttpContextAccessor? given) =>
        Note(_lookups.GetOrAdd(tracker, static name => new Lookups(name, isAComponent: false)), resolved, MissedBy(resolved, given));

    /// <summary>The same for a call whose request was read where it was made, and which is given up or recorded later.</summary>
    public static void Note(ITrackingComponent tracker, TestIdentity? resolved, UnreadRequest? missed) =>
        Note(OfTracker.GetValue(tracker, static t => _lookups.GetOrAdd(NameOf(t), static name => new Lookups(name, isAComponent: true))), resolved, missed);

    private static void Note(Lookups lookups, TestIdentity? resolved, UnreadRequest? missed)
    {
        if (resolved is { IsAttributed: true })
            lookups.FoundOne = true;
        else if (!TestIdentityScope.IsDetached)    // nobody's on purpose
            lookups.FoundNone = true;

        if (missed is { } unread)
            _left.TryAdd((lookups.Tracker, unread.HeldAnAccessor, _hostBuiltIn.ContainsKey(unread.TestId), unread.TestId), unread.TestName);
    }

    /// <summary>
    /// A host Kronikol tracks is being built. One that is reached through another is built when that one's request first asks for
    /// it: what it does as it starts, migrating its database say, is made in the middle of that request and is no scenario's, and
    /// nothing tells it from a call the scenario made. So what is left out of that scenario from then on is a count.
    /// </summary>
    public static void AHostIsBuilt()
    {
        if (ScenarioServed is { } scenario)
            _hostBuiltIn.TryAdd(scenario.Id, true);
    }

    // The inner half of a wrapped connection goes by the connection's name.
    private static string NameOf(ITrackingComponent tracker) => (tracker as SqlDiagnosticTracker)?.PartOf ?? tracker.ComponentName;

    public static IReadOnlyList<Loss> All => _left.GroupBy(l => (l.Key.Tracker, l.Key.Held, l.Key.AsAHostStarted))
        .Select(g => new Loss(g.Key.Tracker, g.Key.Held, g.Key.AsAHostStarted, g.Select(l => (l.Key.TestId, l.Value)).OrderBy(s => s.Value, StringComparer.Ordinal).ToArray()))
        .OrderBy(l => l.Tracker, StringComparer.Ordinal).ThenBy(l => l.HeldAnAccessor).ToArray();

    /// <summary>
    /// The trackers that looked for the scenario of a call and never found one, but for calls that are nobody's on purpose. In a host
    /// that registers no accessor nothing can read the request, so this is all there is to say of one whose every call is lost.
    /// </summary>
    public static IReadOnlyList<(string Tracker, bool IsAComponent)> FoundNone => _lookups.Values.Where(l => l is { FoundNone: true, FoundOne: false })
        .Select(l => (l.Tracker, l.IsAComponent)).OrderBy(l => l.Tracker, StringComparer.Ordinal).ToArray();

    public static void Clear()
    {
        Interlocked.Exchange(ref _left, new());
        Interlocked.Exchange(ref _lookups, new(StringComparer.Ordinal));
        Interlocked.Exchange(ref _hostBuiltIn, new(StringComparer.Ordinal));
        OfTracker.Clear();
    }
}
