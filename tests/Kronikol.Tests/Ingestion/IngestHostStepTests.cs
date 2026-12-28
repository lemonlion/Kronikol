using System.Text.Json;
using Kronikol.Ingestion;
using Kronikol.Query;
using Kronikol.Reports;
using Kronikol.Tracking;

namespace Kronikol.Tests.Ingestion;

/// <summary>
/// #240 F14 (plans/INGEST_STEP_TREE_PLAN.md §6.3, §8.2): an ingest run inside a host test whose step is open under the id of
/// an ingested test. The replay asked the live <see cref="StepCollector"/> for every record it had no stamp for, so the host's
/// step could land on an ingested call.
/// </summary>
[Collection("DiagramsFetcher")]
public class IngestHostStepTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "kronikol-host-step-" + Guid.NewGuid().ToString("N"));
    private readonly string _testId = "f14-" + Guid.NewGuid().ToString("N");
    private static readonly DateTimeOffset T0 = new(2026, 11, 7, 10, 0, 0, TimeSpan.Zero);

    public IngestHostStepTests()
    {
        Directory.CreateDirectory(_dir);
        RequestResponseLogger.Redaction = null;
        StepCollector.ClearSteps(_testId);
    }

    public void Dispose()
    {
        StepCollector.ClearSteps(_testId);
        DefaultDiagramsFetcher.Reset();
        try { Directory.Delete(_dir, true); } catch { /* best effort */ }
    }

    private IngestRequest Request(string name, bool untimed = true, bool unanswered = false)
    {
        InteractionRecord Half(string type, string path, double? seconds) => new()
        {
            Type = type, Method = "GET", Uri = "http://svc/" + path, ServiceName = "svc", CallerName = "Caller", TestId = _testId,
            RequestResponseId = path, Timestamp = seconds is { } s ? T0.AddSeconds(s) : null,
        };
        TestRunRecord Step(string text, double seconds, double ms, int? level = null, string? keyword = null) => new()
        {
            Event = "step", TestId = _testId, Text = text, Keyword = keyword, Level = level, Status = "passed",
            Timestamp = T0.AddSeconds(seconds), DurationMs = ms,
        };
        var options = IngestPipeline.DefaultOptions();
        options.ReportsFolderPath = Path.Combine(_dir, name);
        options.GenerateComponentDiagram = false;
        options.WriteRunSummaryToConsole = false;
        return new IngestRequest
        {
            Interactions =
            [
                .. untimed ? new[] { Half("Request", "untimed", null), Half("Response", "untimed", null) } : [],
                Half("Request", "a", 1.6), Half("Response", "a", 1.7),
                Half("Request", "b", 2.5), Half("Response", "b", 2.6),
                Half("Request", "c", 4.5), Half("Response", "c", 4.6),
                .. unanswered ? new[] { Half("Request", "unanswered", 5) } : [],
            ],
            TestRecords =
            [
                new TestRunRecord { Event = "start", TestId = _testId, TestName = "host step", Timestamp = T0 },
                Step("a basket", 1, 2000, keyword: "Given"),
                Step("the basket's child", 1.5, 500, level: 1),
                Step("it is paid", 4, 2000, keyword: "When"),
                new TestRunRecord { Event = "end", TestId = _testId, Status = "passed", Timestamp = T0.AddSeconds(7) },
            ],
            Options = options,
        };
    }

    [Fact]
    public void A_hosts_open_step_reaches_no_ingested_call()
    {
        StepCollector.StartStep(_testId, "Given", "the host's own step", null, null);
        try
        {
            using var store = RequestResponseLogger.IsolateForTests();
            Assert.True(IngestPipeline.Run(Request("record")).Generated);

            var untimed = RequestResponseLogger.RequestAndResponseLogs.Where(l => l.TestId == _testId && l.Uri.AbsolutePath == "/untimed").ToArray();
            Assert.Equal(2, untimed.Length);
            Assert.All(untimed, log => Assert.Null(log.OpenStep));
        }
        finally
        {
            StepCollector.CompleteStep(_testId, passed: true);
        }
    }

    [Fact]
    public void A_hosts_open_step_moves_no_ingested_calls_step()
    {
        // The plan's own fact: the untimed call reads what the walk gives it, and the calls after it keep their steps.
        StepCollector.StartStep(_testId, "Given", "the host's own step", null, null);
        try
        {
            using var store = RequestResponseLogger.IsolateForTests();
            var request = Request("paths");
            Assert.True(IngestPipeline.Run(request).Generated);

            Assert.Equal("s0 /untimed=- /a=0.0 /b=0 /c=1", Reads(request.Options!.ReportsFolderPath!));
        }
        finally
        {
            StepCollector.CompleteStep(_testId, passed: true);
        }
    }

    [Fact]
    public void A_hosts_open_step_holds_no_ingested_request_in_flight()
    {
        // The replay noted every record under the caller's step (StepCollector.NoteCall), so a request never answered stayed
        // among the host step's calls in flight, where a step opened later on its trace would stand under the host's step.
        StepCollector.StartStep(_testId, "Given", "the host's own step", null, null);
        try
        {
            using var store = RequestResponseLogger.IsolateForTests();
            Assert.True(IngestPipeline.Run(Request("in-flight", unanswered: true)).Generated);

            Assert.Contains(RequestResponseLogger.RequestAndResponseLogs, l => l.TestId == _testId && l.Uri.AbsolutePath == "/unanswered");
            Assert.Equal(0, StepCollector.CallsInFlightForTests(_testId));
        }
        finally
        {
            StepCollector.CompleteStep(_testId, passed: true);
        }
    }

    [Fact]
    public void Two_ingests_of_one_input_in_one_process_write_the_same_data_file()
    {
        // §8.2: the ids differ from run to run (one counter per process), so a file that wrote one would differ.
        using var store = RequestResponseLogger.IsolateForTests();
        // An untimed call is written at the replay's own clock, which differs from run to run whatever R1 does.
        var first = Request("first", untimed: false);
        var second = Request("second", untimed: false);
        Assert.True(IngestPipeline.Run(first).Generated);
        Assert.True(IngestPipeline.Run(second).Generated);

        string Data(IngestRequest request)
        {
            var text = ReportFile.ReadAny(Path.Combine(request.Options!.ReportsFolderPath!, "TestRunReport.json"));
            Assert.DoesNotContain("OpenStep", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("CollectedId", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("IngestStep", text, StringComparison.OrdinalIgnoreCase);
            using var json = JsonDocument.Parse(text);
            return Canonical(json.RootElement, "");
        }

        Assert.Equal(Data(first), Data(second));
    }

    /// <summary>The document's leaves as path=value lines, the run's own clock left out.</summary>
    private static string Canonical(JsonElement element, string path) => element.ValueKind switch
    {
        JsonValueKind.Object => string.Join("\n", element.EnumerateObject()
            .Where(p => p.Name is not ("generatedAt" or "generated" or "reportGeneratedAt" or "generatedUtc"))
            .Select(p => Canonical(p.Value, path + "/" + p.Name))),
        JsonValueKind.Array => string.Join("\n", element.EnumerateArray().Select((e, i) => Canonical(e, $"{path}[{i}]"))),
        _ => $"{path}={element}",
    };

    private static string Reads(string reports)
    {
        var output = new StringWriter();
        Assert.Equal(0, QueryCommand.Run(["interactions", reports, "s0", "--json", "--max-bytes", "0"], output, new StringWriter()));
        using var json = JsonDocument.Parse(output.ToString());
        var calls = json.RootElement.GetProperty("items").EnumerateArray()
            .Select(call => (Uri: call.GetProperty("uri").GetString()!, Step: call.TryGetProperty("stepPath", out var step) ? step.GetString() : null))
            .Distinct()
            .Select(call => $"/{call.Uri[(call.Uri.LastIndexOf('/') + 1)..]}={call.Step ?? "-"}");
        return $"s0 {string.Join(" ", calls)}";
    }
}
