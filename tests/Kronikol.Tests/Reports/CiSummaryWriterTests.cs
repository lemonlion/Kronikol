using Kronikol.Reports;

namespace Kronikol.Tests.Reports;

public class CiSummaryWriterTests
{
    [Fact]
    public void Write_GitHubActions_appends_to_step_summary_file()
    {
        string? writtenPath = null;
        string? writtenContent = null;

        CiSummaryWriter.Write(
            "# Summary",
            CiEnvironment.GitHubActions,
            getEnvVar: name => name == "GITHUB_STEP_SUMMARY" ? "/tmp/summary.md" : null,
            appendFile: (path, content) => { writtenPath = path; writtenContent = content; },
            command: _ => { },
            handoff: null);

        Assert.Equal("/tmp/summary.md", writtenPath);
        Assert.Equal("# Summary", writtenContent);
    }

    /// <summary>A file of the agent's own temp folder, posted under a title; <see cref="AzureDevOpsHandoffTests"/> has why.</summary>
    [Fact]
    public void Write_AzureDevOps_hands_the_agent_a_file_and_names_the_section()
    {
        var agentTemp = Directory.CreateTempSubdirectory("kronikol-summary-writer-").FullName;
        try
        {
            var lines = new List<string>();
            Func<string, string?> agent = name => name == "AGENT_TEMPDIRECTORY" ? agentTemp : null;

            CiSummaryWriter.Write("# Summary", CiEnvironment.AzureDevOps, agent, (_, _) => { }, lines.Add,
                AzureDevOpsHandoff.ForRun(agent, ["Shop.Tests", "net10.0"], section: true, upload: null));

            var section = AgentCommand.TryParse(Assert.Single(lines))!;
            Assert.True(section.IsSection);
            Assert.Equal("Kronikol - Shop.Tests net10.0", section.Name);
            Assert.StartsWith(agentTemp, section.Data);
            Assert.EndsWith(".md", section.Data);
            Assert.Equal("# Summary", File.ReadAllText(section.Data));
        }
        finally
        {
            Directory.Delete(agentTemp, recursive: true);
        }
    }

    [Fact]
    public void Write_None_does_nothing()
    {
        var called = false;

        CiSummaryWriter.Write(
            "# Summary",
            CiEnvironment.None,
            getEnvVar: _ => null,
            appendFile: (_, _) => called = true,
            command: _ => called = true,
            handoff: null);

        Assert.False(called);
    }

    [Fact]
    public void Write_GitHubActions_does_nothing_when_summary_path_missing()
    {
        var called = false;

        CiSummaryWriter.Write(
            "# Summary",
            CiEnvironment.GitHubActions,
            getEnvVar: _ => null,
            appendFile: (_, _) => called = true,
            command: _ => { },
            handoff: null);

        Assert.False(called);
    }

    [Fact]
    public void Write_AzureDevOps_with_nowhere_to_hand_a_file_over_prints_nothing()
    {
        var lines = new List<string>();

        CiSummaryWriter.Write("# Summary", CiEnvironment.AzureDevOps, _ => null, (_, _) => { }, lines.Add,
            AzureDevOpsHandoff.ForRun(_ => null, ["Shop.Tests"], section: true, upload: null));

        Assert.Empty(lines);
    }
}
