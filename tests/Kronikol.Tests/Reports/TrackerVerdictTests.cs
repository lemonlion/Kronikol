using System.Net;
using System.Reflection;
using System.Reflection.Emit;
using System.Text.RegularExpressions;
using Kronikol.Constants;
using Kronikol.Extensions.BigQuery;
using Kronikol.Reports;
using Kronikol.Tests.Tracking;
using Kronikol.Tracking;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Http;
using Microsoft.Extensions.Logging;

namespace Kronikol.Tests.Reports;

/// <summary>
/// What a run says of its trackers, on the console and on DiagnosticReport.html (#198, plans/TRACKER_VERDICTS_PLAN.md): a tracker
/// nothing went through is a fact, and a warning is for a call of a scenario's that no tracker recorded. Each fact runs a real host
/// and reads both surfaces, and only for its own service's name, as the registry is the process's.
/// </summary>
[Collection(LostCallCollection.Name)]
public class TrackerVerdictTests
{
    private static readonly AsyncLocal<(string, string)?> Test = new();
    private static readonly Func<(string Name, string Id)> Fetch = () => Test.Value ?? throw new InvalidOperationException("no test is running here");

    private readonly string _api = $"Invites API {Guid.NewGuid():N}";
    private readonly string _scenario = $"An invite is read {Guid.NewGuid():N}";
    private readonly string _testId = Guid.NewGuid().ToString();

    private string Tracker => $"TestTrackingMessageHandler ({_api})";

    // ─── a client nobody used ──────────────────────────────────

    [Fact]
    public async Task A_client_no_scenario_uses_is_named_and_nothing_is_called_wrong()
    {
        await Serve(s => { s.AddHttpClient<ProjectorClient>(); s.AddHttpClient<TokenClient>(); },
            sp => { sp.GetRequiredService<ProjectorClient>(); sp.GetRequiredService<TokenClient>(); return Task.CompletedTask; });

        Assert.Contains(Page(), l => l is { Warns: false, Heading: "Trackers That Saw No Call" } && l.Text == $"{Tracker}: HTTP clients built and sent no request: ProjectorClient, TokenClient");
        AssertNothingWarns();
        Assert.DoesNotContain("misconfiguration", DiagnosticPage.Html(), StringComparison.Ordinal);
        Assert.Empty(Console());
    }

    [Fact]
    public async Task A_client_nothing_uses_is_listed_beside_one_that_is_used()
    {
        await Serve(s => { s.AddHttpClient<ProjectorClient>(); Answers(s.AddHttpClient<TokenClient>()); },
            async sp => { sp.GetRequiredService<ProjectorClient>(); await Get<TokenClient>(sp); });

        Assert.Contains(Page(), l => l.Text == $"{Tracker}: HTTP clients built and sent no request: ProjectorClient");
        Assert.Contains("ProjectorClient | 1 | 0 | 0", DiagnosticPage.Under("Tracking Components"), StringComparison.Ordinal);
        Assert.Contains("TokenClient | 1 | 1 | 1", DiagnosticPage.Under("Tracking Components"), StringComparison.Ordinal);
        Assert.Empty(Console());
    }

    [Fact]
    public async Task A_client_one_host_uses_is_not_listed_for_the_host_that_does_not()
    {
        await Serve(s => Answers(s.AddHttpClient<TokenClient>()), sp => { sp.GetRequiredService<TokenClient>(); return Task.CompletedTask; });
        await Serve(s => Answers(s.AddHttpClient<TokenClient>()), Get<TokenClient>);

        Assert.DoesNotContain(Page(), l => l.Heading == "Trackers That Saw No Call");
        Assert.Empty(Console());
    }

    [Theory]
    [InlineData("Refit.Implementation.Generated+IOrdersApi, Orders.Api, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null", "Refit.Implementation.Generated+IOrdersApi")]
    [InlineData("ApiClient<Order, Int32>", "ApiClient<Order, Int32>")]
    [InlineData("payments, EU", "payments, EU")]
    [InlineData("", "the default client")]
    public async Task A_client_is_named_as_a_person_would(string name, string label)
    {
        await Serve(s => s.AddHttpClient(name), sp => { sp.GetRequiredService<IHttpClientFactory>().CreateClient(name); return Task.CompletedTask; });

        Assert.Contains(Page(), l => l.Text == $"{Tracker}: HTTP clients built and sent no request: {label}");
    }

    // ─── a client whose requests something in front answered ───

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_client_whose_requests_a_handler_in_front_answered_is_warned_of_by_name(bool registeredFirst)
    {
        void Register(IServiceCollection s) => s.AddHttpClient<ProjectorClient>().AddHttpMessageHandler(() => new Answering());
        await Serve(s => { if (registeredFirst) Register(s); }, async sp => { await Get<ProjectorClient>(sp); await Get<ProjectorClient>(sp); }, after: s => { if (!registeredFirst) Register(s); });

        Assert.DoesNotContain(Page(), l => l.Heading == "Trackers That Saw No Call");
        Assert.Contains(Page(), l => l is { Warns: true, Heading: "⚠ HTTP Clients Whose Requests Never Reached Kronikol's Handler" }
            && l.Text == $"ProjectorClient, in {Tracker}: 2 sent, none seen; 2 missing from 1 scenario(s): {_scenario}. In front of Kronikol's handler: Answering");
        Assert.Contains("ConfigurePrimaryHttpMessageHandler", DiagnosticPage.Under("Never Reached Kronikol's Handler"), StringComparison.Ordinal);
        Assert.Contains("ExcludedHosts silences this for the hosts it names, whose calls are then never recorded", DiagnosticPage.Under("Never Reached Kronikol's Handler"), StringComparison.Ordinal);
        Assert.Equal($"Warning: 1 HTTP client(s) sent requests and none reached Kronikol's handler, so no diagram shows them: ProjectorClient (2) in {Tracker}. In front of it: Answering. " +
            "A stub belongs behind it; a cache or a check of the application's own may stand there.", Assert.Single(Console()));
    }

    [Fact]
    public async Task What_a_client_was_sent_and_what_a_scenario_lacks_of_it_are_both_said()
    {
        await Serve(s => s.AddHttpClient<ProjectorClient>().AddHttpMessageHandler(() => new Answering()), Get<ProjectorClient>,
            atStart: async sp => { await Get<ProjectorClient>(sp); await Get<ProjectorClient>(sp); });

        Assert.Contains(Page(), l => l.Warns && l.Text.Contains($": 3 sent, none seen; 1 missing from 1 scenario(s): {_scenario}.", StringComparison.Ordinal));
        Assert.Contains("ProjectorClient (1)", Assert.Single(Console()), StringComparison.Ordinal);
    }

