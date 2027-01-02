using Google.Cloud.Spanner.V1;
using Google.Protobuf;
using Google.Protobuf.WellKnownTypes;
using Grpc.Core;
using Kronikol.Extensions.Spanner;
using Kronikol.History;
using Kronikol.Tests.Tracking;
using Kronikol.Tracking;
using static Kronikol.Tests.Spanner.SpannerRequests;

namespace Kronikol.Tests.Spanner;

/// <summary>
/// The failure a batch is answered with, and the calls that were missed or misnamed until 5.47.1 (#203, plans/SPANNER_REQUEST_VALUES_PLAN.md 5.7):
/// a batch of DML whose statement failed was drawn as a success while the application's call threw, a synchronous call of the low-level client left
/// no record, and a <c>BatchWrite</c> and the calls that partition a query or a read had no name, no address and no note. History's rules before 14
/// read each as it was recorded then.
/// </summary>
public class SpannerMissedCallTests
{
    private readonly string _test = Guid.NewGuid().ToString();
    private const string Session = "projects/p/instances/i/databases/orders-db/sessions/s";

    private SpannerTrackingOptions Options(SpannerTrackingVerbosity verbosity = SpannerTrackingVerbosity.Detailed) =>
        new() { Verbosity = verbosity, CurrentTestInfoFetcher = () => ("A missed call", _test) };

    private RequestResponseLog[] Logs() => RequestResponseLogger.RequestAndResponseLogs.Where(l => l.TestId == _test).ToArray();

    /// <summary>The line history has of the one call made, under each rule it keeps; null for none.</summary>
    private (int Rule, string? Line)[] Lines() => [.. InteractionShape.KeptVersions.Select(rule => (rule, InteractionShape.Calls(Logs(), null, rule).SingleOrDefault()?.ToString()))];

    private void AssertLines(string? before, string now) => Assert.All(Lines(), line => Assert.Equal((line.Rule, line.Rule < 14 ? before : now), line));

    // ─── A batch whose statement fails ───────────────────────

    private static readonly ExecuteBatchDmlRequest Batch = Sent.Select(s => s.Request).OfType<ExecuteBatchDmlRequest>().First(b => b.Statements.Count == 3 && b.Statements[1].Sql.Contains("Missing", StringComparison.Ordinal));

    /// <summary>What the server answers: the counts of the statements that ran, and why the next did not. The gRPC call is <c>OK</c>.</summary>
    private static ExecuteBatchDmlResponse Refused() => new()
    {
        ResultSets = { new ResultSet { Stats = new ResultSetStats { RowCountExact = 1 } } },
        Status = new Google.Rpc.Status { Code = (int)StatusCode.InvalidArgument, Message = "Table 'Missing' not found." }
    };

    private async Task Answered(string route, SpannerTrackingOptions options, ExecuteBatchDmlResponse answer)
    {
        if (route == "server observer")
        {
            var (onRequest, onResponse) = SpannerTracker.CreateServerObservers(new SpannerTracker(options));
            onRequest("ExecuteBatchDml", Batch, DateTimeOffset.UtcNow);
            onResponse("ExecuteBatchDml", Batch, answer, TimeSpan.Zero, StatusCode.OK, DateTimeOffset.UtcNow);
        }
        else
        {
            Assert.Same(answer, await Unary(new SpannerTrackingInterceptor(options), "ExecuteBatchDml", Batch, answer));
        }
    }

    [Theory]
    [Trait(FailedCallContract.Trait, FailedCallContract.Value)]
    [InlineData("interceptor", "orders-db")]
    [InlineData("server observer", "unknown")]
    public async Task A_batch_whose_statement_failed_is_a_call_that_failed(string route, string _)
    {
        await Answered(route, Options(), Refused());

        var (request, answer) = FailedCallContract.AssertFailed(Logs(), "Error", "InvalidArgument: Table 'Missing' not found.");
        Assert.StartsWith("UPDATE Orders SET", request.Content, StringComparison.Ordinal);
        Assert.Equal("1 of 3 statements [1 row]", answer.Content);

        var line = Lines()[^1].Line!;
        Assert.EndsWith(" Error", line, StringComparison.Ordinal);
        // It had no status until now, so a run still compares with the runs before it.
        AssertLines(line[..^"Error".Length] + "-", line);
    }

    [Theory]
    [InlineData("interceptor")]
    [InlineData("server observer")]
    public async Task One_that_went_well_is_what_it_was(string route)
    {
        var well = new ExecuteBatchDmlResponse { Status = new Google.Rpc.Status() };
        for (var i = 0; i < 3; i++)
            well.ResultSets.Add(new ResultSet { Stats = new ResultSetStats { RowCountExact = i } });
        await Answered(route, Options(), well);

        var answer = Logs()[^1];
        Assert.Null(answer.StatusCode);
        Assert.Null(answer.Error);
        Assert.Equal(route == "interceptor" ? "3 statements [0 rows, 1 row, 2 rows]" : null, answer.Content);
        Assert.Single(Lines().Select(line => line.Line).Distinct());
    }

