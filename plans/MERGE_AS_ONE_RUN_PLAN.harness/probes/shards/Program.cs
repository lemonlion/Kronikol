// Test projects as a monorepo runs them, one per process, each writing its own Reports folder through the run's own entry point.
//   shards project <0..9> <root> [flags]     one project (0 to 8 a service of its own, 9 the multi-host journey)
//   shards all <n> <root> [flags]            projects 0 to n-1 in ONE process: what one run of the whole suite writes
//   shards big <scenarios> <root> [flags]    one shard of that many scenarios, 12 calls each with bodies of 1.5 KB
// flags: failing (one test fails)  json (a plain data file)  tagged (each project's features carry its name as a tag)
//        onesuite (the same suite and the same look for every shard)  counted (the suite says it has 28 tests)
using System.Net;
using Kronikol;
using Kronikol.ComponentDiagram;
using Kronikol.Constants;
using Kronikol.Reports;
using Kronikol.Tracking;

string[] services = ["Orders", "Payments", "Catalogue", "Customers", "Shipping", "Notifications", "Pricing", "Inventory", "Loyalty"];
var number = int.Parse(args[1]);
var root = Path.GetFullPath(args[2]);
var failing = args.Contains("failing");
var tagged = args.Contains("tagged");
var origin = new DateTime(2026, 12, 27, 10, 0, 0, DateTimeKind.Utc);
var features = new List<Feature>();
var ids = 0;
Guid G(int project) { var b = new byte[16]; BitConverter.TryWriteBytes(b, ++ids); b[14] = (byte)project; b[15] = 9; return new Guid(b); }

void Call(DateTime start, int project, string id, string caller, string service, OneOf<HttpMethod, string> method, string uri, OneOf<HttpStatusCode, string> code, string? category, int at, string? body = null)
{
    var trace = G(project); var pair = G(project);
    RequestResponseLogger.Log(new RequestResponseLog(id, id, method, body, new Uri(uri), [], service, caller, RequestResponseType.Request, trace, pair, false, DependencyCategory: category) { Timestamp = start.AddMilliseconds(at) });
    RequestResponseLogger.Log(new RequestResponseLog(id, id, method, body ?? "{\"ok\":true}", new Uri(uri), [], service, caller, RequestResponseType.Response, trace, pair, false, StatusCode: code, DependencyCategory: category) { Timestamp = start.AddMilliseconds(at + 20) });
}

string NameOf(int index) => index == 9 ? "Checkout journey" : services[index];

void AddProject(int index)
{
    var start = origin.AddMinutes(index);
    var name = NameOf(index);
    void Http(string id, string caller, string service, HttpMethod method, string path, HttpStatusCode code, int at) => Call(start, index, id, caller, service, method, $"http://{service.ToLowerInvariant().Replace(' ', '-')}{path}", code, null, at);
    void Sql(string id, string caller, string service, string verb, int at) => Call(start, index, id, caller, service, verb, $"sql://{service.ToLowerInvariant().Replace(' ', '-')}/items", "OK", DependencyCategories.SqlServer, at);
    Scenario S(string id, string title, ExecutionResult result = ExecutionResult.Passed) => new()
    {
        Id = id, DisplayName = title, Result = result, Duration = TimeSpan.FromMilliseconds(120 + index), IsHappyPath = result == ExecutionResult.Passed,
        ErrorMessage = result == ExecutionResult.Failed ? "Expected 200 but got 500" : null,
        Steps = [new ScenarioStep { Keyword = "Given", Text = "a customer", Status = ExecutionResult.Passed }, new ScenarioStep { Keyword = "Then", Text = title.ToLowerInvariant(), Status = result }]
    };
    string[]? tags = tagged ? [name.ToLowerInvariant().Replace(' ', '-')] : null;
    if (index == 9)
    {
        features.Add(new Feature { DisplayName = "Checkout journey", Tags = tags, Scenarios = [S("journey-1", "A customer checks out")] });
        Http("journey-1", "Caller", "Orders", HttpMethod.Post, "/orders", HttpStatusCode.Created, 0);
        Http("journey-1", "Orders", "Payments", HttpMethod.Post, "/payments", HttpStatusCode.Created, 5);
        Sql("journey-1", "Orders", "Orders DB", "Insert", 8);
        Sql("journey-1", "Payments", "Payments DB", "Insert", 9);
        return;
    }
    var p = name.ToLowerInvariant();
    var neighbour = services[(index + 1) % services.Length];   // stubbed, as a component test stubs what it calls
    features.Add(new Feature { DisplayName = $"{name} management", Tags = tags, Scenarios = [S($"{p}-create", $"Creates a {p} record"), S($"{p}-read", $"Reads a {p} record", failing && index == 0 ? ExecutionResult.Failed : ExecutionResult.Passed)] });
    // every service has one of these, under one name (#152's case); one run of one suite would give each a name of its own
    features.Add(new Feature { DisplayName = args.Contains("onesuite") ? $"{name} health" : "Health", Tags = tags, Scenarios = [S($"{p}-health", "Answers its health check")] });
    Http($"{p}-create", "Caller", name, HttpMethod.Post, $"/{p}", HttpStatusCode.Created, 0);
    Sql($"{p}-create", name, $"{name} DB", "Insert", 5);
    Http($"{p}-create", name, neighbour, HttpMethod.Get, $"/{neighbour.ToLowerInvariant()}/1", HttpStatusCode.OK, 10);
    Http($"{p}-create", name, "Telemetry", HttpMethod.Post, "/v1/traces", HttpStatusCode.OK, 12);
    Http($"{p}-read", "Caller", name, HttpMethod.Get, $"/{p}/1", HttpStatusCode.OK, 40);
    Sql($"{p}-read", name, $"{name} DB", "Select", 45);
    Http($"{p}-health", "Caller", name, HttpMethod.Get, "/health", HttpStatusCode.OK, 80);
}

