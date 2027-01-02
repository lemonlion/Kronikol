using Kronikol.Constants;
using Kronikol.Query;
using Kronikol.Reports;
using Kronikol.Tracking;

namespace Kronikol.Tests.Reports;

/// <summary>
/// The hint that closes a specific dead end (LLM_FRIENDLY_PLAN M2.2): a failing SQL call whose statement
/// reads <c>WHERE id = @p0</c> and never says what <c>@p0</c> was. The values are not in the report and
/// no amount of querying will find them, so the only useful answer is "turn the capture on and run it
/// again" — which the report should say rather than leave a reader hunting.
/// <para>What makes it a real trap: <c>LogParameters</c> alone changes nothing. The parameter block is
/// appended only at <c>Raw</c> verbosity and the default is <c>Detailed</c>, so a hint naming only
/// <c>LogParameters</c> would send someone to a setting that does not fix it.</para>
/// </summary>
public class ParameterCaptureHintTests
{
    [Theory]
    [InlineData("SELECT * FROM orders WHERE id = @p0")]
    [InlineData("SELECT * FROM orders WHERE id = $1")]
    [InlineData("SELECT * FROM orders WHERE id = :orderId")]
    [InlineData("UPDATE orders SET total = ? WHERE id = ?")]
    public void A_statement_with_placeholders_and_no_values_earns_the_hint(string statement)
    {
        Assert.True(ParameterCaptureHint.Applies(DependencyCategories.PostgreSQL, statement));
    }

    [Fact]
    public void A_statement_whose_parameters_were_captured_does_not()
    {
        // The literal marker all three trackers write (SqlDiagnosticTracker, Dapper, Spanner).
        Assert.False(ParameterCaptureHint.Applies(DependencyCategories.SQL,
            "SELECT * FROM orders WHERE id = @p0\n-- Parameters: @p0=4173"));
    }

    [Fact]
    public void A_statement_with_its_values_inline_does_not()
    {
        Assert.False(ParameterCaptureHint.Applies(DependencyCategories.SqlServer,
            "SELECT * FROM orders WHERE id = 4173"));
    }

    [Theory]
    [InlineData(DependencyCategories.HTTP, "GET /orders?id=4173")]
    [InlineData(DependencyCategories.HTTP, "POST http://payments:8080/charge")]
    [InlineData(DependencyCategories.Elasticsearch, "{ \"query\": { \"term\": { \"id\": 4173 } } }")]
    [InlineData(DependencyCategories.MongoDB, "db.orders.find({ email: \"a@b.com\" })")]
    public void Nothing_outside_the_sql_family_earns_it(string category, string content)
    {
        // `?` in a query string, `:` in a host:port, `@` in an email — every one of these would trip a
        // naive placeholder scan, which is why the hint is scoped to the SQL-ish categories.
        Assert.False(ParameterCaptureHint.Applies(category, content));
    }

    // ─── A note that is more than its statement (#203) ────────

    /// <summary>
    /// A Spanner commit's and a read's note name what they write and read and list it, so nothing in them is a placeholder, whatever a value says.
    /// The scan took values for placeholders: @ann, $100, ?id=1 and the :true of a JSON text.
    /// </summary>
    [Theory]
    [InlineData("INSERT Users; UPDATE Users")]
    [InlineData("INSERT Users@n{Handle: @ann, Price: $100 off, Link: https://example.com/?id=1, Doc: {~active~:true}}")]
    [InlineData("INSERT Users; UPDATE `Order Lines`@nINSERT Users {Handle: @ann}@nUPDATE `Order Lines` {Handle: :handle}")]
    [InlineData("DELETE Users@nkey (@ann)")]
    [InlineData("DELETE Users@nkeys >= (@ann) and < (@bob)")]
    [InlineData("DELETE Users; UPSERT Users@nDELETE Users all keys@nUPSERT Users {Handle: @ann}")]
    [InlineData("INSERT Users; ... (4991 more: 4991 INSERT Users)@n{Handle: @ann}@n... (4990 more rows not shown)")]
    [InlineData("Unknown mutation; INSERT Users@nINSERT Users {Handle: @ann}")]
    [InlineData("Read table: Users@nindex ByHandle@ncolumns Handle@nkey (@ann)@nlimit 5")]
    [InlineData("Commit (no mutations)")]
    public void A_spanner_note_that_holds_no_statement_has_no_placeholder(string note) =>
        Assert.False(ParameterCaptureHint.Applies(DependencyCategories.Spanner, Written(note)));

