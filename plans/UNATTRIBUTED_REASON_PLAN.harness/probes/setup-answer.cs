#:package Kronikol@5.37.0
#:property PublishAot=false
// A start-up call that is answered once a test is running, with data that test claims: a seeder reads every customer back as the first
// test begins. SetupWindow keeps it, under an id of its own and then under the id the tap stamps on calls it cannot name.
using Kronikol.Ingestion;
using Kronikol.Reports;
using Kronikol.Tracking;

Environment.SetEnvironmentVariable("KRONIKOL_HISTORY", "off");
var root = args[0];
var t0 = new DateTimeOffset(2026, 1, 1, 10, 0, 0, TimeSpan.Zero);
var stdout = Console.Out;
DateTimeOffset At(double s) => t0.AddMilliseconds(s * 1000);
InteractionRecord Half(string type, double at, string? content) => new()
{
    Type = type, Method = "GET", Uri = "db://customers/all", ServiceName = "Database", CallerName = "seeder", TestId = "session", TestName = "session",
    RequestResponseId = "seed", Timestamp = At(at), Content = content, StatusCode = type == "Response" ? "OK" : null,
};

Console.WriteLine($"Kronikol {typeof(IngestPipeline).Assembly.GetName().Version?.ToString(3)}");
foreach (var mode in new[] { WindowAttributionMode.InnermostWins, WindowAttributionMode.ExclusiveOnly })
foreach (var claimants in new[] { 1, 2 })
foreach (var id in new[] { "stack-start-up", "session" })
{
    var options = IngestPipeline.DefaultOptions();
    options.ReportsFolderPath = Path.Combine(root, $"{mode}-{claimants}-{id}");
    options.GenerateComponentDiagram = false;
    Console.SetOut(TextWriter.Null);
    var result = IngestPipeline.Run(new IngestRequest
    {
        Interactions = [Half("Request", -1, null), Half("Response", 0.5, "cust-1")],
        TestRecords =
        [
            new TestRunRecord { Event = "start", TestId = "t1", TestName = "t1", Timestamp = At(0), Claims = ["cust-1"] }, new TestRunRecord { Event = "end", TestId = "t1", Status = "passed", Timestamp = At(1) },
            new TestRunRecord { Event = "start", TestId = "t2", TestName = "t2", Timestamp = At(0.1), Claims = claimants == 2 ? ["cust-1"] : ["cust-2"] }, new TestRunRecord { Event = "end", TestId = "t2", Status = "passed", Timestamp = At(1.1) },
        ],
        Options = options, AttributeByClaims = true, AttributeByTestWindow = true, WindowAttribution = mode, WindowAttributionFallbackId = "session",
        SetupWindow = new SetupWindow(At(-5), At(-0.5), ScenarioId: id),
    });
    Console.SetOut(stdout);
    Console.WriteLine($"== {mode}, claimed by {claimants}; the start-up's id is \"{id}\"{(id == "session" ? ", the tap's fallback id" : "")}");
    Console.WriteLine("  " + string.Join(" | ", RequestResponseLogger.RequestAndResponseLogs.Where(l => !l.IsDiagramMarker).Select(l => $"{l.Type} under {l.TestId}")));
    foreach (var d in result.Diagnostics.Where(d => d.Message.Contains("interaction record(s)", StringComparison.Ordinal)))
        Console.WriteLine($"  {d}");
}
