using Kronikol.MSTest;
using Microsoft.VisualStudio.TestTools.UnitTesting;

[assembly: DoNotParallelize]

[TestClass]
public class TestRun : DiagrammedTestRun
{
    [AssemblyInitialize]
    public static void Start(TestContext _) => Setup();

    [AssemblyCleanup]
    public static void End()
    {
        EndRunTime = DateTime.UtcNow;
        MSTestReportGenerator.CreateStandardReportsWithDiagrams(TestContexts, StartRunTime, EndRunTime, Probe.Options);
    }
}

[TestClass]
public class Orders : DiagrammedComponentTest
{
    [TestMethod]
    public void Places_an_order() { }

    [TestMethod]
    public void Refuses_a_duplicate() => Assert.IsFalse(Probe.Fail);
}
