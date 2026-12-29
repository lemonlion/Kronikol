namespace Kronikol.History;

public sealed partial class HistoryLedger
{
    /// <summary>
    /// How a line with no suite is known to be a project's, or not to be. A run off CI ends its id in a hash of its machine and output
    /// folder, and what is built into a folder is one project: so its lines are one project's, and which one is asked of the folder. On CI
    /// there is only what the line holds.
    /// </summary>
    private enum Owner
    {
        /// <summary>Another project's: recorded in a folder where another suite's runs are recorded, or that nothing says is this project's.</summary>
        Another,

        /// <summary>
        /// This project's, whole: recorded in a folder this run or its suite's lines were recorded in, or in one like it, as a teammate's is
        /// in a ledger the repository holds (<see cref="FoundSuite.FoldersLikeIt"/>).
        /// </summary>
        Folder,

        /// <summary>Recorded in a folder two projects are built into: this project's when what it holds is like it.</summary>
        Scenarios,

        /// <summary>
        /// Recorded on CI, or under an id the host gave, and perhaps folded from several projects: this project's when it holds most of the
        /// project's scenarios, or nearly nothing but some of them, as a re-run of the jobs that failed does, and then those alone.
        /// </summary>
        Part
    }

    internal sealed partial class FoundSuite
    {
        /// <summary>
        /// How much of a run has to be known to be a project's for it to be told by that: nearly all. A number of its own, and not the share a
        /// whole run may lack, which a host sets.
        /// </summary>
        private const double NearlyAll = 0.9;

        /// <summary>As many tests as two projects may well have in common, from one template.</summary>
        private const int Few = 5;

        /// <summary>How many of the last runs, of the suite and of each folder, say what a project has: as far back as a reader looks.</summary>
        private static readonly int Window = new HistoryAnalysisOptions().Window;

        private readonly Dictionary<string, Owner> _ownerOf = new(StringComparer.Ordinal);
        private (HashSet<string> Own, HashSet<string> Others)? _folders;
        private ILookup<string, string>? _recordedIn;
        private Project? _named;
        private Project? _known;
        private HashSet<string>? _alike;
        private bool _isUnrivalled;
        private int? _legs;
        private bool? _foldersSayNothing;
        private HashSet<string>? _ownProjects;
        private HashSet<string>? _ours;
        private readonly Dictionary<string, bool> _holdsAnothers = new(StringComparer.Ordinal);
        private readonly Dictionary<string, bool> _cameWith = new(StringComparer.Ordinal);
        private readonly Dictionary<string, Dictionary<string, int>> _legsOn = new(StringComparer.Ordinal);
        private Dictionary<string, int>? _mostLegs;
        private readonly Dictionary<string, Look> _looks = new(StringComparer.Ordinal);
        private Dictionary<string, int>? _shared;
        private int? _saidFrom;
        private readonly Dictionary<string, int> _namedFrom = new(StringComparer.Ordinal);
        private ILookup<(string Stream, string Commit), HistoryRunEntry>? _ofCommit;

        /// <summary>A project as its runs show it: the scenarios it is known to have or to have had, and the most of them in one run.</summary>
        private sealed record Project(HashSet<string> Ids, int Most);

        private Owner OwnerOf(string? id, LineSource source)
        {
            if (HistoryRunBuilder.FolderOf(id) is not { } folder || FoldersSayNothing)
                return Owner.Part;
            if (!_ownerOf.TryGetValue(folder, out var owner))
                _ownerOf[folder] = owner = Folders().Own.Contains(folder) ? OwnerOfItsOwn(folder, source)
                    : FoldersLikeIt(source).Contains(folder) ? Owner.Folder : Owner.Another;
            return owner;
        }

        /// <summary>
        /// Whether nearly every run without a suite is from a folder of its own, and none from this project's: so they are on a CI that gives each job a machine
        /// and that Kronikol does not know, whose runs have ids like those off CI. No later run ever comes from one of their folders, and a line is told as on CI.
        /// </summary>
        private bool FoldersSayNothing => _foldersSayNothing ??= RecordedIn.Sum(folder => folder.Count()) is var runs && runs >= new HistoryAnalysisOptions().MinRuns
            && RecordedIn.Count >= runs * NearlyAll && !Folders().Own.Any(folder => RecordedIn[folder].Any());

        /// <summary>The folders runs of the suite are recorded in, this one's among them, and those runs of another suite are.</summary>
        private (HashSet<string> Own, HashSet<string> Others) Folders() => _folders ??= (
            _own.Entries.Select(e => HistoryRunBuilder.FolderOf(e.Id)).Append(HistoryRunBuilder.FolderOf(_run.Id)).OfType<string>().ToHashSet(StringComparer.Ordinal),
            OtherSuites().SelectMany(suite => suite.Value.Entries).Select(e => HistoryRunBuilder.FolderOf(e.Id)).OfType<string>().ToHashSet(StringComparer.Ordinal));

        private IEnumerable<KeyValuePair<string, HistorySuiteLines>> OtherSuites() => File._lines.Where(suite => suite.Key != SuiteKey(null) && suite.Key != SuiteKey(Suite));

