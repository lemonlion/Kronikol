using Kronikol.Query;
using Kronikol.Reports;
using Kronikol.Reports.Merge;

namespace Kronikol.Tool;

/// <summary>What the inputs of <c>kronikol merge</c> come to (#154): the reports among them, and what is said of the rest.</summary>
/// <remarks>
/// <para>An input is a file, a directory (searched recursively for <c>*.json</c> and <c>*.krkl</c>), or a pattern with a wildcard in
/// its last part. A directory or a pattern gives the reports among what it finds: each file is known by its name or by what it holds
/// (<see cref="QueryCommand.WhatASweepFound"/>), and no list says which are none. A list was what this had, and a file missing from
/// it stopped the merge three times over. A file that is named is always given, and refused by the reader for what it is.</para>
/// <para>A merge without one of its shards reads as the whole run. So whatever may have been one is said on stderr and stands in the
/// merged report too, whose reader does not see the job's log (<see cref="Missing"/>); the rest is said on stderr alone.</para>
/// </remarks>
internal sealed class MergeInputs
{
    /// <summary>Compared without case everywhere, one of two folders whose names differ in case alone was lost on Linux.</summary>
    private static readonly StringComparer Paths = StringComparer.FromComparison(FolderSweep.PathComparison);

    private readonly TextWriter _error;
    private readonly List<string> _files = [];
    private readonly HashSet<string> _seen = new(Paths);

    // What was left, by its full path: a file once, however many inputs reach it, and shown as the first of them found it.
    private readonly SortedDictionary<string, string> _besideAReport = new(Paths);
    private readonly SortedDictionary<string, string> _somethingElse = new(Paths);
    private readonly SortedDictionary<string, string> _noJson = new(Paths);
    private readonly SortedDictionary<string, (string Folder, string File)> _neverSearched = new(Paths);
    private readonly SortedDictionary<string, string> _listedAndNotThere = new(Paths);
    private readonly List<string> _foldersMatched = [];
    private readonly List<(string Input, bool IsOnStderr)> _withoutAReport = [];

    private MergeInputs(TextWriter error) => _error = error;

    /// <summary>The reports, as full paths, in the order of the inputs and each once.</summary>
    public List<string> Files => _files;

    /// <summary>What may be missing from the merge, each a sentence that goes on from "The merge".</summary>
    public IReadOnlyList<string> Missing { get; private set; } = [];

    /// <summary>Finds the reports, and writes what it left to <paramref name="error"/>.</summary>
    /// <param name="inputs">What the command line named.</param>
    /// <param name="error">Where what was left is said.</param>
    /// <exception cref="IOException">A folder cannot be listed. It may hold a shard.</exception>
    public static MergeInputs Resolve(IEnumerable<string> inputs, TextWriter error)
    {
        var resolved = new MergeInputs(error);
        foreach (var input in inputs)
            resolved.Take(input);
        resolved.SayWhatWasLeft();
        return resolved;
    }

    private void Take(string input)
    {
        if (Directory.Exists(input))
        {
            AddReports(input, input, FolderSweep.Files(input, leftOut: folder => ReportFolders.IsReservedFolder(input, folder))
                .Where(f => f.EndsWith(".json", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".krkl", StringComparison.OrdinalIgnoreCase)));
            return;
        }

        if (File.Exists(input))
        {
            // A shell that expands a pattern names the schema beside a report as well, which nobody asked to have merged.
            if (ReportFolders.IsASchema(input) && !QueryCommand.IsAReport(input))
                _besideAReport.TryAdd(Path.GetFullPath(input), input);
            else
                Give(input);
            return;
        }

        var above = Path.GetDirectoryName(input);
        var pattern = Path.GetFileName(input);
        var root = string.IsNullOrEmpty(above) ? Directory.GetCurrentDirectory() : above;
        if (string.IsNullOrEmpty(pattern) || !Directory.Exists(root))
        {
            // PowerShell and cmd hand a pattern on as it was typed, where a POSIX shell would have expanded it.
            _error.WriteLine(root.IndexOfAny(['*', '?']) >= 0
                ? $"Input not found: {input} (only the last part of a path may hold a wildcard; pass the folder above it, which is searched recursively)"
                : $"Input not found: {input}");
            _withoutAReport.Add((input, IsOnStderr: true));
            return;
        }

        var matches = Directory.EnumerateFiles(root, pattern, SearchOption.TopDirectoryOnly).ToArray();
        var folders = Directory.EnumerateDirectories(root, pattern, SearchOption.TopDirectoryOnly).Where(f => !ReportFolders.IsReservedName(Path.GetFileName(f))).Order(StringComparer.Ordinal).ToArray();
        if (matches.Length == 0)
        {
            _error.WriteLine(folders.Length > 0
                ? $"No files matched: {input} (it matches folders; pass the folder above them, which is searched recursively)"
                : $"No files matched: {input}");
            _withoutAReport.Add((input, IsOnStderr: true));
            return;
        }

        if (folders.Length > 0)
            _foldersMatched.Add($"left {(folders.Length == 1 ? "1 folder" : $"{folders.Length} folders")} that {input} matches, as a pattern gives files alone (pass the folder above {(folders.Length == 1 ? "it" : "them")}, which is searched recursively): {CliInputs.FirstOf(folders)}");
        AddReports(input, root, matches);
    }

