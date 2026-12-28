using System.Text.Json;
using Kronikol.Ingestion;
using Kronikol.Reports;
using Kronikol.Tracking;

namespace Kronikol.Tests.Ingestion;

/// <summary>
/// <c>plans/INGEST_FIDELITY_PLAN.md</c> S4 (T2 to T4): with <see cref="ReportConfigurationOptions.SeparateSetup"/> on, an
/// ingested test gets a Setup/Action boundary, from its steps first and else from
/// its calls' phases, unless the capture carries its own. <c>--phase-from-steps</c> promised the partition from 3.0.45
/// and only ever tagged the calls: the partition is drawn at a <c>Phase</c> marker, which ingest made only from a raw
/// <c>kind: marker</c> record.
/// </summary>
[Collection("DiagramsFetcher")]
public class IngestSetupBoundaryTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "kronikol-setup-boundary-" + Guid.NewGuid().ToString("N"));
    private static readonly DateTimeOffset T0 = new(2026, 9, 30, 10, 0, 0, TimeSpan.Zero);
    private const string Partition = "partition #F6F6F6 Setup";

    // The partition's statement, at the start of a line: from 5.8.0 the look above every sequence diagram styles the
    // partition, so the word alone is in every source.
    private const string PartitionStatement = "\npartition ";

    public IngestSetupBoundaryTests()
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

    [Fact]
    public void The_boundary_comes_from_the_steps_and_the_partition_holds_the_given_call_only()
    {
        // The P1 probe's input: a Given step with a call in it, then a When step with a call in it. A second test whose
        // first step is a When shows the boundary is per test and needs a Setup step before the Action one.
        const string charged = "charges-a-card";
        const string noSetup = "declines-a-card";
        var tests = new List<TestRunRecord>(GivenWhen(charged, "charges a card"));
        tests.AddRange(WhenThen(noSetup, "declines a card"));
        var calls = Calls(charged, ("GET", "/cards/1", "cards", 1500), ("POST", "/charges", "psp", 3500))
            .Concat(Calls(noSetup, ("GET", "/cards/2", "cards", 1500), ("POST", "/charges", "psp", 3500)))
            .ToArray();

        var separated = Ingest("steps-separated", calls, tests, separateSetup: true);

        var setup = PartitionOf(separated[charged]);
        Assert.Contains("GET: /cards/1", setup);
        Assert.Contains("Given a saved card", setup);
        Assert.DoesNotContain("/charges", setup);
        Assert.DoesNotContain("When the card is charged", setup);
        Assert.Equal(1, Count(separated[charged], PartitionStatement));
        Assert.Equal(0, Count(separated[noSetup], PartitionStatement));

        // Without SeparateSetup nothing is added, whether or not the phases were tagged: the diagrams are what they were.
        var plain = Ingest("steps-plain", calls, tests, separateSetup: false);
        var phased = Ingest("steps-phased", calls, tests, separateSetup: false, phaseFromSteps: true);
        Assert.Equal(0, Count(plain[charged], PartitionStatement));
        Assert.Equal(plain[charged], phased[charged]);
        Assert.Equal(plain[noSetup], phased[noSetup]);

        // --phase-from-steps beside it changes nothing in the drawing: the steps place the boundary either way.
        var both = Ingest("steps-both", calls, tests, separateSetup: true, phaseFromSteps: true);
        Assert.Equal(separated[charged], both[charged]);
    }

    [Fact]
    public void Without_steps_the_boundary_comes_from_the_calls_phases()
    {
        // No steps: a capturer that phased its own calls, Setup then Action. The first two calls are identical, so without
        // SeparateSetup they collapse into one loop, which a boundary between them would stop: the proof that nothing is
        // added when the option is off.
        const string id = "phased-by-the-capturer";
        TestRunRecord[] tests =
        [
            new() { Event = "start", TestId = id, TestName = "charges a saved card", Feature = "charge.test.ts", Timestamp = T0 },
            new() { Event = "end", TestId = id, Status = "passed", DurationMs = 6000, Timestamp = T0.AddMilliseconds(6000) },
        ];
        InteractionRecord[] phasedCalls =
        [
            .. Call(id, "GET", "/cards/1", "cards", 1000, "Setup"),
            .. Call(id, "GET", "/cards/1", "cards", 2000, "Action"),
            .. Call(id, "POST", "/charges", "psp", 3000, "Action"),
        ];
        var unphasedCalls = phasedCalls.Select(r => r with { Phase = null }).ToArray();

        var separated = Ingest("phases-separated", phasedCalls, tests, separateSetup: true)[id];
        var setup = PartitionOf(separated);
        Assert.Equal(1, Count(setup, "GET: /cards/1"));
        Assert.DoesNotContain("/charges", setup);
        Assert.Equal(2, Count(separated, "GET: /cards/1"));
        Assert.DoesNotContain("loop ×", separated);

        var plain = Ingest("phases-plain", phasedCalls, tests, separateSetup: false)[id];
        Assert.Contains("loop ×2", plain);
        Assert.Equal(0, Count(plain, PartitionStatement));
        Assert.Equal(Ingest("unphased-plain", unphasedCalls, tests, separateSetup: false)[id], plain);

        // Unphased calls say nothing, so nothing is drawn even with the option on.
        Assert.Equal(0, Count(Ingest("unphased-separated", unphasedCalls, tests, separateSetup: true)[id], PartitionStatement));
    }

    /// <summary>
    /// The paths the Setup partition holds in a test of these steps and calls, or null where it has none. A step lasts a second and starts on it, the first
    /// at one second, with <paramref name="stepsAt"/> ms added to each, or with <c>@ms</c> starts there and has no duration. A <c>*</c> marks a
    /// Background's. A call is <c>path@ms</c>, its time left out for one with no timestamp, and the phase its capturer wrote after a colon.
    /// </summary>
    private string? SetupHolds(string steps, string calls, bool phaseFromSteps, double stepsAt = 0)
    {
        const string id = "a-shape";
        var tests = new List<TestRunRecord> { new() { Event = "start", TestId = id, TestName = "a shape", Feature = "shapes.test.ts", Timestamp = T0 } };
        foreach (var (word, at, i) in steps.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select((step, i) => (step.Split('@')[0], step.Split('@').ElementAtOrDefault(1), i)))
            tests.Add(new()
            {
                Event = "step", TestId = id, Text = $"step {i}", Keyword = word.TrimStart('*'), Status = "passed", DurationMs = at is null ? 1000 : null,
                Background = word[0] == '*' ? true : null, Timestamp = T0.AddMilliseconds(at is null ? 1000 * (i + 1) + stepsAt : Ms(at)),
            });
        tests.Add(new() { Event = "end", TestId = id, Status = "passed", DurationMs = 9000, Timestamp = T0.AddMilliseconds(9000) });

        var records = calls.Split(' ').SelectMany(call =>
        {
            var (path, rest) = (call[..call.IndexOf('@')], call[(call.IndexOf('@') + 1)..].Split(':'));
            var made = Call(id, "GET", "/" + path, "api", rest[0].Length == 0 ? 0 : Ms(rest[0]), rest.ElementAtOrDefault(1));
            return rest[0].Length == 0 ? made.Select(r => r with { Timestamp = null }) : made;
        });

        using var store = RequestResponseLogger.IsolateForTests();
        var diagram = Ingest(Guid.NewGuid().ToString("N"), records, tests, separateSetup: true, phaseFromSteps)[id];
        Assert.InRange(RequestResponseLogger.RequestAndResponseLogs.Count(l => l.IsActionStart), 0, 1);
        if (Count(diagram, PartitionStatement) == 0)
            return null;
        var setup = PartitionOf(diagram);
        return string.Join(' ', System.Text.RegularExpressions.Regex.Matches(setup, "GET: /([^\\s\\\\]+)").Select(m => m.Groups[1].Value));

        static double Ms(string text) => double.Parse(text, System.Globalization.CultureInfo.InvariantCulture);
    }

    // #196 (plans/SETUP_BOUNDARY_PLAN.md 4.4): the boundary went to the first Action step after a Setup one with no thought of an Action step before that, so
    // the partition held the first act, and the page's Setup filter took it off the page. None is drawn once an act has run, whether the steps say so or the
    // calls' own phases, which --phase-from-steps would else have bring the same partition back.
    [Theory]
    [InlineData("When Then Given When", "hook@300 act@1200 given@3200 act2@4200")]
    [InlineData("When Then Given When", "act@1200 given@3200 act2@4200")]
    [InlineData("When Then Given When", "given@3200 act2@4200")]
    [InlineData("When Given When Given When", "given@2200 act2@3200 given2@4200 act3@5200")]
    [InlineData("Then Given When", "check@1200 given@2200 act@3200")]
    [InlineData("When@1000 Then@2000 Given@3000 When@3000", "given@3000:Setup act2@3000:Action")]
    [InlineData("", "act@1200:Action given@3200:Setup act2@4200:Action")]
    public void Once_an_act_has_run_no_partition_is_drawn(string steps, string calls)
    {
        Assert.Null(SetupHolds(steps, calls, phaseFromSteps: false));
        Assert.Null(SetupHolds(steps, calls, phaseFromSteps: true));
    }

    // The Given began at 3000.4 ms, and a capture in whole milliseconds writes the call it made then as 3000 (#240, F35). It is that Given's, so no call says
    // that what came before the act was setup, one with no time least of all.
    [Theory]
    [InlineData("given@3000:Setup act2@4200:Action", false)]
    [InlineData("given@3000:Setup act2@4200:Action", true)]
    [InlineData("act@ given@3000:Setup act2@4200:Action", false)]
    [InlineData("act@ given@3000:Setup act2@4200:Action", true)]
    public void A_late_Givens_call_written_a_moment_before_it_is_no_setup(string calls, bool phaseFromSteps) =>
        Assert.Null(SetupHolds("When Then Given When", calls, phaseFromSteps, stepsAt: 0.4));

    // With a Given first the partition ends at the first act, and not at a later one.
    [Theory]
    [InlineData("Given When Then", "given@1200 act@2200 check@3200")]
    [InlineData("Given Then", "given@1200 check@2200")]
    [InlineData("Given When Given When", "given@1200 act@2200 given2@3200 act2@4200")]
    public void After_a_Given_the_partition_ends_at_the_first_When_or_Then(string steps, string calls)
    {
        Assert.Equal("given", SetupHolds(steps, calls, phaseFromSteps: false));
        Assert.Equal("given", SetupHolds(steps, calls, phaseFromSteps: true));
    }

    // Where the capturer phased its calls, they say which came before the first act: a hook's are drawn apart, with a later Given or without one.
    [Theory]
    [InlineData("When Then", "hook@300:Setup act@1200:Action", "hook")]
    [InlineData("When Then", "seed@1200:Setup act@1500:Action", "seed")]
    [InlineData("When Then Given When", "hook@300:Setup act@1200:Action given@3200:Setup act2@4200:Action", "hook")]
    [InlineData("When Then", "hook@300:Setup seed@600 act@1200:Action", "hook seed")]
    [InlineData("When Then", "hook@300:Setup act@1200 check@2200:Action", "hook")]
    [InlineData("When Then Given When", "hook@300:Setup act@1200 check@2200:Action given@3200:Setup act2@4200:Action", "hook")]
    [InlineData("When", "hook@300:Setup late@2500 check@3000:Action", "hook")]
    [InlineData("When Then Given When", "hook@300:Setup act2@4200:Action", "hook")]
    [InlineData("When Then Given When", "hook@300:Setup given@3200:Setup act2@4200:Action", "hook")]
    [InlineData("When Then Given When", "hook@300:Setup", "hook")]
    public void The_calls_phases_draw_the_partition_round_what_came_before_the_first_act(string steps, string calls, string holds)
    {
        Assert.Equal(holds, SetupHolds(steps, calls, phaseFromSteps: false));
        Assert.Equal(holds, SetupHolds(steps, calls, phaseFromSteps: true));
    }

    // One of two capturers phases no calls, so the steps say that an act came before the first call phased Action. This one began at 1000.4 ms, and its call is
    // written as 1000 (#240, F35).
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void An_unphased_act_written_a_moment_before_its_step_ends_the_partition(bool phaseFromSteps) =>
        Assert.Equal("hook", SetupHolds("When Then", "hook@300:Setup act@1000 check@2200:Action", phaseFromSteps, stepsAt: 0.4));

    // Two programs write the calls and the steps, each on its own clock, so a call before the first When is not drawn as a hook's: it can be the When's own,
    // stamped early or not at all. A Background a tests file marks opens no phase window, so with no Given of the scenario's own it draws none either.
    [Theory]
    [InlineData("When Then", "hook@300 act@1200", null)]
    [InlineData("When Then", "act@ check@", null)]
    [InlineData("Then", "hook@300 act@1200", null)]
    [InlineData("*Given When Then", "background@1200 act@2200", null)]
    [InlineData("*Given *When When", "background@1200 login@2200 act@3200", null)]
    [InlineData("*Given *When Then", "background@1200 act@2200 check@3200", null)]
    [InlineData("*When Given When", "login@1200 given@2200 act@3200", "login given")]
    [InlineData("*Given *When Given When", "background@1200 login@2200 given@3200 act@4200", "background login given")]
    public void With_no_Given_of_the_scenarios_own_the_steps_draw_none_and_with_one_all_before_the_When_is_setup(string steps, string calls, string? holds)
    {
        Assert.Equal(holds, SetupHolds(steps, calls, phaseFromSteps: false));
        Assert.Equal(holds, SetupHolds(steps, calls, phaseFromSteps: true));
    }

    // The act's call stamped 0.4 ms before its step, with no Given, and with a Background that made no call.
    [Theory]
    [InlineData("When Then", "act@1000 check@2200")]
    [InlineData("*Given When Then", "act@2000 check@3200")]
    public void An_act_stamped_a_moment_before_its_step_is_not_drawn_as_setup(string steps, string calls)
    {
        Assert.Null(SetupHolds(steps, calls, phaseFromSteps: false, stepsAt: 0.4));
        Assert.Null(SetupHolds(steps, calls, phaseFromSteps: true, stepsAt: 0.4));
    }

    [Fact]
    public void A_first_step_that_is_a_when_draws_no_boundary()
    {
        // In-process a framework's first When draws one, as the framework says each step as it starts (#196). Here only the clocks say what came
        // before it, so a boundary needs a Setup step. --phase-from-steps tags both calls Action, so the phases say nothing either.
        const string id = "starts-with-a-when";
        var calls = Calls(id, ("GET", "/cards/1", "cards", 1500), ("POST", "/charges", "psp", 3500));

        foreach (var phaseFromSteps in new[] { false, true })
        {
            var diagram = Ingest($"when-first-{phaseFromSteps}", calls, WhenThen(id, "declines a card"), separateSetup: true, phaseFromSteps)[id];
            Assert.Equal(0, Count(diagram, PartitionStatement));
        }
    }

    [Fact]
    public void A_captured_phase_marker_is_the_only_boundary_drawn()
    {
        // The capture's own boundary sits after the When step's first call, where the steps would have put it before
        // that call. The drawing uses the first marker, so a second one added from the steps would move the partition's
        // end up and leave GET /risk/1 out of it.
        const string id = "capture-wins";
        TestRunRecord[] tests =
        [
            new() { Event = "start", TestId = id, TestName = "charges after a risk check", Feature = "charge.test.ts", Timestamp = T0 },
            new() { Event = "step", TestId = id, Text = "a saved card", Keyword = "Given", Status = "passed", DurationMs = 1000, Timestamp = T0.AddMilliseconds(1000) },
            new() { Event = "step", TestId = id, Text = "the card is charged", Keyword = "When", Status = "passed", DurationMs = 3000, Timestamp = T0.AddMilliseconds(2000) },
            new() { Event = "end", TestId = id, Status = "passed", DurationMs = 6000, Timestamp = T0.AddMilliseconds(6000) },
        ];
        var boundary = new InteractionRecord
        {
            Kind = "marker", MarkerKind = "Phase", Type = "Request", Uri = "http://override.com/", ServiceName = "", CallerName = "",
            TestId = id, Timestamp = T0.AddMilliseconds(3000),
        };
        InteractionRecord[] records =
        [
            .. Call(id, "GET", "/cards/1", "cards", 1500),
            .. Call(id, "GET", "/risk/1", "risk", 2500),
            boundary,
            .. Call(id, "POST", "/charges", "psp", 4000),
        ];

        var diagram = Ingest("capture-wins", records, tests, separateSetup: true)[id];

        Assert.Equal(1, Count(diagram, PartitionStatement));
        var setup = PartitionOf(diagram);
        Assert.Contains("GET: /cards/1", setup);
        Assert.Contains("GET: /risk/1", setup);
        Assert.DoesNotContain("/charges", setup);
    }

    [Fact]
    public void A_call_at_the_first_instant_of_the_action_step_is_drawn_under_its_bar_after_the_boundary()
    {
        // #240 (6.3 item 5): a bar sorts before every other record of its instant, as in-process the bar is logged first and
        // the boundary after it (StepCollector.OpenStep). Until then the call made in the millisecond its step began was drawn
        // above the step's bar and read the step before (F7).
        const string id = "charges-at-once";
        var calls = Calls(id, ("GET", "/cards/1", "cards", 1500), ("POST", "/charges", "psp", 3000));

        using var store = RequestResponseLogger.IsolateForTests();
        var diagram = Ingest("first-instant", calls, GivenWhen(id, "charges a card at once"), separateSetup: true)[id];

        var setup = PartitionOf(diagram);
        Assert.Contains("GET: /cards/1", setup);
        Assert.DoesNotContain("/charges", setup);
        var lines = diagram.Split('\n').Select(l => l.TrimEnd('\r')).ToArray();
        var bar = Array.FindIndex(lines, l => l.Contains("<<stepDelimiter>>") && l.Contains("When the card is charged"));
        var charge = Array.FindIndex(lines, l => l.Contains("POST: /charges"));
        Assert.True(bar >= 0 && charge > bar, "the call is drawn above its step's bar:\n" + diagram);

        // In the replayed log: the bar, then the boundary, then the call, all at the step's first instant.
        var at = RequestResponseLogger.RequestAndResponseLogs.Where(l => l.TestId == id && l.Timestamp == T0.AddMilliseconds(3000)).ToArray();
        var barAt = Array.FindIndex(at, l => l.IsDiagramMarker && l.MarkerKind == DiagramMarkerKind.Step);
        var boundaryAt = Array.FindIndex(at, l => l.IsDiagramMarker && l.MarkerKind == DiagramMarkerKind.Phase);
        var callAt = Array.FindIndex(at, l => !l.IsDiagramMarker);
        Assert.True(barAt >= 0 && boundaryAt > barAt && callAt > boundaryAt, $"bar {barAt}, boundary {boundaryAt}, call {callAt}");
    }

    [Fact]
    public void A_call_the_capture_wrote_just_before_the_action_step_is_drawn_outside_setup()
    {
        // #240 (F35): the step began at 3000.4 ms and its call was made at 3000.6, which a capture in whole milliseconds writes as
        // 3000. The call is the step's, so it is drawn under the step's bar and after the boundary, and with no call before it there is
        // no Setup.
        TestRunRecord[] Tests(string id) =>
        [
            new() { Event = "start", TestId = id, TestName = "charges a card " + id, Feature = "charge.test.ts", Timestamp = T0 },
            new() { Event = "step", TestId = id, Keyword = "Given", Text = "a saved card", Status = "passed", DurationMs = 2000, Timestamp = T0.AddMilliseconds(1000) },
            new() { Event = "step", TestId = id, Keyword = "When", Text = "the card is charged", Status = "passed", DurationMs = 1000, Timestamp = T0.AddMilliseconds(3000.4) },
            new() { Event = "end", TestId = id, Status = "passed", DurationMs = 5000, Timestamp = T0.AddMilliseconds(5000) },
        ];
        const string alone = "one-call";
        const string both = "two-calls";

        var diagrams = Ingest("whole-ms-boundary", [.. Calls(alone, ("POST", "/charges", "psp", 3000)), .. Calls(both, ("GET", "/cards/1", "cards", 1500), ("POST", "/charges", "psp", 3000))],
            [.. Tests(alone), .. Tests(both)], separateSetup: true);

        Assert.Equal(0, Count(diagrams[alone], PartitionStatement));
        var setup = PartitionOf(diagrams[both]);
        Assert.Contains("GET: /cards/1", setup);
        Assert.DoesNotContain("/charges", setup);
        Assert.All(diagrams.Values, diagram => Assert.True(
            diagram.IndexOf("POST: /charges", StringComparison.Ordinal) > diagram.IndexOf("When the card is charged", StringComparison.Ordinal), diagram));
    }

    [Fact]
    public void A_boundary_from_the_calls_phases_keeps_its_place_after_a_setup_call_of_its_instant()
    {
        // The boundary goes just before the first Action request, and a Setup call of the same instant before it stays in the
        // partition: the bar's rank is the bar's alone (#240), where a rank for the boundary moved it ahead of that call.
        const string id = "phased-at-one-instant";
        TestRunRecord[] tests =
        [
            new() { Event = "start", TestId = id, TestName = "charges a card in one instant", Feature = "charge.test.ts", Timestamp = T0 },
            new() { Event = "step", TestId = id, Text = "the card is charged", Status = "passed", DurationMs = 4000, Timestamp = T0.AddMilliseconds(500) },
            new() { Event = "end", TestId = id, Status = "passed", DurationMs = 6000, Timestamp = T0.AddMilliseconds(6000) },
        ];
        InteractionRecord[] calls =
        [
            .. Call(id, "GET", "/cards/1", "cards", 1000, "Setup"),
            .. Call(id, "POST", "/charges", "psp", 1000, "Action"),
        ];

        var diagram = Ingest("phases-one-instant", calls, tests, separateSetup: true)[id];

        var setup = PartitionOf(diagram);
        Assert.Contains("GET: /cards/1", setup);
        Assert.DoesNotContain("/charges", setup);
    }

    private static TestRunRecord[] GivenWhen(string id, string name) =>
    [
        new() { Event = "start", TestId = id, TestName = name, Feature = "charge.test.ts", Timestamp = T0 },
        new() { Event = "step", TestId = id, Text = "a saved card", Keyword = "Given", Status = "passed", DurationMs = 2000, Timestamp = T0.AddMilliseconds(1000) },
        new() { Event = "step", TestId = id, Text = "the card is charged", Keyword = "When", Status = "passed", DurationMs = 2000, Timestamp = T0.AddMilliseconds(3000) },
        new() { Event = "end", TestId = id, Status = "passed", DurationMs = 6000, Timestamp = T0.AddMilliseconds(6000) },
    ];

    private static TestRunRecord[] WhenThen(string id, string name) =>
    [
        new() { Event = "start", TestId = id, TestName = name, Feature = "charge.test.ts", Timestamp = T0 },
        new() { Event = "step", TestId = id, Text = "the card is charged", Keyword = "When", Status = "passed", DurationMs = 2000, Timestamp = T0.AddMilliseconds(1000) },
        new() { Event = "step", TestId = id, Text = "the charge is declined", Keyword = "Then", Status = "passed", DurationMs = 2000, Timestamp = T0.AddMilliseconds(3000) },
        new() { Event = "end", TestId = id, Status = "passed", DurationMs = 6000, Timestamp = T0.AddMilliseconds(6000) },
    ];

    private static InteractionRecord[] Call(string testId, string method, string path, string service, double startMs, string? phase = null)
    {
        var (request, response) = InteractionRecord.Pair(testId, null, method, "http://localhost:5000" + path, service, "superpay-graphql",
            requestContent: "{}", responseContent: """{"ok":true}""", statusCode: "200",
            requestTimestamp: T0.AddMilliseconds(startMs), responseTimestamp: T0.AddMilliseconds(startMs + 100),
            requestResponseId: $"{testId}-{path}-{startMs}", phase: phase);
        return [request, response];
    }

    private static InteractionRecord[] Calls(string testId, params (string Method, string Path, string Service, double StartMs)[] calls) =>
        calls.SelectMany(c => Call(testId, c.Method, c.Path, c.Service, c.StartMs)).ToArray();

    /// <summary>Ingests and returns each scenario's diagram source by test id.</summary>
    private Dictionary<string, string> Ingest(string name, IEnumerable<InteractionRecord> records, IEnumerable<TestRunRecord> tests,
        bool separateSetup, bool phaseFromSteps = false)
    {
        var capture = Path.Combine(_dir, name + ".ndjson");
        File.WriteAllLines(capture, records.Select(r => r.ToJson()));
        var options = IngestPipeline.DefaultOptions();
        options.ReportsFolderPath = Path.Combine(_dir, name);
        // Only the data file is read, and each case here ingests twice.
        options.GenerateSpecificationsReport = options.GenerateTestRunReport = options.GenerateSpecificationsData = options.GenerateLabsReport = false;
        options.GenerateComponentDiagram = options.GenerateFailuresDigest = options.GenerateServiceCard = options.GenerateHistoryFragment = false;
        options.WriteAgentInstructions = options.WriteQueryScript = options.WriteRunSummaryToConsole = false;
        options.SeparateSetup = separateSetup;

        var result = IngestPipeline.Run(new IngestRequest
        {
            InteractionFiles = [capture],
            TestRecords = tests.ToArray(),
            Options = options,
            PhaseFromSteps = phaseFromSteps,
        });

        Assert.True(result.Generated);
        using var json = JsonDocument.Parse(ReportFile.ReadAny(Path.Combine(options.ReportsFolderPath, "TestRunReport.json")));
        return json.RootElement.GetProperty("features").EnumerateArray()
            .SelectMany(f => f.GetProperty("scenarios").EnumerateArray())
            .ToDictionary(s => s.GetProperty("id").GetString()!, s => ReportPayloadText.Of(s.GetProperty("diagrams")[0])!);
    }

    /// <summary>The lines inside the diagram's Setup partition, which closes at the first bare <c>end</c>.</summary>
    internal static string PartitionOf(string diagram)
    {
        var lines = diagram.Split('\n').Select(l => l.TrimEnd('\r')).ToArray();
        var open = Array.FindIndex(lines, l => l.StartsWith(Partition, StringComparison.Ordinal));
        Assert.True(open >= 0, "No Setup partition in:\n" + diagram);
        var close = Array.FindIndex(lines, open + 1, l => l.Trim() == "end");
        Assert.True(close > open, "The Setup partition never closes in:\n" + diagram);
        return string.Join('\n', lines[(open + 1)..close]);
    }

    internal static int Count(string text, string needle)
    {
        int n = 0, i = 0;
        while ((i = text.IndexOf(needle, i, StringComparison.Ordinal)) >= 0) { n++; i += needle.Length; }
        return n;
    }
}
