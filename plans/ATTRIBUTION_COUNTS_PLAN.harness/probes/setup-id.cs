#:package Kronikol@5.35.2
#:property PublishAot=false
// A stack's start-up kept in a scenario whose id is the capturer's fallback id. The docs of IngestRequest.SetupWindow say its
// calls "are not folded and never reach DropUnattributed"; the fold's id and a test's id are refused for it, the fallback id is not.
using Kronikol.Ingestion;
using Kronikol.Tracking;

Environment.SetEnvironmentVariable("KRONIKOL_HISTORY", "off");
var t0 = new DateTimeOffset(2026, 1, 1, 10, 0, 0, TimeSpan.Zero);
InteractionRecord Rec(string type, double at) => new()
{
    Type = type, RequestResponseId = "warm", Uri = "http://db/warm-up", ServiceName = "db", CallerName = "api", Method = "GET",
    TestId = "wire", Timestamp = t0.AddSeconds(at), StatusCode = type == "Response" ? "OK" : null,
};
foreach (var id in new[] { "stack-start-up", "wire" })
{
    var asked = 0;
    var options = IngestPipeline.DefaultOptions();
    options.ReportsFolderPath = Path.Combine(args[0], id);
    var saved = Console.Out; Console.SetOut(TextWriter.Null);
    var result = IngestPipeline.Run(new IngestRequest
    {
        Interactions = [Rec("Request", -60), Rec("Response", -59.9)],
        TestRecords = [
            new() { Event = "start", TestId = "t1", TestName = "Lists orders", Timestamp = t0 },
            new() { Event = "end", TestId = "t1", Status = "passed", Timestamp = t0.AddSeconds(5) }],
        Options = options, AttributeByTestWindow = true, WindowAttributionFallbackId = "wire",
        SetupWindow = new SetupWindow(t0.AddSeconds(-90), t0.AddSeconds(-30), ScenarioId: id),
        DropUnattributed = _ => { asked++; return true; },
    });
    Console.SetOut(saved);
    Console.WriteLine($"scenario id \"{id}\": kept {result.SetupRecords}, the predicate was asked {asked} time(s), scenarios {string.Join(", ", result.Features.SelectMany(f => f.Scenarios).Select(s => s.Id))}");
    foreach (var d in result.Diagnostics) Console.WriteLine($"   {d}");
}
