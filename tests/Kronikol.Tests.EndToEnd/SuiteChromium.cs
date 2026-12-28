namespace Kronikol.Tests.EndToEnd;

/// <summary>
/// The one way the suite launches Chromium: headless, with the engine's CDN answered on this machine (<see cref="EngineMirror"/>).
/// </summary>
internal static class SuiteChromium
{
    private const string ResolverRules = "--host-resolver-rules=";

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
        ];
    }
}