        /// <summary>The rosters of the lines without a suite recorded in each folder, by their hashes, the newest first.</summary>
        private ILookup<string, string> RecordedIn => _recordedIn ??= Enumerable.Reverse(_unnamed.Entries)
            .Select(e => (Folder: HistoryRunBuilder.FolderOf(e.Id), Roster: e.RosterFromBefore)).Where(e => e.Folder is not null && e.Roster is not null && File.Roster(e.Roster) is not null)
            .ToLookup(e => e.Folder!, e => e.Roster!, StringComparer.Ordinal);

        private Content ContentOf(string hash, LineSource source) => ContentOf(File.Roster(hash)!, source);

        /// <summary>
        /// Whose the lines recorded in one of this project's own folders are. All its own, but where two projects are built into the folder. A
        /// run of another suite there says that they are, and so do the runs themselves: ones as large as this project's, of mostly other
        /// tests, after one that is like it. A project whose tests were replaced has such runs too, before those that are like it. And a few
        /// tests, which is all this project may have run since, say nothing against the whole runs of the folder.
        /// </summary>
        private Owner OwnerOfItsOwn(string folder, LineSource source)
        {
            var recorded = RecordedIn[folder].Take(Window).ToList();
            if (recorded.Count == 0)
                return Owner.Another;
            var (ids, project) = (Said(source).Ids, Named(source));
            var contents = recorded.Distinct(StringComparer.Ordinal).ToDictionary(hash => hash, hash => ContentOf(hash, source).Ids, StringComparer.Ordinal);
            var isWhole = project.Most * 2 > contents.Values.Max(held => held.Count);
            var first = recorded.FindLastIndex(hash => IsLikeIt(contents[hash], project));
            var shared = Folders().Others.Contains(folder)
                         || isWhole && recorded.FindIndex(hash => contents[hash].Count * 2 > project.Most && contents[hash].Count(project.Ids.Contains) * 2 <= contents[hash].Count) is >= 0 and var other && other < first;
            // None of its tests was ever run here. That is another project's folder, unless all that is run now is a few tests that are new.
            if (!contents.Values.Any(held => held.Overlaps(ids)))
                return shared || isWhole ? Owner.Another : Owner.Folder;
            return shared ? Owner.Scenarios : Owner.Folder;
        }

        /// <summary>
        /// The folders that are this project's by what they hold, of those with no run of a suite. What a folder holds is its last run that is
        /// no part of a larger one there. One that is like this project (<see cref="IsLikeIt"/>) is its own. Where there is none, and no run
        /// from before in a folder of its own, one that holds most of what it has and little else is, as where the folder moved with the upgrade and some
        /// tests changed; or else one that holds all it knows of, as when a few tests are run in a new clone or many were deleted since. Either only if those are
        /// all one project's. One another suite has as good a claim to is not (<see cref="IsClaimed"/>). A history of
        /// another's results says what is not so, and a run without one does not.
        /// </summary>
        private HashSet<string> FoldersLikeIt(LineSource source)
        {
            if (_alike is not null)
                return _alike;
            var (own, others) = Folders();
            var known = Known(source);
            var holds = new List<(string Folder, HashSet<string> Ids)>();
            foreach (var folder in RecordedIn.Where(f => !own.Contains(f.Key) && !others.Contains(f.Key)))
            {
                var recorded = folder.Take(Window).Distinct(StringComparer.Ordinal).ToList();
                var most = recorded.Max(hash => File.Roster(hash)!.Count);
                var last = recorded.First(hash => File.Roster(hash)!.Count * 2 >= most);
                if (!IsClaimed(File.Roster(last)!, source))
                    holds.Add((folder.Key, ContentOf(last, source).Ids));
            }

            var alike = holds.FindAll(f => IsLikeIt(f.Ids, known));
            if (alike.Count == 0 && own.All(folder => OwnerOfItsOwn(folder, source) == Owner.Another))
            {
                alike = holds.FindAll(f => f.Ids.Count(known.Ids.Contains) * 2 > Math.Max(f.Ids.Count, known.Most));
                if (alike.Count == 0)
                    alike = holds.FindAll(f => known.Ids.IsSubsetOf(f.Ids));
                if (!alike.TrueForAll(f => AreNearlyAllIn(f.Ids, alike[0].Ids) && AreNearlyAllIn(alike[0].Ids, f.Ids)))
                    alike = [];
            }
            return _alike = alike.Select(f => f.Folder).ToHashSet(StringComparer.Ordinal);
        }

        /// <summary>The project by this run and the last lines of its suite.</summary>
        private Project Named(LineSource source)
        {
            if (_named is not null)
                return _named;
            var runs = Enumerable.Reverse(_own.Entries).Select(e => e.Roster).OfType<string>().Distinct(StringComparer.Ordinal).Take(Window)
                .Where(hash => File.Roster(hash) is not null).Select(hash => ContentOf(hash, source).Ids).ToList();
            return _named = new Project([.. runs.SelectMany(ids => ids), .. Said(source).Ids], runs.Select(ids => ids.Count).Append(_holders?.Count ?? 0).Max());
        }

