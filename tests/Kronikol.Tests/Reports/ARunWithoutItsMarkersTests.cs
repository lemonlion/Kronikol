using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using AngleSharp.Html.Parser;
using Kronikol.InternalFlow;
using Kronikol.Reports;
using Kronikol.Tracking;

namespace Kronikol.Tests.Reports;

/// <summary>
/// A diagram marker is logged as a request that nothing answers, and every reader of the log has to leave it out (#137,
/// plans/MARKERS_IN_THE_LOG_PLAN.md). Six releases have each fixed one that did not. Here a run is written twice, from its whole log and from
/// the log without its markers, and every file is held to say the same of its calls, so that a file that takes a marker for a call is named. What the
/// diagrams draw is not compared, nor at which call a fragment stands.
/// </summary>
[Collection(WholeRunComparisonCollection.Name)]
public class ARunWithoutItsMarkersTests : IDisposable
{
    private static readonly DateTime At = new(2026, 12, 27, 10, 0, 0, DateTimeKind.Utc);
    private readonly string _root = Directory.CreateTempSubdirectory("kronikol-markers").FullName;

    public ARunWithoutItsMarkersTests() => TrackingComponentRegistry.Clear();

    public void Dispose()
    {
        TrackingComponentRegistry.Clear();
        Directory.Delete(_root, recursive: true);
    }

    /// <summary>
    /// What a file says that the markers may change, taken out of it, each with its reason. A file that is not here says the same of a run
    /// whether its markers were logged or not, byte for byte, so an output added later is held to that until someone writes it down here.
    /// </summary>
    private static readonly Dictionary<string, Func<string, string>> WithoutWhatMarkersMayChange = new()
    {
        ["TestRunReport.html"] = TextBesideTheDiagrams,
        ["Specifications.html"] = TextBesideTheDiagrams,
        ["TestRunReport.json"] = WithoutDrawings,
        ["Run.json"] = WithoutItsId, ["History.run.json"] = WithoutItsId,
        ["service.json"] = text => Regex.Replace(text, "\"[0-9a-f]{64}\"", "\"\""), // carries the data file's hash
        ["DiagnosticReport.html"] = text => Regex.Replace(text, "<p>Not counted: [^<]*diagram markers[^<]*</p>\\r?\\n", ""), // says how many there are
    };

    /// <summary>Each process gives itself an id by chance (#231).</summary>
    private static string WithoutItsId(string text) => Regex.Replace(text, "\"processId\": \"[0-9a-f]{8}\",?", "");

    /// <param name="allPassed">A run with a failure writes no specifications, and one without writes no failures.</param>
    /// <param name="mergeable">Whether the data file is the one a merge reads, which a writer of its own lists the calls in.</param>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void A_run_says_the_same_of_its_calls_with_its_markers_and_without_them(bool allPassed, bool mergeable)
    {
        var (features, logs) = MarkersAreNotCallsTests.ARun(orphan: false);
        if (allPassed)
            foreach (var scenario in features.SelectMany(f => f.Scenarios))
                (scenario.Result, scenario.ErrorMessage) = (ExecutionResult.Passed, null);

        // Each test's calls are of one trace, and a span runs from the first of them past the last, so that flows and flame charts are drawn, a chart with
        // a line for each call there.
        var traces = features.SelectMany(f => f.Scenarios).Select((s, i) => (s.Id, Trace: $"{i + 1:x32}")).ToDictionary(t => t.Id, t => t.Trace);
        logs = [.. logs.Select((log, i) => log with { Timestamp = At.AddMilliseconds(i), ActivityTraceId = log.IsDiagramMarker ? null : traces.GetValueOrDefault(log.TestId) })];
        var spans = logs.Where(l => l is { ActivityTraceId: not null, Type: RequestResponseType.Request }).DistinctBy(l => l.TestId)
            .Select(l => new FlowSpan(l.ActivityTraceId!, "00f067aa0ba902b7", null, "takes the order", "Orders", l.Timestamp!.Value.UtcDateTime, TimeSpan.FromMilliseconds(logs.Length))).ToArray();

        var with = Run("with", features, logs, spans, mergeable);
        var without = Run("without", features, [.. logs.Where(l => !l.IsDiagramMarker)], spans, mergeable);

        Assert.Equal(without.Keys, with.Keys);
        // The outputs that report calls are among them, and the pages are read: an empty comparison would hold too.
        foreach (var expected in new[] { "console", "ComponentDiagram.html", "DiagnosticReport.html", "Failures.md", "History.run.json", "TestRunReport.json", "ctrf-report.json", "service.json" })
            Assert.Contains(expected, with.Keys);
        foreach (var said in new[] { "Cy looks", "No interactions captured for this scenario.", "Background calls (1", "flame chart: " })
            Assert.Contains(said, without["TestRunReport.html"]);
        Assert.Equal(allPassed, without["Specifications.html"].Contains("No interactions captured for this scenario.", StringComparison.Ordinal));
        Assert.Equal(!allPassed, without["Failures.md"].Contains("it did not ship", StringComparison.Ordinal));

        var differ = with.Keys.Where(file => with[file] != without[file]).ToArray();
        Assert.True(differ.Length == 0, "These say something else of a run once its markers are left out of the log, so they take a marker for a call:\n"
            + string.Join("\n", differ.Select(f => $"{f}: {FirstDifference(with[f], without[f])}")));
    }

