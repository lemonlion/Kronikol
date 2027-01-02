using Microsoft.Data.Sqlite;
using Kronikol.Extensions.Sqlite;
using Kronikol.PlantUml;
using Kronikol.Sql;
using Kronikol.Tracking;
using Xunit;
using Kronikol.Tests.History;

namespace Kronikol.Tests.Sqlite;

/// <summary>
/// Response payload capture through a real in-memory SQLite database: SELECT detail follows the
/// effective verbosity (actual rows at Raw/Detailed, count+columns at Summarised) unless
/// ResponseDetail is set explicitly; scalars log their value. Before 3.0.74 this wrapper logged
/// empty responses for readers and scalars.
/// </summary>
public class TrackingSqliteResponseCaptureTests : IDisposable
{
    private readonly string _testId = Guid.NewGuid().ToString();
    private readonly SqliteTrackingOptions _options;
    private readonly SqliteConnection _inner;
    private readonly TrackingSqliteConnection _tracking;

    public TrackingSqliteResponseCaptureTests()
    {
        TrackingComponentRegistry.Clear();
        _options = new SqliteTrackingOptions { CurrentTestInfoFetcher = () => ("TestMethod", _testId) };
        _inner = new SqliteConnection("Data Source=:memory:");
        _tracking = new TrackingSqliteConnection(_inner, _options);
        _tracking.Open();

        // Seed through the inner connection so only the facts' own commands are logged.
        using var setup = _inner.CreateCommand();
        setup.CommandText = "CREATE TABLE breakfasts (id INTEGER, name TEXT); INSERT INTO breakfasts VALUES (1, 'Pancakes'), (2, 'Waffles')";
        setup.ExecuteNonQuery();
    }

    public void Dispose()
    {
        _tracking.Dispose();
        TrackingComponentRegistry.Clear();
    }

    private RequestResponseLog[] GetLogsForTest()
        => RequestResponseLogger.RequestAndResponseLogs.Where(l => l.TestId == _testId).ToArray();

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

    [Fact]
    public void Every_change_to_a_recorded_call_line_moves_the_version()
    {
        // The history guard (plans/CALL_OPERATION_AND_ORIGIN_PLAN.md 4.8): what this tracker records for one fixed call, as the
        // call line history fingerprints, pinned under the rule it was pinned with (HistoryGuard).
        using (var cmd = _tracking.CreateCommand())
        {
            cmd.CommandText = "SELECT COUNT(*) FROM breakfasts";
            cmd.ExecuteScalar();
        }

        HistoryGuard.Pin(GetLogsForTest(), 14,
            "Caller>SQLite SELECT FROM breakfasts /main/breakfasts SELECT COUNT(*) FROM breakfasts OK");
    }

    [Theory]
    [MemberData(nameof(ExecutePaths))]
    public async Task A_statement_that_fails_records_an_Error_response_with_its_message_and_rethrows_the_same_exception(string path)
    {
        using var cmd = _tracking.CreateCommand();
        cmd.CommandText = "SELECT * FROM no_such_table_126";

        var thrown = await Record.ExceptionAsync(() => Execute(cmd, path));

        Assert.IsType<SqliteException>(thrown);
        var logs = GetLogsForTest();
        Assert.Equal(2, logs.Length);
        Assert.Equal(RequestResponseType.Request, logs[0].Type);
        Assert.Equal(RequestResponseType.Response, logs[1].Type);
        Assert.Equal(logs[0].RequestResponseId, logs[1].RequestResponseId);
        Assert.Equal("Error", logs[1].StatusCode?.Value?.ToString());
        Assert.Equal(thrown.Message, logs[1].Content);
    }

    [Theory]
    [InlineData("Commit")]
    [InlineData("Rollback")]
    public void A_commit_or_rollback_that_fails_records_an_Error_response_with_its_message_and_rethrows_the_same_exception(string operation)
    {
        var rejected = new InvalidOperationException("the transaction was aborted by the server");
        using var tx = new TrackingSqliteTransaction(new RejectingFakeDbTransaction(rejected), _tracking);

        var thrown = Record.Exception(() =>
        {
            if (operation == "Commit") tx.Commit();
            else tx.Rollback();
        });

        Assert.Same(rejected, thrown);
        var logs = GetLogsForTest();
        // BEGIN TRANSACTION and its response, then the statement that failed and its response.
        Assert.Equal(4, logs.Length);
        Assert.Equal(RequestResponseType.Request, logs[2].Type);
        Assert.Equal(RequestResponseType.Response, logs[3].Type);
        Assert.Equal(logs[2].RequestResponseId, logs[3].RequestResponseId);
        Assert.Equal("Error", logs[3].StatusCode?.Value?.ToString());
        Assert.Equal(rejected.Message, logs[3].Content);
    }

    private string? RunSelectAndGetResponseContent() => RunSelectAndGetResponse().Content;