        /// <summary>The project by those, and by what was recorded in its own folders before it had a suite.</summary>
        private Project Known(LineSource source)
        {
            if (_known is not null)
                return _known;
            var named = Named(source);
            var runs = Folders().Own.Where(folder => OwnerOfItsOwn(folder, source) == Owner.Folder).SelectMany(folder => RecordedIn[folder].Take(Window)).Distinct(StringComparer.Ordinal)
                .Select(hash => ContentOf(hash, source).Ids).ToList();
            return _known = new Project([.. named.Ids, .. runs.SelectMany(ids => ids)], runs.Select(ids => ids.Count).Append(named.Most).Max());
        }

        /// <summary>
        /// Whether a run is told to be a project's by its scenarios: they are nearly all known to be, and are more than half as many as the
        /// project has, so no few tests that another project has as well.
        /// </summary>
        private static bool IsLikeIt(HashSet<string> held, Project project) => held.Count * 2 > project.Most && AreNearlyAllIn(project.Ids, held);

        private static bool AreNearlyAllIn(HashSet<string> known, HashSet<string> held) => held.Count(known.Contains) >= held.Count * NearlyAll;

        /// <summary>
        /// The other suites whose own runs say that a scenario of theirs had an id, by itself or by a rename that leads to one it had. Two projects
        /// can have the same tests, one against each database: then nothing in a run without a suite says whose it is, and once both have run on
        /// a Kronikol that finds their suites, their own runs say that it may be either's.
        /// </summary>
        private IReadOnlyList<string> OthersThatHad(string id, LineSource source) => _isUnrivalled ? [] : Rivals(id, source);

        private IReadOnlyList<string> Rivals(string id, LineSource source)
        {
            // Asked of every test of a line for every suite of a repository, and of nearly all of them the answer is none or what is stored.
            var saidBy = File.SaidBy(source).By;
            if (!IsRenamed(id))
                return !saidBy.TryGetValue(id, out var its) ? [] : Suite is not null && its.Contains(Suite) ? [.. its.Where(suite => suite != Suite)] : its;
            return [.. Renames(id).Prepend(id).SelectMany(one => saidBy.GetValueOrDefault(one) ?? []).Distinct(StringComparer.Ordinal).Where(suite => suite != Suite)];
        }

        /// <summary>
        /// Whether this project was in a line, were there no other suite that says it had its tests. One made since, whose few tests have the names of some of
        /// another's, was not: each copy on the line is one of those that say so. It was where a test of its is that nobody else had. And if it was there when their
        /// suites were found, it was where there is a copy more of most of its tests there than those that can have been on the line explain, or where the line is as good as its whole run.
        /// </summary>
        private bool HadAPlaceIn(HistoryRoster roster, IReadOnlyList<string> absent, LineSource source)
        {
            var (content, ids, held) = (ContentOf(roster, source), Said(source).Ids, File.TimesHeld(roster));
            var ours = held.Keys.Where(id => ids.Contains(content.Now(id))).ToList();
            return ours.Exists(id => Rivals(id, source).Count == 0)
                || (ours.Count >= Math.Max(held.Count, Known(source).Most) * NearlyAll || ours.Count(id => held[id] > CopiesOf(Rivals(id, source).Except(absent), roster, source)) * 2 > ours.Count)
                    && ours.SelectMany(id => Rivals(id, source)).Distinct(StringComparer.Ordinal).All(suite => CameWith(suite, source));
        }

        /// <summary>
        /// How many copies of a test on a line some suites that had it account for: one for each leg of the job of each, which is how often most of what that
        /// suite alone had is there, or on the lines that hold some of that where this one, of a few tests, does not.
        /// </summary>
        private int CopiesOf(IEnumerable<string> suites, HistoryRoster roster, LineSource source) =>
            suites.Sum(suite => LegsOn(roster, source).TryGetValue(suite, out var legs) ? legs : MostLegsOf(suite, source));

        /// <summary>
        /// The legs each other suite has on a line, by how often what that one alone had is there; none for one that had nothing alone there. Of all of them at once: a repository of twenty projects
        /// asks for each on every line.
        /// </summary>
        private Dictionary<string, int> LegsOn(HistoryRoster roster, LineSource source)
        {
            if (_legsOn.TryGetValue(roster.Hash, out var legs))
                return legs;
            var (content, ids) = (ContentOf(roster, source), Said(source).Ids);
            var times = new Dictionary<string, List<int>>(StringComparer.Ordinal);
            foreach (var (id, held) in File.TimesHeld(roster))
                if (Rivals(id, source) is [var only] && !ids.Contains(content.Now(id)))
                    (times.TryGetValue(only, out var its) ? its : times[only] = []).Add(held);
            return _legsOn[roster.Hash] = times.ToDictionary(of => of.Key, of => TimesOver(of.Value), StringComparer.Ordinal);
        }