    private SortedDictionary<string, string> Run(string name, Feature[] features, RequestResponseLog[] logs, FlowSpan[] spans, bool mergeable)
    {
        var folder = Path.Combine(_root, name);
        using var _ = RequestResponseLogger.IsolateForTests();
        foreach (var log in logs)
            RequestResponseLogger.Log(log);
        ReportGenerator.CreateStandardReportsWithDiagramsInEnvironment(features, At, At.AddSeconds(5), new ReportConfigurationOptions
        {
            ReportsFolderPath = folder, DiagnosticMode = true, SeparateSetup = true, CompressTestRunReport = false, GenerateMergeableData = mergeable, GenerateComponentDiagram = true,
            GenerateCtrfReport = true, GenerateSpecificationsMarkdown = true, HistoryFilePath = Path.Combine(_root, name + ".jsonl"), HistoryRunId = "the-run",
            ServiceId = "Orders"
        }, environment: null, Environment.GetEnvironmentVariable, spans: spans);

        var files = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var file in Directory.GetFiles(folder, "*", SearchOption.AllDirectories))
        {
            var key = Path.GetRelativePath(folder, file).Replace('\\', '/');
            var text = key.EndsWith(".html", StringComparison.Ordinal) ? ReportHtml.Read(file) : File.ReadAllText(file);
            files[key] = WithoutWhatMarkersMayChange.TryGetValue(key, out var without) ? without(text) : text;
        }
        // The lines a run prints of its log, asked for and not captured.
        files["console"] = string.Join('\n', MarkersAreNotCallsTests.ConsoleLinesOf(logs, features).Select(l => Regex.Replace(l, @", and \d+ diagram markers", "")));
        return files;
    }

    /// <summary>
    /// A report page's text, but for the sequence diagrams and for the switches that show what the markers draw in them; and its calls' flows and its
    /// tests' flame charts, as the page stores them.
    /// </summary>
    private static string TextBesideTheDiagrams(string html)
    {
        var page = new HtmlParser().ParseDocument(html);
        var flows = page.QuerySelectorAll("[data-flame-z]").Select(f => "flame chart: " + f.GetAttribute("data-flame-z"))
            .Append("flows: " + page.GetElementById("iflow-segments")?.TextContent).ToArray();
        foreach (var drawn in page.QuerySelectorAll("script, style, details.example-diagrams, [data-toggle=steps], [data-toggle=assertions], [data-toggle=setup]"))
            drawn.Remove();
        return string.Join("\n", page.Body!.TextContent.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).Concat(flows));
    }

    /// <summary>The data file without the diagrams' source, and without the fragments and bands a test injected, which it lists as annotations.</summary>
    private static string WithoutDrawings(string json)
    {
        var root = JsonNode.Parse(json, documentOptions: new JsonDocumentOptions { MaxDepth = 1024 })!;
        foreach (var scenario in root["features"]!.AsArray().SelectMany(f => f!["scenarios"]!.AsArray()))
        {
            scenario!.AsObject().Remove("diagrams");
            scenario.AsObject().Remove("annotations");
        }
        return root.ToJsonString();
    }

    private static string FirstDifference(string a, string b)
    {
        var at = Enumerable.Range(0, Math.Min(a.Length, b.Length)).FirstOrDefault(i => a[i] != b[i], Math.Min(a.Length, b.Length));
        return $"at {at}, with <{Around(a, at)}>, without <{Around(b, at)}>";
        static string Around(string s, int at) => s[Math.Max(0, at - 40)..Math.Min(s.Length, at + 60)].ReplaceLineEndings(" ");
    }
}
