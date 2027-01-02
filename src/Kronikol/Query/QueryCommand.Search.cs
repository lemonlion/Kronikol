using Kronikol.History;
using Kronikol.Reports.Merge;
using Kronikol.Tracking;

namespace Kronikol.Query;

/// <summary>
/// Search and comparison. <c>grep</c> answers the question a passing test suite still leaves open — "the
/// number on screen is wrong, where did it come from" — by returning addresses rather than content.
/// <c>compare</c> uses a passing neighbour as an oracle for a failing scenario, and <c>diff</c> does the
/// same across two runs.
/// </summary>
public static partial class QueryCommand
{
    /// <summary>What <c>grep --in</c> accepts. The first four are the default set.</summary>
    internal static readonly string[] GrepTargets = ["bodies", "uris", "steps", "assertions", "names", "errors", "headers", "notes"];

    /// <summary>
    /// Resolves <c>--in</c>, refusing an unknown target. Dropping one silently is the worst failure this
    /// command has: <c>--in bodys</c> would search nothing, print nothing, and read exactly like proof
    /// that the value is not in the report - a false negative on the one question grep exists to answer.
    /// </summary>
    private static string[]? ResolveGrepTargets(QueryOptions options, TextWriter error)
    {
        // `names` and `errors` are in the default set because they are the answer to the question the verb
        // is usually asked - where did this value come from - and because they cost nothing: both are
        // already in the index, and neither opens a payload. Their absence made a value that is in the
        // report in three places come back as `"…" is not in bodies, uris, steps, assertions`, which
        // reads as a proof of absence from the one verb whose job is to give one honestly.
        var targets = (options.In ?? "bodies,uris,steps,assertions,names,errors")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        // `--in ""`, `","` and `" "` are not null, so the default set does not apply, and they all split
        // to nothing - leaving a loop that never runs and every target test below false. The guard whose
        // whole purpose is that grep never silently searches nothing, defeated by the emptiest input.
        if (targets.Length == 0)
        {
            Refuse(error, RefusalKinds.Usage, "--in was given no targets.");
            error.WriteLine("Valid targets: " + string.Join(", ", GrepTargets));
            return null;
        }

        foreach (var target in targets)
            if (!GrepTargets.Contains(target, StringComparer.OrdinalIgnoreCase))
            {
                Refuse(error, RefusalKinds.Usage, $"Unknown --in target: {target}");
                error.WriteLine("Valid targets: " + string.Join(", ", GrepTargets));
                return null;
            }

        return targets;
    }

    internal static int Grep(ReportIndex index, QueryOptions options, QueryWriter writer, TextWriter error)
    {
        if (options.Positional.Count == 0)
        {
            Refuse(error, RefusalKinds.Usage, "What are you looking for? kronikol query grep <report> \"4173\"");
            return 2;
        }

        if (ResolveGrepTargets(options, error) is not { } targets)
            return 2;

        if (options.Number)
            return NumberGrep(index, options, writer, error, targets);

        var needle = options.Positional[0];
        var wantsBodies = targets.Contains("bodies");
        var hits = new List<string>();

        // Bodies and diagrams alike read through the cache's single open handle - grep touches every
        // distinct body, so it gains the most from not re-opening the file per read (QUERY_PERF_PLAN 3.3).
        using var cache = new BodyCache(index);

        foreach (var scenario in index.Scenarios)
        {
            if (targets.Contains("steps") || targets.Contains("assertions"))
            {
                foreach (var (path, _, step) in scenario.AllSteps())
                {
                    if (step.IsAssertion && !targets.Contains("assertions"))
                        continue;
                    if (!step.IsAssertion && !targets.Contains("steps"))
                        continue;

                    if (step.Text.Contains(needle, StringComparison.OrdinalIgnoreCase)
                        || (step.FailureMessage?.Contains(needle, StringComparison.OrdinalIgnoreCase) ?? false))
                        hits.Add($"{scenario.Address}/{path,-6} {(step.IsAssertion ? "assertion" : "step")}  "
                                 + QueryWriter.OneLine(step.FailureMessage ?? step.Text, 110));
                }
            }

            if (targets.Contains("names")
                && (scenario.Name.Contains(needle, StringComparison.OrdinalIgnoreCase)
                    || scenario.FeatureName.Contains(needle, StringComparison.OrdinalIgnoreCase)))
                hits.Add($"{scenario.Address,-9} name       {QueryWriter.OneLine($"{scenario.FeatureName} › {scenario.Name}", 110)}{scenario.InSuite}");

            if (targets.Contains("errors"))
            {
                if (scenario.ErrorMessage is { } message && message.Contains(needle, StringComparison.OrdinalIgnoreCase))
                    hits.Add($"{scenario.Address,-9} error      {QueryWriter.OneLine(message, 110)}");
                if (scenario.ErrorStackTrace is { } stack && stack.Contains(needle, StringComparison.OrdinalIgnoreCase))
                    hits.Add($"{scenario.Address,-9} stack      {QueryWriter.OneLine(StackFrameAround(stack, needle), 110)}");
            }

            if (targets.Contains("uris"))
                foreach (var interaction in scenario.Interactions.Where(i => RecordedUri.Holds(i.Uri, needle)))
                    hits.Add($"{interaction.Address(scenario),-9} uri        {QueryWriter.OneLine(RecordedUri.Visible(interaction.Uri), 110)}");

            if (targets.Contains("headers"))
                foreach (var interaction in scenario.Interactions.Where(i => i.HeaderCount > 0))
                    foreach (var (key, value) in PayloadReader.Headers(index, interaction))
                        if (key.Contains(needle, StringComparison.OrdinalIgnoreCase) || (value?.Contains(needle, StringComparison.OrdinalIgnoreCase) ?? false))
                            hits.Add($"{interaction.Address(scenario),-9} header     {QueryWriter.OneLine(key, 60)}: {QueryWriter.OneLine(value, 90)}");
        }

        // Bodies are searched once per distinct content, not once per occurrence: the same body appears
        // dozens of times in a real report and reading it dozens of times would be the slow half of this.
        if (wantsBodies)
        {
            foreach (var body in index.Bodies.Values)
            {
                var content = cache.Raw(body.Hash);
                if (content is null || !content.Contains(needle, StringComparison.OrdinalIgnoreCase))
                    continue;

                var where = body.Occurrences.Count == 1
                    ? body.Occurrences[0]
                    : $"{body.Occurrences[0]} ×{body.Occurrences.Count}";

                if (options.Values)
                {
                    var paths = PathEngine.PathsContaining(content, needle).ToList();
                    if (paths.Count == 0)
                        hits.Add($"{where,-16} body       {Excerpt(content, needle)}");
                    var shown = Math.Min(paths.Count, MaxPathsPerBody);
                    for (var p = 0; p < shown; p++)
                        hits.Add($"{where,-16} body       {paths[p]}" + (p == shown - 1 ? MorePaths(paths.Count - shown, body.Hash) : ""));
                }
                else
                {
                    hits.Add($"{where,-16} body       {body.Hash} {QueryWriter.Size(body.Length)}  {Excerpt(content, needle)}");
                }
            }
        }

        if (targets.Contains("notes"))
        {
            foreach (var scenario in index.Scenarios)
                for (var d = 0; d < scenario.Diagrams.Count; d++)
                {
                    var diagram = cache.ReadSlice(scenario.Diagrams[d]);
                    if (diagram is null)
                        continue;
                    foreach (var (i, text) in PayloadReader.Notes(diagram))
                        if (text.Contains(needle, StringComparison.OrdinalIgnoreCase))
                            hits.Add($"{scenario.Address}/d{d}/n{i,-4} note       {Excerpt(text, needle)}");
                }
        }

        if (options.Count)
        {
            // A count over the default targets is not a count over the report (#182): headers and notes are left out, and a
            // bare 0 read as proof that a credential in a header was absent. Said where --count says its caveats, on stderr.
            if (options.In is null)
                NoteSink(options, writer, error)($"! not searched: {string.Join(", ", GrepTargets.Except(targets))} (--in {string.Join(",", GrepTargets)} widens it)");
            writer.Count(hits.Count);
            return 0;
        }

        if (hits.Count == 0)
        {
            writer.Line($"\"{needle}\" is not in {string.Join(", ", targets)}");

            // `grep`'s positional is a search TERM, so an address pasted into it was reinterpreted as a
            // needle and answered "not found" at exit 0 - a confident negative about a scenario that is
            // in the report, from the one verb whose whole job is to answer that question honestly.
            // The grammar stays as it is; the miss says what it did with what it was given.
            if (Address.TryParse(needle, out var mistaken))
                writer.Note(mistaken.Kind switch
                {
                    AddressKind.Body => $"! {needle} is an address, not text — `body <report> {needle}` reads that payload",
                    AddressKind.StableId or AddressKind.TestId => $"! {needle} is an address, not text — `steps <report> {needle}` opens that scenario",
                    // A call, diagram or note is read by its own verb: steps refuses them since 5.23.0.
                    AddressKind.Interaction => $"! {needle} is an address, not text — `http <report> {needle}` reads that call",
                    AddressKind.Diagram => $"! {needle} is an address, not text — `diagram <report> {needle} --out F` writes that diagram",
                    AddressKind.Note => $"! {needle} is an address, not text — `note <report> {needle}` reads that note",
                    _ => $"! {needle} is an address, not text — `steps {needle}` opens it"
                });

            writer.Footer($"--in {string.Join(",", GrepTargets)} widens the search · notes are searched last because they are the expensive one");
            return 0;
        }

        // The needle alone was not enough: the offset indexes THIS hit list, and without --in and --values
        // the command in the footer rebuilds a different one, so page two silently comes from a different
        // corpus and the total changes underneath the reader. (The numeric path already did this.)
        writer.Page(hits, options.Offset, options.PageSize(200, writer, "hits"), "hits", hit => writer.Line(hit),
            ["grep", needle, .. options.RerunArgs()]);
        return 0;
    }

