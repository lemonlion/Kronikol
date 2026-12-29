namespace Kronikol.History;

/// <summary>
/// How a suite that is newly found reads the runs its project recorded while no suite was found (#194, plans/SUITE_OF_A_RUN_PLAN.md 5.2).
///
/// <para>The suite is the key of a ledger's lines and part of every scenario's id, so finding it moves both at once: the project's history
/// would begin again, and a failure the ledger has known for weeks would read as new. Nothing in the file is rewritten. What a run is given
/// to read is this ledger with those runs among its suite's own, where they stand in the file and under the ids their scenarios have now
/// (<see cref="For"/>), so every reader that asks for a suite's runs is answered with them.</para>
///
/// <para>A line without a suite may be any project's. It is taken for this one's when all of these hold: this run, or a line of its suite,
/// says what the scenarios' ids were (<see cref="HistoryRun.Aliases"/>, which a suite that always had a name never says of them); a
/// Kronikol from before suites were found wrote it; no line of the suite is of the same run; and it is told to be this project's by where
/// it was recorded or by the scenarios it holds (<see cref="Owner"/>).</para>
///
/// <para>A run that still has no suite, an ingest's or one of a project on an earlier package, reads the lines without one as it did, but for
/// the scenarios of the projects that have a suite of their own since (<see cref="FoundSuite.WithoutOthers"/>).</para>
/// </summary>
public sealed partial class HistoryLedger
{
    /// <summary>For the reading <see cref="For"/> makes of a ledger: the ledger as the file has it, and the suite it is read for.</summary>
    private FoundSuite? _found;

    /// <summary>How many rosters a reading had to be told apart from another project's: none, once the suite has a window of runs of its own.</summary>
    internal int PartsJudged => _found?.PartsJudged ?? 0;

    /// <summary>
    /// Whether a line with no suite was written by a Kronikol that did not find every project's suite. A later one's has none to find: an
    /// ingest's, an import's, or one of a runner Kronikol does not know.
    /// </summary>
    internal static bool IsFromBeforeSuitesWereFound(string? generator) => VersionOf(generator) is not { } version || version < HistoryFormat.SuitesFoundSince;

    /// <summary>
    /// Whether any part of a run was. What a later tool ingests has no suite either, and is one line with the run of a project on the earlier
    /// package, which names the Kronikol of the part that ended last; the oldest is named beside it where it is another.
    /// </summary>
    internal static bool IsFromBeforeSuitesWereFound(HistoryRun run) => IsFromBeforeSuitesWereFound(run.OldestGenerator ?? run.Generator);

    /// <summary>The numbered part of a Kronikol version (<c>5.17.0</c> of <c>5.17.0-beta.1+abc</c>), or null.</summary>
    private static System.Version? VersionOf(string? generator)
    {
        var end = 0;
        while (end < generator?.Length && (char.IsAsciiDigit(generator[end]) || generator[end] == '.'))
            end++;
        return System.Version.TryParse(generator.AsSpan(0, end), out var version) ? version : null;
    }

    /// <summary>
    /// This ledger as <paramref name="run"/> reads it: with the runs its project recorded while its suite was not found among its suite's, or,
    /// where it still has none, without what is another project's. The ledger itself where there is neither, which is every ledger that was
    /// always written with a suite, or where nothing says what the scenarios' ids were.
    /// </summary>
    /// <param name="run">The run.</param>
    /// <param name="roster">Its roster; the ledger's own of that hash when null.</param>
    /// <param name="aliases">The renames in the file beside the ledger.</param>
    /// <param name="threshold">The share of the previous whole run's scenarios a run may lack and be whole: those runs are judged again.</param>
    internal HistoryLedger For(HistoryRun run, HistoryRoster? roster = null, HistoryAliases? aliases = null, double threshold = 0.10)
    {
        if (_found is { } found)
            return string.Equals(found.Suite, run.Suite, StringComparison.Ordinal) ? this : found.File.For(run, roster, aliases, threshold);
        if (!_lines.TryGetValue(SuiteKey(null), out var unnamed))
            return this;
        var own = _lines.GetValueOrDefault(SuiteKey(run.Suite)) ?? new HistorySuiteLines();
        roster ??= Roster(run.RosterHash);
        if (run.Suite is null)
        {
            if (roster is null || !_lines.Keys.Any(suite => suite != SuiteKey(null) && SaysIds(suite)))
                return this;
            unnamed = new HistorySuiteLines { RulesWindow = own.RulesWindow };
        }
        else if (!unnamed.Entries.Exists(e => e.RosterFromBefore is not null) || run.Aliases is not { Count: > 0 } && !SaysIds(run.Suite))
            return this;

        found = new FoundSuite(this, run.Suite, run, roster, aliases, threshold, own, unnamed);
        var lines = new Dictionary<string, HistorySuiteLines>(_lines, StringComparer.Ordinal) { [SuiteKey(run.Suite)] = found.Lines };
        return new HistoryLedger(Version, Generator, _rosters, _runs, Stats, _shapes, lines) { Known = Known, Dropped = Dropped, Held = Held, Window = Window, Pruned = Pruned, _found = found };
    }

