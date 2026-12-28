// A run that logged a rooted relative address, and what `kronikol merge` reads it as, on this operating system.
//   dotnet run --file relative-merge.cs -- <out folder>
#:package Kronikol@5.35.2
#:property PublishAot=false

using System.Net;
using System.Runtime.InteropServices;
using Kronikol;
using Kronikol.History;
using Kronikol.Reports;
using Kronikol.Reports.Merge;
using Kronikol.Tracking;

Console.WriteLine($"{RuntimeInformation.FrameworkDescription}, {RuntimeInformation.RuntimeIdentifier}");
foreach (var text in new[] { "/orders?page=1", "/orders/7 ", "orders?page=1", "urn:a:b ", "mailto:a@b " })
    foreach (var kind in new[] { UriKind.Absolute, UriKind.RelativeOrAbsolute })
        Console.WriteLine($"   Uri.TryCreate(\"{text}\", {kind}) -> {(Uri.TryCreate(text, kind, out var u) ? $"{(u.IsAbsoluteUri ? "absolute" : "relative")} \"{u}\"" : "false")}");

var folder = Path.GetFullPath(args[0]);
var at = new DateTimeOffset(2026, 12, 27, 12, 0, 0, TimeSpan.Zero);
var scenarios = new List<Scenario>();
foreach (var address in new[] { "/orders?page=1", "/orders/7%20", "/orders/7 ", "orders?page=1" })
{
    var id = "r" + scenarios.Count;
    var pair = Guid.NewGuid();
    var ask = new RequestResponseLog(address, id, HttpMethod.Get, null, new Uri(address, UriKind.Relative), [], "Svc", "Caller", RequestResponseType.Request, pair, pair, false) { Timestamp = at = at.AddMilliseconds(5) };
    RequestResponseLogger.Log(ask);
    RequestResponseLogger.Log(ask with { Type = RequestResponseType.Response, StatusCode = HttpStatusCode.OK, Timestamp = at.AddMilliseconds(1) });
    scenarios.Add(new Scenario { Id = id, DisplayName = "calls " + address, Result = ExecutionResult.Passed, Duration = TimeSpan.FromSeconds(1) });
}
ReportGenerator.CreateStandardReportsWithDiagrams([new Feature { DisplayName = "Relative", Scenarios = scenarios.ToArray() }], at.UtcDateTime.AddSeconds(-5), at.UtcDateTime,
    new ReportConfigurationOptions { ReportsFolderPath = folder, GenerateMergeableData = true, GenerateComponentDiagram = false, GenerateSpecificationsReport = false, GenerateSpecificationsData = false, WriteHistoryLedger = false, WriteRunSummaryToConsole = false, KeepRuns = 0 });
var logged = RequestResponseLogger.RequestAndResponseLogs.Where(l => l.Type == RequestResponseType.Request).ToList();
var read = MergeableReportReader.ReadFile(Path.Combine(folder, "TestRunReport.krkl")).Interactions.Where(l => l.Type == RequestResponseType.Request).ToList();
Console.WriteLine("   as the run logged it | history line of the run | as a merge reads it | history line of the merge");
foreach (var (was, now) in logged.Zip(read))
    Console.WriteLine($"   \"{was.Uri}\" | {InteractionShape.Calls([was])[0]} | \"{now.Uri}\" | {InteractionShape.Calls([now])[0]}{(InteractionShape.Calls([was])[0].ToString() == InteractionShape.Calls([now])[0].ToString() ? "" : "   <- changed")}");
