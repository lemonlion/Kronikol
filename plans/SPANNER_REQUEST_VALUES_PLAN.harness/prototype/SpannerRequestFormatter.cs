using System.Globalization;
using System.Text;
using Google.Cloud.Spanner.V1;
using Google.Protobuf.WellKnownTypes;
using Kronikol.History;

namespace Kronikol.Extensions.Spanner;

/// <summary>
/// The note of a Spanner request: what the call asks for on the first line, as 5.35.2 wrote it, then what it carries.
/// The first line is what history, the warm-up marks, <c>--group-by route</c>, <c>diff --body</c> and Failures.md know a
/// statement-shaped call by, so a value never goes on it. PROTOTYPE of plans/SPANNER_REQUEST_VALUES_PLAN.md R1.
/// </summary>
internal static class SpannerRequestFormatter
{
    internal const string ParametersMarker = "\n-- Parameters: ";

    /// <summary>The note, with at most <paramref name="maxRows"/> rows, keys or sets of parameters; 0 leaves the values out.</summary>
    internal static string? Format(object? request, int maxRows)
    {
        maxRows = Math.Max(0, maxRows);
        return request switch
        {
            ExecuteSqlRequest statement => Statement(statement.Sql, statement.Params, maxRows > 0),
            ExecuteBatchDmlRequest batch => Batch(batch, maxRows),
            CommitRequest commit => Commit(commit, maxRows),
            ReadRequest read => Read(read, maxRows),
            _ => null
        };
    }

    private static string Statement(string sql, Struct? parameters, bool withValues) =>
        withValues && parameters is { Fields.Count: > 0 } ? sql + ParametersMarker + Parameters(parameters) : sql;

    private static string Parameters(Struct parameters) =>
        string.Join(", ", parameters.Fields.Select(p => $"{p.Key}={SpannerValueText.Of(p.Value)}"));

    // Every statement stays, as today: which tables a batch wrote is only in its SQL. The cap is on the values.
    private static string Batch(ExecuteBatchDmlRequest batch, int maxRows)
    {
        var note = new StringBuilder();
        var left = 0;
        for (var i = 0; i < batch.Statements.Count; i++)
        {
            var statement = batch.Statements[i];
            if (i > 0) note.Append('\n');
            note.Append(Statement(statement.Sql, statement.Params, i < maxRows));
            if (i >= maxRows && statement.Params is { Fields.Count: > 0 }) left++;
        }
        if (maxRows > 0 && left > 0)
            note.Append($"\n... ({left} more statements' parameters not shown)");
        return note.ToString();
    }

    private static string Commit(CommitRequest commit, int maxRows)
    {
        if (commit.Mutations.Count == 0) return "Commit (no mutations)";

        var note = new StringBuilder(Names(commit));
        if (maxRows == 0) return note.ToString();

        // A client sends one mutation per row (EF Core one per entity), so the rows are counted over the whole commit: a
        // cap per mutation never bites. A row names its mutation where the commit holds more than one kind.
        var named = commit.Mutations.Select(Name).Distinct(StringComparer.Ordinal).Skip(1).Any();
        var total = 0L;
        foreach (var mutation in commit.Mutations)
        {
            total += Rows(mutation);
            foreach (var row in Lines(mutation, Math.Max(0, maxRows - (int)Math.Min(maxRows, total - Rows(mutation)))))
                note.Append('\n').Append(named ? Name(mutation) + " " : "").Append(row);
        }
        if (total > maxRows)
            note.Append($"\n... ({total - maxRows} more rows not shown)");
        return note.ToString();
    }

    /// <summary>How much of a statement's templated first line is the call's key (InteractionShape.HeadLength).</summary>
    private const int KeyLength = 120;

    // Every mutation by name, as today, until the line is as long as the key made from it, ids and numbers marked; then the
    // rest by kind and count. A commit of 5,000 rows wrote 75,000 characters of one name, sixteen lines of it in the diagram.
    private static string Names(CommitRequest commit)
    {
        var line = new StringBuilder();
        var i = 0;
        while (i < commit.Mutations.Count && (line.Length <= KeyLength || InteractionShape.TemplateStatement(line.ToString()).Length <= KeyLength))
            line.Append(i == 0 ? "" : "; ").Append(Name(commit.Mutations[i++]));
        if (i == commit.Mutations.Count) return line.ToString();
        var rest = commit.Mutations.Skip(i).GroupBy(Name).Select(kind => $"{kind.Count()} {kind.Key}");
        return line.Append($"; ... ({commit.Mutations.Count - i} more: {string.Join(", ", rest)})").ToString();
    }

    private static string Name(Mutation m) => m.OperationCase switch
    {
        Mutation.OperationOneofCase.Insert => $"INSERT {m.Insert.Table}",
        Mutation.OperationOneofCase.Update => $"UPDATE {m.Update.Table}",
        Mutation.OperationOneofCase.InsertOrUpdate => $"UPSERT {m.InsertOrUpdate.Table}",
        Mutation.OperationOneofCase.Replace => $"REPLACE {m.Replace.Table}",
        Mutation.OperationOneofCase.Delete => $"DELETE {m.Delete.Table}",
        _ => "Unknown mutation"
    };

    private static Mutation.Types.Write? Write(Mutation m) => m.OperationCase switch
    {
        Mutation.OperationOneofCase.Insert => m.Insert,
        Mutation.OperationOneofCase.Update => m.Update,
        Mutation.OperationOneofCase.InsertOrUpdate => m.InsertOrUpdate,
        Mutation.OperationOneofCase.Replace => m.Replace,
        _ => null
    };

