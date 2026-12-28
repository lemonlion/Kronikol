#:package Kronikol@4.26.9
#:property PublishAot=false
// Probes for lemonlion/Kronikol#179. Usage: dotnet run --file probes.cs -- <empty output folder> [a|b|c|d|e|f|g]
// Two tests whose windows overlap: t1 10:00:00.000-10:00:01.000, t2 10:00:00.100-10:00:01.100.
// Overlap 00.100-01.000; t1 alone 00.000-00.099; t2 alone 01.001-01.100. Fallback test id "wire".
// Probe f has tests and a fallback id of its own (MergeBeforeDropTests' capture); see ProbeF.
using System.Globalization;
using Kronikol.Ingestion;
using Kronikol.Tracking;

Environment.SetEnvironmentVariable("KRONIKOL_HISTORY", "off");
var outRoot = args[0];
var only = args.Length > 1 ? args[1] : null;
const string Fallback = "wire";

if (only is null or "a") ProbeA();
if (only is null or "b") ProbeB();
if (only is null or "c") ProbeC();
if (only is null or "d") ProbeD();
if (only is null or "e") ProbeE();
if (only is null or "f") ProbeF();
if (only is null or "g") ProbeG();
return;

// ---------------------------------------------------------------- a: window pass, ExclusiveOnly
void ProbeA()
{
    Console.WriteLine("=== PROBE a: AttributeByWindow, ExclusiveOnly, fallback \"wire\"");
    var tests = Tests();
    var windows = IngestAttribution.BuildWindows(tests);
    var cases = new List<(string Name, List<InteractionRecord> Records)>
    {
        ("a1 three calls, request+response all in the overlap", [
            Rec("Request", "c1", "db://orders/c1", "10:00:00.300"), Rec("Response", "c1", "db://orders/c1", "10:00:00.310"),
            Rec("Request", "c2", "db://orders/c2", "10:00:00.400"), Rec("Response", "c2", "db://orders/c2", "10:00:00.410"),
            Rec("Request", "c3", "db://orders/c3", "10:00:00.500"), Rec("Response", "c3", "db://orders/c3", "10:00:00.510")]),
        ("a2 request in the overlap, response in t2's window alone", [
            Rec("Request", "d", "db://orders/d", "10:00:00.900"), Rec("Response", "d", "db://orders/d", "10:00:01.050")]),
        ("a3 request outside every window, response in the overlap", [
            Rec("Request", "e", "db://orders/e", "09:59:59.900"), Rec("Response", "e", "db://orders/e", "10:00:00.200")]),
        ("a4 lone response (no request in the capture) in the overlap", [
            Rec("Response", "f", "db://orders/f", "10:00:00.600")]),
        ("a5 lone request with no timestamp", [
            Rec("Request", "g", "db://orders/g", null)]),
        ("a5b request with no timestamp, its response in the overlap", [
            Rec("Request", "h", "db://orders/h", null), Rec("Response", "h", "db://orders/h", "10:00:00.700")]),
        ("a6 response first in the file, both halves in the overlap", [
            Rec("Response", "i", "db://orders/i", "10:00:00.810"), Rec("Request", "i", "db://orders/i", "10:00:00.800")]),
        ("a7 response first in the file, request in t1 alone, response in the overlap", [
            Rec("Response", "j", "db://orders/j", "10:00:00.150"), Rec("Request", "j", "db://orders/j", "10:00:00.050")]),
    };

    foreach (var (name, records) in cases)
    {
        var (after, attributed, ambiguous) = IngestAttribution.AttributeByWindow(records, windows, WindowAttributionMode.ExclusiveOnly, Fallback);
        Console.WriteLine($"-- {name}: Attributed={attributed} Ambiguous={ambiguous} StillUnattributed={after.Count(r => IngestAttribution.NeedsAttribution(r, Fallback))} of {after.Count}");
        PrintRecords(records, after);
    }

    var all = cases.SelectMany(c => c.Records).ToList();
    var (allAfter, allAttributed, allAmbiguous) = IngestAttribution.AttributeByWindow(all, windows, WindowAttributionMode.ExclusiveOnly, Fallback);
    Console.WriteLine($"-- a-all (every case above in one capture): Attributed={allAttributed} Ambiguous={allAmbiguous} StillUnattributed={allAfter.Count(r => IngestAttribution.NeedsAttribution(r, Fallback))} of {allAfter.Count}");
    RunPipeline("a-all", all, tests, claims: false, window: true, WindowAttributionMode.ExclusiveOnly);
    RunPipeline("a1-only", cases[0].Records, tests, claims: false, window: true, WindowAttributionMode.ExclusiveOnly);
    Console.WriteLine();
}

