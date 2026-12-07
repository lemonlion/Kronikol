using System.Text;
using Kronikol.Reports.Merge;
using Kronikol.Tool;

namespace Kronikol.Tests.Reports.Merge;

/// <summary>
/// What <c>kronikol merge</c> writes when a report is large (plans/LARGE_SHARDS_MERGE_PLAN.md 5.6 and 5.7, #244): the plain
/// data file as a stream, byte for byte what the string held, and a merge that runs out of memory says in which phase and
/// over which shard, with exit 1, where the runtime used to print "Out of memory." and abort.
/// </summary>
/// <remarks>The ids T10, T10b and T11 are the plan's section 7.</remarks>
public class MergeStreamedOutputsTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "kronikol-merge-streamed-" + Guid.NewGuid().ToString("N"));

    public MergeStreamedOutputsTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        MergeCommand.PhaseHookForTests.Value = null;
        foreach (var file in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories))
            File.SetAttributes(file, FileAttributes.Normal);
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    [Fact]
    public void T10_the_plain_data_file_written_as_a_stream_is_what_Serialize_returns_byte_for_byte()
    {
        var report = MergeableReportRenderer.MergeFiles([Shard("a", "Orders"), Shard("b", "Payments")]);
        using var written = new MemoryStream();

        MergeableReportRenderer.WritePlain(report, written);

        Assert.Equal(Encoding.UTF8.GetBytes(MergeableReportRenderer.Serialize(report)), written.ToArray());
    }

    [Fact]
    public void T10_kronikol_merge_writes_the_plain_data_file_it_wrote_from_a_string()
    {
        var shards = new[] { Shard("a", "Orders"), Shard("b", "Payments") };
        var output = Path.Combine(_root, "out", "merged.html");

        Assert.Equal(0, MergeCommand.Run([.. shards, "-o", output], new StringWriter(), new StringWriter(), _ => null));

        var merged = MergeableReportRenderer.CarryAttachments(MergeableReportRenderer.MergeFiles(shards), Path.GetDirectoryName(output)!);
        Assert.Equal(Encoding.UTF8.GetBytes(MergeableReportRenderer.Serialize(merged)), File.ReadAllBytes(Path.ChangeExtension(output, ".json")));
    }

    [Fact]
    public void T10b_a_read_only_plain_data_file_stays_as_it_is_and_the_merge_says_it_could_not_write()
    {
        var output = Path.Combine(_root, "out", "merged.html");
        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        var data = Path.ChangeExtension(output, ".json");
        File.WriteAllText(data, "kept");
        File.SetAttributes(data, FileAttributes.ReadOnly);
        Assert.SkipWhen(WritesThroughReadOnly(data), "this user writes through a read-only attribute (root), so the merge may write the file");
        var error = new StringWriter();

        var exit = MergeCommand.Run([Shard("a", "Orders"), "-o", output], new StringWriter(), error, _ => null);

        Assert.Equal(1, exit);
        Assert.Contains("Could not write", error.ToString(), StringComparison.Ordinal);
        Assert.Equal("kept", File.ReadAllText(data));
        Assert.Empty(Directory.EnumerateFiles(Path.GetDirectoryName(output)!, "*.tmp"));
    }

    [Theory]
    [InlineData("read 1", "reading shard 1 of 2", "a.json")]
    [InlineData("read 2", "reading shard 2 of 2", "b.json")]
    [InlineData("merge", "merging the 2 shards", null)]
    [InlineData("attachments", "carrying the shards' attachments", null)]
    [InlineData("render", "rendering the HTML report", null)]
    [InlineData("data", "writing the merged data file; the HTML report was written", null)]
    [InlineData("beside", "writing the files beside the merged report", null)]
    public void T11_running_out_of_memory_in_a_phase_names_it_and_exits_1(string phase, string expected, string? shard)
    {
        var shards = new[] { Shard("a", "Orders"), Shard("b", "Payments") };
        var output = Path.Combine(_root, "out", "merged.html");
        MergeCommand.PhaseHookForTests.Value = key =>
        {
            if (key == phase)
                throw new OutOfMemoryException();
        };
        var error = new StringWriter();

        var exit = MergeCommand.Run([.. shards, "-o", output], new StringWriter(), error, _ => null);

        Assert.Equal(1, exit);
        Assert.Contains("Ran out of memory " + expected, error.ToString(), StringComparison.Ordinal);
        Assert.Contains(MergeCommand.MemoryHelp, error.ToString(), StringComparison.Ordinal);
        if (shard is not null)
            Assert.Contains(Path.Combine(_root, shard) + ", ", error.ToString(), StringComparison.Ordinal);
        if (phase == "read 2")
            Assert.Contains("after reading ", error.ToString(), StringComparison.Ordinal);

        var folder = Path.GetDirectoryName(output)!;
        var written = Directory.Exists(folder) ? Directory.EnumerateFiles(folder).Select(Path.GetFileName).ToList() : [];
        Assert.DoesNotContain(written, name => name!.EndsWith(".tmp", StringComparison.Ordinal));
        if (phase is "read 1" or "read 2" or "merge" or "attachments" or "render")
            Assert.DoesNotContain("merged.html", written);
        if (phase is not "beside")
            Assert.DoesNotContain("merged.json", written);
    }

    private string Shard(string name, string feature)
    {
        var path = Path.Combine(_root, name + ".json");
        File.WriteAllText(path, """
            {"formatVersion":1,"kronikolVersion":"5.35.0","mergeableFormatVersion":1,"startTime":"2026-12-07T10:00:00Z",
             "endTime":"2026-12-07T10:05:00Z","features":[{"name":"FEATURE","scenarios":[
              {"id":"NAME1","name":"Place NAME","result":"Passed","steps":[{"keyword":"Given","text":"a step"}],
               "httpInteractions":[{"type":"Request","method":"POST","uri":"http://h/NAME","content":"{\"id\":1}",
                 "requestResponseId":"00000000-0000-0000-0000-00000000000DIGIT"}]}]}],
             "background":{"interactions":[{"type":"Request","method":"GET","uri":"http://h/health","content":"ok"}]}}
            """.Replace("FEATURE", feature).Replace("NAME", name).Replace("DIGIT", name == "a" ? "1" : "2"));
        return path;
    }

    // Root opens a file whose write bits are off, so on Linux as root a read-only data file can be written, as 5.35.0
    // wrote it, and the fact does not apply. Opening for writing changes no byte.
    private static bool WritesThroughReadOnly(string path)
    {
        try
        {
            using (new FileStream(path, FileMode.Open, FileAccess.Write)) { }
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }
}
