using System.Text;
using System.Text.Json;
using Kronikol.Reports;
using Kronikol.Tracking;

namespace Kronikol.Query;

/// <summary>
/// Structural body diff — the most common debugging move, "this call succeeded in the passing scenario,
/// what was different in mine?", answered by printing only the paths that differ instead of two whole
/// payloads. Works inside one report (<c>diff s3/i47 s7/i47</c>, <c>diff b:a b:b</c>) and across two
/// runs (<c>diff old.json new.json --body s3/i47</c>: the scenario matched by stableId, the call by its
/// service, method and URI, see <see cref="CallPairing"/>).
/// </summary>
public static partial class QueryCommand
{
    private readonly record struct BodyRef(string Label, string Hash, int Length, string? Content, string? Category);

    /// <summary>
    /// Where a note goes: into the answer, or to stderr under <c>--count</c>, whose stdout is one token by
    /// contract - the rule <see cref="WriteProvenance"/> applies for every other verb.
    /// </summary>
    private static Action<string> NoteSink(QueryOptions options, QueryWriter writer, TextWriter error) =>
        options.Count && !options.Json ? error.WriteLine : writer.Note;

    private static int BodyDiff(ReportIndex index, QueryOptions options, QueryWriter writer, TextWriter error)
    {
        if (options.Positional.Count < 2
            || !Address.TryParse(options.Positional[0], out var first)
            || !Address.TryParse(options.Positional[1], out var second))
        {
            Refuse(error, RefusalKinds.Usage, "Body diff takes two addresses: kronikol query diff <report> s3/i47 s7/i47 (or b:hashes).");
            return 2;
        }

        if (first.Kind is AddressKind.Scenario or AddressKind.StableId or AddressKind.TestId
            || second.Kind is AddressKind.Scenario or AddressKind.StableId or AddressKind.TestId)
        {
            // An agent will type exactly this; the error must teach the right verb, not just refuse.
            Refuse(error, RefusalKinds.Usage, $"A scenario address names no body — 'compare {options.Positional[0]} {options.Positional[1]}' is the command for two scenarios.");
            error.WriteLine("diff takes two bodies: s3/i47 s7/i47, or b:hashes ('interactions' prints both on every row).");
            return 2;
        }

        if (!TryResolveBody(index, first, error, out var left) || !TryResolveBody(index, second, error, out var right))
            return 2;

        // The header every other verb gets from WriteProvenance, which skips `diff` so that the two-report
        // forms can name the side a note is about. This form holds one report, so it is unprefixed; it used
        // to print none, so a body diff on a report that predates step attribution said nothing about it.
        var note = NoteSink(options, writer, error);
        foreach (var line in ProvenanceNotes(index))
            note("! " + line);

        return EmitBodyDiff(writer, options, error, left, right);
    }

    private static bool TryResolveBody(ReportIndex index, Address address, TextWriter error, out BodyRef body)
    {
        body = default;
        switch (address.Kind)
        {
            case AddressKind.Body:
                if (!TryBody(index, address, error, out var entry))
                    return false;
                body = new BodyRef(entry.Hash, entry.Hash, entry.Length, PayloadReader.Read(index, entry.First), FirstCarrier(index, entry)?.DependencyCategory);
                return true;

            case AddressKind.Interaction:
                if (index.Scenario(address.Scenario) is not { } scenario)
                {
                    Refuse(error, RefusalKinds.NotFound, $"No scenario s{address.Scenario} — the report has {index.Scenarios.Count}.");
                    return false;
                }
                var interaction = scenario.Interactions.FirstOrDefault(i => i.Ordinal == address.Interaction);
                if (interaction is null)
                {
                    Refuse(error, RefusalKinds.NotFound, $"No interaction i{address.Interaction} in {scenario.Address} — it has {scenario.Interactions.Count}.");
                    return false;
                }
                if (interaction.BodyHash is not { } hash)
                {
                    Refuse(error, RefusalKinds.NotFound, $"{address} carries no body — 'interactions {scenario.Address}' shows which calls do.");
                    return false;
                }
                body = new BodyRef(address.ToString(), hash, interaction.BodyLength, PayloadReader.Read(index, interaction.Body), interaction.DependencyCategory);
                return true;

            default:
                Refuse(error, RefusalKinds.Usage, $"{address} does not name a body — use s3/i47 or b:hash.");
                return false;
        }
    }

