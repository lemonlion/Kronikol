using System.IO.Compression;
using System.Text.Json;
using Kronikol.InternalFlow;
using Kronikol.Reports;
using Kronikol.Reports.Merge;

namespace Kronikol.Tests.Reports;

/// <summary>
/// A compressed page carries an internal-flow map too large for one JSON value in the diagram sources' pieces
/// (plans/LARGE_SHARDS_MERGE_PLAN.md R2, T15). The page wrote the map back into its segment element as one JSON string, and
/// System.Text.Json refuses a value past 166,666,666 characters, so a run or a merge whose map was that large failed to
/// write its report: at BreakfastProvider's share of internal flow, a merge of #244's sizes. A map that fits a piece stays
/// in the page, byte for byte as before.
/// </summary>
public class InternalFlowMapPiecesTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "kronikol-iflow-pieces-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_directory, recursive: true); } catch (IOException) { }
    }

    private static string Page(string map) =>
        "<html><body><script id=\"iflow-segments\" type=\"application/json\">{\"has\":[\"iflow-a\"],\"z\":\""
        + InternalFlowHtmlGenerator.CompressToBase64(map) + "\"}</script></body></html>";

    [Fact]
    public void T15_a_map_over_the_largest_JSON_value_goes_into_the_pieces_and_the_page_is_written()
    {
        const int Length = 170_000_000;
        var map = string.Create(Length, 0, (span, _) =>
        {
            "{\"iflow-a\":\"".AsSpan().CopyTo(span);
            span[12..^2].Fill('m');
            span[^2] = '"';
            span[^1] = '}';
        });
        var sources = new List<string> { "@startuml\nA -> B\n@enduml" };

        var page = CompressedPage.Raw(Page(map), sources);

        Assert.Equal(2, sources.Count);
        Assert.True(sources[1] == map, "the map is the second source, whole");
        Assert.Contains("{\"has\":[\"iflow-a\"],\"z\":\"\\u00011\"}", page, StringComparison.Ordinal);
    }

    [Fact]
    public void A_map_that_fits_a_piece_stays_in_the_page_as_it_was_written()
    {
        var map = "{\"iflow-a\":{\"activity\":\"<b>x</b> & 'y'\"}}";
        var sources = new List<string> { "@startuml\nA -> B\n@enduml" };

        var page = CompressedPage.Raw(Page(map), sources);

        Assert.Single(sources);
        Assert.Equal("<html><body><script id=\"iflow-segments\" type=\"application/json\">{\"has\":[\"iflow-a\"],\"z\":"
                     + JsonSerializer.Serialize(map) + "}</script></body></html>", page);
    }

    [Fact]
    public void A_merged_page_whose_map_is_in_the_pieces_decodes_to_its_map_and_writes_back_the_same()
    {
        var segment = "{\"activity\":\"@startuml\\nstart\\n:qzvflow-step;\\nstop\\n@enduml\",\"pad\":\"" + new string('p', 300) + "\"}";
        var shard = """
            {"formatVersion":1,"kronikolVersion":"5.35.0","mergeableFormatVersion":1,"startTime":"2026-12-07T10:00:00Z",
             "endTime":"2026-12-07T10:05:00Z","features":[{"name":"Orders","scenarios":[{"id":"s1","name":"Place an order",
             "result":"Passed","diagrams":["@startuml\nA -> B : [[#iflow-a GET /orders]]\n@enduml"]}]}],
             "internalFlowSegments":{"iflow-a":SEGMENT}}
            """.Replace("SEGMENT", segment);
        var report = MergeableReportReader.Parse(shard);
        string written;
        using (CompressedPage.WithPieceBytes(64))
            written = MergeableReportRenderer.Render(report, Path.Combine(_directory, "TestRunReport.html"));
        var text = File.ReadAllText(written);

        var frames = CompressedPage.Read(text);
        using (var element = JsonDocument.Parse(SegmentElement(frames.Page)))
        {
            var z = element.RootElement.GetProperty("z").GetString()!;
            Assert.True(CompressedPage.IsToken(z), $"z holds {z[..Math.Min(z.Length, 20)]}");
            Assert.Contains("qzvflow-step", frames.Diagram(int.Parse(z[1..])), StringComparison.Ordinal);
        }

        using (var plain = JsonDocument.Parse(SegmentElement(CompressedPage.ToPlain(text))))
        {
            using var map = JsonDocument.Parse(Gunzip(plain.RootElement.GetProperty("z").GetString()!));
            Assert.Contains("qzvflow-step", map.RootElement.GetProperty("iflow-a").GetProperty("activity").GetString(), StringComparison.Ordinal);
        }

        string again;
        using (CompressedPage.WithPieceBytes(64))
            again = CompressedPage.EditPlain(text, plain => plain);
        Assert.Equal(text, again);
    }

    private static string SegmentElement(string html)
    {
        const string head = "<script id=\"iflow-segments\" type=\"application/json\">";
        var start = html.IndexOf(head, StringComparison.Ordinal);
        Assert.True(start >= 0, "the page carries a segment element");
        start += head.Length;
        return html[start..html.IndexOf("</script>", start, StringComparison.Ordinal)];
    }

    private static string Gunzip(string base64)
    {
        using var gzip = new GZipStream(new MemoryStream(Convert.FromBase64String(base64)), CompressionMode.Decompress);
        using var reader = new StreamReader(gzip);
        return reader.ReadToEnd();
    }
}
