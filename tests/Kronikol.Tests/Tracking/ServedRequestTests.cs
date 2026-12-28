using System.Net;
using System.Text.RegularExpressions;
using Kronikol.Constants;
using Kronikol.Tests.Tool;
using Kronikol.Tracking;
using Microsoft.AspNetCore.Http;

namespace Kronikol.Tests.Tracking;

/// <summary>
/// What the request a flow serves says in its tracking headers, for each that reads it (#214). In work a request asked for and a
/// library runs on a flow of its own there is no <c>HttpContext</c>. What the caller handed over sees the request there as it
/// would on the request's own flow. The library's own part of the work can come after the request by design, as a cache's write
/// does, and sees it still.
/// </summary>
[Collection("DiagramsFetcher")]
public class ServedRequestTests
{
    private readonly string _id = "served-" + Guid.NewGuid().ToString("N");

    private static readonly Dictionary<string, Func<IHttpContextAccessor?, string, Task<string>>> Readers = new()
    {
        ["every tracker, for the scenario"] = (accessor, _) =>
            Task.FromResult($"{TestInfoResolver.ResolveWithSource(accessor, Nobody)}"),
        ["CreateHttpFallbackFetcher"] = (accessor, _) =>
            Task.FromResult($"{TestInfoResolver.CreateHttpFallbackFetcher(accessor, Nobody)()}"),
        ["TestTrackingServerBridge"] = (accessor, _) =>
            Task.FromResult($"{TestTrackingServerBridge.GetCurrentTestInfo(accessor!) ?? Nobody()}"),
        ["the HTTP handler, for the scenario and the trace"] = async (accessor, id) =>
        {
            var next = new NextHost();
            using var client = new HttpClient(new TestTrackingMessageHandler(new TestTrackingMessageHandlerOptions
            {
                CallerName = "API",
                CurrentTestInfoFetcher = Nobody
            }, accessor) { InnerHandler = next });
            var uri = new Uri($"http://stock/{id}/{Guid.NewGuid():N}");
            await client.GetAsync(uri, TestContext.Current.CancellationToken);
            return $"{Recorded(uri)}, and the next host reads {next.Read}";
        },
        ["the message tracker, for the scenario and the trace"] = (accessor, id) =>
        {
            var tracker = new MessageTracker(new MessageTrackerOptions { CallerName = "API", ServiceName = "Bus", CurrentTestInfoFetcher = Nobody, UseHttpContextCorrelation = true }, accessor);
            var uri = new Uri($"bus://topic/{id}/{Guid.NewGuid():N}");
            tracker.TrackSendEvent("Publish", "Bus", uri);
            return Task.FromResult(Recorded(uri));
        }
    };

    public static TheoryData<string> WhoReads => new(Readers.Keys);

    public static TheoryData<string> WhoReadsWithoutAnAccessor => new(Readers.Keys.Where(r => r != "TestTrackingServerBridge"));

    /// <summary>
    /// The two extensions that read the trace have a fact of their own, <c>A_call_in_a_flow_given_its_callers_carries_the_requests_trace</c>,
    /// in <c>Kronikol.Tests.Grpc</c> and <c>Kronikol.Tests.Kafka</c>.
    /// </summary>
    [Theory]
    [MemberData(nameof(WhoReads))]
    public Task Work_a_request_asked_for_reads_that_request(string who) => InARequest(async (accessor, end) =>
    {
        Task<string> Read() => Readers[who](accessor, _id);
        var whileServed = await Read();
        Assert.Contains(_id, whileServed, StringComparison.Ordinal);
        var flow = CallersFlow.Capture(accessor);

        Assert.Contains("nobody", await Cut(Read), StringComparison.Ordinal); // it is not there by itself
        Assert.Equal(whileServed, await Cut(() => Given(flow, () => CallersFlow.Do(Read))));
        Assert.Equal(whileServed, await Cut(() => Given(flow, Read)));

        end();

        // The library's own part of the work, on a flow of its own and on the request's.
        Assert.Equal(whileServed, await Cut(() => Given(flow, Read)));
        Assert.Equal(whileServed, await Given(flow, Read));
    });