    [Theory]
    [InlineData("UPDATE Orders@nSET Status = @p0 WHERE OrderId = @p1")]
    [InlineData("UPDATE Orders SET Status = @p0")]
    [InlineData("INSERT Orders (Id) VALUES (@id)")]
    [InlineData("DELETE Orders WHERE Id = @id")]
    [InlineData("DELETE Orders@r@nWHERE Id = $1")]
    [InlineData("SELECT * FROM Orders WHERE Id = @id")]
    [InlineData("UPDATE A SET B = @p0@nUPDATE A SET B = @p0")]
    public void A_spanner_statement_as_5_45_4_recorded_it_still_earns_the_hint(string note)
    {
        Assert.True(ParameterCaptureHint.Applies(DependencyCategories.Spanner, Written(note)));
        Assert.False(ParameterCaptureHint.Applies(DependencyCategories.Spanner, Written(note + "@n-- Parameters: p0=1")));
        // Sent without them, and the note says so: there is nothing to turn on, and what is missing is the fault.
        Assert.False(ParameterCaptureHint.Applies(DependencyCategories.Spanner, Written(note + "@n-- Parameters: none")));
    }

    /// <summary>Neither of Spanner's dialects has a parameter of another form, and its graph queries have labels that look like one.</summary>
    [Theory]
    [InlineData("GRAPH G MATCH (a:Person)-[:KNOWS]->(b:Person) RETURN a.name")]
    [InlineData("SELECT Doc ? 'a' FROM T")]
    [InlineData("SELECT * FROM T WHERE a = 1::bigint AND b = 'x:y'")]
    public void What_looks_like_another_databases_parameter_is_none_of_spanners(string statement)
    {
        Assert.False(ParameterCaptureHint.Applies(DependencyCategories.Spanner, statement));
        Assert.True(ParameterCaptureHint.Applies(DependencyCategories.Spanner, statement + " -- @id"));
    }

    /// <summary>
    /// A BigQuery call's note is its body as it was sent, its parameters with it, so nothing that was sent is missing and there is nothing to turn on.
    /// Every body earned the hint, for the <c>:false</c> of useLegacySql. And one that is no whole text, with half a character in it, is a body like any other:
    /// it cost the run its <c>Failures.md</c>.
    /// </summary>
    [Theory]
    [InlineData("{~query~:~SELECT * FROM t WHERE id = @id~,~useLegacySql~:false}", false)]
    [InlineData("{~configuration~:{~query~:{~query~:~SELECT * FROM t WHERE id = ?~,~useLegacySql~:false}}}", false)]
    [InlineData("{~query~:~SELECT * FROM t WHERE id = @id~,~queryParameters~:[]}", false)]
    [InlineData("{~query~:~SELECT * FROM t WHERE a = 'x\\uD83D' AND id = @id~}", false)]
    [InlineData("{~query~:~SELECT * FROM t WHERE a = 'x\uD83D' AND id = @id~}", false)]
    [InlineData("{~query~:~SELECT * FROM t~,~useLegacySql~:false}", false)]
    [InlineData("{~query~:~SELECT * FROM t WHERE id = @id~,~parameterMode~:~NAMED~,~queryParameters~:[{~name~:~id~,~parameterValue~:{~value~:~5~}}]}", false)]
    [InlineData("{~configuration~:{~query~:{~query~:~SELECT @id~,~queryParameters~:[{~name~:~id~}]}}}", false)]
    [InlineData("{~rows~:[{~json~:{~handle~:~@ann~,~price~:~$100~,~query~:~@x~}}]}", false)]
    [InlineData("[{~query~:~SELECT @id~}]", false)]
    [InlineData("{~query~:5,~a~:~@x~}", false)]
    [InlineData("{~query~:~SELECT * FROM t WHERE id = @id~,~truncat", false)]
    [InlineData("SELECT * FROM t WHERE id = @id", true)]
    public void A_bigquery_body_has_all_that_was_sent(string body, bool applies) =>
        Assert.Equal(applies, ParameterCaptureHint.Applies(DependencyCategories.BigQuery, Written(body)));

    // ~ is a quote, @n and @r a line's end.
    private static string Written(string text) => text.Replace('~', '"').Replace("@n", "\n").Replace("@r", "\r");

