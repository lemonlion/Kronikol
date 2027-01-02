using System.Text.Json;
using Google.Cloud.Spanner.V1;
using Google.Protobuf;
using Google.Protobuf.WellKnownTypes;
using Grpc.Core;
using Grpc.Core.Interceptors;
using Kronikol.Extensions.Spanner;
using Kronikol.History;
using Kronikol.Tracking;

namespace Kronikol.Tests.Spanner;

/// <summary>
/// What the real client sends, and one way to hand it to each route that records it (#203, plans/SPANNER_REQUEST_VALUES_PLAN.md).
/// </summary>
internal static class SpannerRequests
{
    /// <summary>
    /// The requests Google.Cloud.Spanner.Data 5.12.0 and the EF Core provider 4.0.0 sent in the plan's probe, each from its own bytes, so
    /// that no fact here is written against a message no client makes. The plan's harness has how they were taken
    /// (<c>results/requests.ndjson</c>, which has the same requests as JSON, to read).
    /// </summary>
    public static IReadOnlyList<(string Method, IMessage Request)> Sent { get; } = Read();

    private static (string, IMessage)[] Read()
    {
        using var reader = new StreamReader(typeof(SpannerRequests).Assembly.GetManifestResourceStream("RealClientRequests.ndjson")!);
        return reader.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line =>
        {
            using var sent = JsonDocument.Parse(line);
            var type = SpannerReflection.Descriptor.MessageTypes.Single(m => m.Name == sent.RootElement.GetProperty("type").GetString());
            return (sent.RootElement.GetProperty("method").GetString()!, type.Parser.ParseFrom(sent.RootElement.GetProperty("bytes").GetBytesFromBase64()));
        }).ToArray();
    }

    /// <summary>The first request of a kind that the client sent and that <paramref name="which"/> is true of.</summary>
    public static T First<T>(Func<T, bool>? which = null) where T : IMessage => Sent.Select(s => s.Request).OfType<T>().First(which ?? (_ => true));

    /// <summary>A commit of one insert a row, as EF Core sends them.</summary>
    public static CommitRequest Inserts(int rows, string table = "Orders", Func<int, string>? status = null)
    {
        var commit = new CommitRequest { Session = Session };
        for (var i = 0; i < rows; i++)
            commit.Mutations.Add(new Mutation
            {
                Insert = new Mutation.Types.Write { Table = table, Columns = { "OrderId", "Status" }, Values = { Row($"{i}", status?.Invoke(i) ?? "new") } }
            });
        return commit;
    }

    public static ListValue Row(params string?[] values) =>
        new() { Values = { values.Select(value => value is null ? Value.ForNull() : Value.ForString(value)) } };

    public static Struct Parameters(params (string Name, Value Value)[] parameters)
    {
        var sent = new Struct();
        foreach (var (name, value) in parameters)
            sent.Fields[name] = value;
        return sent;
    }

    private const string Session = "projects/p/instances/i/databases/orders-db/sessions/s";

    // ─── The routes ──────────────────────────────────────────

    /// <summary>The routes a request's message takes into a report.</summary>
    public static readonly string[] Routes = ["interceptor", "interceptor, streamed", "server observer"];

    /// <summary>The gRPC method of a request, and of the streamed call that carries the same one where there is such a call.</summary>
    public static string MethodOf(IMessage request, bool streamed = false) => request switch
    {
        ExecuteSqlRequest => streamed ? "ExecuteStreamingSql" : "ExecuteSql",
        ReadRequest => streamed ? "StreamingRead" : "Read",
        ExecuteBatchDmlRequest => "ExecuteBatchDml",
        CommitRequest => "Commit",
        _ => throw new ArgumentOutOfRangeException(nameof(request), request.GetType().Name)
    };

    /// <summary>Whether a request can take a route: a commit and a batch have no streamed call.</summary>
    public static bool Takes(string route, IMessage request) => route != "interceptor, streamed" || request is ExecuteSqlRequest or ReadRequest;

    /// <summary>Sends <paramref name="request"/> down <paramref name="route"/> and gives back what was recorded of it.</summary>
    public static async Task<RequestResponseLog> Record(string route, SpannerTrackingOptions options, IMessage request)
    {
        var test = Guid.NewGuid().ToString();
        var asked = options with { CurrentTestInfoFetcher = () => ("A request", test) };
        if (route == "server observer")
            SpannerTracker.CreateServerObservers(new SpannerTracker(asked)).OnRequest(MethodOf(request), request, DateTimeOffset.UtcNow);
        else
            await Send(new SpannerTrackingInterceptor(asked), request, route == "interceptor, streamed");
        return Assert.Single(RequestResponseLogger.RequestAndResponseLogs, l => l.TestId == test && l.Type == RequestResponseType.Request);
    }

    /// <summary>Makes the call the request is for through an interceptor, over a server that answers it with nothing in it, and reads the answer.</summary>
    public static async Task Send(SpannerTrackingInterceptor interceptor, IMessage request, bool streamed = false)
    {
        switch (request)
        {
            case ExecuteSqlRequest sql when streamed: await Stream(interceptor, MethodOf(sql, streamed: true), sql); break;
            case ReadRequest read when streamed: await Stream(interceptor, MethodOf(read, streamed: true), read); break;
            case ExecuteSqlRequest sql: await Unary(interceptor, MethodOf(sql), sql, new ResultSet()); break;
            case ReadRequest read: await Unary(interceptor, MethodOf(read), read, new ResultSet()); break;
            case ExecuteBatchDmlRequest batch: await Unary(interceptor, MethodOf(batch), batch, new ExecuteBatchDmlResponse()); break;
            case CommitRequest commit: await Unary(interceptor, MethodOf(commit), commit, new CommitResponse()); break;
            default: throw new ArgumentOutOfRangeException(nameof(request), request.GetType().Name);
        }
    }

    public static Task<TResponse> Unary<TRequest, TResponse>(SpannerTrackingInterceptor interceptor, string method, TRequest request, TResponse answer)
        where TRequest : class, IMessage where TResponse : class, IMessage =>
        interceptor.AsyncUnaryCall(request, Context<TRequest, TResponse>(method, MethodType.Unary), (_, _) => new AsyncUnaryCall<TResponse>(
            Task.FromResult(answer), Task.FromResult(new Metadata()), () => Status.DefaultSuccess, () => [], () => { })).ResponseAsync;

    public static async Task<List<PartialResultSet>> Stream<TRequest>(SpannerTrackingInterceptor interceptor, string method, TRequest request, params PartialResultSet[] messages)
        where TRequest : class, IMessage
    {
        using var call = interceptor.AsyncServerStreamingCall(request, Context<TRequest, PartialResultSet>(method, MethodType.ServerStreaming), (_, _) =>
            new AsyncServerStreamingCall<PartialResultSet>(new Messages(messages), Task.FromResult(new Metadata()), () => Status.DefaultSuccess, () => [], () => { }));
        var read = new List<PartialResultSet>();
        while (await call.ResponseStream.MoveNext(CancellationToken.None))
            read.Add(call.ResponseStream.Current);
        return read;
    }

    public static ClientInterceptorContext<TRequest, TResponse> Context<TRequest, TResponse>(string method, MethodType type)
        where TRequest : class, IMessage where TResponse : class, IMessage =>
        new(new Method<TRequest, TResponse>(type, "google.spanner.v1.Spanner", method,
            Marshallers.Create<TRequest>(m => m.ToByteArray(), _ => default!), Marshallers.Create<TResponse>(m => m.ToByteArray(), _ => default!)), null, new CallOptions());

    private sealed class Messages(PartialResultSet[] messages) : IAsyncStreamReader<PartialResultSet>
    {
        private int _at = -1;
        public PartialResultSet Current => messages[_at];
        public Task<bool> MoveNext(CancellationToken cancellationToken) => Task.FromResult(++_at < messages.Length);
    }

    // ─── What 5.45.4 wrote ───────────────────────────────────

    /// <summary>
    /// A request's note as 5.45.4 wrote it, kept here as it was: what <c>MaxRequestRows = 0</c> writes still, and what the first line of every
    /// note is held to.
    /// </summary>
    public static string? NoteBefore(IMessage request) => request switch
    {
        ExecuteSqlRequest statement => statement.Sql,
        ExecuteBatchDmlRequest batch => string.Join("\n", batch.Statements.Select(s => s.Sql)),
        ReadRequest read => $"Read table: {read.Table}",
        CommitRequest { Mutations.Count: 0 } => "Commit (no mutations)",
        CommitRequest commit => string.Join("; ", commit.Mutations.Select(NameBefore)),
        _ => null
    };

    public static string NameBefore(Mutation m) => m.OperationCase switch
    {
        Mutation.OperationOneofCase.Insert => $"INSERT {m.Insert.Table}",
        Mutation.OperationOneofCase.Update => $"UPDATE {m.Update.Table}",
        Mutation.OperationOneofCase.InsertOrUpdate => $"UPSERT {m.InsertOrUpdate.Table}",
        Mutation.OperationOneofCase.Replace => $"REPLACE {m.Replace.Table}",
        Mutation.OperationOneofCase.Delete => $"DELETE {m.Delete.Table}",
        _ => "Unknown mutation"
    };

    /// <summary>What history knows a call with this note by, under each rule it still keeps.</summary>
    public static string[] Keys(string? note) => InteractionShape.KeptVersions.Select(version => $"{version}: " + Assert.Single(InteractionShape.Calls(
        [new RequestResponseLog("t", "t", "M", note, new Uri("spanner:///T"), [], "Spanner", "Api", RequestResponseType.Request, Guid.Empty, Guid.Empty, false, DependencyCategory: "Spanner")],
        null, version))).ToArray();
}
