using System.Globalization;

namespace Kronikol.History;

/// <summary>
/// What a run's bridges are kept for (<see cref="HistoryRun.Bridge"/>, #190 R0). A run bridges every rule Kronikol keeps
/// when it is made; a ledger keeps only the bridges its window can use, since a bridge is read only against a run
/// fingerprinted under its rule, and none is written once every such run has left the window. A writer that builds a
/// line from others (a fold of shards or of attempts) builds its bridges the same way, position by position.
/// </summary>
internal static class HistoryBridges
{
    /// <summary>The built-in version a bridge key names (<see cref="HistoryBridge.RuleKey"/>), or null when the key is not one.</summary>
    public static int? VersionOf(string rule)
    {
        var end = rule.IndexOf('+', StringComparison.Ordinal);
        return int.TryParse(end < 0 ? rule : rule[..end], NumberStyles.None, CultureInfo.InvariantCulture, out var version) ? version : null;
    }

    /// <summary>
    /// The run with only the bridges a run of <paramref name="window"/> was fingerprinted under; with none when no run
    /// there was made by another rule, which is every run once the change has left the window.
    /// </summary>
    public static HistoryRun ForWindow(HistoryRun run, IEnumerable<HistoryRun> window)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(window);
        if (run.Bridge is not { Count: > 0 } bridge)
            return run;

