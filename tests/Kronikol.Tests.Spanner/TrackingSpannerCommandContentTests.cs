using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using Google.Cloud.Spanner.Data;
using SpannerDate = Google.Cloud.Spanner.V1.SpannerDate;
using SpannerNumeric = Google.Cloud.Spanner.V1.SpannerNumeric;
using Kronikol.Extensions.Spanner;
using Kronikol.Tracking;

namespace Kronikol.Tests.Spanner;

/// <summary>
/// A command's request content per phase. The command chose its content once, from the base verbosity, so with a Raw
/// base and a Detailed phase the Detailed phase showed the SQL text and its parameters whatever
/// <see cref="SpannerTrackingOptions.LogSqlText"/> said.
/// </summary>
// TrackingSpannerConnection registers with the process-wide TrackingComponentRegistry, which other classes clear.
[Collection("TrackingComponentRegistry")]
public class TrackingSpannerCommandContentTests
{
    private readonly string _testId = Guid.NewGuid().ToString();

    // #220: the ADO.NET route, as a client most often reaches Spanner (plans/CALLS_AND_EVENTS_PLAN.md 5.3).
    [Fact]
    public void A_command_logs_a_call()
    {
        var options = new SpannerTrackingOptions { CurrentTestInfoFetcher = () => ("TestMethod", _testId) };
        using var connection = new TrackingSpannerConnection(new FailureFakeDbConnection(), options);
        using var command = new TrackingSpannerCommand(new FailureFakeDbCommand(new InvalidOperationException("not run")), connection, options)
        {
            CommandText = "SELECT * FROM Orders",
        };

        command.LogRequest();

        var log = Assert.Single(RequestResponseLogger.RequestAndResponseLogs, l => l.TestId == _testId);
        Assert.Equal(RequestResponseMetaType.Default, log.MetaType);
    }

    [Fact]
    public void A_Detailed_phase_of_a_command_logged_at_Raw_leaves_the_SQL_out_when_LogSqlText_is_off()
    {
        TestPhaseContext.Reset();
        var options = new SpannerTrackingOptions
        {
            CurrentTestInfoFetcher = () => ("TestMethod", _testId),
            Verbosity = SpannerTrackingVerbosity.Raw,
            ActionVerbosity = SpannerTrackingVerbosity.Detailed,
            LogSqlText = false,
        };
        using var connection = new TrackingSpannerConnection(new FailureFakeDbConnection(), options);
        using var command = new TrackingSpannerCommand(new FailureFakeDbCommand(new InvalidOperationException("not run")), connection, options)
        {
            CommandText = "SELECT * FROM Orders",
        };

        command.LogRequest();

        var log = Assert.Single(RequestResponseLogger.RequestAndResponseLogs, l => l.TestId == _testId);
        Assert.StartsWith("SELECT * FROM Orders", log.Content);
        Assert.NotNull(log.ActionVariant);
        Assert.Null(log.ActionVariant.Content);
        Assert.StartsWith("SELECT * FROM Orders", log.SetupVariant!.Content);
    }

    // ─── A statement's parameters (#203) ─────────────────────

    private const string Query = "SELECT OrderId FROM Orders WHERE CustomerId = @customerId AND OrderId IN UNNEST(@ids) AND (@gone IS NULL)";

    /// <summary>What a command records of a query with the client's own parameters, which is not run.</summary>
    private RequestResponseLog Recorded(SpannerTrackingOptions options, string sql, params SpannerParameter[] parameters)
    {
        options.CurrentTestInfoFetcher = () => ("TestMethod", _testId);
        using var client = new SpannerConnection("Data Source=projects/p/instances/i/databases/d");
        using var connection = new TrackingSpannerConnection(client, options);
        var inner = client.CreateSelectCommand(sql);
        foreach (var parameter in parameters)
            inner.Parameters.Add(parameter);
        using var command = new TrackingSpannerCommand(inner, connection, options);
        command.LogRequest();
        return RequestResponseLogger.RequestAndResponseLogs.Last(l => l.TestId == _testId);
    }

    private static SpannerParameter[] Values() =>
    [
        new("customerId", SpannerDbType.String, "cust-7"), new("ids", SpannerDbType.ArrayOf(SpannerDbType.Int64), new long[] { 1, 2, 3 }), new("gone", SpannerDbType.String, null)
    ];

    // Until 5.47.0 they were shown at Raw alone, a list as `System.Int64[]` and a null as nothing, which is how an empty text reads.
    [Theory]
    [InlineData(SpannerTrackingVerbosity.Detailed)]
    [InlineData(SpannerTrackingVerbosity.Raw)]
    public void A_command_lists_its_parameters_at_Detailed_and_at_Raw(SpannerTrackingVerbosity verbosity)
    {
        Assert.Equal(Query + "\n-- Parameters: customerId=cust-7, ids=[1,2,3], gone=null", Recorded(new SpannerTrackingOptions { Verbosity = verbosity }, Query, Values()).Content);

        Assert.Equal(Query, Recorded(new SpannerTrackingOptions { Verbosity = verbosity, MaxRequestRows = 0 }, Query, Values()).Content);
        Assert.Equal("SELECT 1", Recorded(new SpannerTrackingOptions { Verbosity = verbosity }, "SELECT 1").Content);
    }

