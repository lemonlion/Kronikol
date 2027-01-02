using Kronikol.Ingestion;
using Kronikol.Query;
using Kronikol.Reports;
using Kronikol.Tracking;

namespace Kronikol.Tests.Ingestion;

/// <summary>
/// #181 (plans/UNATTRIBUTED_REASON_PLAN.md R1): the counts of records no test was given say how many of them were made while a
/// test was running. One number for start-up traffic and for the tests' own calls read like start-up noise when every record in
/// it was a test's.
/// </summary>
[Collection("DiagramsFetcher")]
public class UnattributedLinesTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "kronikol-unattributed-" + Guid.NewGuid().ToString("N"));
    private static readonly DateTimeOffset T0 = new(2026, 1, 1, 10, 0, 0, TimeSpan.Zero);

    public UnattributedLinesTests() { Directory.CreateDirectory(_dir); RequestResponseLogger.Redaction = null; }

    public void Dispose()
    {
        RequestResponseLogger.Redaction = null;
        DefaultDiagramsFetcher.Reset();
        try { Directory.Delete(_dir, true); } catch { /* best effort */ }
    }

    /// <summary>t1 runs from 0 s to 1 s and claims cust-1; t2 roams from 0.1 s to 1.1 s and claims cust-1 too.</summary>
    private static readonly TestRunRecord[] TwoTests =
    [
        new() { Event = "start", TestId = "t1", TestName = "Lists orders", Timestamp = T0, Claims = ["cust-1"] },
        new() { Event = "start", TestId = "t2", TestName = "Every customer's orders list", Timestamp = T0.AddSeconds(0.1), Claims = ["cust-1", "cust-2"] },
        new() { Event = "end", TestId = "t1", Status = "passed", Timestamp = T0.AddSeconds(1) },
        new() { Event = "end", TestId = "t2", Status = "passed", Timestamp = T0.AddSeconds(1.1) },
    ];

    /// <summary>t1 failed, ran again and passed: from 0 s to 1 s, and from 3 s to 4 s. It claims cust-1.</summary>
    private static readonly TestRunRecord[] Retried =
    [
        new() { Event = "start", TestId = "t1", TestName = "Lists orders", Attempt = 1, Timestamp = T0, Claims = ["cust-1"] },
        new() { Event = "end", TestId = "t1", Status = "failed", Attempt = 1, Timestamp = T0.AddSeconds(1) },
        new() { Event = "start", TestId = "t1", TestName = "Lists orders", Attempt = 2, Timestamp = T0.AddSeconds(3) },
        new() { Event = "end", TestId = "t1", Status = "passed", Attempt = 2, Timestamp = T0.AddSeconds(4) },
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

    private static readonly InteractionRecord[] StartUp = Call("start-up", "warm-up", -1, -0.99);
    private static readonly InteractionRecord[] Contested = Call("contested", "customer=cust-1", 0.5, 0.51);
    private static readonly InteractionRecord[] Unclaimed = Call("unclaimed", "health", 0.6, 0.61);

    /// <summary>The call with an answer that holds t1's and t2's customer, where its request names nobody's data.</summary>
    private static InteractionRecord[] AnsweredWithTheirData(InteractionRecord[] call) => [call[0], call[1] with { Content = "cust-1" }];

    /// <summary>The data file alone: these facts read it and the diagnostics, and a page each would cost most of their time.</summary>
    private ReportConfigurationOptions DataFileOnly(string folder) => IngestPipeline.DefaultOptions() with
    {
        ReportsFolderPath = Path.Combine(_dir, folder), GenerateComponentDiagram = false, GenerateSpecificationsReport = false, GenerateSpecificationsData = false,
        GenerateTestRunReport = false, GenerateFailuresDigest = false, GenerateLabsReport = false, GenerateServiceCard = false, WriteQueryScript = false, WriteAgentInstructions = false,
    };

    private IngestResult Ingest(string name, InteractionRecord[] calls, bool drop, bool window = true, bool merge = false, string? onlyThe = null, TestRunRecord[]? tests = null) =>
        IngestPipeline.Run(new IngestRequest
        {
            Interactions = calls,
            TestRecords = tests ?? TwoTests,
            Options = DataFileOnly(name),
            AttributeByClaims = true,
            AttributeByTestWindow = window,
            WindowAttribution = WindowAttributionMode.ExclusiveOnly,
            WindowAttributionFallbackId = "wire",
            MergeDuplicateInteractions = merge,
            FoldUnknownTestsInto = new UnknownTestFold("Traffic no test was given"),
            DropUnattributed = drop ? record => record.ServiceName == "Database" && (onlyThe is null || record.Type == onlyThe) : null,
        });

    private static string DroppedLine(IngestResult result) => Assert.Single(result.Diagnostics, d => d.Kind == DiagnosticKind.DroppedUnattributed).Message;

    private static string UnattributedLine(IngestResult result) => Assert.Single(result.Diagnostics, d => d.Kind == DiagnosticKind.UnattributedInteractions).Message;

    [Fact]
    public void The_dropped_line_says_how_many_records_were_made_while_a_test_ran() =>
        Assert.Equal("4 unattributed interaction record(s) dropped by DropUnattributed, 2 made during tests (2 claimed by more than one test).",
            DroppedLine(Ingest("Dropped", [.. StartUp, .. Contested], drop: true)));

    /// <summary>A query for every order names no customer, and its answer names both tests'. One call, contested whole.</summary>
    [Fact]
    public void A_call_whose_answer_alone_two_tests_claim_is_counted_whole() =>
        Assert.Equal("2 unattributed interaction record(s) dropped by DropUnattributed, 2 made during tests (2 claimed by more than one test).",
            DroppedLine(Ingest("ByAnswer", AnsweredWithTheirData(Unclaimed), drop: true)));

    [Fact]
    public void The_unattributed_line_says_it_too() =>
        Assert.Equal("4 interaction record(s) could not be attributed to a test, 2 made during tests (2 claimed by more than one test).",
            UnattributedLine(Ingest("Kept", [.. StartUp, .. Contested], drop: false)));

    /// <summary>
    /// A record with no pair id is known to be contested by itself alone, and the ingest writes another in its place as it counts,
    /// where its test id is white space (#179).
    /// </summary>
    [Fact]
    public void The_unattributed_line_says_it_of_a_lone_record_under_an_id_of_white_space() =>
        Assert.Equal("1 interaction record(s) could not be attributed to a test, 1 made during tests (1 claimed by more than one test).",
            UnattributedLine(Ingest("WhiteSpace", [Contested[0] with { TestId = " ", RequestResponseId = null }], drop: false)));

    /// <summary>
    /// The second was made before any test began, and two tests claim its answer. The third was made while its test waited for its
    /// retry: each attempt has a window of its own (#179).
    /// </summary>
    [Theory]
    [InlineData("start-up")]
    [InlineData("start-up, answered during tests that claim its data")]
    [InlineData("between two attempts of a test")]
    public void Lines_about_traffic_outside_every_test_read_as_they_did(string which)
    {
        var (calls, tests) = which switch
        {
            "start-up" => (StartUp, TwoTests),
            "between two attempts of a test" => (Call("between", "customer=cust-1", 2, 2.01), Retried),
            _ => (AnsweredWithTheirData(Call("slow", "warm-up", -1, 0.5)), TwoTests),
        };

        Assert.Equal("2 unattributed interaction record(s) dropped by DropUnattributed.", DroppedLine(Ingest("OutsideDropped", calls, drop: true, tests: tests)));
        var kept = Ingest("OutsideKept", calls, drop: false, tests: tests);
        Assert.Equal("2 interaction record(s) could not be attributed to a test.", UnattributedLine(kept));
        // Nor is such a call a contest, though two tests claim its answer: the three lines speak of one call, and say one thing of it.
        Assert.DoesNotContain(kept.Diagnostics, d => d.Message.Contains("matched the claims", StringComparison.Ordinal));
    }

    /// <summary>The line about the overlap of two tests' windows is the window pass's: with the pass off there is none, whatever the option beside it says.</summary>
    [Fact]
    public void With_the_window_pass_off_there_is_no_line_about_overlapping_windows() =>
        Assert.Equal(["2 interaction record(s) could not be attributed to a test, 2 made during tests."], Ingest("NoWindowPass", Unclaimed, drop: false, window: false).Diagnostics.Select(d => d.Message));

    [Fact]
    public void A_call_two_tests_were_running_for_and_neither_claimed_is_counted_without_a_contest() =>
        Assert.Equal("4 unattributed interaction record(s) dropped by DropUnattributed, 4 made during tests (2 claimed by more than one test).",
            DroppedLine(Ingest("Unclaimed", [.. Contested, .. Unclaimed], drop: true)));

    [Fact]
    public void A_call_inside_one_test_that_no_pass_could_place_was_made_while_a_test_ran() =>
        Assert.Equal("2 unattributed interaction record(s) dropped by DropUnattributed, 2 made during tests.",
            DroppedLine(Ingest("OneTest", Call("one", "customer=cust-9", 1.05, 1.06), drop: true, window: false)));

    /// <summary>The answer alone is outside both windows. A contested call is known by its pair id whatever the time, so the second case is the one that reads it.</summary>
    [Theory]
    [InlineData("customer=cust-1", " (2 claimed by more than one test)")]
    [InlineData("health", "")]
    public void A_call_answered_after_its_tests_ended_is_counted_by_its_request(string about, string contest) =>
        Assert.Equal($"2 unattributed interaction record(s) dropped by DropUnattributed, 2 made during tests{contest}.",
            DroppedLine(Ingest("Slow", Call("slow", about, 0.9, 1.4), drop: true)));

    /// <summary>A rule that says yes to one half takes the other with it, and the two are one call in the count.</summary>
    [Theory]
    [InlineData("Request")]
    [InlineData("Response")]
    public void The_half_that_goes_with_its_partner_is_counted_with_its_call(string half) =>
        Assert.Equal("4 unattributed interaction record(s) dropped by DropUnattributed, 2 made during tests (2 claimed by more than one test).",
            DroppedLine(Ingest("Halves", [.. StartUp, .. Contested], drop: true, onlyThe: half)));

    [Fact]
    public void A_response_with_no_request_in_the_capture_is_counted_by_its_own_time()
    {
        Assert.Equal("1 unattributed interaction record(s) dropped by DropUnattributed, 1 made during tests.",
            DroppedLine(Ingest("LoneInside", [Unclaimed[1]], drop: true)));
        Assert.Equal("1 unattributed interaction record(s) dropped by DropUnattributed.", DroppedLine(Ingest("LoneOutside", [StartUp[1]], drop: true)));
    }

    [Fact]
    public void A_call_naming_a_test_the_tests_records_do_not_hold_is_not_counted_as_made_by_one_of_them() =>
        Assert.Equal("2 unattributed interaction record(s) dropped by DropUnattributed.",
            DroppedLine(Ingest("Stranger", Call("stranger", "customer=cust-1", 0.5, 0.51, testId: "t99"), drop: true)));

    [Fact]
    public void A_call_with_no_time_is_not_counted_as_made_while_a_test_ran() =>
        Assert.Equal("1 unattributed interaction record(s) dropped by DropUnattributed.",
            DroppedLine(Ingest("Untimed", [Unclaimed[0] with { Timestamp = null }], drop: true)));

    /// <summary>Nothing says when it was made, but its answer came while both tests ran and holds their customer.</summary>
    [Fact]
    public void A_call_with_no_time_is_counted_where_two_tests_claim_its_answer() =>
        Assert.Equal("2 unattributed interaction record(s) dropped by DropUnattributed, 2 made during tests (2 claimed by more than one test).",
            DroppedLine(Ingest("UntimedContested", [Unclaimed[0] with { Timestamp = null }, AnsweredWithTheirData(Unclaimed)[1]], drop: true)));

    /// <summary>The line that names the contest and the one that counts what was lost speak of one call, so they say one number.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_line_that_names_a_contest_counts_both_halves_whichever_two_tests_claim(bool byItsAnswer)
    {
        var result = Ingest("BothLines", byItsAnswer ? AnsweredWithTheirData(Unclaimed) : Contested, drop: false);

        Assert.Equal("2 interaction record(s) matched the claims of more than one in-flight test and were left for window attribution; most contested: t1 × t2 on \"cust-1\" (2).",
            Assert.Single(result.Diagnostics, d => d.Message.Contains("matched the claims", StringComparison.Ordinal)).Message);
        Assert.Equal("2 interaction record(s) could not be attributed to a test, 2 made during tests (2 claimed by more than one test).", UnattributedLine(result));
    }

    [Fact]
    public void A_call_captured_from_both_sides_is_counted_once_after_the_merge() =>
        Assert.Equal("2 unattributed interaction record(s) dropped by DropUnattributed, 2 made during tests (2 claimed by more than one test).",
            DroppedLine(Ingest("Twins", [.. Call("w", "customer=cust-1", 0.5, 0.51, capturedBy: "wire"), .. Call("s", "", 0.5, 0.51, capturedBy: "span")], drop: true, merge: true)));

    /// <summary>
    /// One start-up call and one call both tests ran beside, with the start-up kept under <paramref name="startUpId"/>: "wire" is
    /// also the id the tap writes on a call it cannot name, so then both calls carry it.
    /// </summary>
    private (IngestResult Result, List<string?> Asked) IngestStartUp(string name, string startUpId, bool fold = false, InteractionRecord[]? calls = null, bool separateSetup = false)
    {
        var asked = new List<string?>();
        var result = IngestPipeline.Run(new IngestRequest
        {
            Interactions = calls ?? [.. StartUp, .. Unclaimed],
            TestRecords = TwoTests,
            Options = DataFileOnly(name) with { SeparateSetup = separateSetup },
            AttributeByClaims = true,
            AttributeByTestWindow = true,
            WindowAttribution = WindowAttributionMode.ExclusiveOnly,
            WindowAttributionFallbackId = "wire",
            SetupWindow = new SetupWindow(T0.AddSeconds(-5), T0.AddSeconds(-0.5), ScenarioId: startUpId),
            FoldUnknownTestsInto = fold ? new UnknownTestFold("Traffic no test was given") : null,
            DropUnattributed = record => { asked.Add(record.RequestResponseId); return false; },
        });
        return (result, asked);
    }

    /// <summary>What was replayed, in order: each record under its scenario, and "|" where a Setup partition ends.</summary>
    private static string[] Replayed() =>
        [.. RequestResponseLogger.RequestAndResponseLogs.Where(l => l.IsActionStart || !l.IsDiagramMarker).Select(l => $"{l.TestId}: {(l.IsActionStart ? "|" : $"{l.Type} {l.Uri.Query[1..]}")}")];

    /// <summary>With a fold every record that names no test of the run is asked about, and the start-up's id is none's.</summary>
    [Theory]
    [InlineData("stack-start-up", false)]
    [InlineData("stack-start-up", true)]
    [InlineData("wire", false)]
    [InlineData("wire", true)]
    public void The_start_up_is_not_asked_about_or_counted_whatever_id_it_is_kept_under(string startUpId, bool fold)
    {
        var (result, asked) = IngestStartUp("StartUp", startUpId, fold);
        Assert.Equal(["unclaimed", "unclaimed"], asked);
        Assert.Equal(2, result.SetupRecords);
        Assert.Equal("2 interaction record(s) could not be attributed to a test, 2 made during tests.", UnattributedLine(result));
    }

    /// <summary>And it is the start-up in the report: drawn first, and no test of the run's, whose calls it is not.</summary>
    [Theory]
    [InlineData("stack-start-up")]
    [InlineData("wire")]
    public void The_start_up_is_drawn_first_and_is_no_test_whatever_id_it_is_kept_under(string startUpId)
    {
        var (result, _) = IngestStartUp("Drawn", startUpId, fold: true);
        Assert.Equal([$"Stack start-up / Stack start-up / {startUpId} / not a test", "Ingested / Lists orders / t1 / a test", "Ingested / Every customer's orders list / t2 / a test", "Ingested / Traffic no test was given / outside-any-test / not a test"],
            result.Features.SelectMany(f => f.Scenarios.Select(s => $"{f.DisplayName} / {s.DisplayName} / {s.Id} / {(s.NotATest ? "not a test" : "a test")}")));
        Assert.All(result.Features.SelectMany(f => f.Scenarios), s => Assert.False(s.ResultDefaulted));
    }

    [Theory]
    [InlineData("stack-start-up")]
    [InlineData("wire")]
    public void With_a_fold_a_call_made_during_the_run_does_not_join_the_start_up(string startUpId)
    {
        IngestStartUp("Fold", startUpId, fold: true);
        using var document = System.Text.Json.JsonDocument.Parse(ReportFile.ReadAny(Path.Combine(_dir, "Fold", "TestRunReport.json")));
        var held = document.RootElement.GetProperty("features").EnumerateArray()
            .SelectMany(f => f.GetProperty("scenarios").EnumerateArray())
            .SelectMany(s => ReportFile.Items(s, "httpInteractions").Where(i => i.GetProperty("type").GetString() == "Request")
                .Select(i => $"{s.GetProperty("id").GetString()}: {i.GetProperty("uri").GetString()!.Split('?')[1]}"));
        // By name: the data file does not list the start-up first, as the page draws it.
        Assert.Equal(["outside-any-test: health", $"{startUpId}: warm-up"], held.Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// A seeder reads every customer back as the first tests begin, so its answer holds what one of them claims, or both. Under the
    /// tap's id the claims pass gave the answer to that test, or counted it as contested.
    /// </summary>
    [Theory]
    [InlineData("stack-start-up", "cust-2")]
    [InlineData("stack-start-up", "cust-1")]
    [InlineData("wire", "cust-2")]
    [InlineData("wire", "cust-1")]
    public void A_start_up_answered_during_tests_stays_whole_whatever_id_it_is_kept_under(string startUpId, string answer)
    {
        var (result, asked) = IngestStartUp("Answered", startUpId, calls: [StartUp[0], StartUp[1] with { Timestamp = T0.AddSeconds(0.5), Content = answer }]);
        Assert.Equal([$"{startUpId}: Request warm-up", $"{startUpId}: Response warm-up"], Replayed());
        Assert.Empty(asked);
        Assert.DoesNotContain(result.Diagnostics, d => d.Message.Contains("interaction record(s)", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("stack-start-up")]
    [InlineData("wire")]
    public void The_Setup_partition_ends_with_the_start_up_whatever_id_it_is_kept_under(string startUpId)
    {
        IngestStartUp("Partition", startUpId, separateSetup: true);
        Assert.Equal([$"{startUpId}: Request warm-up", $"{startUpId}: Response warm-up", $"{startUpId}: |", "wire: Request health", "wire: Response health"], Replayed());
    }

    /// <summary>A capturer that names the start-up's own scenario means it, which a tap's word for "unknown" does not.</summary>
    [Fact]
    public void A_call_of_the_run_that_names_the_start_up_joins_it_as_it_did()
    {
        var (_, asked) = IngestStartUp("Named", "stack-start-up", fold: true, calls: [.. StartUp, .. Call("late", "late-seed", 0.5, 0.51, testId: "stack-start-up")]);
        Assert.Empty(asked);
        Assert.Equal(["stack-start-up: Request warm-up", "stack-start-up: Response warm-up", "stack-start-up: Request late-seed", "stack-start-up: Response late-seed"], Replayed());
    }

    /// <summary>A query answer prints the first 160 characters of the first entry of each kind, so the figures come before anything else.</summary>
    [Fact]
    public void A_query_answer_keeps_the_figures()
    {
        Ingest("Queried", [.. StartUp, .. Contested], drop: true);
        var output = new StringWriter();
        Assert.Equal(0, QueryCommand.Run(["failures", Path.Combine(_dir, "Queried")], output, new StringWriter()));
        Assert.Contains("! 4 unattributed interaction record(s) dropped by DropUnattributed, 2 made during tests (2 claimed by more than one test).",
            output.ToString().Split('\n').Select(l => l.TrimEnd('\r')));
    }
}
