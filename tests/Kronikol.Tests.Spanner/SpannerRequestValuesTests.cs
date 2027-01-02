using Google.Cloud.Spanner.V1;
using Google.Protobuf;
using Google.Protobuf.WellKnownTypes;
using Kronikol.Extensions.Spanner;
using Kronikol.Reports;
using Kronikol.Tracking;
using static Kronikol.Tests.Spanner.SpannerRequests;

namespace Kronikol.Tests.Spanner;

/// <summary>
/// What a request's note says of what the call sent (#203, plans/SPANNER_REQUEST_VALUES_PLAN.md R1). Until 5.47.0 a statement showed
/// <c>@p0</c> and never what it was, and a commit the tables it wrote and nothing it wrote in them, at any verbosity. The first line stays as
/// it was: it is what history, the warm-up marks, <c>--group-by route</c>, <c>diff --body</c> and <c>Failures.md</c> know the call by.
/// </summary>
public class SpannerRequestValuesTests
{
    private static SpannerTrackingOptions Options(SpannerTrackingVerbosity verbosity = SpannerTrackingVerbosity.Detailed) => new() { Verbosity = verbosity };

    private static string? Note(IMessage request, int maxRows = 10) => SpannerRequestFormatter.Format(request, maxRows);

    // ─── What each kind of call sent ─────────────────────────

    [Fact]
    public void A_statement_lists_its_parameters_below_it()
    {
        Assert.Equal(
            """
            UPDATE Orders SET Status = @status WHERE CustomerId = @customerId AND OrderId = @orderId
            -- Parameters: status=sent, customerId=cust-7, orderId=1
            """, Note(First<ExecuteSqlRequest>(s => s.Sql.StartsWith("UPDATE Orders", StringComparison.Ordinal))));
    }

    [Fact]
    public void A_list_is_written_out_and_a_null_is_no_empty_text()
    {
        Assert.Equal(
            """
            SELECT OrderId, Status FROM Orders WHERE CustomerId = @customerId AND OrderId IN UNNEST(@ids) AND (@gone IS NULL)
            -- Parameters: customerId=cust-7, ids=[1, 2, 3], gone=null
            """, Note(First<ExecuteSqlRequest>(s => s.Sql.Contains("@gone", StringComparison.Ordinal))));

        Assert.Equal("SELECT @a\n-- Parameters: a=", Note(new ExecuteSqlRequest { Sql = "SELECT @a", Params = Parameters(("a", Value.ForString(""))) }));
    }

    [Fact]
    public void A_statement_without_a_parameter_is_its_text_alone()
    {
        Assert.Equal("SELECT Status FROM Orders", Note(First<ExecuteSqlRequest>(s => s.Sql == "SELECT Status FROM Orders")));
        // What the client sends for a statement that has none can be an empty set, too.
        Assert.Equal("SELECT 1", Note(new ExecuteSqlRequest { Sql = "SELECT 1", Params = new Struct() }));
    }

    /// <summary>The server refuses it (<c>No parameter found for binding: id</c>), and what is missing is nothing that Kronikol left out of its report.</summary>
    [Fact]
    public void A_statement_sent_without_the_parameter_it_names_says_so()
    {
        Assert.Equal("SELECT * FROM Orders WHERE Id = @id\n-- Parameters: none", Note(new ExecuteSqlRequest { Sql = "SELECT * FROM Orders WHERE Id = @id" }));
        Assert.Equal("SELECT $1\n-- Parameters: none", Note(new ExecuteSqlRequest { Sql = "SELECT $1", Params = new Struct() }));

        // What names none: a mail address, a system variable, a hint, a label of a graph's.
        foreach (var sql in (string[])["SELECT * FROM Users WHERE Email = 'ann@example.com'", "SELECT @@spanner.commit_delay", "SELECT * FROM Orders@{FORCE_INDEX=ByStatus}", "GRAPH G MATCH (a)-[:KNOWS]->(b) RETURN a.name"])
            Assert.Equal(sql, Note(new ExecuteSqlRequest { Sql = sql }));
    }

