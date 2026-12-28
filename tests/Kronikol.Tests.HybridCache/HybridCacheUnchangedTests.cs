using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using Kronikol.Tracking;
using Microsoft.Extensions.Caching.Hybrid;

namespace Kronikol.Tests.HybridCaching;

/// <summary>
/// To the application, a carried cache is the cache it registered. Each script is run on a bare cache and on a carried one, and
/// all it sees has to be the same: answers, exceptions, how often a factory ran, and every call the L2 got.
/// </summary>
public sealed class HybridCacheUnchangedTests
{
    private static readonly Dictionary<string, Func<Subject, Task>> Scripts = new()
    {
        ["a miss, and hits after it"] = async s =>
        {
            foreach (var (name, token) in s.Tokens)
            {
                var runs = 0;
                await s.SayOutcome("a miss", () => s.Cache.GetOrCreateAsync("a " + name, ct => ValueTask.FromResult($"run {++runs}, its token can be cancelled: {ct.CanBeCanceled}"), cancellationToken: token));
                await s.Written("a " + name);
                await s.SayOutcome("a hit", () => s.Cache.GetOrCreateAsync("a " + name, _ => ValueTask.FromResult($"run {++runs}"), cancellationToken: token));
                await s.SayOutcome("a hit by a span", () => s.Cache.GetOrCreateAsync(("a " + name).AsSpan(), _ => ValueTask.FromResult($"run {++runs}"), cancellationToken: token));
                await s.SayOutcome("a hit by an interpolated string", () => s.Cache.GetOrCreateAsync($"a {name}", _ => ValueTask.FromResult($"run {++runs}"), cancellationToken: token));
                await s.SayOutcome("a miss by a span", () => s.Cache.GetOrCreateAsync(("b " + name).AsSpan(), (Runs: runs, name), static (state, _) => ValueTask.FromResult($"{state.name} after {state.Runs}"), cancellationToken: token));
                await s.Written("b " + name);
            }
        },
        ["a value the caller could change"] = async s =>
        {
            foreach (var (name, token) in s.Tokens)
            {
                ValueTask<List<int>> Get() => s.Cache.GetOrCreateAsync("list " + name, _ => ValueTask.FromResult(new List<int> { 1 }), cancellationToken: token);
                var first = await Get();
                await s.Written("list " + name);
                first.Add(2);
                var second = await Get();
                s.Say($"the next caller gets {string.Join(",", second)}, {(ReferenceEquals(first, second) ? "the same list" : "a list of its own")}");
            }
        },
        ["a factory that throws, and one after it"] = async s =>
        {
            foreach (var (name, token) in s.Tokens)
            {
                var runs = 0;
                await s.SayOutcome("a throw later", () => s.Cache.GetOrCreateAsync<string>("a " + name, async _ => { runs++; await Task.Yield(); throw new FormatException(); }, cancellationToken: token));
                await s.SayOutcome("a throw at once", () => s.Cache.GetOrCreateAsync<string>("a " + name, _ => { runs++; throw new FormatException(); }, cancellationToken: token));
                await s.SayOutcome("no factory", () => s.Cache.GetOrCreateAsync("a " + name, 0, (Func<int, CancellationToken, ValueTask<string>>)null!, cancellationToken: token));
                await s.SayOutcome("an answer", () => s.Cache.GetOrCreateAsync("a " + name, _ => ValueTask.FromResult($"run {++runs}"), cancellationToken: token));
                await s.Written("a " + name);
            }
        },
        ["a key the cache will not take"] = async s =>
        {
            foreach (var key in new[] { "", " ", new string('k', 41) })
            foreach (var (name, token) in s.Tokens)
            {
                var runs = 0;
                await s.SayOutcome($"{key.Length} characters, {name}", () => s.Cache.GetOrCreateAsync(key, ct => ValueTask.FromResult($"run {++runs}, its token can be cancelled: {ct.CanBeCanceled}"), cancellationToken: token));
                await s.SayOutcome("a throw later", () => s.Cache.GetOrCreateAsync<string>(key, async _ => { runs++; await Task.Yield(); throw new FormatException(); }, cancellationToken: token));
                await s.SayOutcome("a throw at once", () => s.Cache.GetOrCreateAsync<string>(key, _ => { runs++; throw new FormatException(); }, cancellationToken: token));
                await s.SayOutcome("no fetch wanted", () => s.Cache.GetOrCreateAsync(key, _ => ValueTask.FromResult($"run {++runs}"), new HybridCacheEntryOptions { Flags = HybridCacheEntryFlags.DisableUnderlyingData }, cancellationToken: token));
                s.Say($"runs {runs}");
            }
        },
        ["options of the call's own"] = async s =>
        {
            foreach (var (name, token) in s.Tokens)
            {
                var runs = 0;
                await s.SayOutcome("a lookup alone", () => s.Cache.GetOrCreateAsync("a " + name, _ => ValueTask.FromResult($"run {++runs}"), new HybridCacheEntryOptions { Flags = HybridCacheEntryFlags.DisableUnderlyingData }, cancellationToken: token));
                await s.SayOutcome("two minutes", () => s.Cache.GetOrCreateAsync("b " + name, _ => ValueTask.FromResult($"run {++runs}"), new HybridCacheEntryOptions { Expiration = TimeSpan.FromMinutes(2) }, cancellationToken: token));
                await s.Written("b " + name);
                foreach (var time in new[] { "first", "second" })
                    await s.SayOutcome($"never kept, the {time} time", () => s.Cache.GetOrCreateAsync("c " + name, _ => ValueTask.FromResult($"run {++runs}"), new HybridCacheEntryOptions { Flags = HybridCacheEntryFlags.DisableLocalCache | HybridCacheEntryFlags.DisableDistributedCache }, cancellationToken: token));
            }
        },
        ["set, removed, and removed by tag"] = async s =>
        {
            foreach (var (name, token) in s.Tokens)
            {
                var runs = 0;
                var key = "a " + name;
                ValueTask<string> Get() => s.Cache.GetOrCreateAsync(key, _ => ValueTask.FromResult($"run {++runs}"), tags: ["t " + name], cancellationToken: token);
                await s.Cache.SetAsync(key, "set", tags: ["t " + name], cancellationToken: token);
                await s.Written(key);
                await s.SayOutcome("after a set", Get);
                await s.Cache.RemoveAsync(key, token);
                await s.SayOutcome("after a remove", Get);
                await s.Written(key);
                await s.Cache.RemoveAsync([key, "another"], token);
                await s.SayOutcome("after a remove of several", Get);
                await s.Written(key);
                await s.Cache.RemoveByTagAsync("t " + name, token);
                await Task.Delay(5); // the tag's time and the entry's are told apart by the clock
                await s.SayOutcome("after a remove by tag", Get);
                await s.Written(key);
                await s.Cache.RemoveByTagAsync(["t " + name, "another"], token);
                await Task.Delay(5);
                await s.SayOutcome("after a remove by several tags", Get);
                await s.Written(key);
            }
        },
        ["ten callers at once, some in a scenario and some not"] = async s =>
        {
            foreach (var (name, token) in s.Tokens)
            {
                var runs = 0;
                var open = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                // Each joins the fetch, or begins it, before its call returns.
                var ten = Enumerable.Range(0, 10).Select(i =>
                {
                    using var scope = i % 2 == 0 ? TestIdentityScope.Begin("Test " + i, "id-" + i) : null;
                    return Subject.Outcome(() => s.Cache.GetOrCreateAsync("a " + name, async _ =>
                    {
                        Interlocked.Increment(ref runs);
                        await open.Task;
                        return 5;
                    }, cancellationToken: token));
                }).ToArray();
                open.SetResult();
                s.Say($"{string.Join(",", await Task.WhenAll(ten))}, runs {runs}");
                await s.Written("a " + name);
            }
        },
        ["one key asked for as two types"] = async s =>
        {
            foreach (var (name, token) in s.Tokens)
            {
                var open = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                var asNumber = Subject.Outcome(() => s.Cache.GetOrCreateAsync("a " + name, async _ => { await open.Task; return 1; }, cancellationToken: token));
                await s.SayOutcome("as text beside a number", () => s.Cache.GetOrCreateAsync("a " + name, _ => ValueTask.FromResult("text"), cancellationToken: token));
                open.SetResult();
                s.Say("as a number: " + await asNumber);
                await s.Written("a " + name);
            }
        },
        ["the caller who began the fetch leaves"] = async s =>
        {
            foreach (var staying in new[] { "another caller stays", "nobody stays" })
            {
                using var first = new CancellationTokenSource();
                using var second = new CancellationTokenSource();
                var runs = 0;
                var open = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                var running = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                var cancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                ValueTask<int> Get(CancellationToken token) => s.Cache.GetOrCreateAsync(staying, async ct =>
                {
                    Interlocked.Increment(ref runs);
                    running.SetResult();
                    try
                    {
                        await open.Task.WaitAsync(ct);
                    }
                    catch (OperationCanceledException)
                    {
                        cancelled.SetResult();
                        throw;
                    }

                    return 9;
                }, cancellationToken: token);

                var began = Subject.Outcome(() => Get(first.Token));
                var joined = Subject.Outcome(() => Get(second.Token));
                await running.Task.WaitAsync(TimeSpan.FromSeconds(10)); // callers who all leave before it runs are not the case here
                first.Cancel();
                s.Say($"{staying}. The first: {await began}");
                if (staying == "nobody stays")
                {
                    second.Cancel();
                    s.Say($"the second: {await joined}");
                    await cancelled.Task.WaitAsync(TimeSpan.FromSeconds(10));
                }

                s.Say($"the factory's token was {(cancelled.Task.IsCompleted ? "" : "not ")}cancelled");
                open.TrySetResult();
                if (staying == "another caller stays")
                {
                    s.Say($"the second: {await joined}");
                    await s.Written(staying);
                }

                await s.SayOutcome("the next caller", () => s.Cache.GetOrCreateAsync(staying, _ => ValueTask.FromResult(-1)));
                if (staying == "nobody stays")
                    await s.Written(staying);
                s.Say($"runs {runs}");
            }

            using var gone = new CancellationTokenSource();
            gone.Cancel();
            await s.SayOutcome("a caller already gone", () => s.Cache.GetOrCreateAsync("gone", _ => ValueTask.FromResult(1), cancellationToken: gone.Token));
        },
#if ENTRY_CONTEXT
        ["a factory given the entry's context"] = async s =>
        {
            foreach (var (name, token) in s.Tokens)
            {
                var runs = 0;
                ValueTask<string> Get(string key, Action<HybridCacheEntryContext> change) => s.Cache.GetOrCreateAsync(key + name, "state", (string state, HybridCacheEntryContext context, CancellationToken ct) =>
                {
                    change(context);
                    return ValueTask.FromResult($"{state}, run {++runs}, its token can be cancelled: {ct.CanBeCanceled}");
                }, new HybridCacheEntryOptions { Expiration = TimeSpan.FromMinutes(3) }, cancellationToken: token);

                foreach (var time in new[] { "a miss", "a hit" })
                {
                    await s.SayOutcome($"{time}, two minutes", () => Get("a ", c => c.Expiration = TimeSpan.FromMinutes(2)));
                    if (time == "a miss")
                        await s.Written("a " + name);
                    await s.SayOutcome($"{time}, not to be kept", () => Get("b ", c => c.Flags = HybridCacheEntryFlags.DisableLocalCacheWrite | HybridCacheEntryFlags.DisableDistributedCacheWrite));
                    await s.SayOutcome($"{time}, by a span", () => s.Cache.GetOrCreateAsync(("c " + name).AsSpan(), 3, (int state, HybridCacheEntryContext _, CancellationToken _) => ValueTask.FromResult(state + ++runs), cancellationToken: token));
                    if (time == "a miss")
                        await s.Written("c " + name);
                    await s.SayOutcome($"{time}, with no state", () => s.Cache.GetOrCreateAsync("d " + name, (HybridCacheEntryContext _, CancellationToken _) => ValueTask.FromResult(++runs), cancellationToken: token));
                    if (time == "a miss")
                        await s.Written("d " + name);
                }

                await s.SayOutcome("a key the cache will not take", () => s.Cache.GetOrCreateAsync("", 1, (int state, HybridCacheEntryContext _, CancellationToken _) => ValueTask.FromResult(state), cancellationToken: token));
                await s.SayOutcome("and a throw", () => s.Cache.GetOrCreateAsync<int, string>("", 1, (int _, HybridCacheEntryContext _, CancellationToken _) => throw new FormatException(), cancellationToken: token));
                await s.SayOutcome("no factory", () => s.Cache.GetOrCreateAsync("e " + name, 0, (Func<int, HybridCacheEntryContext, CancellationToken, ValueTask<string>>)null!, cancellationToken: token));
            }
        },
        ["both kinds of factory for one key, and the caller who began leaves"] = async s =>
        {
            var runs = 0;
            var open = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            using var first = new CancellationTokenSource();
            using var stays = new CancellationTokenSource();
            ValueTask<int> Newer(CancellationToken token) => s.Cache.GetOrCreateAsync("a", 0, async (int _, HybridCacheEntryContext _, CancellationToken _) =>
            {
                Interlocked.Increment(ref runs);
                await open.Task;
                return 7;
            }, cancellationToken: token);
            ValueTask<int> Older(CancellationToken token) => s.Cache.GetOrCreateAsync("a", 0, async (int _, CancellationToken _) =>
            {
                Interlocked.Increment(ref runs);
                await open.Task;
                return 8;
            }, cancellationToken: token);

            var began = Subject.Outcome(() => Newer(first.Token));
            var joined = Subject.Outcome(() => Newer(stays.Token));
            var beside = Subject.Outcome(() => Older(stays.Token));
            first.Cancel();
            s.Say("the first: " + await began);
            open.SetResult();
            s.Say($"the second: {await joined}, with the older kind: {await beside}");
            await s.Written("a");
            await s.SayOutcome("the next caller", () => Newer(stays.Token));
            s.Say($"runs {runs}");
        },
#endif
    };

