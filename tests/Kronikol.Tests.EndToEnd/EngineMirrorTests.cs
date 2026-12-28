using System.Text.Json;
using System.Text.RegularExpressions;

namespace Kronikol.Tests.EndToEnd;

/// <summary>
/// No test's drawing waits on the CDN: the browsers the suite launches get the engine from this machine
/// (<see cref="EngineMirror"/>), by the address the report names and through the report's own integrity check.
/// </summary>
[Collection(PlaywrightCollections.Diagrams)]
public class EngineMirrorTests(PlaywrightFixture fixture) : PlaywrightTestBase(fixture)
{
    [Fact]
    public async Task A_report_draws_with_the_engine_the_mirror_served_and_its_page_still_names_the_CDN()
    {
        var url = GenerateReport("EngineMirror.html");
        Assert.Contains(PinnedEngine.Cdn, ReportFileText.Read(new Uri(url).LocalPath), StringComparison.Ordinal);
        var addresses = new List<string>();
        var asked = new List<Task>();
        Page.Response += (_, response) =>
        {
            if (response.Url.StartsWith(PinnedEngine.Cdn, StringComparison.Ordinal))
                lock (asked)
                    asked.Add(Task.Run(async () =>
                    {
                        var address = await response.ServerAddrAsync();
                        lock (addresses) addresses.Add($"{response.Status} {address?.IpAddress}");
                    }));
        };

        await Page.GotoReportAsync(url);
        await ExpandFirstScenarioWithDiagram();
        await WaitForDiagramSvg();

        Task[] all;
        lock (asked) all = [.. asked];
        await Task.WhenAll(all);
        Assert.NotEmpty(addresses);
        Assert.All(addresses, a => Assert.Equal("200 127.0.0.1", a));
        var render = await Page.EvaluateAsync<JsonElement>("() => window.__kronikolRender");
        Assert.Equal("verified", render.GetProperty("engineIntegrity").GetString());
        Assert.Equal("verified", render.GetProperty("vizIntegrity").GetString());
        Assert.Null(EngineOutage);
    }

    [Theory]
    [InlineData("firefox")]
    [InlineData("webkit")]
    public async Task Firefox_and_WebKit_get_the_engine_from_the_mirror_too(string engine)
    {
        var url = GenerateReport($"EngineMirror_{engine}.html");
        await InEngineAsync(engine, async page =>
        {
            var before = EngineMirror.Shared.ServedTo(engine);
            await page.GotoReportAsync(url);
            await FoldAllAsync(page, "features", expand: true);
            await FoldAllAsync(page, "scenarios", expand: true);
            await page.EvaluateAsync("() => window._renderDiagramsInContainer(document.body)");
            await page.Locator("[data-diagram-type='plantuml'] svg:visible").First.WaitForAsync(new() { Timeout = 60000 });

            Assert.True(EngineMirror.Shared.ServedTo(engine) > before, $"{engine} drew with an engine the mirror did not serve");
            Assert.Equal("verified", await page.EvaluateAsync<string>("() => window.__kronikolRender.engineIntegrity"));
        });
    }

    [Fact]
    public async Task The_mirror_has_only_the_engines_files()
    {
        // a page of the origin the script tags and the fetch come from makes no difference here, so any page asks
        await Page.GotoAsync(ServePage("<!DOCTYPE html><title>asks</title>"));

        var answers = await Page.EvaluateAsync<int[]>(
            "async base => [ (await fetch(base + '/themes.js')).status, (await fetch(base + '/no-such-bundle.js')).status, (await fetch(new URL('/npm/marked', base))).status ]",
            PinnedEngine.Cdn);

        Assert.Equal([200, 404, 404], answers);
    }

    [Fact]
    public void A_tests_own_resolver_rules_are_kept_beside_the_mirrors()
    {
        var args = SuiteChromium.Arguments("--js-flags=--jitless", "--host-resolver-rules=MAP lan.test 127.0.0.1");

        Assert.Equal("--js-flags=--jitless", args[0]);
        Assert.Equal($"--host-resolver-rules=MAP lan.test 127.0.0.1, {EngineMirror.Shared.ResolverRule}", Assert.Single(args, a => a.StartsWith("--host-resolver-rules")));
    }

    [Fact]
    public void Every_Chromium_the_suite_launches_gets_the_mirror()
    {
        var tests = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", ".."));
        var launches = Directory.GetFiles(tests, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
            .Where(f => Path.GetFileName(f) is not "SuiteChromium.cs" and not "EngineMirrorTests.cs")
            .SelectMany(f => File.ReadLines(f).Select((line, i) => (Line: line, At: $"{Path.GetFileName(f)}:{i + 1}")))
            .Where(l => Regex.IsMatch(l.Line, @"\bChromium\s*\.\s*Launch"))
            .Select(l => l.At)
            .ToList();

        Assert.True(launches.Count == 0, "launched past SuiteChromium.LaunchAsync, so their pages ask the CDN for the engine: " + string.Join(", ", launches));
    }
}
