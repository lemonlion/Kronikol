using System.Globalization;
using System.Text;
using Kronikol.Reports;
using Microsoft.VisualStudio.TestPlatform.ObjectModel;
using Microsoft.VisualStudio.TestPlatform.ObjectModel.Client;

namespace Kronikol.TestLogger;

/// <summary>
/// Prints what Kronikol says at the end of a run where the caller of <c>dotnet test</c> hears it
/// (plans/CI_DELIVERY_PLAN.md 5.2).
///
/// <para>The report is written in a test host, whose stdout <c>vstest.console</c> captures and at its default verbosity
/// mostly keeps: Azure DevOps' logging commands, GitHub's annotation and the pointer to the report with it. A logger runs
/// in <c>vstest.console</c> itself, which writes to the caller's stdout. So this one names a folder in the environment its
/// test hosts inherit, Kronikol leaves its lines there, and when the run is over they are printed and the folder goes.</para>
///
/// <para>It composes nothing and reads no result: a line is printed as it was left. And it never throws, since VSTest
/// stops a test run over a logger that does while it starts.</para>
/// </summary>
[FriendlyName(FriendlyName)]
[ExtensionUri("logger://kronikol/run-end/v1")]
public sealed class RunEndLogger : ITestLoggerWithParameters
{
    /// <summary>What <c>--logger</c> takes.</summary>
    public const string FriendlyName = "kronikol";

    private readonly Action<string> _write;
    private readonly Action<string> _writeCommand;
    private readonly string? _temp;
    private string? _folder;

    /// <summary>The one VSTest makes: it prints to this process's own stdout.</summary>
    public RunEndLogger() : this(RunEndStdout.Write, RunEndStdout.WriteCommand)
    {
    }

    /// <summary>One that prints elsewhere, and keeps its folder in <paramref name="temp"/>, for its own tests.</summary>
    internal RunEndLogger(Action<string> write, Action<string> writeCommand, string? temp = null) => (_write, _writeCommand, _temp) = (write, writeCommand, temp);

    /// <summary>The names of the two methods it prints by, text and command.</summary>
    internal (string Text, string Command) PrintsBy => (_write.Method.Name, _writeCommand.Method.Name);

    /// <summary>Called by VSTest.</summary>
    public void Initialize(TestLoggerEvents events, Dictionary<string, string?> parameters) => Start(events);

    /// <summary>Called by VSTest.</summary>
    public void Initialize(TestLoggerEvents events, string testRunDirectory) => Start(events);

    /// <summary>
    /// Names the folder now, since a test host's environment is settled as VSTest starts it, while a logger hears of the run on
    /// a queue of its own; and makes it when a run starts, since a listing starts a logger too, and no run.
    /// </summary>
    private void Start(TestLoggerEvents events) => Quietly(() =>
    {
        var folder = Path.Combine(_temp ?? Path.GetTempPath(), "kronikol-run-end-" + Guid.NewGuid().ToString("N"));
        events.TestRunStart += (_, e) => Quietly(() => Open(folder, e.TestRunCriteria));
        events.TestRunComplete += (_, _) => Deliver();
        // Last, so no test host is told of a folder nobody reads.
        Environment.SetEnvironmentVariable(RunEndFolderFormat.Variable, folder);
    });

    /// <summary>Makes the folder, and says in it how its lines are printed and, last, whose they are: until then no test host leaves any.</summary>
    private void Open(string folder, TestRunCriteria run)
    {
        Directory.CreateDirectory(folder);
        _folder = folder;
        File.WriteAllText(Path.Combine(folder, RunEndFolderFormat.EncodingFileName), Console.OutputEncoding.CodePage.ToString(CultureInfo.InvariantCulture));
        // A run of chosen tests names those, and not their assemblies.
        var sources = run.Sources ?? run.Tests?.Select(test => test.Source) ?? [];
        File.WriteAllLines(Path.Combine(folder, RunEndFolderFormat.SourcesFileName), sources.Select(Path.GetFileName).Distinct()!);
    }

    /// <summary>Prints what each test host left, in the order the hosts were done, and removes the folder.</summary>
    private void Deliver()
    {
        if (_folder is not { } folder)
            return;
        _folder = null;

        Quietly(() =>
        {
            foreach (var file in new DirectoryInfo(folder).GetFiles("*" + RunEndFolderFormat.LinesExtension).OrderBy(f => f.LastWriteTimeUtc).ThenBy(f => f.Name, StringComparer.Ordinal))
                Quietly(() => Print(File.ReadAllLines(file.FullName, Encoding.UTF8)));
        });
        Quietly(() => Directory.Delete(folder, recursive: true));
    }

    /// <summary>Each command by itself, as one whole write: the projects of a solution are tested side by side on one stdout. The text between two is one write too.</summary>
    private void Print(string[] lines)
    {
        var text = new List<string>();
        void Flush()
        {
            if (text.Count > 0)
                _write(string.Join(Environment.NewLine, text));
            text.Clear();
        }

        foreach (var line in lines)
        {
            if (IsCommand(line))
            {
                Flush();
                _writeCommand(line);
            }
            else
            {
                text.Add(line);
            }
        }

        Flush();
    }

    /// <summary>Kronikol's own command, for either CI: it breaks whatever else could be read as one before it leaves it here.</summary>
    private static bool IsCommand(string line) =>
        line.StartsWith("##vso[", StringComparison.Ordinal) || line.StartsWith("::", StringComparison.Ordinal);

    private static void Quietly(Action action)
    {
        try
        {
            action();
        }
        catch (Exception)
        {
            // The lines are lost, and the test run is not.
        }
    }
}
