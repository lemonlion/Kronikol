using System.Collections.Concurrent;

namespace Kronikol.Tracking;

/// <summary>
/// The commands EF Core ran that Kronikol's interceptor did not see, by context (#198). The EF Core package counts them from EF
/// Core's own events, which come whether or not an interceptor is on the context. A tracker of the connection beneath may have
/// recorded them, which nothing here can tell.
/// </summary>
internal static class UntrackedCalls
{
    /// <param name="Context">The context's type.</param>
    /// <param name="Options">The context type its options are for, which is another where the constructor takes a base's.</param>
    /// <param name="Count">How many commands.</param>
    /// <param name="ByScenario">How many of them each scenario made: none for what ran outside any.</param>
    internal sealed record Entry(Type Context, Type Options, int Count, IReadOnlyDictionary<(string Id, string Name), int> ByScenario)
    {
        /// <summary>The scenarios that made some of them, by id and name.</summary>
        public IReadOnlyList<(string Id, string Name)> Scenarios => ByScenario.Keys.OrderBy(s => s.Name, StringComparer.Ordinal).ToArray();

        public int InScenarios => ByScenario.Values.Sum();
    }

    private sealed class Tally
    {
        public int Count;
        public readonly ConcurrentDictionary<(string Id, string Name), int> ByScenario = new();
    }

    private static ConcurrentDictionary<(Type Context, Type Options), Tally> _calls = new();

    /// <summary>
    /// Counts one command, and the scenario it was made for: the one the request being served names, or the flow's own scope.
    /// A command a test makes itself, as a fixture seeding its data does, has neither and is counted alone, and so is one in a flow
    /// the suite detached, which may have started in the middle of a request.
    /// </summary>
    public static void Note(Type context, Type options)
    {
        var tally = _calls.GetOrAdd((context, options), static _ => new Tally());
        Interlocked.Increment(ref tally.Count);
        var served = TestIdentityScope.IsDetached ? null : UnreadRequests.ScenarioServed;
        if ((served ?? TestIdentityScope.Current) is { } scenario && scenario.Id != TestIdentityScope.UnknownTestId)
            tally.ByScenario.AddOrUpdate((scenario.Id, scenario.Name), 1, static (_, commands) => commands + 1);
    }

    public static IReadOnlyList<Entry> All => _calls
        .Select(c => new Entry(c.Key.Context, c.Key.Options, Volatile.Read(ref c.Value.Count), c.Value.ByScenario.ToDictionary()))
        .OrderBy(e => e.Context.Name, StringComparer.Ordinal).ThenBy(e => e.Options.Name, StringComparer.Ordinal).ToArray();

    public static void Clear() => Interlocked.Exchange(ref _calls, new());
}

/// <summary>
/// A tracker that is added to the options of a context. Where that context can take them, one that ran without it was left out by
/// the suite: a read replica, a second host's, a test's own look at the rows.
/// </summary>
internal interface IAddedToOptions
{
    /// <summary>The contexts it was added to the options of that no constructor of theirs takes. One added by hand names none.</summary>
    IReadOnlyCollection<Type> OutOfReachOf { get; }
}