// ---------------------------------------------------------------- b: claims pass, contested request, response holds one claim
void ProbeB()
{
    Console.WriteLine("=== PROBE b: AttributeByClaims, request contested by two in-flight tests, response holds ONE test's claim");
    // b1: the request names both tests' customers (in its body); the response returns only t1's document.
    var tests1 = Tests(["cust-1"], ["cust-2"]);
    List<InteractionRecord> b1 =
    [
        Rec("Request", "b1", "mongodb://shop/customers", "10:00:00.300", "MongoDB", """{"find":"customers","filter":{"id":{"$in":["cust-1","cust-2"]}}}""", method: "Find"),
        Rec("Response", "b1", "mongodb://shop/customers", "10:00:00.310", "MongoDB", """[{"id":"cust-1","name":"Ada"}]""", method: "Find"),
    ];
    ClaimsThenWindow("b1 (t1 claims cust-1, t2 claims cust-2; request body has both, response body has cust-1)", b1, tests1);

    // b2: both tests claim the same id; the response holds only t1's other claim.
    var tests2 = Tests(["shared-1", "cust-1"], ["shared-1", "cust-2"]);
    List<InteractionRecord> b2 =
    [
        Rec("Request", "b2", "mongodb://shop/orders", "10:00:00.300", "MongoDB", """{"find":"orders","filter":{"tenant":"shared-1"}}""", method: "Find"),
        Rec("Response", "b2", "mongodb://shop/orders", "10:00:00.310", "MongoDB", """[{"customer":"cust-1","total":12}]""", method: "Find"),
    ];
    ClaimsThenWindow("b2 (both claim shared-1; t1 also cust-1; request body has shared-1, response body has cust-1 only)", b2, tests2);
    Console.WriteLine();
}

// ---------------------------------------------------------------- c: claims pass, contested request, response holds no claim
void ProbeC()
{
    Console.WriteLine("=== PROBE c: AttributeByClaims, request contested, response holds no claim");
    var tests = Tests(["cust-1"], ["cust-2"]);
    List<InteractionRecord> c1 =
    [
        Rec("Request", "k1", "mongodb://shop/customers", "10:00:00.300", "MongoDB", """{"find":"customers","filter":{"id":{"$in":["cust-1","cust-2"]}}}""", method: "Find"),
        Rec("Response", "k1", "mongodb://shop/customers", "10:00:00.310", "MongoDB", "[]", method: "Find"),
    ];
    ClaimsThenWindow("c1 (claims in the request BODY only; response body [] and URI without claims)", c1, tests);

    // c2: the claims are in the URI, which a capturer writes on both halves: the response is contested too.
    List<InteractionRecord> c2 =
    [
        Rec("Request", "k2", "mongodb://shop/customers?ids=cust-1,cust-2", "10:00:00.300", "MongoDB", null, method: "Find"),
        Rec("Response", "k2", "mongodb://shop/customers?ids=cust-1,cust-2", "10:00:00.310", "MongoDB", "[]", method: "Find"),
    ];
    ClaimsThenWindow("c2 (claims in the URI, written on both halves; response body [])", c2, tests);
    Console.WriteLine();
}

