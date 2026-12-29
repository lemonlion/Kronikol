using System.Text;

namespace Kronikol.History;

/// <summary>
/// Writes a ledger again with the lines of the larger form written in the smaller one (plans/HISTORY_SIZE_PLAN.md 5.2), for the
/// suites that may have it: what <c>compact</c> does, and what a ledger held to a size does before it drops anything. A line
/// that cannot be said smaller, one that says more than this build knows, and every line of another suite, is copied as it is.
/// What no line names any more, an old shapes line most of all, is left for <see cref="HistoryLedgerCut"/> to take out.
/// </summary>
internal static class HistoryLedgerConversion
{
    /// <summary>What the first look at a ledger finds, for the lines written on the second.</summary>
    private sealed class Found
    {
        public readonly HistoryKnown Known = new();
        public readonly HashSet<string> Described = new(StringComparer.Ordinal);
        public readonly Dictionary<string, HistoryShapes> Shapes = new(StringComparer.Ordinal);

        /// <summary>The roster of each hash as its last line has it, which is the one a reader takes.</summary>
        public readonly Dictionary<string, HistoryRoster> Rosters = new(StringComparer.Ordinal);

        /// <summary>The line of every run, the first where a run has two, in order: where it stands, whose it is and what roster it names.</summary>
        public readonly List<(long At, string Suite, string Stream, string Roster)> Runs = [];

        /// <summary>Where the other lines of a run stand, which no reader takes for one: left as they are, for the cut to take out.</summary>
        public readonly HashSet<long> Repeats = [];

        private readonly HashSet<(string Suite, string Id)> _seen = [];

        /// <summary>By suite, whether its newest run is in the smaller form, so its own Kronikol, on every shard, reads it.</summary>
        public readonly Dictionary<string, bool> Smaller = new(StringComparer.Ordinal);

        /// <summary>
        /// The suites that ask for reorders, and those that say they do not. A line in the smaller form has the ordered fingerprints
        /// only where its run asked, so one that has them speaks for the suite, on whatever branch it ran; in the larger form every
        /// line has them and none says anything.
        /// </summary>
        private readonly HashSet<string> _asks = new(StringComparer.Ordinal), _asksNot = new(StringComparer.Ordinal);

        /// <summary>Whether a suite's ordered fingerprints stay: some run asked for them, or none has said.</summary>
        public bool KeepsOrder(string suite) => _asks.Contains(suite) || !_asksNot.Contains(suite);

        public void Take(long at, HistoryLine line)
        {
            switch (line.Kind)
            {
                case HistoryLineKind.Shapes:
                    Shapes[line.Shapes!.Hash] = line.Shapes;
                    break;
                case HistoryLineKind.Scenarios:
                    Known.Take(line.Scenarios!);
                    Described.UnionWith(line.Scenarios!.Entries.Select(e => e.StableId));
                    break;
                case HistoryLineKind.Sets:
                    Known.Take(line.Sets!);
                    break;
                case HistoryLineKind.Roster:
                    Rosters[line.Roster!.Hash] = line.Roster;
                    break;
                case HistoryLineKind.Run:
                    var suite = HistoryLedger.SuiteKey(line.Run!.Suite);
                    if (!_seen.Add((suite, line.Run.Id)))
                    {
                        Repeats.Add(at);
                        break;
                    }
                    Runs.Add((at, suite, line.Run.Stream, line.Run.RosterHash));
                    Smaller[suite] = HistorySmallerLines.MayBeWritten(line.Run);
                    if (Smaller[suite] && line.Run.ShapeSet is not null)
                        (line.Run.ShapeOrdered is null ? _asksNot : _asks).Add(suite);
                    break;
            }
        }

