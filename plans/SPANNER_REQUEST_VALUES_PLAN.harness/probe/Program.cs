// #203: what the real Google.Cloud.Spanner.Data client and the EF Core provider send, and what Kronikol records of it,
// at Detailed and at Raw. A recorder wraps Kronikol's interceptor, so each call prints the request as sent beside the
// note recorded. The server is Spanner.InMemoryEmulator, in this process: no Docker, no network.
//   dotnet run                       the published packages (KronikolVersion in the project)
//   dotnet run -p:OnBuild=true       this worktree's build
// An argument filters the steps: `dotnet run -- mutations ef`.
using System.Reflection;
using System.Text;
using Google.Api.Gax;
using Google.Cloud.Spanner.Data;
using Google.Cloud.Spanner.V1;
using Google.Protobuf;
using Grpc.Core;
using Grpc.Core.Interceptors;
using Kronikol.Extensions.Spanner;
using Kronikol.Tracking;
using Microsoft.EntityFrameworkCore;
using Spanner.InMemoryEmulator;
using Google.Cloud.EntityFrameworkCore.Spanner.Extensions;
using Data = Google.Cloud.Spanner.Data;

Console.OutputEncoding = Encoding.UTF8;
var filter = args;
#if PROTOTYPE
if (args is ["picture", var requests, var folder])
{
    Picture.Write(requests, Path.GetFullPath(folder));
    return;
}
if (args is ["offline", ..])
{
    Prototype.Offline(args.Length > 1 ? int.Parse(args[1]) : 40_000);
    return;
}
#endif
Environment.SetEnvironmentVariable("Logging__LogLevel__Default", "None");
Google.Cloud.EntityFrameworkCore.Spanner.Extensions.Internal.SpannerModelValidationConnectionProvider.Instance.EnableDatabaseModelValidation(false);
// Google's emulator when KRONIKOL_PROBE_EMULATOR names it (host:port), else the in-process server.
var official = Environment.GetEnvironmentVariable("KRONIKOL_PROBE_EMULATOR");
using var server = official is null ? new FakeSpannerServer() : null;
server?.Start();
Environment.SetEnvironmentVariable("SPANNER_EMULATOR_HOST", official ?? $"localhost:{server!.Port}");
var dataSource = server is not null
    ? new SpannerConnectionStringBuilder(server.ConnectionString).DataSource
    : await Schema.CreateOnEmulator();
if (server is not null)
    foreach (var ddl in Schema.Ddl)
        server.Database.ExecuteDdl(ddl);

