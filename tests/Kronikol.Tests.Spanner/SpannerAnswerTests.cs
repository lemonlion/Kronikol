using Google.Cloud.Spanner.V1;
using Google.Protobuf;
using Google.Protobuf.WellKnownTypes;
using Grpc.Core;
using Kronikol.Extensions.Spanner;
using Kronikol.History;
using Kronikol.Reports;
using Kronikol.Sql;
using Kronikol.Tracking;
using static Kronikol.Tests.Spanner.SpannerRequests;
using Type = Google.Cloud.Spanner.V1.Type;
using TypeCode = Google.Cloud.Spanner.V1.TypeCode;

namespace Kronikol.Tests.Spanner;

/// <summary>
/// What an answer's note says of what the call answered (#203, plans/SPANNER_REQUEST_VALUES_PLAN.md R2). Until 5.47.1 a DML statement was
/// answered <c>0 rows</c> whatever it changed, a value too large for one message broke the rows round it, and a list was how many items it has.
/// </summary>
public class SpannerAnswerTests
{
    private readonly string _test = Guid.NewGuid().ToString();

    private SpannerTrackingOptions Options(SpannerTrackingVerbosity verbosity = SpannerTrackingVerbosity.Detailed) =>
        new() { Verbosity = verbosity, CurrentTestInfoFetcher = () => ("An answer", _test) };

    private RequestResponseLog Response() => RequestResponseLogger.RequestAndResponseLogs.Last(l => l.TestId == _test && l.Type == RequestResponseType.Response);

    private static readonly ExecuteSqlRequest Statement = First<ExecuteSqlRequest>();

    private async Task<string?> Streamed(SpannerTrackingOptions options, params PartialResultSet[] messages)
    {
        await Stream(new SpannerTrackingInterceptor(options), "ExecuteStreamingSql", Statement, messages);
        return Response().Content;
    }

    private async Task<string?> Unary(SpannerTrackingOptions options, ResultSet answer)
    {
        await SpannerRequests.Unary(new SpannerTrackingInterceptor(options), "ExecuteSql", Statement, answer);
        return Response().Content;
    }

    private static ResultSetMetadata Columns(params string[] names) =>
        new() { RowType = new StructType { Fields = { names.Select(name => new StructType.Types.Field { Name = name, Type = new Type { Code = TypeCode.String } }) } } };

    private static PartialResultSet Message(ResultSetMetadata? columns, bool split, params Value[] values) => new() { Metadata = columns, ChunkedValue = split, Values = { values } };

    private static Value Text(string text) => Value.ForString(text);

    // ─── A DML statement ─────────────────────────────────────

    public static TheoryData<string, string> Counts() => new()
    {
        { "3", "3 rows affected" }, { "1", "1 rows affected" }, { "0", "0 rows affected" },
        // Partitioned DML, whose count is the least it can have been.
        { "at least 3", "at least 3 rows affected" }, { "none", "0 rows" }
    };

    private static ResultSetStats? Stats(string count) => count switch
    {
        "none" => null,
        "at least 3" => new ResultSetStats { RowCountLowerBound = 3 },
        _ => new ResultSetStats { RowCountExact = long.Parse(count) }
    };

    [Theory]
    [MemberData(nameof(Counts))]
    public async Task A_DML_statement_says_how_many_rows_it_changed(string count, string note)
    {
        // The count comes with the last message of its stream, or the only one, and no columns with any.
        Assert.Equal(note, await Streamed(Options(), new PartialResultSet { Metadata = Columns(), Stats = Stats(count) }));
        Assert.Equal(note, await Streamed(Options(), new PartialResultSet { Metadata = Columns() }, new PartialResultSet { Stats = Stats(count) }));
        Assert.Equal(note, await Streamed(Options(), new PartialResultSet { Metadata = Columns(), Stats = Stats(count) }, new PartialResultSet()));
        Assert.Equal(note, await Unary(Options(), new ResultSet { Metadata = Columns(), Stats = Stats(count) }));

        foreach (var detail in System.Enum.GetValues<SpannerResponseDetail>())
        {
            Assert.Equal(note, await Streamed(Options() with { ResponseDetail = detail }, new PartialResultSet { Metadata = Columns(), Stats = Stats(count) }));
            Assert.Equal(note, await Unary(Options() with { ResponseDetail = detail, MaxResponseRows = 0 }, new ResultSet { Metadata = Columns(), Stats = Stats(count) }));
        }
    }