    /// <summary>
    /// The one stack frame the needle is in, rather than the whole trace. A stack is the longest string a
    /// scenario carries and printing it whole would make one hit cost more than the rest of the answer;
    /// the frame that matched is what tells the reader where to look.
    /// </summary>
    private static string StackFrameAround(string stack, string needle)
    {
        foreach (var line in stack.Split('\n'))
            if (line.Contains(needle, StringComparison.OrdinalIgnoreCase))
                return line.Trim();
        return stack;
    }

    /// <summary>How many paths in one body <c>grep --values</c> and <c>grep --number</c> print, each a row of their own.</summary>
    private const int MaxPathsPerBody = 4;

    /// <summary>
    /// What a body's last printed path adds when the body holds more matches than <see cref="MaxPathsPerBody"/>: how many,
    /// and the view of its shape, where the rest are (#161, plans/LIST_CAPS_PLAN.md R2). On the row, not a row of its own,
    /// so <c>--count</c> and the footer go on counting the rows printed.
    /// </summary>
    private static string MorePaths(int more, string hash) =>
        more > 0 ? $" · {more.ToString(System.Globalization.CultureInfo.InvariantCulture)} more path(s) in this body: body {hash} --keys" : "";

    private static string Excerpt(string text, string needle)
    {
        var at = text.IndexOf(needle, StringComparison.OrdinalIgnoreCase);
        if (at < 0)
            return "";
        var from = Math.Max(0, at - 30);
        var to = Math.Min(text.Length, at + needle.Length + 30);
        return (from > 0 ? "…" : "") + QueryWriter.OneLine(text[from..to], 80) + (to < text.Length ? "…" : "");
    }

    private static int Compare(ReportIndex index, QueryOptions options, QueryWriter writer, TextWriter error)
    {
        if (options.Positional.Count < 2)
        {
            Refuse(error, RefusalKinds.Usage, "Which two? kronikol query compare <report> s3 s7");
            return 2;
        }

        // Each through the resolver every scenario verb uses: this read both as ordinals, so a sid: in the report was
        // "not in this report" and s3/i2 was compared as s3 with nothing said (#184's audit).
        if (!TryWholeScenario(index, options.Positional[0], error, out var left) || !TryWholeScenario(index, options.Positional[1], error, out var right))
            return 2;

        writer.Line($"{left.Address} {QueryWriter.OneLine(left.Name, 60)}{left.InSuite}  [{left.Result}]  {left.DurationSeconds:0.##}s");
        writer.Line($"{right.Address} {QueryWriter.OneLine(right.Name, 60)}{right.InSuite}  [{right.Result}]  {right.DurationSeconds:0.##}s");
        writer.Line();

        if (left.ExampleValues.Count > 0 || right.ExampleValues.Count > 0)
        {
            foreach (var key in left.ExampleValues.Keys.Union(right.ExampleValues.Keys).Order())
            {
                var a = left.ExampleValues.GetValueOrDefault(key, "—");
                var b = right.ExampleValues.GetValueOrDefault(key, "—");
                if (a != b)
                    writer.Line($"example {QueryWriter.OneLine(key, 40)}: {QueryWriter.OneLine(a, 60)} → {QueryWriter.OneLine(b, 60)}");
            }
            writer.Line();
        }

        CompareSequences(writer, "steps",
            left.AllSteps().Select(s => $"{s.Step.Display} [{s.Step.Status}]").ToList(),
            right.AllSteps().Select(s => $"{s.Step.Display} [{s.Step.Status}]").ToList(),
            $"steps {left.Address} · steps {right.Address}");

        CompareSequences(writer, "calls",
            left.Interactions.Where(i => i.Type == "Request").Select(i => $"{i.ServiceName} {i.Summary()}").ToList(),
            right.Interactions.Where(i => i.Type == "Request").Select(i => $"{i.ServiceName} {i.Summary()}").ToList(),
            $"flow {left.Address} · flow {right.Address}");

        var leftBodies = left.Interactions.Select(i => i.BodyHash).Where(h => h is not null).ToHashSet();
        var rightBodies = right.Interactions.Select(i => i.BodyHash).Where(h => h is not null).ToHashSet();
        var shared = leftBodies.Intersect(rightBodies).Count();
        writer.Line();
        writer.Line($"bodies: {leftBodies.Count} vs {rightBodies.Count}, {shared} byte-identical");

        // The footer's claim — the first differing call is usually the answer — as an address, not advice.
        // Each call is compared with the same call in the other scenario, paired as `diff --body` pairs one
        // across runs: by position, two scenarios whose calls ran in another order had their first two
        // different calls suggested as the pair to diff.
        using var keys = CallPairing.CallKeys.Of(index);
        foreach (var (_, leftRequest, leftResponse) in AllInteractions(index, left))
        {
            if (CallPairing.Pair(left, leftRequest, right, keys, keys).Partner is not { } rightRequest)
                continue;
            var rightResponse = FindResponse(right, rightRequest);
            if (leftRequest.BodyHash is not null && rightRequest.BodyHash is not null && leftRequest.BodyHash != rightRequest.BodyHash)
            {
                writer.Line($"first differing body: diff {leftRequest.Address(left)} {rightRequest.Address(right)}");
                break;
            }
            if (leftResponse?.BodyHash is not null && rightResponse?.BodyHash is not null && leftResponse.BodyHash != rightResponse.BodyHash)
            {
                writer.Line($"first differing body: diff {leftResponse.Address(left)} {rightResponse.Address(right)}");
                break;
            }
        }

        foreach (var problem in keys.Problems)
            writer.Note("pairing: " + problem);
        writer.Footer("a passing neighbour is the best oracle for a failing scenario — the first differing call is usually the answer");
        return 0;
    }

