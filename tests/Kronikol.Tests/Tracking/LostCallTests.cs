using System.Net;
using System.Text.Json;
using Kronikol.Constants;
using Kronikol.Query;
using Kronikol.Reports;
using Kronikol.Sql;
using Kronikol.Tests.Reports;
using Kronikol.Tracking;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Kronikol.Tests.Tracking;

/// <summary>
/// The core's own trackers and a call they leave out of the scenario being served, because they cannot read the request
/// (#198, plans/TRACKER_VERDICTS_PLAN.md §5.3).
/// </summary>
[Collection(LostCallCollection.Name)]
public class LostCallTests
{
    private readonly string _service = $"Invites {Guid.NewGuid():N}";

    private static readonly Uri Address = new("http://projector.test/");

    [Fact]
    [Trait(LostCallContract.Trait, LostCallContract.Value)]
    public Task An_HTTP_call_is_said_and_one_whose_phase_is_not_tracked_is_not() =>
        LostCallContract.AssertKept($"TestTrackingMessageHandler ({_service})", tracksSetup => Send(new() { CallerName = _service, TrackDuringSetup = tracksSetup }));

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_HTTP_call_to_an_excluded_host_or_marked_to_be_ignored_would_not_have_been_shown_anyway(bool excluded)
    {
        var options = new TestTrackingMessageHandlerOptions { CallerName = _service };
        if (excluded) options.ExcludedHosts = [Address.Host];

        Assert.Empty(await LostCallContract.SaidOf(() => Send(options, ignored: !excluded)));
    }

    [Fact]
    [Trait(LostCallContract.Trait, LostCallContract.Value)]
    public Task A_message_is_said_and_one_whose_phase_is_not_tracked_is_not() =>
        LostCallContract.AssertKept($"MessageTracker ({_service})", tracksSetup => Publish(new() { ServiceName = _service, TrackDuringSetup = tracksSetup }));

    [Fact]
    public async Task A_message_is_its_requests_scenarios_with_no_trace_id_on_the_request()
    {
        // Every other tracker needs the name and the id alone; this one also asked for Kronikol's trace id, so a request sent by
        // anything that writes only the two was left to the fallbacks, and to nobody where there are none.
        Assert.Empty(await LostCallContract.SaidOf(() => Publish(new() { ServiceName = _service, UseHttpContextCorrelation = true }, new HttpContextAccessor())));

        var call = Assert.Single(RequestResponseLogger.RequestAndResponseLogs, l => l.CallerName == _service && l.Type == RequestResponseType.Request);
        Assert.Equal(AttributionSource.RequestHeader, call.AttributionSource);
        Assert.StartsWith("An invite is read", call.TestName, StringComparison.Ordinal);
        Assert.Equal(call.RequestResponseId, call.TraceId);
    }

    [Fact]
    public async Task A_message_tracker_that_reads_the_request_has_found_a_scenario()
    {
        TrackingComponentRegistry.Clear();
        MessageTrackerOptions options = new() { ServiceName = _service, UseHttpContextCorrelation = true };
        await Publish(options, new HttpContextAccessor());    // as the host starts
        await LostCallContract.Serve(() => Publish(options, new HttpContextAccessor()));

        Assert.DoesNotContain(DiagnosticPage.LinesAbout(_service), l => l.Heading == "Trackers That Found No Scenario for Any Call");
    }

    [Fact]
    [Trait(LostCallContract.Trait, LostCallContract.Value)]
    public async Task A_pair_logged_by_hand_is_said_by_its_service()
    {
        Task Log()
        {
            RequestResponseLogger.LogPair(HttpMethod.Get, Address, _service, "Caller");
            return Task.CompletedTask;
        }

        // What it finds in a test's own scope, with no request being served, says nothing of one that is.
        using (TestIdentityScope.Begin("An order is placed", "order-1")) await Log();
        Assert.StartsWith($"Warning: RequestResponseLogger.LogPair ({_service}) left calls out of 1 scenario(s) (", Assert.Single(await LostCallContract.SaidOf(Log)), StringComparison.Ordinal);
    }