    [Fact]
    public async Task A_DML_statement_that_returns_rows_shows_them()
    {
        // `UPDATE ... THEN RETURN Id`: the rows say more than their number, which is the same.
        var returned = Message(Columns("Id"), false, Text("7"));
        returned.Stats = new ResultSetStats { RowCountExact = 1 };

        Assert.Equal("1 row [Id]\n{Id: 7}", await Streamed(Options(), returned));
        Assert.Equal("{Id: 7}", await Unary(Options(), new ResultSet { Metadata = Columns("Id"), Rows = { Row("7") }, Stats = new ResultSetStats { RowCountExact = 1 } }));
    }

    // ─── A value in more than one message ────────────────────

    private static readonly PartialResultSet[] Split =
    [
        Message(Columns("Id", "Name"), true, Text("1"), Text("Ann"), Text("2"), Text("Bob")),
        Message(null, false, Text("by"), Text("3"), Text("Cy"))
    ];

    [Fact]
    public async Task A_value_split_over_two_messages_is_one_value()
    {
        // Counted as two, it put each value behind it in the column before its own, and the last of them in a row that is not there.
        Assert.Equal("3 rows [Id, Name]\n{Id: 1, Name: Ann}\n{Id: 2, Name: Bobby}\n{Id: 3, Name: Cy}", await Streamed(Options(), Split));
        Assert.Equal("3 rows [Id, Name]", await Streamed(Options(SpannerTrackingVerbosity.Summarised), Split));
        Assert.Equal("3 rows", await Streamed(Options() with { ResponseDetail = SpannerResponseDetail.RowCountOnly }, Split));
    }

    [Fact]
    public async Task One_split_over_many_messages_is_one_and_so_is_one_in_the_last_row()
    {
        Assert.Equal("2 rows [Id, Name]\n{Id: 1, Name: abcde}\n{Id: 2, Name: fgh}", await Streamed(Options(),
            Message(Columns("Id", "Name"), true, Text("1"), Text("a")), Message(null, true, Text("b")), Message(null, true, Text("cd")), Message(null, true, Text("e"), Text("2"), Text("f")), Message(null, false, Text("gh"))));

        // Past the rows the note lists, where no value is kept, the count is still right.
        Assert.Equal("3 rows [Id, Name]\n{Id: 1, Name: Ann}\n... (2 more)", await Streamed(Options() with { MaxResponseRows = 1 }, Split));
    }

