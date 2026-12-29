using System.Text;
using System.Text.Json;

namespace Kronikol.History;

/// <summary>
/// A ledger's lines as a rewrite needs them: where each stands, whose it is, what it names and what it weighs, so that a run
/// that goes takes with it what it alone named, counted to the entry (plans/HISTORY_SIZE_PLAN.md 5.3). Made from one pass over
/// the file, with no line held; a line that stays is written back as it was, in its place, and a <c>scenarios</c> or
/// <c>sets</c> line without the entries no run uses. The runs that leave are named in a <c>dropped</c> line behind them all. Of a suite whose
/// scenarios had other ids once (#194), what the runs that leave said is said in a <c>pruned</c> line behind the header.
/// </summary>
/// <remarks>
/// Each line is judged by the parse every reader judges it by. One a reader skips is damage, which goes and stands for
/// nothing; one of a kind this build does not know stays, whatever it holds; and a line that says more than this build knows of
/// its kind is kept whole or not at all, since what the rest of it says of an entry cannot be told.
/// </remarks>
internal sealed class HistoryLedgerCut
{
    /// <summary>A line, or one entry of a <c>scenarios</c> or <c>sets</c> line.</summary>
    private sealed class Node
    {
        public HistoryLineKind Kind;

        /// <summary>Where the line stands and how long it is there; and what it takes as a reader has it, which is what is written (<see cref="HistoryLines.At"/>).</summary>
        public long At;
        public int Length, Weight;
        public string Suite = "", Stream = "", Id = "";

        /// <summary>What the node names, by key; and how many nodes that stay name it.</summary>
        public IReadOnlyList<string> Names = [];
        public int Uses;
        public bool Gone;

        /// <summary>Of a run: the rule it was made under, and its bridges, each a node by its rule that names the sets of its fingerprints.</summary>
        public string Rule = "";
        public IReadOnlyList<Node> Bridged = [];

        /// <summary>Of an entry: the line it stands in, and what it weighs in each list of it.</summary>
        public Node? Line;
        public List<(int List, int Length)>? Parts;

        /// <summary>Of a line cut by the entry: each list of them (the arrays of a <c>scenarios</c> line, the two objects of a <c>sets</c> line), in order, and how many of each are used.</summary>
        public List<List<Slice>>? Lists;
        public int[]? Living;

        /// <summary>Of a line: what it would take if it were written now, its line break with it.</summary>
        public int Left;

        /// <summary>Of a run of a suite: what it says its scenarios' ids were before; null where it says nothing.</summary>
        public IReadOnlyDictionary<string, string>? Aliases;
    }

    /// <summary>
    /// A suite whose scenarios had other ids once, whose runs without a suite are read among its own (<see cref="HistoryLedger.For"/>). Once some of its runs
    /// are gone from a branch, those without one that stand before the oldest it has there are read no more, as there is a hole behind them; and what its ids were
    /// is said here where no run that stays says it.
    /// </summary>
    private sealed class Renamed(string suite, List<Node> runs, List<HistoryPrunedSuite> before)
    {
        public string Suite { get; } = suite;

        private sealed class Branch(string stream, List<Node> runs, bool isCut)
        {
            private int _first;

            public string Stream { get; } = stream;

            /// <summary>The oldest run that stays, where one went, by this cut or an earlier one.</summary>
            public string? From
            {
                get
                {
                    while (_first < runs.Count && runs[_first].Gone)
                        _first++;
                    return (isCut || _first > 0) && _first < runs.Count ? runs[_first].Id : null;
                }
            }
        }

        private readonly List<Branch> _branches = runs.GroupBy(r => r.Stream, StringComparer.Ordinal).Select(b => new Branch(b.Key, [.. b], before.Exists(left => left.From.ContainsKey(b.Key)))).ToList();
        private readonly List<Node> _saying = runs.FindAll(r => r.Aliases is not null);
        private string? _aliases;
        private int _said = -1;

