using Google.Cloud.Spanner.V1;
using Google.Protobuf;
using Google.Protobuf.WellKnownTypes;
using Grpc.Core;
using Kronikol.Extensions.Spanner;
using Kronikol.Reports;
using Kronikol.Sql;
using Kronikol.Tracking;
using static Kronikol.Tests.Spanner.SpannerRequests;

namespace Kronikol.Tests.Spanner;

/// <summary>
/// The tracker runs inside the application's own calls, so nothing it fails on may reach them (#203, plans/SPANNER_REQUEST_VALUES_PLAN.md F5).
/// Until 5.47.0 a commit timestamp that could not be written, or a redaction rule of the suite's that threw, came out of the application's
/// commit as its own exception, after the server had committed. What could not be recorded is said once in the run's diagnostics, as the SQL
/// trackers say it.
/// </summary>
// It sets the process-wide redaction, by a rule that lets every other test's calls through.
[Collection(Tracking.LostCallCollection.Name)]
public sealed class SpannerCaptureFaultTests : IDisposable
{
    private readonly string _test = Guid.NewGuid().ToString();
    private readonly string _service = "Spanner-" + Guid.NewGuid().ToString("N")[..8];

    public void Dispose()
    {
        RequestResponseLogger.Redaction = null;
        foreach (var key in (string[])[SqlCaptureFailure.KeyFor(Component), SqlCaptureFailure.KeyForContent(Component)])
            ProcessDiagnostics.Remove(key);
    }

    private string Component => $"SpannerTracker ({_service})";

    private SpannerTrackingOptions Options() => new() { ServiceName = _service, CurrentTestInfoFetcher = () => ("Capture faults", _test) };

    private SpannerTrackingInterceptor Interceptor(SpannerTrackingOptions? options = null) => new(options ?? Options());

    private RequestResponseLog[] Logs(RequestResponseType type) => RequestResponseLogger.RequestAndResponseLogs.Where(l => l.TestId == _test && l.Type == type).ToArray();

    /// <summary>What the run says of this tracker: one line, whatever it failed on and however often.</summary>
    private string Said() => Assert.Single(ProcessDiagnostics.Entries, e => e.Kind == DiagnosticKind.CaptureDegraded && e.Message.StartsWith(Component, StringComparison.Ordinal)).Message;

    private void RefuseToRecord(RequestResponseType type) => RequestResponseLogger.Redaction = new CaptureRedaction
    {
        Custom = log => log.TestId == _test && log.Type == type ? throw new FormatException("the suite's own redaction") : log
    };

    private static readonly CommitRequest Commit = Inserts(2);

    // ─── A value a suite redacts ─────────────────────────────

    /// <summary>A long value is cut for its note, and the beginning of a token is no match for a pattern that describes all of it: 500 characters of one stood in the report.</summary>
    [Fact]
    public void A_value_that_is_cut_is_redacted_whole_before()
    {
        RequestResponseLogger.Redaction = new CaptureRedaction().RedactContent(@"eyJ203[\w-]+\.[\w-]+\.[\w-]+", "[token]");
        var token = "eyJ203" + new string('a', 400) + "." + new string('b', 400) + "." + new string('c', 260);
        Value sent = Value.ForString(token), listed = Value.ForList(Value.ForString("x"), Value.ForString(token));

        Assert.Equal("SELECT @t, @l\n-- Parameters: t=[token], l=[x, [token]]", SpannerRequestFormatter.Format(new ExecuteSqlRequest { Sql = "SELECT @t, @l", Params = Parameters(("t", sent), ("l", listed)) }, 10));
        Assert.Equal("INSERT Orders\n{OrderId: 0, Status: [token]}", SpannerRequestFormatter.Format(Inserts(1, status: _ => token), 10));
        Assert.Equal("Read table: T\nkey ([token])", SpannerRequestFormatter.Format(new ReadRequest { Table = "T", KeySet = new KeySet { Keys = { Row(token) } } }, 10));
        Assert.Equal("1 row [T]\n{T: [token]}", SpannerResponseFormatter.FormatPartialResultSets([new PartialResultSet { Metadata = new ResultSetMetadata { RowType = new StructType { Fields = { new StructType.Types.Field { Name = "T" } } } }, Values = { sent } }], SpannerResponseDetail.FullRows, 10)!.Replace("\r\n", "\n"));
    }

