using System.Net;
using Kronikol.Sql;
using Kronikol.Tracking;

namespace Kronikol.Tests.Tracking;

[Collection("DiagramsFetcher")]
public class CaptureRedactionTests : IDisposable
{
    public CaptureRedactionTests() => RequestResponseLogger.Redaction = null;

    public void Dispose() => RequestResponseLogger.Redaction = null;

    private static RequestResponseLog Entry(string testId, (string, string?)[] headers, string? content = null) => new(
        "Test", testId, HttpMethod.Get, content, new Uri("http://api.example.com/orders"), headers,
        "OrderApi", "Test", RequestResponseType.Request, Guid.NewGuid(), Guid.NewGuid(), false);

    [Fact]
    public void Secrets_preset_replaces_credential_header_values_before_storage()
    {
        RequestResponseLogger.Redaction = CaptureRedaction.Secrets();
        var testId = Guid.NewGuid().ToString();

        RequestResponseLogger.Log(Entry(testId, [("Authorization", "Bearer top-secret"), ("Cookie", "session=abc"), ("Accept", "application/json")]));

        var stored = Assert.Single(RequestResponseLogger.RequestAndResponseLogs.Where(l => l.TestId == testId));
        Assert.Equal("[REDACTED]", stored.Headers.Single(h => h.Key == "Authorization").Value);
        Assert.Equal("[REDACTED]", stored.Headers.Single(h => h.Key == "Cookie").Value);
        Assert.Equal("application/json", stored.Headers.Single(h => h.Key == "Accept").Value);
        Assert.DoesNotContain(RequestResponseLogger.RequestAndResponseLogs.Where(l => l.TestId == testId),
            l => l.Headers.Any(h => h.Value?.Contains("top-secret") == true));
    }

    [Fact]
    public void Header_matching_is_case_insensitive_and_drop_mode_removes_the_header()
    {
        RequestResponseLogger.Redaction = new CaptureRedaction(["x-api-key"]) { DropHeaders = true };
        var testId = Guid.NewGuid().ToString();

        RequestResponseLogger.Log(Entry(testId, [("X-API-KEY", "k-123"), ("Accept", "*/*")]));

        var stored = Assert.Single(RequestResponseLogger.RequestAndResponseLogs.Where(l => l.TestId == testId));
        Assert.DoesNotContain(stored.Headers, h => h.Key.Equals("x-api-key", StringComparison.OrdinalIgnoreCase));
        Assert.Single(stored.Headers);
    }

    [Fact]
    public void Content_patterns_scrub_tokens_inside_bodies()
    {
        RequestResponseLogger.Redaction = CaptureRedaction.Secrets().RedactContent(@"Bearer\s+[A-Za-z0-9\-_\.]+", "Bearer [REDACTED]");
        var testId = Guid.NewGuid().ToString();

        RequestResponseLogger.Log(Entry(testId, [], """{"auth":"Bearer abc.def.ghi","ok":true}"""));

        var stored = Assert.Single(RequestResponseLogger.RequestAndResponseLogs.Where(l => l.TestId == testId));
        Assert.Equal("""{"auth":"Bearer [REDACTED]","ok":true}""", stored.Content);
    }

    [Fact]
    public void Content_patterns_scrub_a_calls_error_too()
    {
        // A capturer that reads a service's failure stores the service's own words as the call's Error, and a MongoDB
        // errmsg quotes the key that collided. The patterns that keep a value out of the content keep it out of Error.
        RequestResponseLogger.Redaction = CaptureRedaction.Secrets().RedactContent(@"[\w.+-]+@[\w-]+\.[\w.]+", "[email]");
        var testId = Guid.NewGuid().ToString();

        RequestResponseLogger.Log(Entry(testId, [], "{ \"n\" : 0 }") with
        {
            Type = RequestResponseType.Response,
            Error = "E11000 duplicate key error collection: app.users index: email_1 dup key: { email: \"ada@example.com\" }",
        });

        var stored = Assert.Single(RequestResponseLogger.RequestAndResponseLogs.Where(l => l.TestId == testId));
        Assert.Equal("E11000 duplicate key error collection: app.users index: email_1 dup key: { email: \"[email]\" }", stored.Error);
    }

    [Fact]
    public void Custom_hook_can_drop_an_entry_entirely()
    {
        RequestResponseLogger.Redaction = new CaptureRedaction([]) { Custom = log => log.Uri.AbsolutePath.Contains("health") ? null : log };
        var testId = Guid.NewGuid().ToString();

        RequestResponseLogger.Log(Entry(testId, []) with { Uri = new Uri("http://api.example.com/health") });
        RequestResponseLogger.Log(Entry(testId, []));

        Assert.Single(RequestResponseLogger.RequestAndResponseLogs.Where(l => l.TestId == testId));
    }

    [Fact]
    public void Redaction_runs_before_content_truncation()
    {
        RequestResponseLogger.Redaction = CaptureRedaction.Secrets().RedactContent("secret", "***");
        RequestResponseLogger.MaxContentLength = 8;
        try
        {
            var testId = Guid.NewGuid().ToString();
            RequestResponseLogger.Log(Entry(testId, [], "secret-value-that-is-long"));
            var stored = Assert.Single(RequestResponseLogger.RequestAndResponseLogs.Where(l => l.TestId == testId));
            Assert.StartsWith("***-valu", stored.Content);
            Assert.Contains("truncated", stored.Content);
        }
        finally
        {
            RequestResponseLogger.MaxContentLength = null;
        }
    }

