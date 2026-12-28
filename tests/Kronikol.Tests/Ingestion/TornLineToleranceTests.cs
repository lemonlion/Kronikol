using System.Text.RegularExpressions;
using Kronikol.Ingestion;
using Kronikol.Reports;
using Kronikol.Tracking;

namespace Kronikol.Tests.Ingestion;

/// <summary>
/// A capturer killed mid-write leaves a truncated last line. Losing an entire run's report to it —
/// which is what used to happen — helps nobody, so malformed lines are skipped, counted and reported.
/// </summary>
[Collection("DiagramsFetcher")]
public class TornLineToleranceTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "kronikol-torn-" + Guid.NewGuid().ToString("N"));
    private static readonly DateTimeOffset T0 = new(2026, 8, 22, 10, 0, 0, TimeSpan.Zero);
    private const string TestId = "33333333333333333333333333333333";

    public TornLineToleranceTests()
    {
        Directory.CreateDirectory(_dir);
        RequestResponseLogger.Redaction = null;
    }

    public void Dispose()
    {
        RequestResponseLogger.Redaction = null;
        DefaultDiagramsFetcher.Reset();
        try { Directory.Delete(_dir, true); } catch { /* best effort */ }
    }

    [Fact]
    public void Without_a_collector_a_malformed_line_still_throws_with_its_line_number()
    {
        var reader = new StringReader("{\"type\":\"Request\",\"uri\":\"http://x/\",\"serviceName\":\"a\",\"callerName\":\"b\",\"testId\":\"t\"}\n{tor");

        var ex = Assert.Throws<FormatException>(() => NdjsonInteractionReader.Read(reader, "capture.ndjson"));
        Assert.Contains("capture.ndjson:2", ex.Message);
    }

    [Fact]
    public void With_a_collector_the_torn_line_is_skipped_and_described()
    {
        var malformed = new List<MalformedLine>();
        var reader = new StringReader(
            "{\"type\":\"Request\",\"uri\":\"http://x/\",\"serviceName\":\"a\",\"callerName\":\"b\",\"testId\":\"t\"}\n"
            + "\n"
            + "{\"type\":\"Response\",\"uri\":\"http://x/\",\"serviceName\":\"a\",\"callerName\":\"b\",\"testId\":\"t\"}\n"
            + "{\"type\":\"Request\",\"uri\":\"http://x/tr");

        var records = NdjsonInteractionReader.Read(reader, "capture.ndjson", malformed);

        Assert.Equal(2, records.Count);
        var torn = Assert.Single(malformed);
        Assert.Equal("capture.ndjson", torn.Source);
        // Line 4: the blank line is skipped but still counted, so the number matches what an editor shows.
        Assert.Equal(4, torn.LineNumber);
        Assert.StartsWith("{\"type\":\"Request\"", torn.Excerpt);
    }

    [Fact]
    public void A_line_that_holds_half_a_character_is_read()
    {
        // A capturer in JavaScript that caps a body with slice can cut an emoji in two, and JSON.stringify writes the half
        // that is left as an escape. The line is JSON, and it was skipped as malformed: the call was not in the report.
        var malformed = new List<MalformedLine>();
        var interactions = NdjsonInteractionReader.Read(new StringReader(
            """{"type":"Request","method":"POST","uri":"http://x/","serviceName":"a","callerName":"b","testId":"t","content":"{\"say\":\"Great \ud83d","headers":[{"key":"x-note","value":"\uDE00 cut"}]}"""),
            "capture.ndjson", malformed);
        var tests = NdjsonTestRunReader.Read(new StringReader(
            """{"event":"testStart","testId":"t","name":"Says \ud83d\ude00 and \ud83d"}"""), "tests.jsonl", malformed);

        Assert.Empty(malformed);
        Assert.Equal("{\"say\":\"Great \uFFFD", Assert.Single(interactions).Content);
        Assert.Equal("\uFFFD cut", interactions[0].Headers![0].Value);
        Assert.Equal("Says 😀 and \uFFFD", Assert.Single(tests).Name);
    }

    [Fact]
    public void The_excerpt_is_capped_so_a_huge_torn_line_cannot_flood_the_output()
    {
        var malformed = new List<MalformedLine>();
        NdjsonInteractionReader.Read(new StringReader("{" + new string('x', 5000)), "capture.ndjson", malformed);

        var torn = Assert.Single(malformed);
        Assert.Equal(MalformedLine.ExcerptLength + 1, torn.Excerpt.Length); // 80 characters plus the ellipsis
        Assert.EndsWith("…", torn.Excerpt);
    }

    [Fact]
    public void The_tests_reader_tolerates_torn_lines_the_same_way()
    {
        var malformed = new List<MalformedLine>();
        var records = NdjsonTestRunReader.Read(
            new StringReader("{\"event\":\"start\",\"testId\":\"t\"}\n{\"event\":\"en"), "tests.jsonl", malformed);

        Assert.Single(records);
        Assert.Single(malformed);

        Assert.Throws<FormatException>(() =>
            NdjsonTestRunReader.Read(new StringReader("{\"event\":\"en"), "tests.jsonl"));
    }

    private const string Line = """{"type":"Request","method":"GET","uri":"http://x/a","serviceName":"a","callerName":"b","testId":"t","requestResponseId":"1","timestamp":"2026-08-22T10:00:01Z","headers":[{"key":"k","value":"v"}]}""";

    /// <summary>
    /// A null where a call needs a text is an empty one, which every pass reads: an empty <c>testId</c> is a call to attribute, an empty <c>uri</c> the
    /// root of <c>http://unknown/</c>. The reader asked only that the member be written, so a null went through (found beside #233).
    /// </summary>
    [Theory]
    [InlineData("uri")]
    [InlineData("serviceName")]
    [InlineData("callerName")]
    [InlineData("testId")]
    public void A_null_where_a_call_needs_a_text_is_an_empty_one(string member)
    {
        var malformed = new List<MalformedLine>();

        var record = Assert.Single(NdjsonInteractionReader.Read(new StringReader(Nulled(Line, member)), "capture.ndjson", malformed));

        Assert.Empty(malformed);
        Assert.Equal("", member switch { "uri" => record.Uri, "serviceName" => record.ServiceName, "callerName" => record.CallerName, _ => record.TestId });
    }

    /// <summary>One null in one line ended the whole ingest with an unhandled exception, where the null was first used.</summary>
    [Theory]
    [InlineData("uri")]
    [InlineData("serviceName")]
    [InlineData("callerName")]
    [InlineData("testId")]
    [InlineData("headers")]
    public void One_null_in_a_feed_does_not_end_its_ingest(string member)
    {
        var capture = Path.Combine(_dir, "nulls.ndjson");
        var second = Line.Replace("\"requestResponseId\":\"1\"", "\"requestResponseId\":\"2\"", StringComparison.Ordinal);
        File.WriteAllText(capture, Line + "\n" + (member == "headers" ? second.Replace("\"headers\":[", "\"headers\":[null,", StringComparison.Ordinal) : Nulled(second, member)) + "\n");
        var options = IngestPipeline.DefaultOptions();
        options.ReportsFolderPath = Path.Combine(_dir, "Nulls");

        var result = IngestPipeline.Run(new IngestRequest { InteractionFiles = [capture], Options = options });

        Assert.True(File.Exists(result.TestRunReportHtml));
        Assert.Equal(2, result.InteractionCount);
        Assert.DoesNotContain(result.Diagnostics, d => d.Kind == DiagnosticKind.MalformedLine);
    }

    /// <summary>A marker names no participant and no address, so a null there never mattered.</summary>
    [Fact]
    public void A_step_line_with_nulls_for_a_calls_members_draws_its_bar()
    {
        var record = InteractionRecord.FromJson("""{"kind":"step","type":"Request","uri":null,"serviceName":null,"callerName":null,"testId":"t","text":"it asks","timestamp":"2026-08-22T10:00:01Z"}""");

        Assert.Contains("It asks", record.ToLogs().First().PlantUml);
    }

    private static string Nulled(string line, string member)
    {
        var nulled = Regex.Replace(line, $"(\"{member}\":)\"[^\"]*\"", "$1null");
        Assert.Contains($"\"{member}\":null", nulled);
        return nulled;
    }

    [Fact]
    public void A_run_killed_mid_write_still_produces_a_report_from_every_complete_line()
    {
        var (request, response) = InteractionRecord.Pair(TestId, "overview", "GET", "http://localhost/overview", "api", "web",
            responseContent: "{}", statusCode: "200", requestTimestamp: T0.AddSeconds(1), responseTimestamp: T0.AddSeconds(2));

        var capture = Path.Combine(_dir, "capture.ndjson");
        // The last line is what the process managed to flush before it died.
        File.WriteAllText(capture, request.ToJson() + "\n" + response.ToJson() + "\n" + response.ToJson()[..40]);

        var tests = Path.Combine(_dir, "tests.jsonl");
        File.WriteAllText(tests,
            new TestRunRecord { Event = "start", TestId = TestId, TestName = "overview renders", Timestamp = T0 }.ToJson()
            + "\n{\"event\":\"en");

        var options = IngestPipeline.DefaultOptions();
        options.ReportsFolderPath = Path.Combine(_dir, "Reports");
        options.GenerateComponentDiagram = false;

        var result = IngestPipeline.Run(new IngestRequest
        {
            InteractionFiles = [capture],
            TestsFile = tests,
            Options = options,
        });

        Assert.True(result.Generated);
        Assert.True(File.Exists(result.TestRunReportHtml));
        Assert.Equal(2, result.InteractionCount);
        Assert.Equal("Overview renders", result.Features[0].Scenarios[0].DisplayName);

        var malformed = result.Diagnostics.Where(d => d.Kind == DiagnosticKind.MalformedLine).ToArray();
        Assert.Equal(2, malformed.Length); // one per file
        Assert.Contains(malformed, d => d.Message.Contains("capture.ndjson:3"));
        Assert.Contains(malformed, d => d.Message.Contains("tests.jsonl:2"));
    }

    [Fact]
    public void Strict_parsing_restores_the_throw_for_a_pipeline_that_wants_a_bad_producer_to_be_loud()
    {
        var capture = Path.Combine(_dir, "strict.ndjson");
        File.WriteAllText(capture, "{not json\n");

        var options = IngestPipeline.DefaultOptions();
        options.ReportsFolderPath = Path.Combine(_dir, "Strict");

        Assert.Throws<FormatException>(() => IngestPipeline.Run(new IngestRequest
        {
            InteractionFiles = [capture],
            Options = options,
            StrictParsing = true,
        }));
    }
}
