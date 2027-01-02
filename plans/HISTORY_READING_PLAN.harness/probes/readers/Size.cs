using System.Text;
using System.Text.Json;
using Kronikol.Compression;
using Kronikol.History;

namespace Probe;

/// <summary>What the run's line would add to a real report's data file: its size as JSON and compressed, before and after.</summary>
static class Size
{
    public static void Of(string folder)
    {
        var path = Path.Combine(folder, "TestRunReport.krkl");
        using var file = File.OpenRead(path);
        using var content = ReportFileFormat.Open(file).Stream;
        using var held = new MemoryStream();
        content.CopyTo(held);
        var json = held.ToArray();
        var fragment = HistoryFragment.Parse(File.ReadAllText(Path.Combine(folder, "History.run.json")));
        var block = Block(fragment);
        var text = Encoding.UTF8.GetString(json);
        var with = text[..text.LastIndexOf('}')] + ",\"historyRun\":" + block + "}";
        long Compressed(string of)
        {
            using var to = new MemoryStream();
            using var document = JsonDocument.Parse(of, new JsonDocumentOptions { MaxDepth = 512 });
            ReportFileWriter.Write(to, stream => { using var w = new Utf8JsonWriter(stream, new JsonWriterOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping, MaxDepth = 512 }); document.RootElement.WriteTo(w); }, RequiredKeys.None);
            return to.Length;
        }
        var (before, after) = (Compressed(text), Compressed(with));
        Console.WriteLine($"  {Path.GetFileName(folder.TrimEnd('/', '\\')),-34} {fragment.Roster.Count,5} scenarios  JSON {json.Length,10:N0} + {block.Length,7:N0} ({100.0 * block.Length / json.Length:0.0}%)  compressed {before,8:N0} + {after - before,6:N0} ({100.0 * (after - before) / before:0.0}%)  the fragment's own file {new FileInfo(Path.Combine(folder, "History.run.json")).Length,8:N0}");
    }

    private static string Block(HistoryFragment fragment)
    {
        // The fragment as a data file would carry it: its run, its calls and its bridges' calls; not the roster, not the raw calls.
        using var whole = JsonDocument.Parse(HistoryFragment.Write(fragment.Roster, fragment.Run, "x", fragment.Shapes));
        var parts = whole.RootElement.EnumerateObject().Where(p => p.Name is "historyFormatVersion" or "run" or "shapes" or "bridgeShapes").Select(p => $"\"{p.Name}\":{JsonSerializer.Serialize(p.Value)}");
        return "{" + string.Join(",", parts) + "}";
    }
}
