// The issue's suggestion, built as Kronikol's core is: against net10.0's own HybridCache. It wraps the registered cache, resolves the
// scenario when GetOrCreateAsync is called and runs the factory inside a TestIdentityScope, "only an attributed identity ... should be carried".
using Kronikol.Tracking;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Hybrid;

public sealed class SuggestedHybridCache(HybridCache inner, IHttpContextAccessor? accessor, bool alwaysWrap = false, Func<(string, string)>? fetcher = null) : HybridCache
{
    private readonly record struct Carried<TState, T>(TState State, Func<TState, CancellationToken, ValueTask<T>> Factory, TestIdentity? Who);

    public override ValueTask<T> GetOrCreateAsync<TState, T>(string key, TState state, Func<TState, CancellationToken, ValueTask<T>> factory, HybridCacheEntryOptions? options = null, IEnumerable<string>? tags = null, CancellationToken cancellationToken = default)
    {
        var who = TestInfoResolver.ResolveWithSource(accessor, fetcher);
        if (who is not { IsAttributed: true } && !alwaysWrap)
            return inner.GetOrCreateAsync(key, state, factory, options, tags, cancellationToken);
        return inner.GetOrCreateAsync(key, new Carried<TState, T>(state, factory, who is { IsAttributed: true } ? who : null), static async (c, ct) =>
        {
            using var scope = c.Who is { } w ? TestIdentityScope.Begin(w.Name, w.Id) : null;
            return await c.Factory(c.State, ct);
        }, options, tags, cancellationToken);
    }
    public override ValueTask SetAsync<T>(string key, T value, HybridCacheEntryOptions? options = null, IEnumerable<string>? tags = null, CancellationToken cancellationToken = default) => inner.SetAsync(key, value, options, tags, cancellationToken);
    public override ValueTask RemoveAsync(string key, CancellationToken cancellationToken = default) => inner.RemoveAsync(key, cancellationToken);
    public override ValueTask RemoveAsync(IEnumerable<string> keys, CancellationToken cancellationToken = default) => inner.RemoveAsync(keys, cancellationToken);
    public override ValueTask RemoveByTagAsync(string tag, CancellationToken cancellationToken = default) => inner.RemoveByTagAsync(tag, cancellationToken);
    public override ValueTask RemoveByTagAsync(IEnumerable<string> tags, CancellationToken cancellationToken = default) => inner.RemoveByTagAsync(tags, cancellationToken);
}
