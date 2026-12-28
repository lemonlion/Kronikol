// Random tests for plans/SETUP_BOUNDARY_PLAN.md: each world is a line of steps, calls and explicit marks, drawn from a seed, so the same worlds run on
// any library. Prints one JSON line per world: what ran, and what the diagram made of it. compare.py reads two of these files.
// usage: Kronikol.Tests <adapter|fetcher|ingest|drawing> <worlds> <seed>
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Kronikol;
using Kronikol.Ingestion;
using Kronikol.PlantUml;
using Kronikol.Tracking;

var (lane, count, seed) = (args[0], int.Parse(args[1]), int.Parse(args[2]));
static void Print(int n, World world) => Console.WriteLine(JsonSerializer.Serialize(new { n, world.Story, world.Order, world.Boxes, world.Arrows, world.Rest }));
Random At(int n) => new(seed * 1_000_003 + n);
if (lane == "ingest")
{
    foreach (var (n, world) in Ingests([.. Enumerable.Range(0, count).Select(n => (n, At(n)))]).OrderBy(x => x.N))
        Print(n, world);
    return;
}

for (var n = 0; n < count; n++)
{
    // A log of its own, so that reading one world does not read all of them.
    using var store = RequestResponseLogger.IsolateForTests();
    TestPhaseContext.Reset();
    Print(n, lane switch
    {
        "adapter" => Adapter(At(n)),
        "fetcher" => await Fetcher(At(n)),
        _ => Drawing(At(n)),
    });
}

static T Pick<T>(Random random, params T[] from) => from[random.Next(from.Length)];

static MessageTracker Tracker(string id) => new(new MessageTrackerOptions { CallerName = "Test", ServiceName = "Bus", CurrentTestInfoFetcher = () => (id, id) });

static void Send(MessageTracker tracker, int call) => tracker.TrackSendEvent("bus", $"c{call}", new Uri($"bus://world/c{call}"));

// What was logged, in order: each call with its phase, each bar, and each marker.
static World Read(string id, List<string> story, int parts = 0)
{
    var logs = RequestResponseLogger.RequestAndResponseLogs.Where(l => l.TestId == id).ToList();
    var order = logs.Where(l => l.IsActionStart || l.IsOverrideStart || (l.Type == RequestResponseType.Request && !l.IsDiagramMarker))
        .Select(l => l.IsActionStart ? l.PlantUml is null ? "|" : "|again" : l.IsOverrideStart ? "bar" : $"{l.Uri.AbsolutePath.Trim('/')}:{l.Phase}").ToList();
    var drawn = PlantUmlCreator.GetPlantUmlImageTagsPerTestId(logs, separateSetup: true, maxEncodedDiagramLength: parts > 0 ? parts : 60_000)
        .SelectMany(t => t.PlantUmls).Select(p => p.PlainText.Replace("\r", "")).ToList();
    return Drawn(story, order, drawn);
}

// A request as its path's name, an answer as "<".
static IEnumerable<string> Arrows(List<string> lines) => lines
    .Select(l => Regex.Match(l, @"^\w+ -(?:\[[^\]]*\])?(-?)> \w+: ?(?:.*?: /([a-z]+\d+)\b)?")).Where(m => m.Success).Select(m => m.Groups[1].Length > 0 ? "<" : m.Groups[2].Value);

static World Drawn(List<string> story, List<string> order, List<string> drawn)
{
    var (boxes, arrows, rest) = (new List<string[]?>(), new List<string>(), new List<string>());
    foreach (var source in drawn)
    {
        var lines = source.Split('\n').ToList();
        arrows.AddRange(Arrows(lines));
        var open = lines.FindIndex(l => Regex.IsMatch(l, @"^partition\b.*\bSetup\s*$"));
        if (open < 0)
            boxes.Add(null);
        else
        {
            var close = lines.FindIndex(open, l => l.Trim() == "end");
            boxes.Add([.. Arrows(lines[open..close]), .. lines[open..close].Where(l => l.Contains("<<stepDelimiter>>")).Select(_ => "bar")]);
            lines.RemoveAt(close);
            lines.RemoveAt(open);
        }

        // Everything but the partition's own two lines, which no change to the boundary may touch. A trace id in a call's headers is new on every run.
        rest.Add(Regex.Replace(string.Join('\n', lines), "[0-9a-f]{16,}|[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12}", "id"));
    }

    return new World(story, order, boxes, arrows, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(string.Join('\0', rest))))[..16]);
}

