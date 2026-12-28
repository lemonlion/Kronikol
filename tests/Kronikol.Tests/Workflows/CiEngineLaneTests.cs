using Kronikol.Tests.Tool;
using YamlDotNet.RepresentationModel;

namespace Kronikol.Tests.Workflows;

/// <summary>
/// CI's one lane for Playwright's Firefox and WebKit. Every other lane installs Chromium alone and skips the tests that need
/// the two, and a skipped test leaves its run green: until this lane came, none of them had ever run in CI, and #235, a
/// fault of the report that only they showed, was taken for a flake (plans/BACK_LANDING_PLAN.md Q3). So the lane has to
/// install both, run every test that says it needs one, and fail rather than skip where one is missing.
/// <c>EngineLaneTests</c>, in the end-to-end project, holds the tests to saying it.
/// </summary>
public class CiEngineLaneTests
{
    [Fact]
    public void One_lane_installs_Firefox_and_WebKit_and_runs_every_test_that_names_them()
    {
        var lane = Assert.Single(Matrix(), entry => Text(entry, "browsers") is not null);

        Assert.Equal("tests/Kronikol.Tests.EndToEnd", Text(lane, "projects"));
        Assert.Equal("firefox|webkit", Text(lane, "filter"));
        Assert.Equal("true", Text(lane, "needs-playwright"));
        // the shared fixture opens Chromium for every class, whichever browser its tests go on to start
        Assert.Equal(["chromium", "firefox", "webkit"], Text(lane, "browsers")!.Split(' ').Order(StringComparer.Ordinal));
    }

    [Fact]
    public void The_lane_s_browsers_are_the_ones_installed_and_required()
    {
        var install = Step("Install Playwright browsers");
        var commands = Text(install, "run")!.Split('\n').Where(line => line.Contains("\"$PLAYWRIGHT\" install", StringComparison.Ordinal)).ToList();
        Assert.Equal(2, commands.Count);
        Assert.All(commands, line => Assert.Contains("${{ matrix.browsers || 'chromium' }}", line));

        // PlaywrightTestBase.LaunchAsync: with it a browser that does not start fails its test, without it the test is skipped
        var env = (YamlMappingNode)Step("Build & Test")["env"];
        Assert.Equal("${{ matrix.browsers && 'true' || 'false' }}", Text(env, "KRONIKOL_ENGINES_REQUIRED"));
    }

    private static YamlMappingNode Job()
    {
        var stream = new YamlStream();
        stream.Load(new StringReader(File.ReadAllText(Path.Combine(BuiltTool.RepoRoot, ".github", "workflows", "ci.yml"))));
        return (YamlMappingNode)((YamlMappingNode)((YamlMappingNode)stream.Documents[0].RootNode)["jobs"])["test"];
    }

    private static IEnumerable<YamlMappingNode> Matrix() =>
        ((YamlSequenceNode)((YamlMappingNode)((YamlMappingNode)Job()["strategy"])["matrix"])["include"]).Cast<YamlMappingNode>();

    private static YamlMappingNode Step(string name) =>
        ((YamlSequenceNode)Job()["steps"]).Cast<YamlMappingNode>().Single(step => Text(step, "name") == name);

    private static string? Text(YamlMappingNode node, string key) =>
        node.Children.TryGetValue(new YamlScalarNode(key), out var value) ? ((YamlScalarNode)value).Value : null;
}