        return ForWindow(run, window.Where(r => r.ShapeSet is not null).Select(HistoryBridge.RuleOf).ToHashSet(StringComparer.Ordinal));
    }

    /// <summary><see cref="ForWindow(HistoryRun, IEnumerable{HistoryRun})"/> for a window known by the rules its runs were made under.</summary>
    public static HistoryRun ForWindow(HistoryRun run, IReadOnlySet<string> rules)
    {
        if (run.Bridge is not { Count: > 0 } bridge)
            return run;
        var kept = bridge.Where(p => rules.Contains(p.Key)).ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
        return kept.Count == bridge.Count ? run : run with { Bridge = kept.Count > 0 ? kept : null };
    }

    /// <summary>
    /// The rules of a suite's lines that a run can bridge: those of a version Kronikol keeps, under patterns some line recorded
    /// (<paramref name="templatesOf"/>, by their hash), compiled once for each.
    /// </summary>
    public static IReadOnlyList<HistoryRule> Compiled(IEnumerable<(int Version, string? Hash)> made, Func<string, IReadOnlyList<HistoryShapeTemplate>?> templatesOf)
    {
        var rules = new List<HistoryRule>();
        var compiled = new Dictionary<string, HistoryShapeRules?>(StringComparer.Ordinal);
        foreach (var (version, hash) in made)
        {
            if (!InteractionShape.KeptVersions.Contains(version))
                continue;
            if (hash is null)
            {
                rules.Add(new HistoryRule(version, null));
                continue;
            }
            if (!compiled.TryGetValue(hash, out var patterns))
                compiled[hash] = patterns = templatesOf(hash) is { Count: > 0 } templates
                                            && HistoryShapeRules.Create(templates) is { } created && string.Equals(created.Hash, hash, StringComparison.Ordinal) ? created : null;
            if (patterns is not null)
                rules.Add(new HistoryRule(version, patterns));
        }
        return rules;
    }

    /// <summary>
    /// The run with only those of its scenarios' earlier ids (<see cref="HistoryRun.Aliases"/>) that a reader of the ledger needs: the ones
    /// <paramref name="recorded"/> holds, the rosters of the runs that are still read, and the ones <paramref name="renames"/> lead those to,
    /// where no line has <paramref name="said"/> them. So they go on one line of a suite and not on each, whichever branch it is of, and none
    /// is written once those runs are read no more.
    /// </summary>
    public static HistoryRun WithIdsFor(HistoryRun run, IEnumerable<HistoryRoster> recorded, IReadOnlySet<string> said, HistoryAliases? renames)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(recorded);
        ArgumentNullException.ThrowIfNull(said);
        if (run.Aliases is not { Count: > 0 } aliases)
            return run;

        var needed = recorded.SelectMany(roster => roster.Ids).ToHashSet(StringComparer.Ordinal);
        // A scenario that was renamed with the upgrade was recorded under its first id and never under the one it was renamed to, so
        // this run is the only one to say what that one is now.
        foreach (var id in renames is null ? [] : needed.ToArray())
        {
            var next = id;
            while (renames!.Mappings.TryGetValue(next, out var renamed) && needed.Add(renamed))
                next = renamed;
        }

        var kept = aliases.Where(pair => needed.Contains(pair.Key) && !said.Contains(pair.Key)).ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
        return kept.Count == aliases.Count ? run : run with { Aliases = kept.Count > 0 ? kept : null };
    }

    /// <summary>
    /// The run with each bridge's calls held in memory again, looked up by hash (a line read from a ledger names them
    /// only), so a writer that builds a line from it can write them.
    /// </summary>
    public static HistoryRun WithShapes(HistoryRun run, Func<string, HistoryShapes?> shapesOf)
    {
        ArgumentNullException.ThrowIfNull(run);
        if (run.Bridge is not { Count: > 0 } bridge || bridge.Values.All(b => b.ShapesHash is null || b.Shapes is not null))
            return run;
        return run with
        {
            Bridge = bridge.ToDictionary(p => p.Key,
                p => p.Value.Shapes is null && p.Value.ShapesHash is { } hash ? p.Value with { Shapes = shapesOf(hash) } : p.Value,
                StringComparer.Ordinal)
        };
    }

    /// <summary>
    /// The run without the call sets of any bridge whose calls are neither in memory nor among
    /// <paramref name="present"/>: a line must not name a shapes line the file lacks. Its fingerprints are kept.
    /// </summary>
    public static HistoryRun WithoutMissingShapes(HistoryRun run, IReadOnlySet<string> present)
    {
        ArgumentNullException.ThrowIfNull(run);
        if (run.Bridge is not { Count: > 0 } bridge
            || bridge.Values.All(b => b.ShapesHash is not { } hash || b.Shapes is not null || present.Contains(hash)))
            return run;
        return run with
        {
            Bridge = bridge.ToDictionary(p => p.Key,
                p => p.Value.ShapesHash is { } hash && p.Value.Shapes is null && !present.Contains(hash) ? p.Value with { ShapesHash = null, CallSets = null } : p.Value,
                StringComparer.Ordinal)
        };
    }

    /// <summary>One position of a run as a bridge's rule made it, with how many calls the rule records there.</summary>
    public readonly record struct Cell(string? Set, string? Ordered, IReadOnlyList<string>? Lines, int? Calls = null);

    /// <summary>
    /// A position of <paramref name="run"/> under <paramref name="bridge"/>: the bridge's own value where it has one, the
    /// run's where it holds the run's (<paramref name="ownLines"/> are the run's calls at the position, already spelled out).
    /// A bridge with fingerprints of its own and no calls leaves them unnamed, but where its fingerprint is the run's: then the rule
    /// makes the same of the position, and the run's calls are its calls.
    /// </summary>
    public static Cell CellAt(HistoryRun run, HistoryBridge bridge, int position, IReadOnlyList<string>? ownLines)
    {
        static string? At(IReadOnlyList<string> list, int i) => i >= 0 && i < list.Count ? list[i] : null;
        var own = bridge.ShapeSet is not { } sets || string.Equals(At(sets, position), run.ShapeSetAt(position), StringComparison.Ordinal);
        var lines = bridge.CallSets is { } callSets && position >= 0 && position < callSets.Count && callSets[position] is { } calls && bridge.Shapes is { } shapes
            ? calls.Select(shapes.At).OfType<string>().ToArray()
            : own ? ownLines : null;
        return new Cell(
            bridge.ShapeSet is { } set ? At(set, position) : run.ShapeSetAt(position),
            bridge.ShapeOrdered is { } ordered ? At(ordered, position) : run.ShapeOrderedAt(position),
            lines,
            bridge.Calls is { } counts ? position >= 0 && position < counts.Count ? counts[position] : null : run.CallsAt(position));
    }

    /// <summary>
    /// The bridge entry a line built position by position carries for one rule: an entry with no arrays when every
    /// position is the line's own, else the positions spelled out, with their calls as a shapes line of the rule's own.
    /// </summary>
    public static HistoryBridge Entry(IReadOnlyList<Cell> cells, IReadOnlyList<string> ownSet, IReadOnlyList<string> ownOrdered,
        IReadOnlyDictionary<string, string>? deps, IReadOnlyList<int>? ownCalls = null)
    {
        var same = true;
        for (var i = 0; i < cells.Count && same; i++)
            same = string.Equals(cells[i].Set ?? "", i < ownSet.Count ? ownSet[i] : "", StringComparison.Ordinal)
                   && string.Equals(cells[i].Ordered ?? "", i < ownOrdered.Count ? ownOrdered[i] : "", StringComparison.Ordinal);
        if (same)
            return new HistoryBridge { Deps = deps is { Count: > 0 } ? deps : null };

        // The counts, where a position's differs from the line's own.
        IReadOnlyList<int>? calls = null;
        if (ownCalls is not null && cells.Select((c, i) => c.Calls is { } n && i < ownCalls.Count && n != ownCalls[i]).Any(differs => differs))
            calls = cells.Select((c, i) => c.Calls ?? (i < ownCalls.Count ? ownCalls[i] : 0)).ToArray();

        var entry = new HistoryBridge
        {
            ShapeSet = cells.Select(c => c.Set ?? "").ToArray(),
            ShapeOrdered = cells.Select(c => c.Ordered ?? "").ToArray(),
            Deps = deps is { Count: > 0 } ? deps : null,
            Calls = calls
        };
        // One that cannot name a position names none (Under).
        return cells.Any(c => c.Lines is null && c.Set is { Length: > 0 }) ? entry : Named(entry, cells.Select(c => c.Lines ?? []).ToArray());
    }

    /// <summary>The bridge with the calls of each position, as a shapes line of the rule's own and the indices into it.</summary>
    private static HistoryBridge Named(HistoryBridge bridge, IReadOnlyList<IReadOnlyList<string>> lines)
    {
        var shapes = HistoryShapes.Create(lines.SelectMany(l => l));
        var index = shapes.Calls.Select((line, n) => (line, n)).ToDictionary(p => p.line, p => p.n, StringComparer.Ordinal);
        return bridge with
        {
            ShapesHash = shapes.Hash,
            CallSets = lines.Select(l => (IReadOnlyList<int>?)l.Select(line => index[line]).OrderBy(n => n).ToArray()).ToArray(),
            Shapes = shapes
        };
    }

    /// <summary>The renamed pairs of several lines' bridges for one rule, as one map.</summary>
    public static IReadOnlyDictionary<string, string>? MergedDeps(IEnumerable<HistoryBridge> bridges)
    {
        var merged = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var bridge in bridges)
            foreach (var pair in bridge.Deps ?? new Dictionary<string, string>())
                merged.TryAdd(pair.Key, pair.Value);
        return merged.Count > 0 ? merged : null;
    }

    /// <summary>
    /// The rule a fold of <paramref name="runs"/> records its fingerprints under: one every run with fingerprints reaches,
    /// by its own rule or through its bridge, the newest such; null when they share none. A run made under an older rule
    /// reaches no newer one, so a fold of a 5.16.1 shard and an R1 shard records the older rule, through the newer
    /// shard's bridge (#192 R1), where until then it recorded no fingerprints.
    /// </summary>
    public static string? FoldRule(IEnumerable<HistoryRun> runs)
    {
        var shaped = runs.Where(r => r.ShapeSet is not null).ToList();
        var common = Reached(shaped);
        if (common.Count == 0)
            return null;
        var own = shaped.Select(HistoryBridge.RuleOf).ToList();
        return common.OrderByDescending(r => VersionOf(r) ?? 0).ThenByDescending(r => own.Count(o => o == r)).ThenBy(r => r, StringComparer.Ordinal).First();
    }

    /// <summary>The rules besides <paramref name="foldRule"/> every run with fingerprints reaches: what the fold bridges.</summary>
    public static IReadOnlyList<string> FoldBridges(IEnumerable<HistoryRun> runs, string foldRule) =>
        Reached(runs.Where(r => r.ShapeSet is not null)).Where(r => !string.Equals(r, foldRule, StringComparison.Ordinal))
            .OrderBy(r => r, StringComparer.Ordinal).ToArray();

    /// <summary>
    /// The rule to claim for rows whose runs share none: the one most of the rows can be read under, the newest such; null when none of them has a
    /// fingerprint.
    /// </summary>
    /// <param name="runOfEachRow">The run each row is from.</param>
    public static string? WidestRule(IEnumerable<HistoryRun> runOfEachRow) =>
        runOfEachRow.Where(r => r.ShapeSet is not null).SelectMany(RulesOf).GroupBy(rule => rule, StringComparer.Ordinal)
            .OrderByDescending(rows => rows.Count()).ThenByDescending(rows => VersionOf(rows.Key) ?? 0).FirstOrDefault()?.Key;

    /// <summary>The rules a run's fingerprints can be read under: its own, and those it bridges.</summary>
    public static HashSet<string> RulesOf(HistoryRun run) =>
        new(run.Bridge?.Keys ?? (IEnumerable<string>)[], StringComparer.Ordinal) { HistoryBridge.RuleOf(run) };

    private static HashSet<string> Reached(IEnumerable<HistoryRun> runs)
    {
        HashSet<string>? common = null;
        foreach (var run in runs)
        {
            var reached = RulesOf(run);
            if (common is null) common = reached;
            else common.IntersectWith(reached);
        }
        return common ?? new HashSet<string>(StringComparer.Ordinal);
    }

    /// <summary>
    /// A position of <paramref name="run"/> under <paramref name="rule"/>: its own where the rule is its own, else its bridge's.
    /// A run with no fingerprints has none under any rule: a fold reaches its rule through the runs that have them, and
    /// holds such a run's positions empty.
    /// </summary>
    public static Cell CellUnder(HistoryRun run, string rule, int position, IReadOnlyList<string>? ownLines) =>
        run.ShapeSet is null
            ? new Cell(run.ShapeSetAt(position), run.ShapeOrderedAt(position), ownLines)
            : string.Equals(HistoryBridge.RuleOf(run), rule, StringComparison.Ordinal)
                ? new Cell(run.ShapeSetAt(position), run.ShapeOrderedAt(position), ownLines, run.CallsAt(position))
                : CellAt(run, run.Bridge![rule], position, ownLines);

    /// <summary>A dependency pair of <paramref name="run"/> as <paramref name="rule"/> named it.</summary>
    public static string PairUnder(HistoryRun run, string rule, string pair) =>
        !string.Equals(HistoryBridge.RuleOf(run), rule, StringComparison.Ordinal) && run.Bridge?.GetValueOrDefault(rule)?.Deps is { } renamed
            ? renamed.GetValueOrDefault(pair, pair)
            : pair;

    /// <summary>
    /// The renamed pairs of a fold's bridge for <paramref name="bridgeRule"/>: each line's pairs as the fold's rule named
    /// them, to the name the bridge's rule gave them.
    /// </summary>
    public static IReadOnlyDictionary<string, string>? FoldDeps(IEnumerable<HistoryRun> runs, string foldRule, string bridgeRule)
    {
        var merged = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var run in runs)
            foreach (var pair in run.Deps ?? [])
            {
                var from = PairUnder(run, foldRule, pair);
                var to = PairUnder(run, bridgeRule, pair);
                if (!string.Equals(from, to, StringComparison.Ordinal))
                    merged.TryAdd(from, to);
            }
        return merged.Count > 0 ? merged : null;
    }

    /// <summary>The built-in version and the consumer's rules hash a rule key names.</summary>
    public static (int Version, string? ShapeRules) Parts(string rule)
    {
        var plus = rule.IndexOf('+', StringComparison.Ordinal);
        return (VersionOf(rule) ?? 1, plus < 0 ? null : rule[(plus + 1)..]);
    }

    /// <summary>The rules every one of the lines bridges: a fold cannot claim a bridge one of its lines lacks.</summary>
    public static IReadOnlyList<string> CommonRules(IEnumerable<HistoryRun> runs)
    {
        HashSet<string>? common = null;
        foreach (var run in runs)
        {
            var rules = run.Bridge?.Keys ?? (IEnumerable<string>)[];
            if (common is null) common = new HashSet<string>(rules, StringComparer.Ordinal);
            else common.IntersectWith(rules);
        }
        return common is null ? [] : common.OrderBy(r => r, StringComparer.Ordinal).ToArray();
    }

    /// <summary>
    /// The run's fingerprints, calls and dependency pairs under a kept rule, from each position's raw calls; an empty
    /// entry when the rule changes none of the fingerprints. <paramref name="renamed"/> is what the version renames
    /// (<see cref="InteractionShape.RenamedDependencies"/>), which no pattern changes; <paramref name="heads"/> what the
    /// run's statements template to, shared by every rule it is read under.
    /// </summary>
    public static HistoryBridge Under(int version, HistoryShapeRules? rules, IReadOnlyList<IReadOnlyList<HistoryRawCall>> positions,
        IReadOnlyDictionary<string, string>? renamed, IReadOnlyList<string> ownSet, IReadOnlyList<string> ownOrdered, IReadOnlyList<int>? ownCalls, StatementHeads heads)
    {
        var set = new string[positions.Count];
        var ordered = new string[positions.Count];
        var counts = new int[positions.Count];
        // A rule before 13 writes text of the test's own into some lines. A bridge to one that did so here names no calls: the ledger would
        // hold that text for as long as the bridge is needed. None, and not all but those: every Kronikol before 5.38.0 takes a position that
        // is left out for one that made no calls, and a bridge that names none for one whose calls are the run's own, as most of them are.
        var tells = positions.Any(calls => calls.Any(call => InteractionShape.TellsWhatWasSent(call, rules, version, heads)));
        var lines = new IReadOnlyList<string>[positions.Count];
        var differs = false;
        for (var i = 0; i < positions.Count; i++)
        {
            // A position with no fingerprint, a failure whose calls are in a report that is not here (#231), has none under any rule.
            if (ownSet[i].Length == 0)
            {
                (set[i], ordered[i], lines[i]) = ("", "", []);
                continue;
            }
            var calls = InteractionShape.Calls(positions[i], rules, version, heads);
            (set[i], ordered[i], counts[i]) = InteractionShape.Fingerprint(calls);
            if (!tells)
                lines[i] = calls.Select(c => c.ToString()).Distinct(StringComparer.Ordinal).ToArray();
            differs |= !string.Equals(set[i], ownSet[i], StringComparison.Ordinal) || !string.Equals(ordered[i], ownOrdered[i], StringComparison.Ordinal);
        }

        var entry = new HistoryBridge { Deps = renamed is { Count: > 0 } ? renamed : null };
        if (!differs)
            return entry;

        entry = entry with
        {
            ShapeSet = set,
            ShapeOrdered = ordered,
            // A call one rule records and the other does not moves the count with the order, so only a changed position can
            // count differently.
            Calls = ownCalls is not null && !counts.SequenceEqual(ownCalls) ? counts : null
        };
        return tells ? entry : Named(entry, lines);
    }

    /// <summary>
    /// <paramref name="run"/> with a bridge under each of <paramref name="rules"/> it lacks, made from its raw calls: the rules
    /// the lines of its suite were made under (<see cref="HistoryLedger.RulesOf"/>), which hold the consumer's earlier
    /// patterns. A run that read its ledger makes them at its end; for one that did not, a reader that has a ledger makes
    /// them from the fragment (plans/CALL_OPERATION_AND_ORIGIN_PLAN.md 4.8, Q18). Each pair of version and patterns a line was
    /// made under, and not every version crossed with every set of patterns: with three earlier sets that was a fragment of
    /// 20 MB where the pairs are 4.6 (plans/HISTORY_SIZE_PLAN.md 5.1). The run as it was when there are no raw calls or no
    /// fingerprints.
    /// </summary>
    public static HistoryRun WithRules(HistoryRun run, HistoryRawCalls? raw, IReadOnlyList<HistoryRule> rules)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(rules);
        if (raw is null || run.ShapeSet is not { } ownSet || run.ShapeOrdered is not { } ownOrdered || raw.Order.Count != ownSet.Count)
            return run;

        var own = HistoryBridge.RuleKey(run.ShapeVersion, run.ShapeRules);
        Dictionary<string, HistoryBridge>? bridge = null;
        IReadOnlyList<HistoryRawCall>[]? positions = null;
        var heads = new StatementHeads();
        foreach (var (version, patterns) in rules)
        {
            var key = HistoryBridge.RuleKey(version, patterns?.Hash);
            if (key == own || (bridge ?? run.Bridge)?.ContainsKey(key) == true)
                continue;

            // What a version renames no pattern changes, so the run's own bridge to the version has it; a version the run
            // made no bridge to is not one its calls can be read under.
            IReadOnlyDictionary<string, string>? renamed = null;
            if (version != run.ShapeVersion)
            {
                if (run.Bridge?.GetValueOrDefault(HistoryBridge.RuleKey(version, run.ShapeRules)) is not { } sameVersion)
                    continue;
                renamed = sameVersion.Deps;
            }

            positions ??= Enumerable.Range(0, raw.Order.Count).Select(raw.At).ToArray();
            bridge ??= new Dictionary<string, HistoryBridge>(run.Bridge ?? new Dictionary<string, HistoryBridge>(), StringComparer.Ordinal);
            bridge[key] = Under(version, patterns, positions, renamed, ownSet, ownOrdered, run.Calls, heads);
        }
        return bridge is null ? run : run with { Bridge = bridge };
    }
}

/// <summary>A rule runs were fingerprinted under: a built-in version Kronikol keeps, and the consumer's patterns, null for none.</summary>
/// <param name="Version">The built-in version (<see cref="InteractionShape.KeptVersions"/>).</param>
/// <param name="Patterns">The consumer's patterns as a line recorded them, compiled.</param>
internal sealed record HistoryRule(int Version, HistoryShapeRules? Patterns);
