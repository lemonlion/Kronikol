using System.Globalization;
using System.Text;
using Google.Cloud.Spanner.V1;
using Google.Protobuf.WellKnownTypes;
using Kronikol.History;
using Kronikol.Reports;
using Kronikol.Sql;

namespace Kronikol.Extensions.Spanner;

/// <summary>
/// The note of a Spanner request, read from the message the client sent (#203, plans/SPANNER_REQUEST_VALUES_PLAN.md): on the first line what the
/// call asks for, a statement or the names of what a commit writes and a read reads, and under it what it carries.
/// </summary>
/// <remarks>
/// The first line is what history, the warm-up marks, <c>--group-by route</c>, the service card, <c>diff --body</c> and <c>Failures.md</c> know a
/// call with a statement by, so nothing the call carried goes on it, and it is what 5.45.4 wrote there. What a statement was sent with stands behind
/// the whole of what 5.45.4 wrote, so a cap of the suite's own (<see cref="Tracking.RequestResponseLogger.MaxContentLength"/>) takes none of that away.
/// </remarks>
internal static class SpannerRequestFormatter
{
    /// <summary>
    /// The note, with at most <paramref name="maxRows"/> rows, keys, or statements of a batch with their parameters; null for a message that has
    /// none. 0 leaves out every value the call carried.
    /// </summary>
    internal static string? Format(object? request, int maxRows)
    {
        maxRows = Math.Max(0, maxRows);
        return request switch
        {
            ExecuteSqlRequest statement => Statement(statement.Sql, statement.Params, maxRows),
            ExecuteBatchDmlRequest batch => Batch(batch, maxRows),
            CommitRequest { Mutations.Count: 0 } => "Commit (no mutations)",
            CommitRequest commit => Writes(commit.Mutations, maxRows),
            BatchWriteRequest write => write.MutationGroups.SelectMany(group => group.Mutations).ToArray() is { Length: > 0 } mutations ? Writes(mutations, maxRows) : null,
            ReadRequest read => Read(read.Table, read.Index, read.Columns, read.KeySet, read.Limit, maxRows),
            PartitionQueryRequest query => Statement(query.Sql, query.Params, maxRows),
            PartitionReadRequest read => Read(read.Table, read.Index, read.Columns, read.KeySet, 0, maxRows),
            _ => null
        };
    }

    // ─── Statements ──────────────────────────────────────────

    private static string Statement(string sql, Struct? parameters, int maxRows) =>
        maxRows > 0 && HasParameters(sql, parameters) ? SqlRowFormatter.WithParameters(sql, Parameters(parameters))! : sql;

    // Whether a statement has a line of them: one that names some and was sent without says so, since the server refuses it for that.
    private static bool HasParameters(string sql, Struct? parameters) => parameters is { Fields.Count: > 0 } || ParameterCaptureHint.NamesASpannerParameter(sql);

    private static string Parameters(Struct? parameters) =>
        List(parameters?.Fields.Select(p => $"{p.Key}={SpannerValueText.Of(p.Value)}") ?? [], parameters?.Fields.Count ?? 0, MaxParametersLength);

    /// <summary>How long a statement's parameters go on. One can have 65,535 of them, a list of ids a client writes out, and the line of a few columns is far from it.</summary>
    internal const int MaxParametersLength = 10_000;

    /// <summary>A statement's <paramref name="parameters"/> on one line, as far as <paramref name="maxLength"/> and how many more there are; <c>none</c> for none.</summary>
    internal static string List(IEnumerable<string> parameters, int count, int maxLength)
    {
        if (count == 0)
            return "none";
        var (line, written) = (new StringBuilder(), 0);
        foreach (var parameter in parameters)
        {
            if (line.Length >= maxLength)
                return line.Append($", ... ({(count - written).ToString(CultureInfo.InvariantCulture)} more)").ToString();
            line.Append(written++ == 0 ? "" : ", ").Append(parameter);
        }
        return line.ToString();
    }

    // Every statement stays: which tables a batch writes is said in its SQL alone. What is counted is the parameters, in a line for each statement, one that has
    // none too, so that the lines count as the statements do.
    private static string Batch(ExecuteBatchDmlRequest batch, int maxRows)
    {
        var statements = string.Join('\n', batch.Statements.Select(statement => statement.Sql));
        if (maxRows == 0 || !batch.Statements.Any(statement => HasParameters(statement.Sql, statement.Params)))
            return statements;

        var note = SqlRowFormatter.WithParameters(statements, string.Join(SqlRowFormatter.ParametersMarker, batch.Statements.Take(maxRows).Select(statement => Parameters(statement.Params))))!;
        var left = batch.Statements.Skip(maxRows).Count(statement => statement.Params is { Fields.Count: > 0 });
        return left > 0 ? $"{note}\n... ({left} more statements' parameters not shown)" : note;
    }

    // ─── A commit, and a batch of writes ─────────────────────

    private static string Writes(IReadOnlyList<Mutation> mutations, int maxRows)
    {
        var note = new StringBuilder(Names(mutations));
        if (maxRows == 0)
            return note.ToString();

        // Counted over the whole commit. A client sends one mutation a row, EF Core one an entity, so a count within each would never end a list.
        var (left, rows) = (maxRows, 0L);
        // A row says which mutation it is of where the commit has more than one kind.
        var named = mutations.Select(Name).Distinct(StringComparer.Ordinal).Skip(1).Any();
        foreach (var mutation in mutations)
        {
            rows += Rows(mutation);
            foreach (var line in left > 0 ? Lines(mutation).Take(left) : [])
            {
                note.Append('\n').Append(named ? Name(mutation) + " " : "").Append(line);
                left--;
            }
        }
        if (rows > maxRows)
            note.Append($"\n... ({(rows - maxRows).ToString(CultureInfo.InvariantCulture)} more rows not shown)");
        return note.ToString();
    }