    /// <summary>
    /// One scenario-level change between two runs: broken, new, fixed, slower or gone. The text form
    /// is carried alongside so the five sections render exactly as they did when they were built as
    /// lists of strings, while <c>--json</c> gets one flat list keyed by <c>kind</c>.
    /// </summary>
    private sealed record RunChange(string Kind, string Address, string StableId, string? Suite, string Name, string Result,
        string? ErrorMessage, double? BeforeSeconds, double? AfterSeconds, string Text);

    /// <summary>
    /// Scenarios keyed by stableId, each key holding every scenario that carries it, in file order; with
    /// <paramref name="testsOnly"/>, the tests alone.
    /// </summary>
    private static Dictionary<string, List<ScenarioEntry>> GroupByStableId(ReportIndex index, bool testsOnly = false)
    {
        var groups = new Dictionary<string, List<ScenarioEntry>>(StringComparer.Ordinal);
        foreach (var scenario in index.Scenarios)
        {
            if (testsOnly && scenario.NotATest)
                continue;
            if (!groups.TryGetValue(scenario.StableId, out var group))
                groups[scenario.StableId] = group = [];
            group.Add(scenario);
        }
        return groups;
    }

    /// <summary>
    /// The scenarios of two reports by the id they are matched by: their own, or, for a suite of the one that the other does not name and has
    /// scenarios without a suite beside, the ids both have without one, and the line that says so. The two were written before and after the release that finds
    /// their project's suite (#194), either a merge of several projects perhaps, or by Kronikol4J and Kronikol, which scope the ids of the same tests to none and to one.
    /// </summary>
    /// <remarks>
    /// Only where they pair most of the smaller of the two, since two projects may share a test name. A scenario whose own id does not come out
    /// of what the report says of it is matched by none: the other would be no better than a guess.
    /// </remarks>
    private static (Dictionary<string, List<ScenarioEntry>> Before, Dictionary<string, List<ScenarioEntry>> After, string? Note, IReadOnlyList<string?> Matched) GroupTheTwo(ReportIndex left, ReportIndex right, bool testsOnly = false)
    {
        var (ofLeft, ofRight) = (MatchedWithoutASuite(left, right, testsOnly), MatchedWithoutASuite(right, left, testsOnly));
        var notes = new[] { (Suites: ofRight, Other: left, Side: "old"), (Suites: ofLeft, Other: right, Side: "new") }.Where(side => side.Suites.Count > 0)
            .Select(side => $"! the {side.Side} report {(side.Other.SeveralSuites ? "has scenarios without a suite" : "names no suite")}, so the scenarios of {string.Join(" and ", side.Suites.Select(suite => QueryWriter.OneLine(suite, 80)))} are matched by the ids they would have without it").ToList();
        return (Grouped(left, ofLeft), Grouped(right, ofRight), notes.Count > 0 ? string.Join('\n', notes) : null, notes.Count > 0 ? [null, .. ofLeft, .. ofRight] : []);

        Dictionary<string, List<ScenarioEntry>> Grouped(ReportIndex index, List<string> without) => without.Count == 0 ? GroupByStableId(index, testsOnly)
            : index.Scenarios.Where(s => !testsOnly || !s.NotATest).GroupBy(s => s.Suite is { } suite && without.Contains(suite) ? IdWithoutASuite(s) : s.StableId, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);
    }

    private static string IdWithoutASuite(ScenarioEntry scenario) =>
        string.Equals(scenario.StableIdUnder(scenario.Suite), scenario.StableId, StringComparison.Ordinal) ? scenario.StableIdUnder(null) : scenario.StableId;

    /// <summary>The suites of a report that the other one does not name and most of whose scenarios, or of its scenarios without a suite, it holds under the ids they have without one.</summary>
    private static List<string> MatchedWithoutASuite(ReportIndex named, ReportIndex other, bool testsOnly)
    {
        if (named.Suites.All(suite => suite is null || other.Suites.Contains(suite, StringComparer.Ordinal)))
            return [];
        var without = other.Scenarios.Where(s => s.Suite is null && (!testsOnly || !s.NotATest)).Select(s => s.StableId).ToHashSet(StringComparer.Ordinal);
        return [.. named.Scenarios.Where(s => s.Suite is not null && (!testsOnly || !s.NotATest)).GroupBy(s => s.Suite!, StringComparer.Ordinal)
            .Where(suite => !other.Suites.Contains(suite.Key, StringComparer.Ordinal)
                && suite.Select(IdWithoutASuite).Distinct(StringComparer.Ordinal).ToList() is var ids && ids.Count(without.Contains) * 2 > Math.Min(ids.Count, without.Count))
            .Select(suite => suite.Key)];
    }

    /// <summary>How many differences of each sequence <c>compare</c> prints.</summary>
    private const int MaxDifferencesShown = 20;