    /// <summary>
    /// Cross-run: the address is resolved in the old report; the scenario is matched into the new by
    /// stableId, as the run diff matches it, and the call by what it is - its service, method and URI
    /// (<see cref="CallPairing"/>) - because ordinals shift between runs for calls as they do for scenarios.
    /// A call nothing pairs with is refused with exit 2 and the calls the new scenario does make, never
    /// diffed against whatever sits at its ordinal.
    /// </summary>
    private static int CrossRunBodyDiff(ReportIndex left, ReportIndex right, string addressText,
        QueryOptions options, QueryWriter writer, TextWriter error)
    {
        if (!Address.TryParse(addressText, out var address) || address.Kind != AddressKind.Interaction)
        {
            Refuse(error, RefusalKinds.Usage, "--body takes an interaction address like s3/i47, resolved in the old report.");
            return 2;
        }

        // Under --baseline both files are usually called TestRunReport.json, and a bare file name labelled
        // the two sides of the body identically.
        var (leftLabel, rightLabel) = DiffLabels(left.Path, right.Path);

        if (left.Scenario(address.Scenario) is not { } oldScenario)
        {
            Refuse(error, RefusalKinds.NotFound, $"No scenario s{address.Scenario} in {leftLabel} — it has {left.Scenarios.Count}.");
            return 2;
        }

        // The run diff's refusals first: a pair of runs whose scenarios cannot be matched is refused with its
        // reason here too, rather than with a stableId the other report happens not to hold.
        var (before, after, withoutASuite, _) = GroupTheTwo(left, right);
        if (RefuseUnmatchable(left, right, before, after, error) is { } refusal)
            return refusal;

        // Repeated rows and retries share a stableId; the n-th holder in the old report is matched to the
        // n-th in the new. Reports without stableIds share the empty one, which makes this the match by
        // position the run diff makes for them.
        var (matchedBy, holders) = before.First(group => group.Value.Contains(oldScenario));
        var position = holders.IndexOf(oldScenario);
        var candidates = after.GetValueOrDefault(matchedBy) ?? [];
        var unidentified = oldScenario.StableId.Length == 0;
        string? scenarioNote = null;
        ScenarioEntry match;
        if (position < candidates.Count)
        {
            match = candidates[position];
        }
        else if (candidates.Count == 0)
        {
            Refuse(error, RefusalKinds.NotFound, $"No scenario in {rightLabel} with stableId sid:{oldScenario.StableId} ({QueryWriter.OneLine(oldScenario.Name, 60)}{oldScenario.InSuite}).");
            return 2;
        }
        else if (unidentified)
        {
            // By position there is no first-holder fallback: the first scenario of the other report is
            // another test, not this one run once more.
            Refuse(error, RefusalKinds.NotFound, $"No scenario in {rightLabel} at {oldScenario.Address}'s position: neither report has stableIds, so scenarios are matched by position, and {rightLabel} has {candidates.Count}.");
            return 2;
        }
        else
        {
            // The same test, which the new run held fewer times: compared, and said, where it used to be silent.
            match = candidates[0];
            scenarioNote = $"! {oldScenario.Address} is the {Nth(position + 1)} of {holders.Count} scenarios with sid:{oldScenario.StableId} in {leftLabel}; {rightLabel} has {candidates.Count}, compared with its first";
        }

        var oldInteraction = oldScenario.Interactions.FirstOrDefault(i => i.Ordinal == address.Interaction);
        if (oldInteraction is null)
        {
            Refuse(error, RefusalKinds.NotFound, $"No interaction i{address.Interaction} in {leftLabel} {oldScenario.Address} — it has {oldScenario.Interactions.Count}.");
            return 2;
        }

        var oldAddress = oldInteraction.Address(oldScenario);
        if (oldInteraction.BodyHash is not { } oldHash)
        {
            Refuse(error, RefusalKinds.NotFound, $"{leftLabel} {oldAddress} carries no body — 'interactions {oldScenario.Address}' shows which calls do.");
            return 2;
        }

        // Each report's calls under the rules both runs recorded, or the built-in rules alone where they differ (#192 R2).
        var (oldKeys, newKeys) = CallPairing.CallKeys.Of(left, right);
        using var oldKeysOwned = oldKeys;
        using var newKeysOwned = newKeys;
        var pairing = CallPairing.Pair(oldScenario, oldInteraction, match, oldKeys, newKeys);
        if (pairing.Partner is not { } newInteraction)
        {
            foreach (var problem in oldKeys.Problems)
                error.WriteLine("pairing: " + problem);
            return RefuseUnpaired(right, leftLabel, rightLabel, oldScenario, oldInteraction, match, pairing, error);
        }

        var newAddress = newInteraction.Address(match);
        if (newInteraction.BodyHash is not { } newHash)
        {
            Refuse(error, RefusalKinds.NotFound, $"{rightLabel} {newAddress} carries no body, so there is nothing to compare {leftLabel} {oldAddress} with.");
            return 2;
        }

        // The notes, once the answer is certain: which report each side is, how the scenario and the call
        // were matched where that was not the plain case.
        var note = NoteSink(options, writer, error);
        WriteSideProvenance(left, "old", note);
        WriteSideProvenance(right, "new", note);
        if (unidentified)
            note("! this report has no stableIds (written before 3.0.47) — scenarios matched by position");
        if (withoutASuite is not null)
            note(withoutASuite);
        if (scenarioNote is not null)
            note(scenarioNote);
        // A rule the pairing could not apply, named once, as a run and route name it; both sides share the one set.
        foreach (var problem in oldKeys.Problems)
            note("pairing: " + problem);
        var keyText = CallPairing.Describe(oldInteraction, pairing.OnShape ? pairing.Shape : pairing.Target);
        if (pairing.OnShape)
            note($"! no call in {rightLabel} {match.Address} has that URI; matched on its shape {RecordedUri.Visible(pairing.Shape)} (the URIs differ in what looks like an id)");
        if (pairing.OldCount > 1 || pairing.NewCount > 1)
            note($"! {keyText} is made {pairing.OldCount}× in {leftLabel} {oldScenario.Address} and {pairing.NewCount}× in {rightLabel} {match.Address}; this is the {Nth(pairing.Position)}, matched in order");

        // Read before the sides are described, since two bodies are told apart by their texts and not by their addresses.
        var (leftRef, rightRef) = AtOneLength(
            new BodyRef($"{leftLabel} {oldAddress}", oldHash, oldInteraction.BodyLength, PayloadReader.Read(left, oldInteraction.Body), oldInteraction.DependencyCategory),
            new BodyRef($"{rightLabel} {newAddress}", newHash, newInteraction.BodyLength, PayloadReader.Read(right, newInteraction.Body), newInteraction.DependencyCategory));

        writer.Data("left", CallSide(left, oldScenario, oldInteraction, leftRef.Hash));
        writer.Data("right", CallSide(right, match, newInteraction, rightRef.Hash));
        writer.Data("pairing", pairing.OnShape
            ? new { on = "shape", position = pairing.Position, old = pairing.OldCount, @new = pairing.NewCount, shape = pairing.Shape }
            : new { on = "uri", position = pairing.Position, old = pairing.OldCount, @new = pairing.NewCount });

        // What call this is, so a reader can check the pair: the URI both sides share, or on the shape both.
        var half = oldInteraction.Type.ToLowerInvariant();
        var call = pairing.OnShape
            ? $"call: {CallPairing.Describe(oldInteraction, pairing.Target)} → {RecordedUri.Visible(CallPairing.Target(pairing.PartnerCall!))}  ({half})"
            : $"call: {CallPairing.Describe(oldInteraction, pairing.Target)}  ({half})";

        return EmitBodyDiff(writer, options, error, leftRef, rightRef, call);
    }

