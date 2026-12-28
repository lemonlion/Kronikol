// Probes for lemonlion/Kronikol#179, compiled once against the public API of the oldest version compared and run against each
// version by swapping Kronikol.dll. Usage: probe <empty output folder> [table|records|cost|shape]
//
// Two tests whose windows overlap: t1 10:00:00.000 to 10:00:01.000, t2 10:00:00.100 to 10:00:01.100. So both hold 00.100 to
// 01.000, t1 alone 00.000 to 00.099, t2 alone 01.001 to 01.100. The capturer's fallback id is "wire".
//
// One line a case: E = the ExclusiveOnly line's number, C = the contested line's, D = DroppedUnattributed's, U = each
// UnattributedInteractions entry's, W = DroppedOutsideRunWindow's; "-" where no such line was written. "really" is counted
// from the replayed store: the records left with no test, which is what the lines describe.
using System.Globalization;
using System.Text.RegularExpressions;
using Kronikol;
using Kronikol.Ingestion;
using Kronikol.Reports;
using Kronikol.Tracking;

Environment.SetEnvironmentVariable("KRONIKOL_HISTORY", "off");
Environment.SetEnvironmentVariable("KRONIKOL_KEEP_RUNS", "off");
var outRoot = args[0];
var detail = args.Length > 1 && args[1] == "records";
const string Fallback = "wire";
const WindowAttributionMode Exclusive = WindowAttributionMode.ExclusiveOnly;
const WindowAttributionMode Innermost = WindowAttributionMode.InnermostWins;

var version = typeof(IngestPipeline).Assembly.GetName().Version;
Console.WriteLine($"Kronikol {version?.ToString(3)}");
if (args.Length > 1 && args[1] == "shape")
{
    Shape();
    return;
}
if (args.Length > 1 && args[1] == "cost")
{
    Cost();
    return;
}
Console.WriteLine($"{"case",-6} {"pass",-12} {"E",3} {"C",3} {"D",3} {"U",6} | {"where each record ended",-58} | what it is");

var both = Tests();
// ---------------------------------------------------------------- a: the window pass alone
Run("a1", "three calls wholly inside the overlap", both,
    [.. Call("c1", 300, 310), .. Call("c2", 400, 410), .. Call("c3", 500, 510)]);
Run("a2", "request in the overlap, response in t2's window alone", both, [.. Call("d", 900, 1050)]);
Run("a3", "request before every window, response in the overlap", both, [.. Call("e", -100, 200)]);
Run("a4", "a response whose request is not in the capture, in the overlap", both, [Rec("Response", "f", 600)]);
Run("a5", "a request with no timestamp, its response in the overlap", both, [Rec("Request", "h", null), Rec("Response", "h", 700)]);
Run("a6", "wholly in the overlap, response first in the file", both, [Rec("Response", "i", 810), Rec("Request", "i", 800)]);
Run("a7", "request in t1 alone, response in the overlap, response first", both, [Rec("Response", "j", 150), Rec("Request", "j", 50)]);
Run("a8", "two records with no pair id, in the overlap", both, [Rec("Request", null, 300), Rec("Response", null, 310)]);
Run("a9", "two calls under one pair id: one in the overlap, one before", both,
    [.. Call("x", 300, 310), .. Call("x", -300, -290)]);
Run("a10", "a1 under InnermostWins (the CLI's mode)", both,
    [.. Call("c1", 300, 310), .. Call("c2", 400, 410), .. Call("c3", 500, 510)], mode: Innermost);

// ---------------------------------------------------------------- b, c: claims, then the window
var claimed = Tests(["cust-1"], ["cust-2"]);
const string AsksBoth = """{"find":"customers","filter":{"id":{"$in":["cust-1","cust-2"]}}}""";
Run("b1", "request body names both tests' data, reply only t1's", claimed,
    [Rec("Request", "b", 300, content: AsksBoth), Rec("Response", "b", 310, content: """[{"id":"cust-1"}]""")], claims: true);
Run("b1i", "b1 under InnermostWins", claimed,
    [Rec("Request", "b", 300, content: AsksBoth), Rec("Response", "b", 310, content: """[{"id":"cust-1"}]""")], claims: true, mode: Innermost);
Run("c1", "request body names both tests' data, reply names none", claimed,
    [Rec("Request", "k", 300, content: AsksBoth), Rec("Response", "k", 310, content: "[]")], claims: true);