    /// <summary>A text of 10 MB in 640 pieces, of which a note shows 500 characters: joined whole, each piece was a copy of all before it, and the note took as long as the client.</summary>
    [Fact]
    public void A_text_in_many_pieces_is_kept_as_far_as_it_is_shown()
    {
        var (rows, piece) = (new SpannerRowCollector(10), Text(new string('x', 16_384)));
        rows.Add(Message(Columns("Id", "Body", "Kind"), true, Text("1"), Text("begins ")));

        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 640; i++)
            rows.Add(Message(null, true, piece));
        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 2_000_000);

        rows.Add(Message(null, false, Text(" ends"), Text("note")));
        Assert.Equal($"1 row [Id, Body, Kind]\n{{Id: 1, Body: begins {new string('x', 493)}... ({7 + 640 * 16_384 + 5} chars), Kind: note}}", rows.Format(SpannerResponseDetail.FullRows));
    }

    /// <summary>A stream that broke off is read on from there by another call, in the middle of a row or of a value: its values are under no column that it says.</summary>
    [Fact]
    public async Task A_stream_read_on_from_where_it_broke_off_lists_no_rows()
    {
        foreach (var request in (IMessage[])[new ExecuteSqlRequest { Sql = "SELECT Id, Name FROM T", ResumeToken = ByteString.CopyFromUtf8("t") }, new ReadRequest { Table = "T", ResumeToken = ByteString.CopyFromUtf8("t") }])
        {
            if (request is ExecuteSqlRequest sql)
                await Stream(new SpannerTrackingInterceptor(Options()), "ExecuteStreamingSql", sql, Message(Columns("Id", "Name"), false, Text("by"), Text("3"), Text("Cy")));
            else
                await Stream(new SpannerTrackingInterceptor(Options()), "StreamingRead", (ReadRequest)request, Message(Columns("Id", "Name"), false, Text("by"), Text("3"), Text("Cy")));
            Assert.Equal("3 values, read on from where a stream broke off", Response().Content);
        }

        // What a statement changed is said at its end, wherever it was read on from.
        await Stream(new SpannerTrackingInterceptor(Options()), "ExecuteStreamingSql", new ExecuteSqlRequest { Sql = "UPDATE T SET A = 1", ResumeToken = ByteString.CopyFromUtf8("t") }, new PartialResultSet { Stats = Stats("3") });
        Assert.Equal("3 rows affected", Response().Content);
    }

    /// <summary>With a multiplexed session the server can ask for the commit again, and the client makes it: what is answered with a token is not committed.</summary>
    [Fact]
    public async Task A_commit_that_is_to_be_made_again_is_not_committed_yet()
    {
        var token = CommitResponse.Descriptor.FindFieldByName("precommit_token");
        Assert.SkipWhen(token is null, "The client at the package's floor knows no such answer.");
        var answer = new CommitResponse();
        token!.Accessor.SetValue(answer, Activator.CreateInstance(token.MessageType.ClrType)!);

        await SpannerRequests.Unary(new SpannerTrackingInterceptor(Options()), "Commit", Inserts(1), answer);

        Assert.Equal("Not committed yet: the client commits again", Response().Content);
    }

    [Fact]
    public async Task A_split_list_is_joined_as_the_protocol_says()
    {
        static Value List(params Value[] items) => Value.ForList(items);

        // The last text of the one and the first of the other are one text, a number or a null is whole, and so within a list in a list.
        Assert.Equal("1 row [Tags]\n{Tags: [red, blue, green]}", await Streamed(Options(), Message(Columns("Tags"), true, List(Text("red"), Text("bl"))), Message(null, false, List(Text("ue"), Text("green")))));
        Assert.Equal("1 row [N]\n{N: [1, 2, 3]}", await Streamed(Options(), Message(Columns("N"), true, List(Value.ForNumber(1), Value.ForNumber(2))), Message(null, false, List(Value.ForNumber(3)))));
        Assert.Equal("1 row [N]\n{N: [1, null, 3]}", await Streamed(Options(), Message(Columns("N"), true, List(Text("1"))), Message(null, false, List(Value.ForNull(), Text("3")))));
        Assert.Equal("1 row [S]\n{S: [a, [b, cd], e]}", await Streamed(Options(), Message(Columns("S"), true, List(Text("a"), List(Text("b"), Text("c")))), Message(null, false, List(List(Text("d")), Text("e")))));
        Assert.Equal("1 row [S]\n{S: {a: 12, b: 3}}", await Streamed(Options(), Message(Columns("S"), true, Value.ForStruct(Parameters(("a", Text("1"))))),
            Message(null, false, Value.ForStruct(Parameters(("a", Text("2")), ("b", Text("3")))))));
    }

    /// <summary>
    /// The client joins the pieces as well, within the first message's own object, which Kronikol was handed too. Joined when the stream has
    /// ended, from the messages kept, the tail of the value is in it twice: no emulator shows it, as the client hands messages on one by one only
    /// where they carry resume tokens.
    /// </summary>
    [Fact]
    public async Task A_value_the_client_has_joined_by_then_is_in_the_note_once()
    {
        var sent = Split.Select(message => message.Clone()).ToArray();
        var interceptor = new SpannerTrackingInterceptor(Options());
        using var call = interceptor.AsyncServerStreamingCall(Statement, Context<ExecuteSqlRequest, PartialResultSet>("ExecuteStreamingSql", MethodType.ServerStreaming), (_, _) =>
            new AsyncServerStreamingCall<PartialResultSet>(new FromServer(sent), Task.FromResult(new Metadata()), () => Status.DefaultSuccess, () => [], () => { }));

        Value? open = null;
        while (await call.ResponseStream.MoveNext(TestContext.Current.CancellationToken))
        {
            var message = call.ResponseStream.Current;
            if (open is not null)
                open.StringValue += message.Values[0].StringValue;
            open = message.ChunkedValue ? message.Values[^1] : null;
        }

        Assert.Equal("3 rows [Id, Name]\n{Id: 1, Name: Ann}\n{Id: 2, Name: Bobby}\n{Id: 3, Name: Cy}", Response().Content);
        // And what the application read is what it joined, no more.
        Assert.Equal("Bobby", sent[0].Values[^1].StringValue);
    }

    [Fact]
    public async Task The_messages_reach_the_application_as_the_server_sent_them()
    {
        PartialResultSet[] messages =
        [
            Message(Columns("Id", "Tags"), true, Text("1"), Value.ForList(Text("re"))), Message(null, true, Value.ForList(Text("d"), Text("bl"))),
            Message(null, false, Value.ForList(Text("ue"))), new PartialResultSet { Stats = new ResultSetStats { RowCountExact = 4 }, ResumeToken = ByteString.CopyFromUtf8("t") }
        ];
        var sent = messages.Select(message => message.Clone()).ToArray();

        var read = await Stream(new SpannerTrackingInterceptor(Options()), "ExecuteStreamingSql", Statement, messages);

        Assert.Equal(messages.Length, read.Count);
        Assert.All(read.Zip(messages), pair => Assert.Same(pair.Second, pair.First));
        Assert.Equal(sent, read);
        Assert.Equal("1 row [Id, Tags]\n{Id: 1, Tags: [red, blue]}", Response().Content);
    }

    private sealed class FromServer(PartialResultSet[] messages) : IAsyncStreamReader<PartialResultSet>
    {
        private int _at = -1;
        public PartialResultSet Current => messages[_at];
        public Task<bool> MoveNext(CancellationToken cancellationToken) => Task.FromResult(++_at < messages.Length);
    }

    [Fact]
    public async Task Rows_that_cannot_be_read_leave_the_stream_as_it_is_and_the_answer_without_a_note()
    {
        var (service, component) = ("Spanner-" + Guid.NewGuid().ToString("N")[..8], "");
        var tracker = new SpannerTracker(Options() with { ServiceName = service });
        component = tracker.ComponentName;
        try
        {
            var operation = new SpannerOperationInfo(SpannerOperation.Query, "Orders");
            var (request, trace) = tracker.LogRequestOf(operation, Statement);
            var stream = new TrackingAsyncStreamReader<PartialResultSet>(new FromServer(Split), tracker, Options(), operation, request, trace, new Broken());

            var read = 0;
            while (await stream.MoveNext(TestContext.Current.CancellationToken))
                Assert.Same(Split[read++], stream.Current);

            Assert.Equal(2, read);
            Assert.Null(Response().Content);
            Assert.Null(Response().StatusCode);
            Assert.Contains("could not write what a call carried: FormatException", Assert.Single(ProcessDiagnostics.Entries, e => e.Message.StartsWith(component, StringComparison.Ordinal)).Message, StringComparison.Ordinal);
        }
        finally
        {
            ProcessDiagnostics.Remove(SqlCaptureFailure.KeyForContent(component));
        }
    }

    // It fails on the second message: what it made of the first is no answer either.
    private sealed class Broken() : SpannerRowCollector(10)
    {
        private bool _read;

        internal override void Add(PartialResultSet message)
        {
            if (_read)
                throw new FormatException("a row of no shape");
            base.Add(message);
            _read = true;
        }
    }

    // ─── What a row shows ────────────────────────────────────

    [Fact]
    public async Task A_row_read_back_reads_as_the_row_written()
    {
        // The values of the plan's first request, in the message that would answer a read of them: one writer for both.
        var written = First<CommitRequest>().Mutations[0].Insert;
        var answer = new ResultSet { Metadata = Columns([.. written.Columns]), Rows = { written.Values } };
        var row = SpannerRequestFormatter.Format(First<CommitRequest>(), 10)!["INSERT Everything\n".Length..];

        Assert.Equal(row, await Unary(Options(), answer));
        Assert.Contains("Tags: [red, blue], Nums: [1, null, 3], Missing: null}", row, StringComparison.Ordinal);
        Assert.Equal($"1 row [{string.Join(", ", written.Columns)}]\n{row}", await Streamed(Options(), Message(answer.Metadata, false, [.. written.Values[0].Values])));
    }

    [Fact]
    public async Task The_rows_end_in_one_line_break_on_every_machine_and_a_cut_leaves_whole_characters()
    {
        var answer = new ResultSet { Metadata = Columns("A"), Rows = { Row("x"), Row(new string('y', 499) + "😀"), Row("z") } };

        Assert.Equal($"{{A: x}}\n{{A: {new string('y', 499)}... (501 chars)}}\n... (1 more rows not shown)", await Unary(Options() with { MaxResponseRows = 2 }, answer));
    }

    // ─── What stays as it was ────────────────────────────────

    [Fact]
    public async Task The_layouts_are_what_they_were()
    {
        string[] many = [.. Enumerable.Range(1, 25).Select(i => $"C{i}")];
        var (first, more) = (string.Join(", ", many.Take(20)), "... (+5 more)");

        // Rows by themselves through the unary call, and under their number and columns through the streamed one.
        Assert.Equal("{Id: 1}\n{Id: 2}", await Unary(Options(), new ResultSet { Metadata = Columns("Id"), Rows = { Row("1"), Row("2") } }));
        Assert.Equal("0 rows [Id]", await Unary(Options(), new ResultSet { Metadata = Columns("Id") }));
        Assert.Equal($"1 row [{first} {more}]", await Unary(Options() with { MaxResponseRows = 0 }, new ResultSet { Metadata = Columns(many), Rows = { Row(many) } }));
        Assert.Equal("0 rows [Id]", await Streamed(Options(), Message(Columns("Id"), false)));
        Assert.Equal($"0 rows [{first} {more}]", await Streamed(Options(), Message(Columns(many), false)));
        Assert.Equal("2 rows [Id]\n{Id: 1}\n... (1 more)", await Streamed(Options() with { MaxResponseRows = 1 }, Message(Columns("Id"), false, Text("1"), Text("2"))));
        // As many as are shown leave none to count.
        Assert.Equal("2 rows [Id]\n{Id: 1}\n{Id: 2}", await Streamed(Options() with { MaxResponseRows = 2 }, Message(Columns("Id"), false, Text("1"), Text("2"))));
        Assert.Equal("{Id: 1}\n{Id: 2}", await Unary(Options() with { MaxResponseRows = 2 }, new ResultSet { Metadata = Columns("Id"), Rows = { Row("1"), Row("2") } }));

        // A stream that ends with nothing in it has no note, as one of another kind has none.
        Assert.Null(await Streamed(Options()));
        Assert.Null(await Streamed(Options() with { LogResponseContent = false }, Split));
        Assert.Null(SpannerResponseFormatter.FormatPartialResultSets([], SpannerResponseDetail.FullRows, 10));
        // Values that no message named a column for.
        Assert.Equal("2 rows\n{col0: 1}\n{col0: 2}", SpannerResponseFormatter.FormatPartialResultSets([Message(null, false, Text("1"), Text("2"))], SpannerResponseDetail.FullRows, 10));
    }

    // ─── Whose answer it is ──────────────────────────────────

    /// <summary>A call is its test's from its request on, however the answer comes: as the SQL trackers have it since #232.</summary>
    [Fact]
    public async Task An_answer_answers_its_request_in_a_phase_the_tracker_leaves_out_and_on_a_flow_of_no_test()
    {
        try
        {
            TestPhaseContext.Current = TestPhase.Setup;
            await AnsweredAfter(Options() with { TrackDuringAction = false }, () => TestPhaseContext.Current = TestPhase.Action);

            var (request, response) = Pair();
            Assert.Equal(TestPhase.Setup, response.Phase);
            Assert.Equal(request.Phase, response.Phase);
        }
        finally
        {
            TestPhaseContext.Reset();
        }

        string? who = _test;
        await AnsweredAfter(new SpannerTrackingOptions { CurrentTestInfoFetcher = () => who is null ? throw new InvalidOperationException("no test here") : ("An answer", who) }, () => who = null);
        Assert.Equal(_test, Pair().Response.TestId);

        // And what is left out of a run stays out: neither half of it is there.
        var before = RequestResponseLogger.RequestAndResponseLogs.Count(l => l.TestId == _test);
        await AnsweredAfter(Options() with { ExcludedOperations = [SpannerOperation.Insert] }, () => { });
        Assert.Equal(before, RequestResponseLogger.RequestAndResponseLogs.Count(l => l.TestId == _test));
    }

    private (RequestResponseLog Request, RequestResponseLog Response) Pair()
    {
        var logs = RequestResponseLogger.RequestAndResponseLogs.Where(l => l.TestId == _test).ToArray();
        var request = logs.Last(l => l.Type == RequestResponseType.Request);
        return (request, Assert.Single(logs, l => l.Type == RequestResponseType.Response && l.RequestResponseId == request.RequestResponseId));
    }

    /// <summary>
    /// A failure that came where the tracker records nothing was dropped with its answer until 14, so its call had none for the rules before. Recorded, it
    /// is a call with a status, and a suite's history would read each as changed by the upgrade.
    /// </summary>
    [Fact]
    public async Task A_failure_that_was_dropped_then_is_none_to_the_rules_before_14()
    {
        string? who = _test;
        var failed = new RpcException(new Status(StatusCode.Cancelled, "the request was aborted"));
        async Task Fails(SpannerTrackingOptions options, Action meanwhile) => Assert.Same(failed, await Assert.ThrowsAsync<RpcException>(() => AnsweredAfter(options, meanwhile, failed)));
        IEnumerable<(int, string)> Lines() => InteractionShape.KeptVersions.Select(rule => (rule, InteractionShape.Calls([Pair().Request, Pair().Response], null, rule).Single().ToString()));
        const string call = "Caller>Spanner INSERT INTO Orders /Orders INSERT Orders ";
        var moving = new SpannerTrackingOptions { CurrentTestInfoFetcher = () => who is null ? throw new InvalidOperationException("no test here") : ("An answer", who) };
        try
        {
            foreach (var (options, meanwhile) in new (SpannerTrackingOptions, Action)[]
            {
                (Options() with { TrackDuringAction = false }, () => TestPhaseContext.Current = TestPhase.Action), (moving, () => who = null), (moving, () => who = "another test")
            })
            {
                (who, TestPhaseContext.Current) = (_test, TestPhase.Setup);
                await Fails(options, meanwhile);

                Assert.Equal("Error", Pair().Response.StatusCode?.Value);
                Assert.Equal(InteractionShape.KeptVersions.Select(rule => (rule, call + (rule < 14 ? "-" : "Error"))), Lines());
            }

            // One that came where its request did was recorded then as it is now.
            (who, TestPhaseContext.Current) = (_test, TestPhase.Setup);
            await Fails(moving, () => { });
            Assert.Equal(InteractionShape.KeptVersions.Select(rule => (rule, call + "Error")), Lines());
        }
        finally
        {
            TestPhaseContext.Reset();
        }
    }

    /// <summary>A suite leaves a phase out to keep what its calls carry out of its report. An answer that comes in one is its request's still, and as full as that phase has its notes.</summary>
    [Fact]
    public async Task An_answer_that_comes_in_a_phase_left_out_is_as_full_as_its_request()
    {
        PartialResultSet rows = Message(Columns("Id", "Email"), false, Text("7"), Text("ann@example.com"));
        async Task<RequestResponseLog> ReadLater(SpannerTrackingOptions options, TestPhase from, TestPhase to)
        {
            TestPhaseContext.Current = from;
            using var call = new SpannerTrackingInterceptor(options).AsyncServerStreamingCall(Statement, Context<ExecuteSqlRequest, PartialResultSet>("ExecuteStreamingSql", MethodType.ServerStreaming),
                (_, _) => new AsyncServerStreamingCall<PartialResultSet>(new FromServer([rows]), Task.FromResult(new Metadata()), () => Status.DefaultSuccess, () => [], () => { }));
            TestPhaseContext.Current = to;
            while (await call.ResponseStream.MoveNext(TestContext.Current.CancellationToken)) { }
            return Pair().Response;
        }
        try
        {
            var options = Options() with { SetupVerbosity = SpannerTrackingVerbosity.Summarised, TrackDuringAction = false };
            Assert.Equal((TestPhase.Setup, "1 row [Id, Email]"), (await ReadLater(options, TestPhase.Setup, TestPhase.Action)) is var late ? (late.Phase, late.Content) : default);
            // Where the phase it comes in is tracked, that one says how full it is.
            Assert.Equal("1 row [Id, Email]\n{Id: 7, Email: ann@example.com}", (await ReadLater(options with { TrackDuringAction = true }, TestPhase.Setup, TestPhase.Action)).Content);

            // Of a request that can be drawn in either phase, both.
            var either = await ReadLater(Options(SpannerTrackingVerbosity.Summarised) with { ActionVerbosity = SpannerTrackingVerbosity.Detailed, TrackDuringSetup = false }, TestPhase.Unknown, TestPhase.Setup);
            Assert.Equal(("1 row [Id, Email]", "1 row [Id, Email]", "1 row [Id, Email]\n{Id: 7, Email: ann@example.com}"), (either.Content, either.SetupVariant?.Content, either.ActionVariant?.Content));
        }
        finally
        {
            TestPhaseContext.Reset();
        }
    }

    private static async Task AnsweredAfter(SpannerTrackingOptions options, Action meanwhile, Exception? failure = null)
    {
        async Task<CommitResponse> Answer()
        {
            await Task.Yield();
            return failure is null ? new CommitResponse() : throw failure;
        }

        var answer = Answer();
        var call = new SpannerTrackingInterceptor(options).AsyncUnaryCall(Inserts(1), Context<CommitRequest, CommitResponse>("Commit", MethodType.Unary), (_, _) =>
        {
            meanwhile();
            return new AsyncUnaryCall<CommitResponse>(answer, Task.FromResult(new Metadata()), () => Status.DefaultSuccess, () => [], () => { });
        });
        await call.ResponseAsync;
    }

    // ─── The server observer ─────────────────────────────────

    private (Action<string, IMessage, DateTimeOffset> OnRequest, Action<string, IMessage, IMessage?, TimeSpan, StatusCode?, DateTimeOffset> OnResponse) Observers(SpannerTrackingOptions? options = null) =>
        SpannerTracker.CreateServerObservers(new SpannerTracker(options ?? Options()));

    private object? StatusOf(string sql)
    {
        var request = RequestResponseLogger.RequestAndResponseLogs.Last(l => l.TestId == _test && l.Type == RequestResponseType.Request && l.Content == sql);
        return Assert.Single(RequestResponseLogger.RequestAndResponseLogs, l => l.TestId == _test && l.Type == RequestResponseType.Response && l.RequestResponseId == request.RequestResponseId).StatusCode?.Value;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void An_observed_answer_is_its_own_requests_whichever_comes_first(bool sameObject)
    {
        // Found by the method's name alone, the failure of the one went to the other in about one of two (#252).
        for (var i = 0; i < 100; i++)
        {
            var (onRequest, onResponse) = Observers();
            ExecuteSqlRequest first = new() { Sql = $"SELECT * FROM First{i}" }, second = new() { Sql = $"SELECT * FROM Second{i}" };
            onRequest("ExecuteSql", first, DateTimeOffset.UtcNow);
            onRequest("ExecuteSql", second, DateTimeOffset.UtcNow);

            // A server can hand on the message it was sent, or one of its own that says the same.
            onResponse("ExecuteSql", sameObject ? second : second.Clone(), null, TimeSpan.Zero, StatusCode.NotFound, DateTimeOffset.UtcNow);
            onResponse("ExecuteSql", sameObject ? first : first.Clone(), new ResultSet(), TimeSpan.Zero, StatusCode.OK, DateTimeOffset.UtcNow);

            Assert.Null(StatusOf(first.Sql));
            Assert.Equal("Error", StatusOf(second.Sql));
        }
    }

    [Fact]
    public void Two_calls_that_say_the_same_are_answered_each_by_its_own()
    {
        var (onRequest, onResponse) = Observers();
        ExecuteSqlRequest one = new() { Sql = "SELECT 1" }, other = one.Clone();
        onRequest("ExecuteSql", one, DateTimeOffset.UtcNow);
        onRequest("ExecuteSql", other, DateTimeOffset.UtcNow);

        onResponse("ExecuteSql", other, null, TimeSpan.Zero, StatusCode.Aborted, DateTimeOffset.UtcNow);
        onResponse("ExecuteSql", one, new ResultSet(), TimeSpan.Zero, StatusCode.OK, DateTimeOffset.UtcNow);

        var logs = RequestResponseLogger.RequestAndResponseLogs.Where(l => l.TestId == _test).ToArray();
        object?[] statuses = [.. logs.Where(l => l.Type == RequestResponseType.Request).Select(r => logs.Single(l => l.Type == RequestResponseType.Response && l.RequestResponseId == r.RequestResponseId).StatusCode?.Value)];
        Assert.Equal([null, "Error"], statuses);
    }

    /// <summary>A server that hands on a copy says by the method and the time which call it answers: two that say the same were told apart by neither.</summary>
    [Fact]
    public void A_copy_is_told_by_its_method_and_then_by_when_it_was_sent()
    {
        var (onRequest, onResponse) = Observers();
        var (statement, start) = (new ExecuteSqlRequest { Sql = "SELECT 1" }, DateTimeOffset.UtcNow);
        (string Method, int At)[] calls = [("ExecuteSql", 0), ("ExecuteStreamingSql", 1), ("ExecuteSql", 2), ("ExecuteSql", 3)];
        foreach (var (method, at) in calls)
            onRequest(method, statement.Clone(), start.AddSeconds(at));

        // Each took long enough for another to have been sent since, and they are answered from the last.
        foreach (var (method, at) in calls.Reverse())
            onResponse(method, statement.Clone(), null, TimeSpan.FromSeconds(10 - at), at is 1 or 2 ? StatusCode.Aborted : StatusCode.OK, start.AddSeconds(10));

        var logs = RequestResponseLogger.RequestAndResponseLogs.Where(l => l.TestId == _test).ToArray();
        object?[] statuses = [.. logs.Where(l => l.Type == RequestResponseType.Request).Select(r => logs.Single(l => l.Type == RequestResponseType.Response && l.RequestResponseId == r.RequestResponseId).StatusCode?.Value)];
        Assert.Equal([null, "Error", "Error", null], statuses);
    }

    /// <summary>A request that is never answered is held for the answer, and not without end: a server has few calls in flight, and a message can be large.</summary>
    [Fact]
    public void Requests_that_are_never_answered_are_let_go_of()
    {
        var (onRequest, onResponse) = Observers(Options() with { ExcludedOperations = [SpannerOperation.Delete] });
        WeakReference First()
        {
            var left = new ExecuteSqlRequest { Sql = "DELETE FROM Orders WHERE TRUE" };
            onRequest("ExecuteSql", left, DateTimeOffset.UtcNow);
            return new WeakReference(left);
        }
        var first = First();
        for (var i = 0; i < 1_000; i++)
            onRequest("ExecuteSql", new ExecuteSqlRequest { Sql = $"DELETE FROM T{i} WHERE TRUE" }, DateTimeOffset.UtcNow);
        var last = new ExecuteSqlRequest { Sql = "SELECT 1" };
        onRequest("ExecuteSql", last, DateTimeOffset.UtcNow);

        GC.Collect();
        Assert.False(first.IsAlive);
        onResponse("ExecuteSql", last, new ResultSet(), TimeSpan.Zero, StatusCode.OK, DateTimeOffset.UtcNow);
        Assert.Null(StatusOf("SELECT 1"));
    }

    [Fact]
    public void A_call_made_again_is_answered_again()
    {
        var (onRequest, onResponse) = Observers();
        // In one tick of the clock, so that only the first having been answered tells the second from it.
        var (statement, at) = (new ExecuteSqlRequest { Sql = "SELECT 1" }, DateTimeOffset.UtcNow);
        foreach (var status in (StatusCode[])[StatusCode.OK, StatusCode.Aborted])
        {
            onRequest("ExecuteSql", statement.Clone(), at);
            onResponse("ExecuteSql", statement.Clone(), new ResultSet(), TimeSpan.Zero, status, at);
        }

        var logs = RequestResponseLogger.RequestAndResponseLogs.Where(l => l.TestId == _test).ToArray();
        object?[] statuses = [.. logs.Where(l => l.Type == RequestResponseType.Request).Select(r => logs.Single(l => l.Type == RequestResponseType.Response && l.RequestResponseId == r.RequestResponseId).StatusCode?.Value)];
        Assert.Equal([null, "Error"], statuses);
    }

    [Fact]
    public void The_answer_of_a_call_left_out_is_nobody_elses()
    {
        var (onRequest, onResponse) = Observers(Options() with { ExcludedOperations = [SpannerOperation.Delete] });
        ExecuteSqlRequest kept = new() { Sql = "SELECT * FROM Orders" }, left = new() { Sql = "DELETE FROM Orders WHERE TRUE" };
        onRequest("ExecuteSql", left, DateTimeOffset.UtcNow);
        onRequest("ExecuteSql", kept, DateTimeOffset.UtcNow);

        onResponse("ExecuteSql", left, null, TimeSpan.Zero, StatusCode.NotFound, DateTimeOffset.UtcNow);

        // And one that was made where no test was, and answered where one is.
        string? who = null;
        var (made, answered) = Observers(new SpannerTrackingOptions { CurrentTestInfoFetcher = () => who is null ? throw new InvalidOperationException("no test here") : ("An answer", who) });
        made("ExecuteSql", left, DateTimeOffset.UtcNow);
        who = _test;
        answered("ExecuteSql", left, null, TimeSpan.Zero, StatusCode.NotFound, DateTimeOffset.UtcNow);

        Assert.DoesNotContain(RequestResponseLogger.RequestAndResponseLogs, l => l.TestId == _test && l.Type == RequestResponseType.Response);
        onResponse("ExecuteSql", kept, new ResultSet(), TimeSpan.Zero, StatusCode.OK, DateTimeOffset.UtcNow);
        Assert.Null(StatusOf(kept.Sql));
    }

    [Fact]
    public void An_answer_whose_request_was_not_seen_stands_by_itself()
    {
        var (_, onResponse) = Observers();

        onResponse("ExecuteSql", new ExecuteSqlRequest { Sql = "SELECT 1" }, null, TimeSpan.Zero, StatusCode.NotFound, DateTimeOffset.UtcNow);

        Assert.Equal("Error", Assert.Single(RequestResponseLogger.RequestAndResponseLogs, l => l.TestId == _test).StatusCode?.Value);
    }
}
