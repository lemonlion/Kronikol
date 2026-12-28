using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Hybrid;

namespace Kronikol.Tracking;

/// <summary>
/// The application's cache, with the flow of whoever asks for an entry given to the fetch that makes it (<see cref="CallersFlow"/>).
/// To the application it is the cache it registered: every call goes on as it came, but for the factory, which first gives the
/// fetch its caller's flow, and the key, which is a string of the call's own where a distributed cache is read by it.
/// </summary>
/// <remarks>
/// The caller's state goes on untouched, as the cache joins calls for one key by the type of their state and throws when it
/// differs: a call that comes to the same cache some other way still joins one that came through here.
/// </remarks>
internal class CarryingHybridCache(HybridCache inner, IHttpContextAccessor? accessor, FetchesByKey? fetches) : HybridCache
{
    public HybridCache Inner => inner;

    /// <summary>The flow that is asking for an entry now.</summary>
    public CallersFlow Flow() => CallersFlow.Capture(accessor);

    /// <summary>The key to ask the cache by, by which the read of its distributed cache finds whose the fetch is.</summary>
    public string Key(string key, CallersFlow flow) => fetches is null ? key : fetches.Add(key, flow);

    public override ValueTask<T> GetOrCreateAsync<TState, T>(string key, TState state, Func<TState, CancellationToken, ValueTask<T>> factory,
        HybridCacheEntryOptions? options = null, IEnumerable<string>? tags = null, CancellationToken cancellationToken = default)
    {
        var flow = Flow();
        try
        {
            return inner.GetOrCreateAsync(Key(key, flow), state, InTheCallersFlow(factory, flow), options, tags, cancellationToken);
        }
        finally
        {
            // For a key the cache will not take, it has run the factory here, on the caller's own flow.
            flow.Leave();
        }
    }

    public override ValueTask SetAsync<T>(string key, T value, HybridCacheEntryOptions? options = null, IEnumerable<string>? tags = null, CancellationToken cancellationToken = default) =>
        inner.SetAsync(key, value, options, tags, cancellationToken);

    public override ValueTask RemoveAsync(string key, CancellationToken cancellationToken = default) => inner.RemoveAsync(key, cancellationToken);

    public override ValueTask RemoveAsync(IEnumerable<string> keys, CancellationToken cancellationToken = default) => inner.RemoveAsync(keys, cancellationToken);

    public override ValueTask RemoveByTagAsync(string tag, CancellationToken cancellationToken = default) => inner.RemoveByTagAsync(tag, cancellationToken);

    public override ValueTask RemoveByTagAsync(IEnumerable<string> tags, CancellationToken cancellationToken = default) => inner.RemoveByTagAsync(tags, cancellationToken);

    /// <summary>
    /// The factory, giving the fetch its caller's flow first. It is not an async method: the cache calls it straight from the
    /// one that later writes the distributed cache, so what is set here lasts for that write too, where what an async method
    /// sets in its flow is undone when it returns.
    /// </summary>
    public static Func<T1, T2, TResult> InTheCallersFlow<T1, T2, TResult>(Func<T1, T2, TResult> factory, CallersFlow flow) => (a, b) =>
    {
        flow.Resume();
        return CallersFlow.Do(() => factory(a, b));
    };

    /// <summary>The same for a factory given one argument more, as from 11.0 one can be given the entry's context.</summary>
    public static Func<T1, T2, T3, TResult> InTheCallersFlow<T1, T2, T3, TResult>(Func<T1, T2, T3, TResult> factory, CallersFlow flow) => (a, b, c) =>
    {
        flow.Resume();
        return CallersFlow.Do(() => factory(a, b, c));
    };
}