    /// <summary>The client's own numbers, dates and structures, a list of anything, and a number that is none: each was its .NET type, or the list's.</summary>
    [Theory]
    [InlineData(SpannerTrackingVerbosity.Detailed)]
    [InlineData(SpannerTrackingVerbosity.Raw)]
    public void The_clients_own_values_are_written_out(SpannerTrackingVerbosity verbosity)
    {
        var type = new SpannerStruct { { "Id", SpannerDbType.Int64, 1L }, { "Price", SpannerDbType.Numeric, SpannerNumeric.Parse("12.5") }, { "Gone", SpannerDbType.String, null } };
        SpannerStruct unnamed = new() { { "", SpannerDbType.Int64, 1L }, { "", SpannerDbType.String, "a" } }, one = new() { { "", SpannerDbType.Int64, 1L } };
        foreach (var (kind, value, text) in new (SpannerDbType, object, string)[]
        {
            (SpannerDbType.ArrayOf(SpannerDbType.Numeric), new List<SpannerNumeric> { SpannerNumeric.Parse("12.5"), SpannerNumeric.Parse("7") }, "[12.5,7]"),
            (SpannerDbType.ArrayOf(SpannerDbType.Date), new List<SpannerDate> { new(2026, 10, 26) }, "[2026-10-26]"),
            (SpannerDbType.ArrayOf(SpannerDbType.Float64), new[] { 1.5, double.NaN }, """[1.5,"NaN"]"""),
            (SpannerDbType.ArrayOf(SpannerDbType.String), new object?[] { "red", null }, """["red",null]"""),
            (type.GetSpannerDbType(), type, """{"Id":1,"Price":12.5,"Gone":null}"""),
            (SpannerDbType.ArrayOf(type.GetSpannerDbType()), new List<SpannerStruct> { type }, """[{"Id":1,"Price":12.5,"Gone":null}]"""),
            (unnamed.GetSpannerDbType(), unnamed, """[1,"a"]"""),
            (one.GetSpannerDbType(), one, "[1]")
        })
            Assert.Equal("SELECT @p\n-- Parameters: p=" + text, Recorded(new SpannerTrackingOptions { Verbosity = verbosity }, "SELECT @p", new SpannerParameter("p", kind, value)).Content);
    }

    [Fact]
    public void A_command_sent_without_the_parameter_it_names_says_so()
    {
        Assert.Equal("SELECT * FROM Orders WHERE Id = @id\n-- Parameters: none", Recorded(new SpannerTrackingOptions(), "SELECT * FROM Orders WHERE Id = @id").Content);
        Assert.Equal("SELECT * FROM Orders WHERE Id = @id", Recorded(new SpannerTrackingOptions { MaxRequestRows = 0 }, "SELECT * FROM Orders WHERE Id = @id").Content);
    }

    [Fact]
    public void A_commands_parameters_end_somewhere_at_Detailed_and_not_at_Raw()
    {
        TestPhaseContext.Reset();
        var log = Recorded(new SpannerTrackingOptions { SetupVerbosity = SpannerTrackingVerbosity.Raw }, "SELECT 1", [.. Enumerable.Range(0, 1_000).Select(i => new SpannerParameter($"p{i}", SpannerDbType.String, new string('x', 36)))]);

        Assert.InRange(log.Content!.Length, 10_000, 10_200);
        Assert.Matches(@", \.\.\. \(\d+ more\)$", log.Content);
        Assert.EndsWith(", p999=" + new string('x', 36), log.SetupVariant!.Content, StringComparison.Ordinal);
    }

    [Fact]
    public void A_commands_parameters_go_with_its_statement()
    {
        TestPhaseContext.Reset();
        var log = Recorded(new SpannerTrackingOptions { LogSqlText = false, SetupVerbosity = SpannerTrackingVerbosity.Raw, ActionVerbosity = SpannerTrackingVerbosity.Summarised }, Query, Values());

        Assert.Null(log.Content);
        Assert.EndsWith("gone=null", log.SetupVariant!.Content, StringComparison.Ordinal);
        Assert.Null(log.ActionVariant!.Content);
    }

    [Fact]
    public void A_long_parameter_is_cut_at_Detailed_and_whole_at_Raw()
    {
        TestPhaseContext.Reset();
        var text = new string('x', 2_000);
        var log = Recorded(new SpannerTrackingOptions { SetupVerbosity = SpannerTrackingVerbosity.Raw }, "SELECT @a, @b", new SpannerParameter("a", SpannerDbType.String, text), new SpannerParameter("b", SpannerDbType.Int64, 7L));

        Assert.Equal("SELECT @a, @b\n-- Parameters: a=" + text[..500] + "... (2000 chars), b=7", log.Content);
        Assert.Equal("SELECT @a, @b\n-- Parameters: a=" + text + ", b=7", log.SetupVariant!.Content);
    }

