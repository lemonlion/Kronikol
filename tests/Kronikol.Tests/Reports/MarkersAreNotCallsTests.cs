using System.Net;
using System.Text.RegularExpressions;
using Kronikol.Ingestion;
using Kronikol.PlantUml;
using Kronikol.Reports;
using Kronikol.Tracking;

namespace Kronikol.Tests.Reports;

/// <summary>
/// A diagram marker (a step's bar, an assertion's note, the Setup/Action boundary) is logged beside the calls and is not one of
/// them (#137, and #24 before it, plans/MARKERS_IN_THE_LOG_PLAN.md). The console's lines and DiagnosticReport.html report on the log
/// itself, each by rules of its own, and gave one run two sets of numbers. These facts hold the numbers, and hold the two to one answer.
/// <see cref="ARunWithoutItsMarkersTests"/> compares everything a run writes.
/// </summary>
[Collection("DiagramsFetcher")]
public class MarkersAreNotCallsTests : IDisposable
{
    private static readonly DateTime At = new(2026, 12, 27, 10, 0, 0, DateTimeKind.Utc);
    private readonly string _root = Directory.CreateTempSubdirectory("kronikol-markers").FullName;

    public MarkersAreNotCallsTests() => TrackingComponentRegistry.Clear();

    public void Dispose()
    {
        TrackingComponentRegistry.Clear();
        Directory.Delete(_root, recursive: true);
    }

    // ─── The numbers ───────────────────────────────────────────

    [Fact]
    public void The_page_counts_the_calls_and_says_how_many_markers_it_left_out()
    {
        var (features, logs) = ARun();

        var page = Page(logs, features);

        Assert.Equal(45, logs.Length);
        Assert.Contains("<p>12 total log entries across 3 distinct test ID(s).</p>", page);
        Assert.Contains("<p>Not counted: 18 diagram markers (10 step bars, 3 assertion notes, 3 Setup/Action boundaries, 1 custom fragment, 1 example row). "
            + "They are logged to draw the diagrams and are not calls.</p>", page);
        Assert.Contains("Unknown Entries Breakdown (2 entries)", page);
        Assert.Equal([("Orders", 8), ("Queue", 2), ("Stock", 1), ("Web", 1)], Rows(page, "Entries per Service").Select(r => (r[0], int.Parse(r[1]))).Order());
        Assert.Equal([("Ada orders", 6), ("Ben orders", 4), ("Unknown", 2)], Rows(page, "Entries per Test (top 50)").Select(r => (r[0], int.Parse(r[2]))).Order());
    }

    [Fact]
    public void The_pages_own_numbers_add_up()
    {
        var (features, logs) = ARun();

        var page = Page(logs, features);

        var total = int.Parse(Regex.Match(page, @"<p>(\d+) total log entries").Groups[1].Value);
        Assert.Equal(total, Rows(page, "Entries per Service").Sum(r => int.Parse(r[1])));
        Assert.Equal(total, Rows(page, "Entries per Test (top 50)").Sum(r => int.Parse(r[2])));
        // A scenario is in the table of tests with entries or in the list of those with none, never in both.
        Assert.Contains("<li>Cy looks</li>", page);
        Assert.DoesNotContain(Rows(page, "Entries per Test (top 50)"), r => r[1] == features[0].Scenarios[2].Id);
    }

    [Fact]
    public void A_run_that_captured_nothing_says_so_however_many_steps_it_drew()
    {
        // Steps tracked and no client: the console said "27 log entries across 3 test(s)" of a run that captured nothing.
        var (features, logs) = ARun(calls: false);

        Assert.NotEmpty(logs);
        Assert.Contains("Report diagnostics: 0 log entries across 0 test(s), and 15 diagram markers.", ConsoleLinesOf(logs, features));
        Assert.Contains("<p>0 total log entries across 0 distinct test ID(s).</p>", Page(logs, features));
    }

