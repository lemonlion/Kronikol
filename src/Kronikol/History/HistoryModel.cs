using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Kronikol.History;

/// <summary>One scenario of a roster: its identity and the labels a surface needs to name it.</summary>
/// <param name="StableId">The cross-run identity, as <c>ScenarioStableId.Compute</c> produced it.</param>
/// <param name="Name">The scenario's display name at the time of the run.</param>
/// <param name="Feature">The feature it belonged to.</param>
/// <param name="Source">Where it is written — <c>path:line</c> — when the lane supplied one; a third rename signal (§7.4).</param>
public sealed record HistoryRosterEntry(string StableId, string Name, string Feature, string? Source);

/// <summary>
/// The ordered scenario list a run's results are positional against. Interned: the ledger writes a roster
/// once and every run line references it by hash, which is what keeps fifty runs of two hundred scenarios
/// at 228&#160;KB rather than repeating two hundred sixteen-hex ids on every line.
///
/// <para>The key is a <b>content hash and never a counter</b>. Under <c>merge=union</c> git keeps both
/// branches' lines; two rosters that differ but share a sequential key merge into a file nothing can read
/// correctly, silently. The same scenario set therefore yields the same key, so union de-duplicates the
/// line, and a different set yields a different key (§3.1).</para>
///
/// <para>An id may appear more than once — a <c>[Theory]</c> with repeated data, the same example row in
/// two <c>Examples:</c> blocks, a retried scenario — and each holder gets a slot, so the second is not
/// silently dropped (§5.5).</para>
/// </summary>
public sealed record HistoryRoster
{
    /// <summary>The content hash: the first sixteen hex of SHA-256 over the suite and the ids joined with <c>|</c>.</summary>
    public required string Hash { get; init; }

    /// <summary>The suite the roster belongs to; null when the run's suite did not resolve.</summary>
    public required string? Suite { get; init; }

    /// <summary>The stable ids, in run order, repeated where a scenario ran more than once.</summary>
    public required IReadOnlyList<string> Ids { get; init; }

    /// <summary>For each position, which holder of that id it is: 0 for the first, 1 for the second.</summary>
    public required IReadOnlyList<int> Slots { get; init; }

    /// <summary>The scenario display names, positionally.</summary>
    public required IReadOnlyList<string> Names { get; init; }

    /// <summary>The feature names, positionally.</summary>
    public required IReadOnlyList<string> Features { get; init; }

    /// <summary>The source locations (<c>path:line</c>), positionally; null where the lane had none.</summary>
    public required IReadOnlyList<string?> Sources { get; init; }

    /// <summary>How many positions the roster has.</summary>
    public int Count => Ids.Count;

    /// <summary>
    /// Whether the roster names any scenario. A line in the smaller form (<see cref="HistorySmallerLines"/>) names none, and nor
    /// does what an older Kronikol wrote back from one: read with the rest of the file, it is named from the <c>scenarios</c>
    /// lines (<see cref="HistoryKnown.Name"/>).
    /// </summary>
    internal bool NamesItself => Enumerable.Range(0, Count).Any(NamesAt);

    /// <summary>Whether the roster says what the scenario at a position is called: its feature is enough, for a test that has no name.</summary>
    internal bool NamesAt(int position) => Names[position].Length > 0 || Features[position].Length > 0;

    /// <summary>
    /// The ids the roster gives two names or two features, which two legs that call one scenario differently do; null when it
    /// gives none. What such an id is called is this run's own to say, so its roster keeps its names on its line.
    /// </summary>
    internal IReadOnlySet<string>? IdsWithTwoNames()
    {
        HashSet<string>? twice = null;
        Dictionary<string, int>? first = null;
        for (var i = 0; i < Ids.Count; i++)
        {
            if (Slots[i] == 0)
                continue;
            if (first is null)
            {
                first = new Dictionary<string, int>(StringComparer.Ordinal);
                for (var n = 0; n < Ids.Count; n++)
                    first.TryAdd(Ids[n], n);
            }
            var other = first[Ids[i]];
            if (Names[other] != Names[i] || Features[other] != Features[i])
                (twice ??= new HashSet<string>(StringComparer.Ordinal)).Add(Ids[i]);
        }
        return twice;
    }

    /// <summary>
    /// Whether two rosters of one hash name their scenarios and features alike. The hash covers the suite and the ids
    /// alone, so a run whose titles changed while its ids did not (a title the rule reads better, kept to its id) has a
    /// roster of the same hash and other names: the writer writes it again, and the reader, which keeps the last line
    /// of each hash, shows today's titles (plans/TITLES_AS_WRITTEN_PLAN.md B5).
    /// </summary>
    internal bool SameNamesAs(HistoryRoster other) =>
        Names.SequenceEqual(other.Names, StringComparer.Ordinal) && Features.SequenceEqual(other.Features, StringComparer.Ordinal);

