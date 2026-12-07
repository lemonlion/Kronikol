using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Kronikol.Compression;
using Kronikol.Reports.Merge;
using Kronikol.Tool;

namespace Kronikol.Tests.Reports.Merge;

/// <summary>
/// The merge reads a shard one scenario at a time (plans/LARGE_SHARDS_MERGE_PLAN.md, #244): a shard of more JSON than one
/// string can hold reads, the window grows only to the largest single item, and every input reads as reading the whole
/// document read it until 5.35.0, gates, repeats, broken files and text that is not plain UTF-8 included.
/// </summary>
/// <remarks>The ids T1 to T14 are the plan's section 7.</remarks>
public class LargeShardReaderTests : IDisposable
{
    private const string Header = """{"formatVersion":3,"kronikolVersion":"5.35.0","mergeableFormatVersion":1,""";
    private const int StringLimit = 1_073_741_791;

    private readonly string _root = Path.Combine(Path.GetTempPath(), "kronikol-large-shard-" + Guid.NewGuid().ToString("N"));

    public LargeShardReaderTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        JsonWindow.CapForTests.Value = null;
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    // ---------------------------------------------------------------- the ceiling (T1, T1b, T2, T3, T4, T14)

    [Fact]
    public void T1_a_shard_over_the_string_limit_reads_and_its_window_stays_at_128_KB()
    {
        var item = Encoding.UTF8.GetBytes("\"" + new string('x', 1022) + "\",");
        var count = StringLimit / item.Length + 1;

        var report = MergeableReportReader.Read(() => Pieces(Header + "\"padding\":[", Repeat(item, count), "\"end\"]," + Features(3) + "}"));

        Assert.Equal(["s1", "s2", "s3"], report.Features.Single().Scenarios.Select(s => s.Id));
        Assert.True((long)item.Length * count > StringLimit);
        Assert.Equal(JsonWindow.InitialSize, MergeableReportReader.LastWindowHighWater);
    }

