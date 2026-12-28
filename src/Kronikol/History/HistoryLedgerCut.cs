using System.Text;
using System.Text.Json;

namespace Kronikol.History;

/// <summary>
/// A ledger's lines as a rewrite needs them: where each stands, whose it is, what it names and what it weighs, so that a run
/// that goes takes with it what it alone named, counted to the entry (plans/HISTORY_SIZE_PLAN.md 5.3). Made from one pass over
/// the file, with no line held; a line that stays is written back as it was, in its place, and a <c>scenarios</c> or
/// <c>sets</c> line without the entries no run uses.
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
        public long At;
        public int Length;
        public string Suite = "", Id = "";

        /// <summary>What the node names, by key; and how many nodes that stay name it.</summary>
        public IReadOnlyList<string> Names = [];
        public int Uses;
        public bool Gone;

        /// <summary>Of a line cut by the entry: each list of them (the arrays of a <c>scenarios</c> line, the two objects of a <c>sets</c> line), in order.</summary>
        public List<List<Slice>>? Lists;
    }

    /// <summary>Where one entry stands in one list of its line.</summary>
    private readonly record struct Slice(int Start, int End, Node Entry);

    private readonly Stream _source;
    private readonly List<Node> _lines = [];
    private readonly Dictionary<string, Node> _named = new(StringComparer.Ordinal);
    private Node? _header;

    private HistoryLedgerCut(Stream source)
    {
        _source = source;
        HistoryLines.ForEach(source, Take);

        // One line for each run, the first, which is the one a reader takes: a union merge of two branches that recorded a run
        // leaves it twice (#230).
        var seen = new HashSet<(string Suite, string Id)>();
        foreach (var run in _lines.Where(l => l.Kind == HistoryLineKind.Run))
            run.Gone = !seen.Add((run.Suite, run.Id));

        // What each run that stays names is held by it, and what no run names goes: a roster, a shapes line, an entry.
        foreach (var run in Runs)
            Hold(run);
        foreach (var line in _lines)
            line.Gone |= line.Uses == 0 && line.Lists is null && line.Kind is HistoryLineKind.Roster or HistoryLineKind.Shapes or HistoryLineKind.Scenarios or HistoryLineKind.Sets;
    }

    /// <summary>Reads the ledger in <paramref name="source"/>, which stays open for <see cref="Write"/> to copy from.</summary>
    public static HistoryLedgerCut Read(Stream source) => new(source);

    /// <summary>Whether not one line of the file is a ledger's.</summary>
    public bool HoldsNothing => _header is null && _lines.Count == 0;

    /// <summary>The run lines that stay.</summary>
    public int RunsLeft => Runs.Count();

    /// <summary>The lines of a kind that go.</summary>
    public int GoneOf(HistoryLineKind kind) => _lines.Count(l => l.Kind == kind && l.Gone);

    private IEnumerable<Node> Runs => _lines.Where(l => l.Kind == HistoryLineKind.Run && !l.Gone);

    /// <summary>
    /// Drops the runs that are not among the last <paramref name="window"/> of their suite, and what only they named; the
    /// number that went. 0 keeps every run.
    /// </summary>
    public int KeepTheLast(int window)
    {
        if (window <= 0)
            return 0;
        var past = Runs.GroupBy(l => l.Suite, StringComparer.Ordinal).SelectMany(suite => suite.SkipLast(window)).ToList();
        foreach (var run in past)
            Drop(run);
        return past.Count;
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
        foreach (var name in node.Names)
            if (_named.TryGetValue(name, out var other) && other != node && --other.Uses == 0)
                Drop(other);
    }

    /// <summary>Writes what stays to <paramref name="target"/>, each line in its place behind the header, which a ledger that has none is given.</summary>
    public void Write(Stream target, string generator)
    {
        target.Write(_header is { } header ? HistoryLines.At(_source, header.At, header.Length) : Encoding.UTF8.GetBytes(HistoryJson.HeaderLine(generator)));
        target.WriteByte((byte)'\n');
        foreach (var line in _lines)
        {
            // A line with no entry left goes; one that never had any stays as it is.
            if (line.Gone || (line.Lists is { Count: > 0 } all && all.All(list => list.All(s => s.Entry.Uses == 0))))
                continue;
            var bytes = HistoryLines.At(_source, line.At, line.Length);
            if (line.Lists is { } lists && lists.Any(list => list.Any(s => s.Entry.Uses == 0)))
                WriteWithout(target, bytes, lists);
            else
                target.Write(bytes);
            target.WriteByte((byte)'\n');
        }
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

        var line = new Node { Kind = parsed.Kind, At = at, Length = length };
        switch (parsed.Kind)
        {
            case HistoryLineKind.Header:
                // One header stays, the first: it names the Kronikol that made the ledger.
                _header ??= line;
                return;
            case HistoryLineKind.Run:
                var run = parsed.Run!;
                (line.Suite, line.Id, line.Names) = (HistoryLedger.SuiteKey(run.Suite), run.Id, NamedBy(run));
                break;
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
            return;
        }
        line.Names = (second ?? []).SelectMany(set => set.Names).Distinct(StringComparer.Ordinal).ToArray();
        foreach (var entry in first.Concat(second ?? []))
            _named[entry.Id] = line;
    }

    /// <summary>Where each entry stands in each list of a line that has any; null when a list has not one element for each, which no writer of ours leaves.</summary>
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
                if (list.Count == entries.Length)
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

    /// <summary>What a run's line names, each thing once: its roster, the shapes lines and the sets of its fingerprints, and those of its bridges.</summary>
    private static string[] NamedBy(HistoryRun run)
    {
        var bridges = run.Bridge?.Values ?? [];
        return bridges.Select(b => b.ShapesHash).Prepend(run.ShapesHash).OfType<string>().Select(hash => "shapes " + hash)
            .Concat(bridges.Select(b => b.ShapeSet).Prepend(run.ShapeSet).SelectMany(sets => sets ?? []).Where(f => f.Length > 0).Select(f => "set " + f))
            .Prepend("roster " + run.RosterHash).Distinct(StringComparer.Ordinal).ToArray();
    }
}
