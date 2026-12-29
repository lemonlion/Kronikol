using System.IO.Compression;
using System.Net;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Kronikol.ComponentDiagram;
using Kronikol.Constants;
using Kronikol.Reports;
using Kronikol.Reports.Merge;
using Kronikol.Tool;
using Kronikol.Tracking;

namespace Kronikol.Tests.Reports.Merge;

/// <summary>
/// A merge of several test projects draws each one's component diagram as well as the whole (#153, plans/MERGE_AS_ONE_RUN_PLAN.md R4). Nine projects made one
/// diagram on which nobody could tell whose a call was: its connections were summed before anything was written.
/// </summary>
[Collection(WholeRunComparisonCollection.Name)]
public class ADiagramForEachSuiteTests : IDisposable
{
    private static readonly DateTime Start = new(2026, 12, 28, 9, 0, 0, DateTimeKind.Utc);
    private readonly string _dir = Directory.CreateTempSubdirectory("kronikol-each-suite").FullName;

    public void Dispose()
    {
        ForgetEveryRun();
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        GC.SuppressFinalize(this);
    }

    /// <summary>T40: two projects that call one service. The whole counts their calls together, and each project's own diagram counts its own.</summary>
    [Fact]
    public void The_page_draws_the_whole_and_then_each_suite()
    {
        var (folder, _) = Merge(Shard("shop", "Shop.Tests", ["Orders API", "Orders API", "Orders DB"]), Shard("billing", "Billing.Tests", ["Orders API", "Ledger"]));

        var page = Page(folder);
        Assert.Equal(["Component Diagram"], Headings(page, 1));
        Assert.Equal(["Billing.Tests", "Shop.Tests"], Headings(page, 2));
        var diagrams = Diagrams(page);
        Assert.Equal(3, diagrams.Length);
        Assert.Equal(["Ledger 1", "Orders API 3", "Orders DB 1"], Connections(diagrams[0]));
        Assert.Equal(["Ledger 1", "Orders API 1"], Connections(diagrams[1]));
        Assert.Equal(["Orders API 2", "Orders DB 1"], Connections(diagrams[2]));
        // Drawn alone, each says whose it is.
        Assert.Contains("title Billing.Tests", diagrams[1], StringComparison.Ordinal);
        Assert.Contains("title Component Diagram", diagrams[0], StringComparison.Ordinal);
        // Each has an id of its own, by which the page draws it, and the page's head leads to each.
        Assert.Equal(3, Regex.Matches(page, "<div class=\"plantuml-browser\" id=\"([^\"]+)\"").Select(m => m.Groups[1].Value).Distinct().Count());
        foreach (Match link in Regex.Matches(page, "<a href=\"#([^\"]+)\">([^<]+)</a>"))
            Assert.Contains($"<h2 id=\"{link.Groups[1].Value}\">{link.Groups[2].Value}</h2>", page, StringComparison.Ordinal);
        Assert.Equal(2, Regex.Matches(page, "<a href=\"#").Count);
    }

    /// <summary>T40: in the merged file a row is one suite's, as a feature is, and an older merge, which goes by its other members, sums them to what it read.</summary>
    [Fact]
    public void A_row_of_the_merged_file_is_one_suites()
    {
        var (folder, report) = Merge(Shard("shop", "Shop.Tests", ["Orders API", "Orders API"]), Shard("billing", "Billing.Tests", ["Orders API"]));

        var rows = Root(Path.Combine(folder, "Combined.json"))["componentRelationships"]!.AsArray();
        Assert.Equal(["Shop.Tests Orders API 2 2", "Billing.Tests Orders API 1 1"], rows.Select(r => $"{r!["suite"]} {r["service"]} {r["callCount"]} {r["testCount"]}"));
        // The report's own Components tab draws the whole.
        var html = ReportHtml.Read(report);
        var tab = html[html.IndexOf("id=\"component-diagram\"", StringComparison.Ordinal)..].Replace("\\u002B", "+", StringComparison.Ordinal);
        Assert.Equal(["Orders API 3"], Connections(Assert.Single(Regex.Matches(tab, "H4sI[A-Za-z0-9+/=]{20,}").Select(m => Inflated(m.Value)).Where(source => source.Contains("@startuml", StringComparison.Ordinal) && source.Contains(" calls across ", StringComparison.Ordinal)).Distinct())));
    }