    [Fact]
    public void T1b_an_unknown_value_that_is_one_long_string_is_held_once_and_past_the_cap_refused_by_name()
    {
        const int Length = 300_000_000;
        Func<Stream> open = () => Pieces(Header + "\"padding\":\"", Repeat(Encoding.UTF8.GetBytes(new string('y', 1_000_000)), Length / 1_000_000),
            "\"," + Features(1) + "}");

        var report = MergeableReportReader.Read(open);

        Assert.Single(report.Features.Single().Scenarios);
        Assert.InRange(MergeableReportReader.LastWindowHighWater, Length, 2L * Length);

        JsonWindow.CapForTests.Value = 64 << 20;
        var refused = Assert.Throws<FormatException>(() => MergeableReportReader.Read(open));
        Assert.Contains("the report's 'padding'", refused.Message, StringComparison.Ordinal);
        Assert.Contains("more than one item can be read", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void T2_a_shard_over_2_GiB_of_many_small_tokens_reads()
    {
        var item = Encoding.UTF8.GetBytes("\"" + new string('z', 1022) + "\",");
        var count = (int)(2_150_000_000L / item.Length);

        var report = MergeableReportReader.Read(() => Pieces(Header + "\"padding\":[", Repeat(item, count), "\"end\"]," + Features(2) + "}"));

        Assert.True((long)item.Length * count > 2_147_483_648L);
        Assert.Equal(2, report.Features.Single().Scenarios.Length);
    }

    [Fact]
    public void T3_the_window_never_passes_the_larger_of_128_KB_and_twice_the_largest_item()
    {
        var scenarios = Enumerable.Range(1, 3_000).Select(i => Scenario($"s{i}", body: new string('b', i == 1_500 ? 400_000 : 45_000 + i % 7_000))).ToList();
        var largest = scenarios.Max(s => Encoding.UTF8.GetByteCount(s));

        var report = MergeableReportReader.Read(() => Pieces(Header + "\"features\":[{\"name\":\"Orders\",\"scenarios\":[",
            scenarios.Select((s, i) => Encoding.UTF8.GetBytes(i == 0 ? s : "," + s)), "]}]}"));

        Assert.Equal(3_000, report.Features.Single().Scenarios.Length);
        Assert.True(report.Interactions.Length == 3_000);
        Assert.InRange(MergeableReportReader.LastWindowHighWater, JsonWindow.InitialSize, Math.Max(JsonWindow.InitialSize, 2L * largest));
    }

    [Fact]
    public void T4_a_5_MB_body_across_many_refills_reads_whole()
    {
        var body = string.Concat(Enumerable.Range(0, 600_000).Select(i => $"é\"\\{i % 10}☃ "));
        Assert.True(Encoding.UTF8.GetByteCount(body) > 5_000_000);

        var report = MergeableReportReader.Read(() => Pieces(Header + Features(1, body) + "}"));

        Assert.Equal(body, report.Interactions.Single().Content);
    }

    [Fact]
    public void T14_Parse_reads_through_the_walker()
    {
        MergeableReportReader.LastWindowHighWater = 0;

        MergeableReportReader.Parse("{" + Header[1..] + Features(1) + "}");

        Assert.Equal(JsonWindow.InitialSize, MergeableReportReader.LastWindowHighWater);
    }

    // ---------------------------------------------------------------- the gates (T5)

    [Theory]
    [InlineData("4.0.0", true)]
    [InlineData("5.35.0", false)]
    public void T5_a_kronikolVersion_after_the_features_decides_the_assertions_as_it_did(string version, bool inferred)
    {
        var shard = """{"mergeableFormatVersion":1,"formatVersion":1,"features":[{"name":"F","scenarios":[""" +
                    """{"id":"t","name":"s","result":"Passed","steps":[{"text":"it is so"}]}]}],"kronikolVersion":"VERSION"}""".Replace("VERSION", version);

        Assert.Equal(inferred, MergeableReportReader.Parse(shard).Features[0].Scenarios[0].Steps![0].IsAssertion);
    }

    [Fact]
    public void T5_a_kronikolVersion_met_again_after_the_features_is_the_one_that_counts()
    {
        var shard = """{"mergeableFormatVersion":1,"formatVersion":1,"kronikolVersion":"5.35.0","features":[{"name":"F","scenarios":[""" +
                    """{"id":"t","name":"s","result":"Passed","steps":[{"text":"it is so"}]}]}],"kronikolVersion":"4.0.0"}""";

        Assert.True(MergeableReportReader.Parse(shard).Features[0].Scenarios[0].Steps![0].IsAssertion);
    }

    [Theory]
    [InlineData("""{"formatVersion":"x","kronikolVersion":"5.35.0","componentRelationships":[]}""", "missing 'features'")]
    [InlineData("""{"formatVersion":99,"kronikolVersion":"5.35.0","features":[]}""", "GenerateMergeableData")]
    [InlineData("""{"features":[],"formatVersion":99,"kronikolVersion":"5.35.0"}""", "GenerateMergeableData")]
    [InlineData("""{"mergeableFormatVersion":2,"formatVersion":99,"kronikolVersion":"5.35.0","features":[]}""", "mergeableFormatVersion 2")]
    [InlineData("""{"features":[],"mergeableFormatVersion":2,"formatVersion":99}""", "mergeableFormatVersion 2")]
    [InlineData("""{"mergeableFormatVersion":1,"features":[],"formatVersion":99}""", "formatVersion 99")]
    [InlineData("""{"kronikolVersion":"5.35.0","features":[{"name":"F","scenarios":[{"id":"t","httpInteractions":[{"content":{"$z":"bad"}}]}]}]}""",
        "GenerateMergeableData")]
    [InlineData("""{"mergeableFormatVersion":1,"formatVersion":1,"kronikolVersion":"5.35.0","features":[],"mergeableFormatVersion":2}""",
        "mergeableFormatVersion 2")]
    [InlineData("""[1,2]""", "missing 'features'")]
    public void T5_each_failing_pair_of_gates_gives_the_message_it_gave(string shard, string expected)
    {
        var refused = Assert.Throws<FormatException>(() => MergeableReportReader.Parse(shard));

        Assert.Contains(expected, refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void T5_a_gate_that_fails_before_the_features_passes_when_the_key_is_met_again_after_them()
    {
        var shard = """{"mergeableFormatVersion":2,"formatVersion":1,"kronikolVersion":"5.35.0",""" + Features(1) + ""","mergeableFormatVersion":1}""";

        Assert.Single(MergeableReportReader.Parse(shard).Features[0].Scenarios);
    }

    [Fact]
    public void T5_a_syntax_error_after_a_failing_gate_is_what_is_reported_as_it_was()
    {
        var shard = """{"mergeableFormatVersion":2,"features":[{"name":"F"}],"x":tru}""";

        Assert.ThrowsAny<JsonException>(() => MergeableReportReader.Parse(shard));
    }

    // ---------------------------------------------------------------- order and repeats (T6)

    [Fact]
    public void T6_scenarios_before_a_features_name_and_tags_read_as_after_them()
    {
        var after = MergeableReportReader.Parse("{" + Header[1..] + "\"" + """features":[{"name":"Orders","tags":["a"],"scenarios":[""" + Scenario("s1") + "]}]}");
        var before = MergeableReportReader.Parse("{" + Header[1..] + "\"" + """features":[{"scenarios":[""" + Scenario("s1") + """],"name":"Orders","tags":["a"]}]}""");

        Assert.Equal(Describe(after), Describe(before));
    }

    [Fact]
    public void T6_a_background_before_the_features_still_follows_every_scenarios_calls()
    {
        const string Background = "\"" + """background":{"interactions":[{"type":"Request","method":"GET","uri":"http://h/bg","content":"background"}]}""";
        var last = MergeableReportReader.Parse("{" + Header[1..] + Features(2) + "," + Background + "}");
        var first = MergeableReportReader.Parse("{" + Header[1..] + Background + "," + Features(2) + "}");

        Assert.Equal(Describe(last), Describe(first));
        Assert.Equal("background", first.Interactions[^1].Content);
    }

    [Theory]
    [InlineData("features")]
    [InlineData("scenarios")]
    [InlineData("background")]
    [InlineData("internalFlowSegments")]
    [InlineData("wholeTestFlow")]
    public void T6_a_key_given_twice_is_read_from_its_last_and_the_first_is_dropped_with_its_errors(string key)
    {
        const string Broken = """{"id":"x","name":"x","httpInteractions":[{"content":{"$z":"not gzip"}}]}""";
        var shard = key switch
        {
            "features" => "{" + Header[1..] + "\"" + """features":[{"name":"Old","scenarios":[""" + Broken + "]}]," + Features(1) + "}",
            "scenarios" => "{" + Header[1..] + "\"" + """features":[{"name":"F","scenarios":[""" + Broken + "],\"scenarios\":[" + Scenario("s1") + "]}]}",
            "background" => "{" + Header[1..] + "\"" + """background":{"interactions":[{"content":{"$z":"not gzip"}}]},""" + Features(1) +
                            ""","background":{"interactions":[{"type":"Request","method":"GET","uri":"http://h/","content":"kept"}]}}""",
            "internalFlowSegments" => "{" + Header[1..] + "\"" + """internalFlowSegments":{"a":{"old":1}},""" + Features(1) +
                                      ""","internalFlowSegments":{"b":{"new":2}}}""",
            _ => "{" + Header[1..] + "\"" + """wholeTestFlow":{"a":5},""" + Features(1) + ""","wholeTestFlow":{"b":{"activityHtml":"new","spanCount":2}}}""",
        };

        var report = MergeableReportReader.Parse(shard);

        Assert.Equal(["s1"], report.Features.SelectMany(f => f.Scenarios).Select(s => s.Id));
        switch (key)
        {
            case "background":
                Assert.Equal("kept", report.Interactions[^1].Content);
                break;
            case "internalFlowSegments":
                Assert.Equal(["b"], report.InternalFlowSegments.Keys);
                break;
            case "wholeTestFlow":
                Assert.Equal("new", Assert.Single(report.WholeTestFlow).Value.ActivityHtml);
                break;
        }
    }

    // ---------------------------------------------------------------- broken files (T7, T7b)

    [Theory]
    [InlineData(400, false)]
    [InlineData(-30, false)]
    [InlineData(-2, false)]
    [InlineData(-1, false)]
    [InlineData(-40, true)]
    [InlineData(-3, true)]
    public void T7_a_shard_cut_off_is_named_and_never_loops(int cut, bool inAValueNotRead)
    {
        // The last two cut inside a key the reader steps over token by token, where it would spin if the end of the stream
        // read as one more token; the first four inside a scenario, between them, and before the root's end.
        var whole = "{" + Header[1..] + Features(3, new string('c', 1_000))
                    + (inAValueNotRead ? ",\"padding\":[" + string.Join(",", Enumerable.Range(0, 20).Select(i => $"{{\"n\":[{i},{i}]}}")) + "]" : "") + "}";
        var at = cut > 0 ? cut : whole.Length + cut;
        var path = Write("cut.json", Encoding.UTF8.GetBytes(whole[..at]));

        // On a worker, so a reader that loops at the cut fails the fact instead of hanging the run.
        var read = Task.Run(() => MergeableReportRenderer.MergeFiles([path]));
        Assert.True(((IAsyncResult)read).AsyncWaitHandle.WaitOne(TimeSpan.FromSeconds(60)), "the read of a cut shard did not end");

        var refused = Assert.IsType<FormatException>(read.Exception?.InnerException);
        Assert.StartsWith(path, refused.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("}x")]
    [InlineData("}{}")]
    public void T7b_content_after_the_root_is_refused(string tail)
    {
        var shard = "{" + Header[1..] + Features(1) + tail;

        Assert.ThrowsAny<JsonException>(() => MergeableReportReader.Parse(shard));
    }

    [Fact]
    public void T7b_a_compressed_shard_whose_marker_declares_another_length_is_refused_by_name()
    {
        var json = Encoding.UTF8.GetBytes("{" + Header[1..] + Features(2) + "}");
        var path = Path.Combine(_root, "wrong-length.krkl");
        long length;
        using (var file = File.Create(path))
            length = ReportFileWriter.Write(file, s => s.Write(json), RequiredKeys.None);
        var marker = new byte[ReportFileFormat.MarkerLength];
        ReportFileFormat.WriteMarker(marker, length + 7);
        using (var file = File.OpenWrite(path))
            file.Write(marker);

        var refused = Assert.Throws<FormatException>(() => MergeableReportRenderer.MergeFiles([path]));

        Assert.StartsWith(path, refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_feature_or_scenario_that_is_not_an_object_is_named_with_its_shard()
    {
        var path = Write("odd.json", Encoding.UTF8.GetBytes("{" + Header[1..] + "\"" + """features":[{"name":"F","scenarios":[5]}]}"""));

        var refused = Assert.Throws<FormatException>(() => MergeableReportRenderer.MergeFiles([path]));

        Assert.StartsWith(path, refused.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("json")]
    [InlineData("gzip")]
    [InlineData("krkl")]
    [InlineData("utf-16")]
    public void A_shard_once_read_is_closed(string form)
    {
        // The decoders leave the file open for its owner, and the walker's stream is that owner: reading 5.35.0's way, the
        // file was closed by its using, and nothing may hold it open after the read.
        var json = "{" + Header[1..] + Features(1) + "}";
        var path = Path.Combine(_root, "closed." + form);
        if (form == "krkl")
        {
            using var file = File.Create(path);
            ReportFileWriter.Write(file, s => s.Write(Encoding.UTF8.GetBytes(json)), RequiredKeys.None);
        }
        else
        {
            File.WriteAllBytes(path, form switch
            {
                "gzip" => Gzip(Encoding.UTF8.GetBytes(json)),
                "utf-16" => [.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes(json)],
                _ => Encoding.UTF8.GetBytes(json),
            });
        }

        MergeableReportReader.ReadFile(path);

        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
    }

    // ---------------------------------------------------------------- text that is not plain UTF-8 (T8, T8b, T8c)

    [Theory]
    [InlineData("utf-16")]
    [InlineData("utf-16BE")]
    [InlineData("utf-32")]
    [InlineData("gzip-bom")]
    public void T8_a_file_with_a_mark_reads_as_its_plain_UTF8_twin(string form)
    {
        var json = "{" + Header[1..] + Features(2, "Grüße ☃ \U0001F600") + "}";
        var plain = MergeableReportReader.ReadFile(Write("plain.json", Encoding.UTF8.GetBytes(json)));

        var bytes = form switch
        {
            "utf-16" => [.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes(json)],
            "utf-16BE" => [.. Encoding.BigEndianUnicode.GetPreamble(), .. Encoding.BigEndianUnicode.GetBytes(json)],
            "utf-32" => [.. Encoding.UTF32.GetPreamble(), .. Encoding.UTF32.GetBytes(json)],
            _ => Gzip([.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(json)]),
        };
        var marked = MergeableReportReader.ReadFile(Write(form + ".json", bytes));

        Assert.Equal(Describe(plain), Describe(marked));
    }

    [Theory]
    [InlineData(new byte[] { 0x80 })]
    [InlineData(new byte[] { 0xE2, 0x82 })]
    [InlineData(new byte[] { 0xC0, 0xAF })]
    [InlineData(new byte[] { 0xED, 0xA0, 0x80 })]
    [InlineData(new byte[] { 0xF4, 0x90, 0x80, 0x80 })]
    public void T8b_bytes_that_are_not_UTF8_read_as_U_FFFD_where_they_did(byte[] bad)
    {
        byte[] body = [.. "before "u8, .. bad, .. " after"u8];
        byte[] json = [.. Encoding.UTF8.GetBytes("{" + Header[1..] + Features(1, "BODY") + "}")];
        var at = json.AsSpan().IndexOf("BODY"u8);
        byte[] shard = [.. json[..at], .. body, .. json[(at + 4)..]];

        foreach (var file in new[] { Write("bad.json", shard), Write("bad.json.gz", Gzip(shard)) })
            Assert.Equal(Encoding.UTF8.GetString(body), MergeableReportReader.ReadFile(file).Interactions.Single().Content);
    }

    [Fact]
    public void T8c_Parse_refuses_a_lone_surrogate_and_a_leading_byte_order_mark_as_it_did()
    {
        var surrogate = Assert.Throws<ArgumentException>(() => MergeableReportReader.Parse("{" + Header[1..] + Features(1, "BODY").Replace("BODY", "\uD800") + "}"));
        Assert.Equal("Cannot transcode invalid UTF-16 string to UTF-8 JSON text.", surrogate.Message);

        var mark = Assert.ThrowsAny<JsonException>(() => MergeableReportReader.Parse("﻿{" + Header[1..] + Features(1) + "}"));
        Assert.Contains("0xEF", mark.Message, StringComparison.Ordinal);
    }

    // ---------------------------------------------------------------- an item past the window's cap, through the CLI (T12)

    [Fact]
    public void T12_a_scenario_larger_than_the_windows_cap_is_refused_by_name_with_exit_1()
    {
        var path = Write("big.json", Encoding.UTF8.GetBytes("{" + Header[1..] + "\"" + """features":[{"name":"Orders","scenarios":[""" +
                                                             Scenario("s1") + "," + Scenario("s2", new string('q', 3_000_000)) + "]}]}"));
        JsonWindow.CapForTests.Value = 1 << 20;
        var error = new StringWriter();

        var exit = MergeCommand.Run([path, "-o", Path.Combine(_root, "out", "merged.html")], new StringWriter(), error, _ => null);

        Assert.Equal(1, exit);
        Assert.Contains(path, error.ToString(), StringComparison.Ordinal);
        Assert.Contains("scenario 2 of feature 'Orders'", error.ToString(), StringComparison.Ordinal);
    }

    // ---------------------------------------------------------------- helpers

    private static string Features(int scenarios, string body = "ok") =>
        "\"features\":[{\"name\":\"Orders\",\"scenarios\":[" + string.Join(",", Enumerable.Range(1, scenarios).Select(i => Scenario($"s{i}", body))) + "]}]";

    private static string Scenario(string id, string body = "ok") =>
        $$"""{"id":"{{id}}","name":"Scenario {{id}}","result":"Passed","steps":[{"keyword":"Given","text":"a step"}],""" +
        "\"" + $$"""httpInteractions":[{"type":"Request","method":"POST","uri":"http://h/{{id}}","content":{{JsonSerializer.Serialize(body)}}}]}""";

    private static IEnumerable<byte[]> Repeat(byte[] piece, int count) => Enumerable.Repeat(piece, count);

    /// <summary>The pieces in order, each made only when the reader reaches it.</summary>
    private static Stream Pieces(string head, IEnumerable<byte[]> middle, string tail) =>
        new PieceStream(new[] { Encoding.UTF8.GetBytes(head) }.Concat(middle).Concat(new[] { Encoding.UTF8.GetBytes(tail) }));

    private static Stream Pieces(string whole) => new PieceStream(new[] { Encoding.UTF8.GetBytes(whole) });

    private string Write(string name, byte[] bytes)
    {
        var path = Path.Combine(_root, name);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    private static byte[] Gzip(byte[] bytes)
    {
        using var buffer = new MemoryStream();
        using (var gzip = new GZipStream(buffer, CompressionLevel.Fastest))
            gzip.Write(bytes);
        return buffer.ToArray();
    }

    private static string Describe(MergeableReport report)
    {
        var text = new StringBuilder();
        text.AppendLine($"{report.KronikolVersion} {report.Features.Length}");
        foreach (var feature in report.Features)
        {
            text.AppendLine($"F {feature.DisplayName} [{string.Join(",", feature.Tags ?? [])}]");
            foreach (var scenario in feature.Scenarios)
            {
                text.AppendLine($"  S {scenario.Id} {scenario.DisplayName} {scenario.Result}");
                foreach (var step in scenario.Steps ?? [])
                    text.AppendLine($"    {step.Keyword}|{step.Text}|{step.IsAssertion}");
            }
        }
        foreach (var call in report.Interactions)
            text.AppendLine($"I {call.TestId} {call.Method.Value} {call.Uri} {call.Content}");
        foreach (var diagram in report.Diagrams)
            text.AppendLine($"D {diagram.TestRuntimeId} {diagram.CodeBehind}");
        foreach (var (key, value) in report.InternalFlowSegments)
            text.AppendLine($"G {key} {value.GetRawText()}");
        foreach (var (key, value) in report.WholeTestFlow)
            text.AppendLine($"W {key} {value}");
        foreach (var diagnostic in report.Diagnostics)
            text.AppendLine($"X {diagnostic.Message}");
        return text.ToString();
    }

    /// <summary>A stream made as it is read, from pieces, that cannot seek: no file and no array of the whole.</summary>
    private sealed class PieceStream(IEnumerable<byte[]> pieces) : Stream
    {
        private readonly IEnumerator<byte[]> _pieces = pieces.GetEnumerator();
        private byte[] _piece = [];
        private int _at;

        public override int Read(byte[] buffer, int offset, int count)
        {
            while (_at == _piece.Length)
            {
                if (!_pieces.MoveNext())
                    return 0;
                _piece = _pieces.Current;
                _at = 0;
            }
            var n = Math.Min(count, _piece.Length - _at);
            Buffer.BlockCopy(_piece, _at, buffer, offset, n);
            _at += n;
            return n;
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
