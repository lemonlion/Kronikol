using System.Net;
using System.Text.RegularExpressions;
using Kronikol.History;
using Kronikol.Reports;
using Kronikol.Tracking;

namespace Kronikol.Tests;

/// <summary>Not a fact of the repository: a run with every output on, whose addresses all end in a space after zed-end, and every file it writes read as text.</summary>
[Collection("DiagramsFetcher")]
public class EveryFileProbe
{
    [Fact]
    public void Sweep()
    {
        var root = Directory.CreateTempSubdirectory("kronikol-every-file").FullName;
        var report = new List<string>();
        foreach (var format in new[] { DataFormat.Json, DataFormat.Xml, DataFormat.Yaml })
        {
            var ledger = Path.Combine(root, format + ".jsonl");
            foreach (var (name, address) in new[] { ("before", "http://h/orders/7/before"), ("after", "http://h/orders/7/zed-end%20") })
            {
                var folder = Path.Combine(root, format.ToString(), name);
                var options = new ReportConfigurationOptions
                {
                    ReportsFolderPath = folder, WriteRunSummaryToConsole = false, CompressTestRunReport = format != DataFormat.Json, TestRunReportDataFormat = format, SpecificationsDataFormat = format,
                    GenerateTestRunReportSchema = true, GenerateMergeableData = true, GenerateCtrfReport = true, GenerateSpecificationsMarkdown = true, WriteCiSummary = true, DiagnosticMode = true,
                    HistoryFilePath = ledger, WriteHistoryLedger = true, ShowScenarioHistory = true, SuiteName = "Probe",
                };
                using var isolation = RequestResponseLogger.IsolateForTests();
                using var console = new Kronikol.Tests.Reports.ThreadScopedConsole();
                DefaultDiagramsFetcher.Reset();
                var at = new DateTimeOffset(DateTime.UtcNow.AddSeconds(name == "before" ? -90 : -30), TimeSpan.Zero);
                void Call(string test, string to, double start, double ms, bool answered = true)
                {
                    var pair = Guid.NewGuid();
                    var ask = new RequestResponseLog(test, test, HttpMethod.Get, null, new Uri(to), [], "Svc", "Caller", RequestResponseType.Request, pair, pair, false) { Timestamp = at.AddMilliseconds(start), ActivityTraceId = "0af7651916cd43dd8448eb211c80319c" };
                    RequestResponseLogger.Log(ask);
                    if (answered) RequestResponseLogger.Log(ask with { Type = RequestResponseType.Response, Content = "{\"v\":1}", StatusCode = HttpStatusCode.NotFound, Timestamp = at.AddMilliseconds(start + ms) });
                }
                Call("t0", address, 0, 900); Call("t0", address, 1000, 5); Call("t1", address, 1100, 5); Call("t1", address, 1200, 5);
                Call("t0", address, 1300, 0, answered: false); Call("nobody", address, 1400, 5);
                Feature[] features = [new Feature { DisplayName = "Orders", Scenarios = [
                    new Scenario { Id = "t0", DisplayName = "Fails", Result = ExecutionResult.Failed, ErrorMessage = "boom", Duration = TimeSpan.FromSeconds(1.5), Steps = [new ScenarioStep { Keyword = "When", Text = "it asks", Status = ExecutionResult.Failed }] },
                    new Scenario { Id = "t1", DisplayName = "Passes", Result = ExecutionResult.Passed, Duration = TimeSpan.FromSeconds(1) }] }];
                ReportGenerator.CreateStandardReportsWithDiagrams(features, at.UtcDateTime, at.UtcDateTime.AddSeconds(5), options);
                if (name == "before") continue;
                foreach (var file in Directory.GetFiles(folder, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
                {
                    var text = Path.GetExtension(file) switch { ".html" => ReportHtml.Read(file), ".krkl" => ReportFile.Read(file), _ => File.ReadAllText(file) };
                    var found = Regex.Matches(text, "zed-end").Count;
                    // Shown as its escape; or the stored text, with the space before a quote, a tag, a status or the end of a quoted scalar.
                    var lost = Regex.Matches(text, "zed-end(?!%20| \"| \\\\\"| &quot;| \\\\u0022| </| '|  )").Select(m => text[Math.Max(0, m.Index - 60)..Math.Min(text.Length, m.Index + 40)].ReplaceLineEndings("~")).ToArray();
                    report.Add($"{format,-5} {Path.GetRelativePath(folder, file),-46} {found,4} found, {lost.Length} without its end");
                    report.AddRange(lost.Distinct().Take(4).Select(l => "        " + l));
                }
            }
        }
        File.WriteAllLines(Environment.GetEnvironmentVariable("EVERY_FILE_OUT")!, report);
    }
}