    [Fact]
    public async Task Its_failure_stands_whatever_its_note_shows()
    {
        await Answered("interceptor", Options() with { LogResponseContent = false }, Refused());
        Assert.Equal(("Error", "InvalidArgument: Table 'Missing' not found.", null), ((string?)Logs()[^1].StatusCode?.Value, Logs()[^1].Error, Logs()[^1].Content));

        await Answered("interceptor", Options(SpannerTrackingVerbosity.Raw), Refused());
        Assert.Equal("Error", Logs()[^1].StatusCode?.Value);
        Assert.Contains("rowCountExact", Logs()[^1].Content, StringComparison.Ordinal);

        // A reason the server gives no words for.
        await Answered("interceptor", Options(), new ExecuteBatchDmlResponse { Status = new Google.Rpc.Status { Code = (int)StatusCode.Aborted } });
        Assert.Equal(("Aborted", "0 of 3 statements"), (Logs()[^1].Error, Logs()[^1].Content));
    }

    // ─── A synchronous call ──────────────────────────────────

    private TResponse Blocking<TRequest, TResponse>(string method, TRequest request, Func<TResponse> answer, SpannerTrackingOptions? options = null)
        where TRequest : class, IMessage where TResponse : class, IMessage =>
        new SpannerTrackingInterceptor(options ?? Options()).BlockingUnaryCall(request, Context<TRequest, TResponse>(method, MethodType.Unary), (_, _) => answer());

    private static readonly ExecuteSqlRequest Asked = First<ExecuteSqlRequest>(s => s.Sql == "SELECT Status FROM Orders WHERE OrderId = @orderId");

    [Fact]
    public async Task A_synchronous_call_is_recorded_as_its_asynchronous_twin()
    {
        var answer = new ResultSet { Metadata = new ResultSetMetadata { RowType = new StructType { Fields = { new StructType.Types.Field { Name = "Status" } } } }, Rows = { Row("new") } };

        Assert.Same(answer, Blocking("ExecuteSql", Asked, () => answer));
        AssertLines(null, "Caller>Spanner SELECT FROM Orders /Orders SELECT Status FROM Orders WHERE OrderId = @orderId -");

        var synchronous = Logs();
        await Unary(new SpannerTrackingInterceptor(Options()), "ExecuteSql", Asked, answer);
        Assert.Equal(Logs()[2..].Select(Said), synchronous.Select(Said));

        static (object?, string?, string, object?) Said(RequestResponseLog log) => (log.Method.Value, log.Content, log.Uri.ToString(), log.StatusCode?.Value);
    }

    [Fact]
    [Trait(FailedCallContract.Trait, FailedCallContract.Value)]
    public void A_synchronous_call_that_throws_is_answered_and_the_exception_left_as_it_was()
    {
        var thrown = new RpcException(new Status(StatusCode.Unavailable, "failed to connect to all addresses"));

        var caught = Assert.Throws<RpcException>(() => Blocking<ExecuteSqlRequest, ResultSet>("ExecuteSql", Asked, () => { FailedCallContract.Throw(thrown); return null!; }));

        FailedCallContract.AssertUntouched(caught, thrown);
        FailedCallContract.AssertAnswered(Logs(), thrown, status: "Error");
        AssertLines(null, Lines()[^1].Line!);
    }

    [Fact]
    public void A_synchronous_call_left_out_is_made()
    {
        Assert.NotNull(Blocking("ExecuteSql", Asked, () => new ResultSet(), Options() with { ExcludedOperations = [SpannerOperation.Query] }));
        Assert.Empty(Logs());
    }

    // ─── A batch of writes ───────────────────────────────────

    private static BatchWriteRequest Writes()
    {
        var write = new BatchWriteRequest { Session = Session };
        write.MutationGroups.Add(new BatchWriteRequest.Types.MutationGroup { Mutations = { new Mutation { InsertOrUpdate = new Mutation.Types.Write { Table = "Customers", Columns = { "CustomerId", "Email" }, Values = { Row("cust-9", "bea@example.com") } } } } });
        write.MutationGroups.Add(new BatchWriteRequest.Types.MutationGroup { Mutations = { new Mutation { Delete = new Mutation.Types.Delete { Table = "Orders", KeySet = new KeySet { Keys = { Row("cust-9", "1") } } } } } });
        return write;
    }

