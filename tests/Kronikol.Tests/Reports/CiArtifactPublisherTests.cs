using Kronikol.Reports;

namespace Kronikol.Tests.Reports;

public class CiArtifactPublisherTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("kronikol-publisher-").FullName;

    public CiArtifactPublisherTests() => Directory.CreateDirectory(AgentTemp);

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { /* best effort */ }
    }

    private string Reports => Path.Combine(_dir, "Reports");
    private string AgentTemp => Path.Combine(_dir, "_temp");

    private string Written(string name, string content = "x")
    {
        var path = Path.Combine([Reports, .. name.Split('/')]);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return path;
    }

    private (AgentCommand? Upload, List<string> Lines) Upload(string name, string[] files, IReadOnlyList<(string Path, string Folder)>? retained = null)
    {
        var lines = new List<string>();
        Func<string, string?> agent = variable => variable switch { "AGENT_TEMPDIRECTORY" => AgentTemp, "SYSTEM_HOSTTYPE" => "build", _ => null };
        CiArtifactPublisher.Publish(files, CiEnvironment.AzureDevOps, 1, agent, (_, _) => { }, RunEndOutput.To(lines.Add),
            AzureDevOpsHandoff.ForOne(agent, [], section: false, upload: name), retained);
        return (lines.Select(AgentCommand.TryParse).SingleOrDefault(c => c is { IsUpload: true }), lines);
    }

    private static string[] Staged(AgentCommand upload) =>
        Directory.EnumerateFiles(upload.Data, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(upload.Data, f).Replace('\\', '/')).Order(StringComparer.Ordinal).ToArray();

    /// <summary>
    /// What a run and a merge hand the upload: the report outputs by extension, and <c>query.cs</c> by name.
    /// Picked by extension alone, <c>query.cs</c> never reached an Azure DevOps artifact, where every file is
    /// named to the agent, while GitHub Actions uploads the whole directory and so carried it. Only that name:
    /// any other <c>.cs</c> file in the folder is somebody else's.
    /// </summary>
    [Fact]
    public void ReportFiles_takes_the_report_outputs_and_query_cs_and_nothing_else()
    {
        var dir = Path.Combine(Path.GetTempPath(), "kronikol-artifact-files-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(dir, "runs"));
        try
        {
            foreach (var name in new[] { "TestRunReport.html", "TestRunReport.json", "Failures.jsonl", "CLAUDE.md", "query.cs", "Helper.cs", "notes.txt", "runs/inner.html" })
                File.WriteAllText(Path.Combine(dir, name), "x");

            var files = CiArtifactPublisher.ReportFiles(dir).Select(Path.GetFileName).ToArray();

            Assert.Equal(["CLAUDE.md", "Failures.jsonl", "TestRunReport.html", "TestRunReport.json", "query.cs"], files);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    /// <summary>
    /// The file beside <c>query.cs</c> goes with it, since an artifact is often unpacked inside the repository's checkout.
    /// A <c>Directory.Build.props</c> that is not Kronikol's is the repository's own, and no report output.
    /// </summary>
    [Theory]
    [InlineData("<!-- Written by Kronikol beside query.cs, for query.cs alone. -->\n<Project />", true)]
    [InlineData("<Project />", false)]
    public void ReportFiles_takes_the_file_beside_query_cs_only_when_Kronikol_wrote_it(string text, bool taken)
    {
        var dir = Directory.CreateTempSubdirectory("kronikol-artifact-files-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(dir, "query.cs"), "x");
            File.WriteAllText(Path.Combine(dir, "Directory.Build.props"), text);

            var files = CiArtifactPublisher.ReportFiles(dir).Select(Path.GetFileName).ToArray();

            Assert.Equal(taken ? ["Directory.Build.props", "query.cs"] : ["query.cs"], files);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    /// <summary>
    /// One command for the lot, naming a folder in the agent's own temp folder. It was one a file, each naming the file
    /// where it was written; <see cref="AzureDevOpsHandoffTests"/> has why that failed steps.
    /// </summary>
    [Fact]
    public void Publish_AzureDevOps_uploads_copies_of_the_files_in_one_folder()
    {
        var (upload, _) = Upload("TestReports", [Written("TestRunReport.html"), Written("Specs.yml")]);

        Assert.Equal("TestReports", upload!.ArtifactName);
        Assert.Equal("TestReports", upload.ContainerFolder);
        Assert.StartsWith(AgentTemp, upload.Data);
        Assert.Equal(["Specs.yml", "TestRunReport.html"], Staged(upload));
    }

    [Fact]
    public void Publish_AzureDevOps_uploads_a_kept_run_under_the_folder_it_has_on_disk()
    {
        // A retried job keeps its failing attempt under runs/. Left out of the artifact, the evidence
        // stays on a runner nobody can reach.
        Written("runs/gh_7_1/Run.json",
            """{"runManifestVersion":1,"run":"gh:7:1","at":"2026-09-18T10:16:11Z","suite":"Suite","scenarios":3,"failed":1,"files":["Failures.md"],"attachments":["attachments/shot.png"]}""");
        Written("runs/gh_7_1/Failures.md", "# Failures");
        Written("runs/gh_7_1/attachments/shot.png");
        Written("runs/.incoming-gh_8_1/Failures.md", "half a rotation");

        var (upload, _) = Upload("TestReports", [Written("TestRunReport.html")], CiArtifactPublisher.RetainedFiles(Reports));

        Assert.Equal(["TestRunReport.html", "runs/gh_7_1/Failures.md", "runs/gh_7_1/Run.json", "runs/gh_7_1/attachments/shot.png"], Staged(upload!));
    }

    [Fact]
    public void Publish_AzureDevOps_uses_the_artifact_name_it_is_given()
    {
        var (upload, _) = Upload("My reports; all]", [Written("TestRunReport.html")]);

        Assert.Equal("My reports; all]", upload!.ArtifactName);
        Assert.Equal("My reports; all]", upload.ContainerFolder);
    }

    [Fact]
    public void Publish_AzureDevOps_skips_files_that_do_not_exist()
    {
        var (upload, lines) = Upload("TestReports", [Written("TestRunReport.html"), Path.Combine(Reports, "Missing.html")]);

        Assert.Equal(["TestRunReport.html"], Staged(upload!));
        Assert.Single(lines);
    }

    [Fact]
    public void Publish_AzureDevOps_with_no_file_to_upload_prints_nothing()
    {
        // The agent warns about an empty folder; there is nothing to say.
        var (upload, lines) = Upload("TestReports", [Path.Combine(Reports, "Missing.html")]);

        Assert.Null(upload);
        Assert.Empty(lines);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public void Publish_AzureDevOps_never_sends_an_upload_with_no_name(string name)
    {
        // "Artifact Name is required", and the step fails.
        var (upload, _) = Upload(name, [Written("TestRunReport.html")]);

        Assert.Equal("TestReports", upload!.ArtifactName);
    }

    [Fact]
    public void Publish_GitHubActions_writes_reports_path_to_github_output()
    {
        string? writtenPath = null;
        var writtenContents = new List<string>();

        CiArtifactPublisher.Publish(
            ["/reports/TestRunReport.html"],
            CiEnvironment.GitHubActions,
            retentionDays: 1,
            getEnvVar: name => name == "GITHUB_OUTPUT" ? "/tmp/output" : null,
            appendFile: (path, content) => { writtenPath = path; writtenContents.Add(content); },
            output: RunEndOutput.To(_ => { }),
            handoff: null);

        Assert.Equal("/tmp/output", writtenPath);
        Assert.Contains(writtenContents, c => c.StartsWith("reports-path=") && c.TrimEnd('\n').EndsWith("reports"));
    }

    [Fact]
    public void Publish_GitHubActions_does_nothing_when_output_path_missing()
    {
        var called = false;

        CiArtifactPublisher.Publish(
            ["/reports/TestRunReport.html"],
            CiEnvironment.GitHubActions,
            retentionDays: 1,
            getEnvVar: _ => null,
            appendFile: (_, _) => called = true,
            output: RunEndOutput.To(_ => called = true),
            handoff: null);

        Assert.False(called);
    }

    [Fact]
    public void Publish_None_does_nothing()
    {
        var called = false;

        CiArtifactPublisher.Publish(
            ["/reports/TestRunReport.html"],
            CiEnvironment.None,
            retentionDays: 1,
            getEnvVar: _ => null,
            appendFile: (_, _) => called = true,
            output: RunEndOutput.To(_ => called = true),
            handoff: null);

        Assert.False(called);
    }

    [Fact]
    public void Publish_GitHubActions_writes_retention_days_output()
    {
        var writtenContents = new List<string>();

        CiArtifactPublisher.Publish(
            ["/reports/TestRunReport.html"],
            CiEnvironment.GitHubActions,
            retentionDays: 1,
            getEnvVar: name => name == "GITHUB_OUTPUT" ? "/tmp/output" : null,
            appendFile: (_, content) => writtenContents.Add(content),
            output: RunEndOutput.To(_ => { }),
            handoff: null);

        Assert.Contains(writtenContents, c => c.Contains("reports-retention-days=1"));
    }

    [Fact]
    public void Publish_GitHubActions_uses_custom_retention_days()
    {
        var writtenContents = new List<string>();

        CiArtifactPublisher.Publish(
            ["/reports/TestRunReport.html"],
            CiEnvironment.GitHubActions,
            retentionDays: 7,
            getEnvVar: name => name == "GITHUB_OUTPUT" ? "/tmp/output" : null,
            appendFile: (_, content) => writtenContents.Add(content),
            output: RunEndOutput.To(_ => { }),
            handoff: null);

        Assert.Contains(writtenContents, c => c.Contains("reports-retention-days=7"));
    }
}
