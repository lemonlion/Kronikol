using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using Kronikol.Sql;
using Kronikol.Tracking;

namespace Kronikol.Reports;

/// <summary>
/// What the run knows of its trackers, for the diagnostic page and the console's lines alike (#198). A tracker that counted
/// nothing is a fact and not a fault: an unused client looks the same. A fault is a call made for a scenario and missing from
/// it, seen where it happened: a request answered before Kronikol's handler, a command on a context that does not read the
/// options the interceptor is on, and a call whose tracker could not read the request being served.
/// </summary>
internal sealed partial class TrackerReview
{
    /// <summary>
    /// One client <c>IHttpClientFactory</c> built, every time it was built, over every host that puts the same handlers in front of
    /// Kronikol's: a host that has a stub there loses its calls whatever another's client does.
    /// </summary>
    /// <param name="Seen">The requests Kronikol's handler in it had.</param>
    /// <param name="Synchronous">Those sent synchronously, which <paramref name="Seen"/> does not count.</param>
    /// <param name="AnsweredInFront">Those a handler in front answered (<see cref="ClientEntrance.AnsweredInFront"/>).</param>
    /// <param name="FailedInFront">Those that failed there (<see cref="ClientEntrance.FailedInFront"/>).</param>
    /// <param name="ByTheApplication">Whether scenarios' were among those, and all handlers in front are the application's (<see cref="ClientEntrance.InFrontIsTheApplications"/>).</param>
    /// <param name="Recorded">Those of <paramref name="AnsweredInFront"/> that were a scenario's and are in the run's records all the same.</param>
    /// <param name="Missing">Those that were a scenario's and are not.</param>
    /// <param name="More">Whether there were more of a scenario's than were kept, of which nothing more is known.</param>
    /// <param name="Scenarios">The scenarios of <paramref name="Missing"/>, by id and name.</param>
    internal sealed partial record Client(string Tracker, string Name, IReadOnlyList<string> InFront, int Built, int Sent, int Seen, int Synchronous,
        int AnsweredInFront, int FailedInFront, bool ByTheApplication, int Recorded, int Missing, bool More, IReadOnlyList<(string Id, string Name)> Scenarios)
    {
        /// <summary>A count of a scenario's requests as it is said: <c>100+</c> where there may be more.</summary>
        public string AtLeast(int count) => More ? $"{count}+" : $"{count}";

        /// <summary>
        /// Whether scenarios sent requests through it and none came through. A cache or a circuit breaker answers some and lets
        /// others by, which is no fault, so the table's two counts say it and nothing warns.
        /// </summary>
        public bool Bypassed => Missing > 0;

        /// <summary>Whether none came through and no scenario missed one: unused, or every request of it accounted for.</summary>
        public bool Quiet => Seen == 0 && !Bypassed;

        /// <summary>The name without the assembly a generated client's is qualified with (Refit's).</summary>
        public string Label => Name.Length == 0 ? "the default client" : Assembly().Replace(Name, "");

        [GeneratedRegex(@", [^,<>\[\]]+, Version=[^<>\[\]]*$")]
        private static partial Regex Assembly();
    }

    /// <summary>A tracker nothing went through in any instance; <paramref name="Synchronous"/> counts the HTTP requests it passed on unrecorded.</summary>
    internal sealed record Quiet(string Tracker, int Synchronous);

    /// <summary>
    /// Commands of a scenario on a context that is built with another type's options, and the interceptors that were added to the
    /// options of its own type, which none of its constructors takes. An interceptor on options the context could be built with
    /// proves nothing: a suite may track one host's and leave another's out, or look at the rows by a context of its own.
    /// </summary>
    internal sealed record Misplaced(UntrackedCalls.Entry Commands, IReadOnlyList<string> Interceptors);

    public required IReadOnlyList<Client> Clients { get; init; }

    /// <summary>The trackers that saw nothing, but for an interceptor of <see cref="MisplacedInterceptors"/>: what is wrong with that one is known.</summary>
    public required IReadOnlyList<Quiet> QuietTrackers { get; init; }

    /// <summary>What EF Core ran without Kronikol's interceptor. A suite may leave a context out on purpose, or track its connection, so by itself it is a count.</summary>
    public required IReadOnlyList<UntrackedCalls.Entry> Untracked { get; init; }

    public required IReadOnlyList<Misplaced> MisplacedInterceptors { get; init; }

    /// <summary>The trackers that left calls out of a scenario because they could not read the request being served, which names it.</summary>
    public required IReadOnlyList<UnreadRequests.Loss> Unread { get; init; }

