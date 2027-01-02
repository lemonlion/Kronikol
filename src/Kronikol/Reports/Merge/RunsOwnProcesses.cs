using System.Globalization;
using Kronikol.History;

namespace Kronikol.Reports.Merge;

/// <summary>A report a merge was given: its file, and what it holds.</summary>
internal sealed record GivenReport(string Path, MergeableReport Report);

/// <summary>
/// The rest of a run whose report a later process of the same run wrote over (#231, plans/HISTORY_READING_PLAN.md 5.2): a runner's retry
/// extension, or a second step of one CI job, writes into the same reports folder under the same run id. The report on top then holds what
/// the last process ran and nothing else, so a merge of it lost the other scenarios, failures among them, and said nothing. Here they are put
/// back: whole, from the report the earlier process wrote, where that is kept beneath the one on top (<c>runs/</c>); and else what it failed,
/// as rows without steps, from what the later one wrote down of it (<see cref="EarlierProcess"/>).
/// </summary>
internal static class RunsOwnProcesses
{
    private static readonly StringComparer Paths = StringComparer.FromComparison(AttachmentPlacement.PathComparison);

    /// <summary>A process of a run as the merge has it.</summary>
    /// <param name="Report">Its report, or what a later process wrote down of it.</param>
    /// <param name="Named">What a later process wrote down of it; null for one an older Kronikol's report does not name.</param>
    /// <param name="From">The folder its report was read from; null where only <paramref name="Named"/> is known.</param>
    /// <param name="Leg">The suite and the host it ran on, null for the host of the report on top: another suite or target framework is no earlier try of that one.</param>
    private sealed record Process(MergeableReport Report, EarlierProcess? Named, string? From, (string? Suite, string? Host) Leg)
    {
        /// <summary>Reads the report once more, for one that was let go of what a later process ran again (<see cref="RanLater"/>).</summary>
        public Func<MergeableReport>? Again { get; init; }
    }

    /// <summary>
    /// What the processes of a run read so far gave a result, by which an earlier one's report is let go of the steps and calls of a scenario that ran again: only its
    /// result is still wanted, and how long it took, by which the process is known (<see cref="ProcessMark"/>). Where it is not certain that the scenario did, among tests that share an
    /// id, and it turns out to stand, the report is read again for it.
    /// </summary>
    private sealed class RanLater
    {
        private readonly Dictionary<(string? Suite, string? Host, string Id), (int Rows, HashSet<string> Tests)> _ran = [];

        private static IEnumerable<(Feature Feature, Scenario Scenario, (string?, string?, string) Key)> Tests(MergeableReport report)
        {
            var host = HostOf(report.Environment);
            return report.Features.SelectMany(f => f.Scenarios.Where(s => !s.NotATest).Select(s => (f, s, (report.Suite, host, ScenarioStableId.For(report.Suite, f, s)))));
        }

        public void Add(MergeableReport report)
        {
            foreach (var alike in Tests(report).Where(test => RunProcesses.IsVerdict(EarlierProcess.ResultOf(test.Scenario))).GroupBy(test => test.Key))
            {
                var (rows, tests) = _ran.TryGetValue(alike.Key, out var known) ? known : (0, new HashSet<string>(StringComparer.Ordinal));
                tests.UnionWith(alike.Select(test => RunProcesses.TestKey(test.Scenario.Id)).OfType<string>());
                _ran[alike.Key] = (Math.Max(rows, alike.Count()), tests);
            }
        }

        public MergeableReport Lightened(MergeableReport report)
        {
            var again = Tests(report).GroupBy(test => test.Key).SelectMany(alike => _ran.TryGetValue(alike.Key, out var later)
                ? alike.Where(test => test.Scenario.WrittenStableId is not null && (alike.Count() <= later.Rows || later.Tests.Contains(RunProcesses.TestKey(test.Scenario.Id) ?? "")))
                : []).Select(test => test.Scenario).ToHashSet(ReferenceEqualityComparer.Instance);
            if (again.Count == 0)
                return report;
            var stay = report.Features.Select(f => f with { Scenarios = [.. f.Scenarios.Where(s => !again.Contains(s))] }).ToArray();
            return MergeableReportMerger.Without(report, stay, again.OfType<Scenario>().Select(s => s.Id).ToHashSet(StringComparer.Ordinal)) with
            {
                Features = [.. report.Features.Select(f => f with { Scenarios = [.. f.Scenarios.Select(s => !again.Contains(s) ? s : new Scenario
                {
                    Id = s.Id, DisplayName = s.DisplayName, WrittenStableId = s.WrittenStableId, Result = s.Result, ResultDefaulted = s.ResultDefaulted, Attempt = s.Attempt, Duration = s.Duration, IsLightened = true
                })] })]
            };
        }
    }

    /// <summary>A report kept beneath one that was given: where it is, and which process's and the how manieth of its run, where something says without reading it.</summary>
    private sealed record KeptReport(string Folder, string File, ProcessMark? Mark, int? Number);

