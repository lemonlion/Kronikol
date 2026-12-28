// What each reader shows of an address that ends in an escaped space, on the published packages.
//   dotnet run --file end-space.cs -- <out folder> <old|new>
// Writes <out>/run/<old|new>/ : a run's own report, compressed and mergeable, plus the plain JSON, XML and YAML forms
//        <out>/feed/<old|new>/calls.ndjson : the same calls through NdjsonInteractionWriter, for `kronikol ingest`
#:package Kronikol@5.35.2
#:property PublishAot=false

using System.Net;
using System.Text;
using Kronikol;
using Kronikol.Constants;
using Kronikol.Ingestion;
using Kronikol.Reports;
using Kronikol.Tracking;

var outRoot = Path.GetFullPath(args[0]);
var which = args[1];
var isNew = which == "new";
var at = new DateTimeOffset(2026, 12, 27, isNew ? 13 : 12, 0, 0, TimeSpan.Zero);
var feedPath = Path.Combine(outRoot, "feed", which, "calls.ndjson");
using var feed = new NdjsonInteractionWriter(feedPath);
var rows = new List<Feature>();

void Call(string id, string name, OneOf<HttpMethod, string> method, string uri, string body, HttpStatusCode status = HttpStatusCode.OK,
    string service = "Svc", string? category = null, string? request = null, UriKind kind = UriKind.Absolute)
{
    var pair = Guid.NewGuid();
    var trace = Guid.NewGuid();
    var parsed = new Uri(uri, kind);
    at = at.AddMilliseconds(3);
    var asked = new RequestResponseLog(name, id, method, request, parsed, [], service, "Caller", RequestResponseType.Request, trace, pair, false,
        DependencyCategory: category) { Timestamp = at };
    var answered = asked with { Type = RequestResponseType.Response, Content = body, StatusCode = status, Timestamp = at.AddMilliseconds(1) };
    foreach (var log in new[] { asked, answered })
    {
        RequestResponseLogger.Log(log);
        feed.Log(log);
    }
}

Scenario Sc(string id, string name, bool fails = false) => new()
{
    Id = id, DisplayName = name, Result = fails ? ExecutionResult.Failed : ExecutionResult.Passed, Duration = TimeSpan.FromSeconds(1),
    ErrorMessage = fails ? "Expected 200 but found 404" : null,
    Steps = [new ScenarioStep { Keyword = "When", Text = "it calls", Status = fails ? ExecutionResult.Failed : ExecutionResult.Passed }],
};

// The issue's four calls, in a failing scenario so Failures.md lists them.
Call("s1", "the four calls of #233", HttpMethod.Get, "http://h/search/foo%20", """{"r":"search/foo-space"}""", HttpStatusCode.NotFound);
Call("s1", "the four calls of #233", HttpMethod.Get, "spanner://p/foo%20", """{"r":"spanner foo-space"}""");
Call("s1", "the four calls of #233", HttpMethod.Get, "http://h/foo%20/bar", """{"r":"foo-space/bar"}""");
Call("s1", "the four calls of #233", HttpMethod.Get, "http://h/q?a=foo%20", """{"r":"q a=foo-space"}""");

// One path with and without the end space in one scenario, the order swapped between the two runs.
void Plain() => Call("s2", "with and without", HttpMethod.Get, "http://h/orders/foo", """{"which":"plain","total":1}""");
void Spaced() => Call("s2", "with and without", HttpMethod.Get, "http://h/orders/foo%20", """{"which":"spaced","error":"no such order"}""", HttpStatusCode.NotFound);
if (isNew) { Spaced(); Plain(); } else { Plain(); Spaced(); }

// The end space appears in the new run alone: a client that began to send it.
Call("s3", "began to send a space", HttpMethod.Get, isNew ? "http://h/stock/7%20" : "http://h/stock/7", isNew ? """{"found":false}""" : """{"found":true}""",
    isNew ? HttpStatusCode.NotFound : HttpStatusCode.OK);

// Controls, and other places an address can end.
Call("s4", "controls", HttpMethod.Get, "http://h/", "{}");
Call("s4", "controls", HttpMethod.Get, "http://h/%20", "{}");
Call("s4", "controls", HttpMethod.Get, "http://h/a%20b", "{}");
Call("s4", "controls", HttpMethod.Get, "http://h/a%20%20", "{}");
Call("s4", "controls", HttpMethod.Get, "http://h/a%2520", "{}");
Call("s4", "controls", HttpMethod.Get, "http://h/caf%C3%A9%20", "{}");
Call("s4", "controls", HttpMethod.Get, "http://h/a?x=1&y=%20", "{}");
Call("s4", "controls", HttpMethod.Get, "http://h/a#frag%20", "{}");
Call("s4", "controls", "Get", "redis://db0/user:7%20", "v", category: DependencyCategories.Redis);
Call("s4", "controls", "Send", "servicebus://orders/sub%20", "m", category: DependencyCategories.ServiceBus);
Call("s4", "controls", HttpMethod.Get, "orders%20", "{}", kind: UriKind.Relative);
Call("s4", "controls", HttpMethod.Get, "orders ", "{}", kind: UriKind.Relative);

// A failing scenario and its passing neighbour, whose one difference is the end space.
Call("s5", "neighbour passes", HttpMethod.Get, "http://h/items/9", """{"item":9}""");
Call("s6", "neighbour fails", HttpMethod.Get, "http://h/items/9%20", """{"error":"not found"}""", HttpStatusCode.NotFound);

// The end space appears in the new run, and the server takes it: one status, one body, one more character.
Call("s7", "a server that takes the space", HttpMethod.Get, isNew ? "http://h/colours/red%20" : "http://h/colours/red", """{"hex":"#f00"}""");

rows.Add(new Feature { DisplayName = "End space", Scenarios = [Sc("s1", "the four calls of #233", fails: true), Sc("s2", "with and without"), Sc("s3", "began to send a space"), Sc("s4", "controls"), Sc("s5", "neighbour passes"), Sc("s6", "neighbour fails", fails: true), Sc("s7", "a server that takes the space")] });

var start = at.UtcDateTime.AddSeconds(-5);
void Write(string folder, Action<ReportConfigurationOptions> set)
{
    var options = new ReportConfigurationOptions
    {
        ReportsFolderPath = folder, PlantUmlRendering = PlantUmlRendering.BrowserJs, GenerateComponentDiagram = false,
        GenerateSpecificationsReport = false, GenerateSpecificationsData = false, WriteRunSummaryToConsole = false,
        WriteHistoryLedger = false, KeepRuns = 0,
    };
    set(options);
    ReportGenerator.CreateStandardReportsWithDiagrams(rows.ToArray(), start, at.UtcDateTime, options);
}
Write(Path.Combine(outRoot, "run", which), o => { o.GenerateMergeableData = true; o.HistoryFilePath = Path.Combine(outRoot, "history.jsonl"); });
Write(Path.Combine(outRoot, "run", which + "-json"), o => { o.CompressTestRunReport = false; o.GenerateTestRunReportSchema = true; });
Write(Path.Combine(outRoot, "run", which + "-xml"), o => o.TestRunReportDataFormat = DataFormat.Xml);
Write(Path.Combine(outRoot, "run", which + "-yaml"), o => o.TestRunReportDataFormat = DataFormat.Yaml);
Console.WriteLine($"wrote {which} under {outRoot}");