    /// <summary>Whether a suite's scenarios had other ids once: a line of it says so, or did before a prune took it out.</summary>
    private bool SaysIds(string suite) => _lines.TryGetValue(suite, out var lines) && lines.Entries.Exists(e => e.HasAliases) || Pruned.Any(left => left.Suite == suite && left.Aliases.Count > 0);

    /// <summary>
    /// The line a suite's history begins with on a branch: its oldest run there, where a prune took some of its runs out, so that no run without a suite is read
    /// in front of a hole. The file's first where none was. Where two branches of the repository were pruned, the later.
    /// </summary>
    private int BeginningOf(string? suite, string stream)
    {
        var from = Pruned.Where(left => string.Equals(left.Suite, suite, StringComparison.Ordinal)).Select(left => left.From.GetValueOrDefault(stream)).OfType<string>().ToHashSet(StringComparer.Ordinal);
        if (from.Count == 0)
            return 0;
        // A tool that does not know the line can have taken more of them since: then it begins with what is left.
        var own = _lines.TryGetValue(SuiteKey(suite), out var lines) ? lines.Entries.FindAll(e => string.Equals(e.Stream, stream, StringComparison.Ordinal)) : [];
        var kept = own.FindAll(e => e.Id is { } id && from.Contains(id));
        return kept.Count > 0 ? kept.Max(e => e.Line) : own.Count > 0 ? own.Min(e => e.Line) : int.MaxValue;
    }

    /// <summary>
    /// Whether a project that has no suite may have a test with an id: a run without one holds it, and is no run of a suite that says it had the id, or holds it
    /// more often than the one suite it is a run of has the test.
    /// </summary>
    internal bool IsOneWithoutASuite(string id, HistoryAliases? aliases)
    {
        if (!_lines.TryGetValue(SuiteKey(null), out var unnamed))
            return false;
        var suites = Suites.OfType<string>().Where(suite => LinesThatSay(suite).Any(line => line.Aliases!.ContainsKey(id)))
            .Select(suite => For(LatestRun(suite)!, aliases: aliases)._found).OfType<FoundSuite>().ToList();
        return Enumerable.Range(0, unnamed.Entries.Count).Any(place => !unnamed.Repeats.Contains(place) && unnamed.Entries[place].Roster is { } hash && Roster(hash) is { } roster
            && TimesHeld(roster).TryGetValue(id, out var times) && suites.Select(suite => suite.TimesTaken(unnamed.Entries[place], id)).OfType<int>().ToList() is var taken
            && (taken.Count == 0 || taken.Count == 1 && taken[0] < times));
    }

    /// <summary>
    /// A run of this ledger with whether it was partial as the runs after it are told: of one its project recorded without a suite that was said
    /// against the run in front of it, which may have been of more projects (<see cref="FoundSuite.Judge"/>).
    /// </summary>
    internal HistoryRun Judged(HistoryRun run) => run.RecordedRoster is null ? run : PriorRuns(run, run.Stream, new HistoryAnalysisOptions().Window, andItself: true)[^1];

    /// <summary>Whether this is a reading for a suite whose project recorded every run in the file that has no suite.</summary>
    internal bool IsOneProjects => _found?.HasEveryRunFromBefore() == true;

    /// <summary>
    /// The runs that say what the ids of a run's scenarios were (<see cref="HistoryRun.Aliases"/>): the lines of its suite that do, however
    /// far back and on whichever branch, and the run itself. What an id was is the same whichever says it.
    /// </summary>
    internal IReadOnlyList<HistoryRun> RunsThatSay(HistoryRun run) => [.. LinesThatSay(run.Suite), run];