    /// <summary>
    /// Two bodies of two reports, under addresses that are equal exactly when the texts are (#239). Each report settles its
    /// own, so one text can be eight digits in one and sixteen in the other, and two texts can be one address, or one the
    /// start of the other. Both sides take the longer form, and sixteen digits, or the whole hash, where that leaves two
    /// texts looking alike.
    /// </summary>
    private static (BodyRef Left, BodyRef Right) AtOneLength(BodyRef left, BodyRef right)
    {
        if (left.Content is not { } a || right.Content is not { } b)
            return (left, right);
        var same = string.Equals(a, b, StringComparison.Ordinal);
        BodyDigest one = BodyDigest.Of(a), other = same ? one : BodyDigest.Of(b);

        for (var digits = Math.Max(left.Hash.Length, right.Hash.Length) - 2; ; digits = digits < BodyDigest.Long ? BodyDigest.Long : BodyDigest.Whole)
        {
            var (leftHash, rightHash) = (Lengthened(left.Hash, one, digits), Lengthened(right.Hash, other, digits));
            if ((leftHash == rightHash) == same || digits == BodyDigest.Whole)
                return (left with { Hash = leftHash }, right with { Hash = rightHash });
        }

        // An address its text does not begin with is a damaged payload's, whose report knows it by that one alone.
        static string Lengthened(string hash, BodyDigest digest, int digits) =>
            digest.Address(hash.Length - 2) == hash ? digest.Address(digits) : hash;
    }

