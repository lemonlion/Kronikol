using System.Text.Json;

namespace Kronikol.Reports.Merge;

public static partial class MergeableReportReader
{
    /// <summary>
    /// What a data file has at its root under <paramref name="names"/> (#231). A run writes what a reader wants alone before its features, so nothing past the
    /// features' key is read and a report of a hundred megabytes answers as soon as a small one, unless <paramref name="pastFeatures"/> asks for a key that
    /// stands behind them, which are stepped over. Empty for a file that has none of them, and for one that cannot be read: whoever reads the report says so.
    /// </summary>
    internal static IReadOnlyDictionary<string, JsonElement> ReadRoot(string path, bool pastFeatures, params string[] names)
    {
        var found = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        try
        {
            using var stream = OpenJson(path, out _);
            using var window = new JsonWindow(stream);
            var reader = window.Start(ReaderOptions);
            if (!window.Read(ref reader) || reader.TokenType != JsonTokenType.StartObject)
                return found;
            while (found.Count < names.Length)
            {
                window.ReadToken(ref reader);
                if (reader.TokenType == JsonTokenType.EndObject || reader.GetString() is not { } name || !pastFeatures && name == "features")
                    break;
                if (!names.Contains(name, StringComparer.Ordinal))
                {
                    window.SkipValue(ref reader);
                    continue;
                }
                window.ReadWholeValue(ref reader);
                using var value = JsonDocument.ParseValue(ref reader);
                found[name] = value.RootElement.Clone();
            }
        }
        catch (Exception exception) when (exception is JsonException or FormatException or IOException or UnauthorizedAccessException or InvalidOperationException or Compression.ReportDecodeException)
        {
            return found;
        }
        return found;
    }

    /// <summary>The processes a data file writes down as those of its run before its own; what one has in common with it is given here.</summary>
    internal static IReadOnlyList<EarlierProcess> ProcessesBefore(string path, string? report, string? suite, string? host) =>
        ReadRoot(path, pastFeatures: false, "earlierProcesses").TryGetValue("earlierProcesses", out var list) ? EarlierProcess.ParseList(list, report, suite, host) : [];

    /// <summary>The run a data file says it is of, and when that ended; null for a merge of several, or for a file that says none.</summary>
    internal static (string Run, DateTimeOffset At)? RunOf(string path)
    {
        var root = ReadRoot(path, pastFeatures: true, "endTime", "runIds");
        return root.TryGetValue("runIds", out var ids) && ids.ValueKind == JsonValueKind.Array && ids.GetArrayLength() == 1 && ids[0].GetString() is { Length: > 0 } run
               && root.TryGetValue("endTime", out var end) && end.TryGetDateTimeOffset(out var at)
            ? (run, at)
            : null;
    }
}
