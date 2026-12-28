using System.Reflection;
using System.Runtime.CompilerServices;
using Kronikol.Reports;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;

namespace Kronikol.Tracking;

/// <summary>
/// Puts <see cref="CarryingHybridCache"/> around each registered cache that runs a fetch on a flow of its own, so that what the
/// fetch calls is recorded as its caller's (#214, plans/HYBRIDCACHE_IDENTITY_PLAN.md).
/// </summary>
/// <remarks>
/// That is Microsoft's default one: for a token that can be cancelled it runs the whole fetch on a work item without the
/// caller's execution context, so that one caller's cancellation cannot stop what others wait for. Any other cache, a mock's or
/// another library's, stays as the suite registered it.
/// </remarks>
internal static class HybridCacheCarrier
{
    // The type is internal, so it is known by its name. Under another name it would be left as registered.
    private const string DefaultCache = "Microsoft.Extensions.Caching.Hybrid.Internal.DefaultHybridCache";

    /// <summary>The key of the diagnostic for a cache that could not be carried; tests remove it.</summary>
    internal const string NotCarriedKey = "hybrid-cache-not-carried";

    private static readonly Lazy<Func<HybridCache, IHttpContextAccessor?, FetchesByKey?, HybridCache>?> Carrier =
        new(() => FindCarrier(RuntimeFeature.IsDynamicCodeSupported));

    /// <summary>Carries every default cache registered so far, keyed or not. Running it again changes nothing.</summary>
    public static void CarryThroughRegisteredCaches(IServiceCollection services)
    {
        for (var i = 0; i < services.Count; i++)
        {
            var descriptor = services[i];
            if (descriptor.ServiceType != typeof(HybridCache) || !CanGiveTheDefault(descriptor))
                continue;

            var registration = new Registration(descriptor);
            services[i] = descriptor.IsKeyedService
                ? new ServiceDescriptor(typeof(HybridCache), descriptor.ServiceKey, registration.CreateKeyed, descriptor.Lifetime)
                : new ServiceDescriptor(typeof(HybridCache), registration.Create, descriptor.Lifetime);
        }
    }

    // What a factory gives is known when it gives it. An instance of another cache has to stay an instance: a container disposes
    // of what a factory gave it, and this one is the suite's.
    private static bool CanGiveTheDefault(ServiceDescriptor descriptor)
    {
        var (factory, instance, type) = descriptor.IsKeyedService
            ? ((Delegate?)descriptor.KeyedImplementationFactory, descriptor.KeyedImplementationInstance, descriptor.KeyedImplementationType)
            : (descriptor.ImplementationFactory, descriptor.ImplementationInstance, descriptor.ImplementationType);
        return factory is not null ? factory.Target is not Registration : IsTheDefault(type ?? instance!.GetType());
    }

    private static bool IsTheDefault(Type cache) => cache.FullName == DefaultCache;

    /// <summary>The original registration, resolved as it would have been, and carried when it gives the default cache.</summary>
    /// <remarks>
    /// Where it is known beforehand that it will, by its type or by what its factory says it returns, the cache is constructed with
    /// its distributed cache wrapped (<see cref="CachesServices"/>). A factory of the application's own is handed the services it
    /// was written for.
    /// </remarks>
    private sealed class Registration(ServiceDescriptor original)
    {
        public object Create(IServiceProvider services)
        {
            var its = new CachesServices(services);
            return Carried(services, its, original.ImplementationFactory is { } factory
                ? factory(IsTheDefault(factory.Method.ReturnType) ? its : services)
                : original.ImplementationInstance ?? Construct(original.ImplementationType!, its));
        }

        public object CreateKeyed(IServiceProvider services, object? key)
        {
            var its = new CachesServices(services);
            return Carried(services, its, original.KeyedImplementationFactory is { } factory
                ? factory(IsTheDefault(factory.Method.ReturnType) ? its : services, key)
                : original.KeyedImplementationInstance ?? Construct(original.KeyedImplementationType!, its));
        }

        // A factory may give another cache, or none at all.
        private static object Carried(IServiceProvider services, CachesServices its, object cache) =>
            cache is HybridCache given && IsTheDefault(given.GetType()) ? Carry(given, services.GetService<IHttpContextAccessor>(), its.Fetches, Carrier.Value) : cache;

        /// <summary>
        /// Builds the cache as a container does, by a constructor all of whose arguments are registered. The cache has two that
        /// take as many, and <see cref="ActivatorUtilities"/> refuses to choose between them for a container that does not say
        /// what it can resolve.
        /// </summary>
        private static object Construct(Type cache, IServiceProvider services)
        {
            foreach (var constructor in cache.GetConstructors())
            {
                var arguments = constructor.GetParameters().Select(p => services.GetService(p.ParameterType)).ToArray();
                if (!arguments.Contains(null))
                    return constructor.Invoke(BindingFlags.DoNotWrapExceptions, null, arguments, null);
            }

            return ActivatorUtilities.CreateInstance(services, cache); // which says what is missing
        }
    }

    /// <summary>The cache with <paramref name="carrier"/> around it; the cache itself, and a diagnostic, when there is none.</summary>
    internal static HybridCache Carry(HybridCache cache, IHttpContextAccessor? accessor, FetchesByKey? fetches, Func<HybridCache, IHttpContextAccessor?, FetchesByKey?, HybridCache>? carrier)
    {
        if (carrier is not null)
            return carrier(cache, accessor, fetches);

        ProcessDiagnostics.RecordOnce(NotCarriedKey, DiagnosticKind.CaptureDegraded,
            $"The HybridCache this run uses (Microsoft.Extensions.Caching.Abstractions {typeof(HybridCache).Assembly.GetName().Version}) has members " +
            "this version of Kronikol cannot pass on, so the cache was left as registered. What its fetches call for a token that can be " +
            "cancelled is recorded in no scenario; the application is not affected.");
        return cache;
    }

    /// <summary>
    /// What to put around a cache. The running <see cref="HybridCache"/> can be newer than the one Kronikol is built with and have
    /// members <see cref="CarryingHybridCache"/> does not override; then it is a subclass made at run time that does
    /// (<see cref="NewerHybridCacheMembers"/>). Null when that cannot be made, as a cache with a member that is not passed on
    /// would not be the application's.
    /// </summary>
    /// <param name="canMakeCode">False where no code can be made at run time, as under Native AOT.</param>
    /// <param name="newer">The members it does not override; those of the running <see cref="HybridCache"/>, but for a test.</param>
    internal static Func<HybridCache, IHttpContextAccessor?, FetchesByKey?, HybridCache>? FindCarrier(bool canMakeCode, MethodInfo[]? newer = null)
    {
        try
        {
            newer ??= NewerHybridCacheMembers.Find();
            if (newer.Length == 0)
                return (cache, accessor, fetches) => new CarryingHybridCache(cache, accessor, fetches);
            if (!canMakeCode)
                return null;

            var carrier = NewerHybridCacheMembers.PassOn(newer);
            return (cache, accessor, fetches) => (HybridCache)Activator.CreateInstance(carrier, cache, accessor, fetches)!;
        }
        catch
        {
            // Whatever a later HybridCache brings that this cannot express, the application's cache still works.
            return null;
        }
    }
}