    /// <summary>Most trackers take an accessor on their options. The two that do not say what they take, and that is done here.</summary>
    [Theory]
    [InlineData("a pair", "RequestResponseLogger.LogPair takes no accessor: pass it testInfoFetcher: TestInfoResolver.CreateHttpFallbackFetcher(new HttpContextAccessor(), CurrentTestInfo.Fetcher)")]
    [InlineData("a message", "A MessageTracker takes it as its second argument, new MessageTracker(options, new HttpContextAccessor()), and reads it only with UseHttpContextCorrelation = true on its options")]
    public async Task What_the_page_advises_is_what_the_tracker_takes_and_works(string of, string advice)
    {
        Func<(string Name, string Id)> suites = () => throw new InvalidOperationException("no test is running here");
        Assert.Empty(await LostCallContract.SaidOf(() =>
        {
            if (of == "a message") return Publish(new() { ServiceName = _service, UseHttpContextCorrelation = true }, new HttpContextAccessor());
            RequestResponseLogger.LogPair(HttpMethod.Get, Address, _service, _service, testInfoFetcher: TestInfoResolver.CreateHttpFallbackFetcher(new HttpContextAccessor(), suites));
            return Task.CompletedTask;
        }));
        Assert.Contains(RequestResponseLogger.RequestAndResponseLogs, l => l.CallerName == _service && l.TestName.StartsWith("An invite is read", StringComparison.Ordinal));

        var warned = "Calls Left Out by a Tracker That Could Not Read the Request";
        TrackingComponentRegistry.Clear();
        // Where nothing could read the request it is the same advice, under the list of those that found no scenario.
        if (of == "a message") await Publish(new() { ServiceName = _service });
        else RequestResponseLogger.LogPair(HttpMethod.Get, Address, _service, "Caller");
        Assert.Contains(advice, DiagnosticPage.Under("Trackers That Found No Scenario for Any Call"), StringComparison.Ordinal);
        TrackingComponentRegistry.Clear();
        await LostCallContract.Serve(() => Send(new() { CallerName = _service }));
        Assert.Contains("HttpContextAccessor = new HttpContextAccessor()", DiagnosticPage.Under(warned), StringComparison.Ordinal);
        Assert.DoesNotContain(advice, DiagnosticPage.Under(warned), StringComparison.Ordinal);

        await LostCallContract.Serve(() =>
        {
            if (of == "a message") return Publish(new() { ServiceName = _service });
            RequestResponseLogger.LogPair(HttpMethod.Get, Address, _service, "Caller");
            return Task.CompletedTask;
        });
        Assert.Contains(advice, DiagnosticPage.Under(warned), StringComparison.Ordinal);
    }