    /// <summary>The whole counts every suite's calls and tests, with the methods of all of them, and what any of them knows of the service.</summary>
    [Fact]
    public void The_whole_is_the_sum_of_the_suites()
    {
        var shop = Shard("shop", "Shop.Tests", ["Orders DB", "Orders DB"], method: "GET");
        var root = Root(shop);
        root["componentRelationships"]![0]!["dependencyCategory"] = null;
        File.WriteAllText(shop, root.ToJsonString());
        var (folder, _) = Merge(shop, Shard("billing", "Billing.Tests", ["Orders DB"], method: "POST"));

        var whole = Diagrams(Page(folder))[0].Replace("\\n", " ", StringComparison.Ordinal);
        Assert.Contains("GET, POST - 3 calls across 3 tests", whole, StringComparison.Ordinal);
        // One project's file does not say what the service is, and the other's says that it is a database.
        Assert.Matches("(?m)^database \"", whole);
        Assert.DoesNotMatch("(?m)^database \"", Diagrams(Page(folder))[2]);
    }

    /// <summary>T42: shards of one suite, and reports that name none, are one group, whose page and rows are what they were.</summary>
    [Theory]
    [InlineData("Shop.Tests")]
    [InlineData(null)]
    public void Reports_of_one_suite_or_of_none_have_the_whole_alone(string? suite)
    {
        var (folder, _) = Merge(Shard("a", suite, ["Orders API"]), Shard("b", suite, ["Orders API", "Orders DB"]));

        var page = Page(folder);
        Assert.Empty(Headings(page, 2));
        Assert.DoesNotContain("class=\"suites\"", page, StringComparison.Ordinal);
        Assert.DoesNotContain("comp-diagram-1", page, StringComparison.Ordinal);
        Assert.Equal(["Orders API 2", "Orders DB 1"], Connections(Assert.Single(Diagrams(page))));
        Assert.All(Root(Path.Combine(folder, "Combined.json"))["componentRelationships"]!.AsArray(), r => Assert.False(r!.AsObject().ContainsKey("suite")));
    }

    /// <summary>A project that names no suite among some that do has its own diagram too, under the words the report has for it, after the others.</summary>
    [Fact]
    public void A_project_that_names_no_suite_is_drawn_as_well()
    {
        var page = Page(Merge(Shard("quiet", null, ["Orders API"]), Shard("shop", "Shop.Tests", ["Orders DB"])).Folder);

        Assert.Equal(["Shop.Tests", FeatureSuites.Unnamed], Headings(page, 2));
        Assert.Equal(["Orders API 1"], Connections(Diagrams(page)[2]));
    }

    /// <summary>A suite that called nothing has nothing to draw.</summary>
    [Fact]
    public void A_suite_without_calls_has_no_diagram()
    {
        var page = Page(Merge(Shard("shop", "Shop.Tests", ["Orders API"]), Shard("units", "Units.Tests", [])).Folder);

        Assert.Equal(["Shop.Tests"], Headings(page, 2));
    }

    /// <summary>The merged file keeps whose each row is, so a merge of it draws what a merge of all of them draws.</summary>
    [Fact]
    public void A_merge_of_a_merge_draws_what_a_merge_of_all_of_them_does()
    {
        var (a, b, c) = (Shard("a", "Shop.Tests", ["Orders API"]), Shard("b", "Billing.Tests", ["Orders API", "Ledger"]), Shard("c", "Shop.Tests", ["Orders API", "Orders DB"]));

        Assert.Equal(Page(Merge(a, b, c).Folder), Page(Merge(Path.Combine(Merge(a, b).Folder, "Combined.json"), c).Folder));
    }

    /// <summary>A merged file from before the rows had a suite cannot say whose they are: the whole is drawn, and no suite's as if it were all of its calls.</summary>
    [Fact]
    public void An_older_merged_file_is_drawn_whole()
    {
        var file = Path.Combine(Merge(Shard("a", "Shop.Tests", ["Orders API"]), Shard("b", "Billing.Tests", ["Orders API"])).Folder, "Combined.json");
        var root = Root(file);
        foreach (var row in root["componentRelationships"]!.AsArray())
            Assert.True(row!.AsObject().Remove("suite"));
        File.WriteAllText(file, root.ToJsonString());

        var page = Page(Merge(file, Shard("c", "Search.Tests", ["Orders API"])).Folder);

        Assert.Equal(["Search.Tests"], Headings(page, 2));
        Assert.Equal(["Orders API 3"], Connections(Diagrams(page)[0]));
    }