    // ─── The request ─────────────────────────────────────────

    [Fact]
    public async Task A_request_whose_values_cannot_be_written_is_recorded_without_them()
    {
        var tracker = new SpannerTracker(Options());

        for (var i = 0; i < 2; i++)
            tracker.LogRequestOf(new SpannerOperationInfo(SpannerOperation.Insert, "Orders"), Commit,
                (request, rows) => rows > 0 ? throw new FormatException("a value with no text") : SpannerRequestFormatter.Format(request, rows));

        Assert.Equal(2, Logs(RequestResponseType.Request).Length);
        Assert.All(Logs(RequestResponseType.Request), log => Assert.Equal("INSERT Orders; INSERT Orders", log.Content));
        Assert.Equal($"{Component} could not write what a call carried: FormatException: a value with no text. The application's call was not affected; the call, and any after it that fail the same way, are drawn without it.", Said());

        // And through the command, whose parameters are the application's own objects.
        ProcessDiagnostics.Remove(SqlCaptureFailure.KeyForContent(Component));
        var options = Options();
        await using var connection = new TrackingSpannerConnection(new FailureFakeDbConnection(), options);
        await using var command = new TrackingSpannerCommand(new ParameterisedFakeDbCommand(new UnreadableParameter()), connection, options) { CommandText = "UPDATE Orders SET Status = @status" };
        Assert.Equal(1, await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken));
        Assert.Equal("UPDATE Orders SET Status = @status", Logs(RequestResponseType.Request)[^1].Content);
        Assert.Contains("InvalidOperationException: no value", Said(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_request_that_cannot_be_recorded_is_left_out_and_the_call_is_made(bool streamed)
    {
        RefuseToRecord(RequestResponseType.Request);
        var answer = new ResultSet();

        if (streamed)
            Assert.Single(await Stream(Interceptor(), "ExecuteStreamingSql", First<ExecuteSqlRequest>(), new PartialResultSet()));
        else
            Assert.Same(answer, await Unary(Interceptor(), "ExecuteSql", First<ExecuteSqlRequest>(), answer));

        Assert.Empty(Logs(RequestResponseType.Request));
        Assert.Empty(Logs(RequestResponseType.Response));
        Assert.Contains("could not record a command: FormatException: the suite's own redaction", Said(), StringComparison.Ordinal);
    }

    /// <summary>What the interceptor and the observer do before the tracker is asked is Kronikol's own too.</summary>
    [Theory]
    [InlineData("interceptor")]
    [InlineData("interceptor, streamed")]
    [InlineData("server observer")]
    public async Task A_call_that_cannot_be_read_is_left_out_and_made(string route)
    {
        var options = Options();
        options.ExcludedOperations = null!;

        if (route == "server observer")
        {
            var (onRequest, onResponse) = SpannerTracker.CreateServerObservers(new SpannerTracker(options));
            onRequest("Commit", Commit, DateTimeOffset.UtcNow);
            onResponse("Commit", Commit, new CommitResponse(), TimeSpan.Zero, StatusCode.OK, DateTimeOffset.UtcNow);
        }
        else
        {
            await Send(Interceptor(options), First<ExecuteSqlRequest>(), route == "interceptor, streamed");
        }

        Assert.Empty(Logs(RequestResponseType.Request));
        Assert.Contains("NullReferenceException", Said(), StringComparison.Ordinal);
    }

    // ─── The answer ──────────────────────────────────────────

    [Theory]
    [InlineData(SpannerTrackingVerbosity.Detailed)]
    [InlineData(SpannerTrackingVerbosity.Raw)]
    public async Task An_answer_whose_note_cannot_be_written_answers_the_call_without_one(SpannerTrackingVerbosity verbosity)
    {
        // No such time exists, so the note of it cannot be made; the server has committed.
        var answer = new CommitResponse { CommitTimestamp = new Timestamp { Nanos = -1 } };
        var options = Options() with { Verbosity = SpannerTrackingVerbosity.Detailed, SetupVerbosity = verbosity };

        Assert.Same(answer, await Unary(Interceptor(options), "Commit", Commit, answer));

        var (request, response) = (Assert.Single(Logs(RequestResponseType.Request)), Assert.Single(Logs(RequestResponseType.Response)));
        Assert.Equal(request.RequestResponseId, response.RequestResponseId);
        Assert.Null(response.StatusCode);
        Assert.Null(response.Error);
        Assert.Null(response.Content);
        Assert.Contains("could not write what a call carried", Said(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_answer_that_cannot_be_recorded_is_left_out_and_reaches_the_application()
    {
        RefuseToRecord(RequestResponseType.Response);
        var answer = new CommitResponse();

        Assert.Same(answer, await Unary(Interceptor(), "Commit", Commit, answer));
        var row = new PartialResultSet { Metadata = new ResultSetMetadata { RowType = new StructType { Fields = { new StructType.Types.Field { Name = "Id" } } } }, Values = { Value.ForString("1") } };
        Assert.Same(row, Assert.Single(await Stream(Interceptor(), "ExecuteStreamingSql", First<ExecuteSqlRequest>(), row)));

        Assert.Equal(2, Logs(RequestResponseType.Request).Length);
        Assert.Empty(Logs(RequestResponseType.Response));
        Assert.Contains("could not record a command", Said(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_call_that_failed_fails_as_it_did_where_its_failure_cannot_be_recorded()
    {
        RefuseToRecord(RequestResponseType.Response);
        var thrown = new RpcException(new Status(StatusCode.Aborted, "the transaction was aborted"));

        var call = Interceptor().AsyncUnaryCall(Commit, Context<CommitRequest, CommitResponse>("Commit", MethodType.Unary), (_, _) => new AsyncUnaryCall<CommitResponse>(
            Task.FromException<CommitResponse>(thrown), Task.FromResult(new Metadata()), () => Status.DefaultSuccess, () => [], () => { }));

        // The client tries an aborted transaction again by this exception's own status.
        Assert.Same(thrown, await Assert.ThrowsAsync<RpcException>(() => call.ResponseAsync));
        Assert.Contains("could not record a command", Said(), StringComparison.Ordinal);
    }

    /// <summary>An exception of the application's can be one whose message cannot be made. The call failed with it, and not with what Kronikol met in reading it.</summary>
    [Fact]
    public async Task A_call_that_failed_with_what_cannot_be_read_fails_as_it_did()
    {
        var thrown = new Unreadable();

        var call = Interceptor().AsyncUnaryCall(Commit, Context<CommitRequest, CommitResponse>("Commit", MethodType.Unary), (_, _) => new AsyncUnaryCall<CommitResponse>(
            Task.FromException<CommitResponse>(thrown), Task.FromResult(new Metadata()), () => Status.DefaultSuccess, () => [], () => { }));

        // By hand: xUnit reads the message of what it catches, to see whether a test was skipped by it.
        Exception? caught = null;
        try { await call.ResponseAsync; }
        catch (Exception ex) { caught = ex; }

        Assert.True(ReferenceEquals(thrown, caught), caught?.GetType().Name);
        var answer = Assert.Single(Logs(RequestResponseType.Response));
        Assert.Equal(("Error", nameof(Unreadable)), (answer.StatusCode?.Value, answer.Error));
        Assert.Contains("FormatException: a message with no text", Said(), StringComparison.Ordinal);
    }

    private sealed class Unreadable : Exception
    {
        public override string Message => throw new FormatException("a message with no text");
    }

    [Fact]
    public void A_stream_left_before_its_end_is_closed_whatever_becomes_of_its_record()
    {
        RefuseToRecord(RequestResponseType.Response);
        var closed = false;
        var call = Interceptor().AsyncServerStreamingCall(First<ExecuteSqlRequest>(), Context<ExecuteSqlRequest, PartialResultSet>("ExecuteStreamingSql", MethodType.ServerStreaming),
            (_, _) => new AsyncServerStreamingCall<PartialResultSet>(null!, Task.FromResult(new Metadata()), () => Status.DefaultSuccess, () => [], () => closed = true));

        call.Dispose();

        Assert.True(closed);
        Assert.Contains("could not record a command", Said(), StringComparison.Ordinal);
    }

    private sealed class UnreadableParameter : FakeParameter
    {
        public override object? Value { get => throw new InvalidOperationException("no value"); set { } }
    }
}
