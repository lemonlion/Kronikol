using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Kronikol.Reports;

/// <summary>
/// What a run or a merge hands the Azure Pipelines agent: a section for the build's page and an artifact, each a file or a
/// folder the agent can see and a logging command that names it (plans/CI_DELIVERY_PLAN.md 5.4).
///
/// <para><b>A command the agent cannot carry out fails the step</b>, whatever the tests did: a file it cannot see, a name its
/// parser cuts short, an upload in a classic release. So what is handed over is copied into the agent's own temp folder,
/// which a container job shares with it and which it empties after the job; and where that folder is not here or cannot be
/// written, nothing is printed and the run says why (<see cref="NotApplied"/>).</para>
///
/// <para><b>One upload, of one folder.</b> The agent uploads a folder with everything in it. A command for each file, with a
/// folder of the container for each subfolder, linked one artifact to several places.</para>
///
/// <para>Decided once, before the run's report is rendered, since the report's diagnostics say why nothing was handed over
/// and the text says which artifact holds the reports.</para>
/// </summary>
internal sealed class AzureDevOpsHandoff
{
    /// <summary>The agent's temp folder: "a temporary folder that is cleaned after each pipeline job". In a container job it is the container's path to it, which the agent translates back.</summary>
    internal const string TempFolderVariable = "AGENT_TEMPDIRECTORY";

    /// <summary><c>build</c>, or in a classic release pipeline <c>release</c>, <c>deployment</c> or <c>gates</c>. The agent sets it for every step.</summary>
    internal const string HostTypeVariable = "SYSTEM_HOSTTYPE";

    /// <summary>
    /// How long a name made here may be. No limit is documented for an artifact's; a path in the container has one, and a
    /// test project, a stage and a matrix leg together can come near to any.
    /// </summary>
    private const int MaxNameLength = 120;

    private readonly string? _folder;
    private readonly string _sectionName;

    /// <param name="folder">A folder of this handoff's own in the agent's, or null where nothing is handed over.</param>
    /// <param name="sectionName">The title of the section, where there is one.</param>
    /// <param name="artifactName">See <see cref="ArtifactName"/>.</param>
    /// <param name="notApplied">See <see cref="NotApplied"/>.</param>
    private AzureDevOpsHandoff(string? folder, string sectionName, string? artifactName, string? notApplied) =>
        (_folder, _sectionName, ArtifactName, NotApplied) = (folder, sectionName, artifactName, notApplied);

    /// <summary>The artifact the reports go up as, or null when nothing will be uploaded.</summary>
    internal string? ArtifactName { get; }

    /// <summary>Whether anything is.</summary>
    internal bool HandsOver => _folder is not null;

    /// <summary>Why something that was asked for is not handed over and what to do about it, in one line; null when it is, or nothing was asked for.</summary>
    internal string? NotApplied { get; }

    /// <summary>What is handed over by a run of the tests in this process.</summary>
    /// <param name="getEnv">The agent's variables.</param>
    /// <param name="title">Whose reports these are, for people: the project and its framework, or what an ingest was given.</param>
    /// <param name="section">Whether there is a section to post.</param>
    /// <param name="upload">The name asked for the artifact, or null for no upload.</param>
    /// <param name="console">What the commands will be printed in; null is this process's console's.</param>
    internal static AzureDevOpsHandoff ForRun(Func<string, string?> getEnv, IReadOnlyList<string> title, bool section, string? upload, Encoding? console = null) =>
        Prepare(getEnv, title, section, upload, artifactOfItsOwn: true, console ?? Console.OutputEncoding);

    /// <summary>What a merge hands over, or a caller of <see cref="CiArtifactPublisher"/>: the artifact is named as asked.</summary>
    internal static AzureDevOpsHandoff ForOne(Func<string, string?> getEnv, IReadOnlyList<string> title, bool section, string? upload, Encoding? console = null) =>
        Prepare(getEnv, title, section, upload, artifactOfItsOwn: false, console ?? Console.OutputEncoding);

    /// <summary>The project this process tests and its framework, or <paramref name="suite"/>, or <c>tests</c>.</summary>
    internal static IReadOnlyList<string> TitleOfThisRun(string? suite) =>
        RunEndProcess.Current is { Project: { } project } process
            ? process.Framework is { } framework ? [project, framework] : [project]
            : [string.IsNullOrWhiteSpace(suite) ? "tests" : suite.Trim()];