    /// <summary>dotnet test hides the console, and the diagnostic page is written only when asked for.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task What_a_scenario_lost_is_in_its_report_and_in_no_other(bool held)
    {
        var scenario = "";
        await using var services = new ServiceCollection().AddHttpClient(_service).AddHttpMessageHandler(() => new AnsweringInFront()).Services
            .TrackDependenciesForDiagrams(new TestTrackingMessageHandlerOptions { CallerName = _service }).BuildServiceProvider();
        await LostCallContract.Serve(async () =>
        {
            scenario = ServedRequest.Of(new HttpContextAccessor())!.Scenario!.Value.Id;
            await Send(new() { CallerName = _service });
            await services.GetRequiredService<IHttpClientFactory>().CreateClient(_service).GetAsync(Address, TestContext.Current.CancellationToken);
        });

        var folder = Directory.CreateTempSubdirectory("kronikol-lost").FullName;
        try
        {
            DefaultDiagramsFetcher.Reset();
            ReportGenerator.CreateStandardReportsWithDiagrams(DiagnosticPage.Holding(held ? scenario : "another test's"), DateTime.UtcNow.AddMinutes(-1), DateTime.UtcNow, new ReportConfigurationOptions
            {
                ReportsFolderPath = folder, InternalFlowTracking = false, GenerateComponentDiagram = false, GenerateSpecificationsReport = false, GenerateSpecificationsData = false
            });
            using var report = JsonDocument.Parse(ReportFile.ReadAny(Path.Combine(folder, "TestRunReport.json")));
            var said = (report.RootElement.TryGetProperty("diagnostics", out var all) ? all.EnumerateArray() : default)
                .Where(d => d.GetProperty("message").GetString()!.Contains(_service, StringComparison.Ordinal)).ToArray();

            if (!held)
            {
                Assert.Empty(said);
                return;
            }
            Assert.All(said, d => Assert.Equal(("UnattributedInteractions", scenario), (d.GetProperty("kind").GetString(), d.GetProperty("scenarioId").GetString())));
            Assert.Collection(said.Select(d => d.GetProperty("message").GetString()),
                m => Assert.Matches($"^1 HTTP client\\(s\\) sent requests and none reached Kronikol's handler.*Make a stub the client's primary handler", m),
                m => Assert.Matches($"^TestTrackingMessageHandler \\({_service}\\) left calls out of 1 scenario\\(s\\).*Set HttpContextAccessor = new HttpContextAccessor\\(\\) on its options", m));

            // Wherever the run's diagnostics are read: the labs page, the service's card and kronikol query.
            Assert.Contains($"HTTP client(s) sent requests and none reached Kronikol's handler, so no diagram shows them: {_service} (1)",
                WebUtility.HtmlDecode(ReportHtml.Read(Path.Combine(folder, "TestRunReport.labs.html"))), StringComparison.Ordinal);
            using var card = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, "service.json")));
            Assert.Contains("UnattributedInteractions", card.RootElement.GetProperty("run").GetProperty("degraded").GetRawText(), StringComparison.Ordinal);
            using var answer = new StringWriter();
            Assert.Equal(0, QueryCommand.Run(["summary", folder, "--json"], answer, TextWriter.Null));
            Assert.Contains($"so no diagram shows them: {_service} (1)", answer.ToString(), StringComparison.Ordinal);
        }
        finally
        {
            DefaultDiagramsFetcher.Reset();
            Directory.Delete(folder, recursive: true);
        }
    }

    /// <summary>The report is all its reader may have, so an entry says what to do, by what that tracker takes.</summary>
    [Theory]
    [InlineData("a call", "Set HttpContextAccessor = new HttpContextAccessor() on its options, or call AddTestTrackingContextPropagation() in the host.")]
    [InlineData("a message", "Give it an accessor, new MessageTracker(options, new HttpContextAccessor()), with UseHttpContextCorrelation = true on its options.")]
    [InlineData("a pair", "Pass it testInfoFetcher: TestInfoResolver.CreateHttpFallbackFetcher(new HttpContextAccessor(), CurrentTestInfo.Fetcher).")]
    public async Task An_entry_says_what_to_do_and_names_the_scenario_only_where_it_is_ones_alone(string of, string remedy)
    {
        TrackingComponentRegistry.Clear();
        List<string> scenarios = [];

        await Lose();
        Assert.Equal((remedy, scenarios[0]), (Entry().Remedy, Entry().ScenarioId));
        await Lose();
        Assert.Equal((remedy, null), (Entry().Remedy, Entry().ScenarioId));

        Task<string> Lose() => LostCallContract.Serve(() =>
        {
            scenarios.Add(ServedRequest.Of(new HttpContextAccessor())!.Scenario!.Value.Id);
            if (of == "a call") return Send(new() { CallerName = _service });
            if (of == "a message") return Publish(new() { ServiceName = _service });
            RequestResponseLogger.LogPair(HttpMethod.Get, Address, _service, "Caller");
            return Task.CompletedTask;
        });

        TrackerReview.Loss Entry() =>
            Assert.Single(TrackerReview.Of(TrackingComponentRegistry.GetRegisteredComponents(), [], []).Losses(), l => l.Said.Contains(_service, StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_lookup_of_the_suites_own_says_nothing_as_nobody_knows_what_becomes_of_it() =>
        Assert.Empty(await LostCallContract.SaidOf(() =>
        {
            Assert.Null(TestInfoResolver.Resolve(null, (Func<(string, string)>?)null));
            Assert.Null(TestInfoResolver.Resolve(null, (Func<(string, string)?>?)null));
            return Task.CompletedTask;
        }));

    [Fact]
    public async Task With_background_calls_captured_the_call_is_recorded_as_nobodys_and_still_said()
    {
        RequestResponseLogger.CaptureBackground = true;
        try
        {
            Assert.Single(await LostCallContract.SaidOf(() => Send(new() { CallerName = _service })));
            Assert.Contains(RequestResponseLogger.RequestAndResponseLogs, l => l.CallerName == _service && l.TestId == TestIdentityScope.UnknownTestId);
        }
        finally
        {
            RequestResponseLogger.CaptureBackground = false;
        }
    }

    /// <summary>With background calls captured, a host stamps nobody's identity on what it sends, so the next host is served a request that names one.</summary>
    [Fact]
    public async Task A_request_sent_for_nobody_names_no_scenario_to_lose_a_call_of()
    {
        await Serve(async () =>
        {
            await Send(new() { CallerName = _service });
            await using var services = new ServiceCollection().AddHttpClient(_service).AddHttpMessageHandler(() => new AnsweringInFront()).Services
                .TrackDependenciesForDiagrams(new TestTrackingMessageHandlerOptions { CallerName = _service }).BuildServiceProvider();
            await services.GetRequiredService<IHttpClientFactory>().CreateClient(_service).GetAsync(Address, TestContext.Current.CancellationToken);
        });

        Assert.DoesNotContain(DiagnosticPage.LinesAbout(_service), l => l.Warns || l.Text.Contains('⚠'));

        static async Task Serve(Func<Task> call)
        {
            var context = new DefaultHttpContext();
            context.Request.Headers[TestTrackingHttpHeaders.CurrentTestNameHeader] = TestIdentityScope.UnknownTestName;
            context.Request.Headers[TestTrackingHttpHeaders.CurrentTestIdHeader] = TestIdentityScope.UnknownTestId;
            new HttpContextAccessor().HttpContext = context;
            await call();
        }
    }

    [Fact]
    public async Task The_inner_tracker_of_a_wrapped_connection_is_named_by_the_connection_and_listed_beside_it_nowhere()
    {
        var wrapped = $"TrackingSomeConnection ({_service})";
        ITrackingComponent[] components = [new Connection(wrapped), new Inner(new Options { ServiceName = _service }, wrapped)];

        Assert.StartsWith($"Warning: {wrapped} left calls out", Assert.Single(await LostCallContract.SaidOf(() => { ((Inner)components[1]).Run(); return Task.CompletedTask; })), StringComparison.Ordinal);

        var line = Assert.Single(ReportDiagnostics.Analyse([], [new Feature { DisplayName = "Invites" }], false, false, null, [components[0], new Inner(new Options { ServiceName = _service }, wrapped)]),
            l => l.StartsWith("Info:", StringComparison.Ordinal));
        Assert.StartsWith($"Info: 1 tracker(s) saw no call: {wrapped}.", line, StringComparison.Ordinal);
        Assert.DoesNotContain("InnerTracker", DiagnosticPage.Html(components: components), StringComparison.Ordinal);
    }

    private static async Task Send(TestTrackingMessageHandlerOptions options, bool ignored = false)
    {
        using var client = new HttpClient(new TestTrackingMessageHandler(options) { InnerHandler = new LostCallContract.Answering() });
        using var request = new HttpRequestMessage(HttpMethod.Get, Address);
        if (ignored) request.Headers.Add(TestTrackingHttpHeaders.Ignore, "true");
        await client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    private static Task Publish(MessageTrackerOptions options, IHttpContextAccessor? accessor = null)
    {
        options.CallerName = options.ServiceName;
        new MessageTracker(options, accessor).TrackSendMessage("Kafka", "Orders", new Uri("kafka://orders"), new { id = 1 });
        return Task.CompletedTask;
    }

    private sealed class AnsweringInFront : DelegatingHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent("{}"), RequestMessage = request });
    }

    private sealed record Options : SqlTrackingOptionsBase;

    private sealed class Inner(SqlTrackingOptionsBase options, string partOf) : SqlDiagnosticTracker(options)
    {
        public override string ComponentName => "InnerTracker";
        internal override string PartOf => partOf;
        public void Run() => LogRequest("select 1", "localhost", "orders");
    }

    private sealed class Connection(string name) : ITrackingComponent
    {
        public string ComponentName => name;
        public bool WasInvoked => false;
        public int InvocationCount => 0;
    }
}
