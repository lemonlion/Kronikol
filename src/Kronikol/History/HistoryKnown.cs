namespace Kronikol.History;

/// <summary>
/// What a ledger's lines say once for every run that needs it (plans/HISTORY_SIZE_PLAN.md 5.2): what each scenario is called,
/// each call by its hash, and each set of calls by its fingerprint. A reader names a run's scenarios and calls from it, and a
/// writer adds only what it does not hold.
/// </summary>
/// <remarks>
/// Every key comes from what it stands for: a scenario's is its stable id, a call's and a set's the first eight hex digits of a
/// hash over them, as <c>shapeSet</c> has always been. So two branches that both add an entry add the same line's worth, and a
/// union merge cannot confuse two. Eight digits are 32 bits, so two calls will share a hash somewhere: a line that would need
/// one key for two things is written whole instead (<see cref="HistorySmallerLines"/>).
/// </remarks>
internal sealed class HistoryKnown
{
    /// <summary>What a <c>scenarios</c> line calls a scenario.</summary>
    internal readonly record struct Label(string Name, string Feature, string? Source);

    private readonly Dictionary<string, Label> _labels = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _calls = new(StringComparer.Ordinal);

    /// <summary>From the start with the set of no calls, whose fingerprint says all there is to say: no line has to.</summary>
    private readonly Dictionary<string, IReadOnlyList<string>> _sets = new(StringComparer.Ordinal) { [HistorySets.NoCalls] = [] };

    /// <summary>The calls by their hash.</summary>
    public IReadOnlyDictionary<string, string> Calls => _calls;

    /// <summary>The sets of calls by their fingerprint, each as its calls' hashes.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> Sets => _sets;

    /// <summary>What the last <c>scenarios</c> line to describe a scenario calls it.</summary>
    public bool TryLabel(string stableId, out Label label) => _labels.TryGetValue(stableId, out label);

    /// <summary>Takes a <c>scenarios</c> line: the last line to describe a scenario is the one that counts.</summary>
    public void Take(HistoryScenarios scenarios)
    {
        foreach (var entry in scenarios.Entries)
            _labels[entry.StableId] = new Label(entry.Name, entry.Feature, entry.Source);
    }

    /// <summary>Takes a <c>sets</c> line.</summary>
    public void Take(HistorySets sets)
    {
        foreach (var (hash, call) in sets.Calls)
            _calls[hash] = call;
        foreach (var (fingerprint, calls) in sets.Sets)
            _sets[fingerprint] = calls;
    }

    /// <summary>
    /// The calls a set fingerprint stands for, sorted; null when no line names the set, or one of its calls: a set read back
    /// with a call missing would read as that call gone.
    /// </summary>
    public IReadOnlyList<string>? CallsOf(string? shapeSet)
    {
        if (shapeSet is not { Length: > 0 } || !_sets.TryGetValue(shapeSet, out var hashes))
            return null;
        var calls = new string[hashes.Count];
        for (var i = 0; i < calls.Length; i++)
        {
            if (!_calls.TryGetValue(hashes[i], out var call))
                return null;
            calls[i] = call;
        }
        return calls;
    }

    /// <summary>
    /// <paramref name="roster"/> as a reader has it: by the names its own line gives, and where that gives none, as a line in
    /// the smaller form does and one an older Kronikol wrote back from it, by what the ledger describes the scenario as. So a
    /// title that changed reads as today's in every run of a suite in the smaller form, and a roster of the larger form is no
    /// other line's to rename: one branch's titles are not another's.
    /// </summary>
    public HistoryRoster Name(HistoryRoster roster)
    {
        string[]? names = null, features = null;
        string?[]? sources = null;
        for (var i = 0; i < roster.Count; i++)
        {
            if (roster.NamesAt(i) || !_labels.TryGetValue(roster.Ids[i], out var label))
                continue;
            names ??= [.. roster.Names];
            features ??= [.. roster.Features];
            sources ??= [.. roster.Sources];
            (names[i], features[i], sources[i]) = (label.Name, label.Feature, label.Source);
        }
        return names is null ? roster : roster with { Names = names, Features = features!, Sources = sources! };
    }
}

/// <summary>A <c>scenarios</c> line: what scenarios are called, each said once and again only when its name or its feature changes.</summary>
internal sealed record HistoryScenarios(IReadOnlyList<HistoryRosterEntry> Entries);

/// <summary>A <c>sets</c> line: calls by their hash, and sets of calls by their fingerprint, as their calls' hashes in the order the fingerprint hashes them.</summary>
internal sealed record HistorySets(IReadOnlyList<KeyValuePair<string, string>> Calls, IReadOnlyList<KeyValuePair<string, IReadOnlyList<string>>> Sets)
{
    /// <summary>The fingerprint of a scenario that made no calls.</summary>
    public static readonly string NoCalls = Fingerprint([]);

    /// <summary>The fingerprint a set of calls has, <c>shapeSet</c>'s: a hash over the distinct calls, sorted (<see cref="InteractionShape.Fingerprint"/>).</summary>
    public static string Fingerprint(IEnumerable<string> calls) =>
        InteractionShape.Hash8(string.Join("\n", calls.Distinct(StringComparer.Ordinal).OrderBy(c => c, StringComparer.Ordinal)));
}