    /// <summary>One side of a call pairing, as <c>--json</c> names it.</summary>
    private static object CallSide(ReportIndex index, ScenarioEntry scenario, InteractionEntry entry, string bodyHash) => new
    {
        report = index.Path,
        address = entry.Address(scenario),
        half = entry.Type.ToLowerInvariant(),
        service = entry.ServiceName,
        method = entry.Method,
        uri = entry.Uri,
        bodyHash,
        bodyLength = entry.BodyLength
    };

    /// <summary>
    /// The refusal of a call nothing in the new scenario pairs with, on stderr (the <c>--json</c> envelope's
    /// <c>message</c> is its first line, its <c>hint</c> the rest): what was looked for, the calls the new
    /// scenario makes to the same service, and the way to both bodies.
    /// </summary>
    private static int RefuseUnpaired(ReportIndex right, string leftLabel, string rightLabel, ScenarioEntry oldScenario,
        InteractionEntry oldInteraction, ScenarioEntry match, CallPairing.Result pairing, TextWriter error)
    {
        var oldAddress = oldInteraction.Address(oldScenario);
        var call = CallPairing.Describe(oldInteraction, pairing.Target);
        var head = $"No call in {rightLabel} {match.Address} matches {leftLabel} {oldAddress}, {call}: ";
        var calls = CallPairing.Describe(oldInteraction, "");
        Refuse(error, RefusalKinds.NotFound, head + pairing.Reason switch
        {
            CallPairing.Refusal.NoResponse =>
                $"the call it pairs with, {pairing.PartnerCall!.Address(match)}, has no response recorded.",
            CallPairing.Refusal.Fewer when pairing.OnShape =>
                $"{match.Address} makes {pairing.NewCount} {calls} calls shaped {RecordedUri.Visible(pairing.Shape)} once those with the same URI are paired; {leftLabel} {oldAddress} is the {Nth(pairing.Position)} of {pairing.OldCount}.",
            CallPairing.Refusal.Fewer =>
                $"{match.Address} makes {pairing.NewCount} {call} calls; {leftLabel} {oldAddress} is the {Nth(pairing.Position)} of {pairing.OldCount}.",
            _ =>
                $"{match.Address} makes no {calls} call to that URI or to one shaped like it."
        });

        // The calls it does make: the same service and method, else the same service, else none.
        var requests = match.Interactions.Where(i => i.Type.Equals("Request", StringComparison.OrdinalIgnoreCase)).ToList();
        var sameMethod = requests.Where(i => i.ServiceName == oldInteraction.ServiceName
            && string.Equals(i.Method ?? "", oldInteraction.Method ?? "", StringComparison.OrdinalIgnoreCase)).ToList();
        var sameService = requests.Where(i => i.ServiceName == oldInteraction.ServiceName).ToList();
        var (listed, noun) = sameMethod.Count > 0 ? (sameMethod, calls) : (sameService, oldInteraction.ServiceName);
        if (listed.Count == 0)
        {
            error.WriteLine($"{match.Address} makes no {oldInteraction.ServiceName} calls.");
        }
        else
        {
            const int shown = 6;
            var rows = string.Join(", ", listed.Take(shown).Select(i => $"{i.Address(match)} {QueryWriter.OneLine(RecordedUri.Visible(CallPairing.Target(i)), 80)}"));
            error.WriteLine($"{match.Address}'s {noun} calls: {rows}" + (listed.Count > shown ? $" ({shown} of {listed.Count})" : ""));
        }

        error.WriteLine($"`{QueryOptions.Shell(["kronikol", "query", "interactions", right.Path, match.Address, "--service", oldInteraction.ServiceName])}` lists them; "
            + "`http <report> <address> --body --out FILE` saves either body");
        return 2;
    }

