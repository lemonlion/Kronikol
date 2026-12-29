using System.Text.RegularExpressions;
using Kronikol.Constants;
using Kronikol.Tests.Tool;
using YamlDotNet.RepresentationModel;

namespace Kronikol.Tests.Workflows;

/// <summary>
/// What made CI red on 2026-12-27 and 28 with nothing wrong in the commit: the CDN a report names refused the runners, GitHub had no
/// macOS machine to give, and the history action's lane installed a version its own release had yet to publish. These facts hold the
/// workflows to what replaced each.
/// </summary>
public class WorkflowsWaitOnNoOneElseTests
{
    private const string Fetch = "bash .github/scripts/fetch-engine.sh";

    private static string Repo(params string[] path) => Path.Combine([BuiltTool.RepoRoot, .. path]);

    [Fact]
    public void Every_lane_that_draws_has_the_engine_before_it_tests()
    {
        var matrix = ((YamlSequenceNode)Job("ci.yml", "test")["strategy"]["matrix"]["include"]).Cast<YamlMappingNode>().ToList();
        // The projects whose facts ask for the pinned engine, less a lane filtered to facts that do not.
        var drawing = matrix
            .Where(e => Regex.IsMatch(Scalar(e, "projects") ?? "", @"tests/Kronikol\.Tests(\.EndToEnd)?(\s|$)") && Scalar(e, "filter") != "Kronikol.Tests.Templates")
            .ToList();

        Assert.True(drawing.Count > 5, "the browser suite's lanes and Core Tests");
        Assert.All(drawing, e => Assert.True(Scalar(e, "needs-engine") == "true" || Scalar(e, "needs-playwright") == "true", Scalar(e, "name")));

        foreach (var (file, job, tests) in new[] { ("ci.yml", "test", "Build & Test"), ("ci.yml", "test-as-root", "Test"), ("release.yml", "release", "Test") })
        {
            var steps = ((YamlSequenceNode)Job(file, job)["steps"]).Cast<YamlMappingNode>().ToList();
            var fetch = steps.FindIndex(s => Scalar(s, "run") == Fetch);
            Assert.True(fetch >= 0 && fetch < steps.FindIndex(s => Scalar(s, "name") == tests), $"{file}, {job}: the engine is fetched before {tests}");
            if (job == "test")
                Assert.Equal("matrix.needs-playwright || matrix.needs-engine", Scalar(steps[fetch], "if"));
        }
    }

    [Fact]
    public void The_script_reads_the_pinned_engine_from_the_line_the_product_names_it_on()
    {
        var script = File.ReadAllText(Repo(".github", "scripts", "fetch-engine.sh"));
        var source = File.ReadAllText(Repo("src", "Kronikol", "Constants", "TrackingDefaults.cs"));

        // The script's own sed expression, as a .NET one.
        Assert.Contains("""s/.*PlantUmlJsCdnBase = "\([^"]*\)".*/\1/p""", script);
        var named = Assert.Single(Regex.Matches(source, "PlantUmlJsCdnBase = \"([^\"]*)\""));
        Assert.Equal(TrackingDefaults.PlantUmlJsCdnBase, named.Groups[1].Value);
        Assert.Matches("^https://cdn\\.jsdelivr\\.net/gh/[^/@]+/[^/@]+@[^/@]+$", TrackingDefaults.PlantUmlJsCdnBase);
        Assert.Contains(PinnedEngine.DirectoryVariable + "=$engine", script);
    }

    [Fact]
    public void CI_waits_for_no_macOS_machine()
    {
        var text = File.ReadAllText(Repo(".github", "workflows", "ci.yml"));

        Assert.DoesNotMatch(@"(?m)^\s*(-\s*)?(os|runs-on):.*macos", text);
        Assert.Contains("runs-on: macos-", File.ReadAllText(Repo(".github", "workflows", "macos.yml")));
    }

    /// <summary>
    /// GitHub has run short of arm64 macOS machines since November 2026 (actions/runner-images#15291), and <c>macos-latest</c> is one:
    /// on 2026-12-28 such a job got no machine in five and a half hours, and an Intel one got its in seven minutes. The jobs are there
    /// for macOS's bash 3.2, git and BSD tools, which both have.
    /// </summary>
    [Fact]
    public void A_macOS_job_asks_for_an_Intel_machine()
    {
        var asked = Directory.GetFiles(Repo(".github", "workflows"), "*.yml")
            .SelectMany(file => Regex.Matches(File.ReadAllText(file), @"(?m)^\s*(?:-\s*)?(?:os|runs-on):\s*(macos-\S+)").Select(m => (File: Path.GetFileName(file), Label: m.Groups[1].Value)))
            .ToList();

        Assert.True(asked.Count >= 2, "macos.yml and the history action's lane");
        Assert.All(asked, a => Assert.True(a.Label.EndsWith("-intel", StringComparison.Ordinal), $"{a.File} asks for {a.Label}"));
    }

