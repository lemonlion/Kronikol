using System.Runtime.InteropServices;

namespace Kronikol.History;

/// <summary>
/// What wrote a fragment, as the fragment names it (<c>net10.0 linux x64</c>): the runtime's major and minor version, the
/// operating system and the architecture of the test run, or of the tool where <c>kronikol ingest</c> made the run. It
/// tells apart the legs a matrix makes under one job's name, which hold the same scenarios, so <see cref="HistoryFold"/>
/// puts each leg's results at the same positions in every run (plans/HISTORY_SIZE_PLAN.md 5.1). No version of the
/// operating system: a runner's image moves on its own, and the leg is the same leg after it does.
/// </summary>
internal static class HistoryHost
{
    /// <summary>This process's host.</summary>
    public static string Current { get; } =
        FormattableString.Invariant($"net{Environment.Version.Major}.{Environment.Version.Minor} {System} {RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant()}");

    private static string System =>
        OperatingSystem.IsWindows() ? "windows"
        : OperatingSystem.IsLinux() ? "linux"
        : OperatingSystem.IsMacOS() ? "macos"
        : Environment.OSVersion.Platform.ToString().ToLowerInvariant();
}
