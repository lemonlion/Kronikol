// A SQLite file under a folder whose name holds a non-ASCII character, through the Dapper tracker, and what a merge writes for its address.
//   dotnet run --file dapper-sqlite.cs -- <out folder>
#:package Kronikol.Extensions.Dapper@5.35.2
#:package Kronikol@5.35.2
#:package Microsoft.Data.Sqlite@10.0.0
#:package Dapper@2.1.66
#:property PublishAot=false
#:property InvariantGlobalization=false
using Dapper;
using Kronikol;
using Kronikol.Reports;
using Kronikol.Reports.Merge;
using Kronikol.Tracking;
using Microsoft.Data.Sqlite;
Console.OutputEncoding = System.Text.Encoding.UTF8;
var root = Path.GetFullPath(args[0]);
var at = DateTime.UtcNow;
var scenarios = new List<Scenario>();
foreach (var name in new[] { "Jos\u00E9", "Jo" })
{
    var folder = Directory.CreateDirectory(Path.Combine(root, name)).FullName;
    var id = "t" + scenarios.Count;
    using var inner = new SqliteConnection($"Data Source={Path.Combine(folder, "app.db")};Pooling=False");
    using var db = inner.WithTestTracking(new DapperTrackingOptions { ServiceName = "Orders db", CallerName = "Api", CurrentTestInfoFetcher = () => (name, id) });
    db.Open();
    db.Execute("create table if not exists Orders (Id int)");
    db.Query("select * from Orders").ToList();
    scenarios.Add(new Scenario { Id = id, DisplayName = name, Result = ExecutionResult.Passed, Duration = TimeSpan.FromSeconds(1) });
}
ReportGenerator.CreateStandardReportsWithDiagrams([new Feature { DisplayName = "Dapper", Scenarios = scenarios.ToArray() }], at, DateTime.UtcNow,
    new ReportConfigurationOptions { ReportsFolderPath = Path.Combine(root, "run"), GenerateMergeableData = true, GenerateComponentDiagram = false, GenerateSpecificationsReport = false, GenerateSpecificationsData = false, WriteHistoryLedger = false, WriteRunSummaryToConsole = false, KeepRuns = 0 });
string Cut(string s) => s.Replace(root.Replace('\\', '/'), "<root>");
foreach (var log in RequestResponseLogger.RequestAndResponseLogs.Where(l => l.Type == RequestResponseType.Request))
    Console.WriteLine($"the run writes    {Cut(log.Uri.ToString())}");
foreach (var log in MergeableReportReader.ReadFile(Path.Combine(root, "run", "TestRunReport.krkl")).Interactions.Where(l => l.Type == RequestResponseType.Request))
    Console.WriteLine($"a merge writes    {Cut(log.Uri.ToString())}");