    /// <summary>The suite's own tracker in it knows no client's name, and the host's stands behind that one: it is one client, and neither was made by hand.</summary>
    [Fact]
    public async Task A_client_with_a_tracker_of_the_suites_own_is_one_client_under_its_name()
    {
        await Serve(s => Answers(s.AddHttpClient<ProjectorClient>().AddHttpMessageHandler(() => new TestTrackingMessageHandler(Tracked(_api)))), Get<ProjectorClient>);

        var mine = DiagnosticPage.Under("Tracking Components", Mine());
        Assert.Contains($"{Tracker} (2 instances)", mine, StringComparison.Ordinal);
        Assert.Contains("ProjectorClient | 1 | 1 | 1", mine, StringComparison.Ordinal);
        Assert.DoesNotContain("made by hand", mine, StringComparison.Ordinal);
        Assert.DoesNotContain(Page(), l => l.Heading == "Trackers That Saw No Call");
    }

    /// <summary>A suite swaps HttpClient's logging by replacing the first filter, the factory's own, and may do so after it added Kronikol.</summary>
    [Fact]
    public async Task Replacing_the_factorys_logging_takes_nothing_of_Kronikols()
    {
        await Serve(s => s.AddHttpClient<ProjectorClient>().AddHttpMessageHandler(() => new Answering()), Get<ProjectorClient>, after: s =>
        {
            s.Replace(ServiceDescriptor.Singleton<IHttpMessageHandlerBuilderFilter, LoggingNothing>());
            Assert.DoesNotContain(s, d => d.ServiceType == typeof(IHttpMessageHandlerBuilderFilter) && d.ImplementationType!.Name.StartsWith("Logging", StringComparison.Ordinal) && d.ImplementationType != typeof(LoggingNothing));
        });

        Assert.Contains("ProjectorClient (1)", Assert.Single(Console()), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_handler_behind_Kronikols_is_not_named_among_those_in_front()
    {
        await Serve(s => { s.AddSingleton<IHttpMessageHandlerBuilderFilter, StubbingFilter>(); s.AddHttpClient<ProjectorClient>().AddHttpMessageHandler(() => new AnsweringAsynchronousOnes()); }, Get<ProjectorClient>);

        Assert.Contains("In front of it: AnsweringAsynchronousOnes. A stub", Assert.Single(Console()), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_handler_a_filter_puts_first_is_in_front_whichever_was_registered_first(bool filterFirst)
    {
        await Serve(s =>
            {
                if (filterFirst) s.AddSingleton<IHttpMessageHandlerBuilderFilter, AnsweringFilter>();
                s.AddHttpClient<ProjectorClient>();
            },
            Get<ProjectorClient>,
            after: s => { if (!filterFirst) s.AddSingleton<IHttpMessageHandlerBuilderFilter, AnsweringFilter>(); });

        Assert.Contains(Page(), l => l.Warns && l.Text.EndsWith("In front of Kronikol's handler: Answering", StringComparison.Ordinal));
    }

    /// <summary>What the page advises where a filter adds the stub, as HttpClientInterception's does: the first one registered adds last, next to the transport.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_stub_a_filter_adds_stands_behind_Kronikols_handler_when_its_filter_is_registered_first(bool filterFirst)
    {
        await Serve(s => { if (filterFirst) s.AddSingleton<IHttpMessageHandlerBuilderFilter, StubbingFilter>(); s.AddHttpClient<ProjectorClient>(); },
            Get<ProjectorClient>,
            after: s => { if (!filterFirst) s.AddSingleton<IHttpMessageHandlerBuilderFilter, StubbingFilter>(); });

        Assert.Equal(filterFirst, RequestResponseLogger.RequestAndResponseLogs.Any(l => l.TestId == _testId && l.CallerName == _api));
        Assert.Equal(filterFirst, Console().Length == 0);
        if (!filterFirst)
            Assert.Contains("register that filter before TrackDependenciesForDiagrams", DiagnosticPage.Under("Never Reached Kronikol's Handler"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_stub_in_front_of_thirty_clients_is_one_line()
    {
        await Serve(s => { for (var i = 0; i < 30; i++) s.AddHttpClient($"client{i:00}").AddHttpMessageHandler(() => new Answering()); },
            async sp => { for (var i = 0; i < 30; i++) await sp.GetRequiredService<IHttpClientFactory>().CreateClient($"client{i:00}").GetAsync("http://stub.test/"); });

        var line = Assert.Single(Console());
        Assert.StartsWith("Warning: 30 HTTP client(s) sent requests and none reached", line, StringComparison.Ordinal);
        Assert.Contains("and 25 more. In front of it: Answering. A stub", line, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_synchronous_send_answered_in_front_is_no_unused_client()
    {
        await Serve(s => s.AddHttpClient<ProjectorClient>().AddHttpMessageHandler(() => new Answering()),
            sp => { sp.GetRequiredService<ProjectorClient>().Http.Send(new HttpRequestMessage(HttpMethod.Get, "http://projector.test/")); return Task.CompletedTask; });

        // No synchronous send is recorded, so this one was not lost by where the stub stands.
        Assert.Contains(Page(), l => l.Text == $"{Tracker}: the HTTP client ProjectorClient was sent 1 synchronous request(s), which Kronikol does not record");
        AssertNothingWarns();
        Assert.Empty(Console());
    }

    [Fact]
    public async Task A_request_that_failed_in_front_went_nowhere_and_is_no_loss()
    {
        await Serve(s => s.AddHttpClient<ProjectorClient>().AddHttpMessageHandler(() => new Refusing()),
            async sp => Assert.IsType<InvalidOperationException>(await Record.ExceptionAsync(() => Get<ProjectorClient>(sp))));

        Assert.Contains(Page(), l => l.Text == $"{Tracker}: the HTTP client ProjectorClient was sent 1 request(s) that failed in front of Kronikol's handler (Refusing), and so went nowhere");
        AssertNothingWarns();
        Assert.Empty(Console());
    }

    /// <summary>
    /// A cache that has the entry, a fallback, a check that refuses a request: the application answered it, and nothing went out that a
    /// diagram could show. With a handler of the suite's beside it, nothing says which of the two did.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task What_the_applications_own_handler_answered_is_no_loss(bool besideAStub)
    {
        var application = $"Invites{Guid.NewGuid():N}";
        var cachedRates = HandlerOfAnApplication(application, "CachedRates");
        await Serve(s =>
        {
            var client = s.AddHttpClient<ProjectorClient>().AddHttpMessageHandler(() => (DelegatingHandler)Activator.CreateInstance(cachedRates)!);
            if (besideAStub) client.AddHttpMessageHandler(() => new Answering());
        }, Get<ProjectorClient>, application: application);

        if (besideAStub)
        {
            Assert.Contains("In front of it: CachedRates, Answering.", Assert.Single(Console()), StringComparison.Ordinal);
            return;
        }
        Assert.Contains(Page(), l => l.Text == $"{Tracker}: the HTTP client ProjectorClient was sent 1 request(s) that a handler of the application's, or of a library it uses, answered (CachedRates): a cache, a fallback, a check, or a fake one of them ships");
        AssertNothingWarns();
        Assert.StartsWith($"Info: 1 HTTP client(s) were answered by what the application brings: ProjectorClient (CachedRates) in {Tracker}. That is normal for a cache, a fallback or a check, and not for a fake.", Assert.Single(Console()), StringComparison.Ordinal);
    }

    /// <summary>A handler that answers every request, in an assembly that knows nothing of the suite.</summary>
    private static Type HandlerOfAnApplication(string assembly, string name)
    {
        var type = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName(assembly), AssemblyBuilderAccess.Run).DefineDynamicModule(assembly).DefineType(name, TypeAttributes.Public, typeof(DelegatingHandler));
        var send = type.DefineMethod("SendAsync", MethodAttributes.Family | MethodAttributes.Virtual | MethodAttributes.HideBySig, typeof(Task<HttpResponseMessage>), [typeof(HttpRequestMessage), typeof(CancellationToken)]).GetILGenerator();
        send.Emit(OpCodes.Newobj, typeof(HttpResponseMessage).GetConstructor(Type.EmptyTypes)!);
        send.Emit(OpCodes.Call, typeof(Task).GetMethod(nameof(Task.FromResult))!.MakeGenericMethod(typeof(HttpResponseMessage)));
        send.Emit(OpCodes.Ret);
        return type.CreateType();
    }

    /// <summary>What counts is in the application's own CreateClient, in its own request: a host that answers it strangely is still served.</summary>
    [Theory]
    [InlineData("a builder of the suite's with no services")]
    [InlineData("an environment that throws")]
    public async Task Nothing_of_the_count_fails_the_client_it_counts(string host)
    {
        await Serve(s =>
        {
            Answers(s.AddHttpClient<ProjectorClient>());
            if (host.StartsWith("a builder", StringComparison.Ordinal)) s.AddTransient<HttpMessageHandlerBuilder, OneTransportForAll>();
            else s.AddSingleton<Microsoft.Extensions.Hosting.IHostEnvironment, Strict>();
        }, Get<ProjectorClient>);

        Assert.Contains(RequestResponseLogger.RequestAndResponseLogs, l => l.TestId == _testId && l.CallerName == _api);
    }

    private sealed class OneTransportForAll : HttpMessageHandlerBuilder
    {
        public override string? Name { get; set; }
        public override HttpMessageHandler PrimaryHandler { get; set; } = new Transport();
        public override IList<DelegatingHandler> AdditionalHandlers { get; } = [];
        public override HttpMessageHandler Build() => CreateHandlerPipeline(new Transport(), AdditionalHandlers);
    }

    private sealed class Strict : Microsoft.Extensions.Hosting.IHostEnvironment
    {
        public string ApplicationName { get => throw new NotSupportedException(); set { } }
        public string EnvironmentName { get; set; } = "Test";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } = new Microsoft.Extensions.FileProviders.NullFileProvider();
    }

    [Fact]
    public async Task A_call_made_on_the_way_to_the_answer_does_not_make_the_request_a_seen_one()
    {
        await Serve(s =>
            {
                Answers(s.AddHttpClient<TokenClient>());
                s.AddHttpClient<ProjectorClient>().AddHttpMessageHandler(sp => new FetchingAToken(sp.GetRequiredService<TokenClient>().Http)).AddHttpMessageHandler(() => new Answering());
            },
            Get<ProjectorClient>);

        Assert.Contains("ProjectorClient (1)", Assert.Single(Console()), StringComparison.Ordinal);
    }

    /// <summary>
    /// A test the report does not hold, one that draws no diagram beside others that do, has no diagram to lack a call, and what
    /// it lost is the same count as what nobody's request lost.
    /// </summary>
    [Fact]
    public async Task What_a_test_the_report_does_not_hold_lost_is_no_scenarios_loss()
    {
        await Serve(s => s.AddHttpClient<ProjectorClient>().AddHttpMessageHandler(() => new Answering()), async sp => { await Get<ProjectorClient>(sp); await Query(accessor: null); });

        Assert.Equal(2, Console(features: DiagnosticPage.Holding(_testId)).Length);
        Assert.Equal(2, DiagnosticPage.LinesAbout(_api, features: DiagnosticPage.Holding(_testId)).Count(l => l.Warns));
        Assert.StartsWith("Info: 1 tracker(s) found no scenario for any call", Assert.Single(Console(features: DiagnosticPage.Holding("another test's"))), StringComparison.Ordinal);
        var page = DiagnosticPage.LinesAbout(_api, features: DiagnosticPage.Holding("another test's"));
        Assert.DoesNotContain(page, l => l.Warns || l.Text.Contains('⚠'));
        Assert.Contains(page, l => l.Text == $"{Tracker}: the HTTP client ProjectorClient was sent 1 request(s) that a handler in front of Kronikol's answered (Answering): 1 no scenario would show");
    }

    /// <summary>One host's stub loses that host's calls, whatever the same client does in another.</summary>
    [Fact]
    public async Task A_client_with_a_stub_in_front_in_one_host_is_told_from_the_same_one_in_another()
    {
        await Serve(s => s.AddHttpClient<ProjectorClient>().AddHttpMessageHandler(() => new Answering()), Get<ProjectorClient>);
        await Serve(s => Answers(s.AddHttpClient<ProjectorClient>()), sp => sp.GetRequiredService<ProjectorClient>().Http.GetAsync("http://projector.test/another"));

        Assert.Contains("ProjectorClient (1)", Assert.Single(Console()), StringComparison.Ordinal);
        Assert.Contains("ProjectorClient, behind Answering | 1 | 1 | 0", DiagnosticPage.Under("Tracking Components"), StringComparison.Ordinal);
        Assert.Contains("ProjectorClient, nothing in front | 1 | 1 | 1", DiagnosticPage.Under("Tracking Components"), StringComparison.Ordinal);
    }

    // ─── what is no fault ──────────────────────────────────────

    [Theory]
    [InlineData("http://projector.test", false)]
    [InlineData("http://stub-host.test", false)]
    [InlineData("http://gateway.test/projector", false)]
    [InlineData("http://stub-host.test", true)]
    public async Task A_request_handed_to_another_tracked_client_is_in_a_diagram_and_not_missing(string stub, bool byAWorker)
    {
        await using var worker = new Worker();
        await Serve(s =>
            {
                Answers(s.AddHttpClient<TokenClient>());
                s.AddHttpClient<ProjectorClient>().AddHttpMessageHandler(sp => new Forwarding(sp.GetRequiredService<TokenClient>().Http, stub, byAWorker ? worker : null));
            },
            Get<ProjectorClient>);

        Assert.Contains(RequestResponseLogger.RequestAndResponseLogs, l => l.CallerName == _api && l.TestId == _testId && l.Uri.Host == new Uri(stub).Host);
        Assert.Contains("ProjectorClient | 1 | 1 | 0", DiagnosticPage.Under("Tracking Components"), StringComparison.Ordinal);
        Assert.Contains("TokenClient | 1 | 1 | 1", DiagnosticPage.Under("Tracking Components"), StringComparison.Ordinal);
        AssertNothingWarns();
        Assert.Empty(Console());
    }

    /// <summary>The run holds such a record as nobody's: the call came after its scenario had ended.</summary>
    [Fact]
    public async Task A_request_recorded_as_a_background_call_is_not_missing_either()
    {
        await Serve(s => s.AddHttpClient<ProjectorClient>().AddHttpMessageHandler(() => new RecordingByHand(_api, nobodys: true)), Get<ProjectorClient>);

        AssertNothingWarns();
        Assert.Empty(Console());
    }

    [Fact]
    public async Task A_request_a_stub_in_front_records_by_hand_is_in_a_diagram_and_not_missing()
    {
        await Serve(s => s.AddHttpClient<ProjectorClient>().AddHttpMessageHandler(() => new RecordingByHand(_api)), Get<ProjectorClient>);

        Assert.Contains(RequestResponseLogger.RequestAndResponseLogs, l => l.TestId == _testId && l.CallerName == _api);
        Assert.Contains(Page(), l => l.Text == $"{Tracker}: the HTTP client ProjectorClient was sent 1 request(s) that a handler in front of Kronikol's answered (RecordingByHand): 1 recorded meanwhile under its path");
        AssertNothingWarns();
        Assert.Empty(Console());
    }

    /// <summary>A record makes up for a request where it was made while that was in the client: another service may be asked the same, before and after.</summary>
    [Fact]
    public async Task The_same_call_to_another_service_does_not_make_up_for_a_missing_one()
    {
        await Serve(s => { Answers(s.AddHttpClient<TokenClient>()); s.AddHttpClient<ProjectorClient>().AddHttpMessageHandler(() => new Answering()); },
            async sp => { await Get<TokenClient>(sp); await Get<ProjectorClient>(sp); await Get<TokenClient>(sp); });

        Assert.Equal(2, RequestResponseLogger.RequestAndResponseLogs.Count(l => l.TestId == _testId && l.CallerName == _api && l.Type == RequestResponseType.Request));
        Assert.Contains("ProjectorClient (1)", Assert.Single(Console()), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Another_call_a_stub_in_front_records_leaves_the_request_missing()
    {
        await Serve(s => s.AddHttpClient<ProjectorClient>().AddHttpMessageHandler(() => new RecordingByHand(_api, "http://projector.test/another")), Get<ProjectorClient>);

        Assert.Contains("ProjectorClient (1)", Assert.Single(Console()), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Synchronous_sends_that_came_through_say_the_handler_is_where_it_should_be()
    {
        await Serve(s => Answers(s.AddHttpClient<ProjectorClient>().AddHttpMessageHandler(() => new AnsweringAsynchronousOnes())), async sp =>
        {
            for (var i = 0; i < 5; i++)
                sp.GetRequiredService<ProjectorClient>().Http.Send(new HttpRequestMessage(HttpMethod.Get, "http://projector.test/"));
            await Get<ProjectorClient>(sp);
        });

        Assert.Contains(Page(), l => l.Text == $"{Tracker}: the HTTP client ProjectorClient was sent 5 synchronous request(s), which Kronikol does not record");
        AssertNothingWarns();
        Assert.Empty(Console());
    }

    [Fact]
    public async Task A_request_of_no_scenarios_answered_in_front_is_a_count_and_no_warning()
    {
        await Serve(s => s.AddHttpClient<ProjectorClient>().AddHttpMessageHandler(() => new Answering()), _ => Task.CompletedTask, atStart: Get<ProjectorClient>);

        Assert.Contains(Page(), l => l is { Warns: false, Heading: "Trackers That Saw No Call" }
            && l.Text == $"{Tracker}: the HTTP client ProjectorClient was sent 1 request(s) that a handler in front of Kronikol's answered (Answering): 1 no scenario would show");
        AssertNothingWarns();
        Assert.Empty(Console());
    }

    [Theory]
    [InlineData("an excluded host")]
    [InlineData("a phase it does not track")]
    [InlineData("a request marked to be ignored")]
    public async Task A_request_the_handler_would_not_have_shown_is_not_missing(string because)
    {
        var options = Tracked(_api);
        if (because == "an excluded host") options.ExcludedHosts = ["projector.test"];
        if (because == "a phase it does not track") options.TrackDuringAction = false;
        await Serve(s => s.AddHttpClient<ProjectorClient>().AddHttpMessageHandler(() => new Answering()), async sp =>
        {
            TestPhaseContext.Current = TestPhase.Action;
            var request = new HttpRequestMessage(HttpMethod.Get, "http://projector.test/");
            if (because == "a request marked to be ignored") request.Headers.Add(TestTrackingHttpHeaders.Ignore, "true");
            await sp.GetRequiredService<ProjectorClient>().Http.SendAsync(request);
        }, options);

        AssertNothingWarns();
        Assert.Empty(Console());
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]    // the first two found what another client of the cache had put there
    public async Task A_cache_that_let_one_request_through_is_two_counts_and_no_warning(int lets)
    {
        await Serve(s => Answers(s.AddHttpClient<ProjectorClient>().AddHttpMessageHandler(() => new Caching(lets))),
            async sp => { for (var i = 0; i < 3; i++) await Get<ProjectorClient>(sp); });

        // The caller's one client: its counts say what nothing else does.
        Assert.Contains($"{Tracker} (1 instance)", DiagnosticPage.Under("Tracking Components"), StringComparison.Ordinal);
        Assert.Contains("ProjectorClient | 1 | 3 | 1", DiagnosticPage.Under("Tracking Components"), StringComparison.Ordinal);
        Assert.DoesNotContain(Page(), l => l.Heading == "Trackers That Saw No Call");
        AssertNothingWarns();
        Assert.Empty(Console());
    }

    [Fact]
    public async Task A_handler_made_by_hand_stands_beside_the_clients_of_its_caller()
    {
        using var byHand = new HttpClient(new TestTrackingMessageHandler(Tracked(_api), new HttpContextAccessor()) { InnerHandler = new Transport() });
        await Serve(s => Answers(s.AddHttpClient<ProjectorClient>()), async sp => { await Get<ProjectorClient>(sp); await byHand.GetAsync("http://orders.test/"); await byHand.GetAsync("http://orders.test/"); });

        Assert.Contains("ProjectorClient | 1 | 1 | 1", DiagnosticPage.Under("Tracking Components"), StringComparison.Ordinal);
        Assert.Contains("made by hand | 1 | — | 2", DiagnosticPage.Under("Tracking Components"), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_request_retried_or_sent_on_under_another_path_did_come_through(bool rewritten)
    {
        await Serve(s => Answers(s.AddHttpClient<ProjectorClient>().AddHttpMessageHandler(() => rewritten ? new Rewriting() : new SendingTwice())), Get<ProjectorClient>);

        AssertNothingWarns();
        Assert.Empty(Console());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_synchronous_send_is_said_to_go_unrecorded(bool rewritten)
    {
        await Serve(s => { var client = s.AddHttpClient<ProjectorClient>(); if (rewritten) client.AddHttpMessageHandler(() => new Rewriting()); Answers(client); },
            sp => { sp.GetRequiredService<ProjectorClient>().Http.Send(new HttpRequestMessage(HttpMethod.Get, "http://projector.test/")); return Task.CompletedTask; });

        Assert.Contains(Page(), l => l.Text == $"{Tracker}: the HTTP client ProjectorClient was sent 1 synchronous request(s), which Kronikol does not record");
        Assert.DoesNotContain(Page(), l => l.Text.Contains("sent no request", StringComparison.Ordinal));
        Assert.Contains("ProjectorClient | 1 | 1 | 0", DiagnosticPage.Under("Tracking Components", Mine()), StringComparison.Ordinal);
        AssertNothingWarns();
        Assert.Empty(Console());
    }

    [Fact]
    public void A_handler_made_by_hand_and_used_synchronously_is_not_said_to_have_seen_nothing()
    {
        using var client = new HttpClient(new TestTrackingMessageHandler(Tracked(_api)) { InnerHandler = new Transport() });
        client.Send(new HttpRequestMessage(HttpMethod.Get, "http://projector.test/"));

        Assert.Contains(Page(), l => l.Text == $"{Tracker}: 1 synchronous request(s), which Kronikol does not record");
        Assert.Empty(Console());
    }

    /// <summary>The first filter registered has its turn last. The factory's own, which log and measure, keep the places they have.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_filter_that_counts_goes_in_once_ahead_of_every_other_but_the_factorys(bool clientFirst)
    {
        var services = new ServiceCollection();
        services.AddSingleton("something of the application's");
        services.AddKeyedSingleton<IHttpMessageHandlerBuilderFilter, StubbingFilter>("one it asks for by a key");
        if (clientFirst) services.AddHttpClient();
        services.AddSingleton<IHttpMessageHandlerBuilderFilter, AnsweringFilter>();
        services.TrackDependenciesForDiagrams(new TestTrackingMessageHandlerOptions());
        services.TrackDependenciesForDiagrams(new TestTrackingMessageHandlerOptions());
        if (!clientFirst) services.AddHttpClient();

        var filters = services.Where(d => !d.IsKeyedService && d.ServiceType == typeof(IHttpMessageHandlerBuilderFilter)).Select(d => d.ImplementationType!).ToArray();
        var factorys = filters.Where(f => f.Assembly == typeof(IHttpClientFactory).Assembly).ToArray();
        Assert.NotEmpty(factorys);
        Assert.Equal(4, filters.Length - factorys.Length);
        Assert.Equal("ClientEntrance", filters[clientFirst ? factorys.Length : 0].DeclaringType?.Name);
        Assert.Equal(typeof(AnsweringFilter), filters[clientFirst ? factorys.Length + 1 : 1]);
    }

    // ─── a tracker that is no HTTP client ──────────────────────

    [Fact]
    public void The_console_names_a_quiet_tracker_once_and_calls_it_no_fault()
    {
        var line = Assert.Single(Console(Enumerable.Range(0, 200).Select(_ => new Quiet($"SqlTrackingInterceptor ({_api})"))));

        Assert.StartsWith($"Info: 1 tracker(s) saw no call: SqlTrackingInterceptor ({_api}). That is normal for what no scenario uses.", line, StringComparison.Ordinal);
        Assert.Equal(1, Regex.Count(line, "SqlTrackingInterceptor"));
    }

    [Fact]
    public void A_tracker_one_host_uses_is_not_quiet_for_the_host_that_does_not()
    {
        ITrackingComponent[] components = [new Quiet($"RedisTracker ({_api})", calls: 3), new Quiet($"RedisTracker ({_api})")];

        Assert.DoesNotContain(DiagnosticPage.LinesAbout(_api, components), l => l.Heading == "Trackers That Saw No Call");
        Assert.Empty(Console(components));
    }

    [Fact]
    public void The_console_names_five_quiet_trackers_and_counts_the_rest()
    {
        var line = Assert.Single(Console(Enumerable.Range(0, 9).Select(i => new Quiet($"RedisTracker ({_api} {i})"))));

        Assert.Equal(5, Regex.Count(line, "RedisTracker"));
        Assert.Contains("9 tracker(s) saw no call", line, StringComparison.Ordinal);
        Assert.Contains("and 4 more", line, StringComparison.Ordinal);
    }

    [Fact]
    public void The_places_to_look_are_those_of_the_trackers_listed()
    {
        string Places(params string[] trackers) => DiagnosticPage.Under("Trackers That Saw No Call", trackers.Select(t => new Quiet(t)).ToArray());

        var redis = Places("RedisTracker (Cache)");
        Assert.Contains("Redis:", redis, StringComparison.Ordinal);
        Assert.DoesNotContain("EF Core:", redis, StringComparison.Ordinal);
        Assert.DoesNotContain("HTTP:", redis, StringComparison.Ordinal);
        Assert.Contains("ResolveDbContextOptions", Places("SqlTrackingInterceptor (Orders)"), StringComparison.Ordinal);
        // The others share one place, under their own names, which one on its own is told by too.
        Assert.Contains("KafkaTracker, S3TrackingMessageHandler: The application uses another instance than the one the tracker is on.",
            Places("KafkaTracker (Orders)", "S3TrackingMessageHandler (Files)", "KafkaTracker (Stock)", "RedisTracker (Cache)"), StringComparison.Ordinal);
    }

    [Fact]
    public void A_tracker_told_to_skip_a_phase_is_not_one_nothing_reached()
    {
        var tracker = new BigQueryTracker(new BigQueryTrackingMessageHandlerOptions { ServiceName = _api, CurrentTestInfoFetcher = () => (_scenario, _testId), TrackDuringSetup = false });
        TestPhaseContext.Current = TestPhase.Setup;
        tracker.LogRequest(Insert, "{}");

        Assert.Equal(1, tracker.InvocationCount);
        Assert.DoesNotContain(Page(), l => l.Heading == "Trackers That Saw No Call");
        Assert.DoesNotContain(RequestResponseLogger.RequestAndResponseLogs, l => l.TestId == _testId);
    }

    [Fact]
    public void A_group_of_thousands_lists_fifty()
    {
        var html = DiagnosticPage.Html(components: Enumerable.Range(0, 3000).Select(_ => new Quiet("SqlTrackingInterceptor (Orders)", calls: 1)).ToArray());
        var section = html[html.IndexOf("<h2>Tracking Components</h2>", StringComparison.Ordinal)..];

        Assert.Contains("and 2950 more", section, StringComparison.Ordinal);
        Assert.InRange(Regex.Count(section, "<tr>"), 50, 60);
    }

    // ─── the accessor ──────────────────────────────────────────

    [Fact]
    public void A_component_that_never_mentions_an_accessor_needs_none()
    {
        Assert.Contains(DiagnosticPage.LinesAbout("ProjectionConsumer", [new Quiet("ProjectionConsumer (Invites)", calls: 4)]),
            l => l.Text == "ProjectionConsumer (Invites) | 1 | 4 | 1 of 1 | —");
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task A_call_that_found_its_scenario_needs_no_accessor_warning(bool propagation, bool accessor)
    {
        await Serve(s => { if (propagation) s.AddTestTrackingContextPropagation(); }, _ => Query(accessor ? new HttpContextAccessor() : null));

        Assert.Contains(RequestResponseLogger.RequestAndResponseLogs, l => l.ServiceName == _api && l.TestId == _testId);
        Assert.Contains(Page(), l => l.Text == $"BigQueryTracker ({_api}) | 1 | 1 | 1 of 1 | {(accessor ? 1 : 0)} of 1");
        AssertNothingWarns();
        Assert.Empty(Console());
    }

    [Fact]
    public async Task A_call_left_out_because_its_tracker_could_not_read_the_request_is_warned_of()
    {
        await Serve(_ => { }, _ => Query(accessor: null));

        Assert.DoesNotContain(RequestResponseLogger.RequestAndResponseLogs, l => l.ServiceName == _api);
        Assert.Contains(Page(), l => l is { Warns: true, Heading: "⚠ Calls Left Out by a Tracker That Could Not Read the Request" }
            && l.Text == $"BigQueryTracker ({_api}), which holds no accessor, in 1 scenario(s): {_scenario}");
        Assert.DoesNotContain(Page(), l => l.Heading == "Calls Left Out While a Host Was Starting");
        Assert.Contains(Page(), l => l.Text == $"BigQueryTracker ({_api}) | 1 | 1 | 1 of 1 | ⚠ 0 of 1");
        Assert.Equal($"Warning: BigQueryTracker ({_api}) left calls out of 1 scenario(s) ({_scenario}): the request being served names the scenario, and the tracker holds no IHttpContextAccessor to read it with.",
            Assert.Single(Console(), l => l.StartsWith("Warning:", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task A_tracker_whose_accessor_sees_no_request_is_not_said_to_hold_none()
    {
        await Serve(_ => { }, _ => Query(new Unwired()));

        Assert.EndsWith("and the tracker's IHttpContextAccessor sees no request there.", Assert.Single(Console()), StringComparison.Ordinal);
        Assert.Contains(Page(), l => l.Warns && l.Text.Contains("whose accessor sees no request there", StringComparison.Ordinal));
        Assert.Contains(Page(), l => l.Text.EndsWith("⚠ 1 of 1", StringComparison.Ordinal));
    }

    /// <summary>A host started in the middle of a request, or a consumer: what it runs still sees that request, and the suite said it is nobody's.</summary>
    [Fact]
    public async Task A_call_made_in_a_flow_the_suite_detached_is_nobodys()
    {
        await Serve(_ => { }, async _ => { using (TestIdentityScope.Detach()) await Query(accessor: null); });

        AssertNothingWarns();
        Assert.Empty(Console());
    }

    /// <summary>
    /// A host reached through another is built when the first request asks for it. What it does as it starts, migrating its database
    /// say, is made in the middle of that request and is no scenario's, and nothing tells it from a call of the scenario's.
    /// </summary>
    [Theory]
    [InlineData("propagation")]
    [InlineData("clients")]
    [InlineData("messages")]
    [InlineData("its messages by name")]
    public async Task What_is_left_out_of_a_scenario_once_a_host_was_built_in_the_middle_of_it_is_a_count(string by)
    {
        void Build() => _ = by switch
        {
            "propagation" => new ServiceCollection().AddTestTrackingContextPropagation(),
            "clients" => new ServiceCollection().TrackDependenciesForDiagrams(new TestTrackingMessageHandlerOptions()),
            "messages" => new ServiceCollection().TrackMessagesForDiagrams(new MessageTrackerOptions()),
            _ => new ServiceCollection().TrackMessagesForDiagrams("Stock")
        };
        await Serve(_ => { }, async _ =>
        {
            Build();
            await Query(accessor: null);
            await Query(new Unwired());    // the wiki's lazy accessor, pointed at the host's once that is up
        });

        Assert.Equal([(false, $"BigQueryTracker ({_api}), in 1 scenario(s): {_scenario}")],
            Page().Where(l => l.Heading == "Calls Left Out While a Host Was Starting").Select(l => (l.Warns, l.Text)).Distinct());
        AssertNothingWarns();
        Assert.DoesNotContain(Console(), l => l.StartsWith("Warning:", StringComparison.Ordinal));
    }

    /// <summary>With hosts of its own for each test, a host is built in the middle of every request.</summary>
    [Fact]
    public async Task What_was_left_out_before_the_host_was_built_is_not_that_hosts_start_up()
    {
        await Serve(_ => { }, async _ => { await Query(accessor: null); new ServiceCollection().AddTestTrackingContextPropagation(); await Query(accessor: null); });

        Assert.StartsWith($"Warning: BigQueryTracker ({_api}) left calls out of 1 scenario(s) ({_scenario})", Assert.Single(Console()), StringComparison.Ordinal);
    }

    [Fact]
    public async Task What_another_scenario_loses_is_warned_of_all_the_same()
    {
        await Serve(_ => { }, _ => { new ServiceCollection().AddTestTrackingContextPropagation(); return Query(accessor: null); });
        var other = $"An invite is sent {Guid.NewGuid():N}";
        await Serve(_ => { }, _ => Query(accessor: null), scenario: other);

        Assert.StartsWith($"Warning: BigQueryTracker ({_api}) left calls out of 1 scenario(s) ({other})", Assert.Single(Console(), l => l.StartsWith("Warning:", StringComparison.Ordinal)), StringComparison.Ordinal);
    }

    /// <summary>That a tracker found a scenario somewhere, the request's own among them, says nothing of a call it could not place.</summary>
    [Theory]
    [InlineData("in a scope of its host's")]
    [InlineData("where no request is served")]
    [InlineData("by the accessor another of its name holds")]
    public async Task Nothing_a_tracker_found_elsewhere_excuses_what_it_lost(string found)
    {
        async Task Find() { using (TestIdentityScope.Begin(_scenario, _testId)) await Query(accessor: null); }
        if (found == "where no request is served") await Find();
        await Serve(_ => { }, async _ =>
        {
            if (found == "in a scope of its host's") await Find();
            if (found == "by the accessor another of its name holds") await Query(new HttpContextAccessor());
            await Query(accessor: null);
        });

        Assert.StartsWith($"Warning: BigQueryTracker ({_api}) left calls out of 1 scenario(s) ({_scenario})", Assert.Single(Console()), StringComparison.Ordinal);
    }

    // ─── a tracker that never finds a scenario ─────────────────

    /// <summary>
    /// Where the host registers no accessor, nothing can read the request, and so nothing can say that it names a scenario. It is the
    /// first setup many suites have, and its diagrams lack every call of the tracker's.
    /// </summary>
    [Fact]
    public async Task A_tracker_that_found_no_scenario_for_any_call_is_a_fact_with_what_to_look_at()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseTestServer();
        await using var app = builder.Build();
        app.MapGet("/", async () => { await Query(accessor: null); return "{}"; });
        await app.StartAsync(TestContext.Current.CancellationToken);
        Test.Value = (_scenario, _testId);
        try
        {
            using var client = new HttpClient(new TestTrackingMessageHandler(Tracked("Tests")) { InnerHandler = app.GetTestServer().CreateHandler() });
            (await client.GetAsync("http://localhost/", TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();
        }
        finally { Test.Value = null; }

        const string heading = "Trackers That Found No Scenario for Any Call";
        Assert.Contains(Page(), l => l == new DiagnosticPage.Line(heading, false, $"BigQueryTracker ({_api})"));
        Assert.Contains("services.AddHttpContextAccessor()", DiagnosticPage.Under(heading), StringComparison.Ordinal);
        Assert.Contains("HttpContextAccessor = new HttpContextAccessor()", DiagnosticPage.Under(heading), StringComparison.Ordinal);
        AssertNothingWarns();
        Assert.StartsWith($"Info: 1 tracker(s) found no scenario for any call: BigQueryTracker ({_api}). That is normal for start-up work and seeding. If a diagram lacks", Assert.Single(Console()), StringComparison.Ordinal);
    }

    [Fact]
    public async Task What_recorded_nothing_is_one_line_however_it_came_to()
    {
        await Query(accessor: null);

        Assert.StartsWith($"Info: 1 tracker(s) saw no call: RedisTracker ({_api}); 1 tracker(s) found no scenario for any call: BigQueryTracker ({_api}). " +
            "That is normal for what no scenario uses, and for start-up work and seeding. If a diagram lacks", Assert.Single(Console([.. Mine(), new Quiet($"RedisTracker ({_api})")])), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("one of its calls found one")]
    [InlineData("it is warned of already")]
    [InlineData("its flow is nobody's on purpose")]
    public async Task One_of_which_more_is_known_is_not_among_them(string because)
    {
        if (because == "it is warned of already") await Serve(_ => { }, _ => Query(accessor: null));
        else if (because == "its flow is nobody's on purpose") using (TestIdentityScope.Detach()) await Query(accessor: null);
        else
        {
            await Query(accessor: null);
            using (TestIdentityScope.Begin(_scenario, _testId)) await Query(accessor: null);
        }

        Assert.DoesNotContain(Page(), l => l.Heading == "Trackers That Found No Scenario for Any Call");
        Assert.DoesNotContain(Console(), l => l.Contains("found no scenario", StringComparison.Ordinal));
    }

    [Fact]
    public async Task An_HTTP_client_that_reads_its_scenario_from_the_request_found_one()
    {
        await Serve(s => Answers(s.AddHttpClient<ProjectorClient>()), Get<ProjectorClient>, atStart: Get<ProjectorClient>);

        Assert.DoesNotContain(Page(), l => l.Heading == "Trackers That Found No Scenario for Any Call");
        Assert.Empty(Console());
    }

    /// <summary>A suite's own accessor may hand out a request of its own: its tracker did read one, and that names no scenario.</summary>
    [Fact]
    public async Task A_tracker_whose_accessor_saw_a_request_is_not_said_to_have_seen_none()
    {
        await Serve(_ => { }, _ => Query(new HandingOutItsOwn()));

        AssertNothingWarns();
        Assert.StartsWith("Info: 1 tracker(s) found no scenario for any call", Assert.Single(Console()), StringComparison.Ordinal);
    }

    /// <summary>The handler that reaches another host in memory may carry a tracker of its own, behind the host's.</summary>
    [Fact]
    public async Task A_request_another_tracker_recorded_on_its_way_is_left_out_by_none()
    {
        await Serve(s => s.AddHttpClient<ProjectorClient>().ConfigurePrimaryHttpMessageHandler(() => new TestTrackingMessageHandler(Tracked($"{_api} once more")) { InnerHandler = new Transport() }), Get<ProjectorClient>);

        Assert.Contains(RequestResponseLogger.RequestAndResponseLogs, l => l.TestId == _testId && l.CallerName == _api);
        AssertNothingWarns();
        Assert.Empty(Console());
    }

    [Fact]
    public void A_call_made_where_no_request_is_served_is_no_accessors_fault()
    {
        Query(accessor: null);

        AssertNothingWarns();
        Assert.StartsWith("Info: 1 tracker(s) found no scenario for any call", Assert.Single(Console()), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_request_that_names_no_scenario_leaves_nothing_out()
    {
        await Serve(_ => { }, _ => Query(accessor: null), tracked: false);

        AssertNothingWarns();
        Assert.StartsWith("Info: 1 tracker(s) found no scenario for any call", Assert.Single(Console()), StringComparison.Ordinal);
    }

    // ─── the name map ──────────────────────────────────────────

    [Fact]
    public async Task A_client_its_port_names_is_not_one_the_name_map_missed()
    {
        var (projector, orders) = ($"projector {_api}", $"orders {_api}");
        var options = Tracked(_api);
        options.ClientNamesToServiceNames["TokenClient"] = "Token Service";
        options.PortsToServiceNames[7001] = "Projector";
        await Serve(s => { Answers(s.AddHttpClient(projector)); Answers(s.AddHttpClient(orders)); },
            async sp =>
            {
                await sp.GetRequiredService<IHttpClientFactory>().CreateClient(projector).GetAsync("http://localhost:7001/");
                await sp.GetRequiredService<IHttpClientFactory>().CreateClient(orders).GetAsync("http://localhost:7002/");
            }, options);

        Assert.Equal(orders, Assert.Single(UnmatchedClientNameRegistry.GetRecordedNames(), n => n.ClientName.EndsWith(_api, StringComparison.Ordinal)).ClientName);
    }

    // ─── the run ───────────────────────────────────────────────

    private static readonly BigQueryOperationInfo Insert = new(BigQueryOperation.Insert, "tabledata", "orders", "p", "d");

    private Task Query(IHttpContextAccessor? accessor)
    {
        new BigQueryTracker(new BigQueryTrackingMessageHandlerOptions { ServiceName = _api, HttpContextAccessor = accessor }).LogRequest(Insert, "{}");
        return Task.CompletedTask;
    }

    private static TestTrackingMessageHandlerOptions Tracked(string caller) => new() { CallerName = caller, CurrentTestInfoFetcher = Fetch };

    private static void Answers(IHttpClientBuilder client) => client.ConfigurePrimaryHttpMessageHandler(() => new Transport());

    private static Task Get<TClient>(IServiceProvider services) where TClient : Client => services.GetRequiredService<TClient>().Http.GetAsync("http://projector.test/projections?of=1");

    private async Task Serve(Action<IServiceCollection> services, Func<IServiceProvider, Task> endpoint, TestTrackingMessageHandlerOptions? options = null,
        Action<IServiceCollection>? after = null, Func<IServiceProvider, Task>? atStart = null, bool tracked = true, string? scenario = null, string? application = null)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { ApplicationName = application });
        builder.Logging.ClearProviders();
        builder.WebHost.UseTestServer();
        services(builder.Services);
        builder.Services.TrackDependenciesForDiagrams(options ?? Tracked(_api));
        after?.Invoke(builder.Services);
        await using var app = builder.Build();
        app.MapGet("/", async (HttpContext context) => { await endpoint(context.RequestServices); await context.Response.WriteAsync("{}"); });
        await app.StartAsync(TestContext.Current.CancellationToken);
        if (atStart is not null)
        {
            await using var scope = app.Services.CreateAsyncScope();
            await atStart(scope.ServiceProvider);
        }

        Test.Value = scenario is null ? (_scenario, _testId) : (scenario, scenario);
        try
        {
            using var client = tracked
                ? new HttpClient(new TestTrackingMessageHandler(new TestTrackingMessageHandlerOptions
                    { CallerName = "Tests", FixedNameForReceivingService = "The API", CurrentTestInfoFetcher = Fetch }) { InnerHandler = app.GetTestServer().CreateHandler() })
                : app.GetTestClient();
            (await client.GetAsync("http://localhost/", TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();
        }
        finally
        {
            Test.Value = null;
        }
    }

    private IReadOnlyList<DiagnosticPage.Line> Page() => DiagnosticPage.LinesAbout(_api, logs: RequestResponseLogger.RequestAndResponseLogs);

    /// <summary>This fact's own trackers.</summary>
    private ITrackingComponent[] Mine() => TrackingComponentRegistry.GetRegisteredComponents().Where(c => c.ComponentName.Contains(_api, StringComparison.Ordinal)).ToArray();

    private void AssertNothingWarns() => Assert.DoesNotContain(Page(), l => l.Warns || l.Text.Contains('⚠'));

    /// <summary>The console's lines that name this fact's service.</summary>
    private string[] Console(IEnumerable<ITrackingComponent>? components = null, Feature[]? features = null) =>
        ReportDiagnostics.Analyse(RequestResponseLogger.RequestAndResponseLogs, features ?? [new Feature { DisplayName = "Invites" }], includeSourceDiscovery: false, internalFlowTracking: false, suppliedSpans: null,
            (components ?? Mine()).ToArray())
            .Where(l => l.Contains(_api, StringComparison.Ordinal)).ToArray();

    private abstract class Client(HttpClient http) { public HttpClient Http => http; }
    private sealed class ProjectorClient(HttpClient http) : Client(http);
    private sealed class TokenClient(HttpClient http) : Client(http);

    private sealed class Quiet(string name, int calls = 0) : ITrackingComponent
    {
        public string ComponentName => name;
        public bool WasInvoked => calls > 0;
        public int InvocationCount => calls;
    }

    /// <summary>The wiki's lazy accessor before anything is put in it.</summary>
    private sealed class Unwired : IHttpContextAccessor { public HttpContext? HttpContext { get => null; set { } } }

    private sealed class HandingOutItsOwn : IHttpContextAccessor { public HttpContext? HttpContext { get; set; } = new DefaultHttpContext(); }

    private static HttpResponseMessage Ok(HttpRequestMessage request) => new(HttpStatusCode.OK) { Content = new StringContent("{}"), RequestMessage = request };

    private sealed class Transport : HttpMessageHandler
    {
        protected override HttpResponseMessage Send(HttpRequestMessage request, CancellationToken cancellationToken) => Ok(request);
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromResult(Ok(request));
    }

    private sealed class Answering : DelegatingHandler
    {
        protected override HttpResponseMessage Send(HttpRequestMessage request, CancellationToken cancellationToken) => Ok(request);
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromResult(Ok(request));
    }

    private sealed class Refusing : DelegatingHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => throw new InvalidOperationException("The circuit is open.");
    }

    private sealed class AnsweringFilter : IHttpMessageHandlerBuilderFilter
    {
        public Action<HttpMessageHandlerBuilder> Configure(Action<HttpMessageHandlerBuilder> next) => b => { next(b); b.AdditionalHandlers.Insert(0, new Answering()); };
    }

    private sealed class StubbingFilter : IHttpMessageHandlerBuilderFilter
    {
        public Action<HttpMessageHandlerBuilder> Configure(Action<HttpMessageHandlerBuilder> next) => b => { next(b); b.AdditionalHandlers.Add(new Answering()); };
    }

    private sealed class LoggingNothing : IHttpMessageHandlerBuilderFilter
    {
        public Action<HttpMessageHandlerBuilder> Configure(Action<HttpMessageHandlerBuilder> next) => next;
    }

    /// <summary>A suite's own stub, which writes what it answered into the log, as its requests never came to Kronikol's handler.</summary>
    private sealed class RecordingByHand(string caller, string? address = null, bool nobodys = false) : DelegatingHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var (name, id) = nobodys ? TestIdentityScope.UnknownIdentity : TestInfoResolver.Resolve(new HttpContextAccessor(), Fetch)!.Value;
            RequestResponseLogger.LogPair(name, id, request.Method, address is null ? request.RequestUri! : new Uri(address), "Projector", caller, statusCode: HttpStatusCode.OK);
            return Task.FromResult(Ok(request));
        }
    }

    private sealed class FetchingAToken(HttpClient tokens) : DelegatingHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            await tokens.GetAsync("http://token.test/token", cancellationToken);
            return await base.SendAsync(request, cancellationToken);
        }
    }

    /// <summary>Hands a copy of the request to another client, as a stub host's is given one (#157); by a worker, on a flow that began before the request.</summary>
    private sealed class Forwarding(HttpClient to, string host, Worker? worker) : DelegatingHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var copy = new HttpRequestMessage(request.Method, host + request.RequestUri!.PathAndQuery);
            if (worker is null)
                return to.SendAsync(copy, cancellationToken);

            var (name, id) = TestInfoResolver.Resolve(new HttpContextAccessor(), Fetch)!.Value;
            return worker.Do(async () => { using (TestIdentityScope.Begin(name, id)) return await to.SendAsync(copy, cancellationToken); });
        }
    }

    private sealed class Worker : IAsyncDisposable
    {
        private readonly System.Threading.Channels.Channel<Func<Task>> _work = System.Threading.Channels.Channel.CreateUnbounded<Func<Task>>();
        private readonly Task _loop;
        public Worker() => _loop = Task.Run(async () => { await foreach (var work in _work.Reader.ReadAllAsync()) await work(); });

        public Task<T> Do<T>(Func<Task<T>> work)
        {
            var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
            _work.Writer.TryWrite(async () => { try { done.SetResult(await work()); } catch (Exception ex) { done.SetException(ex); } });
            return done.Task;
        }

        public async ValueTask DisposeAsync() { _work.Writer.Complete(); await _loop; }
    }

    private sealed class AnsweringAsynchronousOnes : DelegatingHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromResult(Ok(request));
    }

    private sealed class Rewriting : DelegatingHandler
    {
        protected override HttpResponseMessage Send(HttpRequestMessage request, CancellationToken cancellationToken) => base.Send(Rewritten(request), cancellationToken);
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => base.SendAsync(Rewritten(request), cancellationToken);

        private static HttpRequestMessage Rewritten(HttpRequestMessage request)
        {
            request.RequestUri = new Uri("http://gateway.test/projector" + request.RequestUri!.PathAndQuery);
            return request;
        }
    }

    /// <param name="lets">Which of its requests it lets through: the others it has.</param>
    private sealed class Caching(int lets) : DelegatingHandler
    {
        private int _asked;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Interlocked.Increment(ref _asked) == lets ? base.SendAsync(request, cancellationToken) : Task.FromResult(Ok(request));
    }

    private sealed class SendingTwice : DelegatingHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            await base.SendAsync(request, cancellationToken);
            return await base.SendAsync(request, cancellationToken);
        }
    }
}
