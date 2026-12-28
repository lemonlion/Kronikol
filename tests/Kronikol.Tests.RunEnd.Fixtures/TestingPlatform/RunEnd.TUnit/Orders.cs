using Kronikol.TUnit;
using TUnit.Core;

public class TestRun : DiagrammedTestRun
{
    [Before(Assembly)]
    public static void Start(AssemblyHookContext _) => Setup();

    [After(Assembly)]
    public static void End(AssemblyHookContext _)
    {
        EndRunTime = DateTime.UtcNow;
        TUnitReportGenerator.CreateStandardReportsWithDiagrams(TestContexts, StartRunTime, EndRunTime, Probe.Options);
    }
}

public class Orders : DiagrammedComponentTest
{
    [Test]
    public void Places_an_order() { }

    [Test]
    public async Task Refuses_a_duplicate() => await Assert.That(Probe.Fail).IsFalse();
}
