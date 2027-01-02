using System.Data;
using Kronikol.Tests.Dapper.Fakes;
using Kronikol.Tests.Tracking;
using Kronikol.Tracking;
using Kronikol.Tests.History;

namespace Kronikol.Tests.Dapper;

public class TrackingDbCommandTests : IDisposable
{
    private readonly string _testId = Guid.NewGuid().ToString();
    private readonly FakeDbConnection _fakeConnection = new();
    private readonly DapperTrackingOptions _options;
    private readonly TrackingDbConnection _trackingConnection;

    private RequestResponseLog[] GetLogsForTest()
        => RequestResponseLogger.RequestAndResponseLogs.Where(l => l.TestId == _testId).ToArray();

    public TrackingDbCommandTests()
    {
        TrackingComponentRegistry.Clear();

        _options = new DapperTrackingOptions
        {
            CurrentTestInfoFetcher = () => ("TestMethod", _testId),
            ServiceName = "TestDB",
            CallerName = "TestCaller"
        };

        _trackingConnection = new TrackingDbConnection(_fakeConnection, _options);
    }

    public void Dispose()
    {
        _trackingConnection.Dispose();
        TrackingComponentRegistry.Clear();
    }

    // A command built directly, not through its connection, reads the request through the options' accessor too.
    [Fact]
    public void Every_change_to_a_recorded_call_line_moves_the_version()
    {
        // The history guard (plans/CALL_OPERATION_AND_ORIGIN_PLAN.md 4.8): what this tracker records for one fixed call, as the
        // call line history fingerprints, pinned under the rule it was pinned with (HistoryGuard).
        _options.Verbosity = DapperTrackingVerbosity.Detailed;
        using var cmd = CreateCommand("SELECT * FROM Users WHERE Id = 1");
        cmd.ExecuteReader();

        HistoryGuard.Pin(GetLogsForTest(), 14,
            "TestCaller>TestDB SELECT FROM Users /localhost/TestDb/Users SELECT * FROM Users WHERE Id = {n} -");
    }

    [Fact]
    public void A_command_built_directly_reads_HttpContextAccessor_from_options()
    {
        var headerTestId = Guid.NewGuid().ToString();
        var options = new DapperTrackingOptions
        {
            CurrentTestInfoFetcher = () => ("TestMethod", _testId),
            ServiceName = "TestDB",
            CallerName = "TestCaller",
            HttpContextAccessor = RequestHeaderAccessor.For("Header Test", headerTestId),
        };
        using var cmd = new TrackingDbCommand(new FakeDbCommand(), _trackingConnection, options);
        cmd.CommandText = "UPDATE breakfasts SET name = 'x'";

        cmd.ExecuteNonQuery();

        Assert.Contains(RequestResponseLogger.RequestAndResponseLogs,
            l => l.TestId == headerTestId && l.AttributionSource == AttributionSource.RequestHeader);
        Assert.Empty(GetLogsForTest());
    }

    private TrackingDbCommand CreateCommand(string sql, CommandType type = CommandType.Text)
    {
        var cmd = (TrackingDbCommand)_trackingConnection.CreateCommand();
        cmd.CommandText = sql;
        cmd.CommandType = type;
        return cmd;
    }

    public static TheoryData<string> ExecutePaths => new()
    {
        "ExecuteNonQuery", "ExecuteNonQueryAsync", "ExecuteScalar", "ExecuteScalarAsync", "ExecuteReader", "ExecuteReaderAsync"
    };

    private static async Task Execute(System.Data.Common.DbCommand cmd, string path)
    {
        switch (path)
        {
            case "ExecuteNonQuery": cmd.ExecuteNonQuery(); break;
            case "ExecuteNonQueryAsync": await cmd.ExecuteNonQueryAsync(); break;
            case "ExecuteScalar": cmd.ExecuteScalar(); break;
            case "ExecuteScalarAsync": await cmd.ExecuteScalarAsync(); break;
            case "ExecuteReader": cmd.ExecuteReader().Dispose(); break;
            case "ExecuteReaderAsync": await (await cmd.ExecuteReaderAsync()).DisposeAsync(); break;
            default: throw new ArgumentOutOfRangeException(nameof(path), path, null);
        }
    }

