using Kronikol.xUnit2;
using Xunit;

[assembly: TestFramework("Kronikol.xUnit2.ReportingTestFramework", "Kronikol.xUnit2")]

public class TestRun : DiagrammedTestRun, IDisposable
{
    public TestRun() => ReportLifecycle.Options = Probe.Options;

    public void Dispose()
    {
        EndRunTime = DateTime.UtcNow;
        GC.SuppressFinalize(this);
    }
}

[CollectionDefinition(DiagrammedComponentTest.DiagrammedTestCollectionName)]
public class Collection : ICollectionFixture<TestRun>;

public class Orders : DiagrammedComponentTest
{
    [Fact]
    public void Places_an_order() { }

    [Fact]
    public void Refuses_a_duplicate() => Assert.False(Probe.Fail);
}
