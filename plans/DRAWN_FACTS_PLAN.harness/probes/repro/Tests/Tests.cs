using System.Net;
using AwesomeAssertions;
using Kronikol;
using Kronikol.Tracking;
using Kronikol.xUnit2;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Configuration;

[assembly: TrackAssertions]
[assembly: Xunit.TestFramework("Kronikol.xUnit2.ReportingTestFramework", "Kronikol.xUnit2")]

namespace Repro;

public class TestRun : DiagrammedTestRun, IDisposable
{
    public TestRun()
    {
        var options = new ReportConfigurationOptions
        {
            SpecificationsTitle = "Repro 206",
            InternalFlowSpanGranularity = InternalFlowSpanGranularity.Full,
            GenerateMergeableData = Environment.GetEnvironmentVariable("REPRO_MERGEABLE") == "1",
        };
        if (Environment.GetEnvironmentVariable("REPRO_REPORTS") is { Length: > 0 } folder)
            options.ReportsFolderPath = folder;
        ReportLifecycle.Options = options;
    }
    public void Dispose() => EndRunTime = DateTime.UtcNow;
}

[CollectionDefinition(DiagrammedComponentTest.DiagrammedTestCollectionName)]
public class DiagrammedTestCollection : ICollectionFixture<TestRun>;

public abstract class BaseFixture : DiagrammedComponentTest
{
    private static readonly WebApplicationFactory<Program> Factory;
    protected HttpClient Client { get; }

    static BaseFixture()
    {
        var stub = WebApplication.CreateSlimBuilder();
        Microsoft.AspNetCore.Hosting.HostingAbstractionsWebHostBuilderExtensions.UseUrls(stub.WebHost, "http://127.0.0.1:0");
        var stock = stub.Build();
        stock.MapGet("/stock/{id:int}", (int id) => Results.Text($"{id * 10} left"));
        stock.StartAsync().GetAwaiter().GetResult();
        var url = stock.Urls.First();
        var port = new Uri(url).Port;
        Factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(new Dictionary<string, string?> { ["StockUrl"] = url }));
            b.ConfigureTestServices(s => s.TrackDependenciesForDiagrams(new XUnit2TestTrackingMessageHandlerOptions
            {
                CallerName = "Orders Api",
                PortsToServiceNames = { { port, "Stock Service" } }
            }));
        });
    }

    protected BaseFixture() => Client = Factory.CreateTestTrackingClient(new XUnit2TestTrackingMessageHandlerOptions { FixedNameForReceivingService = "Orders Api" });
}

public class OrdersTests : BaseFixture
{
    [Fact]
    public async Task An_order_reads_its_stock()
    {
        var firstResponse = await Client.GetAsync("/orders/1");
        firstResponse.Should().NotBeNull();
        firstResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await firstResponse.Content.ReadAsStringAsync();
        body.Should().Contain("10 left");
    }

    [Fact]
    public async Task Two_orders_are_read_one_after_another()
    {
        var firstResponse = await Client.GetAsync("/orders/2");
        firstResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        var secondResponse = await Client.GetAsync("/orders/3");
        secondResponse.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task A_wrong_expectation_fails()
    {
        if (Environment.GetEnvironmentVariable("REPRO_FAIL") != "1") return;
        var response = await Client.GetAsync("/orders/4");
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await response.Content.ReadAsStringAsync();
        body.Should().Contain("41 left");
    }
}