    /// <summary>The roster for a list of scenarios, in the order given, with slots numbered and the hash computed.</summary>
    public static HistoryRoster Create(string? suite, IReadOnlyList<HistoryRosterEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);

        var ids = new string[entries.Count];
        var slots = new int[entries.Count];
        var names = new string[entries.Count];
        var features = new string[entries.Count];
        var sources = new string?[entries.Count];
        var seen = new Dictionary<string, int>(StringComparer.Ordinal);

        for (var i = 0; i < entries.Count; i++)
        {
            var entry = entries[i];
            ids[i] = entry.StableId;
            seen.TryGetValue(entry.StableId, out var holders);
            slots[i] = holders;
            seen[entry.StableId] = holders + 1;
            names[i] = entry.Name;
            features[i] = entry.Feature;
            sources[i] = entry.Source;
        }

        return new HistoryRoster
        {
            Hash = ComputeHash(suite, ids),
            Suite = suite,
            Ids = ids,
            Slots = slots,
            Names = names,
            Features = features,
            Sources = sources
        };
    }

    /// <summary>
    /// The content hash of a suite's id sequence — the same suite and sequence always yield the same key.
    /// The suite is part of it so that a roster names one suite unambiguously, and two suites that happen
    /// to share ids keep their own rosters.
    /// </summary>
    public static string ComputeHash(string? suite, IEnumerable<string> ids)
    {
        var joined = (suite ?? "\u0001") + "\n" + string.Join("|", ids);
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(joined));
        return Convert.ToHexString(hash)[..16].ToLowerInvariant();
    }

    /// <summary>
    /// The position of a scenario in this roster, or -1. A scan of the roster: right for one lookup, and
    /// quadratic when asked once per scenario, which is why the analyzer indexes a roster instead (#91).
    /// </summary>
    public int IndexOf(string stableId, int slot = 0)
    {
        for (var i = 0; i < Ids.Count; i++)
            if (Slots[i] == slot && string.Equals(Ids[i], stableId, StringComparison.Ordinal))
                return i;
        return -1;
    }

    /// <summary>The entries, positionally.</summary>
    public IEnumerable<HistoryRosterEntry> Entries()
    {
        for (var i = 0; i < Ids.Count; i++)
            yield return new HistoryRosterEntry(Ids[i], Names[i], Features[i], Sources[i]);
    }
}

/// <summary>
/// The distinct templated calls a run made, sorted, interned like a roster: the ledger writes the list
/// once and every run line whose scenarios made the same calls references it by hash, each position
/// carrying its calls as indices into the list (<see cref="HistoryRun.CallSets"/>). It is what lets a
/// behaviour verdict name the call that appeared or disappeared rather than only count. Content-hashed
/// for the reason a roster is (§3.1): the same calls yield the same key, so a union merge de-duplicates
/// the line and never glues two lists under one key.
/// </summary>
public sealed record HistoryShapes
{
    /// <summary>The content hash: the first sixteen hex of SHA-256 over the calls joined with a newline.</summary>
    public required string Hash { get; init; }

    /// <summary>The distinct call lines (<c>caller&gt;service method uri status</c>), sorted ordinally.</summary>
    public required IReadOnlyList<string> Calls { get; init; }

    /// <summary>How many distinct calls the list holds.</summary>
    public int Count => Calls.Count;

    /// <summary>The list for a run's calls, de-duplicated and sorted, with the hash computed.</summary>
    public static HistoryShapes Create(IEnumerable<string> calls)
    {
        ArgumentNullException.ThrowIfNull(calls);
        var sorted = calls.Distinct(StringComparer.Ordinal).OrderBy(c => c, StringComparer.Ordinal).ToArray();
        return new HistoryShapes { Hash = ComputeHash(sorted), Calls = sorted };
    }

    /// <summary>The hash a list of calls keys under.</summary>
    public static string ComputeHash(IEnumerable<string> calls)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\n", calls)));
        return Convert.ToHexString(hash)[..16].ToLowerInvariant();
    }

    /// <summary>The call line at an index, or null past the end.</summary>
    public string? At(int index) => index >= 0 && index < Calls.Count ? Calls[index] : null;
}

/// <summary>
/// One run of one suite: its identity, and one result per roster position. Everything positional is
/// aligned with the roster the line references by hash. Fields that a milestone had not yet learned to
/// fill are still written from v1 with a defined unknown encoding, so surfacing them later needs no
/// format version (§3.5).
/// </summary>
public sealed record HistoryRun
{
    /// <summary>
    /// <c>gh:&lt;runId&gt;:&lt;attempt&gt;</c> on GitHub Actions, <c>ado:&lt;buildId&gt;:1</c> on Azure
    /// DevOps, <c>local:&lt;stamp&gt;:&lt;hash&gt;</c> otherwise. The provider's run id is what makes eight
    /// shards one run; the attempt is what keeps a re-run from erasing the failure it re-ran (§3.3).
    /// </summary>
    public required string Id { get; init; }

