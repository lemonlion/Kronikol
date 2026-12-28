using Kronikol.Ingestion;
using Kronikol.Reports;
using Kronikol.Tracking;

namespace Kronikol.Tests.Reports;

/// <summary>
/// A step's id comes from one counter per process, so a report that wrote it would differ on every run, and it would be surface
/// for readers of the file. <c>RequestResponseLogRoundTripTests</c> reads public members only, so it cannot pin an internal one.
/// </summary>
[Collection("DiagramsFetcher")]
public class StepIdentityIsNeverWrittenTests
{
    private const int TheId = 7654321;

    private static Feature[] Features() =>
    [
        new Feature
        {
            DisplayName = "F",
            Scenarios =
            [
                new Scenario
                {
                    Id = "t1",
                    DisplayName = "S",
                    Result = ExecutionResult.Passed,
                    BackgroundSteps = [new ScenarioStep { CollectedId = TheId, Keyword = "Given", Text = "shared", Status = ExecutionResult.Passed }],
                    Steps =
                    [
                        new ScenarioStep { CollectedId = TheId, OutsideFrameworkStep = true, Text = "a hook's", Status = ExecutionResult.Passed, SubSteps = [new ScenarioStep { CollectedId = TheId, Text = "a sub-step" }] },
                        new ScenarioStep { DidNotRun = true, Keyword = "Then", Text = "never ran", Status = ExecutionResult.Skipped },
                    ],
                }
            ],
        }
    ];

    private static RequestResponseLog[] Logs() =>
    [
        new("Test", "t1", HttpMethod.Get, null, new Uri("http://svc/x"), [], "svc", "api", RequestResponseType.Request, Guid.NewGuid(), Guid.NewGuid(), false) { OpenStep = TheId },
    ];

    private static void HoldsNoneOfIt(string text)
    {
        Assert.Contains("a hook's", text);
        Assert.DoesNotContain(TheId.ToString(), text);
        foreach (var name in new[] { nameof(ScenarioStep.CollectedId), nameof(ScenarioStep.OutsideFrameworkStep), nameof(ScenarioStep.DidNotRun), nameof(RequestResponseLog.OpenStep) })
            Assert.DoesNotContain(name, text, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(DataFormat.Json, "json")]
    [InlineData(DataFormat.Xml, "xml")]
    [InlineData(DataFormat.Yaml, "yml")]
    public void No_data_file_holds_a_steps_id_or_its_marks(DataFormat format, string extension)
    {
        var path = ReportGenerator.GenerateTestRunReportData(Features(), DateTime.UtcNow, DateTime.UtcNow, $"StepIdentity_{Guid.NewGuid():N}.{extension}", format, trackedLogs: Logs());

        HoldsNoneOfIt(ReportHtml.Read(path));
    }

    [Fact]
    public void Nor_does_the_compressed_file()
    {
        var path = ReportGenerator.GenerateTestRunReportData(Features(), DateTime.UtcNow, DateTime.UtcNow, $"StepIdentity_{Guid.NewGuid():N}.krkl", DataFormat.Json, null, Logs(), null, true, null, null, null, null, compressedFile: true);

        HoldsNoneOfIt(ReportFile.Read(path));
    }

    [Fact]
    public void Nor_does_a_record_on_the_ingest_feed()
    {
        var line = InteractionRecord.FromLog(Logs()[0]).ToJson();

        Assert.DoesNotContain(TheId.ToString(), line);
        Assert.DoesNotContain(nameof(RequestResponseLog.OpenStep), line, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Nor_does_an_ingested_run()
    {
        // #240: an ingest gives every row an id and stamps every call, from the counter in-process steps use, and writes neither.
        const string testId = "t240";
        var dir = Path.Combine(Path.GetTempPath(), "kronikol-step-identity-" + Guid.NewGuid().ToString("N"));
        var t0 = new DateTimeOffset(2026, 11, 8, 10, 0, 0, TimeSpan.Zero);
        InteractionRecord Half(string type, string path, double seconds) => new()
        {
            Type = type, Method = "GET", Uri = "http://svc/" + path, ServiceName = "svc", CallerName = "Caller", TestId = testId,
            RequestResponseId = path, Timestamp = t0.AddSeconds(seconds),
        };
        var options = IngestPipeline.DefaultOptions();
        options.ReportsFolderPath = dir;
        options.GenerateComponentDiagram = false;
        options.WriteRunSummaryToConsole = false;
        try
        {
            using var store = RequestResponseLogger.IsolateForTests();
            Assert.True(IngestPipeline.Run(new IngestRequest
            {
                Interactions = [Half("Request", "parent", 1.1), Half("Response", "parent", 1.2), Half("Request", "child", 2.1), Half("Response", "child", 2.2)],
                TestRecords =
                [
                    new TestRunRecord { Event = "start", TestId = testId, TestName = "nested", Timestamp = t0 },
                    new TestRunRecord { Event = "step", TestId = testId, Keyword = "Given", Text = "the parent", Timestamp = t0.AddSeconds(1), DurationMs = 3000 },
                    new TestRunRecord { Event = "step", TestId = testId, Text = "the child", Level = 1, Timestamp = t0.AddSeconds(2), DurationMs = 500 },
                    new TestRunRecord { Event = "end", TestId = testId, Status = "passed", Timestamp = t0.AddSeconds(5) },
                ],
                Options = options,
            }).Generated);

            // The premise: the calls carry ingest's stamps, so there is something to leave out.
            Assert.Contains(RequestResponseLogger.RequestAndResponseLogs, l => l.TestId == testId && l.OpenStep is > 0);
            foreach (var text in new[] { ReportFile.ReadAny(Path.Combine(dir, "TestRunReport.json")), File.ReadAllText(Path.Combine(dir, "Failures.md")) })
                foreach (var name in new[] { nameof(ScenarioStep.CollectedId), nameof(RequestResponseLog.OpenStep), nameof(InteractionRecord.IngestStep), nameof(RequestResponseLog.OpenStepIsItsFlows) })
                    Assert.DoesNotContain(name, text, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch (IOException) { /* best effort */ }
        }
    }
}