    private static AzureDevOpsHandoff Prepare(Func<string, string?> getEnv, IReadOnlyList<string> title, bool section, string? upload, bool artifactOfItsOwn, Encoding console)
    {
        static AzureDevOpsHandoff Nothing(string? why) => new(null, "", null, why);

        if (!section && upload is null)
            return Nothing(null);
        // The agent fails the step over an upload with no name.
        if (upload is not null && string.IsNullOrWhiteSpace(upload))
            upload = "TestReports";

        var lost = "Azure DevOps was handed nothing, so "
            + (!section ? "the reports were not uploaded" : upload is null ? "the summary was not posted" : "the summary was not posted and the reports were not uploaded") + ": ";
        var agentTemp = getEnv(TempFolderVariable);
        if (string.IsNullOrWhiteSpace(agentTemp) || !Directory.Exists(agentTemp))
        {
            return Nothing(lost + $"{TempFolderVariable} {(string.IsNullOrWhiteSpace(agentTemp) ? "is not set" : $"names {agentTemp}, which is no folder here")}. "
                + "Files go to the agent through its own temp folder, as it fails the step over one it cannot see. In a container the pipeline starts itself, mount that folder at the same path "
                + $"and pass in the variable and the agent's SYSTEM_ ones, {HostTypeVariable} among them, which say what build and job this is; a container job has all of it.");
        }
        if (RunEndStdout.Encodable(agentTemp, console) != agentTemp)
        {
            return Nothing(lost + $"this console prints in {console.WebName}, which lacks a letter of the agent's temp folder, {agentTemp}, and the agent fails the step over a path that names no file. "
                + "Print in UTF-8, or keep the agent in a folder named in plain letters.");
        }

        string? refused = null;
        if (upload is not null && UploadRefused(getEnv(HostTypeVariable)) is { } reason)
        {
            if (!section)
                return Nothing(reason);
            (upload, refused) = (null, reason);
        }

        var job = Job(getEnv);
        var attempt = Attempt(getEnv);
        // The names one job of one build has taken. The agent empties the folder after each, but not of what a container's root
        // user left there.
        var taken = $"{getEnv("BUILD_BUILDID")}|{getEnv("SYSTEM_JOBID")}";
        try
        {
            // Made before anything is said about what is in it, so a folder that cannot be written is found out here.
            var folder = NewFolder(agentTemp);
            var sectionName = section
                ? Claim(agentTemp, taken + "|section", RunEndStdout.Encodable(SectionName(title, job, attempt), console), (name, number) => $"{name} ({number})")
                : "";
            var artifactName = upload is null ? null
                : artifactOfItsOwn ? Claim(agentTemp, taken + "|artifact", Printed(ArtifactNameOf(upload, title, job, attempt), console), (name, number) => $"{name}-{number}")
                : Printed(upload, console);
            return new AzureDevOpsHandoff(folder, sectionName, artifactName, refused);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return Nothing(lost + $"the agent's temp folder ({TempFolderVariable}) could not be written: {exception.GetType().Name}: {exception.Message}");
        }
    }

    /// <summary>Why the agent would fail the step over an upload, or null where it takes one.</summary>
    private static string? UploadRefused(string? hostType)
    {
        if (string.IsNullOrWhiteSpace(hostType))
        {
            return $"The reports were not uploaded: {HostTypeVariable} is not set, so nothing here says that this is a build, where Azure DevOps takes an artifact, nor which of its jobs, which the artifact is named for. "
                + $"Pass the agent's variables into this container: {HostTypeVariable}, SYSTEM_STAGENAME, SYSTEM_PHASENAME, SYSTEM_JOBNAME, SYSTEM_JOBID, SYSTEM_STAGEATTEMPT, SYSTEM_PHASEATTEMPT and SYSTEM_JOBATTEMPT.";
        }
        return hostType.Trim().Equals("build", StringComparison.OrdinalIgnoreCase)
            ? null
            : $"The reports were not uploaded: Azure DevOps takes no artifact in a classic release pipeline ({HostTypeVariable} is {hostType}) and fails the step over one.";
    }

