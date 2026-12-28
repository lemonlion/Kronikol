using System.Text.RegularExpressions;
using Kronikol.Constants;
using Kronikol.Tests.Tool;
using YamlDotNet.RepresentationModel;

namespace Kronikol.Tests.Workflows;

/// <summary>
/// What made CI red on 2026-12-27 and 28 with nothing wrong in the commit: the CDN a report names refused the runners, and GitHub had
/// no macOS machine to give. These facts hold the workflows to what replaced each.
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
        Assert.Contains("runs-on: macos-latest", File.ReadAllText(Repo(".github", "workflows", "macos.yml")));
    }

    [Fact]
    public void A_job_no_machine_took_is_run_again_in_every_workflow_that_tests()
    {
        var names = ((YamlSequenceNode)Root("rerun-unstarted.yml")["on"]["workflow_run"]["workflows"]).Select(n => ((YamlScalarNode)n).Value).ToList();

        foreach (var file in new[] { "ci.yml", "macos.yml", "history-action.yml" })
            Assert.Contains(Scalar(Root(file), "name"), names);
    }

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
