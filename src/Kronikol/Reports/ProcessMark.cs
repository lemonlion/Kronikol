using Kronikol.History;
using Kronikol.Reports.Merge;

namespace Kronikol.Reports;

/// <summary>
/// What tells a process of a run from every other of it, whichever of its files is at hand, its report, its fragment or its <c>Run.json</c>, or what a later
/// process wrote down of it (#231): the id it gave itself, where that is said, and else the run, when it ended, to the second as the files say it, its suite, what it ran on, how many tests
/// it ran and what became of them. When it ended is not enough, as the shards of a matrix end together: until this said what became of the tests, the failure of one shard's
/// first step was taken for a process of another shard's, whose report was there, and lost. Nor is all of it together: two shards whose tests all fail at once, by a fixture that
/// throws, look the same.
/// </summary>
/// <param name="Run">The id of the run.</param>
/// <param name="At">When it ended.</param>
/// <param name="Suite">Its suite.</param>
/// <param name="Host">What it ran on; null where nothing says.</param>
/// <param name="Scenarios">How many tests it ran.</param>
/// <param name="ResultsHash">What it ran and which of it failed (<see cref="HashOf"/>); null where a file of an older Kronikol does not say.</param>
internal sealed record ProcessMark(string Run, DateTimeOffset At, string? Suite, string? Host, int Scenarios, string? ResultsHash)
{
    /// <summary>
    /// How long its tests took, each to the millisecond, as one short text (<see cref="TookOf"/>); null where nothing says, as a fragment without durations. The legs of a matrix can fail the
    /// same tests and end in the same second, and took each their own time.
    /// </summary>
    public string? Took { get; init; }

    /// <summary>
    /// The id the process gave itself (<see cref="RunRotation.Outcome.ProcessId"/>), by chance, so that no other has it; null where nothing says, as in its own data file, and in every file
    /// of an older Kronikol. One process can write two reports, of other tests, so what it ran still counts beside it.
    /// </summary>
    public string? Id { get; init; }

    /// <summary>Whether two are one process, as far as both say.</summary>
    public bool IsOne(ProcessMark other) =>
        At == other.At && Scenarios == other.Scenarios && string.Equals(Run, other.Run, StringComparison.Ordinal) && string.Equals(Suite, other.Suite, StringComparison.Ordinal)
        && Agree(ResultsHash, other.ResultsHash) && Agree(Took, other.Took) && Agree(Id, other.Id) && HistoryHost.IsOne(Host, other.Host);

    private static bool Agree(string? one, string? other) => one is null || other is null || string.Equals(one, other, StringComparison.Ordinal);

    /// <summary>
    /// Whether two are one run written twice, as both say what they ran: a capture that was ingested again. A process that ended in the second another did, with the same tests
    /// failed, is taken for it too, and nothing but a try is lost where it was a second one. Whichever process wrote it: a capture is ingested again by another.
    /// </summary>
    public bool IsWrittenAgain(ProcessMark other) => ResultsHash is not null && other.ResultsHash is not null && IsOne(other with { Id = Id });

    /// <summary>
    /// Whether two folders whose last processes look alike can be one that was given twice, by the processes kept in each: one of them has every one the other has, as one that was uploaded
    /// without its kept runs has none. Two jobs whose last steps skipped everything are told apart by nothing else where an older Kronikol wrote them.
    /// </summary>
    public static bool CanBeOneFolder(IReadOnlyCollection<ProcessMark> kept, IReadOnlyCollection<ProcessMark> others) =>
        kept.All(mark => others.Any(mark.IsOne)) || others.All(mark => kept.Any(mark.IsOne));

    /// <summary>Whether two ran the same tests to the same end, whenever that was: one run drawn twice by the process that ran it.</summary>
    public bool HasTheResultsOf(ProcessMark other) => IsWrittenAgain(other with { At = At });

    /// <summary>
    /// The tests a process ran and which of them its report has as failed, as one short text, whatever order they are given in. Whether one that did not fail passed is no part of
    /// it, as a data file gives a result the runner never gave as a pass. Two processes that come to one text have failed the same tests, so nothing is lost where one is taken for the other.
    /// </summary>
    public static string HashOf(IEnumerable<(string StableId, bool Failed)> tests) =>
        InteractionShape.Hash8(string.Join(' ', tests.Select(test => (test.Failed ? "F" : "-") + test.StableId).Order(StringComparer.Ordinal)));