    // ─── Handing over ──────────────────────────────────────────

    /// <summary>Posts <paramref name="markdown"/> as a section of the build's page. Nothing where the agent's folder is not here. Throws what the file system throws.</summary>
    internal void Post(string markdown, Action<string> command)
    {
        if (_folder is null)
            return;

        var path = Path.Combine(_folder, ReportGenerator.CiSummaryFileName);
        File.WriteAllText(path, markdown);
        // The long form of task.uploadsummary, which titles the section with its file's name.
        command($"##vso[task.addattachment type=Distributedtask.Core.Summary;name={Escape(_sectionName)}]{Escape(path)}");
    }

    /// <summary>
    /// Uploads <paramref name="files"/>, each under the folder it has beside the report (<c>""</c> at the top), as
    /// <see cref="ArtifactName"/>. A file that cannot be copied costs itself, and <paramref name="warn"/> is told.
    /// </summary>
    internal void Upload(IEnumerable<(string Path, string Folder)> files, Action<string> command, Action<string> warn)
    {
        if (_folder is null || ArtifactName is null)
            return;

        // Beside the section's file, not around it.
        var staged = Directory.CreateDirectory(Path.Combine(_folder, "reports")).FullName;
        var any = false;
        foreach (var (path, folder) in files)
        {
            try
            {
                if (!File.Exists(path))
                    continue;
                var to = Directory.CreateDirectory(Path.Combine(staged, folder.Replace('/', Path.DirectorySeparatorChar))).FullName;
                File.Copy(path, Path.Combine(to, Path.GetFileName(path)), overwrite: true);
                any = true;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or NotSupportedException)
            {
                warn($"{path} is not in the {ArtifactName} artifact: {exception.GetType().Name}: {exception.Message}");
            }
        }

        if (any)
            command($"##vso[artifact.upload containerfolder={Escape(ArtifactName)};artifactname={Escape(ArtifactName)}]{Escape(staged)}");
    }

    /// <summary>A new folder in the agent's. Its name is plain ASCII: a character the console cannot print would make a path that names nothing.</summary>
    private static string NewFolder(string agentTemp) =>
        Directory.CreateDirectory(Path.Combine(agentTemp, "kronikol-" + Guid.NewGuid().ToString("N")[..12])).FullName;

    /// <summary>
    /// <paramref name="name"/>, or the first of its <paramref name="again"/> with 2, 3… that no run of this job has: a step may
    /// run a project twice, with another filter, and one name is one artifact, and one section of a step. A taken name is an
    /// empty file in the agent's temp folder, made by whichever process is first.
    /// </summary>
    private static string Claim(string agentTemp, string job, string name, Func<string, int, FormattableString> again)
    {
        for (var number = 1; ; number++)
        {
            var candidate = number == 1 ? name : FormattableString.Invariant(again(name, number));
            var file = Path.Combine(agentTemp, "kronikol-name-" + Hash($"{job}|{candidate.ToUpperInvariant()}"));
            try
            {
                using (new FileStream(file, FileMode.CreateNew, FileAccess.Write))
                    return candidate;
            }
            catch (IOException) when (File.Exists(file))
            {
                // Taken: the next number.
            }
        }
    }

    // ─── Names ─────────────────────────────────────────────