    /// <summary>
    /// Two sequences side by side, position by position: how long each is and how many positions differ, then the first
    /// <see cref="MaxDifferencesShown"/> differences and a line naming <paramref name="view"/>, the two whole sequences,
    /// for the rest. The heading counted the sequences and the cut said nothing (#161, plans/LIST_CAPS_PLAN.md R2).
    /// </summary>
    private static void CompareSequences(QueryWriter writer, string noun, List<string> left, List<string> right, string view)
    {
        var differing = Enumerable.Range(0, Math.Max(left.Count, right.Count))
            .Where(i => (i < left.Count ? left[i] : null) != (i < right.Count ? right[i] : null))
            .ToList();
        writer.Line($"{noun}: {left.Count} vs {right.Count}" + (differing.Count > 0 ? $", {differing.Count} differ" : ""));
        foreach (var i in differing.Take(MaxDifferencesShown))
        {
            writer.Line($"  {i,3}  - {QueryWriter.OneLine(i < left.Count ? left[i] : "(none)", 70)}");
            writer.Line($"       + {QueryWriter.OneLine(i < right.Count ? right[i] : "(none)", 70)}");
        }

        if (differing.Count > MaxDifferencesShown)
            writer.Line("  " + QueryWriter.CutLine(differing.Count - MaxDifferencesShown, "difference(s)", null, view));
        if (differing.Count == 0)
            writer.Line("  identical");
    }

    /// <summary>
    /// Services that captured fewer calls in the new run than in the old, over the scenarios both runs
    /// hold, worst first; the total when it fell; and a service one scenario stopped seeing entirely even
    /// where the total held. This is the "gold standard" check a suite runs after changing tracking
    /// configuration: interactions can decrease silently, because nothing fails when a client stops
    /// being tracked - the tests still pass and the diagrams are just thinner.
    /// </summary>
    /// <remarks>
    /// <para>Over MATCHED scenarios, not whole files. Whole-file totals were compared, so one added test
    /// hid a total capture loss - its calls made up the difference - and one removed test invented one,
    /// its calls read as "no longer tracked". What the unmatched scenarios carried is stated, never
    /// compared.</para>
    ///
    /// <para>Requests only, so a response the capture missed does not read as a lost call. A new run that
    /// captured NOTHING where the old run captured calls is the total loss, and reads as one: tracking
    /// switched off is exactly the regression this section exists for, and it used to be skipped as
    /// "absent is not lost" - after which the diff printed "no change in tracked calls". The one absence
    /// that is not a loss is a file that cannot carry traffic at all, a mergeable file written before
    /// 3.1.0, and the caller tells that apart by its version rather than by its count.</para>
    /// </remarks>
    private static List<string> TrackingLosses(
        IReadOnlyList<(ScenarioEntry Then, ScenarioEntry Now)> matched,
        IReadOnlyList<ScenarioEntry> gone,
        IReadOnlyList<ScenarioEntry> fresh)
    {
        var rows = new List<string>();
        // What a scenario called that a merge put back without its calls (#231) nobody here knows: it is no loss, and no gain.
        var unknown = matched.Count(m => m.Then.CallsUnknown || m.Now.CallsUnknown);
        if (unknown > 0)
            matched = [.. matched.Where(m => !m.Then.CallsUnknown && !m.Now.CallsUnknown)];
        if (matched.Count == 0)
            return rows;

        static Dictionary<string, int> Requests(IEnumerable<ScenarioEntry> scenarios) =>
            scenarios.SelectMany(sc => sc.Interactions)
                .Where(i => string.Equals(i.Type, "Request", StringComparison.OrdinalIgnoreCase))
                .GroupBy(i => i.ServiceName, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);

        var before = Requests(matched.Select(m => m.Then));
        var after = Requests(matched.Select(m => m.Now));

        var totalBefore = before.Values.Sum();
        var totalAfter = after.Values.Sum();
        if (totalBefore == 0)
            return rows;

        if (totalAfter < totalBefore)
            rows.Add(totalAfter == 0
                ? $"total  {totalBefore} → 0 calls  — nothing tracked"
                : $"total  {totalBefore} → {totalAfter} calls  ({totalAfter - totalBefore})");

        foreach (var (service, then) in before.OrderByDescending(e => e.Value - (after.TryGetValue(e.Key, out var n) ? n : 0)))
        {
            var now = after.TryGetValue(service, out var count) ? count : 0;
            if (now >= then)
                continue;
            rows.Add(now == 0
                ? $"{QueryWriter.OneLine(service, 40)}  {then} → 0 calls  — no longer tracked"
                : $"{QueryWriter.OneLine(service, 40)}  {then} → {now} calls  ({now - then})");
        }

        // A service one scenario stopped seeing entirely while the totals held, because another scenario
        // gained the same calls. Correlation breaking in one test looks exactly like this; so does a
        // refactor that moved the calls, and the reader can tell which - the diff cannot.
        foreach (var (then, now) in matched)
        {
            var nowServices = Requests([now]);
            foreach (var (service, count) in Requests([then]))
            {
                if (nowServices.ContainsKey(service))
                    continue;
                var elsewhere = after.TryGetValue(service, out var still) ? still : 0;
                if (elsewhere < before[service])
                    continue;
                rows.Add($"{QueryWriter.OneLine(service, 40)}  {count} → 0 calls in {now.Address} {QueryWriter.OneLine(now.Name, 40)}{now.InSuite}  — still {elsewhere} elsewhere");
            }
        }

        if (rows.Count > 0)
        {
            var parts = new List<string>();
            var goneCalls = Requests(gone).Values.Sum();
            if (goneCalls > 0)
                parts.Add($"{goneCalls} calls in {gone.Count} scenario(s) only in the old run");
            var freshCalls = Requests(fresh).Values.Sum();
            if (freshCalls > 0)
                parts.Add($"{freshCalls} calls in {fresh.Count} new scenario(s)");
            if (unknown > 0)
                parts.Add($"{unknown} scenario(s) whose calls are not in one of the two reports");
            if (parts.Count > 0)
                rows.Add("not compared: " + string.Join(", ", parts));
        }

        return rows;
    }