    /// <summary>
    /// The ids the run is known to be recorded under, <see cref="Id"/> among them (#230): the ones its report says, more than one for
    /// a merge of runs that each went by an id of their own, or the ones a ledger was found to hold it under. Null while nothing says.
    /// Never written on a line.
    /// </summary>
    internal IReadOnlyList<string>? Ids { get; init; }

    /// <summary>
    /// The id the run's CI variables give (<see cref="HistoryRunBuilder.CiRunId"/>), which is not the one it goes by where its host set one;
    /// null off CI, and on a run read from a ledger. An import that did not know the host's recorded the run under this one (#230). Never written.
    /// </summary>
    internal string? CiId { get; init; }

    /// <summary>Whether a ledger line with <paramref name="id"/> is this run's own.</summary>
    internal bool IsRecordedAs(string? id) =>
        id is not null && (string.Equals(id, Id, StringComparison.Ordinal) || Ids?.Contains(id, StringComparer.Ordinal) == true);

    /// <summary>
    /// Whether a ledger line with <paramref name="id"/> ends this run's history: the one under the id it goes by, the newest of its
    /// own, or an earlier attempt of the same CI run, which tested the same commit and is no run before this one
    /// (plans/RUN_IDENTITY_PLAN.md 5.4, 5.7). Its other own lines end nothing: they are left out where they stand.
    /// </summary>
    internal bool EndsHistory(string? id) =>
        id is not null && (string.Equals(id, Id, StringComparison.Ordinal) || HistoryRunBuilder.IsEarlierAttempt(id, Id));

    /// <summary>The suite; null when it did not resolve, and recorded as such rather than as a name.</summary>
    public required string? Suite { get; init; }

    /// <summary>
    /// Whether the run is a strict subset of the suite — a filtered run, a crashed half — so that every
    /// scenario it lacks is not <c>absent</c>. Null means undecided: a fragment carries an explicit value
    /// only, and the heuristic is applied against the ledger when the line is appended (§5.12).
    /// </summary>
    public required bool? Partial { get; init; }

    /// <summary>
    /// The share of the previous roster a run may lack, where the run set its own (<see cref="ReportConfigurationOptions.HistoryPartialThreshold"/>):
    /// the fragment carries it, as whoever reads the fragment judges <see cref="Partial"/> under it. A line holds none, being judged.
    /// </summary>
    internal double? PartialThreshold { get; init; }

    /// <summary>When the run finished. A label for a reader; never the ordering (§5.13).</summary>
    public required DateTimeOffset At { get; init; }

    /// <summary>The branch, or null off CI — such runs form the <c>local</c> stream (§7.5).</summary>
    public required string? Branch { get; init; }

    /// <summary>The commit the run tested, when known.</summary>
    public required string? Commit { get; init; }

    /// <summary>The CI provider's name, or null off CI.</summary>
    public required string? Provider { get; init; }

    /// <summary>The pipeline URL, when known.</summary>
    public required string? Url { get; init; }

    /// <summary>How many fragments were folded into this line; 1 for a direct append.</summary>
    public required int Shards { get; init; }

    /// <summary>The hash of the roster the positions below refer to.</summary>
    public required string RosterHash { get; init; }

    /// <summary>One <see cref="HistoryFormat"/> result character per roster position.</summary>
    public required string Results { get; init; }

    /// <summary>
    /// One attempt character per roster position; <see cref="HistoryFormat.AttemptUnknown"/> where the runner said nothing. Empty
    /// where it said nothing of any, on a line that leaves out what is absent.
    /// </summary>
    public required string Attempts { get; init; }

    /// <summary>Whole milliseconds per position, null where untimed; the whole list is absent when durations are not recorded.</summary>
    public IReadOnlyList<int?>? Durations { get; init; }

    /// <summary>Logical calls made per position — the cheap, explainable half of a behaviour change (§4).</summary>
    public IReadOnlyList<int>? Calls { get; init; }

    /// <summary>The order-insensitive interaction fingerprint per position — the primary behaviour signal (§2.4).</summary>
    public IReadOnlyList<string>? ShapeSet { get; init; }

    /// <summary>
    /// The ordered interaction fingerprint per position — the secondary, reorder-sensitive signal. Its one reader is the
    /// <c>reordered</c> verdict, so a line in the smaller form has it only when the run asked for that
    /// (<see cref="ReportConfigurationOptions.HistoryReordered"/>).
    /// </summary>
    public IReadOnlyList<string>? ShapeOrdered { get; init; }

