using System.Runtime.CompilerServices;

namespace Kronikol.Tracking;

/// <summary>
/// Whose the fetches are that one cache has been asked for, by key, for the read of its distributed cache to find: that comes
/// before anything of the caller's runs, and all it is told is the key.
/// </summary>
/// <remarks>
/// A caller's flow is held weakly here, as it has the caller's whole context and the cache can keep the key for as long as it
/// keeps the entry. The factory it was given holds the flow too, until the cache has no more use for that.
/// </remarks>
internal sealed class FetchesByKey
{
    // By the instance and not by what it says. The cache hands its distributed cache the very string it was called with, so two
    // scenarios that ask for one key are told apart by giving each call a string of its own.
    private readonly ConditionalWeakTable<string, WeakReference<CallersFlow>> _callers = new();

    /// <summary>The key to call the cache with for this caller: equal to the one given, and no other call's.</summary>
    public string Add(string key, CallersFlow caller)
    {
        // There is one empty string for all, and the cache reads nothing by it.
        if (key is not { Length: > 0 })
            return key;

        var own = new string(key);
        _callers.Add(own, new WeakReference<CallersFlow>(caller));
        return own;
    }

    /// <summary>
    /// Gives the current flow, where the fetch begins, that of whoever asked by this key (<see cref="CallersFlow.Resume"/>). Any
    /// other key, a tag's for one, is nobody's.
    /// </summary>
    public void Begin(string key)
    {
        if (_callers.Remove(key, out var caller) && caller.TryGetTarget(out var flow))
            flow.Resume();
    }
}
