using System; using System.Collections.Generic; using System.IO; using System.Linq;
using Microsoft.VisualStudio.TestPlatform.ObjectModel; using Microsoft.VisualStudio.TestPlatform.ObjectModel.Client;
namespace Kronikol.TestLogger;
// Prototype. Runs in vstest.console, which inherits the step's stdout. It names a folder in the environment its test
// hosts inherit; a host leaves the run-end lines there, and the logger prints them once the run is complete.
[FriendlyName("kronikol"), ExtensionUri("logger://kronikol/run-end/v1")]
public sealed class RunEndLogger : ITestLoggerWithParameters
{
    private string _folder = "";
    public void Initialize(TestLoggerEvents events, Dictionary<string, string?> parameters) => Start(events);
    public void Initialize(TestLoggerEvents events, string testRunDirectory) => Start(events);
    private void Start(TestLoggerEvents events)
    {
        _folder = Path.Combine(Path.GetTempPath(), "kronikol-run-end-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_folder);
        Environment.SetEnvironmentVariable("KRONIKOL_RUN_END", _folder);
        events.TestRunComplete += (_, __) => Deliver();
    }
    private void Deliver()
    {
        try
        {
            foreach (var file in Directory.GetFiles(_folder).OrderBy(f => f, StringComparer.Ordinal))
                foreach (var line in File.ReadAllLines(file)) Console.Out.WriteLine(line);
            Directory.Delete(_folder, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