    /// <summary>
    /// Whether the run asked for the <c>reordered</c> verdict, so its line keeps the ordered fingerprints: said by the run in
    /// process, and by its fragment for whoever records it.
    /// </summary>
    internal bool KeepsOrder { get; init; }

    /// <summary>
    /// The rule the fingerprints were made by (<see cref="InteractionShape.Version"/>): null when none are
    /// recorded, 1 for a line written before the rule was recorded. Fingerprints made by different rules
    /// are not compared.
    /// </summary>
    public int? ShapeVersion { get; init; }

    /// <summary>
    /// The hash of the consumer templating rules the fingerprints were made under
    /// (<see cref="HistoryShapeRules.Hash"/>, 3.25.0); null when there were none. With
    /// <see cref="ShapeVersion"/> it is the rule a fingerprint was made by: fingerprints made under
    /// different rules are not compared, so editing a rule costs one quiet run.
    /// </summary>
    public string? ShapeRules { get; init; }

    /// <summary>
    /// The consumer's templating rules <see cref="ShapeRules"/> is the hash of, as configured (#192 R1): recorded on
    /// every line that has rules, so a later run can fingerprint its own calls under them and bridge an edit of them,
    /// and so a pruned ledger keeps them. Null when there were none, and on a line from before R1.
    /// </summary>
    public IReadOnlyList<HistoryShapeTemplate>? ShapeTemplates { get; init; }

    /// <summary>
    /// The Kronikol that recorded the run, its version (#192 R1): the package a run in process ran on, or the one that
    /// wrote the fragment <c>history record</c> folded. Null on a line from before R1.
    /// </summary>
    public string? Generator { get; init; }

    /// <summary>
    /// The oldest Kronikol any shard or attempt of a folded run ran on; empty when one names none, and null for a run made of
    /// one and on a line that names none but <see cref="Generator"/>. The form of the run's lines is what that one can read, while
    /// <see cref="Generator"/> names the newest.
    /// </summary>
    internal string? OldestGenerator { get; init; }

    /// <summary>
    /// What the ledger the run was read from says of scenarios and calls, for a line that leaves the calls to it: so a run that is
    /// written to another ledger takes them along. Null for a run that was not read from one.
    /// </summary>
    internal HistoryKnown? NamedBy { get; init; }

    /// <summary>
    /// The members of the line this build does not know, a newer writer's, as raw JSON in the order read: every writer
    /// that writes the line again writes them back (#192 R1), so an older tool folding, pruning or compacting a ledger
    /// loses nothing a newer one recorded.
    /// </summary>
    internal IReadOnlyList<KeyValuePair<string, string>>? Unknown { get; init; }

    /// <summary>The hash of the <see cref="HistoryShapes"/> line <see cref="CallSets"/> index into; null when no call lists are recorded.</summary>
    public string? ShapesHash { get; init; }

    /// <summary>
    /// Per position, the sorted indices into the shapes list of the distinct calls the scenario made: the
    /// set the fingerprint hashes, spelled out; null at a position whose calls are not named, which is not the same as a
    /// scenario that made none. Absent on a line from before 3.17.0, when the fingerprint
    /// alone was recorded and a change could be counted but not named, and on a line in the smaller form, whose calls are
    /// found by the fingerprint (<see cref="HistoryLedger.CallsOf(string)"/>).
    /// </summary>
    public IReadOnlyList<IReadOnlyList<int>?>? CallSets { get; init; }

    /// <summary>Per position, a key into <see cref="ErrorText"/> for a failure, or null.</summary>
    public IReadOnlyList<string?>? Errors { get; init; }

    /// <summary>The error cluster keys this line references — per line and local, so a dropped line loses nothing else.</summary>
    public IReadOnlyDictionary<string, string> ErrorText { get; init; } = new Dictionary<string, string>();

    /// <summary>The distinct <c>caller&gt;service</c> pairs the run captured, sorted — the new-dependency signal (§4).</summary>
    public IReadOnlyList<string>? Deps { get; init; }

    /// <summary>
    /// The run's fingerprints under the rules other runs in its window were made by, keyed by the rule
    /// (<see cref="HistoryBridge.RuleOf(HistoryRun)"/>): what lets a run be compared with runs fingerprinted before a
    /// change of rule, rather than reading no behaviour verdict across it (#190 R0, plans/CALL_OPERATION_AND_ORIGIN_PLAN.md
    /// §4.8). Null, the usual case, when every run in the window was made by the run's own rule.
    /// </summary>
    public IReadOnlyDictionary<string, HistoryBridge>? Bridge { get; init; }

    /// <summary>
    /// The service the run was about (<see cref="ReportConfigurationOptions.ServiceId"/>, #190), or null when the run did not
    /// declare one. Not part of the stream's key; a fold of shards keeps it only when every shard has the same one.
    /// </summary>
    public string? ServiceId { get; init; }

