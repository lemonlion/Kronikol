#:package Kronikol@5.35.2
#:property PublishAot=false
#:property Nullable=enable

// MERGE_INPUTS_PLAN.md harness: real reports folders, written by the published package, one per option set (#154).
//   dotnet run --file runs.cs -- <new folder>
// Each folder is what a run leaves behind with GenerateMergeableData on; repro_runs.py then merges each and lists every
// .json and .krkl in it with its first root keys.
using Kronikol;
using Kronikol.Reports;

var root = Path.GetFullPath(args[0]);
Directory.CreateDirectory(root);
var attached = Path.Combine(root, "openapi.json");
File.WriteAllText(attached, "{ \"openapi\": \"3.1.0\" }");

Scenario Case(string id, string name, ExecutionResult result, double seconds) => new()
{
    Id = id, DisplayName = name, Result = result, Duration = TimeSpan.FromSeconds(seconds),
    ErrorMessage = result == ExecutionResult.Failed ? "Expected 200 but was 500" : null,
    Attachments = [new FileAttachment("contract", attached)]
};

Feature[] Suite(bool failing, string prefix) =>
[
    new Feature { DisplayName = prefix + " orders", Scenarios = [Case(prefix + "-1", "Place an order", ExecutionResult.Passed, 0.25), Case(prefix + "-2", "Cancel an order", failing ? ExecutionResult.Failed : ExecutionResult.Passed, 0.5)] }
];

void Run(string name, bool failing, Action<ReportConfigurationOptions> configure)
{
    var folder = Path.Combine(root, name);
    var options = new ReportConfigurationOptions { ReportsFolderPath = folder, GenerateMergeableData = true, SuiteName = "Orders.Tests" };
    configure(options);
    var start = new DateTime(2026, 12, 27, 10, 0, 0, DateTimeKind.Utc);
    ReportGenerator.CreateStandardReportsWithDiagrams(Suite(failing, "A"), start, start.AddSeconds(5), options);
}

Run("r01-defaults", false, _ => { });
Run("r02-plain-json", false, o => o.CompressTestRunReport = false);
Run("r03-specs-json-passing", false, o => o.SpecificationsDataFormat = DataFormat.Json);
Run("r04-specs-json-failing", true, o => o.SpecificationsDataFormat = DataFormat.Json);
Run("r05-custom-names", false, o => { o.HtmlTestRunReportFileName = "Orders"; o.YamlSpecificationsFileName = "OrdersSpecs"; o.SpecificationsDataFormat = DataFormat.Json; });
Run("r06-custom-names-plain", false, o => { o.HtmlTestRunReportFileName = "Orders"; o.YamlSpecificationsFileName = "OrdersSpecs"; o.SpecificationsDataFormat = DataFormat.Json; o.CompressTestRunReport = false; });
Run("r07-everything", true, o =>
{
    o.SpecificationsDataFormat = DataFormat.Json;
    o.GenerateCtrfReport = true;
    o.GenerateTestRunReportSchema = true;
    o.HistoryFilePath = Path.Combine(root, "r07-ledger.jsonl");
    o.CompressTestRunReport = false;
    o.DiagnosticMode = true;
});
Run("r08-not-mergeable", false, o => o.GenerateMergeableData = false);
Console.WriteLine("written " + root);
