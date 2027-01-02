#:project ../proto/r3/src/Kronikol/Kronikol.csproj
#:property PublishAot=false
// The history probe on the R3 prototype. S = the sweep runs beside the test; - = after it; X = after it, and the test really makes
// another call instead (a change the history must still name).
using Kronikol.Ingestion;
using Kronikol.Reports;

var root = args[0];
var ledger = Path.Combine(root, "ledger");
Directory.CreateDirectory(ledger);
Environment.SetEnvironmentVariable("KRONIKOL_HISTORY", null);
var stdout = Console.Out;
var runs = args[1];

for (var n = 0; n < runs.Length; n++)
{
    var t0 = new DateTimeOffset(2026, 1, 1, 10, 0, 0, TimeSpan.Zero).AddHours(n);
    DateTimeOffset At(double s) => t0.AddMilliseconds(s * 1000);
    var beside = runs[n] == 'S';
    var key = runs[n] == 'X' ? "invoices" : "orders";
    InteractionRecord Rec(string type, string pair, string test, string uri, string service, string caller, double s, string? status = null) => new()
    {
        Type = type, Method = "GET", Uri = uri, ServiceName = service, CallerName = caller, TestId = test, TestName = test,
        RequestResponseId = $"{pair}-{n}", Timestamp = At(s), StatusCode = status,
    };
    var options = IngestPipeline.DefaultOptions();
    options.ReportsFolderPath = Path.Combine(root, $"run{n}");
    options.GenerateComponentDiagram = false;
    options.HistoryFilePath = Path.Combine(ledger, "history.jsonl");
    options.WriteHistoryLedger = true;
    options.HistoryRunId = $"run-{n}";
    Console.SetOut(TextWriter.Null);
    var result = IngestPipeline.Run(new IngestRequest
    {
        Interactions =
        [
            Rec("Request", "http", "t1", "http://orders-api/orders", "orders-api", "browser", 0.40), Rec("Response", "http", "t1", "http://orders-api/orders", "orders-api", "browser", 0.60, "200"),
            Rec("Request", "redis", "wire", $"redis:///{key}:cust-1", "redis", "orders-api", 0.50), Rec("Response", "redis", "wire", $"redis:///{key}:cust-1", "redis", "orders-api", 0.51, "OK"),
        ],
        TestRecords =
        [
            new TestRunRecord { Event = "start", TestId = "t1", TestName = "Lists orders", Feature = "Orders", Timestamp = At(0), Claims = ["cust-1"] },
            new TestRunRecord { Event = "end", TestId = "t1", Status = "passed", Timestamp = At(1) },
            new TestRunRecord { Event = "start", TestId = "t2", TestName = "Every customer's orders list", Feature = "Orders", Timestamp = At(beside ? 0.1 : 2), Claims = ["cust-1", "cust-2"] },
            new TestRunRecord { Event = "end", TestId = "t2", Status = "passed", Timestamp = At(beside ? 1.1 : 3) },
        ],
        Options = options, AttributeByClaims = true, AttributeByTestWindow = true, WindowAttribution = WindowAttributionMode.ExclusiveOnly,
        WindowAttributionFallbackId = "wire", DropUnattributed = r => r.ServiceName == "redis",
    });
    Console.SetOut(stdout);
    var marked = string.Join(", ", result.Features.SelectMany(f => f.Scenarios).Select(s => $"{s.Id} {s.ContestedCalls}"));
    Console.WriteLine($"run {n} {runs[n]}: contested calls per test: {marked}; {string.Join(" | ", result.Diagnostics.Where(d => d.Kind == DiagnosticKind.DroppedUnattributed))}");
}
