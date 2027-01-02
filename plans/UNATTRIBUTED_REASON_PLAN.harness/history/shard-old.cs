#:package Kronikol@5.16.0
#:property PublishAot=false
// The other shard of the same runs, still on 5.16.0, whose history rule is 7: a pipeline part way through an upgrade.
using Kronikol.History;
using Kronikol.Ingestion;

var root = args[0];
var count = int.Parse(args[1]);
Environment.SetEnvironmentVariable("KRONIKOL_HISTORY", null);
var stdout = Console.Out;
for (var n = 0; n < count; n++)
{
    var t0 = new DateTimeOffset(2026, 1, 1, 10, 0, 0, TimeSpan.Zero).AddHours(n);
    DateTimeOffset At(double s) => t0.AddMilliseconds(s * 1000);
    InteractionRecord Rec(string type, double s, string? status = null) => new()
    {
        Type = type, Method = "GET", Uri = "http://orders-api/health", ServiceName = "orders-api", CallerName = "browser", TestId = "t9", TestName = "t9",
        RequestResponseId = $"h-{n}", Timestamp = At(s), StatusCode = status,
    };
    var options = IngestPipeline.DefaultOptions();
    options.ReportsFolderPath = Path.Combine(root, $"run{n}");
    options.GenerateComponentDiagram = false;
    options.HistoryFilePath = Path.Combine(root, "none", "history.jsonl");
    options.WriteHistoryLedger = false;
    options.SuiteName = "orders";
    options.HistoryRunId = $"run-{n}";
    Console.SetOut(TextWriter.Null);
    IngestPipeline.Run(new IngestRequest
    {
        Interactions = [Rec("Request", 0.4), Rec("Response", 0.6, "200")],
        TestRecords =
        [
            new TestRunRecord { Event = "start", TestId = "t9", TestName = "Reports its health", Feature = "Health", Timestamp = At(0) },
            new TestRunRecord { Event = "end", TestId = "t9", Status = "passed", Timestamp = At(1) },
        ],
        Options = options,
    });
    Console.SetOut(stdout);
    var run = HistoryJson.ParseFragment(File.ReadAllText(Path.Combine(root, $"run{n}", HistoryFormat.FragmentFileName))).Run;
    Console.WriteLine($"run {n}: rule {run.ShapeVersion}, suite {run.Suite}");
}
