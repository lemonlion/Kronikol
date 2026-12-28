using Kronikol.Ingestion;
using Kronikol.Query;
using Kronikol.Reports;
using Kronikol.Tracking;

namespace Kronikol.Tests.Ingestion;

/// <summary>
/// Attribution for captures that arrive without a test identity — a database tee, a shared sidecar, an
/// OTLP exporter — and the phase a step window lends the traffic that happened inside it.
/// </summary>
[Collection("DiagramsFetcher")]
public class IngestAttributionTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "kronikol-attribution-" + Guid.NewGuid().ToString("N"));
    private static readonly DateTimeOffset T0 = new(2026, 8, 22, 10, 0, 0, TimeSpan.Zero);

    public IngestAttributionTests()
    {
        Directory.CreateDirectory(_dir);
        RequestResponseLogger.Redaction = null;
    }

    public void Dispose()
    {
        RequestResponseLogger.Redaction = null;
        DefaultDiagramsFetcher.Reset();
        try { Directory.Delete(_dir, true); } catch { /* best effort */ }
    }

    private static InteractionRecord Anonymous(string service, double atSecond, string testId = "", string? pairId = null, string type = "Request") => new()
    {
        Type = type,
        Method = "GET",
        Uri = $"http://{service}/op",
        ServiceName = service,
        CallerName = "data-insights",
        TestId = testId,
        RequestResponseId = pairId,
        Timestamp = T0.AddSeconds(atSecond),
    };

    private static readonly TestRunRecord[] TwoTests =
    [
        new() { Event = "start", TestId = "first", TestName = "first", Timestamp = T0.AddSeconds(1) },
        new() { Event = "end", TestId = "first", Status = "passed", Timestamp = T0.AddSeconds(5) },
        new() { Event = "start", TestId = "second", TestName = "second", Timestamp = T0.AddSeconds(10) },
        new() { Event = "end", TestId = "second", Status = "passed", Timestamp = T0.AddSeconds(15) },
    ];

    [Fact]
    public void A_record_inside_a_test_window_is_attributed_to_it_and_one_outside_is_left_alone()
    {
        var windows = IngestAttribution.BuildWindows(TwoTests);

        var (records, attributed) = IngestAttribution.AttributeByWindow(
            [Anonymous("redis", 2), Anonymous("redis", 12), Anonymous("redis", 8)], windows);

        Assert.Equal(2, attributed);
        Assert.Equal("first", records[0].TestId);
        Assert.Equal("second", records[1].TestId);
        Assert.Equal("", records[2].TestId); // between the two tests: nothing claims it
    }

    [Fact]
    public void The_window_boundaries_are_inclusive()
    {
        var windows = IngestAttribution.BuildWindows(TwoTests);

        var (records, _) = IngestAttribution.AttributeByWindow([Anonymous("redis", 1), Anonymous("redis", 5)], windows);

        Assert.Equal("first", records[0].TestId);
        Assert.Equal("first", records[1].TestId);
    }

    [Fact]
    public void When_windows_overlap_the_test_that_started_latest_wins()
    {
        // Nested or overlapping tests: the innermost one is the one that caused the traffic.
        var windows = IngestAttribution.BuildWindows(
        [
            new TestRunRecord { Event = "start", TestId = "outer", Timestamp = T0 },
            new TestRunRecord { Event = "end", TestId = "outer", Timestamp = T0.AddSeconds(20) },
            new TestRunRecord { Event = "start", TestId = "inner", Timestamp = T0.AddSeconds(5) },
            new TestRunRecord { Event = "end", TestId = "inner", Timestamp = T0.AddSeconds(10) },
        ]);

        var (records, _) = IngestAttribution.AttributeByWindow(
            [Anonymous("redis", 7), Anonymous("redis", 15)], windows);

        Assert.Equal("inner", records[0].TestId);
        Assert.Equal("outer", records[1].TestId);
    }

    [Fact]
    public void Two_windows_that_start_at_the_same_instant_resolve_to_the_first_one_seen()
    {
        // A tie has to break somewhere; it breaks deterministically, in file order.
        var windows = IngestAttribution.BuildWindows(
        [
            new TestRunRecord { Event = "start", TestId = "a", Timestamp = T0 },
            new TestRunRecord { Event = "end", TestId = "a", Timestamp = T0.AddSeconds(10) },
            new TestRunRecord { Event = "start", TestId = "b", Timestamp = T0 },
            new TestRunRecord { Event = "end", TestId = "b", Timestamp = T0.AddSeconds(10) },
        ]);

        var (records, _) = IngestAttribution.AttributeByWindow([Anonymous("redis", 5)], windows);

        Assert.Equal("a", records[0].TestId);
    }

    [Fact]
    public void A_response_follows_its_request_even_when_it_lands_after_the_test_ended()
    {
        // A slow query answered after the test's end record must not be orphaned or, worse, given to
        // whatever test happened to start next.
        var windows = IngestAttribution.BuildWindows(TwoTests);

        var (records, _) = IngestAttribution.AttributeByWindow(
        [
            Anonymous("mongo", 4, pairId: "pair-1"),
            Anonymous("mongo", 11, pairId: "pair-1", type: "Response"),
        ], windows);

        Assert.Equal("first", records[0].TestId);
        Assert.Equal("first", records[1].TestId);
    }

    [Theory]
    [InlineData(WindowAttributionMode.InnermostWins)]
    [InlineData(WindowAttributionMode.ExclusiveOnly)]
    public void A_response_read_before_its_request_follows_it_to_its_test(WindowAttributionMode mode)
    {
        // The same call with its response line first, as captures split over two files can give it. The response was
        // judged on its own timestamp and given to the next test, the case the rule above exists for.
        var windows = IngestAttribution.BuildWindows(TwoTests);

        var (records, attributed, ambiguous) = IngestAttribution.AttributeByWindow(
        [
            Anonymous("mongo", 11, pairId: "pair-1", type: "Response"),
            Anonymous("mongo", 4, pairId: "pair-1"),
        ], windows, mode);

        Assert.Equal("first", records[0].TestId);
        Assert.Equal("first", records[1].TestId);
        Assert.Equal(2, attributed);
        Assert.Equal(0, ambiguous);
    }

    [Fact]
    public void A_response_read_before_a_request_that_names_its_test_follows_it()
    {
        var windows = IngestAttribution.BuildWindows(TwoTests);

        var (records, attributed) = IngestAttribution.AttributeByWindow(
        [
            Anonymous("mongo", 11, pairId: "pair-1", type: "Response"),
            Anonymous("mongo", 4, testId: "first", pairId: "pair-1"),
        ], windows);

        Assert.Equal("first", records[0].TestId);
        Assert.Equal("first", records[1].TestId);
        Assert.Equal(1, attributed);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_response_whose_request_is_in_no_window_stays_with_it(bool responseFirst)
    {
        // A call made between two tests and answered inside the second. Its request is in no window, so the response
        // was judged on its own timestamp and given to the second test, which then showed half a call it never made.
        var windows = IngestAttribution.BuildWindows(TwoTests);
        var request = Anonymous("mongo", 8, pairId: "gap");
        var response = Anonymous("mongo", 11, pairId: "gap", type: "Response");

        var (records, attributed) = IngestAttribution.AttributeByWindow(responseFirst ? [response, request] : [request, response], windows);

        Assert.All(records, r => Assert.Equal("", r.TestId));
        Assert.Equal(0, attributed);
    }

    [Fact]
    public void Under_exclusive_only_a_response_whose_request_two_windows_held_stays_with_it()
    {
        var windows = IngestAttribution.BuildWindows(
        [
            new TestRunRecord { Event = "start", TestId = "a", Timestamp = T0.AddSeconds(1) },
            new TestRunRecord { Event = "end", TestId = "a", Status = "passed", Timestamp = T0.AddSeconds(20) },
            new TestRunRecord { Event = "start", TestId = "b", Timestamp = T0.AddSeconds(5) },
            new TestRunRecord { Event = "end", TestId = "b", Status = "passed", Timestamp = T0.AddSeconds(30) },
        ]);

        // The request is in both windows and the response in b's alone. One call, unattributed whole and counted whole (#179).
        var (records, attributed, ambiguous) = IngestAttribution.AttributeByWindow(
        [
            Anonymous("mongo", 10, pairId: "both"),
            Anonymous("mongo", 25, pairId: "both", type: "Response"),
        ], windows, WindowAttributionMode.ExclusiveOnly);

        Assert.All(records, r => Assert.Equal("", r.TestId));
        Assert.Equal(0, attributed);
        Assert.Equal(2, ambiguous);
    }

    [Fact]
    public void A_response_with_no_request_in_the_capture_is_judged_on_its_own_timestamp()
    {
        // Nothing to follow: the request line was lost.
        var windows = IngestAttribution.BuildWindows(TwoTests);

        var (records, attributed) = IngestAttribution.AttributeByWindow([Anonymous("mongo", 11, pairId: "lost", type: "Response")], windows);

        Assert.Equal("second", records[0].TestId);
        Assert.Equal(1, attributed);
    }

    [Fact]
    public void The_capturer_s_fallback_marker_counts_as_no_identity_at_all()
    {
        var windows = IngestAttribution.BuildWindows(TwoTests);

        var (records, attributed) = IngestAttribution.AttributeByWindow(
            [Anonymous("redis", 2, testId: "session")], windows, fallbackTestId: "session");

        Assert.Equal(1, attributed);
        Assert.Equal("first", records[0].TestId);

        // Without naming the marker, "session" is just another test id and is left alone.
        var (untouched, none) = IngestAttribution.AttributeByWindow([Anonymous("redis", 2, testId: "session")], windows);
        Assert.Equal(0, none);
        Assert.Equal("session", untouched[0].TestId);
    }

    [Fact]
    public void A_record_that_already_names_its_test_is_never_reassigned()
    {
        var windows = IngestAttribution.BuildWindows(TwoTests);

        var (records, attributed) = IngestAttribution.AttributeByWindow([Anonymous("redis", 12, testId: "first")], windows);

        Assert.Equal(0, attributed);
        Assert.Equal("first", records[0].TestId);
    }

    [Fact]
    public void A_test_killed_before_its_end_record_is_bounded_by_the_last_thing_it_did()
    {
        var windows = IngestAttribution.BuildWindows(
        [
            new TestRunRecord { Event = "start", TestId = "killed", Timestamp = T0 },
            new TestRunRecord { Event = "step", TestId = "killed", Text = "the last thing", Timestamp = T0.AddSeconds(7) },
        ]);

        var window = Assert.Single(windows);
        Assert.Equal(T0, window.Start);
        Assert.Equal(T0.AddSeconds(7), window.End);
    }

    private static TestRunRecord[] Attempt(string testId, double start, double end) =>
    [
        new() { Event = "start", TestId = testId, Timestamp = T0.AddSeconds(start) },
        new() { Event = "end", TestId = testId, Status = "passed", Timestamp = T0.AddSeconds(end) },
    ];

    private static (string TestId, double Start, double End)[] Seconds(IEnumerable<IngestAttribution.TestWindow> windows) =>
        [.. windows.Select(w => (w.TestId, (w.Start - T0).TotalSeconds, (w.End - T0).TotalSeconds))];

    [Fact]
    public void A_retried_test_has_a_window_for_each_attempt()
    {
        // A Playwright serial group: b failed, so both ran again. One window from the first start to the last end held what the
        // other test did between the attempts.
        var windows = IngestAttribution.BuildWindows([.. Attempt("a", 0, 4), .. Attempt("b", 5, 9), .. Attempt("a", 10, 14), .. Attempt("b", 15, 19)]);

        Assert.Equal([("a", 0, 4), ("b", 5, 9), ("a", 10, 14), ("b", 15, 19)], Seconds(windows));
    }

    [Fact]
    public void One_attempt_that_two_programs_write_has_one_window_whatever_their_clocks_say()
    {
        // From a real Playwright run (TestData/StepWalk/known/playwright-edges, q2 p2): the fixture writes a start and an end as the
        // test runs, and the reporter writes its own when the test is over, by a clock 93 ms behind. By their times alone the
        // fixture's start follows the reporter's end, as a retry's would. A retry's is written after it too.
        Assert.Equal([("a", 0, 0.166)], Seconds(IngestAttribution.BuildWindows([.. Attempt("a", 0.093, 0.166), .. Attempt("a", 0, 0.078)])));
    }

    [Fact]
    public void A_retry_that_two_programs_write_has_one_window_beside_its_first_attempts()
    {
        var windows = IngestAttribution.BuildWindows(
            [.. Attempt("a", 0.093, 0.166), .. Attempt("a", 0, 0.078), .. Attempt("a", 10.093, 10.166), .. Attempt("a", 10, 10.078)]);

        Assert.Equal([("a", 0, 0.166), ("a", 10, 10.166)], Seconds(windows));
    }

    [Fact]
    public void A_second_start_with_no_end_before_it_is_the_same_attempts()
    {
        // The reference Playwright reporter and its fixture each write a start for one attempt (#265), and either can be first in the file.
        TestRunRecord again = new() { Event = "start", TestId = "a", Timestamp = T0.AddSeconds(0.01) };
        var attempt = Attempt("a", 0, 4);

        Assert.Equal([("a", 0, 4)], Seconds(IngestAttribution.BuildWindows([again, .. attempt])));
        Assert.Equal([("a", 0, 4)], Seconds(IngestAttribution.BuildWindows([attempt[0], again, attempt[1]])));
    }

    [Fact]
    public void A_second_end_before_the_next_start_is_the_same_attempts()
    {
        TestRunRecord again = new() { Event = "end", TestId = "a", Status = "passed", Timestamp = T0.AddSeconds(4.5) };

        Assert.Equal([("a", 0, 4.5), ("a", 10, 14)], Seconds(IngestAttribution.BuildWindows([.. Attempt("a", 0, 4), again, .. Attempt("a", 10, 14)])));
    }

    [Fact]
    public void A_retry_killed_before_its_end_record_is_bounded_by_the_last_thing_it_did()
    {
        // Its first attempt's end closed the one window it had, so what the retry did was in none.
        var windows = IngestAttribution.BuildWindows(
        [
            .. Attempt("killed", 0, 4),
            new TestRunRecord { Event = "start", TestId = "killed", Timestamp = T0.AddSeconds(10) },
            new TestRunRecord { Event = "step", TestId = "killed", Text = "the last thing", Timestamp = T0.AddSeconds(12) },
        ]);

        Assert.Equal([("killed", 0, 4), ("killed", 10, 12)], Seconds(windows));
    }

    [Fact]
    public void A_retry_that_starts_as_another_test_does_resolves_to_the_first_one_in_the_file()
    {
        var windows = IngestAttribution.BuildWindows([.. Attempt("a", 0, 4), .. Attempt("b", 10, 14), .. Attempt("a", 10, 14)]);

        var (records, _) = IngestAttribution.AttributeByWindow([Anonymous("redis", 12)], windows);

        Assert.Equal("b", records[0].TestId);
    }

    [Fact]
    public void Under_exclusive_only_the_instant_one_attempt_ends_and_the_next_begins_is_that_tests()
    {
        // Both of its windows hold the instant, and one test was running.
        var windows = IngestAttribution.BuildWindows([.. Attempt("a", 0, 4), .. Attempt("a", 4, 8)]);

        var (records, attributed, ambiguous) = IngestAttribution.AttributeByWindow([Anonymous("redis", 4)], windows, WindowAttributionMode.ExclusiveOnly);

        Assert.Equal(2, windows.Count);
        Assert.Equal(("a", 1, 0), (records[0].TestId, attributed, ambiguous));
    }

    [Fact]
    public void A_test_that_waits_for_its_retry_contests_no_claim()
    {
        // Both claim the customer, and b made the call while a, which had failed, waited for its second attempt.
        TestRunRecord[] tests = [.. Attempt("a", 0, 4), .. Attempt("b", 5, 9), .. Attempt("a", 10, 14)];
        var claimed = tests.Select(t => t.Is(TestRunRecord.Events.Start) ? t with { Claims = ["cust-1"] } : t);

        var (records, attributed, contested) = IngestAttribution.AttributeByClaims(
            [Anonymous("cust-1", 7), Anonymous("cust-1", 12)], IngestAttribution.BuildClaimWindows(claimed));

        Assert.Equal(["b", "a"], records.Select(r => r.TestId));
        Assert.Equal((2, 0), (attributed, contested));
    }

    [Fact]
    public void A_test_with_no_start_record_bounds_nothing()
    {
        Assert.Empty(IngestAttribution.BuildWindows(
            [new TestRunRecord { Event = "end", TestId = "orphan", Timestamp = T0 }]));
    }

    [Fact]
    public void A_response_after_its_step_ended_takes_its_requests_phase()
    {
        // #130's call b: a database read made inside a 10 ms When step and answered two seconds later.
        var stepWindows = IngestAttribution.BuildStepWindows(
            [new TestRunRecord { Event = "step", TestId = "t", Keyword = "When", Text = "the order is placed", DurationMs = 10, Timestamp = T0 }]);

        var (records, tagged) = IngestAttribution.ApplyPhaseFromSteps(
        [
            Anonymous("db", 0.003, testId: "t", pairId: "b"),
            Anonymous("db", 2, testId: "t", pairId: "b", type: "Response"),
        ], stepWindows);

        Assert.Equal(nameof(TestPhase.Action), records[0].Phase);
        Assert.Equal(nameof(TestPhase.Action), records[1].Phase);
        Assert.Equal(2, tagged);
    }

    [Fact]
    public void A_response_that_lands_in_a_later_step_keeps_its_requests_phase()
    {
        var stepWindows = IngestAttribution.BuildStepWindows(
        [
            new TestRunRecord { Event = "step", TestId = "t", Keyword = "Given", Text = "the seed exists", DurationMs = 1000, Timestamp = T0 },
            new TestRunRecord { Event = "step", TestId = "t", Keyword = "When", Text = "the order is placed", DurationMs = 1000, Timestamp = T0.AddSeconds(1) },
        ]);

        var (records, _) = IngestAttribution.ApplyPhaseFromSteps(
        [
            Anonymous("db", 0.5, testId: "t", pairId: "seed"),
            Anonymous("db", 1.5, testId: "t", pairId: "seed", type: "Response"),
        ], stepWindows);

        Assert.Equal(nameof(TestPhase.Setup), records[0].Phase);
        Assert.Equal(nameof(TestPhase.Setup), records[1].Phase);
    }

    [Fact]
    public void A_response_read_before_its_request_is_judged_on_the_pairs_start()
    {
        var stepWindows = IngestAttribution.BuildStepWindows(
            [new TestRunRecord { Event = "step", TestId = "t", Keyword = "When", Text = "the order is placed", DurationMs = 1000, Timestamp = T0.AddSeconds(1) }]);

        // The response line comes first in the file, and its own timestamp is outside every step.
        var (records, tagged) = IngestAttribution.ApplyPhaseFromSteps(
        [
            Anonymous("db", 5, testId: "t", pairId: "late", type: "Response"),
            Anonymous("db", 1.5, testId: "t", pairId: "late"),
        ], stepWindows);

        Assert.Equal(nameof(TestPhase.Action), records[0].Phase);
        Assert.Equal(nameof(TestPhase.Action), records[1].Phase);
        Assert.Equal(2, tagged);
    }

    [Fact]
    public void A_capturers_phase_on_either_half_is_the_pairs()
    {
        var stepWindows = IngestAttribution.BuildStepWindows(
            [new TestRunRecord { Event = "step", TestId = "t", Keyword = "When", Text = "the order is placed", DurationMs = 5000, Timestamp = T0 }]);

        var (records, _) = IngestAttribution.ApplyPhaseFromSteps(
        [
            Anonymous("db", 1, testId: "t", pairId: "p") with { Phase = nameof(TestPhase.Setup) },
            Anonymous("db", 2, testId: "t", pairId: "p", type: "Response"),
            Anonymous("db", 3, testId: "t", pairId: "q"),
            Anonymous("db", 4, testId: "t", pairId: "q", type: "Response") with { Phase = nameof(TestPhase.Setup) },
        ], stepWindows);

        Assert.All(records, r => Assert.Equal(nameof(TestPhase.Setup), r.Phase));
    }

    [Fact]
    public void Halves_the_capturer_phased_each_keep_their_own()
    {
        var stepWindows = IngestAttribution.BuildStepWindows(
            [new TestRunRecord { Event = "step", TestId = "t", Keyword = "When", Text = "the order is placed", DurationMs = 5000, Timestamp = T0 }]);

        var (records, tagged) = IngestAttribution.ApplyPhaseFromSteps(
        [
            Anonymous("db", 1, testId: "t", pairId: "p") with { Phase = nameof(TestPhase.Setup) },
            Anonymous("db", 2, testId: "t", pairId: "p", type: "Response") with { Phase = nameof(TestPhase.Action) },
        ], stepWindows);

        Assert.Equal(nameof(TestPhase.Setup), records[0].Phase);
        Assert.Equal(nameof(TestPhase.Action), records[1].Phase);
        Assert.Equal(0, tagged);
    }

    [Fact]
    public void When_both_halves_carry_a_phase_the_requests_is_the_pairs()
    {
        // A third record of the pair (a second response line) has no phase of its own, so it takes the pair's: the
        // request's, though the response that carries the other phase is read first.
        var stepWindows = IngestAttribution.BuildStepWindows(
            [new TestRunRecord { Event = "step", TestId = "t", Keyword = "When", Text = "the order is placed", DurationMs = 5000, Timestamp = T0 }]);

        var (records, tagged) = IngestAttribution.ApplyPhaseFromSteps(
        [
            Anonymous("db", 2, testId: "t", pairId: "p", type: "Response") with { Phase = nameof(TestPhase.Action) },
            Anonymous("db", 1, testId: "t", pairId: "p") with { Phase = nameof(TestPhase.Setup) },
            Anonymous("db", 3, testId: "t", pairId: "p", type: "Response"),
        ], stepWindows);

        Assert.Equal(nameof(TestPhase.Action), records[0].Phase);
        Assert.Equal(nameof(TestPhase.Setup), records[1].Phase);
        Assert.Equal(nameof(TestPhase.Setup), records[2].Phase);
        Assert.Equal(1, tagged);
    }

    [Theory]
    [InlineData("7")]
    [InlineData("Teardown")]
    [InlineData(" unknown")]
    public void A_phase_that_names_no_member_is_taken_from_the_steps(string written)
    {
        // The replay reads each of these as Unknown (InteractionRecord.ResolvedPhase), so the pass must too.
        var stepWindows = IngestAttribution.BuildStepWindows(
            [new TestRunRecord { Event = "step", TestId = "t", Keyword = "When", Text = "the order is placed", DurationMs = 5000, Timestamp = T0 }]);

        var (records, tagged) = IngestAttribution.ApplyPhaseFromSteps(
            [Anonymous("db", 1, testId: "t") with { Phase = written }], stepWindows);

        Assert.Equal(nameof(TestPhase.Action), records[0].Phase);
        Assert.Equal(1, tagged);
    }

    [Fact]
    public void A_record_without_a_pair_id_is_phased_on_its_own_timestamp()
    {
        var stepWindows = IngestAttribution.BuildStepWindows(
        [
            new TestRunRecord { Event = "step", TestId = "t", Keyword = "Given", Text = "the seed exists", DurationMs = 1000, Timestamp = T0 },
            new TestRunRecord { Event = "step", TestId = "t", Keyword = "When", Text = "the order is placed", DurationMs = 1000, Timestamp = T0.AddSeconds(1) },
        ]);

        // Neither a missing nor an empty pair id makes a pair, so none of these takes another's phase.
        var (records, tagged) = IngestAttribution.ApplyPhaseFromSteps(
        [
            Anonymous("db", 0.5, testId: "t"),
            Anonymous("db", 1.5, testId: "t", pairId: "", type: "Response"),
            Anonymous("db", 1.6, testId: "t", type: "Response"),
        ], stepWindows);

        Assert.Equal(nameof(TestPhase.Setup), records[0].Phase);
        Assert.Equal(nameof(TestPhase.Action), records[1].Phase);
        Assert.Equal(nameof(TestPhase.Action), records[2].Phase);
        Assert.Equal(3, tagged);
    }

    [Fact]
    public void Tagged_counts_every_record_given_a_phase()
    {
        // #130's repro: call a is answered inside the 10 ms When step, call b two seconds after it.
        var stepWindows = IngestAttribution.BuildStepWindows(
            [new TestRunRecord { Event = "step", TestId = "t", Keyword = "When", Text = "the order is placed", DurationMs = 10, Timestamp = T0 }]);

        var (_, tagged) = IngestAttribution.ApplyPhaseFromSteps(
        [
            Anonymous("api", 0.001, testId: "t", pairId: "a"),
            Anonymous("db", 0.003, testId: "t", pairId: "b"),
            Anonymous("api", 0.008, testId: "t", pairId: "a", type: "Response"),
            Anonymous("db", 2, testId: "t", pairId: "b", type: "Response"),
        ], stepWindows);

        Assert.Equal(4, tagged);
    }

    [Fact]
    public void Phase_from_steps_tags_interactions_with_the_step_they_happened_during()
    {
        var stepWindows = IngestAttribution.BuildStepWindows(
        [
            new TestRunRecord { Event = "step", TestId = "t", Keyword = "Given", Text = "the seed exists", DurationMs = 2000, Timestamp = T0 },
            new TestRunRecord { Event = "step", TestId = "t", Keyword = "And", Text = "the cache is warm", DurationMs = 1000, Timestamp = T0.AddSeconds(2) },
            new TestRunRecord { Event = "step", TestId = "t", Keyword = "When", Text = "the overview opens", DurationMs = 3000, Timestamp = T0.AddSeconds(4) },
            new TestRunRecord { Event = "step", TestId = "t", Keyword = "Then", Text = "the figures show", DurationMs = 1000, Timestamp = T0.AddSeconds(8) },
        ]);

        var (records, tagged) = IngestAttribution.ApplyPhaseFromSteps(
        [
            Anonymous("redis", 1, testId: "t"),      // inside the Given
            Anonymous("redis", 2.5, testId: "t"),    // inside the And, which inherits Setup
            Anonymous("mongo", 5, testId: "t"),      // inside the When
            Anonymous("mongo", 8.5, testId: "t"),    // inside the Then
            Anonymous("mongo", 20, testId: "t"),     // after every step
        ], stepWindows);

        Assert.Equal(4, tagged);
        Assert.Equal(nameof(TestPhase.Setup), records[0].Phase);
        Assert.Equal(nameof(TestPhase.Setup), records[1].Phase);
        Assert.Equal(nameof(TestPhase.Action), records[2].Phase);
        Assert.Equal(nameof(TestPhase.Action), records[3].Phase);
        Assert.Null(records[4].Phase);
    }

    [Fact]
    public void A_marker_record_is_never_given_a_phase()
    {
        var stepWindows = IngestAttribution.BuildStepWindows(
            [new TestRunRecord { Event = "step", TestId = "t", Keyword = "Given", Text = "setup", DurationMs = 5000, Timestamp = T0 }]);
        var marker = Anonymous("redis", 1, testId: "t") with
        {
            Kind = "marker", MarkerKind = "Custom", PlantUml = "\nnote over redis : warm\n\n", Uri = "http://override.com/", ServiceName = "", CallerName = "",
        };
        var call = Anonymous("redis", 2, testId: "t");

        var (records, tagged) = IngestAttribution.ApplyPhaseFromSteps([marker, call], stepWindows);

        Assert.Equal(1, tagged);
        Assert.Null(records[0].Phase);
        Assert.Equal(nameof(TestPhase.Setup), records[1].Phase);
    }

    [Fact]
    public void A_capturer_that_already_knows_the_phase_keeps_it()
    {
        var stepWindows = IngestAttribution.BuildStepWindows(
            [new TestRunRecord { Event = "step", TestId = "t", Keyword = "Given", Text = "setup", DurationMs = 5000, Timestamp = T0 }]);

        var known = Anonymous("redis", 1, testId: "t") with { Phase = "Action" };
        var unknown = Anonymous("redis", 2, testId: "t") with { Phase = "Unknown" };

        var (records, tagged) = IngestAttribution.ApplyPhaseFromSteps([known, unknown], stepWindows);

        Assert.Equal(1, tagged);
        Assert.Equal("Action", records[0].Phase);
        Assert.Equal(nameof(TestPhase.Setup), records[1].Phase);
    }

    [Fact]
    public void Background_and_nested_steps_open_no_phase_window()
    {
        var stepWindows = IngestAttribution.BuildStepWindows(
        [
            new TestRunRecord { Event = "step", TestId = "t", Keyword = "Given", Text = "background", Background = true, DurationMs = 1000, Timestamp = T0 },
            new TestRunRecord { Event = "step", TestId = "t", Keyword = "When", Text = "nested", Level = 1, DurationMs = 1000, Timestamp = T0.AddSeconds(2) },
            new TestRunRecord { Event = "step", TestId = "t", Keyword = "When", Text = "top level", DurationMs = 1000, Timestamp = T0.AddSeconds(4) },
        ]);

        var window = Assert.Single(stepWindows);
        Assert.Equal(T0.AddSeconds(4), window.Start);
        Assert.Equal(TestPhase.Action, window.Phase);
    }

    [Fact]
    public void The_pipeline_wires_window_attribution_and_phases_end_to_end()
    {
        var options = IngestPipeline.DefaultOptions();
        options.ReportsFolderPath = Path.Combine(_dir, "Reports");
        options.GenerateComponentDiagram = false;

        var result = IngestPipeline.Run(new IngestRequest
        {
            // A database tee stamps every line with its session marker; nothing else identifies it.
            Interactions =
            [
                Anonymous("redis", 2, testId: "session"),
                Anonymous("redis", 30, testId: "session"),
            ],
            TestRecords =
            [
                new TestRunRecord { Event = "start", TestId = "first", TestName = "first", Timestamp = T0.AddSeconds(1) },
                new TestRunRecord { Event = "step", TestId = "first", Keyword = "Given", Text = "the seed exists", DurationMs = 3000, Timestamp = T0.AddSeconds(1) },
                new TestRunRecord { Event = "end", TestId = "first", Status = "passed", Timestamp = T0.AddSeconds(5) },
            ],
            Options = options,
            AttributeByTestWindow = true,
            WindowAttributionFallbackId = "session",
            PhaseFromSteps = true,
            FoldUnknownTestsInto = new UnknownTestFold("Traffic outside any test"),
        });

        var scenarios = result.Features.SelectMany(f => f.Scenarios).ToArray();
        var attributed = Assert.Single(scenarios, s => s.Id == "first");
        Assert.Equal("First", attributed.DisplayName); // CapitaliseTitles (default on) re-cases the heading
        // The one inside the test window joined the test; the one at +30s fell into the fold bucket.
        Assert.Contains(scenarios, s => s.DisplayName == "Traffic outside any test");
        // The fold scenario is not a test, and says so to whatever records the run (#75 section 5).
        Assert.True(Assert.Single(scenarios, s => s.DisplayName == "Traffic outside any test").NotATest);
        Assert.False(attributed.NotATest);

        // The step also injects its delimiter bar as an override pair, which the report does not list
        // as an interaction.
        var logs = InteractionsInReport(result).Where(i => i.ScenarioId == "first").ToArray();
        Assert.Equal(nameof(TestPhase.Setup), Assert.Single(logs).Phase);

        // What the pass attributed is the run working as asked: counted for the CLI, not recorded as a diagnostic (#130).
        Assert.DoesNotContain(result.Diagnostics, d => d.Message.Contains("attributed to a test by", StringComparison.Ordinal));
        Assert.Equal(1, result.WindowAttributedRecords);
    }

    [Fact]
    public void Drop_unattributed_discards_only_what_the_predicate_claims_and_folds_the_rest()
    {
        var options = IngestPipeline.DefaultOptions();
        options.ReportsFolderPath = Path.Combine(_dir, "Dropped");
        options.GenerateComponentDiagram = false;

        // Two session-wide capturers: the redis tee sees the seeder's traffic that no test asked for,
        // the mongo tee sees traffic worth showing in the fold bucket.
        var result = IngestPipeline.Run(new IngestRequest
        {
            Interactions =
            [
                Anonymous("redis", 30, testId: "session"),
                Anonymous("mongo", 31, testId: "session"),
                Anonymous("redis", 2, testId: "session"), // inside the test window: attributed, so never offered
            ],
            TestRecords =
            [
                new TestRunRecord { Event = "start", TestId = "first", TestName = "first", Timestamp = T0.AddSeconds(1) },
                new TestRunRecord { Event = "end", TestId = "first", Status = "passed", Timestamp = T0.AddSeconds(5) },
            ],
            Options = options,
            AttributeByTestWindow = true,
            WindowAttributionFallbackId = "session",
            DropUnattributed = record => record.ServiceName == "redis",
            FoldUnknownTestsInto = new UnknownTestFold("Traffic outside any test"),
        });

        // From the written report, not the process-wide store: a test elsewhere in the assembly logs
        // into that store and clears it while this one asserts (the suite flaked on exactly this line,
        // twice - once scoped to this run's ids, which does not survive a clear).
        var mine = InteractionsInReport(result).Where(i => i.Service is "redis" or "mongo").ToArray();
        Assert.Equal(2, mine.Length);
        // The redis line at +30s is gone; the one attributed to the test survived.
        Assert.Single(mine, i => i.Service == "redis" && i.ScenarioId == "first");
        Assert.Single(mine, i => i.Service == "mongo" && i.ScenarioId == "outside-any-test");

        var dropped = Assert.Single(result.Diagnostics, d => d.Kind == DiagnosticKind.DroppedUnattributed);
        Assert.Contains("1 unattributed interaction record(s) dropped", dropped.Message);
    }

    [Fact]
    public void Dropping_a_request_takes_its_response_with_it()
    {
        var options = IngestPipeline.DefaultOptions();
        options.ReportsFolderPath = Path.Combine(_dir, "Pairs");
        options.GenerateComponentDiagram = false;

        var result = IngestPipeline.Run(new IngestRequest
        {
            Interactions =
            [
                Anonymous("redis", 30, testId: "session", pairId: "pair-1"),
                Anonymous("redis", 31, testId: "session", pairId: "pair-1", type: "Response"),
            ],
            TestRecords = [new TestRunRecord { Event = "start", TestId = "first", TestName = "first", Timestamp = T0 }],
            Options = options,
            WindowAttributionFallbackId = "session",
            // The predicate only ever sees requests here; the response has to follow anyway, or the
            // diagram is left with a reply to a call that was never made.
            DropUnattributed = record => record.Type == "Request",
            AllowEmpty = true,
        });

        Assert.DoesNotContain(InteractionsInReport(result), i => i.Service == "redis");
    }

    [Fact]
    public void A_predicate_that_throws_keeps_the_record_and_says_so()
    {
        var options = IngestPipeline.DefaultOptions();
        options.ReportsFolderPath = Path.Combine(_dir, "Throwing");
        options.GenerateComponentDiagram = false;

        var result = IngestPipeline.Run(new IngestRequest
        {
            Interactions = [Anonymous("redis", 30, testId: "session") with { Uri = "redis://db0/user:7 " }],
            TestRecords = [new TestRunRecord { Event = "start", TestId = "first", TestName = "first", Timestamp = T0 }],
            Options = options,
            WindowAttributionFallbackId = "session",
            DropUnattributed = _ => throw new InvalidOperationException("the host's predicate is broken"),
            FoldUnknownTestsInto = new UnknownTestFold("Traffic outside any test"),
        });

        Assert.Contains(InteractionsInReport(result), i => i.Service == "redis");
        // The record's address with the space it ends in, which a diagnostic's line would hide (#233).
        Assert.Contains(result.Diagnostics, d => d.Message.Contains("threw for redis redis://db0/user:7%20: InvalidOperationException: the host's predicate is broken"));
    }

    /// <summary>
    /// Every interaction the written report holds, with the scenario it sits under. Read from the report
    /// and never from the process-global store: parallel test classes log into that store and clear it,
    /// so an assertion over it reads whatever the scheduler left there - a `Contains(redis)` came back
    /// false on a busy run, in a test whose own run had written the record.
    /// </summary>
    private static (string ScenarioId, string Service, string? Phase)[] InteractionsInReport(IngestResult result)
    {
        using var document = System.Text.Json.JsonDocument.Parse(ReportFile.ReadAny(Path.Combine(result.ReportsDirectory, "TestRunReport.json")));
        return document.RootElement.GetProperty("features").EnumerateArray()
            .SelectMany(f => f.GetProperty("scenarios").EnumerateArray())
            .SelectMany(sc => ReportFile.Items(sc, "httpInteractions")
                .Select(i => (
                    sc.GetProperty("id").GetString() ?? "",
                    i.GetProperty("serviceName").GetString() ?? "",
                    i.TryGetProperty("phase", out var phase) ? phase.GetString() : null)))
            .ToArray();
    }

    /// <summary>Interactions of one scenario as the written report has them — not the process-global store, which parallel test classes clear.</summary>
    private static int InteractionsOf(IngestResult result, string scenarioId)
    {
        using var document = System.Text.Json.JsonDocument.Parse(ReportFile.ReadAny(Path.Combine(result.ReportsDirectory, "TestRunReport.json")));
        return document.RootElement.GetProperty("features").EnumerateArray()
            .SelectMany(f => f.GetProperty("scenarios").EnumerateArray())
            .Where(s => s.GetProperty("id").GetString() == scenarioId)
            .Sum(s => ReportFile.Items(s, "httpInteractions").Count());
    }

    [Fact]
    public void Traffic_before_the_run_began_or_after_it_ended_is_dropped_not_folded()
    {
        // Taps append for as long as the stack is up; the tests file is per run. Without a window the
        // previous run's traffic (ids no longer in the tests file) and the stack's warm-up would all be
        // folded into "Traffic outside any test" — exactly what a second `sidekick test` on one stack showed.
        var options = IngestPipeline.DefaultOptions();
        options.ReportsFolderPath = Path.Combine(_dir, "RunWindow");
        options.GenerateComponentDiagram = false;

        var result = IngestPipeline.Run(new IngestRequest
        {
            Interactions =
            [
                // the previous run (an id the tests file no longer knows), with its response after the window opened
                Anonymous("graphql", -60, testId: "0123456789abcdef0123456789abcdef", pairId: "old"),
                Anonymous("graphql", 0.5, testId: "0123456789abcdef0123456789abcdef", pairId: "old", type: "Response"),
                // the runner's global set-up: inside the run (after the started marker), before the first test
                Anonymous("graphql", 0.8, testId: "fedcba9876543210fedcba9876543210", pairId: "setup"),
                Anonymous("graphql", 0.9, testId: "fedcba9876543210fedcba9876543210", pairId: "setup", type: "Response"),
                // the test's own call
                Anonymous("graphql", 2, testId: "first", pairId: "mine"),
                Anonymous("graphql", 3, testId: "first", pairId: "mine", type: "Response"),
                // after the run ended
                Anonymous("graphql", 30, testId: "0123456789abcdef0123456789abcdef", pairId: "late"),
            ],
            TestRecords =
            [
                new TestRunRecord { Event = "testrun", TestId = "__run__", Status = "started", Timestamp = T0 },
                new TestRunRecord { Event = "start", TestId = "first", TestName = "first", Timestamp = T0.AddSeconds(1) },
                new TestRunRecord { Event = "end", TestId = "first", Status = "passed", Timestamp = T0.AddSeconds(5) },
                new TestRunRecord { Event = "testrun", TestId = "__run__", Status = "passed", Timestamp = T0.AddSeconds(6) },
            ],
            Options = options,
            DropOutsideRunWindow = true,
            FoldUnknownTestsInto = new UnknownTestFold("Traffic outside any test", "session"),
        });

        var scenarios = result.Features.SelectMany(f => f.Scenarios).ToArray();
        Assert.Single(scenarios, s => s.Id == "first");
        Assert.Equal(2, InteractionsOf(result, "first"));
        Assert.Single(scenarios, s => s.Id == "session");
        // Only the set-up pair is left for the fold bucket: the old pair (request before the run, even
        // though its response fell inside) and the late request are gone.
        Assert.Equal(2, InteractionsOf(result, "session"));

        var dropped = Assert.Single(result.Diagnostics, d => d.Kind == DiagnosticKind.DroppedOutsideRunWindow);
        Assert.Contains("3 interaction record(s) outside the run window", dropped.Message);
        Assert.Contains("2 before the run began, 1 after it ended", dropped.Message);
        Assert.False(TestRunRecord.IsKnownEvent(TestRunRecord.Events.TestRun));
    }

    [Fact]
    public void The_run_window_is_derived_from_the_tests_records_or_given_explicitly()
    {
        var records = new[]
        {
            new TestRunRecord { Event = "start", TestId = "t", Timestamp = T0.AddSeconds(10) },
            new TestRunRecord { Event = "end", TestId = "t", Status = "passed", Timestamp = T0.AddSeconds(20) },
        };

        // No marker: the earliest record opens the window and, with no testrun end marker, it stays open.
        var derived = IngestPipeline.ResolveRunWindow(new IngestRequest { DropOutsideRunWindow = true }, records);
        Assert.Equal((T0.AddSeconds(10), (DateTimeOffset?)null), derived);

        // A started marker opens it earlier; a verdict marker closes it.
        var withMarkers = records.Concat(
        [
            new TestRunRecord { Event = "testrun", TestId = "__run__", Status = "started", Timestamp = T0 },
            new TestRunRecord { Event = "testrun", TestId = "__run__", Status = "failed", Timestamp = T0.AddSeconds(25) },
        ]).ToArray();
        Assert.Equal((T0, (DateTimeOffset?)T0.AddSeconds(25)), IngestPipeline.ResolveRunWindow(new IngestRequest(), withMarkers));

        // Explicit bounds win.
        Assert.Equal((T0.AddSeconds(-5), (DateTimeOffset?)T0.AddSeconds(99)),
            IngestPipeline.ResolveRunWindow(new IngestRequest { RunStartedAt = T0.AddSeconds(-5), RunEndedAt = T0.AddSeconds(99) }, withMarkers));

        // Nothing to derive from: no window.
        Assert.Null(IngestPipeline.ResolveRunWindow(new IngestRequest { DropOutsideRunWindow = true }, []));
    }

    [Fact]
    public void Without_a_derivable_window_nothing_is_dropped_and_the_report_says_why()
    {
        var options = IngestPipeline.DefaultOptions();
        options.ReportsFolderPath = Path.Combine(_dir, "NoWindow");
        options.GenerateComponentDiagram = false;

        var result = IngestPipeline.Run(new IngestRequest
        {
            Interactions = [Anonymous("graphql", -60, testId: "0123456789abcdef0123456789abcdef", pairId: "p"), Anonymous("graphql", -59, testId: "0123456789abcdef0123456789abcdef", pairId: "p", type: "Response")],
            Options = options,
            DropOutsideRunWindow = true,
            FoldUnknownTestsInto = new UnknownTestFold("Traffic outside any test", "session"),
        });

        Assert.Single(result.Features.SelectMany(f => f.Scenarios));
        Assert.Equal(2, InteractionsOf(result, "session"));
        Assert.DoesNotContain(result.Diagnostics, d => d.Kind == DiagnosticKind.DroppedOutsideRunWindow);
        Assert.Contains(result.Diagnostics, d => d.Kind == DiagnosticKind.Other && d.Message.Contains("no run window could be derived"));
    }

    // ------------------------------------------------------------------------------------------
    // ExclusiveOnly window attribution (parallel workers): a record inside exactly one window is
    // attributed; inside two or more it stays unattributed — honestly ambiguous — and is counted.
    // ------------------------------------------------------------------------------------------

    private static readonly TestRunRecord[] TwoOverlappingTests =
    [
        new() { Event = "start", TestId = "worker-a", Timestamp = T0 },
        new() { Event = "end", TestId = "worker-a", Status = "passed", Timestamp = T0.AddSeconds(20) },
        new() { Event = "start", TestId = "worker-b", Timestamp = T0.AddSeconds(5) },
        new() { Event = "end", TestId = "worker-b", Status = "passed", Timestamp = T0.AddSeconds(30) },
    ];

    [Fact]
    public void Exclusive_only_attributes_a_record_only_one_window_contains_and_counts_the_ambiguous_rest()
    {
        var windows = IngestAttribution.BuildWindows(TwoOverlappingTests);

        var (records, attributed, ambiguous) = IngestAttribution.AttributeByWindow(
        [
            Anonymous("redis", 2),   // only worker-a is in flight
            Anonymous("redis", 10),  // both are — under InnermostWins this would go to worker-b
            Anonymous("redis", 25),  // only worker-b is left
            Anonymous("redis", 40),  // nobody is
        ], windows, WindowAttributionMode.ExclusiveOnly);

        Assert.Equal(2, attributed);
        Assert.Equal(1, ambiguous);
        Assert.Equal("worker-a", records[0].TestId);
        Assert.Equal("", records[1].TestId);
        Assert.Equal("worker-b", records[2].TestId);
        Assert.Equal("", records[3].TestId);
    }

    [Fact]
    public void Exclusive_only_is_behaviour_preserving_when_windows_never_overlap()
    {
        // One worker: the two modes must agree byte-for-byte, which is what lets a host switch
        // unconditionally instead of keeping a parallel/serial fork of its ingest options.
        var windows = IngestAttribution.BuildWindows(TwoTests);
        var inputs = new[] { Anonymous("redis", 2), Anonymous("redis", 8), Anonymous("redis", 12) };

        var (innermost, attributedOld) = IngestAttribution.AttributeByWindow(inputs, windows);
        var (exclusive, attributedNew, ambiguous) = IngestAttribution.AttributeByWindow(
            inputs, windows, WindowAttributionMode.ExclusiveOnly);

        Assert.Equal(attributedOld, attributedNew);
        Assert.Equal(0, ambiguous);
        Assert.Equal(innermost.Select(r => r.TestId), exclusive.Select(r => r.TestId));
    }

    [Fact]
    public void Exclusive_only_still_lets_a_response_follow_its_request_into_the_overlap()
    {
        var windows = IngestAttribution.BuildWindows(TwoOverlappingTests);

        var (records, _, ambiguous) = IngestAttribution.AttributeByWindow(
        [
            Anonymous("mongo", 2, pairId: "pair-1"),                       // exclusively worker-a's
            Anonymous("mongo", 10, pairId: "pair-1", type: "Response"),    // answered inside the overlap
        ], windows, WindowAttributionMode.ExclusiveOnly);

        Assert.Equal("worker-a", records[0].TestId);
        Assert.Equal("worker-a", records[1].TestId);
        Assert.Equal(0, ambiguous);
    }

    // ------------------------------------------------------------------------------------------
    // Claims attribution: the data names its owner. A record goes to the test whose window
    // contains its timestamp AND whose declared claims appear literally in the record's URI or
    // body — when exactly one such test exists.
    // ------------------------------------------------------------------------------------------

    private static InteractionRecord RedisKey(string key, double atSecond, string? content = null, string? pairId = null, string type = "Request") => new()
    {
        Type = type,
        Method = "GET",
        Uri = $"/insights:{key}",
        ServiceName = "redis",
        CallerName = "data-insights",
        TestId = "",
        Content = content,
        RequestResponseId = pairId,
        Timestamp = T0.AddSeconds(atSecond),
    };

    private static readonly TestRunRecord[] TwoClaimedTests =
    [
        new() { Event = "start", TestId = "worker-a", Timestamp = T0, Claims = ["cust-111", "loc-1111"] },
        new() { Event = "end", TestId = "worker-a", Status = "passed", Timestamp = T0.AddSeconds(20) },
        new() { Event = "start", TestId = "worker-b", Timestamp = T0.AddSeconds(5), Claims = ["cust-222", "loc-2222"] },
        new() { Event = "end", TestId = "worker-b", Status = "passed", Timestamp = T0.AddSeconds(30) },
    ];

    [Fact]
    public void A_record_is_attributed_by_the_claim_its_content_matches_even_inside_fully_overlapping_windows()
    {
        var claimWindows = IngestAttribution.BuildClaimWindows(TwoClaimedTests);

        var (records, attributed, ambiguous) = IngestAttribution.AttributeByClaims(
        [
            RedisKey("cust-111:loc-1111:overview", 10),          // the overlap — but the key names worker-a's customer
            RedisKey("cust-222:loc-2222:overview", 10),          // and this one worker-b's
            RedisKey("cust-999:loc-9999:overview", 10),          // nobody claimed this data
        ], claimWindows);

        Assert.Equal(2, attributed);
        Assert.Equal(0, ambiguous);
        Assert.Equal("worker-a", records[0].TestId);
        Assert.Equal("worker-b", records[1].TestId);
        Assert.Equal("", records[2].TestId);
    }

    [Fact]
    public void A_response_read_before_its_request_follows_the_test_that_claimed_the_request()
    {
        // The reply names no claim of its own, so read first it was left unattributed while its request went to worker-a.
        var claimWindows = IngestAttribution.BuildClaimWindows(TwoClaimedTests);

        var (records, attributed, ambiguous) = IngestAttribution.AttributeByClaims(
        [
            RedisKey("reply", 10, pairId: "pair-1", type: "Response"),
            RedisKey("cust-111:loc-1111:overview", 10, pairId: "pair-1"),
        ], claimWindows);

        Assert.Equal("worker-a", records[0].TestId);
        Assert.Equal("worker-a", records[1].TestId);
        Assert.Equal(2, attributed);
        Assert.Equal(0, ambiguous);
    }

    [Fact]
    public void A_response_whose_request_matched_no_claim_is_judged_on_its_own_content()
    {
        // Unlike the window pass's timestamp, a claim in the reply's body names its owner, so the reply is not left with
        // its unclaimed request; the request is left for the window pass.
        var claimWindows = IngestAttribution.BuildClaimWindows(TwoClaimedTests);

        var (records, attributed, _) = IngestAttribution.AttributeByClaims(
        [
            RedisKey("shared:overview", 10, pairId: "pair-1"),
            RedisKey("shared:overview", 10.5, content: "{\"customer\":\"cust-111\"}", pairId: "pair-1", type: "Response"),
        ], claimWindows);

        Assert.Equal("", records[0].TestId);
        Assert.Equal("worker-a", records[1].TestId);
        Assert.Equal(1, attributed);
    }

    [Fact]
    public void A_record_two_in_flight_tests_both_claim_is_left_for_the_window_pass_and_counted()
    {
        // A roaming test claims shared data on purpose: its shared records become honestly
        // ambiguous instead of exclusively someone else's.
        var claimWindows = IngestAttribution.BuildClaimWindows(
        [
            .. TwoClaimedTests,
            new TestRunRecord { Event = "claims", TestId = "worker-b", Claims = ["cust-111"], Timestamp = T0.AddSeconds(6) },
        ]);

        var (records, attributed, ambiguous) = IngestAttribution.AttributeByClaims(
            [RedisKey("cust-111:loc-1111:overview", 10)], claimWindows);

        Assert.Equal(0, attributed);
        Assert.Equal(1, ambiguous);
        Assert.Equal("", records[0].TestId);
    }

    [Fact]
    public void A_claim_only_binds_while_its_test_is_in_flight()
    {
        var claimWindows = IngestAttribution.BuildClaimWindows(TwoClaimedTests);

        var (records, attributed, _) = IngestAttribution.AttributeByClaims(
            [RedisKey("cust-111:loc-1111:overview", 25)], claimWindows); // worker-a ended at +20

        Assert.Equal(0, attributed);
        Assert.Equal("", records[0].TestId);
    }

    [Fact]
    public void Claims_match_the_body_too_and_a_response_inherits_its_request()
    {
        var claimWindows = IngestAttribution.BuildClaimWindows(TwoClaimedTests);

        var (records, attributed, _) = IngestAttribution.AttributeByClaims(
        [
            RedisKey("opaque", 10, content: "{\"customerId\":\"cust-222\"}", pairId: "pair-1"),
            RedisKey("opaque", 11, pairId: "pair-1", type: "Response"), // carries no claim of its own
        ], claimWindows);

        Assert.Equal(2, attributed);
        Assert.Equal("worker-b", records[0].TestId);
        Assert.Equal("worker-b", records[1].TestId);
    }

    [Fact]
    public void Mid_run_claims_records_union_with_the_start_record_s()
    {
        var claimWindows = IngestAttribution.BuildClaimWindows(
        [
            new TestRunRecord { Event = "start", TestId = "roamer", Timestamp = T0, Claims = ["cust-111"] },
            new TestRunRecord { Event = "claims", TestId = "roamer", Claims = ["cust-333"], Timestamp = T0.AddSeconds(3) },
            new TestRunRecord { Event = "end", TestId = "roamer", Status = "passed", Timestamp = T0.AddSeconds(20) },
        ]);

        var window = Assert.Single(claimWindows);
        Assert.Equal(["cust-111", "cust-333"], window.Claims);

        var (records, attributed, _) = IngestAttribution.AttributeByClaims(
            [RedisKey("cust-333:loc:overview", 10)], claimWindows);

        Assert.Equal(1, attributed);
        Assert.Equal("roamer", records[0].TestId);
    }

    [Fact]
    public void A_test_without_claims_gets_no_claim_window()
    {
        Assert.Empty(IngestAttribution.BuildClaimWindows(TwoTests));
    }

    [Fact]
    public void Window_attribution_records_no_diagnostic_for_the_records_it_attributed()
    {
        // #130, R2 (F4): a record attributed is the pass working as asked, so it is not recorded under the kind that
        // means "could not be attributed", and no query answer is headed by it.
        var options = IngestPipeline.DefaultOptions();
        options.ReportsFolderPath = Path.Combine(_dir, "WindowSuccess");
        options.GenerateComponentDiagram = false;

        var result = IngestPipeline.Run(new IngestRequest
        {
            Interactions = [Anonymous("redis", 2), Anonymous("redis", 3)],
            TestRecords = TwoTests,
            Options = options,
            AttributeByTestWindow = true,
        });

        Assert.DoesNotContain(result.Diagnostics, d => d.Kind == DiagnosticKind.UnattributedInteractions);
        Assert.Equal(2, result.WindowAttributedRecords);
        var output = new StringWriter();
        Assert.Equal(0, QueryCommand.Run(["failures", options.ReportsFolderPath], output, new StringWriter()));
        Assert.DoesNotContain(output.ToString().Split('\n'), l => l.StartsWith('!'));
    }

    [Fact]
    public void Claims_attribution_records_no_diagnostic_for_the_records_it_attributed()
    {
        var options = IngestPipeline.DefaultOptions();
        options.ReportsFolderPath = Path.Combine(_dir, "ClaimsSuccess");
        options.GenerateComponentDiagram = false;

        var result = IngestPipeline.Run(new IngestRequest
        {
            Interactions = [Anonymous("redis", 2) with { Uri = "http://redis/customer-42" }],
            TestRecords =
            [
                new TestRunRecord { Event = "start", TestId = "first", TestName = "first", Claims = ["customer-42"], Timestamp = T0.AddSeconds(1) },
                new TestRunRecord { Event = "end", TestId = "first", Status = "passed", Timestamp = T0.AddSeconds(5) },
            ],
            Options = options,
            AttributeByClaims = true,
        });

        Assert.Single(InteractionsInReport(result), i => i.ScenarioId == "first");
        Assert.DoesNotContain(result.Diagnostics, d => d.Kind == DiagnosticKind.UnattributedInteractions);
    }

    [Fact]
    public void Records_left_unattributed_are_the_only_unattributed_interactions_entry()
    {
        // The query header prints the first message of each kind with a count, and the success line was recorded first,
        // so it stood in for the failure as "(×2)".
        var options = IngestPipeline.DefaultOptions();
        options.ReportsFolderPath = Path.Combine(_dir, "WindowPartial");
        options.GenerateComponentDiagram = false;

        var result = IngestPipeline.Run(new IngestRequest
        {
            Interactions = [Anonymous("redis", 2), Anonymous("redis", 30)],
            TestRecords = TwoTests,
            Options = options,
            AttributeByTestWindow = true,
            FoldUnknownTestsInto = new UnknownTestFold("Traffic outside any test"),
        });

        var entry = Assert.Single(result.Diagnostics, d => d.Kind == DiagnosticKind.UnattributedInteractions);
        Assert.Equal("1 interaction record(s) could not be attributed to a test.", entry.Message);
        var output = new StringWriter();
        Assert.Equal(0, QueryCommand.Run(["failures", options.ReportsFolderPath], output, new StringWriter()));
        var notes = output.ToString().Split('\n').Where(l => l.StartsWith('!')).ToArray();
        Assert.Contains(notes, l => l.Contains("could not be attributed to a test", StringComparison.Ordinal));
        Assert.DoesNotContain(notes, l => l.Contains("attributed to a test by", StringComparison.Ordinal));
    }

    [Fact]
    public void The_exclusive_mode_records_its_count_only_when_records_were_left_ambiguous()
    {
        // Zero is the mode working as asked (the caller chose it, so it knows it ran). A record two windows held is a real
        // loss, and stays a diagnostic.
        IngestResult Run(string name, TestRunRecord[] tests) => IngestPipeline.Run(new IngestRequest
        {
            Interactions = [Anonymous("redis", 2)],
            TestRecords = tests,
            Options = IngestPipeline.DefaultOptions() with { ReportsFolderPath = Path.Combine(_dir, name), GenerateComponentDiagram = false },
            AttributeByTestWindow = true,
            WindowAttribution = WindowAttributionMode.ExclusiveOnly,
        });

        var exact = Run("ExclusiveExact", TwoTests);
        Assert.DoesNotContain(exact.Diagnostics, d => d.Message.Contains("ExclusiveOnly", StringComparison.Ordinal));

        var overlapping = Run("ExclusiveOverlap",
        [
            new() { Event = "start", TestId = "first", TestName = "first", Timestamp = T0.AddSeconds(1) },
            new() { Event = "start", TestId = "second", TestName = "second", Timestamp = T0.AddSeconds(1.5) },
            new() { Event = "end", TestId = "first", Status = "passed", Timestamp = T0.AddSeconds(5) },
            new() { Event = "end", TestId = "second", Status = "passed", Timestamp = T0.AddSeconds(5) },
        ]);
        Assert.Contains(overlapping.Diagnostics, d => d.Kind == DiagnosticKind.Other
            && d.Message.Contains("WindowAttribution ExclusiveOnly: 1 interaction record(s) fell inside more than one test window", StringComparison.Ordinal));
    }

    [Fact]
    public void A_merged_call_takes_its_span_twins_phase_when_its_wire_half_has_none()
    {
        // The wire tap could not name the test, so the phase pass skipped it; the span twin, which names it, was phased.
        // The merge hands the wire record the span's test and, until R2, not its phase.
        var options = IngestPipeline.DefaultOptions();
        options.ReportsFolderPath = Path.Combine(_dir, "MergedPhase");
        options.GenerateComponentDiagram = false;
        InteractionRecord Half(string type, double at, string source, string testId) => new()
        {
            Type = type, Method = "GET", Uri = "redis://cache/basket-1", ServiceName = "redis", CallerName = "api",
            TestId = testId, RequestResponseId = source + "-1", Timestamp = T0.AddSeconds(at), CapturedBy = source,
            Content = source == InteractionMerger.WireSource ? "basket" : null,
            ActivitySpanId = source == InteractionMerger.SpanSource ? "00f067aa0ba902b7" : null,
        };

        var result = IngestPipeline.Run(new IngestRequest
        {
            Interactions =
            [
                Half("Request", 2, InteractionMerger.WireSource, ""), Half("Response", 2.2, InteractionMerger.WireSource, ""),
                Half("Request", 2, InteractionMerger.SpanSource, "first"), Half("Response", 2.2, InteractionMerger.SpanSource, "first"),
            ],
            TestRecords =
            [
                new TestRunRecord { Event = "start", TestId = "first", TestName = "first", Timestamp = T0.AddSeconds(1) },
                new TestRunRecord { Event = "step", TestId = "first", Keyword = "When", Text = "the basket is read", DurationMs = 3000, Timestamp = T0.AddSeconds(1) },
                new TestRunRecord { Event = "end", TestId = "first", Status = "passed", Timestamp = T0.AddSeconds(5) },
            ],
            Options = options,
            PhaseFromSteps = true,
            MergeDuplicateInteractions = true,
        });

        // One call, its two halves: the span twin was folded into the wire record.
        var merged = InteractionsInReport(result).Where(i => i.ScenarioId == "first").ToArray();
        Assert.Equal(2, merged.Length);
        Assert.All(merged, i => Assert.Equal(nameof(TestPhase.Action), i.Phase));
    }

    [Fact]
    public void A_merged_call_keeps_the_phase_its_wire_half_carries()
    {
        // The wire tap wrote a phase of its own, and the steps give the span twin another: the wire half keeps its own,
        // as a capturer's phase is kept everywhere else.
        var options = IngestPipeline.DefaultOptions();
        options.ReportsFolderPath = Path.Combine(_dir, "MergedWirePhase");
        options.GenerateComponentDiagram = false;
        InteractionRecord Half(string type, double at, string source, string testId) => new()
        {
            Type = type, Method = "GET", Uri = "redis://cache/basket-1", ServiceName = "redis", CallerName = "api",
            TestId = testId, RequestResponseId = source + "-1", Timestamp = T0.AddSeconds(at), CapturedBy = source,
            Content = source == InteractionMerger.WireSource ? "basket" : null,
            Phase = source == InteractionMerger.WireSource ? nameof(TestPhase.Setup) : null,
            ActivitySpanId = source == InteractionMerger.SpanSource ? "00f067aa0ba902b7" : null,
        };

        var result = IngestPipeline.Run(new IngestRequest
        {
            Interactions =
            [
                Half("Request", 2, InteractionMerger.WireSource, ""), Half("Response", 2.2, InteractionMerger.WireSource, ""),
                Half("Request", 2, InteractionMerger.SpanSource, "first"), Half("Response", 2.2, InteractionMerger.SpanSource, "first"),
            ],
            TestRecords =
            [
                new TestRunRecord { Event = "start", TestId = "first", TestName = "first", Timestamp = T0.AddSeconds(1) },
                new TestRunRecord { Event = "step", TestId = "first", Keyword = "When", Text = "the basket is read", DurationMs = 3000, Timestamp = T0.AddSeconds(1) },
                new TestRunRecord { Event = "end", TestId = "first", Status = "passed", Timestamp = T0.AddSeconds(5) },
            ],
            Options = options,
            PhaseFromSteps = true,
            MergeDuplicateInteractions = true,
        });

        // One call, its two halves: the span twin was folded into the wire record.
        var merged = InteractionsInReport(result).Where(i => i.ScenarioId == "first").ToArray();
        Assert.Equal(2, merged.Length);
        Assert.All(merged, i => Assert.Equal(nameof(TestPhase.Setup), i.Phase));
    }
}