    public static MatrixTheoryData<string, string> Cases => new(Scripts.Keys, Subject.KindsOfL2);

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task A_carried_cache_answers_as_the_bare_one_does(string script, string l2)
    {
        var bare = await Run(script, l2, carried: false);

        // A script that does not say the same twice of the same cache could prove nothing of another.
        Assert.Equal(bare, await Run(script, l2, carried: false));
        Assert.Equal(bare, await Run(script, l2, carried: true));
    }

    private static async Task<string[]> Run(string script, string l2, bool carried)
    {
        using var subject = new Subject(l2, carried);
        await Task.Run(() => Scripts[script](subject));
        return await subject.Everything();
    }

    public static TheoryData<string> KindsOfL2 => new(Subject.KindsOfL2);

    /// <summary>
    /// An entry can stay for as long as the host does, and must keep nothing of whoever asked for it: the flow a fetch is given
    /// holds its caller's whole context.
    /// </summary>
    [Theory]
    [MemberData(nameof(KindsOfL2))]
    public async Task Nothing_of_a_caller_outlives_its_fetch(string l2)
    {
        using var subject = new Subject(l2, carried: true);
        var callers = new ConcurrentBag<WeakReference>();
        await AskFromManyFlows(subject, callers);

        for (var i = 0; i < 20 && callers.Any(c => c.IsAlive); i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            await Task.Delay(20, TestContext.Current.CancellationToken);
        }

        var runs = 0;
        for (var i = 0; i < 40; i++)
            await subject.Cache.GetOrCreateAsync("entry " + i, _ => ValueTask.FromResult(++runs), cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal((120, 0, 0), (callers.Count, callers.Count(c => c.IsAlive), runs)); // every entry is still cached
    }

    // On its own, so that no local of the fact's holds a caller.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task AskFromManyFlows(Subject subject, ConcurrentBag<WeakReference> callers)
    {
        var callersOwn = new AsyncLocal<object?>();
        // Fetches, half of them told not to read the L2; then hits; then callers who join one fetch.
        foreach (var key in new Func<int, string>[] { i => "entry " + i, i => "entry " + i, _ => "joined" })
            await Task.WhenAll(Enumerable.Range(0, 40).Select(i => Task.Run(async () =>
            {
                callersOwn.Value = new object();
                callers.Add(new WeakReference(callersOwn.Value));
                var options = new HybridCacheEntryOptions { Flags = i % 2 == 0 ? HybridCacheEntryFlags.DisableDistributedCacheRead : HybridCacheEntryFlags.None };
                await subject.Cache.GetOrCreateAsync(key(i), async _ => { await Task.Yield(); return i; }, options, cancellationToken: subject.Tokens[1].Token);
            })));
    }

    /// <summary>
    /// For a key it will not take, the cache runs the factory there and then, on its caller's own flow. The next call that flow
    /// makes is its own again, and what the factory itself changed in it stays changed, as with the bare cache.
    /// </summary>
    [Theory]
    [InlineData("a factory that answers")]
    [InlineData("a factory that throws")]
#if ENTRY_CONTEXT
    [InlineData("a factory given the entry's context")]
#endif
    public async Task The_callers_own_flow_is_as_it_was_after_a_key_the_cache_refuses(string factory)
    {
        using var subject = new Subject("no L2", carried: true);
        var changed = new AsyncLocal<string?>();

        try
        {
            _ = factory switch
            {
                "a factory that throws" => subject.Cache.GetOrCreateAsync<int>("", _ => { changed.Value = "by the factory"; throw new FormatException(); }, cancellationToken: TestContext.Current.CancellationToken),
#if ENTRY_CONTEXT
                "a factory given the entry's context" => subject.Cache.GetOrCreateAsync("", 0, (int _, HybridCacheEntryContext _, CancellationToken _) => { changed.Value = "by the factory"; return ValueTask.FromResult(1); }, cancellationToken: TestContext.Current.CancellationToken),
#endif
                _ => subject.Cache.GetOrCreateAsync("", _ => { changed.Value = "by the factory"; return ValueTask.FromResult(1); }, cancellationToken: TestContext.Current.CancellationToken)
            };
        }
        catch (FormatException)
        {
        }

        // Nothing was awaited since, so this is that very flow.
        Assert.Null(CallersFlow.Current);
        Assert.Equal("by the factory", changed.Value);
        await Task.CompletedTask;
    }
}
