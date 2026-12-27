// P3 (#214): the traps in the suggested wrapper, each beside the bare cache. usage: dotnet app.dll
using System.Diagnostics;
using Kronikol;
using Kronikol.Reports;
using Kronikol.Tracking;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;
using Moq;

Console.WriteLine($"Hybrid {FileVersionInfo.GetVersionInfo(typeof(HybridCacheOptions).Assembly.Location).ProductVersion?.Split('+')[0]}, HybridCache from {typeof(HybridCache).Assembly.GetName().Version}");
static HybridCache Default() { var s = new ServiceCollection(); s.AddHybridCache(); return s.BuildServiceProvider().GetRequiredService<HybridCache>(); }
using var never = new CancellationTokenSource();

// T1: a scenario's call and one with no scenario (a warm-up, a probe), at once, for one key.
foreach (var (name, make) in new (string, Func<HybridCache>)[] { ("bare cache", Default), ("suggested, straight through without a scenario", () => new SuggestedHybridCache(Default(), null)), ("suggested, always wrapped", () => new SuggestedHybridCache(Default(), null, alwaysWrap: true)) })
{
    var cache = make(); var gate = new TaskCompletionSource(); var runs = 0;
    async ValueTask<int> Factory(CancellationToken ct) { Interlocked.Increment(ref runs); await gate.Task; return 7; }
    Task<int> scenarios; using (TestIdentityScope.Begin("Scenario", "s1")) scenarios = cache.GetOrCreateAsync("k", Factory, cancellationToken: never.Token).AsTask();
    string second; Task<int>? other = null;
    try { other = cache.GetOrCreateAsync("k", Factory, cancellationToken: never.Token).AsTask(); second = "joined"; } catch (Exception e) { second = e.GetType().Name + ": " + e.Message.Split(';')[0]; }
    gate.SetResult(); await scenarios; if (other is not null) await other;
    Console.WriteLine($"T1 {name}: factory runs {runs}, the second caller {second}");
}

// T4: an identity that was inherited, not stated: a loop a test started, still running after the test ended.
{
    RequestResponseLogger.Clear();
    (string, string) Fetcher() => ("Scenario", "s4");
    void Tracked(string what, Func<(string, string)>? fetcher) { if (TestInfoResolver.ResolveWithSource(null, fetcher) is { } who) RequestResponseLogger.LogPair(who.Name, who.Id, "Select", new Uri("sql://db/" + what), "DB", "Orders API", source: who.Source); }
    var ended = DateTimeOffset.UtcNow; await Task.Delay(30);
    Tracked("not-cached", Fetcher);
    await new SuggestedHybridCache(Default(), null, fetcher: Fetcher).GetOrCreateAsync("k4", ct => { Tracked("cached", null); return ValueTask.FromResult(1); }, cancellationToken: never.Token);
    var features = new[] { new Feature { DisplayName = "F", Scenarios = [new Scenario { Id = "s4", DisplayName = "Scenario", EndedAt = ended }] } };
    foreach (var l in BackgroundAttribution.Expire(features, RequestResponseLogger.RequestAndResponseLogs).Where(l => l.Type == RequestResponseType.Request))
        Console.WriteLine($"T4 a call after its scenario ended, {l.Uri.AbsolutePath.Trim('/')}: {l.TestId} ({l.AttributionSource})");
}

// T5: a suite's own mock of HybridCache, wrapped because it is what is registered.
{
    var mock = new Mock<HybridCache>();
    mock.Setup(c => c.GetOrCreateAsync(It.IsAny<string>(), It.IsAny<Func<CancellationToken, ValueTask<string>>>(), It.IsAny<Func<Func<CancellationToken, ValueTask<string>>, CancellationToken, ValueTask<string>>>(), It.IsAny<HybridCacheEntryOptions?>(), It.IsAny<IEnumerable<string>?>(), It.IsAny<CancellationToken>())).Returns(new ValueTask<string>("from the mock"));
    foreach (var (name, cache) in new[] { ("bare mock", mock.Object), ("suggested over the mock", new SuggestedHybridCache(mock.Object, null, alwaysWrap: true)) })
        Console.WriteLine($"T5 {name}: {await cache.GetOrCreateAsync("k", ct => ValueTask.FromResult("from the factory")) ?? "null"}");
}

#if HYBRID11
// T3: the overload 11.0 adds, whose factory gets a HybridCacheEntryContext. The first caller leaves, a second is still waiting.
foreach (var (name, cache) in new[] { ("bare cache", Default()), ("suggested", new SuggestedHybridCache(Default(), null, alwaysWrap: true)) })
{
    var gate = new TaskCompletionSource(); var runs = 0; using var leaves = new CancellationTokenSource();
    ValueTask<int> Get(CancellationToken t) => cache.GetOrCreateAsync("k3", 0, async (int _, HybridCacheEntryContext context, CancellationToken ct) => { Interlocked.Increment(ref runs); await gate.Task; return 7; }, cancellationToken: t);
    var leader = Get(leaves.Token).AsTask(); var follower = Get(never.Token).AsTask();
    leaves.Cancel(); try { await leader; } catch (OperationCanceledException) { }
    gate.SetResult(); await follower; await Task.Delay(50);
    await Get(never.Token);
    Console.WriteLine($"T3 {name}: after the first caller left, the value was {(runs == 1 ? "cached" : "NOT cached")} (factory runs {runs})");
}
#endif