    private void Give(string file)
    {
        var full = Path.GetFullPath(file);
        if (_seen.Add(full))
            _files.Add(full);
    }

    /// <summary>Gives the reports among the files an input found, and sorts the others by what is to be said of them.</summary>
    private void AddReports(string input, string root, IEnumerable<string> found)
    {
        var mayBeMissing = _noJson.Count + _neverSearched.Count + _listedAndNotThere.Count;
        // A `baseline/` folder is last-green, kept beside a run for `query diff --baseline`, and `runs/` holds the
        // runs before this one. Sweeping either in as a shard would merge yesterday's results into today's: a
        // green report gained a retained run's failure. `merge Reports/runs/gh_1_1` is still read.
        var files = found.OrderBy(f => f, StringComparer.Ordinal).ToLookup(f => ReportFolders.IsReserved(root, f));
        // Four at a time, as opening a file is mostly waiting: on Windows a virus scanner reads each one that nothing has opened
        // before, some 30 ms, and a checkout holds thousands.
        var held = files[false].AsParallel().AsOrdered().WithDegreeOfParallelism(4).Select(f => (File: f, Holds: QueryCommand.WhatASweepFound(f))).ToArray();
        var reports = held.Where(f => f.Holds == SweptContent.Report).Select(f => f.File).ToList();
        var others = held.Where(f => f.Holds != SweptContent.Report && !ReportFolders.IsASchema(f.File)).ToArray();

        var homes = reports.ToLookup(FolderOf, r => Path.GetFileName(r), Paths);
        var manifests = new Dictionary<string, RunManifest?>(Paths);
        foreach (var (f, holds) in others)
        {
            var (full, name) = (Path.GetFullPath(f), Path.GetFileName(f));
            var beside = homes[FolderOf(f)];
            if (ReportFolders.IsWrittenBesideAReport(name, holdsNoJson: holds == SweptContent.NoJson) || ManifestIn(FolderOf(f))?.WroteBesideItsReport(name, beside) is true)
                _besideAReport.TryAdd(full, f);
            // A run writes its report under one name in either form, so what is left of a .json beside a .krkl of its name
            // was that report, and maybe the newer one.
            else if (holds == SweptContent.NoJson && f.EndsWith(".json", StringComparison.OrdinalIgnoreCase) && beside.Contains(Path.GetFileNameWithoutExtension(f) + ".krkl", Paths))
                reports.Add(f);
            else if (MayBeAShard(name, holds))
                _noJson.TryAdd(full, f);
            else
                _somethingElse.TryAdd(full, f);
        }

        // A run's folder with everything in it but the report its manifest lists: an upload that names the data file as it was
        // called before 5.0 leaves such a one. A report there under another name is the run's, renamed.
        foreach (var f in others.Select(other => other.File).Where(f => Path.GetFileName(f).Equals(RunManifest.FileName, FolderSweep.PathComparison) && !homes.Contains(FolderOf(f))))
        {
            if (ManifestIn(FolderOf(f))?.Files.FirstOrDefault(QueryCommand.IsReportFile) is { } listed && Path.Combine(Path.GetDirectoryName(f)!, listed) is var report && !File.Exists(report))
                _listedAndNotThere.TryAdd(FolderOf(f), report);
        }

        // Kronikol's own reserved folder stands beside the report it belongs to, and what is in it is routine. With no
        // report beside it the folder is somebody's own, or its run's report is not there, one that died while it wrote or
        // that an upload left out, and the merge says which report it did not read. A file that holds no JSON may have been one
        // there too, but not among attachments, where it is a body that was empty.
        foreach (var f in files[true])
        {
            var (home, folder) = ReportFolders.ReservedFolderOf(root, f);
            if (!homes.Contains(home) && QueryCommand.WhatASweepFound(f) is var holds
                && (holds == SweptContent.Report || !ReportFolders.IsAttachment(root, f) && MayBeAShard(Path.GetFileName(f), holds)))
                _neverSearched.TryAdd(Path.GetFullPath(f), (folder, f));
        }

        foreach (var f in QueryCommand.DistinctReports(reports, _error))
            Give(f);
        // One that held what may be missing has been answered by that.
        if (reports.Count == 0 && _noJson.Count + _neverSearched.Count + _listedAndNotThere.Count == mayBeMissing)
            _withoutAReport.Add((input, IsOnStderr: false));

        RunManifest? ManifestIn(string folder) =>
            manifests.TryGetValue(folder, out var manifest) ? manifest : manifests[folder] = RunManifest.TryRead(Path.Combine(folder, RunManifest.FileName));
    }

