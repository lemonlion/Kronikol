#:package Kronikol@4.26.9
#:property PublishAot=false
// One call, a request and its response, made inside two overlapping test windows by a capturer that can't name its test.
using Kronikol.Ingestion;

Environment.SetEnvironmentVariable("KRONIKOL_HISTORY", "off");
var dir = args[0];
var tests = Path.Combine(dir, "tests.ndjson");
var calls = Path.Combine(dir, "calls.ndjson");
File.WriteAllLines(tests,
[
    """{"event":"start","testId":"t1","testName":"Lists orders","feature":"Orders","timestamp":"2026-01-01T10:00:00.000Z"}""",
    """{"event":"start","testId":"t2","testName":"Shows an order","feature":"Orders","timestamp":"2026-01-01T10:00:00.100Z"}""",
    """{"event":"end","testId":"t1","status":"passed","durationMs":1000,"timestamp":"2026-01-01T10:00:01.000Z"}""",
    """{"event":"end","testId":"t2","status":"passed","durationMs":1000,"timestamp":"2026-01-01T10:00:01.100Z"}""",
]);
File.WriteAllLines(calls,
[
    """{"type":"Request","testId":"wire","testName":"wire","requestResponseId":"a","method":"GET","uri":"db://orders","serviceName":"Database","callerName":"orders-api","timestamp":"2026-01-01T10:00:00.500Z"}""",
    """{"type":"Response","testId":"wire","testName":"wire","requestResponseId":"a","method":"GET","uri":"db://orders","serviceName":"Database","callerName":"orders-api","statusCode":"OK","timestamp":"2026-01-01T10:00:00.510Z"}""",
]);

var options = IngestPipeline.DefaultOptions();
options.ReportsFolderPath = Path.Combine(dir, "out");
var result = IngestPipeline.Run(new IngestRequest
{
    InteractionFiles = [calls],
    TestsFile = tests,
    Options = options,
    AttributeByTestWindow = true,
    WindowAttribution = WindowAttributionMode.ExclusiveOnly,
    WindowAttributionFallbackId = "wire",
});
foreach (var diagnostic in result.Diagnostics.Where(d => d.ToString().Contains("attributed") || d.ToString().Contains("ExclusiveOnly")))
    Console.WriteLine(diagnostic);
