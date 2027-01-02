using System.Runtime.InteropServices;

namespace Kronikol.History;

/// <summary>
/// What wrote a fragment, as the fragment names it (<c>net10.0 linux x64</c>): the runtime's major and minor version, the
/// operating system and the architecture of the test run, or of the tool where <c>kronikol ingest</c> made the run. It
/// tells apart the legs a matrix makes under one job's name, which hold the same scenarios, so <see cref="HistoryFold"/>
/// puts each leg's results at the same positions in every run (plans/HISTORY_SIZE_PLAN.md 5.1). No version of the
/// operating system: a runner's image moves on its own, and the leg is the same leg after it does.
/// </summary>
internal static partial class HistoryHost
{
    /// <summary>This process's host.</summary>
    public static string Current => ForTests.Value ?? ThisProcess;

    /// <summary>
    /// What a run's tests ran on: this process's own, but for an ingest of a suite that says it ran on another, a node.js one, say. Until #231 the tool's own stood for those, so that two
    /// legs of a matrix on two versions of node looked alike, and a report was another process's than the fragment beside it.
    /// </summary>
    public static string OfTheRun(Reports.RunEnvironment? environment) =>
        environment is null || Of(environment.Os, environment.Runtime) is not { } said || IsOne(said, Current) ? Current : said;

    /// <summary>The host a test's run stands on, for the legs of a run that write into one folder.</summary>
    internal static readonly AsyncLocal<string?> ForTests = new();

    private static readonly string ThisProcess =
        FormattableString.Invariant($"net{Environment.Version.Major}.{Environment.Version.Minor} {System} {RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant()}");

    /// <summary>
    /// Whether two hosts can be one: the same runtime and system, and the same architecture where both say theirs, which a data file does not
    /// (<see cref="Of"/>). One that nothing says can be any.
    /// </summary>
    public static bool IsOne(string? one, string? other)
    {
        if (string.IsNullOrEmpty(one) || string.IsNullOrEmpty(other))
            return true;
        var (a, b) = (one.Split(' '), other.Split(' '));
        return a.Zip(b).All(parts => string.Equals(parts.First, parts.Second, StringComparison.Ordinal));
    }

    /// <summary>The host a data file's <c>environment</c> gives (<c>net10.0 linux</c>), or null where it says nothing.</summary>
    public static string? Of(string? os, string? runtime)
    {
        if (string.IsNullOrEmpty(runtime))
            return null;
        var version = Version().Match(runtime);
        var system = os is null ? "" : os.Contains("Windows", StringComparison.OrdinalIgnoreCase) ? "windows"
            : os.Contains("Darwin", StringComparison.OrdinalIgnoreCase) || os.Contains("macOS", StringComparison.OrdinalIgnoreCase) ? "macos" : "linux";
        return $"{(runtime.Contains("Framework", StringComparison.Ordinal) ? "netfx" : "net")}{(version.Success ? version.Value : runtime.Replace(' ', '-'))} {system}".TrimEnd();
    }

    [global::System.Text.RegularExpressions.GeneratedRegex(@"\d+\.\d+", global::System.Text.RegularExpressions.RegexOptions.CultureInvariant)]
    private static partial global::System.Text.RegularExpressions.Regex Version();

    private static string System =>
        OperatingSystem.IsWindows() ? "windows"
        : OperatingSystem.IsLinux() ? "linux"
        : OperatingSystem.IsMacOS() ? "macos"
        : Environment.OSVersion.Platform.ToString().ToLowerInvariant();
}
