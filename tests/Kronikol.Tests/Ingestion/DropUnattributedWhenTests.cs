using Kronikol.Ingestion;
using Kronikol.Reports;
using Kronikol.Tracking;

namespace Kronikol.Tests.Ingestion;

/// <summary>
/// #181 (plans/UNATTRIBUTED_REASON_PLAN.md R2): a host's filter over the traffic no test was given is told why none was, so a rule
/// that keeps a tap's start-up noise out of the report no longer takes the tests' own calls with it.
/// </summary>
[Collection("DiagramsFetcher")]
public class DropUnattributedWhenTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "kronikol-dropwhen-" + Guid.NewGuid().ToString("N"));
    private static readonly DateTimeOffset T0 = new(2026, 1, 1, 10, 0, 0, TimeSpan.Zero);

    public DropUnattributedWhenTests() { Directory.CreateDirectory(_dir); RequestResponseLogger.Redaction = null; }

    public void Dispose()
    {
        RequestResponseLogger.Redaction = null;
        DefaultDiagramsFetcher.Reset();
        try { Directory.Delete(_dir, true); } catch { /* best effort */ }
    }

    private static readonly TestRunRecord[] TwoTests =
    [
        new() { Event = "start", TestId = "t1", TestName = "Lists orders", Timestamp = T0, Claims = ["cust-1"] },
        new() { Event = "start", TestId = "t2", TestName = "Every customer's orders list", Timestamp = T0.AddSeconds(0.1), Claims = ["cust-1", "cust-2"] },
        new() { Event = "end", TestId = "t1", Status = "passed", Timestamp = T0.AddSeconds(1) },
        new() { Event = "end", TestId = "t2", Status = "passed", Timestamp = T0.AddSeconds(1.1) },
    ];

    private static InteractionRecord[] Call(string pair, string about, double from, double to, string testId = "wire", string? capturedBy = null) =>
    [
        new()
        {
            Type = "Request", Method = "GET", Uri = $"db://orders/all?{about}", ServiceName = "Database", CallerName = "orders-api", TestId = testId, RequestResponseId = pair,
            Timestamp = T0.AddSeconds(from), CapturedBy = capturedBy, Content = capturedBy == "wire" ? about : null, ActivitySpanId = capturedBy == "span" ? "00f067aa0ba902b7" : null,
        },
        new()
        {
            Type = "Response", Method = "GET", Uri = $"db://orders/all?{about}", ServiceName = "Database", CallerName = "orders-api", TestId = testId, RequestResponseId = pair,
            Timestamp = T0.AddSeconds(to), StatusCode = "OK", CapturedBy = capturedBy, ActivitySpanId = capturedBy == "span" ? "00f067aa0ba902b7" : null,
        },
    ];

    /// <summary>The data file alone: these facts read it and the diagnostics, and a page each would cost most of their time.</summary>
    private ReportConfigurationOptions DataFileOnly(string folder) => IngestPipeline.DefaultOptions() with
    {
        ReportsFolderPath = Path.Combine(_dir, folder), GenerateComponentDiagram = false, GenerateSpecificationsReport = false, GenerateSpecificationsData = false,
        GenerateTestRunReport = false, GenerateFailuresDigest = false, GenerateLabsReport = false, GenerateServiceCard = false, WriteQueryScript = false, WriteAgentInstructions = false,
    };

    private (IngestResult Result, List<(string Half, UnattributedReason Reason)> Asked) Ingest(InteractionRecord[] calls, Func<InteractionRecord, UnattributedReason, bool>? when = null,
        Func<InteractionRecord, bool>? plain = null, bool window = true, bool fold = true, bool merge = false, SetupWindow? setup = null, TestRunRecord[]? tests = null)
    {
        var asked = new List<(string, UnattributedReason)>();
        var result = IngestPipeline.Run(new IngestRequest
        {
            Interactions = calls,
            TestRecords = tests ?? TwoTests,
            Options = DataFileOnly("Report"),
            AttributeByClaims = true,
            AttributeByTestWindow = window,
            WindowAttribution = WindowAttributionMode.ExclusiveOnly,
            WindowAttributionFallbackId = "wire",
            MergeDuplicateInteractions = merge,
            SetupWindow = setup,
            FoldUnknownTestsInto = fold ? new UnknownTestFold("Traffic no test was given") : null,
            DropUnattributed = plain,
            DropUnattributedWhen = (record, reason) =>
            {
                asked.Add(($"{record.Type} {record.RequestResponseId}", reason));
                return when?.Invoke(record, reason) ?? false;
            },
        });
        return (result, asked);
    }

    /// <summary>The pairs the written report holds, by scenario id.</summary>
    private string[] InReport()
    {
        using var document = System.Text.Json.JsonDocument.Parse(ReportFile.ReadAny(Path.Combine(_dir, "Report", "TestRunReport.json")));
        return document.RootElement.GetProperty("features").EnumerateArray()
            .SelectMany(f => f.GetProperty("scenarios").EnumerateArray())
            .SelectMany(s => ReportFile.Items(s, "httpInteractions").Select(i => $"{s.GetProperty("id").GetString()}: {i.GetProperty("type").GetString()} {i.GetProperty("uri").GetString()!.Split('?')[1]}"))
            .ToArray();
    }

    /// <summary>The call with an answer that holds t1's and t2's customer, where its request names nobody's data.</summary>
    private static InteractionRecord[] AnsweredWithTheirData(InteractionRecord[] call) => [call[0], call[1] with { Content = "cust-1" }];

    public static TheoryData<string, UnattributedReason> Reasons => new()
    {
        { "start-up", UnattributedReason.OutsideAnyTest },
        { "start-up, answered during tests that claim its data", UnattributedReason.OutsideAnyTest },
        { "after the last test", UnattributedReason.OutsideAnyTest },
        { "contested", UnattributedReason.Contested },
        { "contested, answered after both ended", UnattributedReason.Contested },
        { "contested by its answer alone", UnattributedReason.Contested },
        { "no time, and contested by its answer", UnattributedReason.Contested },
        { "nobody claimed", UnattributedReason.DuringTests },
        { "nobody claimed, answered after both ended", UnattributedReason.DuringTests },
        { "names no test of the run", UnattributedReason.UnknownTest },
        { "names no test of the run, and answered after both ended", UnattributedReason.UnknownTest },
        { "names no test of the run, before any began", UnattributedReason.OutsideAnyTest },
        { "names no test of the run, and no time", UnattributedReason.UnknownTest },
        { "no time", UnattributedReason.NoTimestamp },
    };

    [Theory]
    [MemberData(nameof(Reasons))]
    public void Both_halves_of_a_call_are_asked_about_with_the_reason_of_the_call(string which, UnattributedReason reason)
    {
        var call = which switch
        {
            "start-up" => Call("c", "warm-up", -1, -0.9),
            "start-up, answered during tests that claim its data" => AnsweredWithTheirData(Call("c", "warm-up", -1, 0.5)),
            "after the last test" => Call("c", "customer=cust-1", 2, 2.1),
            "contested" => Call("c", "customer=cust-1", 0.5, 0.6),
            "contested, answered after both ended" => Call("c", "customer=cust-1", 0.9, 1.4),
            "contested by its answer alone" => AnsweredWithTheirData(Call("c", "every order", 0.5, 0.6)),
            "no time, and contested by its answer" => AnsweredWithTheirData(Call("c", "every order", 0.5, 0.6) is var timed ? [timed[0] with { Timestamp = null }, timed[1]] : []),
            "nobody claimed" => Call("c", "health", 0.5, 0.6),
            "nobody claimed, answered after both ended" => Call("c", "health", 0.9, 1.4),
            "names no test of the run" => Call("c", "customer=cust-1", 0.5, 0.6, testId: "t99"),
            "names no test of the run, and answered after both ended" => Call("c", "customer=cust-1", 0.9, 1.4, testId: "t99"),
            "names no test of the run, before any began" => Call("c", "warm-up", -1, 0.5, testId: "t99"),
            "names no test of the run, and no time" => Call("c", "health", 0.5, 0.6, testId: "t99").Select(r => r with { Timestamp = null }).ToArray(),
            _ => Call("c", "health", 0.5, 0.6).Select(r => r with { Timestamp = null }).ToArray(),
        };

        // Either file order: a response read before its request has its request's reason too.
        Assert.Equal([("Request c", reason), ("Response c", reason)], Ingest(call).Asked);
        Assert.Equal([("Request c", reason), ("Response c", reason)], Ingest([call[1], call[0]]).Asked.Order());
    }

    [Fact]
    public void A_call_inside_one_test_that_no_pass_could_place_was_made_during_tests() =>
        Assert.All(Ingest(Call("c", "customer=cust-9", 1.05, 1.06), window: false).Asked, a => Assert.Equal(UnattributedReason.DuringTests, a.Reason));

    [Fact]
    public void A_response_with_no_request_in_the_capture_is_judged_by_its_own_time()
    {
        Assert.Equal([("Response c", UnattributedReason.DuringTests)], Ingest([Call("c", "health", 0.5, 0.6)[1]]).Asked);
        Assert.Equal([("Response c", UnattributedReason.OutsideAnyTest)], Ingest([Call("c", "health", 0.9, 1.4)[1]]).Asked);
    }

    /// <summary>An event with no pair id, or a reply whose request is not in the capture, has no request to be known by.</summary>
    [Fact]
    public void A_contested_record_that_stands_alone_is_contested()
    {
        Assert.Equal([("Request ", UnattributedReason.Contested)], Ingest([Call("c", "customer=cust-1", 0.5, 0.6)[0] with { RequestResponseId = null }]).Asked);
        Assert.Equal([("Response c", UnattributedReason.Contested)], Ingest([Call("c", "customer=cust-1", 0.5, 0.6)[1]]).Asked);
    }

    /// <summary>The issue's own case: the noise goes, and both halves of the test's call stay, answered in time or late.</summary>
    [Fact]
    public void Dropping_what_ran_outside_every_test_keeps_the_calls_tests_contested()
    {
        var (result, _) = Ingest([.. Call("a", "warm-up", -1, -0.9), .. Call("b", "customer=cust-1", 0.5, 0.6), .. Call("c", "customer=cust-1&slow", 0.9, 1.4), .. Call("d", "slow health", 0.9, 1.4)],
            when: (record, reason) => record.ServiceName == "Database" && reason == UnattributedReason.OutsideAnyTest);

        Assert.Equal(new[] { "customer=cust-1", "customer=cust-1&slow", "slow health" }.SelectMany(about => new[] { $"outside-any-test: Request {about}", $"outside-any-test: Response {about}" }).Order(StringComparer.Ordinal),
            InReport().Order(StringComparer.Ordinal));
        Assert.Equal("2 unattributed interaction record(s) dropped by DropUnattributedWhen.", Assert.Single(result.Diagnostics, d => d.Kind == DiagnosticKind.DroppedUnattributed).Message);
    }

    [Fact]
    public void A_tests_own_call_that_was_placed_is_never_asked_about() =>
        Assert.Empty(Ingest(Call("c", "customer=cust-2", 0.5, 0.6)).Asked);

    [Fact]
    public void With_both_options_a_record_goes_when_either_says_so()
    {
        var (result, _) = Ingest([.. Call("a", "warm-up", -1, -0.9), .. Call("b", "health", 0.5, 0.6), .. Call("c", "customer=cust-1", 0.5, 0.6)],
            when: (_, reason) => reason == UnattributedReason.OutsideAnyTest, plain: record => record.Uri.EndsWith("health", StringComparison.Ordinal));

        Assert.Equal(["outside-any-test: Request customer=cust-1", "outside-any-test: Response customer=cust-1"], InReport());
        Assert.Equal("4 unattributed interaction record(s) dropped by DropUnattributed and DropUnattributedWhen, 2 made during tests.",
            Assert.Single(result.Diagnostics, d => d.Kind == DiagnosticKind.DroppedUnattributed).Message);
    }

    [Fact]
    public void One_option_that_throws_keeps_the_record_names_itself_and_leaves_the_other_its_say()
    {
        var (result, _) = Ingest(Call("a", "warm-up", -1, -0.9), when: (_, _) => throw new InvalidOperationException("the host's rule is broken"));
        Assert.Equal(2, InReport().Length);
        // The service and never the address, which can hold a credential (#221).
        Assert.Contains(result.Diagnostics, d => d.Message == "DropUnattributedWhen threw for a call to Database: InvalidOperationException: the host's rule is broken");

        Ingest(Call("a", "warm-up", -1, -0.9), when: (_, _) => true, plain: _ => throw new InvalidOperationException("the host's rule is broken"));
        Assert.Empty(InReport());
    }

    [Fact]
    public void A_call_captured_from_both_sides_has_its_wire_halfs_reason()
    {
        var asked = Ingest([.. Call("w", "customer=cust-1", 0.5, 0.6, capturedBy: "wire"), .. Call("s", "", 0.5, 0.6, capturedBy: "span")], merge: true).Asked;
        Assert.Equal([("Request w", UnattributedReason.Contested), ("Response w", UnattributedReason.Contested)], asked);
    }

    /// <summary>
    /// A span tap gives a span its trace id for a test id, which is a browser suite's own and no test's anywhere else. So a seeder's call that it saw beside the wire
    /// names a test the run does not have. It is start-up traffic as before: the rule the documentation gives took the wire's half alone, and merged it took neither.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_start_up_call_that_a_span_tap_saw_too_is_start_up_traffic(bool merge)
    {
        var (result, asked) = Ingest([.. Call("w", "warm-up", -1, -0.9, capturedBy: "wire"), .. Call("s", "", -1, -0.9, testId: "4bf92f3577b34da6a3ce929d0e0e4736", capturedBy: "span")],
            when: (record, reason) => record.ServiceName == "Database" && reason == UnattributedReason.OutsideAnyTest, merge: merge);

        Assert.All(asked, a => Assert.Equal(UnattributedReason.OutsideAnyTest, a.Reason));
        Assert.Empty(InReport());
        Assert.Equal($"{(merge ? 2 : 4)} unattributed interaction record(s) dropped by DropUnattributedWhen.", Assert.Single(result.Diagnostics, d => d.Kind == DiagnosticKind.DroppedUnattributed).Message);
    }

    /// <summary>The two views are one call, whichever of them holds what the tests claim: here the span's statement does, and the merged call has the wire's id.</summary>
    [Fact]
    public void A_contest_over_the_span_half_is_the_merged_calls()
    {
        InteractionRecord[] span = [.. Call("s", "customer=cust-1", 0.5, 0.6, capturedBy: "span")];
        var (result, asked) = Ingest([.. Call("w", "", 0.5, 0.6, capturedBy: "wire").Select(r => r with { Uri = "db://orders/all" }), .. span], when: (_, _) => true, merge: true);

        Assert.Equal([("Request w", UnattributedReason.Contested), ("Response w", UnattributedReason.Contested)], asked);
        Assert.Equal("2 unattributed interaction record(s) dropped by DropUnattributedWhen, 2 made during tests (2 claimed by more than one test).", Assert.Single(result.Diagnostics, d => d.Kind == DiagnosticKind.DroppedUnattributed).Message);
    }

    /// <summary>The span says whose call it was, though no test of this run: two tests' claims did not lose it.</summary>
    [Fact]
    public void A_merged_call_whose_span_names_no_test_of_the_run_is_an_unknown_tests_and_not_made_during_tests()
    {
        var (result, asked) = Ingest([.. Call("w", "customer=cust-1", 0.5, 0.6, capturedBy: "wire"), .. Call("s", "", 0.5, 0.6, testId: "4bf92f3577b34da6a3ce929d0e0e4736", capturedBy: "span")],
            when: (_, _) => true, merge: true);
        Assert.All(asked, a => Assert.Equal(UnattributedReason.UnknownTest, a.Reason));
        Assert.Equal("2 unattributed interaction record(s) dropped by DropUnattributedWhen.", Assert.Single(result.Diagnostics, d => d.Kind == DiagnosticKind.DroppedUnattributed).Message);
    }

    [Fact]
    public void The_stacks_start_up_kept_by_a_setup_window_is_not_asked_about() =>
        Assert.Empty(Ingest(Call("c", "warm-up", -1, -0.9), setup: new SetupWindow(T0.AddSeconds(-2), T0.AddSeconds(-0.5))).Asked);

    /// <summary>Pinned as what it is: a test that never reported its end is taken to end at the last record seen of it.</summary>
    [Fact]
    public void A_call_after_the_last_record_of_a_test_that_never_ended_is_outside_every_test() =>
        Assert.Equal([("Request c", UnattributedReason.OutsideAnyTest), ("Response c", UnattributedReason.OutsideAnyTest)],
            Ingest(Call("c", "customer=cust-1", 0.5, 0.6), tests: [TwoTests[0]]).Asked);

    /// <summary>And a test that failed and waits for its retry is not running (#179 gives each attempt a window).</summary>
    [Fact]
    public void A_call_between_two_attempts_of_a_test_is_outside_every_test() =>
        Assert.Equal([("Request c", UnattributedReason.OutsideAnyTest), ("Response c", UnattributedReason.OutsideAnyTest)],
            Ingest(Call("c", "customer=cust-1", 2, 2.1), tests:
            [
                TwoTests[0] with { Attempt = 1 }, TwoTests[2] with { Attempt = 1, Status = "failed" },
                TwoTests[0] with { Attempt = 2, Timestamp = T0.AddSeconds(3) }, TwoTests[2] with { Attempt = 2, Timestamp = T0.AddSeconds(4) },
            ]).Asked);

    /// <summary>
    /// The reasons against a reading of the rule written apart from the pipeline, over random captures: calls paired, alone,
    /// untimed and named, in any file order, some with an answer that holds a claim of its own, and tests that ran twice.
    /// </summary>
    [Fact]
    public void The_reasons_agree_with_an_independent_reading()
    {
        var random = new Random(181);
        var seen = new Dictionary<UnattributedReason, int>();
        var (byItsAnswer, answeredLater, betweenAttempts) = (0, 0, 0);
        // Few captures with many calls each: every ingest writes a report.
        for (var capture = 0; capture < 4; capture++)
        {
            var attempts = new List<(string Test, double Start, double End, string[] Claims)>();
            for (var t = 0; t < 30; t++)
            {
                var start = random.NextDouble() * 100;
                string[] claims = [.. Enumerable.Range(0, 3).Where(_ => random.Next(2) == 0).Select(c => $"[{c}]")];
                attempts.Add(($"t{t}", start, start + random.NextDouble() * 5, claims));
                if (random.Next(3) == 0)
                    attempts.Add(($"t{t}", attempts[^1].End + 0.5 + random.NextDouble() * 5, attempts[^1].End + 5.5 + random.NextDouble() * 5, claims));
            }
            var calls = new List<InteractionRecord>();
            for (var c = 0; c < 250; c++)
            {
                var from = random.NextDouble() * 116 - 4;
                var pair = Call($"p{c}", $"about=[{random.Next(4)}]", from, from + random.NextDouble() * 3, testId: random.Next(8) == 0 ? "t99" : "wire");
                pair = [random.Next(8) == 0 ? pair[0] with { Timestamp = null } : pair[0], pair[1] with { Uri = "db://orders/all?answer", Content = random.Next(2) == 0 ? $"[{random.Next(4)}]" : null }];
                calls.AddRange(random.Next(8) switch { 0 => [pair[0]], 1 => [pair[1]], _ => pair });
            }
            var shuffled = calls.OrderBy(_ => random.Next()).ToArray();

            string[] Running(InteractionRecord? record) => record?.Timestamp is not { } at ? []
                : [.. attempts.Where(a => at >= T0.AddSeconds(a.Start) && at <= T0.AddSeconds(a.End)).Select(a => a.Test).Distinct()];
            string[] Claiming(InteractionRecord? record) =>
                [.. Running(record).Where(test => attempts.First(a => a.Test == test).Claims.Any(claim => $"{record!.Uri} {record.Content}".Contains(claim, StringComparison.Ordinal)))];

            var expected = new List<(string, UnattributedReason)>();
            foreach (var record in shuffled)
            {
                var half = $"{record.Type} {record.RequestResponseId}";
                var request = shuffled.SingleOrDefault(r => r.Type == "Request" && r.RequestResponseId == record.RequestResponseId);
                var answer = shuffled.SingleOrDefault(r => r.Type == "Response" && r.RequestResponseId == record.RequestResponseId);
                if (record.TestId == "t99")
                {
                    expected.Add((half, (request ?? answer)!.Timestamp is not null && Running(request ?? answer).Length == 0 ? UnattributedReason.OutsideAnyTest : UnattributedReason.UnknownTest));
                    continue;
                }
                // A request's claimants own its answer. An answer is read by itself only where nobody claims its request.
                var (ofRequest, ofAnswer) = (Claiming(request), Claiming(answer));
                if (ofRequest.Length > 0)
                    ofAnswer = [];
                var running = Running(request ?? answer);
                if (ofRequest.Length == 1 || (ofAnswer.Length == 1 && record.Type == "Response") || running.Length == 1)
                    continue;
                var made = (request ?? answer)!.Timestamp;
                var contested = ofRequest.Length > 1 || ofAnswer.Length > 1;
                expected.Add((half, made is not null && running.Length == 0 ? UnattributedReason.OutsideAnyTest
                    : contested ? UnattributedReason.Contested
                    : made is null ? UnattributedReason.NoTimestamp : UnattributedReason.DuringTests));

                byItsAnswer += expected[^1].Item2 == UnattributedReason.Contested && ofRequest.Length == 0 && request is not null ? 1 : 0;
                answeredLater += expected[^1].Item2 == UnattributedReason.OutsideAnyTest && contested ? 1 : 0;
                betweenAttempts += expected[^1].Item2 == UnattributedReason.OutsideAnyTest && attempts.GroupBy(a => a.Test).Any(t => t.Min(a => T0.AddSeconds(a.Start)) < made && made < t.Max(a => T0.AddSeconds(a.End))) ? 1 : 0;
            }

            TestRunRecord[] tests = [.. attempts.SelectMany(a => new TestRunRecord[]
            {
                new() { Event = "start", TestId = a.Test, TestName = a.Test, Timestamp = T0.AddSeconds(a.Start), Claims = a.Claims.Length == 0 ? null : a.Claims },
                new() { Event = "end", TestId = a.Test, Status = "passed", Timestamp = T0.AddSeconds(a.End) },
            }).OrderBy(r => r.Timestamp)];
            var asked = Ingest(shuffled, tests: tests).Asked;
            Assert.Equal(expected.Order(), asked.Order());
            foreach (var (_, reason) in asked)
                seen[reason] = seen.GetValueOrDefault(reason) + 1;
        }
        // The corpus holds what the fact is about.
        Assert.Equal(Enum.GetValues<UnattributedReason>().Order(), seen.Keys.Order());
        Assert.True(byItsAnswer > 5 && answeredLater > 1 && betweenAttempts > 5, $"{byItsAnswer} contested by the answer, {answeredLater} made before, {betweenAttempts} between two attempts.");
    }
}
