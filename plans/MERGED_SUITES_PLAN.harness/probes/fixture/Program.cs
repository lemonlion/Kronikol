using Kronikol;
using Kronikol.Reports;
using Kronikol.Tool;

// What 5.35.2 wrote and merged: two projects that name a suite, one that names none, and the merge of the three.
var to = args[0];
Directory.CreateDirectory(to);
var start = new DateTime(2026, 12, 1, 9, 0, 0, DateTimeKind.Utc);
Scenario S(string id, string name, ExecutionResult result, double? seconds) => new()
{
    Id = id, DisplayName = name, Result = result, Duration = seconds is { } s ? TimeSpan.FromTicks((long)Math.Round(s * TimeSpan.TicksPerSecond)) : null,
    ErrorMessage = result == ExecutionResult.Failed ? "Expected 201 but found 500" : null
};
void Write(string file, string? suite, params Scenario[] scenarios) => File.WriteAllText(Path.Combine(to, file), ReportGenerator.GenerateMergeableReportJson(
    [new Feature { DisplayName = "Messages", Scenarios = scenarios }], start, start.AddMinutes(1), null, null, null, null, WholeTestFlowVisualization.None, null,
    suite: suite, environment: new RunEnvironment("Linux", ".NET 10.0"), kronikolVersion: "5.35.2"));
Write("orders.json", "Orders.Tests", S("o1", "Handles the message", ExecutionResult.Passed, 0.143), S("o2", "Rejects a bad message", ExecutionResult.Failed, 0.2531234), S("o3", "Retries twice", ExecutionResult.Skipped, null));
Write("payments.json", "Payments.Tests", S("p1", "Handles the message", ExecutionResult.Passed, 0.287), S("p2", "Retries twice", ExecutionResult.Skipped, null));
Write("unnamed.json", null, S("u1", "Handles the message", ExecutionResult.Passed, 0.507), S("u2", "Retries twice", ExecutionResult.Skipped, null));
var exit = MergeCommand.Run([Path.Combine(to, "orders.json"), Path.Combine(to, "payments.json"), Path.Combine(to, "unnamed.json"), "-o", Path.Combine(to, "out", "merged.html")], Console.Out, Console.Error, _ => null);
File.Copy(Path.Combine(to, "out", "merged.json"), Path.Combine(to, "merged.json"), true);
Directory.Delete(Path.Combine(to, "out"), true);
return exit;
