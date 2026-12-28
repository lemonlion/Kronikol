using System.Text;
using System.Text.Json;
using Kronikol.Reports;
using Kronikol.Tool;

namespace Kronikol.Tests.Reports;

/// <summary>
/// What a run and a merge hand the Azure Pipelines agent (#177, <c>plans/CI_DELIVERY_PLAN.md</c> R1).
///
/// <para>The agent fails the step over a command it cannot carry out: a file it cannot see, an upload in a classic release,
/// a name its parser cuts short. Under <c>dotnet test</c> nobody heard Kronikol's commands, so nobody found that several of
/// them would: the summary was posted from the system's temp folder, which a container job does not share; the upload was
/// one command a file, every project's to one name, and that the name the wiki's own publish step takes. So the facts read
/// each command as the agent does (<see cref="AgentCommand"/>) and look at what it names.</para>
/// </summary>
[Collection("DiagramsFetcher")]
public class AzureDevOpsHandoffTests : IDisposable
{
    private static readonly DateTime Start = new(2026, 1, 1, 10, 0, 0, DateTimeKind.Utc);

    private readonly string _dir = Directory.CreateTempSubdirectory("kronikol-ado-").FullName;

    public AzureDevOpsHandoffTests()
    {
        Directory.CreateDirectory(AgentTemp);
        DefaultDiagramsFetcher.Reset();
    }

    public void Dispose()
    {
        DefaultDiagramsFetcher.Reset();
        try { Directory.Delete(_dir, true); } catch { /* best effort */ }
    }

    private string AgentTemp => Path.Combine(_dir, "_temp");
    private string Reports => Path.Combine(_dir, "s", "tests", "Shop.Tests", "Reports");

    // ─── Only what the agent can see (F1, F2) ─────────────────────

    [Fact]
    public void A_run_hands_over_files_in_the_agents_own_temp_folder()
    {
        var commands = AgentCommand.In(Run(failing: true, o => { o.WriteCiSummary = true; o.PublishCiArtifacts = true; }));

        Assert.Single(commands, c => c.IsSection);
        Assert.Contains(commands, c => c.IsUpload);
        Assert.All(commands, InTheAgentsTempFolder);
    }

    [Fact]
    public void A_failing_run_with_default_options_hands_over_its_section_the_same_way()
    {
        var section = Assert.Single(AgentCommand.In(Run(failing: true)));

        Assert.True(section.IsSection);
        InTheAgentsTempFolder(section);
        Assert.StartsWith("## Debug this run", File.ReadAllText(section.Data));
    }

    [Fact]
    public void A_merge_hands_over_files_in_the_agents_own_temp_folder()
    {
        var (exit, output, error) = Merge(Agent(), "--ci-summary", "--publish-artifacts");

        Assert.True(exit == 0, error);
        var commands = AgentCommand.In(output);
        Assert.Single(commands, c => c.IsSection);
        Assert.Contains(commands, c => c.IsUpload);
        Assert.All(commands, InTheAgentsTempFolder);
    }

