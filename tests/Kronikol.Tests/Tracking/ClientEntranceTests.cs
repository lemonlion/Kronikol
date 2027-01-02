using Kronikol.Reports;
using Kronikol.Tests.Reports;
using Kronikol.Tracking;

namespace Kronikol.Tests.Tracking;

/// <summary>
/// What makes up for a request a handler in front of Kronikol's answered (#198, plans/TRACKER_VERDICTS_PLAN.md §5.1): a record of
/// the same call, whoever wrote it, made while the request was in the client.
/// </summary>
public class ClientEntranceTests
{
    [Theory]
    [InlineData("by another client", false)]
    [InlineData("under a gateway's path", false)]
    [InlineData("under the path a gateway leaves of it", false)]
    [InlineData("under a label of the stub's own", false)]
    [InlineData("under such a label, at the service's root", false)]
    [InlineData("under such a label, at the root of another service", true)]
    [InlineData("under such a label, at another path", true)]
    [InlineData("under a label at an address that names no host", true)]
    [InlineData("as a command to a database of that name", true)]
    [InlineData("at the service's root", true)]
    [InlineData("with its method written small", false)]
    [InlineData("as nobody's, its scenario having ended", false)]
    [InlineData("before it", true)]
    [InlineData("after it", true)]
    [InlineData("by another method", true)]
    [InlineData("of another path", true)]
    [InlineData("of a path that only ends in the same letters", true)]
    [InlineData("in another test", true)]
    [InlineData("of an answer alone", true)]
    public async Task A_record_makes_up_for_a_request_where_it_is_the_same_call_made_while_that_was_in_the_client(string record, bool missing)
    {
        var (tracker, log) = await AnsweredInFront("http://projector.test/v1/projections?of=1");
        var call = Assert.Single(tracker.Entrance!.Answered);
        log = record switch
        {
            "by another client" => log with { Uri = new("http://stub.test/v1/projections") },
            "under a gateway's path" => log with { Uri = new("http://gateway.test/projector/v1/projections") },
            "under the path a gateway leaves of it" => log with { Uri = new("http://projector.test/projections") },
            "under a label of the stub's own" => log with { Method = "Read the projection" },
            "under such a label, at the service's root" => log with { Method = "Read the projection", Uri = new("http://projector.test/") },
            "under such a label, at the root of another service" => log with { Method = "Search", Uri = new("http://search.test/") },
            "under a label at an address that names no host" => log with { Method = "Charge", Uri = new("projections", UriKind.Relative) },
            "under such a label, at another path" => log with { Method = "Read the projection", Uri = new("http://projector.test/invites") },
            "as a command to a database of that name" => log with { Method = "Select", Uri = new("sql://localhost/v1/projections") },
            "at the service's root" => log with { Uri = new("http://projector.test/") },
            "with its method written small" => log with { Method = "get" },
            "as nobody's, its scenario having ended" => log with { TestId = TestIdentityScope.UnknownTestId },
            "before it" => log with { Timestamp = call.From.AddTicks(-1) },
            "after it" => log with { Timestamp = call.To.AddTicks(1) },
            "by another method" => log with { Method = HttpMethod.Post },
            "of another path" => log with { Uri = new("http://projector.test/v1/projections/1") },
            "of a path that only ends in the same letters" => log with { Uri = new("http://projector.test/all-v1/projections") },
            "in another test" => log with { TestId = "order-2" },
            "of an answer alone" => log with { Type = RequestResponseType.Response },
            _ => throw new ArgumentOutOfRangeException(nameof(record), record, null)
        };

        Assert.Equal(missing, Review(tracker, log).Bypassed);
    }

    /// <summary>Every path under the root ends as the root does.</summary>
    [Fact]
    public async Task A_folder_asked_for_on_the_way_does_not_make_up_for_a_request_to_the_root()
    {
        var (tracker, log) = await AnsweredInFront("http://projector.test/");

        Assert.True(Review(tracker, log with { Uri = new("http://token.test/tokens/") }).Bypassed);
        Assert.False(Review(tracker, log with { Uri = new("http://stub.test/") }).Bypassed);
    }