    /// <summary>
    /// What the caller handed over can start something that lives on, a consumer or another host. On the request's own flow that
    /// stops being the request's when it ends, and would otherwise be recorded as its for the rest of the run.
    /// </summary>
    [Theory]
    [MemberData(nameof(WhoReads))]
    public Task What_the_caller_handed_over_does_not_see_a_request_that_has_ended(string who) => InARequest(async (accessor, end) =>
    {
        Task<string> Read() => Readers[who](accessor, _id);
        var flow = CallersFlow.Capture(accessor);
        end();

        Assert.Contains("nobody", await Read(), StringComparison.Ordinal);
        Assert.Contains("nobody", await Cut(() => Given(flow, () => CallersFlow.Do(Read))), StringComparison.Ordinal);
        Assert.Contains("nobody", await Given(flow, () => CallersFlow.Do(Read)), StringComparison.Ordinal);
        // The part after it is the library's own again.
        Assert.Contains(_id, await Cut(() => Given(flow, async () =>
        {
            await CallersFlow.Do(Read);
            return await Read();
        })), StringComparison.Ordinal);
    });

    /// <summary>
    /// Work inside that work can be done there and then, on the flow that asked for it: a cache does so for a key it will not take.
    /// That flow is then in the part of the outer work it was in.
    /// </summary>
    [Fact]
    public Task Work_done_there_and_then_gives_back_which_part_its_caller_was_in() => InARequest(async (accessor, end) =>
    {
        var flow = CallersFlow.Capture(accessor);
        end();

        Assert.Equal((false, true), await Cut(() => Given(flow, async () => (
            await CallersFlow.Do(() => SeesTheRequestAfterWorkDoneHere()),
            await SeesTheRequestAfterWorkDoneHere()))));

        Task<bool> SeesTheRequestAfterWorkDoneHere()
        {
            var inner = CallersFlow.Capture(accessor);
            inner.Resume();
            CallersFlow.Do(() => 0);
            inner.Leave();
            return Task.FromResult(ServedRequest.Of(accessor)?.Scenario?.Id == _id);
        }
    });

    /// <summary>
    /// Not even the library's own part is the request's, once that has ended, where something in it has said whose it is, or that
    /// it is nobody's.
    /// </summary>
    [Fact]
    public Task What_has_named_a_scenario_of_its_own_is_not_a_request_that_has_ended() => InARequest(async (accessor, end) =>
    {
        var flow = CallersFlow.Capture(accessor);
        end();

        Assert.Equal([_id, "in a scope", _id, "detached", _id, "a message's", "nobody"], await Cut(() => Given(flow, () => Task.FromResult(new[]
        {
            Whose(),
            In(TestIdentityScope.Begin("Another test", "in a scope")),
            Whose(),
            In(TestIdentityScope.Detach()),
            Whose(),
            After(() => TestIdentityScope.SetFromMessage("Another test", "a message's")),
            After(TestIdentityScope.ClearMessageIdentity)
        }))));

        string Whose() => TestIdentityScope.IsDetached ? "detached" : ServedRequest.Of(accessor)?.Scenario?.Id ?? TestIdentityScope.Current?.Id ?? "nobody";

        string In(IDisposable scope)
        {
            using (scope)
                return Whose();
        }

        string After(Action change)
        {
            change();
            return Whose();
        }
    });

    /// <summary>While a request is served it comes before a scope begun in it, wherever the work runs.</summary>
    [Fact]
    public Task A_request_still_served_comes_before_a_scope_the_work_begins() => InARequest(async (accessor, _) =>
    {
        var flow = CallersFlow.Capture(accessor);

        Assert.Equal(_id, await Work());
        Assert.Equal(_id, await Cut(() => Given(flow, () => CallersFlow.Do(Work))));
        Assert.Equal(_id, await Cut(() => Given(flow, Work)));

        Task<string?> Work()
        {
            using (TestIdentityScope.Begin("Another test", "another-id"))
                return Task.FromResult(TestInfoResolver.ResolveWithSource(accessor, Nobody)?.Id);
        }
    });

