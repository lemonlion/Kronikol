using System.Buffers;
using System.Collections;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Kronikol.Tracking;

namespace Kronikol.Sql;

/// <summary>
/// How captured rows read in a note: one rule for the rows a reader returned (<see cref="TrackingDbDataReader"/>) and
/// the rows a bulk insert sent (ClickHouse.Driver's <c>InsertBinaryAsync</c>), governed by the same
/// <see cref="SqlResponseDetail"/>, <c>MaxResponseRows</c> and <c>MaxValueDisplayLength</c>.
/// </summary>
internal static class SqlRowFormatter
{
    internal const int MaxDisplayedColumns = 20;

    internal static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = false,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        // A NaN among a list's numbers is one of its values. Refused, it cost the note every row it listed.
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals
    };

    /// <summary>
    /// A cell as a note shows it: bytes by their length, a long value cut with its full length after it, and a value
    /// System.Text.Json writes as it is (a number, text, a date or time, a GUID, an enum, a JSON document, or a list or
    /// map of those) kept as it is. Any other value is a provider's own type (a geography, a range, a network address)
    /// and is kept as its text: serialized as an object, its properties were read by reflection when the reader closed,
    /// and one that threw failed the application's own call (5.11.1).
    /// </summary>
    internal static object FormatCellValue(object value, int maxValueLen)
    {
        if (value is byte[] bytes)
            return $"[bytes: {bytes.Length}]";

        var str = HasNoTextOfItsOwn(value) && !IsPlainJsonValue(value) ? ValueText(value) : TextOf(value);
        if (str.Length > Math.Max(0, maxValueLen))
            return Cut(str, maxValueLen);

        return IsPlainJsonValue(value) ? value : str;
    }

    /// <summary>
    /// A scalar result as a note shows it: <c>null</c>, or its <see cref="ValueText"/> cut at
    /// <paramref name="maxValueLen"/> with its full length after it.
    /// </summary>
    internal static string ScalarText(object? result, int maxValueLen) =>
        result is null or DBNull ? "null" : Cut(ValueText(result), maxValueLen);

    /// <summary>How much of a value the suite's redaction is asked about before the value is cut: far more than is shown, and not a text of any length.</summary>
    internal const int RedactedLength = 65_536;

    /// <summary>
    /// A text cut at <paramref name="maxValueLen"/>, with its full length after it. A suite's content patterns
    /// (<see cref="CaptureRedaction.ContentPatterns"/>) go over it first: what is left of a key or a token once it is cut is no match for a pattern
    /// that describes all of it, and stood in the report. Where no more is held of a text than its beginning, <see cref="RedactedLength"/> of it is as good as
    /// all, and <paramref name="fullLength"/> is how long it is.
    /// </summary>
    internal static string Cut(string text, int maxValueLen, long? fullLength = null)
    {
        // MaxValueDisplayLength is a plain int: a negative one cuts at nothing, where the range it made threw into the application's own call until 5.11.1.
        var (length, full) = (Math.Max(0, maxValueLen), fullLength ?? text.Length);
        if (full <= length)
            return text;
        if (RequestResponseLogger.Redaction is { ContentPatterns.Count: > 0 } redaction)
        {
            text = redaction.RedactContentText(text.Length > RedactedLength ? text[..RedactedLength] : text)!;
            if (text.Length <= length && full <= RedactedLength)
                return text;
            length = Math.Min(length, text.Length);
        }

        // Never between the two halves of one character, of which neither is text.
        if (length > 0 && length < text.Length && char.IsHighSurrogate(text[length - 1]))
            length--;
        return $"{text[..length]}... ({full} chars)";
    }

    private static readonly SearchValues<char> ControlCharacters = SearchValues.Create([.. Enumerable.Range(0, ' ').Select(i => (char)i).Where(c => c is not ('\t' or '\n' or '\r'))]);

    /// <summary>
    /// A text with its control characters written out, as JSON has them (<c>\u0001</c>), but for a tab and a line's end. A diagram draws a note of which a
    /// tenth is such characters as <c>[binary content]</c>, and with one value of them went the statement it was sent with.
    /// </summary>
    internal static string Printable(string text)
    {
        if (!text.AsSpan().ContainsAny(ControlCharacters))
            return text;
        var written = new StringBuilder(text.Length + 16);
        foreach (var c in text)
            _ = ControlCharacters.Contains(c) ? written.Append("\\u").Append(((int)c).ToString("X4", CultureInfo.InvariantCulture)) : written.Append(c);
        return written.ToString();
    }

    /// <summary>
    /// A single value as a note shows it, a scalar result or a parameter, written as the same value is in a row (as JSON):
    /// numbers, dates and times the same on every machine, text as it is, bytes by their length, and a list, a map or a
    /// JSON document written out, whatever it holds. Until 4.16.3 each wrapper wrote it with the machine's culture, so
    /// <c>SELECT 2.5</c> answered <c>2,5</c> on a German machine, and until 5.47.0 a list was its .NET type,
    /// <c>System.Int64[]</c>. A value whose text cannot be had is shown as its type and the exception, never thrown.
    /// </summary>
    internal static string ValueText(object value)
    {
        try
        {
            return value switch
            {
                string text => Printable(text),
                byte[] bytes => $"[bytes: {bytes.Length}]",
                DateTime or DateTimeOffset or DateOnly or TimeOnly or TimeSpan => JsonSerializer.Serialize(value, value.GetType(), JsonOptions).Trim('"'),
                IFormattable formattable => formattable.ToString(null, System.Globalization.CultureInfo.InvariantCulture),
                _ when IsHeld(value) && IsPlainJsonType(value.GetType()) => JsonSerializer.Serialize(value, value.GetType(), JsonOptions),
                _ when HasNoTextOfItsOwn(value) => Items((IEnumerable)value, 0),
                _ => value.ToString() ?? ""
            };
        }
        catch (Exception ex)
        {
            return Unreadable(value, ex);
        }
    }

    /// <summary>A list or a map of anything, item by item: each as JSON has it where it is a plain value, and by its own text where it is a provider's own or any other object.</summary>
    private static string Items(IEnumerable values, int depth)
    {
        if (depth > MaxTypeDepth)
            return "...";
        return values is IDictionary map
            ? "{" + string.Join(",", map.Keys.Cast<object>().Select(key => $"{JsonSerializer.Serialize(ValueText(key), JsonOptions)}:{Item(map[key])}")) + "}"
            : "[" + string.Join(",", values.Cast<object?>().Select(Item)) + "]";

        string Item(object? item) => item switch
        {
            null or DBNull => "null",
            byte[] => ValueText(item),
            _ when IsPlainJsonValue(item) && (item is string or not IEnumerable || IsHeld(item)) => JsonSerializer.Serialize(item, item.GetType(), JsonOptions),
            _ when HasNoTextOfItsOwn(item) => Items((IEnumerable)item, depth + 1),
            _ => ValueText(item)
        };
    }

    /// <summary>How much of a parameter's list, map or JSON document a note shows, as <c>MaxValueDisplayLength</c> has it for a cell.</summary>
    private const int MaxStructureLength = 500;

    /// <summary>
    /// A parameter as the line under its statement has it: <c>@id=7</c>, a null as <c>@id=null</c>, and any other value as
    /// <see cref="ValueText"/> writes it. A text is whole, as it was sent, and a list, a map or a JSON document is cut
    /// where a cell is, with its full length after it; with <paramref name="maxValueLen"/> every value is cut there.
    /// </summary>
    internal static string Parameter(string? name, object? value, int? maxValueLen = null)
    {
        if (value is null or DBNull)
            return $"{name}=null";
        var text = ValueText(value);
        var limit = maxValueLen ?? (value is JsonDocument || HasNoTextOfItsOwn(value) ? MaxStructureLength : null);
        return $"{name}={(limit is { } length ? Cut(text, length) : text)}";
    }

    /// <summary>
    /// A statement with the parameters it was sent with behind it, <c>-- Parameters: @id=7, @name=Ann</c>. They are as they were sent, line breaks and
    /// all, so a suite that redacts a key finds it: what reads the note for the statement in it, as history's rule does, stops where the line
    /// begins (<see cref="History.StatementReading"/>). A blank statement has no line for them to stand under.
    /// </summary>
    internal static string? WithParameters(string? statement, string parameters) =>
        string.IsNullOrWhiteSpace(statement) ? statement : statement + ParametersMarker + parameters;

    /// <summary>What a statement's parameters stand behind in its note.</summary>
    internal const string ParametersMarker = "\n-- Parameters: ";

    private static string TextOf(object value)
    {
        try
        {
            return value.ToString() ?? "";
        }
        catch (Exception ex)
        {
            return Unreadable(value, ex);
        }
    }

    private static string Unreadable(object value, Exception ex) => $"({value.GetType().Name}: {ex.GetType().Name})";

    private static bool IsPlainJsonValue(object value) => value switch
    {
        double number => double.IsFinite(number),
        float number => float.IsFinite(number),
        _ => IsPlainJsonType(value.GetType()),
    };

    /// <summary>
    /// Whether a value is a JSON document, or a list or a map that is held in memory. A sequence that makes its values as it
    /// is read is none: a command can be given one, and read here first it would have none left for the driver, or do its
    /// work twice.
    /// </summary>
    private static bool IsHeld(object value) => value switch
    {
        JsonDocument or ICollection => true,
        IEnumerable when value.GetType() is var type => GenericInterface(type, typeof(ICollection<>)) is not null || GenericInterface(type, typeof(IReadOnlyCollection<>)) is not null,
        _ => false
    };

    /// <summary>Whether a value is a list or a map whose own text is its .NET type. One of a provider's own can have a text, as a polygon's points do, and keeps it.</summary>
    private static bool HasNoTextOfItsOwn(object value) => value is IEnumerable and not string && IsHeld(value) && TextOf(value) == value.GetType().ToString();

    // How deep a list of lists is looked into. A type can be a sequence of itself (Newtonsoft's JToken, a geometry's parts), and
    // going on into one ended the process with a stack overflow until 5.47.0.
    private const int MaxTypeDepth = 8;

    private static bool IsPlainJsonType(Type type, int depth = 0)
    {
        if (depth > MaxTypeDepth)
            return false;
        type = Nullable.GetUnderlyingType(type) ?? type;
        if (type == typeof(IntPtr) || type == typeof(UIntPtr))
            return false;
        if (type.IsPrimitive || type.IsEnum || type == typeof(string) || type == typeof(decimal) || type == typeof(Guid)
            || type == typeof(DateTime) || type == typeof(DateTimeOffset) || type == typeof(DateOnly) || type == typeof(TimeOnly)
            || type == typeof(TimeSpan) || type == typeof(JsonElement) || typeof(JsonDocument).IsAssignableFrom(type) || type == typeof(byte[]))
            return true;
        if (type.IsArray)
            return type.GetArrayRank() == 1 && IsPlainJsonType(type.GetElementType()!, depth + 1);

        var map = GenericInterface(type, typeof(IDictionary<,>)) ?? GenericInterface(type, typeof(IReadOnlyDictionary<,>));
        if (map is not null)
            return map.GetGenericArguments()[0] == typeof(string) && IsPlainJsonType(map.GetGenericArguments()[1], depth + 1);

        var sequence = GenericInterface(type, typeof(IEnumerable<>));
        return sequence is not null && IsPlainJsonType(sequence.GetGenericArguments()[0], depth + 1);
    }

    private static Type? GenericInterface(Type type, Type definition) =>
        type.IsGenericType && type.GetGenericTypeDefinition() == definition
            ? type
            : type.GetInterfaces().FirstOrDefault(i => i.IsGenericType && i.GetGenericTypeDefinition() == definition);

    /// <summary>The column list a count-and-columns note shows, cut after <see cref="MaxDisplayedColumns"/> names.</summary>
    internal static string? FormatColumnNames(IReadOnlyList<string> names)
    {
        if (names.Count == 0) return null;

        if (names.Count <= MaxDisplayedColumns)
            return string.Join(", ", names);

        return $"{string.Join(", ", names.Take(MaxDisplayedColumns))} ... (+{names.Count - MaxDisplayedColumns} more)";
    }

    /// <summary>
    /// The note for <paramref name="totalRows"/> rows, of which <paramref name="capturedRows"/> are the first ones kept
    /// (each already formatted cell by cell): a count, a count and the columns, or the rows as JSON with a footer for
    /// those past <paramref name="maxRows"/>.
    /// </summary>
    internal static string Format(SqlResponseDetail detail, int maxRows, long totalRows, IReadOnlyList<object> capturedRows, string? columnNames)
    {
        var rowLabel = totalRows == 1 ? "1 row" : $"{totalRows} rows";

        if (detail == SqlResponseDetail.RowCountOnly)
            return rowLabel;

        if (detail == SqlResponseDetail.RowCountAndColumns || maxRows == 0)
            return columnNames is not null ? $"{rowLabel} [{columnNames}]" : rowLabel;

        // FullRows
        var sb = new StringBuilder();

        sb.Append(capturedRows.Count > 0 ? RowsAsJson(capturedRows) ?? rowLabel : rowLabel);

        if (maxRows > 0 && totalRows > maxRows)
            sb.Append($"\n... ({totalRows - maxRows} more rows not shown)");

        return sb.ToString();
    }

    // Cells are plain values by FormatCellValue; one that System.Text.Json refuses still leaves the note with the count
    // rather than throwing.
    private static string? RowsAsJson(IReadOnlyList<object> rows)
    {
        try
        {
            return JsonSerializer.Serialize(rows, JsonOptions);
        }
        catch (Exception)
        {
            return null;
        }
    }
}
