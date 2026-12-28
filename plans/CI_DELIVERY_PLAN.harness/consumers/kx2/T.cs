using Kronikol.xUnit2; using Xunit;
[assembly: Xunit.TestFramework("Kronikol.xUnit2.ReportingTestFramework", "Kronikol.xUnit2")]
public class TestRun : DiagrammedTestRun, IDisposable { public TestRun() => ReportLifecycle.Options = Probe.Options; public void Dispose() => EndRunTime = DateTime.UtcNow; }
[CollectionDefinition(DiagrammedComponentTest.DiagrammedTestCollectionName)] public class C : ICollectionFixture<TestRun>;
public class Orders : DiagrammedComponentTest { [Fact] public void Places_an_order() { } [Fact] public void Refuses_a_duplicate() => Assert.False(Probe.Fail); }
