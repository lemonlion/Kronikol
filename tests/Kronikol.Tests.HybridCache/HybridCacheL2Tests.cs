using System.Buffers;
using System.Reflection;
using Kronikol.Tracking;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Kronikol.Tests.HybridCaching;

/// <summary>
/// Whose the read of the distributed cache is (#214), the L2. The cache reads it before it runs anything of the caller's, so the
/// read finds its caller by the key: the cache hands its L2 the very string it was called with.
/// </summary>
public sealed class HybridCacheL2Tests : IDisposable
{
    private readonly CancellationTokenSource _neverCancelled = new();

    public HybridCacheL2Tests() => RequestResponseLogger.CaptureBackground = true;

    public void Dispose()
    {
        RequestResponseLogger.CaptureBackground = false;
        _neverCancelled.Dispose();
    }

    public static MatrixTheoryData<bool, bool, bool> Reads => new([false, true], [false, true], [false, true]);

    [Theory]
    [MemberData(nameof(Reads))]
    public async Task The_read_of_the_L2_is_the_callers(bool buffers, bool isThere, bool cancellable)
    {
        var id = NewId();
        TrackedL2? l2 = null;
        TrackedL2 L2(IServiceProvider services) => l2 ??= TrackedL2.Create(services.GetRequiredService<IHttpContextAccessor>(), buffers);
        if (isThere)
        {
            // Another host with the same L2 has fetched it, so this one's cache finds it there and runs no factory.
            await using var before = await OrdersHost.Start(Setup.Propagation, L2);
            Suite.Run("another scenario");
            await before.Get(id, cancellable: true);
            await l2!.Recorded("Set", id);
        }

        await using var host = await OrdersHost.Start(Setup.Propagation, L2);
        var already = Reads(id).Length;
        Suite.Run(id);

        await host.Get(id, cancellable);

        Assert.Equal([$"/{id} {id} by RequestHeader"], Reads(id).Skip(already).Select(Calls.Said));
        Assert.Equal(isThere ? 0 : 1, Calls.Requests(id).Count(l => l.ServiceName == "Orders DB" && l.TestId == id));

        static RequestResponseLog[] Reads(string key) => Calls.Requests(key).Where(l => l is { ServiceName: "Redis", Method.Value: "Get" }).ToArray();
    }

    /// <summary>
    /// Both scenarios ask with one string, as an application that keeps its keys in constants does. The fetch is the first one's,
    /// so the read is.
    /// </summary>
    [Fact]
    public async Task A_key_two_scenarios_ask_for_is_read_as_the_first_ones()
    {
        await using var host = await OrdersHost.Start(Setup.Propagation, TrackedL2.Behind);

        for (var i = 0; i < 50; i++)
        {
            var (key, first, second) = (NewId(), NewId(), NewId());
            var both = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            host.Orders.BeforeItsCalls = () => both.Task;
            // Each joins the fetch, or begins it, before its call returns.
            var asked = new[] { first, second }.Select(id =>
            {
                using (TestIdentityScope.Begin(Suite.NameOf(id), id))
                    return host.Orders.Get(key, _neverCancelled.Token);
            }).ToArray();
            both.SetResult();
            await Task.WhenAll(asked);

            Assert.Equal([first], Calls.Requests(key).Select(l => l.TestId).Distinct());
        }
    }