// A hook's calls, step attributes and explicit marks, then a framework's steps with the same inside, between and after them.
static World Adapter(Random random)
{
    var id = Guid.NewGuid().ToString();
    var (tracker, story, calls) = (Tracker(id), new List<string>(), 0);

    void Call() { story.Add($"c{++calls}"); Send(tracker, calls); }

    void Woven(int depth)
    {
        var word = Pick(random, "Given", "When", "Then", "But", null);
        story.Add($"<{word ?? "-"}");
        StepCollector.StartStep(id, word, "woven", null, null);
        Items(random.Next(3), depth + 1, marks: false);
        StepCollector.CompleteStep(id, passed: true);
        story.Add(">");
    }

    void Frame(int depth)
    {
        // As the adapters hand their words over: LightBDD's in upper case, a But as the And it continues, and a step with no word.
        var word = Pick(random, "Given", "Given", "When", "When", "Then", "And", "But", "WHEN", "GIVEN", "THEN", null);
        story.Add($"[{word ?? "-"}");
        var frame = StepCollector.StartFrame(id, word, "a step", phaseKeyword: string.Equals(word, "But", StringComparison.OrdinalIgnoreCase) ? "And" : word);
        Items(random.Next(3), depth + 1, marks: true);
        StepCollector.CompleteFrame(id, frame, passed: random.Next(12) != 0);
        story.Add("]");
    }

    void Items(int some, int depth, bool marks)
    {
        for (var i = 0; i < some; i++)
            switch (random.Next(12))
            {
                case 0 when depth < 3: Woven(depth); break;
                case 1 when depth is > 0 and < 3 && marks: Frame(depth); break;
                case 2 when marks && random.Next(3) == 0: story.Add("!action"); DefaultTrackingDiagramOverride.StartAction(id); break;
                case 3 when marks && random.Next(3) == 0: story.Add("!setup"); DefaultTrackingDiagramOverride.StartSetup(id); break;
                default: Call(); break;
            }
    }

    Items(random.Next(3), 0, marks: true);
    story.Add("/");
    for (var steps = 1 + random.Next(5); steps > 0; steps--)
    {
        Frame(0);
        if (random.Next(4) == 0)
            Call();
    }

    return Read(id, story);
}

// Calls over two clients and none, with the word a suite's own fetcher answers at each.
static async Task<World> Fetcher(Random random)
{
    var id = Guid.NewGuid().ToString();
    var (tracker, story, word) = (Tracker(id), new List<string>(), "");
    HttpClient Client() => new(new TestTrackingMessageHandler(new TestTrackingMessageHandlerOptions
    {
        CallerName = "Test", FixedNameForReceivingService = "Svc", CurrentTestInfoFetcher = () => (id, id), CurrentStepTypeFetcher = () => word.Length == 0 ? null : word,
    }) { InnerHandler = new Answers() });
    using HttpClient one = Client(), two = Client();
    for (int n = 1, count = 2 + random.Next(6); n <= count; n++)
    {
        if (random.Next(14) == 0)
        {
            story.Add("!action");
            DefaultTrackingDiagramOverride.StartAction(id);
        }

        var attribute = random.Next(8) == 0 ? Pick(random, "Given", "When", "Then") : null;
        if (attribute is not null)
        {
            story.Add($"<{attribute}");
            StepCollector.StartStep(id, attribute, "woven", null, null);
        }

        word = Pick(random, "GIVEN", "GIVEN", "WHEN", "WHEN", "THEN", "AND", "BUT", "CUSTOM", "");
        var over = Pick(random, "one", "one", "two", "none");
        story.Add($"{over}:{(word.Length == 0 ? "-" : word)}=c{n}");
        if (over == "none")
            Send(tracker, n);
        else
            await (over == "one" ? one : two).GetAsync($"http://svc.test/c{n}");
        if (attribute is not null)
        {
            story.Add(">");
            StepCollector.CompleteStep(id, passed: true);
        }
    }

    return Read(id, story);
}