    [Fact]
    public void A_job_no_machine_took_is_run_again_in_every_workflow_that_tests()
    {
        var names = ((YamlSequenceNode)Root("rerun-unstarted.yml")["on"]["workflow_run"]["workflows"]).Select(n => ((YamlScalarNode)n).Value).ToList();

        foreach (var file in new[] { "ci.yml", "macos.yml", "history-action.yml" })
            Assert.Contains(Scalar(Root(file), "name"), names);
    }

    [Fact]
    public void Every_job_of_the_history_lane_that_installs_the_tool_can_install_the_checkouts_own()
    {
        var jobs = ((YamlMappingNode)Root("history-action.yml")["jobs"]).Children
            .Select(j => (Name: ((YamlScalarNode)j.Key).Value!, Job: (YamlMappingNode)j.Value))
            .Select(j => (j.Name, j.Job, Steps: ((YamlSequenceNode)j.Job["steps"]).Cast<YamlMappingNode>().ToList()))
            .ToList();
        var installing = jobs.Where(j => j.Steps.Any(Installs)).ToList();

        Assert.True(installing.Count >= 4, "the legs, the racers, the artifact route and the check");
        Assert.All(installing, j =>
        {
            var source = j.Steps.FindIndex(s => Scalar(s, "uses") == "./.github/actions/unpublished-tool");
            Assert.True(source >= 0 && source < j.Steps.FindIndex(s => Installs(s)), $"{j.Name} adds the checkout's own tool before it installs one");
            // A sparse checkout has only what it lists.
            var sparse = j.Steps.Select(s => s.Children.TryGetValue(new YamlScalarNode("with"), out var with) ? Scalar((YamlMappingNode)with, "sparse-checkout") : null)
                .FirstOrDefault(v => v is not null);
            Assert.True(sparse is null || sparse.Contains(".github/actions"), $"{j.Name} checks out .github/actions");
        });
    }

    /// <summary>
    /// One group for the whole repository holds one waiting run, so a pull request cancelled the one waiting before it: 14 of the 37 runs
    /// up to 2026-12-28 ended that way. A group a pull request needs scratch branches a pull request, as every run deletes its own first.
    /// </summary>
    [Fact]
    public void A_pull_requests_history_lane_neither_cancels_nor_writes_over_another_ones()
    {
        var root = Root("history-action.yml");

        Assert.Contains("github.event.pull_request.number", Scalar((YamlMappingNode)root["concurrency"], "group"));
        var env = (YamlMappingNode)root["env"];
        var branches = env.Children.Keys.Select(k => ((YamlScalarNode)k).Value!).Where(k => k.StartsWith("LANE", StringComparison.Ordinal)).ToList();
        Assert.True(branches.Count >= 3, "the legs', the artifact route's and the held ledger's");
        Assert.All(branches, name => Assert.Contains("github.event.pull_request.number", Scalar(env, name)));

        // "Re-run failed jobs" starts from what the legs that passed left there, so only a run that is whole clears up.
        var clear = Job("history-action.yml", "clear");
        var last = ((YamlSequenceNode)clear["needs"]).Select(n => ((YamlScalarNode)n).Value).ToList();
        Assert.Contains("check", last);
        Assert.Contains("held", last);
        Assert.DoesNotContain("always()", Scalar(clear, "if"));
        Assert.DoesNotContain("cancelled()", Scalar(clear, "if"));
    }

    private static bool Installs(YamlMappingNode step) =>
        Scalar(step, "uses")?.StartsWith("./templates/github-actions/kronikol-history/", StringComparison.Ordinal) == true
        || Scalar(step, "run")?.Contains("dotnet tool install Kronikol.Tool", StringComparison.Ordinal) == true;

    private static YamlMappingNode Job(string file, string job) => (YamlMappingNode)Root(file)["jobs"][job];

    private static YamlMappingNode Root(string file)
    {
        var stream = new YamlStream();
        stream.Load(new StringReader(File.ReadAllText(Repo(".github", "workflows", file))));
        return (YamlMappingNode)stream.Documents[0].RootNode;
    }

    private static string? Scalar(YamlMappingNode node, string key) =>
        node.Children.TryGetValue(new YamlScalarNode(key), out var value) ? (value as YamlScalarNode)?.Value : null;
}