    /// <summary>An override is opened and closed by two calls, and a suite can make either alone. What it draws is drawn, so it is counted.</summary>
    [Theory]
    [InlineData("end", "1 diagram marker", "1 custom fragment")]
    [InlineData("start", "1 diagram marker", "1 step bar")]
    [InlineData("start end", "1 diagram marker", "1 step bar")] // the kind is named as it is opened
    [InlineData("end start", "2 diagram markers", "1 custom fragment, 1 step bar")]
    [InlineData("end start end end", "3 diagram markers", "2 custom fragments, 1 step bar")]
    public void An_override_is_one_marker_however_much_of_it_was_logged(string logged, string counted, string kinds)
    {
        using var _ = RequestResponseLogger.IsolateForTests();
        foreach (var half in logged.Split(' '))
        {
            if (half == "start")
                DefaultTrackingDiagramOverride.StartOverride("ada", "hnote across : Given a basket", DiagramMarkerKind.Step);
            else
                DefaultTrackingDiagramOverride.EndOverride("ada", "note over orders : paid");
        }
        var logs = RequestResponseLogger.RequestAndResponseLogs;

        Assert.Equal($"Report diagnostics: 0 log entries across 0 test(s), and {counted}.", ConsoleLinesOf(logs, [])[0]);
        Assert.Contains($"<p>Not counted: {counted} ({kinds}).", Page(logs, []));
    }

    /// <summary>A step's bar is as good a sign as a call that tests ran, and the reports of such a run are as empty.</summary>
    [Fact]
    public void Markers_alone_still_say_that_no_test_reached_the_report()
    {
        var (_, logs) = ARun(calls: false);

        Assert.Contains(ConsoleLinesOf(logs, []), l => l.StartsWith("Warning: Logs were recorded but no test contexts were provided", StringComparison.Ordinal));
    }

    [Fact]
    public void A_run_without_markers_reads_as_it_did()
    {
        var (features, logs) = ARun();
        logs = [.. logs.Where(l => !l.IsDiagramMarker)];

        Assert.Contains("Report diagnostics: 12 log entries across 3 test(s).", ConsoleLinesOf(logs, features));
        Assert.DoesNotContain("diagram marker", Page(logs, features));
    }

    // ─── One log, one answer ───────────────────────────────────

    [Fact]
    public void The_page_and_the_console_give_one_answer()
    {
        var (features, logs) = ARun();

        var page = Page(logs, features);
        var console = string.Join('\n', ConsoleLinesOf(logs, features));

        // One request nobody answered: a click has no answer by design. One id no scenario has: the unknown one is background.
        foreach (var (onThePage, onTheConsole) in new[]
                 {
                     (@"<p>(\d+) total log entries", @"Report diagnostics: (\d+) log entries"),
                     (@"across (\d+) distinct test ID", @"across (\d+) test\(s\)"),
                     (@"(\d+) diagram markers", @"and (\d+) diagram markers"),
                     (@"(\d+) Unpaired Request", @"(\d+) unpaired request"),
                     (@"(\d+) Orphaned Test ID", @"(\d+) orphaned test ID")
                 })
            Assert.Equal((onThePage, Number(page, onThePage)), (onThePage, Number(console, onTheConsole)));
        Assert.Equal(1, Number(page, @"(\d+) Unpaired Request"));
        Assert.Equal(1, Number(page, @"(\d+) Orphaned Test ID"));

        static int Number(string text, string pattern) => int.Parse(Regex.Match(text, pattern) is { Success: true } m ? m.Groups[1].Value : "-1");
    }

    [Fact]
    public void An_id_that_only_markers_carry_is_an_orphan_and_is_not_named_by_itself()
    {
        // A test that ran its steps and never reached the report: its bars are the one sign of it.
        var (features, logs) = ARun();

        var list = Regex.Match(Page(logs, features), "<p>These test IDs appear in logs.*?</ul>", RegexOptions.Singleline).Value;

        var orphan = Assert.Single(Regex.Matches(list, "<li>(.*?)</li>")).Groups[1].Value;
        Assert.Equal(1, Regex.Count(orphan, "never-enqueued"));
        Assert.Contains("diagram markers only", orphan);
    }