        /// <summary>
        /// What each scenario of the suites written smaller is called from here on. In the smaller form it has one title for
        /// every run, so it is the one the newest run to have it gives it: that run then reads as it did.
        /// </summary>
        public Dictionary<string, HistoryRosterEntry> Titles()
        {
            var titles = new Dictionary<string, HistoryRosterEntry>(StringComparer.Ordinal);
            foreach (var hash in Enumerable.Reverse(Runs).Where(r => Smaller[r.Suite]).Select(r => r.Roster).Distinct(StringComparer.Ordinal))
            {
                if (!Rosters.TryGetValue(hash, out var line))
                    continue;
                // An id with two names keeps both, in its own roster. And a name that is blank in a roster that names nothing is one
                // nobody knows any more, where in one that names the others it is the scenario's.
                var twice = line.IdsWithTwoNames();
                foreach (var entry in Known.Name(line).Entries())
                    if (twice?.Contains(entry.StableId) != true && (entry.Name.Length > 0 || line.NamesItself))
                        titles.TryAdd(entry.StableId, entry.Source is null && Known.TryLabel(entry.StableId, out var label) ? entry with { Source = label.Source } : entry);
            }
            return titles;
        }
    }

    /// <summary>
    /// Whether <see cref="Convert"/> could write the ledger smaller, by a search of its bytes: a run names its calls itself, or a second
    /// scenario list its scenarios, in a suite whose newest run is in the smaller form. One list alone says each name once already, and
    /// stays as it is for as long as a run has it. Of a suite the newest run's line is all that is parsed.
    /// </summary>
    public static bool HasLargerLines(Stream source)
    {
        HashSet<string> larger = new(StringComparer.Ordinal), named = new(StringComparer.Ordinal);
        var newest = new Dictionary<string, (long At, int Length)>(StringComparer.Ordinal);
        HistoryLines.ForEach(source, (at, length, line) =>
        {
            var (kind, _, suite, _, _, _) = HistoryJson.Peek(line, throughBranch: false);
            var key = HistoryLedger.SuiteKey(suite);
            // A string in the line cannot hold a member's name in its quotes, which JSON escapes.
            if (kind == HistoryLineKind.Run)
                newest[key] = (at, length);
            if (kind switch
                {
                    HistoryLineKind.Run => line.IndexOf("\"callSets\":"u8) >= 0 || line.IndexOf("\"shapes\":\""u8) >= 0,
                    HistoryLineKind.Roster => line.IndexOf("\"names\":["u8) >= 0 && !named.Add(key),
                    _ => false
                })
                larger.Add(key);
        });
        return larger.Any(suite => newest.TryGetValue(suite, out var last) && HistoryJson.TryParse(HistoryLines.At(source, last.At, last.Length))?.Run is { } run
            && HistorySmallerLines.MayBeWritten(run));
    }