    private static long Rows(Mutation m) =>
        Write(m) is { } write ? write.Values.Count
        : m.OperationCase == Mutation.OperationOneofCase.Delete ? Keys(m.Delete.KeySet) : 0;

    private static IEnumerable<string> Lines(Mutation m, int max) =>
        Write(m) is { } write ? write.Values.Take(max).Select(row => SpannerValueText.Row(row, write.Columns))
        : m.OperationCase == Mutation.OperationOneofCase.Delete ? KeyLines(m.Delete.KeySet).Take(max) : [];

    private static long Keys(KeySet? keys) => keys is null ? 0 : keys.Keys.Count + keys.Ranges.Count + (keys.All ? 1 : 0);

    private static IEnumerable<string> KeyLines(KeySet? keys)
    {
        if (keys is null) yield break;
        if (keys.All) yield return "all keys";
        foreach (var key in keys.Keys)
            yield return "key " + SpannerValueText.Key(key);
        foreach (var range in keys.Ranges)
            yield return Range(range);
    }

    private static string Range(KeyRange range)
    {
        var from = range.StartKeyTypeCase switch
        {
            KeyRange.StartKeyTypeOneofCase.StartClosed => ">= " + SpannerValueText.Key(range.StartClosed),
            KeyRange.StartKeyTypeOneofCase.StartOpen => "> " + SpannerValueText.Key(range.StartOpen),
            _ => null
        };
        var to = range.EndKeyTypeCase switch
        {
            KeyRange.EndKeyTypeOneofCase.EndClosed => "<= " + SpannerValueText.Key(range.EndClosed),
            KeyRange.EndKeyTypeOneofCase.EndOpen => "< " + SpannerValueText.Key(range.EndOpen),
            _ => null
        };
        return "keys " + string.Join(" and ", new[] { from, to }.Where(bound => bound is not null));
    }

    private static string Read(ReadRequest read, int maxRows)
    {
        var note = new StringBuilder($"Read table: {read.Table}");
        if (maxRows == 0) return note.ToString();
        if (read.Index.Length > 0) note.Append($"\nindex {read.Index}");
        if (read.Columns.Count > 0) note.Append($"\ncolumns {string.Join(", ", read.Columns)}");
        foreach (var line in KeyLines(read.KeySet).Take(maxRows)) note.Append('\n').Append(line);
        if (Keys(read.KeySet) is var keys && keys > maxRows) note.Append($"\n... ({keys - maxRows} more keys not shown)");
        if (read.Limit > 0) note.Append($"\nlimit {read.Limit.ToString(CultureInfo.InvariantCulture)}");
        return note.ToString();
    }
}

/// <summary>
/// A value as a note shows it, the same in a parameter, a written row, a key and a row read back: text and numbers as
/// they were sent, a list and a struct written out, everything cut at 500 characters with what was left out after it.
/// </summary>
internal static class SpannerValueText
{
    internal const int MaxLength = 500;
    private const int MaxDepth = 8;

    internal static string Of(Value? value)
    {
        var text = new StringBuilder();
        Append(text, value, 0);
        return text.ToString();
    }

    /// <summary>A row by its columns' names, as a response's row reads: <c>{OrderId: 1, Status: new}</c>.</summary>
    internal static string Row(ListValue row, IReadOnlyList<string> columns) =>
        "{" + string.Join(", ", row.Values.Select((value, i) => $"{(i < columns.Count ? columns[i] : $"col{i}")}: {Of(value)}")) + "}";

    /// <summary>A key: its parts in the order of the table's primary key, which a request does not name.</summary>
    internal static string Key(ListValue? key) => "(" + string.Join(", ", (key ?? new ListValue()).Values.Select(Of)) + ")";

    private static void Append(StringBuilder text, Value? value, int depth)
    {
        switch (value?.KindCase)
        {
            case Value.KindOneofCase.BoolValue: text.Append(value.BoolValue ? "true" : "false"); break;
            case Value.KindOneofCase.NumberValue: text.Append(value.NumberValue.ToString("G", CultureInfo.InvariantCulture)); break;
            case Value.KindOneofCase.StringValue: text.Append(Cut(value.StringValue)); break;
            case Value.KindOneofCase.ListValue: AppendItems(text, '[', value.ListValue.Values, ']', depth, item => Append(text, item, depth + 1)); break;
            case Value.KindOneofCase.StructValue: AppendItems(text, '{', value.StructValue.Fields, '}', depth, field => { text.Append(field.Key).Append(": "); Append(text, field.Value, depth + 1); }); break;
            default: text.Append("null"); break;
        }
    }

    // Stops at the length a value is cut at, so an embedding of 1,536 floats costs what a line of them does.
    private static void AppendItems<T>(StringBuilder text, char open, ICollection<T> items, char close, int depth, Action<T> append)
    {
        text.Append(open);
        if (depth >= MaxDepth && items.Count > 0)
        {
            text.Append("...").Append(close);
            return;
        }
        var start = text.Length;
        var written = 0;
        foreach (var item in items)
        {
            if (text.Length - start >= MaxLength)
            {
                text.Append($", ... ({items.Count - written} more)");
                break;
            }
            if (written++ > 0) text.Append(", ");
            append(item);
        }
        text.Append(close);
    }

    private static string Cut(string value)
    {
        if (value.Length <= MaxLength) return value;
        // Never between the two halves of a surrogate pair.
        var end = char.IsHighSurrogate(value[MaxLength - 1]) ? MaxLength - 1 : MaxLength;
        return $"{value[..end]}... ({value.Length} chars)";
    }
}
