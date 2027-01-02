namespace Kronikol.Reports;

/// <summary>A run kept under <c>runs/</c>: where it is, and what its <c>Run.json</c> says.</summary>
/// <param name="Directory">The retained run's directory, as a full path.</param>
/// <param name="Manifest">Its manifest. <see cref="RunManifest.Run"/> is the id <c>--run</c> matches; the directory name is only its sanitised form.</param>
public sealed record RetainedRun(string Directory, RunManifest Manifest);

/// <summary>
/// The folders of a reports directory that are not the newest run, and the one reading of them everything
/// shares (plans/EVIDENCE_SURVIVES_A_RERUN_PLAN.md §6.3).
///
/// <para>A reports directory holds the newest run at its top level, byte for byte what it always held.
/// Beneath it, <c>runs/&lt;run&gt;/</c> holds the runs before it and <c>baseline/</c> the report a
/// <c>diff --baseline</c> compares against. Both are full of files that look exactly like a report, so
/// a recursive sweep — <c>kronikol merge &lt;dir&gt;</c>, <c>kronikol query &lt;parent&gt;</c> — has to be told to leave them
/// alone, or a retained failing run is merged into the green report beside it as one more shard.
/// <c>attachments/</c> holds what a run attached, an <c>openapi.json</c> as much as a screenshot, and is no report
/// whatever its name. One helper, so the rule cannot be right in one sweep and forgotten in the other.
/// <c>kronikol history record</c> leaves <c>baseline/</c> and <c>attachments/</c> and reads <c>runs/</c>, where a retry's
/// earlier attempts are kept.</para>
/// </summary>
public static class ReportFolders
{
    /// <summary>The folder retained runs are kept in, one directory each, under the reports directory.</summary>
    public const string RunsFolderName = "runs";

    /// <summary>The conventional folder a <c>--baseline</c> report lives in, beside the current one.</summary>
    public const string BaselineFolderName = "baseline";

    /// <summary>The folder a run's attached files are kept in, beside its report.</summary>
    internal const string AttachmentsFolderName = "attachments";

    /// <summary>
    /// What a rotation in flight is called under <c>runs/</c>: files are staged into
    /// <c>.incoming-&lt;name&gt;</c> and one directory rename publishes it as <c>&lt;name&gt;</c>, so a
    /// retained run is whole or absent and never half-present. A directory still carrying the prefix is
    /// one a killed process left: never a retained run, never counted by pruning, named by
    /// <see cref="Unfinished"/>.
    /// </summary>
    public const string IncomingPrefix = ".incoming-";

    /// <summary>
    /// Whether a sweep that started at <paramref name="root"/> leaves <paramref name="file"/> alone: true
    /// when <c>runs</c>, <c>baseline</c> or <c>attachments</c> is a folder on the file's path <em>relative to the root</em>,
    /// in any case. A file that has one of those names itself is a file like any other.
    /// </summary>
    /// <remarks>
    /// Relative, because the exemption is for what a sweep <em>finds</em> and never for what it is
    /// <em>given</em>: <c>kronikol merge Reports/runs/gh_1_1</c> names a retained run on purpose, and from
    /// that root its report has no <c>runs</c> segment. For the same reason a <c>runs</c> directory above
    /// the root — somebody's own folder name — reserves nothing, and neither does a file outside the root.
    /// </remarks>
    public static bool IsReserved(string root, string file)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(file);

