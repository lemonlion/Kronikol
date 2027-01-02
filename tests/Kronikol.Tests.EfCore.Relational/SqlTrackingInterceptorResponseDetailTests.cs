using System.Collections;
using System.Data.Common;
using Kronikol.Extensions.EfCore.Relational;
using Kronikol.Tracking;

namespace Kronikol.Tests.EfCore.Relational;

/// <summary>
/// Reader response detail follows the effective verbosity (actual rows at Raw/Detailed,
/// count+columns at Summarised) unless ResponseDetail is set explicitly.
/// </summary>
public class SqlTrackingInterceptorResponseDetailTests : IDisposable
{
    private readonly string _testId = Guid.NewGuid().ToString();

    public void Dispose() => TestPhaseContext.Reset();

    private RequestResponseLog[] GetLogsFromThisTest()
        => RequestResponseLogger.RequestAndResponseLogs.Where(l => l.TestId == _testId).ToArray();

    private SqlTrackingInterceptorOptions MakeOptions() => new()
    {
        CurrentTestInfoFetcher = () => ("My Test", _testId),
    };

    private string? RunSelectAndGetResponseContent(SqlTrackingInterceptorOptions options) => RunSelectAndGetResponse(options).Content;

    private RequestResponseLog RunSelectAndGetResponse(SqlTrackingInterceptorOptions options)
    {
        var interceptor = new SqlTrackingInterceptor(options);
        var command = new StubDbCommand("SELECT [id], [name] FROM [breakfasts]", "MyDb", "localhost");

        var wrapped = interceptor.ReaderExecuted(command, null!, new RowStubDataReader());
        while (wrapped.Read()) { }
        wrapped.Close();

        return GetLogsFromThisTest().Last(l => l.Type == RequestResponseType.Response);
    }

    [Fact]
    public void Select_at_default_detailed_verbosity_logs_actual_rows()
    {
        var content = RunSelectAndGetResponseContent(MakeOptions());

        Assert.NotNull(content);
        Assert.Contains("\"name\":\"Pancakes\"", content);
        Assert.Contains("\"name\":\"Waffles\"", content);
    }

    [Fact]
    public void Select_at_summarised_verbosity_logs_count_and_columns()
    {
        var options = MakeOptions();
        options.Verbosity = SqlTrackingVerbosity.Summarised;

        Assert.Equal("2 rows [id, name]", RunSelectAndGetResponseContent(options));
    }

    [Fact]
    public void Explicit_ResponseDetail_wins_over_verbosity()
    {
        var options = MakeOptions();
        options.ResponseDetail = Kronikol.Sql.SqlResponseDetail.RowCountAndColumns;

        Assert.Equal("2 rows [id, name]", RunSelectAndGetResponseContent(options));
    }

    // A phase's own verbosity decides its note's detail, though the query ran before its phase was known: a Detailed
    // phase of a Summarised interceptor lists the rows, and a Summarised phase of a Detailed one counts them.
    [Fact]
    public void A_detailed_phase_of_a_summarised_interceptor_lists_the_rows()
    {
        TestPhaseContext.Reset();
        var options = MakeOptions();
        options.Verbosity = SqlTrackingVerbosity.Summarised;
        options.ActionVerbosity = SqlTrackingVerbosity.Detailed;

        var response = RunSelectAndGetResponse(options);

        Assert.Equal("2 rows [id, name]", response.Content);
        Assert.Equal("2 rows [id, name]", response.SetupVariant!.Content);
        Assert.Contains("\"name\":\"Pancakes\"", response.ActionVariant!.Content);
    }

    [Fact]
    public void A_summarised_phase_of_a_detailed_interceptor_counts_the_rows()
    {
        TestPhaseContext.Reset();
        var options = MakeOptions();
        options.SetupVerbosity = SqlTrackingVerbosity.Summarised;

        var response = RunSelectAndGetResponse(options);

        Assert.Contains("\"name\":\"Pancakes\"", response.Content);
        Assert.Equal("2 rows [id, name]", response.SetupVariant!.Content);
        Assert.Contains("\"name\":\"Pancakes\"", response.ActionVariant!.Content);
    }

