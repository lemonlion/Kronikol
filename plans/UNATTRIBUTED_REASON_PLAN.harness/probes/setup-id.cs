#:package Kronikol@5.35.2
#:property PublishAot=false
// The stack's start-up kept by SetupWindow, under a scenario id that is also the id the tap stamps on calls it cannot name
// (WindowAttributionFallbackId). Two calls: the start-up's, and one two tests ran beside. Each case with the ids apart, then the same.
using System.Text.Json;
using Kronikol.Ingestion;
using Kronikol.Reports;

Environment.SetEnvironmentVariable("KRONIKOL_HISTORY", "off");
var root = args[0];
var t0 = new DateTimeOffset(2026, 1, 1, 10, 0, 0, TimeSpan.Zero);
var stdout = Console.Out;
DateTimeOffset At(double s) => t0.AddMilliseconds(s * 1000);
InteractionRecord[] Call(string pair, string about, double from) =>
[
    new() { Type = "Request", Method = "GET", Uri = $"db://orders/all?{about}", ServiceName = "Database", CallerName = "orders-api", TestId = "session", TestName = "session", RequestResponseId = pair, Timestamp = At(from) },
    new() { Type = "Response", Method = "GET", Uri = $"db://orders/all?{about}", ServiceName = "Database", CallerName = "orders-api", TestId = "session", TestName = "session", RequestResponseId = pair, Timestamp = At(from + 0.01), StatusCode = "OK" },
];

foreach (var (name, drop, fold) in new[] { ("a filter that takes the tap's calls, no fold", true, false), ("a filter that takes the tap's calls, and a fold", true, true), ("no filter, no fold", false, false), ("no filter, a fold", false, true) })
foreach (var id in new[] { "stack-start-up", "session" })
{
    var asked = new List<string>();
    var options = IngestPipeline.DefaultOptions();
    options.ReportsFolderPath = Path.Combine(root, $"{(drop ? "drop" : "keep")}-{(fold ? "fold" : "nofold")}-{id}");
    options.CompressTestRunReport = false;
    options.GenerateComponentDiagram = false;
    Console.SetOut(TextWriter.Null);
    var result = IngestPipeline.Run(new IngestRequest
    {
        Interactions = [.. Call("start-up", "warm-up", -60), .. Call("beside", "health", 0.5)],
        TestRecords =
        [
            new TestRunRecord { Event = "start", TestId = "t1", TestName = "t1", Timestamp = At(0) }, new TestRunRecord { Event = "end", TestId = "t1", Status = "passed", Timestamp = At(1) },
            new TestRunRecord { Event = "start", TestId = "t2", TestName = "t2", Timestamp = At(0.1) }, new TestRunRecord { Event = "end", TestId = "t2", Status = "passed", Timestamp = At(1.1) },
        ],
        Options = options, AttributeByTestWindow = true, WindowAttribution = WindowAttributionMode.ExclusiveOnly, WindowAttributionFallbackId = "session",
        SetupWindow = new SetupWindow(At(-90), At(-30), ScenarioId: id),
        FoldUnknownTestsInto = fold ? new UnknownTestFold("Traffic no test was given") : null,
        DropUnattributed = drop ? r => { asked.Add($"{r.Type[..3]} {r.RequestResponseId}"); return r.ServiceName == "Database"; } : null,
    });
    Console.SetOut(stdout);
    Console.WriteLine($"== {name}; the start-up's id is \"{id}\"{(id == "session" ? ", the tap's fallback id" : "")}");
    if (drop)
        Console.WriteLine($"  asked: {(asked.Count == 0 ? "nothing" : string.Join(" | ", asked))}");
    Console.WriteLine($"  SetupRecords = {result.SetupRecords}");
    foreach (var d in result.Diagnostics.Where(d => d.Kind is DiagnosticKind.DroppedUnattributed or DiagnosticKind.UnattributedInteractions))
        Console.WriteLine($"  {d}");
    using var report = JsonDocument.Parse(File.ReadAllText(Path.Combine(options.ReportsFolderPath, "TestRunReport.json")));
    foreach (var s in report.RootElement.GetProperty("features").EnumerateArray().SelectMany(f => f.GetProperty("scenarios").EnumerateArray()))
    {
        var held = s.TryGetProperty("httpInteractions", out var i) ? i.EnumerateArray().Where(x => x.GetProperty("type").GetString() == "Request").Select(x => x.GetProperty("uri").GetString()!.Split('?')[1]).ToArray() : [];
        Console.WriteLine($"  [{s.GetProperty("id").GetString()}] {(held.Length == 0 ? "no calls" : string.Join(", ", held))}");
    }
}