        return Below(root, file).SkipLast(1).Any(IsReservedName);
    }

    /// <summary>Whether a sweep that started at <paramref name="root"/> leaves alone what is in <paramref name="folder"/>: <see cref="IsReserved"/> of any file there.</summary>
    internal static bool IsReservedFolder(string root, string folder) => Below(root, folder).Any(IsReservedName);

    /// <summary>Whether <paramref name="name"/> is one of the three folders'.</summary>
    internal static bool IsReservedName(string name) =>
        string.Equals(name, RunsFolderName, StringComparison.OrdinalIgnoreCase)
        || string.Equals(name, BaselineFolderName, StringComparison.OrdinalIgnoreCase)
        || string.Equals(name, AttachmentsFolderName, StringComparison.OrdinalIgnoreCase);

    /// <summary>The names on the way from <paramref name="root"/> to <paramref name="path"/>, its own the last; none for a path that is not below it.</summary>
    private static string[] Below(string root, string path)
    {
        var relative = Path.GetRelativePath(root, path);
        if (Path.IsPathRooted(relative))
            return [];

        var segments = relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return segments[0] == ".." ? [] : segments;
    }

    /// <summary>
    /// The reserved folder <paramref name="file"/> lies under, for a file <see cref="IsReserved"/> is true of: the folder that
    /// holds it, as a full path with no separator at its end, and its name as it is on disk.
    /// </summary>
    internal static (string Home, string Folder) ReservedFolderOf(string root, string file)
    {
        var segments = Below(root, file);
        var at = Array.FindIndex(segments, IsReservedName);
        return (Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.Combine([root, .. segments[..at]]))), segments[at]);
    }

    /// <summary>Whether <paramref name="path"/>, a file or a folder, is left out of a sweep of <paramref name="root"/> for being <c>attachments/</c> or under it.</summary>
    internal static bool IsAttachment(string root, string path) => Below(root, path).Contains(AttachmentsFolderName, StringComparer.OrdinalIgnoreCase);

    /// <summary>Whether <paramref name="path"/>, a file or a folder, is left out of a sweep of <paramref name="root"/> for being <c>baseline/</c> or under it.</summary>
    internal static bool IsBaseline(string root, string path) => Below(root, path).Contains(BaselineFolderName, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The runs retained under <paramref name="reportsDirectory"/>, newest first: every directory directly
    /// under <c>runs/</c> that holds a readable <c>Run.json</c>. Staging directories
    /// (<see cref="IncomingPrefix"/>) are never included, whatever they hold. Never throws; a directory
    /// that cannot be listed retains nothing.
    /// </summary>
    /// <remarks>
    /// Ordered by the manifest's <see cref="RunManifest.At"/> — what the run said, not what the file
    /// system says about a directory that has since been renamed, copied out of an artifact or checked
    /// out. Two runs of one second are told apart by name, descending, which puts the <c>-2</c> a second
    /// rotation of one CI run id took ahead of the run it followed.
    /// </remarks>
    public static IReadOnlyList<RetainedRun> RetainedRuns(string reportsDirectory)
    {
        ArgumentNullException.ThrowIfNull(reportsDirectory);

        var retained = new List<RetainedRun>();
        foreach (var directory in RunDirectories(reportsDirectory))
        {
            if (IsIncoming(directory))
                continue;
            if (RunManifest.TryRead(Path.Combine(directory, RunManifest.FileName)) is { } manifest)
                retained.Add(new RetainedRun(directory, manifest));
        }

        return retained
            .OrderByDescending(run => run.Manifest.At)
            .ThenByDescending(run => Path.GetFileName(run.Directory), StringComparer.Ordinal)
            .ToArray();
    }

    /// <summary>
    /// The folders under <c>runs/</c> of a reports directory, those a rotation has not finished left out, whether or not they say which run
    /// they hold: an artifact of the reports alone has no <c>Run.json</c> in them. Never throws.
    /// </summary>
    internal static IReadOnlyList<string> KeptFolders(string reportsDirectory) =>
        [.. RunDirectories(reportsDirectory).Where(directory => !IsIncoming(directory)).Order(StringComparer.Ordinal)];

    /// <summary>
    /// What an interrupted rotation left under <c>runs/</c>, as full paths: staging directories
    /// (<see cref="IncomingPrefix"/>), and directories with no readable <c>Run.json</c>. Nothing prunes
    /// these and nothing offers them to <c>--run</c>; <c>kronikol history doctor</c> names them so that a
    /// person decides.
    /// </summary>
    public static IReadOnlyList<string> Unfinished(string reportsDirectory)
    {
        ArgumentNullException.ThrowIfNull(reportsDirectory);

        return RunDirectories(reportsDirectory)
            .Where(directory => IsIncoming(directory) || RunManifest.TryRead(Path.Combine(directory, RunManifest.FileName)) is null)
            .OrderBy(directory => directory, StringComparer.Ordinal)
            .ToArray();
    }

    /// <summary>
    /// Whether <paramref name="fileName"/> names a JSON file a run writes into its reports directory that is not a report:
    /// the history fragment, the CTRF document, the run's manifest, the service card or the specifications, or the copy a
    /// failed write of one leaves under its name with a 2 before the extension (<c>History.run2.json</c>, as <c>WriteFile</c>
    /// salvages it).
    /// </summary>
    /// <param name="fileName">The file's name.</param>
    /// <param name="holdsNoJson">Whether the file is not JSON. A run writes only its specifications so, and shards that are numbered
    /// from one have a <c>run2.json</c> or a <c>service2.json</c> among them: then only a name that is Kronikol's to the letter counts.</param>
    /// <remarks>
    /// For what a merge says of a file it left, and for a <c>baseline/</c> folder that holds no report. A sweep does not know by it what
    /// is a report: it did, and each file missing from the list stopped somebody's merge (#154).
    /// </remarks>
    internal static bool IsWrittenBesideAReport(string fileName, bool holdsNoJson = false) =>
        holdsNoJson ? WrittenBesideAReport.Contains(fileName, StringComparer.Ordinal) : Names(WrittenBesideAReport, fileName);

    /// <summary>
    /// Whether <paramref name="fileName"/> ends as the pages and texts a run writes beside its report do, the <c>.props</c> of
    /// <see cref="QueryScriptGenerator.SettingsFileName"/> among them. A pattern finds those too, and none of them was ever a shard, where a
    /// name that ends in another way, or in none, may be the one a shard was given.
    /// </summary>
    internal static bool IsAPageOrAText(string fileName) =>
        new[] { ".html", ".md", ".jsonl", ".cs", ".props", ".yml", ".xml" }.Contains(Path.GetExtension(fileName), StringComparer.OrdinalIgnoreCase);

    /// <summary>Whether <paramref name="fileName"/> ends as a schema does that is written beside a data file.</summary>
    internal static bool IsASchema(string fileName) => fileName.EndsWith(".schema.json", StringComparison.OrdinalIgnoreCase);

    private static readonly string[] WrittenBesideAReport =
        [Kronikol.History.HistoryFormat.FragmentFileName, CtrfReportGenerator.FileName, RunManifest.FileName, ServiceCardWriter.FileName, "Specifications.json"];

    /// <summary>
    /// Whether <paramref name="fileName"/> names a JSON lines file Kronikol writes, or the copy a failed write leaves of one: a
    /// run's failures, or the history ledger. A sweep for captures leaves both alone, unless a capture has the name.
    /// </summary>
    internal static bool IsJsonLinesKronikolWrites(string fileName) => Names(JsonLinesKronikolWrites, fileName);

    private static readonly string[] JsonLinesKronikolWrites = [ReportGenerator.FailuresDigestJsonlFileName, Kronikol.History.HistoryFormat.FileName];

    private static bool Names(string[] written, string fileName) =>
        written.Any(name => string.Equals(fileName, name, StringComparison.OrdinalIgnoreCase)
            || string.Equals(fileName, Path.GetFileNameWithoutExtension(name) + "2" + Path.GetExtension(name), StringComparison.OrdinalIgnoreCase));

    internal static bool IsIncoming(string directory) =>
        Path.GetFileName(directory).StartsWith(IncomingPrefix, StringComparison.OrdinalIgnoreCase);

    private static string[] RunDirectories(string reportsDirectory)
    {
        try
        {
            var runs = Path.Combine(reportsDirectory, RunsFolderName);
            return Directory.Exists(runs) ? Directory.GetDirectories(runs) : [];
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return [];
        }
    }
}
