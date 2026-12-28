using System.Buffers;
using System.Collections.Concurrent;
using Kronikol.Tracking;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.DependencyInjection;

namespace Kronikol.Tests.HybridCaching;

/// <summary>
/// The distributed cache behind the cache, its L2. It keeps what it is given and records each read and write as the wiki's
/// recipe for tracking an <see cref="IDistributedCache"/> does.
/// </summary>
internal class TrackedL2(IHttpContextAccessor accessor) : IDistributedCache
{
    private readonly ConcurrentDictionary<string, byte[]> _kept = new();
    private readonly ConcurrentDictionary<(string Operation, string Key), TaskCompletionSource> _recorded = new();

    /// <summary>One that takes the cache's buffers, or one that takes arrays: the cache asks each kind in a way of its own.</summary>
    public static TrackedL2 Create(IHttpContextAccessor accessor, bool buffers) => buffers ? new OfBuffers(accessor) : new TrackedL2(accessor);

    /// <summary>The one a host's cache has behind it; see <see cref="OrdersHost.L2"/>.</summary>
    public static IDistributedCache Behind(IServiceProvider services) => Create(services.GetRequiredService<IHttpContextAccessor>(), buffers: false);

    /// <summary>Waited for before a read is recorded, on the flow that reads.</summary>
    public Func<Task>? BeforeAGetIsRecorded { get; set; }

    /// <summary>Waited for before a write is recorded, on the flow that writes.</summary>
    public Func<Task>? BeforeASetIsRecorded { get; set; }

    /// <summary>Ends when this operation has been recorded: the cache writes its L2 after it has answered its caller.</summary>
    public Task Recorded(string operation, string key) => Signal(operation, key).Task.WaitAsync(TimeSpan.FromSeconds(30));

    public async Task<byte[]?> GetAsync(string key, CancellationToken token = default)
    {
        await (BeforeAGetIsRecorded?.Invoke() ?? Task.Yield().AsTask());
        Record("Get", key);
        return _kept.GetValueOrDefault(key);
    }

    public async Task SetAsync(string key, byte[] value, DistributedCacheEntryOptions options, CancellationToken token = default)
    {
        _kept[key] = value;
        await (BeforeASetIsRecorded?.Invoke() ?? Task.Yield().AsTask());
        Record("Set", key);
    }

    public Task RemoveAsync(string key, CancellationToken token = default)
    {
        _kept.TryRemove(key, out _);
        return Task.CompletedTask;
    }

    public byte[]? Get(string key) => _kept.GetValueOrDefault(key);
    public void Set(string key, byte[] value, DistributedCacheEntryOptions options) => _kept[key] = value;
    public void Remove(string key) => _kept.TryRemove(key, out _);
    public void Refresh(string key) { }
    public Task RefreshAsync(string key, CancellationToken token = default) => Task.CompletedTask;

    private void Record(string operation, string key)
    {
        if (TestInfoResolver.ResolveWithSource(accessor, Suite.CurrentTest) is { } who)
            RequestResponseLogger.LogPair(who.Name, who.Id, operation, new Uri("redis://cache/" + Uri.EscapeDataString(key)), "Redis", "Orders API", phase: TestPhaseContext.Current, source: who.Source);
        Signal(operation, key).TrySetResult();
    }

    private TaskCompletionSource Signal(string operation, string key) =>
        _recorded.GetOrAdd((operation, key), _ => new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));

    private sealed class OfBuffers(IHttpContextAccessor accessor) : TrackedL2(accessor), IBufferDistributedCache
    {
        public async ValueTask<bool> TryGetAsync(string key, IBufferWriter<byte> destination, CancellationToken token = default)
        {
            if (await GetAsync(key, token) is not { } value)
                return false;
            destination.Write(value);
            return true;
        }

        public ValueTask SetAsync(string key, ReadOnlySequence<byte> value, DistributedCacheEntryOptions options, CancellationToken token = default) =>
            new(SetAsync(key, value.ToArray(), options, token)); // the cache takes the buffer back afterwards

        public bool TryGet(string key, IBufferWriter<byte> destination) => throw new NotSupportedException();
        public void Set(string key, ReadOnlySequence<byte> value, DistributedCacheEntryOptions options) => throw new NotSupportedException();
    }
}
