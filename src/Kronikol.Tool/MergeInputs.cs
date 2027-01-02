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
    private readonly SortedDictionary<string, (string Home, string Folder, string File)> _neverSearched = new(Paths);
    private readonly SortedDictionary<string, string> _listedAndNotThere = new(Paths);
    // Reports kept under runs/ that no report on top has the name of, beside one that has another: two can share a folder (#231).
    private readonly SortedDictionary<string, string> _keptOfAnotherName = new(Paths);
    // The folders a sweep found a report in, of which everything was asked for.
    private readonly SortedSet<string> _swept = new(Paths);
    private readonly List<string> _foldersMatched = [];
    private readonly List<(string Input, bool IsOnStderr)> _withoutAReport = [];

    private MergeInputs(TextWriter error) => _error = error;

    /// <summary>The reports, as full paths, in the order of the inputs and each once.</summary>
    public List<string> Files => _files;

    /// <summary>What may be missing from the merge, each a sentence that goes on from "The merge".</summary>
    public IReadOnlyList<string> Missing { get; private set; } = [];

    /// <summary>What is to be said of each report that a folder has no last one of, and whose last kept one is read in its place (#231), with the suite of the process that left none.</summary>
    public IReadOnlyList<(string Said, string? Suite)> StandIns { get; private set; } = [];

    /// <summary>Finds the reports, and writes what it left to <paramref name="error"/>.</summary>
    /// <param name="inputs">What the command line named.</param>
    /// <param name="error">Where what was left is said.</param>
    /// <param name="thisRun">The run the merge is a step of, where its environment says one.</param>
    /// <exception cref="IOException">A folder cannot be listed. It may hold a shard.</exception>
    public static MergeInputs Resolve(IEnumerable<string> inputs, TextWriter error, string? thisRun = null)
    {
        var resolved = new MergeInputs(error);
        foreach (var input in inputs)
            resolved.Take(input);
        resolved.StandIns = resolved.StandInsOf(thisRun);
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
        if (Directory.Exists(input))
            _swept.UnionWith(homes.Select(home => home.Key));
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
            if (homes.Contains(home))
            {
                if (IsTheRunsFolder(folder) && !ReportFolders.IsAttachment(root, f) && !homes[home].Any(report => IsOneName(report, f)) && QueryCommand.IsAReport(f))
                    _keptOfAnotherName.TryAdd(Path.GetFullPath(f), home);
            }
            else if (QueryCommand.WhatASweepFound(f) is var holds
                && (holds == SweptContent.Report || !ReportFolders.IsAttachment(root, f) && MayBeAShard(Path.GetFileName(f), holds)))
                _neverSearched.TryAdd(Path.GetFullPath(f), (home, folder, f));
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

    private static bool IsTheRunsFolder(string folder) => string.Equals(folder, ReportFolders.RunsFolderName, StringComparison.OrdinalIgnoreCase);

    /// <summary>Whether two files are one report, whichever of a data file's two names each has.</summary>
    private static bool IsOneName(string file, string other) => string.Equals(Path.GetFileNameWithoutExtension(file), Path.GetFileNameWithoutExtension(other), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Reads, for each report kept beneath a folder that has none of its name, the last one kept there, and says so (#231): a process that died while it wrote
    /// its report left none, and what its run had before it is there. Another report's being in the folder does not say that this one's is whole. Of the run that is
    /// merged, and never of another: a runner that keeps its workspace has the build before this one there, and its results would be given as this one's. What the one that died
    /// ran is said as far as anything beside it knows, and so is a report of which there is nothing at all but a later process's word that one was to be written.
    /// </summary>
    private List<(string Said, string? Suite)> StandInsOf(string? thisRun)
    {
        var said = new List<(string, string?)>();
        var byHome = _neverSearched.Where(left => IsTheRunsFolder(left.Value.Folder)).Select(left => (left.Value.Home, File: left.Key))
            .Concat(_keptOfAnotherName.Select(left => (Home: left.Value, File: left.Key))).ToLookup(left => left.Home, left => left.File, Paths);
        if (byHome.Count == 0 && _swept.Count == 0)
            return said;

        // Which run each report is of, asked of the cheapest that knows: its folder's Run.json, which may be another report's or gone with the process that died, and else the report.
        var runs = new Dictionary<string, (string Run, DateTimeOffset At)?>(Paths);
        (string Run, DateTimeOffset At)? RunOf(string file) => runs.TryGetValue(file, out var known) ? known : runs[file] =
            RunManifest.TryRead(Path.Combine(FolderOf(file), RunManifest.FileName)) is { } manifest && manifest.Files.Contains(Path.GetFileName(file), Paths) ? (manifest.Run, manifest.At) : MergeableReportReader.RunOf(file);
        bool IsMerged(RunManifest kept, string home) => kept.Run == thisRun
            || _files.OrderByDescending(file => Paths.Equals(FolderOf(file), home)).Any(file => RunOf(file) is { } run && run.Run == kept.Run && EarlierProcess.IsOneRun(run.Run, run.At, kept.At));
        // Whether a file is the report a process wrote, whatever it is called by now.
        bool IsItsReport(string file, string? name, string run, DateTimeOffset at) => name is not null && IsOneName(file, name + ".krkl") || MergeableReportReader.RunOf(file) is { } its && its.Run == run && its.At == at;
        // Or wherever a step of the job has put it: by all that it says of itself, as another job's report can have ended in that second.
        bool IsGiven(ProcessMark process) => _files.Exists(file => IsItsReport(file, null, process.Run, process.At) && MarkOf(file, process.Run) is { } its && its.IsOne(process));

        foreach (var home in byHome.ToList())
        {
            var onTop = _files.Where(file => Paths.Equals(FolderOf(file), home.Key)).ToList();
            // The newest first, by what the processes of one run say of their order.
            var kept = ReportFolders.RetainedRuns(home.Key).Where(run => History.HistoryRunId.Names(Path.GetFileName(run.Directory), run.Manifest.Run))
                .GroupBy(run => run.Manifest.Run).SelectMany(run => run.OrderByDescending(process => process.Manifest.Process ?? 0)).ToList();
            var names = home.Select(file => Path.GetFileNameWithoutExtension(file)!).Distinct(StringComparer.OrdinalIgnoreCase).Where(name => !onTop.Exists(file => IsOneName(file, name + ".krkl"))).ToList();
            var last = LastProcessOf(home.Key);
            var finished = RunManifest.TryRead(Path.Combine(home.Key, RunManifest.FileName));
            foreach (var name in names)
            {
                // The last process of a report that Run.json lists wrote it: it can stand there under another name.
                var isListed = finished?.Files.Any(file => QueryCommand.IsReportFile(file) && IsOneName(file, name + ".krkl")) == true;
                if (isListed && (onTop.Exists(file => IsItsReport(file, null, finished!.Run, finished.At) && !finished.EarlierProcesses.Any(process => IsItsReport(file, process.Report, process.Report ?? "", process.At)))
                                 || IsGiven(ProcessMark.Of(finished!, null))))
                    continue;
                var its = home.Where(file => IsOneName(file, name + ".krkl")).ToList();
                var standIn = kept.Select(run => (run.Manifest, Reports: its.Where(file => Paths.Equals(Path.GetDirectoryName(file), run.Directory)).ToArray())).FirstOrDefault(run => run.Reports.Length > 0 && IsMerged(run.Manifest, home.Key));
                if (standIn.Manifest is null || QueryCommand.DistinctReports(standIn.Reports, _error).FirstOrDefault() is not { } report)
                    continue;

                Give(report);
                var died = last?.Run == standIn.Manifest.Run ? EarlierProcess.UpTo(last).LastOrDefault(process => string.Equals(process.Report, name, StringComparison.OrdinalIgnoreCase)) : null;
                said.Add(($"{home.Key} holds no {(names.Count == 1 && onTop.Count == 0 ? "report of its own" : $"{name} report")}, {(isListed ? $"though its {RunManifest.FileName} lists one" : "as a process that died while it wrote one leaves it")}. "
                         + $"The last one kept there, {report}, is read in its place, and what that process ran is not "
                         + (died is null || ProcessMark.Of(standIn.Manifest.Run, died, null).IsOne(ProcessMark.Of(standIn.Manifest, null)) ? "known." : $"in the merge: it {WhatItRan(died)}."),
                    died is null ? standIn.Manifest.Suite : died.Suite));
                // What is left there is the run's own past, as it is beside a report; and that its Run.json lists a report that is not there has been answered.
                foreach (var file in its)
                    _neverSearched.Remove(file);
                _listedAndNotThere.Remove(home.Key);
            }
        }

        // A report of another name of which a later process says that one was written, or was to be, and that is neither there nor kept.
        foreach (var home in _swept)
        {
            if (LastProcessOf(home) is not { } last || !IsMerged(last, home))
                continue;
            var there = _files.Where(file => Paths.Equals(FolderOf(file), home) || Paths.Equals(Path.GetDirectoryName(Path.GetDirectoryName(FolderOf(file))), home)).ToList();
            foreach (var process in last.EarlierProcesses.Where(process => process.Report is not null && !string.Equals(process.Report, last.Report ?? RunManifest.ReportIn(last.Files), StringComparison.OrdinalIgnoreCase))
                         .GroupBy(process => process.Report, StringComparer.OrdinalIgnoreCase).Select(its => its.Last()).Where(process => !there.Exists(file => IsItsReport(file, process.Report, last.Run, process.At)) && !IsGiven(ProcessMark.Of(last.Run, process, last.Host))))
                said.Add(($"{home} holds no {process.Report} report, which a process of the run {last.Run} wrote or was writing when it died. What it ran is not in the merge: it {WhatItRan(process)}.", process.Suite));
        }
        // Nor is a run without its report one whose report was given from elsewhere.
        foreach (var home in _listedAndNotThere.Keys.Where(home => RunManifest.TryRead(Path.Combine(home, RunManifest.FileName)) is { } own && IsGiven(ProcessMark.Of(own, null))).ToList())
            _listedAndNotThere.Remove(home);
        return said;

        static ProcessMark? MarkOf(string file, string run)
        {
            try
            {
                return ProcessMark.Of(run, MergeableReportReader.ReadFile(file));
            }
            catch (Exception exception) when (exception is FormatException or System.Text.Json.JsonException or ArgumentException or InvalidOperationException or IOException or UnauthorizedAccessException or Compression.ReportDecodeException)
            {
                // The merge says what is wrong with it.
                return null;
            }
        }

        // The last process that wrote into a folder, by its Run.json, or its fragment where it was killed before it wrote that.
        static RunManifest? LastProcessOf(string home)
        {
            if (RunManifest.TryRead(Path.Combine(home, RunManifest.FileName)) is { } manifest)
                return manifest;
            var fragment = Path.Combine(home, History.HistoryFormat.FragmentFileName);
            try
            {
                return File.Exists(fragment) && RanProcess.Of(History.HistoryFragment.Read(fragment)) is var process ? process.AsItSays(process.Named) : null;
            }
            catch (Exception exception) when (exception is FormatException or System.Text.Json.JsonException or IOException or UnauthorizedAccessException)
            {
                return null;
            }
        }

        static string WhatItRan(EarlierProcess process)
        {
            // A name is the run's, and a line of a CI log that holds one can be a command to the runner.
            var failed = process.Failures.Where(failure => failure.RanAgainBy is null).Select(failure => RunEndOutput.BreakLoggingCommands(failure.Name.ReplaceLineEndings(" "))).ToList();
            return $"ran {(process.Scenarios == 1 ? "1 scenario" : $"{process.Scenarios} scenarios")}, of which {(process.Failed == 0 ? "none" : process.Failed)} failed"
                   + (failed.Count == 0 ? "" : $": {string.Join(", ", failed.Take(5))}{(failed.Count > 5 ? $" and {failed.Count - 5} more" : "")}");
        }
    }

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