// ---------------------------------------------------------------- d: merge after an ambiguous wire record
void ProbeD()
{
    Console.WriteLine("=== PROBE d: MergeDuplicateInteractions, ambiguous wire call with a span twin that names t1");
    var tests = Tests();
    List<InteractionRecord> twinned =
    [
        Rec("Request", "w1", "mongodb://shop/orders", "10:00:00.500", "MongoDB", """{"find":"orders"}""", method: "Find", capturedBy: "wire"),
        Rec("Response", "w1", "mongodb://shop/orders", "10:00:00.510", "MongoDB", """[{"id":1}]""", method: "Find", capturedBy: "wire"),
        Rec("Request", "s1", "mongodb://shop/orders", "10:00:00.500", "MongoDB", null, testId: "t1", method: "Find", capturedBy: "span", spanId: "00f067aa0ba902b7"),
        Rec("Response", "s1", "mongodb://shop/orders", "10:00:00.510", "MongoDB", null, testId: "t1", method: "Find", capturedBy: "span", spanId: "00f067aa0ba902b7"),
    ];
    Console.WriteLine("-- d1 one wire call (fallback id) in the overlap + its span twin (testId t1), merge ON");
    RunPipeline("d1-merge-on", twinned, tests, claims: false, window: true, WindowAttributionMode.ExclusiveOnly, merge: true);
    Console.WriteLine("-- d1 same capture, merge OFF (contrast)");
    RunPipeline("d1-merge-off", twinned, tests, claims: false, window: true, WindowAttributionMode.ExclusiveOnly, merge: false);

    List<InteractionRecord> mixed =
    [
        .. twinned,
        Rec("Request", "w2", "mongodb://shop/customers", "10:00:00.600", "MongoDB", """{"find":"customers"}""", method: "Find", capturedBy: "wire"),
        Rec("Response", "w2", "mongodb://shop/customers", "10:00:00.610", "MongoDB", """[{"id":2}]""", method: "Find", capturedBy: "wire"),
    ];
    Console.WriteLine("-- d2 d1 + a second wire call in the overlap with NO twin, merge ON");
    RunPipeline("d2-merge-on", mixed, tests, claims: false, window: true, WindowAttributionMode.ExclusiveOnly, merge: true);
    Console.WriteLine();
}

// ---------------------------------------------------------------- e: DropUnattributed dropping only one service's requests
void ProbeE()
{
    Console.WriteLine("=== PROBE e: DropUnattributed = r => r.Type == \"Request\" && r.ServiceName == \"Redis\" (ExclusiveOnly)");
    var tests = Tests();
    List<InteractionRecord> records =
    [
        Rec("Request", "r1", "redis://cache/orders:1", "10:00:00.300", "Redis", null, method: "GET"),
        Rec("Response", "r1", "redis://cache/orders:1", "10:00:00.310", "Redis", "\"o1\"", method: "GET"),
        Rec("Request", "r2", "redis://cache/orders:2", "10:00:00.400", "Redis", null, method: "GET"),
        Rec("Response", "r2", "redis://cache/orders:2", "10:00:00.410", "Redis", "\"o2\"", method: "GET"),
        Rec("Request", "m1", "mongodb://shop/orders", "10:00:00.500", "MongoDB", """{"find":"orders"}""", method: "Find"),
        Rec("Response", "m1", "mongodb://shop/orders", "10:00:00.510", "MongoDB", """[{"id":1}]""", method: "Find"),
    ];
    Console.WriteLine("-- e1 two Redis calls + one MongoDB call, all in the overlap");
    RunPipeline("e1", records, tests, claims: false, window: true, WindowAttributionMode.ExclusiveOnly,
        drop: r => r.Type == "Request" && r.ServiceName == "Redis");
    Console.WriteLine();
}