    [Theory]
    [MemberData(nameof(ExecutePaths))]
    [Trait(FailedCallContract.Trait, FailedCallContract.Value)]
    public async Task A_statement_that_fails_records_an_Error_response_with_its_message_and_rethrows_the_same_exception(string path)
    {
        using var cmd = CreateCommand("SELECT * FROM no_such_table_126");
        var rejected = new InvalidOperationException("Invalid object name 'no_such_table_126'.");
        _fakeConnection.LastCreatedCommand!.ThrowOnExecute = rejected;

        var thrown = await Record.ExceptionAsync(() => Execute(cmd, path));

        Assert.Same(rejected, thrown);
        var logs = GetLogsForTest();
        Assert.Equal(2, logs.Length);
        Assert.Equal(RequestResponseType.Request, logs[0].Type);
        Assert.Equal(RequestResponseType.Response, logs[1].Type);
        Assert.Equal(logs[0].RequestResponseId, logs[1].RequestResponseId);
        Assert.Equal("Error", logs[1].StatusCode?.Value?.ToString());
        Assert.Equal(rejected.Message, logs[1].Content);
        FailedCallContract.AssertAnswered(logs, rejected, "Error");
    }

    // ─── Response detail follows verbosity ──────────────────────
    // Unset ResponseDetail follows the effective verbosity: actual row data at Raw/Detailed,
    // a count+columns summary at Summarised. An explicit setting always wins.

    private string? RunSelectAndGetResponseContent() => RunSelectAndGetResponse().Content;

    private RequestResponseLog RunSelectAndGetResponse(Action? whileReading = null)
    {
        var fakeCmd = new FakeDbCommand { ReaderResult = new FakeRowDbDataReader() };
        using var cmd = new TrackingDbCommand(fakeCmd, _trackingConnection, _options);
        cmd.CommandText = "SELECT id, name FROM breakfasts";
        using (var reader = cmd.ExecuteReader())
        {
            whileReading?.Invoke();
            while (reader.Read()) { }
        }
        return GetLogsForTest().Last(l => l.Type == RequestResponseType.Response);
    }

    [Fact]
    public void Select_at_default_detailed_verbosity_logs_actual_rows()
    {
        var content = RunSelectAndGetResponseContent();

        Assert.NotNull(content);
        Assert.Contains("\"name\":\"Pancakes\"", content);
        Assert.Contains("\"name\":\"Waffles\"", content);
    }

    [Fact]
    public void Select_at_summarised_verbosity_logs_count_and_columns()
    {
        _options.Verbosity = DapperTrackingVerbosity.Summarised;
        Assert.Equal("2 rows [id, name]", RunSelectAndGetResponseContent());
    }

    [Fact]
    public void Explicit_ResponseDetail_wins_over_verbosity()
    {
        _options.ResponseDetail = Kronikol.Sql.SqlResponseDetail.RowCountAndColumns;
        Assert.Equal("2 rows [id, name]", RunSelectAndGetResponseContent());
    }

    // A phase's own verbosity decides its note's detail, though the query ran before its phase was known: a Detailed
    // phase of a Summarised handler lists the rows, and a Summarised phase of a Detailed one counts them.
    [Fact]
    public void A_detailed_phase_of_a_summarised_handler_lists_the_rows()
    {
        TestPhaseContext.Reset();
        _options.Verbosity = DapperTrackingVerbosity.Summarised;
        _options.ActionVerbosity = DapperTrackingVerbosity.Detailed;

        var response = RunSelectAndGetResponse();

        Assert.Equal("2 rows [id, name]", response.Content);
        Assert.Equal("2 rows [id, name]", response.SetupVariant!.Content);
        Assert.Contains("\"name\":\"Pancakes\"", response.ActionVariant!.Content);
    }

    [Fact]
    public void A_summarised_phase_of_a_detailed_handler_counts_the_rows()
    {
        TestPhaseContext.Reset();
        _options.SetupVerbosity = DapperTrackingVerbosity.Summarised;

        var response = RunSelectAndGetResponse();

        Assert.Contains("\"name\":\"Pancakes\"", response.Content);
        Assert.Equal("2 rows [id, name]", response.SetupVariant!.Content);
        Assert.Contains("\"name\":\"Pancakes\"", response.ActionVariant!.Content);
    }

