global using Xunit;
using Kronikol;
using Kronikol.xUnit2;
using Microsoft.AspNetCore.Mvc.Testing;

[assembly: TestFramework("Kronikol.xUnit2.ReportingTestFramework", "Kronikol.xUnit2")]

namespace Payments.Api.Tests;

public class TestRun : DiagrammedTestRun, IDisposable
{
    public TestRun() => ReportLifecycle.Options = new ReportConfigurationOptions
    {
        GenerateMergeableData = true,
        SuiteName = Environment.GetEnvironmentVariable("PROBE_SUITE_NAME") is "assembly" ? typeof(TestRun).Assembly.GetName().Name : null,
        SpecificationsTitle = "Payments",
    };
    public void Dispose() => EndRunTime = DateTime.UtcNow;
}

[CollectionDefinition(DiagrammedComponentTest.DiagrammedTestCollectionName)]
public class DiagrammedTestCollection : ICollectionFixture<TestRun> { }

public abstract class BaseFixture : DiagrammedComponentTest
{
    private static readonly WebApplicationFactory<Program> Factory = new();
    protected HttpClient Client { get; } = Factory.CreateTestTrackingClient(new XUnit2TestTrackingMessageHandlerOptions { FixedNameForReceivingService = "Payments API" });
}
