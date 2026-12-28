using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Kronikol.Reports;
using Kronikol.Tests.History;
using static Kronikol.Tests.History.SuitesWorld;

namespace Kronikol.Tests.Reports.Merge;

/// <summary>
/// Wherever a merged report of several test projects names a feature, it says whose it is (#152, plans/MERGED_SUITES_PLAN.md 5.5), and a
/// report of one project says nothing of it. Nine projects with a <c>MessageHandlerTests</c> each are otherwise nine rows with one name.
/// What only shows in a browser is held by <c>MergedSuitesPageTests</c> among the end-to-end tests.
/// </summary>
public class MergedSuitesLabelsTests : IDisposable
{
    private readonly SuitesWorld _world = new();

    public void Dispose()
    {
        _world.Dispose();
        GC.SuppressFinalize(this);
    }

    private static readonly DateTime Start = new(2026, 12, 1, 9, 0, 0, DateTimeKind.Utc);

    private static Scenario S(string name, bool failed = false, double ms = 100) => new()
    {
        Id = Guid.NewGuid().ToString("N"), DisplayName = name, Duration = TimeSpan.FromMilliseconds(ms),
        Result = failed ? ExecutionResult.Failed : ExecutionResult.Passed, ErrorMessage = failed ? "Expected 201 but found 500" : null
    };

    private string Shard(string folder, string? suite, params Scenario[] scenarios)
    {
        var path = Path.Combine(Directory.CreateDirectory(_world.In("shards", folder)).FullName, "TestRunReport.json");
        File.WriteAllText(path, ReportGenerator.GenerateMergeableReportJson([new Feature { DisplayName = "Messages", Scenarios = scenarios }], Start, Start.AddMinutes(1), null, null, null, null,
            WholeTestFlowVisualization.None, null, suite: suite));
        return path;
    }

    private Merged Merge(params string[] inputs) => _world.Merge(_ => null, "out", inputs);

    /// <summary>Orders, Payments and a project that names no suite, with one failing test of one name each.</summary>
    private Merged Three()
    {
        Shard("orders", Orders, S("Handles the message", failed: true, ms: 143), S("Rejects a bad message", ms: 90));
        Shard("payments", Payments, S("Handles the message", failed: true, ms: 287));
        Shard("unnamed", null, S("Handles the message", failed: true, ms: 507));
        return Merge(_world.In("shards"));
    }

    private Merged One()
    {
        Shard("orders-1", Orders, S("Handles the message", failed: true, ms: 143), S("Rejects a bad message", ms: 90));
        Shard("orders-2", Orders, S("Retries twice", failed: true, ms: 287));
        return Merge(_world.In("shards"));
    }

    // ─── The page ──────────────────────────────────────────────

    /// <summary>What a reader reads: where a long name may go on the next line is no part of it.</summary>
    private static string[] All(string html, string pattern) =>
        [.. Regex.Matches(html.Replace("<wbr>", "", StringComparison.Ordinal), pattern, RegexOptions.Singleline).Select(m => WebUtility.HtmlDecode(m.Groups[1].Value))];