    /// <summary>
    /// A long value is cut for its note before the note is redacted, and the beginning of a token is no match for a pattern that describes all of it: 500
    /// characters of one stood in the report (#203).
    /// </summary>
    [Fact]
    public void A_value_that_is_cut_for_a_note_is_redacted_whole_before()
    {
        RequestResponseLogger.Redaction = new CaptureRedaction().RedactContent(@"eyJ[\w-]+\.[\w-]+\.[\w-]+", "[token]");
        var token = "eyJ" + new string('a', 400) + "." + new string('b', 400) + "." + new string('c', 260);

        // In a row, a scalar and a parameter: nothing is left of it, and nothing to say how long it was.
        Assert.Equal("[token]", SqlRowFormatter.FormatCellValue(token, 500));
        Assert.Equal("[token]", SqlRowFormatter.ScalarText(token, 500));
        Assert.Equal("@t=[token]", SqlRowFormatter.Parameter("@t", token, 500));
        Assert.Equal("@t=Bearer [token] and on", SqlRowFormatter.Parameter("@t", "Bearer " + token + " and on", 500));
        // And where there is more of the value than is shown, what is shown is cut as it was.
        var (before, after) = (new string('x', 299) + " ", " " + new string('y', 400));
        Assert.Equal(before + "[token]" + after[..193] + $"... ({before.Length + token.Length + after.Length} chars)", SqlRowFormatter.ScalarText(before + token + after, 500));
        var large = token + " " + new string('z', 1_000_000);
        Assert.Equal("[token] " + new string('z', 492) + $"... ({large.Length} chars)", SqlRowFormatter.ScalarText(large, 500));
        // So much of it a secret that nothing is left to show, and still it was longer.
        RequestResponseLogger.Redaction = new CaptureRedaction().RedactContent("z+", "");
        Assert.Equal("... (1000000 chars)", SqlRowFormatter.ScalarText(new string('z', 1_000_000), 500));
    }

    /// <summary>A value of several lines stands in its note as it was sent, so a suite that looks for a key by its text finds it.</summary>
    [Fact]
    public void A_key_of_several_lines_is_found_as_it_was_sent()
    {
        var key = "-----BEGIN PRIVATE KEY-----\r\nMIIEvQIBADANBg\r\nkqhkiG9w0BAQEF\r\n-----END PRIVATE KEY-----\r\n";
        var note = SqlRowFormatter.WithParameters("UPDATE T SET K = @key WHERE Id = @id", string.Join(", ", SqlRowFormatter.Parameter("@key", key), SqlRowFormatter.Parameter("@id", 7)));
        var redaction = new CaptureRedaction().RedactContent(new System.Text.RegularExpressions.Regex(System.Text.RegularExpressions.Regex.Escape(key)), "***");

        Assert.Equal("UPDATE T SET K = @key WHERE Id = @id\n-- Parameters: @key=***, @id=7", redaction.Apply(Entry("t", [], note))!.Content);
    }

    [Fact]
    public void No_redaction_configured_stores_entries_verbatim()
    {
        var testId = Guid.NewGuid().ToString();
        RequestResponseLogger.Log(Entry(testId, [("Authorization", "Bearer raw")]));
        var stored = Assert.Single(RequestResponseLogger.RequestAndResponseLogs.Where(l => l.TestId == testId));
        Assert.Equal("Bearer raw", stored.Headers.Single().Value);
    }

    [Fact]
    public void Phase_variants_are_redacted_too()
    {
        var redaction = CaptureRedaction.Secrets();
        var log = Entry("t", [("Authorization", "x")]) with
        {
            SetupVariant = new PhaseVariant(HttpMethod.Get, new Uri("http://a/b"), "body", [("Authorization", "setup-secret")], false),
        };

        var result = redaction.Apply(log)!;

        Assert.Equal("[REDACTED]", result.SetupVariant!.Headers.Single().Value);
        Assert.Equal("[REDACTED]", result.Headers.Single().Value);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Secret_never_reaches_the_report_data_file_when_redaction_is_on(bool compressReport)
    {
        RequestResponseLogger.Redaction = CaptureRedaction.Secrets();
        var testId = "redact-" + Guid.NewGuid().ToString("N");
        RequestResponseLogger.LogPair("Secret test", testId, HttpMethod.Get, new Uri("http://api/x"), "Api", "Test");
        // LogPair has no headers; log a raw entry with a secret header too.
        RequestResponseLogger.Log(Entry(testId, [("Authorization", "Bearer never-on-disk")]) with { Type = RequestResponseType.Request });

        var dir = Path.Combine(Path.GetTempPath(), "kronikol-redact-" + Guid.NewGuid().ToString("N"));
        try
        {
            var options = new ReportConfigurationOptions
            {
                ReportsFolderPath = dir,
                InternalFlowTracking = false,
                GenerateComponentDiagram = false,
                GenerateSpecificationsReport = false,
                GenerateSpecificationsData = false,
                CompressTestRunReport = compressReport,
            };
            DefaultDiagramsFetcher.Reset();
            Kronikol.Reports.ReportGenerator.CreateStandardReportsWithDiagrams(
                [new Kronikol.Reports.Feature { DisplayName = "F", Scenarios = [new Kronikol.Reports.Scenario { Id = testId, DisplayName = "Secret test", Result = Kronikol.Reports.ExecutionResult.Passed }] }],
                DateTime.UtcNow.AddMinutes(-1), DateTime.UtcNow, options);
            DefaultDiagramsFetcher.Reset();

            // Through the decoder: the bytes of a compressed file hold no text to search (F13).
            var json = ReportFile.Read(Path.Combine(dir, compressReport ? "TestRunReport.krkl" : "TestRunReport.json"));
            Assert.DoesNotContain("never-on-disk", json);
            Assert.Contains("[REDACTED]", json);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { /* best effort */ }
        }
    }
}
