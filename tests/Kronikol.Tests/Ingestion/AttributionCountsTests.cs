using Kronikol.Ingestion;
using Kronikol.Reports;
using Kronikol.Tracking;

namespace Kronikol.Tests.Ingestion;

/// <summary>
/// What the ingest says of the calls it left without a test is what the records show (#179,
/// <c>plans/ATTRIBUTION_COUNTS_PLAN.md</c>): each line counts records, both halves of a call, as they stand once every step
/// that can name a call has run.
/// </summary>
[Collection("DiagramsFetcher")]
public class AttributionCountsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "kronikol-attribution-counts-" + Guid.NewGuid().ToString("N"));
    private static readonly DateTimeOffset T0 = new(2026, 12, 27, 10, 0, 0, TimeSpan.Zero);

    /// <summary>The id a capturer that cannot name its test writes.</summary>
    private const string Wire = "wire";

    public AttributionCountsTests()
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

    // ------------------------------------------------------------------------------------------
    // The window pass: Ambiguous counts records, as its doc says and as Attributed does.
    // ------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Exclusive_only_counts_both_halves_of_a_call_two_windows_held(bool responseFirst)
    {
        // #179: from 4.14.9 the response stayed with its request, rightly, and was no longer counted.
        InteractionRecord[] call = [Rec("Request", "a", 10), Rec("Response", "a", 10.1)];

        var (records, attributed, ambiguous) = Windows(responseFirst ? [call[1], call[0]] : call);

        Assert.All(records, r => Assert.Equal(Wire, r.TestId));
        Assert.Equal((0, 2), (attributed, ambiguous));
    }

    [Theory]
    [InlineData(25)] // in b's window alone
    [InlineData(40)] // after both tests ended
    public void A_response_that_stays_with_its_ambiguous_request_is_counted_with_it(double answeredAt)
    {
        // The request is in both windows. One call, unattributed for one reason, whenever it was answered.
        var (records, attributed, ambiguous) = Windows([Rec("Request", "a", 10), Rec("Response", "a", answeredAt)]);

        Assert.All(records, r => Assert.Equal(Wire, r.TestId));
        Assert.Equal((0, 2), (attributed, ambiguous));
    }

    [Fact]
    public void A_response_whose_request_no_window_held_is_not_counted_even_inside_an_overlap()
    {
        var (_, attributed, ambiguous) = Windows([Rec("Request", "a", -1), Rec("Response", "a", 10)]);

        Assert.Equal((0, 0), (attributed, ambiguous));
    }

    [Fact]
    public void A_response_whose_request_is_not_in_the_capture_is_counted_for_itself()
    {
        var (_, attributed, ambiguous) = Windows([Rec("Response", "a", 10)]);

        Assert.Equal((0, 1), (attributed, ambiguous));
    }

    [Fact]
    public void A_call_whose_request_has_no_timestamp_is_not_counted()
    {
        // Nothing says when it was made, so nothing says two tests were running.
        var (_, attributed, ambiguous) = Windows([Rec("Request", "a", null), Rec("Response", "a", 10)]);

        Assert.Equal((0, 0), (attributed, ambiguous));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void Records_with_no_pair_id_are_counted_each_for_itself(string? pair)
    {
        // The request is outside every window and the response inside both. Paired by their missing id, neither would count.
        var (_, attributed, ambiguous) = Windows([Rec("Request", pair, 40), Rec("Response", pair, 10)]);

        Assert.Equal((0, 1), (attributed, ambiguous));
    }

    [Fact]
    public void Requests_that_share_a_pair_id_are_counted_each_for_itself_and_their_responses_for_the_first()
    {
        // Two calls under one id cannot be told apart, so both responses answer for the first request in the files, the one at 10.
        InteractionRecord[] records =
        [
            Rec("Request", "same", 10, "one"), Rec("Response", "same", 10.1, "one"),
            Rec("Request", "same", -10, "two"), Rec("Response", "same", -9, "two"),
        ];

        Assert.Equal(3, Windows(records).Ambiguous);
        Assert.Equal([Exclusive(3), Unattributed(4)], Lines(Ingest(records, Overlapping())));
    }

    [Theory]
    [InlineData(WindowAttributionMode.InnermostWins)]
    [InlineData(WindowAttributionMode.ExclusiveOnly)]
    public void The_window_pass_places_and_counts_what_an_independent_reading_of_its_rule_does(WindowAttributionMode mode)
    {
        var random = new Random(179);
        var ambiguousSeen = 0;
        for (var i = 0; i < 400; i++)
        {
            var (tests, records) = GeneratedCapture(random);

            var (after, attributed, ambiguous) = IngestAttribution.AttributeByWindow(records, IngestAttribution.BuildWindows(tests), mode, Wire);

            var expected = records.Select(r => Reading(r, records, tests, mode)).ToArray();
            Assert.Equal(expected.Select(e => e.TestId ?? Wire), after.Select(r => r.TestId));
            Assert.Equal((expected.Count(e => e.Given), expected.Count(e => e.Ambiguous)), (attributed, ambiguous));
            ambiguousSeen += ambiguous;
        }

        // The corpus holds what the fact is about.
        Assert.Equal(mode == WindowAttributionMode.ExclusiveOnly, ambiguousSeen > 500);
    }

    // ------------------------------------------------------------------------------------------
    // The ingest's lines: read from the records as they stand after the merge, before the drop.
    // ------------------------------------------------------------------------------------------

    [Fact]
    public void The_exclusive_only_line_and_the_unattributed_line_count_the_same_records()
    {
        // The issue's repro: one call inside two overlapping windows. The two lines read 1 and 2.
        var result = Ingest([Rec("Request", "a", 10), Rec("Response", "a", 10.1)], Overlapping());

        Assert.Equal([Exclusive(2), Unattributed(2)], Lines(result));
    }

    [Fact]
    public void A_call_its_span_twin_names_is_not_said_to_have_stayed_unattributed()
    {
        // The line was written before the merge, so it named records that ended in a test.
        var result = Ingest([.. Twins("orders", 10, spanTest: "a")], Overlapping(), merge: true);

        Assert.Empty(Lines(result));
        Assert.Equal(["a", "a"], Placed());
    }

    [Fact]
    public void A_call_its_span_gives_to_a_trace_that_is_no_tests_is_not_counted()
    {
        // The OTLP tap writes the trace id as the test id. One that no test has still says whose call this was, and that it was
        // not lost to the overlap.
        const string trace = "4bf92f3577b34da6a3ce929d0e0e4736";
        var result = Ingest([.. Twins("orders", 10, spanTest: trace)], Overlapping(), merge: true);

        Assert.Empty(Lines(result));
        Assert.Equal([trace, trace], Placed());
    }

    [Fact]
    public void A_call_captured_from_both_sides_and_named_by_neither_is_counted_once()
    {
        // Four records before the merge, two after it: a count taken before it reads four.
        var result = Ingest([.. Twins("orders", 10, spanTest: Wire)], Overlapping(), merge: true);

        Assert.Equal([Exclusive(2), Unattributed(2)], Lines(result));
    }

    [Fact]
    public void The_exclusive_only_line_accounts_for_the_records_dropped_too()
    {
        var result = Ingest(
            [
                Rec("Request", "r1", 10, "k1", "redis"), Rec("Response", "r1", 10.1, "k1", "redis"),
                Rec("Request", "r2", 11, "k2", "redis"), Rec("Response", "r2", 11.1, "k2", "redis"),
                Rec("Request", "m1", 12), Rec("Response", "m1", 12.1),
            ], Overlapping(), drop: r => r.ServiceName == "redis");

        Assert.Equal([Exclusive(6), Dropped(4), Unattributed(2)], Lines(result));
    }

    [Fact]
    public void The_lines_count_the_records_the_host_is_asked_about()
    {
        // The host's predicate is asked about every record still without a test, after the merge, so what it saw is the
        // list the lines describe. Calls have a URI each, so a wire call's only possible twin is its own span.
        var random = new Random(1790);
        var ambiguousSeen = 0;
        for (var i = 0; i < 25; i++)
        {
            var tests = GeneratedTests(random);
            var requestedAt = new Dictionary<string, double>(StringComparer.Ordinal);
            var records = new List<InteractionRecord>();
            for (var call = 0; call < 12; call++)
            {
                var at = random.Next(-50, 400) / 10.0;
                requestedAt[$"w{call}"] = requestedAt[$"s{call}"] = at;
                var twins = Twins($"c{call}", at, spanTest: random.Next(2) == 0 ? "t0" : Wire, pair: call.ToString(), length: random.Next(1, 90) / 10.0);
                records.AddRange(random.Next(2) == 0 ? twins : twins[..2]);
            }

            var asked = new List<InteractionRecord>();
            var result = Ingest([.. records.OrderBy(_ => random.Next())], tests, merge: true, drop: r =>
            {
                asked.Add(r);
                return r.Uri[^1] % 3 == 0;
            });

            var ambiguous = asked.Count(r => Holding(tests, T0.AddSeconds(requestedAt[r.RequestResponseId!])).Length > 1);
            var dropped = asked.Count(r => r.Uri[^1] % 3 == 0);
            string[] expected =
            [
                .. ambiguous > 0 ? new[] { Exclusive(ambiguous) } : [],
                .. dropped > 0 ? new[] { Dropped(dropped) } : [],
                .. asked.Count > dropped ? new[] { Unattributed(asked.Count - dropped) } : [],
            ];
            Assert.Equal(expected, Lines(result));
            ambiguousSeen += ambiguous;
        }

        Assert.True(ambiguousSeen > 50, "The corpus holds what the fact is about.");
    }

    [Fact]
    public void The_lines_keep_their_order()
    {
        var result = Ingest(
            [
                Rec("Request", "c", 10, "k?id=cust-1", "redis"), Rec("Response", "c", 10.1, "k?id=cust-1", "redis"),
                Rec("Request", "m", 12), Rec("Response", "m", 12.1),
            ], Overlapping(["cust-1"], ["cust-1"]), claims: true, drop: r => r.ServiceName == "redis");

        var kinds = result.Diagnostics.Where(d => IsAttributionLine(d.Message))
            .Select(d => d.Message.Contains("matched the claims", StringComparison.Ordinal) ? "contested"
                : d.Message.Contains("ExclusiveOnly", StringComparison.Ordinal) ? "exclusive" : d.Kind.ToString());
        Assert.Equal(["contested", "exclusive", "DroppedUnattributed", "UnattributedInteractions"], kinds);
    }

    [Fact]
    public void A_call_under_a_test_id_of_only_white_space_is_counted_once()
    {
        // The ingest read the id as none and counted its records; the report's check for calls under an id no scenario has
        // counted the call again, under the same kind.
        var result = Ingest([Rec("Request", "a", 40, test: " "), Rec("Response", "a", 40.1, test: " ")], Overlapping());

        Assert.Single(result.Diagnostics, d => d.Kind == DiagnosticKind.UnattributedInteractions);
        Assert.Equal([Unattributed(2)], Lines(result));
    }

    [Fact]
    public void The_hosts_rule_is_asked_about_a_white_space_test_id_as_it_was_written()
    {
        // A host can drop by the id its capturer writes, whatever that is.
        var asked = new List<string>();
        var result = Ingest([Rec("Request", "a", 40, test: " "), Rec("Response", "a", 40.1, test: " ")], Overlapping(), drop: r =>
        {
            asked.Add(r.TestId);
            return r.TestId == " ";
        });

        Assert.Equal([" ", " "], asked);
        Assert.Equal([Dropped(2)], Lines(result));
    }

    [Fact]
    public void A_call_under_a_test_id_of_only_white_space_is_still_reported_where_no_ingest_counted_it()
    {
        // An in-process run has no ingest to count it, so the report's check is the only thing that says so.
        var pair = Guid.NewGuid();
        RequestResponseLog Half(RequestResponseType type) => new("Pays", " ", HttpMethod.Get, null, new Uri("http://orders/1"), [], "orders", "Test",
            type, Guid.NewGuid(), pair, false) { Timestamp = T0 };

        var found = OrphanedCalls.Find([], [Half(RequestResponseType.Request), Half(RequestResponseType.Response)]);

        Assert.Equal(1, found.Calls);
    }

    // ------------------------------------------------------------------------------------------
    // The claims pass: a call two tests claimed is contested as one call.
    // ------------------------------------------------------------------------------------------

    private const string AsksBoth = """{"ids":["cust-1","cust-2"]}""";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_contested_request_keeps_its_response(bool responseFirst)
    {
        // The reply holds one claimant's data only, and was judged on it: the reply went to a and its request did not.
        InteractionRecord[] call = [Rec("Request", "a", 10, content: AsksBoth), Rec("Response", "a", 10.1, content: """[{"id":"cust-1"}]""")];

        var (records, attributed, contested) = IngestAttribution.AttributeByClaims(responseFirst ? [call[1], call[0]] : call,
            IngestAttribution.BuildClaimWindows(Overlapping(["cust-1"], ["cust-2"])), Wire);

        Assert.All(records, r => Assert.Equal(Wire, r.TestId));
        Assert.Equal((0, 2), (attributed, contested));
    }

    [Theory]
    [InlineData(WindowAttributionMode.InnermostWins, new[] { "b", "b" })]
    [InlineData(WindowAttributionMode.ExclusiveOnly, new[] { "", "" })]
    public void A_contested_call_is_filed_as_one(WindowAttributionMode mode, string[] placed)
    {
        // Under InnermostWins the report drew the request in b with no response, and a lone reply in a.
        var result = Ingest([Rec("Request", "a", 10, content: AsksBoth), Rec("Response", "a", 10.1, content: """[{"id":"cust-1"}]""")],
            Overlapping(["cust-1"], ["cust-2"]), claims: true, mode: mode);

        Assert.Equal(placed, Placed());
        Assert.Equal(Contested(2, "a × b on \"cust-1\" (2)"), Lines(result)[0]);
    }

    [Fact]
    public void A_contested_call_answered_after_one_of_its_two_tests_ended_stays_whole()
    {
        // Both tests claim the customer, and a ends between the request and the reply, so only b was in flight for the
        // reply: it went to b by itself.
        const string customer = """{"id":"cust-1"}""";
        var result = Ingest([Rec("Request", "a", 19.9, content: customer), Rec("Response", "a", 20.1, content: customer)],
            Overlapping(["cust-1"], ["cust-1"]), claims: true);

        Assert.Equal(["", ""], Placed());
        Assert.Equal([Contested(2, "a × b on \"cust-1\" (2)"), Exclusive(2), Unattributed(2)], Lines(result));
    }

    [Fact]
    public void The_contested_line_counts_a_response_that_names_no_claim_with_its_request()
    {
        // A capturer writes a call's URI on both halves, so a claim in the URI counted two and one in the body counted one.
        var result = Ingest([Rec("Request", "a", 10, content: AsksBoth), Rec("Response", "a", 10.1, content: "[]")],
            Overlapping(["cust-1"], ["cust-2"]), claims: true);

        Assert.Equal([Contested(2, "a × b on \"cust-1\" (2)"), Exclusive(2), Unattributed(2)], Lines(result));
    }

    [Fact]
    public void A_response_whose_request_no_test_claimed_is_still_judged_on_its_own_content()
    {
        // The other half of the rule, and an open question of its own (#130's Q8): unchanged here.
        var (records, attributed, contested) = IngestAttribution.AttributeByClaims(
            [Rec("Request", "a", 10, content: "{}"), Rec("Response", "a", 10.1, content: """[{"id":"cust-1"}]""")],
            IngestAttribution.BuildClaimWindows(Overlapping(["cust-1"], ["cust-2"])), Wire);

        Assert.Equal([Wire, "a"], records.Select(r => r.TestId));
        Assert.Equal((1, 0), (attributed, contested));
    }

    [Fact]
    public void The_claims_pass_places_and_counts_what_an_independent_reading_of_its_rule_does()
    {
        var random = new Random(17900);
        var (contestedSeen, splitBefore) = (0, 0);
        for (var i = 0; i < 1500; i++)
        {
            var tests = GeneratedTests(random, claims: true);
            var records = GeneratedCalls(random, tests, bodies: true);

            var (after, attributed, contested) = IngestAttribution.AttributeByClaims(records, IngestAttribution.BuildClaimWindows(tests), Wire);

            var expected = records.Select(r => ClaimsReading(r, records, tests)).ToArray();
            Assert.Equal(expected.Select(e => e.TestId ?? Wire), after.Select(r => r.TestId));
            Assert.Equal((expected.Count(e => e.Given), expected.Count(e => e.Ambiguous)), (attributed, contested));
            contestedSeen += contested;
            splitBefore += records.Count(r => r.Type == "Response" && r.TestId == Wire && Claiming(r, tests).Length == 1
                && records.Any(q => q.Type == "Request" && q.TestId == Wire && q.RequestResponseId is not null
                    && q.RequestResponseId == r.RequestResponseId && Claiming(q, tests).Length > 1));
        }

        // The corpus holds what the fact is about: contested calls, and among them replies that name one test's data alone.
        Assert.True(contestedSeen > 1000 && splitBefore > 80, $"{contestedSeen} contested records, {splitBefore} replies that name one test alone.");
    }

    // ------------------------------------------------------------------------------------------
    // An independent reading of the two rules, from their documentation and from none of the passes' code.
    // ------------------------------------------------------------------------------------------

    private static (string? TestId, bool Given, bool Ambiguous) Reading(
        InteractionRecord record, InteractionRecord[] records, TestRunRecord[] tests, WindowAttributionMode mode)
    {
        if (record.TestId != Wire)
            return (record.TestId, false, false);
        var asked = record.Type == "Response"
            ? records.FirstOrDefault(r => r.Type == "Request" && r.RequestResponseId is not null && r.RequestResponseId == record.RequestResponseId) ?? record
            : record;
        if (asked.TestId != Wire)
            return (asked.TestId, true, false);
        var holding = Holding(tests, asked.Timestamp);
        return holding.Length switch
        {
            0 => (null, false, false),
            1 => (holding[0], true, false),
            _ => mode == WindowAttributionMode.ExclusiveOnly ? (null, false, true)
                : (holding.MaxBy(t => Attempts(tests, t).Where(a => a.Start <= asked.Timestamp).Max(a => a.Start)), true, false),
        };
    }

    private static (string? TestId, bool Given, bool Ambiguous) ClaimsReading(InteractionRecord record, InteractionRecord[] records, TestRunRecord[] tests)
    {
        if (record.TestId != Wire)
            return (record.TestId, false, false);
        if (record.Type == "Response"
            && records.FirstOrDefault(r => r.Type == "Request" && r.RequestResponseId is not null && r.RequestResponseId == record.RequestResponseId) is { } request)
        {
            if (request.TestId != Wire)
                return (request.TestId, true, false);
            var claimedBy = Claiming(request, tests);
            if (claimedBy.Length > 0)
                return claimedBy.Length == 1 ? (claimedBy[0], true, false) : (null, false, true);
        }

        var claiming = Claiming(record, tests);
        // A request nobody claimed is counted with an answer that two tests claim.
        if (claiming.Length == 0 && record.Type == "Request" && record.RequestResponseId is not null
            && records.Any(r => r.Type == "Response" && r.RequestResponseId == record.RequestResponseId && Claiming(r, tests).Length > 1))
            return (null, false, true);
        return claiming.Length switch { 0 => (null, false, false), 1 => (claiming[0], true, false), _ => (null, false, true) };
    }

    private static string[] Claiming(InteractionRecord record, TestRunRecord[] tests) =>
        [.. Holding(tests, record.Timestamp).Where(t => tests.First(r => r.TestId == t).Claims!.Any(c => record.Content?.Contains(c, StringComparison.Ordinal) == true))];

    /// <summary>When each attempt of a test ran. The generated tests write a start and then an end for each, in order.</summary>
    private static (DateTimeOffset Start, DateTimeOffset End)[] Attempts(TestRunRecord[] tests, string test) =>
        [.. tests.Where(t => t.TestId == test).Chunk(2).Select(attempt => (attempt[0].Timestamp!.Value, attempt[1].Timestamp!.Value))];

    private static string[] Holding(TestRunRecord[] tests, DateTimeOffset? at) =>
        at is not { } when ? [] : [.. tests.Select(t => t.TestId).Distinct().Where(t => Attempts(tests, t).Any(a => a.Start <= when && when <= a.End))];

    // ------------------------------------------------------------------------------------------

    private static (TestRunRecord[] Tests, InteractionRecord[] Records) GeneratedCapture(Random random)
    {
        var tests = GeneratedTests(random);
        return (tests, GeneratedCalls(random, tests, bodies: false));
    }

    private static TestRunRecord[] GeneratedTests(Random random, bool claims = false)
    {
        var records = new List<TestRunRecord>();
        var count = random.Next(2, 6);
        for (var t = 0; t < count; t++)
        {
            var start = random.Next(0, 200) / 10.0;
            records.Add(new TestRunRecord { Event = "start", TestId = $"t{t}", TestName = $"Test {t}", Feature = "Orders", Timestamp = T0.AddSeconds(start),
                Claims = claims ? [$"cust-{random.Next(4)}", $"cust-{random.Next(4)}"] : null });
            var end = start + random.Next(claims ? 100 : 5, 200) / 10.0;
            records.Add(new TestRunRecord { Event = "end", TestId = $"t{t}", Status = "passed", Timestamp = T0.AddSeconds(end) });
            if (random.Next(4) != 0)
                continue;
            // Retried, a while later: at a start of its own, which no other test shares, so no tie decides whose call it is.
            var again = end + random.Next(0, 100) / 10.0 + (t + 1) / 1000.0;
            records.Add(new TestRunRecord { Event = "start", TestId = $"t{t}", TestName = $"Test {t}", Feature = "Orders", Timestamp = T0.AddSeconds(again) });
            records.Add(new TestRunRecord { Event = "end", TestId = $"t{t}", Status = "passed", Timestamp = T0.AddSeconds(again + random.Next(5, 100) / 10.0) });
        }
        return [.. records];
    }

    private static InteractionRecord[] GeneratedCalls(Random random, TestRunRecord[] tests, bool bodies)
    {
        string? Body() => bodies ? string.Join(",", Enumerable.Range(0, random.Next(4)).Select(_ => $"cust-{random.Next(4)}")) : null;
        var records = new List<InteractionRecord>();
        for (var call = 0; call < random.Next(1, 12); call++)
        {
            // One in ten has no request in the capture, one in ten no pair id, one in twenty no time, one in ten names its test.
            // Some times fall on a window's own bound, which holds it.
            var at = random.Next(8) == 0 ? (tests[random.Next(tests.Length)].Timestamp!.Value - T0).TotalSeconds : random.Next(-50, 450) / 10.0;
            var pair = random.Next(10) == 0 ? null : $"p{call}";
            var named = random.Next(10) == 0 ? "t0" : Wire;
            if (random.Next(10) != 0)
                records.Add(Rec("Request", pair, random.Next(20) == 0 ? null : at, content: Body(), test: named));
            records.Add(Rec("Response", pair, at + random.Next(0, 80) / 10.0, content: Body()));
        }
        return random.Next(3) switch
        {
            0 => [.. records],
            1 => [.. records.OrderBy(r => r.Type == "Response" ? 0 : 1)],
            _ => [.. records.OrderBy(_ => random.Next())],
        };
    }

    /// <summary>Test a runs from 0 s to 20 s and test b from 5 s to 30 s, so both hold 5 s to 20 s.</summary>
    private static TestRunRecord[] Overlapping(string[]? aClaims = null, string[]? bClaims = null) =>
    [
        new() { Event = "start", TestId = "a", TestName = "Lists orders", Feature = "Orders", Timestamp = T0, Claims = aClaims },
        new() { Event = "end", TestId = "a", Status = "passed", Timestamp = T0.AddSeconds(20) },
        new() { Event = "start", TestId = "b", TestName = "Shows an order", Feature = "Orders", Timestamp = T0.AddSeconds(5), Claims = bClaims },
        new() { Event = "end", TestId = "b", Status = "passed", Timestamp = T0.AddSeconds(30) },
    ];

    private static InteractionRecord Rec(string type, string? pair, double? atSecond, string path = "orders", string service = "db", string? content = null,
        string test = Wire, string? by = null) => new()
    {
        Type = type,
        Method = "Find",
        Uri = $"http://{service}/{path}",
        ServiceName = service,
        CallerName = "api",
        TestId = test,
        Content = content,
        RequestResponseId = pair,
        StatusCode = type == "Response" ? "OK" : null,
        CapturedBy = by,
        ActivitySpanId = by == "span" ? "00f067aa0ba902b7" : null,
        Timestamp = atSecond is { } at ? T0.AddSeconds(at) : null,
    };

    /// <summary>One call as a wire tap that cannot name its test saw it (the first two records), and as its span did.</summary>
    private static InteractionRecord[] Twins(string path, double at, string spanTest, string pair = "1", double length = 0.1) =>
    [
        Rec("Request", $"w{pair}", at, path, content: "{}", by: "wire"), Rec("Response", $"w{pair}", at + length, path, content: "[]", by: "wire"),
        Rec("Request", $"s{pair}", at, path, test: spanTest, by: "span"), Rec("Response", $"s{pair}", at + length, path, test: spanTest, by: "span"),
    ];

    private static (List<InteractionRecord> Records, int Attributed, int Ambiguous) Windows(InteractionRecord[] records) =>
        IngestAttribution.AttributeByWindow(records, IngestAttribution.BuildWindows(Overlapping()), WindowAttributionMode.ExclusiveOnly, Wire);

    private IngestResult Ingest(InteractionRecord[] records, TestRunRecord[] tests, bool claims = false, bool merge = false,
        WindowAttributionMode mode = WindowAttributionMode.ExclusiveOnly, Func<InteractionRecord, bool>? drop = null) => IngestPipeline.Run(new IngestRequest
    {
        Interactions = records,
        TestRecords = tests,
        Options = Quiet(),
        AttributeByClaims = claims,
        AttributeByTestWindow = true,
        WindowAttribution = mode,
        WindowAttributionFallbackId = Wire,
        MergeDuplicateInteractions = merge,
        DropUnattributed = drop,
    });

    /// <summary>Only the diagnostics and the replayed records are read, so a run writes no report.</summary>
    private ReportConfigurationOptions Quiet() => IngestPipeline.DefaultOptions() with
    {
        ReportsFolderPath = _dir, GenerateComponentDiagram = false, GenerateSpecificationsReport = false, GenerateSpecificationsData = false,
        GenerateTestRunReport = false, GenerateTestRunReportData = false, GenerateFailuresDigest = false, GenerateServiceCard = false,
        GenerateLabsReport = false, GenerateHistoryFragment = false, WriteAgentInstructions = false, WriteQueryScript = false, WriteRunSummaryToConsole = false,
    };

    /// <summary>The test each replayed record ended in, in order; empty for none.</summary>
    private static string[] Placed() =>
        [.. RequestResponseLogger.RequestAndResponseLogs.Where(l => !l.IsDiagramMarker).Select(l => l.TestId == Wire ? "" : l.TestId).Order(StringComparer.Ordinal)];

    private static bool IsAttributionLine(string message) =>
        message.Contains("ExclusiveOnly", StringComparison.Ordinal) || message.Contains("matched the claims", StringComparison.Ordinal)
        || message.Contains("dropped by DropUnattributed", StringComparison.Ordinal) || message.Contains("could not be attributed to a test", StringComparison.Ordinal);

    /// <summary>
    /// The attribution lines, in order: the two this plan writes as written, the two beside them cut after their count's
    /// clause, since how they go on is not this plan's to say (#181).
    /// </summary>
    private static string[] Lines(IngestResult result) => [.. result.Diagnostics.Select(d => d.Message).Where(IsAttributionLine).Select(m =>
        m.Contains("dropped by DropUnattributed", StringComparison.Ordinal) ? Dropped(Number(m))
        : m.Contains("could not be attributed to a test", StringComparison.Ordinal) ? Unattributed(Number(m)) : m)];

    private static int Number(string message) => int.Parse(message[..message.IndexOf(' ')], System.Globalization.CultureInfo.InvariantCulture);

    private static string Exclusive(int records) =>
        $"WindowAttribution ExclusiveOnly: {records} interaction record(s) fell inside more than one test window and stayed unattributed.";

    private static string Contested(int records, string most) =>
        $"{records} interaction record(s) matched the claims of more than one in-flight test and were left for window attribution; most contested: {most}.";

    private static string Dropped(int records) => $"{records} dropped";

    private static string Unattributed(int records) => $"{records} unattributed";
}
