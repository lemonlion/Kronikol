using Kronikol.Ingestion;
using Kronikol.Reports;
using Kronikol.Tracking;

namespace Kronikol.Tests.Ingestion;

public class FeatureSynthesizerTests
{
    private static readonly DateTimeOffset T0 = new(2026, 8, 21, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Builds_features_scenarios_steps_and_results_from_test_records()
    {
        var records = new List<TestRunRecord>
        {
            new() { Event = "start", TestId = "t1", TestName = "overview › renders", Feature = "overview.spec.ts", Timestamp = T0 },
            new() { Event = "step", TestId = "t1", Text = "open the overview", Timestamp = T0.AddSeconds(1) },
            new() { Event = "step", TestId = "t1", Text = "assert the summary", Keyword = "Then", Timestamp = T0.AddSeconds(2), Status = "passed", DurationMs = 20 },
            new() { Event = "end", TestId = "t1", Status = "failed", DurationMs = 9000, Error = "expected 1 got 2", Timestamp = T0.AddSeconds(9) },
            new() { Event = "start", TestId = "t2", TestName = "ai › summary", Feature = "ai.spec.ts", Timestamp = T0.AddSeconds(10) },
            new() { Event = "end", TestId = "t2", Status = "passed", Timestamp = T0.AddSeconds(15) },
        };

        var result = FeatureSynthesizer.Build(records, logs: null);

        Assert.Equal(2, result.Features.Length);
        var overview = result.Features.Single(f => f.DisplayName == "overview.spec.ts");
        var s1 = Assert.Single(overview.Scenarios);
        Assert.Equal("t1", s1.Id);
        Assert.Equal("overview › renders", s1.DisplayName);
        Assert.Equal(ExecutionResult.Failed, s1.Result);
        Assert.Equal("expected 1 got 2", s1.ErrorMessage);
        Assert.Equal(TimeSpan.FromSeconds(9), s1.Duration);
        Assert.Equal(["open the overview", "assert the summary"], s1.Steps!.Select(s => s.Text).ToArray());
        Assert.Equal("Then", s1.Steps![1].Keyword);
        Assert.Equal(ExecutionResult.Passed, s1.Steps![1].Status);

        var ai = result.Features.Single(f => f.DisplayName == "ai.spec.ts").Scenarios.Single();
        Assert.Equal(ExecutionResult.Passed, ai.Result);
        Assert.Equal(TimeSpan.FromSeconds(5), ai.Duration); // end - start when durationMs absent

        Assert.Equal(T0.UtcDateTime, result.Start);
        Assert.Equal(T0.AddSeconds(15).UtcDateTime, result.End);
        Assert.Equal("overview › renders", result.TestNames["t1"]);
    }

    [Fact]
    public void Tests_seen_only_in_logs_become_scenarios_in_the_default_feature()
    {
        var logs = new[]
        {
            new RequestResponseLog("From log", "onlylog", HttpMethod.Get, null, new Uri("http://a/"), [], "A", "T", RequestResponseType.Request, Guid.NewGuid(), Guid.NewGuid(), false) { Timestamp = T0 },
        };

        var result = FeatureSynthesizer.Build(null, logs, defaultFeatureName: "Captured");

        var feature = Assert.Single(result.Features);
        Assert.Equal("Captured", feature.DisplayName);
        var scenario = Assert.Single(feature.Scenarios);
        Assert.Equal("onlylog", scenario.Id);
        Assert.Equal("From log", scenario.DisplayName);
        Assert.Equal(ExecutionResult.Passed, scenario.Result);
    }

    // review2/F9: with no tests file and no step bars, a test with no calls logs its boundary alone, and that is no scenario, least of all one named by its id.
    [Fact]
    public void A_test_seen_only_by_its_boundary_is_no_scenario()
    {
        var logs = new[]
        {
            new RequestResponseLog("onlymarker", "onlymarker", "", "", new Uri("http://override.com"), [], "", "", RequestResponseType.Request, Guid.NewGuid(), Guid.NewGuid(), false)
            {
                IsActionStart = true
            },
        };

        var result = FeatureSynthesizer.Build(null, logs, defaultFeatureName: "Captured");

        Assert.Empty(result.Features);
    }

    /// <summary>
    /// The store gives a marker its test's id for a name, and a test's first record is usually a step's bar, so a host that hands the
    /// store's log in had every scenario named by its id (#137). A name that only markers carry is still a name.
    /// </summary>
    [Theory]
    [InlineData(true, "From log")]
    [InlineData(false, "named-by-its-bar")]
    public void A_test_is_named_by_a_call_and_not_by_the_bar_drawn_before_it(bool calls, string name)
    {
        RequestResponseLog Record(string testName, string uri, string service) =>
            new(testName, "t1", HttpMethod.Get, null, new Uri(uri), [], service, "T", RequestResponseType.Request, Guid.NewGuid(), Guid.NewGuid(), false) { Timestamp = T0 };
        var bar = Record(calls ? "t1" : name, "http://override.com", "") with { Method = "", CallerName = "", IsOverrideStart = true, MarkerKind = DiagramMarkerKind.Step };

        var result = FeatureSynthesizer.Build(null, calls ? [bar, Record("From log", "http://a/", "A")] : [bar]);

        Assert.Equal(name, Assert.Single(Assert.Single(result.Features).Scenarios).DisplayName);
        Assert.Equal(name, result.TestNames["t1"]);
    }

    [Fact]
    public void Start_records_carry_examples_block_fields_onto_scenarios()
    {
        var records = new List<TestRunRecord>
        {
            new()
            {
                Event = "start", TestId = "t1", TestName = "Movement (OneWeek)", Feature = "Market share", Timestamp = T0,
                OutlineId = "Movement", ExampleValues = new Dictionary<string, string> { ["Period"] = "OneWeek" },
                ExamplesBlockName = "the merchant gained share", ExamplesBlockDescription = "movement is positive", ExamplesBlockIndex = 0
            },
            new() { Event = "end", TestId = "t1", Status = "passed", Timestamp = T0.AddSeconds(1) },
            new()
            {
                Event = "start", TestId = "t2", TestName = "Movement (FourWeeks)", Feature = "Market share", Timestamp = T0.AddSeconds(2),
                OutlineId = "Movement", ExampleValues = new Dictionary<string, string> { ["Period"] = "FourWeeks" },
                ExamplesBlockIndex = 1
            },
            new() { Event = "end", TestId = "t2", Status = "passed", Timestamp = T0.AddSeconds(3) },
            new() { Event = "start", TestId = "t3", TestName = "Plain", Feature = "Market share", Timestamp = T0.AddSeconds(4) },
            new() { Event = "end", TestId = "t3", Status = "passed", Timestamp = T0.AddSeconds(5) },
        };

        var result = FeatureSynthesizer.Build(records, logs: null);
        var scenarios = result.Features.Single().Scenarios;

        var first = scenarios.Single(s => s.Id == "t1");
        Assert.Equal("the merchant gained share", first.ExamplesBlockName);
        Assert.Equal("movement is positive", first.ExamplesBlockDescription);
        Assert.Equal(0, first.ExamplesBlockIndex);

        var second = scenarios.Single(s => s.Id == "t2");
        Assert.Null(second.ExamplesBlockName);
        Assert.Equal(1, second.ExamplesBlockIndex);

        var plain = scenarios.Single(s => s.Id == "t3");
        Assert.Null(plain.ExamplesBlockName);
        Assert.Null(plain.ExamplesBlockDescription);
        Assert.Null(plain.ExamplesBlockIndex);
    }

    [Fact]
    public void Examples_block_fields_parse_from_ndjson()
    {
        var record = TestRunRecord.FromJson(
            """{"event":"start","testId":"t1","outlineId":"O","exampleValues":{"Period":"OneWeek"},"examplesBlockName":"gained","examplesBlockDescription":"desc","examplesBlockIndex":2}""");

        Assert.Equal("gained", record.ExamplesBlockName);
        Assert.Equal("desc", record.ExamplesBlockDescription);
        Assert.Equal(2, record.ExamplesBlockIndex);
    }

    [Fact]
    public void Status_vocabulary_maps_playwright_and_junit_words()
    {
        Assert.Equal(ExecutionResult.Passed, FeatureSynthesizer.MapStatus("passed"));
        Assert.Equal(ExecutionResult.Failed, FeatureSynthesizer.MapStatus("timedOut"));
        Assert.Equal(ExecutionResult.Failed, FeatureSynthesizer.MapStatus("interrupted"));
        Assert.Equal(ExecutionResult.Skipped, FeatureSynthesizer.MapStatus("skipped"));
        Assert.Equal(ExecutionResult.Skipped, FeatureSynthesizer.MapStatus("pending"));
        Assert.Equal(ExecutionResult.Failed, FeatureSynthesizer.MapStatus("something-else"));
    }

    [Fact]
    public void A_started_but_never_ended_test_uses_the_unknown_result()
    {
        var records = new[] { new TestRunRecord { Event = "start", TestId = "t", TestName = "crashed", Timestamp = T0 } };
        var result = FeatureSynthesizer.Build(records, null, resultWhenUnknown: ExecutionResult.Failed);
        Assert.Equal(ExecutionResult.Failed, result.Features.Single().Scenarios.Single().Result);
    }

    [Fact]
    public void Test_run_records_round_trip_through_json()
    {
        var record = new TestRunRecord { Event = "end", TestId = "t", TestName = "n", Status = "passed", DurationMs = 12.5, Timestamp = T0 };
        var back = TestRunRecord.FromJson(record.ToJson());
        Assert.Equal(record, back);
        Assert.Contains("\"event\":\"end\"", record.ToJson());
    }
    /// <summary>
    /// <c>plans/INGEST_FIDELITY_PLAN.md</c> P3 and T7: one test id, a failed attempt then a passing one. The scenario was
    /// one passed scenario that kept the first attempt's error and both attempts' steps. It is the last attempt, as the
    /// Cucumber lane has always built a retried scenario: its verdict, error, duration and steps, <c>Attempt</c> set, and a
    /// <c>retry N</c> label for each earlier attempt.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_retried_test_is_its_last_attempt_with_a_retry_label_per_earlier_one(bool numbered)
    {
        var records = new List<TestRunRecord>
        {
            new() { Event = "start", TestId = "p3", TestName = "charges a card", Feature = "charge.test.ts", Tags = ["payments"], Attempt = numbered ? 1 : null, Timestamp = T0 },
            new() { Event = "step", TestId = "p3", Text = "attempt one", Timestamp = T0.AddMilliseconds(500) },
            new() { Event = "end", TestId = "p3", Status = "failed", Error = "expected SETTLED, received PENDING", DurationMs = 2000, Timestamp = T0.AddMilliseconds(2000) },
            new() { Event = "start", TestId = "p3", TestName = "charges a card", Feature = "charge.test.ts", Tags = ["payments"], Attempt = numbered ? 2 : null, Timestamp = T0.AddMilliseconds(3000) },
            new() { Event = "step", TestId = "p3", Text = "attempt two", Timestamp = T0.AddMilliseconds(3500) },
            new() { Event = "end", TestId = "p3", Status = "passed", DurationMs = 1500, Timestamp = T0.AddMilliseconds(5000) },
        };

        var result = FeatureSynthesizer.Build(records, logs: null);

        var scenario = Assert.Single(result.Features.SelectMany(f => f.Scenarios));
        Assert.Equal(ExecutionResult.Passed, scenario.Result);
        Assert.Null(scenario.ErrorMessage);
        Assert.Equal(2, scenario.Attempt);
        Assert.Equal(TimeSpan.FromMilliseconds(1500), scenario.Duration);
        Assert.Equal(["attempt two"], scenario.Steps!.Select(s => s.Text));
        // The tags are the winning start's, once; an earlier attempt makes no tag, the attempt carries it (Q6).
        Assert.Equal(["payments"], scenario.Tags);
        // The run began with the first attempt.
        Assert.Equal(T0.UtcDateTime, result.Start);
    }

    [Fact]
    public void An_attempt_number_on_a_record_places_it_in_that_attempt_whatever_its_timestamp()
    {
        // A worker that writes a failed attempt's verdict late, after the retry has started.
        var records = new List<TestRunRecord>
        {
            new() { Event = "start", TestId = "t", TestName = "late verdict", Attempt = 1, Timestamp = T0 },
            new() { Event = "start", TestId = "t", TestName = "late verdict", Attempt = 2, Timestamp = T0.AddSeconds(3) },
            new() { Event = "end", TestId = "t", Status = "failed", Error = "first attempt", Attempt = 1, Timestamp = T0.AddSeconds(4) },
            new() { Event = "end", TestId = "t", Status = "passed", Attempt = 2, Timestamp = T0.AddSeconds(5) },
        };

        var scenario = FeatureSynthesizer.Build(records, logs: null).Features.Single().Scenarios.Single();

        Assert.Equal(ExecutionResult.Passed, scenario.Result);
        Assert.Null(scenario.ErrorMessage);
        Assert.Equal(2, scenario.Attempt);
    }

    [Fact]
    public void A_test_that_ran_once_says_nothing_about_attempts_unless_its_start_does()
    {
        var records = new List<TestRunRecord>
        {
            new() { Event = "start", TestId = "once", TestName = "ran once", Timestamp = T0 },
            new() { Event = "end", TestId = "once", Status = "passed", Timestamp = T0.AddSeconds(1) },
            // A producer that reports only the attempt that counted: the number is kept, no tag is invented.
            new() { Event = "start", TestId = "third", TestName = "third time lucky", Attempt = 3, Timestamp = T0.AddSeconds(2) },
            new() { Event = "end", TestId = "third", Status = "passed", Timestamp = T0.AddSeconds(3) },
        };

        var scenarios = FeatureSynthesizer.Build(records, logs: null).Features.Single().Scenarios;

        Assert.Null(scenarios.Single(s => s.Id == "once").Attempt);
        var third = scenarios.Single(s => s.Id == "third");
        Assert.Equal(3, third.Attempt);
        Assert.Null(third.Tags);
    }

    [Fact]
    public void An_ingested_assertion_is_marked_and_a_step_without_a_keyword_is_not()
    {
        // #145: both are keyword-less, and only the assertion is one (SHOULDLY_ASSERTIONS_PLAN section 3.10).
        var records = new List<TestRunRecord>
        {
            new() { Event = "start", TestId = "mark", TestName = "charges a card", Timestamp = T0 },
            new() { Event = "step", TestId = "mark", Text = "a saved card", Status = "passed", Timestamp = T0.AddSeconds(1) },
            new() { Event = "assertion", TestId = "mark", Text = "the charge settled", Status = "passed", Timestamp = T0.AddSeconds(2) },
            new() { Event = "end", TestId = "mark", Status = "passed", Timestamp = T0.AddSeconds(3) },
        };

        var scenario = FeatureSynthesizer.Build(records, logs: null).Features.Single().Scenarios.Single();
        var steps = scenario.Steps!.SelectMany(s => new[] { s }.Concat(s.SubSteps ?? [])).ToArray();

        Assert.False(steps.Single(s => s.Text == "a saved card").IsAssertion);
        Assert.True(steps.Single(s => s.Text.EndsWith("the charge settled", StringComparison.Ordinal)).IsAssertion);
    }

    /// <summary>
    /// <c>plans/INGEST_FIDELITY_PLAN.md</c> T9 and T10: where a test is written and why a step failed. The model had every
    /// field (the digest's "written at" and failing step, CTRF's <c>filePath</c>, <c>kronikol query failures</c>); the
    /// tests records carried none of it, and a step's error reached only its comments.
    /// </summary>
    [Fact]
    public void Source_locations_and_a_failed_steps_message_reach_the_scenario_its_feature_and_its_steps()
    {
        var records = new List<TestRunRecord>
        {
            new() { Event = "start", TestId = "loc", TestName = "charges a card", Feature = "charge", SourceFile = @"src\charge\charge.test.ts", SourceLine = 12, Timestamp = T0 },
            new() { Event = "step", TestId = "loc", Text = "a saved card", SourceFile = "./src/charge/charge.test.ts", SourceLine = 14, Status = "passed", Timestamp = T0.AddSeconds(1) },
            new() { Event = "step", TestId = "loc", Text = "the card is charged", SourceFile = "src/charge/charge.test.ts", SourceLine = 18, Status = "failed", Error = "expected 201, received 502", StackTrace = "at charge.test.ts:18", Timestamp = T0.AddSeconds(2) },
            new() { Event = "assertion", TestId = "loc", Text = "the charge settled", SourceFile = "src/charge/charge.test.ts", SourceLine = 19, Status = "failed", Error = "expected SETTLED", Timestamp = T0.AddSeconds(3) },
            new() { Event = "end", TestId = "loc", Status = "failed", Error = "expected 201, received 502", Timestamp = T0.AddSeconds(4) },
            new() { Event = "start", TestId = "loc2", TestName = "refunds a card", Feature = "charge", SourceFile = "src/charge/refund.test.ts", SourceLine = 5, Timestamp = T0.AddSeconds(5) },
            new() { Event = "end", TestId = "loc2", Status = "passed", Timestamp = T0.AddSeconds(6) },
        };

        var feature = FeatureSynthesizer.Build(records, logs: null).Features.Single();

        var scenario = feature.Scenarios.Single(s => s.Id == "loc");
        Assert.Equal("src/charge/charge.test.ts", scenario.SourceFile);
        Assert.Equal(12, scenario.SourceLine);
        // The first path seen wins for the feature, as on the ReqNRoll lane.
        Assert.Equal("src/charge/charge.test.ts", feature.SourceFile);
        Assert.Equal("src/charge/refund.test.ts", feature.Scenarios.Single(s => s.Id == "loc2").SourceFile);

        // A step keeps the file name only, the step contract.
        var (given, when) = (scenario.Steps![0], scenario.Steps[1]);
        Assert.Equal(("charge.test.ts", 14), (given.SourceFile, given.SourceLine));
        Assert.Null(given.FailureMessage);
        Assert.Equal(("charge.test.ts", 18), (when.SourceFile, when.SourceLine));
        Assert.Equal("expected 201, received 502", when.FailureMessage);
        // The comments the HTML renders stay as they were.
        Assert.Equal(["expected 201, received 502", "at charge.test.ts:18"], when.Comments);

        var assertion = Assert.Single(when.SubSteps!);
        Assert.Equal(("charge.test.ts", 19), (assertion.SourceFile, assertion.SourceLine));
        Assert.Equal("expected SETTLED", assertion.FailureMessage);
    }

    [Fact]
    public void Unknown_events_never_create_a_phantom_scenario()
    {
        // A reporter's run-level event (`testrun`, testId `__run__`) used to become a scenario that
        // never ended — Failed by ResultWhenUnknown, and enough to blank Specifications.html.
        var t0 = DateTimeOffset.Parse("2026-08-22T10:00:00Z");
        var records = new[]
        {
            new TestRunRecord { Event = "start", TestId = "t1", TestName = "real", Timestamp = t0 },
            new TestRunRecord { Event = "end", TestId = "t1", Status = "passed", Timestamp = t0.AddSeconds(1) },
            new TestRunRecord { Event = "testrun", TestId = "__run__", Status = "passed", Timestamp = t0.AddSeconds(2) },
            new TestRunRecord { Event = "somethingelse", TestId = "ghost", Timestamp = t0.AddSeconds(3) },
        };

        var result = FeatureSynthesizer.Build(records, null, resultWhenUnknown: ExecutionResult.Failed);

        var scenario = Assert.Single(result.Features.SelectMany(f => f.Scenarios));
        Assert.Equal("t1", scenario.Id);
        Assert.Equal(ExecutionResult.Passed, scenario.Result);
        Assert.False(TestRunRecord.IsKnownEvent("testrun"));
        Assert.True(TestRunRecord.IsKnownEvent("Attachment"));
    }

    [Fact]
    public void A_terminal_colour_code_in_an_error_does_not_reach_the_report()
    {
        // Playwright's reporter API gives an error's message with the terminal's colour codes, and the wiki's recipe
        // writes it to the tests file as it is. The report, Failures.md and every query printed the codes, and they were
        // part of the cluster key. '^' stands for ESC here.
        var error = Esc("^[31mexpected 201^[39m, received ^[1m502^[22m");
        var stack = Esc("^[2mat charge.test.ts:18^[22m");
        var records = new List<TestRunRecord>
        {
            new() { Event = "start", TestId = "t", TestName = "charges a card", Feature = "charge", Timestamp = T0 },
            new() { Event = "step", TestId = "t", Text = "the card is charged", Status = "failed", Error = error, StackTrace = stack, Timestamp = T0.AddSeconds(1) },
            new() { Event = "end", TestId = "t", Status = "failed", Error = error, StackTrace = stack, Timestamp = T0.AddSeconds(2) },
        };

        var scenario = FeatureSynthesizer.Build(records, logs: null).Features.Single().Scenarios.Single();

        Assert.Equal("expected 201, received 502", scenario.ErrorMessage);
        Assert.Equal("at charge.test.ts:18", scenario.ErrorStackTrace);
        Assert.Equal("expected 201, received 502", scenario.Steps![0].FailureMessage);
    }

    [Theory]
    [InlineData("^[31mred^[0m", "red")]
    [InlineData("^[38;5;196mred^[39m", "red")]
    [InlineData("^[2K^[1Gline", "line")]
    [InlineData("^]8;;https://example.test^\\link^]8;;^\\", "link")]
    [InlineData("a [31m bracket with no escape", "a [31m bracket with no escape")]
    [InlineData("plain", "plain")]
    public void A_tests_file_lines_error_loses_its_terminal_control_codes_and_keeps_the_rest(string written, string read)
    {
        var line = System.Text.Json.JsonSerializer.Serialize(new Dictionary<string, string> { ["event"] = "end", ["testId"] = "t", ["error"] = Esc(written), ["stackTrace"] = Esc(written) });

        var record = TestRunRecord.FromJson(line);

        Assert.Equal(read, record.Error);
        Assert.Equal(read, record.StackTrace);
    }

    private static string Esc(string text) => text.Replace('^', (char)27);
}
