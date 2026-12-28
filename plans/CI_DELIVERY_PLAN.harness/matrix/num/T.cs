using NUnit.Framework;
[SetUpFixture] public class Run { [OneTimeTearDown] public void End() => RunEnd.Say("num"); }
public class T { [Test] public void Ok() { } [Test] public void Maybe() => Assert.That(RunEnd.Fail, Is.False); }