    /// <summary>A program's filter leaves out of each what it leaves out of the whole, and a suite with nothing left has no diagram.</summary>
    [Fact]
    public void A_filter_is_each_diagrams()
    {
        var merged = MergeableReportRenderer.MergeFiles([Shard("shop", "Shop.Tests", ["Orders API", "Orders DB"]), Shard("billing", "Billing.Tests", ["Ledger"])]);
        var folder = Path.Combine(_dir, "library");
        var options = new ReportConfigurationOptions { ComponentDiagramOptions = new ComponentDiagramOptions { Title = "The shop", ParticipantFilter = p => p is not ("Orders DB" or "Ledger") } };

        MergedRunOutputs.Write(merged, MergeableReportRenderer.Render(merged, Path.Combine(folder, "Combined.html"), options: options), null, options, TextWriter.Null, TextWriter.Null, _ => null);

        var page = Page(folder);
        Assert.Equal(["The shop"], Headings(page, 1));
        Assert.Equal(["Shop.Tests"], Headings(page, 2));
        Assert.All(Diagrams(page), diagram => Assert.Equal(["Orders API 1"], Connections(diagram)));
    }

    /// <summary>
    /// A suite's address is its name, and not its place among the others: a link that somebody keeps leads to the same suite once another project is merged. Of two
    /// names that would give one address, each has its own.
    /// </summary>
    [Fact]
    public void A_suites_address_is_its_name()
    {
        Assert.Equal(["suite-Orders.Tests", "suite-Shop.Tests"], Addresses("Orders.Tests", "Shop.Tests"));
        Assert.Equal(["suite-Billing.Tests", "suite-Orders.Tests", "suite-Shop.Tests", "suite-no-suite"], Addresses("Orders.Tests", null, "Billing.Tests", "Shop.Tests"));
        Assert.Equal(["suite-Shop-API-Prüfung", "suite-Shop-API-Prüfung-2", "suite-Shop-API-Prüfung-2-2"], Addresses("Shop: API, Prüfung", "Shop-API-Prüfung", "Shop-API-Prüfung-2"));

        string[] Addresses(params string?[] suites)
        {
            var page = Page(Merge([.. suites.Select((suite, i) => Shard($"{Guid.NewGuid():N}", suite, ["Orders API"]))]).Folder);
            var links = Regex.Matches(page, "<a href=\"#([^\"]+)\">([^<]+)</a>").ToArray();
            Assert.All(links, link => Assert.Contains($"<h2 id=\"{link.Groups[1].Value}\">{link.Groups[2].Value}</h2>", page, StringComparison.Ordinal));
            return [.. links.Select(link => WebUtility.HtmlDecode(link.Groups[1].Value))];
        }
    }

    /// <summary>A suite's name is a report's word: text on the page, and in the diagram's title.</summary>
    [Fact]
    public void A_suites_name_is_text()
    {
        var page = Page(Merge(Shard("a", "Shop <img src=x onerror=alert(1)>", ["Orders API"]), Shard("b", "Billing.Tests", ["Ledger"])).Folder);

        Assert.DoesNotContain("<img src=x", page, StringComparison.Ordinal);
        Assert.Contains("Shop <img src=x onerror=alert(1)>", Headings(page, 2));
    }

    /// <summary>The merged file passes the schema that is written beside it, whose rows are closed.</summary>
    [Fact]
    public void The_rows_pass_the_schema()
    {
        var (folder, _) = Merge(Shard("a", "Shop.Tests", ["Orders API"]), Shard("b", "Billing.Tests", ["Ledger"]));
        var schema = Path.Combine(_dir, "Report.schema.json");
        File.Move(ReportGenerator.GenerateTestRunReportSchema($"Rows_{Guid.NewGuid():N}.schema.json", DataFormat.Json), schema);

        Assert.Empty(SchemaValidationTests.Validate(schema, Path.Combine(folder, "Combined.json")));
    }

    // ─── Helpers ───────────────────────────────────────────────

