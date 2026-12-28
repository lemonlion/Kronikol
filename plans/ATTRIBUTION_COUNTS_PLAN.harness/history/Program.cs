// What history says of a contested call the first time a suite runs on #179's change. One capture: a call whose request names two running
// tests' data and whose reply names the first test's alone. usage: history <report folder> <ledger> <run id> <innermost|exclusive|folded|dropped>
using Kronikol;
using Kronikol.Ingestion;

var (report, ledger, run, how) = (args[0], args[1], args[2], args[3]);
if (!File.Exists(ledger))
{
    Directory.CreateDirectory(Path.GetDirectoryName(ledger)!);
    File.WriteAllText(ledger, "");
}

DateTimeOffset At(int ms) => new DateTimeOffset(2026, 1, 1, 10, 0, 0, TimeSpan.Zero).AddMilliseconds(ms);
InteractionRecord Rec(string type, string pair, int ms, string test, string content) => new()
{
    Type = type, Method = "Find", Uri = "db://orders", ServiceName = "Database", CallerName = "orders-api", TestId = test, Content = content,
    RequestResponseId = pair, StatusCode = type == "Response" ? "OK" : null, Timestamp = At(ms),
};

var options = IngestPipeline.DefaultOptions();
options.ReportsFolderPath = report;
options.HistoryFilePath = ledger;
options.HistoryRunId = run;
options.SuiteName = "contested";
options.GenerateComponentDiagram = false;
var result = IngestPipeline.Run(new IngestRequest
{
    Interactions =
    [
        Rec("Request", "a", 200, "t1", "{}"), Rec("Response", "a", 210, "t1", "[]"),
        Rec("Request", "c", 300, "wire", """{"ids":["cust-1","cust-2"]}"""), Rec("Response", "c", 310, "wire", """[{"id":"cust-1"}]"""),
    ],
    TestRecords =
    [
        new() { Event = "start", TestId = "t1", TestName = "Lists orders", Feature = "Orders", Timestamp = At(0), Claims = ["cust-1"] },
        new() { Event = "start", TestId = "t2", TestName = "Shows an order", Feature = "Orders", Timestamp = At(100), Claims = ["cust-2"] },
        new() { Event = "end", TestId = "t1", Status = "passed", Timestamp = At(1000) },
        new() { Event = "end", TestId = "t2", Status = "passed", Timestamp = At(1100) },
    ],
    Options = options,
    AttributeByClaims = true,
    AttributeByTestWindow = true,
    WindowAttribution = how == "innermost" ? WindowAttributionMode.InnermostWins : WindowAttributionMode.ExclusiveOnly,
    WindowAttributionFallbackId = "wire",
    FoldUnknownTestsInto = how == "folded" ? new UnknownTestFold("Traffic outside any test") : null,
    DropUnattributed = how == "dropped" ? _ => true : null,
});
Console.WriteLine($"{typeof(IngestPipeline).Assembly.GetName().Version?.ToString(3)} {how} {run}: {result.Diagnostics.Count} diagnostics");