    /// <summary>
    /// <c>TestReports-Shop.Tests-net10.0-Staging-Smoke-attempt2</c>. An artifact belongs to the whole build, so a name says
    /// everything that tells one run of a project in it from another, and never the bare name asked for, which is the one a
    /// publish step of the pipeline's own is likely to use.
    /// </summary>
    internal static string ArtifactNameOf(string asked, IReadOnlyList<string> title, IReadOnlyList<string> job, int attempt)
    {
        string[] parts = [.. title, .. job, .. attempt > 1 ? [$"attempt{attempt.ToString(CultureInfo.InvariantCulture)}"] : Array.Empty<string>()];
        return Shortened(asked + "-" + string.Join("-", parts.Select(part => string.Join("-", Clean(part).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)))));
    }

    /// <summary><c>Kronikol - Shop.Tests net10.0 - Staging Smoke - attempt 2</c>.</summary>
    internal static string SectionName(IReadOnlyList<string> title, IReadOnlyList<string> job, int attempt)
    {
        var parts = new List<string> { "Kronikol", string.Join(" ", title) };
        if (job.Count > 0)
            parts.Add(string.Join(" ", job));
        if (attempt > 1)
            parts.Add($"attempt {attempt.ToString(CultureInfo.InvariantCulture)}");
        return Shortened(Clean(string.Join(" - ", parts)));
    }

    /// <summary>
    /// The stage, the job and the leg of its matrix, each left out where the pipeline names none: an unnamed stage and a job
    /// with no strategy are <c>__default</c>, an unnamed job is <c>Job</c>, and the slices of a <c>parallel: 3</c> are
    /// <c>Job1</c> to <c>Job3</c>. Together they are the job's identity in the build, so a leg is said with its job's name even
    /// where that is <c>Job</c>: beside its leg <c>linux</c> there can be a job named <c>linux</c>. From a server that sends no
    /// job id, the name the job is shown under, which holds its leg's.
    /// </summary>
    internal static IReadOnlyList<string> Job(Func<string, string?> getEnv)
    {
        string? Named(string variable) => getEnv(variable)?.Trim() is { Length: > 0 } name && name != "__default" ? name : null;

        var stage = Named("SYSTEM_STAGENAME");
        var leg = Named("SYSTEM_JOBNAME");
        var job = Named("SYSTEM_PHASENAME");
        if (job is null)
            (job, leg) = (Named("AGENT_JOBNAME"), null);
        if (job == "Job" && leg is null)
            job = null;
        return new[] { stage, job, leg }.OfType<string>().ToArray();
    }

    /// <summary>
    /// Which attempt this is, 1 for the first. "Rerun failed jobs" counts the stage and the job up, each from 1; a job that
    /// first runs in a stage's second attempt is in it all the same, so the higher counts.
    /// </summary>
    internal static int Attempt(Func<string, string?> getEnv) =>
        new[] { "SYSTEM_STAGEATTEMPT", "SYSTEM_PHASEATTEMPT", "SYSTEM_JOBATTEMPT" }
            .Max(name => int.TryParse(getEnv(name), NumberStyles.None, CultureInfo.InvariantCulture, out var attempt) ? Math.Max(attempt, 1) : 1);

    /// <summary>
    /// <paramref name="text"/> with a <c>_</c> for every character a name cannot hold: those a Windows file name cannot, which
    /// the agent refuses in a section's name and the service in an artifact's, and those a command gives a meaning to.
    /// </summary>
    private static string Clean(string text) =>
        string.Concat(text.Select(c => c < ' ' || "\"<>|:*?\\/%;]".Contains(c, StringComparison.Ordinal) ? '_' : c)).Trim();

    /// <summary>
    /// <paramref name="name"/> as <paramref name="console"/> can print it: a letter it lacks is a <c>_</c> in a command
    /// (<see cref="RunEndStdout"/>), so it is one here, before the name is claimed or said. A hash of the whole keeps two such
    /// names apart, and is the same from one build to the next.
    /// </summary>
    private static string Printed(string name, Encoding console) =>
        RunEndStdout.Encodable(name, console) is var printed && printed == name ? name : $"{printed}-{Hash(name)[..8]}";

    /// <summary><paramref name="name"/> cut to <see cref="MaxNameLength"/>, ending in a hash of the whole so two long names stay two.</summary>
    private static string Shortened(string name) =>
        name.Length <= MaxNameLength ? name : name[..(MaxNameLength - 9)].TrimEnd() + "-" + Hash(name)[..8];

    private static string Hash(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..16].ToLowerInvariant();

    /// <summary>
    /// <paramref name="text"/> as the agent reads it back (its <c>CommandStringConvertor</c>): in a command <c>]</c> ends the
    /// part with the names, <c>;</c> ends a name, and a line break ends the command.
    /// </summary>
    internal static string Escape(string text) => text
        .Replace("%", "%AZP25", StringComparison.Ordinal)
        .Replace(";", "%3B", StringComparison.Ordinal)
        .Replace("\r", "%0D", StringComparison.Ordinal)
        .Replace("\n", "%0A", StringComparison.Ordinal)
        .Replace("]", "%5D", StringComparison.Ordinal);
}