    /// <summary>
    /// A line for each statement, under all of them: with the parameters in between, a value of several lines ran into the next statement, and history
    /// reads how a batch is written in every statement of it.
    /// </summary>
    [Fact]
    public void A_batch_has_its_statements_as_they_were_and_the_parameters_of_each_below_them()
    {
        // What EF Core sends for the issue's second example, its line breaks within a statement included.
        Assert.Equal(
            """
            UPDATE `UserActionResources` SET `CompletedAt` = @p0
            WHERE `Id` = @p1
            UPDATE `UserActions` SET `CompletedAt` = @p2
            WHERE `Id` = @p3
            UPDATE `UserActionsGroups` SET `CompletedAt` = @p4
            WHERE `Id` = @p5
            -- Parameters: p1=33333333-3333-3333-3333-333333333331, p0=2026-10-26T20:16:25Z
            -- Parameters: p3=22222222-2222-2222-2222-222222222221, p2=2026-10-26T20:16:25Z
            -- Parameters: p5=11111111-1111-1111-1111-111111111111, p4=2026-10-26T20:16:25Z
            """, Note(First<ExecuteBatchDmlRequest>(b => b.Statements[0].Sql.Contains("UserActionResources", StringComparison.Ordinal)))!.Replace("\r\n", "\n"));

        // The lines count as the statements do, so one that has none has a line, and a batch without any has no lines.
        Assert.Equal("UPDATE A SET B = @b\nDELETE FROM C WHERE TRUE\nUPDATE D SET E = @e\n-- Parameters: b=1\n-- Parameters: none\n-- Parameters: e=2",
            Note(Batch(("UPDATE A SET B = @b", ["b=1"]), ("DELETE FROM C WHERE TRUE", []), ("UPDATE D SET E = @e", ["e=2"]))));
        Assert.Equal("DELETE FROM A WHERE TRUE\nDELETE FROM C WHERE TRUE", Note(Batch(("DELETE FROM A WHERE TRUE", []), ("DELETE FROM C WHERE TRUE", []))));
        Assert.Equal("DELETE FROM A WHERE TRUE\nDELETE FROM C WHERE D = @d\n-- Parameters: none\n-- Parameters: none", Note(Batch(("DELETE FROM A WHERE TRUE", []), ("DELETE FROM C WHERE D = @d", []))));
    }

    private static ExecuteBatchDmlRequest Batch(params (string Sql, string[] Parameters)[] statements) => new()
    {
        Statements =
        {
            statements.Select(s => new ExecuteBatchDmlRequest.Types.Statement { Sql = s.Sql, Params = s.Parameters.Length == 0 ? null : Parameters([.. s.Parameters.Select(p => (p.Split('=')[0], Value.ForString(p.Split('=')[1])))]) })
        }
    };

    [Fact]
    public void A_commit_lists_the_rows_it_writes_each_with_what_it_does_where_it_does_more_than_one_thing()
    {
        // The issue's first example.
        Assert.Equal(
            """
            INSERT UserActionsGroups; INSERT UserActions; INSERT UserActionResources
            INSERT UserActionsGroups {Id: 11111111-1111-1111-1111-111111111111, CompletedAt: null, CreatedAt: 2026-10-26T20:11:25Z, CustomerId: cust-7, SpaceId: space-3}
            INSERT UserActions {Id: 22222222-2222-2222-2222-222222222221, CompletedAt: null, GroupId: 11111111-1111-1111-1111-111111111111, Kind: verify}
            INSERT UserActionResources {Id: 33333333-3333-3333-3333-333333333331, ActionId: 22222222-2222-2222-2222-222222222221, CompletedAt: null, Url: https://example.com/r/1}
            """, Note(First<CommitRequest>(c => c.Mutations.Any(m => m.Insert?.Table == "UserActionsGroups"))));
        Assert.Equal(
            """
            INSERT Orders; INSERT Orders; UPSERT Customers
            INSERT Orders {CustomerId: cust-7, OrderId: 1, Status: new}
            INSERT Orders {CustomerId: cust-7, OrderId: 2, Status: new}
            UPSERT Customers {CustomerId: cust-7, Email: ann@example.com}
            """, Note(First<CommitRequest>(c => c.Mutations.Count == 3)));
    }

    [Fact]
    public void A_commit_of_one_kind_lists_its_rows_alone()
    {
        Assert.Equal("UPDATE Orders\n{CustomerId: cust-7, OrderId: 1, Status: paid}", Note(First<CommitRequest>(c => c.Mutations.Any(m => m.Update is not null))));
        // Two rows in one mutation, as Mutation.InsertOrUpdate takes them.
        Assert.Equal("REPLACE Orders\n{OrderId: 1, Status: new}\n{OrderId: 2, Status: paid}", Note(new CommitRequest
        {
            Mutations = { new Mutation { Replace = new Mutation.Types.Write { Table = "Orders", Columns = { "OrderId", "Status" }, Values = { Row("1", "new"), Row("2", "paid") } } } }
        }));
    }

    [Fact]
    public void A_written_row_has_every_type_as_it_was_sent()
    {
        Assert.Equal(
            """
            INSERT Everything
            {Id: 1, Name: Ann O'Neil, "A"
            second line, Price: 12.5, Ratio: 0.25, NotNumber: NaN, Active: true, Born: 1990-02-03, HappenedAt: 2026-12-27T10:11:12Z, Blob: AQIDBA==, Doc: {"a": 1, "b": [true, null]}, Tags: [red, blue], Nums: [1, null, 3], Missing: null}
            """, Note(First<CommitRequest>()));
    }

    [Theory]
    [InlineData(0, "DELETE Orders\nkey (cust-7, 2)")]
    [InlineData(1, "DELETE Orders\nkeys >= (cust-8, 1) and < (cust-8, 9)")]
    [InlineData(2, "DELETE Customers\nall keys")]
    public void A_delete_says_which_keys(int which, string expected) =>
        Assert.Equal(expected, Note(Sent.Select(s => s.Request).OfType<CommitRequest>().Where(c => c.Mutations.Any(m => m.Delete is not null)).ElementAt(which)));