Run("c2", "the claims are in the URI, which both halves carry", claimed,
    [Rec("Request", "k", 300, uri: "db://orders?ids=cust-1,cust-2"), Rec("Response", "k", 310, uri: "db://orders?ids=cust-1,cust-2")], claims: true);
Run("c3", "request names no claim, reply names t1's (the open Q8 of #130)", claimed,
    [Rec("Request", "k", 300, content: """{"find":"customers"}"""), Rec("Response", "k", 310, content: """[{"id":"cust-1"}]""")], claims: true);

// ---------------------------------------------------------------- d: the merge of a wire call and its span twin
InteractionRecord[] twinned =
[
    Rec("Request", "w1", 500, content: """{"find":"orders"}""", by: "wire"), Rec("Response", "w1", 510, content: """[{"id":1}]""", by: "wire"),
    Rec("Request", "s1", 500, test: "t1", by: "span"), Rec("Response", "s1", 510, test: "t1", by: "span"),
];
Run("d1", "a call in the overlap whose span twin names t1, merged", both, twinned, merge: true);
Run("d2", "d1 and a second call in the overlap with no twin", both,
    [.. twinned, Rec("Request", "w2", 600, uri: "db://customers", content: "{}", by: "wire"), Rec("Response", "w2", 610, uri: "db://customers", content: "[]", by: "wire")], merge: true);
Run("d3", "one call captured from both sides, neither naming a test", both,
    [
        Rec("Request", "w1", 500, content: """{"find":"orders"}""", by: "wire"), Rec("Response", "w1", 510, content: """[{"id":1}]""", by: "wire"),
        Rec("Request", "s1", 500, by: "span"), Rec("Response", "s1", 510, by: "span"),
    ], merge: true);

// ---------------------------------------------------------------- e: the host drops what is left
Run("e1", "three calls in the overlap, the host drops two (Redis)", both,
    [.. Call("r1", 300, 310, "Redis"), .. Call("r2", 400, 410, "Redis"), .. Call("m1", 500, 510)], drop: r => r.ServiceName == "Redis");
Run("e2", "#181: one call before every window, one contested, all dropped", Tests(["cust-1"], ["cust-1", "cust-2"]),
    [Rec("Request", "a", -1000, uri: "db://orders?warm-up"), Rec("Response", "a", -990, uri: "db://orders?warm-up"),
     Rec("Request", "b", 500, uri: "db://orders?customer=cust-1"), Rec("Response", "b", 510, uri: "db://orders?customer=cust-1")],
    claims: true, drop: _ => true);

// ---------------------------------------------------------------- g: a call the report counts again
Run("g1", "a call after every window, its test id one space", both, [.. Call("g", 5000, 5010, test: " ")], mode: Innermost, fallback: null);
Run("g2", "the same with an empty test id (control)", both, [.. Call("g", 5000, 5010, test: "")], mode: Innermost, fallback: null);
return;

void Run(string name, string what, List<TestRunRecord> tests, InteractionRecord[] records, bool claims = false,
    WindowAttributionMode mode = Exclusive, bool merge = false, Func<InteractionRecord, bool>? drop = null, string? fallback = Fallback)
{
    var options = IngestPipeline.DefaultOptions();
    options.ReportsFolderPath = Path.Combine(outRoot, name);
    options.GenerateComponentDiagram = false;
    var saved = Console.Out;
    Console.SetOut(TextWriter.Null); // the generator's own lines
    IngestResult result;
    try
    {
        result = IngestPipeline.Run(new IngestRequest
        {
            Interactions = records,
            TestRecords = tests,
            Options = options,
            AttributeByClaims = claims,
            AttributeByTestWindow = true,
            WindowAttribution = mode,
            WindowAttributionFallbackId = fallback,
            MergeDuplicateInteractions = merge,
            DropUnattributed = drop,
        });
    }
    finally
    {
        Console.SetOut(saved);
    }

    string Number(Func<DiagnosticEntry, bool> line)
    {
        var numbers = result.Diagnostics.Where(line).Select(d => Regex.Match(Regex.Replace(d.Message, "^[^0-9]*?(?=[0-9])", ""), "^[0-9]+").Value).ToArray();
        return numbers.Length == 0 ? "-" : string.Join("+", numbers);
    }

    var e = Number(d => d.Message.Contains("ExclusiveOnly", StringComparison.Ordinal));
    var c = Number(d => d.Message.Contains("matched the claims of", StringComparison.Ordinal));
    var dropped = Number(d => d.Kind == DiagnosticKind.DroppedUnattributed);
    var u = Number(d => d.Kind == DiagnosticKind.UnattributedInteractions && !d.Message.Contains("attributed to a test by", StringComparison.Ordinal));
    var where = string.Join("  ", RequestResponseLogger.RequestAndResponseLogs
        .GroupBy(l => string.IsNullOrWhiteSpace(l.TestId) || l.TestId == Fallback ? "none" : l.TestId)
        .OrderBy(g => g.Key, StringComparer.Ordinal)
        .Select(g => $"{g.Key}:{string.Join("", g.Select(l => l.Type.ToString()[..3] == "Req" ? "q" : "r"))}"));
    Console.WriteLine($"{name,-6} {(claims ? "claims+" : "") + (mode == Exclusive ? "excl" : "inner"),-12} {e,3} {c,3} {dropped,3} {u,6} | {where,-58} | {what}");
    if (detail)
        foreach (var diagnostic in result.Diagnostics)
            Console.WriteLine($"         {diagnostic}");
}