    /// <summary>The same of the scenarios a host was built in the middle of (<see cref="UnreadRequests.AHostIsBuilt"/>), so a count.</summary>
    public required IReadOnlyList<UnreadRequests.Loss> UnreadAsAHostStarted { get; init; }

    /// <summary>The trackers that found no scenario for any call, but for those of <see cref="Unread"/>: of those it is known why.</summary>
    public required IReadOnlyList<string> FoundNoScenario { get; init; }

    public IEnumerable<Client> BypassedClients => Clients.Where(c => c.Bypassed);

    public IEnumerable<Client> QuietClients => Clients.Where(c => c.Quiet);

    public bool FoundAnything => BypassedClients.Any() || QuietClients.Any() || QuietTrackers.Count + Untracked.Count + Unread.Count + UnreadAsAHostStarted.Count + FoundNoScenario.Count > 0;

    /// <summary>The components a suite made: not the inner tracker of a wrapped connection, which is registered beside it and counts the same calls.</summary>
    public static ITrackingComponent[] Made(IReadOnlyList<ITrackingComponent> components) =>
        components.Where(c => c is not SqlDiagnosticTracker { PartOf: not null }).ToArray();

    /// <param name="components">The components a suite made (<see cref="Made"/>).</param>
    /// <param name="features">
    /// The report's: what was made for a test the report does not hold, one that draws no diagram or a start-up step under a name
    /// of its own, is no scenario's loss. A report that holds none, as a discovery pass writes, cannot tell.
    /// </param>
    /// <param name="logs">The run's records: a call that is in one is in its diagram, whoever recorded it.</param>
    public static TrackerReview Of(IReadOnlyList<ITrackingComponent> components, IReadOnlyList<Feature> features, IReadOnlyList<RequestResponseLog> logs)
    {
        var held = features.SelectMany(f => f.Scenarios ?? []).Select(s => s.Id).ToHashSet(StringComparer.Ordinal);
        bool IsHeld(string testId) => held.Count == 0 || held.Contains(testId);

        // One that came through is enough: what Kronikol's handler was not shown before or after, a cache answers.
        var clients = components.OfType<TestTrackingMessageHandler>().Where(h => h.Entrance?.Tracker == h).Select(h => h.Entrance!)
            .GroupBy(e => (e.Tracker.ComponentName, e.ClientName, InFront: string.Join(", ", e.InFront)))
            .Select(g =>
            {
                var answered = g.Any(e => e.Tracker.HasSeenAny) ? [] : g.SelectMany(e => e.Answered).Where(call => IsHeld(call.TestId)).ToArray();
                var byTheApplication = answered.Length > 0 && g.All(e => e.InFrontIsTheApplications);
                return (Client: g, ByTheApplication: byTheApplication, Answered: byTheApplication ? [] : answered);
            }).ToArray();
        var recorded = new RecordedCalls(clients.Any(c => c.Answered.Length > 0) ? logs : []);
        var missing = clients.SelectMany(c => c.Answered.Select(call => (c.Client.Key, Call: call))).OrderBy(c => c.Call.To)
            .Where(c => !recorded.Take(c.Call)).ToLookup(c => c.Key, c => c.Call);

        var quiet = components.Where(c => c is not TestTrackingMessageHandler { Entrance: not null })
            .GroupBy(c => c.ComponentName)
            .Where(g => g.All(c => !c.WasInvoked))
            .OrderBy(g => g.Key, StringComparer.Ordinal).ToArray();
        var untracked = UntrackedCalls.All.Select(u => u with { ByScenario = u.ByScenario.Where(s => IsHeld(s.Key.Id)).ToDictionary() }).ToArray();
        var left = UnreadRequests.All.Select(l => l with { Scenarios = l.Scenarios.Where(s => IsHeld(s.Id)).ToArray() }).Where(l => l.Scenarios.Count > 0).ToArray();
        var unread = left.Where(l => !l.AsAHostStarted).ToArray();
        var names = components.Select(c => c.ComponentName).ToHashSet(StringComparer.Ordinal);
        // A tracker of a driver's own events, SqlClient's or Npgsql's, may have recorded what the interceptor did not, and nothing says which.
        var driversAreTracked = components.OfType<SqlDiagnosticTracker>().Any(t => t.WasInvoked);
        var misplaced = driversAreTracked ? [] : untracked.Where(u => u.Scenarios.Count > 0 && u.Options != u.Context)
            .Select(u => new Misplaced(u, components.Where(c => c is IAddedToOptions i && i.OutOfReachOf.Contains(u.Context)).Select(c => c.ComponentName).Distinct().Order(StringComparer.Ordinal).ToArray()))
            .Where(m => m.Interceptors.Count > 0).ToArray();

        return new()
        {
            Clients = clients.Select(c =>
                {
                    var (g, lost) = (c.Client, missing[c.Client.Key].ToArray());
                    return new Client(g.Key.ComponentName, g.Key.ClientName, [.. g.First().InFront], g.Count(), g.Sum(e => e.Sent), g.Sum(e => e.Tracker.InvocationCount),
                        g.Sum(e => e.Synchronous), g.Sum(e => e.AnsweredInFront), g.Sum(e => e.FailedInFront), c.ByTheApplication, c.Answered.Length - lost.Length, lost.Length, c.Answered.Any(call => g.Any(e => e.AnsweredMoreFor(call.TestId))),
                        lost.Select(call => (Id: call.TestId, Name: call.TestName)).DistinctBy(s => s.Id).OrderBy(s => s.Name, StringComparer.Ordinal).ToArray());
                })
                .OrderBy(c => c.Tracker, StringComparer.Ordinal).ThenBy(c => c.Name, StringComparer.Ordinal).ThenBy(c => string.Join(", ", c.InFront), StringComparer.Ordinal).ToArray(),
            QuietTrackers = quiet.Where(g => !misplaced.Any(m => m.Interceptors.Contains(g.Key)))
                .Select(g => new Quiet(g.Key, g.OfType<TestTrackingMessageHandler>().Sum(h => h.SynchronousCount))).ToArray(),
            Untracked = untracked,
            MisplacedInterceptors = misplaced,
            Unread = unread,
            UnreadAsAHostStarted = left.Where(l => l.AsAHostStarted).ToArray(),
            FoundNoScenario = UnreadRequests.FoundNone.Where(t => (!t.IsAComponent || names.Contains(t.Tracker)) && !unread.Any(l => l.Tracker == t.Tracker)).Select(t => t.Tracker).ToArray()
        };
    }