    /// <summary>1st, 2nd, 3rd, 4th, 11th, 21st.</summary>
    private static string Nth(int n) =>
        n.ToString(System.Globalization.CultureInfo.InvariantCulture)
        + ((n % 100) is 11 or 12 or 13 ? "th" : (n % 10) switch { 1 => "st", 2 => "nd", 3 => "rd", _ => "th" });

    private static int EmitBodyDiff(QueryWriter writer, QueryOptions options, TextWriter error,
        BodyRef left, BodyRef right, string? call = null)
    {
        if (left.Content is null || right.Content is null)
        {
            // On stderr, not through the writer: nothing is flushed on a non-zero exit, so this message
            // was written into a buffer that was then thrown away - the failure reported nothing at all.
            Refuse(error, RefusalKinds.Unreadable, "A body could not be read back from the report.");
            return 1;
        }

        // The texts decide, never the addresses, which two reports can give to two bodies (#239).
        if (string.Equals(left.Content, right.Content, StringComparison.Ordinal))
        {
            // What was recorded of the two is one text, and what was left out of them can differ still.
            if (BodyCache.CappedAtCapture(left.Content, left.Category))
                NoteSink(options, writer, error)("! both bodies were capped at capture time — the rest was never recorded, so what is identical is what was");
            if (options.Count)
            {
                writer.Count(0);
                return 0;
            }
            writer.Line($"- {left.Label}  {left.Hash}");
            writer.Line($"+ {right.Label}  {right.Hash}");
            if (call is not null)
                writer.Line(call);
            writer.Line();
            writer.Line("byte-identical");
            // No rows to page, so `items` stays empty and this is what says the empty array means
            // "identical" rather than "nothing was compared".
            writer.Data("byteIdentical", true);
            writer.Footer("");
            return 0;
        }

        // The line diff lists twenty lines and counts the rest. Its marker was a row, so the footer, total and --count said
        // 21 whatever the number (#161): the count is every difference, and the lines not listed are said once below.
        var rows = DiffBodies(left.Content, right.Content, out var notListed);
        var differences = rows.Count + notListed;

        if (BodyCache.CappedAtCapture(left.Content, left.Category) || BodyCache.CappedAtCapture(right.Content, right.Category))
        {
            // Two batches whose first documents agree can still differ in how many more there were.
            var before = Tracking.CaptureFootnote.Split(left.Content)?.Footnote;
            var after = Tracking.CaptureFootnote.Split(right.Content)?.Footnote;
            NoteSink(options, writer, error)("! a body was capped at capture time — the rest was never recorded, so this diff covers what was"
                + (before != after ? $": {before ?? "(no footnote)"} → {after ?? "(no footnote)"}" : ""));
        }

        if (options.Count)
        {
            writer.Count(differences);
            return 0;
        }

        writer.Line($"- {left.Label}  {left.Hash}  {QueryWriter.Size(Encoding.UTF8.GetByteCount(left.Content))}");
        writer.Line($"+ {right.Label}  {right.Hash}  {QueryWriter.Size(Encoding.UTF8.GetByteCount(right.Content))}");
        if (call is not null)
            writer.Line(call);
        writer.Line();
        if (differences == 0)
        {
            // Two texts whose values are the same: "0 paths differ" read as identical, which they are not. The verdict's own
            // words stay out of the line, for whoever searches for them. No view to name: --out writes both pretty-printed,
            // and so alike. The JSON goes on to its empty list and a total of 0.
            writer.Data("byteIdentical", false);
            if (!options.Json)
            {
                writer.Line("the bytes differ, but no value does: the two are only written differently");
                writer.Footer("");
                return 0;
            }
        }
        // No flags to repeat: a body diff is addressed positionally, so the text footer's `next` is
        // appended to the original command, addresses and all. The JSON argv rebuilds them from the
        // envelope, which is why it does not need them here.
        writer.Page(rows, options.Offset, options.PageSize(200, writer, "paths"), "paths differ",
            row => { foreach (var line in row.Text.Split('\n')) writer.Line(line); }, [],
            row => new { kind = row.Kind, path = row.Path, before = row.Before, after = row.After }, total: differences);
        if (notListed > 0)
            writer.Note($"… {notListed} more line(s) differ: --out both bodies and diff the files");
        return 0;
    }

