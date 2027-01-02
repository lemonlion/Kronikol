using System.Globalization;
using System.Text;
using Google.Protobuf.WellKnownTypes;
using Kronikol.Sql;

namespace Kronikol.Extensions.Spanner;

/// <summary>
/// A value of the Spanner API as a note shows it, the same in a parameter, a written row, a key and a row read back: text and numbers as they were
/// sent, which for an INT64, a NUMERIC, a date and bytes is text, and a list written out. A STRUCT is sent as a list and reads as one. Everything is
/// cut at 500 characters, with what was left out behind it.
/// </summary>
internal static class SpannerValueText
{
    internal const int MaxLength = 500;

    // How many lists within lists are written. A value is data, and can be nested without end.
    private const int MaxDepth = 8;

    internal static string Of(Value? value)
    {
        var text = new StringBuilder();
        Append(text, value, 0);
        return text.ToString();
    }

    /// <summary>A text of which there can be more than its beginning, its <paramref name="length"/> being that of all.</summary>
    internal static string OfText(string text, long length) => SqlRowFormatter.Printable(SqlRowFormatter.Cut(text, MaxLength, length));

    /// <summary>A row by the names of its columns, <c>{OrderId: 1, Status: new}</c>.</summary>
    internal static string Row(IEnumerable<Value> row, IReadOnlyList<string> columns) => Row(row.Select(Of), columns);

    /// <summary>The same of values that are written already.</summary>
    internal static string Row(IEnumerable<string> row, IReadOnlyList<string> columns) =>
        "{" + string.Join(", ", row.Select((value, i) => $"{(i < columns.Count ? columns[i] : $"col{i}")}: {value}")) + "}";

    /// <summary>A key, <c>(cust-7, 1)</c>: its parts in the order of the table's primary key, whose columns a request does not name.</summary>
    internal static string Key(ListValue? key) => "(" + string.Join(", ", (key?.Values ?? []).Select(Of)) + ")";

    private static void Append(StringBuilder text, Value? value, int depth)
    {
        switch (value?.KindCase)
        {
            case Value.KindOneofCase.BoolValue:
                text.Append(value.BoolValue ? "true" : "false");
                break;
            case Value.KindOneofCase.NumberValue:
                // A point on every machine.
                text.Append(value.NumberValue.ToString("G", CultureInfo.InvariantCulture));
                break;
            case Value.KindOneofCase.StringValue:
                text.Append(OfText(value.StringValue, value.StringValue.Length));
                break;
            case Value.KindOneofCase.ListValue:
                AppendItems(text, '[', value.ListValue.Values, ']', depth, item => Append(text, item, depth + 1));
                break;
            case Value.KindOneofCase.StructValue:
                AppendItems(text, '{', value.StructValue.Fields, '}', depth, field =>
                {
                    text.Append(field.Key).Append(": ");
                    Append(text, field.Value, depth + 1);
                });
                break;
            default:
                text.Append("null");
                break;
        }
    }

    // Stops at the length a text is cut at, so that an embedding of 1,536 numbers costs what a line of them does.
    private static void AppendItems<T>(StringBuilder text, char open, ICollection<T> items, char close, int depth, Action<T> append)
    {
        text.Append(open);
        if (depth >= MaxDepth && items.Count > 0)
        {
            text.Append("...").Append(close);
            return;
        }

        var (start, written) = (text.Length, 0);
        foreach (var item in items)
        {
            if (text.Length - start >= MaxLength)
            {
                text.Append($", ... ({items.Count - written} more)");
                break;
            }
            if (written++ > 0)
                text.Append(", ");
            append(item);
        }
        text.Append(close);
    }
}
