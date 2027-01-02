#:project ../proto/r3/src/Kronikol/Kronikol.csproj
#:property PublishAot=false
// The shard on the R3 prototype. S = the sweep runs beside the test in this run, so its Redis call is contested; - = after it.
// Writes each run's fragment only: `kronikol history record` folds it with the other shard's.
using Kronikol.History;
using Kronikol.Ingestion;
using Kronikol.Reports;

var root = args[0];
var runs = args[1];
var extra = args.Length > 2 ? int.Parse(args[2]) : 0;
Environment.SetEnvironmentVariable("KRONIKOL_HISTORY", null);
var stdout = Console.Out;
for (var n = 0; n < runs.Length; n++)
{
    var t0 = new DateTimeOffset(2026, 1, 1, 10, 0, 0, TimeSpan.Zero).AddHours(n);
    DateTimeOffset At(double s) => t0.AddMilliseconds(s * 1000);
    var beside = runs[n] == 'S';
    InteractionRecord Rec(string type, string pair, string test, string uri, string service, string caller, double s, string? status = null) => new()
    {
        Type = type, Method = "GET", Uri = uri, ServiceName = service, CallerName = caller, TestId = test, TestName = test,
        RequestResponseId = $"{pair}-{n}", Timestamp = At(s), StatusCode = status,
    };
    var options = IngestPipeline.DefaultOptions();
    options.ReportsFolderPath = Path.Combine(root, $"run{n}");
    options.GenerateComponentDiagram = false;
    options.HistoryFilePath = Path.Combine(root, "none", "history.jsonl");
    options.WriteHistoryLedger = false;
    options.SuiteName = "orders";
    options.HistoryRunId = $"run-{n}";
    // Scenarios that nothing contests, to see what one contested scenario costs the rest of the run.
    var others = Enumerable.Range(0, extra).ToArray();
    Console.SetOut(TextWriter.Null);
    IngestPipeline.Run(new IngestRequest
    {
        Interactions =
        [
            Rec("Request", "http", "t1", "http://orders-api/orders", "orders-api", "browser", 0.40), Rec("Response", "http", "t1", "http://orders-api/orders", "orders-api", "browser", 0.60, "200"),
            Rec("Request", "redis", "wire", "redis:///orders:cust-1", "redis", "orders-api", 0.50), Rec("Response", "redis", "wire", "redis:///orders:cust-1", "redis", "orders-api", 0.51, "OK"),
            .. others.SelectMany(i => new[] { Rec("Request", $"o{i}", $"x{i}", $"http://orders-api/orders/lines-{(char)('a' + i % 26)}", "orders-api", "browser", 10 + i), Rec("Response", $"o{i}", $"x{i}", $"http://orders-api/orders/lines-{(char)('a' + i % 26)}", "orders-api", "browser", 10.1 + i, "200") }),
        ],
        TestRecords =
        [
            new TestRunRecord { Event = "start", TestId = "t1", TestName = "Lists orders", Feature = "Orders", Timestamp = At(0), Claims = ["cust-1"] },
            new TestRunRecord { Event = "end", TestId = "t1", Status = "passed", Timestamp = At(1) },
            new TestRunRecord { Event = "start", TestId = "t2", TestName = "Every customer's orders list", Feature = "Orders", Timestamp = At(beside ? 0.1 : 2), Claims = ["cust-1", "cust-2"] },
            new TestRunRecord { Event = "end", TestId = "t2", Status = "passed", Timestamp = At(beside ? 1.1 : 3) },
            .. others.SelectMany(i => new[] { new TestRunRecord { Event = "start", TestId = $"x{i}", TestName = $"Orders case {i}", Feature = "Orders", Timestamp = At(9.95 + i) }, new TestRunRecord { Event = "end", TestId = $"x{i}", Status = "passed", Timestamp = At(10.5 + i) } }),
        ],
        Options = options, AttributeByClaims = true, AttributeByTestWindow = true, WindowAttribution = WindowAttributionMode.ExclusiveOnly,
        WindowAttributionFallbackId = "wire", DropUnattributed = r => r.ServiceName == "redis",
    });
    Console.SetOut(stdout);
    var file = Path.Combine(root, $"run{n}", HistoryFormat.FragmentFileName);
    var fragment = HistoryJson.ParseFragment(File.ReadAllText(file));
    var run = fragment.Run;
    Console.WriteLine($"run {n} {runs[n]}: rule {run.ShapeVersion}, suite {run.Suite}, {new FileInfo(file).Length} bytes; sets [{string.Join(", ", run.ShapeSet!.Take(3).Select(s => s.Length == 0 ? "none" : s))}]; bridges "
        + string.Join("; ", run.Bridge!.Select(b => $"{b.Key}: {(b.Value.ShapeSet is { } set ? $"{set.Count} spelled out, [{string.Join(", ", set.Take(3).Select(s => s.Length == 0 ? "none" : s))}]" : "as the run's own")}")));
}
