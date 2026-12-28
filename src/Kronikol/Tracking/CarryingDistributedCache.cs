using System.Buffers;
using Microsoft.Extensions.Caching.Distributed;

namespace Kronikol.Tracking;

/// <summary>
/// The application's distributed cache as its <c>HybridCache</c> sees it. A read begins the fetch it is made for
/// (<see cref="FetchesByKey"/>); everything else goes on as it came.
/// </summary>
/// <remarks>
/// The reads are not async methods: the cache calls them from the fetch's own, and what an async method sets in its flow is undone
/// when it returns.
/// </remarks>
internal class CarryingDistributedCache(IDistributedCache inner, FetchesByKey fetches) : IDistributedCache
{
    /// <summary>
    /// The cache writes and reads buffers where the distributed cache takes them, and asks by the interface, so the wrapper has it
    /// where the distributed cache has.
    /// </summary>
    public static IDistributedCache Around(IDistributedCache cache, FetchesByKey fetches) =>
        cache is IBufferDistributedCache buffers ? new OfBuffers(buffers, fetches) : new CarryingDistributedCache(cache, fetches);

    public Task<byte[]?> GetAsync(string key, CancellationToken token = default) => Read(key, () => inner.GetAsync(key, token));

    /// <summary>
    /// Begins the fetch and reads. The read is recorded as it would be on its caller's own flow, as what the factory calls is:
    /// what it starts and leaves running, such as its client's connection, is not the request's for the rest of the run.
    /// </summary>
    protected T Read<T>(string key, Func<T> read)
    {
        fetches.Begin(key);
        return CallersFlow.Do(read);
    }

    public byte[]? Get(string key) => inner.Get(key);
    public void Set(string key, byte[] value, DistributedCacheEntryOptions options) => inner.Set(key, value, options);
    public Task SetAsync(string key, byte[] value, DistributedCacheEntryOptions options, CancellationToken token = default) => inner.SetAsync(key, value, options, token);
    public void Refresh(string key) => inner.Refresh(key);
    public Task RefreshAsync(string key, CancellationToken token = default) => inner.RefreshAsync(key, token);
    public void Remove(string key) => inner.Remove(key);
    public Task RemoveAsync(string key, CancellationToken token = default) => inner.RemoveAsync(key, token);

    private sealed class OfBuffers(IBufferDistributedCache inner, FetchesByKey fetches) : CarryingDistributedCache(inner, fetches), IBufferDistributedCache
    {
        public ValueTask<bool> TryGetAsync(string key, IBufferWriter<byte> destination, CancellationToken token = default) =>
            Read(key, () => inner.TryGetAsync(key, destination, token));

        public bool TryGet(string key, IBufferWriter<byte> destination) => inner.TryGet(key, destination);
        public void Set(string key, ReadOnlySequence<byte> value, DistributedCacheEntryOptions options) => inner.Set(key, value, options);
        public ValueTask SetAsync(string key, ReadOnlySequence<byte> value, DistributedCacheEntryOptions options, CancellationToken token = default) => inner.SetAsync(key, value, options, token);
    }
}