    /// <summary>
    /// Converts the ledger in <paramref name="source"/> into <paramref name="target"/>, and returns how many run lines are
    /// smaller for it, and how many scenario lists. With <paramref name="errorTextOfTheLast"/>, the error text of the runs before the last so many of each
    /// suite and branch is dropped as well, whatever the form of their lines.
    /// </summary>
    public static (int Runs, int Lists) Convert(Stream source, Stream target, int? errorTextOfTheLast = null)
    {
        var found = new Found();
        HistoryLines.ForEach(source, (at, _, bytes) =>
        {
            if (HistoryJson.TryParse(bytes) is { } line)
                found.Take(at, line);
        });

        var titles = found.Titles();
        HistoryRosterEntry? Title(string stableId) => titles.GetValueOrDefault(stableId)
            ?? (found.Known.TryLabel(stableId, out var label) ? new HistoryRosterEntry(stableId, label.Name, label.Feature, label.Source) : null);
        var silent = errorTextOfTheLast is { } last
            ? found.Runs.GroupBy(r => (r.Suite, r.Stream)).SelectMany(branch => branch.SkipLast(last > 0 ? last : int.MaxValue)).Select(r => r.At).ToHashSet()
            : [];

        // What the lines written may count on: every set the file holds, and every scenario it describes, by the title it is
        // given. A `scenarios` line that gave another is written with that one below, so where it stands does not matter. A
        // scenario whose name nobody knows is not described as one that has none.
        var written = new HistoryKnown();
        written.Take(new HistoryScenarios(found.Rosters.Values.SelectMany(r => r.Ids).Where(id => Title(id) is null).Select(id => new HistoryRosterEntry(id, "", "", null)).ToArray()));
        written.Take(new HistoryScenarios(found.Described.Select(Title).OfType<HistoryRosterEntry>().ToArray()));
        written.Take(new HistorySets([.. found.Known.Calls], [.. found.Known.Sets]));

        var (smaller, lists) = (0, 0);
        HistoryLines.ForEach(source, (at, _, bytes) =>
        {
            if (HistoryJson.TryParse(bytes) is not { } line)
                return;
            if (LinesFor(at, line, bytes) is not { } lines)
            {
                target.Write(bytes);
                target.WriteByte((byte)'\n');
                return;
            }
            foreach (var text in lines)
            {
                target.Write(Encoding.UTF8.GetBytes(text));
                target.WriteByte((byte)'\n');
            }
        });
        return (smaller, lists);

        // The lines to write for one, or null for the line as it is.
        IReadOnlyList<string>? LinesFor(long at, HistoryLine line, ReadOnlySpan<byte> bytes)
        {
            switch (line.Kind)
            {
                case HistoryLineKind.Scenarios:
                    var entries = line.Scenarios!.Entries.Select(e => Title(e.StableId) ?? e).ToArray();
                    if (entries.SequenceEqual(line.Scenarios.Entries))
                        return null;
                    // What this build does not know of a scenario stays with its line, and the title is given again behind it.
                    return HistoryJson.SaysMore(bytes, line.Kind)
                        ? [Encoding.UTF8.GetString(bytes), HistoryJson.ScenariosLine(new HistoryScenarios(entries.Except(line.Scenarios.Entries).ToArray()))]
                        : [HistoryJson.ScenariosLine(new HistoryScenarios(entries))];

                case HistoryLineKind.Roster when found.Smaller.GetValueOrDefault(HistoryLedger.SuiteKey(line.Roster!.Suite)) && !HistoryJson.SaysMore(bytes, line.Kind):
                    if (line.Roster.IdsWithTwoNames() is not null)
                        return null;
                    var titled = line.Roster.Ids.Select(id => Title(id) ?? new HistoryRosterEntry(id, "", "", null)).ToArray();
                    var said = HistorySmallerLines.Of(line.Roster with
                    {
                        Names = titled.Select(t => t.Name).ToArray(), Features = titled.Select(t => t.Feature).ToArray(), Sources = titled.Select(t => t.Source).ToArray()
                    }, written, held: null);
                    if (said is not null && Encoding.UTF8.GetByteCount(said[^1]) < bytes.Length)
                        lists++;
                    return said;

                case HistoryLineKind.Run when !found.Repeats.Contains(at) && !HistoryJson.SaysMore(bytes, line.Kind):
                    var run = line.Run!;
                    var suite = HistoryLedger.SuiteKey(run.Suite);
                    var quieted = silent.Contains(at) && run.Errors?.Any(e => e is not null) == true;
                    if (quieted)
                        run = run with { ErrorText = new Dictionary<string, string>(), Errors = run.Errors!.Select(_ => (string?)null).ToArray() };
                    IReadOnlyList<string>? lines = null;
                    if (found.Smaller[suite])
                    {
                        var ordered = found.KeepsOrder(suite);
                        lines = HistorySmallerLines.Of(HistoryBridges.WithShapes(run, found.Shapes.GetValueOrDefault), run.ShapesHash is { } hash ? found.Shapes.GetValueOrDefault(hash) : null, written, ordered);
                        // Counted where its form makes it smaller, and not where only its error text went.
                        if (lines is not null && Encoding.UTF8.GetByteCount(quieted ? HistoryJson.RunLine(HistorySmallerLines.Smaller(line.Run!, ordered)) : lines[^1]) < bytes.Length)
                            smaller++;
                    }
                    return lines ?? (quieted ? [HistoryJson.RunLine(run)] : null);

                default:
                    return null;
            }
        }
    }
}
