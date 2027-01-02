#:package Kronikol@4.31.0
#:property PublishAot=false
// A test that claims its customer, a test that roams over the same customer's data and claims it too, and two database
// calls: one made while both tests ran, naming that customer, and one made before either started (start-up traffic).
// DropUnattributed drops the database's unattributed records, as a host does to keep start-up noise out of the report.
using System.Reflection;
using Kronikol.Ingestion;

Environment.SetEnvironmentVariable("KRONIKOL_HISTORY", "off");
var dir = args[0];
var tests = Path.Combine(dir, "tests.ndjson");
var calls = Path.Combine(dir, "calls.ndjson");
File.WriteAllLines(tests,
[
    """{"event":"start","testId":"t1","testName":"Lists orders","feature":"Orders","timestamp":"2026-01-01T10:00:00.000Z","claims":["cust-1"]}""",
    """{"event":"start","testId":"t2","testName":"Every customer's orders list","feature":"Orders","timestamp":"2026-01-01T10:00:00.100Z","claims":["cust-1","cust-2"]}""",
    """{"event":"end","testId":"t1","status":"passed","durationMs":1000,"timestamp":"2026-01-01T10:00:01.000Z"}""",
    """{"event":"end","testId":"t2","status":"passed","durationMs":1000,"timestamp":"2026-01-01T10:00:01.100Z"}""",
]);
File.WriteAllLines(calls,
[
    // Start-up traffic, before any test.
    """{"type":"Request","testId":"wire","testName":"wire","requestResponseId":"a","method":"GET","uri":"db://orders?warm-up","serviceName":"Database","callerName":"orders-api","timestamp":"2026-01-01T09:59:59.000Z"}""",
    """{"type":"Response","testId":"wire","testName":"wire","requestResponseId":"a","method":"GET","uri":"db://orders?warm-up","serviceName":"Database","callerName":"orders-api","statusCode":"OK","timestamp":"2026-01-01T09:59:59.010Z"}""",
    // A test's own call, made while both tests ran: both claim cust-1.
    """{"type":"Request","testId":"wire","testName":"wire","requestResponseId":"b","method":"GET","uri":"db://orders?customer=cust-1","serviceName":"Database","callerName":"orders-api","timestamp":"2026-01-01T10:00:00.500Z"}""",
    """{"type":"Response","testId":"wire","testName":"wire","requestResponseId":"b","method":"GET","uri":"db://orders?customer=cust-1","serviceName":"Database","callerName":"orders-api","statusCode":"OK","timestamp":"2026-01-01T10:00:00.510Z"}""",
]);

var seen = new List<string>();
var options = IngestPipeline.DefaultOptions();
options.ReportsFolderPath = Path.Combine(dir, "out");
var result = IngestPipeline.Run(new IngestRequest
{
    InteractionFiles = [calls],
    TestsFile = tests,
    Options = options,
    AttributeByClaims = true,
    AttributeByTestWindow = true,
    WindowAttribution = WindowAttributionMode.ExclusiveOnly,
    WindowAttributionFallbackId = "wire",
    DropOutsideRunWindow = false,
    DropUnattributed = record =>
    {
        // Everything the predicate is given to tell the two calls apart.
        var fields = typeof(InteractionRecord).GetProperties(BindingFlags.Instance | BindingFlags.Public)
            .Where(p => p.Name is not ("Content" or "Headers"))
            .Select(p => $"{p.Name}={p.GetValue(record)}");
        seen.Add($"{record.Type} {record.Uri}: {string.Join(", ", fields)}");
        return record.ServiceName == "Database";
    },
});
Console.WriteLine("The predicate was asked about:");
foreach (var line in seen)
    Console.WriteLine($"  {line}");
Console.WriteLine($"diagnostics: {result.Diagnostics.Count}");
foreach (var diagnostic in result.Diagnostics)
    Console.WriteLine($"  {diagnostic}");
using var report = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(dir, "out", "TestRunReport.json")));
foreach (var scenario in report.RootElement.GetProperty("features").EnumerateArray().SelectMany(f => f.GetProperty("scenarios").EnumerateArray()))
    Console.WriteLine($"{scenario.GetProperty("id")}: {scenario.GetProperty("httpInteractions").GetArrayLength()} interaction record(s)");