    /// <summary>A call can forbid the fetch, and then the cache has no use for the factory it was given.</summary>
    [Fact]
    public async Task A_lookup_that_may_not_fetch_reads_as_its_callers()
    {
        var cache = CacheOver(TrackedL2.Create(new HttpContextAccessor(), buffers: false));
        var lookup = new HybridCacheEntryOptions { Flags = HybridCacheEntryFlags.DisableUnderlyingData };
        var ids = Enumerable.Range(0, 100).Select(_ => NewId()).ToArray();

        await Waiting.WhileCollecting(() => Task.WhenAll(ids.Select(id => Task.Run(async () =>
        {
            using (TestIdentityScope.Begin(Suite.NameOf(id), id))
                await cache.GetOrCreateAsync(id, _ => ValueTask.FromResult(1), lookup, cancellationToken: _neverCancelled.Token);
        }))));

        Assert.All(ids, id => Assert.Equal([$"/{id} {id} by Scope"], Calls.Requests(id).Select(Calls.Said)));
    }

#if KEYED_CACHES
    /// <summary>A cache can name the L2 it wants by its key, and an application can have several caches.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_keyed_L2_is_read_as_the_callers(bool keyedCache)
    {
        var services = new ServiceCollection();
        services.AddSingleton<IHttpContextAccessor, HttpContextAccessor>();
        services.AddKeyedSingleton<IDistributedCache>("the orders'", (provider, _) => TrackedL2.Create(provider.GetRequiredService<IHttpContextAccessor>(), buffers: false));
        services.AddSingleton<IDistributedCache>(_ => throw new InvalidOperationException("not this one"));
        if (keyedCache)
            services.AddKeyedHybridCache("orders", o => o.DistributedCacheServiceKey = "the orders'");
        else
            services.AddHybridCache(o => o.DistributedCacheServiceKey = "the orders'");
        OrdersHost.SetUp(services, Setup.Propagation);
        await using var provider = services.BuildServiceProvider();
        var cache = keyedCache ? provider.GetRequiredKeyedService<HybridCache>("orders") : provider.GetRequiredService<HybridCache>();
        var id = NewId();

        using (TestIdentityScope.Begin(Suite.NameOf(id), id))
            await cache.GetOrCreateAsync(id, _ => ValueTask.FromResult(1), cancellationToken: _neverCancelled.Token);

        Assert.Equal([$"/{id} {id} by Scope"], Calls.Requests(id).Where(l => l.Method.Value is "Get").Select(Calls.Said));
    }
#endif

#if ENTRY_CONTEXT
    /// <summary>
    /// The overloads from 11.0 go through code made at run time, which has to ask by a key of the call's own as well.
    /// </summary>
    [Fact]
    public async Task The_read_before_a_factory_given_the_entrys_context_is_the_callers()
    {
        var cache = CacheOver(TrackedL2.Create(new HttpContextAccessor(), buffers: false));
        var id = NewId();

        using (TestIdentityScope.Begin(Suite.NameOf(id), id))
            await cache.GetOrCreateAsync(id, 1, (int state, HybridCacheEntryContext _, CancellationToken _) => ValueTask.FromResult(state), cancellationToken: _neverCancelled.Token);

        Assert.Equal([$"/{id} {id} by Scope"], Calls.Requests(id).Where(l => l.Method.Value is "Get").Select(Calls.Said));
    }
#endif

    /// <summary>
    /// The cache reads its L2 straight from the method that fetches. One to come can do it in an async method of its own, and what
    /// is set in the flow there is undone when that returns: the factory has to give the fetch its caller's flow all the same.
    /// </summary>
    [Fact]
    public async Task What_the_factory_calls_does_not_depend_on_how_the_L2_is_read()
    {
        var fetches = new FetchesByKey();
        var l2 = TrackedL2.Create(new HttpContextAccessor(), buffers: false);
        var cache = new CarryingHybridCache(new CacheToCome(CarryingDistributedCache.Around(l2, fetches)), accessor: null, fetches);
        var id = NewId();

        string? whose;
        using (TestIdentityScope.Begin(Suite.NameOf(id), id))
            whose = await cache.GetOrCreateAsync(id, _ => ValueTask.FromResult(TestIdentityScope.Current?.Id), cancellationToken: _neverCancelled.Token);

        Assert.Equal([$"/{id} {id} by Scope"], Calls.Requests(id).Select(Calls.Said)); // the read
        Assert.Equal(id, whose);
    }

    /// <summary>A cache that cuts its caller's flow, as the default one does, and reads its L2 in an async method of its own.</summary>
    private sealed class CacheToCome(IDistributedCache l2) : HybridCache
    {
        public override ValueTask<T> GetOrCreateAsync<TState, T>(string key, TState state, Func<TState, CancellationToken, ValueTask<T>> factory, HybridCacheEntryOptions? options = null, IEnumerable<string>? tags = null, CancellationToken cancellationToken = default)
        {
            var answer = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
            ThreadPool.UnsafeQueueUserWorkItem(async _ =>
            {
                try
                {
                    await Read();
                    answer.SetResult(await factory(state, cancellationToken));
                }
                catch (Exception e)
                {
                    answer.SetException(e);
                }
            }, null);
            return new ValueTask<T>(answer.Task);

            async Task Read() => await l2.GetAsync(key, cancellationToken);
        }