    private static readonly ConcurrentDictionary<Type, bool> Takes = new();

    /// <summary>
    /// Whether the component's type says anything of an accessor. One that leaves <see cref="ITrackingComponent.HasHttpContextAccessor"/>
    /// to the interface, as a suite's own component does that needs none, takes none.
    /// </summary>
    public static bool TakesAnAccessor(ITrackingComponent component) => Takes.GetOrAdd(component.GetType(), static type =>
    {
        var map = type.GetInterfaceMap(typeof(ITrackingComponent));
        var getter = typeof(ITrackingComponent).GetProperty(nameof(ITrackingComponent.HasHttpContextAccessor))!.GetMethod;
        var at = Array.IndexOf(map.InterfaceMethods, getter);
        return at >= 0 && map.TargetMethods[at] is { } target && target.DeclaringType != typeof(ITrackingComponent);
    });

    /// <summary>The handlers that stand in front of Kronikol's in any of <paramref name="clients"/>.</summary>
    public static string InFrontOf(IReadOnlyCollection<Client> clients) =>
        clients.All(c => c.InFront.Count == 0) ? "a handler another filter added" : Names(clients.SelectMany(c => c.InFront));

    /// <summary>A context, and the options it was built with when they are another type's: the constructor of a derived context often takes its base's.</summary>
    public static string ContextOf(UntrackedCalls.Entry commands) =>
        commands.Options == commands.Context ? NameOf(commands.Context) : $"{NameOf(commands.Context)} (built with DbContextOptions<{NameOf(commands.Options)}>)";

    // As the code writes it: GenericDb<Member>, where Type.Name says GenericDb`1.
    private static string NameOf(Type type) =>
        type.IsGenericType ? $"{type.Name.Split('`')[0]}<{string.Join(", ", type.GetGenericArguments().Select(NameOf))}>" : type.Name;

    /// <summary>The names, each once, <paramref name="most"/> at the most, then how many are left.</summary>
    public static string Names(IEnumerable<string> names, int most = 5)
    {
        var all = names.Distinct(StringComparer.Ordinal).ToArray();
        return all.Length <= most ? string.Join(", ", all) : $"{string.Join(", ", all.Take(most))} and {all.Length - most} more";
    }

    /// <summary>The scenarios counted and named: <c>2 scenario(s) (An invite is read, An order is placed)</c>.</summary>
    public static string In(IReadOnlyList<(string Id, string Name)> scenarios) =>
        $"{scenarios.Count} scenario(s) ({Names(scenarios.Select(s => s.Name))})";

    /// <summary>What scenarios lost, in a sentence, and the scenario when it is one's alone.</summary>
    /// <param name="Remedy">What to do about it, for a reader who has only the report.</param>
    internal sealed record Loss(string Said, string Remedy, string? ScenarioId);

