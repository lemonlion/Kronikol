// What #179's change leaves alone. Generated ingests, each under generated options, one JSON line each: what went in, where every
// record ended and what the ingest said. Compiled once against 5.37.0 and run on it and on the change; compare.py explains the
// differences. usage: unchanged <output file> <seed> <captures>
using System.Reflection;
using System.Text.Json;
using Kronikol;
using Kronikol.Ingestion;
using Kronikol.Reports;
using Kronikol.Tracking;

Environment.SetEnvironmentVariable("KRONIKOL_HISTORY", "off");
Environment.SetEnvironmentVariable("KRONIKOL_KEEP_RUNS", "off");
var random = new Random(int.Parse(args[1]));
var captures = int.Parse(args[2]);
var reports = Directory.CreateTempSubdirectory("kronikol-unchanged-").FullName;
var openStep = typeof(RequestResponseLog).GetProperty("OpenStep", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;
var console = Console.Out;
Console.SetOut(TextWriter.Null);
using (var output = new StreamWriter(args[0]))
{
    for (var n = 0; n < captures; n++)
        output.WriteLine(JsonSerializer.Serialize(One(n)));
}

Console.SetOut(console);
Console.WriteLine($"Kronikol {typeof(IngestPipeline).Assembly.GetName().Version?.ToString(3)}: {captures} captures");
try { Directory.Delete(reports, true); } catch { /* best effort */ }

object One(int n)
{
    var claims = Chance(2);
    var tests = Tests(claims);
    var records = Records(tests);
    var mode = Chance(2) ? WindowAttributionMode.ExclusiveOnly : WindowAttributionMode.InnermostWins;
    var options = new
    {
        claims,
        window = !Chance(10),
        mode = mode.ToString(),
        fallback = Chance(6) ? null : "wire",
        merge = Chance(2),
        drop = Pick("null", "none", "redis", "all"),
        fold = Chance(3),
        phase = Chance(3),
        callTree = Chance(2),
    };

    var asked = new Dictionary<string, string>(StringComparer.Ordinal);
    var result = IngestPipeline.Run(new IngestRequest
    {
        Interactions = records,
        TestRecords = tests,
        Options = Quiet(),
        AllowEmpty = true,
        AttributeByClaims = options.claims,
        AttributeByTestWindow = options.window,
        WindowAttribution = mode,
        WindowAttributionFallbackId = options.fallback,
        MergeDuplicateInteractions = options.merge,
        FoldUnknownTestsInto = options.fold ? new UnknownTestFold("Traffic outside any test", "outside") : null,
        PhaseFromSteps = options.phase,
        CallTreeOrdering = options.callTree,
        DropUnattributed = options.drop == "null" ? null : r =>
        {
            asked[Key(r.Headers!.Select(h => (h.Key, h.Value)))] = r.TestId;
            return options.drop == "all" || (options.drop == "redis" && r.ServiceName == "redis");
        },
    });

    return new
    {
        n,
        options,
        tests = tests.Select(t => new { ev = t.Event, id = t.TestId, at = Ms(t.Timestamp), claims = t.Claims }),
        records = records.Select(r => new { key = Key(r.Headers!.Select(h => (h.Key, h.Value))), type = r.Type, pair = r.RequestResponseId, at = Ms(r.Timestamp),
            test = r.TestId, text = r.Uri + "\n" + r.Content, by = r.CapturedBy, service = r.ServiceName }),
        asked,
        after = RequestResponseLogger.RequestAndResponseLogs.Where(l => l.Headers.Any(h => h.Key == "x-key")).Select(l => new
        {
            key = Key(l.Headers.Select(h => (h.Key, h.Value))), test = l.TestId, name = l.TestName, phase = l.Phase.ToString(), step = openStep.GetValue(l)?.ToString(),
            merged = l.Headers.Any(h => h.Key == "x-kronikol-captured-by"),
        }),
        diagnostics = result.Diagnostics.Select(d => $"{d.Kind}: {d.Message}"),
    };
}

List<TestRunRecord> Tests(bool claims)
{
    var records = new List<TestRunRecord>();
    if (Chance(25))
        return records;
    for (var t = random.Next(1, 6) - 1; t >= 0; t--)
    {
        var id = $"t{t}";
        var start = random.Next(0, 200) * 100;
        // One test in four is retried, now and then twice. A retry can begin in the instant the attempt before it ended.
        for (var attempts = Chance(4) ? random.Next(2, 4) : 1; attempts > 0; attempts--)
        {
            var end = start + random.Next(5, 200) * 100;
            records.Add(new() { Event = "start", TestId = id, TestName = $"Test {t}", Feature = "Orders", Timestamp = At(start),
                Claims = claims && !Chance(6) ? [$"cust-{random.Next(4)}", $"cust-{random.Next(4)}"] : null });
            if (Chance(12)) // a reporter and its fixture that each write a start for one attempt
                records.Add(new() { Event = "start", TestId = id, TestName = $"Test {t}", Feature = "Orders", Timestamp = At(start + random.Next(0, 300)) });
            records.Add(new() { Event = "step", TestId = id, Keyword = "Given", Text = "an order", Timestamp = At(start), DurationMs = (end - start) / 3 });
            records.Add(new() { Event = "step", TestId = id, Keyword = "When", Text = "it is read", Timestamp = At(start + (end - start) / 3 + 1), DurationMs = (end - start) / 3 });
            if (!Chance(12)) // else an attempt killed before its end record
                records.Add(new() { Event = "end", TestId = id, Status = "passed", Timestamp = At(end) });
            if (Chance(10)) // a reporter that writes the attempt again when it is over, start and end, by a clock behind the first writer's
            {
                var behind = random.Next(1, 40) * 100;
                records.Add(new() { Event = "start", TestId = id, TestName = $"Test {t}", Feature = "Orders", Timestamp = At(start - behind) });
                records.Add(new() { Event = "end", TestId = id, Status = "passed", Timestamp = At(end - behind) });
            }

            start = end + (Chance(4) ? 0 : random.Next(1, 100) * 100);
        }
    }

    // Test by test, or as a run writes them: the tests' records among each other's, each test's own in the order it wrote them.
    if (Chance(2))
        return records;
    var queues = records.GroupBy(r => r.TestId).Select(g => new Queue<TestRunRecord>(g)).ToList();
    records = [];
    while (queues.Count > 0)
    {
        var next = queues.MinBy(q => q.Peek().Timestamp)!;
        records.Add(next.Dequeue());
        if (next.Count == 0)
            queues.Remove(next);
    }

    return records;
}

InteractionRecord[] Records(List<TestRunRecord> tests)
{
    var records = new List<InteractionRecord>();
    var bounds = tests.Where(t => t.Event is "start" or "end").Select(t => Ms(t.Timestamp)!.Value).ToArray();
    string? last = null;
    for (int call = 0, calls = random.Next(1, 15); call < calls; call++)
    {
        var at = bounds.Length > 0 && Chance(8) ? bounds[random.Next(bounds.Length)] : random.Next(-50, 450) * 100;
        var length = random.Next(0, 80) * 100;
        var service = Pick("redis", "db");
        var uri = $"http://{service}/c{call}" + (Chance(4) ? $"-cust-{random.Next(4)}" : "");
        var pair = Chance(12) ? null : Chance(12) && last is not null ? last : $"p{call}";
        last = pair ?? last;
        var test = Test(tests);
        var views = random.Next(10);
        if (views < 9)
            Half("wire", pair, test, () => Body());
        if (views >= 5)
            Half("span", pair is null ? null : "s" + pair, Pick("wire", "", "4bf92f3577b34da6a3ce929d0e0e4736", $"t{random.Next(5)}", $"t{random.Next(5)}", $"t{random.Next(5)}"), () => null);

        void Half(string by, string? id, string testId, Func<string?> content)
        {
            var request = !Chance(12);
            if (request)
                records.Add(Rec("Request", by, id, Chance(20) ? null : at, testId, uri, service, content() ?? (by == "wire" ? "{}" : null)));
            // A capturer that names the test on one half alone is rare, and the passes meet it.
            if (!request || !Chance(12))
                records.Add(Rec("Response", by, id, Chance(20) ? null : at + length, Chance(15) ? Test(tests) : testId, uri, service, content() ?? (by == "wire" ? "[]" : null)));
        }
    }

    return random.Next(3) switch
    {
        0 => [.. records],
        1 => [.. records.OrderBy(r => r.Type == "Response" ? 0 : 1)],
        _ => [.. records.OrderBy(_ => random.Next())],
    };
}

string Test(List<TestRunRecord> tests) =>
    Chance(20) ? " " : Chance(8) ? "" : Chance(20) ? "ghost" : tests.Count > 0 && Chance(10) ? tests[random.Next(tests.Count)].TestId : "wire";

string? Body() => Chance(3) ? null : string.Join(",", Enumerable.Range(0, random.Next(4)).Select(_ => $"cust-{random.Next(4)}"));

InteractionRecord Rec(string type, string by, string? pair, int? ms, string test, string uri, string service, string? content) => new()
{
    Type = type, Method = "Find", Uri = uri, ServiceName = service, CallerName = "api", TestId = test, Content = content, RequestResponseId = pair,
    StatusCode = type == "Response" ? "OK" : null, CapturedBy = by, ActivitySpanId = by == "span" ? "00f067aa0ba902b7" : null,
    Timestamp = ms is { } at ? At(at) : null, Headers = [new InteractionHeader("x-key", $"{by}-{type}-{serial++}")],
};

bool Chance(int oneIn) => random.Next(oneIn) == 0;
string Pick(params string[] from) => from[random.Next(from.Length)];
static string Key(IEnumerable<(string Key, string? Value)> headers) => headers.First(h => h.Key == "x-key").Value!;
static DateTimeOffset At(int ms) => new DateTimeOffset(2026, 1, 1, 10, 0, 0, TimeSpan.Zero).AddMilliseconds(ms);
static int? Ms(DateTimeOffset? at) => at is { } when ? (int)(when - At(0)).TotalMilliseconds : null;

ReportConfigurationOptions Quiet() => IngestPipeline.DefaultOptions() with
{
    ReportsFolderPath = reports, GenerateComponentDiagram = false, GenerateSpecificationsReport = false, GenerateSpecificationsData = false,
    GenerateTestRunReport = false, GenerateTestRunReportData = false, GenerateFailuresDigest = false, GenerateServiceCard = false,
    GenerateLabsReport = false, GenerateHistoryFragment = false, WriteAgentInstructions = false, WriteQueryScript = false, WriteRunSummaryToConsole = false,
};

partial class Program { private static int serial; }