    [Theory]
    [InlineData(0, "Read table: Orders\ncolumns OrderId, Status\nkey (cust-7, 1)\nlimit 5")]
    [InlineData(1, "Read table: Orders\ncolumns OrderId, Status\nkeys >= (cust-7, 0) and <= (cust-7, 500)")]
    public void A_read_says_what_it_read(int which, string expected) =>
        Assert.Equal(expected, Note(Sent.Select(s => s.Request).OfType<ReadRequest>().ElementAt(which)));

    [Fact]
    public void A_read_through_an_index_names_it_and_a_range_can_be_open_at_either_end()
    {
        Assert.Equal("Read table: Orders\nindex OrdersByStatus\ncolumns OrderId\nkeys > (new) and <= (paid)\nkeys >= (sent)\nkeys < (a)", Note(new ReadRequest
        {
            Table = "Orders", Index = "OrdersByStatus", Columns = { "OrderId" },
            KeySet = new KeySet { Ranges = { new KeyRange { StartOpen = Row("new"), EndClosed = Row("paid") }, new KeyRange { StartClosed = Row("sent") }, new KeyRange { EndOpen = Row("a") } } }
        }));
    }

    [Fact]
    public void A_call_that_carries_nothing_has_the_note_it_had()
    {
        Assert.Equal("Commit (no mutations)", Note(new CommitRequest()));
        Assert.Null(Note(First<RollbackRequest>()));
        // Mutations of a later client than the package's floor, which it cannot name.
        Assert.Equal("Unknown mutation", Note(new CommitRequest { Mutations = { new Mutation() } }));
    }

    // ─── The first line ──────────────────────────────────────

    [Fact]
    public void With_no_rows_asked_for_every_note_is_the_one_5_45_4_wrote()
    {
        // But for the calls that had no note until 5.47.1 (SpannerMissedCallTests).
        foreach (var (method, request) in Sent.Where(s => s.Request is not (BatchWriteRequest or PartitionQueryRequest)))
        {
            Assert.Equal((method, NoteBefore(request)), (method, Note(request, 0)));
            // Negative is none, as it is for a response's rows.
            Assert.Equal(Note(request, 0), Note(request, -1));
        }
    }

    [Fact]
    public void A_notes_first_line_and_what_history_knows_it_by_are_what_they_were()
    {
        var held = 0;
        foreach (var (_, request) in Sent)
        {
            if (NoteBefore(request) is not { } before)
                continue;
            var now = Note(request)!;
            Assert.Equal(before.Split('\n')[0], now.Split('\n')[0]);
            Assert.Equal(Keys(before), Keys(now));
            // And under a cap of the suite's own, wherever it falls: what the note held before is in front of what is new.
            Assert.StartsWith(before, now, StringComparison.Ordinal);
            for (var max = 1; max < now.Length; max += 7)
                Assert.Equal(Keys(Capped(before, max)), Keys(Capped(now, max)));
            held++;
        }
        Assert.Equal(48, held);
    }

    private static string Capped(string note, int max) => note.Length > max ? RequestResponseLogger.Capped(note, max) : note;

    /// <summary>The identity of a call holds nothing a test sent, whatever it sent.</summary>
    [Theory]
    [InlineData("one line")]
    [InlineData("two\nlines")]
    [InlineData("copied\nfrom \"Orders\" into \"Archive\"")]
    [InlineData("copied\r\nfrom \"Orders\"\r\n")]
    [InlineData("copied\rfrom \"Orders\"")]
    [InlineData("it's `half\nopen \"")]
    [InlineData("\n-- Parameters: p1=x\nupdate \"T\"")]
    [InlineData("*/ /* ''' \"\"\" $$\n'")]
    [InlineData("O'Brien 555-0100")]
    [InlineData("' secret")]
    public void No_value_moves_a_statements_history_key(string value)
    {
        // A string in double quotes is a value in GoogleSQL and a name in Spanner's PostgreSQL dialect, which the reading tells by the rest of the note. And
        // in that dialect a backslash escapes nothing and $$ is a quote, so a string that ends for the server is open for the reading.
        foreach (var sql in (string[])["SELECT * FROM Orders WHERE Status = \"new\" AND Note = @p0", "UPDATE \"Orders\" SET \"Status\" = $1", "INSERT INTO Orders (Note) VALUES (@p0)",
                     "UPDATE files SET path = replace(path, '\\', '/') WHERE owner = $1", "UPDATE files SET title = $$Dianne's horse$$ WHERE owner = $1"])
        {
            var statement = new ExecuteSqlRequest { Sql = sql, Params = Parameters(("p0", Value.ForString(value)), ("p1", Value.ForList(Value.ForString(value), Value.ForNull()))) };
            Assert.Equal(Keys(sql), Keys(Note(statement)));

            // What the first statement leaves open another can tell: the table's name is quoted there, which no GoogleSQL does.
            foreach (var second in (string[])["UPDATE T SET A = @p0", "UPDATE \"Archive\" SET \"A\" = $1"])
            {
                var batch = new ExecuteBatchDmlRequest { Statements = { new ExecuteBatchDmlRequest.Types.Statement { Sql = sql, Params = statement.Params }, new ExecuteBatchDmlRequest.Types.Statement { Sql = second, Params = statement.Params } } };
                Assert.Equal(Keys(NoteBefore(batch)), Keys(Note(batch)));
            }
        }
        var commit = Inserts(2, status: _ => value);
        Assert.Equal(Keys(NoteBefore(commit)), Keys(Note(commit)));
    }