void AddBig(int scenarios, string part)
{
    var random = new Random(part.GetHashCode(StringComparison.Ordinal) & 1 | 7);
    string Body(int n) => "{\"id\":" + n + ",\"text\":\"" + string.Concat(Enumerable.Range(0, 30).Select(_ => random.Next(1_000_000_000).ToString("x8") + " a line of an order, ")) + "\"}";
    for (var f = 0; f < scenarios / 20; f++)
        features.Add(new Feature { DisplayName = $"Feature {part} {f:000}", Scenarios = Enumerable.Range(0, 20).Select(i => new Scenario { Id = $"{part}-{f}-{i}", DisplayName = $"Scenario {f}.{i} of {part}", Result = ExecutionResult.Passed, Duration = TimeSpan.FromMilliseconds(90 + i),
            Steps = Enumerable.Range(0, 6).Select(k => new ScenarioStep { Keyword = k < 2 ? "Given" : k < 4 ? "When" : "Then", Text = $"step {k} of scenario {f}.{i}", Status = ExecutionResult.Passed }).ToArray() }).ToArray() });
    foreach (var s in features.SelectMany(f => f.Scenarios).ToArray())
        for (var c = 0; c < 12; c++)
            Call(origin, 1, s.Id, c % 3 == 0 ? "Caller" : "Orders", c % 3 == 0 ? "Orders" : c % 3 == 1 ? "Orders DB" : "Stock", HttpMethod.Post, $"http://orders/{part}/{c}", HttpStatusCode.OK, c % 3 == 1 ? DependencyCategories.SqlServer : null, c * 30, Body(c));
}

string folder;
switch (args[0])
{
    case "all": for (var i = 0; i < number; i++) AddProject(i); folder = "whole"; break;
    case "big": folder = args.Contains("b") ? "big-b" : "big-a"; AddBig(number, folder); break;
    default: AddProject(number); folder = $"{number:00}-{NameOf(number).Replace(' ', '-')}"; break;
}
var project = args[0] == "project" ? NameOf(number) : "Shop";
var options = new ReportConfigurationOptions
{
    ReportsFolderPath = Path.Combine(root, folder, "Reports"), SuiteName = number == 9 && args[0] == "project" ? "Shop.Integration.Tests" : $"{project}.Tests",
    GenerateMergeableData = true, CompressTestRunReport = !args.Contains("json"), TestRunReportTitle = $"{project} tests", SpecificationsTitle = $"{project} specifications", WriteHistoryLedger = false,
    // the filter each project sets for its own diagram: the telemetry sink is noise
    ComponentDiagramOptions = new ComponentDiagramOptions { Title = $"{project} and what it calls", ParticipantFilter = n => n != "Telemetry" },
};
if (args.Contains("onesuite"))
{
    options.SuiteName = "Shop.Tests"; options.TestRunReportTitle = "Shop acceptance tests"; options.SpecificationsTitle = "What the shop does";
    options.ComponentDiagramOptions = new ComponentDiagramOptions { Title = "The shop's services", ParticipantFilter = n => n != "Telemetry" };
    options.CustomLogoHtml = "<b>SHOP-LOGO</b>"; options.CustomCss = ".shop-probe{color:#010203}"; options.NotePayloadFormat = NotePayloadFormat.Json;
    options.TestRunReportToggleDefaults.FeaturesExpanded = true; options.HtmlSpecificationsCustomStyleSheet = null;
    if (args.Contains("counted")) options.ExpectedTestCount = () => 12;
}
var first = args[0] == "project" ? number : 0;
ReportGenerator.CreateStandardReportsWithDiagrams(features.ToArray(), origin.AddMinutes(first), origin.AddMinutes(args[0] == "all" ? number - 1 : first).AddSeconds(30), options);