    /// <summary>
    /// The two shapes of run pair that cannot be matched on stableId, refused with the reason - rather
    /// than reported as "every scenario is new and every scenario is gone" at exit 0, which is what a
    /// diff across them printed, under a note saying the scenarios had been matched by position.
    /// </summary>
    /// <remarks>
    /// A side with no scenarios at all takes part in neither check: it has nothing to match, and an empty
    /// old run against a full new one is a true answer, not a mismatch.
    /// </remarks>
    private static int? RefuseUnmatchable(ReportIndex left, ReportIndex right,
        Dictionary<string, List<ScenarioEntry>> before, Dictionary<string, List<ScenarioEntry>> after, TextWriter error)
    {
        if (left.Scenarios.Count == 0 || right.Scenarios.Count == 0)
            return null;

        var leftHasIds = left.Scenarios.Any(s => s.StableId.Length > 0);
        var rightHasIds = right.Scenarios.Any(s => s.StableId.Length > 0);
        if (leftHasIds != rightHasIds)
        {
            var (lacking, side) = leftHasIds ? (right, "new") : (left, "old");
            Refuse(error, RefusalKinds.Unsupported, $"Cannot match scenarios: the {side} report ({Path.GetFileName(lacking.Path)}) has no stableIds — written before 3.0.47, or by hand — and the other has.");
            error.WriteLine("Matched by position, every scenario would read as new and gone. Re-run the older side with a current Kronikol, or compare two reports of the same vintage.");
            return 2;
        }

        // An older Kronikol's merge of several suites computed every id without one, so what a suite of the other report has in it is
        // there under other ids (#152). A project that names no suite has the ids it had, so the pair as a whole can share some.
        foreach (var (merge, side, other, itsIds) in new[] { (left, "old", right, before), (right, "new", left, after) })
        {
            if (merge.SeveralSuites || merge.Suite is not null || !merge.Diagnostics.Exists(d => MergeableReportMerger.SaysItKeptNoSuite(d.Message)))
                continue;
            var held = merge.Scenarios.Select(s => s.Name).ToHashSet(StringComparer.Ordinal);
            var unmatched = other.Scenarios.Where(s => s.Suite is not null).GroupBy(s => s.Suite!, StringComparer.Ordinal)
                .Where(suite => suite.Any(s => held.Contains(s.Name)) && !suite.Any(s => itsIds.ContainsKey(s.StableId))).Select(suite => suite.Key).ToList();
            if (unmatched.Count == 0)
                continue;
            Refuse(error, RefusalKinds.Unsupported, $"Cannot match the scenarios of {string.Join(", ", unmatched)}: the {side} report was merged from several suites by an older Kronikol, which computed their ids without a suite.");
            error.WriteLine("Matched by stableId, they would read as new and gone. Compare with a merge made since, or with that project's own report.");
            return 2;
        }

        // Both sides have ids and none agrees, while the scenario NAMES do: the ids were computed under
        // different suites. Since 3.1.0 the suite is folded into the hash, so a run whose SuiteName
        // changed, a merge across suites, or a Kronikol4J run (which scopes its ids to no suite) beside a
        // .NET run of the same tests share nothing but names. Two unrelated suites share no names and are
        // compared as they always were - everything gone, everything new - which for them is the truth.
        if (leftHasIds && !before.Keys.Intersect(after.Keys, StringComparer.Ordinal).Any())
        {
            var names = left.Scenarios.Select(s => s.Name).Intersect(right.Scenarios.Select(s => s.Name), StringComparer.Ordinal).Count();
            if (names > 0)
            {
                Refuse(error, RefusalKinds.Unsupported, $"Cannot match scenarios: no stableId is shared by the two reports, yet {names} scenario name(s) are. "
                    + $"The ids were computed under different suites — old: {SuitesOf(left)}, new: {SuitesOf(right)}.");
                error.WriteLine("Matched by stableId, every scenario would read as new and gone. Give both runs the same SuiteName, or compare two reports of one suite.");
                return 2;
            }
        }

        return null;
    }

    /// <summary>
    /// The suites one side of a diff holds and the other does not (#152): a project that did not run is one fact, which the list of its
    /// scenarios as gone, or as new, does not say.
    /// </summary>
    private static void NoteLackingSuites(ReportIndex holds, string side, ReportIndex lacks, string otherSide, string readAs, IReadOnlyList<string?> matched, Action<string> note)
    {
        var suites = Lacking(holds, lacks, matched);
        if (suites.Count == 0)
            return;
        var (one, named) = (suites.Count == 1, string.Join(", ", suites.Select(suite => $"{HistorySuites.Name(suite.Suite)} ({suite.Tests.Count})")));
        note($"! {suites.Count} suite{(one ? "" : "s")} of the {side} report {(one ? "is" : "are")} not in the {otherSide} one, so {(one ? "its" : "their")} scenarios read as {readAs}: {named}");
    }

    /// <summary>
    /// A project whose SuiteName was set or changed between two merges is one that each of them lacks: its tests have other ids, and one that
    /// broke is listed as new. It cannot be told from two projects whose tests share their names, so it is said and not refused.
    /// </summary>
    private static void NoteRenamedSuites(ReportIndex left, ReportIndex right, IReadOnlyList<string?> matched, Action<string> note)
    {
        var gone = Lacking(left, right, matched);
        foreach (var now in Lacking(right, left, matched))
        {
            var names = now.Tests.Select(NameOf).ToHashSet();
            var (then, shared) = gone.Select(suite => (suite.Suite, Shared: suite.Tests.Select(NameOf).Distinct().Count(names.Contains))).OrderByDescending(suite => suite.Shared).FirstOrDefault();
            if (shared > 0)
                note($"! {HistorySuites.Name(then)} of the old report and {HistorySuites.Name(now.Suite)} of the new one have {shared} test name{(shared == 1 ? "" : "s")} in common: if that is one project whose SuiteName changed, "
                     + "a test of it that broke is listed under New as [Failed], not as BROKE");
        }

        static (string, string) NameOf(ScenarioEntry test) => (test.FeatureName, test.Name);
    }

    /// <summary>The suites one side of a diff holds and the other does not, each with its tests, but for those whose scenarios were <paramref name="matched"/> without one.</summary>
    private static List<(string? Suite, List<ScenarioEntry> Tests)> Lacking(ReportIndex holds, ReportIndex lacks, IReadOnlyList<string?> matched) =>
        [.. holds.Scenarios.Where(s => !s.NotATest && !lacks.Suites.Contains(s.Suite) && !matched.Contains(s.Suite)).GroupBy(s => s.Suite ?? "", StringComparer.Ordinal).Select(suite => (suite.First().Suite, suite.ToList()))];

    private static string SuitesOf(ReportIndex index) =>
        index.SeveralSuites ? string.Join(", ", index.Suites.Select(HistorySuites.Name)) : index.Suite ?? "(none recorded)";

    /// <summary>
    /// The second report of a diff, resolved and gated exactly as the first one is.
    /// </summary>
    /// <remarks>
    /// This is the third path to <see cref="ReportScanner"/> and it used to be the least careful: no
    /// identity gate, no version gates, and no <see cref="QueryCommand.ResolveReport"/>, so it could not
    /// be handed a directory the way every other verb can, and an arbitrary JSON file became "the new
    /// run" - producing a full removed-everything diff against a file that was never a run at all.
    /// `diff` is also the one verb that returns early from WriteProvenance, so nothing downstream would
    /// have remarked on it either.
    /// </remarks>
    private static ReportIndex? Scan(string path, TextWriter error)
    {
        if (QueryCommand.ResolveReport(path, error) is not { } resolved)
            return null;

        ReportIndex index;
        try
        {
            index = ReportScanner.Scan(resolved);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            Refuse(error, RefusalKinds.Unreadable, $"Could not read {resolved}: {exception.Message}");
            return null;
        }

        return ReportGate.Refuse(index, resolved, error) is null ? index : null;
    }

    /// <summary>One side's provenance header, prefixed with which side it is, written where <paramref name="note"/> writes.</summary>
    private static void WriteSideProvenance(ReportIndex index, string side, Action<string> note)
    {
        foreach (var line in QueryCommand.ProvenanceNotes(index))
            note($"! {side}: {line}");
    }