// ---------------------------------------------------------------- f: MergeBeforeDropTests' contested capture, through the pipeline
// The capture of tests/Kronikol.Tests/Ingestion/MergeBeforeDropTests.cs (its Contested request, and the theory with
// sweepOverlaps = true): worker-a 10:00:00-10:00:20 claims cust-111; sweep 10:00:01-10:01:00 claims cust-111 and cust-222.
// A span pair names worker-a; its wire twin, at the same moment (10:00:10), carries the fallback id "session" and cust-111.
void ProbeF()
{
    Console.WriteLine("=== PROBE f: MergeBeforeDropTests' capture through IngestPipeline.Run (claims, ExclusiveOnly, fallback \"session\", merge on, DropUnattributed = r => r.ServiceName == \"mongo\")");
    var t0 = new DateTimeOffset(2026, 8, 22, 10, 0, 0, TimeSpan.Zero);
    InteractionRecord Mongo(string type, string pairId, string testId, string capturedBy, double atMs, string? content = null) => new()
    {
        Type = type,
        Method = capturedBy == "span" ? "Find" : "Find ← Trial",
        Uri = "mongodb:///app-db/Trial",
        ServiceName = "mongo",
        CallerName = "api",
        TestId = testId,
        RequestResponseId = pairId,
        CapturedBy = capturedBy,
        ActivitySpanId = capturedBy == "span" ? "00f067aa0ba902b7" : null,
        Content = content,
        StatusCode = type == "Response" ? "OK" : null,
        Timestamp = t0.AddSeconds(10).AddMilliseconds(atMs),
    };
    List<InteractionRecord> records =
    [
        Mongo("Request", "span-1", "worker-a", "span", 0),
        Mongo("Response", "span-1", "worker-a", "span", 2),
        Mongo("Request", "wire-1", "session", "wire", 0, """{ "CustomerId" : "cust-111" }"""),
        Mongo("Response", "wire-1", "session", "wire", 2, """{ "CustomerId" : "cust-111", "Status" : "Active" }"""),
    ];
    List<TestRunRecord> tests =
    [
        new() { Event = "start", TestId = "worker-a", TestName = "worker-a", Timestamp = t0, Claims = ["cust-111"] },
        new() { Event = "end", TestId = "worker-a", Status = "passed", Timestamp = t0.AddSeconds(20) },
        new() { Event = "start", TestId = "sweep", TestName = "sweep", Timestamp = t0.AddSeconds(1), Claims = ["cust-111", "cust-222"] },
        new() { Event = "end", TestId = "sweep", Status = "passed", Timestamp = t0.AddSeconds(60) },
    ];
    Console.WriteLine("-- f1 a span pair naming worker-a + its wire twin (fallback \"session\", cust-111 in both bodies), inside both windows");

    var options = IngestPipeline.DefaultOptions();
    options.ReportsFolderPath = Path.Combine(outRoot, "f1");
    var saved = Console.Out;
    Console.SetOut(TextWriter.Null); // the generator's own "reports written to" lines
    IngestResult result;
    try
    {
        result = IngestPipeline.Run(new IngestRequest
        {
            Interactions = records,
            TestRecords = tests,
            Options = options,
            AttributeByClaims = true,
            AttributeByTestWindow = true,
            WindowAttribution = WindowAttributionMode.ExclusiveOnly,
            WindowAttributionFallbackId = "session",
            MergeDuplicateInteractions = true,
            DropUnattributed = r => r.ServiceName == "mongo",
        });
    }
    finally
    {
        Console.SetOut(saved);
    }

    Console.WriteLine("   [IngestPipeline.Run f1: claims=True window=True mode=ExclusiveOnly fallback=session merge=True drop=set]");
    Console.WriteLine($"   InteractionCount={result.InteractionCount} ScenarioCount={result.ScenarioCount}; scenarios: {string.Join(", ", result.Features.SelectMany(f => f.Scenarios).Select(s => s.Id))}");
    Console.WriteLine("   diagnostics (every line):");
    foreach (var diagnostic in result.Diagnostics)
        Console.WriteLine($"     {diagnostic}");
    Console.WriteLine("   replayed store, every interaction with its final test (what the diagrams are drawn from):");
    foreach (var log in RequestResponseLogger.RequestAndResponseLogs)
        Console.WriteLine($"     {log.Type,-8} {log.Method.Value} capturedBy={log.CapturedBy ?? "none"} ts={(log.Timestamp is { } at ? at.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture) : "none")} test={log.TestId} content={log.Content ?? "none"}");
    Console.WriteLine();
}