    [Fact]
    public void A_call_with_an_empty_test_id_is_told_of_and_is_no_empty_cell()
    {
        // A suite's own test-info fetcher can answer with one, and so does a capture's record that kronikol ingest could not attribute.
        var (features, logs) = ARun(orphan: false);
        logs = [.. logs, logs.First(l => !l.IsDiagramMarker) with { TestId = "", TestName = "A name the fetcher knew" }];

        var page = Page(logs, features);

        Assert.Contains("1 Orphaned Test ID(s)", page);
        Assert.Contains("<li>A name the fetcher knew (no test id)</li>", page);
        Assert.Contains(Rows(page, "Entries per Test (top 50)"), r => r is ["A name the fetcher knew", "no test id", "1"]);
        Assert.Contains(ConsoleLinesOf(logs, features), l => l.StartsWith("Warning: 1 orphaned test ID(s)", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("seed-1", null, null, "? (seed-1)")]
    [InlineData("seed-1", "", " ", "? (seed-1)")]
    [InlineData("", null, null, "? (no test id)")]
    [InlineData("seed-1", null, "Seeds the shop", "Seeds the shop (seed-1)")]
    public void An_orphan_has_the_first_name_its_calls_carry_or_a_question_mark(string id, string? first, string? second, string listed)
    {
        var (features, logs) = ARun(orphan: false);
        logs = [.. logs, .. new[] { first, second }.Select(name => logs.First(l => !l.IsDiagramMarker) with { TestId = id, TestName = name! })];

        Assert.Contains($"<li>{listed}</li>", Page(logs, features));
    }

    [Fact]
    public void Markers_with_an_empty_test_id_are_said_to_be_markers()
    {
        var (features, logs) = ARun(orphan: false);
        logs = [.. logs, logs.First(l => l.IsDiagramMarker) with { TestId = "", TestName = "" }];

        Assert.Contains("<li>no test id (diagram markers only)</li>", Page(logs, features));
    }

    // ─── The readers beside them ───────────────────────────────

    /// <summary>
    /// The count is of the capture's lines, as its documentation says and as every other figure the ingest prints is: what was replayed and what
    /// was left out add up to the file. A capture a .NET suite wrote has its markers among its lines.
    /// </summary>
    [Fact]
    public void An_ingest_counts_the_lines_it_replayed_and_not_the_bars_it_drew()
    {
        using var _ = RequestResponseLogger.IsolateForTests();
        InteractionRecord[] Call(double at)
        {
            var (request, response) = InteractionRecord.Pair("i1", null, "GET", "http://orders/1", "Orders", "Web", statusCode: "200",
                requestTimestamp: At.AddSeconds(at), responseTimestamp: At.AddSeconds(at + 0.5));
            return [request, response];
        }
        InteractionRecord[] Fragment(double at) => [.. new[] { false, true }.Select(end => new InteractionRecord
        {
            Kind = InteractionRecord.Kinds.Marker, MarkerKind = nameof(DiagramMarkerKind.Custom), MarkerEnd = end ? true : null, PlantUml = end ? null : "note over orders : warm",
            Type = "Request", Uri = "http://override.com/", ServiceName = "", CallerName = "", TestId = "i1", Timestamp = At.AddSeconds(at)
        })];
        TestRunRecord Event(string name, double at, string? text = null) => new() { Event = name, TestId = "i1", TestName = "Ingested", Text = text, Status = "passed", Timestamp = At.AddSeconds(at) };
        InteractionRecord[] capture = [.. Call(-60), .. Fragment(-59), .. Call(1), .. Fragment(3)];
        var options = IngestPipeline.DefaultOptions();
        options.ReportsFolderPath = Path.Combine(_root, "ingest");

        var result = IngestPipeline.Run(new IngestRequest
        {
            Interactions = capture, DropOutsideRunWindow = true, Options = options,
            TestRecords = [new() { Event = "testrun", TestId = "__run__", Status = "started", Timestamp = At }, Event("start", 0.1), Event("step", 0.2, "a basket"), Event("step", 2, "it is paid"), Event("assertion", 4, "total is 3"), Event("end", 5)]
        });

        Assert.Equal(4, result.InteractionCount);
        var dropped = Assert.Single(result.Diagnostics, d => d.Kind == DiagnosticKind.DroppedOutsideRunWindow).Message;
        Assert.StartsWith($"{capture.Length - result.InteractionCount} interaction record(s) outside the run window dropped", dropped);
        // The premise: the ingest drew the tests file's two steps and its assertion, two records each.
        Assert.Equal(6, RequestResponseLogger.RequestAndResponseLogs.Count(l => l.MarkerKind is DiagramMarkerKind.Step or DiagramMarkerKind.Assertion));
    }

    [Fact]
    public void A_diagrams_test_name_is_a_calls_and_not_the_id_its_first_bar_carries()
    {
        var (features, logs) = ARun();
        var ada = features[0].Scenarios[0];

        Assert.True(logs.First(l => l.TestId == ada.Id).IsDiagramMarker);
        Assert.Equal("Ada orders", PlantUmlCreator.GetPlantUmlImageTagsPerTestId(logs).Single(d => d.TestId == ada.Id).TestName);
    }

    // ─── A run ─────────────────────────────────────────────────

    /// <summary>
    /// Three scenarios of three steps and an assertion each, logged as an adapter logs them. Ada's and Ben's make two calls, Cy's makes
    /// none, and Ben's failed. Ada's also has a request nobody answered, a click and the band of an example row. One call is nobody's, and one
    /// fragment. With the bar of a test that reached no report: 12 entries, and 18 markers of 33 records.
    /// </summary>
    internal static (Feature[] Features, RequestResponseLog[] Logs) ARun(bool calls = true, bool orphan = true)
    {
        using var _ = RequestResponseLogger.IsolateForTests();
        var run = Guid.NewGuid().ToString("N")[..8];
        var scenarios = new List<Scenario>();
        foreach (var name in new[] { "Ada orders", "Ben orders", "Cy looks" })
        {
            var id = $"{name[..3].Trim()}-{run}";
            using (TestIdentityScope.Begin(name, id))
            {
                foreach (var (keyword, text) in new[] { ("Given", "a basket"), ("When", "it is paid"), ("Then", "it ships") })
                {
                    StepCollector.StartStep(id, keyword, text, null, null);
                    if (calls && keyword != "Then" && name != "Cy looks")
                        RequestResponseLogger.LogPair(name, id, HttpMethod.Post, new Uri("http://orders/api"), "Orders", "Test", "{}", "{}", HttpStatusCode.OK);
                    if (keyword == "Then")
                        Track.That(() => { }, "total.Should().Be(3)");
                    StepCollector.CompleteStep(id, passed: true);
                }
            }
            scenarios.Add(new Scenario
            {
                Id = id, DisplayName = name, Steps = StepCollector.GetSteps(id),
                Result = name == "Ben orders" ? ExecutionResult.Failed : ExecutionResult.Passed, ErrorMessage = name == "Ben orders" ? "it did not ship" : null
            });
        }

        if (calls)
        {
            RequestResponseLogger.Log(One("Ada orders", scenarios[0].Id, HttpMethod.Get, "http://stock/7", "Stock", "Orders"));
            var click = One("Ada orders", scenarios[0].Id, "Click \"Pay\"", "http://web/", "Web", "User");
            click.IsUserAction = true;
            RequestResponseLogger.Log(click);
            DefaultTrackingDiagramOverride.InsertPlantUml(scenarios[0].Id, "hnote across : row 1", DiagramMarkerKind.Row);
            RequestResponseLogger.LogPair(TestIdentityScope.UnknownTestName, TestIdentityScope.UnknownTestId, HttpMethod.Get, new Uri("http://queue/"), "Queue", "Orders", null, "", HttpStatusCode.OK);
            DefaultTrackingDiagramOverride.InsertPlantUml(TestIdentityScope.UnknownTestId, "note over queue : warm");
        }
        if (calls && orphan)
        {
            StepCollector.StartStep($"never-enqueued-{run}", "Given", "a step", null, null);
            StepCollector.CompleteStep($"never-enqueued-{run}", passed: true);
        }

        return ([new Feature { DisplayName = "Orders", Scenarios = [.. scenarios] }], RequestResponseLogger.RequestAndResponseLogs);

        static RequestResponseLog One(string name, string id, OneOf<HttpMethod, string> method, string uri, string service, string caller) =>
            new(name, id, method, null, new Uri(uri), [], service, caller, RequestResponseType.Request, Guid.NewGuid(), Guid.NewGuid(), false);
    }

    private static string Page(RequestResponseLog[] logs, Feature[] features) =>
        DiagnosticReportGenerator.BuildHtml(logs, features, new ReportConfigurationOptions(), components: []);

    internal static string[] ConsoleLinesOf(RequestResponseLog[] logs, Feature[] features) =>
        ReportDiagnostics.Analyse(logs, features, includeSourceDiscovery: false, internalFlowTracking: false, suppliedSpans: null, components: []);

    private static string[][] Rows(string page, string heading)
    {
        var table = Regex.Match(page, Regex.Escape($"<h3>{heading}</h3>") + "<table>(.*?)</table>", RegexOptions.Singleline).Groups[1].Value;
        return [.. Regex.Matches(table, "<tr>((?:<td>.*?</td>)+)</tr>").Select(row => Regex.Matches(row.Groups[1].Value, "<td>(.*?)</td>").Select(c => WebUtility.HtmlDecode(c.Groups[1].Value)).ToArray())];
    }
}