    [Fact]
    public void A_command_that_is_not_recorded_has_its_parameters_left_alone()
    {
        var counted = new CountedParameter();
        int ReadBy(SpannerTrackingOptions options)
        {
            options.CurrentTestInfoFetcher = () => ("TestMethod", _testId);
            using var connection = new TrackingSpannerConnection(new FailureFakeDbConnection(), options);
            using var command = new TrackingSpannerCommand(new ParameterisedFakeDbCommand(counted), connection, options) { CommandText = "UPDATE Orders SET Status = @status" };
            counted.Read = 0;
            command.ExecuteNonQuery();
            return counted.Read;
        }

        Assert.Equal(0, ReadBy(new SpannerTrackingOptions { ExcludedOperations = [SpannerOperation.Update] }));
        Assert.Equal(0, ReadBy(new SpannerTrackingOptions { Verbosity = SpannerTrackingVerbosity.Summarised }));
        Assert.Equal(0, ReadBy(new SpannerTrackingOptions { MaxRequestRows = 0 }));
        Assert.Equal(0, ReadBy(new SpannerTrackingOptions { LogSqlText = false }));
        Assert.Equal(1, ReadBy(new SpannerTrackingOptions()));
    }

    private sealed class CountedParameter : FakeParameter
    {
        public int Read { get; set; }
        public override object? Value { get { Read++; return "new"; } set { } }
    }

    // A phase's own verbosity decides its response note too: the command read the rows, and counted the rows a statement
    // changed, at the base verbosity, so a Detailed phase of a Summarised command had a count where it lists the rows,
    // and nothing where it says how many changed.
    private SpannerTrackingOptions SummarisedWithADetailedAction() => new()
    {
        CurrentTestInfoFetcher = () => ("TestMethod", _testId),
        Verbosity = SpannerTrackingVerbosity.Summarised,
        ActionVerbosity = SpannerTrackingVerbosity.Detailed,
    };

    private RequestResponseLog Response() =>
        Assert.Single(RequestResponseLogger.RequestAndResponseLogs, l => l.TestId == _testId && l.Type == RequestResponseType.Response);

    [Fact]
    public void A_detailed_phase_of_a_summarised_command_lists_the_rows()
    {
        TestPhaseContext.Reset();
        var options = SummarisedWithADetailedAction();
        using var connection = new TrackingSpannerConnection(new FailureFakeDbConnection(), options);
        using var command = new TrackingSpannerCommand(new RowsFakeDbCommand(), connection, options)
        {
            CommandText = "SELECT id, name FROM breakfasts",
        };

        using (var reader = command.ExecuteReader()) { while (reader.Read()) { } }

        var response = Response();
        Assert.Equal("2 rows [id, name]", response.Content);
        Assert.Equal("2 rows [id, name]", response.SetupVariant!.Content);
        Assert.Contains("\"name\":\"Pancakes\"", response.ActionVariant!.Content);
    }

    [Fact]
    public void A_detailed_phase_of_a_summarised_command_says_how_many_rows_changed_with_LogResponseContent_off()
    {
        TestPhaseContext.Reset();
        var options = SummarisedWithADetailedAction();
        options.LogResponseContent = false;
        using var connection = new TrackingSpannerConnection(new FailureFakeDbConnection(), options);
        using var command = new TrackingSpannerCommand(new RowsFakeDbCommand(), connection, options)
        {
            CommandText = "UPDATE breakfasts SET name = 'Toast'",
        };

        command.ExecuteNonQuery();

        var response = Response();
        Assert.Null(response.Content);
        Assert.Null(response.SetupVariant!.Content);
        Assert.Equal("2 rows affected", response.ActionVariant!.Content);
    }
}

/// <summary>A command whose query reads two breakfasts and whose statement changes two rows.</summary>
internal sealed class RowsFakeDbCommand : DbCommand
{
    [AllowNull]
    public override string CommandText { get; set; } = "";
    public override int CommandTimeout { get; set; } = 30;
    public override CommandType CommandType { get; set; } = CommandType.Text;
    public override bool DesignTimeVisible { get; set; }
    public override UpdateRowSource UpdatedRowSource { get; set; }
    protected override DbConnection? DbConnection { get; set; }
    protected override DbTransaction? DbTransaction { get; set; }
    protected override DbParameterCollection DbParameterCollection { get; } = new EmptyFakeParameterCollection();

    protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior)
    {
        var table = new DataTable();
        table.Columns.Add("id", typeof(int));
        table.Columns.Add("name", typeof(string));
        table.Rows.Add(1, "Pancakes");
        table.Rows.Add(2, "Waffles");
        return table.CreateDataReader();
    }

    public override int ExecuteNonQuery() => 2;
    public override object? ExecuteScalar() => null;
    public override void Prepare() { }
    public override void Cancel() { }
    protected override DbParameter CreateDbParameter() => throw new NotSupportedException();
}