    /// <summary>
    /// The reports a merge reads for those it was given: each with the rest of its run put back, and what another suite or another target
    /// framework wrote into the same folder as a report of its own.
    /// </summary>
    /// <param name="given">The reports, in the order given.</param>
    /// <param name="read">Reads a report kept beneath one of them.</param>
    public static IReadOnlyList<MergeableReport> PutTogether(IReadOnlyList<GivenReport> given, Func<string, MergeableReport> read)
    {
        var homes = given.Select(HomeOf).ToArray();
        var kept = given.Select((g, i) => KeptBeneath(g, homes[i])).ToArray();
        if (kept.All(k => k.Count == 0) && given.All(g => g.Report.EarlierProcesses.Count == 0 && !g.Report.Features.Any(f => f.Scenarios.Any(s => s.CallsUnknown))))
            return [.. given.Select(g => g.Report)];

        // One report in two folders, an artifact downloaded twice or a folder and its data file, is put together once, and given again as it then is: the
        // merger drops a copy, and says so.
        var copyOf = CopiesAmong(given, homes, kept, read);
        // A kept report given by name beside the one on top of it is that run's earlier process, and is read once, as that.
        var known = given.GroupBy(g => Path.GetFullPath(g.Path), Paths).ToDictionary(g => g.Key, g => g.First().Report, Paths);
        var beneath = Enumerable.Range(0, given.Count).Where(i => copyOf[i] is null && homes[i].Run is not null).SelectMany(i => kept[i].Select(k => Path.GetFullPath(k.File))
            .Where(file => known.TryGetValue(file, out var report) && IsOfTheRun(report, homes[i].Run!, given[i]))).ToHashSet(Paths);
        var tops = Enumerable.Range(0, given.Count).Where(i => copyOf[i] is null && !beneath.Contains(Path.GetFullPath(given[i].Path))).ToList();
        PutUnderTheOneBeside(given, homes, kept, tops);

        // Every process whose report is among these, and beneath or as which of them, so that what is written down of one is not put back
        // beside it. By what each folder says of itself: a kept report is read when its run is put together, and one run's at a time.
        var processes = new ProcessesGiven();
        var own = tops.Where(i => homes[i].Run is not null).ToDictionary(i => i, i => MarkOf(homes[i].Run!, given[i]));
        foreach (var (i, mark) in own)
            processes.Add(given[i], mark, kept[i].Select(k => k.Mark).OfType<ProcessMark>(), given[i].Report is var top && HostOf(top.Environment) is var host
                ? top.EarlierProcesses.Select(named => (ProcessMark.Of(mark.Run, named, host), named, IsItsLeg: named.IsOf(null, top.Suite, host))) : []);

        // One that another report counts on is tried ahead: that one may be put together before this one's turn comes, and puts back what the process failed where its file cannot be read.
        foreach (var (i, _) in own)
            foreach (var one in kept[i].Where(one => one.Mark is { } mark && processes.IsCountedOn(mark, given[i]) && !known.ContainsKey(Path.GetFullPath(one.File))).ToList())
                try { read(one.File); }
                catch (Exception exception) when (IsUnreadable(exception)) { processes.Remove(one.Mark!, given[i]); }

        var reports = new Dictionary<int, List<MergeableReport>>();
        foreach (var i in tops)
        {
            if (homes[i].Run is not { } run)
            {
                reports[i] = [given[i].Report];
                continue;
            }

            // The newest first, each let go of what a later one ran again before the next is read: a job that ran its suite twenty times holds little more
            // than one of its reports.
            var (its, unread, later) = (new List<(KeptReport, MergeableReport)>(), new List<(string Folder, string Said)>(), new RanLater());
            later.Add(given[i].Report);
            foreach (var one in kept[i])
            {
                try
                {
                    var isGiven = known.TryGetValue(Path.GetFullPath(one.File), out var report);
                    report ??= read(one.File);
                    // Whatever its folder is called: the name is given to a later process when the folder is pruned.
                    if (!IsOfTheRun(report, run, given[i]))
                        continue;
                    its.Add((one, isGiven ? report : later.Lightened(report)));
                    later.Add(report);
                }
                catch (Exception exception) when (IsUnreadable(exception))
                {
                    unread.Add((one.Folder, $"{one.File} is an earlier process's report of the run {given[i].Path} is the last of, and could not be read: {exception.Message}"));
                    if (one.Mark is { } unreadable)
                        processes.Remove(unreadable, given[i]);
                }
            }
            reports[i] = [.. WithTheRestOfItsRun(given[i], own[i], its, unread, processes, read)];
        }
        return [.. Enumerable.Range(0, given.Count).SelectMany(i => (reports.GetValueOrDefault(copyOf[i] ?? i) ?? []).Select(report => WithoutWhatIsWhole(report, processes.Laid) with { GivenAs = i + 1 }))];
    }

