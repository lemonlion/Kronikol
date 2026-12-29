using System.Text.RegularExpressions;

namespace Kronikol.Tests.EndToEnd;

/// <summary>
/// The wait for a page to be at an address. Playwright's own, <c>WaitForURLAsync</c>, asks whether the page has loaded and only
/// then listens for its load, while the events come in on another thread: a load between the two is missed, and the wait runs out
/// on a page that is there and complete. Measured on 2026-12-28 with Playwright 1.59.0, clicking a link and then waiting: 9 missed
/// of 806, and 10 of 807 told to wait for the commit alone, which it takes for the load where the page is there already. One was
/// CI's (<c>BDDfyPageLinkTests</c>, job 162042190352). The suite's own wait listens first, and missed none of 807.
/// </summary>
[Collection(PlaywrightCollections.Reports)]
public class AddressWaitTests : PlaywrightTestBase
{
    public AddressWaitTests(PlaywrightFixture fixture) : base(fixture) { }

    private string Written(string name, string body = "")
    {
        var path = Path.Combine(TempDir, name);
        File.WriteAllText(path, $"<!DOCTYPE html><html><head><title>{name}</title></head><body>{body}</body></html>");
        return new Uri(path).AbsoluteUri;
    }

    [Fact]
    public async Task A_page_that_is_there_already_is_not_waited_for()
    {
        var url = Written("there.html");
        await Page.GotoAsync(url);

        await Page.WaitForURLReportAsync(url, new() { Timeout = 5000 });
        await Page.WaitForURLReportAsync(new Regex("there\\.html$"), new() { Timeout = 5000 });
        await Page.WaitForURLReportAsync(u => u.EndsWith("there.html", StringComparison.Ordinal), new() { Timeout = 5000 });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_page_that_comes_later_has_loaded_when_the_wait_is_over(bool startedBeforeTheClick)
    {
        var next = Written("next.html", "<script>window.addEventListener('load', () => { window.loaded = true; });</script>");
        await Page.GotoAsync(Written("first.html", $"<a href=\"{next}\">on</a>"));

        var waiting = startedBeforeTheClick ? Page.WaitForURLReportAsync(next, new() { Timeout = 15000 }) : null;
        await Page.Locator("a").ClickAsync();
        await (waiting ?? Page.WaitForURLReportAsync(next, new() { Timeout = 15000 }));

        Assert.True(await Page.EvaluateAsync<bool>("() => window.loaded === true"));
    }

    [Fact]
    public async Task A_place_in_the_same_page_is_an_address_of_its_own()
    {
        var url = Written("places.html", "<a href=\"#there\">on</a>");
        await Page.GotoAsync(url);
        await Page.Locator("a").ClickAsync();

        await Page.WaitForURLReportAsync(url + "#there", new() { Timeout = 15000 });
    }

    [Fact]
    public async Task A_page_that_never_comes_fails_the_wait_with_where_the_page_is()
    {
        var url = Written("stays.html");
        await Page.GotoAsync(url);

        var error = await Assert.ThrowsAsync<TimeoutException>(() => Page.WaitForURLReportAsync(new Regex("elsewhere"), new() { Timeout = 500 }));

        Assert.Contains("500 ms", error.Message, StringComparison.Ordinal);
        Assert.Contains(url, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void No_test_waits_for_a_load_with_Playwrights_own_wait()
    {
        var directory = Path.GetDirectoryName(SourcePath())!;
        var own = Directory.EnumerateFiles(directory, "*.cs", SearchOption.AllDirectories)
            .Where(file => !file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") &&
                           !file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}") &&
                           Path.GetFileName(file) != "AddressWaitTests.cs")
            .SelectMany(file => File.ReadLines(file).Select((line, index) => (file, line, index)))
            .Where(l => Regex.IsMatch(l.line, @"\.(WaitForURLAsync|WaitForLoadStateAsync|WaitForNavigationAsync|RunAndWaitForNavigationAsync)\("))
            .Select(l => $"{Path.GetFileName(l.file)}:{l.index + 1}")
            .ToList();

        Assert.True(own.Count == 0, "Use WaitForURLReportAsync, or wait for what the page shows: " + string.Join(", ", own));
    }

    private static string SourcePath([System.Runtime.CompilerServices.CallerFilePath] string path = "") => path;
}