    private async Task Write(SpannerTrackingOptions options, BatchWriteRequest request, params BatchWriteResponse[] answers)
    {
        using var call = new SpannerTrackingInterceptor(options).AsyncServerStreamingCall(request, Context<BatchWriteRequest, BatchWriteResponse>("BatchWrite", MethodType.ServerStreaming),
            (_, _) => new AsyncServerStreamingCall<BatchWriteResponse>(new Groups(answers), Task.FromResult(new Metadata()), () => Status.DefaultSuccess, () => [], () => { }));
        while (await call.ResponseStream.MoveNext(TestContext.Current.CancellationToken)) { }
    }

    private sealed class Groups(BatchWriteResponse[] answers) : IAsyncStreamReader<BatchWriteResponse>
    {
        private int _at = -1;
        public BatchWriteResponse Current => answers[_at];
        public Task<bool> MoveNext(CancellationToken cancellationToken) => Task.FromResult(++_at < answers.Length);
    }

    [Fact]
    public async Task A_batch_of_writes_is_named_by_its_first_and_lists_its_rows()
    {
        await Write(Options(), Writes(), new BatchWriteResponse { Indexes = { 0, 1 }, Status = new Google.Rpc.Status() });

        Assert.Equal("UPSERT Customers; DELETE Orders\nUPSERT Customers {CustomerId: cust-9, Email: bea@example.com}\nDELETE Orders key (cust-9, 1)", Logs()[0].Content);
        Assert.Equal(("InsertOrUpdate Customers", "spanner:///Customers"), (Logs()[0].Method.Value, Logs()[0].Uri.ToString()));
        Assert.Equal((null, null, null), (Logs()[1].StatusCode, Logs()[1].Error, Logs()[1].Content));
        AssertLines("Caller>Spanner Other /unknown -", "Caller>Spanner InsertOrUpdate Customers /Customers UPSERT Customers; DELETE Orders -");

        // At Raw it is the database's too. And what the client of the plan's probe sent is one.
        await Write(Options(SpannerTrackingVerbosity.Raw), First<BatchWriteRequest>());
        Assert.Equal("spanner:///test-db/Customers", Logs()[2].Uri.ToString());
        Assert.Null(SpannerRequestFormatter.Format(new BatchWriteRequest(), 10));
    }

    [Fact]
    [Trait(FailedCallContract.Trait, FailedCallContract.Value)]
    public async Task One_with_a_group_that_failed_is_a_call_that_failed()
    {
        await Write(Options(), Writes(), new BatchWriteResponse { Indexes = { 1 }, Status = new Google.Rpc.Status() },
            new BatchWriteResponse { Indexes = { 0 }, Status = new Google.Rpc.Status { Code = (int)StatusCode.NotFound, Message = "no such row" } });

        var (_, answer) = FailedCallContract.AssertFailed(Logs(), "Error", "NotFound: no such row");
        Assert.Equal("1 of 2 mutation groups committed", answer.Content);
        AssertLines("Caller>Spanner Other /unknown -", "Caller>Spanner InsertOrUpdate Customers /Customers UPSERT Customers; DELETE Orders Error");
    }

    /// <summary>The application can leave the stream at the first group that failed, and what became of the others nobody has read.</summary>
    [Fact]
    public async Task One_left_at_a_group_that_failed_says_how_far_it_was_read()
    {
        var request = Writes();
        request.MutationGroups.Add(request.MutationGroups[0].Clone());
        request.MutationGroups.Add(request.MutationGroups[1].Clone());
        BatchWriteResponse failed = new() { Indexes = { 0 }, Status = new Google.Rpc.Status { Code = (int)StatusCode.NotFound, Message = "no such table" } }, committed = new() { Indexes = { 1, 2, 3 }, Status = new Google.Rpc.Status() };
        using (var call = new SpannerTrackingInterceptor(Options()).AsyncServerStreamingCall(request, Context<BatchWriteRequest, BatchWriteResponse>("BatchWrite", MethodType.ServerStreaming),
            (_, _) => new AsyncServerStreamingCall<BatchWriteResponse>(new Groups([failed, committed]), Task.FromResult(new Metadata()), () => Status.DefaultSuccess, () => [], () => { })))
            Assert.True(await call.ResponseStream.MoveNext(TestContext.Current.CancellationToken));

        Assert.Equal(("Error", "1 of 4 mutation groups answered, 0 committed"), (Logs()[1].StatusCode?.Value, Logs()[1].Content));
        await Write(Options(), request, failed, committed);
        Assert.Equal("3 of 4 mutation groups committed", Logs()[3].Content);
    }

    // ─── A query and a read that are partitioned ─────────────

