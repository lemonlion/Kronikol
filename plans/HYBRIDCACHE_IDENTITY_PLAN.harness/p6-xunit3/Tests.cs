// P6 (#214): a real xUnit v3 run with Kronikol.xUnit3. A service reads its prices through HybridCache from a tracked HTTP dependency.
// One test calls the service itself, as xUnit1051 asks (TestContext.Current.CancellationToken); two go through the host's endpoint, whose token is RequestAborted.
using Kronikol;
using Kronikol.Tracking;
using Kronikol.xUnit3;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Caching.Hybrid;
using Xunit;
[assembly: AssemblyFixture(typeof(Run))]
public class Run : DiagrammedTestRun, IDisposable
{
    public WebApplication App { get; }
    public Run()
    {
        var b = WebApplication.CreateSlimBuilder(); b.Logging.ClearProviders(); b.WebHost.UseTestServer(); b.Services.AddHybridCache(); b.Services.AddHttpContextAccessor();
        b.Services.AddSingleton<Prices>(sp => new(sp.GetRequiredService<HybridCache>(), new HttpClient(new TestTrackingMessageHandler(new XUnitTestTrackingMessageHandlerOptions { CallerName = "Orders API", FixedNameForReceivingService = "Price API" }, sp.GetRequiredService<IHttpContextAccessor>()) { InnerHandler = new Answers() }) { BaseAddress = new Uri("http://prices") }));
        b.Services.AddTestTrackingContextPropagation(); App = b.Build(); App.MapGet("/price/{sku}", (string sku, Prices p, CancellationToken ct) => p.Of(sku, ct).AsTask()); App.StartAsync().GetAwaiter().GetResult();
    }
    public void Dispose()
    {
        EndRunTime = DateTime.UtcNow;
        foreach (var name in TestContexts.Select(c => (Id: c.Test!.UniqueID, Name: c.TestMethod!.MethodName)).OrderBy(n => n.Name))
            Console.WriteLine($"P6 {name.Name}: {string.Join(", ", RequestResponseLogger.RequestAndResponseLogs.Where(l => l.TestId == name.Id && l.Type == RequestResponseType.Request).Select(l => $"{l.CallerName} -> {l.ServiceName} ({l.AttributionSource})").DefaultIfEmpty("no calls"))}");
    }
}
public class Answers : HttpMessageHandler { protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct) => Task.FromResult(new HttpResponseMessage { Content = new StringContent("5") }); }
public class Prices(HybridCache cache, HttpClient http) { public ValueTask<string> Of(string sku, CancellationToken ct) => cache.GetOrCreateAsync(sku, async c => await http.GetStringAsync("/" + sku, c), cancellationToken: ct); }
public class PriceTests(Run run) : DiagrammedComponentTest
{
    [Fact] public async Task Asked_of_the_service_itself() => Assert.Equal("5", await run.App.Services.GetRequiredService<Prices>().Of("milk", TestContext.Current.CancellationToken));
    [Fact] public async Task Asked_through_the_endpoint() => Assert.Equal("5", await Client().GetStringAsync("/price/eggs", TestContext.Current.CancellationToken));
    [Fact] public async Task Asked_through_the_endpoint_when_cached() { await Client().GetStringAsync("/price/flour", TestContext.Current.CancellationToken); Assert.Equal("5", await Client().GetStringAsync("/price/flour", TestContext.Current.CancellationToken)); }
    HttpClient Client() => new(new TestTrackingMessageHandler(new XUnitTestTrackingMessageHandlerOptions { CallerName = "Test", FixedNameForReceivingService = "Orders API" }) { InnerHandler = run.App.GetTestServer().CreateHandler() }) { BaseAddress = new Uri("http://localhost") };
}
