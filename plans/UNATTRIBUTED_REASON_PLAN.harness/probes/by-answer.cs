#:package Kronikol@5.37.0
#:property PublishAot=false
// Probes m and n of section 2.3: one call whose request names nobody's data and whose answer holds a customer two running tests claim,
// made while both ran (m) and before either began (n), beside one whose request names it.
using Kronikol.Ingestion;
using Kronikol.Reports;

Environment.SetEnvironmentVariable("KRONIKOL_HISTORY", "off");
var t0 = new DateTimeOffset(2026, 1, 1, 10, 0, 0, TimeSpan.Zero);
TestRunRecord[] tests =
[
    new() { Event = "start", TestId = "t1", TestName = "Lists orders", Timestamp = t0, Claims = ["cust-1"] },
    new() { Event = "start", TestId = "t2", TestName = "Every customer's orders list", Timestamp = t0.AddSeconds(0.1), Claims = ["cust-1", "cust-2"] },
    new() { Event = "end", TestId = "t1", Status = "passed", Timestamp = t0.AddSeconds(1) },
    new() { Event = "end", TestId = "t2", Status = "passed", Timestamp = t0.AddSeconds(1.1) },
];
InteractionRecord Half(string type, double at, string? content) => new()
{
    Type = type, Method = "Find", Uri = "db://orders/all", ServiceName = "Database", CallerName = "orders-api", TestId = "wire", RequestResponseId = "c",
    Timestamp = t0.AddSeconds(at), Content = content, StatusCode = type == "Response" ? "OK" : null,
};
foreach (var (name, call) in new[]
{
    ("beside them: the request names cust-1", new[] { Half("Request", 0.5, "cust-1"), Half("Response", 0.51, null) }),
    ("m: every order, asked for while both ran; the answer holds cust-1", [Half("Request", 0.5, null), Half("Response", 0.51, "cust-1")]),
    ("n: every order, asked for before either began; the answer holds cust-1", [Half("Request", -1, null), Half("Response", 0.5, "cust-1")]),
})
{
    var asked = new List<string>();
    var (stdout, options) = (Console.Out, IngestPipeline.DefaultOptions());
    options.ReportsFolderPath = Path.Combine(args[0], "r");
    options.GenerateComponentDiagram = false;
    Console.SetOut(TextWriter.Null);
    var result = IngestPipeline.Run(new IngestRequest
    {
        Interactions = call, TestRecords = tests, Options = options, AttributeByClaims = true, AttributeByTestWindow = true,
        WindowAttribution = WindowAttributionMode.ExclusiveOnly, WindowAttributionFallbackId = "wire",
        DropUnattributed = r => { asked.Add(r.Type); return false; },
    });
    Console.SetOut(stdout);
    Console.WriteLine($"-- {name}\n   asked about: {string.Join(", ", asked)}");
    foreach (var entry in result.Diagnostics.Where(d => d.Message.Contains("interaction record(s)", StringComparison.Ordinal)))
        Console.WriteLine($"   {entry.Kind}: {entry.Message}");
}