    /// <summary>
    /// A suite can make its lookup read the request first (<c>CreateHttpFallbackFetcher</c>), for a tracker that has no accessor.
    /// The lookup is asked where the caller was, and has to know there whose work it is asked for.
    /// </summary>
    [Fact]
    public Task A_lookup_that_reads_the_request_finds_it_too() => InARequest(async (accessor, end) =>
    {
        var lookup = TestInfoResolver.CreateHttpFallbackFetcher(accessor, Nobody);
        var flow = CallersFlow.Capture(accessor);

        Assert.Equal(_id, await Cut(() => Given(flow, () => CallersFlow.Do(Asked))));
        end();
        Assert.Equal(_id, await Cut(() => Given(flow, Asked)));
        Assert.Equal("nobody", await Cut(() => Given(flow, () => CallersFlow.Do(Asked))));

        Task<string?> Asked() => Task.FromResult(TestInfoResolver.ResolveWithSource(null, lookup)?.Id);
    });

    /// <summary>
    /// A tracker given no accessor does not see the request in the request's own flow, so it does not in the work's either, or a
    /// fetch would be recorded otherwise when it is cut.
    /// </summary>
    [Theory]
    [MemberData(nameof(WhoReadsWithoutAnAccessor))]
    public Task A_reader_given_no_accessor_reads_no_request(string who) => InARequest(async (accessor, _) =>
    {
        var flow = CallersFlow.Capture(accessor);

        Assert.Contains("nobody", await Cut(() => Given(flow, () => Readers[who](null, _id))), StringComparison.Ordinal);
    });

    /// <summary>What Kronikol cannot read must not fail the application's call.</summary>
    [Theory]
    [MemberData(nameof(WhoReads))]
    public async Task An_accessor_that_throws_reads_no_request(string who) =>
        Assert.Contains("nobody", await Readers[who](new ThrowingAccessor(), _id), StringComparison.Ordinal);

    [Fact]
    public Task A_flow_that_serves_a_request_itself_reads_that_one() => InARequest(async (accessor, _) =>
    {
        var flow = CallersFlow.Capture(accessor);
        var own = RequestHeaderAccessor.For("Another test", "another-id");
        var notATests = new RequestHeaderAccessor(new DefaultHttpContext());

        var (ownScenario, none) = await Cut(() => Given(flow, () => Task.FromResult((ServedRequest.Of(own)?.Scenario?.Id, ServedRequest.Of(notATests)?.Scenario?.Id))));

        Assert.Equal("another-id", ownScenario);
        Assert.Null(none);
    });

    /// <summary>
    /// Another tool can write the trace header in some other form, or leave it out. The message tracker tells the two apart, in
    /// the request's flow and in the work's alike.
    /// </summary>
    [Theory]
    [InlineData("not-a-guid", AttributionSource.RequestHeader)]
    [InlineData(null, AttributionSource.TestContext)]
    public Task A_message_keeps_its_scenario_whatever_its_requests_trace_is(string? trace, AttributionSource source) => InARequest(async (accessor, end) =>
    {
        var flow = CallersFlow.Capture(accessor);

        var whileServed = await Track();
        end();
        var cut = await Cut(() => Given(flow, Track));

        Assert.Equal((source, _id, true), whileServed);
        Assert.Equal(whileServed, cut);

        Task<(AttributionSource?, string, bool OwnTrace)> Track()
        {
            var tracker = new MessageTracker(new MessageTrackerOptions { CallerName = "API", ServiceName = "Bus", CurrentTestInfoFetcher = () => ("The same test", _id), UseHttpContextCorrelation = true }, accessor);
            var pair = tracker.TrackMessageRequest("Publish", "Bus", new Uri("bus://topic/" + _id), new { });
            var log = RequestResponseLogger.RequestAndResponseLogs.Single(l => l.RequestResponseId == pair);
            return Task.FromResult((log.AttributionSource, log.TestId, log.TraceId == pair));
        }
    }, trace);

    [Fact]
    public Task A_name_that_is_not_plain_ASCII_is_read_as_the_test_named_it() => InARequest(async (accessor, end) =>
    {
        accessor.HttpContext!.Request.Headers[TestTrackingHttpHeaders.CurrentTestNameHeader] = TrackingHeaderValue.Encode("Crème brûlée");
        var flow = CallersFlow.Capture(accessor);
        end();

        Assert.Equal("Crème brûlée", await Cut(() => Given(flow, () => Task.FromResult(ServedRequest.Of(accessor)?.Scenario?.Name))));
    });

