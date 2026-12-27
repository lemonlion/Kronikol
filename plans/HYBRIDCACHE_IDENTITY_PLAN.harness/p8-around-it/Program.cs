// P8 (#214): a cache behind an application's own wrapper; what a fetch leaves behind; the reads the cache makes for tags.
using System.Diagnostics;
using System.Runtime.CompilerServices;
using Kronikol;
using Kronikol.Tracking;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;

string V(Type t) => FileVersionInfo.GetVersionInfo(t.Assembly.Location).ProductVersion?.Split('+')[0] ?? "?";
Console.WriteLine($"Hybrid {V(typeof(HybridCacheOptions))}, Scrutor {V(typeof(Scrutor.IServiceTypeSelector))}, Kronikol build {typeof(RequestResponseLogger).Module.ModuleVersionId.ToString()[..8]}");
RequestResponseLogger.CaptureBackground = true; using var never = new CancellationTokenSource();
void Tracked(string what) { if (TestInfoResolver.ResolveWithSource(null, (Func<(string, string)>?)null) is { } who) RequestResponseLogger.LogPair(who.Name, who.Id, "Call", new Uri("sql://db/" + Uri.EscapeDataString(what)), "DB", "Orders API", source: who.Source); }
string Owners() => string.Join("; ", RequestResponseLogger.RequestAndResponseLogs.Where(l => l.Type == RequestResponseType.Request).Select(l => $"{Uri.UnescapeDataString(l.Uri.AbsolutePath).Trim('/')} {l.TestId} ({l.AttributionSource})").DefaultIfEmpty("nothing recorded"));
async Task<string> Fetch(IServiceCollection s, Func<IServiceProvider, HybridCache>? pick = null)
{
    s.AddTestTrackingContextPropagation(); var cache = (pick ?? (p => p.GetRequiredService<HybridCache>()))(s.BuildServiceProvider()); RequestResponseLogger.Clear();
    using (TestIdentityScope.Begin("S", "scenario")) await cache.GetOrCreateAsync("a", ct => { Tracked("query"); return ValueTask.FromResult(1); }, cancellationToken: never.Token);
    await Task.Delay(50); return $"{cache.GetType().Name}: {Owners()}";
}
// ---- an application's own wrapper around the default cache
var scrutor = new ServiceCollection(); scrutor.AddHybridCache(); scrutor.Decorate<HybridCache, Own>(); Console.WriteLine($"wrapped with Scrutor's Decorate: {await Fetch(scrutor)}");
var byHand = new ServiceCollection(); byHand.AddHybridCache(); var d = byHand.Single(x => x.ServiceType == typeof(HybridCache)); byHand.Remove(d); byHand.AddSingleton<HybridCache>(p => new Own((HybridCache)ActivatorUtilities.CreateInstance(p, d.ImplementationType!))); Console.WriteLine($"wrapped by hand: {await Fetch(byHand)}");
var late = new ServiceCollection(); late.AddTestTrackingContextPropagation(); late.AddHybridCache(); Console.WriteLine($"registered after the setup call: {await Fetch2(late)}");
async Task<string> Fetch2(IServiceCollection s) { var cache = s.BuildServiceProvider().GetRequiredService<HybridCache>(); RequestResponseLogger.Clear(); using (TestIdentityScope.Begin("S", "scenario")) await cache.GetOrCreateAsync("a", ct => { Tracked("query"); return ValueTask.FromResult(1); }, cancellationToken: never.Token); return $"{cache.GetType().Name}: {Owners()}"; }
// ---- the issue's own wrapper, which that package keeps until Kronikol carries the cache: beside this one, in either order
foreach (var theirsFirst in new[] { true, false })
{
    var both = new ServiceCollection(); both.AddHybridCache(); both.AddSingleton<IDistributedCache>(new L2(Tracked)); if (!theirsFirst) both.AddTestTrackingContextPropagation();
    var theirs = both.Single(x => x.ServiceType == typeof(HybridCache)); both.Remove(theirs);
    both.AddSingleton<HybridCache>(p => new Theirs((HybridCache)(theirs.ImplementationFactory?.Invoke(p) ?? ActivatorUtilities.CreateInstance(p, theirs.ImplementationType!))));
    Console.WriteLine($"the issue's wrapper registered {(theirsFirst ? "before" : "after")} the setup call: {await Fetch(both)}");
}
// ---- tags: the cache asks its L2 whether each tag was invalidated, once a tag
foreach (var token in new[] { default, never.Token })
{
    var t = new ServiceCollection(); t.AddHybridCache(); t.AddSingleton<IDistributedCache>(new L2(Tracked)); t.AddTestTrackingContextPropagation(); var cache = t.BuildServiceProvider().GetRequiredService<HybridCache>(); RequestResponseLogger.Clear();
    using (TestIdentityScope.Begin("S", "scenario")) { await cache.GetOrCreateAsync("a", ct => { Tracked("query"); return ValueTask.FromResult(1); }, tags: ["red"], cancellationToken: token); await Task.Delay(80); await cache.GetOrCreateAsync("b", ct => { Tracked("query"); return ValueTask.FromResult(1); }, tags: ["red"], cancellationToken: token); await Task.Delay(80); }
    Console.WriteLine($"tags, {(token.CanBeCanceled ? "cancellable" : "not cancellable")}: {Owners()}");
}
// ---- what a fetch leaves: the entry stays in L1, the caller's flow must not
{
    var kept = new List<WeakReference>(); var l2 = new L2(_ => { }); var s = new ServiceCollection(); s.AddHybridCache(); s.AddSingleton<IDistributedCache>(l2); s.AddTestTrackingContextPropagation(); var cache = s.BuildServiceProvider().GetRequiredService<HybridCache>();
    await Task.Run(() => Many(cache, kept, never.Token)); await Task.Delay(200);
    for (var i = 0; i < 5; i++) { GC.Collect(); GC.WaitForPendingFinalizers(); await Task.Delay(20); }
    var listed = HybridCacheCarrier.Fetches.Count(); var runs = 0; foreach (var k in Enumerable.Range(0, 200)) await cache.GetOrCreateAsync("k" + k, ct => { runs++; return ValueTask.FromResult(0); });
    Console.WriteLine($"after 200 fetches (100 with their L2 read off, 50 hits, 50 joined): callers' contexts still held {kept.Count(k => k.IsAlive)} of {kept.Count}; flows still listed {listed}; entries still cached {200 - runs} of 200"); GC.KeepAlive(cache);
}
[MethodImpl(MethodImplOptions.NoInlining)]
static async Task Many(HybridCache cache, List<WeakReference> kept, CancellationToken token)
{
    var ambient = new AsyncLocal<object?>();
    async Task One(string key, HybridCacheEntryOptions? options) { var big = new object(); lock (kept) kept.Add(new WeakReference(big)); ambient.Value = big; await cache.GetOrCreateAsync(key, async ct => { await Task.Yield(); return 1; }, options, cancellationToken: token); }
    var noRead = new HybridCacheEntryOptions { Flags = HybridCacheEntryFlags.DisableDistributedCacheRead };
    await Task.WhenAll(Enumerable.Range(0, 200).Select(i => Task.Run(() => One("k" + i, i < 100 ? noRead : null)))); await Task.WhenAll(Enumerable.Range(0, 50).Select(i => Task.Run(() => One("k" + i, null)))); await Task.WhenAll(Enumerable.Range(0, 50).Select(i => Task.Run(() => One("joined", null))));
}
class Own(HybridCache inner) : HybridCache
{
    public override ValueTask<T> GetOrCreateAsync<TState, T>(string key, TState state, Func<TState, CancellationToken, ValueTask<T>> factory, HybridCacheEntryOptions? options = null, IEnumerable<string>? tags = null, CancellationToken cancellationToken = default) => inner.GetOrCreateAsync("own:" + key, state, factory, options, tags, cancellationToken);
    public override ValueTask SetAsync<T>(string key, T value, HybridCacheEntryOptions? options = null, IEnumerable<string>? tags = null, CancellationToken cancellationToken = default) => inner.SetAsync("own:" + key, value, options, tags, cancellationToken);
    public override ValueTask RemoveAsync(string key, CancellationToken cancellationToken = default) => inner.RemoveAsync("own:" + key, cancellationToken);
    public override ValueTask RemoveByTagAsync(string tag, CancellationToken cancellationToken = default) => inner.RemoveByTagAsync(tag, cancellationToken);
}
// the issue's suggestion, as the integration package it speaks of has it: the scenario resolved at the call, the factory run in a scope for it
class Theirs(HybridCache inner) : Own(inner)
{
    readonly HybridCache _inner = inner;
    public override ValueTask<T> GetOrCreateAsync<TState, T>(string key, TState state, Func<TState, CancellationToken, ValueTask<T>> factory, HybridCacheEntryOptions? options = null, IEnumerable<string>? tags = null, CancellationToken cancellationToken = default)
    {
        var who = TestInfoResolver.ResolveWithSource(null, (Func<(string, string)>?)null);
        if (who is not { IsAttributed: true } scenario) return _inner.GetOrCreateAsync(key, state, factory, options, tags, cancellationToken);
        return _inner.GetOrCreateAsync(key, (state, factory, scenario), static async (s, ct) => { using (TestIdentityScope.Begin(s.scenario.Name, s.scenario.Id)) return await s.factory(s.state, ct); }, options, tags, cancellationToken);
    }
}
class L2(Action<string> tracked) : IDistributedCache
{
    public byte[]? Get(string key) => null; public Task<byte[]?> GetAsync(string key, CancellationToken token = default) { tracked("read " + key); return Task.FromResult<byte[]?>(null); }
    public void Set(string key, byte[] value, DistributedCacheEntryOptions options) { } public Task SetAsync(string key, byte[] value, DistributedCacheEntryOptions options, CancellationToken token = default) { tracked("write " + key); return Task.CompletedTask; }
    public void Refresh(string key) { } public Task RefreshAsync(string key, CancellationToken token = default) => Task.CompletedTask; public void Remove(string key) { } public Task RemoveAsync(string key, CancellationToken token = default) => Task.CompletedTask;
}