    /// <summary>
    /// One difference between two bodies. A record rather than the pre-rendered string these used to
    /// be: a string is the one thing an <c>items</c> array cannot make structure out of.
    /// <paramref name="Text"/> carries the rendered form - one line for a JSON path, two for the
    /// line-by-line fallback - so the text output stays exactly what it was.
    /// </summary>
    private sealed record DiffRow(string Kind, string Path, string? Before, string? After, string Text);

    /// <summary>
    /// The differences between two bodies, path by path when both are JSON, else line by line. <paramref name="notListed"/> is
    /// how many differing lines the line diff counted past the ones it lists; a path diff lists every difference.
    /// </summary>
    private static List<DiffRow> DiffBodies(string leftBody, string rightBody, out int notListed)
    {
        notListed = 0;
        // A capped body is read as its document, as the page reads it (#168 F8); the note above names the footnotes.
        if (BodyCache.ParseJson(leftBody) is not { } leftDocument)
            return DiffLines(leftBody, rightBody, out notListed);
        if (BodyCache.ParseJson(rightBody) is not { } rightDocument)
        {
            leftDocument.Dispose();
            return DiffLines(leftBody, rightBody, out notListed);
        }

        using (leftDocument)
        using (rightDocument)
        {
            var rows = new List<DiffRow>();
            DiffElements(rows, leftDocument.RootElement, rightDocument.RootElement, "$");

            // Two batches whose recorded documents agree can differ in how many more there were, which a line diff
            // counted and a path diff cannot see.
            var before = Tracking.CaptureFootnote.Split(leftBody)?.Footnote;
            var after = Tracking.CaptureFootnote.Split(rightBody)?.Footnote;
            if (before != after)
                rows.Add(new DiffRow("footnote", "(capture footnote)", before, after,
                    $"(capture footnote): {before ?? "(none)"} → {after ?? "(none)"}"));
            return rows;
        }
    }