    /// <summary>
    /// The ids the run's scenarios had under an earlier way Kronikol computed them, the old id to the id the roster holds,
    /// written while Kronikol keeps that way; null when every id is computed as it was (#192 R1, Q15). Readers apply them as
    /// they apply the alias file beside the ledger, so a change to what an id is computed from does not cut a scenario's
    /// history, and the earlier way is kept only while runs made under it can be in a window. A run whose suite no earlier
    /// release found says what its ids were with none, and that it says so is what lets it read the runs its project
    /// recorded until then (#194).
    /// </summary>
    public IReadOnlyDictionary<string, string>? Aliases { get; init; }

    /// <summary>
    /// The hash of the roster the file has for this line, on one recorded with no suite that is read as a line of its project's
    /// (<see cref="HistoryLedger.For"/>, #194); null on any other. Never written.
    /// </summary>
    internal string? RecordedRoster { get; init; }

    /// <summary>
    /// The line with the positions of <paramref name="positions"/> alone, in that order: everything it says of a position goes with the
    /// position, and what it says of the run stays. A position of <paramref name="only"/>, by its new place, keeps the result given there
    /// and nothing else.
    /// </summary>
    internal HistoryRun Keeping(IReadOnlyList<int> positions, IReadOnlyDictionary<int, char>? only = null)
    {
        IReadOnlyList<T>? Of<T>(IReadOnlyList<T>? values, T missing) =>
            values is null ? null : positions.Select((p, i) => p < values.Count && only?.ContainsKey(i) != true ? values[p] : missing).ToArray();
        return this with
        {
            Results = string.Concat(positions.Select((p, i) => only is not null && only.TryGetValue(i, out var result) ? result : ResultAt(p))),
            Attempts = Attempts.Length == 0 ? Attempts
                : string.Concat(positions.Select((p, i) => p < Attempts.Length && only?.ContainsKey(i) != true ? Attempts[p] : HistoryFormat.AttemptUnknown)),
            Durations = Of(Durations, null),
            Calls = Of(Calls, 0),
            ShapeSet = Of(ShapeSet, ""),
            ShapeOrdered = Of(ShapeOrdered, ""),
            CallSets = Of(CallSets, null),
            Errors = Of(Errors, null),
            Bridge = Bridge?.ToDictionary(p => p.Key, p => p.Value with
            {
                ShapeSet = Of(p.Value.ShapeSet, ""), ShapeOrdered = Of(p.Value.ShapeOrdered, ""), CallSets = Of(p.Value.CallSets, null), Calls = Of(p.Value.Calls, 0)
            }, StringComparer.Ordinal)
        };
    }

    /// <summary>The branch stream this run belongs to: its branch, or <c>local</c> when it has none.</summary>
    public string Stream => Branch is { Length: > 0 } branch ? branch : LocalStream;

    /// <summary>The stream a run with no branch belongs to.</summary>
    public const string LocalStream = "local";

    /// <summary>The result at a roster position, or <see cref="HistoryFormat.Absent"/> past the end.</summary>
    public char ResultAt(int position) => position >= 0 && position < Results.Length ? Results[position] : HistoryFormat.Absent;

    /// <summary>The 1-based attempt at a roster position, or null.</summary>
    public int? AttemptAt(int position) => position >= 0 && position < Attempts.Length ? HistoryFormat.AttemptOf(Attempts[position]) : null;

    /// <summary>The duration at a roster position, or null.</summary>
    public int? DurationAt(int position) => Durations is not null && position >= 0 && position < Durations.Count ? Durations[position] : null;

    /// <summary>
    /// The call count at a roster position, or null: also where the line has fingerprints and none for this position, whose calls nobody knows. The line
    /// holds a number for every position, and a 0 there would say that it made none.
    /// </summary>
    public int? CallsAt(int position) => Calls is not null && position >= 0 && position < Calls.Count && ShapeSetAt(position) is not "" ? Calls[position] : null;

    /// <summary>The set fingerprint at a roster position, or null.</summary>
    public string? ShapeSetAt(int position) => ShapeSet is not null && position >= 0 && position < ShapeSet.Count ? ShapeSet[position] : null;

    /// <summary>The ordered fingerprint at a roster position, or null.</summary>
    public string? ShapeOrderedAt(int position) => ShapeOrdered is not null && position >= 0 && position < ShapeOrdered.Count ? ShapeOrdered[position] : null;

    /// <summary>The call-set indices at a roster position, or null.</summary>
    public IReadOnlyList<int>? CallSetAt(int position) => CallSets is not null && position >= 0 && position < CallSets.Count ? CallSets[position] : null;