        private int MostLegsOf(string suite, LineSource source)
        {
            if (_mostLegs is null)
            {
                _mostLegs = new Dictionary<string, int>(StringComparer.Ordinal);
                foreach (var roster in _unnamed.Entries.Select(e => e.RosterFromBefore).OfType<string>().Distinct(StringComparer.Ordinal).Select(File.Roster).OfType<HistoryRoster>())
                    foreach (var (its, legs) in LegsOn(roster, source))
                        _mostLegs[its] = Math.Max(legs, _mostLegs.GetValueOrDefault(its));
            }
            return _mostLegs.GetValueOrDefault(suite, 1);
        }

        /// <summary>
        /// Whether this project can have been there when the suite of another with the same tests was found, so that a run from before may be of either. It was
        /// if its own first run in the file is not behind the other's, or is of one commit with it, as where one commit upgraded both. And by the runs without a suite that hold just its
        /// tests (<see cref="HoldsJustItsOwn"/>): if one stands behind the other's first on that branch, or the other ran elsewhere then (<see cref="RanElsewhere"/>); if two of them were of one
        /// commit; or if several are nowhere near a whole run of the other's, as a small project's are not of a larger one that has all of its tests. If none of these, it was copied from the
        /// other since, and none is its.
        /// </summary>
        private bool CameWith(string suite, LineSource source)
        {
            if (_cameWith.TryGetValue(suite, out var came))
                return came;
            var lines = File._lines[suite];
            // The first runs of a suite that was pruned are not there to be asked.
            if (!File.Pruned.Any(left => left.Suite == suite))
            {
                var (theirs, ours) = (First(lines), First(_own));
                var commit = ours < 0 ? _run.Commit : File.LineAt(SuiteKey(Suite), _own, ours, source)?.Commit;
                if (ours >= 0 && _own.Entries[ours].Line < lines.Entries[theirs].Line || commit is null || commit == File.LineAt(suite, lines, theirs, source)?.Commit)
                    return _cameWith[suite] = true;
            }
            var alike = Enumerable.Range(0, _unnamed.Entries.Count).Where(place => MayBeOurs(_unnamed.Entries[place]) && !_unnamed.Repeats.Contains(place)
                && HoldsJustItsOwn(_unnamed.Entries[place], suite, source)).Select(place => _unnamed.Entries[place]).ToList();
            return _cameWith[suite] = alike.Exists(run => RanElsewhere(suite, run, File.Roster(run.RosterFromBefore!)!, source) || First(lines, run.Stream) is >= 0 and var first && run.Line > lines.Entries[first].Line)
                || alike.Count > 1 && Said(source).Ids.Count < File.SaidBy(source).TimesSaid[suite] * NearlyAll
                || alike.Where(run => run.Commit is not null).GroupBy(run => (run.Stream, run.Commit)).Any(runs => runs.Select(run => HistoryRunBuilder.CiRunOf(run.Id!)).Distinct(StringComparer.Ordinal).Count() > 1);

            static int First(HistorySuiteLines of, string? stream = null) =>
                Enumerable.Range(0, of.Entries.Count).FirstOrDefault(place => (stream is null || of.Entries[place].Stream == stream) && !of.Repeats.Contains(place), -1);
        }

        /// <summary>
        /// Whether a line holds nearly all of this project's tests and nearly nothing else. Of a line of several projects, with one that has the same tests (<paramref name="besides"/>), it is that
        /// where the rest is known to have been a third's, which had none of these: then they are not that other's either, whose further tests are not there.
        /// </summary>
        private bool HoldsJustItsOwn(HistoryRunEntry entry, string besides, LineSource source)
        {
            if (File.Roster(entry.RosterFromBefore!) is not { } roster)
                return false;
            var (content, ids) = (ContentOf(roster, source), Said(source).Ids);
            if (AreNearlyAllIn(content.Ids, ids) && AreNearlyAllIn(ids, content.Ids))
                return true;
            var ours = File.TimesHeld(roster).Keys.Count(id => ids.Contains(content.Now(id)));
            var others = File.TimesHeld(roster).Keys.Count(id => !ids.Contains(content.Now(id)) && !Rivals(id, source).Any(suite => suite != besides && !File.RanUnderItsName(suite, entry)));
            return ours >= ids.Count * NearlyAll && ours >= (ours + others) * NearlyAll;
        }

        /// <summary>
        /// Whether another suite has as good a claim to a run as this one: it had as many of its scenarios, and they are as large a part of what it had, or not much
        /// smaller a one. A run of two tests that both had is a small project's whose tests those are, before it is one of a large project, of which it was a few.
        /// </summary>
        private bool HasAsGoodAClaim(KeyValuePair<string, (int All, int Ours)> claim, Look look, LineSource source) =>
            claim.Value.All >= look.Ours && (long)claim.Value.All * 2 * Math.Max(1, Known(source).Most) > (long)look.Ours * File.SaidBy(source).TimesSaid[claim.Key];

        /// <summary>Whether another suite has as good a claim to a run of one project as this one.</summary>
        private bool IsClaimed(HistoryRoster roster, LineSource source) => LookAt(roster, source) is var look && look.Claims.Any(claim => HasAsGoodAClaim(claim, look, source));