    /// <summary>
    /// Whether a scenario that the run this ledger is read for says had an id may have had it: a run of its project from before held it, or there is
    /// none left from before to ask. One of a project made since had not, whatever other project's test had its name.
    /// </summary>
    internal bool MayHaveHad(string id) => _found?.MayHaveHad(id) ?? true;

    /// <summary>What the lines of every suite say the ids of its scenarios were before (<see cref="HistoryRun.Aliases"/>), each with the one it has now.</summary>
    internal IReadOnlyList<(string Was, string Now, string? Suite)> EarlierIds() =>
        [.. Suites.SelectMany(suite => LinesThatSay(suite).SelectMany(line => line.Aliases!.Select(id => (id.Key, id.Value, suite)))).Distinct()];

    /// <summary>What says the ids a suite's scenarios had: its lines that do, behind what a prune left of those that did, as a run of no line.</summary>
    private List<HistoryRun> LinesThatSay(string? suite, LineSource? source = null)
    {
        var file = _found?.File ?? this;
        List<HistoryRun> saying = [.. file.Pruned.Where(left => left.Aliases.Count > 0 && string.Equals(left.Suite, suite, StringComparison.Ordinal)).Select(left => new HistoryRun
        {
            Id = "", Suite = suite, Partial = null, At = default, Branch = null, Commit = null, Provider = null, Url = null, Shards = 0, RosterHash = "", Results = "", Attempts = "", Aliases = left.Aliases
        })];
        saying.AddRange(file.LinesThatSay(suite, _ => true, source));
        return saying;
    }

    private List<HistoryRun> LinesThatSay(string? suite, Func<int, bool> isAsked, LineSource? source = null)
    {
        if (!_lines.TryGetValue(SuiteKey(suite), out var lines) || !lines.Entries.Exists(e => e.HasAliases))
            return [];
        source ??= new LineSource(this);
        lock (_gate)
            return [.. Enumerable.Range(0, lines.Entries.Count).Where(ordinal => lines.Entries[ordinal].HasAliases && isAsked(lines.Entries[ordinal].Line)).Select(ordinal => LineAt(SuiteKey(suite), lines, ordinal, source)).OfType<HistoryRun>()];
    }

    /// <summary>
    /// The line this ledger takes of a run: with only those of its bridges that the last <paramref name="window"/> runs of
    /// <paramref name="streams"/>, which it is read against, need (<see cref="HistoryBridges.ForWindow"/>), and only those of its scenarios'
    /// earlier ids that a run some reader still looks at was recorded under and no line of its suite says yet
    /// (<see cref="HistoryBridges.WithIdsFor"/>).
    /// </summary>
    internal HistoryRun LineOf(HistoryRun run, IEnumerable<string> streams, int window, HistoryAliases? renames)
    {
        if (run.Bridge is { Count: > 0 })
            run = HistoryBridges.ForWindow(run, RulesBefore(run, streams, window));
        return run.Aliases is { Count: > 0 }
            ? HistoryBridges.WithIdsFor(run, RostersStillRead(run.Suite, window), LinesThatSay(run.Suite).SelectMany(line => line.Aliases!.Keys).ToHashSet(StringComparer.Ordinal), renames)
            : run;
    }

    /// <summary>
    /// The rosters, as the file has them, of the last <paramref name="window"/> runs of each branch of a suite, those among them that another
    /// suite has as good a claim to: a line that did not say the ids it may have had there would leave them to the other.
    /// </summary>
    private List<HistoryRoster> RostersStillRead(string? suite, int window)
    {
        if (!_lines.TryGetValue(SuiteKey(suite), out var lines))
            return [];
        var places = _found?.Unrivalled().Latest(window) ?? lines.Latest(window, place => !lines.Repeats.Contains(place)).ToList();
        return [.. places.Select(place => lines.Entries[place].Roster).OfType<string>().Distinct(StringComparer.Ordinal).Select(Roster).OfType<HistoryRoster>()];
    }

    /// <summary>A suite's lines with those its project recorded with no suite among them; or the lines without a suite, for a run that has none.</summary>
    internal sealed partial class FoundSuite
    {
        private readonly HistoryRun _run;
        private readonly HistoryRoster? _roster;
        private readonly Dictionary<string, int>? _holders;
        private readonly HistoryAliases? _aliases;
        private readonly double _threshold;
        private readonly HistorySuiteLines _own;
        private readonly HistorySuiteLines _unnamed;

