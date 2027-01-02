using Google.Cloud.Spanner.V1;
using Kronikol;
using Kronikol.Extensions.Spanner;
using Kronikol.Reports;

/// <summary>
/// A report of four scenarios: the issue's calls with 5.35.2's notes and with R1's at the default cap, and a commit of 5,000
/// rows each way. It is the published package's own page, so it shows what the new lines look like in it as it is.
///   dotnet run -- picture requests.ndjson folder
/// </summary>
static class Picture
{
    public static void Write(string requests, string folder)
    {
        var sent = File.ReadLines(requests).Select(line => System.Text.Json.JsonDocument.Parse(line).RootElement)
            .Select(e => (Method: e.GetProperty("method").GetString()!, Type: e.GetProperty("type").GetString()!, Bytes: Convert.FromBase64String(e.GetProperty("bytes").GetString()!))).ToArray();
        var commit = sent.Where(s => s.Type == nameof(CommitRequest)).Select(s => CommitRequest.Parser.ParseFrom(s.Bytes)).First(c => c.Mutations.Any(m => m.Insert?.Table == "UserActionsGroups"));
        var batch = sent.Where(s => s.Type == nameof(ExecuteBatchDmlRequest)).Select(s => ExecuteBatchDmlRequest.Parser.ParseFrom(s.Bytes)).First(b => b.Statements.Any(x => x.Sql.Contains("UserActionResources")));
        var query = sent.Where(s => s.Type == nameof(ExecuteSqlRequest)).Select(s => ExecuteSqlRequest.Parser.ParseFrom(s.Bytes)).First(q => q.Sql.Contains("UserActionsGroups"));
        const string rows = "1 row [Id, CompletedAt, CreatedAt, CustomerId, SpaceId]\n{Id: 11111111-1111-1111-1111-111111111111, CompletedAt: 2026-10-26T20:16:25Z, CreatedAt: 2026-10-26T20:11:25Z, CustomerId: cust-7, SpaceId: space-3}";

        var scenarios = new List<Scenario>();
        foreach (var (name, values) in new[] { ("As 5.35.2 draws it", 0), ("With R1", 10) })
        {
            var id = Guid.NewGuid().ToString();
            var tracker = new SpannerTracker(new SpannerTrackingOptions { CallerName = "Actions API", CurrentTestInfoFetcher = () => (name, id) });
            Call(tracker, new SpannerOperationInfo(SpannerOperation.Insert, "UserActionsGroups"), SpannerRequestFormatter.Format(commit, values), "Committed at 2026-10-26T20:11:25.7154160+00:00");
            Call(tracker, new SpannerOperationInfo(SpannerOperation.BatchDml, null, "actions-db"), SpannerRequestFormatter.Format(batch, values), "3 statements [1 row, 1 row, 1 row]");
            Call(tracker, new SpannerOperationInfo(SpannerOperation.Query, "UserActionsGroups", null, query.Sql), SpannerRequestFormatter.Format(query, values), rows);
            scenarios.Add(new Scenario { Id = id, DisplayName = name, Result = ExecutionResult.Passed, Duration = TimeSpan.FromSeconds(1) });
        }
        var seed = Fuzz.Seed(5_000);
        foreach (var (name, note) in new[] { ("With R1, a commit of 5,000 rows", SpannerRequestFormatter.Format(seed, 10)), ("As 5.35.2 draws it, a commit of 5,000 rows", Prototype.Today("Commit", seed)) })
        {
            var id = Guid.NewGuid().ToString();
            Call(new SpannerTracker(new SpannerTrackingOptions { CallerName = "Actions API", CurrentTestInfoFetcher = () => (name, id) }),
                new SpannerOperationInfo(SpannerOperation.Insert, "Orders"), note, "Committed at 2026-10-26T20:11:25.7154160+00:00");
            scenarios.Add(new Scenario { Id = id, DisplayName = name, Result = ExecutionResult.Passed, Duration = TimeSpan.FromSeconds(1) });
        }

        ReportGenerator.CreateStandardReportsWithDiagrams([new Feature { DisplayName = "Spanner notes", Scenarios = [.. scenarios] }],
            DateTime.UtcNow.AddSeconds(-3), DateTime.UtcNow, new ReportConfigurationOptions { ReportsFolderPath = folder });
        Console.WriteLine("written to " + folder);
    }

    private static void Call(SpannerTracker tracker, SpannerOperationInfo operation, string? note, string answer)
    {
        var (id, trace) = tracker.LogRequest(operation, note);
        tracker.LogResponse(operation, id, trace, answer);
    }
}
