// P4 (#214): the prototype. Part A runs one script on a bare cache and on a carried one and compares all an application can see; part B is the traps of P3;
// part C is who each call belongs to, part D the cost. usage: dotnet p4.dll [cost]  (cost: part D alone)
using System.Buffers;
using System.Diagnostics;
using Kronikol;
using Kronikol.Reports;
using Kronikol.Tracking;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Moq;
using ZiggyCreatures.Caching.Fusion;

Console.WriteLine($"Hybrid {FileVersionInfo.GetVersionInfo(typeof(HybridCacheOptions).Assembly.Location).ProductVersion?.Split('+')[0]}, HybridCache from {typeof(HybridCache).Assembly.GetName().Version}, Kronikol build {typeof(RequestResponseLogger).Module.ModuleVersionId.ToString()[..8]}");
using var never = new CancellationTokenSource();
static HybridCache Make(bool carried, IDistributedCache? l2 = null, Action<IServiceCollection>? add = null)
{
    var s = new ServiceCollection(); s.AddHybridCache(); if (l2 is not null) s.AddSingleton(l2); add?.Invoke(s);
    if (carried) s.AddTestTrackingContextPropagation();
    return s.BuildServiceProvider().GetRequiredService<HybridCache>();
}

// ---- A. the same script on both
var differences = 0; var steps = 0;
var costOnly = args.Contains("cost");
foreach (var kind in costOnly ? [] : new[] { "no L2", "L2", "buffer L2", "in-memory L2" })
{
    var control = 0;
    async Task<List<string>> Script(bool carried)
    {
        var said = new List<string>(); var l2 = kind switch { "L2" => new Recording(), "buffer L2" => new RecordingBuffers(), "in-memory L2" => (IDistributedCache)new MemoryDistributedCache(Options.Create(new MemoryDistributedCacheOptions())), _ => null };
        var cache = Make(carried, l2);
        void Say(string s) { if (s != "after the write") said.Add(s); if (l2 is Recording r) { r.WhenQuiet(); said.Add("  L2: " + string.Join(", ", r.Take())); } }
        async Task<string> Outcome<T>(Func<ValueTask<T>> call) { try { return "" + await call(); } catch (Exception e) { return e.GetType().Name + (e is InvalidOperationException ? " " + e.Message.Split(';')[0] : ""); } }
        async Task Settle() => await Task.Yield();
        foreach (var token in new[] { default, never.Token })
        {
            var t = token.CanBeCanceled ? "c" : "n"; var runs = 0;
            Say($"{t} miss {await Outcome(() => cache.GetOrCreateAsync("a" + t, ct => { runs++; return ValueTask.FromResult("v" + ct.CanBeCanceled); }, cancellationToken: token))} runs {runs}"); await Settle(); Say("after the write");
            Say($"{t} hit {await Outcome(() => cache.GetOrCreateAsync("a" + t, ct => { runs++; return ValueTask.FromResult("other"); }, cancellationToken: token))} runs {runs}");
            Say($"{t} span key {await Outcome(() => cache.GetOrCreateAsync($"a{t}", ct => { runs++; return ValueTask.FromResult("other"); }, cancellationToken: token))} runs {runs}");
            Say($"{t} async throw {await Outcome<string>(() => cache.GetOrCreateAsync<string>("b" + t, async ct => { runs++; await Task.Yield(); throw new FormatException(); }, cancellationToken: token))} runs {runs}");
            Say($"{t} sync throw {await Outcome<string>(() => cache.GetOrCreateAsync<string>("b" + t, ct => { runs++; throw new FormatException(); }, cancellationToken: token))} runs {runs}");
            Say($"{t} empty key {await Outcome(() => cache.GetOrCreateAsync("", ct => { runs++; return ValueTask.FromResult("none " + ct.CanBeCanceled); }, cancellationToken: token))} runs {runs}");
            Say($"{t} lookup only {await Outcome(() => cache.GetOrCreateAsync("z" + t, ct => { runs++; return ValueTask.FromResult("no"); }, new() { Flags = HybridCacheEntryFlags.DisableUnderlyingData }, cancellationToken: token))} runs {runs}");
            await cache.RemoveAsync("a" + t); Say($"{t} removed {await Outcome(() => cache.GetOrCreateAsync("a" + t, ct => { runs++; return ValueTask.FromResult("again"); }, tags: ["g"], cancellationToken: token))} runs {runs}"); await Settle(); Say("after the write");
            await cache.RemoveByTagAsync(["g", "h"]); await Task.Delay(5); Say($"{t} tag removed {await Outcome(() => cache.GetOrCreateAsync("a" + t, ct => { runs++; return ValueTask.FromResult("third"); }, tags: ["g"], cancellationToken: token))} runs {runs}"); await Settle(); Say("after the write");
            await cache.SetAsync("s" + t, "set"); await cache.RemoveAsync(["q", "r"]); Say($"{t} set {await Outcome(() => cache.GetOrCreateAsync("s" + t, ct => { runs++; return ValueTask.FromResult("no"); }, cancellationToken: token))} runs {runs}");
            // ten callers at once, some in a scenario and some not
            var gate = new TaskCompletionSource(); var joined = 0;
            var ten = Enumerable.Range(0, 10).Select(i => { using var _ = i % 2 == 0 ? TestIdentityScope.Begin("S", "s" + i) : null; return Outcome(() => cache.GetOrCreateAsync("j" + t, async ct => { Interlocked.Increment(ref joined); await gate.Task; return 5; }, cancellationToken: token)); }).ToArray();
            await Task.Delay(20); gate.SetResult(); Say($"{t} ten at once {string.Join(",", (await Task.WhenAll(ten)).Distinct())} runs {joined}"); await Settle(); Say("after the write");
            // a type clash is the application's own mistake, and says the same
            var clash = new TaskCompletionSource(); var first = Outcome(() => cache.GetOrCreateAsync("t" + t, async ct => { await clash.Task; return 1; }, cancellationToken: token)); await Task.Delay(10);
            Say($"{t} type clash {await Outcome(() => cache.GetOrCreateAsync("t" + t, ct => ValueTask.FromResult("text"), cancellationToken: token))}"); clash.SetResult(); await first; await Settle(); Say("after the write");
        }
        // the first caller leaves while a second waits; then everyone leaves
        foreach (var stays in new[] { true, false })
        {
            var gate = new TaskCompletionSource(); var runs = 0; var cancelled = "not cancelled"; using var a = new CancellationTokenSource(); using var b = new CancellationTokenSource(); var key = "x" + stays;
            async ValueTask<int> Slow(CancellationToken ct) { runs++; using var r = ct.Register(() => cancelled = "cancelled"); await gate.Task.WaitAsync(ct); return 9; }
            var one = Outcome(() => cache.GetOrCreateAsync(key, Slow, cancellationToken: a.Token)); await Task.Delay(20); var two = Outcome(() => cache.GetOrCreateAsync(key, Slow, cancellationToken: b.Token)); await Task.Delay(20);
            a.Cancel(); if (!stays) b.Cancel(); await Task.Delay(20); gate.SetResult();
            Say($"first leaves, second {(stays ? "stays" : "leaves too")}: {await one}, {await two}, the factory's token {cancelled}, runs {runs}"); await Settle(); Say("after the write");
            Say($"then {await Outcome(() => cache.GetOrCreateAsync(key, ct => { runs++; return ValueTask.FromResult(1); }, cancellationToken: never.Token))} runs {runs}"); await Settle(); Say("after the write");
        }
#if HYBRID11
        // the newer overload when the first caller leaves and a second stays, and beside the older overload for one key
        {
            var gate = new TaskCompletionSource(); var runs = 0; using var leaves = new CancellationTokenSource();
            Task<string> Get(CancellationToken t) => Outcome(() => cache.GetOrCreateAsync("ctx-left", 0, async (int _, HybridCacheEntryContext c, CancellationToken ct) => { Interlocked.Increment(ref runs); await gate.Task; return 7; }, cancellationToken: t));
            var one = Get(leaves.Token); await Task.Delay(20); var two = Get(never.Token); await Task.Delay(20); leaves.Cancel(); await Task.Delay(20); gate.SetResult();
            Say($"context, first leaves: {await one}, {await two}, runs {runs}"); Say($"context, then {await Get(never.Token)} runs {runs}");
            var both = new TaskCompletionSource(); var ran = 0;
            var newer = Outcome(() => cache.GetOrCreateAsync("ctx-mix", 0, async (int s, HybridCacheEntryContext c, CancellationToken ct) => { Interlocked.Increment(ref ran); await both.Task; return 7; }, cancellationToken: never.Token)); await Task.Delay(20);
            var older = Outcome(() => cache.GetOrCreateAsync("ctx-mix", 0, async (int s, CancellationToken ct) => { Interlocked.Increment(ref ran); await both.Task; return 7; }, cancellationToken: never.Token)); await Task.Delay(20); both.SetResult();
            Say($"context beside the older overload: {await newer}, {await older}, runs {ran}");
        }
        foreach (var token in new[] { default, never.Token }) Say($"context, a key it will not take {await Outcome(() => cache.GetOrCreateAsync("", 1, (int s, HybridCacheEntryContext c, CancellationToken ct) => ValueTask.FromResult("ran " + s), cancellationToken: token))}, {await Outcome<string>(() => cache.GetOrCreateAsync<int, string>("", 1, (int s, HybridCacheEntryContext c, CancellationToken ct) => throw new FormatException(), cancellationToken: token))}");
        { var runs = 0; foreach (var again in new[] { "", " again" }) Say($"context, a span key{again} {await Outcome(() => cache.GetOrCreateAsync("ctx-span".AsSpan(), 3, (int s, HybridCacheEntryContext c, CancellationToken ct) => { runs++; return ValueTask.FromResult(s + 1); }, cancellationToken: never.Token))} runs {runs}"); }
        foreach (var key in new[] { "ctx", "ctx-off" })
        {
            var runs = 0; ValueTask<int> Get() => cache.GetOrCreateAsync(key, 3, (int s, HybridCacheEntryContext c, CancellationToken ct) => { runs++; if (key == "ctx-off") c.Flags = HybridCacheEntryFlags.DisableLocalCacheWrite | HybridCacheEntryFlags.DisableDistributedCacheWrite; else c.Expiration = TimeSpan.FromMinutes(1); return ValueTask.FromResult(s * 2); }, cancellationToken: never.Token);
            Say($"context {key} {await Outcome(Get)} runs {runs}"); await Settle(); Say("after the write"); Say($"context {key} again {await Outcome(Get)} runs {runs}"); await Settle(); Say("after the write");
        }
#endif
        return said;
    }
    var both = await Task.WhenAll(Task.Run(() => Script(false)), Task.Run(() => Script(true)), Task.Run(() => Script(false))); steps += both[0].Count;
    control = both[0].Zip(both[2]).Count(p => p.First != p.Second); if (control > 0) Console.WriteLine($"A {kind}: the control, bare against bare, differs {control} times");
    foreach (var (bare, carriedSaid) in both[0].Zip(both[1])) if (bare != carriedSaid) { differences++; Console.WriteLine($"A {kind}: bare    {bare}\n   carried {carriedSaid}"); }
}
if (!costOnly) Console.WriteLine($"A the same script on a bare and a carried cache, with no L2, an L2, a buffer L2 and an in-memory one: {steps} observations, {differences} differ");