// ---------------------------------------------------------------- g: an unattributed call, counted by the ingest and again as orphaned?
// The ingest counts the records it could not attribute (IngestPipeline.cs:843-845); the report generator counts the calls
// under a test id no scenario has (Reports/OrphanedCalls.cs:29, ReportGenerator.cs:258-259). Both are UnattributedInteractions.
// One call outside every window, InnermostWins, the probes' two tests; what changes is the test id the call carries.
void ProbeG()
{
    Console.WriteLine("=== PROBE g: one call outside every window (InnermostWins): counted by the ingest, and again as an orphaned call?");
    var tests = Tests();
    RunProbeG("g1", "one call (pair g1) at 10:00:05, TestId \"session\" = WindowAttributionFallbackId, no fold", tests, "session", "session", null);
    RunProbeG("g2", "the same call, TestId \" \" (one space), no fallback id, no fold", tests, " ", null, null);
    RunProbeG("g3", "the same call, TestId \"\" (empty), no fallback id, no fold (control)", tests, "", null, null);
    RunProbeG("g4", "g1 with FoldUnknownTestsInto = new UnknownTestFold(\"Traffic outside any test\")", tests, "session", "session",
        new UnknownTestFold("Traffic outside any test"));
    Console.WriteLine();
}

void RunProbeG(string label, string description, List<TestRunRecord> tests, string testId, string? fallback, UnknownTestFold? fold)
{
    List<InteractionRecord> records =
    [
        Rec("Request", "g1", "db://orders/g1", "10:00:05.000", testId: testId),
        Rec("Response", "g1", "db://orders/g1", "10:00:05.010", testId: testId),
    ];
    Console.WriteLine($"-- {label} {description}");

    var options = IngestPipeline.DefaultOptions();
    options.ReportsFolderPath = Path.Combine(outRoot, label);
    var saved = Console.Out;
    Console.SetOut(TextWriter.Null); // the generator's own "reports written to" lines
    IngestResult result;
    try
    {
        result = IngestPipeline.Run(new IngestRequest
        {
            Interactions = records,
            TestRecords = tests,
            Options = options,
            AttributeByTestWindow = true,
            WindowAttribution = WindowAttributionMode.InnermostWins,
            WindowAttributionFallbackId = fallback,
            FoldUnknownTestsInto = fold,
        });
    }
    finally
    {
        Console.SetOut(saved);
    }

    Console.WriteLine($"   [IngestPipeline.Run {label}: claims=False window=True mode=InnermostWins fallback={(fallback is null ? "none" : $"'{fallback}'")} fold={(fold is null ? "none" : $"'{fold.ScenarioName}' as '{fold.ScenarioId}'")}]");
    Console.WriteLine($"   InteractionCount={result.InteractionCount} ScenarioCount={result.ScenarioCount}; scenarios: {string.Join(", ", result.Features.SelectMany(f => f.Scenarios).Select(s => $"'{s.Id}'"))}");
    Console.WriteLine("   diagnostics (every line):");
    foreach (var diagnostic in result.Diagnostics)
        Console.WriteLine($"     {diagnostic}");
    Console.WriteLine("   replayed store, every interaction with its final test id (quoted):");
    foreach (var log in RequestResponseLogger.RequestAndResponseLogs)
        Console.WriteLine($"     {log.Type,-8} {log.Uri} ts={(log.Timestamp is { } at ? at.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture) : "none")} test='{log.TestId}'");
}

