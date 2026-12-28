using System.Buffers;
using System.Collections.Concurrent;
using Kronikol.Tracking;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Kronikol.Tests.HybridCaching;

/// <summary>A cache that a script is run on, and everything the script saw of it.</summary>
internal sealed class Subject : IDisposable
{
    public static readonly string[] KindsOfL2 = ["no L2", "an L2", "an L2 of buffers", "an in-memory L2"];

    private readonly ServiceProvider _services;
    private readonly RecordingL2? _l2;
    private readonly MemoryDistributedCache? _inMemory;
    private readonly List<string> _said = [];
    private readonly HashSet<string> _keysWritten = [];
    private readonly CancellationTokenSource _neverCancelled = new();

    public Subject(string l2, bool carried)
    {
        var services = new ServiceCollection();
        services.AddHybridCache(o => o.MaximumKeyLength = 40);
        _l2 = l2 switch { "an L2" => new RecordingL2(), "an L2 of buffers" => new RecordingL2.OfBuffers(), _ => null };
        _inMemory = l2 == "an in-memory L2" ? new MemoryDistributedCache(Options.Create(new MemoryDistributedCacheOptions())) : null;
        if (_l2 is not null)
            services.AddSingleton<IDistributedCache>(_l2);
        if (_inMemory is not null)
            services.AddSingleton<IDistributedCache>(_inMemory);
        if (carried)
            services.AddTestTrackingContextPropagation();
        _services = services.BuildServiceProvider();
        Cache = _services.GetRequiredService<HybridCache>();
    }

    public HybridCache Cache { get; }

    /// <summary>A token that cannot be cancelled and one that can: the cache fetches differently for each.</summary>
    public (string Name, CancellationToken Token)[] Tokens => [("none", CancellationToken.None), ("a token", _neverCancelled.Token)];

    public void Say(string line) => _said.Add(line);

    /// <summary>What the call comes to: its answer, or its exception and whether that came at once or by the task.</summary>
    public static async Task<string> Outcome<T>(Func<ValueTask<T>> call)
    {
        ValueTask<T> answer;
        try
        {
            answer = call();
        }
        catch (Exception e)
        {
            return "threw at once " + Of(e);
        }

        try
        {
            return $"{await answer}";
        }
        catch (Exception e)
        {
            return "threw " + Of(e);
        }

        static string Of(Exception e) => e.GetType().Name + (e is InvalidOperationException ? $" '{e.Message}'" : "");
    }

    public async Task SayOutcome<T>(string what, Func<ValueTask<T>> call) => Say($"{what}: {await Outcome(call)}");

    /// <summary>
    /// Waits for the cache to have written this key to its L2, where it has one: it does so after it has answered, and what the
    /// script does next would race with it.
    /// </summary>
    public Task Written(string key)
    {
        _keysWritten.Add(key);
        return _l2?.Written(key) ?? Task.CompletedTask;
    }

    /// <summary>All the script saw, and every call the L2 got.</summary>
    public async Task<string[]> Everything()
    {
        await Task.Delay(20); // a call the script does not wait for would be one too many, and has the time to come
        if (_l2 is not null)
            Say("the L2 got " + string.Join(", ", _l2.Calls));
        if (_inMemory is not null)
            Say($"the in-memory L2 holds {_keysWritten.Count(key => _inMemory.Get(key) is not null)} of the {_keysWritten.Count} entries");
        return [.. _said];
    }

    public void Dispose()
    {
        _services.Dispose();
        _neverCancelled.Dispose();
    }

    private class RecordingL2 : IDistributedCache
    {
        private readonly ConcurrentQueue<string> _calls = new();
        private readonly ConcurrentDictionary<string, SemaphoreSlim> _written = new();

        protected ConcurrentDictionary<string, byte[]> Kept { get; } = new();

        public IEnumerable<string> Calls => _calls;

        public async Task Written(string key) => Assert.True(await Signal(key).WaitAsync(TimeSpan.FromSeconds(10)), $"'{key}' was not written to the L2");

        protected void Got(string call) => _calls.Enqueue(call);

        protected void Keep(string key, byte[] value)
        {
            Kept[key] = value;
            Signal(key).Release();
        }

        // While the cache still reads when a tag was last invalidated, an entry with that tag counts as gone, so a tag's read is
        // answered at once: whether the script's next call is a hit would else be chance.
        protected static Task Answering(string key) => key.StartsWith("__MSFT_HCT__", StringComparison.Ordinal) ? Task.CompletedTask : Task.Yield().AsTask();

        protected static string Cancellable(CancellationToken token) => token.CanBeCanceled ? ", and can be told to stop" : "";

        private SemaphoreSlim Signal(string key) => _written.GetOrAdd(key, _ => new SemaphoreSlim(0));

        public async Task<byte[]?> GetAsync(string key, CancellationToken token = default)
        {
            Got($"get {key}{Cancellable(token)}");
            await Answering(key);
            return Kept.GetValueOrDefault(key);
        }

        public async Task SetAsync(string key, byte[] value, DistributedCacheEntryOptions options, CancellationToken token = default)
        {
            Got($"set {key}, {value.Length} bytes for {options.AbsoluteExpirationRelativeToNow}{Cancellable(token)}");
            await Task.Yield();
            Keep(key, value);
        }

        public Task RemoveAsync(string key, CancellationToken token = default)
        {
            Got($"remove {key}{Cancellable(token)}");
            Kept.TryRemove(key, out _);
            return Task.CompletedTask;
        }

        // The cache calls none of these.
        public byte[]? Get(string key) => throw new NotSupportedException();
        public void Set(string key, byte[] value, DistributedCacheEntryOptions options) => throw new NotSupportedException();
        public void Remove(string key) => throw new NotSupportedException();
        public void Refresh(string key) => throw new NotSupportedException();
        public Task RefreshAsync(string key, CancellationToken token = default) => throw new NotSupportedException();

        public sealed class OfBuffers : RecordingL2, IBufferDistributedCache
        {
            public async ValueTask<bool> TryGetAsync(string key, IBufferWriter<byte> destination, CancellationToken token = default)
            {
                Got($"tryget {key}{Cancellable(token)}");
                await Answering(key);
                if (Kept.GetValueOrDefault(key) is not { } value)
                    return false;
                destination.Write(value);
                return true;
            }

            public async ValueTask SetAsync(string key, ReadOnlySequence<byte> value, DistributedCacheEntryOptions options, CancellationToken token = default)
            {
                Got($"set buffers of {key}, {value.Length} bytes for {options.AbsoluteExpirationRelativeToNow}{Cancellable(token)}");
                var copy = value.ToArray(); // the cache takes the buffer back when this returns
                await Task.Yield();
                Keep(key, copy);
            }

            public bool TryGet(string key, IBufferWriter<byte> destination) => throw new NotSupportedException();
            public void Set(string key, ReadOnlySequence<byte> value, DistributedCacheEntryOptions options) => throw new NotSupportedException();
        }
    }
}
