#:project ../proto/r3/src/Kronikol/Kronikol.csproj
#:property PublishAot=false
// 521 contested calls on the prototype: what the two lines read, for the query's cuts.
using Kronikol.Ingestion;
var t0 = new DateTimeOffset(2026, 1, 1, 10, 0, 0, TimeSpan.Zero);
Environment.SetEnvironmentVariable("KRONIKOL_HISTORY", "off");
foreach (var drop in new[] { true, false })
{
    var options = IngestPipeline.DefaultOptions();
    options.ReportsFolderPath = Path.Combine(args[0], drop ? "dropped" : "kept");
    options.GenerateComponentDiagram = false;
    var calls = Enumerable.Range(0, 521).SelectMany(i => new[] { "Request", "Response" }.Select(type => new InteractionRecord
    {
        Type = type, Method = "GET", Uri = "db://orders?customer=cust-1", ServiceName = "Database", CallerName = "orders-api", TestId = "wire", RequestResponseId = $"p{i}",
        Timestamp = t0.AddMilliseconds(500 + i), StatusCode = type == "Response" ? "OK" : null,
    })).ToArray();
    var result = IngestPipeline.Run(new IngestRequest
    {
        Interactions = calls,
        TestRecords =
        [
            new TestRunRecord { Event = "start", TestId = "t1", TestName = "Lists orders", Timestamp = t0, Claims = ["cust-1"] }, new TestRunRecord { Event = "end", TestId = "t1", Status = "passed", Timestamp = t0.AddSeconds(9) },
            new TestRunRecord { Event = "start", TestId = "t2", TestName = "Every customer", Timestamp = t0, Claims = ["cust-1"] }, new TestRunRecord { Event = "end", TestId = "t2", Status = "passed", Timestamp = t0.AddSeconds(9) },
        ],
        Options = options, AttributeByClaims = true, AttributeByTestWindow = true, WindowAttribution = WindowAttributionMode.ExclusiveOnly, WindowAttributionFallbackId = "wire",
        FoldUnknownTestsInto = new UnknownTestFold("Traffic no test was given"), DropUnattributed = drop ? r => r.ServiceName == "Database" : null,
    });
    foreach (var d in result.Diagnostics) Console.WriteLine($"{(drop ? "dropped" : "kept")}: {d}");
}