        /// <summary>For each line of <see cref="Lines"/>, whether it has no suite, and its place among the lines of its kind.</summary>
        private readonly List<(bool Unnamed, int Ordinal)> _from = [];

        private readonly Dictionary<(string Roster, Owner Owner, string Absent), Part?> _parts = [];
        private readonly Dictionary<string, Content> _contents = new(StringComparer.Ordinal);
        private readonly Dictionary<string, HistoryRoster> _rosters = new(StringComparer.Ordinal);
        private FoundSuite? _unrivalled;
        private readonly HashSet<string> _recorded;
        private readonly Dictionary<string, int> _begins = new(StringComparer.Ordinal);
        private (Dictionary<string, string> Were, HashSet<string> Ids)? _said;
        private bool? _isAlone;

        public FoundSuite(HistoryLedger file, string? suite, HistoryRun run, HistoryRoster? roster, HistoryAliases? aliases, double threshold, HistorySuiteLines own, HistorySuiteLines unnamed)
        {
            (File, Suite, _run, _roster, _aliases, _threshold, _own, _unnamed) = (file, suite, run, roster, aliases is { Mappings.Count: > 0 } ? aliases : null, threshold, own, unnamed);
            _holders = roster?.Ids.GroupBy(id => id, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
            Lines = new HistorySuiteLines { RulesWindow = unnamed.RulesWindow, Found = this };

            _recorded = own.Entries.Select(e => e.Id).OfType<string>().ToHashSet(StringComparer.Ordinal);
            for (int o = 0, u = 0; o < own.Entries.Count || u < unnamed.Entries.Count;)
            {
                if (u == unnamed.Entries.Count || o < own.Entries.Count && own.Entries[o].Line < unnamed.Entries[u].Line)
                {
                    Take(own, o++, unnamed: false);
                    continue;
                }
                if (MayBeOurs(unnamed.Entries[u]) && unnamed.Entries[u].Line >= BeginningOf(unnamed.Entries[u].Stream) && !unnamed.Repeats.Contains(u))
                    Take(unnamed, u, unnamed: true);
                u++;
            }
        }

        private int BeginningOf(string stream) => _begins.TryGetValue(stream, out var line) ? line : _begins[stream] = File.BeginningOf(Suite, stream);

        /// <summary>Whether a line without a suite is asked whose it is. One of a run the suite has a line of is another project's: on CI the projects of a job have one run id.</summary>
        private bool MayBeOurs(HistoryRunEntry entry) => entry is { RosterFromBefore: not null, Id: { } id } && !_recorded.Contains(id) && !_run.IsRecordedAs(id);

        private void Take(HistorySuiteLines from, int ordinal, bool unnamed)
        {
            var place = Lines.Entries.Count;
            Lines.Entries.Add(from.Entries[ordinal]);
            _from.Add((unnamed, ordinal));
            if (from.Ends.TryGetValue(ordinal, out var ended))
                Lines.Ends[place] = ended;
            if (from.Made.TryGetValue(ordinal, out var made))
                Lines.Made[place] = made;
            if (!unnamed && from.Repeats.Contains(ordinal))
                Lines.Repeats.Add(place);
        }

        /// <summary>The same reading were there no other suite with the same tests.</summary>
        public FoundSuite Unrivalled() => new(File, Suite, _run, _roster, _aliases, _threshold, _own, _unnamed) { _isUnrivalled = true };

        /// <summary>The ledger as the file has it.</summary>
        public HistoryLedger File { get; }

        /// <summary>The suite it is read for, or null.</summary>
        public string? Suite { get; }

        /// <summary>Both kinds of line, in the order of the file.</summary>
        public HistorySuiteLines Lines { get; }

        public int PartsJudged => _parts.Count;

        /// <summary>Whether the line at a place is a run of this project's.</summary>
        public bool IsAt(int place)
        {
            lock (File._gate)
                return IsRead(place, new LineSource(File));
        }

        /// <summary>Whether any line is the suite's own, or one without a suite is its project's.</summary>
        public bool HasLines()
        {
            lock (File._gate)
                return _own.Entries.Count > 0 || FromBefore().Any();
        }

        /// <summary>Whether a run with no suite that is the project's, or may as well be, held an id: where another project has the same tests, a quarantine of that id is of either's.</summary>
        public bool MayHaveHad(string id)
        {
            var reading = _unrivalled ??= Unrivalled();
            lock (File._gate)
                return reading.FromBefore().Any(place => File.Roster(Lines.Entries[place].RosterFromBefore!) is { } roster && File.TimesHeld(roster).ContainsKey(id));
        }

        /// <summary>
        /// The places of the project's runs with no suite, the newest first: two of them hold the same tests where one was renamed between them,
        /// and the name it has is the one it had last.
        /// </summary>
        private IEnumerable<int> FromBefore()
        {
            var source = new LineSource(File);
            return Enumerable.Range(0, _from.Count).Reverse().Where(place => _from[place].Unnamed && IsRead(place, source));
        }

        /// <summary>Whether every run with no suite in the file is this project's and next to nothing but its: then the file is one project's.</summary>
        public bool HasEveryRunFromBefore()
        {
            var source = new LineSource(File);
            lock (File._gate)
                return _isAlone ??= Suite is null
                    ? _own.Entries.TrueForAll(entry => entry.Roster is not { } hash || File.Roster(hash) is not { } roster || !HoldsAnothers(roster, source))
                    : Enumerable.Range(0, _unnamed.Entries.Count).Where(ordinal => !_unnamed.Repeats.Contains(ordinal)).Select(ordinal => _unnamed.Entries[ordinal]).All(entry =>
                        MayBeOurs(entry) && (OwnerOf(entry.Id, source) == Owner.Folder || File.Roster(entry.RosterFromBefore!) is { } roster && AreNearlyAllIn(Known(source).Ids, ContentOf(roster, source).Ids) && !HadItsNameThere(entry, roster, source)));
        }

        /// <summary>The same where a run of a few tests this project has too, recorded in another project's folder, is that one's.</summary>
        private bool IsAlone()
        {
            var source = new LineSource(File);
            return HasEveryRunFromBefore() && _unnamed.Entries.TrueForAll(entry => OwnerOf(entry.Id, source) != Owner.Another);
        }

        /// <summary>How many of the tests with an id on a line without a suite are this project's; null where the line is none of its, or does not say which are.</summary>
        public int? TimesTaken(HistoryRunEntry entry, string id)
        {
            var source = new LineSource(File);
            lock (File._gate)
                return MayBeOurs(entry) && PartOf(entry, source) is { } part ? part.TimesTaken(id, File.Roster(entry.RosterFromBefore!)!) : null;
        }

        /// <summary>The places of the last <paramref name="window"/> of the project's runs of each branch, whichever kind of line they are on.</summary>
        public List<int> Latest(int window)
        {
            var source = new LineSource(File);
            lock (File._gate)
                return [.. Lines.Latest(window, place => IsRead(place, source))];
        }

        /// <summary>Whether a line is a run of this project's: one of its suite, or one without a suite that is told to be its.</summary>
        private bool IsRead(int place, LineSource source) =>
            _from[place] is var (unnamed, ordinal) && unnamed ? PartOf(_unnamed.Entries[ordinal], source) is not null : !Lines.Repeats.Contains(place);

        /// <summary>
        /// The run on a line, and on one without a suite what of it is this project's, or this run's; null when that is nothing. Asked only of
        /// a line a reader would read, so a suite with a window of runs of its own judges none.
        /// </summary>
        public HistoryRun? Read(int place, LineSource source)
        {
            var (unnamed, ordinal) = _from[place];
            lock (File._gate)
            {
                if (!unnamed)
                {
                    var own = File.LineAt(SuiteKey(Suite), _own, ordinal, source);
                    return own is not null && Suite is null ? WithoutOthers(own, source) : own;
                }
                return PartOf(_unnamed.Entries[ordinal], source) is { } part && File.LineAt(SuiteKey(null), _unnamed, ordinal, source) is { } run ? part.Of(run, Suite) : null;
            }
        }

        /// <summary>A roster of a line without a suite as the suite would have written it: this reading's memory of it, never the file's.</summary>
        public HistoryRoster? Roster(string hash) => _rosters.GetValueOrDefault(hash);

        /// <summary>What the project's runs say the ids of its scenarios were, to the ids those have now; and these.</summary>
        private (Dictionary<string, string> Were, HashSet<string> Ids) Said(LineSource source)
        {
            if (_said is { } said)
                return said;
            var were = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var run in File.LinesThatSay(Suite, source).Append(_run))
                foreach (var (was, id) in run.Aliases ?? new Dictionary<string, string>())
                    were[was] = !IsRenamed(id) ? id : Renames(id).Prepend(id).LastOrDefault(now => _holders?.ContainsKey(now) == true) ?? Renames(id).LastOrDefault(id);
            _said = said = (were, were.Values.ToHashSet(StringComparer.Ordinal));
            return said;
        }