    /// <summary>
    /// What scenarios lost: the console's warnings, and the report's own entries, for a runner that hides the console as
    /// <c>dotnet test</c> does.
    /// </summary>
    public IEnumerable<Loss> Losses()
    {
        // One line however many there are: a stub in front of one client is often in front of them all.
        var bypassed = BypassedClients.ToArray();
        if (bypassed.Length > 0)
            yield return new($"{bypassed.Length} HTTP client(s) sent requests and none reached Kronikol's handler, so no diagram shows them: " +
                $"{Names(bypassed.Select(c => $"{c.Label} ({c.AtLeast(c.Missing)}) in {c.Tracker}"))}. In front of it: {InFrontOf(bypassed)}. " +
                "A stub belongs behind it; a cache or a check of the application's own may stand there.",
                "Make a stub the client's primary handler, or register the filter that adds it before TrackDependenciesForDiagrams.",
                TheOnlyOneOf(bypassed.SelectMany(c => c.Scenarios)));

        foreach (var m in MisplacedInterceptors)
            yield return new($"EF Core's {NameOf(m.Commands.Context)} ran {m.Commands.InScenarios} command(s) without Kronikol's interceptor, in {In(m.Commands.Scenarios)}: " +
                $"it is built with DbContextOptions<{NameOf(m.Commands.Options)}>, and {Names(m.Interceptors)} was added to DbContextOptions<{NameOf(m.Commands.Context)}>, which none of its constructors takes.",
                "Call WithSqlTestTracking where the options it is built with are made.",
                TheOnlyOneOf(m.Commands.Scenarios));

        foreach (var loss in Unread)
            yield return new($"{loss.Tracker} left calls out of {In(loss.Scenarios)}: the request being served names the scenario, " +
                (loss.HeldAnAccessor ? "and the tracker's IHttpContextAccessor sees no request there." : "and the tracker holds no IHttpContextAccessor to read it with."),
                loss.Tracker.StartsWith("MessageTracker ", StringComparison.Ordinal) ? "Give it an accessor, new MessageTracker(options, new HttpContextAccessor()), with UseHttpContextCorrelation = true on its options."
                    : loss.Tracker.StartsWith("RequestResponseLogger.LogPair ", StringComparison.Ordinal) ? "Pass it testInfoFetcher: TestInfoResolver.CreateHttpFallbackFetcher(new HttpContextAccessor(), CurrentTestInfo.Fetcher)."
                    : "Set HttpContextAccessor = new HttpContextAccessor() on its options, or call AddTestTrackingContextPropagation() in the host.",
                TheOnlyOneOf(loss.Scenarios));
    }

    private static string? TheOnlyOneOf(IEnumerable<(string Id, string Name)> scenarios) =>
        scenarios.Select(s => s.Id).Distinct(StringComparer.Ordinal).ToArray() is [var only] ? only : null;

    /// <summary>
    /// The console's lines: what a scenario lost as a warning, a tracker nothing went through as a fact, and an unused client not
    /// at all, as that it is unused is known.
    /// </summary>
    public IEnumerable<string> ConsoleLines()
    {
        foreach (var loss in Losses())
            yield return "Warning: " + loss.Said;

        // One that passed synchronous sends on saw something: the page says what.
        var quiet = QuietTrackers.Where(q => q.Synchronous == 0).Select(q => q.Tracker).ToArray();
        var recordedNothing = new List<(string Trackers, string NormalFor)>();
        if (quiet.Length > 0)
            recordedNothing.Add(($"{quiet.Length} tracker(s) saw no call: {Names(quiet)}", "for what no scenario uses"));
        if (FoundNoScenario.Count > 0)
            recordedNothing.Add(($"{FoundNoScenario.Count} tracker(s) found no scenario for any call: {Names(FoundNoScenario)}", "for start-up work and seeding"));
        var own = Clients.Where(c => c.ByTheApplication).ToArray();
        if (own.Length > 0)
            recordedNothing.Add(($"{own.Length} HTTP client(s) were answered by what the application brings: {Names(own.Select(c => $"{c.Label} ({string.Join(", ", c.InFront)}) in {c.Tracker}"))}",
                "for a cache, a fallback or a check, and not for a fake"));
        if (recordedNothing.Count > 0)
            yield return $"Info: {string.Join("; ", recordedNothing.Select(n => n.Trackers))}. That is normal {string.Join(", and ", recordedNothing.Select(n => n.NormalFor))}. " +
                "If a diagram lacks their calls, DiagnosticReport.html (DiagnosticMode) says where to look.";
    }
}
