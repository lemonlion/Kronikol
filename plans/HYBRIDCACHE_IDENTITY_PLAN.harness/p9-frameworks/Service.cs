// P9 (#214): a test that calls its service itself, on each framework's own adapter: whose call does the fetch's call become?
using Kronikol.Tracking;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;
public static class Service
{
    static readonly SemaphoreSlim One = new(1);
    class Answers : HttpMessageHandler { protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct) => Task.FromResult(new HttpResponseMessage { Content = new StringContent("5") }); }
    public static async Task Ask(string framework, Func<(string Name, string Id)> fetcher)
    {
        RequestResponseLogger.CaptureBackground = true; using var cancellable = new CancellationTokenSource(); var services = new ServiceCollection(); services.AddHybridCache(); services.AddTestTrackingContextPropagation(); var cache = services.BuildServiceProvider().GetRequiredService<HybridCache>();
        var http = new HttpClient(new TestTrackingMessageHandler(new TestTrackingMessageHandlerOptions { CallerName = "Orders API", FixedNameForReceivingService = "Price API " + framework, CurrentTestInfoFetcher = fetcher }) { InnerHandler = new Answers() }) { BaseAddress = new Uri("http://prices") };
        var said = new List<string>();
        foreach (var token in new[] { default, cancellable.Token }) { await cache.GetOrCreateAsync("k" + token.CanBeCanceled, async ct => { await Task.Yield(); return await http.GetStringAsync("/" + token.CanBeCanceled, ct); }, cancellationToken: token); }
        var me = fetcher(); foreach (var l in RequestResponseLogger.RequestAndResponseLogs.Where(l => l.ServiceName.EndsWith(framework) && l.Type == RequestResponseType.Request)) said.Add($"{(l.Uri.AbsolutePath == "/True" ? "cancellable" : "not cancellable")}: {(l.TestId == me.Id ? "this test's" : l.TestId)} ({l.AttributionSource})");
        await One.WaitAsync(); try { File.AppendAllText(Environment.GetEnvironmentVariable("P9_OUT")!, $"P9 {framework} {me.Name}: {string.Join("; ", said)}\n"); } finally { One.Release(); }
    }
}
