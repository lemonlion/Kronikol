using System.Globalization;
using System.Reflection;
using Kronikol.History;

namespace Kronikol.Reports;

/// <summary>
/// The name of the test suite a run belongs to — the thing that separates two projects which both have a
/// feature called <c>Cake</c> and a scenario called <c>Order a cake</c>, in a merged report and in the
/// history ledger, whose runs are kept by suite.
///
/// <para><b>Why it has to be resolved rather than read.</b> Nothing on the model carried a suite:
/// <see cref="Feature"/> has a display name, an endpoint and its scenarios; <see cref="Scenario"/> has no
/// project or assembly field; and the only "suite" elsewhere in the codebase is CTRF's, which is defined
/// as the feature name again and so adds no discrimination. The report title is no better — it defaults
/// to the literal string <c>Test Run Report</c> for most projects.</para>
///
/// <para><b>What it uses, and why that and not something else.</b> The test assembly is the one thing that
/// is genuinely per-suite, stable across runs, and present at generation time. It is not
/// <c>Assembly.GetEntryAssembly()</c>: under VSTest that is <c>testhost</c>, which is the same string for
/// every project and would scope nothing. It is not <c>GetCallingAssembly</c> either — the generation is
/// reached through eighteen adapter entry points and, for the LightBDD adapters, through a framework
/// callback where the test assembly is not on the stack at all. Nor is it the one <c>*.deps.json</c> in the
/// output directory, which is what it was until #194: the build puts one there for every project the test
/// project references (Microsoft.AspNetCore.Mvc.Testing's targets do, and reach a consumer through this
/// package), so a project that referenced another had no suite. What <i>is</i> reliable is the file the
/// process was started with. The .NET host names it first in <c>APP_CONTEXT_DEPS_FILES</c>: VSTest starts
/// every test assembly with its own (<c>--depsfile</c>), and a program that runs its own tests with the
/// program's.</para>
///
/// <para><b>It degrades to nothing rather than to a guess.</b> Where no host says and the output directory
/// is ambiguous, the suite is null, and <see cref="ScenarioStableId.Compute"/> then produces exactly the id
/// it produced before suites existed. A wrong suite would silently re-key every scenario in the run; an
/// absent one is said, as runs recorded with none share one history.</para>
/// </summary>
public static class RunSuite
{
    private const string DepsExtension = ".deps.json";

    /// <summary>The property the .NET host lists a process's <c>.deps.json</c> files in: the program's own first, then its frameworks'.</summary>
    private const string HostDepsFiles = "APP_CONTEXT_DEPS_FILES";

    private static readonly Lazy<Answer> Probed = new(Probe);

    /// <summary>What the process is taken to say in the flow that sets it, for the facts about a run whose suite is newly found.</summary>
    internal static readonly AsyncLocal<Answer?> AnswerForTests = new();

    private static Answer Said => AnswerForTests.Value ?? Probed.Value;

    /// <summary>What a process says of its suite.</summary>
    /// <param name="Name">The suite, or null.</param>
    /// <param name="NameBefore">The one the releases before #194 found in the same place.</param>
    /// <param name="DepsFiles">The names of the <c>.deps.json</c> files in the output directory.</param>
    /// <param name="EntryAssembly">The entry assembly's name.</param>
    internal sealed record Answer(string? Name, string? NameBefore, IReadOnlyList<string> DepsFiles, string? EntryAssembly);

    /// <summary>
    /// The suite for this run: <see cref="ReportConfigurationOptions.SuiteName"/> when the caller set it,
    /// otherwise the probed test-assembly name, otherwise null.
    /// </summary>
    public static string? Resolve(ReportConfigurationOptions? options) =>
        !string.IsNullOrWhiteSpace(options?.SuiteName) ? options!.SuiteName!.Trim() : Said.Name;

    /// <summary>The probed value on its own, for callers that have no options in hand.</summary>
    public static string? Current => Said.Name;

    /// <summary>
    /// Whether <paramref name="suite"/> is this process's and no release before #194 found it: the runs the project recorded until now
    /// carry no suite, and their scenarios' ids were computed without one, so this run says what its own were then (#194).
    /// </summary>
    internal static bool IsNewlyFound(string? suite) => IsNewlyFound(suite, Said);

    /// <summary>
    /// The release that first finds <paramref name="suite"/>, for a run whose suite no earlier one found and that nobody set: what the run's data
    /// file says beside it. Null for any other, a suite set by hand among them: its ids are the host's choice, and were those from the first
    /// run it was set for.
    /// </summary>
    internal static string? FoundSince(ReportConfigurationOptions options, string? suite) =>
        string.IsNullOrWhiteSpace(options.SuiteName) && IsNewlyFound(suite) ? HistoryFormat.SuitesFoundSince.ToString() : null;

    /// <inheritdoc cref="IsNewlyFound(string?)"/>
    internal static bool IsNewlyFound(string? suite, Answer answer) =>
        answer is { Name: { } found, NameBefore: null } && string.Equals(suite, found, StringComparison.Ordinal);