    // A suite leaves a phase out to keep what its calls carry out of its report. A reader closed in one is its request's answer still, and as full as
    // the phase it was opened in has its notes: it listed its rows there.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_reader_opened_in_a_summarised_phase_lists_its_rows_where_the_one_it_is_closed_in_is_tracked(bool tracked)
    {
        _options.SetupVerbosity = DapperTrackingVerbosity.Summarised;
        _options.TrackDuringAction = tracked;
        try
        {
            TestPhaseContext.Current = TestPhase.Setup;
            var content = RunSelectAndGetResponse(whileReading: () => TestPhaseContext.Current = TestPhase.Action).Content;

            if (tracked)
                Assert.Contains("\"name\":\"Pancakes\"", content);
            else
                Assert.Equal("2 rows [id, name]", content);
        }
        finally
        {
            TestPhaseContext.Reset();
        }
    }

    // ─── Logging ────────────────────────────────────────────────

    [Fact]
    public void ExecuteReader_logs_request_and_response()
    {
        using var cmd = CreateCommand("SELECT * FROM Users");
        using var reader = cmd.ExecuteReader();
        reader.Close();

        var logs = GetLogsForTest();
        Assert.Equal(2, logs.Length);
        Assert.Equal(RequestResponseType.Request, logs[0].Type);
        Assert.Equal(RequestResponseType.Response, logs[1].Type);
    }

    [Fact]
    public async Task ExecuteReaderAsync_logs_request_and_response()
    {
        using var cmd = CreateCommand("SELECT * FROM Users");
        await using var reader = await cmd.ExecuteReaderAsync(TestContext.Current.CancellationToken);
        reader.Close();

        var logs = GetLogsForTest();
        Assert.Equal(2, logs.Length);
    }

    [Fact]
    public void A_batch_opening_with_two_set_statements_names_its_statement_and_keeps_its_old_record()
    {
        // #192 R1: the classifier strips every SET statement a batch opens with; 5.16.1 stripped the first alone and read
        // the batch as Other with no table. History's rules 6 and 7 read the old record (RequestResponseLog.RecordedBefore8).
        using var cmd = CreateCommand("SET IMPLICIT_TRANSACTIONS OFF;\r\nSET NOCOUNT ON;\r\nINSERT INTO Users (Name) VALUES (@p0);");
        cmd.ExecuteNonQuery();

        var request = GetLogsForTest().First(l => l.Type == RequestResponseType.Request);
        Assert.Contains("Users", request.Uri.ToString(), StringComparison.Ordinal);
        var before = Assert.IsType<RecordedBefore>(request.RecordedBefore8);
        Assert.False(before.Absent);
        Assert.DoesNotContain("Users", before.Uri.ToString(), StringComparison.Ordinal);

        using var select = CreateCommand("SET NOCOUNT ON;\r\nSELECT * FROM Users");
        select.ExecuteNonQuery();
        Assert.Null(GetLogsForTest().Last(l => l.Type == RequestResponseType.Request).RecordedBefore8);
    }

    [Fact]
    public void ExecuteNonQuery_logs_insert()
    {
        using var cmd = CreateCommand("INSERT INTO Users (Name) VALUES ('test')");
        cmd.ExecuteNonQuery();

        var logs = GetLogsForTest();
        Assert.Equal(2, logs.Length);

        var request = logs[0];
        Assert.Equal("TestMethod", request.TestName);
        Assert.Equal(_testId, request.TestId);
        Assert.Equal("TestDB", request.ServiceName);
        Assert.Equal("TestCaller", request.CallerName);
    }

    [Fact]
    public async Task ExecuteNonQueryAsync_logs_correctly()
    {
        using var cmd = CreateCommand("UPDATE Users SET Name = 'test'");
        await cmd.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);

