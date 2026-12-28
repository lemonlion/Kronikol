using System.Collections.Concurrent;
using Kronikol.Tracking;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Distributed;

namespace Kronikol.Tests.HybridCaching;

/// <summary>
/// The distributed cache behind the cache, its L2. It keeps what it is given and records each read and write as the wiki's
/// recipe for tracking an <see cref="IDistributedCache"/> does.
/// </summary>
internal class TrackedL2(IHttpContextAccessor accessor) : IDistributedCache
{
    private readonly ConcurrentDictionary<string, byte[]> _kept = new();
    private readonly ConcurrentDictionary<(string Operation, string Key), TaskCompletionSource> _recorded = new();

    /// <summary>Waited for before a write is recorded, on the flow that writes.</summary>
    public Func<Task>? BeforeASetIsRecorded { get; set; }

    /// <summary>Ends when this operation has been recorded: the cache writes its L2 after it has answered its caller.</summary>
    public Task Recorded(string operation, string key) => Signal(operation, key).Task.WaitAsync(TimeSpan.FromSeconds(30));

    public async Task<byte[]?> GetAsync(string key, CancellationToken token = default)
    {
        await Task.Yield();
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
            RequestResponseLogger.LogPair(who.Name, who.Id, operation, new Uri("redis://cache/" + Uri.EscapeDataString(key)), "Redis", "Orders API", source: who.Source);
        Signal(operation, key).TrySetResult();
    }

    private TaskCompletionSource Signal(string operation, string key) =>
        _recorded.GetOrAdd((operation, key), _ => new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));
}