        /// <summary>What there is to say, as the line has it; null where that is nothing.</summary>
        public string? Json()
        {
            // The ids are said anew only when a run that said some has gone: a ledger held to a size asks after each run.
            var said = _saying.Count(r => !r.Gone);
            if (_aliases is null || said != _said)
            {
                var still = _saying.Where(r => !r.Gone).SelectMany(r => r.Aliases!.Keys).ToHashSet(StringComparer.Ordinal);
                var once = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var (was, now) in before.SelectMany(left => left.Aliases).Concat(_saying.Where(r => r.Gone).SelectMany(r => r.Aliases!)))
                    if (!still.Contains(was))
                        once[was] = now;
                (_aliases, _said) = (HistoryJson.Map(once), said);
            }
            var from = _branches.Select(b => (b.Stream, b.From)).Where(b => b.From is not null).ToDictionary(b => b.Stream, b => b.From!, StringComparer.Ordinal);
            return from.Count == 0 && _aliases == "{}" ? null : HistoryJson.PrunedSuite(Suite, from, _aliases);
        }
    }

    /// <summary>Where one entry stands in one list of its line.</summary>
    private readonly record struct Slice(int Start, int End, Node Entry);

    private readonly Stream _source;
    private readonly List<Node> _lines = [];
    private readonly Dictionary<string, Node> _named = new(StringComparer.Ordinal);
    private readonly HistoryDropped _dropped = new();
    private readonly List<HistoryPrunedSuite> _before = [];
    private readonly List<Renamed> _renamed;
    private byte[]? _pruned;

    /// <summary>
    /// By suite and rule, the runs there made under the rule and the bridges to it. A bridge is read against those runs alone, so what it names is
    /// held while one of them is there and goes with the last: what a rule before 13 wrote of a call can be what a test sent (5.4).
    /// </summary>
    private readonly Dictionary<(string Suite, string Rule), (int Runs, List<(Node Run, Node Bridge)> Bridges)> _rules = [];
    private readonly byte[] _header;
    private readonly bool _hasHeader;
    private Node? _headerLine;
    private long _size;

    private HistoryLedgerCut(Stream source, string generator)
    {
        _source = source;
        HistoryLines.ForEach(source, Take);
        _hasHeader = _headerLine is not null;
        _header = _headerLine is { } first ? HistoryLines.At(source, first.At, first.Length) : Encoding.UTF8.GetBytes(HistoryJson.HeaderLine(generator));

        // One line for each run, the first, which is the one a reader takes: a union merge of two branches that recorded a run
        // leaves it twice (#230).
        var seen = new HashSet<(string Suite, string Id)>();
        foreach (var run in _lines.Where(l => l.Kind == HistoryLineKind.Run))
            run.Gone = !seen.Add((run.Suite, run.Id));

        _renamed = Runs.Where(r => r.Suite.Length > 0).GroupBy(r => r.Suite, StringComparer.Ordinal).Select(suite => (suite.Key, Runs: suite.ToList(), Before: _before.FindAll(left => left.Suite == suite.Key)))
            .Where(suite => suite.Before.Count > 0 || suite.Runs.Exists(r => r.Aliases is not null)).OrderBy(suite => suite.Key, StringComparer.Ordinal).Select(suite => new Renamed(suite.Key, suite.Runs, suite.Before)).ToList();

        // What each run that stays names is held by it, and what no run names goes: a roster, a shapes line, an entry, and a
        // line with no entry left. One that never had any stays as it is.
        foreach (var run in Runs)
        {
            Hold(run);
            var made = _rules.GetValueOrDefault((run.Suite, run.Rule));
            _rules[(run.Suite, run.Rule)] = (made.Runs + 1, made.Bridges ?? []);
        }
        // A suite whose scenarios had other ids once is read with the runs its project recorded without one (#194), so its bridges are for those as well.
        var hadOtherIds = _renamed.Select(suite => suite.Suite).ToHashSet(StringComparer.Ordinal);
        foreach (var run in Runs)
            foreach (var bridge in run.Bridged)
                foreach (var suite in hadOtherIds.Contains(run.Suite) ? new[] { run.Suite, HistoryLedger.SuiteKey(null) } : [run.Suite])
                    if (_rules.TryGetValue((suite, bridge.Rule), out var made))
                    {
                        made.Bridges.Add((run, bridge));
                        if (bridge.Uses++ == 0)
                            Hold(bridge);
                    }
        _size = _header.Length + 1;
        foreach (var line in _lines)
        {
            if (line.Lists is { Count: > 0 } lists)
            {
                line.Living = lists.Select(list => list.Count(s => s.Entry.Uses > 0)).ToArray();
                line.Gone = line.Living.All(n => n == 0);
                line.Left = line.Weight + 1 - lists.Select((list, i) => Spared(list, line.Living[i])).Sum();
            }
            else
            {
                line.Gone |= line.Uses == 0 && line.Lists is null && line.Kind is HistoryLineKind.Roster or HistoryLineKind.Shapes or HistoryLineKind.Scenarios or HistoryLineKind.Sets;
                line.Left = line.Weight + 1;
            }
            if (!line.Gone)
                _size += line.Left;
        }
    }

    /// <summary>What the unused entries of a list weigh, with the comma each brings; the last of a list has none to bring.</summary>
    private static int Spared(List<Slice> list, int living) =>
        list.Where(s => s.Entry.Uses == 0).Sum(s => s.End - s.Start) + (living > 0 ? list.Count - living : list.Count - 1);

    /// <summary>
    /// Reads the ledger in <paramref name="source"/>, which stays open for <see cref="Write"/> to copy from. A ledger with no
    /// header is given one that names <paramref name="generator"/>.
    /// </summary>
    public static HistoryLedgerCut Read(Stream source, string generator) => new(source, generator);

    /// <summary>What <see cref="Write"/> would write now, to the byte.</summary>
    public long Size => _size + _dropped.Bytes + Pruned.Length;

    /// <summary>The <c>pruned</c> line with its line break; nothing where no suite has anything to say in one.</summary>
    private byte[] Pruned => _pruned ??= _renamed.Select(suite => suite.Json()).OfType<string>().ToList() is { Count: > 0 } suites ? Encoding.UTF8.GetBytes(HistoryJson.PrunedLine(suites) + "\n") : [];

    /// <summary>Whether not one line of the file is a ledger's.</summary>
    public bool HoldsNothing => !_hasHeader && _lines.Count == 0 && _dropped.Ids.Count == 0 && _before.Count == 0;

    /// <summary>The run lines that stay.</summary>
    public int RunsLeft => Runs.Count();

    /// <summary>The lines of a kind that go.</summary>
    public int GoneOf(HistoryLineKind kind) => _lines.Count(l => l.Kind == kind && l.Gone);

    private IEnumerable<Node> Runs => _lines.Where(l => l.Kind == HistoryLineKind.Run && !l.Gone);

    /// <summary>
    /// Drops the runs that are not among the last <paramref name="window"/> of their suite and branch, which is how a run is
    /// read (<see cref="HistoryLedger.PriorRuns"/>), and what only they named; the number that went. 0 keeps every run.
    /// </summary>
    public int KeepTheLast(int window) => window <= 0 ? 0 : Drop(PastTheLast(window));

    /// <summary>
    /// The runs further back than the last <paramref name="window"/> of their suite and branch, oldest first. With
    /// <paramref name="readable"/>, as many more stay as the newest run of a branch needs for its own report to read as it did: one
    /// that is an attempt again is read against the runs before its first attempt (<see cref="HistoryRun.EndsHistory"/>).
    /// </summary>
    private List<Node> PastTheLast(int window, bool readable = false) =>
        Runs.GroupBy(r => (r.Suite, r.Stream)).SelectMany(branch => branch.SkipLast(window + (readable ? SinceItsFirstAttempt([.. branch]) : 0))).OrderBy(r => r.At).ToList();

    /// <summary>How many lines of a branch stand between the first attempt of its newest run, that one among them, and the run; 0 for a run made once.</summary>
    private static int SinceItsFirstAttempt(List<Node> branch)
    {
        var first = branch.FindIndex(r => HistoryRunBuilder.IsEarlierAttempt(r.Id, branch[^1].Id));
        return first < 0 ? 0 : branch.Count - 1 - first;
    }

    /// <summary>
    /// Drops runs until the ledger is no larger than <paramref name="bytes"/>, what costs nobody a verdict first. The runs
    /// further back than the last <paramref name="window"/> of their suite and branch, oldest first. Then whole branches, in
    /// every suite, the longest without a run first: never one of <paramref name="keep"/>, nor the branch any suite has most
    /// runs of. Then the oldest run of whichever suite and branch weighs most, again and again; the newest run of each stays,
    /// whatever its size.
    /// </summary>
    public HistoryHeld HoldTo(long bytes, int window, IReadOnlySet<string> keep)
    {
        var past = 0;
        foreach (var run in PastTheLast(window, readable: true))
        {
            if (Size <= bytes)
                break;
            past += Drop([run]);
        }

        var idle = new List<string>();
        var idleRuns = 0;
        if (Size > bytes)
        {
            // A branch any suite has most runs of is that suite's trunk, whatever it is called: a repository's `main` is not
            // every service's. Of two that both fill the window, the one that ran last, since a finished release branch and a
            // live trunk both stand at the window once it has been cut to.
            var trunks = Runs.GroupBy(r => r.Suite)
                .Select(suite => suite.GroupBy(r => r.Stream).OrderByDescending(b => Math.Min(b.Count(), window)).ThenByDescending(b => b.Max(r => r.At)).First().Key)
                .Concat(keep).ToHashSet(StringComparer.Ordinal);
            foreach (var branch in Runs.GroupBy(r => r.Stream).Where(b => !trunks.Contains(b.Key)).OrderBy(b => b.Max(r => r.At)).ToList())
            {
                if (Size <= bytes)
                    break;
                idleRuns += Drop([.. branch]);
                idle.Add(branch.Key);
            }
        }

        // By weight and not by count: a small suite's runs free next to nothing, and one large suite would take every other
        // suite's window with its own.
        var inside = 0;
        var left = Runs.GroupBy(r => (r.Suite, r.Stream)).Select(b => (b.Key, Runs: new Queue<Node>(b), Weight: b.Sum(r => (long)r.Weight))).Where(b => b.Runs.Count > 1).ToList();
        var shortened = new HashSet<(string Suite, string Stream)>();
        while (Size > bytes && left.Count > 0)
        {
            var heaviest = 0;
            for (var i = 1; i < left.Count; i++)
                if (left[i].Weight > left[heaviest].Weight)
                    heaviest = i;
            var (key, runs, weight) = left[heaviest];
            var oldest = runs.Dequeue();
            inside += Drop([oldest]);
            shortened.Add(key);
            if (runs.Count > 1) left[heaviest] = (key, runs, weight - oldest.Weight);
            else left.RemoveAt(heaviest);
        }

        return new HistoryHeld(past, idleRuns, idle, inside,
            shortened.Select(s => (s.Suite.Length == 0 ? null : s.Suite, s.Stream, Runs.Count(r => r.Suite == s.Suite && r.Stream == s.Stream))).OrderBy(s => s.Item3).ToList());
    }

    private int Drop(List<Node> runs)
    {
        foreach (var run in runs)
        {
            _dropped.Add(run.Id, run.At);
            Drop(run);
            foreach (var bridge in run.Bridged)
                Release(bridge, all: true);
            var (made, bridges) = _rules[(run.Suite, run.Rule)];
            _rules[(run.Suite, run.Rule)] = (made - 1, bridges);
            if (made > 1)
                continue;
            foreach (var (_, bridge) in bridges)
                Release(bridge);
        }
        _pruned = null;
        return runs.Count;

        // Once each: with the run it is of, or with the last run of its rule wherever that is read.
        void Release(Node bridge, bool all = false)
        {
            if (bridge.Uses == 0)
                return;
            bridge.Uses = all ? 0 : bridge.Uses - 1;
            if (bridge.Uses == 0)
                LetGo(bridge);
        }
    }

    private void Hold(Node node)
    {
        foreach (var name in node.Names)
            if (_named.TryGetValue(name, out var other) && other != node && other.Uses++ == 0)
                Hold(other);
    }

    private void Drop(Node node)
    {
        node.Gone = true;
        if (node.Line is not { } line)
        {
            _size -= node.Left;
        }
        else
        {
            // An entry goes on its own, with the comma it brought; what is left of its line goes with the last of them.
            foreach (var (list, length) in node.Parts!)
            {
                line.Living![list]--;
                var spared = length + (line.Living[list] > 0 ? 1 : 0);
                line.Left -= spared;
                _size -= spared;
            }
            if (line.Living!.All(n => n == 0))
            {
                line.Gone = true;
                _size -= line.Left;
            }
        }
        LetGo(node);
    }

    private void LetGo(Node node)
    {
        foreach (var name in node.Names)
            if (_named.TryGetValue(name, out var other) && other != node && --other.Uses == 0)
                Drop(other);
    }

    /// <summary>Writes what stays to <paramref name="target"/>, the header first, each line in its place behind it, and the ids of the runs that left last.</summary>
    public void Write(Stream target)
    {
        target.Write(_header);
        target.WriteByte((byte)'\n');
        target.Write(Pruned);
        foreach (var line in _lines)
        {
            if (line.Gone)
                continue;
            var bytes = HistoryLines.At(_source, line.At, line.Length);
            if (line.Lists is { } lists && line.Left != line.Weight + 1)
                WriteWithout(target, bytes, lists);
            else
                target.Write(bytes);
            target.WriteByte((byte)'\n');
        }
        if (_dropped.Line is { } dropped)
            target.Write(Encoding.UTF8.GetBytes(dropped + "\n"));
    }

    /// <summary>A line without the entries nothing uses, and nothing else of it changed.</summary>
    private static void WriteWithout(Stream target, ReadOnlySpan<byte> line, List<List<Slice>> lists)
    {
        var from = 0;
        foreach (var list in lists)
        {
            target.Write(line[from..list[0].Start]);
            var first = true;
            foreach (var slice in list)
            {
                if (slice.Entry.Uses == 0)
                    continue;
                if (!first)
                    target.WriteByte((byte)',');
                target.Write(line[slice.Start..slice.End]);
                first = false;
            }
            from = list[^1].End;
        }
        target.Write(line[from..]);
    }

    private void Take(long at, int length, ReadOnlySpan<byte> bytes)
    {
        // Damaged: every reader skips it, and a rewrite leaves it out, which is what `verify` tells a person compact is for.
        if (HistoryJson.TryParse(bytes) is not { } parsed)
            return;

        var line = new Node { Kind = parsed.Kind, At = at, Length = length, Weight = bytes.Length };
        switch (parsed.Kind)
        {
            case HistoryLineKind.Header:
                // One header stays, the first: it names the Kronikol that made the ledger.
                _headerLine ??= line;
                return;
            case HistoryLineKind.Run:
                var run = parsed.Run!;
                (line.Suite, line.Stream, line.Id, line.Names, line.Rule) = (HistoryLedger.SuiteKey(run.Suite), run.Stream, run.Id, NamedBy(run), HistoryBridge.RuleOf(run));
                line.Bridged = run.Bridge?.Select(b => new Node { Rule = b.Key, Names = Sets(b.Value.ShapeSet) }).ToArray() ?? [];
                line.Aliases = run.Suite is not null && run.Aliases is { Count: > 0 } aliases ? aliases : null;
                break;
            case HistoryLineKind.Other when parsed.Pruned is { } left:
                _before.AddRange(left);
                return;
            case HistoryLineKind.Dropped when !HistoryJson.SaysMore(bytes, line.Kind):
                // Every such line is one list, written once.
                _dropped.Take(parsed.Dropped!);
                return;
            // Of what is keyed, the last line is the one a reader takes, so an earlier one is named by nothing.
            case HistoryLineKind.Roster:
                var roster = parsed.Roster!;
                line.Names = roster.Ids.Where((_, i) => !roster.NamesAt(i)).Distinct(StringComparer.Ordinal).Select(id => "scenario " + id).ToArray();
                _named["roster " + roster.Hash] = line;
                break;
            case HistoryLineKind.Shapes:
                _named["shapes " + parsed.Shapes!.Hash] = line;
                break;
            case HistoryLineKind.Scenarios:
                Entries(line, bytes, parsed.Scenarios!.Entries.Select(e => new Node { Id = "scenario " + e.StableId }).ToArray(), null);
                break;
            case HistoryLineKind.Sets:
                Entries(line, bytes, parsed.Sets!.Calls.Select(c => new Node { Id = "call " + c.Key }).ToArray(),
                    parsed.Sets.Sets.Select(s => new Node { Id = "set " + s.Key, Names = s.Value.Select(call => "call " + call).ToArray() }).ToArray());
                break;
        }
        _lines.Add(line);
    }

    /// <summary>
    /// The entries of a line, each named by itself and cut by itself; or, where the line says more than this build knows of its
    /// kind, the line for each of them, and what they name named by it.
    /// </summary>
    /// <param name="line">The line.</param>
    /// <param name="bytes">Its bytes.</param>
    /// <param name="first">The scenarios of a <c>scenarios</c> line, which every list of it has one element of each for; the calls of a <c>sets</c> line.</param>
    /// <param name="second">The sets of a <c>sets</c> line; null for a <c>scenarios</c> line.</param>
    private void Entries(Node line, ReadOnlySpan<byte> bytes, Node[] first, Node[]? second)
    {
        if (!HistoryJson.SaysMore(bytes, line.Kind) && Slices(bytes, name => second is null || name == "calls" ? first : second) is { } lists)
        {
            line.Lists = lists;
            foreach (var entry in first.Concat(second ?? []))
                _named[entry.Id] = entry;
            for (var list = 0; list < lists.Count; list++)
                foreach (var slice in lists[list])
                {
                    slice.Entry.Line = line;
                    (slice.Entry.Parts ??= new List<(int, int)>(lists.Count)).Add((list, slice.End - slice.Start));
                }
            return;
        }
        line.Names = (second ?? []).SelectMany(set => set.Names).Distinct(StringComparer.Ordinal).ToArray();
        foreach (var entry in first.Concat(second ?? []))
            _named[entry.Id] = line;
    }

    /// <summary>
    /// Where each entry stands in each list of a line that has any; null when a list has not one element for each, or has
    /// anything but a comma between two, which no writer of ours leaves and which would make a cut line weigh what it is not
    /// counted for.
    /// </summary>
    private static List<List<Slice>>? Slices(ReadOnlySpan<byte> line, Func<string, Node[]> entriesOf)
    {
        var lists = new List<List<Slice>>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var reader = new Utf8JsonReader(line);
        reader.Read();
        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
        {
            var name = reader.GetString()!;
            reader.Read();
            if (name == "t")
                continue;
            var (entries, list) = (entriesOf(name), new List<Slice>());
            var isObject = reader.TokenType == JsonTokenType.StartObject;
            if (!isObject && reader.TokenType != JsonTokenType.StartArray)
                return null;
            while (reader.Read() && reader.TokenType is not (JsonTokenType.EndArray or JsonTokenType.EndObject))
            {
                var start = (int)reader.TokenStartIndex;
                if (isObject)
                    reader.Read();
                reader.Skip();
                if (list.Count == entries.Length || (list.Count > 0 && start != list[^1].End + 1))
                    return null;
                list.Add(new Slice(start, (int)reader.BytesConsumed, entries[list.Count]));
            }
            if (list.Count != entries.Length || !seen.Add(name))
                return null;
            if (list.Count > 0)
                lists.Add(list);
        }
        return lists;
    }

    /// <summary>What a run's line names, each thing once: its roster, the shapes lines, those of its bridges too, and the sets of its own fingerprints.</summary>
    private static string[] NamedBy(HistoryRun run) =>
        [.. (run.Bridge?.Values.Select(b => b.ShapesHash) ?? []).Prepend(run.ShapesHash).OfType<string>().Select(hash => "shapes " + hash).Distinct(StringComparer.Ordinal), "roster " + run.RosterHash, .. Sets(run.ShapeSet)];

    private static string[] Sets(IReadOnlyList<string>? fingerprints) => fingerprints?.Where(f => f.Length > 0).Distinct(StringComparer.Ordinal).Select(f => "set " + f).ToArray() ?? [];
}

/// <summary>What holding a ledger to a size took out of it, by what each run was (<see cref="HistoryLedgerCut.HoldTo"/>).</summary>
/// <param name="PastTheWindow">Runs further back on their branch than the window asked for.</param>
/// <param name="Idle">Runs of the branches that went whole.</param>
/// <param name="IdleBranches">Those branches, the longest without a run first.</param>
/// <param name="InsideTheWindow">Runs a reader would still have looked back to, the oldest of the heaviest suites.</param>
/// <param name="Shortened">The suites and branches those were of, with the runs each has left, the fewest first.</param>
internal sealed record HistoryHeld(int PastTheWindow, int Idle, IReadOnlyList<string> IdleBranches, int InsideTheWindow,
    IReadOnlyList<(string? Suite, string Stream, int Runs)> Shortened)
{
    /// <summary>The runs that went.</summary>
    public int Runs => PastTheWindow + Idle + InsideTheWindow;

    /// <summary>Run lines written in the smaller form before any went.</summary>
    public int WrittenSmaller { get; init; }

    /// <summary>Scenario lists written so.</summary>
    public int ListsWrittenSmaller { get; init; }

    /// <summary>What the file weighs now.</summary>
    public long Bytes { get; init; }
}
