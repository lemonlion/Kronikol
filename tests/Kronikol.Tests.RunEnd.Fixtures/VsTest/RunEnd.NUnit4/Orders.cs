using Kronikol.NUnit4;
using NUnit.Framework;

[SetUpFixture]
public class TestRun : DiagrammedTestRun
{
    [OneTimeSetUp]
    public static void Start() => Setup();

    [OneTimeTearDown]
    public static void End()
    {
        EndRunTime = DateTime.UtcNow;
        NUnitReportGenerator.CreateStandardReportsWithDiagrams(TestContexts, StartRunTime, EndRunTime, Probe.Options);
    }
}

public class Orders : DiagrammedComponentTest
{
    [Test]
    public void Places_an_order() { }

    [Test]
    public void Refuses_a_duplicate() => Assert.That(Probe.Fail, Is.False);
}