    [Fact]
    public void A_parameter_of_several_lines_stands_as_it_was_sent()
    {
        // A suite that redacts a key or a certificate looks for it so.
        Assert.Equal("INSERT INTO Notes (Id, Body) VALUES (@id, @body)\n-- Parameters: id=7, body=Dear Ann,\r\nthank you.\nRegards, sent=true",
            Note(new ExecuteSqlRequest
            {
                Sql = "INSERT INTO Notes (Id, Body) VALUES (@id, @body)",
                Params = Parameters(("id", Value.ForString("7")), ("body", Value.ForString("Dear Ann,\r\nthank you.\nRegards")), ("sent", Value.ForBool(true)))
            }));
    }

    [Fact]
    public void A_blank_statement_has_no_line_for_parameters_to_stand_under()
    {
        // The server refuses one. The first line of its note would be the parameters' own, and with it what the call is known by.
        Assert.Equal("", Note(new ExecuteSqlRequest { Sql = "", Params = Parameters(("p0", Value.ForString("secret"))) }));
        Assert.Equal(" \n", Note(new ExecuteSqlRequest { Sql = " \n", Params = Parameters(("p0", Value.ForString("secret"))) }));
    }

    // ─── How much of it ──────────────────────────────────────

    [Fact]
    public void The_rows_are_counted_over_the_whole_commit_since_a_client_sends_one_mutation_a_row()
    {
        var note = Note(Inserts(12))!.Split('\n');

        Assert.Equal(12, note.Length);
        Assert.Equal("{OrderId: 0, Status: new}", note[1]);
        Assert.Equal("{OrderId: 9, Status: new}", note[10]);
        Assert.Equal("... (2 more rows not shown)", note[11]);
        Assert.Equal(11, Note(Inserts(10))!.Split('\n').Length);

        // Over mutations of several rows too, and a deleted key is counted like a row.
        var mixed = new CommitRequest
        {
            Mutations =
            {
                new Mutation { Insert = new Mutation.Types.Write { Table = "A", Columns = { "Id" }, Values = { Row("1"), Row("2") } } },
                new Mutation { Delete = new Mutation.Types.Delete { Table = "B", KeySet = new KeySet { Keys = { Row("3"), Row("4") }, Ranges = { new KeyRange { StartClosed = Row("5") } } } } },
                new Mutation { Update = new Mutation.Types.Write { Table = "C", Columns = { "Id" }, Values = { Row("6") } } }
            }
        };
        Assert.Equal("INSERT A; DELETE B; UPDATE C\nINSERT A {Id: 1}\nINSERT A {Id: 2}\nDELETE B key (3)\n... (3 more rows not shown)", Note(mixed, 3));
        Assert.Equal("INSERT A; DELETE B; UPDATE C\nINSERT A {Id: 1}\nINSERT A {Id: 2}\nDELETE B key (3)\nDELETE B key (4)\nDELETE B keys >= (5)\nUPDATE C {Id: 6}", Note(mixed, 6));
    }

    [Fact]
    public void A_batch_keeps_every_statement_and_lists_the_parameters_of_the_first_ones()
    {
        var batch = new ExecuteBatchDmlRequest();
        for (var i = 0; i < 12; i++)
            batch.Statements.Add(new ExecuteBatchDmlRequest.Types.Statement { Sql = $"UPDATE T{i} SET A = @a", Params = Parameters(("a", Value.ForString($"v{i}"))) });
        batch.Statements.Add(new ExecuteBatchDmlRequest.Types.Statement { Sql = "DELETE FROM Last WHERE TRUE" });

        var note = Note(batch)!.Split('\n');

        Assert.Equal(13 + 10 + 1, note.Length);
        Assert.Equal(13, Array.FindIndex(note, line => line.StartsWith("-- ", StringComparison.Ordinal)));
        Assert.Equal(Enumerable.Range(0, 12).Select(i => $"UPDATE T{i} SET A = @a").Append("DELETE FROM Last WHERE TRUE"), note.Where(line => line[0] is 'U' or 'D'));
        Assert.Contains("-- Parameters: a=v9", note);
        Assert.DoesNotContain("-- Parameters: a=v10", note);
        // The last statement has none to leave out.
        Assert.Equal("... (2 more statements' parameters not shown)", note[^1]);
    }

