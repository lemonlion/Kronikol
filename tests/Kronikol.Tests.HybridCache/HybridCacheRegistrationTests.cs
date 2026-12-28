using System.Reflection;
using Kronikol.Reports;
using Kronikol.Tracking;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Kronikol.Tests.HybridCaching;

/// <summary>
/// Which registered caches are carried (#214): Microsoft's default one, as that alone cuts its caller's flow, however it was
/// registered and once. Every other is left as the suite registered it.
/// </summary>
public sealed class HybridCacheRegistrationTests
{
    public static TheoryData<Setup> SetupCalls => [Setup.Propagation, Setup.TrackDependencies];

    [Theory]
    [MemberData(nameof(SetupCalls))]
    public void A_suites_own_HybridCache_is_left_as_registered(Setup setup)
    {
        var services = new ServiceCollection();
        var instance = new SuitesOwnCache();
        services.AddSingleton<HybridCache>(instance);
        services.AddKeyedSingleton<HybridCache>("instance", instance);
        services.AddKeyedSingleton<HybridCache>("factory", (_, _) => instance);
        services.AddKeyedSingleton<HybridCache, SuitesOwnCache>("type");
        services.AddKeyedSingleton<HybridCache>("nothing", (_, _) => null!); // a cache that is switched off
        var registered = services.ToArray();

        OrdersHost.SetUp(services, setup);

        // The instance is the suite's to dispose of, and stays so only as an instance: a container disposes of what a factory gave it.
        Assert.Same(registered[0], services.First(d => d is { ServiceType: { } type, IsKeyedService: false } && type == typeof(HybridCache)));
        Assert.Contains(registered[1], services);
        Assert.Contains(registered[3], services);
        using var provider = services.BuildServiceProvider();
        Assert.Same(instance, provider.GetRequiredService<HybridCache>());
        Assert.Same(instance, provider.GetRequiredKeyedService<HybridCache>("instance"));
        Assert.Same(instance, provider.GetRequiredKeyedService<HybridCache>("factory"));
        Assert.IsType<SuitesOwnCache>(provider.GetRequiredKeyedService<HybridCache>("type"));
        Assert.Null(provider.GetKeyedService<HybridCache>("nothing"));
    }

    [Fact]
    public void A_cache_is_carried_once_however_often_the_setup_runs()
    {
        var services = new ServiceCollection();
        services.AddHybridCache();

        for (var i = 0; i < 2; i++)
        {
            OrdersHost.SetUp(services, Setup.Propagation);
            OrdersHost.SetUp(services, Setup.TrackDependencies);
        }

        AssertCarriesTheDefault(services.BuildServiceProvider().GetRequiredService<HybridCache>());
    }

    [Theory]
    [MemberData(nameof(SetupCalls))]
    public void A_default_cache_is_carried_however_it_was_registered(Setup setup)
    {
        var elsewhere = new ServiceCollection();
        elsewhere.AddHybridCache();
        var made = elsewhere.BuildServiceProvider().GetRequiredService<HybridCache>();
        var services = new ServiceCollection();
        services.AddHybridCache();
        services.AddKeyedSingleton("instance", made);
        services.AddKeyedSingleton<HybridCache>("factory", (_, _) => made);
        services.AddKeyedSingleton(typeof(HybridCache), "type", made.GetType()); // as Scrutor 5 leaves the one it decorates

        OrdersHost.SetUp(services, setup);

        var provider = services.BuildServiceProvider();
        AssertCarriesTheDefault(provider.GetRequiredService<HybridCache>());
        foreach (var key in new[] { "instance", "factory", "type" })
            AssertCarriesTheDefault(provider.GetRequiredKeyedService<HybridCache>(key));
    }

#if KEYED_CACHES
    [Theory]
    [MemberData(nameof(SetupCalls))]
    public async Task A_keyed_cache_is_carried(Setup setup)
    {
        var services = new ServiceCollection();
        services.AddKeyedHybridCache("one");
        services.AddKeyedHybridCache("another");
        OrdersHost.SetUp(services, setup);
        var provider = services.BuildServiceProvider();
        Suite.Run("a test");

        foreach (var key in new[] { "one", "another" })
            Assert.Equal("a test", await provider.GetRequiredKeyedService<HybridCache>(key).GetOrCreateAsync("a", _ => ValueTask.FromResult(WhoseCall()), cancellationToken: TestContext.Current.CancellationToken));
        Assert.NotSame(provider.GetRequiredKeyedService<HybridCache>("one"), provider.GetRequiredKeyedService<HybridCache>("another"));
    }
#endif