    /// <summary>What a user clicked is logged as a request to the page it was on, and is no record of a call (#137), where a stub's own label is.</summary>
    [Theory]
    [InlineData("http://projector.test/")]
    [InlineData("http://shop.test/")]
    public async Task A_click_made_meanwhile_does_not_make_up_for_a_request_to_the_root(string page)
    {
        var (tracker, log) = await AnsweredInFront("http://projector.test/");

        Assert.True(Review(tracker, log with { Method = "Click \"Pay\"", Uri = new(page), IsUserAction = true }).Bypassed);
        // Under whatever name the stub gives the service: a run that writes each answer down lacks none.
        Assert.False(Review(tracker, log with { Method = "Read the projections", Uri = new(page) }).Bypassed);
    }

    /// <summary>
    /// A step's bar, an assertion's note and the Setup/Action boundary are logged as requests to the root of an address of Kronikol's own,
    /// and are no record of a call (#137): a test that waits for two things at once draws one while the other's request is in the client.
    /// </summary>
    [Theory]
    [InlineData("a bar's start")]
    [InlineData("a bar's end")]
    [InlineData("a boundary")]
    public async Task A_marker_drawn_meanwhile_does_not_make_up_for_a_request_to_the_root(string drawn)
    {
        var (tracker, log) = await AnsweredInFront("http://projector.test/");
        // As DefaultTrackingDiagramOverride logs them.
        var marker = log with
        {
            TestName = log.TestId, Method = "", Uri = new("http://override.com"), ServiceName = "", CallerName = "",
            IsOverrideStart = drawn == "a bar's start", IsOverrideEnd = drawn == "a bar's end", IsActionStart = drawn == "a boundary"
        };

        Assert.True(marker.IsDiagramMarker);
        Assert.True(Review(tracker, marker).Bypassed);
    }

    /// <summary>
    /// A status page asks two services at once, and each has a stub in front of Kronikol's handler: a third's record is one of theirs at
    /// the most. A request handed on to another client, which hands it on again, is one call all the way down, and one record.
    /// </summary>
    [Theory]
    [InlineData(0, 10, 1, 11, false)]
    [InlineData(0, 10, 1, 9, true)]
    public void One_record_makes_up_for_one_request_and_for_those_it_was_handed_on_by(int from, int to, int secondFrom, int secondTo, bool both)
    {
        var start = DateTimeOffset.UtcNow;
        ClientEntrance.Call Asked(int after, int until) => new("order-1", "An order is placed", "GET", "orders.test", "/health", start.AddMilliseconds(after), start.AddMilliseconds(until));
        var records = new RecordedCalls([Record("http://payments.test/health", start.AddMilliseconds(5))]);

        var ending = new[] { Asked(from, to), Asked(secondFrom, secondTo) }.OrderBy(c => c.To).ToArray();
        Assert.True(records.Take(ending[0]));
        Assert.Equal(both, records.Take(ending[1]));
    }

    /// <summary>
    /// A client that is polled, and always answered in front, takes no more memory than it needs to be named; and what one test did a
    /// thousand times leaves room for what the next did once.
    /// </summary>
    [Fact]
    public async Task Requests_past_a_scenarios_first_hundred_are_counted_and_not_kept()
    {
        var test = ("An order is placed", "order-1");
        var tracker = new TestTrackingMessageHandler(new TestTrackingMessageHandlerOptions { CallerName = "Orders API", CurrentTestInfoFetcher = () => test });
        tracker.Entrance = new ClientEntrance("ProjectorClient", tracker, [typeof(AnsweringOnceAt)]);
        using var client = new HttpMessageInvoker(new ClientEntrance.Handler(tracker.Entrance) { InnerHandler = new LostCallContract.Answering() });
        Task Ask() => client.SendAsync(new HttpRequestMessage(HttpMethod.Get, "http://projector.test/projections"), TestContext.Current.CancellationToken);
        for (var i = 0; i < 105; i++) await Ask();
        test = ("An order is paid", "order-2");
        await Ask();

        Assert.Equal(101, tracker.Entrance.Answered.Count());
        Assert.Contains(TrackerReview.Of([tracker], [], []).ConsoleLines(), l => l.Contains(": ProjectorClient (101+) in ", StringComparison.Ordinal));
        Assert.Contains("106 sent, none seen; 101+ missing from 2 scenario(s)", DiagnosticPage.Html(components: [tracker]), StringComparison.Ordinal);
        Assert.Contains("106 sent, none seen; 1 missing from 1 scenario(s): An order is paid", DiagnosticPage.Html(components: [tracker], features: DiagnosticPage.Holding("order-2")), StringComparison.Ordinal);

        // Where a stub wrote each of them down nothing is known of the rest, and where they are of a test the report does not hold, all is.
        var records = tracker.Entrance.Answered.Select(a => Record("http://projector.test/projections", a.From) with { TestId = a.TestId }).ToArray();
        Assert.Contains("answered (AnsweringOnceAt): 101+ recorded meanwhile under its path</li>", DiagnosticPage.Html(records, [tracker]), StringComparison.Ordinal);
        Assert.Contains("answered (AnsweringOnceAt): 106 no scenario would show</li>", DiagnosticPage.Html(components: [tracker], features: DiagnosticPage.Holding("another's")), StringComparison.Ordinal);
    }