    /// <summary>What a run of <paramref name="suite"/> wrote as its data: a test for each of <paramref name="called"/>, which called it, or one that called nothing.</summary>
    private string Shard(string name, string? suite, string[] called, string method = "GET")
    {
        ForgetEveryRun();
        var scenarios = (called.Length > 0 ? called : [""]).Select((service, i) =>
        {
            var id = $"each-{name}-{i}";
            if (service.Length > 0)
            {
                var pair = Guid.NewGuid();
                var request = new RequestResponseLog("Test " + i, id, HttpMethod.Parse(method), "{}", new Uri($"http://{service.ToLowerInvariant().Replace(' ', '-')}/x"), [], service, "Tests", RequestResponseType.Request, pair, pair, false,
                    DependencyCategory: service.EndsWith("DB", StringComparison.Ordinal) ? DependencyCategories.SqlServer : null) { Timestamp = Start.AddSeconds(1) };
                RequestResponseLogger.Log(request);
                RequestResponseLogger.Log(request with { Type = RequestResponseType.Response, StatusCode = HttpStatusCode.OK, Timestamp = Start.AddSeconds(2) });
            }
            return new Scenario { Id = id, DisplayName = $"{name} test {i}", Result = ExecutionResult.Passed, Duration = TimeSpan.FromSeconds(i + 1) };
        }).ToArray();
        var options = new ReportConfigurationOptions
        {
            ReportsFolderPath = Path.Combine(_dir, "runs-of", name), GenerateMergeableData = true, CompressTestRunReport = false, SuiteName = suite, WriteHistoryLedger = false, KeepRuns = 0, HistoryRunId = "r1",
            GenerateTestRunReport = false, GenerateSpecificationsReport = false, GenerateSpecificationsData = false, GenerateComponentDiagram = false, GenerateFailuresDigest = false, GenerateServiceCard = false,
            GenerateHistoryFragment = false, GenerateLabsReport = false, WriteAgentInstructions = false, WriteQueryScript = false, WriteRunSummaryToConsole = false
        };
        ReportGenerator.CreateStandardReportsWithDiagramsInEnvironment([new Feature { DisplayName = "Orders", Scenarios = scenarios }], Start, Start.AddMinutes(1), options, RunEnvironment.Unrecorded, _ => null);
        ForgetEveryRun();
        var file = Path.Combine(options.ReportsFolderPath, "TestRunReport.json");
        if (suite is null)
        {
            // Whatever the run took for its suite, as this process is no test project's own.
            var root = Root(file);
            root["suite"] = null;
            File.WriteAllText(file, root.ToJsonString());
        }
        return file;
    }

    /// <summary>A shard is a process of its own: its component diagram draws every call of the log.</summary>
    private static void ForgetEveryRun()
    {
        RequestResponseLogger.Clear();
        DefaultDiagramsFetcher.Reset();
    }

    private (string Folder, string Report) Merge(params string[] files)
    {
        var folder = Path.Combine(_dir, "out-" + Guid.NewGuid().ToString("N")[..8]);
        var error = new StringWriter();
        var exit = MergeCommand.Run([.. files, "-o", Path.Combine(folder, "Combined.html"), "--no-specifications"], TextWriter.Null, error, _ => null);
        Assert.True(exit == 0, error.ToString());
        return (folder, Path.Combine(folder, "Combined.html"));
    }

    private static string Page(string folder) => File.ReadAllText(Path.Combine(folder, "ComponentDiagram.html"));

    private static string[] Headings(string page, int level) =>
        [.. Regex.Matches(page, $"<h{level}[^>]*>(.*?)</h{level}>").Select(m => WebUtility.HtmlDecode(m.Groups[1].Value.Replace("<wbr>", "", StringComparison.Ordinal)))];

    /// <summary>The PlantUML source of each diagram of the page, in order.</summary>
    private static string[] Diagrams(string page) => [.. Regex.Matches(page, "data-plantuml-z=\"([^\"]+)\"").Select(m => Inflated(m.Groups[1].Value))];

    private static string Inflated(string text)
    {
        using var gzip = new GZipStream(new MemoryStream(Convert.FromBase64String(text)), CompressionMode.Decompress);
        return new StreamReader(gzip).ReadToEnd();
    }

    /// <summary>What a diagram draws: each service and how many calls went to it.</summary>
    private static string[] Connections(string plantUml)
    {
        var names = Regex.Matches(plantUml, "^(?:rectangle|database|component|queue|collections|hexagon|person|actor|storage|node)\\s+\"([^\"]+)\"\\s+as\\s+(\\w+)", RegexOptions.Multiline)
            .ToDictionary(m => m.Groups[2].Value, m => Regex.Replace(m.Groups[1].Value, @"\*\*|<size[^>]*>.*|\\n.*", "").Trim());
        return [.. Regex.Matches(plantUml, @"^\w+\s+-[^>]*>\s+(\w+)\s*:\s*(.*)$", RegexOptions.Multiline)
            .Select(m => $"{names.GetValueOrDefault(m.Groups[1].Value, m.Groups[1].Value)} {Regex.Match(m.Groups[2].Value.Replace("\\n", " ", StringComparison.Ordinal), @"(\d+) calls").Groups[1].Value}").Order(StringComparer.Ordinal)];
    }

    private static JsonObject Root(string file) => JsonNode.Parse(ReportFile.ReadAny(file))!.AsObject();
}