string VersionOf(System.Type type) => type.Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "?";
Console.WriteLine($"# Kronikol.Extensions.Spanner {VersionOf(typeof(SpannerTracker))}, Kronikol {VersionOf(typeof(RequestResponseLogger))}");
Console.WriteLine($"# server: {(official is null ? "Spanner.InMemoryEmulator, in this process" : "Google's Cloud Spanner emulator at " + official)}");
Console.WriteLine($"# Google.Cloud.Spanner.Data {VersionOf(typeof(SpannerConnection)).Split('+')[0]}, EF Core provider {VersionOf(typeof(SpannerDbContextOptionsExtensions)).Split('+')[0]}, .NET {Environment.Version}");

foreach (var verbosity in new[] { SpannerTrackingVerbosity.Detailed, SpannerTrackingVerbosity.Raw })
{
    var testId = "probe-" + verbosity;
    var options = new SpannerTrackingOptions
    {
        Verbosity = verbosity,
        CallerName = "Orders API",
        CurrentTestInfoFetcher = () => ("probe " + verbosity, testId),
        ExcludedOperations = [SpannerOperation.CreateSession, SpannerOperation.DeleteSession, SpannerOperation.BeginTransaction],
    };
    var recorder = new Recorder(new SpannerTrackingInterceptor(options));
    var builder = new SpannerConnectionStringBuilder
    {
        DataSource = dataSource,
        EmulatorDetection = EmulatorDetection.EmulatorOnly,
        SessionPoolManager = SessionPoolManager.CreateWithSettings(new SessionPoolOptions(), new SpannerSettings { Interceptor = recorder }),
    };
    Console.WriteLine($"\n######## {verbosity}");
    var run = new Run(testId, recorder, filter);
    await using var connection = new SpannerConnection(builder);
    await connection.OpenAsync();
    var n = verbosity == SpannerTrackingVerbosity.Raw ? 100 : 0;

    await run.Step("mutations: an insert of every type", async () =>
    {
        var insert = connection.CreateInsertCommand("Everything");
        insert.Parameters.Add("Id", SpannerDbType.Int64, n + 1L);
        insert.Parameters.Add("Name", SpannerDbType.String, "Ann O'Neil, \"A\"\nsecond line");
        insert.Parameters.Add("Price", SpannerDbType.Numeric, SpannerNumeric.Parse("12.50"));
        insert.Parameters.Add("Ratio", SpannerDbType.Float64, 0.25);
        insert.Parameters.Add("NotNumber", SpannerDbType.Float64, double.NaN);
        insert.Parameters.Add("Active", SpannerDbType.Bool, true);
        insert.Parameters.Add("Born", SpannerDbType.Date, new DateTime(1990, 2, 3));
        insert.Parameters.Add("HappenedAt", SpannerDbType.Timestamp, new DateTime(2026, 12, 27, 10, 11, 12, DateTimeKind.Utc));
        insert.Parameters.Add("Blob", SpannerDbType.Bytes, new byte[] { 1, 2, 3, 4 });
        insert.Parameters.Add("Doc", SpannerDbType.Json, "{\"a\": 1, \"b\": [true, null]}");
        insert.Parameters.Add("Tags", SpannerDbType.ArrayOf(SpannerDbType.String), new[] { "red", "blue" });
        insert.Parameters.Add("Nums", SpannerDbType.ArrayOf(SpannerDbType.Int64), new long?[] { 1, null, 3 });
        insert.Parameters.Add("Missing", SpannerDbType.String, null);
        await insert.ExecuteNonQueryAsync();
    });

    await run.Step("mutations: three tables and two rows of one, in one transaction", async () =>
        await connection.RunWithRetriableTransactionAsync(async tx =>
        {
            foreach (var (order, status) in new[] { (n + 1L, "new"), (n + 2L, "new") })
            {
                var insert = connection.CreateInsertCommand("Orders");
                insert.Transaction = tx;
                insert.Parameters.Add("CustomerId", SpannerDbType.String, "cust-7");
                insert.Parameters.Add("OrderId", SpannerDbType.Int64, order);
                insert.Parameters.Add("Status", SpannerDbType.String, status);
                await insert.ExecuteNonQueryAsync();
            }
            var upsert = connection.CreateInsertOrUpdateCommand("Customers");
            upsert.Transaction = tx;
            upsert.Parameters.Add("CustomerId", SpannerDbType.String, "cust-7");
            upsert.Parameters.Add("Email", SpannerDbType.String, "ann@example.com");
            await upsert.ExecuteNonQueryAsync();
        }));

    await run.Step("mutations: an update", async () =>
    {
        var update = connection.CreateUpdateCommand("Orders");
        update.Parameters.Add("CustomerId", SpannerDbType.String, "cust-7");
        update.Parameters.Add("OrderId", SpannerDbType.Int64, n + 1L);
        update.Parameters.Add("Status", SpannerDbType.String, "paid");
        await update.ExecuteNonQueryAsync();
    });

    await run.Step("mutations: a delete by key", async () =>
    {
        var delete = connection.CreateDeleteCommand("Orders");
        delete.Parameters.Add("CustomerId", SpannerDbType.String, "cust-7");
        delete.Parameters.Add("OrderId", SpannerDbType.Int64, n + 2L);
        await delete.ExecuteNonQueryAsync();
    });

    await run.Step("mutations: a delete by range, and of all", async () =>
    {
        await connection.CreateDeleteCommandForKeySet("Orders", Data.KeySet.FromRanges(
            Data.KeyRange.ClosedOpen(new Data.Key("cust-8", 1L), new Data.Key("cust-8", 9L)))).ExecuteNonQueryAsync();
        await connection.CreateDeleteCommandForKeySet("Customers", Data.KeySet.All).ExecuteNonQueryAsync();
    });

    await run.Step("statement: DML with parameters", async () =>
    {
        var dml = connection.CreateDmlCommand("UPDATE Orders SET Status = @status WHERE CustomerId = @customerId AND OrderId = @orderId");
        dml.Parameters.Add("status", SpannerDbType.String, "sent");
        dml.Parameters.Add("customerId", SpannerDbType.String, "cust-7");
        dml.Parameters.Add("orderId", SpannerDbType.Int64, n + 1L);
        Console.WriteLine($"  the application was told {await dml.ExecuteNonQueryAsync()} row(s) changed");
    });

    await run.Step("statement: a query with a parameter, an array and a null", async () =>
    {
        var select = connection.CreateSelectCommand("SELECT OrderId, Status FROM Orders WHERE CustomerId = @customerId AND OrderId IN UNNEST(@ids) AND (@gone IS NULL)");
        select.Parameters.Add("customerId", SpannerDbType.String, "cust-7");
        select.Parameters.Add("ids", SpannerDbType.ArrayOf(SpannerDbType.Int64), new long[] { n + 1, n + 2, n + 3 });
        select.Parameters.Add("gone", SpannerDbType.String, null);
        await using var reader = await select.ExecuteReaderAsync();
        while (await reader.ReadAsync()) { }
    });

    await run.Step("statement: rows holding an array, a null and bytes, read back", async () =>
    {
        await using var reader = await connection.CreateSelectCommand($"SELECT Id, Name, Tags, Nums, Blob, Missing, NotNumber FROM Everything WHERE Id = {n + 1}").ExecuteReaderAsync();
        while (await reader.ReadAsync()) { }
    });

    await run.Step("chunk: three rows read back, the first and second with 2 MB of text", async () =>
    {
        foreach (var (id, size) in new[] { (n + 11L, 2_000_000), (n + 12L, 2_000_000), (n + 13L, 3) })
        {
            var insert = connection.CreateInsertCommand("Everything");
            insert.Parameters.Add("Id", SpannerDbType.Int64, id);
            insert.Parameters.Add("Name", SpannerDbType.String, new string((char)('a' + id % 10), size));
            insert.Parameters.Add("Active", SpannerDbType.Bool, true);
            await insert.ExecuteNonQueryAsync();
        }
        await using var reader = await connection.CreateSelectCommand($"SELECT Id, Name, Active FROM Everything WHERE Id > {n + 10} AND Id < {n + 20} ORDER BY Id").ExecuteReaderAsync();
        var rows = 0;
        while (await reader.ReadAsync()) rows++;
        Console.WriteLine($"  the application read {rows} rows");
        recorder.Sent.RemoveAll(sent => sent.Contains("Commit"));
    });

    await run.Step("batch: two DML statements", async () =>
        await connection.RunWithRetriableTransactionAsync(async tx =>
        {
            var batch = tx.CreateBatchDmlCommand();
            foreach (var order in new[] { n + 1L, n + 2L })
                batch.Add("UPDATE Orders SET Status = @p0 WHERE CustomerId = @p1 AND OrderId = @p2", new SpannerParameterCollection
                {
                    { "p0", SpannerDbType.String, "done" }, { "p1", SpannerDbType.String, "cust-7" }, { "p2", SpannerDbType.Int64, order },
                });
            await batch.ExecuteNonQueryAsync();
        }));

    await run.Step("batch-fails: three statements, the second against a table that is not there", async () =>
    {
        try
        {
            await connection.RunWithRetriableTransactionAsync(async tx =>
            {
                var batch = tx.CreateBatchDmlCommand();
                batch.Add($"UPDATE Orders SET Status = 'x' WHERE CustomerId = 'cust-7' AND OrderId = {n + 1}");
                batch.Add("UPDATE Missing SET Status = 'x' WHERE TRUE");
                batch.Add("UPDATE Orders SET Status = 'z' WHERE TRUE");
                await batch.ExecuteNonQueryAsync();
            });
        }
        catch (Exception ex) { Console.WriteLine($"  the application's call threw {ex.GetType().Name}: {ex.Message.Split('\n')[0]}"); }
    });

    await run.Step("read: by key, with a limit", async () =>
    {
        var read = connection.CreateReadCommand("Orders", ReadOptions.FromColumns("OrderId", "Status").WithLimit(5), Data.KeySet.FromKeys(new Data.Key("cust-7", n + 1L)));
        await using var reader = await read.ExecuteReaderAsync();
        while (await reader.ReadAsync()) { }
    });

    await run.Step("read: by range", async () =>
    {
        var read = connection.CreateReadCommand("Orders", ReadOptions.FromColumns("OrderId", "Status"), Data.KeySet.FromRanges(
            Data.KeyRange.ClosedClosed(new Data.Key("cust-7", 0L), new Data.Key("cust-7", 500L))));
        await using var reader = await read.ExecuteReaderAsync();
        while (await reader.ReadAsync()) { }
    });

    await run.Step("partitions: a partitioned query", async () =>
    {
        await using var tx = await connection.BeginTransactionAsync(SpannerTransactionCreationOptions.ReadOnly.WithIsDetached(true), null, default);
        var select = connection.CreateSelectCommand("SELECT OrderId FROM Orders WHERE CustomerId = @customerId");
        select.Transaction = tx;
        select.Parameters.Add("customerId", SpannerDbType.String, "cust-7");
        await select.GetReaderPartitionsAsync(Data.PartitionOptions.Default);
    });

    // The low-level client, as an application that holds a SpannerClient uses it.
    await run.Step("low-level: a synchronous ExecuteSql, and a BatchWrite", async () =>
    {
        var client = await new SpannerClientBuilder { EmulatorDetection = EmulatorDetection.EmulatorOnly, Settings = new SpannerSettings { Interceptor = recorder } }.BuildAsync();
        var session = await client.CreateSessionAsync(new CreateSessionRequest { Database = builder.DatabaseName.ToString() });
        var request = new ExecuteSqlRequest { SessionAsSessionName = session.SessionName, Sql = "SELECT Status FROM Orders WHERE OrderId = @orderId", Params = new() };
        request.Params.Fields["orderId"] = Google.Protobuf.WellKnownTypes.Value.ForString((n + 1L).ToString());
        request.ParamTypes["orderId"] = new Google.Cloud.Spanner.V1.Type { Code = Google.Cloud.Spanner.V1.TypeCode.Int64 };
        client.ExecuteSql(request);
        var write = new BatchWriteRequest { SessionAsSessionName = session.SessionName };
        var group = new BatchWriteRequest.Types.MutationGroup();
        group.Mutations.Add(new Mutation
        {
            InsertOrUpdate = new Mutation.Types.Write
            {
                Table = "Customers", Columns = { "CustomerId", "Email" },
                Values = { new Google.Protobuf.WellKnownTypes.ListValue { Values = { Google.Protobuf.WellKnownTypes.Value.ForString("cust-9"), Google.Protobuf.WellKnownTypes.Value.ForString("bea@example.com") } } },
            },
        });
        write.MutationGroups.Add(group);
        await foreach (var _ in client.BatchWrite(write).GetResponseStream()) { }
    });

    await run.Step("ef: SaveChanges of three related entities, then an update in a transaction, then a query", async () =>
    {
        await using var context = new ActionsContext(connection);
        var groupId = Guid.Parse("11111111-1111-1111-1111-11111111111" + (n > 0 ? "2" : "1"));
        var actionId = Guid.Parse("22222222-2222-2222-2222-22222222222" + (n > 0 ? "2" : "1"));
        var created = new DateTime(2026, 10, 26, 20, 11, 25, DateTimeKind.Utc);
        var group = new UserActionsGroup
        {
            Id = groupId, CustomerId = "cust-7", SpaceId = "space-3", CreatedAt = created,
            Actions = [new UserAction { Id = actionId, Kind = "verify", Resources = [new UserActionResource { Id = Guid.Parse("33333333-3333-3333-3333-33333333333" + (n > 0 ? "2" : "1")), Url = "https://example.com/r/1" }] }],
        };
        context.Groups.Add(group);
        await context.SaveChangesAsync();

        await using (var transaction = await context.Database.BeginTransactionAsync())
        {
            group.CompletedAt = created.AddMinutes(5);
            group.Actions[0].CompletedAt = created.AddMinutes(5);
            group.Actions[0].Resources[0].CompletedAt = created.AddMinutes(5);
            await context.SaveChangesAsync();
            await transaction.CommitAsync();
        }

        var customerId = "cust-7";
        await context.Groups.AsNoTracking().Where(g => g.CustomerId == customerId).ToListAsync();
    });

    await run.Step("sync: ExecuteNonQuery and ExecuteReader without Async, through the ADO.NET client", () =>
    {
        var update = connection.CreateUpdateCommand("Orders");
        update.Parameters.Add("CustomerId", SpannerDbType.String, "cust-7");
        update.Parameters.Add("OrderId", SpannerDbType.Int64, n + 1L);
        update.Parameters.Add("Status", SpannerDbType.String, "closed");
        update.ExecuteNonQuery();
        using var reader = connection.CreateSelectCommand("SELECT Status FROM Orders").ExecuteReader();
        while (reader.Read()) { }
        return Task.CompletedTask;
    });

    // The ADO.NET wrapper, for the form it gives the same values (no interceptor under it).
    await run.Step("wrapper: a query with a parameter, an array and a null", async () =>
    {
        await using var wrapped = new SpannerConnection(new SpannerConnectionStringBuilder { DataSource = dataSource, EmulatorDetection = EmulatorDetection.EmulatorOnly }).WithTestTracking(options);
        await wrapped.OpenAsync();
        var select = wrapped.CreateCommand();
        select.CommandText = "SELECT OrderId, Status FROM Orders WHERE CustomerId = @customerId AND OrderId IN UNNEST(@ids) AND (@gone IS NULL)";
        select.Parameters.Add(new SpannerParameter("customerId", SpannerDbType.String, "cust-7"));
        select.Parameters.Add(new SpannerParameter("ids", SpannerDbType.ArrayOf(SpannerDbType.Int64), new long[] { n + 1, n + 2, n + 3 }));
        select.Parameters.Add(new SpannerParameter("gone", SpannerDbType.String, null));
        await using var reader = await select.ExecuteReaderAsync();
        while (await reader.ReadAsync()) { }
    });
}

if (filter.Length == 0 || filter.Contains("readers"))
    Readers.Print();
#if PROTOTYPE
if (filter.Contains("prototype"))
    Prototype.Check();
#endif

// The requests as the client sent them, one JSON object a line, for the facts to parse: `dump <file>` as the last arguments.
if (filter.Contains("dump"))
{
    var lines = new List<string>();
    var different = 0;
    foreach (var (method, request) in Recorder.Requests)
    {
        // The bytes are what a fact parses. The JSON is there to be read: a NaN the client sends as a number is text in it.
        var bytes = Convert.ToBase64String(request.ToByteArray());
        if (bytes.Length > 20_000 || lines.Any(l => l.Contains(bytes, StringComparison.Ordinal))) continue;
        if (!request.Equals(request.Descriptor.Parser.ParseFrom(Convert.FromBase64String(bytes)))) different++;
        lines.Add($"{{\"method\":\"{method}\",\"type\":\"{request.Descriptor.Name}\",\"bytes\":\"{bytes}\",\"request\":{JsonFormatter.Default.Format(request)}}}");
    }
    File.WriteAllText(args[^1], string.Join('\n', lines) + "\n");
    Console.WriteLine($"\n{lines.Count} distinct requests of {Recorder.Requests.Count} written; {different} read back different from their bytes");
}

server?.Stop();

/// <summary>What the readers of a request note say today, on the notes above and on hand-made messages.</summary>
static class Readers
{
    public static void Print()
    {
        Console.WriteLine("\n######## Readers");
        Console.WriteLine("\n== ParameterCaptureHint.Applies on each statement recorded at Raw, where its advice is already taken");
        foreach (var log in RequestResponseLogger.RequestAndResponseLogs.Where(l => l.TestId == "probe-Raw" && l.Type == RequestResponseType.Request && l.Content is not null))
            if (Kronikol.Reports.ParameterCaptureHint.Applies(log.DependencyCategory, log.Content))
                Console.WriteLine($"  hint: {log.Method.Value} {log.Uri}: {log.Content!.Split('\n')[0]}{(log.Content.Contains("-- Parameters") ? "  <- has them" : "")}");
        var bigQuery = "{\"query\":\"SELECT * FROM t WHERE id = @id\",\"queryParameters\":[{\"name\":\"id\",\"parameterType\":{\"type\":\"INT64\"},\"parameterValue\":{\"value\":\"5\"}}]}";
        Console.WriteLine($"  a BigQuery body that carries its values (queryParameters): hint {Kronikol.Reports.ParameterCaptureHint.Applies("BigQuery", bigQuery)}");

        Console.WriteLine("\n== the history key of a commit: today's note, with rows after its first line, and under the issue's header");
        foreach (var note in new[]
        {
            "INSERT UserActionsGroups; INSERT UserActions",
            "INSERT UserActionsGroups; INSERT UserActions\nINSERT UserActionsGroups {Id: 1111, CustomerId: cust-7}\nINSERT UserActions {Id: 2222, Kind: verify}",
            "INSERT UserActionsGroups (Id, CustomerId)\n1111, cust-7\nINSERT UserActions (Id, Kind)\n2222, verify",
        })
        {
            var id = Guid.NewGuid();
            var log = new RequestResponseLog("t", "t", "INSERT INTO UserActionsGroups", note, new Uri("spanner:///UserActionsGroups"), [], "Spanner", "Orders API",
                RequestResponseType.Request, Guid.NewGuid(), id, false, DependencyCategory: "Spanner");
            var calls = Kronikol.History.InteractionShape.Calls([log]);
            Console.WriteLine($"  {Kronikol.History.InteractionShape.Fingerprint(calls).ShapeSet}  {calls[0]}");
        }

        Console.WriteLine("\n== a value split across two messages of a stream (chunked_value): three rows sent, Ann, Bobby and Cy");
        var type = new StructType { Fields = { Field("Id", Google.Cloud.Spanner.V1.TypeCode.Int64), Field("Name", Google.Cloud.Spanner.V1.TypeCode.String) } };
        PartialResultSet[] chunks =
        [
            new() { Metadata = new ResultSetMetadata { RowType = type }, Values = { Text("1"), Text("Ann"), Text("2"), Text("Bob") }, ChunkedValue = true },
            new() { Values = { Text("by"), Text("3"), Text("Cy") } },
        ];
        Console.WriteLine("  " + SpannerResponseFormatter.FormatPartialResultSets(chunks, SpannerResponseDetail.FullRows, 10)!.Replace("\r", "").Replace("\n", "\n  "));

        Console.WriteLine("\n== what a DML statement's stream answers: a message with no columns, whose stats hold the count");
        PartialResultSet[] dml = [new() { Metadata = new ResultSetMetadata { RowType = new StructType() }, Stats = new ResultSetStats { RowCountExact = 3 } }];
        Console.WriteLine("  streamed: " + SpannerResponseFormatter.FormatPartialResultSets(dml, SpannerResponseDetail.FullRows, 10));
        Console.WriteLine("  unary:    " + SpannerResponseFormatter.FormatResultSet(new ResultSet { Metadata = new ResultSetMetadata { RowType = new StructType() }, Stats = new ResultSetStats { RowCountExact = 3 } }, SpannerResponseDetail.FullRows, 10));
        PartialResultSet[] partitioned = [new() { Metadata = new ResultSetMetadata { RowType = new StructType() }, Stats = new ResultSetStats { RowCountLowerBound = 3 } }];
        Console.WriteLine("  partitioned DML (a lower bound): " + SpannerResponseFormatter.FormatPartialResultSets(partitioned, SpannerResponseDetail.FullRows, 10));

        Console.WriteLine("\n== the server observer: two statements in flight, the second answered first and failing, 1,000 times over");
        var pair = Guid.NewGuid().ToString();
        var swapped = 0;
        for (var i = 0; i < 1_000; i++)
        {
            var test = pair + i;
            var (onRequest, onResponse) = SpannerTracker.CreateServerObservers(new SpannerTracker(new SpannerTrackingOptions { CurrentTestInfoFetcher = () => ("p", test) }));
            ExecuteSqlRequest first = new() { Sql = "SELECT * FROM First" }, second = new() { Sql = "SELECT * FROM Second" };
            onRequest("ExecuteSql", first, DateTimeOffset.UtcNow);
            onRequest("ExecuteSql", second, DateTimeOffset.UtcNow.AddTicks(1));
            onResponse("ExecuteSql", second, null, TimeSpan.FromMilliseconds(5), StatusCode.NotFound, DateTimeOffset.UtcNow);
            onResponse("ExecuteSql", first, new ResultSet(), TimeSpan.FromMilliseconds(9), StatusCode.OK, DateTimeOffset.UtcNow);
            var pairs = RequestResponseLogger.RequestAndResponseLogs.Where(l => l.TestId == test).ToArray();
            var ofFirst = pairs.Single(l => l.Type == RequestResponseType.Request && l.Content == first.Sql).RequestResponseId;
            if (pairs.Single(l => l.Type == RequestResponseType.Response && l.RequestResponseId == ofFirst).StatusCode is not null) swapped++;
        }
        Console.WriteLine($"  in {swapped} of 1,000 the statement that succeeded was drawn Error and the one that failed as answered");

        Console.WriteLine("\n== a capture that fails, inside a call the server answered: what the application gets");
        var guarded = new SpannerTrackingInterceptor(new SpannerTrackingOptions { CurrentTestInfoFetcher = () => ("p", "guard-" + pair) });
        Application("a commit timestamp Kronikol cannot write", () => Commit(guarded, new CommitResponse { CommitTimestamp = new Google.Protobuf.WellKnownTypes.Timestamp { Nanos = -1 } }));
        RequestResponseLogger.Redaction = new CaptureRedaction { Custom = _ => throw new FormatException("the suite's own redaction") };
        Application("a redaction rule of the suite's that throws, on the request, before the call is sent", () => Commit(guarded, new CommitResponse()));
        RequestResponseLogger.Redaction = new CaptureRedaction { Custom = log => log.Type == RequestResponseType.Response ? throw new FormatException("the suite's own redaction") : log };
        Application("the same rule on the answer, after the server has committed", () => Commit(guarded, new CommitResponse()));
        RequestResponseLogger.Redaction = null;

        Console.WriteLine("\n== a call whose answer comes in a phase, or on a flow, the tracker does not record");
        var late = "late-" + pair;
        string? who = late;
        var dropping = new SpannerTrackingInterceptor(new SpannerTrackingOptions { CurrentTestInfoFetcher = () => who is null ? throw new InvalidOperationException("no test here") : ("p", who) });
        Commit(dropping, new CommitResponse(), beforeTheAnswer: () => who = null);
        Console.WriteLine($"  recorded: {string.Join(", ", RequestResponseLogger.RequestAndResponseLogs.Where(l => l.TestId == late).Select(l => l.Type))}");

        Console.WriteLine("\n== Failures.md, for a failing test whose commit's note has its rows after the first line");
        var failed = "failed-" + Guid.NewGuid();
        var commitNote = "INSERT Customers\n{CustomerId: cust-7, Email: ann@example.com}";
        RequestResponseLog[] logs = [new("t", failed, "INSERT INTO Customers", commitNote, new Uri("spanner:///Customers"), [], "Spanner", "Orders API", RequestResponseType.Request, Guid.NewGuid(), Guid.NewGuid(), false, DependencyCategory: "Spanner")];
        var digest = Kronikol.Reports.FailuresDigestGenerator.Generate([new Kronikol.Reports.Feature { DisplayName = "F", Scenarios = [new Kronikol.Reports.Scenario { Id = failed, DisplayName = "S", Result = Kronikol.Reports.ExecutionResult.Failed, ErrorMessage = "boom" }] }], logs, "TestRunReport", "5.35.2");
        foreach (var line in digest.Markdown.Split('\n').Where(l => l.Contains("Customers") || l.Contains("ann@")))
            Console.WriteLine("  " + line);
        Console.WriteLine($"  the value is in the file: {digest.Markdown.Contains("ann@example.com") || digest.Jsonl.Contains("ann@example.com")}");

        Console.WriteLine("\n== a protobuf value's own text, what SqlRowFormatter.ValueText would give for it");
        foreach (var value in new[] { Text("cust-7"), Google.Protobuf.WellKnownTypes.Value.ForNull(), Google.Protobuf.WellKnownTypes.Value.ForNumber(0.25), Google.Protobuf.WellKnownTypes.Value.ForList(Text("1"), Text("2")) })
            Console.WriteLine($"  {value.KindCase}: {value}");
    }

    private static void Application(string about, Func<CommitResponse> call)
    {
        try { call(); Console.WriteLine($"  {about}: the call returned"); }
        catch (Exception ex) { Console.WriteLine($"  {about}: the application's call THREW {ex.GetType().Name}: {ex.Message.Split('\n')[0]}"); }
    }

    private static CommitResponse Commit(SpannerTrackingInterceptor interceptor, CommitResponse answer, Action? beforeTheAnswer = null)
    {
        async Task<CommitResponse> Answer() { await Task.Yield(); beforeTheAnswer?.Invoke(); return answer; }
        var method = new Method<CommitRequest, CommitResponse>(MethodType.Unary, "google.spanner.v1.Spanner", "Commit",
            Marshallers.Create<CommitRequest>(m => m.ToByteArray(), CommitRequest.Parser.ParseFrom), Marshallers.Create<CommitResponse>(m => m.ToByteArray(), CommitResponse.Parser.ParseFrom));
        return interceptor.AsyncUnaryCall(new CommitRequest(), new ClientInterceptorContext<CommitRequest, CommitResponse>(method, null, new CallOptions()),
            (_, _) => new AsyncUnaryCall<CommitResponse>(Answer(), Task.FromResult(new Metadata()), () => Status.DefaultSuccess, () => new Metadata(), () => { })).ResponseAsync.GetAwaiter().GetResult();
    }

    private static StructType.Types.Field Field(string name, Google.Cloud.Spanner.V1.TypeCode code) => new() { Name = name, Type = new Google.Cloud.Spanner.V1.Type { Code = code } };
    private static Google.Protobuf.WellKnownTypes.Value Text(string text) => Google.Protobuf.WellKnownTypes.Value.ForString(text);
}

static class Schema
{
    /// <summary>An instance and a database of their own on Google's emulator, with the tables.</summary>
    public static async Task<string> CreateOnEmulator()
    {
        var name = "p" + DateTime.UtcNow.ToString("HHmmssfff");
        var instances = await new Google.Cloud.Spanner.Admin.Instance.V1.InstanceAdminClientBuilder { EmulatorDetection = EmulatorDetection.EmulatorOnly }.BuildAsync();
        await (await instances.CreateInstanceAsync(new Google.Cloud.Spanner.Admin.Instance.V1.CreateInstanceRequest
        {
            Parent = "projects/probe", InstanceId = name,
            Instance = new Google.Cloud.Spanner.Admin.Instance.V1.Instance { Config = "projects/probe/instanceConfigs/emulator-config", DisplayName = name, NodeCount = 1 },
        })).PollUntilCompletedAsync();
        var databases = await new Google.Cloud.Spanner.Admin.Database.V1.DatabaseAdminClientBuilder { EmulatorDetection = EmulatorDetection.EmulatorOnly }.BuildAsync();
        await (await databases.CreateDatabaseAsync(new Google.Cloud.Spanner.Admin.Database.V1.CreateDatabaseRequest
        {
            Parent = $"projects/probe/instances/{name}", CreateStatement = $"CREATE DATABASE `{name}`", ExtraStatements = { Ddl },
        })).PollUntilCompletedAsync();
        return $"projects/probe/instances/{name}/databases/{name}";
    }

    public static readonly string[] Ddl =
    [
        "CREATE TABLE Everything (Id INT64 NOT NULL, Name STRING(MAX), Price NUMERIC, Ratio FLOAT64, NotNumber FLOAT64, Active BOOL, Born DATE, HappenedAt TIMESTAMP, Blob BYTES(MAX), Doc JSON, Tags ARRAY<STRING(MAX)>, Nums ARRAY<INT64>, Missing STRING(MAX)) PRIMARY KEY (Id)",
        "CREATE TABLE Orders (CustomerId STRING(36) NOT NULL, OrderId INT64 NOT NULL, Status STRING(20)) PRIMARY KEY (CustomerId, OrderId)",
        "CREATE TABLE Customers (CustomerId STRING(36) NOT NULL, Email STRING(MAX)) PRIMARY KEY (CustomerId)",
        "CREATE TABLE UserActionsGroups (Id STRING(36) NOT NULL, CustomerId STRING(36), SpaceId STRING(36), CreatedAt TIMESTAMP, CompletedAt TIMESTAMP) PRIMARY KEY (Id)",
        "CREATE TABLE UserActions (Id STRING(36) NOT NULL, GroupId STRING(36), Kind STRING(36), CompletedAt TIMESTAMP) PRIMARY KEY (Id)",
        "CREATE TABLE UserActionResources (Id STRING(36) NOT NULL, ActionId STRING(36), Url STRING(MAX), CompletedAt TIMESTAMP) PRIMARY KEY (Id)",
    ];
}

/// <summary>Prints, for each step, the requests as sent and the notes Kronikol recorded for them.</summary>
sealed class Run(string testId, Recorder recorder, string[] filter)
{
    public async Task Step(string name, Func<Task> act)
    {
        if (filter.Length > 0 && !filter.Any(f => name.Contains(f, StringComparison.OrdinalIgnoreCase)))
            return;
        Console.WriteLine($"\n== {name}");
        recorder.Sent.Clear();
        var before = Logs().Length;
        try { await act(); }
        catch (Exception ex) { Console.WriteLine($"  THROWS {ex.GetType().Name}: {ex.Message.Split('\n')[0]}"); }
        foreach (var sent in recorder.Sent)
            Console.WriteLine("  sent     " + sent);
        foreach (var log in Logs()[before..])
        {
            var note = log.Content is null ? "(none)" : log.Content.Replace("\r", "").Replace("\n", "\n             ");
            Console.WriteLine($"  {(log.Type == RequestResponseType.Request ? "request " : "response")} [{log.Method.Value}] {log.Uri}{(log.StatusCode is null ? "" : " " + log.StatusCode.Value)}\n             {note}");
        }
    }

    private RequestResponseLog[] Logs() => RequestResponseLogger.RequestAndResponseLogs.Where(l => l.TestId == testId).ToArray();
}

/// <summary>Writes each request down as it is sent, then hands the call to Kronikol's interceptor.</summary>
sealed class Recorder(SpannerTrackingInterceptor kronikol) : Interceptor
{
    public List<string> Sent { get; } = [];

    /// <summary>Every request sent, for the prototype.</summary>
    public static List<(string Method, IMessage Request)> Requests { get; } = [];

    private void Record(string how, IMethod method, object request)
    {
        if (method.Name is "CreateSession" or "BatchCreateSessions" or "DeleteSession" or "BeginTransaction") return;
        lock (Requests) Requests.Add((method.Name, ((IMessage)request).Descriptor.Parser.ParseFrom(((IMessage)request).ToByteArray())));
        var json = JsonFormatter.ToDiagnosticString((IMessage)request);
        json = System.Text.RegularExpressions.Regex.Replace(json, "\"(session|transaction|requestOptions|seqno|partitionOptions)\": (\"[^\"]*\"|\\{[^{}]*(\\{[^{}]*(\\{[^{}]*\\})?[^{}]*\\})?[^{}]*\\}),? ?", "");
        lock (Sent) Sent.Add($"{how} {method.Name} {(json.Length > 1500 ? json[..1500] + $"... ({json.Length} characters)" : json)}");
    }

    public override TResponse BlockingUnaryCall<TRequest, TResponse>(TRequest request, ClientInterceptorContext<TRequest, TResponse> context, BlockingUnaryCallContinuation<TRequest, TResponse> continuation)
    {
        Record("sync ", context.Method, request);
        return kronikol.BlockingUnaryCall(request, context, continuation);
    }

    public override AsyncUnaryCall<TResponse> AsyncUnaryCall<TRequest, TResponse>(TRequest request, ClientInterceptorContext<TRequest, TResponse> context, AsyncUnaryCallContinuation<TRequest, TResponse> continuation)
    {
        Record("async", context.Method, request);
        return kronikol.AsyncUnaryCall(request, context, continuation);
    }

    public override AsyncServerStreamingCall<TResponse> AsyncServerStreamingCall<TRequest, TResponse>(TRequest request, ClientInterceptorContext<TRequest, TResponse> context, AsyncServerStreamingCallContinuation<TRequest, TResponse> continuation)
    {
        Record("strm ", context.Method, request);
        return kronikol.AsyncServerStreamingCall(request, context, (r, c) =>
        {
            var call = continuation(r, c);
            return new AsyncServerStreamingCall<TResponse>(new Tap<TResponse>(call.ResponseStream, this), call.ResponseHeadersAsync, call.GetStatus, call.GetTrailers, call.Dispose);
        });
    }
}

/// <summary>Counts what the server streamed, before Kronikol reads it.</summary>
sealed class Tap<T>(IAsyncStreamReader<T> inner, Recorder recorder) : IAsyncStreamReader<T>
{
#if PROTOTYPE
    private static string Short(string? note) => System.Text.RegularExpressions.Regex.Replace(note ?? "(none)", @"(.)\1{20,}", m => $"{m.Groups[1].Value} x {m.Length}").Replace("\n", "\n             ");

    // The trap: the same join, made from the messages once the stream has ended, when the client has joined them in place.
    private string Late()
    {
        if (_chunked == 0) return "";
        var late = new SpannerRowCollector(10);
        foreach (var set in _held) late.Add(set);
        var length = _held[0].Values[1].StringValue.Length;
        return $"\n  the trap   the first text now holds {length:N0} characters in the client's own message; joined from the messages kept: {Short(late.Format(SpannerResponseDetail.FullRows))}";
    }

    private readonly SpannerRowCollector _collector = new(10);
    private readonly List<PartialResultSet> _held = [];
#endif
#if PROTOTYPE
    private string Proposed() => $"\n  proposed   {Short(_collector.Format(SpannerResponseDetail.FullRows))}{Late()}";
#else
    private static string Proposed() => "";
#endif
    private int _messages, _chunked, _fields;
    private ResultSetStats? _stats;
    public T Current => inner.Current;
    public async Task<bool> MoveNext(CancellationToken cancellationToken)
    {
        var more = await inner.MoveNext(cancellationToken);
        if (more && inner.Current is PartialResultSet set)
        {
            _messages++;
            // The service marks messages with a resume token and the client then hands them on at once; the emulator marks none.
            if (Environment.GetEnvironmentVariable("KRONIKOL_PROBE_TOKENS") is not null)
                set.ResumeToken = ByteString.CopyFromUtf8("token-" + _messages);
#if PROTOTYPE
            _collector.Add(set);
            _held.Add(set);
#endif
            if (set.ChunkedValue) _chunked++;
            _fields = Math.Max(_fields, set.Metadata?.RowType?.Fields.Count ?? 0);
            _stats = set.Stats ?? _stats;
        }
        else if (!more && _messages > 0)
            lock (recorder.Sent) recorder.Sent.Add($"      the server streamed {_messages} message(s), {_chunked} ending in a split value, {_fields} column(s){(_stats is null ? "" : ", stats " + JsonFormatter.ToDiagnosticString(_stats))}{Proposed()}");
        return more;
    }
}

public sealed class ActionsContext(SpannerConnection connection) : DbContext
{
    public DbSet<UserActionsGroup> Groups => Set<UserActionsGroup>();
    protected override void OnConfiguring(DbContextOptionsBuilder options) => options.UseSpanner(connection);
    protected override void OnModelCreating(ModelBuilder model)
    {
        model.Entity<UserActionsGroup>().ToTable("UserActionsGroups").HasMany(g => g.Actions).WithOne().HasForeignKey(a => a.GroupId);
        model.Entity<UserAction>().ToTable("UserActions").HasMany(a => a.Resources).WithOne().HasForeignKey(r => r.ActionId);
        model.Entity<UserActionResource>().ToTable("UserActionResources");
        foreach (var entity in model.Model.GetEntityTypes())
            entity.FindProperty("Id")!.ValueGenerated = Microsoft.EntityFrameworkCore.Metadata.ValueGenerated.Never;
    }
}

public class UserActionsGroup { public Guid Id { get; set; } public string? CustomerId { get; set; } public string? SpaceId { get; set; } public DateTime CreatedAt { get; set; } public DateTime? CompletedAt { get; set; } public virtual List<UserAction> Actions { get; set; } = []; }
public class UserAction { public Guid Id { get; set; } public Guid GroupId { get; set; } public string? Kind { get; set; } public DateTime? CompletedAt { get; set; } public virtual List<UserActionResource> Resources { get; set; } = []; }
public class UserActionResource { public Guid Id { get; set; } public Guid ActionId { get; set; } public string? Url { get; set; } public DateTime? CompletedAt { get; set; } }
