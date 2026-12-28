using System.Text.RegularExpressions;
using System.Xml.Linq;
using Kronikol.Tests.Tool;
using Kronikol.Tool;

namespace Kronikol.Tests.Packaging;

/// <summary>
/// A scaffolded project gets for its agents what <c>kronikol init-agents</c> writes into a repository that came first: the
/// skill, <c>CLAUDE.md</c>, <c>AGENTS.md</c> and, from 5.36.0, the <c>.ignore</c> that lets a search find what a run wrote
/// (plans/AGENTS_IGNORE_PLAN.md, Q4). The package takes them by path from the one copy under <c>templates/</c>, so no
/// template's folder shows them, and a scaffolded project builds without any: only CI's template job, which packs and
/// scaffolds, would notice one missing, and only one its list names. So the package, that list and the package's README are
/// held to what the command writes.
/// </summary>
public class TemplateAgentFilesTests : IDisposable
{
    private const string Skill = ".claude/skills/kronikol-test-debugging/";

    private readonly string _directory = Directory.CreateTempSubdirectory("kronikol-template-files").FullName;

    public void Dispose()
    {
        try { Directory.Delete(_directory, recursive: true); } catch (IOException) { }
        GC.SuppressFinalize(this);
    }

    private static string Read(params string[] parts) =>
        File.ReadAllText(Path.Combine([BuiltTool.RepoRoot, .. parts])).ReplaceLineEndings("\n");

    /// <summary>Every file <c>init-agents</c> writes into an empty folder, by its path there.</summary>
    private string[] Written()
    {
        var error = new StringWriter();
        Assert.True(InitAgentsCommand.Run([_directory], new StringWriter(), error) == 0, error.ToString());
        return [.. Directory.GetFiles(_directory, "*", SearchOption.AllDirectories)
            .Select(file => Path.GetRelativePath(_directory, file).Replace('\\', '/')).Order(StringComparer.Ordinal)];
    }

    [Fact]
    public void Every_template_carries_each_file_init_agents_writes()
    {
        var packed = XDocument.Load(Path.Combine(BuiltTool.RepoRoot, "templates", "Kronikol.Templates.csproj"))
            .Descendants("Target").Single(target => (string?)target.Attribute("Name") == "_PackKronikolAgentFilesIntoEveryTemplate")
            .Descendants("Content").Select(content => ((string)content.Attribute("PackagePath")!).Replace('\\', '/').Replace("content/$(_KronikolTemplateRoot)/", ""))
            .ToArray();

        // The skill is packed as a folder, whatever is in it.
        Assert.Empty(Written().Where(file => !packed.Contains(file) && !(file.StartsWith(Skill, StringComparison.Ordinal) && packed.Any(path => path.StartsWith(Skill, StringComparison.Ordinal)))));
    }

    [Fact]
    public void CIs_template_job_looks_for_each_of_them_in_the_package_and_in_every_scaffold()
    {
        var listed = Regex.Match(Read(".github", "workflows", "ci.yml"), "AGENT_FILES=\"([^\"]+)\"").Groups[1].Value
            .Replace("$SKILL/", Skill, StringComparison.Ordinal).Split(' ');

        Assert.Equal(Written(), listed.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void The_packages_readme_names_each_of_them()
    {
        var readme = Read("templates", "README.md");

        Assert.All(Written(), file => Assert.Contains(file.StartsWith(Skill, StringComparison.Ordinal) ? $"`{Skill}`" : $"`{file}`", readme, StringComparison.Ordinal));
    }
}