        public override ValueTask SetAsync<T>(string key, T value, HybridCacheEntryOptions? options = null, IEnumerable<string>? tags = null, CancellationToken cancellationToken = default) => default;
        public override ValueTask RemoveAsync(string key, CancellationToken cancellationToken = default) => default;
        public override ValueTask RemoveByTagAsync(string tag, CancellationToken cancellationToken = default) => default;
    }

    /// <summary>
    /// The cache leaves an in-memory L2 out, as it is its own first level over again, and knows it by its exact type.
    /// </summary>
    [Fact]
    public async Task An_in_memory_L2_is_still_left_out()
    {
        var l2 = new MemoryDistributedCache(Options.Create(new MemoryDistributedCacheOptions()));

        await CacheOver(l2).GetOrCreateAsync("a", _ => ValueTask.FromResult(1), cancellationToken: TestContext.Current.CancellationToken);
        await Task.Delay(100, TestContext.Current.CancellationToken); // it would be written after the answer

        Assert.Null(l2.Get("a"));
    }

    [Fact]
    public void The_application_still_resolves_the_IDistributedCache_it_registered()
    {
        var registered = TrackedL2.Create(new HttpContextAccessor(), buffers: false);
        var services = new ServiceCollection();
        services.AddHybridCache();
        services.AddSingleton<IDistributedCache>(registered);
        IDistributedCache? given = null;
        services.AddKeyedSingleton<HybridCache>("the application's own", (provider, _) =>
        {
            given = provider.GetRequiredService<IDistributedCache>();
            return provider.GetRequiredService<HybridCache>();
        });
        OrdersHost.SetUp(services, Setup.Propagation);
        var provider = services.BuildServiceProvider();

        provider.GetRequiredKeyedService<HybridCache>("the application's own");

        Assert.Same(registered, provider.GetRequiredService<IDistributedCache>());
        Assert.Same(registered, given); // and a factory of its own is handed the services it was written for
    }

    /// <summary>
    /// Before the key, the cache asks its L2 when each of the entry's tags was last invalidated, once a tag. Nothing of Kronikol's
    /// runs before that, and all it is told is the tag.
    /// </summary>
    [Fact]
    public async Task The_first_read_of_a_tag_stays_nobodys()
    {
        var l2 = TrackedL2.Create(new HttpContextAccessor(), buffers: false);
        var cache = CacheOver(l2);
        var (id, tag) = (NewId(), "tag-" + Guid.NewGuid().ToString("N"));

        using (TestIdentityScope.Begin(Suite.NameOf(id), id))
        {
            await cache.GetOrCreateAsync(id, _ => ValueTask.FromResult(1), tags: [tag], cancellationToken: _neverCancelled.Token);
            await cache.GetOrCreateAsync(id + "-2", _ => ValueTask.FromResult(1), tags: [tag], cancellationToken: _neverCancelled.Token);
        }

        await l2.Recorded("Get", "__MSFT_HCT__" + tag); // which the cache does not wait for
        Assert.Equal([$"{TestIdentityScope.UnknownTestId} by None"], Calls.Requests(tag).Select(l => $"{l.TestId} by {l.AttributionSource}"));
        Assert.Equal([id], Calls.Requests(id).Where(l => l.Method.Value is "Get").Select(l => l.TestId).Distinct());
    }

    /// <summary>
    /// The cache tests its L2 for what it can do, and the wrapper has to have each of those. This fails on the first cache that
    /// tests for more.
    /// </summary>
    [Fact]
    public void The_cache_asks_its_L2_for_nothing_the_wrapper_does_not_have()
    {
        var services = new ServiceCollection();
        services.AddHybridCache();
        var features = services.BuildServiceProvider().GetRequiredService<HybridCache>().GetType().GetNestedType("CacheFeatures", BindingFlags.NonPublic);

        Assert.Equal(["None", "BackendCache", "BackendBuffers"], Enum.GetNames(features!));
    }

