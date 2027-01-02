using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Kronikol.History;
using Kronikol.Reports;
using Kronikol.Tests.Reports;
using Kronikol.Tracking;

namespace Kronikol.Tests.Tracking;

/// <summary>
/// Which files of a run hold a credential a URL carried, wherever a record held the URL (#221,
/// plans/URL_CREDENTIALS_PLAN.md). Each place has a credential of its own, so a failure names the place and the file; and
/// a run with redaction off has to find every one of them, so a place the search cannot see fails too.
/// </summary>
[Collection("DiagramsFetcher")]
public partial class UrlCredentialFilesTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("kronikol-url-credentials").FullName;

    public UrlCredentialFilesTests() => RequestResponseLogger.Redaction = null;

    public void Dispose()
    {
        RequestResponseLogger.Redaction = null;
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
        GC.SuppressFinalize(this);
    }

    private const string Plain = "https://api.example/v1/x";

    private static string Signed(string secret) => "https://api.example/v1/x?sig=" + secret;

    private static PhaseVariant Variant(string secret) => new(HttpMethod.Get, new Uri(Signed(secret)), null, [], false);

    /// <summary>Every place a record can hold a URL, and a header and a mark beside them.</summary>
    private static readonly (string Place, Func<RequestResponseLog, string, RequestResponseLog> Put)[] Places =
    [
        ("a secret header", (log, secret) => log with { Headers = [("x-api-key", secret)] }),
        ("the query", (log, secret) => log with { Uri = new Uri(Signed(secret)) }),
        ("a request nobody answered", (log, secret) => log with { Uri = new Uri(Signed(secret)) }),
        ("the fragment", (log, secret) => log with { Uri = new Uri(Plain + "#access_token=" + secret) }),
        ("the user info", (log, secret) => log with { Uri = new Uri($"https://user:{secret}@api.example/v1/x") }),
        ("a header that holds a URL", (log, secret) => log with { Headers = [("Location", Signed(secret))] }),
        ("the error", (log, secret) => log with { Error = "No answer for GET " + Signed(secret) }),
        ("a failed call's note", (log, secret) => log with { Error = "no answer", Content = "HttpRequestException: no answer for GET " + Signed(secret) }),
        ("the setup variant", (log, secret) => log with { SetupVariant = Variant(secret) }),
        ("the action variant", (log, secret) => log with { ActionVariant = Variant(secret) }),
        ("an action's label", (log, secret) => log with { IsUserAction = true, Method = "Navigate to " + Signed(secret) }),
        ("an action's note", (log, secret) => log with { IsUserAction = true, Method = "Navigate", Content = $"page.goto({Signed(secret)})" }),
        ("an older rule's mark", (log, secret) => log with { RecordedBefore9 = new RecordedBefore(HttpMethod.Get, new Uri(Signed(secret))) })
    ];

    private static string SecretOf(int place) => $"S3CRET{place}q{place}z";

    /// <summary>A run that made one call for each place, in a folder of its own, which it returns.</summary>
    private string Run(DataFormat format, bool compressed)
    {
        var folder = Path.Combine(_dir, Guid.NewGuid().ToString("N"));
        using (RequestResponseLogger.IsolateForTests())
        {
            var scenarios = new List<Scenario>();
            for (var i = 0; i < Places.Length; i++)
            {
                var id = $"url-credential-{i}";
                var pair = Guid.NewGuid();
                RequestResponseLog Entry(RequestResponseType type) => new(Places[i].Place, id, HttpMethod.Get, null, new Uri(Plain), [],
                    "Api", "App", type, Guid.NewGuid(), pair, false, type == RequestResponseType.Response ? HttpStatusCode.OK : null);
                // A setup variant is drawn for a call before the action began, an action variant for one after it.
                void ActionStarts() => RequestResponseLogger.Log(Entry(RequestResponseType.Request) with { RequestResponseId = Guid.NewGuid(), IsActionStart = true });
                if (Places[i].Place == "the action variant")
                    ActionStarts();
                RequestResponseLogger.Log(Places[i].Put(Entry(RequestResponseType.Request), SecretOf(i)));
                if (Places[i].Place != "a request nobody answered")   // which the diagnostic report lists
                    RequestResponseLogger.Log(Places[i].Put(Entry(RequestResponseType.Response), SecretOf(i)));
                if (Places[i].Place == "the setup variant")
                    ActionStarts();
                scenarios.Add(new Scenario { Id = id, DisplayName = Places[i].Place, Result = ExecutionResult.Failed, ErrorMessage = "expected 200", Duration = TimeSpan.FromSeconds(1) });
            }

            ReportGenerator.CreateStandardReportsWithDiagrams([new Feature { DisplayName = "Credentials", Scenarios = [.. scenarios] }], DateTime.UtcNow.AddMinutes(-1), DateTime.UtcNow,
                new ReportConfigurationOptions
                {
                    ReportsFolderPath = folder, SuiteName = "UrlCredentials", TestRunReportDataFormat = format, CompressTestRunReport = compressed,
                    GenerateMergeableData = true, GenerateCtrfReport = true, GenerateSpecificationsMarkdown = true, GenerateTestRunReportSchema = true,
                    DiagnosticMode = true, WriteCiSummary = true, ShowScenarioHistory = true, WriteRunSummaryToConsole = false,
                    HistoryFilePath = Path.Combine(folder, "ledger", "history.jsonl"), HistoryBranch = "",
                    // A fragment carries the run's calls before any rule only where the suite has templates of its own.
                    HistoryShapeTemplates = [new HistoryShapeTemplate("no-path-holds-this", "{x}")]
                });
        }
        return folder;
    }

    /// <summary>Which files hold which place's credential, each file read as its reader gets it, everything in it unpacked.</summary>
    private static List<string> Held(string folder)
    {
        var held = new List<string>();
        foreach (var file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            var text = Text(file);
            for (var i = 0; i < Places.Length; i++)
                if (text.Contains(SecretOf(i), StringComparison.Ordinal))
                    held.Add($"{Places[i].Place} in {Path.GetFileName(file)}");
        }
        return held;
    }

    private static string Text(string file) => Unpacked(Path.GetExtension(file) switch
    {
        ".html" => ReportHtml.Read(file),
        ".krkl" => ReportFile.Read(file),
        _ => File.ReadAllText(file)
    });

    /// <summary>
    /// The search sees each place, and in each file that prints an address: with redaction off every credential is in some
    /// file. The mark is only in the fragment, whose paths hold no values.
    /// </summary>
    [Fact]
    public void The_search_finds_each_of_them_with_redaction_off()
    {
        var held = Held(Run(DataFormat.Json, compressed: true));

        Assert.All(Places.Where(p => p.Place != "an older rule's mark"), p => Assert.Contains(held, h => h.StartsWith(p.Place + " in ", StringComparison.Ordinal)));
        Assert.All(new[] { "CiSummary.md", "DiagnosticReport.html", "Failures.jsonl", "Failures.md", "TestRunReport.html", "TestRunReport.krkl" },
            file => Assert.Contains(held, h => h.EndsWith(" in " + file, StringComparison.Ordinal)));
    }

    /// <summary>
    /// With no redaction at all: the fragment holds no query value and the service card no user info, since nothing reads
    /// either there. An action's label is part of the line rules 6 to 12 compare, so a fragment that carries the calls keeps it.
    /// </summary>
    [Fact]
    public void The_fragment_and_the_card_hold_none_even_with_redaction_off()
    {
        var folder = Run(DataFormat.Json, compressed: true);

        // What is searched: a fragment that carries the calls, the mark's among them, and a card that names the host.
        var fragment = Text(Path.Combine(folder, "History.run.json"));
        Assert.Contains("\"rawCalls\"", fragment, StringComparison.Ordinal);
        Assert.Contains("/v1/x?sig", fragment, StringComparison.Ordinal);
        Assert.Contains("\"path8\"", fragment, StringComparison.Ordinal);
        Assert.Contains("api.example", Text(Path.Combine(folder, "service.json")), StringComparison.Ordinal);
        Assert.DoesNotContain(Held(folder).Where(h => !h.StartsWith("an action's label", StringComparison.Ordinal)),
            h => h.EndsWith(" in History.run.json", StringComparison.Ordinal) || h.EndsWith(" in service.json", StringComparison.Ordinal));
    }

    private static string Unpacked(string text, int depth = 0)
    {
        text = text.Replace("\\u002B", "+").Replace("\\u002F", "/");
        if (depth > 3)
            return text;
        var all = new StringBuilder(text);
        foreach (Match packed in Packed().Matches(text))
        {
            try { all.Append('\n').Append(Unpacked(PayloadCompressionTests.Inflate(packed.Value), depth + 1)); }
            catch (Exception ex) when (ex is FormatException or InvalidDataException) { }
        }
        return all.ToString();
    }

    [GeneratedRegex("H4sI[A-Za-z0-9+/]{20,}={0,2}")]
    private static partial Regex Packed();
}
