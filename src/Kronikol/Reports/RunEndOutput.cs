using System.Text;

namespace Kronikol.Reports;

/// <summary>
/// Where what a run says at its end goes: the CI commands, the log's copy of "Debug this run", the pointer with GitHub's
/// annotation, and the warnings (plans/CI_DELIVERY_PLAN.md 5.1).
///
/// <para><b>Whose stdout it is.</b> Where Kronikol's VSTest logger listens, a test host leaves its lines for it
/// (<see cref="RunEndFolder"/>), and it prints them where the step hears them. Without it a process <c>vstest.console</c>
/// started writes to <see cref="Console.Out"/>, as it always has: what is behind it is the runner's to keep or show, and under
/// xUnit v3 the stream below it carries the adapter's own messages. Any other test program on CI writes to its real stdout
/// (<see cref="RunEndStdout"/>), which reaches the step where the framework's stand-in for <see cref="Console.Out"/> keeps a
/// green run's lines to itself. Off CI, and in a program that runs no tests, it is <see cref="Console.Out"/>, whoever is there
/// to read it.</para>
///
/// <para><b>Two kinds of line.</b> <see cref="Command"/> takes one of Kronikol's own CI commands and writes it as it is.
/// <see cref="Say"/> takes everything else, and first breaks whatever a CI would read as a command, since a warning quotes
/// what it is about: a path, a component's name, an exception's message.</para>
///
/// <para>Never throws. A line that cannot be written costs that line, not the run.</para>
/// </summary>
internal sealed class RunEndOutput
{
    private static readonly AsyncLocal<RunEndOutput?> Active = new();

    private readonly Action<string> _say;
    private readonly Action<string> _command;
    private readonly Func<bool, bool> _reaches;

    private RunEndOutput(Action<string> say, Action<string> command, Func<bool, bool> reaches) => (_say, _command, _reaches) = (say, command, reaches);

    /// <summary>What a command is printed in. A letter it lacks comes out as another, so a name is settled for it beforehand (<see cref="AzureDevOpsHandoff"/>).</summary>
    internal Encoding PrintsIn { get; private init; } = Console.OutputEncoding;

    /// <summary>Why the CI may hear nothing of what is written here and what to do about it, in one line; null where it does, or no more can be done.</summary>
    internal string? Unheard { get; private init; }

    /// <summary>
    /// The output of the report generation in flight, or this process's own where none is. An <see cref="AsyncLocal{T}"/> for
    /// the reason <c>ReportGenerator</c>'s active reports directory is one: the outputs are written on other threads.
    /// </summary>
    internal static RunEndOutput Current => Active.Value ?? For(Environment.GetEnvironmentVariable);

    /// <summary>Scopes <paramref name="output"/> until the handle is disposed.</summary>
    internal static IDisposable Begin(RunEndOutput output)
    {
        var previous = Active.Value;
        Active.Value = output;
        return new Scope(previous);
    }

    /// <summary>The output of a process in the environment <paramref name="getEnv"/> describes: this one, unless a test hands in another.</summary>
    internal static RunEndOutput For(Func<string, string?> getEnv, RunEndProcess? process = null)
    {
        process ??= RunEndProcess.Current;
        // First of all, off CI too: whoever put the logger there wants to read these lines.
        if (RunEndFolder.ListeningTo(process, getEnv) is { } folder)
            return new RunEndOutput(folder.Leave, folder.Leave, _ => true) { PrintsIn = folder.PrintedIn };

        var ci = CiEnvironmentDetector.Detect(getEnv);
        if (process.InVsTest || ci == CiEnvironment.None)
            return new RunEndOutput(Console.WriteLine, Console.WriteLine, _ => false) { Unheard = process.InVsTest && ci == CiEnvironment.AzureDevOps ? NoLogger : null };
        if (!process.RunsTests)
            return new RunEndOutput(Console.WriteLine, Console.WriteLine, _ => true);

        // The .NET 10 SDK's `dotnet test` goes by the exit code, and a run can be told to give a passing one's.
        var failureShows = !process.IgnoresExitCode && string.IsNullOrEmpty(getEnv("TESTINGPLATFORM_EXITCODE_IGNORE"));
        return new RunEndOutput(RunEndStdout.Write, RunEndStdout.WriteCommand, failed => !process.UnderMsBuild && (!process.UnderDotnetTest || failed && failureShows));
    }