    /// <summary>
    /// The request is read in one place, so that work done on another flow reads what its caller's request said. What still reads
    /// an <c>HttpContext</c> itself is named here with why.
    /// </summary>
    [Fact]
    public void No_tracker_reads_the_request_itself()
    {
        var left = new Dictionary<string, string>
        {
            ["Kronikol/Tracking/CallersFlow.cs"] = "asks whether the request is still served, and reads nothing of it",
            ["Kronikol/Tracking/MessageTracker.cs"] = "IsCurrentRequestFromMyHost asks which host is serving",
            ["Kronikol/Tracking/ServedRequest.cs"] = "is the one place",
            ["Kronikol/Tracking/TestTrackingContextMiddleware.cs"] = "is given the request it runs in",
            ["Kronikol/Tracking/TestTrackingMessageHandler.cs"] = "copies the headers HeadersToForward names, which a cut fetch does not have (plans/HYBRIDCACHE_IDENTITY_PLAN.md Q5)"
        };
        var src = Path.Combine(BuiltTool.RepoRoot, "src");

        var readers = Directory.EnumerateFiles(src, "*.cs", SearchOption.AllDirectories)
            .Where(f => !Regex.IsMatch(f, @"[\\/](bin|obj)[\\/]"))
            .Where(f => File.ReadLines(f).Any(l => !l.TrimStart().StartsWith("//", StringComparison.Ordinal) && Regex.IsMatch(l, @"\bHttpContext\b")))
            .Select(f => Path.GetRelativePath(src, f).Replace('\\', '/')).Order(StringComparer.Ordinal);

        Assert.Equal(left.Keys.Order(StringComparer.Ordinal), readers);
    }

    /// <summary>
    /// Runs a fact as a request's own code, seeing the request as ASP.NET Core shows it: in that flow and in what inherits it, until
    /// it ends.
    /// </summary>
    private Task InARequest(Func<HttpContextAccessor, Action, Task> fact) => InARequest(fact, Guid.NewGuid().ToString());

    private Task InARequest(Func<HttpContextAccessor, Action, Task> fact, string? trace) => Task.Run(async () =>
    {
        var context = RequestHeaderAccessor.For("A test", _id).HttpContext!;
        if (trace is not null)
            context.Request.Headers[TestTrackingHttpHeaders.TraceIdHeader] = trace;
        var accessor = new HttpContextAccessor { HttpContext = context };
        await fact(accessor, () => accessor.HttpContext = null);
    });

    /// <summary>What a library's own part of the work comes to, where it was given its caller's flow.</summary>
    private static async Task<T> Given<T>(CallersFlow flow, Func<Task<T>> work)
    {
        flow.Resume();
        return await work();
    }

    private static (string Name, string Id) Nobody() => ("Nobody's test", "nobody");

    /// <summary>The call made to <paramref name="uri"/>: whose it is, how that was found, and its trace.</summary>
    private static string Recorded(Uri uri)
    {
        var log = RequestResponseLogger.RequestAndResponseLogs.Single(l => l.Type == RequestResponseType.Request && l.Uri == uri);
        return $"{log.TestName} {log.TestId}, by {log.AttributionSource}, in the trace {log.TraceId}";
    }

    private static Task<T> Cut<T>(Func<Task<T>> work)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        ThreadPool.UnsafeQueueUserWorkItem(_ => Run(), null);
        return done.Task;

        async void Run()
        {
            try
            {
                done.SetResult(await work());
            }
            catch (Exception e)
            {
                done.SetException(e);
            }
        }
    }

    private sealed class ThrowingAccessor : IHttpContextAccessor
    {
        public HttpContext? HttpContext
        {
            get => throw new ObjectDisposedException(nameof(HttpContext));
            set => throw new NotSupportedException();
        }
    }

    private sealed class NextHost : HttpMessageHandler
    {
        public string Read { get; private set; } = "";

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string Header(string name) => request.Headers.TryGetValues(name, out var values) ? values.Single() : "nothing";
            Read = $"{Header(TestTrackingHttpHeaders.CurrentTestNameHeader)} {Header(TestTrackingHttpHeaders.CurrentTestIdHeader)}, in the trace {Header(TestTrackingHttpHeaders.TraceIdHeader)}";
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        }
    }
}