    /// <summary>The error cluster text at a roster position, or null.</summary>
    public string? ErrorAt(int position)
    {
        if (Errors is null || position < 0 || position >= Errors.Count || Errors[position] is not { } key)
            return null;
        return ErrorText.TryGetValue(key, out var text) ? text : null;
    }
}

/// <summary>
/// One run's fingerprints as an earlier rule makes them from the same calls (<see cref="HistoryRun.Bridge"/>). A member
/// left null holds what the run's own member holds: a rule that changes nothing in this run is an empty entry, and
/// only a run whose calls the change touched carries arrays of its own.
/// </summary>
public sealed record HistoryBridge
{
    /// <summary>The order-insensitive fingerprint per position under the rule; null when it is the run's own.</summary>
    public IReadOnlyList<string>? ShapeSet { get; init; }

    /// <summary>The ordered fingerprint per position under the rule; null when it is the run's own.</summary>
    public IReadOnlyList<string>? ShapeOrdered { get; init; }

    /// <summary>The shapes line the call sets index into, under the rule; null with <see cref="CallSets"/> when they are the run's own.</summary>
    public string? ShapesHash { get; init; }

    /// <summary>
    /// Per position, the calls under the rule as indices into the <see cref="ShapesHash"/> line, null at a position whose calls
    /// are not named; null when they are the run's own, or on a line in the smaller form, whose calls are found by
    /// <see cref="ShapeSet"/>'s fingerprint.
    /// </summary>
    public IReadOnlyList<IReadOnlyList<int>?>? CallSets { get; init; }

    /// <summary>The <c>caller&gt;service</c> pairs the rule names otherwise, as recorded now mapped to as the rule names them; null when none.</summary>
    public IReadOnlyDictionary<string, string>? Deps { get; init; }

    /// <summary>
    /// Per position, how many calls the rule records, when that differs from the run's own count somewhere; null when it
    /// is the run's own. Rule 7 left out calls its trackers did not record that rule 8 records (#192 R1), so a count is
    /// compared under one rule, as a fingerprint is.
    /// </summary>
    public IReadOnlyList<int>? Calls { get; init; }

    /// <summary>
    /// The calls <see cref="ShapesHash"/> names, while the bridge is in the memory of the run that made it: a writer
    /// writes them as a shapes line of their own. Never part of the run line; null on a bridge read from a ledger, where
    /// the shapes line is found by its hash.
    /// </summary>
    public HistoryShapes? Shapes { get; init; }

    /// <summary>Whether every member is the run's own: the rule changes nothing in this run.</summary>
    public bool IsEmpty => ShapeSet is null && ShapeOrdered is null && ShapesHash is null && CallSets is null && Deps is null && Calls is null;

    /// <summary>The key a bridge is held under for a rule: its built-in version, and the hash of the consumer's rules after a <c>+</c> when there are any.</summary>
    public static string RuleKey(int? version, string? shapeRules) =>
        (version ?? 1).ToString(System.Globalization.CultureInfo.InvariantCulture) + (shapeRules is { Length: > 0 } hash ? "+" + hash : "");

    /// <summary>The rule a run's own fingerprints were made by, as a bridge key.</summary>
    public static string RuleOf(HistoryRun run)
    {
        ArgumentNullException.ThrowIfNull(run);
        return RuleKey(run.ShapeVersion, run.ShapeRules);
    }
}

/// <summary>What kind of line a ledger line is.</summary>
public enum HistoryLineKind
{
    /// <summary>The first line: the format version and the writer.</summary>
    Header,

    /// <summary>A roster declaration.</summary>
    Roster,

    /// <summary>One run.</summary>
    Run,

    /// <summary>A shapes declaration: the distinct calls a run's positions index into.</summary>
    Shapes,

    /// <summary>
    /// A line of a kind this build does not know, a newer Kronikol's: read past, never counted as damage, and written
    /// back as it was by every writer that rewrites the ledger (#192 R1).
    /// </summary>
    Other,

    /// <summary>What scenarios are called: each id with its name and feature, written once and again only when either changes.</summary>
    Scenarios,

    /// <summary>What fingerprints stand for: each call under its hash, and each set of calls under the fingerprint of a scenario that made it.</summary>
    Sets,

    /// <summary>The ids of the runs that left the ledger, the newest thousand, so none is recorded again as the newest of its suite.</summary>
    Dropped
}

/// <summary>One parsed ledger line.</summary>
/// <param name="Kind">Which kind it is.</param>
/// <param name="Version">The format version, on a header.</param>
/// <param name="Generator">The writer's version, on a header.</param>
/// <param name="Roster">The roster, on a roster line.</param>
/// <param name="Run">The run, on a run line.</param>
/// <param name="Shapes">The shapes, on a shapes line.</param>
public sealed record HistoryLine(HistoryLineKind Kind, int? Version = null, string? Generator = null, HistoryRoster? Roster = null, HistoryRun? Run = null, HistoryShapes? Shapes = null)
{
    /// <summary>The scenarios, on a <see cref="HistoryLineKind.Scenarios"/> line.</summary>
    internal HistoryScenarios? Scenarios { get; init; }