        /// <summary>Whether the file beside the ledger has a rename of an id: for all others there is nothing to follow, and there is one of each scenario.</summary>
        private bool IsRenamed(string id) => _aliases?.Mappings.ContainsKey(id) == true;

        /// <summary>The ids the file beside the ledger leads a renamed one to, one after the other.</summary>
        private IEnumerable<string> Renames(string id)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal) { id };
            while (_aliases!.Mappings.TryGetValue(id, out var next) && seen.Add(next))
                yield return id = next;
        }

        /// <summary>A roster recorded with no suite as this project reads it: what each of its ids is now, where that is another, and those ids, each once.</summary>
        private sealed class Content(HistoryRoster roster, Dictionary<string, string> changed)
        {
            private HashSet<string>? _ids;

            public string Now(string id) => changed.GetValueOrDefault(id, id);

            public HashSet<string> Ids => _ids ??= roster.Ids.Select(Now).ToHashSet(StringComparer.Ordinal);
        }

        /// <summary>
        /// The id each scenario of a roster has now. Which scenario had an id is said by the project's own runs. The file beside the ledger may
        /// lead the same id elsewhere: another project's rename does, and so does this one's where a new test has taken the name since. So a
        /// rename is followed for as long as it leads to a scenario of this project, and never to one the roster holds itself, by the id it had
        /// then or the one it has now: that position is the renamed scenario, and this one another.
        /// </summary>
        private Content ContentOf(HistoryRoster roster, LineSource source)
        {
            if (_contents.TryGetValue(roster.Hash, out var content))
                return content;
            var (were, ids) = Said(source);
            HashSet<string>? held = null;
            string Now(string id)
            {
                if (!IsRenamed(id))
                    return were.GetValueOrDefault(id, id);
                held ??= roster.Ids.Concat(roster.Ids.Select(one => were.GetValueOrDefault(one)).OfType<string>()).ToHashSet(StringComparer.Ordinal);
                var (its, last) = (were.GetValueOrDefault(id), id);
                foreach (var next in Renames(id))
                {
                    if (held.Contains(next))
                        return were.GetValueOrDefault(id, id);
                    last = next;
                    its = ids.Contains(next) ? next : were.GetValueOrDefault(next) ?? its;
                }
                return its ?? last;
            }

            var changed = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var id in File.TimesHeld(roster).Keys)
                if (Now(id) is var now && !string.Equals(now, id, StringComparison.Ordinal))
                    changed[id] = now;
            return _contents[roster.Hash] = new Content(roster, changed);
        }

        /// <summary>
        /// Whether each run recorded with no suite was partial was judged against the run in front of it, which may have been any project's.
        /// Where it may, they are judged again, in order (<paramref name="runs"/>, the oldest first), against the last whole run before each
        /// that is read. Where every one in the file is this project's, what was said of them stands, the host's
        /// own word included, but for one called partial that holds as many tests as the largest of them, which is judged again: a prune may have taken out the
        /// run of more projects that was in front of it.
        /// </summary>
        public void Judge(List<HistoryRun> runs, HistoryLedger reading)
        {
            if (Suite is not null && !runs.Exists(run => run.RecordedRoster is not null))
                return;
            var stands = IsAlone() && runs.TrueForAll(run => run.RecordedRoster is not { } hash || File.Roster(hash)?.Count == run.Results.Length)
                         && runs.FindLastIndex(run => run.RecordedRoster is not null) < (runs.FindIndex(run => run.RecordedRoster is null) is >= 0 and var first ? first : runs.Count);
            var most = runs.Count == 0 ? 0 : runs.Max(run => run.Results.Length);
            HistoryRoster? full = null;
            for (var i = 0; i < runs.Count; i++)
            {
                if (reading.Roster(runs[i].RosterHash) is not { } roster)
                    continue;
                var isFromBefore = runs[i].RecordedRoster is not null;
                if (stands ? isFromBefore && runs[i].Partial == true && runs[i].Results.Length >= most : isFromBefore || Suite is null)
                    runs[i] = runs[i] with { Partial = full is not null && full.Hash != roster.Hash && HistoryAnalyzer.IsPartial(roster, full, _threshold) };
                if (runs[i].Partial != true)
                    full = HistoryAnalyzer.TestsOf(runs[i].RecordedRoster is null && _aliases is not null ? _aliases.Apply(roster) : roster, runs[i]);
            }
        }

        /// <summary>
        /// The rules the last lines of each branch were fingerprinted under (<see cref="HistorySuiteLines.Rules"/>), of both kinds of line and as
        /// far back as a reader looks.
        /// </summary>
        public IReadOnlyList<(int Version, string? Hash)> Rules() =>
            [.. _own.Rules.Concat(Latest(Lines.RulesWindow).Where(place => _from[place].Unnamed && _unnamed.Made.ContainsKey(_from[place].Ordinal)).Select(place => _unnamed.Made[_from[place].Ordinal])).Distinct()];

        /// <summary>The consumer's patterns by their hash, whichever kind of line recorded them.</summary>
        public IReadOnlyList<HistoryShapeTemplate>? TemplatesOf(string hash) => _own.Templates.GetValueOrDefault(hash) ?? _unnamed.Templates.GetValueOrDefault(hash);

        private Part? PartOf(HistoryRunEntry entry, LineSource source)
        {
            if (entry.RosterFromBefore is not { } hash || File.Roster(hash) is not { } roster || OwnerOf(entry.Id, source) is var owner && owner == Owner.Another || HadItsNameThen(entry, source)
                || owner == Owner.Part && (HadItsNameThere(entry, roster, source) || RanBeside(entry, roster, source)))
                return null;
            var absent = owner == Owner.Part ? AbsentFrom(entry, roster, source) : [];
            var key = (hash, owner, string.Join('\n', absent));
            if (!_parts.TryGetValue(key, out var part))
                _parts[key] = part = PartOf(roster, owner, absent, source);
            return part;
        }

        /// <summary>What of a roster recorded with no suite is this project's; null when it is another's.</summary>
        private Part? PartOf(HistoryRoster roster, Owner owner, IReadOnlyList<string> absent, LineSource source)
        {
            if (owner == Owner.Part)
                return PartOfSeveral(roster, absent, source);
            var content = ContentOf(roster, source);
            if (owner == Owner.Scenarios && !(IsLikeIt(content.Ids, Known(source)) && !IsClaimed(roster, source)))
                return null;
            var all = Enumerable.Range(0, roster.Count).ToArray();
            return new Part(As(roster, all, content), all, Whole: true, [.. all.Select(_ => (int[]?)null)]);
        }

        /// <summary>The scenarios at some positions of a roster under the ids they have now: this reading's memory of it.</summary>
        private HistoryRoster As(HistoryRoster roster, IReadOnlyList<int> positions, Content content)
        {
            var its = HistoryRoster.Create(Suite, positions.Select(i => new HistoryRosterEntry(content.Now(roster.Ids[i]), roster.Names[i], roster.Features[i], roster.Sources[i])).ToArray());
            _rosters.TryAdd(its.Hash, its);
            return its;
        }

        /// <summary>One suite's part of a roster recorded with none: its positions, and for each the ones it may be instead, or none where that is not known.</summary>
        private sealed record Part(HistoryRoster Roster, IReadOnlyList<int> Positions, bool Whole, IReadOnlyList<int[]?> Candidates)
        {
            /// <summary>How many tests with an id in the roster are the suite's; none where the line does not say which are.</summary>
            public int TimesTaken(string id, HistoryRoster recorded) => Enumerable.Range(0, Positions.Count).Count(i => Candidates[i] is null && recorded.Ids[Positions[i]] == id);

            /// <summary>
            /// The part of <paramref name="run"/> that is the suite's. Where the line does not say which of several projects' results a
            /// position is, the result is read when they all agree, and is unknown when they do not. What else the line says of such a
            /// position is left out, being one project's.
            /// </summary>
            public HistoryRun Of(HistoryRun run, string? suite)
            {
                Dictionary<int, char>? unsure = null;
                for (var i = 0; i < Positions.Count; i++)
                    if (Candidates[i] is { } all)
                        (unsure ??= [])[i] = all.Length > 0 && all.All(p => run.ResultAt(p) == run.ResultAt(all[0])) ? run.ResultAt(all[0]) : HistoryFormat.Unknown;
                return (Whole ? run : run.Keeping(Positions, unsure)) with { Suite = suite, RosterHash = Roster.Hash, RecordedRoster = run.RosterHash };
            }
        }
    }
}