    private const string NoLogger =
        "Azure DevOps may hear nothing of this run: VSTest keeps most of what a test process prints, and Kronikol's logger, which passes it on, is not in this run. "
        + "The package adds it where the tests run through their project on a CI. Tested as an assembly they need it named, --logger:kronikol: after dotnet test Shop.Tests.dll, or in the VSTest task's other console options. "
        + "Where KronikolTestLogger is false, or run settings name TestAdapterLoadingStrategy or set DesignMode, a pipeline step has to post CiSummary.md and publish the reports.";

    /// <summary>A writer that is the step's stdout: a command's own, as <c>kronikol merge</c> has.</summary>
    internal static RunEndOutput To(Action<string> writeLine) => new(writeLine, writeLine, _ => true);

    /// <summary>
    /// Whether a CI command written here is known to reach the step, for a run that <paramref name="failed"/> or passed. The
    /// text says an artifact holds the reports only where the upload was heard. Under <c>vstest.console</c> it may be, from a
    /// failing MSTest run or at a higher verbosity, and so it may from a program MSBuild started, but nothing here can tell.
    /// </summary>
    internal bool Reaches(bool failed) => _reaches(failed);

    /// <summary>Writes one of Kronikol's own CI commands, as it is, on a line of its own.</summary>
    internal void Command(string command) => Attempt(_command, command);

    /// <summary>Writes text, a line or several, with anything in it a CI would act on broken (<see cref="BreakCommands"/>).</summary>
    internal void Say(string text) => Attempt(_say, BreakCommands(text));

    /// <summary>The same for text that belongs in the tests' own output and nowhere else: <see cref="Console.Out"/>, whoever holds it.</summary>
    internal static void Print(string text) => Attempt(Console.WriteLine, BreakCommands(text));

    private static void Attempt(Action<string> write, string text)
    {
        try
        {
            write(text);
        }
        catch (Exception)
        {
            try { Console.WriteLine(text); }
            catch (Exception) { /* there is nowhere left to say it */ }
        }
    }

    private static readonly string[] LoggingCommandMarkers = ["##[", "##vso["];

    /// <summary>
    /// <paramref name="text"/> with a blank put into whatever a CI reads as a command, which leaves it readable and no
    /// longer one: <c>##vso[</c>, which the Azure Pipelines agent finds anywhere in a line, and <c>##[</c>, GitHub's older
    /// form, found the same way, both in any case; and a <c>::</c> that starts a line once the blanks before it are dropped,
    /// as GitHub's runner drops them. A CR alone ends a line for both.
    /// </summary>
    internal static string BreakCommands(string text)
    {
        text = BreakLoggingCommands(text);
        if (!text.Contains("::", StringComparison.Ordinal))
            return text;

        var broken = new StringBuilder(text.Length + 4);
        var atStart = true;
        for (var i = 0; i < text.Length; i++)
        {
            broken.Append(text[i]);
            if (atStart && text[i] == ':' && i + 1 < text.Length && text[i + 1] == ':')
                broken.Append(' ');
            atStart = text[i] is '\r' or '\n' || atStart && char.IsWhiteSpace(text[i]);
        }

        return broken.ToString();
    }

    /// <summary>The two forms found anywhere in a line, for a caller that prints the text inside a line of its own.</summary>
    internal static string BreakLoggingCommands(string text)
    {
        foreach (var marker in LoggingCommandMarkers)
        {
            for (var at = text.IndexOf(marker, StringComparison.OrdinalIgnoreCase); at >= 0;
                 at = text.IndexOf(marker, at + 2, StringComparison.OrdinalIgnoreCase))
                text = text.Insert(at + 1, " ");
        }

        return text;
    }

    private sealed class Scope(RunEndOutput? previous) : IDisposable
    {
        public void Dispose() => Active.Value = previous;
    }
}
