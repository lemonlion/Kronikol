using System.Globalization;
using System.Text;

namespace Kronikol.Reports;

/// <summary>
/// The folder Kronikol's VSTest logger prints from when the run is over (<see cref="RunEndFolderFormat"/>). The logger runs in
/// <c>vstest.console</c>, whose stdout is the step's, where a test host's is kept: what is left here is heard.
/// </summary>
internal sealed class RunEndFolder
{
    private readonly object _gate = new();
    private readonly string _file;

    private RunEndFolder(string folder, Encoding printedIn)
    {
        _file = Path.Combine(folder, $"{Environment.ProcessId}-{Guid.NewGuid():N}{RunEndFolderFormat.LinesExtension}");
        PrintedIn = printedIn;
    }

    /// <summary>What the logger prints in: its console need not be this process's.</summary>
    internal Encoding PrintedIn { get; }

    /// <summary>
    /// The folder of the logger that listens to <paramref name="process"/>, or null. A program a test starts inherits the
    /// variable and is not one of the run's test hosts: the folder lists the run's test assemblies, and one of them has to lie
    /// where this process's own do. By name, since a whole path would miss a short (<c>RUNNER~1</c>) or a linked one in silence.
    /// </summary>
    internal static RunEndFolder? ListeningTo(RunEndProcess process, Func<string, string?> getEnv)
    {
        try
        {
            if (getEnv(RunEndFolderFormat.Variable) is not { Length: > 0 } folder
                || !File.ReadLines(Path.Combine(folder, RunEndFolderFormat.SourcesFileName))
                    .Any(name => name.Length > 0 && File.Exists(Path.Combine(process.BaseDirectory, Path.GetFileName(name)))))
                return null;
            return new RunEndFolder(folder, EncodingOf(folder));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>Leaves <paramref name="text"/> and a line break to be printed. Throws what the file system throws.</summary>
    internal void Leave(string text)
    {
        lock (_gate)
            File.AppendAllText(_file, text + "\n");
    }

    private static Encoding EncodingOf(string folder)
    {
        var file = Path.Combine(folder, RunEndFolderFormat.EncodingFileName);
        if (!File.Exists(file) || !int.TryParse(File.ReadAllText(file), NumberStyles.None, CultureInfo.InvariantCulture, out var codePage))
            return Console.OutputEncoding;
        try
        {
            // The provider has the code pages .NET leaves out, 437 and 850 among them, and not the ones it has.
            return CodePagesEncodingProvider.Instance.GetEncoding(codePage) ?? Encoding.GetEncoding(codePage);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException)
        {
            // One that .NET has nothing for. The logger is there all the same, and these letters every console has.
            return Encoding.ASCII;
        }
    }
}