// ---- B. the traps
if (!costOnly)
{
    var mock = new Mock<HybridCache>(); var s = new ServiceCollection(); s.AddSingleton(mock.Object); s.AddTestTrackingContextPropagation();
    Console.WriteLine($"B a suite's mock is left as registered: {ReferenceEquals(mock.Object, s.BuildServiceProvider().GetRequiredService<HybridCache>())}");
    var f = new ServiceCollection(); f.AddFusionCache().AsHybridCache(); f.AddTestTrackingContextPropagation();
    Console.WriteLine($"B FusionCache's is left as registered: {f.BuildServiceProvider().GetRequiredService<HybridCache>().GetType().Name}");
    foreach (var carriedOptions in new[] { false, true })
    {
        var o = new ServiceCollection(); o.AddHybridCache(h => h.MaximumKeyLength = 3); if (carriedOptions) o.AddTestTrackingContextPropagation();
        var limited = o.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true }).GetRequiredService<HybridCache>(); var ran = 0;
        for (var i = 0; i < 3; i++) { await limited.GetOrCreateAsync("abc", ct => ValueTask.FromResult(++ran)); await limited.GetOrCreateAsync("abcd", ct => ValueTask.FromResult(++ran)); }
        Console.WriteLine($"B the application's options, {(carriedOptions ? "carried" : "bare")}: factory runs {ran} (1 cached + 3 for a key past the limit = 4)");
    }
    foreach (var carriedMemory in new[] { false, true })
    {
        var memory = new MemoryDistributedCache(Options.Create(new MemoryDistributedCacheOptions())); var cached = Make(carriedMemory, memory); await cached.GetOrCreateAsync("a", ct => ValueTask.FromResult(1)); await Task.Delay(40);
        Console.WriteLine($"B an in-memory L2, {(carriedMemory ? "carried" : "bare")}: {(memory.Get("a") is null ? "left out" : "WRITTEN TO")}");
    }
    var twice = new ServiceCollection(); twice.AddHybridCache(); twice.AddTestTrackingContextPropagation(); twice.AddTestTrackingContextPropagation();
    var made = twice.BuildServiceProvider().GetRequiredService<HybridCache>(); Console.WriteLine($"B registered twice, wrapped once: {made.GetType().BaseType!.Name is "CarryingHybridCache" or "HybridCache"} ({made.GetType().Name} over {made.GetType().GetProperty("Inner")!.GetValue(made)!.GetType().Name})");