        /// <summary>
        /// The other suites that may have been on a line. Each says which tests it had, and a line it was on holds them: most of those that are none of this
        /// project's; or, of a suite that had none, as good a claim as this one's. A line that holds a few of them says nothing, as two projects have a test of one
        /// name, and one that this project has deleted since is one more.
        /// </summary>
        private HashSet<string> OthersOn(Look look, LineSource source)
        {
            var said = File.SaidBy(source).TimesSaid;
            _shared ??= Said(source).Were.Keys.SelectMany(id => OthersThatHad(id, source)).GroupBy(suite => suite, StringComparer.Ordinal).ToDictionary(suite => suite.Key, suite => suite.Count(), StringComparer.Ordinal);
            return look.Claims.Where(claim => claim.Value is var (all, ours) && (all - ours) * 2 > said[claim.Key] - _shared.GetValueOrDefault(claim.Key) && all > ours || HasAsGoodAClaim(claim, look, source))
                .Select(claim => claim.Key).ToHashSet(StringComparer.Ordinal);
        }

        /// <summary>
        /// Whether the suite had its name when a run without one was recorded, so that the run is another project's: a later one of its own on the branch holds a test
        /// of that run and stands before the first that says what its ids were, and a Kronikol from before suites were found had its name, in that run or in an
        /// earlier one. A project that always had one says that its ids were others once it gets its first project reference, as such a Kronikol would find none
        /// from then on. And one that a runner of its own named in between has its history from there on.
        /// </summary>
        private bool HadItsNameThen(HistoryRunEntry entry, LineSource source)
        {
            _saidFrom ??= File.Pruned.Any(left => left.Suite == Suite && left.Aliases.Count > 0) ? 0
                : _own.Entries.FindIndex(e => e.HasAliases) is >= 0 and var first ? _own.Entries[first].Line : int.MaxValue;
            if (!_namedFrom.TryGetValue(entry.Stream, out var named))
                _namedFrom[entry.Stream] = named = _own.Entries.FindIndex(e => e.IsNamedFromBefore == true && e.Stream == entry.Stream) is >= 0 and var place ? _own.Entries[place].Line : int.MaxValue;
            return named < _saidFrom && _own.Entries.Exists(own => own.IsNamedFromBefore is not null && own.Line >= named && own.Line > entry.Line && own.Line < _saidFrom && own.Stream == entry.Stream
                && own.Roster is { } hash && File.Roster(hash) is not null && ContentOf(hash, source).Ids.Overlaps(ContentOf(entry.RosterFromBefore!, source).Ids));
        }

        /// <summary>
        /// Whether a line that holds more than this project's tests is of a commit that another run of CI holds more of them for, or as many and less else: then the project ran
        /// there, in a workflow of its own, and the line is another project's, which has some of its names or all of them.
        /// </summary>
        private bool RanBeside(HistoryRunEntry entry, HistoryRoster roster, LineSource source)
        {
            if (entry.Commit is null || LookAt(roster, source) is var look && look.Known >= look.Tests * NearlyAll)
                return false;
            return BesideOnTheCommit(entry).Select(its => LookAt(its, source)).Any(its => its.Ours > look.Ours || its.Ours == look.Ours && its.Tests < look.Tests);
        }

        /// <summary>What the runs without a suite hold that are of a line's commit and of another run of CI.</summary>
        private IEnumerable<HistoryRoster> BesideOnTheCommit(HistoryRunEntry entry)
        {
            _ofCommit ??= _unnamed.Entries.Where((e, place) => e is { Commit: not null, RosterFromBefore: not null, Id: not null } && !_unnamed.Repeats.Contains(place)).ToLookup(e => (e.Stream, e.Commit!));
            return entry.Commit is not { } commit ? [] : _ofCommit[(entry.Stream, commit)].Where(other => HistoryRunBuilder.CiRunOf(other.Id!) != HistoryRunBuilder.CiRunOf(entry.Id!))
                .Select(other => File.Roster(other.RosterFromBefore!)).OfType<HistoryRoster>();
        }

        /// <summary>
        /// Whether this suite ran under its name on the commit of a line without one, in this run or in one of its lines. None of its runs of that commit is without a suite then, so the line is
        /// another project's, whatever names the two have in common. But for a line that holds just what this project has: where the version of a package floats, one commit has runs of both kinds.
        /// </summary>
        private bool HadItsNameThere(HistoryRunEntry entry, HistoryRoster roster, LineSource source) =>
            (entry.Commit is not null && entry.Commit == _run.Commit && _run.Aliases is { Count: > 0 } || File.RanUnderItsName(SuiteKey(Suite), entry))
            && !(ContentOf(roster, source).Ids is var held && AreNearlyAllIn(held, Said(source).Ids) && AreNearlyAllIn(Said(source).Ids, held));

        /// <summary>
        /// Whether another suite ran under its name in the run of CI that a line without one is of, or on its commit, so that it was not on the line. Again but for a line of the commit alone that
        /// holds just what that suite had.
        /// </summary>
        private bool RanElsewhere(string suite, HistoryRunEntry entry, HistoryRoster roster, LineSource source) =>
            File.RanUnderItsName(suite, entry, inThatRun: true) || File.RanUnderItsName(suite, entry)
                && !(File.HadBy(roster, source).GetValueOrDefault(suite) is var had && had >= File.TimesHeld(roster).Count * NearlyAll && had >= File.SaidBy(source).TimesSaid[suite] * NearlyAll);