// A run shaped like the issue's, with every number known: 102 scenarios on four parallel workers, a Redis tap and a MongoDB tap
// that cannot name their test, spans that name it for nine MongoDB calls in ten, one long scenario that claims every worker's
// customer, and a host that merges the two views and drops what is still without a test. The truth is counted from what the
// host's predicate is asked about, which is every record still without a test once the merge has run.
void Shape()
{
    foreach (var seed in new[] { 1, 2, 3 })
    {
        var random = new Random(seed);
        var tests = new List<TestRunRecord>();
        var records = new List<InteractionRecord>();
        var madeAt = new Dictionary<string, DateTimeOffset>(StringComparer.Ordinal);
        var busy = new double[4];
        var n = 0;
        for (var i = 0; i < 102; i++)
        {
            var worker = Array.IndexOf(busy, busy.Min());
            var sweep = i == 30;
            var start = busy[worker] + random.Next(20, 200);
            var length = sweep ? 40_000 : random.Next(500, 5000);
            busy[worker] = start + length;
            string[] customers = sweep ? ["cust-0", "cust-1", "cust-2", "cust-3"] : [$"cust-{worker}"];
            tests.Add(new() { Event = "start", TestId = $"s{i}", TestName = $"Scenario {i}", Feature = "Orders", Timestamp = At(start), Claims = customers });
            tests.Add(new() { Event = "end", TestId = $"s{i}", Status = "passed", DurationMs = length, Timestamp = At(start + length) });
            for (var c = random.Next(4, 24) * (sweep ? 8 : 1); c > 0; c--)
            {
                var pair = $"p{n++}";
                var at = start + random.NextDouble() * (length - 60);
                var answered = at + random.Next(1, 50);
                var customer = customers[random.Next(customers.Length)];
                madeAt[pair] = At(at);
                if (random.Next(5) < 3)
                {
                    records.AddRange([Rec("Request", pair, at, $"redis://cache/orders:{customer}:{n}", "Redis"), Rec("Response", pair, answered, $"redis://cache/orders:{customer}:{n}", "Redis")]);
                    continue;
                }

                records.AddRange([
                    Rec("Request", pair, at, $"mongodb://shop/orders{n}", "MongoDB", $"{{\"customer\":\"{customer}\"}}", by: "wire"),
                    Rec("Response", pair, answered, $"mongodb://shop/orders{n}", "MongoDB", random.Next(2) == 0 ? "[]" : $"[{{\"customer\":\"{customer}\"}}]", by: "wire")]);
                if (random.Next(10) < 9)
                    records.AddRange([
                        Rec("Request", $"span{pair}", at, $"mongodb://shop/orders{n}", "MongoDB", test: $"s{i}", by: "span"),
                        Rec("Response", $"span{pair}", answered, $"mongodb://shop/orders{n}", "MongoDB", test: $"s{i}", by: "span")]);
            }
        }

        var windows = IngestAttribution.BuildWindows(tests);
        var left = new List<InteractionRecord>();
        var saved = Console.Out;
        Console.SetOut(TextWriter.Null);
        IngestResult result;
        try
        {
            result = IngestPipeline.Run(new IngestRequest
            {
                Interactions = records, TestRecords = tests,
                Options = new Func<ReportConfigurationOptions>(() => { var o = IngestPipeline.DefaultOptions(); o.ReportsFolderPath = Path.Combine(outRoot, $"shape{seed}"); o.GenerateComponentDiagram = false; return o; })(),
                AttributeByClaims = true, AttributeByTestWindow = true, WindowAttribution = Exclusive, WindowAttributionFallbackId = Fallback,
                MergeDuplicateInteractions = true,
                DropUnattributed = r => { left.Add(r); return true; },
            });
        }
        finally
        {
            Console.SetOut(saved);
        }

        var truth = left.Count(r => windows.Count(w => w.Start <= madeAt[r.RequestResponseId!] && madeAt[r.RequestResponseId!] <= w.End) > 1);
        Console.WriteLine($"seed {seed}: {records.Count} records; left without a test {left.Count}, of which their call was inside several windows {truth}");
        foreach (var d in result.Diagnostics.Where(d => d.Message.Contains("ExclusiveOnly") || d.Message.Contains("matched the claims") || d.Kind == DiagnosticKind.DroppedUnattributed || d.Kind == DiagnosticKind.UnattributedInteractions))
            Console.WriteLine("   " + d.Message);
    }
}

