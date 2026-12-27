// P1 (#214): the issue's shape on the published Kronikol. A host on TestServer reads a list through HybridCache with EF Core
// inside the factory; the L2 is the wiki's TrackingDistributedCache recipe; the factory also calls a second host over HTTP,
// which reads its own database. The scenario's identity travels as Kronikol sends it. For each token it prints every call
// Kronikol recorded, with its scenario and attributionSource. usage: dotnet run -p:HybridVersion=<v> -- <captureBackground>
using System.Diagnostics;
using Kronikol;
using Kronikol.Extensions.EfCore.Relational;
using Kronikol.Tracking;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

RequestResponseLogger.CaptureBackground = args.Length > 0 && args[0] == "on"; TrackingDistributedCache.AfterTheRequest = args.Contains("ended");
Console.WriteLine($"Kronikol {typeof(TestIdentityScope).Assembly.GetName().Version}, Hybrid {FileVersionInfo.GetVersionInfo(typeof(HybridCacheOptions).Assembly.Location).ProductVersion?.Split('+')[0]}, HybridCache type from {typeof(HybridCache).Assembly.GetName().Version}, CaptureBackground {RequestResponseLogger.CaptureBackground}");

using var supplierDb = new SqliteConnection("DataSource=:memory:"); supplierDb.Open();
var supplier = await Host("Supplier API", supplierDb, null, (app, _) =>
    app.MapGet("/stock", async (Db db, CancellationToken ct) => await db.Staff.CountAsync(ct)));

using var ordersDb = new SqliteConnection("DataSource=:memory:"); ordersDb.Open();
var seen = new List<string>();
var orders = await Host("Orders API", ordersDb, supplier.GetTestServer(), (app, http) =>
    app.MapGet("/allowed/{token}/{key}", async (string token, string key, HybridCache cache, Db db, IHttpContextAccessor accessor, HttpContext context) =>
        await cache.GetOrCreateAsync(key, async ct =>
        {
            seen.Add($"    in the factory ({token}): HttpContext {(accessor.HttpContext is null ? "null" : "set")}, Activity.Current {(Activity.Current is null ? "null" : "set")}, TestIdentityScope {(TestIdentityScope.Current?.Id ?? "null")}, token cancellable {ct.CanBeCanceled}");
            var names = await db.Staff.CountAsync(ct);
            return names + int.Parse(await http!.GetStringAsync("/stock", ct));
        }, cancellationToken: token == "cancellable" ? context.RequestAborted : default)));

foreach (var token in new[] { "none", "cancellable" })
{
    var id = "scenario-" + token;
    RequestResponseLogger.Clear();
    using var client = new HttpClient(new TestTrackingMessageHandler(new TestTrackingMessageHandlerOptions
    {
        CallerName = "Test", FixedNameForReceivingService = "Orders API", CurrentTestInfoFetcher = () => ("Scenario " + token, id)
    }) { InnerHandler = orders.GetTestServer().CreateHandler() }) { BaseAddress = new Uri("http://localhost") };
    var first = await client.GetStringAsync($"/allowed/{token}/list-{token}");
    await Task.Delay(300);   // the cache writes its L2 after it has answered the caller
    Console.WriteLine($"\ntoken: {token} -> {first}");
    foreach (var line in seen) Console.WriteLine(line);
    seen.Clear();
    var calls = RequestResponseLogger.RequestAndResponseLogs.Where(l => l.Type == RequestResponseType.Request).ToArray();
    foreach (var c in calls)
        Console.WriteLine($"    {c.CallerName} -> {c.ServiceName}: {c.Method.Value} {c.Uri.AbsolutePath} | {c.TestId} | {c.AttributionSource}");
    Console.WriteLine($"    in the scenario: {calls.Count(c => c.TestId == id)} calls; elsewhere: {calls.Count(c => c.TestId != id)}");
}

static async Task<WebApplication> Host(string name, SqliteConnection connection, TestServer? supplier, Action<WebApplication, HttpClient?> map)
{
    var builder = WebApplication.CreateSlimBuilder();
    builder.Logging.ClearProviders();
    builder.WebHost.UseTestServer();
    builder.Services.AddHttpContextAccessor();
    builder.Services.AddDbContext<Db>((sp, o) => o.UseSqlite(connection).AddInterceptors(new SqlTrackingInterceptor(
        new SqlTrackingInterceptorOptions { ServiceName = name + " DB", CallerName = name }, sp.GetRequiredService<IHttpContextAccessor>())));
    builder.Services.AddHybridCache();
    builder.Services.AddSingleton<IDistributedCache>(sp => new TrackingDistributedCache(
        new MemoryDistributedCache(Options.Create(new MemoryDistributedCacheOptions())), sp.GetRequiredService<IHttpContextAccessor>(), "Redis", name));
    builder.Services.TrackDependenciesForDiagrams(new TestTrackingMessageHandlerOptions { CallerName = name });
    var app = builder.Build();
    var http = supplier is null ? null : new HttpClient(new TestTrackingMessageHandler(
        new TestTrackingMessageHandlerOptions { CallerName = name, FixedNameForReceivingService = "Supplier API" },
        app.Services.GetRequiredService<IHttpContextAccessor>()) { InnerHandler = supplier.CreateHandler() }) { BaseAddress = new Uri("http://localhost") };
    map(app, http);
    using (var scope = app.Services.CreateScope())
        scope.ServiceProvider.GetRequiredService<Db>().Database.EnsureCreated();
    await app.StartAsync();
    return app;
}

public class Employee { public int Id { get; set; } public string Name { get; set; } = ""; }
public class Db(DbContextOptions<Db> options) : DbContext(options) { public DbSet<Employee> Staff => Set<Employee>(); }

// The wiki's recipe (Tracking-Custom-Dependencies, Example: Tracking IDistributedCache), its resolver swapped for the one that says the source.
public class TrackingDistributedCache(IDistributedCache inner, IHttpContextAccessor accessor, string serviceName, string callerName) : IDistributedCache
{
    public byte[]? Get(string key) { var r = inner.Get(key); Log(r is null ? "Get (Miss)" : "Get (Hit)", key); return r; }
    public async Task<byte[]?> GetAsync(string key, CancellationToken t = default) { var r = await inner.GetAsync(key, t); Log(r is null ? "Get (Miss)" : "Get (Hit)", key); return r; }
    public void Set(string key, byte[] value, DistributedCacheEntryOptions o) { inner.Set(key, value, o); Log("Set", key); }
    public static bool AfterTheRequest;   // record the write once the request has ended, as it does by chance when the cache writes its L2 late
    public async Task SetAsync(string key, byte[] value, DistributedCacheEntryOptions o, CancellationToken t = default) { await inner.SetAsync(key, value, o, t); for (var i = 0; AfterTheRequest && accessor.HttpContext is not null && i < 400; i++) await Task.Delay(5); Log("Set", key); }
    public void Remove(string key) => inner.Remove(key);
    public Task RemoveAsync(string key, CancellationToken t = default) => inner.RemoveAsync(key, t);
    public void Refresh(string key) => inner.Refresh(key);
    public Task RefreshAsync(string key, CancellationToken t = default) => inner.RefreshAsync(key, t);
    private void Log(string op, string key)
    {
        if (TestInfoResolver.ResolveWithSource(accessor, (Func<(string, string)>?)null) is not { } who) return;
        RequestResponseLogger.LogPair(who.Name, who.Id, op, new Uri($"redis://cache/{Uri.EscapeDataString(key)}"), serviceName, callerName, source: who.Source);
    }
}
