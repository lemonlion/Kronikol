using Kronikol.TUnit; using TUnit.Core;
public class TestRun : DiagrammedTestRun { [Before(Assembly)] public static void S(AssemblyHookContext c) => Setup(); [After(Assembly)] public static void E(AssemblyHookContext c) { EndRunTime = DateTime.UtcNow; TUnitReportGenerator.CreateStandardReportsWithDiagrams(TestContexts, StartRunTime, EndRunTime, Probe.Options); } }
public class Orders : DiagrammedComponentTest { [Test] public void Places_an_order() { } [Test] public async Task Refuses_a_duplicate() => await Assert.That(Probe.Fail).IsFalse(); }