    /// <summary>
    /// For each report given, which other it is a copy of, null for one that is none: the same tests, by the ids of their own run, with the same results and timings, and the
    /// same processes before it, named or kept. The last steps of two legs that skipped everything look alike, and what the legs ran before them does not. Of
    /// two the one that kept more of its run beneath it is read, and of two that kept as much the first.
    /// </summary>
    private static int?[] CopiesAmong(IReadOnlyList<GivenReport> given, (string Folder, string? Run)[] homes, List<KeptReport>[] kept, Func<string, MergeableReport> read)
    {
        List<ProcessMark> Kept(int i) => [.. kept[i].Select(one => MarkOf(one, homes[i].Run!, read)).OfType<ProcessMark>()];
        IEnumerable<ProcessMark> Before(int i) => given[i].Report.EarlierProcesses.Select(process => ProcessMark.Of(homes[i].Run!, process, null));
        IEnumerable<(string, ExecutionResult, long?)> Ran(int i) => given[i].Report.Features.SelectMany(f => f.Scenarios).Select(s => (s.Id, s.Result, s.Duration?.Ticks));
        var copyOf = new int?[given.Count];
        foreach (var alike in Enumerable.Range(0, given.Count).Where(i => homes[i].Run is not null)
                     .GroupBy(i => (homes[i].Run, given[i].Report.Suite, given[i].Report.StartTime, given[i].Report.EndTime, given[i].Report.Features.Sum(f => f.Scenarios.Length))))
        {
            var left = alike.OrderByDescending(i => kept[i].Count).ToList();
            for (var n = 0; n < left.Count; n++)
                foreach (var copy in left.Skip(n + 1).Where(i => Ran(i).SequenceEqual(Ran(left[n])) && Before(i).SequenceEqual(Before(left[n])) && ProcessMark.CanBeOneFolder(Kept(i), Kept(left[n]))).ToList())
                {
                    copyOf[copy] = left[n];
                    left.Remove(copy);
                }
        }
        return copyOf;
    }

    /// <summary>What tells a kept report's process from every other. An older Kronikol's <c>Run.json</c> says how many tests its process ran and not which, and its fragment does, or its report.</summary>
    private static ProcessMark? MarkOf(KeptReport kept, string run, Func<string, MergeableReport> read)
    {
        if (kept.Mark is { ResultsHash: not null })
            return kept.Mark;
        try
        {
            var path = Path.Combine(kept.Folder, HistoryFormat.FragmentFileName);
            return File.Exists(path) && HistoryFragment.Read(path) is var fragment && fragment.Run.Id == run && (kept.Mark is null || kept.Mark.At == fragment.Run.At)
                ? ProcessMark.Of(fragment)
                : ProcessMark.Of(run, read(kept.File));
        }
        catch (Exception exception) when (IsUnreadable(exception))
        {
            return kept.Mark;
        }
    }

    /// <summary>What reading a report that is damaged or held may throw.</summary>
    private static bool IsUnreadable(Exception exception) =>
        exception is FormatException or System.Text.Json.JsonException or ArgumentException or InvalidOperationException or IOException or UnauthorizedAccessException or Compression.ReportDecodeException;

    /// <summary>
    /// Takes a report that stands beside the one that names it, in the reports folder of that one, for its earlier process, as it would be if it were kept beneath it: a step gave it a name of its
    /// own, so that the next would not write over it, or the next could not and took another name itself. One given in a folder of its own counts as it is: two jobs that ran one after the other on a
    /// machine that keeps its workspace leave just that, and there what the first failed is no earlier try of what the second passed. So does one in a folder that somebody collected reports in,
    /// where it can be another job's.
    /// </summary>
    private static void PutUnderTheOneBeside(IReadOnlyList<GivenReport> given, (string Folder, string? Run)[] homes, List<KeptReport>[] kept, List<int> tops)
    {
        foreach (var i in tops.ToList())
        {
            if (homes[i].Run is not { } run)
                continue;
            var mark = ProcessMark.Of(run, given[i].Report);
            // The last of those that name it, which names the most.
            var over = tops.Where(j => j != i && homes[j].Run == run && Paths.Equals(homes[j].Folder, homes[i].Folder)
                && given[j].Report.EarlierProcesses.Any(named => ProcessMark.Of(run, named, HostOf(given[j].Report.Environment)).IsOne(mark)) && IsTheFolderOf(ProcessMark.Of(run, given[j].Report), homes[j].Folder)).ToList();
            if (over.Count == 0)
                continue;
            kept[over.MaxBy(j => given[j].Report.EarlierProcesses.Count)].Add(new KeptReport(given[i].Path, given[i].Path, mark, null));
            tops.Remove(i);
        }
    }

    /// <summary>
    /// A report without the rows an earlier merge put back from what was written down of a process, where that process's own report is among those
    /// merged now: the same failure, with its steps.
    /// </summary>
    private static MergeableReport WithoutWhatIsWhole(MergeableReport report, IEnumerable<ProcessMark> whole)
    {
        if (!report.Features.Any(f => f.Scenarios.Any(s => s.CallsUnknown)))
            return report;
        var here = whole.Where(mark => report.RunIds.Contains(mark.Run, StringComparer.Ordinal)).ToList();
        bool IsWhole(Scenario s) => s.CallsUnknown && here.Exists(mark => IsRowOf(s.Id, mark));
        var dropped = report.Features.SelectMany(f => f.Scenarios).Where(IsWhole).Select(s => s.Id).ToHashSet(StringComparer.Ordinal);
        return dropped.Count == 0 ? report : MergeableReportMerger.Without(report,
            [.. report.Features.Select(f => f with { Scenarios = [.. f.Scenarios.Where(s => !IsWhole(s))] }).Where(f => f.Scenarios.Length > 0)], dropped);
    }

