using System.Globalization;
using System.Text;
using Google.Cloud.Spanner.V1;
using Google.Protobuf;
using Google.Protobuf.Reflection;
using Google.Protobuf.WellKnownTypes;
using Grpc.Core;

namespace Kronikol.Extensions.Spanner;

public static class SpannerResponseFormatter
{
    private const int MaxDisplayedColumns = 20;

    /// <summary>
    /// Formats a ResultSet response (from ExecuteSql or Read): its rows, or for a DML statement, which has none, how many it changed.
    /// </summary>
    public static string? FormatResultSet(
        ResultSet response, SpannerResponseDetail detail, int maxRows)
    {
        maxRows = Math.Max(0, maxRows);
        var rowCount = response.Rows.Count;
        string[]? columns = response.Metadata?.RowType is { } type ? [.. type.Fields.Select(field => field.Name)] : null;
        if (rowCount == 0 && columns is not { Length: > 0 })
            return Changed(response.Stats);

        // The rows by themselves: their number and their columns stand only where no row does.
        if (detail != SpannerResponseDetail.FullRows || maxRows == 0 || rowCount == 0)
            return Head(rowCount, columns, detail != SpannerResponseDetail.RowCountOnly);
        var rows = string.Join('\n', response.Rows.Take(maxRows).Select(row => SpannerValueText.Row(row.Values, columns ?? [])));
        return rowCount > maxRows ? $"{rows}\n... ({rowCount - maxRows} more rows not shown)" : rows;
    }

    /// <summary>
    /// What a DML statement changed, in the words of the ADO.NET command and the SQL packages. The server gives the number beside its rows, of which
    /// it has none; until 5.47.1 that number was not read, and every such statement was answered <c>0 rows</c>.
    /// </summary>
    internal static string Changed(ResultSetStats? stats) => stats?.RowCountCase switch
    {
        ResultSetStats.RowCountOneofCase.RowCountExact => $"{stats.RowCountExact.ToString(CultureInfo.InvariantCulture)} rows affected",
        // Partitioned DML can run a part of its work twice, and says the least it can have changed.
        ResultSetStats.RowCountOneofCase.RowCountLowerBound => $"at least {stats.RowCountLowerBound.ToString(CultureInfo.InvariantCulture)} rows affected",
        _ => "0 rows"
    };

    /// <summary>How many rows, and with <paramref name="named"/> of which columns: <c>2 rows [Id, Name]</c>.</summary>
    internal static string Head(long rows, IReadOnlyList<string>? columns, bool named)
    {
        var label = rows == 1 ? "1 row" : $"{rows.ToString(CultureInfo.InvariantCulture)} rows";
        if (!named || columns is not { Count: > 0 })
            return label;
        var more = columns.Count > MaxDisplayedColumns ? $" ... (+{columns.Count - MaxDisplayedColumns} more)" : "";
        return $"{label} [{string.Join(", ", columns.Take(MaxDisplayedColumns))}{more}]";
    }

    // In the clients that have multiplexed sessions, and not in the one the package asks for at least.
    private static readonly FieldDescriptor? PrecommitToken = CommitResponse.Descriptor.FindFieldByName("precommit_token");

    /// <summary>
    /// Formats a CommitResponse (commit timestamp). One with a token asks for the commit again, which the client makes: nothing is committed by it.
    /// </summary>
    public static string? FormatCommitResponse(CommitResponse response)
    {
        if (PrecommitToken?.Accessor.GetValue(response) is not null)
            return "Not committed yet: the client commits again";
        if (response.CommitTimestamp is null || response.CommitTimestamp.Equals(new Timestamp()))
            return "Committed";

        return $"Committed at {response.CommitTimestamp.ToDateTimeOffset():O}";
    }

    /// <summary>
    /// Formats an ExecuteBatchDmlResponse (per-statement stats).
    /// </summary>
    public static string? FormatBatchDmlResponse(
        ExecuteBatchDmlResponse response, SpannerResponseDetail detail) => FormatBatchDmlResponse(response, detail, null);

    /// <summary>The same where it is known how many statements were <paramref name="sent"/>: one that fails ends its batch, and those behind it are not run.</summary>
    internal static string FormatBatchDmlResponse(ExecuteBatchDmlResponse response, SpannerResponseDetail detail, int? sent)
    {
        var count = response.ResultSets.Count;
        var sb = new StringBuilder();
        sb.Append(sent is { } all && all != count ? $"{count} of {all} statement{(all == 1 ? "" : "s")}" : $"{count} statement{(count == 1 ? "" : "s")}");

        if (detail != SpannerResponseDetail.RowCountOnly && count > 0)
        {
            var rowCounts = response.ResultSets
                .Select(rs => rs.Stats?.RowCountExact ?? 0)
                .Select(c => c == 1 ? "1 row" : $"{c} rows");
            sb.Append($" [{string.Join(", ", rowCounts)}]");
        }

        return sb.ToString();
    }

    /// <summary>
    /// Why a call failed that the server answered, and null for one that did not fail. A batch of statements, and a batch of writes, is answered as a
    /// call that went well, and says in its answer that a part of it did not (<c>google.rpc.Status</c>): the client throws for it, or its caller has
    /// to look.
    /// </summary>
    internal static string? FailureIn(object? response) => response switch
    {
        ExecuteBatchDmlResponse { Status: { Code: not 0 } status } => Reason(status),
        BatchWriteResponse { Status: { Code: not 0 } status } => Reason(status),
        _ => null
    };

    private static string Reason(Google.Rpc.Status status) => status.Message.Length > 0 ? $"{(StatusCode)status.Code}: {status.Message}" : $"{(StatusCode)status.Code}";

    /// <summary>
    /// Formats accumulated PartialResultSet chunks from a streaming response. They are read as they stand: a value that came in pieces has to be in
    /// them as it came, and not joined by then, as the client joins it.
    /// </summary>
    public static string? FormatPartialResultSets(
        IReadOnlyList<PartialResultSet> chunks, SpannerResponseDetail detail, int maxRows)
    {
        var rows = new SpannerRowCollector(maxRows);
        foreach (var chunk in chunks)
            rows.Add(chunk);
        return rows.Format(detail);
    }

    /// <summary>
    /// Gets the full JSON representation for Raw verbosity. A <c>google.protobuf.Any</c> (a failed batch statement's
    /// <c>google.rpc.Status</c> details) is written as its type URL and bytes: <c>JsonFormatter.Default</c> throws on
    /// one whose type its registry does not hold, which failed the application's call.
    /// </summary>
    public static string? FormatRaw<TResponse>(TResponse response)
    {
        if (response is IMessage protoMsg)
            return JsonFormatter.ToDiagnosticString(protoMsg);
        return null;
    }
}
