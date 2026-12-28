namespace Kronikol.History;

/// <summary>
/// The lines of a run that say only what the run adds to its ledger (plans/HISTORY_SIZE_PLAN.md 5.2). A roster is its ids; what
/// the scenarios are called is a <c>scenarios</c> line's, written when a name is new. A run line gives each position's
/// fingerprint; the calls a fingerprint stands for are a <c>sets</c> line's, written when the set is new. And a run line leaves
/// out what a reader takes as absent anyway: a list of errors with none in it, attempts nobody counted, and the ordered
/// fingerprints unless the run asked for reorders. The format's version is still 1, since every released reader takes each of
/// these members as absent and reads past the two new kinds of line.
/// </summary>
/// <remarks>
/// Written before the smaller form, the ledger of a suite of 5,000 scenarios grew by half a megabyte a run, nine tenths of it
/// said in the file already (#246).
/// </remarks>
internal static class HistorySmallerLines
{
    /// <summary>
    /// Whether the lines of <paramref name="run"/> may be in the smaller form: every shard of it ran on a Kronikol that reads
    /// the form, since a suite's own package reads its lines at the end of each run. One that says no version, an import from
    /// another tool among them, gets the lines every Kronikol names things from.
    /// </summary>
    public static bool MayBe(HistoryRun run) => HistoryVersions.Reads(run.OldestGenerator ?? run.Generator, HistoryFormat.SmallerLinesSince);

    /// <summary>
    /// Whether a suite's older lines may be written smaller: its newest run is in the smaller form itself, so every shard of
    /// it ran on a Kronikol that reads one. A run in the larger form says that one did not: by <see cref="HistoryRun.OldestGenerator"/>,
    /// and where an older tool folded the shards, whose line names the newest alone, by its form. Its roster's line says nothing: the
    /// run may name one an older run wrote. A line in the larger form names its calls, and writes the attempts nobody counted and the
    /// errors there were none of.
    /// </summary>
    /// <param name="newest">The suite's newest run line.</param>
    public static bool MayBeWritten(HistoryRun newest) =>
        MayBe(newest) && newest.ShapesHash is null && newest.CallSets is null
        && (newest.Attempts.Length == 0 || newest.Attempts.Any(a => a != HistoryFormat.AttemptUnknown))
        && (newest.Errors is null || newest.Errors.Any(e => e is not null));

    /// <summary>
    /// The lines a ledger lacks for a reader to read <paramref name="roster"/> by its own names: none where it does already,
    /// from <paramref name="held"/>, the last line of its hash, and what <paramref name="known"/> describes; else the scenarios
    /// that are not described so, and the roster behind them. The last roster line of a hash is the one that counts, so a branch
    /// that described a scenario anew and is merged behind one that named it another way in a line of the larger form has said
    /// its names last. Null when the smaller form cannot say it, one id having two names.
    /// </summary>
    public static IReadOnlyList<string>? Of(HistoryRoster roster, HistoryKnown known, HistoryRoster? held)
    {
        if (held is not null && known.Name(held).SameNamesAs(roster))
            return [];
        if (roster.IdsWithTwoNames() is not null)
            return null;

        var lines = new List<string>(2);
        var fresh = roster.Entries().DistinctBy(e => e.StableId, StringComparer.Ordinal)
            .Where(e => !known.TryLabel(e.StableId, out var label) || label.Name != e.Name || label.Feature != e.Feature).ToArray();
        if (fresh.Length > 0)
        {
            var scenarios = new HistoryScenarios(fresh);
            known.Take(scenarios);
            lines.Add(HistoryJson.ScenariosLine(scenarios));
        }
        lines.Add(HistoryJson.SmallerRosterLine(roster));
        return lines;
    }

