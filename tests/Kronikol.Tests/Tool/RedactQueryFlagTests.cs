using Kronikol.Ingestion;
using Kronikol.Tracking;

namespace Kronikol.Tests.Tool;

/// <summary>
/// What <c>kronikol ingest</c> and <c>kronikol export</c>, which redact unless told not to, leave of a credential in a URL
/// (#221, plans/URL_CREDENTIALS_PLAN.md).
/// </summary>
[Collection("DiagramsFetcher")]
public class RedactQueryFlagTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("kronikol-redact-query").FullName;

    public RedactQueryFlagTests() => RequestResponseLogger.Redaction = null;

    public void Dispose()
    {
        RequestResponseLogger.Redaction = null;
        DefaultDiagramsFetcher.Reset();
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
        GC.SuppressFinalize(this);
    }

    /// <summary>A diagnostic is written into the report, and this one is made before the redaction that a replay applies.</summary>
    [Fact]
    public void A_diagnostic_about_a_record_names_its_service_and_not_its_address()
    {
        var options = IngestPipeline.DefaultOptions();
        options.ReportsFolderPath = Path.Combine(_dir, "Diagnosed");
        options.GenerateComponentDiagram = false;
        var result = IngestPipeline.Run(new IngestRequest
        {
            Interactions = [new InteractionRecord { Type = "Request", Method = "GET", Uri = "https://user:S3CRETuser@maps.example/v1/x?key=S3CRETkey", ServiceName = "maps", CallerName = "web", TestId = "session",
                Timestamp = DateTimeOffset.UnixEpoch, RequestResponseId = "r1" }],
            TestRecords = [new TestRunRecord { Event = "start", TestId = "first", TestName = "first", Timestamp = DateTimeOffset.UnixEpoch }],
            Options = options, WindowAttributionFallbackId = "session",
            DropUnattributed = _ => throw new InvalidOperationException("the host's predicate is broken"),
            FoldUnknownTestsInto = new UnknownTestFold("Traffic outside any test")
        });
        var said = Assert.Single(result.Diagnostics, d => d.Message.Contains("the host's predicate is broken"));
        Assert.Contains("a call to maps:", said.Message);
        Assert.DoesNotContain("S3CRET", said.Message);
    }
}
