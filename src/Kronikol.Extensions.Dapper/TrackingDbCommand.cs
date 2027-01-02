using System.Globalization;
using Kronikol.Constants;
using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using System.Net;
using Microsoft.AspNetCore.Http;
using Kronikol.Sql;
using Kronikol.Tracking;

namespace Kronikol;

/// <summary>
/// Tracking decorator for Dapper database operations.
/// </summary>
public class TrackingDbCommand : DbCommand
{
    private readonly OpenCalls _open = new();
    private readonly DbCommand _inner;
    private readonly TrackingDbConnection _connection;
    private readonly DapperTrackingOptions _options;
    private readonly IHttpContextAccessor? _httpContextAccessor;

    public TrackingDbCommand(DbCommand inner, TrackingDbConnection connection, DapperTrackingOptions options, IHttpContextAccessor? httpContextAccessor = null)
    {
        _inner = inner;
        _connection = connection;
        _options = options;
        _httpContextAccessor = httpContextAccessor ?? options.HttpContextAccessor;
    }

    [AllowNull]
    public override string CommandText
    {
        get => _inner.CommandText;
        set => _inner.CommandText = value;
    }

    public override int CommandTimeout
    {
        get => _inner.CommandTimeout;
        set => _inner.CommandTimeout = value;
    }

    public override CommandType CommandType
    {
        get => _inner.CommandType;
        set => _inner.CommandType = value;
    }

    public override bool DesignTimeVisible
    {
        get => _inner.DesignTimeVisible;
        set => _inner.DesignTimeVisible = value;
    }

    public override UpdateRowSource UpdatedRowSource
    {
        get => _inner.UpdatedRowSource;
        set => _inner.UpdatedRowSource = value;
    }

    protected override DbConnection? DbConnection
    {
        get => _connection;
        set { /* connection is set via constructor */ }
    }

    protected override DbTransaction? DbTransaction
    {
        get => _inner.Transaction;
        set => _inner.Transaction = value;
    }

    protected override DbParameterCollection DbParameterCollection => _inner.Parameters;

    protected override DbParameter CreateDbParameter() => _inner.CreateParameter();
    public override void Prepare() => _inner.Prepare();
    public override void Cancel() => _inner.Cancel();

    protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior)
    {
        var ids = LogRequest();
        DbDataReader result;
        try
        {
            result = _inner.ExecuteReader(behavior);
        }
        catch (Exception ex)
        {
            LogFailure(ids, ex);
            throw;
        }
        if (ids is not null)
        {
            if (_options.LogResponseContent)
                return WrapReader(result, ids.Value.TraceId, ids.Value.RequestResponseId, behavior);
            LogResponse(ids.Value.TraceId, ids.Value.RequestResponseId);
        }
        return result;
    }

    protected override async Task<DbDataReader> ExecuteDbDataReaderAsync(
        CommandBehavior behavior, CancellationToken cancellationToken)
    {
        var ids = LogRequest();
        DbDataReader result;
        try
        {
            result = await _inner.ExecuteReaderAsync(behavior, cancellationToken);
        }
        catch (Exception ex)
        {
            LogFailure(ids, ex);
            throw;
        }
        if (ids is not null)
        {
            if (_options.LogResponseContent)
                return WrapReader(result, ids.Value.TraceId, ids.Value.RequestResponseId, behavior);
            LogResponse(ids.Value.TraceId, ids.Value.RequestResponseId);
        }
        return result;
    }

    public override int ExecuteNonQuery()
    {
        var ids = LogRequest();
        int result;
        try
        {
            result = _inner.ExecuteNonQuery();
        }
        catch (Exception ex)
        {
            LogFailure(ids, ex);
            throw;
        }
        if (ids is not null) LogResponse(ids.Value.TraceId, ids.Value.RequestResponseId, result);
        return result;
    }

    public override async Task<int> ExecuteNonQueryAsync(CancellationToken cancellationToken)
    {
        var ids = LogRequest();
        int result;
        try
        {
            result = await _inner.ExecuteNonQueryAsync(cancellationToken);
        }
        catch (Exception ex)
        {
            LogFailure(ids, ex);
            throw;
        }
        if (ids is not null) LogResponse(ids.Value.TraceId, ids.Value.RequestResponseId, result);
        return result;
    }

    public override object? ExecuteScalar()
    {
        var ids = LogRequest();
        object? result;
        try
        {
            result = _inner.ExecuteScalar();
        }
        catch (Exception ex)
        {
            LogFailure(ids, ex);
            throw;
        }
        if (ids is not null) LogResponseWithContent(ids.Value.TraceId, ids.Value.RequestResponseId, FormatScalar(result));
        return result;
    }

    public override async Task<object?> ExecuteScalarAsync(CancellationToken cancellationToken)
    {
        var ids = LogRequest();
        object? result;
        try
        {
            result = await _inner.ExecuteScalarAsync(cancellationToken);
        }
        catch (Exception ex)
        {
            LogFailure(ids, ex);
            throw;
        }
        if (ids is not null) LogResponseWithContent(ids.Value.TraceId, ids.Value.RequestResponseId, FormatScalar(result));
        return result;
    }

    // A statement that fails still gets its response, with the error: without one the diagram shows a call
    // that never answered, and the failure appears nowhere in the report.
    private void LogFailure((Guid TraceId, Guid RequestResponseId)? ids, Exception exception)
    {
        if (ids is not null) LogResponse(ids.Value.TraceId, ids.Value.RequestResponseId, exception: exception);
    }

    internal (Guid TraceId, Guid RequestResponseId)? LogRequest()
    {
        _connection.IncrementInvocationCount();
        try
        {
            return RequestLogged();
        }
        catch (Exception ex)
        {
            NotRecorded(ex);
            return null;
        }
    }

    private (Guid TraceId, Guid RequestResponseId)? RequestLogged()
    {
        if (!PhaseConfiguration.ShouldTrack(_options.TrackDuringSetup, _options.TrackDuringAction))
            return null;
        var effectiveVerbosity = PhaseConfiguration.GetEffectiveVerbosity(_options.Verbosity, _options.SetupVerbosity, _options.ActionVerbosity);

        var op = DapperOperationClassifier.Classify(CommandText, CommandType);
        if (_options.ExcludedOperations.Contains(op.Operation)) return null;

        var testInfo = TestInfoResolver.ResolveFor(_connection, _httpContextAccessor, _options.CurrentTestInfoFetcher);
        if (testInfo is null) return null;

        var traceId = Guid.NewGuid();
        var requestResponseId = Guid.NewGuid();

        var label = DapperOperationClassifier.GetDiagramLabel(op, effectiveVerbosity);
        OneOf<System.Net.Http.HttpMethod, string> method = effectiveVerbosity == DapperTrackingVerbosity.Raw
            ? DapperOperationClassifier.GetRawKeyword(CommandText) ?? "SQL"
            : label;
        var dataSource = _connection.InnerConnection.DataSource;
        var database = _connection.InnerConnection.Database;
        var uri = BuildUri(op, effectiveVerbosity, dataSource, database);
        var content = effectiveVerbosity == DapperTrackingVerbosity.Raw
            ? BuildParameterizedContent()
            : _options.LogSqlText ? CommandText : null;

        _open.Open(new RequestResponseLog(
            testInfo.Value.Name,
            testInfo.Value.Id,
            method,
            content,
            uri,
            [],
            _options.ServiceName,
            _options.CallerName,
            RequestResponseType.Request,
            traceId,
            requestResponseId,
            false,
            DependencyCategory: DependencyCategories.SQL)
        {
            AttributionSource = testInfo.Value.Source,
            Phase = TestPhaseContext.Current,
            RecordedBefore8 = Before8(effectiveVerbosity),
            RecordedBefore10 = Before10(method, uri, BuildUriBeforeAddress(op, effectiveVerbosity, dataSource, database))
        }.WithVariants(_options.Verbosity, _options.SetupVerbosity, _options.ActionVerbosity,
            v =>
            {
                OneOf<System.Net.Http.HttpMethod, string> vMethod = v == DapperTrackingVerbosity.Raw
                    ? DapperOperationClassifier.GetRawKeyword(CommandText) ?? "SQL"
                    : DapperOperationClassifier.GetDiagramLabel(op, v);
                var vContent = v == DapperTrackingVerbosity.Raw
                    ? BuildParameterizedContent()
                    : _options.LogSqlText ? CommandText : null;
                return new PhaseVariant(
                    vMethod, BuildUri(op, v), vContent, [], false);
            }));

        return (traceId, requestResponseId);
    }

    internal void LogResponse(Guid traceId, Guid requestResponseId, int? rowsAffected = null, Exception? exception = null,
        RecordedBefore? before12 = null)
    {
        try
        {
            ResponseLogged(traceId, requestResponseId, rowsAffected, exception, before12);
        }
        catch (Exception ex)
        {
            NotRecorded(ex);
        }
    }

    private void ResponseLogged(Guid traceId, Guid requestResponseId, int? rowsAffected, Exception? exception, RecordedBefore? before12)
    {
        var phase = PhaseConfiguration.PhaseOfAnswer(_open.Find(requestResponseId), _options.TrackDuringSetup, _options.TrackDuringAction);
        var effectiveVerbosity = PhaseConfiguration.GetEffectiveVerbosity(phase, _options.Verbosity, _options.SetupVerbosity, _options.ActionVerbosity);

        var op = DapperOperationClassifier.Classify(CommandText, CommandType);
        if (_options.ExcludedOperations.Contains(op.Operation)) return;

        var testInfo = IdentityOf(requestResponseId);
        if (testInfo is null) return;

        var label = DapperOperationClassifier.GetDiagramLabel(op, effectiveVerbosity);
        OneOf<System.Net.Http.HttpMethod, string> method = effectiveVerbosity == DapperTrackingVerbosity.Raw
            ? DapperOperationClassifier.GetRawKeyword(CommandText) ?? "SQL"
            : label;
        var uri = BuildUri(op, effectiveVerbosity);
        var responseContent = effectiveVerbosity == DapperTrackingVerbosity.Summarised && !_options.LogResponseContent
            ? null
            : exception is not null ? exception.Message : rowsAffected.HasValue ? $"{rowsAffected.Value.ToString(CultureInfo.InvariantCulture)} rows affected" : null;

        var answer = new RequestResponseLog(
            testInfo.Value.Name,
            testInfo.Value.Id,
            method,
            responseContent,
            uri,
            [],
            _options.ServiceName,
            _options.CallerName,
            RequestResponseType.Response,
            traceId,
            requestResponseId,
            false,
            (OneOf<HttpStatusCode, string>)(exception is not null ? "Error" : "OK"),
            DependencyCategory: DependencyCategories.SQL)
        {
            AttributionSource = testInfo.Value.Source,
            Phase = phase,
            Error = exception is null ? null : FailedSend.Describe(exception),
            RecordedBefore12 = before12
        };
        answer.AttachVariants(phase, _options.Verbosity, _options.SetupVerbosity, _options.ActionVerbosity,
            v =>
            {
                OneOf<System.Net.Http.HttpMethod, string> vMethod = v == DapperTrackingVerbosity.Raw
                    ? DapperOperationClassifier.GetRawKeyword(CommandText) ?? "SQL"
                    : DapperOperationClassifier.GetDiagramLabel(op, v);
                var vContent = v == DapperTrackingVerbosity.Summarised && !_options.LogResponseContent
                    ? null
                    : exception is not null ? exception.Message : rowsAffected.HasValue ? $"{rowsAffected.Value.ToString(CultureInfo.InvariantCulture)} rows affected" : null;
                return new PhaseVariant(
                    vMethod, BuildUri(op, v), vContent, [], false);
            });
        Answer(requestResponseId, answer);
    }

    private void LogResponseWithContent(Guid traceId, Guid requestResponseId, string? content) =>
        LogResponseWithContent(traceId, requestResponseId, _ => content);

    // A reader's rows, kept at the most detail any verbosity the call may be drawn at shows: each note is made at the
    // detail its own verbosity resolves to.
    private void LogRowsResponse(Guid traceId, Guid requestResponseId, Func<SqlResponseDetail, string> rowsAt) =>
        LogResponseWithContent(traceId, requestResponseId, verbosity => rowsAt(SqlResponseDetailResolver.Resolve(
            _options.ResponseDetail, verbosity == DapperTrackingVerbosity.Summarised)));

    private void LogResponseWithContent(Guid traceId, Guid requestResponseId, Func<DapperTrackingVerbosity, string?> contentAt)
    {
        try
        {
            ResponseLoggedWithContent(traceId, requestResponseId, contentAt);
        }
        catch (Exception ex)
        {
            NotRecorded(ex);
        }
    }

    private void ResponseLoggedWithContent(Guid traceId, Guid requestResponseId, Func<DapperTrackingVerbosity, string?> contentAt)
    {
        var phase = PhaseConfiguration.PhaseOfAnswer(_open.Find(requestResponseId), _options.TrackDuringSetup, _options.TrackDuringAction);
        var effectiveVerbosity = PhaseConfiguration.GetEffectiveVerbosity(phase, _options.Verbosity, _options.SetupVerbosity, _options.ActionVerbosity);

        var op = DapperOperationClassifier.Classify(CommandText, CommandType);
        if (_options.ExcludedOperations.Contains(op.Operation)) return;

        var testInfo = IdentityOf(requestResponseId);
        if (testInfo is null) return;

        var label = DapperOperationClassifier.GetDiagramLabel(op, effectiveVerbosity);
        OneOf<System.Net.Http.HttpMethod, string> method = effectiveVerbosity == DapperTrackingVerbosity.Raw
            ? DapperOperationClassifier.GetRawKeyword(CommandText) ?? "SQL"
            : label;
        var uri = BuildUri(op, effectiveVerbosity);
        var responseContent = effectiveVerbosity == DapperTrackingVerbosity.Summarised && !_options.LogResponseContent ? null : contentAt(effectiveVerbosity);

        var answer = new RequestResponseLog(
            testInfo.Value.Name,
            testInfo.Value.Id,
            method,
            responseContent,
            uri,
            [],
            _options.ServiceName,
            _options.CallerName,
            RequestResponseType.Response,
            traceId,
            requestResponseId,
            false,
            (OneOf<HttpStatusCode, string>)"OK",
            DependencyCategory: DependencyCategories.SQL)
        {
            AttributionSource = testInfo.Value.Source,
            Phase = phase
        };
        answer.AttachVariants(phase, _options.Verbosity, _options.SetupVerbosity, _options.ActionVerbosity,
            v =>
            {
                OneOf<System.Net.Http.HttpMethod, string> vMethod = v == DapperTrackingVerbosity.Raw
                    ? DapperOperationClassifier.GetRawKeyword(CommandText) ?? "SQL"
                    : DapperOperationClassifier.GetDiagramLabel(op, v);
                var vContent = v == DapperTrackingVerbosity.Summarised && !_options.LogResponseContent ? null : contentAt(v);
                return new PhaseVariant(
                    vMethod, BuildUri(op, v), vContent, [], false);
            });
        Answer(requestResponseId, answer);
    }

    // The caller's behavior goes with the reader: under SequentialAccess (Dapper's every query) a row is recorded as
    // the caller reads it, since reading it first made the caller's own read throw on SqlClient and Npgsql. Rows are
    // kept at the most detail any verbosity the call may be drawn at shows: a phase's variant was given the effective
    // verbosity's note, so a Detailed phase of a Summarised wrapper had only a count.
    private TrackingDbDataReader WrapReader(DbDataReader inner, Guid traceId, Guid requestResponseId, CommandBehavior behavior)
    {
        var detail = SqlResponseDetailResolver.ResolveKept(_options.ResponseDetail,
            _options.Verbosity, _options.SetupVerbosity, _options.ActionVerbosity, DapperTrackingVerbosity.Summarised);
        return new TrackingDbDataReader(
            inner, detail, _options.MaxResponseRows, _options.MaxValueDisplayLength, behavior,
            rowsAt => LogRowsResponse(traceId, requestResponseId, rowsAt),
            // A reader that fails partway was answered at Close, as a success with the rows read so far, before #232.
            ex => LogResponse(traceId, requestResponseId, exception: ex, before12: RecordedBefore.AnsweredWith("OK")));
    }

    // The test an answer belongs to: its request's, read once, when the request was logged (OpenCall); read now only for a call
    // this command did not open.
    private TestIdentity? IdentityOf(Guid requestResponseId) => _open.Find(requestResponseId) is { } call
        ? new TestIdentity(call.Request.TestName, call.Request.TestId, call.Request.AttributionSource ?? AttributionSource.None)
        : TestInfoResolver.ResolveFor(_connection, _httpContextAccessor, _options.CurrentTestInfoFetcher);

    // The answer ends the call its request opened; one the command did not open is logged as it is.
    private void Answer(Guid requestResponseId, RequestResponseLog response)
    {
        if (_open.Take(requestResponseId) is { } call)
            call.Answer(response);
        else
            RequestResponseLogger.Log(response);
    }

    private string? FormatScalar(object? result) =>
        _options.LogResponseContent ? SqlRowFormatter.ScalarText(result, _options.MaxValueDisplayLength) : null;

    // The wrapper runs inside the application's own call, so whatever recording a command fails on is caught: the
    // command goes on, and the run's diagnostics name what was not recorded.
    private void NotRecorded(Exception ex) => SqlCaptureFailure.Record(_connection.ComponentName, ex);

    /// <summary>
    /// The call as 5.16.1 recorded it, when that differs, for history's rules 6 and 7 (<see cref="RequestResponseLog.RecordedBefore8"/>):
    /// a batch opening with two SET statements was classified by neither, so it was <c>Other</c> with no table, and was
    /// not recorded where <c>Other</c> is excluded.
    /// </summary>
    private RecordedBefore? Before8(DapperTrackingVerbosity verbosity)
    {
        if (DapperOperationClassifier.ClassifiedBefore8(CommandText, CommandType) is not { } before)
            return null;
        if (_options.ExcludedOperations.Contains(before.Info.Operation))
            return RecordedBefore.NotRecorded;
        OneOf<System.Net.Http.HttpMethod, string> method = verbosity == DapperTrackingVerbosity.Raw
            ? before.RawKeyword ?? "SQL"
            : DapperOperationClassifier.GetDiagramLabel(before.Info, verbosity);
        return new RecordedBefore(method, BuildUriBeforeAddress(before.Info, verbosity, _connection.InnerConnection.DataSource, _connection.InnerConnection.Database));
    }

    /// <summary>
    /// The call as history's rules 6 to 9 recorded it, when that differs (<see cref="RequestResponseLog.RecordedBefore10"/>):
    /// an Oracle data source's call drawn against <c>localhost</c> and <c>unknown</c> (plans/CLIENT_FLOORS_PLAN.md F26).
    /// </summary>
    private static RecordedBefore? Before10(OneOf<System.Net.Http.HttpMethod, string> method, Uri uri, Uri before) =>
        before == uri ? null : new RecordedBefore(method, before);

    private Uri BuildUri(DapperOperationInfo op, DapperTrackingVerbosity verbosity) =>
        BuildUri(op, verbosity, _connection.InnerConnection.DataSource, _connection.InnerConnection.Database);

    private static Uri BuildUri(DapperOperationInfo op, DapperTrackingVerbosity verbosity, string? dataSource, string? database)
    {
        // An Oracle data source names the server and the service, and ODP.NET no database (plans/CLIENT_FLOORS_PLAN.md F26).
        var (host, named) = SqlEndpoint.Address(dataSource, database);
        return UriOf(op, verbosity, dataSource, named, host);
    }

    /// <summary>
    /// The address as it was written before F26: the data source read as a host alone and the database as the connection
    /// reports it. What history's earlier rules recorded, so their bridges are made from it.
    /// </summary>
    private static Uri BuildUriBeforeAddress(DapperOperationInfo op, DapperTrackingVerbosity verbosity, string? dataSource, string? database) =>
        UriOf(op, verbosity, dataSource, database, SqlEndpoint.Host(string.IsNullOrEmpty(dataSource) ? "localhost" : dataSource));

    private static Uri UriOf(DapperOperationInfo op, DapperTrackingVerbosity verbosity, string? dataSource, string? database, string host)
    {
        if (string.IsNullOrEmpty(database)) database = "unknown";
        if (string.IsNullOrEmpty(dataSource)) dataSource = "localhost";

        // Raw puts the data source where the host goes, which "(localdb)\MSSQLLocalDB", "host,1433" or a host list is
        // not: SqlEndpoint makes it one. The other forms put it in the path, as written, and fall back the same way.
        return verbosity switch
        {
            DapperTrackingVerbosity.Raw => SqlEndpoint.Build($"sql://{host}/{SqlEndpoint.Segment(database)}"),
            DapperTrackingVerbosity.Summarised => op.TableName is not null
                ? PathAddress($"sql:///{database}/{op.TableName}", $"sql:///{SqlEndpoint.Segment(database)}/{op.TableName}")
                : PathAddress($"sql:///{database}", $"sql:///{SqlEndpoint.Segment(database)}"),
            _ => op.TableName is not null
                ? PathAddress($"sql:///{dataSource}/{database}/{op.TableName}",
                    $"sql:///{host}/{SqlEndpoint.Segment(database)}/{op.TableName}")
                : PathAddress($"sql:///{dataSource}/{database}",
                    $"sql:///{host}/{SqlEndpoint.Segment(database)}")
        };
    }

    private static Uri PathAddress(string asWritten, string escaped) =>
        Uri.TryCreate(asWritten, UriKind.Absolute, out var uri) ? uri : SqlEndpoint.Build(escaped);

    private string? BuildParameterizedContent()
    {
        if (!_options.LogParameters || _inner.Parameters.Count == 0)
            return CommandText;

        return SqlRowFormatter.WithParameters(CommandText,
            string.Join(", ", _inner.Parameters.Cast<DbParameter>().Select(p => SqlRowFormatter.Parameter(p.ParameterName, p.Value))));
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _inner.Dispose();
        base.Dispose(disposing);
    }

    public override async ValueTask DisposeAsync()
    {
        await _inner.DisposeAsync();
        await base.DisposeAsync();
    }
}
