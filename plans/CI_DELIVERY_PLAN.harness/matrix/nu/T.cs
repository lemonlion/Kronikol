using NUnit.Framework;
[SetUpFixture] public class Run { [OneTimeTearDown] public void End() => RunEnd.Say("nu"); }
public class T { [Test] public void Ok() { } [Test] public void Maybe() => Assert.That(RunEnd.Fail, Is.False); }