    [Fact]
    public void The_advice_for_spanner_is_what_helps_there()
    {
        // LogParameters is obsolete on its options and Raw changed nothing on the routes that left the values out.
        var advice = ParameterCaptureHint.MessageFor(DependencyCategories.Spanner);

        Assert.DoesNotContain("LogParameters", advice, StringComparison.Ordinal);
        Assert.Contains("MaxRequestRows", advice, StringComparison.Ordinal);
        Assert.Contains("5.47.0", advice, StringComparison.Ordinal);
        foreach (var category in (string?[])[DependencyCategories.PostgreSQL, DependencyCategories.BigQuery, null])
            Assert.Equal(ParameterCaptureHint.Message, ParameterCaptureHint.MessageFor(category));
    }

    [Fact]
    public void The_hint_names_both_settings_and_is_honest_about_ef_core()
    {
        // LogParameters alone does nothing at the default verbosity, and the EF Core interceptor has no
        // parameter capture at all — yet it stamps the same SQL category, so the text has to hold for
        // a reader who is using it.
        Assert.Contains("LogParameters", ParameterCaptureHint.Message);
        Assert.Contains("Raw", ParameterCaptureHint.Message);
        Assert.Contains("EF Core", ParameterCaptureHint.Message);
    }

    // ─── Where it surfaces ─────────────────────────────────────

    private static Feature[] FailingWithSql(string testId) =>
    [
        new Feature
        {
            DisplayName = "Checkout",
            Scenarios =
            [
                new Scenario
                {
                    Id = testId, DisplayName = "Pay", Result = ExecutionResult.Failed,
                    ErrorMessage = "no rows",
                    Steps = [new ScenarioStep { Keyword = "Then", Text = "the order is there", Status = ExecutionResult.Failed }]
                }
            ]
        }
    ];

    private static RequestResponseLog[] SqlCall(string testId, string statement) =>
    [
        new(testId, testId, "SELECT", statement, new Uri("sql://orders/orders"), [], "orders-db", "test",
            RequestResponseType.Request, Guid.NewGuid(), Guid.NewGuid(), false)
        {
            DependencyCategory = DependencyCategories.PostgreSQL,
            Timestamp = new DateTime(2026, 1, 1, 10, 0, 0, DateTimeKind.Utc)
        }
    ];

    [Fact]
    public void The_digest_says_it_once_however_many_statements_there_are()
    {
        var logs = SqlCall("h1", "SELECT * FROM orders WHERE id = @p0")
            .Concat(SqlCall("h1", "SELECT * FROM lines WHERE order_id = @p0")).ToArray();

        var digest = FailuresDigestGenerator.Generate(FailingWithSql("h1"), logs, "TestRunReport", "3.1.0");

        // Once: a run configured this way has it on every statement, and repeating it buries the failures.
        var occurrences = digest.Markdown.Split("Parameters were not captured").Length - 1;
        Assert.Equal(1, occurrences);
        Assert.Contains("LogParameters", digest.Markdown);
    }

    [Fact]
    public void The_digest_stays_quiet_when_the_values_were_captured()
    {
        var logs = SqlCall("h2", "SELECT * FROM orders WHERE id = @p0\n-- Parameters: @p0=4173");

        var digest = FailuresDigestGenerator.Generate(FailingWithSql("h2"), logs, "TestRunReport", "3.1.0");

        Assert.DoesNotContain("Parameters were not captured", digest.Markdown);
    }

    private static RequestResponseLog[] SpannerCall(string testId, string label, string note) =>
        [.. SqlCall(testId, note).Select(log => log with { Method = label, DependencyCategory = DependencyCategories.Spanner, Uri = new Uri("spanner:///Users") })];

    /// <summary>
    /// A commit's note holds what it wrote from 5.47.0 on. The digest quotes its first line and gives an address for the rest, as it does for any
    /// body, and the values in it, which look like placeholders here, are no reason to say that they are missing.
    /// </summary>
    [Fact]
    public void The_digest_of_a_spanner_write_holds_none_of_its_values_and_no_hint()
    {
        const string values = "{Id: cust-7, Handle: @ann, Price: $100 off, Link: https://example.com/?id=1, Doc: {\"active\":true}}";
        var logs = SpannerCall("h5", "INSERT INTO Users", "INSERT Users; UPDATE Users\nINSERT Users " + values + "\nUPDATE Users " + values);

        var digest = FailuresDigestGenerator.Generate(FailingWithSql("h5"), logs, "TestRunReport", "5.47.0");

        Assert.Contains("INSERT Users; UPDATE Users", digest.Markdown, StringComparison.Ordinal);
        foreach (var file in (string[])[digest.Markdown, digest.Jsonl])
            foreach (var value in (string[])["cust-7", "@ann", "$100", "example.com", "active", "Parameters were not captured"])
                Assert.DoesNotContain(value, file, StringComparison.Ordinal);
    }