        /// <summary>
        /// The suites that had tests of a line and were elsewhere: under their names (<see cref="RanElsewhere"/>), or without one in another run of CI on that commit, which holds more of their tests.
        /// </summary>
        private IReadOnlyList<string> AbsentFrom(HistoryRunEntry entry, HistoryRoster roster, LineSource source) =>
            [.. File.HadBy(roster, source).Where(claim => RanElsewhere(claim.Key, entry, roster, source) || BesideOnTheCommit(entry).Any(its => File.HadBy(its, source).GetValueOrDefault(claim.Key) > claim.Value))
                .Select(claim => claim.Key).Order(StringComparer.Ordinal)];


        /// <summary>What there is to know of a roster before it is asked whose each test is.</summary>
        /// <param name="Tests">How many tests it holds.</param>
        /// <param name="Ours">How many of them this project's scenarios had the ids of.</param>
        /// <param name="Known">How many are known to be this project's, those it no longer has among them.</param>
        /// <param name="Claims">For each other suite whose own runs say that it had some of them, how many, and how many of those are ours too.</param>
        private sealed record Look(int Tests, int Ours, int Known, Dictionary<string, (int All, int Ours)> Claims);

        private Look LookAt(HistoryRoster roster, LineSource source)
        {
            if (_looks.TryGetValue(roster.Hash, out var look))
                return look;
            var (content, ids, known) = (ContentOf(roster, source), Said(source).Ids, Known(source).Ids);
            var (tests, ours, familiar) = (0, 0, 0);
            var claims = new Dictionary<string, (int All, int Ours)>(StringComparer.Ordinal);
            foreach (var id in File.TimesHeld(roster).Keys)
            {
                var now = content.Now(id);
                var isOurs = ids.Contains(now);
                tests++;
                if (isOurs) ours++;
                if (known.Contains(now)) familiar++;
                foreach (var suite in OthersThatHad(id, source))
                {
                    var (all, both) = claims.GetValueOrDefault(suite);
                    claims[suite] = (all + 1, both + (isOurs ? 1 : 0));
                }
            }
            return _looks[roster.Hash] = new Look(tests, ours, familiar, claims);
        }

        /// <summary>
        /// What of a line, perhaps of several projects, is this one's; null when it is another's. It is told by holding most of the project's
        /// scenarios, or nearly nothing but some of them.
        ///
        /// <para>A line can hold a test more than once. Each leg of a job runs it, on another system or framework, a test with rows of one name has
        /// one for each, and another project may have a test of that name. The copies are this project's where no other suite says that it had
        /// the test, and either most of its tests are there that many times over, so that these are its legs, or everything in the line is
        /// this project's, or accounted for by another suite's word and the test has several rows still. They are read as a line with a suite is. Otherwise
        /// nothing says which copy is whose, and what they do not agree on is not known.</para>
        /// </summary>
        private Part? PartOfSeveral(HistoryRoster roster, IReadOnlyList<string> absent, LineSource source)
        {
            var (look, content, ids, known, held) = (LookAt(roster, source), ContentOf(roster, source), Said(source).Ids, Known(source), File.TimesHeld(roster));
            // A project that has not said yet what its ids were may be one made since.
            if (look.Ours * 2 <= known.Most && (look.Tests == 0 || look.Known < look.Tests * NearlyAll) || (_isUnrivalled || !File.SaysIds(SuiteKey(Suite))) && !HadAPlaceIn(roster, absent, source))
                return null;

            // A suite that ran elsewhere has no claim to a line that holds just this project's tests, each no more often than it has them. To any other it keeps it: what else is there, or is there
            // once more, may be of a project nobody has heard of yet, which has these names too, and whose results would be read for this one's.
            if (absent.Count > 0 && !(AreNearlyAllIn(ids, content.Ids) && AreNearlyAllIn(content.Ids, ids) && held.All(test => test.Value <= RowsOf(content.Now(test.Key)))))
                absent = [];
            if (absent.Count > 0)
                look = look with { Claims = look.Claims.Where(claim => !absent.Contains(claim.Key)).ToDictionary(StringComparer.Ordinal) };
            IReadOnlyList<string> WhoElseHad(string id) => absent.Count == 0 ? OthersThatHad(id, source) : [.. OthersThatHad(id, source).Except(absent)];

            var legs = TimesOver([.. held.Where(test => ids.Contains(content.Now(test.Key)) && WhoElseHad(test.Key).Count == 0).Select(test => test.Value / RowsOf(content.Now(test.Key)))]);
            bool IsMore(string id) => held[id] > legs * RowsOf(content.Now(id));

            // And whoever had one of this project's tests was, if that is there more often than this project explains.
            var others = OthersOn(look, source);
            others.UnionWith(held.Keys.Where(id => ids.Contains(content.Now(id)) && IsMore(id)).SelectMany(WhoElseHad));
            bool IsClaimed(string id) => others.Count > 0 && WhoElseHad(id).Any(others.Contains);
            var isAccountedFor = held.Keys.All(id => known.Ids.Contains(content.Now(id)) || IsClaimed(id));
            // One more than there is now is a row taken away since. Beside another project it is that only of a test with several rows still: of any other it may
            // be that project's, which has it no more and so does not say that it had.
            bool IsOurs(string id) => !IsClaimed(id) && (!IsMore(id) || isAccountedFor && (others.Count == 0 || RowsOf(content.Now(id)) > 1));
            bool MayHoldOurs(string id) => IsMore(id) && held[id] > CopiesOf(WhoElseHad(id).Where(others.Contains), roster, source);

            var positionsOf = new Dictionary<string, List<int>>(StringComparer.Ordinal);
            for (var i = 0; i < roster.Count; i++)
                if (ids.Contains(content.Now(roster.Ids[i])))
                    (positionsOf.TryGetValue(roster.Ids[i], out var its) ? its : positionsOf[roster.Ids[i]] = []).Add(i);

            var taken = new SortedDictionary<int, int[]?>();
            foreach (var (id, its) in positionsOf)
            {
                if (IsOurs(id))
                    its.ForEach(i => taken[i] = null);
                else if (MayHoldOurs(id))
                    foreach (var i in its.Take(Math.Max(1, _holders?.GetValueOrDefault(content.Now(id), 1) ?? 1)))
                        taken[i] = [.. its];
                else
                    its.ForEach(i => taken[i] = []);
            }
            if (taken.Count > 0 && taken.Values.All(candidates => candidates is []))
                return null;
            var positions = taken.Keys.ToArray();
            return new Part(As(roster, positions, content), positions, positions.Length == roster.Count && taken.Values.All(candidates => candidates is null), [.. taken.Values]);
        }

