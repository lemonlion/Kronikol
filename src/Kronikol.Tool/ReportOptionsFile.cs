using System.Text.Json;
using Kronikol.Reports;

namespace Kronikol.Tool;

/// <summary>
/// The file <c>--report-options</c> names, for <c>merge</c> and <c>ingest</c>: report options as one JSON object, in the shape a mergeable report
/// holds its own (<see cref="ReportOptionsData"/>), comments and a last comma allowed, as a person writes it.
/// </summary>
internal static class ReportOptionsFile
{
    /// <summary>
    /// What the file sets, by option, or null with everything wrong with it on <paramref name="error"/>, so that one correction is enough. Called
    /// before a report is read: a misspelt name is found at once, and not after a long merge that did not follow it.
    /// </summary>
    internal static SortedDictionary<string, string>? Read(string path, TextWriter error)
    {
        var refused = new List<string>();
        SortedDictionary<string, string> set;
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(path), new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            set = ReportOptionsData.OfOptionsFile(document.RootElement, refused.Add);
        }
        catch (JsonException exception)
        {
            error.WriteLine($"The report options of {path} are not valid JSON: {exception.Message}");
            return null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            error.WriteLine($"Could not read the report options: {exception.Message}");
            return null;
        }

        foreach (var said in refused)
            error.WriteLine($"{path}: {said}");
        return refused.Count == 0 ? set : null;
    }
}
