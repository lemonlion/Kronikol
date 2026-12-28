using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;

namespace Kronikol.Tracking;

/// <summary>
/// The application's services as its <c>HybridCache</c> is constructed with: the same, but for the distributed cache, which comes
/// as <see cref="CarryingDistributedCache"/>. Nothing else is handed it, so the application's own registration is as it was.
/// </summary>
internal sealed class CachesServices(IServiceProvider services) : IServiceProvider, ISupportRequiredService, IKeyedServiceProvider
{
    /// <summary>The fetches the distributed cache is read for; null while the cache has none that needs telling.</summary>
    public FetchesByKey? Fetches { get; private set; }

    public object? GetService(Type serviceType) => serviceType == typeof(IServiceProvider) ? this : Seen(serviceType, services.GetService(serviceType));

    public object GetRequiredService(Type serviceType) => serviceType == typeof(IServiceProvider) ? this : Seen(serviceType, services.GetRequiredService(serviceType))!;

    public object? GetKeyedService(Type serviceType, object? serviceKey) => Seen(serviceType, Keyed.GetKeyedService(serviceType, serviceKey));

    public object GetRequiredKeyedService(Type serviceType, object? serviceKey) => Seen(serviceType, services.GetRequiredKeyedService(serviceType, serviceKey))!;

    private IKeyedServiceProvider Keyed => services as IKeyedServiceProvider ?? throw new InvalidOperationException("This service provider doesn't support keyed services.");

    private object? Seen(Type serviceType, object? service)
    {
        // An in-memory one is the cache's own first level over again: it leaves that out, and knows it by its exact type.
        if (serviceType != typeof(IDistributedCache) || service is not IDistributedCache cache || cache.GetType() == typeof(MemoryDistributedCache))
            return service;

        return CarryingDistributedCache.Around(cache, Fetches ??= new FetchesByKey());
    }
}