    [Fact]
    public void The_page_says_whose_each_feature_is()
    {
        var html = Three().Html;

        Assert.Equal(["", Orders, Payments], All(html, "<details class=\"feature\"[^>]* data-suite=\"([^\"]*)\""));
        string[] labels = ["no suite", Orders, Payments];
        Assert.Equal(labels, All(html, "<summary class=\"h2[^\"]*\">Messages <span class=\"feature-suite\"[^>]*>([^<]*)</span>"));
        Assert.Equal(labels, All(html, "Messages</button> <span class=\"feature-suite\"[^>]*>([^<]*)</span></td>"));
        Assert.Equal(labels.Select(l => $"Messages ({l}) ›"), All(html, "<span class=\"failure-cluster-feature\">([^<]*)</span>"));
        // The longest first.
        Assert.Equal([$"Handles the message · Messages (no suite)", $"Handles the message · Messages ({Payments})", $"Handles the message · Messages ({Orders})", $"Rejects a bad message · Messages ({Orders})"],
            All(html, "<a class=\"timeline-label\" href=\"[^\"]*\" title=\"([^\"]*)\""));
        Assert.Contains(".feature-suite {", html, StringComparison.Ordinal);
        Assert.Contains("feature, scenario, status, duration in milliseconds and suite\">", html, StringComparison.Ordinal);
        // Sorted by the feature's name: with the suite after it, "Messages API" of one project stood between two projects' Messages.
        Assert.Equal(["Messages", "Messages", "Messages"], All(html, "<td data-sort=\"([^\"]*)\"><button type=\"button\" class=\"feature-open\""));
        // An assembly's name is one long word, which may go on the next line after a dot.
        Assert.Contains(">Orders.<wbr>Tests</span>", html, StringComparison.Ordinal);
        // The search reads a scenario by this, and `orders` would find every test of Orders.Tests, whatever it is about.
        var searched = All(html, " data-search=\"([^\"]*)\"");
        Assert.Equal(4, searched.Length);
        Assert.All(searched, text => Assert.DoesNotContain(".tests", text, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void The_page_of_one_project_says_nothing_of_suites()
    {
        var html = One().Html;

        Assert.DoesNotContain("<span class=\"feature-suite\"", html, StringComparison.Ordinal);
        Assert.DoesNotContain(".feature-suite {", html, StringComparison.Ordinal);
        Assert.DoesNotContain(" data-suite=", html, StringComparison.Ordinal);
        Assert.Contains("<td><button type=\"button\" class=\"feature-open\"", html, StringComparison.Ordinal);
        Assert.Equal(["Handles the message", "Rejects a bad message", "Retries twice"], All(html, "<a class=\"timeline-label\" href=\"[^\"]*\" title=\"([^\"]*)\"").Order(StringComparer.Ordinal));
        Assert.Equal(["Messages ›"], All(html, "<span class=\"failure-cluster-feature\">([^<]*)</span>").Distinct());
    }

    // ─── The files beside it, and the job log ──────────────────

    [Fact]
    public void The_digest_and_its_records_say_whose_a_failure_is()
    {
        var merged = Three();

        // The three share a message, so all are listed, one is written out, and the others are listed once more below it.
        string[] names = [$"Handles the message ({Orders})", $"Handles the message ({Payments})", "Handles the message (no suite)"];
        var rows = merged.Digest.Split('\n').Where(l => l.StartsWith("| `s", StringComparison.Ordinal)).ToList();
        Assert.Equal(5, rows.Count);
        Assert.All(names, name => Assert.Contains($"| {name} |", rows[..3].Single(r => r.Contains(name, StringComparison.Ordinal)), StringComparison.Ordinal));
        Assert.All(rows[3..], row => Assert.Contains(names, name => row.Contains($"| {name} |", StringComparison.Ordinal)));
        Assert.Contains("### 1. Messages › Handles the message (no suite)", merged.Digest, StringComparison.Ordinal);
        var records = merged.Records.Select(r => JsonDocument.Parse(r).RootElement).Where(r => r.GetProperty("kind").GetString() == "failure").ToList();
        Assert.Equal([null, Orders, Payments], records.Select(r => r.GetProperty("suite").GetString()).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void The_pointer_in_the_job_log_says_whose_a_failure_is()
    {
        var merged = Three();

        Assert.All([$"  Messages ({Orders}) › Handles the message", $"  Messages ({Payments}) › Handles the message", "  Messages (no suite) › Handles the message"],
            name => Assert.Contains(name, merged.Said.Out, StringComparison.Ordinal));
    }

    /// <summary>Where nothing failed the summary shows some of the tests that drew a diagram.</summary>
    [Fact]
    public void The_CI_summary_of_a_green_merge_says_whose_a_test_is()
    {
        var features = new[] { Orders, Payments }.Select(suite => new Feature { DisplayName = "Messages", Suite = suite, Scenarios = [S("Handles the message") with { Id = suite }] }).ToArray();
        var diagrams = features.Select(f => new DefaultDiagramsFetcher.DiagramAsCode(f.Suite!, "", "@startuml\nA -> B: GET /x\n@enduml")).ToArray();

        var summary = CiSummaryGenerator.GenerateMarkdown(features, diagrams, diagrams, Start, Start.AddSeconds(1));

        Assert.Contains($"<strong>Messages ({Orders}) — Handles the message</strong>", summary, StringComparison.Ordinal);
        Assert.Contains($"<strong>Messages ({Payments}) — Handles the message</strong>", summary, StringComparison.Ordinal);
    }

    [Fact]
    public void The_CI_summary_says_whose_a_failure_is()
    {
        Shard("orders", Orders, S("Handles the message", failed: true, ms: 143));
        Shard("payments", Payments, S("Handles the message", failed: true, ms: 287));
        var folder = _world.In("ci");
        var (output, error) = (new StringWriter(), new StringWriter());
        Assert.True(Kronikol.Tool.MergeCommand.Run([_world.In("shards"), "-o", Path.Combine(folder, "Combined.html"), "--ci-summary"], output, error, _ => null) == 0, error.ToString());

        var summary = File.ReadAllText(Path.Combine(folder, "CiSummary.md"));

        Assert.Contains($"<strong>Messages ({Orders}) — Handles the message</strong>", summary, StringComparison.Ordinal);
        Assert.Contains($"<strong>Messages ({Payments}) — Handles the message</strong>", summary, StringComparison.Ordinal);
    }

    [Fact]
    public void The_files_beside_a_report_of_one_project_say_nothing_of_suites()
    {
        var merged = One();

        Assert.True(merged.Digest.ReplaceLineEndings("\n").Contains("### 1. Messages › Handles the message\n", StringComparison.Ordinal), merged.Digest);
        Assert.DoesNotContain($"({Orders})", merged.Digest + merged.Said.Out, StringComparison.Ordinal);
        Assert.Equal(3, Tests(merged).Length);
        Assert.All(Tests(merged), t => Assert.False(t.TryGetProperty("suite", out _)));
    }

    /// <summary>The tests the service card beside the merge lists.</summary>
    private static JsonElement[] Tests(Merged merged) => [.. JsonDocument.Parse(File.ReadAllText(Path.Combine(merged.Folder, "service.json"))).RootElement
        .GetProperty("behaviour").GetProperty("scenarios").EnumerateArray()];

    /// <summary>The card lists its tests by feature and name, and two projects can have one of both.</summary>
    [Fact]
    public void The_service_card_says_whose_each_test_is()
    {
        var merged = Three();

        Assert.Equal([(null, "Handles the message"), (Orders, "Handles the message"), (Orders, "Rejects a bad message"), (Payments, "Handles the message")],
            Tests(merged).Select(t => (t.GetProperty("suite").GetString(), t.GetProperty("scenario").GetString())).Order());
        var ids = merged.Features.SelectMany(f => f.Scenarios.Select(s => (s.StableId, f.Suite))).ToDictionary(p => p.StableId, p => p.Suite);
        Assert.All(Tests(merged), t => Assert.Equal(ids[t.GetProperty("sid").GetString()!], t.GetProperty("suite").GetString()));
    }

    /// <summary>A CTRF viewer groups tests by their suite, which is the feature's name there: two projects' tests would be one group.</summary>
    [Fact]
    public void A_CTRF_document_of_the_merge_keeps_two_projects_tests_apart()
    {
        var merged = Three();
        var file = _world.In("ctrf.json");

        Assert.Equal(0, SuitesWorld.Ctrf(merged.Data, "-o", file).Exit);

        using var ctrf = JsonDocument.Parse(File.ReadAllText(file));
        Assert.Equal(["Messages (Orders.Tests)", "Messages (Orders.Tests)", "Messages (Payments.Tests)", "Messages (no suite)"],
            ctrf.RootElement.GetProperty("results").GetProperty("tests").EnumerateArray().Select(t => t.GetProperty("suite").GetString()).Order(StringComparer.Ordinal));
    }
}