// What the window pass costs on a large capture: 2,000 tests on 16 workers and 100,000 calls (200,000 records), nearly all of
// them inside several windows, which is the pass's worst case. Processor time, the best of five: the machine is shared.
static void Cost()
{
    var random = new Random(179);
    var windows = new List<IngestAttribution.TestWindow>();
    for (var t = 0; t < 2000; t++)
        windows.Add(new IngestAttribution.TestWindow($"t{t}", At(t / 16 * 1000 + random.Next(300)), At(t / 16 * 1000 + 700 + random.Next(300))));
    var records = new List<InteractionRecord>();
    for (var c = 0; c < 100_000; c++)
    {
        var at = random.NextDouble() * 125_000;
        records.Add(Rec("Request", $"p{c}", at));
        records.Add(Rec("Response", $"p{c}", at + random.Next(1, 50)));
    }

    foreach (var mode in new[] { Exclusive, Innermost })
    {
        var best = double.MaxValue;
        (List<InteractionRecord> Records, int Attributed, int Ambiguous) answer = default;
        for (var run = 0; run < 5; run++)
        {
            var before = System.Diagnostics.Process.GetCurrentProcess().TotalProcessorTime;
            answer = IngestAttribution.AttributeByWindow(records, windows, mode, Fallback);
            best = Math.Min(best, (System.Diagnostics.Process.GetCurrentProcess().TotalProcessorTime - before).TotalMilliseconds);
        }
        Console.WriteLine($"{mode}: {best:F0} ms of processor time for {records.Count} records and {windows.Count} windows; Attributed={answer.Attributed} Ambiguous={answer.Ambiguous}");
    }
}

static DateTimeOffset At(double ms) => new DateTimeOffset(2026, 1, 1, 10, 0, 0, TimeSpan.Zero).AddMilliseconds(ms);

static List<TestRunRecord> Tests(string[]? t1Claims = null, string[]? t2Claims = null) =>
[
    new() { Event = "start", TestId = "t1", TestName = "Lists orders", Feature = "Orders", Timestamp = At(0), Claims = t1Claims },
    new() { Event = "start", TestId = "t2", TestName = "Shows an order", Feature = "Orders", Timestamp = At(100), Claims = t2Claims },
    new() { Event = "end", TestId = "t1", Status = "passed", DurationMs = 1000, Timestamp = At(1000) },
    new() { Event = "end", TestId = "t2", Status = "passed", DurationMs = 1000, Timestamp = At(1100) },
];

static InteractionRecord[] Call(string pair, double request, double response, string service = "Database", string test = Fallback) =>
    [Rec("Request", pair, request, service: service, test: test), Rec("Response", pair, response, service: service, test: test)];

static InteractionRecord Rec(string type, string? pair, double? ms, string uri = "db://orders", string service = "Database", string? content = null,
    string test = Fallback, string? by = null) => new()
{
    Type = type,
    RequestResponseId = pair,
    Uri = uri,
    ServiceName = service,
    CallerName = "orders-api",
    Method = "Find",
    Content = content,
    TestId = test,
    TestName = test,
    Timestamp = ms is { } at ? At(at) : null,
    StatusCode = type == "Response" ? "OK" : null,
    CapturedBy = by,
    ActivitySpanId = by == "span" ? "00f067aa0ba902b7" : null,
};
