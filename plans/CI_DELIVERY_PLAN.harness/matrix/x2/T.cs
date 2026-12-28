using Xunit; using Xunit.Abstractions; using Xunit.Sdk; using System.Reflection;
[assembly: TestFramework("Reporting", "x2")]
// As Kronikol.xUnit2 does it: the run-end work happens when the assembly finishes, before the runner hears that it has.
public class Reporting(IMessageSink s) : XunitTestFramework(s)
{
    protected override ITestFrameworkExecutor CreateExecutor(AssemblyName n) => new Exec(n, SourceInformationProvider, DiagnosticMessageSink);
    class Sink(IMessageSink inner) : LongLivedMarshalByRefObject, IMessageSink
    { public bool OnMessage(IMessageSinkMessage m) { if (m is ITestAssemblyFinished) RunEnd.Say("x2"); return inner.OnMessage(m); } }
    class Exec(AssemblyName n, ISourceInformationProvider p, IMessageSink d) : XunitTestFrameworkExecutor(n, p, d)
    {
        protected override void RunTestCases(IEnumerable<IXunitTestCase> c, IMessageSink e, ITestFrameworkExecutionOptions o)
        { using var r = new XunitTestAssemblyRunner(TestAssembly, c, DiagnosticMessageSink, new Sink(e), o); r.RunAsync().GetAwaiter().GetResult(); }
    }
}
public class T { [Fact] public void Ok() { } [Fact] public void Maybe() => Assert.False(RunEnd.Fail); }
