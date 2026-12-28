// One test run per process, as a test host ends one: it logs its calls and writes the standard reports.
// Built against the published package, so what it writes is what a consumer's run writes.
//
//   run <reports folder> [--suite NAME] [--run-id ID] [--at 2026-12-01T10:00:00Z] [--plain] [--no-merge-data] <scenario>...
//
// A scenario is  name|result|milliseconds|calls  where result is pass or fail and calls is a comma list of
// METHOD:path:service, one call each: "Place order|fail|120|GET:/menu:Menu,POST:/orders:Orders".
#:package Kronikol@5.35.2
#:property PublishAot=false
#:property Nullable=enable

using System.Globalization;
using System.Net;
using Kronikol;
using Kronikol.Reports;
using Kronikol.Tracking;

var folder = args[0];
string suite = "Shop.Tests";
string? runId = null;
var at = DateTime.UtcNow;
var plain = false;
var mergeable = true;
var specs = new List<string>();
for (var i = 1; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--suite": suite = args[++i]; break;
        case "--run-id": runId = args[++i]; break;
        case "--at": at = DateTime.Parse(args[++i], CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal); break;
        case "--plain": plain = true; break;
        case "--no-merge-data": mergeable = false; break;
        default: specs.Add(args[i]); break;
    }
}

var scenarios = new List<Scenario>();
var clock = new DateTimeOffset(at).AddSeconds(-30);
foreach (var spec in specs)
{
    var parts = spec.Split('|');
    var name = parts[0];
    var id = Guid.NewGuid().ToString("N");
    var failed = parts[1] == "fail";
    foreach (var call in parts.Length > 3 && parts[3].Length > 0 ? parts[3].Split(',') : [])
    {
        var bits = call.Split(':');
        var uri = new Uri("http://" + bits[2].ToLowerInvariant() + bits[1]);
        var (trace, request) = (Guid.NewGuid(), Guid.NewGuid());
        RequestResponseLogger.Log(new RequestResponseLog(name, id, new HttpMethod(bits[0]), "", uri, [], bits[2], "Shop Api",
            RequestResponseType.Request, trace, request, false) { Timestamp = clock });
        RequestResponseLogger.Log(new RequestResponseLog(name, id, new HttpMethod(bits[0]), "", uri, [], bits[2], "Shop Api",
            RequestResponseType.Response, trace, request, false, HttpStatusCode.OK) { Timestamp = clock.AddMilliseconds(5) });
        clock = clock.AddMilliseconds(10);
    }
    scenarios.Add(new Scenario
    {
        Id = id,
        DisplayName = name,
        Duration = TimeSpan.FromMilliseconds(int.Parse(parts[2], CultureInfo.InvariantCulture)),
        Result = failed ? ExecutionResult.Failed : ExecutionResult.Passed,
        ErrorMessage = failed ? "Expected 201 but found 500" : null,
    });
}

ReportGenerator.CreateStandardReportsWithDiagrams(
    [new Feature { DisplayName = "Orders", Scenarios = [.. scenarios] }], at.AddSeconds(-30), at,
    new ReportConfigurationOptions
    {
        ReportsFolderPath = folder,
        SuiteName = suite,
        HistoryRunId = runId,
        GenerateMergeableData = mergeable,
        CompressTestRunReport = !plain,
        PlantUmlRendering = PlantUmlRendering.BrowserJs,
        GenerateComponentDiagram = false,
        GenerateSpecificationsReport = false,
        GenerateSpecificationsData = false,
        WriteRunSummaryToConsole = false,
    });