    private static void DiffElements(List<DiffRow> rows, JsonElement a, JsonElement b, string path)
    {
        if (a.ValueKind != b.ValueKind)
        {
            if (a.ValueKind is JsonValueKind.True or JsonValueKind.False && b.ValueKind is JsonValueKind.True or JsonValueKind.False)
            {
                rows.Add(Changed(path, RenderScalar(a), RenderScalar(b)));
                return;
            }
            rows.Add(new DiffRow("retyped", path, DescribeTyped(a), DescribeTyped(b),
                $"{path}: {DescribeTyped(a)} → {DescribeTyped(b)}"));
            return;
        }

        switch (a.ValueKind)
        {
            case JsonValueKind.Object:
                // Every value of a name, as JSON lets an object repeat one, and a lookup by name finds the last of them alone.
                ILookup<string, JsonElement> left = ByName(a), right = ByName(b);
                foreach (var name in left.Concat(right).Select(values => values.Key).Distinct(StringComparer.Ordinal))
                    DiffProperty(rows, [.. left[name]], [.. right[name]], PathEngine.Append(path, name));
                break;

            case JsonValueKind.Array:
                DiffArrays(rows, a, b, path);
                break;

            default:
                if (!ScalarEquals(a, b))
                    rows.Add(Changed(path, RenderScalar(a), RenderScalar(b)));
                break;
        }
    }

    private static ILookup<string, JsonElement> ByName(JsonElement element) =>
        element.EnumerateObject().ToLookup(JsonText.NameOf, p => p.Value, StringComparer.Ordinal);

    /// <summary>What an object holds under one name on each side: a value and a value, nearly always, or none, or several.</summary>
    private static void DiffProperty(List<DiffRow> rows, JsonElement[] before, JsonElement[] after, string path)
    {
        if (before is [var one] && after is [var other])
            DiffElements(rows, one, other, path);
        else if (after.Length == 0)
            rows.Add(Removed(path, All(before)));
        else if (before.Length == 0)
            rows.Add(Added(path, All(after)));
        else if (before.Length != after.Length || before.Zip(after).Any(pair => !JsonText.Same(pair.First, pair.Second)))
            rows.Add(Changed(path, All(before), All(after)));

        static string All(JsonElement[] values) => string.Join(", ", values.Select(RenderOrShape));
    }

    private static void DiffArrays(List<DiffRow> rows, JsonElement a, JsonElement b, string path)
    {
        var lengthA = a.GetArrayLength();
        var lengthB = b.GetArrayLength();
        var compared = Math.Min(lengthA, lengthB);

        // Index alignment makes one inserted element diff every subsequent index. When most compared
        // rows differ but the two element multisets are mostly shared, one honest row beats a page of
        // misleading ones. Proper LCS alignment is deliberately deferred.
        if (compared > 0)
        {
            var differing = 0;
            for (var i = 0; i < compared; i++)
                if (!JsonText.Same(a[i], b[i]))
                    differing++;

            if (differing > 0.6 * compared)
            {
                var counts = new Dictionary<string, int>(StringComparer.Ordinal);
                foreach (var element in a.EnumerateArray())
                {
                    var key = element.GetRawText();
                    counts[key] = counts.GetValueOrDefault(key) + 1;
                }
                var shared = 0;
                foreach (var element in b.EnumerateArray())
                {
                    var key = element.GetRawText();
                    if (counts.GetValueOrDefault(key) > 0)
                    {
                        shared++;
                        counts[key]--;
                    }
                }

                if (shared >= compared / 2.0)
                {
                    rows.Add(new DiffRow("reordered", path, $"{lengthA} elements", $"{lengthB} elements",
                        $"{path}: elements shifted/reordered — {lengthA} vs {lengthB}, {shared} identical"));
                    return;
                }
            }
        }

        if (lengthA != lengthB)
            rows.Add(new DiffRow("length", path, $"{lengthA} elements", $"{lengthB} elements",
                $"{path}: {lengthA} → {lengthB} elements"));
        for (var i = 0; i < compared; i++)
            DiffElements(rows, a[i], b[i], $"{path}[{i}]");
        for (var i = compared; i < lengthA; i++)
            rows.Add(Removed($"{path}[{i}]", RenderOrShape(a[i])));
        for (var i = compared; i < lengthB; i++)
            rows.Add(Added($"{path}[{i}]", RenderOrShape(b[i])));
    }

