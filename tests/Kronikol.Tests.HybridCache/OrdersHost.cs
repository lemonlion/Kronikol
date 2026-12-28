using System.Diagnostics;
using Kronikol.Tracking;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace Kronikol.Tests.HybridCaching;

/// <summary>What a suite calls to set its host up.</summary>
public enum Setup
{
    /// <summary>Nothing, so the cache stays as registered: what a fetch under <see cref="TrackDependencies"/> is compared with.</summary>
    Nothing,

    /// <summary>
    /// The identity middleware <see cref="Propagation"/> adds, and nothing else, so the cache stays as registered: what a fetch
    /// under it is compared with.
    /// </summary>
    MiddlewareAlone,

    /// <summary><c>AddTestTrackingContextPropagation</c>.</summary>
    Propagation,

    /// <summary><c>TrackDependenciesForDiagrams</c> alone, which begins no scope for a request.</summary>
    TrackDependencies
}

/// <summary>The Orders API on TestServer, with its cache, and a test's own tracked client for it.</summary>
internal sealed class OrdersHost : IAsyncDisposable
{
    private readonly WebApplication _app;

    private OrdersHost(WebApplication app)
    {
        _app = app;
        Orders = app.Services.GetRequiredService<Orders>();
        Client = new HttpClient(new TestTrackingMessageHandler(new TestTrackingMessageHandlerOptions
        {
            CallerName = "Test",
            FixedNameForReceivingService = "Orders API",
            CurrentTestInfoFetcher = Suite.CurrentTest
        }) { InnerHandler = app.GetTestServer().CreateHandler() }) { BaseAddress = new Uri("http://localhost") };
    }

    public Orders Orders { get; }

    public HttpClient Client { get; }

    public IServiceProvider Services => _app.Services;

    /// <summary>What the host was started with as its cache's L2, a <see cref="TrackedL2"/>.</summary>
    public TrackedL2 L2 => (TrackedL2)Services.GetRequiredService<IDistributedCache>();

    /// <summary>What another host's client sends to this one through.</summary>
    public HttpMessageHandler CreateHandler() => _app.GetTestServer().CreateHandler();

    /// <summary>A request that reads the order <paramref name="key"/>, with a token that can be cancelled, the request's, or without.</summary>
    public Task<string> Get(string key, bool cancellable) => Client.GetStringAsync($"/orders/{(cancellable ? "aborted" : "none")}/{key}");

    /// <summary>
    /// Waits for the request that asked for an order last to have ended: its client has the answer a moment before the server is
    /// done with it. It is looked for in the request's own flow, as no other sees it.
    /// </summary>
    public async Task RequestEnded()
    {
        var accessor = Services.GetRequiredService<IHttpContextAccessor>();
        var served = true;
        for (var wait = Stopwatch.StartNew(); ; await Task.Delay(5))
        {
            ExecutionContext.Run(Orders.AskedFrom!, _ => served = accessor.HttpContext is not null, null);
            if (!served)
                return;
            Assert.True(wait.Elapsed < TimeSpan.FromSeconds(30), "the request did not end");
        }
    }

    public static async Task<OrdersHost> Start(Setup setup, Func<IServiceProvider, IDistributedCache>? l2 = null, Action<WebApplication>? map = null, HttpMessageHandler? stock = null)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseTestServer();
        builder.Services.AddHttpContextAccessor();
        builder.Services.AddHybridCache();
        builder.Services.AddSingleton(services => new Orders(services.GetRequiredService<HybridCache>(), services.GetRequiredService<IHttpContextAccessor>(), stock));
        if (l2 is not null)
            builder.Services.AddSingleton(l2);

        SetUp(builder.Services, setup);

        var app = builder.Build();
        app.MapGet("/orders/{token}/{key}", (string token, string key, Orders orders, HttpContext context) =>
            orders.Get(key, token == "aborted" ? context.RequestAborted : CancellationToken.None));
        map?.Invoke(app);
        await app.StartAsync();
        return new OrdersHost(app);
    }

    /// <summary>What a suite does in <c>ConfigureTestServices</c>, after the application's own registrations.</summary>
    public static void SetUp(IServiceCollection services, Setup setup)
    {
        switch (setup)
        {
            case Setup.Propagation:
                services.AddTestTrackingContextPropagation();
                break;
            case Setup.TrackDependencies:
                services.TrackDependenciesForDiagrams(new TestTrackingMessageHandlerOptions { CallerName = "Orders API" });
                break;
            case Setup.MiddlewareAlone:
                services.TryAddEnumerable(ServiceDescriptor.Singleton<IStartupFilter, TestTrackingContextStartupFilter>());
                break;
        }
    }

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        await _app.DisposeAsync();
    }
}