    [Fact]
    public void The_digest_gives_each_kind_of_call_the_advice_that_helps_it_once()
    {
        var spanner = SpannerCall("h6", "UPDATE Users", "UPDATE Users SET Handle = @p0");
        var both = spanner.Concat(SqlCall("h6", "SELECT * FROM orders WHERE id = @p0")).Concat(SpannerCall("h6", "UPDATE Users", "UPDATE Users SET Name = @p0")).ToArray();

        var (alone, together) = (FailuresDigestGenerator.Generate(FailingWithSql("h6"), spanner, "TestRunReport", "5.47.0").Markdown, FailuresDigestGenerator.Generate(FailingWithSql("h6"), both, "TestRunReport", "5.47.0").Markdown);

        Assert.Contains("MaxRequestRows", alone, StringComparison.Ordinal);
        Assert.DoesNotContain("LogParameters", alone, StringComparison.Ordinal);
        Assert.Equal(2, together.Split("Parameters were not captured").Length - 1);
        Assert.Contains("MaxRequestRows", together, StringComparison.Ordinal);
        Assert.Contains("LogParameters", together, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("UPDATE Users SET Handle = @p0", "MaxRequestRows")]
    [InlineData("INSERT Users@n{Handle: @ann}", null)]
    public void Query_failures_says_of_a_spanner_call_what_the_digest_does(string note, string? says)
    {
        var directory = Directory.CreateTempSubdirectory("kronikol-paramhint").FullName;
        try
        {
            var report = Path.Combine(directory, "TestRunReport.json");
            File.Move(ReportGenerator.GenerateTestRunReportData(FailingWithSql("h7"), DateTime.UtcNow, DateTime.UtcNow, $"Hint_{Guid.NewGuid():N}.json", DataFormat.Json,
                trackedLogs: SpannerCall("h7", "UPDATE Users", Written(note))), report, overwrite: true);
            var output = new StringWriter();

            Assert.Equal(0, Kronikol.Query.QueryCommand.Run(["failures", report], output, new StringWriter()));

            Assert.DoesNotContain("LogParameters", output.ToString(), StringComparison.Ordinal);
            Assert.Equal(says is not null, output.ToString().Contains("were captured with placeholders and no values", StringComparison.Ordinal));
            if (says is not null)
                Assert.Contains(says, output.ToString(), StringComparison.Ordinal);
        }
        finally
        {
            try { Directory.Delete(directory, true); } catch (IOException) { }
        }
    }

    [Fact]
    public void Query_failures_says_it_too_and_a_green_run_reads_no_payloads()
    {
        var directory = Directory.CreateTempSubdirectory("kronikol-paramhint").FullName;
        try
        {
            var report = Path.Combine(directory, "TestRunReport.json");
            File.Move(ReportGenerator.GenerateTestRunReportData(
                FailingWithSql("h3"), DateTime.UtcNow, DateTime.UtcNow,
                $"Hint_{Guid.NewGuid():N}.json", DataFormat.Json,
                trackedLogs: SqlCall("h3", "SELECT * FROM orders WHERE id = @p0")), report, overwrite: true);

            var output = new StringWriter();
            Assert.Equal(0, Kronikol.Query.QueryCommand.Run(["failures", report], output, new StringWriter()));
            Assert.Contains("LogParameters", output.ToString());

            // A green run must not pay for the check at all - the statement is never read.
            var green = FailingWithSql("h4");
            green[0].Scenarios[0].Result = ExecutionResult.Passed;
            green[0].Scenarios[0].Steps![0].Status = ExecutionResult.Passed;
            green[0].Scenarios[0].ErrorMessage = null;
            var greenReport = Path.Combine(directory, "Green.json");
            File.Move(ReportGenerator.GenerateTestRunReportData(
                green, DateTime.UtcNow, DateTime.UtcNow,
                $"Hint_{Guid.NewGuid():N}.json", DataFormat.Json,
                trackedLogs: SqlCall("h4", "SELECT * FROM orders WHERE id = @p0")), greenReport, overwrite: true);

            var greenOutput = new StringWriter();
            Assert.Equal(0, Kronikol.Query.QueryCommand.Run(["failures", greenReport], greenOutput, new StringWriter()));
            Assert.Contains("nothing failed", greenOutput.ToString());
            Assert.DoesNotContain("LogParameters", greenOutput.ToString());
        }
        finally
        {
            try { Directory.Delete(directory, true); } catch (IOException) { }
        }
    }
}
