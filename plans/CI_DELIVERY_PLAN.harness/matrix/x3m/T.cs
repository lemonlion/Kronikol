using Xunit;
[assembly: AssemblyFixture(typeof(Run))]
public sealed class Run : IDisposable { public void Dispose() => RunEnd.Say("x3m"); }
public class T { [Fact] public void Ok() { } [Fact] public void Maybe() => Assert.False(RunEnd.Fail); }