    [Fact]
    public async Task What_partitions_a_query_has_its_statement_and_its_table()
    {
        var request = First<PartitionQueryRequest>();
        await Unary(new SpannerTrackingInterceptor(Options()), "PartitionQuery", request, new PartitionResponse());

        Assert.Equal("SELECT OrderId FROM Orders WHERE CustomerId = @customerId\n-- Parameters: customerId=cust-7", Logs()[0].Content);
        Assert.Equal(("PartitionQuery", "spanner:///Orders"), (Logs()[0].Method.Value, Logs()[0].Uri.ToString()));
        AssertLines("Caller>Spanner PartitionQuery /unknown -", "Caller>Spanner PartitionQuery /Orders SELECT OrderId FROM Orders WHERE CustomerId = @customerId -");

        await Unary(new SpannerTrackingInterceptor(Options(SpannerTrackingVerbosity.Raw)), "PartitionQuery", request, new PartitionResponse());
        Assert.Equal(("PartitionQuery", "spanner:///test-db/Orders"), (Logs()[2].Method.Value, Logs()[2].Uri.ToString()));
        await Unary(new SpannerTrackingInterceptor(Options() with { LogSqlText = false }), "PartitionQuery", request, new PartitionResponse());
        Assert.Null(Logs()[4].Content);
    }

    [Fact]
    public async Task What_partitions_a_read_says_what_is_read()
    {
        var request = new PartitionReadRequest { Session = Session, Table = "Orders", Index = "ByStatus", Columns = { "OrderId" }, KeySet = new KeySet { All = true } };
        await Unary(new SpannerTrackingInterceptor(Options()), "PartitionRead", request, new PartitionResponse());

        Assert.Equal("Read table: Orders\nindex ByStatus\ncolumns OrderId\nall keys", Logs()[0].Content);
        AssertLines("Caller>Spanner PartitionRead /unknown -", "Caller>Spanner PartitionRead /Orders Read table: Orders -");
    }

    // ─── What was left out then ──────────────────────────────

    [Fact]
    public async Task A_suite_that_left_out_what_had_no_name_reads_a_call_that_has_one_now_as_new_to_it()
    {
        await Write(Options() with { ExcludedOperations = [SpannerOperation.Other] }, Writes());

        AssertLines(null, "Caller>Spanner InsertOrUpdate Customers /Customers UPSERT Customers; DELETE Orders -");
    }

    /// <summary>The server sees a synchronous call like any other, and has never known of which database a call is.</summary>
    [Fact]
    public void The_server_observer_names_them_too_and_every_other_call_as_it_did()
    {
        var (onRequest, _) = SpannerTracker.CreateServerObservers(new SpannerTracker(Options(SpannerTrackingVerbosity.Raw)));
        foreach (var (method, request) in new (string, IMessage)[] { ("BatchWrite", Writes()), ("PartitionQuery", First<PartitionQueryRequest>()), ("Commit", Inserts(1)), ("ExecuteSql", Asked), ("Rollback", First<RollbackRequest>()) })
            onRequest(method, request, DateTimeOffset.UtcNow);

        Assert.Equal(["InsertOrUpdate spanner:///unknown/Customers", "PartitionQuery spanner:///unknown/Orders", "Insert spanner:///unknown/Orders", "Select spanner:///unknown/Orders", "Rollback spanner:///unknown"],
            Logs().Select(log => $"{log.Method.Value} {log.Uri}"));
    }

    /// <summary>A fragment carries the calls before any rule, so that whoever has the ledger reads them under the rules of its runs.</summary>
    [Fact]
    public async Task Each_is_read_alike_from_a_fragment()
    {
        await Answered("interceptor", Options(), Refused());
        Blocking("ExecuteSql", Asked, () => new ResultSet());
        await Write(Options(), Writes());
        var raw = InteractionShape.RawCalls(Logs());

        var read = SpannerFragment.RoundTrip(raw);

        Assert.Equal(raw, read);
        foreach (var rule in InteractionShape.KeptVersions)
            Assert.Equal(InteractionShape.Calls(raw, null, rule), InteractionShape.Calls(read, null, rule));
    }
}

/// <summary>Writes raw calls as a run's fragment does and reads them back.</summary>
internal static class SpannerFragment
{
    public static IReadOnlyList<HistoryRawCall> RoundTrip(IReadOnlyList<HistoryRawCall> calls)
    {
        var feature = new Kronikol.Reports.Feature { DisplayName = "F", Scenarios = [new Kronikol.Reports.Scenario { Id = "s", DisplayName = "S", Result = Kronikol.Reports.ExecutionResult.Passed }] };
        var built = HistoryRunBuilder.Build([feature], [], "suite", null, DateTimeOffset.UnixEpoch, new HistoryBuildOptions());
        return HistoryJson.ParseFragment(HistoryJson.Fragment(built.Roster, built.Run, "5.47.1", null, HistoryRawCalls.Create([calls]))).RawCalls!.At(0);
    }
}
