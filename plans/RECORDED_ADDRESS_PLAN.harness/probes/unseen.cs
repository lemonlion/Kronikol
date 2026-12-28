// Addresses that end in a character a line cannot show, through the published tool's verbs: which of them print two addresses alike?
//   dotnet run --file unseen.cs -- <out folder>
#:package Kronikol@5.35.2
#:property PublishAot=false
#:property InvariantGlobalization=false
using System.Net;
using Kronikol;
using Kronikol.Reports;
using Kronikol.Tracking;
var folder = Path.GetFullPath(args[0]);
var at = new DateTimeOffset(2026, 12, 27, 12, 0, 0, TimeSpan.Zero);
foreach (var path in new[] { "/foo", "/foo%20", "/foo%C2%A0", "/foo%E3%80%80", "/foo%E2%80%8B", "/foo%E2%80%AE", "/a%20%20b", "/a%20b", "/a%C2%A0b" })
{
    var pair = Guid.NewGuid(); at = at.AddMilliseconds(10);
    var ask = new RequestResponseLog("t", "t0", HttpMethod.Get, null, new Uri("http://h" + path), [], "Svc", "Caller", RequestResponseType.Request, pair, pair, false) { Timestamp = at };
    RequestResponseLogger.Log(ask);
    RequestResponseLogger.Log(ask with { Type = RequestResponseType.Response, StatusCode = HttpStatusCode.OK, Timestamp = at.AddMilliseconds(1) });
}
ReportGenerator.CreateStandardReportsWithDiagrams([new Feature { DisplayName = "Unseen", Scenarios = [new Scenario { Id = "t0", DisplayName = "S", Result = ExecutionResult.Passed, Duration = TimeSpan.FromSeconds(1) }] }], at.UtcDateTime.AddSeconds(-5), at.UtcDateTime,
    new ReportConfigurationOptions { ReportsFolderPath = folder, GenerateComponentDiagram = false, GenerateSpecificationsReport = false, GenerateSpecificationsData = false, WriteHistoryLedger = false, WriteRunSummaryToConsole = false, KeepRuns = 0 });