        /// <summary>
        /// How many times over some tests are there: the legs of the job. Nearly all of them, or most where those are more than a few: a leg may leave some out, and
        /// two tests of three can be what another project of the job has too.
        /// </summary>
        private static int TimesOver(IReadOnlyCollection<int> times)
        {
            var legs = 1;
            while (times.Count(held => held > legs) is > 0 and var more && (more >= times.Count * NearlyAll || more > Few && more * 2 > times.Count))
                legs++;
            return legs;
        }

        /// <summary>How many rows of its name a scenario has on one leg of this run, which holds each leg's where it was folded.</summary>
        private int RowsOf(string id) => Math.Max(1, (_holders?.GetValueOrDefault(id, 1) ?? 1) / (_legs ??= _holders is { Count: > 0 } ? TimesOver(_holders.Values) : 1));

        /// <summary>
        /// What a run that has no suite reads of a line without one. All of it, unless the runs of a suite found since say that a scenario of it was theirs: then
        /// another project was in the line, and a scenario that this one had no more nobody says was its. So what is read is what is known to be this
        /// run's project's (<see cref="Ours"/>), and nothing where that is nothing.
        /// </summary>
        private HistoryRun? WithoutOthers(HistoryRun run, LineSource source)
        {
            if (File.Roster(run.RosterHash) is not { } roster || !HoldsAnothers(roster, source))
                return run;
            var positions = Enumerable.Range(0, roster.Count).Where(i => IsThisRuns(roster.Ids[i], source) || Ours(source).Contains(roster.Ids[i]) || IsRenamed(roster.Ids[i]) && Renames(roster.Ids[i]).Any(Ours(source).Contains)).ToArray();
            if (positions.Length == 0)
                return null;
            return run.Keeping(positions) with { RosterHash = As(roster, positions, new Content(roster, new Dictionary<string, string>())).Hash, RecordedRoster = run.RosterHash };
        }

        /// <summary>Whether a scenario of a suite that is not this run's own project is on a line, and not in this run.</summary>
        private bool HoldsAnothers(HistoryRoster roster, LineSource source) =>
            _holdsAnothers.TryGetValue(roster.Hash, out var holds) ? holds : _holdsAnothers[roster.Hash] = File.TimesHeld(roster).Keys.Any(id => OthersThatHad(id, source).Count > 0 && !IsThisRuns(id, source));

        /// <summary>Whether this run holds a scenario, under the name it had or the one it has, or its own project had it.</summary>
        private bool IsThisRuns(string id, LineSource source) =>
            _holders!.ContainsKey(id) || IsRenamed(id) && Renames(id).Any(_holders.ContainsKey) || OthersThatHad(id, source).Any(OwnProjects(source).Contains);

        /// <summary>The scenarios of the lines without a suite that no other project was in.</summary>
        private HashSet<string> Ours(LineSource source) => _ours ??= _own.Entries.Select(e => e.Roster).OfType<string>().Distinct(StringComparer.Ordinal).Select(File.Roster).OfType<HistoryRoster>()
            .Where(roster => !HoldsAnothers(roster, source)).SelectMany(roster => roster.Ids).ToHashSet(StringComparer.Ordinal);

