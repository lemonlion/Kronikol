// PROBE ONLY (#235): writes the pages of plans/BACK_LANDING_PLAN.harness's probes. Never committed here; the harness keeps a copy.
// dotnet test --filter "FullyQualifiedName~Probe235Fixtures" with KRONIKOL_235_OUT naming the folder.
using Kronikol.Reports;
using static Kronikol.DefaultDiagramsFetcher;

namespace Kronikol.Tests.EndToEnd;

public class Probe235Fixtures
{
    private static readonly string? Out = Environment.GetEnvironmentVariable("KRONIKOL_235_OUT");

    [Fact]
    public void Write_the_pages()
    {
        Assert.SkipWhen(string.IsNullOrEmpty(Out), "KRONIKOL_235_OUT names no folder");
        var temp = Directory.CreateTempSubdirectory("k235-").FullName;
        // sixty features of three scenarios, features closed as a report writes them, then open as an author can ask
        ReportTestHelper.GenerateLongReport(temp, Out!, "long60.html");
        LongOpen(temp, "long60-open.html");
        // twenty-four scenarios with a diagram each, open from the start, drawn as they come near the window
        DiagramApiReports.Write(temp, Out!, "diagrams.html", Diagrams(), ResolvedToggleDefaults.BuiltIn with { FeaturesExpanded = true, ScenariosExpanded = true });
        // the same, closed as a report writes them by default
        DiagramApiReports.Write(temp, Out!, "diagrams-closed.html", Diagrams());
        // the same, each diagram past 600 px drawn in parts, as one past 12,000 px is by default
        DiagramApiReports.Write(temp, Out!, "parts-closed.html", Diagrams(), partHeight: 600);
        // wide diagrams in parts of different widths, nine services side by side
        DiagramApiReports.Write(temp, Out!, "parts-wide.html",
            [.. Enumerable.Range(1, 24).Select(s => new DiagramApiReports.Scenario($"w{s:00}", $"Scenario {s:00}",
                [.. Enumerable.Range(0, 18).SelectMany(k => DiagramApiReports.Call($"w{s:00}", s * 20 + k, "GET", $"/api/orders/{s}/{k}",
                    DiagramApiReports.Body($"s{s}k{k}", 8).Replace(k == 8 ? $"value 8 of s{s}k{k}" : "\0", string.Join(' ', Enumerable.Repeat("tray", 26))), $"Service {k % 9 + 1} API"))]))], partHeight: 600);
        // one scenario of sixty steps far down a long report, for a link to it
        Plain(temp, "long-steps.html", 60, 3, (f, s) => f == 40 && s == 2 ? 60 : 1);
        // two thousand scenarios of ten steps, for what a press costs
        Plain(temp, "big.html", 100, 20, (_, _) => 10);
        Plain(temp, "big-open.html", 100, 20, (_, _) => 10, open: true);
    }

    private static void Plain(string temp, string fileName, int features, int scenarios, Func<int, int, int> steps, bool open = false)
    {
        var all = Enumerable.Range(1, features).Select(f => new Feature
        {
            DisplayName = $"Feature {f:000}",
            Scenarios = [.. Enumerable.Range(1, scenarios).Select(s => new Scenario
            {
                Id = $"f{f}s{s}", DisplayName = $"Scenario {f:000}.{s:00}", Result = ExecutionResult.Passed,
                Duration = TimeSpan.FromMilliseconds(10 * s), Tags = [$"area-{f:000}"],
                Steps = [.. Enumerable.Range(1, steps(f, s)).Select(k => new ScenarioStep { Keyword = "Then", Text = $"it bakes tray {k}", Status = ExecutionResult.Passed })]
            })]
        }).ToArray();
        var path = ReportGenerator.GenerateHtmlReport([], all, DateTime.UtcNow, DateTime.UtcNow, null, Path.Combine(temp, fileName),
            "Plain Report", true, diagramFormat: DiagramFormat.PlantUml, plantUmlRendering: PlantUmlRendering.BrowserJs,
            toggleDefaults: ResolvedToggleDefaults.BuiltIn with { FeaturesExpanded = open });
        File.Copy(path, Path.Combine(Out!, fileName), true);
    }

    private static DiagramApiReports.Scenario[] Diagrams() =>
        [.. Enumerable.Range(1, 24).Select(s => new DiagramApiReports.Scenario($"d{s:00}", $"Scenario {s:00}",
            [.. Enumerable.Range(0, 3 + s * 5 % 9).SelectMany(k => DiagramApiReports.Call($"d{s:00}", s * 20 + k, k % 3 == 2 ? "POST" : "GET",
                $"/api/orders/{s}/{k}", DiagramApiReports.Body($"s{s}k{k}", 3 + (s + k) % 8), k % 2 == 0 ? "Orders API" : "Stock API"))]))];

    private static void LongOpen(string temp, string fileName)
    {
        var features = Enumerable.Range(1, 60).Select(f => new Feature
        {
            DisplayName = $"Feature {f:00}",
            Scenarios = [.. Enumerable.Range(1, 3).Select(s => new Scenario
            {
                Id = $"f{f}s{s}", DisplayName = $"Scenario {f:00}.{s}", Result = ExecutionResult.Passed,
                Duration = TimeSpan.FromMilliseconds(10 * s), Tags = [$"area-{f:00}"],
                Steps = [new ScenarioStep { Keyword = "Then", Text = "it bakes", Status = ExecutionResult.Passed }]
            })]
        }).ToArray();
        var path = ReportGenerator.GenerateHtmlReport([], features, DateTime.UtcNow, DateTime.UtcNow, null, Path.Combine(temp, fileName),
            "Long Report", true, diagramFormat: DiagramFormat.PlantUml, plantUmlRendering: PlantUmlRendering.BrowserJs,
            toggleDefaults: ResolvedToggleDefaults.BuiltIn with { FeaturesExpanded = true });
        File.Copy(path, Path.Combine(Out!, fileName), true);
    }
}
