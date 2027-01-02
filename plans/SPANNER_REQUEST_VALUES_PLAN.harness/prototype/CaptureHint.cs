using System.Text.Json;
using System.Text.RegularExpressions;

namespace Kronikol.Extensions.Spanner;

/// <summary>
/// Whether a captured statement names placeholders it never fills in, read from the statement alone. ParameterCaptureHint
/// scans the whole note, so a value that looks like a placeholder trips it: <c>@ann</c>, <c>$100</c>, <c>?id=1</c>, and the
/// <c>:false</c> of any BigQuery body. PROTOTYPE of plans/SPANNER_REQUEST_VALUES_PLAN.md R1.
/// </summary>
internal static partial class CaptureHint
{
    internal static bool Applies(string category, string? note)
    {
        if (string.IsNullOrEmpty(note) || note.Contains("\n-- Parameters: ", StringComparison.Ordinal))
            return false;
        return category switch
        {
            "Spanner" => !NamesAndValues().IsMatch(note) && Placeholder().IsMatch(note),
            "BigQuery" => Query(note) is { } query && Placeholder().IsMatch(query),
            _ => Placeholder().IsMatch(note)
        };
    }

    // The query a BigQuery body asks for, or null where the body holds its values or is no query.
    private static string? Query(string body)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            if (document.RootElement.ValueKind != JsonValueKind.Object) return null;
            var query = document.RootElement.TryGetProperty("query", out var direct) && direct.ValueKind == JsonValueKind.String ? document.RootElement
                : document.RootElement.TryGetProperty("configuration", out var job) && job.TryGetProperty("query", out var nested) && nested.ValueKind == JsonValueKind.Object ? nested : default;
            if (query.ValueKind != JsonValueKind.Object || (query.TryGetProperty("queryParameters", out var values) && values.ValueKind == JsonValueKind.Array && values.GetArrayLength() > 0))
                return null;
            return query.TryGetProperty("query", out var text) ? text.GetString() : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // A commit's or a read's note: names on line 1 and, under it, what they carry. No statement, so no placeholder. A DML
    // statement whose line breaks after its table (UPDATE Orders / SET ...) differs from it on the second line.
    [GeneratedRegex(@"\A(?:Read table: |Commit \(no mutations\)|(?:(?:INSERT|UPDATE|UPSERT|REPLACE|DELETE) (?:`[^`]*`|\S+?)|Unknown mutation)(?:; |\z|\n(?:(?:INSERT|UPDATE|UPSERT|REPLACE|DELETE) (?:`[^`]*`|\S+) )?(?:\{|key \(|keys |all keys|\.\.\. \()))", RegexOptions.CultureInvariant)]
    private static partial Regex NamesAndValues();

    // ParameterCaptureHint's own.
    [GeneratedRegex(@"(?<![\w@])@[A-Za-z_]\w*|(?<!\w)\$\d+|(?<![\w:]):[A-Za-z_]\w*|(?<![?\w])\?(?!\?)", RegexOptions.CultureInvariant)]
    private static partial Regex Placeholder();
}