    /// <summary>
    /// The first 20 differing lines of the pretty-printed texts, the fallback when either side is not JSON, and in
    /// <paramref name="notListed"/> how many more differ. Lines are compared by position, so one inserted line makes every
    /// line after it differ: past twenty, two files and a real diff tool answer better than more rows.
    /// </summary>
    private static List<DiffRow> DiffLines(string leftBody, string rightBody, out int notListed)
    {
        notListed = 0;
        var left = PayloadReader.Pretty(leftBody).ReplaceLineEndings("\n").Split('\n');
        var right = PayloadReader.Pretty(rightBody).ReplaceLineEndings("\n").Split('\n');
        var rows = new List<DiffRow>();
        var shown = 0;

        for (var i = 0; i < Math.Max(left.Length, right.Length); i++)
        {
            var a = i < left.Length ? left[i] : null;
            var b = i < right.Length ? right[i] : null;
            if (a == b)
                continue;
            // Counted, not listed, and not a row: as a row, the marker made the footer, total and --count say 21 (#161).
            if (shown == MaxLinesListed)
            {
                notListed++;
                continue;
            }
            // ONE record, two rendered lines. As two rows the count double-counted every difference,
            // so the footer said "40 of 40" about twenty of them.
            rows.Add(new DiffRow("line", $"line {i + 1}", a, b,
                $"line {i + 1}:  - {QueryWriter.OneLine(a ?? "(none)", 80)}\n"
                + $"          + {QueryWriter.OneLine(b ?? "(none)", 80)}"));
            shown++;
        }

        return rows;
    }

    /// <summary>How many differing lines the line diff lists.</summary>
    private const int MaxLinesListed = 20;

    private static DiffRow Changed(string path, string before, string after) =>
        new("changed", path, before, after, $"{path}: {before} → {after}");

    private static DiffRow Removed(string path, string before) =>
        new("removed", path, before, null, $"{path}: {before} → (absent)");

    private static DiffRow Added(string path, string after) =>
        new("added", path, null, after, $"{path}: (absent) → {after}");

    private static bool ScalarEquals(JsonElement a, JsonElement b)
    {
        if (a.ValueKind == JsonValueKind.Number)
        {
            // Two numbers compare by their value, exactly, in whatever form they were written: as doubles,
            // 9007199254740993 and 9007199254740992 were one value (#168 F25), and so were 1e400 and 2e400; 1, 1.0 and
            // 1E0 are one value, and so are -0 and 0. MongoDB's relaxed JSON writes every Int64 as a plain number.
            return b.ValueKind == JsonValueKind.Number && JsonText.Same(a, b);
        }
        if (a.ValueKind == JsonValueKind.String)
            return JsonText.Of(a) == JsonText.Of(b);
        return a.GetRawText() == b.GetRawText();
    }


    private static string RenderScalar(JsonElement element) =>
        QueryWriter.OneLine(element.GetRawText(), 60);

    private static string RenderOrShape(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.Object => Shape(element),
        JsonValueKind.Array => $"[{element.GetArrayLength()} elements]",
        _ => RenderScalar(element)
    };

    /// <summary>An added or removed subtree is one row with a shape summary, never a dump.</summary>
    private static string Shape(JsonElement element)
    {
        var keys = element.EnumerateObject().Select(JsonText.NameOf).ToList();
        var listed = string.Join(", ", keys.Take(6));
        return keys.Count > 6 ? $"{{{listed}, …}}" : $"{{{listed}}}";
    }

    private static string DescribeTyped(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.Object => $"object {Shape(element)}",
        JsonValueKind.Array => $"array [{element.GetArrayLength()} elements]",
        JsonValueKind.String => $"string {RenderScalar(element)}",
        JsonValueKind.Number => $"number {RenderScalar(element)}",
        JsonValueKind.True or JsonValueKind.False => $"boolean {RenderScalar(element)}",
        _ => "null"
    };
}