// ---------------------------------------------------------------- helpers
void ClaimsThenWindow(string name, List<InteractionRecord> records, List<TestRunRecord> tests)
{
    var claimWindows = IngestAttribution.BuildClaimWindows(tests);
    var windows = IngestAttribution.BuildWindows(tests);
    var (claimed, cAttributed, cAmbiguous) = IngestAttribution.AttributeByClaims(records, claimWindows, Fallback);
    Console.WriteLine($"-- {name}");
    Console.WriteLine($"   AttributeByClaims: Attributed={cAttributed} Ambiguous(contested)={cAmbiguous}");
    PrintRecords(records, claimed);
    foreach (var mode in new[] { WindowAttributionMode.InnermostWins, WindowAttributionMode.ExclusiveOnly })
    {
        var (after, wAttributed, wAmbiguous) = IngestAttribution.AttributeByWindow(claimed, windows, mode, Fallback);
        Console.WriteLine($"   then AttributeByWindow {mode}: Attributed={wAttributed} Ambiguous={wAmbiguous}");
        PrintRecords(records, after);
    }

    var label = name.Split(' ')[0];
    RunPipeline($"{label}-innermost", records, tests, claims: true, window: true, WindowAttributionMode.InnermostWins);
    RunPipeline($"{label}-exclusive", records, tests, claims: true, window: true, WindowAttributionMode.ExclusiveOnly);
}

void RunPipeline(string label, List<InteractionRecord> records, List<TestRunRecord> tests, bool claims, bool window,
    WindowAttributionMode mode, bool merge = false, Func<InteractionRecord, bool>? drop = null)
{
    var options = IngestPipeline.DefaultOptions();
    options.ReportsFolderPath = Path.Combine(outRoot, label);
    var saved = Console.Out;
    Console.SetOut(TextWriter.Null); // the generator's own "reports written to" lines
    IngestResult result;
    try
    {
        result = IngestPipeline.Run(new IngestRequest
        {
            Interactions = records,
            TestRecords = tests,
            Options = options,
            AttributeByClaims = claims,
            AttributeByTestWindow = window,
            WindowAttribution = mode,
            WindowAttributionFallbackId = Fallback,
            MergeDuplicateInteractions = merge,
            DropUnattributed = drop,
        });
    }
    finally
    {
        Console.SetOut(saved);
    }

    Console.WriteLine($"   [IngestPipeline.Run {label}: claims={claims} window={window} mode={mode} merge={merge} drop={(drop is null ? "none" : "set")}]");
    Console.WriteLine($"   InteractionCount={result.InteractionCount} ScenarioCount={result.ScenarioCount}; scenarios: {string.Join(", ", result.Features.SelectMany(f => f.Scenarios).Select(s => s.Id))}");
    Console.WriteLine("   diagnostics (every line):");
    foreach (var diagnostic in result.Diagnostics)
        Console.WriteLine($"     {diagnostic}");
    Console.WriteLine("   replayed store, by scenario (what the diagrams are drawn from):");
    foreach (var test in RequestResponseLogger.RequestAndResponseLogs.GroupBy(l => l.TestId))
    {
        Console.WriteLine($"     scenario '{test.Key}':");
        foreach (var log in test)
            Console.WriteLine($"       {log.Type,-8} {log.Uri} ts={(log.Timestamp is { } at ? at.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture) : "none")}");
    }
}

static void PrintRecords(IReadOnlyList<InteractionRecord> before, IReadOnlyList<InteractionRecord> after)
{
    for (var i = 0; i < before.Count; i++)
    {
        var r = before[i];
        var ts = r.Timestamp is { } at ? at.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture) : "none";
        Console.WriteLine($"     {r.Type,-8} pair={r.RequestResponseId,-3} ts={ts} {r.Uri,-45} {r.TestId} -> {after[i].TestId}");
    }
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