    /// <summary>The calls and the sets of them, on a <see cref="HistoryLineKind.Sets"/> line.</summary>
    internal HistorySets? Sets { get; init; }

    /// <summary>The run ids, on a <see cref="HistoryLineKind.Dropped"/> line.</summary>
    internal IReadOnlyList<string>? Dropped { get; init; }

    /// <summary>What a prune left to say of each suite, on the line it writes; null on every other line. Its kind is one an older Kronikol does not know.</summary>
    internal IReadOnlyList<HistoryPrunedSuite>? Pruned { get; init; }
}

/// <summary>
/// What a prune says of a suite some of whose runs it took out, where the ledger holds runs of its project from before it had one (#194): those
/// stay for as long as a project that has no suite may read them, and are the suite's no more.
/// </summary>
/// <param name="Suite">The suite.</param>
/// <param name="From">For each branch some of its runs went from, the oldest that stayed: what stands before that there and has no suite is none of its.</param>
/// <param name="Aliases">What the lines that went said the ids of its scenarios were before (<see cref="HistoryRun.Aliases"/>), and no line that stayed says.</param>
internal sealed record HistoryPrunedSuite(string Suite, IReadOnlyDictionary<string, string> From, IReadOnlyDictionary<string, string> Aliases);

/// <summary>
/// The one-run fragment a run writes into its reports directory as <see cref="HistoryFormat.FragmentFileName"/>:
/// a run line's worth, with the roster it needs, no window and no prior data. Race-free (one process, its
/// own directory), automatically part of the CI artifact, and the unit <c>kronikol history record</c> folds
/// — which is also what makes eight shards one run (§3.6).
/// </summary>
/// <param name="Version">The format version the fragment was written under.</param>
/// <param name="Roster">The run's roster.</param>
/// <param name="Run">The run.</param>
/// <param name="Shapes">The run's distinct calls, when recorded; null on a fragment from before 3.17.0.</param>
public sealed partial record HistoryFragment(int Version, HistoryRoster Roster, HistoryRun Run, HistoryShapes? Shapes = null)
{
    /// <summary>The fragment as indented JSON — a person opens the artifact, so it is readable.</summary>
    public static string Write(HistoryRoster roster, HistoryRun run, string generator, HistoryShapes? shapes = null) =>
        HistoryJson.Fragment(roster, run, generator, shapes);

    /// <summary>
    /// The fragment with the run's calls before any rule, where a reader can need them (<see cref="RawCalls"/>), and the host
    /// the tests ran on (<see cref="Host"/>).
    /// </summary>
    internal static string Write(HistoryRoster roster, HistoryRun run, string generator, HistoryShapes? shapes, HistoryRawCalls? rawCalls, string? host = null) =>
        HistoryJson.Fragment(roster, run, generator, shapes, rawCalls, host);

    /// <summary>
    /// The same with what the processes of one run are laid over each other by: the report the run wrote (<see cref="Report"/>), its tests' own ids
    /// (<see cref="TestKeys"/>), the id its process gave itself (<see cref="ProcessId"/>), what became of its tests (<see cref="ResultsHash"/>), and the processes before it
    /// (<see cref="EarlierProcesses"/>) with what they failed, their errors by <paramref name="error"/>.
    /// </summary>
    internal static string Write(HistoryRoster roster, HistoryRun run, string generator, HistoryShapes? shapes, HistoryRawCalls? rawCalls, string? host,
        IReadOnlyList<string?>? testKeys, IReadOnlyList<Reports.EarlierProcess> earlier, string? report, string? resultsHash, Func<string, string>? error, string? processId = null) =>
        HistoryJson.Fragment(roster, run, generator, shapes, rawCalls, host, testKeys, report, resultsHash, Reports.EarlierProcess.Json(earlier, report, run.Suite, host, error: error), processId);

    /// <summary>Parses a fragment; throws <see cref="FormatException"/> when it is not one.</summary>
    public static HistoryFragment Parse(string json) => HistoryJson.ParseFragment(json);

    /// <summary>
    /// The fragment in a file, read from its bytes: a string of it is twice the file's size, and a large suite's fragment was
    /// 31 MB (#246). Throws <see cref="FormatException"/> when it is not one.
    /// </summary>
    internal static HistoryFragment Read(string path)
    {
        var bytes = File.ReadAllBytes(path);
        // Saved again by a shell that writes UTF-16, it is read as text, which its mark says how to.
        return bytes is [0xFF, 0xFE, ..] or [0xFE, 0xFF, ..] ? Parse(File.ReadAllText(path)) : HistoryJson.ParseFragment(bytes);
    }