    /// <summary>
    /// With no agent temp folder here nothing can be handed over: a container of the pipeline's own (<c>docker run</c>),
    /// where the agent sees none of the files, or a build elsewhere that sets <c>TF_BUILD</c> for what it switches on. A
    /// command there can only fail the step.
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("missing")]
    public void With_no_agent_temp_folder_here_nothing_is_printed_and_the_run_says_why(string? temp)
    {
        var env = Agent(("AGENT_TEMPDIRECTORY", temp == "missing" ? Path.Combine(_dir, "not-mounted", "_temp") : temp));

        var console = Run(failing: true, o => { o.WriteCiSummary = true; o.PublishCiArtifacts = true; }, env);

        Assert.DoesNotContain("##vso[", console);
        var said = Assert.Single(Diagnostics(), d => d.Kind == nameof(DiagnosticKind.OptionNotApplied)).Message;
        Assert.Contains("AGENT_TEMPDIRECTORY", said);
        // Not the folder alone: the next run would not know its job.
        Assert.Contains("SYSTEM_", said);
        Assert.Contains("AGENT_TEMPDIRECTORY", ReportHtml.Read(Path.Combine(Reports, "TestRunReport.labs.html")));
        // Nothing went to an artifact, so the text beside the report claims none.
        Assert.DoesNotContain("in this build's `", File.ReadAllText(Path.Combine(Reports, "CiSummary.md")));
    }

    [Fact]
    public void A_run_with_nothing_to_hand_over_says_nothing_about_it()
    {
        // Green, with default options: no section, no upload, so nothing was lost by having nowhere to put them.
        Run(failing: false, env: Agent(("AGENT_TEMPDIRECTORY", null)));

        Assert.DoesNotContain(Diagnostics(), d => d.Kind == nameof(DiagnosticKind.OptionNotApplied));
    }

    [Fact]
    public void A_merge_with_no_agent_temp_folder_here_says_why_and_succeeds()
    {
        var (exit, output, error) = Merge(Agent(("AGENT_TEMPDIRECTORY", null)), "--ci-summary", "--publish-artifacts");

        Assert.Equal(0, exit);
        Assert.DoesNotContain("##vso[", output);
        Assert.Single(error.Split('\n'), l => l.Contains("AGENT_TEMPDIRECTORY", StringComparison.Ordinal));
    }

    /// <summary>A folder that is there and cannot be written, as another user's can be in a container.</summary>
    [Fact]
    public void An_agent_temp_folder_that_cannot_be_written_costs_what_was_to_go_there()
    {
        using var folder = UnwritableFolder.Make(AgentTemp);
        Assert.SkipUnless(folder.Refuses, "this user writes a folder closed to it");

        var console = Run(failing: true, o => { o.WriteCiSummary = true; o.PublishCiArtifacts = true; });

        Assert.DoesNotContain("##vso[", console);
        Assert.Contains("could not be written", Assert.Single(Diagnostics(), d => d.Kind == nameof(DiagnosticKind.OptionNotApplied)).Message);
        Assert.DoesNotContain("in this build's `", File.ReadAllText(Path.Combine(Reports, "CiSummary.md")));
        Assert.NotNull(RunManifest.TryRead(Reports));
    }

    /// <summary>
    /// Found out before the text is written, not after: the merge's <c>CiSummary.md</c> said the reports were in an artifact
    /// that was then not made, and stderr said that the file could not be written, which it was.
    /// </summary>
    [Fact]
    public void A_merge_that_cannot_write_there_says_so_claims_nothing_and_succeeds()
    {
        using var folder = UnwritableFolder.Make(AgentTemp);
        Assert.SkipUnless(folder.Refuses, "this user writes a folder closed to it");

        var (exit, output, error) = Merge(Agent(), "--ci-summary", "--publish-artifacts");

        Assert.Equal(0, exit);
        Assert.DoesNotContain("##vso[", output);
        Assert.Contains("could not be written", Assert.Single(error.Split('\n'), l => l.Contains("AGENT_TEMPDIRECTORY", StringComparison.Ordinal)));
        Assert.DoesNotContain("Could not write", error);
        Assert.DoesNotContain("in this build's `", File.ReadAllText(Path.Combine(_dir, "merged", "CiSummary.md")));
        Assert.True(File.Exists(Path.Combine(_dir, "merged", "Combined.html")));
    }

    /// <summary>What the CI cannot be handed is no file of the merge's, and not its exit code: on GitHub the summary and the outputs are files of the runner's.</summary>
    [Fact]
    public void A_merge_that_cannot_reach_githubs_files_says_so_and_succeeds()
    {
        string? GitHub(string name) => name switch { "GITHUB_ACTIONS" => "true", "GITHUB_STEP_SUMMARY" or "GITHUB_OUTPUT" => AgentTemp, _ => null };

        foreach (var options in new string[][] { ["--publish-artifacts"], ["--ci-summary", "--publish-artifacts"] })
        {
            var (exit, _, error) = Merge(GitHub, options);

            Assert.True(exit == 0, error);
            Assert.Contains("Could not hand over the job summary: ", error);
            Assert.Contains("Could not hand over the reports: ", error);
            Assert.DoesNotContain("Could not write", error);
        }
        Assert.True(File.Exists(Path.Combine(_dir, "merged", "CiSummary.md")));
    }

    /// <summary>The agent throws over an upload where <c>SYSTEM_HOSTTYPE</c> is not <c>build</c>; a section it takes.</summary>
    [Theory]
    [InlineData("release")]
    [InlineData("deployment")]
    public void In_a_classic_release_the_section_is_posted_and_nothing_is_uploaded(string hostType)
    {
        var command = Assert.Single(AgentCommand.In(Run(failing: true, o => { o.WriteCiSummary = true; o.PublishCiArtifacts = true; }, Agent(("SYSTEM_HOSTTYPE", hostType)))));

        Assert.True(command.IsSection);
        Assert.Contains("release", Assert.Single(NotApplied()));
        Assert.DoesNotContain("in this build's `", File.ReadAllText(command.Data));

        var (exit, output, error) = Merge(Agent(("SYSTEM_HOSTTYPE", hostType)), "--ci-summary", "--publish-artifacts");
        Assert.Equal(0, exit);
        Assert.True(Assert.Single(AgentCommand.In(output)).IsSection);
        Assert.Single(error.Split('\n'), l => l.Contains("release", StringComparison.Ordinal));
    }

    /// <summary>
    /// The agent sets <c>SYSTEM_HOSTTYPE</c> for every step. Without it this process was given a part of the agent's
    /// variables, as by a <c>docker run</c> that passes the folder: nothing says that this is a build, where a release fails
    /// the step, nor which job of it, where every leg of a matrix would upload under one name.
    /// </summary>
    [Fact]
    public void A_run_that_was_not_told_which_job_it_is_in_uploads_nothing()
    {
        var env = Agent(("SYSTEM_HOSTTYPE", null), ("SYSTEM_STAGENAME", null), ("SYSTEM_PHASENAME", null), ("SYSTEM_JOBNAME", null), ("AGENT_JOBNAME", null));

        var command = Assert.Single(AgentCommand.In(Run(failing: true, o => { o.WriteCiSummary = true; o.PublishCiArtifacts = true; }, env)));

        Assert.True(command.IsSection);
        var said = Assert.Single(NotApplied());
        Assert.All(new[] { "SYSTEM_HOSTTYPE", "SYSTEM_STAGENAME", "SYSTEM_PHASENAME", "SYSTEM_JOBNAME" }, name => Assert.Contains(name, said));
        Assert.DoesNotContain("in this build's `", File.ReadAllText(command.Data));

        var (exit, output, error) = Merge(env, "--ci-summary", "--publish-artifacts");
        Assert.Equal(0, exit);
        Assert.True(Assert.Single(AgentCommand.In(output)).IsSection);
        Assert.Single(error.Split('\n'), l => l.Contains("SYSTEM_HOSTTYPE", StringComparison.Ordinal));
    }

    /// <summary>Settling this comes before <c>Run.json</c>, which is what says that a run finished.</summary>
    [Fact]
    public void Whatever_goes_wrong_in_settling_it_costs_what_was_to_be_handed_over_and_not_the_run()
    {
        var agent = Agent();

        var console = Run(failing: true, o => o.PublishCiArtifacts = true, name => name == "SYSTEM_STAGEATTEMPT" ? throw new InvalidOperationException("no such variable") : agent(name));

        Assert.DoesNotContain("##vso[", console);
        Assert.Contains("no such variable", Assert.Single(Diagnostics(), d => d.Kind == nameof(DiagnosticKind.OutputFailure)).Message);
        Assert.NotNull(RunManifest.TryRead(Reports));
    }

    [Theory]
    [InlineData("build")]
    [InlineData("Build")]
    public void A_build_uploads(string hostType)
    {
        var commands = AgentCommand.In(Run(failing: false, o => o.PublishCiArtifacts = true, Agent(("SYSTEM_HOSTTYPE", hostType))));

        Assert.Contains(commands, c => c.IsUpload);
    }

    // ─── One upload, one folder (F3, F4) ───────────────────────

    /// <summary>
    /// One command, naming one folder that holds what the run lists: its outputs at the top, the kept runs under
    /// <c>runs/</c> and the attachments under <c>attachments/</c>, so the artifact opens as the folder does. It was a
    /// command a file, with a folder of the container for each, which links one artifact to several places.
    /// </summary>
    [Fact]
    public void One_upload_names_a_folder_that_holds_what_the_run_lists()
    {
        Directory.CreateDirectory(Path.Combine(Reports, "baseline"));
        File.WriteAllText(Path.Combine(Reports, "baseline", "TestRunReport.json"), "{}");
        File.WriteAllText(Path.Combine(Reports, "Helper.cs"), "// somebody else's");
        var shot = Path.Combine(_dir, "shot.png");
        File.WriteAllText(shot, "png");

        // The step ran twice in one build, as a retry does: the first attempt is kept under runs/.
        void Everything(ReportConfigurationOptions options) => (options.PublishCiArtifacts, options.GenerateTestRunReport) = (true, true);
        Run(failing: true, Everything);
        RunRotation.ForgetForTests(Reports);
        var console = Run(failing: true, Everything, attachments: [new FileAttachment("shot.png", shot)]);

        var upload = Assert.Single(AgentCommand.In(console), c => c.IsUpload);
        Assert.Equal(upload.ArtifactName, upload.ContainerFolder);
        var kept = Path.GetFileName(Assert.Single(Directory.GetDirectories(Path.Combine(Reports, "runs"))));
        var staged = Relative(upload.Data);
        Assert.Equal(Relative(Reports).Where(f => f != "Helper.cs" && !f.StartsWith("baseline/", StringComparison.Ordinal)).Order(StringComparer.Ordinal), staged);
        Assert.Contains("TestRunReport.html", staged);
        Assert.Contains("Run.json", staged);
        Assert.Contains("query.cs", staged);
        Assert.Contains("attachments/shot.png", staged);
        Assert.Contains($"runs/{kept}/Failures.md", staged);
        Assert.Equal(File.ReadAllBytes(Path.Combine(Reports, "Failures.md")), File.ReadAllBytes(Path.Combine(upload.Data, "Failures.md")));
    }

    [Fact]
    public void A_file_that_cannot_be_read_costs_itself_and_not_the_upload()
    {
        Directory.CreateDirectory(Reports);
        var held = Path.Combine(Reports, "notes.md");
        using var stream = new FileStream(held, FileMode.Create, FileAccess.ReadWrite, FileShare.None);

        var console = Run(failing: false, o => o.PublishCiArtifacts = true);

        var upload = Assert.Single(AgentCommand.In(console), c => c.IsUpload);
        Assert.Contains("Failures.md", Relative(upload.Data));
        Assert.DoesNotContain("notes.md", Relative(upload.Data));
        Assert.Contains(console.Split('\n'), l => l.Contains("WARNING", StringComparison.Ordinal) && l.Contains("notes.md", StringComparison.Ordinal));
        Assert.True(File.Exists(Path.Combine(Reports, "Run.json")));
    }

    // ─── The artifact's name (F5, F6, F10) ─────────────────────

    /// <summary>
    /// An artifact belongs to the build, and a name used twice in one is two uploads to one place: another project's,
    /// another framework's, another job's or stage's, an earlier attempt's, or the pipeline's own publish step, which the
    /// wiki gave the default name to. So a run's artifact is named for all of them, each left out where it says nothing.
    /// </summary>
    [Theory]
    [InlineData("", "TestReports-Kronikol.Tests-net10.0")]
    [InlineData("SYSTEM_PHASENAME=Linux", "TestReports-Kronikol.Tests-net10.0-Linux")]
    [InlineData("SYSTEM_PHASENAME=Test,SYSTEM_JOBNAME=windows_net10", "TestReports-Kronikol.Tests-net10.0-Test-windows_net10")]
    // A leg of a job with no name, beside which there can be a job named linux.
    [InlineData("SYSTEM_JOBNAME=linux", "TestReports-Kronikol.Tests-net10.0-Job-linux")]
    // The second slice of a job with `parallel: 3`, whose slices the server names Job1, Job2 and Job3.
    [InlineData("SYSTEM_PHASENAME=Test,SYSTEM_JOBNAME=Job2", "TestReports-Kronikol.Tests-net10.0-Test-Job2")]
    [InlineData("SYSTEM_STAGENAME=Staging,SYSTEM_PHASENAME=Smoke", "TestReports-Kronikol.Tests-net10.0-Staging-Smoke")]
    [InlineData("SYSTEM_STAGENAME=Staging", "TestReports-Kronikol.Tests-net10.0-Staging")]
    [InlineData("SYSTEM_JOBATTEMPT=2", "TestReports-Kronikol.Tests-net10.0-attempt2")]
    [InlineData("SYSTEM_STAGEATTEMPT=3,SYSTEM_JOBATTEMPT=2", "TestReports-Kronikol.Tests-net10.0-attempt3")]
    [InlineData("SYSTEM_PHASENAME=Linux,SYSTEM_STAGEATTEMPT=2", "TestReports-Kronikol.Tests-net10.0-Linux-attempt2")]
    [InlineData("SYSTEM_JOBATTEMPT=nonsense,SYSTEM_STAGEATTEMPT=-1", "TestReports-Kronikol.Tests-net10.0")]
    // An older server sends no phase or stage, and the job's display name is all there is.
    [InlineData("SYSTEM_STAGENAME=,SYSTEM_PHASENAME=,SYSTEM_JOBNAME=,AGENT_JOBNAME=Linux tests: all", "TestReports-Kronikol.Tests-net10.0-Linux-tests_-all")]
    [InlineData("SYSTEM_STAGENAME=,SYSTEM_PHASENAME=,SYSTEM_JOBNAME=,AGENT_JOBNAME=Job", "TestReports-Kronikol.Tests-net10.0")]
    public void A_runs_artifact_is_named_for_its_project_framework_job_and_attempt(string variables, string expected)
    {
        var overrides = variables.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(v => v.Split('=', 2)).Select(v => (v[0], (string?)v[1])).ToArray();

        var upload = Assert.Single(AgentCommand.In(Run(failing: false, o => o.PublishCiArtifacts = true, Agent(overrides))), c => c.IsUpload);

        Assert.Equal(expected, upload.ArtifactName);
        Assert.Equal(expected, upload.ContainerFolder);
    }

    [Fact]
    public void A_project_run_again_in_the_same_job_gets_an_artifact_of_its_own()
    {
        string Name()
        {
            RunRotation.ForgetForTests(Reports);
            return Assert.Single(AgentCommand.In(Run(failing: false, o => o.PublishCiArtifacts = true)), c => c.IsUpload).ArtifactName;
        }

        Assert.Equal(["TestReports-Kronikol.Tests-net10.0", "TestReports-Kronikol.Tests-net10.0-2", "TestReports-Kronikol.Tests-net10.0-3"], new[] { Name(), Name(), Name() });
    }

    /// <summary>Two runs of a project side by side in one step: their sections hang on one record of the build, where one name is one section.</summary>
    [Fact]
    public void A_project_run_again_in_the_same_job_gets_a_section_of_its_own()
    {
        string Name()
        {
            RunRotation.ForgetForTests(Reports);
            return Assert.Single(AgentCommand.In(Run(failing: true))).Name;
        }

        Assert.Equal(["Kronikol - Kronikol.Tests net10.0", "Kronikol - Kronikol.Tests net10.0 (2)", "Kronikol - Kronikol.Tests net10.0 (3)"], new[] { Name(), Name(), Name() });
    }

    /// <summary>
    /// The agent empties its temp folder after a job, but not of files a container's root user left there. What another
    /// build, or another job of this one, took is not taken in this.
    /// </summary>
    [Theory]
    [InlineData("BUILD_BUILDID")]
    [InlineData("SYSTEM_JOBID")]
    public void A_name_another_job_took_in_that_folder_is_free(string variable)
    {
        foreach (var value in new[] { "7001", "7002" })
        {
            RunRotation.ForgetForTests(Reports);
            var commands = AgentCommand.In(Run(failing: true, o => o.PublishCiArtifacts = true, Agent((variable, value))));
            Assert.Equal("Kronikol - Kronikol.Tests net10.0", Assert.Single(commands, c => c.IsSection).Name);
            Assert.Equal("TestReports-Kronikol.Tests-net10.0", Assert.Single(commands, c => c.IsUpload).ArtifactName);
        }
    }

    // ─── Letters the console has not got ──────────────────────────

    /// <summary>
    /// A command is printed in the console's code page, and a letter it lacks is a <c>_</c> there. Two projects came out
    /// under one name, and the text named an artifact there was none of.
    /// </summary>
    [Fact]
    public void Projects_whose_letters_the_console_lacks_stay_apart_and_the_text_names_what_was_printed()
    {
        (AzureDevOpsHandoff Handoff, AgentCommand Upload) Uploaded(string project, Encoding console, Func<string, string?> env)
        {
            var handoff = AzureDevOpsHandoff.ForRun(env, [project, "net10.0"], section: false, upload: "TestReports", console);
            var printed = "";
            handoff.Upload([(Path.Combine(AppContext.BaseDirectory, "Kronikol.Tests.dll"), "")], c => printed = RunEndStdout.OnALineOfItsOwn(c, console), _ => { });
            return (handoff, Assert.Single(AgentCommand.In(printed)));
        }

        var orders = Uploaded("Заказы.Tests", Encoding.ASCII, Agent(("SYSTEM_JOBID", "1")));
        var payments = Uploaded("Оплаты.Tests", Encoding.ASCII, Agent(("SYSTEM_JOBID", "2")));
        Assert.StartsWith("TestReports-______.Tests-net10.0-", orders.Upload.ArtifactName);
        Assert.NotEqual(orders.Upload.ArtifactName, payments.Upload.ArtifactName);
        Assert.All(new[] { orders, payments }, u => Assert.Equal(u.Handoff.ArtifactName, u.Upload.ArtifactName));
        // The same from one build to the next, so a script can ask for it.
        Assert.Equal(orders.Upload.ArtifactName, Uploaded("Заказы.Tests", Encoding.ASCII, Agent(("SYSTEM_JOBID", "3"))).Upload.ArtifactName);
        // Where the console has them, they stay.
        Assert.Equal("TestReports-Заказы.Tests-net10.0", Uploaded("Заказы.Tests", new UTF8Encoding(false), Agent(("SYSTEM_JOBID", "4"))).Upload.ArtifactName);

        // A merge's name too, which is otherwise as given.
        Assert.StartsWith("______-", AzureDevOpsHandoff.ForOne(Agent(), ["merged report"], section: false, upload: "Отчёты", Encoding.ASCII).ArtifactName);
        Assert.Equal("Отчёты", AzureDevOpsHandoff.ForOne(Agent(), ["merged report"], section: false, upload: "Отчёты", new UTF8Encoding(false)).ArtifactName);
    }

    /// <summary>A path printed with other letters names no file, over which the agent fails the step.</summary>
    [Fact]
    public void An_agent_folder_the_console_cannot_name_is_handed_nothing()
    {
        var temp = Path.Combine(_dir, "агент", "_temp");
        Directory.CreateDirectory(temp);
        var commands = new List<string>();

        var handoff = AzureDevOpsHandoff.ForRun(Agent(("AGENT_TEMPDIRECTORY", temp)), ["Shop.Tests"], section: true, upload: "TestReports", Encoding.ASCII);
        handoff.Post("# x", commands.Add);
        handoff.Upload([(Path.Combine(AppContext.BaseDirectory, "Kronikol.Tests.dll"), "")], commands.Add, _ => { });

        Assert.Empty(commands);
        Assert.Null(handoff.ArtifactName);
        Assert.Contains(temp, handoff.NotApplied);
        Assert.Null(AzureDevOpsHandoff.ForRun(Agent(("AGENT_TEMPDIRECTORY", temp)), ["Shop.Tests"], section: true, upload: "TestReports", new UTF8Encoding(false)).NotApplied);
    }

    [Fact]
    public void A_merges_artifact_is_named_as_given()
    {
        var (_, output, error) = Merge(Agent(("SYSTEM_PHASENAME", "Merge"), ("SYSTEM_JOBATTEMPT", "2")), "--publish-artifacts");

        var upload = Assert.Single(AgentCommand.In(output), c => c.IsUpload);
        Assert.True(upload.ArtifactName == "TestReports", error);
        Assert.Equal("TestReports", upload.ContainerFolder);
        Assert.Contains("Combined.html", Relative(upload.Data));
        Assert.Contains("query.cs", Relative(upload.Data));
        // The merge's stdout is the step's, so the upload is heard, and the section names the artifact it made.
        var section = File.ReadAllText(Assert.Single(AgentCommand.In(output), c => c.IsSection).Data);
        Assert.Contains("in this build's `TestReports` artifact", section);
        Assert.Contains("kronikol query failures \"$(find TestReports -name Combined.json", section);
    }

    /// <summary>
    /// What the agent reads back is what was meant, whatever a name holds: a <c>]</c> ended the command early and failed
    /// the step, a <c>;</c> cut the name short, and a <c>%3B</c> read as a <c>;</c>.
    /// </summary>
    [Theory]
    [InlineData("Shop];artifactname=Other")]
    [InlineData("a;b")]
    [InlineData("50% done")]
    [InlineData("a%3Bb%5Dc%AZP25d")]
    [InlineData("two\rlines")]
    [InlineData("two\nlines")]
    public void A_name_reaches_the_agent_whole(string name)
    {
        var upload = Assert.Single(AgentCommand.In(Run(failing: false, o => { o.PublishCiArtifacts = true; o.CiArtifactName = name; })), c => c.IsUpload);

        Assert.StartsWith(name + "-", upload.ArtifactName);
        Assert.Equal(upload.ArtifactName, upload.ContainerFolder);
        InTheAgentsTempFolder(upload);
    }

    /// <summary>Paths too: an agent installed under a folder with such a name has every path go through it.</summary>
    [Fact]
    public void A_path_reaches_the_agent_whole()
    {
        var temp = Path.Combine(_dir, "agent [1]; 100%3B", "_temp");
        Directory.CreateDirectory(temp);

        var commands = AgentCommand.In(Run(failing: true, o => { o.WriteCiSummary = true; o.PublishCiArtifacts = true; }, Agent(("AGENT_TEMPDIRECTORY", temp))));

        Assert.Equal(2, commands.Count);
        Assert.All(commands, c => Assert.StartsWith(temp, c.Data));
        Assert.All(commands, c => Assert.True(File.Exists(c.Data) || Directory.Exists(c.Data), c.Data));
    }

    // ─── The section's name (F7) ───────────────────────────────

    [Theory]
    [InlineData("", "Kronikol - Kronikol.Tests net10.0")]
    [InlineData("SYSTEM_STAGENAME=Staging,SYSTEM_PHASENAME=Smoke,SYSTEM_JOBNAME=linux,SYSTEM_STAGEATTEMPT=2", "Kronikol - Kronikol.Tests net10.0 - Staging Smoke linux - attempt 2")]
    [InlineData("SYSTEM_STAGENAME=,SYSTEM_PHASENAME=,SYSTEM_JOBNAME=,AGENT_JOBNAME=a:b/c]d;e%f", "Kronikol - Kronikol.Tests net10.0 - a_b_c_d_e_f")]
    public void A_runs_section_is_titled_for_people(string variables, string expected)
    {
        var overrides = variables.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(v => v.Split('=', 2)).Select(v => (v[0], (string?)v[1])).ToArray();

        var section = Assert.Single(AgentCommand.In(Run(failing: true, env: Agent(overrides))), c => c.IsSection);

        Assert.Equal("addattachment", section.Event);
        Assert.Equal(expected, section.Name);
        Assert.Equal(-1, section.Name.IndexOfAny(AgentCommand.InvalidInAName));
    }

    [Fact]
    public void A_merges_section_says_it_is_one()
    {
        var (_, output, error) = Merge(Agent(), "--ci-summary");

        var section = Assert.Single(AgentCommand.In(output), c => c.IsSection);
        Assert.True(section.Event == "addattachment", error);
        Assert.Equal("Kronikol - merged report", section.Name);
    }

    // ─── The section beside the report (T8) ────────────────────

    /// <summary>
    /// Where the agent never hears the command, a step of the pipeline's own posts <c>CiSummary.md</c>, and with default
    /// options there was no such file: a failing run's section went to a temporary one. GitHub reads its job summary from a
    /// file, so nothing is missing there and no file is added.
    /// </summary>
    [Fact]
    public void A_failing_run_leaves_its_section_beside_the_report()
    {
        Run(failing: true);

        Assert.StartsWith("## Debug this run", File.ReadAllText(Path.Combine(Reports, "CiSummary.md")));
        Assert.Contains("CiSummary.md", RunManifest.TryRead(Reports)!.Files);
    }

    [Fact]
    public void The_uploaded_folder_holds_the_section_too()
    {
        var upload = Assert.Single(AgentCommand.In(Run(failing: true, o => o.PublishCiArtifacts = true)), c => c.IsUpload);

        Assert.Contains("CiSummary.md", Relative(upload.Data));
    }

    /// <summary>
    /// A self-hosted agent keeps its workspace, and on CI another build's run is overwritten, not kept: the green run after
    /// a red one would be published with the red one's "Debug this run" beside it.
    /// </summary>
    [Fact]
    public void A_green_run_leaves_no_section_of_the_failing_run_before_it()
    {
        Run(failing: true);
        Assert.True(File.Exists(Path.Combine(Reports, "CiSummary.md")));
        RunRotation.ForgetForTests(Reports);

        var upload = Assert.Single(AgentCommand.In(Run(failing: false, o => o.PublishCiArtifacts = true, Agent(("BUILD_BUILDID", "5001")))), c => c.IsUpload);

        Assert.False(File.Exists(Path.Combine(Reports, "CiSummary.md")));
        Assert.DoesNotContain("CiSummary.md", Relative(upload.Data));
    }

    /// <summary>Not one that no run wrote: a merge's summary, say, written into the folder a run then reports to.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_summary_no_run_lists_as_its_own_stays(bool afterARun)
    {
        if (afterARun)
            Run(failing: false);
        RunRotation.ForgetForTests(Reports);
        Directory.CreateDirectory(Reports);
        File.WriteAllText(Path.Combine(Reports, "CiSummary.md"), "# Merged");

        Run(failing: false, env: Agent(("BUILD_BUILDID", "5001")));

        Assert.Equal("# Merged", File.ReadAllText(Path.Combine(Reports, "CiSummary.md")));
        Assert.DoesNotContain("CiSummary.md", RunManifest.TryRead(Reports)!.Files);
    }

    /// <summary>
    /// A run killed before its <c>Run.json</c> says nothing of what it wrote, so what is moved aside with it is what this run
    /// may write itself: the section is among it whether or not this run turns out to need one.
    /// </summary>
    [Fact]
    public void A_killed_runs_section_is_kept_with_it()
    {
        Run(failing: true, o => o.KeepRuns = 1);
        File.Delete(Path.Combine(Reports, "Run.json"));
        RunRotation.ForgetForTests(Reports);

        Run(failing: false, o => o.KeepRuns = 1, Agent(("BUILD_BUILDID", "5001")));

        var kept = Assert.Single(Directory.GetDirectories(Path.Combine(Reports, "runs")));
        Assert.StartsWith("## Debug this run", File.ReadAllText(Path.Combine(kept, "CiSummary.md")));
        Assert.False(File.Exists(Path.Combine(Reports, "CiSummary.md")));
    }

    [Theory]
    [InlineData("GITHUB_ACTIONS")]
    [InlineData("NEITHER")]
    public void Elsewhere_a_failing_run_leaves_no_such_file(string variable)
    {
        Run(failing: true, env: name => name == variable ? "true" : name == "KRONIKOL_HISTORY" ? "off" : null);

        Assert.False(File.Exists(Path.Combine(Reports, "CiSummary.md")));
    }

    // ─── Text is never a command (T11) ────────────────────────

    /// <summary>A folder's name comes back in the message of a write that failed, and the agent reads <c>##vso[</c> anywhere in a line.</summary>
    [Fact]
    public void A_warning_that_quotes_a_command_is_text()
    {
        var reports = Path.Combine(_dir, "##vso[task.setvariable variable=stolen]yes", "Reports");
        Directory.CreateDirectory(Path.Combine(reports, "CiSummary.md"));

        var console = Run(failing: false, o => { o.WriteCiSummary = true; o.ReportsFolderPath = reports; });

        Assert.Contains(console.Split('\n'), l => l.Contains("could not write CiSummary.md", StringComparison.Ordinal));
        Assert.DoesNotContain(AgentCommand.In(console), c => c.Event == "setvariable");
    }

    // ─── Helpers ───────────────────────────────────────────

    /// <summary>The variables an Azure DevOps job sets, as two public dumps of an unnamed YAML job have them.</summary>
    private Func<string, string?> Agent(params (string Name, string? Value)[] overrides)
    {
        var variables = new Dictionary<string, string?>
        {
            ["TF_BUILD"] = "True", ["BUILD_BUILDID"] = "5000", ["BUILD_BUILDNUMBER"] = "20260101.1", ["BUILD_SOURCESDIRECTORY"] = Path.Combine(_dir, "s"),
            ["SYSTEM_TEAMPROJECT"] = "Shop", ["SYSTEM_TEAMFOUNDATIONSERVERURI"] = "https://dev.azure.com/acme/", ["SYSTEM_HOSTTYPE"] = "build",
            ["SYSTEM_STAGENAME"] = "__default", ["SYSTEM_PHASENAME"] = "Job", ["SYSTEM_JOBNAME"] = "__default", ["AGENT_JOBNAME"] = "Job",
            ["SYSTEM_STAGEATTEMPT"] = "1", ["SYSTEM_PHASEATTEMPT"] = "1", ["SYSTEM_JOBATTEMPT"] = "1", ["AGENT_TEMPDIRECTORY"] = AgentTemp,
            ["KRONIKOL_HISTORY"] = "off"
        };
        foreach (var (name, value) in overrides)
            variables[name] = value;
        return name => variables.GetValueOrDefault(name);
    }

    /// <summary>One run of one scenario, and what it printed on this thread.</summary>
    private string Run(bool failing, Action<ReportConfigurationOptions>? configure = null, Func<string, string?>? env = null, FileAttachment[]? attachments = null)
    {
        var options = new ReportConfigurationOptions
        {
            ReportsFolderPath = Reports,
            InternalFlowTracking = false,
            GenerateComponentDiagram = false,
            GenerateSpecificationsReport = false,
            GenerateSpecificationsData = false,
            // Rendering the page is most of a run's time, and few of these facts look at it.
            GenerateTestRunReport = false,
        };
        configure?.Invoke(options);
        var scenario = new Scenario
        {
            Id = "ado-" + Guid.NewGuid().ToString("N"), DisplayName = "Pay", Result = failing ? ExecutionResult.Failed : ExecutionResult.Passed,
            ErrorMessage = failing ? "Assert.Equal() Failure" : null, Attachments = attachments
        };

        using var console = new ThreadScopedConsole();
        DefaultDiagramsFetcher.Reset();
        ReportGenerator.CreateStandardReportsWithDiagramsInEnvironment([new Feature { DisplayName = "Checkout", Scenarios = [scenario] }],
            Start, Start.AddMinutes(1), options, RunEnvironment.Unrecorded, env ?? Agent());
        return console.Text;
    }

    private (int Exit, string Output, string Error) Merge(Func<string, string?> env, params string[] extra)
    {
        var input = Path.Combine(_dir, "shards");
        Directory.CreateDirectory(input);
        File.WriteAllText(Path.Combine(input, "runner1.json"), """
            {
              "mergeableFormatVersion": 1, "kronikolVersion": "5.0.0", "startTime": "2026-01-01T10:00:00Z", "endTime": "2026-01-01T10:01:00Z",
              "features": [ { "name": "Checkout", "scenarios": [
                { "id": "0-1", "name": "Pay", "result": "Failed", "durationSeconds": 1.0, "errorMessage": "boom", "diagrams": ["@startuml\nTests->Pricing\n@enduml"] } ] } ]
            }
            """);
        var output = new StringWriter();
        var error = new StringWriter();
        var exit = MergeCommand.Run([input, "-o", Path.Combine(_dir, "merged", "Combined.html"), .. extra], output, error, env);
        return (exit, output.ToString(), error.ToString());
    }

    /// <summary>What the run's data file says went wrong with it.</summary>
    private IReadOnlyList<(string Kind, string Message)> Diagnostics()
    {
        using var document = JsonDocument.Parse(ReportFile.ReadAny(Path.Combine(Reports, "TestRunReport.json")));
        return ReportFile.Items(document.RootElement, "diagnostics").Select(d => (d.GetProperty("kind").GetString()!, d.GetProperty("message").GetString()!)).ToArray();
    }

    /// <summary>Why something was not handed over. Not that this suite, a run under VSTest with no logger, may not be heard (<see cref="RunEndLoggerFolderTests"/>).</summary>
    private string[] NotApplied() =>
        Diagnostics().Where(d => d.Kind == nameof(DiagnosticKind.OptionNotApplied) && !d.Message.Contains("--logger:kronikol", StringComparison.Ordinal)).Select(d => d.Message).ToArray();

    private void InTheAgentsTempFolder(AgentCommand command)
    {
        Assert.StartsWith(AgentTemp + Path.DirectorySeparatorChar, command.Data);
        Assert.True(File.Exists(command.Data) || Directory.Exists(command.Data), $"{command.Data} is not there");
    }

    private static string[] Relative(string folder) =>
        Directory.Exists(folder)
            ? Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(folder, f).Replace('\\', '/')).Order(StringComparer.Ordinal).ToArray()
            : [];
}