    /// <summary>How much of a first line, its ids and numbers marked, is what the call is known by (<c>InteractionShape.HeadLength</c>).</summary>
    private const int KeyLength = 120;

    /// <summary>How long the line gets before it is shortened: far past that, since a suite's own templates can take most of a name away and bring what stands behind it into the key.</summary>
    private const int NamesLength = 500;

    // Every mutation by name so far, and the rest by kind and count where that is shorter. All of them by name were 75,000 characters for a commit of 5,000
    // rows, which a report drew as 127 lines of one name.
    private static string Names(IReadOnlyList<Mutation> mutations)
    {
        var line = new StringBuilder();
        var i = 0;
        while (i < mutations.Count && (line.Length <= NamesLength || InteractionShape.TemplateStatement(line.ToString()).Length <= KeyLength))
            line.Append(i == 0 ? "" : "; ").Append(Name(mutations[i++]));
        if (i == mutations.Count)
            return line.ToString();

        var rest = mutations.Skip(i).Select(Name).ToArray();
        var counted = $"; ... ({rest.Length} more: {string.Join(", ", rest.GroupBy(name => name).Select(kind => $"{kind.Count()} {kind.Key}"))})";
        return counted.Length < rest.Sum(name => name.Length + 2L) ? line.Append(counted).ToString() : line.Append("; ").AppendJoin("; ", rest).ToString();
    }

    private static string Name(Mutation mutation) => mutation.OperationCase switch
    {
        Mutation.OperationOneofCase.Insert => $"INSERT {mutation.Insert.Table}",
        Mutation.OperationOneofCase.Update => $"UPDATE {mutation.Update.Table}",
        Mutation.OperationOneofCase.InsertOrUpdate => $"UPSERT {mutation.InsertOrUpdate.Table}",
        Mutation.OperationOneofCase.Replace => $"REPLACE {mutation.Replace.Table}",
        Mutation.OperationOneofCase.Delete => $"DELETE {mutation.Delete.Table}",
        _ => "Unknown mutation"
    };

    private static Mutation.Types.Write? Written(Mutation mutation) => mutation.OperationCase switch
    {
        Mutation.OperationOneofCase.Insert => mutation.Insert,
        Mutation.OperationOneofCase.Update => mutation.Update,
        Mutation.OperationOneofCase.InsertOrUpdate => mutation.InsertOrUpdate,
        Mutation.OperationOneofCase.Replace => mutation.Replace,
        _ => null
    };

    private static int Rows(Mutation mutation) => Written(mutation)?.Values.Count ?? Count(mutation.Delete?.KeySet);

    private static IEnumerable<string> Lines(Mutation mutation) =>
        Written(mutation) is { } write ? write.Values.Select(row => SpannerValueText.Row(row.Values, write.Columns)) : Keys(mutation.Delete?.KeySet);

    // ─── Keys ────────────────────────────────────────────────

    private static int Count(KeySet? keys) => keys is null ? 0 : keys.Keys.Count + keys.Ranges.Count + (keys.All ? 1 : 0);

    private static IEnumerable<string> Keys(KeySet? keys)
    {
        if (keys is null)
            yield break;
        if (keys.All)
            yield return "all keys";
        foreach (var key in keys.Keys)
            yield return "key " + SpannerValueText.Key(key);
        foreach (var range in keys.Ranges)
            yield return "keys " + string.Join(" and ", Bounds(range));
    }

    private static IEnumerable<string> Bounds(KeyRange range)
    {
        if (range.StartKeyTypeCase != KeyRange.StartKeyTypeOneofCase.None)
            yield return range.StartKeyTypeCase == KeyRange.StartKeyTypeOneofCase.StartClosed
                ? ">= " + SpannerValueText.Key(range.StartClosed) : "> " + SpannerValueText.Key(range.StartOpen);
        if (range.EndKeyTypeCase != KeyRange.EndKeyTypeOneofCase.None)
            yield return range.EndKeyTypeCase == KeyRange.EndKeyTypeOneofCase.EndClosed
                ? "<= " + SpannerValueText.Key(range.EndClosed) : "< " + SpannerValueText.Key(range.EndOpen);
    }

    // ─── A read ──────────────────────────────────────────────

    private static string Read(string table, string index, IReadOnlyCollection<string> columns, KeySet? keySet, long limit, int maxRows)
    {
        var note = new StringBuilder($"Read table: {table}");
        if (maxRows == 0)
            return note.ToString();

        if (index.Length > 0)
            note.Append($"\nindex {index}");
        if (columns.Count > 0)
            note.Append($"\ncolumns {string.Join(", ", columns)}");
        foreach (var key in Keys(keySet).Take(maxRows))
            note.Append('\n').Append(key);
        if (Count(keySet) is var keys && keys > maxRows)
            note.Append($"\n... ({keys - maxRows} more keys not shown)");
        if (limit > 0)
            note.Append($"\nlimit {limit.ToString(CultureInfo.InvariantCulture)}");
        return note.ToString();
    }
}