    /// <summary>The caches of today ask in two ways, by type and by key. One to come can ask in any.</summary>
    [Fact]
    public void However_a_cache_asks_for_its_L2_it_is_given_the_wrapper()
    {
        var services = new ServiceCollection();
        services.AddSingleton(TrackedL2.Create(new HttpContextAccessor(), buffers: false) as IDistributedCache);
        services.AddKeyedSingleton<IDistributedCache>("a key", (_, _) => TrackedL2.Create(new HttpContextAccessor(), buffers: true));
        services.AddSingleton("another service");
        services.AddKeyedSingleton("a key", "another service by its key");
        var its = new CachesServices(services.BuildServiceProvider());

        Assert.All(
            [
                its.GetService<IDistributedCache>(), its.GetRequiredService<IDistributedCache>(),
                its.GetKeyedService<IDistributedCache>("a key"), its.GetRequiredKeyedService<IDistributedCache>("a key"),
                its.GetService<IServiceProvider>()!.GetService<IDistributedCache>(), its.GetRequiredService<IServiceProvider>().GetService<IDistributedCache>()
            ],
            l2 => Assert.IsAssignableFrom<CarryingDistributedCache>(l2));
        Assert.Equal(["another service", "another service by its key"], [its.GetRequiredService<string>(), its.GetRequiredKeyedService<string>("a key")]);
        Assert.Null(its.GetService<Uri>());
        Assert.Null(its.GetKeyedService<IDistributedCache>("no such key"));
    }

    /// <summary>
    /// Each call on the wrapper is the same call on the L2, with the same arguments and answer. The cache makes only some of them,
    /// today.
    /// </summary>
    [Theory]
    [InlineData(typeof(IDistributedCache))]
    [InlineData(typeof(IBufferDistributedCache))]
    public void Every_call_on_the_wrapper_goes_on_to_the_L2(Type kind)
    {
        var l2 = (IDistributedCache)DispatchProxy.Create(kind, typeof(Answering));
        var wrapper = CarryingDistributedCache.Around(l2, new FetchesByKey());

        Assert.Equal(kind == typeof(IBufferDistributedCache), wrapper is IBufferDistributedCache);
        foreach (var member in kind.GetInterfaces().Append(kind).SelectMany(i => i.GetMethods()))
        {
            var arguments = member.GetParameters().Select(p => Any(p.ParameterType)).ToArray();

            var answer = member.Invoke(wrapper, arguments);

            var (called, with, answered) = ((Answering)l2).Last;
            Assert.Equal((member.ToString(), answered), (called!.ToString(), answer));
            Assert.Equal(arguments, with);
        }

        static object Any(Type type) =>
            type == typeof(string) ? "a key"
            : type == typeof(byte[]) ? new byte[] { 1 }
            : type == typeof(DistributedCacheEntryOptions) ? new DistributedCacheEntryOptions()
            : type == typeof(CancellationToken) ? new CancellationTokenSource().Token
            : type == typeof(IBufferWriter<byte>) ? new ArrayBufferWriter<byte>()
            : type == typeof(ReadOnlySequence<byte>) ? new ReadOnlySequence<byte>(new byte[] { 2 })
            : throw new NotSupportedException($"a distributed cache is now given a {type}");
    }

    /// <summary>Answers each call with something no other call is answered with, and keeps the last.</summary>
    public class Answering : DispatchProxy
    {
        public (MethodInfo? Member, object?[]? Arguments, object? Answer) Last { get; private set; }

        protected override object? Invoke(MethodInfo? member, object?[]? arguments)
        {
            var bytes = Guid.NewGuid().ToByteArray();
            object? answer = member!.ReturnType switch
            {
                var t when t == typeof(void) => null,
                var t when t == typeof(bool) => true,
                var t when t == typeof(byte[]) => bytes,
                var t when t == typeof(Task) => Task.FromResult(bytes),
                var t when t == typeof(Task<byte[]>) => Task.FromResult<byte[]?>(bytes),
                var t when t == typeof(ValueTask) => new ValueTask(Task.FromResult(bytes)),
                var t when t == typeof(ValueTask<bool>) => new ValueTask<bool>(Task.FromResult(true)),
                var t => throw new NotSupportedException($"a distributed cache now answers with a {t}")
            };
            Last = (member, arguments, answer);
            return answer;
        }
    }

    /// <summary>The default cache of an application whose <c>IDistributedCache</c> this is, carried.</summary>
    private static HybridCache CacheOver(IDistributedCache l2)
    {
        var services = new ServiceCollection();
        services.AddHybridCache();
        services.AddSingleton(l2);
        OrdersHost.SetUp(services, Setup.Propagation);
        return services.BuildServiceProvider().GetRequiredService<HybridCache>();
    }

    private static string NewId() => "scenario-" + Guid.NewGuid().ToString("N");
}
