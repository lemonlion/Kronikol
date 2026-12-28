namespace Kronikol.Reports;

/// <summary>
/// What Kronikol and its VSTest logger agree on: the logger makes a folder and names it in the environment its test hosts
/// inherit, says in it whose it is and how it prints, and each test host leaves its lines there in a file of its own, UTF-8
/// (plans/CI_DELIVERY_PLAN.md 5.1, 5.2). Compiled into both. A logger that an earlier package left in an output can still meet
/// a later Kronikol there, so a change to any of this takes a variable of another name.
/// </summary>
internal static class RunEndFolderFormat
{
    /// <summary>The variable that names the folder.</summary>
    internal const string Variable = "KRONIKOL_RUN_END";

    /// <summary>The file that lists the run's test assemblies by name, a line each, by which a test host knows it is one of them.</summary>
    internal const string SourcesFileName = "sources";

    /// <summary>The file with the code page the logger prints in, since a name in a command has to survive it.</summary>
    internal const string EncodingFileName = "encoding";

    /// <summary>The extension of a test host's own file.</summary>
    internal const string LinesExtension = ".txt";
}