    /// <summary>What to tell a person whose run has no suite: why none was found, what it costs, and what to set.</summary>
    internal static string NoSuiteFound() => NoSuiteFound(Said);

    /// <inheritdoc cref="NoSuiteFound()"/>
    internal static string NoSuiteFound(Answer answer) =>
        "no suite was found for this run: its output folder holds "
        + (answer.DepsFiles.Count == 0
            ? $"no {DepsExtension} file"
            : $"{answer.DepsFiles.Count.ToString(CultureInfo.InvariantCulture)} {DepsExtension} files and {answer.EntryAssembly ?? "the process"} was started with none of them")
        + ". It shares its history with every other run recorded without one, so a test of the same name in another project reads as this one's. "
        + $"Set {nameof(ReportConfigurationOptions)}.{nameof(ReportConfigurationOptions.SuiteName)} to the test project's name.";

    private static Answer Probe()
    {
        string[] files;
        try
        {
            var directory = AppContext.BaseDirectory;
            files = string.IsNullOrEmpty(directory) || !Directory.Exists(directory) ? [] : Directory.GetFiles(directory, "*" + DepsExtension);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            files = [];
        }

        // An assembly inside a program published as one file has no path.
        var entry = Assembly.GetEntryAssembly();
        return Look(files.Select(NameOf).ToArray(), AppContext.GetData(HostDepsFiles) as string, entry?.GetName().Name, bundled: entry is { Location.Length: 0 });
    }

    /// <summary>What the process says of its suite now, and what it said to the releases before #194.</summary>
    internal static Answer Look(IReadOnlyList<string> depsFiles, string? hostDepsFiles, string? entryAssembly, bool bundled) =>
        new(Find(depsFiles, hostDepsFiles, entryAssembly, bundled), FindAsOf5352(depsFiles, entryAssembly), depsFiles, entryAssembly);

    /// <summary>
    /// The suite of a process, from the names of the <c>.deps.json</c> files in its base directory, the host's list of the ones it was
    /// started with, and its entry assembly.
    /// </summary>
    internal static string? Find(IReadOnlyList<string> depsFiles, string? hostDepsFiles, string? entryAssembly, bool bundled)
    {
        // Under VSTest the test assembly's; in a program that runs its own tests, the program's.
        if (StartedWith(depsFiles, hostDepsFiles) is { } started)
            return started;

        // A program published as one file carries its own inside it, and the host lists only its frameworks'. What lies beside it
        // belongs to a project it references, so a single one there was read as the program's until #194.
        if (bundled && Suite(entryAssembly) is { } program)
            return program;

        return FindAsOf5352(depsFiles, entryAssembly);
    }

    /// <summary>
    /// The first file of the host's list when it is one of <paramref name="depsFiles"/>, by its name there: the list has the path as it was
    /// typed, and a name typed in another case, on a file system that ignores it, would be another suite.
    /// </summary>
    private static string? StartedWith(IReadOnlyList<string> depsFiles, string? hostDepsFiles)
    {
        // ';' on every operating system: how the host writes the list (hostpolicy_context.cpp) and Microsoft.Extensions.DependencyModel
        // reads it (DependencyContextPaths.cs).
        var first = hostDepsFiles?.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault();
        if (first is null || !first.EndsWith(DepsExtension, StringComparison.OrdinalIgnoreCase))
            return null;
        var name = NameOf(first);
        return Suite(depsFiles.FirstOrDefault(file => string.Equals(file, name, StringComparison.Ordinal))
                     ?? depsFiles.FirstOrDefault(file => string.Equals(file, name, StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>
    /// What was found until #194, frozen: the only file there, else the entry assembly. Still the answer in a host that says nothing
    /// better, so a suite found until now keeps its name, and what tells a run whose suite is newly found (<see cref="IsNewlyFound(string?)"/>).
    /// </summary>
    internal static string? FindAsOf5352(IReadOnlyList<string> depsFiles, string? entryAssembly) =>
        Suite(depsFiles.Count == 1 ? depsFiles[0] : entryAssembly);

    private static string NameOf(string depsFile) => Path.GetFileName(depsFile)[..^DepsExtension.Length];

    /// <summary><paramref name="name"/>, or null when it is empty or names no suite.</summary>
    private static string? Suite(string? name) => string.IsNullOrEmpty(name) || IsNotASuite(name) ? null : name;

    /// <summary>
    /// Names that are never a suite. The runners are rejected because they are the same string for every
    /// project, which is the one thing a suite must not be. Kronikol's own tool is rejected for a
    /// different reason: <c>kronikol ingest</c> and <c>kronikol merge</c> run in the tool's directory, and
    /// scoping an ingested run's ids to <c>Kronikol.Tool</c> would key every capture ever replayed to the
    /// program that replayed it.
    /// </summary>
    internal static bool IsNotASuite(string name) =>
        name is "testhost" or "testhost.x86" or "dotnet" or "vstest.console" or "ReSharperTestRunner"
            or "Kronikol.Tool";
}