#if KEYED
    var keyed = new ServiceCollection(); keyed.AddKeyedHybridCache("k"); keyed.AddTestTrackingContextPropagation(); RequestResponseLogger.Clear();
    using (TestIdentityScope.Begin("S", "keyed")) await keyed.BuildServiceProvider().GetRequiredKeyedService<HybridCache>("k").GetOrCreateAsync("a", ct => { Tracked("q"); return ValueTask.FromResult(1); }, cancellationToken: never.Token);
    Console.WriteLine($"B a keyed cache: {Owners()}");
#endif
}
// ---- C. whose call it is
void Tracked(string what, Func<(string, string)>? fetcher = null) { if (TestInfoResolver.ResolveWithSource(null, fetcher) is { } who) RequestResponseLogger.LogPair(who.Name, who.Id, "Select", new Uri("sql://db/" + what), "DB", "Orders API", source: who.Source); }
string Owners() => string.Join("; ", RequestResponseLogger.RequestAndResponseLogs.Where(l => l.Type == RequestResponseType.Request).Select(l => $"{l.Uri.AbsolutePath.Trim('/')} {l.TestId} ({l.AttributionSource})").DefaultIfEmpty("nothing recorded"));
RequestResponseLogger.CaptureBackground = true;
var framework = new AsyncLocal<string?>(); (string, string) Fetcher() => framework.Value is { } id ? ("Test", id) : throw new InvalidOperationException("no test here");
foreach (var carried in costOnly ? [] : new[] { false, true })
{
    var how = carried ? "carried" : "bare   ";
    // the test calls the service itself: only the framework's own context knows the test, and an xUnit v3 test passes TestContext.Current.CancellationToken
    var cache = Make(carried); RequestResponseLogger.Clear(); framework.Value = "direct";
    await cache.GetOrCreateAsync("a", ct => { Tracked("direct", Fetcher); return ValueTask.FromResult(1); }, cancellationToken: never.Token);
    Console.WriteLine($"C {how} called from the test itself: {Owners()}");
    // the same, still running after the test ended: inherited, so it expires
    var ended = DateTimeOffset.UtcNow; await Task.Delay(20); RequestResponseLogger.Clear();
    await cache.GetOrCreateAsync("b", ct => { Tracked("late", Fetcher); return ValueTask.FromResult(1); }, cancellationToken: never.Token);
    var expired = BackgroundAttribution.Expire([new Feature { DisplayName = "F", Scenarios = [new Scenario { Id = "direct", DisplayName = "Test", EndedAt = ended }] }], RequestResponseLogger.RequestAndResponseLogs)[0];
    Console.WriteLine($"C {how} after that test ended: {expired.TestId} ({expired.AttributionSource})"); framework.Value = null;
    // a detached hosted service's own refresh is the host's, not a call that lost its scenario
    RequestResponseLogger.Clear(); using (TestIdentityScope.Detach()) await cache.GetOrCreateAsync("c", ct => { Tracked("hosted"); return ValueTask.FromResult(1); }, cancellationToken: never.Token);
    Console.WriteLine($"C {how} from a detached hosted service: {Owners()}");
    // two scenarios at once: the fetch is the one's that started it
    RequestResponseLogger.Clear(); var gate = new TaskCompletionSource(); async ValueTask<int> Shared(CancellationToken ct) { await gate.Task; Tracked("shared"); return 1; }
    Task<int> x, y; using (TestIdentityScope.Begin("S", "first")) x = cache.GetOrCreateAsync("d", Shared, cancellationToken: never.Token).AsTask(); using (TestIdentityScope.Begin("S", "second")) y = cache.GetOrCreateAsync("d", Shared, cancellationToken: never.Token).AsTask();
    gate.SetResult(); await Task.WhenAll(x, y); Console.WriteLine($"C {how} two scenarios at once: {Owners()}; the caller's own flow afterwards: {TestIdentityScope.Current?.Id ?? "none"}");
    // a key the cache will not take: it runs the factory on the caller's own flow, which must be left as it was
    RequestResponseLogger.Clear(); framework.Value = "one test"; await cache.GetOrCreateAsync("", ct => ValueTask.FromResult(1)); try { await cache.GetOrCreateAsync<int>("", ct => throw new FormatException()); } catch (FormatException) { }
#if HYBRID11
    await cache.GetOrCreateAsync("", 1, (int s, HybridCacheEntryContext c, CancellationToken ct) => ValueTask.FromResult(1));
#endif
    framework.Value = "the next"; Tracked("after", Fetcher); framework.Value = null;
    Console.WriteLine($"C {how} the caller's own flow after a call with no key: {Owners()}");
    // one key, the same string, asked for by two scenarios one after the other: the L2 read is the first one's
    RequestResponseLogger.Clear(); var literal = Make(carried, new TrackedL2(Tracked)); var pairs = Enumerable.Range(0, 200).Select(i => "literal-" + i).ToArray(); var asked = new List<Task>();
    foreach (var k in pairs) foreach (var who in new[] { "first", "second" }) using (TestIdentityScope.Begin("S", who)) asked.Add(literal.GetOrCreateAsync(k, async ct => { await Task.Yield(); return 1; }, cancellationToken: never.Token).AsTask());
    await Task.WhenAll(asked); await Task.Delay(100); var reads = RequestResponseLogger.RequestAndResponseLogs.Where(l => l.Type == RequestResponseType.Request && l.Uri.AbsolutePath.Contains("literal")).ToArray();
    Console.WriteLine($"C {how} one string asked for by two scenarios: {reads.Count(l => l.TestId == "first")} of {reads.Length} L2 calls are the first one's");
    // 200 fetches for 20 scenarios in parallel, through an L2 that records: every call must be its own scenario's
    RequestResponseLogger.Clear(); var busy = Make(carried, new TrackedL2(Tracked));
    await Task.WhenAll(Enumerable.Range(0, 200).Select(async i => { using var _ = TestIdentityScope.Begin("S", $"p{i % 20}"); await busy.GetOrCreateAsync($"p{i % 20}-{i}", async ct => { await Task.Yield(); Tracked($"p{i % 20}-{i}"); return i; }, cancellationToken: never.Token); }));
    await Task.Delay(200); var all = RequestResponseLogger.RequestAndResponseLogs.Where(l => l.Type == RequestResponseType.Request && !l.Uri.AbsolutePath.Contains("HCT")).ToArray();
    Console.WriteLine($"C {how} 200 fetches of 20 scenarios at once: {all.Count(l => l.Uri.AbsolutePath.TrimStart('/').StartsWith(l.TestId + "-"))} of {all.Length} calls (L2 read, query, L2 write) are their own scenario's");
}
if (costOnly)
{
    var bare = Make(false); var carried = Make(true); foreach (var c in new[] { bare, carried }) await c.GetOrCreateAsync("hit", ct => ValueTask.FromResult(1));
    // the least of many short rounds, taken in turn: other work on the machine only ever adds
    var least = new Dictionary<string, double>(); void Took(string what, double each) => least[what] = Math.Min(least.GetValueOrDefault(what, double.MaxValue), each);
    for (var round = 0; round < 60; round++) foreach (var (n, c) in new[] { ("bare", bare), ("carried", carried) })
    {
        var sw = Stopwatch.StartNew(); for (var i = 0; i < 20_000; i++) await c.GetOrCreateAsync("hit", ct => ValueTask.FromResult(1), cancellationToken: never.Token); Took("a hit, " + n, sw.Elapsed.TotalNanoseconds / 20_000);
        var keys = Enumerable.Range(0, 1_000).Select(i => $"{round}-{i}").ToArray(); sw.Restart(); foreach (var k in keys) await c.GetOrCreateAsync(k, ct => ValueTask.FromResult(1), cancellationToken: never.Token); Took("a fetch, " + n, sw.Elapsed.TotalNanoseconds / 1_000);
    }
    foreach (var (what, each) in least.OrderBy(l => l.Key)) Console.WriteLine($"D {what}: {each:F0} ns at best");
}

