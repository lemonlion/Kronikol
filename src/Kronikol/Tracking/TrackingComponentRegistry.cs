using System.Collections.Concurrent;

namespace Kronikol.Tracking;

/// <summary>
/// Central registry for all tracking components. Each handler/interceptor auto-registers
/// itself on construction, so that at the end of the run the console and the diagnostic page
/// can say what each one saw, and which saw nothing. That is ordinary for a client no scenario
/// uses; the run warns only of a call made for a scenario and missing from it.
/// </summary>
public static class TrackingComponentRegistry
{
    private static ConcurrentBag<ITrackingComponent> _components = [];

    /// <summary>
    /// Called by tracking component constructors to register themselves.
    /// </summary>
    public static void Register(ITrackingComponent component) => _components.Add(component);

    /// <summary>
    /// Returns all components that were registered but have not processed any traffic.
    /// </summary>
    public static IReadOnlyList<ITrackingComponent> GetUnusedComponents()
        => _components.Where(c => !c.WasInvoked).ToList();

    /// <summary>
    /// Returns all registered tracking components.
    /// </summary>
    public static IReadOnlyList<ITrackingComponent> GetRegisteredComponents()
        => [.. _components];

    /// <summary>
    /// Removes all registered components, and what was noted of the calls they did not record. Call in test setup alongside
    /// <see cref="RequestResponseLogger.Clear"/>.
    /// </summary>
    public static void Clear()
    {
        Interlocked.Exchange(ref _components, []);
        UnreadRequests.Clear();
        UntrackedCalls.Clear();
    }
}