    private static string FolderOf(string file) => Path.GetDirectoryName(Path.GetFullPath(file))!;

    /// <summary>Whether a file that holds no JSON may be what is left of a shard: any may, but one that has a name of Kronikol's own, a schema's or a page's.</summary>
    private static bool MayBeAShard(string name, SweptContent holds) =>
        holds == SweptContent.NoJson && !ReportFolders.IsWrittenBesideAReport(name, holdsNoJson: true) && !ReportFolders.IsASchema(name) && !ReportFolders.IsAPageOrAText(name);

    private void SayWhatWasLeft()
    {
        // One that another input named, or that a link beside the folder led to, has been read after all.
        var places = new FolderSweep.RealPaths();
        var read = _files.Select(places.OfFile).ToHashSet(Paths);
        T[] Left<T>(SortedDictionary<string, T> files) => [.. files.Where(file => !read.Contains(places.OfFile(file.Key))).Select(file => file.Value)];

        if (Left(_besideAReport) is { Length: > 0 } besideAReport)
            _error.WriteLine($"skipped {CliInputs.Files(besideAReport.Length)} Kronikol writes beside a report ({CliInputs.NamesOf(besideAReport)})");
        if (Left(_somethingElse) is { Length: > 0 } somethingElse)
            _error.WriteLine($"left {somethingElse.Length} {(somethingElse.Length == 1 ? "file that is" : "files that are")} no Kronikol report: {CliInputs.FirstOf(somethingElse)}");

        var missing = new List<string>();
        foreach (var under in Left(_neverSearched).GroupBy(left => left.Folder, left => left.File, StringComparer.OrdinalIgnoreCase))
            missing.Add($"left {CliInputs.Files(under.Count())} under {under.Key}/, which a merge never searches "
                        + $"({(under.Count() == 1 ? "name the file or its folder to merge it" : "name the files or their folder to merge them")}): {CliInputs.FirstOf([.. under])}");
        // Every one by name, as any of them may be a shard.
        if (Left(_noJson) is { Length: > 0 } noJson)
            missing.Add(noJson.Length == 1
                ? $"left 1 file that is not valid JSON, and may be a shard that was damaged: {noJson[0]}"
                : $"left {noJson.Length} files that are not valid JSON, and any may be a shard that was damaged: {string.Join(", ", noJson)}");
        if (_listedAndNotThere.Count > 0)
            missing.Add($"found {(_listedAndNotThere.Count == 1 ? "1 run without its report, which its" : $"{_listedAndNotThere.Count} runs without their reports, which their")} {RunManifest.FileName} lists: {CliInputs.FirstOf(_listedAndNotThere.Values)}");
        missing.AddRange(_foldersMatched);
        foreach (var said in missing)
            _error.WriteLine(said);

        // Where no input held a report, the merge says that itself.
        if (_files.Count > 0 && _withoutAReport.Count > 0)
        {
            if (_withoutAReport.Where(without => !without.IsOnStderr).Select(without => without.Input).ToArray() is { Length: > 0 } notSaid)
                _error.WriteLine($"found no report in {string.Join(", ", notSaid)}");
            missing.Add($"found no report in {string.Join(", ", _withoutAReport.Select(without => without.Input))}");
        }

        Missing = missing;
    }
}