    /// <summary>A statement can be sent with thousands of parameters, 65,535 characters of them in one list of ids a client writes out.</summary>
    [Fact]
    public void The_parameters_of_one_statement_end_somewhere_too()
    {
        ExecuteSqlRequest Of(int parameters) => new() { Sql = "SELECT 1", Params = Parameters([.. Enumerable.Range(0, parameters).Select(i => ($"p{i}", Value.ForString(new string('x', 36))))]) };

        var note = Note(Of(1_000))!;

        Assert.InRange(note.Length, 10_000, 10_200);
        var (shown, left) = (note.Split(", p").Length, int.Parse(note[(note.LastIndexOf('(') + 1)..note.LastIndexOf(" more", StringComparison.Ordinal)]));
        Assert.EndsWith($", ... ({left} more)", note, StringComparison.Ordinal);
        Assert.Equal(1_000, shown + left);
        Assert.True(Kronikol.Query.BodyCache.CappedAtCapture(note, "Spanner"));
        // One of many columns is whole.
        Assert.EndsWith("p199=" + new string('x', 36), Note(Of(200)), StringComparison.Ordinal);
    }

    [Fact]
    public void A_read_of_many_keys_lists_the_first_and_its_limit_still()
    {
        var read = new ReadRequest { Table = "Orders", Columns = { "Status" }, KeySet = new KeySet(), Limit = 50 };
        for (var i = 0; i < 12; i++)
            read.KeySet.Keys.Add(Row($"{i}"));

        var note = Note(read)!;

        Assert.Contains("key (9)\n... (2 more keys not shown)\nlimit 50", note, StringComparison.Ordinal);
        Assert.DoesNotContain("key (10)", note, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Orders")]
    [InlineData("T_3f2504e0_4f89_41d3_9a0c_0305e82c3301")]
    [InlineData("a3f2504e04f8941d39a0c0305e82c3301")]
    [InlineData("Orders_2026")]
    public void A_commit_of_thousands_of_rows_names_what_it_wrote_once_it_is_known_by_it(string table)
    {
        // 5.45.4 wrote 75,000 characters of `INSERT Orders; ` for 5,000 rows, which a report drew as 127 lines of one name and nothing else.
        // A name can be as long as 128 characters, and one that is all an id is a few of a key's: four of them are 500 characters and a third of the key.
        var longest = new string('t', 127) + "1";
        foreach (var name in (string[])[table, longest, string.Concat(Enumerable.Repeat("3f2504e04f8941d39a0c0305e82c3301", 4))])
        {
            var commit = Inserts(5_000, name);
            for (var i = 0; i < 3; i++)
                commit.Mutations.Add(new Mutation { Delete = new Mutation.Types.Delete { Table = "Old", KeySet = new KeySet { All = true } } });

            var note = Note(commit)!;

            Assert.InRange(note.Length, 600, 3_500);
            AssertFirstLineAccountsFor(commit, note);
            Assert.EndsWith(", 3 DELETE Old)", note.Split('\n')[0], StringComparison.Ordinal);
            Assert.Equal(Keys(NoteBefore(commit)), Keys(note));
            Assert.EndsWith("\n... (4993 more rows not shown)", note, StringComparison.Ordinal);
            Assert.Equal(Keys(NoteBefore(commit)), Keys(Note(commit, 0)));
        }
    }

    /// <summary>A commit of a few rows names each as it did, and one whose mutations each have a name of their own, since counting them would say no less and take as long.</summary>
    [Fact]
    public void A_commits_names_are_counted_only_where_that_is_shorter()
    {
        var tables = new CommitRequest();
        foreach (var table in (string[])["Customers", "CustomerAddresses", "CustomerContacts", "CustomerPreferences", "CustomerConsents", "CustomerNotes"])
            tables.Mutations.Add(new Mutation { Insert = new Mutation.Types.Write { Table = table, Columns = { "Id" }, Values = { Row("1") } } });
        foreach (var commit in (CommitRequest[])[tables, Inserts(30)])
            Assert.Equal(NoteBefore(commit), Note(commit, 0));

        var each = new CommitRequest();
        for (var i = 0; i < 200; i++)
            each.Mutations.Add(new Mutation { Insert = new Mutation.Types.Write { Table = $"T{i}" } });
        Assert.Equal(NoteBefore(each), Note(each, 0));
        Assert.InRange(Note(Inserts(200), 0)!.Length, 500, 560);

        // A suite's own template can make a name short, and with it the whole of a line count for the key.
        var tenants = Inserts(8, "Orders_tenant_acmecorporation");
        var rules = Kronikol.History.HistoryShapeRules.Create([new Kronikol.History.HistoryShapeTemplate(@"_tenant_\w+", "")]);
        Assert.Equal(Key(NoteBefore(tenants)!), Key(Note(tenants)!));
        string Key(string note) => Kronikol.History.CallOperation.Of("INSERT INTO Orders", "spanner:///Orders", "Spanner", note, rules, queryKeys: true);
    }

    /// <summary>Line 1 is 5.45.4's, or 5.45.4's far past where the key ends and the rest of it by kind and count, with none missing, where that is shorter.</summary>
    private static void AssertFirstLineAccountsFor(IMessage request, string now)
    {
        string before = NoteBefore(request)!.Split('\n')[0], after = now.Split('\n')[0];
        if (before == after)
            return;
        var cut = after.LastIndexOf("; ... (", StringComparison.Ordinal);
        Assert.True(cut > 500 && after.Length < before.Length, after);
        Assert.StartsWith(after[..cut], before, StringComparison.Ordinal);
        var names = before.Split("; ");
        var kept = after[..cut].Split("; ").Length;
        Assert.Equal($"; ... ({names.Length - kept} more: " + string.Join(", ", names.Skip(kept).GroupBy(n => n).Select(kind => $"{kind.Count()} {kind.Key}")) + ")", after[cut..]);
    }

    [Theory]
    [InlineData(500, 0)]
    [InlineData(501, 501)]
    [InlineData(2_000_000, 2_000_000)]
    public void A_long_text_is_cut_as_the_answers_cut_theirs(int length, int said)
    {
        var text = SpannerValueText.Of(Value.ForString(new string('x', length)));

        Assert.Equal(new string('x', 500) + (said == 0 ? "" : $"... ({said} chars)"), text);
    }

    [Fact]
    public void A_cut_never_falls_within_a_character()
    {
        var text = SpannerValueText.Of(Value.ForString(new string('x', 499) + "😀" + new string('y', 50)));

        Assert.Equal(new string('x', 499) + "... (551 chars)", text);
    }

    [Fact]
    public void A_long_list_stops_where_a_long_text_does_and_says_how_many_are_left()
    {
        // An embedding, which would be some 30,000 characters.
        var text = SpannerValueText.Of(Value.ForList(Enumerable.Range(0, 1536).Select(i => Value.ForNumber(i)).ToArray()));

        Assert.StartsWith("[0, 1, 2, ", text, StringComparison.Ordinal);
        Assert.InRange(text.Length, 500, 540);
        var (shown, left) = (text.Split(", ").Length - 1, int.Parse(text[(text.LastIndexOf('(') + 1)..text.LastIndexOf(" more", StringComparison.Ordinal)]));
        Assert.Equal(1536, shown + left);
        Assert.EndsWith($", ... ({left} more)]", text, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(CultureRun.Data), MemberType = typeof(CultureRun))]
    public void A_number_reads_the_same_on_every_machine(string culture) => CultureRun.Under(culture, () =>
    {
        Assert.Equal("[0.25, -1.5E-07, NaN, {a: 1234.5}, true]", SpannerValueText.Of(Value.ForList(Value.ForNumber(0.25), Value.ForNumber(-1.5e-7), Value.ForNumber(double.NaN),
            Value.ForStruct(Parameters(("a", Value.ForNumber(1234.5)))), Value.ForBool(true))));
        return true;
    });

    [Fact]
    public void A_value_within_values_without_end_is_written_to_a_depth()
    {
        var deep = Enumerable.Range(0, 5_000).Aggregate(Value.ForString("in"), (value, _) => Value.ForList(value));

        Assert.Equal(new string('[', 9) + "..." + new string(']', 9), SpannerValueText.Of(deep));
        Assert.Equal("null", SpannerValueText.Of(new Value()));
        Assert.Equal("null", SpannerValueText.Of(null));
    }

    // ─── Every route ─────────────────────────────────────────

    public static TheoryData<string> EveryRoute() => [.. Routes];

    [Theory]
    [MemberData(nameof(EveryRoute))]
    public async Task Every_route_records_what_was_sent_at_Detailed_and_at_Raw(string route)
    {
        foreach (var verbosity in (SpannerTrackingVerbosity[])[SpannerTrackingVerbosity.Detailed, SpannerTrackingVerbosity.Raw])
            foreach (var request in Kinds().Where(r => Takes(route, r)))
            {
                var log = await Record(route, Options(verbosity), request);

                Assert.Equal(Note(request), log.Content);
                Assert.NotEqual(NoteBefore(request), log.Content);
            }
    }

    private static IMessage[] Kinds() =>
    [
        First<ExecuteSqlRequest>(s => s.Params is { Fields.Count: > 0 }), First<ExecuteBatchDmlRequest>(b => b.Statements[0].Params is { Fields.Count: > 0 }),
        First<CommitRequest>(c => c.Mutations.Count == 3), First<ReadRequest>()
    ];

    [Theory]
    [MemberData(nameof(EveryRoute))]
    public async Task Summarised_has_no_note_and_a_phase_has_its_own(string route)
    {
        TestPhaseContext.Reset();
        foreach (var request in Kinds().Where(r => Takes(route, r)))
        {
            var options = Options(SpannerTrackingVerbosity.Summarised);
            Assert.Null((await Record(route, options, request)).Content);

            options.ActionVerbosity = SpannerTrackingVerbosity.Detailed;
            var log = await Record(route, options, request);
            Assert.Null(log.Content);
            Assert.Null(log.SetupVariant!.Content);
            Assert.Equal(Note(request), log.ActionVariant!.Content);
        }
    }

    [Theory]
    [MemberData(nameof(EveryRoute))]
    public async Task MaxRequestRows_is_how_many_and_none_at_0(string route)
    {
        foreach (var request in Kinds().Append(Inserts(12)).Where(r => Takes(route, r)))
            foreach (var rows in (int[])[0, 1, 2])
                Assert.Equal(Note(request, rows), (await Record(route, Options() with { MaxRequestRows = rows }, request)).Content);

        Assert.Equal(10, new SpannerTrackingOptions().MaxRequestRows);
    }

    /// <summary>A suite that leaves the statements out of its report at Detailed does so to keep what its calls carry out of it.</summary>
    [Theory]
    [MemberData(nameof(EveryRoute))]
    public async Task With_LogSqlText_off_nothing_that_was_sent_is_recorded_at_Detailed(string route)
    {
        foreach (var request in Kinds().Where(r => Takes(route, r)))
        {
            var expected = request is ExecuteSqlRequest or ExecuteBatchDmlRequest ? null : NoteBefore(request);
            Assert.Equal(expected, (await Record(route, Options() with { LogSqlText = false }, request)).Content);

            Assert.Equal(Note(request), (await Record(route, Options(SpannerTrackingVerbosity.Raw) with { LogSqlText = false }, request)).Content);
        }
    }

    // ─── Random messages ─────────────────────────────────────

    /// <summary>
    /// The rules of every note, on messages with what no client has sent yet: nothing throws, line 1 is what it was or accounts for all of it,
    /// what stood below it still does, and history knows the call by what it knew it by, under each rule it keeps.
    /// </summary>
    [Fact]
    public void The_rules_hold_for_random_messages()
    {
        var random = new Random(203);
        var (shortened, carried) = (0, 0);
        for (var i = 0; i < 2_000; i++)
        {
            var request = RandomRequests.Next(random);
            var before = NoteBefore(request)!;

            var now = Note(request, random.Next(1, 12))!;

            AssertFirstLineAccountsFor(request, now);
            AssertKeeps(before, now);
            if (request is not CommitRequest)
                Assert.StartsWith(before, now, StringComparison.Ordinal);
            var max = random.Next(1, now.Length + 1);
            Assert.True(Keys(Capped(before, max)).SequenceEqual(Keys(Capped(now, max))) || request is CommitRequest, $"message {i} moved its key under a cap of {max} with the note\n{now}");
            var (was, its) = (Keys(before), Keys(now));
            Assert.True(was.SequenceEqual(its), $"message {i} moved its key from\n{string.Join('\n', was)}\nto\n{string.Join('\n', its)}\nwith the note\n{now}");
            Assert.True(HoldsWholeCharacters(now), now);
            if (now.Split('\n')[0] != before.Split('\n')[0]) shortened++;
            if (now.Length > before.Length) carried++;
        }
        // Both kinds are among them, or the facts above said nothing.
        Assert.InRange(shortened, 25, 1_000);
        Assert.InRange(carried, 1_000, 2_000);
    }

    /// <summary>Whether no character is cut in two: a half is no text, and a file that holds one is not written.</summary>
    private static bool HoldsWholeCharacters(string text)
    {
        for (var i = 0; i < text.Length; i++)
            if (char.IsSurrogate(text[i]) && !(char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[++i])))
                return false;
        return true;
    }

    /// <summary>Every line that stood under the first is there, in its order.</summary>
    private static void AssertKeeps(string before, string now)
    {
        var lines = now.Split('\n');
        var at = 1;
        foreach (var line in before.Split('\n').Skip(1))
        {
            while (at < lines.Length && lines[at] != line) at++;
            Assert.True(at++ < lines.Length, $"'{line}' is lost from\n{now}");
        }
    }

    // ─── What else reads a note ──────────────────────────────

    [Fact]
    public void A_note_is_made_only_for_a_record_that_is_made_and_once_for_it_and_its_phases()
    {
        TestPhaseContext.Reset();
        var (update, test) = (new SpannerOperationInfo(SpannerOperation.Update, "Orders"), Guid.NewGuid().ToString());
        List<SpannerTrackingVerbosity> Made(SpannerTrackingOptions options)
        {
            var made = new List<SpannerTrackingVerbosity>();
            new SpannerTracker(options).LogRequestAt(update, verbosity => { made.Add(verbosity); return "UPDATE Orders"; });
            return made;
        }

        var recorded = Options() with { CurrentTestInfoFetcher = () => ("A request", test) };
        Assert.Empty(Made(recorded with { ExcludedOperations = [SpannerOperation.Update] }));
        Assert.Empty(Made(recorded with { CurrentTestInfoFetcher = null }));
        Assert.Empty(Made(recorded with { Verbosity = SpannerTrackingVerbosity.Summarised }));
        Assert.Equal([SpannerTrackingVerbosity.Detailed], Made(recorded));
        Assert.Equal([SpannerTrackingVerbosity.Detailed, SpannerTrackingVerbosity.Raw], Made(recorded with { SetupVerbosity = SpannerTrackingVerbosity.Raw }));
    }

    [Fact]
    public async Task A_value_that_a_suite_redacts_is_redacted_in_the_note_and_in_each_phases()
    {
        TestPhaseContext.Reset();
        var redaction = new CaptureRedaction().RedactContent("ann@example.com", "***").RedactContent(@"Status: [^,}]+", "Status: ***");
        var options = Options() with { SetupVerbosity = SpannerTrackingVerbosity.Raw };
        var log = redaction.Apply(await Record("interceptor", options, First<CommitRequest>(c => c.Mutations.Count == 3)))!;

        foreach (var note in (string?[])[log.Content, log.SetupVariant!.Content, log.ActionVariant!.Content])
        {
            Assert.DoesNotContain("ann@", note, StringComparison.Ordinal);
            Assert.Contains("UPSERT Customers {CustomerId: cust-7, Email: ***}", note, StringComparison.Ordinal);
            // A pattern that looks for the column finds the row written, as it finds the row read.
            Assert.Contains("INSERT Orders {CustomerId: cust-7, OrderId: 1, Status: ***}", note, StringComparison.Ordinal);
        }

        // By its own text, as it was sent, however many lines it has.
        var key = "-----BEGIN PRIVATE KEY-----\r\nMIIEvQIBADANBg\r\n-----END PRIVATE KEY-----\r\n";
        var statement = new ExecuteSqlRequest { Sql = "UPDATE T SET K = @key WHERE Id = @id", Params = Parameters(("key", Value.ForString(key)), ("id", Value.ForString("7"))) };
        var batch = new ExecuteBatchDmlRequest { Statements = { new ExecuteBatchDmlRequest.Types.Statement { Sql = statement.Sql, Params = statement.Params }, new ExecuteBatchDmlRequest.Types.Statement { Sql = "DELETE FROM T WHERE TRUE" } } };
        var byItsText = new CaptureRedaction().RedactContent(new System.Text.RegularExpressions.Regex(System.Text.RegularExpressions.Regex.Escape(key)), "***");
        foreach (var request in (IMessage[])[statement, batch, Inserts(1, status: _ => key)])
        {
            var note = byItsText.Apply(await Record("interceptor", Options(), request))!.Content!;
            Assert.Contains("***", note, StringComparison.Ordinal);
            Assert.DoesNotContain("MIIEvQ", note, StringComparison.Ordinal);
        }
    }

    /// <summary>A diagram draws a note of which a tenth is control characters as <c>[binary content]</c>, and with the value went the statement or the table.</summary>
    [Fact]
    public void A_control_character_in_a_value_is_written_out()
    {
        Assert.Equal("""a\u0001\u001Fb""", SpannerValueText.Of(Value.ForString("a\u0001\u001fb")));
        Assert.Equal("a\tb\r\nc", SpannerValueText.Of(Value.ForString("a\tb\r\nc")));

        var odd = new string('\u0002', 20);
        foreach (var request in (IMessage[])[new ExecuteSqlRequest { Sql = "SELECT * FROM T WHERE K = @k", Params = Parameters(("k", Value.ForString(odd))) }, Inserts(1, status: _ => odd), new ReadRequest { Table = "T", KeySet = new KeySet { Keys = { Row(odd) } } }])
            Assert.False(Kronikol.PlantUml.PlantUmlCreator.IsBinaryContent(Note(request)));
    }

    /// <summary>The hint that a report's values are missing is not given for a call that has them, or that has no statement.</summary>
    [Fact]
    public void The_hint_is_quiet_on_every_note_that_has_its_values_and_speaks_on_those_that_had_none()
    {
        foreach (var (_, request) in Sent)
        {
            var asks = request switch
            {
                ExecuteSqlRequest sql => sql.Params is { Fields.Count: > 0 },
                ExecuteBatchDmlRequest batch => batch.Statements.Any(s => s.Params is { Fields.Count: > 0 }),
                _ => false
            };
            Assert.False(ParameterCaptureHint.Applies("Spanner", Note(request)), Note(request));
            Assert.True(ParameterCaptureHint.Applies("Spanner", NoteBefore(request)) == asks, NoteBefore(request));
        }

        // Whatever was sent, and whatever was not: a statement whose parameters are missing was sent without them, and says so.
        var random = new Random(203);
        for (var i = 0; i < 1_000; i++)
            if (RandomRequests.Next(random) is var request)
                Assert.False(ParameterCaptureHint.Applies("Spanner", Note(request)), Note(request));
    }
}