    /// <summary>
    /// Finds the report a <c>--baseline-run</c> diff compares against: a run kept under the reports directory
    /// the command line named, resolved exactly as <c>--run</c> resolves one (an id, a unique part of one, the
    /// folder name, <c>last-failed</c>, <c>previous</c>) and against the same directory, so the two flags
    /// compose. The run the report already is says nothing diffed against itself and is refused; a run that
    /// is not kept is refused the way every verb refuses it, with the ledger named as the way on.
    /// </summary>
    private static string? ResolveBaselineRun(ReportIndex given, string reportArgument, string wanted, TextWriter error)
    {
        switch (RetainedRunResolver.Resolve(reportArgument, wanted, error, out var kept, out var resolvedName))
        {
            case RetainedRunOutcome.Found when string.Equals(Path.GetFullPath(kept!), Path.GetFullPath(given.Path), StringComparison.OrdinalIgnoreCase):
                var alias = string.Equals(resolvedName, wanted, StringComparison.Ordinal) ? "" : $" ({resolvedName})";
                Refuse(error, RefusalKinds.Usage, $"{wanted} is the run the report already is{alias}; name another: previous, last-failed, a run id or a folder under runs/.");
                return null;
            case RetainedRunOutcome.Found:
                return kept;
            case RetainedRunOutcome.NotRetained:
                RetainedRunResolver.RefuseNotRetained(reportArgument, wanted, error);
                return null;
            default:
                return null;
        }
    }

    /// <summary>
    /// Names for the two sides of a diff: the file name, unless both files are called the same thing -
    /// which is the norm under <c>--baseline</c> - in which case each is shown relative to the deepest
    /// directory they share, so the labels differ by exactly what distinguishes the files.
    /// </summary>
    private static (string Left, string Right) DiffLabels(string leftPath, string rightPath)
    {
        var left = Path.GetFileName(leftPath);
        var right = Path.GetFileName(rightPath);
        if (!string.Equals(left, right, StringComparison.OrdinalIgnoreCase))
            return (left, right);

        var common = CommonDirectory(Path.GetFullPath(leftPath), Path.GetFullPath(rightPath));
        return common is null
            ? (leftPath, rightPath)
            : (Path.GetRelativePath(common, leftPath), Path.GetRelativePath(common, rightPath));
    }