    /// <summary>
    /// How long each of a process's tests took as one short text, whatever order they are given in. That none took a millisecond is one too: a step that skipped its tests is not the one of
    /// another leg that passed them in the same second.
    /// </summary>
    public static string TookOf(IEnumerable<(string StableId, int? Milliseconds)> tests) =>
        InteractionShape.Hash8(string.Join(' ', tests.Where(test => test.Milliseconds is > 0).Select(test => FormattableString.Invariant($"{test.StableId}:{test.Milliseconds}")).Order(StringComparer.Ordinal)));

    public static ProcessMark Of(string run, MergeableReport report)
    {
        var tests = report.Features.SelectMany(f => f.Scenarios.Where(s => !s.NotATest).Select(s => (Id: ScenarioStableId.For(report.Suite, f, s), Scenario: s))).ToList();
        return new ProcessMark(run, new DateTimeOffset(report.EndTime.ToUniversalTime()), report.Suite, HistoryHost.Of(report.Environment?.Os, report.Environment?.Runtime), tests.Count,
            HashOf(tests.Select(test => (test.Id, test.Scenario.Result == ExecutionResult.Failed))))
        {
            Took = TookOf(tests.Select(test => (test.Id, HistoryRunBuilder.Milliseconds(test.Scenario.Duration))))
        };
    }

    public static ProcessMark Of(HistoryFragment fragment)
    {
        var tests = Enumerable.Range(0, fragment.Roster.Count).Where(i => fragment.Run.ResultAt(i) != HistoryFormat.NotATest).ToList();
        // A test that never ended has one word in a fragment, whether the run's report has it as passed or as failed: what the run says itself comes first.
        return new ProcessMark(fragment.Run.Id, fragment.Run.At, fragment.Run.Suite, fragment.Host, tests.Count,
            fragment.ResultsHash ?? HashOf(tests.Select(i => (fragment.Roster.Ids[i], fragment.Run.ResultAt(i) == HistoryFormat.Failed))))
        {
            Took = fragment.Run.Durations is null ? null : TookOf(tests.Select(i => (fragment.Roster.Ids[i], fragment.Run.DurationAt(i)))), Id = fragment.ProcessId
        };
    }

    /// <param name="manifest">The process's own <c>Run.json</c>.</param>
    /// <param name="host">What it ran on where that does not say.</param>
    public static ProcessMark Of(RunManifest manifest, string? host) =>
        new(manifest.Run, manifest.At, manifest.Suite, manifest.Host ?? host, manifest.Scenarios, manifest.ResultsHash) { Took = manifest.TimesHash, Id = manifest.ProcessId };

    /// <param name="run">The run.</param>
    /// <param name="named">What a later process of it wrote down.</param>
    /// <param name="host">What that later one ran on, which is said where the two differ.</param>
    public static ProcessMark Of(string run, EarlierProcess named, string? host) =>
        new(run, named.At, named.Suite, named.Host ?? host, named.Scenarios, named.ResultsHash) { Took = named.TimesHash, Id = named.Id };
}

/// <summary>
/// The processes a command was given the files of, so that each counts once (#231): where its own file is on top of a folder, else beneath the first folder that kept it, else as
/// what one of the others that name it wrote down of it.
/// <para>
/// Folders can hold one process both: an artifact that a step uploaded and the one of the step after it, or a folder and its copy. And two processes of two folders can look like one. What was on
/// top of the first folder is then known to the second, which was written after it, or is on top of it as well; and the last steps of two jobs know nothing of each other: of theirs, what looks
/// alike is two.
/// </para>
/// </summary>
internal sealed class ProcessesGiven
{
    /// <summary>A file on top of a folder, with the processes before its own that the folder knows of.</summary>
    /// <param name="Holder">The file, as the command has it.</param>
    /// <param name="Mark">Its process.</param>
    /// <param name="Kept">Those whose own files are beneath it.</param>
    /// <param name="Named">Those it names, each with what it says of it, and whether that is of its own report, suite and host.</param>
    private sealed record Folder(object Holder, ProcessMark Mark, List<ProcessMark> Kept, IReadOnlyList<(ProcessMark Mark, EarlierProcess Named, bool IsItsLeg)> Named)
    {
        private bool Knows(Folder other) => Mark.IsOne(other.Mark) || Kept.Exists(other.Mark.IsOne) || Named.Any(named => named.Mark.IsOne(other.Mark));