    /// <summary>What the ids of the rows put back for a process start with, by which a later merge knows whose they are.</summary>
    private static string RowsOfProcess(ProcessMark mark) =>
        $"earlier:{mark.At.ToUniversalTime().ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture)}:{HostOf(mark.Host)?.Replace(' ', '-')}:{mark.ResultsHash}:{mark.Took}:{mark.Id}:";

    private static bool IsRowOf(string id, ProcessMark mark)
    {
        // What is not said of one of the two tells nothing.
        static bool Agree(string one, string other) => one.Length == 0 || other.Length == 0 || one == other;
        return id.Split(':') is ["earlier", var at, var host, var hash, var took, var process, ..] && RowsOfProcess(mark).Split(':') is [_, var itsAt, var itsHost, var itsHash, var itsTook, var itself, ..]
               && at == itsAt && Agree(host, itsHost) && Agree(hash, itsHash) && Agree(took, itsTook) && Agree(process, itself);
    }

    // ─── Which files are a run's ───────────────────────────────

    /// <summary>The reports folder a report belongs to, and the id its run goes by there; none for a merge of several runs, or where nothing says.</summary>
    private static (string Folder, string? Run) HomeOf(GivenReport given)
    {
        var folder = Path.GetDirectoryName(Path.GetFullPath(given.Path)) ?? "";
        var run = given.Report.RunIds.Count switch
        {
            1 => given.Report.RunIds[0],
            0 => RunManifest.TryRead(Path.Combine(folder, RunManifest.FileName)) is { } manifest && manifest.Files.Contains(Path.GetFileName(given.Path), StringComparer.OrdinalIgnoreCase)
                ? manifest.Run : HistoryRunBuilder.CiRunId(given.Report.CiMetadata),
            _ => null
        };
        // A kept run's folder has the name a rotation gives it, and not one somebody gave a folder of their own under one called runs.
        return run is not null && Path.GetDirectoryName(folder) is { } runs && string.Equals(Path.GetFileName(runs), ReportFolders.RunsFolderName, StringComparison.OrdinalIgnoreCase)
               && HistoryRunId.Names(Path.GetFileName(folder), run) && Path.GetDirectoryName(runs) is { } home
            ? (home, run)
            : (folder, run);
    }

    /// <summary>
    /// The reports of the same name and run that a rotation moved from beside a report, or from before it where it is a kept one itself. By what
    /// each folder's <c>Run.json</c> says; where an artifact left that out, by the folder's name.
    /// </summary>
    private static List<KeptReport> KeptBeneath(GivenReport given, (string Folder, string? Run) home)
    {
        var kept = new List<KeptReport>();
        if (home.Run is not { } run)
            return kept;

        var its = Path.GetDirectoryName(Path.GetFullPath(given.Path)) ?? "";
        var (end, host) = (EndOf(given.Report), HostOf(given.Report.Environment));
        var before = given.Report.EarlierProcesses.Select(process => ProcessMark.Of(run, process, host)).ToList();
        var own = RunManifest.TryRead(Path.Combine(its, RunManifest.FileName)) is { } said && said.Run == run ? said : null;
        if (HoldsWhatIsKept(own, given.Path, ProcessMark.Of(run, given.Report), before.Count > 0))
            return kept;
        // What is kept beneath a report goes by the name it was written under, whatever a step of the job called it since.
        var name = IsItsOwn(own, ProcessMark.Of(run, given.Report), before.Count > 0) && (own!.Report ?? RunManifest.ReportIn(own.Files)) is { } wrote ? wrote : Path.GetFileNameWithoutExtension(given.Path);
        // A kept report's own earlier processes are those kept before it was: those it names, or by the numbers the folders give, or else by their clocks.
        var number = Paths.Equals(home.Folder, its) ? null : own?.Process;
        foreach (var folder in ReportFolders.KeptFolders(home.Folder).Where(folder => !Paths.Equals(folder, its)))
        {
            var manifest = RunManifest.TryRead(Path.Combine(folder, RunManifest.FileName));
            if (manifest is null ? !HistoryRunId.Names(Path.GetFileName(folder), run) : manifest.Run != run || !EarlierProcess.IsOneRun(run, manifest.At, end))
                continue;
            var mark = manifest is not null ? ProcessMark.Of(manifest, host)
                : before.Zip(given.Report.EarlierProcesses).FirstOrDefault(process => process.Second.Directory is { } named && string.Equals(Path.GetFileName(named), Path.GetFileName(folder), StringComparison.OrdinalIgnoreCase)).First;
            if (!Paths.Equals(home.Folder, its) && !(mark is not null && before.Exists(mark.IsOne)) && !IsBefore(manifest, folder))
                continue;
            if (new[] { ".krkl", ".json" }.Select(extension => Path.Combine(folder, name + extension)).FirstOrDefault(File.Exists) is { } file)
                kept.Add(new KeptReport(folder, file, mark, manifest?.Process));
        }
        // The newest first, by the numbers the folders give their processes, and else by their clocks.
        return [.. kept.OrderByDescending(one => one.Number ?? 0).ThenByDescending(one => one.Mark?.At)];

        bool IsBefore(RunManifest? manifest, string folder) =>
            manifest?.Process is { } theirs && number is { } ours ? theirs < ours
            : manifest is not null && manifest.At != end ? manifest.At < end
            : Path.GetFileName(folder) is var other && Path.GetFileName(its) is var own && (other.Length, string.CompareOrdinal(other, own)).CompareTo((own.Length, 0)) < 0;
    }