    private static string? CommonDirectory(string left, string right)
    {
        for (var directory = Path.GetDirectoryName(left); !string.IsNullOrEmpty(directory); directory = Path.GetDirectoryName(directory))
            if (right.StartsWith(directory + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                return directory;
        return null;
    }

    /// <summary>
    /// Compares two bodies in one report, or two runs.
    ///
    /// <para><paramref name="given"/> is the report named on the command line. In
    /// <c>diff &lt;old&gt; &lt;new&gt;</c> that is the OLD one; under <c>--baseline</c> it is the CURRENT
    /// run and the old side is resolved by convention, and under <c>--baseline-run</c> the old side is a run
    /// kept under <c>runs/</c>, named as <c>--run</c> names one. The two are oriented before anything is
    /// printed, because a diff running backwards reports every regression as a fix and still exits 0.</para>
    /// </summary>
    private static int Diff(ReportIndex given, QueryOptions options, QueryWriter writer, TextWriter error,
        Func<string, string?> getEnv)
    {
        if (options.Positional.Count == 0 && !options.Baseline && options.BaselineRun is null)
        {
            Refuse(error, RefusalKinds.Usage, "Diff takes two reports (kronikol query diff <old.json> <new.json> [--body s3/i47])");
            error.WriteLine("or two bodies in one report (kronikol query diff <report> s3/i47 s7/i47).");
            error.WriteLine("Or compare against last-green: kronikol query diff <report> --baseline.");
            error.WriteLine("Or against a run kept under <reports>/runs/: kronikol query diff <report> --baseline-run last-failed.");
            return 2;
        }

        if (options.Baseline && options.BaselineRun is not null)
        {
            Refuse(error, RefusalKinds.Usage, "Pass one of --baseline and --baseline-run: each names the old side of the diff.");
            return 2;
        }

        // --baseline-run names the old side itself, so a positional beside it - a second report, or a body
        // address - would be one of two things read and one ignored. Refused, not half-answered.
        if (options.BaselineRun is not null && options.Positional.Count > 0)
        {
            Refuse(error, RefusalKinds.Usage, $"--baseline-run names the old side itself; {options.Positional[0]} cannot be given beside it (a body across the two runs is --body s3/i47).");
            return 2;
        }

        // So does --baseline. Beside a second report it diffed the baseline and dropped the report; beside
        // two addresses it diffed the bodies and dropped the flag. Both at exit 0.
        if (options.Baseline && options.Positional.Count > 0)
        {
            Refuse(error, RefusalKinds.Usage, $"--baseline names the old side itself; {options.Positional[0]} cannot be given beside it (a body across the two runs is --body s3/i47).");
            return 2;
        }

        // A first positional that parses as an address is a body diff inside the single report;
        // otherwise it is the second report of the two-file run diff. Each form refuses what it does not
        // read, before a line is written: every flag below is legal for `diff`, so the per-verb check cannot
        // see that the form chosen would drop it.
        if (options.Positional.Count > 0 && Address.TryParse(options.Positional[0], out _))
        {
            if (options.BodyAddress is not null || options.Body)
            {
                Refuse(error, RefusalKinds.Usage, "--body names a call to compare across two runs (diff <old.json> <new.json> --body s3/i47), so beside two addresses in one report it is refused rather than ignored.");
                return 2;
            }

            if (options.Positional.Count > 2)
            {
                Refuse(error, RefusalKinds.Usage, $"diff compares two bodies; {options.Positional[2]} would be ignored, so it is refused. Compare it with one of them in a call of its own.");
                return 2;
            }

            return BodyDiff(given, options, writer, error);
        }

        // Two runs, compared whole or for one call. A third positional is dropped by both.
        if (options.Positional.Count > 1)
        {
            var extra = options.Positional[1];
            Refuse(error, RefusalKinds.Usage, Address.TryParse(extra, out var mistaken) && mistaken.Kind == AddressKind.Interaction && options.BodyAddress is null
                ? $"diff compares two reports, or two bodies in one report; {extra} beside two reports would be ignored, so it is refused. One call across the two runs is: {QueryOptions.Shell(["kronikol", "query", "diff", options.File!, options.Positional[0], "--body", extra])}"
                : $"diff compares two reports; {extra} would be ignored, so it is refused.");
            return 2;
        }

        if (options.BodyAddress is null)
        {
            if (options.Body)
            {
                Refuse(error, RefusalKinds.Usage, "--body names the call to compare across the two runs: --body s3/i47, an address the old report lists. On its own it would be ignored, so it is refused.");
                return 2;
            }

            // The run diff prints every section at once, cut for the terminal; --json is the uncut list.
            // Paging rows that render under six headings is a feature, not a fix (plans/DIFF_BODY_CALL_PAIRING_PLAN.md Q9).
            if (options.Given.FirstOrDefault(flag => flag is "--offset" or "--limit") is { } paging)
            {
                Refuse(error, RefusalKinds.Usage, $"The run diff does not read {paging}, so it is refused rather than ignored: it prints every change at once, and --json lists every row uncut.");
                error.WriteLine("--offset and --limit page a body diff: diff <old.json> <new.json> --body s3/i47.");
                return 2;
            }
        }

        ReportIndex left, right;
        if (options.BaselineRun is { } wantedRun)
        {
            if (ResolveBaselineRun(given, options.File!, wantedRun, error) is not { } kept)
                return 2;

            if (Scan(kept, error) is not { } scanned)
                return 1;

            // As under --baseline: the named report is the new run, the kept run what it is measured against.
            (left, right) = (scanned, given);
        }
        else if (options.Baseline)
        {
            if (ResolveBaseline(given, getEnv, error) is not { } baseline)
                return 2;

            if (Scan(baseline, error) is not { } scanned)
                return 1;

            // The named report is the new run; the baseline is what it is measured against.
            (left, right) = (scanned, given);
        }
        else
        {
            if (Scan(options.Positional[0], error) is not { } scanned)
                return 1;

            (left, right) = (given, scanned);
        }

        // The given side belongs to the command; the other is this verb's own to dispose.
        using var other = ReferenceEquals(left, given) ? right : left;

        if (options.BodyAddress is { } bodyAddress)
            return CrossRunBodyDiff(left, right, bodyAddress, options, writer, error);

        // stableId is the cross-run key: it survives a re-run, and since example values went into the hash
        // it tells one row of a scenario outline from another, which is where per-row matching matters.
        // It is not unique, though: a [Theory] with repeated data, the same row in two Examples: blocks or a
        // retried scenario give several scenarios one id, so each id holds a list and the lists are matched
        // in order — a duplicate key must never take the whole diff down.
        // The runs' tests: a scenario that is not a test comes and goes with the traffic, and lasts as long as it does, so
        // it is no change of the run's, new, gone, fixed or slower (plans/RUN_WINDOW_PLAN.md R1).
        var (before, after, withoutASuite, suitesMatched) = GroupTheTwo(left, right, testsOnly: true);

        // Before a line is written: a pair that cannot be matched is refused whole, not half-answered.
        if (RefuseUnmatchable(left, right, before, after, error) is { } refusal)
            return refusal;

        // The provenance header every other verb gets, which `diff` alone used to skip because a note
        // with two reports in scope does not say which one it is about. The side is the whole point: a
        // defaulted verdict on the NEW run turns a scenario that died mid-run into `Fixed`, and the same
        // diagnostic on the OLD run means the opposite. `WriteProvenance` returns early for this verb so
        // that these can be written once both sides are resolved and can be named. Under --count they go
        // to stderr, as every verb's do: the answer is one token.
        var note = NoteSink(options, writer, error);
        WriteSideProvenance(left, "old", note);
        WriteSideProvenance(right, "new", note);
        if (withoutASuite is not null)
            note(withoutASuite);

        // Under --baseline both files are usually called TestRunReport.json, so a bare file name would
        // label the two sides identically.
        var (leftLabel, rightLabel) = DiffLabels(left.Path, right.Path);
        if (!options.Count)
        {
            // each run's tests, as its summary counts them: a scenario that is not a test is in no count (plans/RUN_WINDOW_PLAN.md R1)
            writer.Line($"- {leftLabel}  {left.StartTime}  {left.Scenarios.Count(s => !s.NotATest)} scenarios, {left.Scenarios.Count(s => s.Failed && !s.NotATest)} failed");
            writer.Line($"+ {rightLabel}  {right.StartTime}  {right.Scenarios.Count(s => !s.NotATest)} scenarios, {right.Scenarios.Count(s => s.Failed && !s.NotATest)} failed");
            writer.Line();
        }

        // A report older than 3.0.47 carries no stableId at all, so every scenario lands in the
        // empty-string group. That is not a collision - it is a file with no cross-run identity, and
        // the match falls back to position. Saying "N scenarios share a stableId (repeated rows or
        // retries)" about the whole file would be alarming and untrue.
        var unidentified = before.Values.Concat(after.Values).Where(group => group[0].StableId.Length == 0).Sum(group => group.Count);
        if (unidentified > 0)
            note("! this report has no stableIds (written before 3.0.47) — scenarios matched by position");

        if (left.SeveralSuites || right.SeveralSuites)
        {
            NoteLackingSuites(left, "old", right, "new", "gone", suitesMatched, note);
            NoteLackingSuites(right, "new", left, "old", "new", suitesMatched, note);
            NoteRenamedSuites(left, right, suitesMatched, note);
        }

        var repeated = before.Values.Concat(after.Values)
            .Where(group => group.Count > 1 && group[0].StableId.Length > 0)
            .Sum(group => group.Count);
        if (repeated > 0)
            note($"! {repeated} scenarios share a stableId (repeated rows or retries) — matched in order");

        // Records, not pre-rendered strings. The text below renders them back byte for byte; a
        // string is the one thing `items` cannot make structure out of, and these seven sections are
        // the whole content of a run diff.
        var broke = new List<RunChange>();
        var fixedUp = new List<RunChange>();
        var fresh = new List<RunChange>();
        var slower = new List<RunChange>();
        var matched = new List<(ScenarioEntry Then, ScenarioEntry Now)>();
        // Each scenario's own time where both runs say what the warm-up took (plans/WARM_UP_PLAN.md Q7): the scenario that
        // went first pays the app's warm-up, and which one that is can change between runs. A run written since the marks
        // that paid none writes none and is read as paying none, where until 4.16.3 it was read by wall time beside a
        // marked run, so a warm-up that moved into a scenario read as a slowdown. A run written before the marks may hold a
        // warm-up nothing names, so both runs are read by wall time, as they were.
        var leftOut = ReportScanner.MarksWarmUp(left) && ReportScanner.MarksWarmUp(right);
        double Seconds(ScenarioEntry scenario) => leftOut ? scenario.TimeLeftSeconds : scenario.DurationSeconds;
        var freshScenarios = new List<ScenarioEntry>();

        foreach (var (id, nowGroup) in after)
        {
            before.TryGetValue(id, out var thenGroup);
            for (var position = 0; position < nowGroup.Count; position++)
            {
                var now = nowGroup[position];
                if (thenGroup is null || position >= thenGroup.Count)
                {
                    // Its own section. These rendered under "Broken", so a new scenario that PASSED was
                    // listed as broken - the JSON always said `new`, and the text now agrees with it.
                    fresh.Add(new RunChange("new", now.Address, now.StableId, now.Suite, now.Name, now.Result, null, null, null,
                        $"  {now.Address} {QueryWriter.OneLine(now.Name, 70)}{now.InSuite} [{now.Result}]"));
                    freshScenarios.Add(now);
                    continue;
                }

                var then = thenGroup[position];
                matched.Add((then, now));
                if (then.Failed && !now.Failed)
                    fixedUp.Add(new RunChange("fixed", now.Address, now.StableId, now.Suite, now.Name, now.Result, null, null, null,
                        $"  fixed {now.Address} {QueryWriter.OneLine(now.Name, 70)}{now.InSuite}"));
                else if (!then.Failed && now.Failed)
                    broke.Add(new RunChange("broke", now.Address, now.StableId, now.Suite, now.Name, now.Result,
                        now.ErrorMessage, null, null,
                        $"  BROKE {now.Address} {QueryWriter.OneLine(now.Name, 70)}{now.InSuite}"
                        + (now.ErrorMessage is { } e ? $"\n          {QueryWriter.OneLine(e, 100)}" : "")));

                if (Seconds(then) > 0.1 && Seconds(now) > Seconds(then) * 1.5)
                    slower.Add(new RunChange("slower", now.Address, now.StableId, now.Suite, now.Name, now.Result, null,
                        Seconds(then), Seconds(now),
                        $"  {now.Address} {Seconds(then):0.##}s → {Seconds(now):0.##}s  {QueryWriter.OneLine(now.Name, 60)}{now.InSuite}"));
            }
        }

        // Every old scenario beyond what the new run holds under the same id — a whole id that vanished,
        // or the third repeat of a row that now runs twice.
        var gone = before
            .SelectMany(entry => entry.Value.Skip(after.TryGetValue(entry.Key, out var nowGroup) ? nowGroup.Count : 0))
            .ToArray();

        // A merge can know that it lacks some of what a run of the suite ran (#231): one that is not in it was not taken out of the suite.
        List<RunChange> NotThere(string kind, bool isMissing) => gone.Where(scenario => right.LacksSomeOf(scenario.Suite) == isMissing)
            .Select(scenario => new RunChange(kind, scenario.Address, scenario.StableId, scenario.Suite, scenario.Name,
                scenario.Result, scenario.ErrorMessage, null, null,
                $"  {QueryWriter.OneLine(scenario.Name, 80)}{scenario.InSuite}"))
            .ToList();
        var (goneRows, missingRows) = (NotThere("gone", isMissing: false), NotThere("missing", isMissing: true));
        if (freshScenarios.Exists(scenario => left.LacksSomeOf(scenario.Suite)))
            note("! the old report is a merge that lacks some of what its run ran, so a scenario that reads as new may have been in that run");

        var leftCarries = ReportScanner.CarriesInteractions(left);
        var rightCarries = ReportScanner.CarriesInteractions(right);

        // How many changes: the rows `items` holds, the same number --json gives as its length. The flag
        // was declared for this verb and read only by the body forms, so the whole run diff came back.
        if (options.Count)
        {
            if (!leftCarries)
                note("! old: a mergeable file written before 3.1.0 carries no interactions — tracked calls not compared");
            if (!rightCarries)
                note("! new: a mergeable file written before 3.1.0 carries no interactions — tracked calls not compared");
            writer.Count(broke.Count + fixedUp.Count + fresh.Count + slower.Count + goneRows.Count + missingRows.Count);
            return 0;
        }

        Section("Broken", broke);
        Section("Fixed", fixedUp);
        Section("New", fresh);
        Section("Slower", slower);
        foreach (var (title, rows) in new[] { ($"Gone ({goneRows.Count}):", goneRows), ($"Missing ({missingRows.Count}), as the new report is a merge that lacks some of what its run ran:", missingRows) })
        {
            if (rows.Count == 0)
                continue;
            writer.Line(title);
            foreach (var row in rows.Take(10))
                writer.Line(row.Text);
            // Cut at ten with nothing said but the count in the heading.
            if (rows.Count > 10)
                writer.Line($"  … {rows.Count - 10} more (--json lists every row)");
            writer.Line();
        }

        // Tracking fidelity is the failure this diff exists to catch that no test failure will: an
        // upgrade or a config change stops a client being tracked, every test still passes, and the
        // diagrams quietly lose a service. Reported only when calls were LOST - a run that captured
        // more than last time needs no warning - and only over the scenarios both runs hold. A side
        // that cannot carry traffic at all is said, and left out of the comparison rather than read as
        // a run that lost all of it.
        if (!leftCarries)
            note("! old: a mergeable file written before 3.1.0 carries no interactions — tracked calls not compared");
        if (!rightCarries)
            note("! new: a mergeable file written before 3.1.0 carries no interactions — tracked calls not compared");
        var trackingRows = leftCarries && rightCarries ? TrackingLosses(matched, gone, freshScenarios) : [];
        if (trackingRows.Count > 0)
        {
            writer.Line($"Tracking ({trackingRows.Count}):");
            foreach (var row in trackingRows.Take(10))
                writer.Line("  " + row);
            if (trackingRows.Count > 10)
                writer.Line($"  … and {trackingRows.Count - 10} more (--json lists every row)");
            writer.Line();
        }

        if (broke.Count == 0 && fixedUp.Count == 0 && fresh.Count == 0 && slower.Count == 0 && goneRows.Count == 0 && missingRows.Count == 0 && trackingRows.Count == 0)
            note(leftCarries && rightCarries
                ? "no change in results, timings or tracked calls"
                : "no change in results or timings");

        // One flat `items`, each row saying which kind of change it is - the text renders the same
        // rows under six headings, but a heading is a layout, not a field. Uncapped here on purpose:
        // the Take(15)/Take(10) above keep the terminal readable, and a script asked for everything.
        writer.Data("left", new { report = left.Path, startTime = left.StartTime, scenarios = left.Scenarios.Count(s => !s.NotATest), failed = left.Scenarios.Count(s => s.Failed && !s.NotATest) });
        writer.Data("right", new { report = right.Path, startTime = right.StartTime, scenarios = right.Scenarios.Count(s => !s.NotATest), failed = right.Scenarios.Count(s => s.Failed && !s.NotATest) });
        foreach (var change in broke.Concat(fixedUp).Concat(fresh).Concat(slower).Concat(goneRows).Concat(missingRows))
            writer.Item(new
            {
                kind = change.Kind,
                address = change.Address,
                stableId = change.StableId,
                suite = change.Suite,
                scenario = change.Name,
                result = change.Result,
                errorMessage = change.ErrorMessage,
                beforeSeconds = change.BeforeSeconds,
                afterSeconds = change.AfterSeconds
            });
        writer.Data("tracking", trackingRows);

        writer.Footer("matched on stableId · compare s3 s7 for two scenarios in one run");
        return 0;

        void Section(string title, List<RunChange> rows)
        {
            if (rows.Count == 0)
                return;
            writer.Line($"{title} ({rows.Count}):");
            foreach (var row in rows.Take(15))
                writer.Line(row.Text);
            if (rows.Count > 15)
                writer.Line($"  … {rows.Count - 15} more (--json lists every row)");
            writer.Line();
        }
    }
}
