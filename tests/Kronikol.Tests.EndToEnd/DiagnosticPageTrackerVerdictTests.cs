using Kronikol.Constants;
using Kronikol.Reports;
using Kronikol.Tracking;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;

namespace Kronikol.Tests.EndToEnd;

/// <summary>
/// The trackers' part of <c>DiagnosticReport.html</c>, painted (#198, plans/TRACKER_VERDICTS_PLAN.md section 6.1): a call a scenario
/// made that no tracker recorded is in the warning's colour, and a client nobody used is in the page's own.
/// </summary>
// Reads the process-wide component registry but runs no report pipeline; every line it looks for holds a name of its own.
[Collection(PlaywrightCollections.Reports)]
public class DiagnosticPageTrackerVerdictTests : PlaywrightTestBase
{
    private const string Warning = "rgb(180, 83, 9)";
    private const string Plain = "rgb(51, 51, 51)";

    private readonly string _api = "Invites API " + Guid.NewGuid().ToString("N")[..8];

    public DiagnosticPageTrackerVerdictTests(PlaywrightFixture fixture) : base(fixture) { }

    [Fact]
    public async Task What_a_scenario_lost_is_painted_as_a_warning_and_an_unused_client_is_not()
    {
        await using var services = new ServiceCollection()
            .AddHttpClient("Unused").Services
            .AddHttpClient("Stubbed").AddHttpMessageHandler(() => new Answering()).Services
            .TrackDependenciesForDiagrams(new TestTrackingMessageHandlerOptions { CallerName = _api })
            .BuildServiceProvider();
        var clients = services.GetRequiredService<IHttpClientFactory>();
        clients.CreateClient("Unused");
        await WhileServing("An invite is read", async () =>
        {
            await clients.CreateClient("Stubbed").GetAsync("http://projector.test/", TestContext.Current.CancellationToken);
            new MessageTracker(new MessageTrackerOptions { ServiceName = _api }).TrackSendMessage("Kafka", "Orders", new Uri("kafka://orders"), new { id = 1 });
        });

        await OpenDiagnosticPage();

        await ExpectListed("⚠ HTTP Clients Whose Requests Never Reached Kronikol's Handler", $"Stubbed, in TestTrackingMessageHandler ({_api}): 1 sent, none seen; 1 missing from 1 scenario(s): An invite is read", Warning);
        await ExpectListed("⚠ Calls Left Out by a Tracker That Could Not Read the Request", $"MessageTracker ({_api}), which holds no accessor, in 1 scenario(s): An invite is read", Warning);
        await ExpectListed("Trackers That Saw No Call", $"TestTrackingMessageHandler ({_api}): HTTP clients built and sent no request: Unused", Plain);

        // The accessor's cell warns where the tracker lost a call, and is a plain count beside the one that lost none.
        await Expect(Row($"MessageTracker ({_api})").Locator("td").Last.Locator("span")).ToHaveCSSAsync("color", Warning);
        await Expect(Row($"TestTrackingMessageHandler ({_api}) (2 instances)").Locator(":scope > td").Last).ToHaveTextAsync("2 of 2");
    }

    [Fact]
    public async Task A_callers_clients_open_as_a_table_of_what_each_was_sent_and_what_came_through()
    {
        await using var services = new ServiceCollection()
            .AddHttpClient("Cached").AddHttpMessageHandler(() => new AnsweringAfterTheFirst()).ConfigurePrimaryHttpMessageHandler(() => new Transport()).Services
            .TrackDependenciesForDiagrams(new TestTrackingMessageHandlerOptions { CallerName = _api })
            .BuildServiceProvider();
        await WhileServing("An invite is read", async () =>
        {
            for (var i = 0; i < 3; i++)
                await services.GetRequiredService<IHttpClientFactory>().CreateClient("Cached").GetAsync("http://projector.test/", TestContext.Current.CancellationToken);
        });

        await OpenDiagnosticPage();

        var row = Row($"TestTrackingMessageHandler ({_api}) (1 instance)");
        var cells = row.Locator("table tr").Nth(1).Locator("td");
        await Expect(cells.First).ToBeHiddenAsync();
        await row.Locator("summary").ClickAsync();
        await Expect(row.Locator("table th")).ToHaveTextAsync(["HTTP client", "Built", "Requests sent", "Seen by Kronikol"]);
        await Expect(cells).ToHaveTextAsync(["Cached", "1", "3", "1"]);
        await Expect(cells.First).ToBeVisibleAsync();
    }

    /// <summary>The Tracking Components row that is headed <paramref name="component"/>, its instances counted where it lists them.</summary>
    private ILocator Row(string component) => Page.Locator("tr", new() { Has = Page.GetByText(component, new() { Exact = true }) });

    private async Task ExpectListed(string heading, string line, string colour)
    {
        var title = Page.Locator("h3", new() { HasTextString = heading });
        await Expect(title).ToHaveCSSAsync("color", colour);
        await Expect(Page.Locator("li", new() { HasTextString = line })).ToBeVisibleAsync();
        // The line stands under that heading: it is in the first list after it.
        await Expect(title.Locator("xpath=following-sibling::ul[1]/li", new() { HasTextString = line })).ToHaveCountAsync(1);
    }

    /// <summary>Runs <paramref name="call"/> as a host does while it serves a request of a scenario; what it sets in its flow is undone when it returns.</summary>
    private static async Task WhileServing(string scenario, Func<Task> call)
    {
        var context = new DefaultHttpContext();
        context.Request.Headers[TestTrackingHttpHeaders.CurrentTestNameHeader] = scenario;
        context.Request.Headers[TestTrackingHttpHeaders.CurrentTestIdHeader] = Guid.NewGuid().ToString();
        new HttpContextAccessor().HttpContext = context;
        await call();
    }

    private async Task OpenDiagnosticPage()
    {
        var runDirectory = Path.Combine(TempDir, "run");
        Directory.CreateDirectory(runDirectory);
        using (ReportGenerator.ScopeReportsDirectory(runDirectory))
            DiagnosticReportGenerator.Generate([], [], new ReportConfigurationOptions());

        await Page.GotoReportAsync(new Uri(Path.Combine(runDirectory, "DiagnosticReport.html")).AbsoluteUri);
        await Page.Locator("h2", new() { HasTextString = "Tracking Components" }).WaitForAsync();
    }

    private sealed class Transport : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromResult(Ok());
    }

    private sealed class Answering : DelegatingHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromResult(Ok());
    }

    private sealed class AnsweringAfterTheFirst : DelegatingHandler
    {
        private int _asked;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Interlocked.Increment(ref _asked) == 1 ? base.SendAsync(request, cancellationToken) : Task.FromResult(Ok());
    }

    private static HttpResponseMessage Ok() => new(System.Net.HttpStatusCode.OK) { Content = new StringContent("{}") };
}