        var logs = GetLogsForTest();
        Assert.Equal(2, logs.Length);
    }

    [Fact]
    public void ExecuteScalar_logs_query()
    {
        using var cmd = CreateCommand("SELECT COUNT(*) FROM Users");
        cmd.ExecuteScalar();

        var logs = GetLogsForTest();
        Assert.Equal(2, logs.Length);
    }

    [Fact]
    public async Task ExecuteScalarAsync_logs_correctly()
    {
        using var cmd = CreateCommand("SELECT COUNT(*) FROM Users");
        await cmd.ExecuteScalarAsync(TestContext.Current.CancellationToken);

        var logs = GetLogsForTest();
        Assert.Equal(2, logs.Length);
    }

    [Fact]
    public void Request_and_response_share_trace_and_request_response_ids()
    {
        using var cmd = CreateCommand("SELECT * FROM Users");
        using var reader = cmd.ExecuteReader();
        reader.Close();

        var logs = GetLogsForTest();
        Assert.Equal(logs[0].TraceId, logs[1].TraceId);
        Assert.Equal(logs[0].RequestResponseId, logs[1].RequestResponseId);
    }

    [Fact]
    public void Response_includes_rows_affected_for_non_query()
    {
        var fakeCmd = new FakeDbCommand { NonQueryResult = 5 };
        using var cmd = new TrackingDbCommand(fakeCmd, _trackingConnection, _options);
        cmd.CommandText = "DELETE FROM Users WHERE Active = 0";
        cmd.ExecuteNonQuery();

        var logs = GetLogsForTest();
        var response = logs[1];
        Assert.Equal("5 rows affected", response.Content);
    }

    // ─── No test info → no logging ──────────────────────────────

    [Fact]
    public void No_test_info_produces_no_logs()
    {
        _options.CurrentTestInfoFetcher = () => null;
        using var cmd = CreateCommand("SELECT * FROM Users");
        cmd.ExecuteReader();

        Assert.Empty(GetLogsForTest());
    }

    [Fact]
    public void Null_test_info_fetcher_produces_no_logs()
    {
        _options.CurrentTestInfoFetcher = null;
        using var cmd = CreateCommand("SELECT * FROM Users");
        cmd.ExecuteReader();

        Assert.Empty(GetLogsForTest());
    }

    // ─── Excluded operations ────────────────────────────────────

    [Fact]
    public void Excluded_operation_produces_no_logs()
    {
        _options.ExcludedOperations = [DapperOperation.Query];
        using var cmd = CreateCommand("SELECT * FROM Users");
        cmd.ExecuteReader();

        Assert.Empty(GetLogsForTest());
    }

    // ─── Parameters ─────────────────────────────────────────────

    [Fact]
    public void LogParameters_true_includes_parameters_in_content()
    {
        _options.LogParameters = true;
        _options.Verbosity = DapperTrackingVerbosity.Raw;
        using var cmd = CreateCommand("SELECT * FROM Users WHERE Id = @Id");
        var param = cmd.CreateParameter();
        param.ParameterName = "@Id";
        param.Value = 42;
        cmd.Parameters.Add(param);

        cmd.ExecuteReader();

        var request = GetLogsForTest()[0];
        Assert.Contains("@Id=42", request.Content);
        Assert.Contains("-- Parameters:", request.Content);
    }

    [Fact]
    public void LogParameters_false_excludes_parameters_from_content()
    {
        _options.LogParameters = false;
        _options.Verbosity = DapperTrackingVerbosity.Raw;
        using var cmd = CreateCommand("SELECT * FROM Users WHERE Id = @Id");
        var param = cmd.CreateParameter();
        param.ParameterName = "@Id";
        param.Value = 42;
        cmd.Parameters.Add(param);

        cmd.ExecuteReader();

        var request = GetLogsForTest()[0];
        Assert.DoesNotContain("-- Parameters:", request.Content);
    }

    // ─── Verbosity levels ───────────────────────────────────────

    [Fact]
    public void Raw_verbosity_uses_keyword_as_method()
    {
        _options.Verbosity = DapperTrackingVerbosity.Raw;
        using var cmd = CreateCommand("SELECT * FROM Users WHERE Id = 1");
        cmd.ExecuteReader();

        var request = GetLogsForTest()[0];
        Assert.Equal("SELECT", request.Method.Value?.ToString());
    }

    [Fact]
    public void Detailed_verbosity_includes_table_in_method()
    {
        _options.Verbosity = DapperTrackingVerbosity.Detailed;
        using var cmd = CreateCommand("SELECT * FROM Users WHERE Id = 1");
        cmd.ExecuteReader();

        var request = GetLogsForTest()[0];
        Assert.Equal("SELECT FROM Users", request.Method.Value?.ToString());
    }

    [Fact]
    public void Summarised_verbosity_uses_keyword_only()
    {
        _options.Verbosity = DapperTrackingVerbosity.Summarised;
        using var cmd = CreateCommand("SELECT * FROM Users WHERE Id = 1");
        cmd.ExecuteReader();

        var request = GetLogsForTest()[0];
        Assert.Equal("SELECT", request.Method.Value?.ToString());
    }

    [Fact]
    public void Summarised_verbosity_has_null_content()
    {
        _options.Verbosity = DapperTrackingVerbosity.Summarised;
        _options.LogResponseContent = false;
        using var cmd = CreateCommand("SELECT * FROM Users WHERE Id = 1");
        using var reader = cmd.ExecuteReader();
        reader.Close();

        var response = GetLogsForTest()[1];
        Assert.Null(response.Content);
    }

    // ─── URI construction ───────────────────────────────────────

    [Fact]
    public void Detailed_uri_includes_datasource_database_and_table()
    {
        _options.Verbosity = DapperTrackingVerbosity.Detailed;
        using var cmd = CreateCommand("SELECT * FROM Users");
        cmd.ExecuteReader();

        var request = GetLogsForTest()[0];
        Assert.Contains("localhost", request.Uri.ToString());
        Assert.Contains("TestDb", request.Uri.ToString());
        Assert.Contains("Users", request.Uri.ToString());
    }

    [Fact]
    public void Summarised_uri_includes_database_and_table()
    {
        _options.Verbosity = DapperTrackingVerbosity.Summarised;
        using var cmd = CreateCommand("SELECT * FROM Users");
        cmd.ExecuteReader();

        var request = GetLogsForTest()[0];
        Assert.Contains("TestDb", request.Uri.ToString());
        Assert.Contains("Users", request.Uri.ToString());
    }

    [Fact]
    public void Raw_uri_includes_datasource_and_database()
    {
        _options.Verbosity = DapperTrackingVerbosity.Raw;
        using var cmd = CreateCommand("SELECT * FROM Users");
        cmd.ExecuteReader();

        var request = GetLogsForTest()[0];
        Assert.Contains("localhost", request.Uri.ToString());
        Assert.Contains("TestDb", request.Uri.ToString());
    }

    // ─── Delegation ─────────────────────────────────────────────

    [Fact]
    public void CommandText_delegates_to_inner()
    {
        using var cmd = CreateCommand("SELECT 1");
        Assert.Equal("SELECT 1", cmd.CommandText);
        cmd.CommandText = "SELECT 2";
        Assert.Equal("SELECT 2", cmd.CommandText);
    }

    [Fact]
    public void CommandType_delegates_to_inner()
    {
        using var cmd = CreateCommand("sp_Test", CommandType.StoredProcedure);
        Assert.Equal(CommandType.StoredProcedure, cmd.CommandType);
    }

    [Fact]
    public void CreateParameter_delegates_to_inner()
    {
        using var cmd = CreateCommand("SELECT 1");
        var param = cmd.CreateParameter();
        Assert.NotNull(param);
    }

    [Fact]
    public void Dispose_disposes_inner()
    {
        var innerCmd = new FakeDbCommand();
        var cmd = new TrackingDbCommand(innerCmd, _trackingConnection, _options);
        cmd.Dispose();
        Assert.True(innerCmd.WasDisposed);
    }

    // ─── LogSqlText option ──────────────────────────────────────

    [Fact]
    public void LogSqlText_false_does_not_include_sql_at_detailed()
    {
        _options.Verbosity = DapperTrackingVerbosity.Detailed;
        _options.LogSqlText = false;
        using var cmd = CreateCommand("SELECT * FROM Users WHERE Secret = 'password'");
        cmd.ExecuteReader();

        var request = GetLogsForTest()[0];
        Assert.Null(request.Content);
    }

    [Fact]
    public void LogSqlText_true_includes_sql_at_detailed()
    {
        _options.Verbosity = DapperTrackingVerbosity.Detailed;
        _options.LogSqlText = true;
        using var cmd = CreateCommand("SELECT * FROM Users");
        cmd.ExecuteReader();

        var request = GetLogsForTest()[0];
        Assert.Equal("SELECT * FROM Users", request.Content);
    }

    // ─── Invocation count still increments even when test info is null ────

    [Fact]
    public void InvocationCount_increments_even_without_test_info()
    {
        _options.CurrentTestInfoFetcher = null;
        using var cmd = CreateCommand("SELECT 1");
        cmd.ExecuteScalar();
        Assert.Equal(1, _trackingConnection.InvocationCount);
    }

    // ─── Method field (component diagram arrow label) ──────

    [Fact]
    public void LogRequest_Raw_Method_uses_keyword_not_full_sql()
    {
        _options.Verbosity = DapperTrackingVerbosity.Raw;
        using var cmd = CreateCommand("SELECT CustomerId, CustomerName, PreferredMilkType FROM CustomerPreferences WHERE CustomerId = @id");
        cmd.ExecuteReader();

        var log = GetLogsForTest().First();
        Assert.Equal("SELECT", log.Method.Value?.ToString());
    }

    [Fact]
    public void LogRequest_Raw_Method_uses_keyword_for_insert()
    {
        _options.Verbosity = DapperTrackingVerbosity.Raw;
        using var cmd = CreateCommand("INSERT INTO Users (Id, Name) VALUES (@id, @name)");
        cmd.ExecuteNonQuery();

        var log = GetLogsForTest().First();
        Assert.Equal("INSERT", log.Method.Value?.ToString());
    }

    [Fact]
    public void LogRequest_Detailed_Method_includes_table()
    {
        _options.Verbosity = DapperTrackingVerbosity.Detailed;
        using var cmd = CreateCommand("SELECT * FROM Users WHERE Id = @id");
        cmd.ExecuteReader();

        var log = GetLogsForTest().First();
        Assert.Equal("SELECT FROM Users", log.Method.Value?.ToString());
    }

    [Fact]
    public void LogRequest_Raw_Variant_method_uses_keyword()
    {
        _options.Verbosity = DapperTrackingVerbosity.Detailed;
        _options.SetupVerbosity = DapperTrackingVerbosity.Raw;
        using var cmd = CreateCommand("SELECT FeedbackId, CustomerName, OrderId FROM Feedback WHERE OrderId = @orderId ORDER BY CreatedAt");
        cmd.ExecuteReader();

        var log = GetLogsForTest().First();
        Assert.Equal("SELECT", log.SetupVariant!.Method.Value?.ToString());
    }

    // ─── Summarised + LogResponseContent ─────────────────────

    [Fact]
    public void Summarised_IncludesResponseContent_WhenLogResponseContentTrue()
    {
        _options.Verbosity = DapperTrackingVerbosity.Summarised;
        _options.LogResponseContent = true;
        var fakeCmd = new FakeDbCommand { NonQueryResult = 7 };
        using var cmd = new TrackingDbCommand(fakeCmd, _trackingConnection, _options);
        cmd.CommandText = "DELETE FROM Users WHERE Active = 0";
        cmd.ExecuteNonQuery();

        var response = GetLogsForTest()[1];
        Assert.NotNull(response.Content);
        Assert.Equal("7 rows affected", response.Content);
    }

    [Fact]
    public void Summarised_OmitsResponseContent_WhenLogResponseContentFalse()
    {
        _options.Verbosity = DapperTrackingVerbosity.Summarised;
        _options.LogResponseContent = false;
        var fakeCmd = new FakeDbCommand { NonQueryResult = 7 };
        using var cmd = new TrackingDbCommand(fakeCmd, _trackingConnection, _options);
        cmd.CommandText = "DELETE FROM Users WHERE Active = 0";
        cmd.ExecuteNonQuery();

        var response = GetLogsForTest()[1];
        Assert.Null(response.Content);
    }

    [Fact]
    public void Summarised_IncludesScalarResponseContent_WhenLogResponseContentTrue()
    {
        _options.Verbosity = DapperTrackingVerbosity.Summarised;
        _options.LogResponseContent = true;
        using var cmd = CreateCommand("SELECT COUNT(*) FROM Users");
        cmd.ExecuteScalar();

        var response = GetLogsForTest()[1];
        Assert.NotNull(response.Content);
        Assert.Equal("42", response.Content);
    }

    [Fact]
    public void Summarised_ResponseVariant_includes_content_when_LogResponseContent_true()
    {
        _options.Verbosity = DapperTrackingVerbosity.Detailed;
        _options.SetupVerbosity = DapperTrackingVerbosity.Summarised;
        _options.LogResponseContent = true;
        var fakeCmd = new FakeDbCommand { NonQueryResult = 3 };
        using var cmd = new TrackingDbCommand(fakeCmd, _trackingConnection, _options);
        cmd.CommandText = "UPDATE Users SET Active = 1";
        cmd.ExecuteNonQuery();

        var response = GetLogsForTest()[1];
        Assert.NotNull(response.SetupVariant);
        Assert.NotNull(response.SetupVariant!.Content);
        Assert.Equal("3 rows affected", response.SetupVariant!.Content);
    }

    [Fact]
    public void Summarised_still_omits_request_content_when_LogResponseContent_true()
    {
        _options.Verbosity = DapperTrackingVerbosity.Summarised;
        _options.LogResponseContent = true;
        _options.LogSqlText = false;
        using var cmd = CreateCommand("SELECT * FROM Users WHERE Id = 1");
        cmd.ExecuteReader();

        var request = GetLogsForTest()[0];
        Assert.Null(request.Content);
    }
}
