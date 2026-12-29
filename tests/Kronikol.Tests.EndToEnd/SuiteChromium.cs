namespace Kronikol.Tests.EndToEnd;

/// <summary>
/// The one way the suite launches Chromium: headless, with the engine's CDN answered on this machine (<see cref="EngineMirror"/>),
/// and on Linux without the background work it can lose a page's painting to (<see cref="DisableBestEffortTasks"/>).
/// </summary>
internal static class SuiteChromium
{
    private const string ResolverRules = "--host-resolver-rules=";

    /// <summary>
    /// Keeps Chromium on Linux from losing a page's painting. A page is painted in tiles, and the tiles its next frame needs are
    /// counted off by a task that waits for the last of them. Where that last one was begun as background work, and the browser's
    /// threads were all taken when it was done, the thread leaves without waking the one that would count
    /// (<c>CategorizedWorkerPoolJob::Run</c> in cc/raster/categorized_worker_pool.cc returns on <c>ShouldYield</c> and notifies
    /// nobody; in 147 and in the newest source of 2026-12-29 alike). The frame is never shown, no
    /// <c>requestAnimationFrame</c> runs again, and a script that scrolls meanwhile waits for that frame inside
    /// <c>scrollBy</c>, for ever.
    /// <para>
    /// A machine of four processors has three such threads, which the drawing engine's WebAssembly fills. With this switch no
    /// background work starts, so every tile is painted as the foreground work it turns into. On Windows and macOS background
    /// work has threads of its own, which are not asked to leave.
    /// </para>
    /// </summary>
    internal const string DisableBestEffortTasks = "--disable-best-effort-tasks";

    /// <summary>Launches Playwright's Chromium with <paramref name="args"/> beside the suite's own.</summary>
    public static Task<IBrowser> LaunchAsync(IPlaywright playwright, params string[] args) => LaunchAsync(playwright, null, args);

    /// <summary>As <see cref="LaunchAsync(IPlaywright, string[])"/>, without the arguments of Playwright's own in <paramref name="ignoreDefaultArgs"/>.</summary>
    public static Task<IBrowser> LaunchAsync(IPlaywright playwright, string[]? ignoreDefaultArgs, params string[] args) =>
        playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions { Headless = true, Args = Arguments(args), IgnoreDefaultArgs = ignoreDefaultArgs });

    /// <summary>Chromium keeps the last of two <c>--host-resolver-rules</c>, so a test's own rules and the mirror's go into one.</summary>
    internal static string[] Arguments(params string[] args)
    {
        var mirror = EngineMirror.Shared;
        var rules = args.Where(a => a.StartsWith(ResolverRules, StringComparison.Ordinal)).Select(a => a[ResolverRules.Length..]).Append(mirror.ResolverRule);
        return
        [
            .. args.Where(a => !a.StartsWith(ResolverRules, StringComparison.Ordinal)),
            ResolverRules + string.Join(", ", rules),
            "--ignore-certificate-errors-spki-list=" + mirror.CertificatePin,
            .. OperatingSystem.IsLinux() ? [DisableBestEffortTasks] : Array.Empty<string>(),
        ];
    }
}