        /// <summary>Whether a process before this one's that looks like one before the other's is that: both say its id, or the two are one folder at two points of its run.</summary>
        public bool Shares(ProcessMark mark, Folder other, ProcessMark its) =>
            mark.IsOne(its) && (ReferenceEquals(this, other) || mark.Id is not null && its.Id is not null || Knows(other) || other.Knows(this));
    }

    private readonly List<Folder> _folders = [];
    private readonly List<ProcessMark> _laid = [];

    /// <summary>Adds a file on top of a folder.</summary>
    /// <param name="holder">The file.</param>
    /// <param name="mark">Its process.</param>
    /// <param name="kept">The processes whose own files are kept beneath it.</param>
    /// <param name="named">What it names, with whether each is of its own report, suite and host.</param>
    public void Add(object holder, ProcessMark mark, IEnumerable<ProcessMark> kept, IEnumerable<(ProcessMark Mark, EarlierProcess Named, bool IsItsLeg)> named) =>
        _folders.Add(new Folder(holder, mark, [.. kept], [.. named]));

    /// <summary>Whether another file names a process that is kept beneath this one, and goes by its being there.</summary>
    public bool IsCountedOn(ProcessMark kept, object holder) => Of(holder) is { } its && _folders.Exists(folder => !ReferenceEquals(folder, its) && folder.Named.Any(named => folder.Shares(named.Mark, its, kept)));

    /// <summary>One that is kept beneath a file and cannot be read after all.</summary>
    public void Remove(ProcessMark mark, object holder) => Of(holder)?.Kept.RemoveAll(mark.IsOne);

    private Folder? Of(object holder) => _folders.Find(folder => ReferenceEquals(folder.Holder, holder));

    /// <summary>Whether the process's own file is there, and is not counted with <paramref name="holder"/>, which keeps it or names it.</summary>
    public bool IsElsewhere(ProcessMark mark, object holder)
    {
        var its = Of(holder);
        // On top of a folder it counts as it is, whichever others know of it.
        if (_folders.Find(folder => folder.Mark.IsOne(mark)) is { } onTop)
            return !ReferenceEquals(onTop, its);
        return _folders.Find(folder => folder.Kept.Exists(kept => its is null ? kept.IsOne(mark) : its.Shares(mark, folder, kept))) is { } keeps && !ReferenceEquals(keeps, its);
    }

    /// <summary>
    /// Whether <paramref name="holder"/> is the one to say what is written down of a process whose own file is nowhere. Of several that name it that is the one that leaves the least of it
    /// standing, as each that ran later knows what those between them ran again; and of two that know as much one that is of its own report, suite and host, beneath which it belongs.
    /// </summary>
    public bool SpeaksFor(ProcessMark mark, object holder) =>
        Of(holder) is not { } its
        || _folders.SelectMany(folder => folder.Named.Where(named => its.Shares(mark, folder, named.Mark)).Select(named => (Folder: folder, named.Named, named.IsItsLeg)))
            .OrderBy(one => one.Named.Failures.Count(failure => failure.RanAgainBy is null)).ThenBy(one => one.Named.PassedAlone ?? int.MaxValue).ThenByDescending(one => one.IsItsLeg)
            .Select(one => one.Folder).FirstOrDefault() is not { } speaks
        || ReferenceEquals(speaks, its);

    /// <summary>Notes a process whose own report is in what the command makes: on top of a folder, or laid beneath the one on top.</summary>
    public void Lay(ProcessMark mark) => _laid.Add(mark);

    /// <summary>The processes that are there by their own reports. One that is only kept somewhere is not: a failure written down of it stands until its report is read.</summary>
    public IReadOnlyList<ProcessMark> Laid => _laid;
}