class Recording : IDistributedCache
{
    protected readonly Dictionary<string, byte[]> Kept = []; readonly List<string> _ops = [];
    protected void Did(string op) { lock (_ops) _ops.Add(op); }
    // 60 ms with nothing asked: the cache writes its L2 after it has answered, and how long after is the machine's affair
    public void WhenQuiet() { for (int seen = -1, now = 0; seen != now;) { seen = now; Thread.Sleep(60); lock (_ops) now = _ops.Count; } }
    public string[] Take() { lock (_ops) { var o = _ops.ToArray(); _ops.Clear(); return o; } }
    public byte[]? Get(string key) => throw new NotSupportedException();
    public async Task<byte[]?> GetAsync(string key, CancellationToken token = default) { Did($"get {key}"); await Task.Yield(); lock (Kept) return Kept.GetValueOrDefault(key); }
    public void Set(string key, byte[] value, DistributedCacheEntryOptions options) => throw new NotSupportedException();
    public async Task SetAsync(string key, byte[] value, DistributedCacheEntryOptions options, CancellationToken token = default) { Did($"set {key} {value.Length} {options.AbsoluteExpirationRelativeToNow}"); await Task.Yield(); lock (Kept) Kept[key] = value; }
    public void Refresh(string key) { } public Task RefreshAsync(string key, CancellationToken token = default) => Task.CompletedTask; public void Remove(string key) { }
    public Task RemoveAsync(string key, CancellationToken token = default) { Did($"remove {key}"); lock (Kept) Kept.Remove(key); return Task.CompletedTask; }
}
sealed class RecordingBuffers : Recording, IBufferDistributedCache
{
    public bool TryGet(string key, IBufferWriter<byte> destination) => throw new NotSupportedException(); public void Set(string key, ReadOnlySequence<byte> value, DistributedCacheEntryOptions options) => throw new NotSupportedException();
    public async ValueTask<bool> TryGetAsync(string key, IBufferWriter<byte> destination, CancellationToken token = default) { Did($"tryget {key}"); await Task.Yield(); byte[]? v; lock (Kept) v = Kept.GetValueOrDefault(key); if (v is null) return false; destination.Write(v); return true; }
    public async ValueTask SetAsync(string key, ReadOnlySequence<byte> value, DistributedCacheEntryOptions options, CancellationToken token = default) { Did($"setbuffer {key} {value.Length}"); var copy = value.ToArray(); await Task.Yield(); lock (Kept) Kept[key] = copy; }
}
sealed class TrackedL2(Action<string, Func<(string, string)>?> tracked) : IDistributedCache
{
    public byte[]? Get(string key) => null; public async Task<byte[]?> GetAsync(string key, CancellationToken token = default) { await Task.Yield(); tracked(key, null); return null; }
    public void Set(string key, byte[] value, DistributedCacheEntryOptions options) { } public async Task SetAsync(string key, byte[] value, DistributedCacheEntryOptions options, CancellationToken token = default) { await Task.Yield(); tracked(key, null); }
    public void Refresh(string key) { } public Task RefreshAsync(string key, CancellationToken token = default) => Task.CompletedTask; public void Remove(string key) { } public Task RemoveAsync(string key, CancellationToken token = default) => Task.CompletedTask;
}