    /// <summary>
    /// The lines that give <paramref name="known"/> the sets of calls of <paramref name="run"/> it does not hold, and the run
    /// itself; null when the smaller form cannot say it: two sets under one fingerprint, two calls under one hash, a set that is
    /// not what its fingerprint hashes, or one that has no fingerprint.
    /// </summary>
    /// <param name="run">The run, its bridges' calls in memory (<see cref="HistoryBridges.WithShapes"/>).</param>
    /// <param name="shapes">What its call sets index into.</param>
    /// <param name="known">What the ledger says already; takes what these lines add.</param>
    /// <param name="keepOrdered">Whether the ordered fingerprints stay, for a suite that reads reorders.</param>
    public static IReadOnlyList<string>? Of(HistoryRun run, HistoryShapes? shapes, HistoryKnown known, bool keepOrdered)
    {
        var calls = new Dictionary<string, string>(StringComparer.Ordinal);
        var sets = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        if (!Take(run.ShapeSet, run.CallSets, shapes))
            return null;
        foreach (var bridge in run.Bridge?.Values ?? [])
            if (!Take(bridge.ShapeSet, bridge.CallSets, bridge.Shapes))
                return null;

        var lines = new List<string>(2);
        if (sets.Count > 0 || calls.Count > 0)
        {
            var added = new HistorySets([.. calls], [.. sets]);
            known.Take(added);
            lines.Add(HistoryJson.SetsLine(added));
        }
        lines.Add(HistoryJson.RunLine(Smaller(run, keepOrdered)));
        return lines;

        // Each distinct set of the run once: thousands of positions share a few hundred.
        bool Take(IReadOnlyList<string>? fingerprints, IReadOnlyList<IReadOnlyList<int>?>? callSets, HistoryShapes? of)
        {
            if (callSets is null || of is null)
                return true;
            if (fingerprints?.Count != callSets.Count)
                return false;
            var taken = new Dictionary<string, IReadOnlyList<int>>(StringComparer.Ordinal);
            for (var i = 0; i < callSets.Count; i++)
            {
                // Calls the run does not name: nothing to say here.
                if (callSets[i] is not { } set)
                    continue;
                var fingerprint = fingerprints[i];
                if (fingerprint.Length == 0)
                {
                    if (set.Count > 0)
                        return false;
                    continue;
                }
                if (taken.TryGetValue(fingerprint, out var same))
                {
                    if (!same.SequenceEqual(set))
                        return false;
                    continue;
                }
                taken[fingerprint] = set;

                var texts = new string[set.Count];
                for (var n = 0; n < texts.Length; n++)
                {
                    if (of.At(set[n]) is not { } text)
                        return false;
                    texts[n] = text;
                }
                if (!string.Equals(HistorySets.Fingerprint(texts), fingerprint, StringComparison.Ordinal))
                    return false;

                var hashes = texts.Select(InteractionShape.Hash8).ToArray();
                for (var n = 0; n < texts.Length; n++)
                {
                    if ((calls.GetValueOrDefault(hashes[n]) ?? known.Calls.GetValueOrDefault(hashes[n])) is not { } held)
                        calls[hashes[n]] = texts[n];
                    else if (!string.Equals(held, texts[n], StringComparison.Ordinal))
                        return false;
                }
                if ((sets.GetValueOrDefault(fingerprint) ?? known.Sets.GetValueOrDefault(fingerprint)) is not { } heldSet)
                    sets[fingerprint] = hashes;
                else if (!heldSet.SequenceEqual(hashes, StringComparer.Ordinal))
                    return false;
            }
            return true;
        }
    }

    /// <summary>
    /// A run read from a ledger with its calls spelled out in memory, whichever form its line has, so a writer that builds a
    /// line from it can write them: what a fragment holds. A fingerprint no line names keeps its place with no calls beside it.
    /// </summary>
    public static (HistoryRun Run, HistoryShapes? Shapes) Spelled(HistoryRun run, HistoryKnown known, Func<string, HistoryShapes?> shapesOf)
    {
        run = HistoryBridges.WithShapes(run, shapesOf);
        if (run.Bridge is { Count: > 0 } bridges)
            run = run with
            {
                Bridge = bridges.ToDictionary(p => p.Key, p =>
                {
                    if (p.Value.CallSets is not null || p.Value.ShapeSet is not { } under)
                        return p.Value;
                    var (named, sets) = Spell(under, known);
                    return p.Value with { Shapes = named, ShapesHash = named?.Hash, CallSets = sets };
                }, StringComparer.Ordinal)
            };
        if (run.CallSets is not null || run.ShapeSet is not { } own)
            return (run, run.ShapesHash is { } hash ? shapesOf(hash) : null);
        var (shapes, callSets) = Spell(own, known);
        return (run with { ShapesHash = shapes?.Hash, CallSets = callSets }, shapes);
    }

    private static (HistoryShapes? Shapes, IReadOnlyList<IReadOnlyList<int>?>? CallSets) Spell(IReadOnlyList<string> fingerprints, HistoryKnown known)
    {
        var calls = fingerprints.Distinct(StringComparer.Ordinal).ToDictionary(f => f, known.CallsOf, StringComparer.Ordinal);
        if (calls.Values.All(c => c is null))
            return (null, null);
        var shapes = HistoryShapes.Create(calls.Values.OfType<IReadOnlyList<string>>().SelectMany(c => c));
        var index = shapes.Calls.Select((line, n) => (line, n)).ToDictionary(p => p.line, p => p.n, StringComparer.Ordinal);
        var sets = calls.ToDictionary(p => p.Key, p => (IReadOnlyList<int>?)p.Value?.Select(line => index[line]).OrderBy(n => n).ToArray(), StringComparer.Ordinal);
        return (shapes, fingerprints.Select(f => sets[f]).ToArray());
    }

    /// <summary>The run without what the smaller form leaves out.</summary>
    public static HistoryRun Smaller(HistoryRun run, bool keepOrdered)
    {
        var failed = run.Errors?.Any(e => e is not null) == true;
        return run with
        {
            ShapesHash = null,
            CallSets = null,
            ShapeOrdered = keepOrdered ? run.ShapeOrdered : null,
            // A pass on retry keeps the failure it recovered from, so it is the errors that are asked and not the results.
            Errors = failed ? run.Errors : null,
            Attempts = run.Attempts.Any(a => a != HistoryFormat.AttemptUnknown) ? run.Attempts : "",
            Bridge = run.Bridge?.ToDictionary(p => p.Key,
                p => p.Value with { ShapesHash = null, CallSets = null, Shapes = null, ShapeOrdered = keepOrdered ? p.Value.ShapeOrdered : null }, StringComparer.Ordinal)
        };
    }
}
