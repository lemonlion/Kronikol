#:package Kronikol@4.26.9
#:property PublishAot=false
// Extra probes for the #179 prototype: plan facts 9 and 12, and section 3.2 with a shared pair id (x1 to x3; not the harness's probe g).
// Usage: dotnet run --file extra-probes.cs -- <empty output folder>
// The prototype runs replaced the #:package line with #:project naming a tree built from 6f6043e2 (extra-probes-6f6043e2.txt),
// 6f6043e2 + r1.diff (extra-probes-r1.txt) and 6f6043e2 + r1.diff + r2.diff (extra-probes-r2.txt).
// Same two tests as probes.cs: t1 10:00:00.000-01.000, t2 10:00:00.100-01.100; fallback "wire".
using System.Globalization;
using Kronikol.Ingestion;
using Kronikol.Tracking;

Environment.SetEnvironmentVariable("KRONIKOL_HISTORY", "off");
var outRoot = args[0];
const string Fallback = "wire";

Console.WriteLine("=== PROBE x1 (plan fact 9): one call captured from both sides, wire and span, NEITHER naming its test, in the overlap; merge on, ExclusiveOnly");
RunPipeline("x1", [
    Rec("Request", "w1", "mongodb://shop/orders", "10:00:00.500", "MongoDB", """{"find":"orders"}""", method: "Find", capturedBy: "wire"),
    Rec("Response", "w1", "mongodb://shop/orders", "10:00:00.510", "MongoDB", """[{"id":1}]""", method: "Find", capturedBy: "wire"),
    Rec("Request", "s1", "mongodb://shop/orders", "10:00:00.500", "MongoDB", null, method: "Find", capturedBy: "span", spanId: "00f067aa0ba902b7"),
    Rec("Response", "s1", "mongodb://shop/orders", "10:00:00.510", "MongoDB", null, method: "Find", capturedBy: "span", spanId: "00f067aa0ba902b7"),
], Tests(), claims: false, merge: true, drop: null);

Console.WriteLine("=== PROBE x2 (plan fact 12): all four lines in one ingest (claims, ExclusiveOnly, a drop that takes the Redis call, a MongoDB call left)");
RunPipeline("x2", [
    Rec("Request", "k1", "mongodb://shop/customers", "10:00:00.300", "MongoDB", """{"find":"customers","filter":{"id":{"$in":["cust-1","cust-2"]}}}""", method: "Find"),
    Rec("Response", "k1", "mongodb://shop/customers", "10:00:00.310", "MongoDB", "[]", method: "Find"),
    Rec("Request", "r1", "redis://cache/orders:1", "10:00:00.400", "Redis", null, method: "GET"),
    Rec("Response", "r1", "redis://cache/orders:1", "10:00:00.410", "Redis", "\"o1\"", method: "GET"),
], Tests(["cust-1"], ["cust-2"]), claims: true, merge: false, drop: r => r.ServiceName == "Redis");

Console.WriteLine("=== PROBE x3 (plan section 3.2 'with merge off, the count is the window pass's own Ambiguous', and section 10): two calls SHARING pair id x, one request in the overlap, one before every window; merge off");
List<InteractionRecord> shared =
[
    Rec("Request", "x", "db://orders/in-overlap", "10:00:00.300"),
    Rec("Response", "x", "db://orders/in-overlap", "10:00:00.310"),
    Rec("Request", "x", "db://orders/before", "09:59:59.000"),
    Rec("Response", "x", "db://orders/before", "09:59:59.010"),
];
var (direct, directAttributed, directAmbiguous) = IngestAttribution.AttributeByWindow(shared, IngestAttribution.BuildWindows(Tests()), WindowAttributionMode.ExclusiveOnly, Fallback);
Console.WriteLine($"   AttributeByWindow ExclusiveOnly: Attributed={directAttributed} Ambiguous={directAmbiguous}");
RunPipeline("x3", shared, Tests(), claims: false, merge: false, drop: null);

void RunPipeline(string label, List<InteractionRecord> records, List<TestRunRecord> tests, bool claims, bool merge, Func<InteractionRecord, bool>? drop)
{
    var options = IngestPipeline.DefaultOptions();
    options.ReportsFolderPath = Path.Combine(outRoot, label);
    var saved = Console.Out;
    Console.SetOut(TextWriter.Null);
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
            WindowAttribution = WindowAttributionMode.ExclusiveOnly,
            WindowAttributionFallbackId = Fallback,
            MergeDuplicateInteractions = merge,
            DropUnattributed = drop,
        });
    }
    finally
    {
        Console.SetOut(saved);
    }

    Console.WriteLine($"   [IngestPipeline.Run {label}: claims={claims} window=True mode=ExclusiveOnly merge={merge} drop={(drop is null ? "none" : "set")}]");
    Console.WriteLine($"   InteractionCount={result.InteractionCount} ScenarioCount={result.ScenarioCount}");
    Console.WriteLine("   diagnostics (every line):");
    foreach (var diagnostic in result.Diagnostics)
        Console.WriteLine($"     {diagnostic}");
    Console.WriteLine("   replayed store, every interaction with its final test:");
    foreach (var log in RequestResponseLogger.RequestAndResponseLogs)
        Console.WriteLine($"     {log.Type,-8} {log.Uri} capturedBy={log.CapturedBy ?? "none"} ts={(log.Timestamp is { } at ? at.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture) : "none")} test={log.TestId}");
    Console.WriteLine();
}

static DateTimeOffset T(string hms) => DateTimeOffset.Parse($"2026-01-01T{hms}Z", CultureInfo.InvariantCulture);

static List<TestRunRecord> Tests(string[]? t1Claims = null, string[]? t2Claims = null) =>
[
    new() { Event = "start", TestId = "t1", TestName = "Lists orders", Feature = "Orders", Timestamp = T("10:00:00.000"), Claims = t1Claims },
    new() { Event = "start", TestId = "t2", TestName = "Shows an order", Feature = "Orders", Timestamp = T("10:00:00.100"), Claims = t2Claims },
    new() { Event = "end", TestId = "t1", Status = "passed", DurationMs = 1000, Timestamp = T("10:00:01.000") },
    new() { Event = "end", TestId = "t2", Status = "passed", DurationMs = 1000, Timestamp = T("10:00:01.100") },
];

static InteractionRecord Rec(string type, string pair, string uri, string? ts, string service = "Database", string? content = null,
    string testId = Fallback, string method = "GET", string? capturedBy = null, string? spanId = null) => new()
{
    Type = type,
    RequestResponseId = pair,
    Uri = uri,
    ServiceName = service,
    CallerName = "orders-api",
    Method = method,
    Content = content,
    TestId = testId,
    TestName = testId,
    Timestamp = ts is null ? null : T(ts),
    StatusCode = type == "Response" ? "OK" : null,
    CapturedBy = capturedBy,
    ActivitySpanId = spanId,
};
