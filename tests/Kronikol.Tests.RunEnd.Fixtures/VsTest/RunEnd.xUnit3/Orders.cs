using Kronikol.xUnit3;
using Xunit;

public class TestRun : DiagrammedTestRun, IDisposable
{
    public void Dispose()
    {
        EndRunTime = DateTime.UtcNow;
        XUnitReportGenerator.CreateStandardReportsWithDiagrams(TestContexts, StartRunTime, EndRunTime, Probe.Options);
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