    /// <summary>The suite's assembly refers to the application's, and is referred to by none of them. Where they are one, nothing tells them apart.</summary>
    [Theory]
    [InlineData("Microsoft.AspNetCore.TestHost", typeof(Microsoft.AspNetCore.TestHost.TestServer), true)]
    [InlineData("Microsoft.AspNetCore.TestHost", typeof(Microsoft.AspNetCore.Http.HttpContext), true)]     // of an assembly it refers to
    [InlineData("Microsoft.AspNetCore.TestHost", typeof(ClientEntranceTests), false)]
    [InlineData("Microsoft.AspNetCore.TestHost, Version=10.0.0.0, Culture=neutral", typeof(Microsoft.AspNetCore.TestHost.TestServer), true)]    // a full name, set by hand
    [InlineData("The Shop, 2026", typeof(Microsoft.AspNetCore.TestHost.TestServer), false)]
    [InlineData("Kronikol.Tests", typeof(Microsoft.AspNetCore.TestHost.TestServer), false)]               // a host the suite builds itself
    [InlineData("Not.Loaded", typeof(Microsoft.AspNetCore.TestHost.TestServer), false)]
    [InlineData(null, typeof(Microsoft.AspNetCore.TestHost.TestServer), false)]
    public void A_handler_is_the_applications_where_an_assembly_of_its_own_refers_to_it(string? application, Type handler, bool its) =>
        Assert.Equal(its, HostedApplication.Brought(handler, application));

    private static TrackerReview.Client Review(TestTrackingMessageHandler tracker, RequestResponseLog log) => Assert.Single(TrackerReview.Of([tracker], [], [log]).Clients);

    /// <summary>One request of a scenario's that a stub in front answered, and a record of it, made as it came in.</summary>
    private static async Task<(TestTrackingMessageHandler Tracker, RequestResponseLog Log)> AnsweredInFront(string address)
    {
        var tracker = Tracker("ProjectorClient");
        using var client = new HttpMessageInvoker(new ClientEntrance.Handler(tracker.Entrance!) { InnerHandler = new LostCallContract.Answering() });
        await client.SendAsync(new HttpRequestMessage(HttpMethod.Get, address), TestContext.Current.CancellationToken);

        return (tracker, Record(address, tracker.Entrance!.Answered.Single().From));
    }

    private static TestTrackingMessageHandler Tracker(string client)
    {
        var tracker = new TestTrackingMessageHandler(new TestTrackingMessageHandlerOptions { CallerName = "Orders API", CurrentTestInfoFetcher = () => ("An order is placed", "order-1") });
        tracker.Entrance = new ClientEntrance(client, tracker, [typeof(AnsweringOnceAt)]);
        return tracker;
    }

    private static RequestResponseLog Record(string address, DateTimeOffset at) =>
        new("An order is placed", "order-1", HttpMethod.Get, null, new Uri(address), [], "Projector", "Orders API",
            RequestResponseType.Request, Guid.NewGuid(), Guid.NewGuid(), false) { Timestamp = at };

    private sealed class AnsweringOnceAt : DelegatingHandler;
}