        /// <summary>
        /// The suites that are this run's own project, whose suite was found on another branch, or before the upgrade was taken back: they had nearly all of its
        /// tests. Not one that has a run of its own beside a run of this project's, in one run of CI.
        /// </summary>
        private HashSet<string> OwnProjects(LineSource source) => _ownProjects ??= _holders!.Keys.SelectMany(id => OthersThatHad(id, source)).GroupBy(suite => suite, StringComparer.Ordinal)
            .Where(suite => suite.Count() >= _holders.Count * NearlyAll && !RanBeside(suite.Key)).Select(suite => suite.Key).ToHashSet(StringComparer.Ordinal);

        private bool RanBeside(string suite)
        {
            var runs = File._lines[suite].Entries.Select(e => e.Id).OfType<string>().ToHashSet(StringComparer.Ordinal);
            return runs.Any(_run.IsRecordedAs)
                   || _own.Entries.Exists(e => e is { Id: { } id, Roster: { } hash } && runs.Contains(id) && File.Roster(hash) is { } roster && _holders!.Keys.Count(File.TimesHeld(roster).ContainsKey) * 2 > _holders.Count);
        }
    }

    // Asked by the reading of every suite of a repository, so they are kept with the file and not with each reading.
    private (Dictionary<string, List<string>> By, Dictionary<string, int> TimesSaid, int Lines)? _saidBy;
    private readonly Dictionary<string, Dictionary<string, int>> _timesHeld = new(StringComparer.Ordinal);

    /// <summary>The suites whose runs say that a scenario of theirs had an id before their suite was found, by the id; and how many such ids each has.</summary>
    private (Dictionary<string, List<string>> By, Dictionary<string, int> TimesSaid) SaidBy(LineSource source)
    {
        // A ledger that is held open gets lines while it is asked.
        var lines = _lines.Values.Sum(suite => suite.Entries.Count);
        if (_saidBy is { } known && known.Lines == lines)
            return (known.By, known.TimesSaid);
        var (by, timesSaid) = (new Dictionary<string, List<string>>(StringComparer.Ordinal), new Dictionary<string, int>(StringComparer.Ordinal));
        foreach (var suite in _lines.Keys.Where(key => key != SuiteKey(null)))
            foreach (var id in LinesThatSay(suite, source).SelectMany(line => line.Aliases!.Keys).Distinct(StringComparer.Ordinal))
            {
                (by.TryGetValue(id, out var suites) ? suites : by[id] = []).Add(suite);
                timesSaid[suite] = timesSaid.GetValueOrDefault(suite) + 1;
            }
        _saidBy = (by, timesSaid, lines);
        _hadBy.Clear();
        return (by, timesSaid);
    }

    private (HashSet<(string Suite, string Run)> InRun, HashSet<(string Suite, string Commit)> OnCommit, int Lines)? _ranAs;

    /// <summary>
    /// Whether a suite ran under its name in the run of CI a line without one is of, or on its commit, on a Kronikol that finds every project's: a commit has one version of a package, so no run of
    /// that suite's there is without its name.
    /// </summary>
    private bool RanUnderItsName(string suite, HistoryRunEntry entry, bool inThatRun = false)
    {
        var lines = _lines.Values.Sum(of => of.Entries.Count);
        if (_ranAs is not { } ran || ran.Lines != lines)
        {
            ran = ([], [], lines);
            foreach (var (name, of) in _lines)
                foreach (var its in of.Entries)
                    if (its is { IsNamedFromBefore: false, Id: { } id })
                    {
                        ran.InRun.Add((name, HistoryRunBuilder.CiRunOf(id)));
                        if (its.Commit is { } commit) ran.OnCommit.Add((name, commit));
                    }
            _ranAs = ran;
        }
        return entry.Id is { } run && ran.InRun.Contains((suite, HistoryRunBuilder.CiRunOf(run))) || !inThatRun && entry.Commit is { } on && ran.OnCommit.Contains((suite, on));
    }

    private readonly Dictionary<string, Dictionary<string, int>> _hadBy = new(StringComparer.Ordinal);

    /// <summary>How many of a roster's ids each suite says it had (<see cref="SaidBy"/>): asked for each line by the reading of every suite, and the same for all of them.</summary>
    private Dictionary<string, int> HadBy(HistoryRoster roster, LineSource source)
    {
        var saidBy = SaidBy(source).By;
        if (_hadBy.TryGetValue(roster.Hash, out var had))
            return had;
        had = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var id in TimesHeld(roster).Keys)
            if (saidBy.TryGetValue(id, out var suites))
                foreach (var suite in suites)
                    had[suite] = had.GetValueOrDefault(suite) + 1;
        return _hadBy[roster.Hash] = had;
    }

    /// <summary>How often a roster holds each of its ids.</summary>
    private Dictionary<string, int> TimesHeld(HistoryRoster roster)
    {
        if (_timesHeld.TryGetValue(roster.Hash, out var held))
            return held;
        held = new Dictionary<string, int>(roster.Count, StringComparer.Ordinal);
        foreach (var id in roster.Ids)
            held[id] = held.GetValueOrDefault(id) + 1;
        return _timesHeld[roster.Hash] = held;
    }
}