    private RequestResponseLog RunSelectAndGetResponse()
    {
        using (var cmd = _tracking.CreateCommand())
        {
            cmd.CommandText = "SELECT id, name FROM breakfasts ORDER BY id";
            using var reader = cmd.ExecuteReader();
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
        _options.Verbosity = SqlTrackingVerbosityLevel.Summarised;
        Assert.Equal("2 rows [id, name]", RunSelectAndGetResponseContent());
    }

    [Fact]
    public void Explicit_ResponseDetail_wins_over_verbosity()
    {
        _options.ResponseDetail = SqlResponseDetail.RowCountAndColumns;
        Assert.Equal("2 rows [id, name]", RunSelectAndGetResponseContent());
    }

    // A phase's own verbosity decides its note's detail, though the query ran before its phase was known: a Detailed
    // phase of a Summarised handler lists the rows, and a Summarised phase of a Detailed one counts them.
    [Fact]
    public void A_detailed_phase_of_a_summarised_handler_lists_the_rows()
    {
        TestPhaseContext.Reset();
        _options.Verbosity = SqlTrackingVerbosityLevel.Summarised;
        _options.ActionVerbosity = SqlTrackingVerbosityLevel.Detailed;

        var response = RunSelectAndGetResponse();

        Assert.Equal("2 rows [id, name]", response.Content);
        Assert.Equal("2 rows [id, name]", response.SetupVariant!.Content);
        Assert.Contains("\"name\":\"Pancakes\"", response.ActionVariant!.Content);
    }

    [Fact]
    public void A_summarised_phase_of_a_detailed_handler_counts_the_rows()
    {
        TestPhaseContext.Reset();
        _options.SetupVerbosity = SqlTrackingVerbosityLevel.Summarised;

        var response = RunSelectAndGetResponse();

        Assert.Contains("\"name\":\"Pancakes\"", response.Content);
        Assert.Equal("2 rows [id, name]", response.SetupVariant!.Content);
        Assert.Contains("\"name\":\"Pancakes\"", response.ActionVariant!.Content);
    }

    // #196's review: a PRAGMA is classed Other, which Summarised leaves out. Its answer said nothing of that, so it was drawn alone, in a Setup partition of its
    // own. The tracker this is about is the one SqlClient, Npgsql, MySqlConnector, Oracle, ClickHouse and this package share.
    [Theory]
    [MemberData(nameof(ExecutePaths))]
    public async Task A_statement_left_out_in_setup_draws_no_answer_either(string path)
    {
        TestPhaseContext.Reset();
        _options.SetupVerbosity = SqlTrackingVerbosityLevel.Summarised;
        using (var pragma = _tracking.CreateCommand())
        {
            pragma.CommandText = "PRAGMA foreign_keys = OFF";
            await Execute(pragma, path);
        }

        DefaultTrackingDiagramOverride.StartAction(_testId);
        using (var act = _tracking.CreateCommand())
        {
            act.CommandText = "SELECT COUNT(*) FROM breakfasts";
            act.ExecuteScalar();
        }

        Assert.True(GetLogsForTest().First(l => l.Type == RequestResponseType.Request).SetupVariant!.Skip);
        var source = PlantUmlCreator.GetPlantUmlImageTagsPerTestId(GetLogsForTest(), separateSetup: true).Single().PlantUmls.Single().PlainText;
        Assert.DoesNotMatch(@"(?m)^partition\b.*\bSetup\s*$", source);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(source, @"(?m)^\w+ -(?:\[[^\]]*\])?-> \w+:"));
    }

    [Fact]
    public void Scalar_logs_its_value()
    {
        using (var cmd = _tracking.CreateCommand())
        {
            cmd.CommandText = "SELECT COUNT(*) FROM breakfasts";
            cmd.ExecuteScalar();
        }

        Assert.Equal("2", GetLogsForTest().Last(l => l.Type == RequestResponseType.Response).Content);
    }

    [Theory]
    [InlineData("de-DE")]
    [InlineData("sv-SE")]
    public void A_scalar_and_a_parameter_read_as_a_row_does_on_every_machine(string culture)
    {
        // Until 4.16.3 both took the machine's culture: SELECT 2.5 answered 2,5 on a German machine, beside rows
        // written 2.5 (as JSON) in the same report, and a negative number took a Swedish minus sign.
        _options.Verbosity = SqlTrackingVerbosityLevel.Raw;
        _options.LogParameters = true;
        var previous = System.Globalization.CultureInfo.CurrentCulture;
        System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo(culture);
        try
        {
            using var cmd = _tracking.CreateCommand();
            cmd.CommandText = "SELECT @price * 2";
            cmd.Parameters.Add(new SqliteParameter("@price", -1.25));
            cmd.ExecuteScalar();
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = previous;
        }

        var logs = GetLogsForTest();
        Assert.EndsWith("-- Parameters: @price=-1.25", logs.First(l => l.Type == RequestResponseType.Request).Content);
        Assert.Equal("-2.5", logs.Last(l => l.Type == RequestResponseType.Response).Content);
    }

    [Fact]
    public void LogResponseContent_false_keeps_responses_empty()
    {
        _options.LogResponseContent = false;
        Assert.Null(RunSelectAndGetResponseContent());
    }
}

/// <summary>A transaction whose commit and rollback fail, as a driver's do when the server rejects them.</summary>
internal sealed class RejectingFakeDbTransaction(Exception rejection) : System.Data.Common.DbTransaction
{
    public override System.Data.IsolationLevel IsolationLevel => System.Data.IsolationLevel.ReadCommitted;
    protected override System.Data.Common.DbConnection? DbConnection => null;
    public override void Commit() => throw rejection;
    public override void Rollback() => throw rejection;
}