    /// <summary>
    /// The Kronikol that wrote the fragment, its version, as the fragment names it; null for a fragment that names none.
    /// <c>history record</c> takes it for a run line that does not name its own (a fragment from before #192 R1).
    /// </summary>
    public string? Generator { get; init; }

    /// <summary>
    /// The run's calls before any rule, by roster position (#192 R1, Q18), which a reader that has a ledger fingerprints the
    /// run under the consumer's earlier templates from: <c>history record</c>, <c>import</c> and <c>gate</c>, <c>query
    /// history</c>, and the history line of <c>query failures</c>. Only a run that read no ledger and has templates carries
    /// them (plans/HISTORY_SIZE_PLAN.md 5.1): one that read its ledger has bridged every rule its suite's lines were made
    /// under. Null on any other, and never written to the ledger.
    /// </summary>
    internal HistoryRawCalls? RawCalls { get; init; }

    /// <summary>
    /// What the tests ran on (<see cref="HistoryHost"/>); null on a fragment from before it was written, and never written to
    /// the ledger. <see cref="HistoryFold"/> orders the shards of one run by it after <see cref="Place"/>.
    /// </summary>
    internal string? Host { get; init; }

    /// <summary>
    /// The report the run wrote, its file name without the extension (#231): two can share a folder and the one fragment in it, and a retry is of its own. Null
    /// where the fragment does not say, and never written to the ledger.
    /// </summary>
    internal string? Report { get; init; }

    /// <summary>
    /// How manieth process of its run it was that wrote the fragment, by how many it names before it (#231); null where that says nothing, a Kronikol before 5.47.1 having written it. It is the
    /// order the processes ran in, which no clock says that was set back between two of them. Never written.
    /// </summary>
    internal int? Process { get; init; }

    /// <summary>The id the process that wrote it gave itself (<see cref="Reports.ProcessMark.Id"/>); null where the fragment does not say, and never written to the ledger.</summary>
    internal string? ProcessId { get; init; }

    /// <summary>
    /// What the run ran and which of it its report has as failed, hashed (<see cref="Reports.ProcessMark.HashOf"/>), by which the process is known in each of its files (#231); null
    /// where the fragment does not say, and never written to the ledger.
    /// </summary>
    internal string? ResultsHash { get; init; }

    /// <summary>
    /// The id the framework gave each position's test (<see cref="RunProcesses.TestKey"/>), which tells two rows of one stable id apart where a
    /// later process of the run ran one of them again (#231); null where the fragment does not say, and never written to the ledger.
    /// </summary>
    internal IReadOnlyList<string?>? TestKeys { get; init; }

    /// <summary>
    /// The processes of the same run that wrote into the reports folder before this one, oldest first (#231): what <c>history record</c> knows of
    /// one whose own fragment was not kept. Never written to the ledger.
    /// </summary>
    internal IReadOnlyList<Reports.EarlierProcess> EarlierProcesses { get; init; } = [];

    /// <summary>
    /// Per position, whether a later process of the run gave it a verdict too, where one wrote that down (<see cref="ProcessRow.RanAgain"/>); set by
    /// whoever lays a run's processes over each other, and written nowhere.
    /// </summary>
    internal IReadOnlyList<bool?>? RanAgain { get; init; }

    /// <summary>Per position, whether it is another leg's than the one that is laid over it (<see cref="ProcessRow.IsAnothers"/>); set and written as <see cref="RanAgain"/> is.</summary>
    internal IReadOnlyList<bool>? IsAnothers { get; init; }

    /// <summary>
    /// Where the fragment was found (<see cref="PlaceOf"/>), set by whoever read it from a file; null when nobody did.
    /// <see cref="HistoryFold"/> orders the shards of one run by it first. Written nowhere.
    /// </summary>
    internal string? Place { get; init; }

    /// <summary>
    /// The place a fragment's path names: the path, without the eight random hex digits the history action's <c>save</c> puts at
    /// the end of each artifact's name (<c>kronikol-history-test-1-0a1b2c3d</c>). Those move from run to run, and with them
    /// the order the shards of one run were folded in. The attempt in front of them is always written as the first, and not
    /// taken out: <c>test-1</c> sorts before <c>test-windows-1</c>, as it always has, where <c>test</c> would sort behind it.
    /// </summary>
    internal static string PlaceOf(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        return SavedAtRandom().Replace(path, "-1");
    }

    [GeneratedRegex(@"(?<=(?:^|[\\/])kronikol-history-[^\\/]+)-[0-9]+-[0-9a-f]{8}(?=[\\/]|$)", RegexOptions.CultureInvariant)]
    private static partial Regex SavedAtRandom();
}
