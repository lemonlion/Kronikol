#:package Kronikol@5.35.2
#:property PublishAot=false
// Probes for #181 on the published package. Each case prints what the predicate was asked about, the attribution lines of the
// diagnostics, and where each call ended in the data file. Times are seconds after 10:00:00Z.
using System.Text.Json;
using Kronikol.Ingestion;
using Kronikol.Reports;

Environment.SetEnvironmentVariable("KRONIKOL_HISTORY", "off");
var root = args[0];
var only = args.Length > 1 ? args[1].Split(',') : null;
var t0 = new DateTimeOffset(2026, 1, 1, 10, 0, 0, TimeSpan.Zero);
var stdout = Console.Out;

DateTimeOffset At(double s) => t0.AddMilliseconds(s * 1000);
TestRunRecord Start(string id, double s, params string[] claims) =>
    new() { Event = "start", TestId = id, TestName = id, Feature = "Orders", Timestamp = At(s), Claims = claims.Length == 0 ? null : claims };
TestRunRecord End(string id, double s, string status = "passed") => new() { Event = "end", TestId = id, Status = status, Timestamp = At(s) };
TestRunRecord Step(string id, double s, string text) => new() { Event = "step", TestId = id, Keyword = "When", Text = text, Timestamp = At(s) };
InteractionRecord[] Call(string pair, string uri, double from, double to, string testId = "wire", string service = "Database", string? capturedBy = null, string? span = null, string? body = null) =>
[
    new() { Type = "Request", Method = "GET", Uri = uri, ServiceName = service, CallerName = "orders-api", TestId = testId, TestName = testId, RequestResponseId = pair, Timestamp = At(from), CapturedBy = capturedBy, ActivitySpanId = span, Content = body },
    new() { Type = "Response", Method = "GET", Uri = uri, ServiceName = service, CallerName = "orders-api", TestId = testId, TestName = testId, RequestResponseId = pair, Timestamp = At(to), StatusCode = "OK", CapturedBy = capturedBy, ActivitySpanId = span },
];

void Run(string name, string what, TestRunRecord[] tests, InteractionRecord[] calls, Func<InteractionRecord, bool>? drop, bool fold = true, bool claims = true, bool window = true,
    WindowAttributionMode mode = WindowAttributionMode.ExclusiveOnly, bool merge = false)
{
    if (only is not null && !only.Contains(name))
        return;
    var asked = new List<string>();
    var options = IngestPipeline.DefaultOptions();
    options.ReportsFolderPath = Path.Combine(root, name);
    options.CompressTestRunReport = false;
    options.GenerateComponentDiagram = false;
    IngestResult result;
    Console.SetOut(TextWriter.Null);
    try
    {
        result = IngestPipeline.Run(new IngestRequest
        {
            Interactions = calls, TestRecords = tests, Options = options, AllowEmpty = true,
            AttributeByClaims = claims, AttributeByTestWindow = window, WindowAttribution = mode, WindowAttributionFallbackId = "wire",
            MergeDuplicateInteractions = merge,
            FoldUnknownTestsInto = fold ? new UnknownTestFold("Traffic outside any test") : null,
            DropUnattributed = drop is null ? null : r => { var d = drop(r); asked.Add($"{r.Type[..3]} {r.RequestResponseId}{(d ? " -> drop" : "")}"); return d; },
        });
    }
    finally { Console.SetOut(stdout); }

    Console.WriteLine($"== {name}. {what}");
    if (drop is not null)
        Console.WriteLine($"  asked: {(asked.Count == 0 ? "nothing" : string.Join(" | ", asked))}");
    foreach (var d in result.Diagnostics.Where(d => d.Kind is not DiagnosticKind.ResultDefaulted))
        Console.WriteLine($"  {d}");
    var data = Path.Combine(options.ReportsFolderPath, "TestRunReport.json");
    if (!File.Exists(data))
    {
        Console.WriteLine($"  no report was written (IngestResult.Generated = {result.Generated}, scenarios = {result.ScenarioCount})");
        return;
    }
    using var report = JsonDocument.Parse(File.ReadAllText(data));
    foreach (var s in report.RootElement.GetProperty("features").EnumerateArray().SelectMany(f => f.GetProperty("scenarios").EnumerateArray()))
    {
        var held = s.TryGetProperty("httpInteractions", out var i) ? i.EnumerateArray().Select(x => $"{x.GetProperty("type").GetString()![..3]} {x.GetProperty("uri").GetString()}").ToArray() : [];
        Console.WriteLine($"  [{s.GetProperty("id").GetString()}] {(held.Length == 0 ? "no calls" : string.Join(" | ", held))}");
    }
}

bool Db(InteractionRecord r) => r.ServiceName == "Database";
TestRunRecord[] two = [Start("t1", 0, "cust-1"), Start("t2", 0.1, "cust-1", "cust-2"), End("t1", 1), End("t2", 1.1)];
var warm = Call("warm", "db://orders?warm-up", -1, -0.99);
var contested = Call("contested", "db://orders?customer=cust-1", 0.5, 0.51);
var overlap = Call("overlap", "db://orders?health", 0.6, 0.61);

Run("a", "the issue's shape: start-up, contested, and a call in two windows no test claims; the wiki's predicate", two, [.. warm, .. contested, .. overlap], Db);
Run("b", "the same, nothing dropped: where a contested call goes when the host keeps it", two, [.. warm, .. contested, .. overlap], null);
Run("c", "the same with no fold", two, [.. warm, .. contested, .. overlap], null, fold: false);

// The issue's workaround: the test windows worked out inside the predicate, from the record's own timestamp.
var windows = IngestAttribution.BuildWindows(two);
bool OutsideByItself(InteractionRecord r) => Db(r) && !windows.Any(w => r.Timestamp >= w.Start && r.Timestamp <= w.End);
Run("d", "the workaround, one record at a time: a contested call answered after both tests ended", two, Call("slow", "db://orders?customer=cust-1", 1.0, 1.4), OutsideByItself);

Run("e", "claims on, window pass off: a call inside one window that no claim matches", two, Call("one", "db://orders?customer=cust-9", 1.05, 1.06), Db, window: false);
Run("f", "a test that never reported its end: its call after the last record seen of it", [Start("t1", 0, "cust-1"), Step("t1", 0.2, "the orders are listed")], Call("late", "db://orders?customer=cust-1", 0.5, 0.51), Db);
Run("g", "one worker: a call made just after its test ended", [Start("t1", 0, "cust-1"), End("t1", 1), Start("t2", 2), End("t2", 3)], Call("after", "db://orders?customer=cust-1", 1.05, 1.06), Db);
Run("h", "a call naming a test the tests file does not hold, inside two windows", two, Call("stranger", "db://orders?customer=cust-1", 0.5, 0.51, testId: "t99"), Db);
Run("i", "wire and span views of one contested call, neither naming its test, merged", two,
    [.. Call("w", "db://x/orders", 0.5, 0.51, capturedBy: "wire", body: "cust-1"), .. Call("s", "db://x/orders", 0.5, 0.51, capturedBy: "span", span: "00f067aa0ba902b7")], Db, merge: true);
Run("j", "a predicate that says yes to the response alone: the request goes too", two, contested, r => Db(r) && r.Type == "Response");
Run("k", "no tests records at all", [], contested, Db);
Run("l", "InnermostWins: the contested call is placed, so nothing is asked", two, contested, Db, mode: WindowAttributionMode.InnermostWins);