// Every world is a test of one tests file and one capture, ingested once without --phase-from-steps and once with it, and with nothing else of a report made.
static List<(int N, World World)> Ingests(List<(int N, Random Random)> worlds)
{
    var (made, read) = (worlds.Select(w => (w.N, Shape: Ingest(w.N, w.Random))).ToList(), new List<(int, World)>());
    foreach (var run in made.GroupBy(w => w.Shape.PhaseFromSteps))
    {
        var dir = Directory.CreateTempSubdirectory("k196-").FullName;
        try
        {
            var capture = Path.Combine(dir, "calls.ndjson");
            File.WriteAllLines(capture, run.SelectMany(w => w.Shape.Calls).Select(r => r.ToJson()));
            using var store = RequestResponseLogger.IsolateForTests();
            var options = IngestPipeline.DefaultOptions();
            options.ReportsFolderPath = Path.Combine(dir, "Reports");
            options.SeparateSetup = true;
            options.GenerateSpecificationsReport = options.GenerateTestRunReport = options.GenerateSpecificationsData = options.GenerateTestRunReportData = false;
            options.GenerateComponentDiagram = options.GenerateFailuresDigest = options.WriteAgentInstructions = options.WriteQueryScript = false;
            options.GenerateServiceCard = options.GenerateLabsReport = options.GenerateHistoryFragment = options.WriteRunSummaryToConsole = false;
            IngestPipeline.Run(new IngestRequest { InteractionFiles = [capture], TestRecords = [.. run.SelectMany(w => w.Shape.Tests)], Options = options, PhaseFromSteps = run.Key });
            read.AddRange(run.Select(w => (w.N, Read(w.Shape.Id, w.Shape.Story))));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    return read;
}

// A tests file's steps and a capture's calls, whole seconds apart or within a millisecond, some with no time and some phased by the capturer.
static Shape Ingest(int world, Random random)
{
    var t0 = new DateTimeOffset(2026, 12, 28, 10, 0, 0, TimeSpan.Zero);
    var (id, story) = (Guid.NewGuid().ToString(), new List<string>());
    var (fine, phases) = (random.Next(4) == 0, random.Next(3) == 0);
    var tests = new List<TestRunRecord> { new() { Event = "start", TestId = id, TestName = $"world {world}", Feature = "Worlds", Timestamp = t0 } };
    var at = 1000d;
    var starts = new List<(double At, string Word)>();
    for (var steps = random.Next(6); steps > 0; steps--)
    {
        var (word, background) = (Pick(random, "Given", "Given", "When", "When", "Then", "And", "But"), random.Next(8) == 0);
        story.Add($"{(background ? "*" : "")}{word}@{at}");
        starts.Add((at, (background ? "*" : "") + word));
        tests.Add(new() { Event = "step", TestId = id, Text = $"step {steps}", Keyword = word, Status = "passed", DurationMs = random.Next(4) == 0 ? null : fine ? 0.3 : 1000, Background = background ? true : null, Timestamp = t0.AddMilliseconds(at) });
        at += fine ? Pick(random, 0.0, 0.4, 1.0, 1.4) : 1000;
    }

    tests.Add(new() { Event = "end", TestId = id, Status = "passed", DurationMs = 9000, Timestamp = t0.AddMilliseconds(9000) });
    story.Add("/");
    var calls = new List<InteractionRecord>();
    for (int n = 1, count = 1 + random.Next(5); n <= count; n++)
    {
        // At a random moment, at the instant a step starts, or in the whole millisecond of it.
        var when = starts.Count > 0 && random.Next(3) == 0 ? Math.Floor(Pick(random, [.. starts]).At) : fine ? 999 + random.Next(9) : random.Next(70) * 100;
        var phase = phases ? Pick(random, "Setup", "Action", null) : null;
        var untimed = random.Next(12) == 0;
        story.Add($"c{n}@{(untimed ? "" : when.ToString(System.Globalization.CultureInfo.InvariantCulture))}{(phase is null ? "" : ":" + phase)}");
        var (request, response) = InteractionRecord.Pair(id, null, "GET", $"http://api.test/c{n}", "api", "test", requestContent: "{}", responseContent: "{}", statusCode: "200",
            requestTimestamp: untimed ? null : t0.AddMilliseconds(when), responseTimestamp: untimed ? null : t0.AddMilliseconds(when + (fine ? 0.2 : 50)), requestResponseId: $"{id}-{n}", phase: phase);
        calls.Add(request);
        calls.Add(response);
    }

    var phaseFromSteps = random.Next(2) == 0;
    story.Add($"{(fine ? "fine" : "whole")}{(phaseFromSteps ? " --phase-from-steps" : "")}");
    return new Shape(id, story, tests, calls, phaseFromSteps);
}

// Calls that a phase leaves out, some said so on the request alone, bars, a boundary, and answers that come late, in one diagram or split into parts.
static World Drawing(Random random)
{
    var id = Guid.NewGuid().ToString();
    var (story, waiting) = (new List<string>(), new List<(string Name, Action Answer)>());
    void Answer()
    {
        story.Add(waiting[0].Name);
        waiting[0].Answer();
        waiting.RemoveAt(0);
    }

    for (int n = 1, count = 2 + random.Next(7), boundary = random.Next(count + 1); n <= count; n++)
    {
        if (n == boundary)
        {
            story.Add("!action");
            DefaultTrackingDiagramOverride.StartAction(id);
        }

        while (waiting.Count > 0 && random.Next(2) == 0)
            Answer();
        if (random.Next(3) == 0)
        {
            story.Add("bar");
            DefaultTrackingDiagramOverride.InsertPlantUml(id, "hnote across <<stepDelimiter>> #black:<color:white>a step", DiagramMarkerKind.Step);
        }

        var (leftOut, leftOutLater, saidOnce, big) = (random.Next(2) == 0, random.Next(6) == 0, random.Next(3) == 0, random.Next(4) == 0);
        story.Add($"c{n}{(leftOut ? "-setup" : "")}{(leftOutLater ? "-action" : "")}{(saidOnce ? "-once" : "")}{(big ? "-big" : "")}");
        var body = big ? new string([.. Enumerable.Range(0, 5000).Select(_ => (char)random.Next('a', 'z' + 1))]) : "";
        var (trace, pair, uri) = (Guid.NewGuid(), Guid.NewGuid(), new Uri($"http://db/c{n}"));
        void Half(RequestResponseType type, bool says) => RequestResponseLogger.Log(new RequestResponseLog(id, id, "GET", body, uri, [], "DB", "Test", type, trace, pair, false)
        {
            SetupVariant = new PhaseVariant("GET", uri, body, [], Skip: leftOut && says),
            ActionVariant = new PhaseVariant("GET", uri, body, [], Skip: leftOutLater && says),
        });
        Half(RequestResponseType.Request, says: true);
        waiting.Add(($"a{n}", () => Half(RequestResponseType.Response, says: !saidOnce)));
        if (random.Next(4) != 0)
            while (waiting.Count > 0)
                Answer();
    }

    while (waiting.Count > 0)
        Answer();
    return Read(id, story, parts: 2000);
}

internal sealed record Shape(string Id, List<string> Story, List<TestRunRecord> Tests, List<InteractionRecord> Calls, bool PhaseFromSteps);

internal sealed record World(List<string> Story, List<string> Order, List<string[]?> Boxes, List<string> Arrows, string Rest);

internal sealed class Answers : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
        Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{}") });
}