    // A suite leaves a phase out to keep what its calls carry out of its report. A reader closed in one is its request's answer still, and as full as
    // the phase it was opened in has its notes: it listed its rows there.
    [Theory]
    [InlineData(false, "2 rows [id, name]")]
    [InlineData(true, "[{\"id\":1,\"name\":\"Pancakes\"},{\"id\":2,\"name\":\"Waffles\"}]")]
    public void A_reader_opened_in_a_summarised_phase_is_as_full_as_the_one_it_is_closed_in_where_that_is_tracked(bool tracked, string note)
    {
        var options = MakeOptions();
        options.SetupVerbosity = SqlTrackingVerbosity.Summarised;
        options.TrackDuringAction = tracked;
        var interceptor = new SqlTrackingInterceptor(options);
        var command = new StubDbCommand("SELECT [id], [name] FROM [breakfasts]", "MyDb", "localhost");
        try
        {
            TestPhaseContext.Current = TestPhase.Setup;
            interceptor.LogCommandExecuting(command);
            var wrapped = interceptor.ReaderExecuted(command, null!, new RowStubDataReader());
            TestPhaseContext.Current = TestPhase.Action;
            while (wrapped.Read()) { }
            wrapped.Close();

            Assert.Equal(note, GetLogsFromThisTest().Last(l => l.Type == RequestResponseType.Response).Content);
        }
        finally
        {
            TestPhaseContext.Reset();
        }
    }
}

/// <summary>A reader with actual data — two rows of (id, name).</summary>
internal sealed class RowStubDataReader : DbDataReader
{
    private static readonly (int Id, string Name)[] Rows = [(1, "Pancakes"), (2, "Waffles")];
    private int _index = -1;

    public override int FieldCount => 2;
    public override int RecordsAffected => -1;
    public override bool HasRows => true;
    public override bool IsClosed => false;
    public override int Depth => 0;
    public override bool Read() => ++_index < Rows.Length;
    public override Task<bool> ReadAsync(CancellationToken cancellationToken) => Task.FromResult(Read());
    public override string GetName(int ordinal) => ordinal == 0 ? "id" : "name";
    public override object GetValue(int ordinal) => ordinal == 0 ? Rows[_index].Id : Rows[_index].Name;
    public override bool IsDBNull(int ordinal) => false;
    public override object this[int ordinal] => GetValue(ordinal);
    public override object this[string name] => GetValue(name == "id" ? 0 : 1);
    public override bool NextResult() => false;
    public override Task<bool> NextResultAsync(CancellationToken cancellationToken) => Task.FromResult(false);
    public override bool GetBoolean(int ordinal) => throw new NotSupportedException();
    public override byte GetByte(int ordinal) => throw new NotSupportedException();
    public override long GetBytes(int ordinal, long dataOffset, byte[]? buffer, int bufferOffset, int length) => 0;
    public override char GetChar(int ordinal) => throw new NotSupportedException();
    public override long GetChars(int ordinal, long dataOffset, char[]? buffer, int bufferOffset, int length) => 0;
    public override string GetDataTypeName(int ordinal) => ordinal == 0 ? "Int32" : "String";
    public override DateTime GetDateTime(int ordinal) => throw new NotSupportedException();
    public override decimal GetDecimal(int ordinal) => throw new NotSupportedException();
    public override double GetDouble(int ordinal) => throw new NotSupportedException();
    public override Type GetFieldType(int ordinal) => ordinal == 0 ? typeof(int) : typeof(string);
    public override float GetFloat(int ordinal) => throw new NotSupportedException();
    public override Guid GetGuid(int ordinal) => throw new NotSupportedException();
    public override short GetInt16(int ordinal) => throw new NotSupportedException();
    public override int GetInt32(int ordinal) => Rows[_index].Id;
    public override long GetInt64(int ordinal) => Rows[_index].Id;
    public override string GetString(int ordinal) => Rows[_index].Name;
    public override int GetOrdinal(string name) => name == "id" ? 0 : 1;
    public override int GetValues(object[] values) { values[0] = Rows[_index].Id; values[1] = Rows[_index].Name; return 2; }
    public override IEnumerator GetEnumerator() => Rows.GetEnumerator();
}