    [Theory]
    [InlineData(ServiceLifetime.Singleton)]
    [InlineData(ServiceLifetime.Scoped)]
    [InlineData(ServiceLifetime.Transient)]
    public async Task The_lifetime_and_the_options_stay_the_applications(ServiceLifetime lifetime)
    {
        var services = new ServiceCollection();
        services.AddHybridCache(o => o.MaximumKeyLength = 3);
        var default_ = services.Single(d => d.ServiceType == typeof(HybridCache));
        services.Remove(default_);
        services.Add(new ServiceDescriptor(typeof(HybridCache), default_.ImplementationType!, lifetime));

        OrdersHost.SetUp(services, Setup.Propagation);

        Assert.Equal(lifetime, Assert.Single(services, d => d.ServiceType == typeof(HybridCache)).Lifetime);
        await using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
        await using var scope = provider.CreateAsyncScope();
        var cache = scope.ServiceProvider.GetRequiredService<HybridCache>();
        AssertCarriesTheDefault(cache);
        var runs = 0;
        foreach (var key in new[] { "abc", "abcd" }) // the second is a character past the limit, so it is never kept
        foreach (var _ in new[] { 1, 2 })
            await cache.GetOrCreateAsync(key, _ => ValueTask.FromResult(++runs), cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(3, runs);
    }

    /// <summary>
    /// The cache joins calls for one key by the type of their state, and throws when it differs. A suite can give a host the
    /// default cache as an instance and use it itself too, so a carried call has to look, to the cache, like any other.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_caller_of_the_cache_itself_joins_one_of_the_carried_cache(bool carriedFirst)
    {
        var elsewhere = new ServiceCollection();
        elsewhere.AddHybridCache();
        var itself = elsewhere.BuildServiceProvider().GetRequiredService<HybridCache>();
        var services = new ServiceCollection();
        services.AddSingleton(itself);
        OrdersHost.SetUp(services, Setup.Propagation);
        var carried = services.BuildServiceProvider().GetRequiredService<HybridCache>();
        AssertCarriesTheDefault(carried);
        var open = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var runs = 0;
        ValueTask<int> Get(HybridCache cache) => cache.GetOrCreateAsync("a", async _ =>
        {
            await open.Task;
            return Interlocked.Increment(ref runs);
        }, cancellationToken: TestContext.Current.CancellationToken);

        var first = Get(carriedFirst ? carried : itself);
        var second = Get(carriedFirst ? itself : carried);
        open.SetResult();

        Assert.Equal((1, 1), (await first, await second));
    }

    /// <summary>
    /// The cache is built by hand where it was registered by its type. A container is not obliged to say what it can resolve,
    /// and <c>ActivatorUtilities</c> then refuses a type with two constructors that take as many arguments, as this one has.
    /// </summary>
    [Fact]
    public void A_container_that_does_not_say_what_it_can_resolve_still_gives_the_cache()
    {
        var services = new ServiceCollection();
        services.AddHybridCache();
        OrdersHost.SetUp(services, Setup.Propagation);
        var registration = services.Single(d => d.ServiceType == typeof(HybridCache));

        AssertCarriesTheDefault(registration.ImplementationFactory!(new ReticentProvider(services.BuildServiceProvider())));
    }

    /// <summary>An application that sets its cache up wrongly is told so by the exception it was told by before.</summary>
    [Fact]
    public void A_cache_that_cannot_be_constructed_fails_as_it_did()
    {
        Assert.Throws<OverflowException>(() => Resolve(carried: false));
        Assert.Throws<OverflowException>(() => Resolve(carried: true));

        static HybridCache Resolve(bool carried)
        {
            var services = new ServiceCollection();
            services.AddHybridCache(o => o.MaximumPayloadBytes = long.MaxValue);
            if (carried)
                OrdersHost.SetUp(services, Setup.Propagation);
            return services.BuildServiceProvider().GetRequiredService<HybridCache>();
        }
    }

    /// <summary>
    /// A cache can be newer than Kronikol. The base class's own route for a member a subclass does not override is not the
    /// default cache's: from 11.0 one of them writes the value itself, after the fetch, so the value is not kept when the first
    /// caller leaves. This fails on the first cache that brings a member the carrier cannot pass on.
    /// </summary>
    [Fact]
    public void Every_member_a_subclass_can_override_goes_on_to_the_cache()
    {
        var services = new ServiceCollection();
        services.AddHybridCache();
        OrdersHost.SetUp(services, Setup.Propagation);
        var carrier = services.BuildServiceProvider().GetRequiredService<HybridCache>().GetType();

        var basesOwn = carrier.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .Where(m => m is { IsVirtual: true, IsFinal: false } && m.DeclaringType == typeof(HybridCache)).ToArray();

        // A key given as a span goes on, by the base class, to the overload that takes it as a string.
        Assert.All(basesOwn, m => Assert.Equal(typeof(ReadOnlySpan<char>), m.GetParameters().FirstOrDefault()?.ParameterType));
#if ENTRY_CONTEXT
        Assert.NotEqual(typeof(CarryingHybridCache), carrier); // the newest cache does have members this build does not know
#else
        Assert.Equal(typeof(CarryingHybridCache), carrier);
#endif
    }

    /// <summary>
    /// The container disposes of what a factory gave it, which is the carrier. Nothing is lost by that while the cache has
    /// nothing to dispose of, and this fails on the first that does.
    /// </summary>
    [Fact]
    public void The_cache_has_nothing_to_dispose_of()
    {
        var services = new ServiceCollection();
        services.AddHybridCache();
        var cache = services.BuildServiceProvider().GetRequiredService<HybridCache>();

        Assert.False(cache is IDisposable or IAsyncDisposable, "the carrier has to pass the cache's disposal on");
    }

    [Fact]
    public void A_cache_whose_new_members_cannot_be_passed_on_is_left_as_registered()
    {
        ProcessDiagnostics.Remove(HybridCacheCarrier.NotCarriedKey);
        var services = new ServiceCollection();
        services.AddHybridCache();
        var cache = services.BuildServiceProvider().GetRequiredService<HybridCache>();

        // No code can be made at run time, as under Native AOT.
        var given = HybridCacheCarrier.Carry(cache, accessor: null, fetches: null, HybridCacheCarrier.FindCarrier(canMakeCode: false));

        try
        {
#if ENTRY_CONTEXT
            Assert.Same(cache, given);
            var said = Assert.Single(ProcessDiagnostics.Entries, e => e.Message.Contains("HybridCache", StringComparison.Ordinal));
            Assert.Equal(DiagnosticKind.CaptureDegraded, said.Kind);
#else
            AssertCarriesTheDefault(given); // it has none, so no code has to be made
            Assert.DoesNotContain(ProcessDiagnostics.Entries, e => e.Message.Contains("HybridCache", StringComparison.Ordinal));
#endif
        }
        finally
        {
            ProcessDiagnostics.Remove(HybridCacheCarrier.NotCarriedKey);
        }
    }

    /// <summary>
    /// Whatever a HybridCache to come brings that the carrier cannot express, the application's cache still works: it is left as
    /// registered, not failed on.
    /// </summary>
    [Theory]
    [InlineData(nameof(MembersToCome.FetchAsync))] // a factory with a number of arguments no factory has had
    [InlineData(nameof(MembersToCome.TouchAsync))] // a member the runtime will not have overridden, as it is no HybridCache's
    public void A_member_that_cannot_be_expressed_leaves_the_cache_alone(string member) =>
        Assert.Null(HybridCacheCarrier.FindCarrier(canMakeCode: true, [typeof(MembersToCome).GetMethod(member)!]));

    public abstract class MembersToCome : HybridCache
    {
        public virtual ValueTask<T> FetchAsync<T>(string key, Func<CancellationToken, ValueTask<T>> factory) => default;
        public virtual ValueTask TouchAsync(string key) => default;
    }

    private static void AssertCarriesTheDefault(object cache) =>
        Assert.Equal("Microsoft.Extensions.Caching.Hybrid.Internal.DefaultHybridCache", Assert.IsAssignableFrom<CarryingHybridCache>(cache).Inner.GetType().FullName);

    private static string WhoseCall() => TestInfoResolver.ResolveWithSource(null, Suite.CurrentTest)?.Id ?? "nobody's";

    /// <summary>What a mock or a fake is to the setup call: a HybridCache that is not Microsoft's.</summary>
    private sealed class SuitesOwnCache : HybridCache
    {
        public override ValueTask<T> GetOrCreateAsync<TState, T>(string key, TState state, Func<TState, CancellationToken, ValueTask<T>> factory, HybridCacheEntryOptions? options = null, IEnumerable<string>? tags = null, CancellationToken cancellationToken = default) => default;
        public override ValueTask SetAsync<T>(string key, T value, HybridCacheEntryOptions? options = null, IEnumerable<string>? tags = null, CancellationToken cancellationToken = default) => default;
        public override ValueTask RemoveAsync(string key, CancellationToken cancellationToken = default) => default;
        public override ValueTask RemoveByTagAsync(string tag, CancellationToken cancellationToken = default) => default;
    }

    private sealed class ReticentProvider(IServiceProvider inner) : IServiceProvider
    {
        public object? GetService(Type serviceType) =>
            serviceType == typeof(IServiceProviderIsService) || serviceType == typeof(IServiceProviderIsKeyedService) ? null : inner.GetService(serviceType);
    }
}