    /// <summary>
    /// Whether a report was put where the one that its folder's <c>Run.json</c> lists was, as a merge written over it: what is kept beneath it is in that already. An older Kronikol's
    /// <c>Run.json</c> does not say enough to tell.
    /// </summary>
    /// <param name="own">The folder's <c>Run.json</c>, where it is of the report's run.</param>
    /// <param name="path">The report.</param>
    /// <param name="mark">What the report says of the process that it is of.</param>
    /// <param name="namesOthers">Whether it names processes before that one.</param>
    internal static bool HoldsWhatIsKept(RunManifest? own, string path, ProcessMark mark, bool namesOthers) =>
        own is { Process: not null } && !IsItsOwn(own, mark, namesOthers) && own.Files.Contains(Path.GetFileName(path), StringComparer.OrdinalIgnoreCase);

    /// <summary>A report's process, with the id it gave itself where the <c>Run.json</c> beside the report says that: the report does not.</summary>
    private static ProcessMark MarkOf(string run, GivenReport given) => ProcessMark.Of(run, given.Report) is var mark && OwnBeside(given, mark) is { } own ? WithItsId(mark, ProcessMark.Of(own, mark.Host)) : mark;

    /// <summary>The <c>Run.json</c> beside a report, where it is of the process that wrote the report.</summary>
    private static RunManifest? OwnBeside(GivenReport given, ProcessMark mark) =>
        RunManifest.TryRead(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(given.Path)) ?? "", RunManifest.FileName)) is { } own && IsItsOwn(own, mark, given.Report.EarlierProcesses.Count > 0) ? own : null;

    /// <summary>
    /// Whether a folder is the reports folder a process was the last to write into: by its <c>Run.json</c>, and by its fragment where it was killed before it wrote that. A folder that
    /// somebody collected reports in says nothing of the kind.
    /// </summary>
    internal static bool IsTheFolderOf(ProcessMark mark, string folder)
    {
        if (RunManifest.TryRead(Path.Combine(folder, RunManifest.FileName)) is { } own)
            return ProcessMark.Of(own, mark.Host).IsOne(mark);
        try
        {
            var fragment = Path.Combine(folder, HistoryFormat.FragmentFileName);
            return File.Exists(fragment) && ProcessMark.Of(HistoryFragment.Read(fragment)).IsOne(mark);
        }
        catch (Exception exception) when (exception is FormatException or System.Text.Json.JsonException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static ProcessMark WithItsId(ProcessMark mark, ProcessMark? said) => said is { Id: not null } && said.IsOne(mark) ? mark with { Id = said.Id } : mark;

    private static bool IsItsOwn(RunManifest? own, ProcessMark mark, bool namesOthers) =>
        own is not null && ProcessMark.Of(own, mark.Host).IsOne(mark) && (namesOthers || !own.EarlierProcesses.Any(process => process.IsOf(own.Report, own.Suite, own.Host)));

    private static DateTimeOffset EndOf(MergeableReport report) => new(report.EndTime.ToUniversalTime());

    /// <summary>Whether a report kept beneath another is of its run: by the ids it says, and by the day.</summary>
    private static bool IsOfTheRun(MergeableReport kept, string run, GivenReport top) =>
        (kept.RunIds.Count == 0 || kept.RunIds.Contains(run, StringComparer.Ordinal)) && EarlierProcess.IsOneRun(run, EndOf(kept), EndOf(top.Report));

    // ─── One report and the rest of its run ────────────────────

    private static IEnumerable<MergeableReport> WithTheRestOfItsRun(GivenReport given, ProcessMark own, List<(KeptReport Kept, MergeableReport Report)> wholes, List<(string Folder, string Said)> unread,
        ProcessesGiven processes, Func<string, MergeableReport> read)
    {
        var (top, run, host) = (given.Report, own.Run, HostOf(given.Report.Environment));
        processes.Lay(own);
        var last = new Process(top, null, Path.GetDirectoryName(Path.GetFullPath(given.Path)), (top.Suite, null));
        // In the order they ran, as the report on top has them, and that one last: no clock says it that is set back between two of them.
        var (before, marks, gaps) = (new List<Process>(), new List<ProcessMark> { own }, new List<((string?, string?) Leg, EarlierProcess Named)>());
        var said = unread.Select(one => one.Said).ToList();

        var left = wholes.Select(w => (w.Kept, w.Report, Mark: WithItsId(ProcessMark.Of(run, w.Report), w.Kept.Mark))).ToList();
        foreach (var named in top.EarlierProcesses)
        {
            var (mark, leg) = (ProcessMark.Of(run, named, host), (named.Suite, named.Host));
            marks.Add(mark);
            var at = left.FindIndex(w => w.Mark.IsOne(mark) && named.Directory is { } directory && string.Equals(Path.GetFileName(w.Kept.Folder), Path.GetFileName(directory), StringComparison.OrdinalIgnoreCase));
            if (at < 0)
                at = left.FindIndex(w => w.Mark.IsOne(mark) && (w.Kept.Number is null || w.Kept.Number == named.Number));
            // One that was worked out from what a killed process left can have been given another number, which then fits none that is named.
            if (at < 0)
                at = left.FindIndex(w => w.Mark.IsOne(mark) && !top.EarlierProcesses.Any(other => other.Number == w.Kept.Number && ProcessMark.Of(run, other, host).IsOne(w.Mark)));
            if (at >= 0)
            {
                processes.Lay(left[at].Mark);
                before.Add(new Process(left[at].Report, named, left[at].Kept.Folder, leg) { Again = Again(left[at].Kept) });
                left.RemoveAt(at);
                continue;
            }
            // Its own report was given as well, by itself: it is in the merge already, and once. What it ran again of this one's no row here says.
            if (processes.IsElsewhere(mark, given) || !processes.SpeaksFor(mark, given))
            {
                gaps.Add((leg, named));
                continue;
            }
            before.Add(new Process(FailuresOf(named, mark, top), named, null, leg));
        }
        // What an older Kronikol's report does not name, and its folder shows: by its clock. One run written again, a capture that was ingested twice, is named by nobody, since it is the
        // one that took its place.
        foreach (var (kept, report, mark) in left.OrderBy(w => EndOf(w.Report)).ThenBy(w => w.Kept.Folder.Length).ThenBy(w => w.Kept.Folder, StringComparer.Ordinal))
        {
            if (marks.Exists(mark.IsWrittenAgain))
                continue;
            marks.Add(mark);
            var its = HostOf(report.Environment);
            var at = before.FindIndex(process => EndOf(process.Report) > EndOf(report));
            before.Insert(at < 0 ? before.Count : at, new Process(report, null, kept.Folder, (report.Suite, HistoryHost.IsOne(its, host) ? null : its)) { Again = Again(kept) });
            processes.Lay(mark);
        }
        Func<MergeableReport> Again(KeptReport kept) => () => read(kept.File);

        // What is missing of each that is not here, where those before it that are can have some of it.
        static bool HasPasses(MergeableReport report) => report.Features.Any(f => f.Scenarios.Any(s => EarlierProcess.ResultOf(s) is var result && RunProcesses.IsVerdict(result) && !RunProcesses.IsFailure(result)));
        foreach (var (process, n) in before.Select((process, n) => (process, n)).Where(one => one.process.From is null))
        {
            var named = process.Named!.Missing([.. before.Take(n).Where(one => one.Leg == process.Leg).Select(one => (one.Named?.Failures ?? [], one.From is not null && HasPasses(one.Report))),
                .. gaps.Where(one => one.Leg == process.Leg && one.Named.Number < process.Named.Number).Select(one => (one.Named.Failures, one.Named.Scenarios > one.Named.Failed))]);
            var couldNotBeRead = named.Directory is { } its && unread.Exists(one => string.Equals(Path.GetFileName(one.Folder), Path.GetFileName(its), StringComparison.OrdinalIgnoreCase));
            if (WhatIsMissing(named, couldNotBeRead) is { } missing)
                said.Add($"{given.Path}: {missing}");
        }

        var legs = before.Append(last).GroupBy(process => process.Leg).OrderByDescending(leg => leg.Key == last.Leg);
        var first = true;
        foreach (var leg in legs)
        {
            var report = LaidOver([.. leg], run, aGap: gaps.Exists(gap => gap.Leg == leg.Key), out var note);
            if (!first && report.Features.Length == 0)
                continue;
            var entries = new List<DiagnosticEntry>();
            if (first)
            {
                if (note is not null)
                    entries.Add(new DiagnosticEntry(DiagnosticKind.Other, $"{given.Path} {note}"));
                entries.AddRange(said.Select(missing => new DiagnosticEntry(DiagnosticKind.Other, missing)));
                // Each of the suite whose process it was: one folder can have held two projects' reports in turn.
                report = report with
                {
                    PutBack = note is null ? [] : [entries[0].Message], NotGiven = said,
                    LacksTestsOf = [.. top.LacksTestsOf.Concat(before.Where(p => p.From is null && p.Named!.RanAlone).Select(p => p.Named!.Suite)).Distinct(StringComparer.Ordinal)]
                };
            }
            else
                entries.Add(new DiagnosticEntry(DiagnosticKind.Other,
                    $"{given.Path} took the place of a report of {(leg.Key.Suite != top.Suite ? $"another suite ({leg.Key.Suite ?? "none"})" : $"the same suite on another host ({leg.Key.Host})")}, which is merged as one of its own: it is another leg of the run, and no earlier try of this one."
                    + (note is null ? "" : $" That one {note}")));
            yield return entries.Count == 0 ? report : report with { Diagnostics = [.. report.Diagnostics, .. entries] };
            first = false;
        }
    }

    /// <summary>What the merge does not have of a process whose report it was not given, in words; null where later ones ran all of it again.</summary>
    private static string? WhatIsMissing(EarlierProcess named, bool couldNotBeRead)
    {
        static string Number(int count) => count.ToString(CultureInfo.InvariantCulture);
        static string Scenarios(int count) => count == 1 ? "1 scenario" : $"{Number(count)} scenarios";
        string Alone(int count, string did) => $"{Scenarios(count)} that it {(named.MayBeInOneBefore ? "" : "alone ")}{did} {(count == 1 ? "is" : "are")} missing"
            + (named.MayBeInOneBefore ? $", unless a process before it {did} {(count == 1 ? "it" : "them")} as well" : "");
        var parts = new List<string>();
        if (named.Failures.Count(f => f.RanAgainBy is null) is var failed and > 0)
            parts.Add($"{Scenarios(failed)} it failed {(failed == 1 ? "is" : "are")} in the merged report without {(failed == 1 ? "its" : "their")} steps");
        if (named.Unnamed > 0)
            parts.Add($"{Scenarios(named.Unnamed)} it failed {(named.Unnamed == 1 ? "is" : "are")} not, as nothing here says which");
        if (named.PassedAlone is null)
            parts.Add("what it passed is not known");
        else if (named.PassedAlone > 0)
            parts.Add(Alone(named.PassedAlone.Value, "passed"));
        if (named.SkippedAlone > 0)
            parts.Add(Alone(named.SkippedAlone, "skipped"));
        if (parts.Count == 0)
            return null;
        return $"an earlier process of this run ended at {named.At.ToUniversalTime().ToString("yyyy-MM-dd HH:mm:ss'Z'", CultureInfo.InvariantCulture)}, having run {Scenarios(named.Scenarios)} and failed {Number(named.Failed)}, and its report "
               + (named.Directory is null ? "was not kept" : $"({named.Directory}) {(couldNotBeRead ? "could not be read" : "was not given to the merge")}")
               + ": " + string.Join(", and ", parts) + "."
               + (named.Directory is null || couldNotBeRead ? "" : $" Give the merge {RunManifest.FileName} and {ReportFolders.RunsFolderName}/ with the report.");
    }

    /// <summary>What a later process wrote down of one whose report is not here: what it failed, as rows. Each says where its steps are.</summary>
    private static MergeableReport FailuresOf(EarlierProcess named, ProcessMark mark, MergeableReport top)
    {
        var where = named.Directory is null ? ", which was not kept." : $" ({named.Directory}), which the merge was not given.";
        // What the report that names it says of their run stands for this one too: made without, it read as an older Kronikol's that cannot say, and took the pictures out of a summary.
        return top with
        {
            Suite = named.Suite, StartTime = named.At.UtcDateTime, EndTime = named.At.UtcDateTime, Environment = named.Host is null ? top.Environment : null,
            OptionsSet = named.Suite == top.Suite ? top.OptionsSet : top.OptionsSet?.Where(option => option.Key != ReportOptionsData.ExpectedTests).ToDictionary(),
            SuiteFoundSince = named.Suite == top.Suite ? top.SuiteFoundSince : null, Suites = [], EarlierProcesses = [], LacksTestsOf = [], HoldsUnmarkedDefaults = false, ReadFrom = [],
            Diagrams = [], ComponentRelationships = [], InternalFlowSegments = [], WholeTestFlow = [], Interactions = [], Diagnostics = [], WarmUp = WarmUpResult.None,
            StepPaths = new Dictionary<string, List<string?>>(), Annotations = new Dictionary<string, List<ReportGenerator.ScenarioAnnotation>>(), PayloadsCompressed = false, FileCompressed = false,
            Features = [.. named.Failures.GroupBy(f => f.Feature, StringComparer.Ordinal).Select(feature =>
            {
                // The feature as the report on top has it, where it does: its tags are the feature's, whichever process ran it.
                var its = named.Suite == top.Suite && top.Features.FirstOrDefault(f => f.DisplayName == feature.Key) is { } there ? there : new Feature { DisplayName = feature.Key, Scenarios = [] };
                return its with
                {
                    Scenarios = [.. feature.Select((failure, n) => new Scenario
                    {
                        Id = $"{RowsOfProcess(mark)}{failure.StableId}:{failure.Test ?? n.ToString(CultureInfo.InvariantCulture)}",
                        DisplayName = failure.Name, WrittenStableId = failure.StableId, Result = ExecutionResult.Failed, ResultDefaulted = failure.NeverEnded, ErrorMessage = failure.Error, Attempt = failure.Attempt, CallsUnknown = true,
                        Description = "An earlier process of this run failed it, and no later one ran it again. Its steps and calls are in the report that process wrote" + where
                    })]
                };
            })]
        };
    }

    // ─── Laying a leg's processes over each other ──────────────

    /// <summary>
    /// The processes of one leg, oldest first, as one report: each scenario once, from the process that gave its last verdict, in the order the run
    /// first ran them (<see cref="RunProcesses"/>), with what that process kept beside it and nothing of another's.
    /// </summary>
    private static MergeableReport LaidOver(IReadOnlyList<Process> processes, string run, bool aGap, out string? note)
    {
        note = null;
        if (processes is [{ From: not null, Named: null } alone])
            return alone.Report;

        var scenarios = processes.Select(p => p.Report.Features.SelectMany(f => f.Scenarios.Select(s => (Feature: f, Scenario: s))).ToArray()).ToArray();
        // Where one of them is not here, what is written down says which failures ran again; where all are, their rows do.
        var allAreHere = !aGap && processes.All(p => p.From is not null);
        var rows = RunProcesses.Lay([.. processes.Select((process, n) => RowsOf(process, scenarios[n], allAreHere))], processes.Any(p => p.Named?.TestIdsHold == true));
        var placeOf = rows.Select((row, place) => (row, place)).ToDictionary(r => (r.row.Process, r.row.Position), r => (Place: r.place, r.row.Attempt));
        // One that stands after all, and was let go of its steps: its report is read again.
        processes = [.. processes.Select((process, n) => rows.Any(row => row.Process == n && scenarios[n][row.Position].Scenario.IsLightened) ? process with { Report = process.Again!() } : process)];

        // Each process's report without the scenarios another one's verdict stands for, and those put together as reports are: ids two
        // processes both minted are told apart, and everything kept beside a scenario goes with it.
        var parts = new List<MergeableReport>();
        for (var n = 0; n < processes.Count; n++)
        {
            var (features, dropped, position) = (new List<Feature>(), new HashSet<string>(StringComparer.Ordinal), 0);
            foreach (var feature in processes[n].Report.Features)
            {
                var stay = new List<Scenario>();
                foreach (var scenario in feature.Scenarios)
                {
                    if (placeOf.TryGetValue((n, position++), out var row))
                        stay.Add(scenario with { FirstRanAt = row.Place, Attempt = row.Attempt ?? scenario.Attempt });
                    else
                        dropped.Add(scenario.Id);
                }
                if (stay.Count > 0)
                    features.Add(feature with { Scenarios = [.. stay] });
            }
            if (features.Count > 0)
                parts.Add(MergeableReportMerger.Without(processes[n].Report, [.. features], dropped));
        }

        var top = processes[^1].Report;
        if (parts.Count == 0)
            return top with { Features = [] };
        var whole = parts.Count == 1 ? parts[0] : MergeableReportMerger.OfOneRun(parts);

        var here = processes.Where(p => p.From is not null).ToList();
        if (here.Count > 1)
        {
            var fromEarlier = rows.Count(row => row.Process < processes.Count - 1 && processes[row.Process].From is not null);
            note = $"is the last of {processes.Count.ToString(CultureInfo.InvariantCulture)} processes of the run {run}: {fromEarlier.ToString(CultureInfo.InvariantCulture)} of its {rows.Count.ToString(CultureInfo.InvariantCulture)} scenarios "
                   + $"{(fromEarlier == 1 ? "is" : "are")} from the report{(here.Count > 2 ? "s" : "")} kept in {string.Join(" and ", here.SkipLast(1).Select(p => p.From))}.";
        }
        // How many tests the suite has any of them may say, one of which nothing is left included: a retry counts the tests it was to run alone.
        var tests = processes.Max(p => ReportOptionsData.ExpectedTestsOf(p.Report.OptionsSet));
        return whole with
        {
            OptionsSet = tests is null || whole.OptionsSet is null ? whole.OptionsSet
                : new Dictionary<string, string>(whole.OptionsSet, StringComparer.Ordinal) { [ReportOptionsData.ExpectedTests] = tests.Value.ToString(CultureInfo.InvariantCulture) },
            KronikolVersion = top.KronikolVersion,
            // One leg runs on one host, and a process whose report is not here does not say more of it.
            Environment = processes.Select(p => p.Report.Environment).LastOrDefault(environment => environment is not null),
            // The run began with its first process and ended with its last, whichever of them has a scenario left.
            StartTime = processes.Min(p => p.Report.StartTime),
            EndTime = processes.Max(p => p.Report.EndTime),
            RunIds = top.RunIds,
            FileCompressed = top.FileCompressed || whole.FileCompressed,
            Features = [.. whole.Features.Select(f => f with { Scenarios = [.. f.Scenarios.OrderBy(s => s.FirstRanAt)] })]
        };
    }

    /// <summary>A process's scenarios as they are laid over each other. A failure takes from what a later one wrote down whether one ran it again (<see cref="EarlierProcess.RanAgain"/>).</summary>
    private static IReadOnlyList<ProcessRow> RowsOf(Process process, (Feature Feature, Scenario Scenario)[] scenarios, bool allAreHere)
    {
        // One known by its failures alone has a scenario for each, in the order FailuresOf puts them.
        var tests = process.From is null
            ? process.Named!.Failures.GroupBy(f => f.Feature, StringComparer.Ordinal).SelectMany(g => g).Select(f => f.Test).ToArray()
            : scenarios.Select(pair => RunProcesses.TestKey(pair.Scenario.Id)).ToArray();
        var rows = scenarios.Select((pair, i) => (Id: ScenarioStableId.For(process.Report.Suite, pair.Feature, pair.Scenario), Test: tests[i], Result: EarlierProcess.ResultOf(pair.Scenario))).ToArray();
        var ranAgain = process.Named?.RanAgain(rows, allAreHere);
        return [.. rows.Select((row, i) => new ProcessRow(row.Id, row.Test, row.Result, scenarios[i].Scenario.Attempt, ranAgain?[i]))];
    }

    // ─── Hosts ─────────────────────────────────────────────────

    /// <summary>What a report's tests ran on, from what its file records of it: the runtime's version and the system.</summary>
    private static string? HostOf(RunEnvironment? environment) => HistoryHost.Of(environment?.Os, environment?.Runtime);

    /// <summary>The same of a host as a process names its own, whose architecture a data file does not say.</summary>
    private static string? HostOf(string? host) => host is null ? null : string.Join(' ', host.Split(' ').Take(2));
}
