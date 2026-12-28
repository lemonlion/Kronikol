using Kronikol.Tracking;

namespace Kronikol.Ingestion;

/// <summary>
/// How <see cref="IngestAttribution.AttributeByWindow(IReadOnlyList{InteractionRecord}, IReadOnlyList{IngestAttribution.TestWindow}, WindowAttributionMode, string?)"/>
/// resolves a record whose timestamp falls inside more than one test window.
/// </summary>
public enum WindowAttributionMode
{
    /// <summary>
    /// The historical rule: the window that <em>started latest</em> wins — the innermost test in
    /// flight. Right for suites that nest or wrap tests; wrong for suites that run tests
    /// <em>concurrently</em>, where "latest started" is merely "whichever worker began most recently".
    /// </summary>
    InnermostWins,

    /// <summary>
    /// A record is attributed only when <em>exactly one</em> window contains its timestamp. Inside
    /// two or more (parallel workers), it is left unattributed — honestly ambiguous, for the
    /// session fold or <see cref="IngestRequest.DropUnattributed"/> — and counted. With one worker
    /// windows never overlap, so this is behaviour-preserving there.
    /// </summary>
    ExclusiveOnly,
}

/// <summary>
/// Attribution and phase assignment for captures that arrive without a test identity of their own —
/// a database tee, an OTLP span exporter, a shared sidecar. Both passes work purely from the tests
/// NDJSON's timeline, so any capturer benefits without having to propagate headers.
/// </summary>
public static class IngestAttribution
{
    /// <summary>The interval one test occupied, from its <c>start</c> record to its <c>end</c> record.</summary>
    /// <param name="TestId">The scenario id.</param>
    /// <param name="Start">When the test began.</param>
    /// <param name="End">When the test ended — the last timestamp seen for it when no <c>end</c> record arrived.</param>
    public sealed record TestWindow(string TestId, DateTimeOffset Start, DateTimeOffset End);

    /// <summary>
    /// Derives one window per test from the tests records. A test with no <c>start</c> is skipped
    /// (there is nothing to bound it); a test whose run was killed before its <c>end</c> record is
    /// bounded by the last timestamp seen for it, so a crash cannot swallow the rest of the timeline.
    /// </summary>
    public static List<TestWindow> BuildWindows(IEnumerable<TestRunRecord>? testRecords)
    {
        var starts = new Dictionary<string, DateTimeOffset>(StringComparer.Ordinal);
        var ends = new Dictionary<string, DateTimeOffset>(StringComparer.Ordinal);
        var last = new Dictionary<string, DateTimeOffset>(StringComparer.Ordinal);
        var order = new List<string>();

        foreach (var record in testRecords ?? [])
        {
            if (string.IsNullOrWhiteSpace(record.TestId) || record.Timestamp is not { } timestamp)
                continue;

            if (!last.ContainsKey(record.TestId))
                order.Add(record.TestId);
            if (!last.TryGetValue(record.TestId, out var seen) || timestamp > seen)
                last[record.TestId] = timestamp;

            if (record.Is(TestRunRecord.Events.Start))
            {
                if (!starts.TryGetValue(record.TestId, out var existing) || timestamp < existing)
                    starts[record.TestId] = timestamp;
            }
            else if (record.Is(TestRunRecord.Events.End))
            {
                if (!ends.TryGetValue(record.TestId, out var existing) || timestamp > existing)
                    ends[record.TestId] = timestamp;
            }
        }

        var windows = new List<TestWindow>();
        foreach (var testId in order)
        {
            if (!starts.TryGetValue(testId, out var start))
                continue;
            var end = ends.TryGetValue(testId, out var e) ? e : last.GetValueOrDefault(testId, start);
            if (end < start)
                end = start;
            windows.Add(new TestWindow(testId, start, end));
        }

        return windows;
    }

    /// <summary>
    /// Assigns a test id to every record that has none — its <c>testId</c> is empty or equals
    /// <paramref name="fallbackTestId"/> — by asking which test was running at its
    /// <see cref="InteractionRecord.Timestamp"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The rule is deliberately boring so a reader can predict it: a record belongs to the test whose
    /// <c>[start, end]</c> interval contains its timestamp; when several do (a suite that nests or
    /// overlaps tests), the one that <em>started latest</em> wins — the innermost test in flight. A
    /// record that falls in no window is left exactly as it was, so
    /// <see cref="IngestRequest.FoldUnknownTestsInto"/> still collects it.
    /// </para>
    /// <para>
    /// A response is never attributed on its own: it follows the request it answers (matched by
    /// <c>requestResponseId</c>), because a call that starts inside a test can easily reply after the
    /// test's <c>end</c> record was written. It does wherever the two sit in the files, and a response
    /// whose request was left unattributed stays so. Only a response whose request is not in the records
    /// at all is judged on its own timestamp.
    /// </para>
    /// </remarks>
    /// <returns>The records with attribution applied, in the same order, and how many were attributed.</returns>
    public static (List<InteractionRecord> Records, int Attributed) AttributeByWindow(
        IReadOnlyList<InteractionRecord> records,
        IReadOnlyList<TestWindow> windows,
        string? fallbackTestId = null)
    {
        var (result, attributed, _) = AttributeByWindow(records, windows, WindowAttributionMode.InnermostWins, fallbackTestId);
        return (result, attributed);
    }

    /// <summary>
    /// As <see cref="AttributeByWindow(IReadOnlyList{InteractionRecord}, IReadOnlyList{TestWindow}, string?)"/>,
    /// with the overlap rule chosen by <paramref name="mode"/>. <c>Ambiguous</c> counts the records
    /// (in <see cref="WindowAttributionMode.ExclusiveOnly"/> only) that were left unattributed
    /// because two or more windows contained their timestamp.
    /// </summary>
    public static (List<InteractionRecord> Records, int Attributed, int Ambiguous) AttributeByWindow(
        IReadOnlyList<InteractionRecord> records,
        IReadOnlyList<TestWindow> windows,
        WindowAttributionMode mode,
        string? fallbackTestId = null)
    {
        ArgumentNullException.ThrowIfNull(records);
        ArgumentNullException.ThrowIfNull(windows);

        if (windows.Count == 0)
            return (records.ToList(), 0, 0);

        // Requests decide; their responses inherit, and are never judged on their own timestamp while their request is
        // in the capture. Every record that is not a response is judged first, so a response finds its request's answer
        // wherever it sits in the files (read first, it was judged alone and could go to the next test), and one whose
        // request no window placed (or two did, under ExclusiveOnly) stays unattributed with it (until 4.14.9 it went to
        // whichever test its own timestamp fell in). Only a response whose request is not in the capture is judged alone.
        var byRequestResponseId = new Dictionary<string, string?>(StringComparer.Ordinal);
        var decided = new InteractionRecord[records.Count];
        var attributed = 0;
        var ambiguous = 0;

        foreach (var index in RequestsFirst(records))
        {
            var record = records[index];
            if (!NeedsAttribution(record, fallbackTestId))
            {
                if (record.RequestResponseId is { Length: > 0 } known && !IsResponse(record))
                    byRequestResponseId[known] = record.TestId;
                decided[index] = record;
                continue;
            }

            string? testId;
            if (IsResponse(record) && record.RequestResponseId is { Length: > 0 } id && byRequestResponseId.TryGetValue(id, out var requestTest))
            {
                testId = requestTest;
            }
            else if (mode == WindowAttributionMode.ExclusiveOnly)
            {
                testId = FindExclusive(windows, record.Timestamp, out var overlapped);
                if (overlapped)
                    ambiguous++;
            }
            else
            {
                testId = FindInnermost(windows, record.Timestamp);
            }

            if (testId is null)
            {
                if (record.RequestResponseId is { Length: > 0 } unplaced && !IsResponse(record))
                    byRequestResponseId.TryAdd(unplaced, null);
                decided[index] = record;
                continue;
            }

            if (record.RequestResponseId is { Length: > 0 } pairId && !IsResponse(record))
                byRequestResponseId[pairId] = testId;

            attributed++;
            decided[index] = record with { TestId = testId };
        }

        return (decided.ToList(), attributed, ambiguous);
    }

    /// <summary>
    /// The indexes of <paramref name="records"/>, every record that is not a response first and then the responses,
    /// each in file order: a pass whose responses inherit their request's answer then finds the request decided
    /// wherever it sits in the files.
    /// </summary>
    private static IEnumerable<int> RequestsFirst(IReadOnlyList<InteractionRecord> records)
    {
        for (var i = 0; i < records.Count; i++)
        {
            if (!IsResponse(records[i]))
                yield return i;
        }

        for (var i = 0; i < records.Count; i++)
        {
            if (IsResponse(records[i]))
                yield return i;
        }
    }

    /// <summary>
    /// One test's window joined with the data it declared it would touch (the <c>claims</c> of its
    /// <c>start</c> and <c>claims</c> records): customer ids, cache-key fragments, anything a captured
    /// record's URI or body would literally contain.
    /// </summary>
    public sealed record ClaimWindow(string TestId, DateTimeOffset Start, DateTimeOffset End, IReadOnlyList<string> Claims);

    /// <summary>
    /// The claim windows of every test that declared claims: its <see cref="BuildWindows">window</see>
    /// plus the union of the <see cref="TestRunRecord.Claims"/> on its <c>start</c> and <c>claims</c>
    /// records. Tests without claims get no claim window — the plain window pass is their only chance.
    /// </summary>
    public static List<ClaimWindow> BuildClaimWindows(IEnumerable<TestRunRecord>? testRecords)
    {
        var records = (testRecords ?? []).ToList();
        var claims = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var record in records)
        {
            if (string.IsNullOrWhiteSpace(record.TestId) || record.Claims is not { Length: > 0 } declared)
                continue;
            if (!claims.TryGetValue(record.TestId, out var list))
                claims[record.TestId] = list = [];
            foreach (var claim in declared)
            {
                if (!string.IsNullOrWhiteSpace(claim) && !list.Contains(claim, StringComparer.Ordinal))
                    list.Add(claim);
            }
        }

        return
        [
            .. BuildWindows(records)
                .Where(w => claims.ContainsKey(w.TestId))
                .Select(w => new ClaimWindow(w.TestId, w.Start, w.End, claims[w.TestId])),
        ];
    }

    /// <summary>
    /// Attributes records by <em>content</em>: a record goes to the test whose window contains its
    /// timestamp <em>and</em> whose claims literally appear in the record's URI or body — when exactly
    /// one such test exists. Two or more claimants is ambiguous (counted, left alone); none leaves the
    /// record for the window pass. Responses inherit their request's attribution wherever the two sit in the
    /// files, as in <see cref="AttributeByWindow(IReadOnlyList{InteractionRecord}, IReadOnlyList{TestWindow}, string?)"/>.
    /// A response whose request matched no claim is judged on its own content, since a claim names its owner
    /// where a timestamp does not.
    /// </summary>
    /// <remarks>
    /// This is what makes parallel workers exact for capturers that see no test identity on the wire
    /// (a Redis tee): when concurrent tests touch <em>disjoint</em> data — each worker its own seeded
    /// customer — a cache key names its owner, and the owner's window plus the key is a unique match.
    /// A test that roams over shared data should claim everything it touches, which turns its shared
    /// records ambiguous (honest) instead of exclusively someone else's (wrong). The cost is the other
    /// tests': for as long as such a test runs, every record of every test sharing data with it is
    /// contested, so it belongs in a serial pass rather than beside the workers.
    /// </remarks>
    public static (List<InteractionRecord> Records, int Attributed, int Ambiguous) AttributeByClaims(
        IReadOnlyList<InteractionRecord> records,
        IReadOnlyList<ClaimWindow> claimWindows,
        string? fallbackTestId = null)
    {
        var (result, attributed, ambiguous, _) = AttributeByClaimsNamingContests(records, claimWindows, fallbackTestId);
        return (result, attributed, ambiguous);
    }

    /// <summary>
    /// <see cref="AttributeByClaims"/>, also saying who contested what: for every record two or more
    /// in-flight tests claimed, the claimants (sorted) and the first claim of theirs the record held,
    /// counted, most contested first. Finding a contest by hand means correlating test windows with
    /// cache keys; one test that claims every seeded customer contests every record of every other
    /// test for as long as it runs, and this names it.
    /// </summary>
    internal static (List<InteractionRecord> Records, int Attributed, int Ambiguous, IReadOnlyList<(string Contest, int Records)> Contests) AttributeByClaimsNamingContests(
        IReadOnlyList<InteractionRecord> records,
        IReadOnlyList<ClaimWindow> claimWindows,
        string? fallbackTestId = null)
    {
        ArgumentNullException.ThrowIfNull(records);
        ArgumentNullException.ThrowIfNull(claimWindows);

        if (claimWindows.Count == 0)
            return (records.ToList(), 0, 0, []);

        var contests = new Dictionary<string, int>(StringComparer.Ordinal);
        // Requests first, as in the window pass, so a response read before its request still inherits.
        var decided = new InteractionRecord[records.Count];
        var byRequestResponseId = new Dictionary<string, string>(StringComparer.Ordinal);
        var attributed = 0;
        var ambiguous = 0;

        foreach (var index in RequestsFirst(records))
        {
            var record = records[index];
            if (!NeedsAttribution(record, fallbackTestId))
            {
                if (record.RequestResponseId is { Length: > 0 } known && !IsResponse(record))
                    byRequestResponseId[known] = record.TestId;
                decided[index] = record;
                continue;
            }

            string? testId = null;
            if (IsResponse(record) && record.RequestResponseId is { Length: > 0 } id)
                byRequestResponseId.TryGetValue(id, out testId);

            if (testId is null && record.Timestamp is { } when)
            {
                string? match = null;
                string? matchedClaim = null;
                var claimants = 0;
                List<string>? contestants = null;
                foreach (var window in claimWindows)
                {
                    if (when < window.Start || when > window.End || MatchingClaim(window.Claims, record) is not { } claim)
                        continue;
                    if (match != window.TestId)
                    {
                        claimants++;
                        if (claimants > 1)
                            (contestants ??= [match!]).Add(window.TestId);
                        match = window.TestId;
                        matchedClaim ??= claim;
                    }
                }

                if (claimants == 1)
                {
                    testId = match;
                }
                else if (claimants > 1)
                {
                    ambiguous++;
                    var contest = string.Join(" × ", contestants!.Distinct(StringComparer.Ordinal).OrderBy(t => t, StringComparer.Ordinal)) + $" on \"{matchedClaim}\"";
                    contests[contest] = contests.GetValueOrDefault(contest) + 1;
                }
            }

            if (testId is null)
            {
                decided[index] = record;
                continue;
            }

            if (record.RequestResponseId is { Length: > 0 } pairId && !IsResponse(record))
                byRequestResponseId[pairId] = testId;

            attributed++;
            decided[index] = record with { TestId = testId };
        }

        var named = contests
            .OrderByDescending(c => c.Value)
            .ThenBy(c => c.Key, StringComparer.Ordinal)
            .Select(c => (c.Key, c.Value))
            .ToList();
        return (decided.ToList(), attributed, ambiguous, named);
    }

    /// <summary>The first claim that literally appears in the record's URI or captured body, or null. Case-sensitive: claims are ids and key fragments, not prose.</summary>
    private static string? MatchingClaim(IReadOnlyList<string> claims, InteractionRecord record)
    {
        foreach (var claim in claims)
        {
            if (record.Uri.Contains(claim, StringComparison.Ordinal)
                || (record.Content?.Contains(claim, StringComparison.Ordinal) ?? false))
                return claim;
        }

        return null;
    }

    /// <summary>Whether a record still has to be attributed: no test id at all, or the capturer's fallback marker.</summary>
    public static bool NeedsAttribution(InteractionRecord record, string? fallbackTestId) =>
        string.IsNullOrWhiteSpace(record.TestId)
        || (!string.IsNullOrEmpty(fallbackTestId) && string.Equals(record.TestId, fallbackTestId, StringComparison.Ordinal));

    private static bool IsResponse(InteractionRecord record) =>
        string.Equals(record.Type, "Response", StringComparison.OrdinalIgnoreCase);

    /// <summary>The test in flight at <paramref name="timestamp"/> — the latest-started window containing it.</summary>
    private static string? FindInnermost(IReadOnlyList<TestWindow> windows, DateTimeOffset? timestamp)
    {
        if (timestamp is not { } when)
            return null;

        TestWindow? best = null;
        foreach (var window in windows)
        {
            if (when < window.Start || when > window.End)
                continue;
            if (best is null || window.Start > best.Start)
                best = window;
        }

        return best?.TestId;
    }

    /// <summary>
    /// The test whose window is the <em>only</em> one containing <paramref name="timestamp"/> —
    /// null when none does, and null with <paramref name="overlapped"/> set when two or more do
    /// (<see cref="WindowAttributionMode.ExclusiveOnly"/>).
    /// </summary>
    private static string? FindExclusive(IReadOnlyList<TestWindow> windows, DateTimeOffset? timestamp, out bool overlapped)
    {
        overlapped = false;
        if (timestamp is not { } when)
            return null;

        TestWindow? only = null;
        foreach (var window in windows)
        {
            if (when < window.Start || when > window.End)
                continue;
            if (only is not null)
            {
                overlapped = true;
                return null;
            }

            only = window;
        }

        return only?.TestId;
    }

    /// <summary>
    /// The phase a top-level step puts the run in, derived from its keyword or
    /// <see cref="TestRunRecord.KeywordType"/>: <c>Given</c>/<c>Context</c> is setup, <c>When</c>/<c>Then</c>
    /// (<c>Action</c>/<c>Outcome</c>) is the action, and <c>And</c>/<c>But</c>/<c>Conjunction</c> inherit
    /// whatever came before.
    /// </summary>
    /// <param name="keyword">The literal keyword the producer wrote (<c>Given</c>, <c>And</c>, …).</param>
    /// <param name="keywordType">The Cucumber keyword type, when the producer supplied one; it wins over the literal keyword.</param>
    /// <param name="previous">The phase the preceding top-level step established.</param>
    public static TestPhase PhaseForStep(string? keyword, string? keywordType, TestPhase previous)
    {
        var word = (keywordType ?? keyword ?? string.Empty).Trim().ToLowerInvariant();
        return word switch
        {
            "given" or "context" => TestPhase.Setup,
            "when" or "then" or "action" or "outcome" or "butwhen" => TestPhase.Action,
            "and" or "but" or "conjunction" or "*" => previous,
            _ => previous,
        };
    }

    /// <summary>The interval one top-level step occupied, and the phase it puts the run in.</summary>
    /// <param name="TestId">The scenario the step belongs to.</param>
    /// <param name="Start">The step's timestamp.</param>
    /// <param name="End">The step's timestamp plus its duration, the timestamp itself for a duration of 0, and with no duration, or one
    /// that measures nothing, the start of its test's next top-level step, or <see cref="DateTimeOffset.MaxValue"/> where none follows.</param>
    /// <param name="Phase">The phase interactions inside the window get.</param>
    public sealed record StepWindow(string TestId, DateTimeOffset Start, DateTimeOffset End, TestPhase Phase);

    /// <summary>
    /// Derives one window per top-level, non-background <c>step</c> record that carries a timestamp,
    /// resolving <c>And</c>/<c>But</c> against the preceding step of the same test. A step with no <c>durationMs</c>, or one that measures
    /// nothing (negative, or longer than any time span), runs to the start of the test's next top-level step (any one, Background or
    /// not, saying a phase or not), as the step a call reads does; the last one then runs on without end. Leave out the tests whose capture draws its own step bars, as
    /// <c>kronikol ingest</c> does for steps with no <c>durationMs</c>: their tests file's times can be placeholders.
    /// </summary>
    public static List<StepWindow> BuildStepWindows(IEnumerable<TestRunRecord>? testRecords) => BuildStepWindows(testRecords, _ => false);

    /// <summary>
    /// As the public one, but a step with no <c>durationMs</c> of a test whose capture draws the bars (<paramref name="barsInCapture"/>)
    /// is its one instant: that tests file's times can be placeholders, and its last step would give its phase to every call (F41).
    /// </summary>
    internal static List<StepWindow> BuildStepWindows(IEnumerable<TestRunRecord>? testRecords, Func<string, bool> barsInCapture)
    {
        var windows = new List<StepWindow>();
        var previousPhase = new Dictionary<string, TestPhase>(StringComparer.Ordinal);
        var steps = (testRecords ?? []).Where(r => r.Is(TestRunRecord.Events.Step)).ToList();
        var nextTopLevel = NextTopLevelStarts(steps);

        foreach (var record in steps.OrderBy(r => r.Timestamp ?? DateTimeOffset.MinValue))
        {
            // A negative level is the top level (#240, Q3), but where the capture draws the bars, which keeps the reading it had.
            var nested = record.Level is { } level && (barsInCapture(record.TestId) ? level != 0 : level > 0);
            if (nested || record.Background == true || record.Timestamp is not { } start
                || string.IsNullOrWhiteSpace(record.TestId))
                continue;

            var phase = PhaseForStep(record.Keyword, record.KeywordType, previousPhase.GetValueOrDefault(record.TestId, TestPhase.Unknown));
            previousPhase[record.TestId] = phase;
            if (phase == TestPhase.Unknown)
                continue;

            var end = IngestTime.Duration(record.DurationMs) is not null ? IngestTime.EndOf(start, record.DurationMs!.Value)
                : barsInCapture(record.TestId) ? start
                : nextTopLevel.GetValueOrDefault(record, DateTimeOffset.MaxValue);
            windows.Add(new StepWindow(record.TestId, start, end, phase));
        }

        return windows;
    }

    /// <summary>
    /// For each timed top-level step (a level of 0 or below, Background included), the start of the next one of its test in
    /// start order (the timestamp, then the place in the file), as IngestStepTree ends the window of a step with no duration
    /// (#240, plans/INGEST_STEP_TREE_PLAN.md Q8).
    /// </summary>
    private static Dictionary<TestRunRecord, DateTimeOffset> NextTopLevelStarts(List<TestRunRecord> steps)
    {
        var next = new Dictionary<TestRunRecord, DateTimeOffset>(ReferenceEqualityComparer.Instance);
        var topLevel = steps
            .Select((record, index) => (Record: record, Index: index))
            .Where(x => (x.Record.Level ?? 0) <= 0 && x.Record.Timestamp is not null && !string.IsNullOrWhiteSpace(x.Record.TestId))
            .OrderBy(x => x.Record.Timestamp!.Value)
            .ThenBy(x => x.Index);
        foreach (var test in topLevel.GroupBy(x => x.Record.TestId, StringComparer.Ordinal))
        {
            var inOrder = test.ToList();
            for (var i = 0; i + 1 < inOrder.Count; i++)
                next[inOrder[i].Record] = inOrder[i + 1].Record.Timestamp!.Value;
        }

        return next;
    }

    /// <summary>
    /// Tags interactions with the phase of the step their call started in, as an in-process run's calls carry the
    /// ambient <c>TestPhaseContext</c>. A request and its response (the records sharing a non-empty
    /// <c>requestResponseId</c>) take one phase: the one a capturer wrote on either half, the request's when both carry
    /// one, else that of the step of the record's test whose window holds the pair's earliest timestamp, which is how the
    /// run window and the attempt filter judge a pair. So a response answered after its step ended takes its request's
    /// phase. A record with no pair id is judged on its own timestamp. Only records whose phase is unset or names no
    /// <see cref="TestPhase"/> member but <see cref="TestPhase.Unknown"/> (as the replay reads it) are touched, so a
    /// capturer's phase on a half is kept. A phase draws nothing on its own: the Setup partition needs the Setup/Action
    /// boundary, which the pipeline adds when <c>SeparateSetup</c> is on.
    /// </summary>
    /// <returns>The records with phases applied, in the same order, and how many records were given a phase.</returns>
    public static (List<InteractionRecord> Records, int Tagged) ApplyPhaseFromSteps(
        IReadOnlyList<InteractionRecord> records,
        IReadOnlyList<StepWindow> stepWindows)
    {
        ArgumentNullException.ThrowIfNull(records);
        ArgumentNullException.ThrowIfNull(stepWindows);

        if (stepWindows.Count == 0)
            return (records.ToList(), 0);

        // First pass: each pair's start and the phase a capturer wrote on it, so a response read before its request, or
        // answered after its step ended, is phased as its call was.
        var pairs = new Dictionary<string, PairPhase>(StringComparer.Ordinal);
        foreach (var record in records)
        {
            if (record.IsMarker || record.RequestResponseId is not { Length: > 0 } id)
                continue;
            if (!pairs.TryGetValue(id, out var pair))
                pairs[id] = pair = new PairPhase();
            if (record.Timestamp is { } at && (pair.Start is null || at < pair.Start))
                pair.Start = at;
            if (record.ResolvedPhase is not TestPhase.Unknown and var written && (pair.Written is null || (!pair.WrittenOnRequest && !IsResponse(record))))
            {
                pair.Written = written;
                pair.WrittenOnRequest = !IsResponse(record);
            }
        }

        var byTest = stepWindows.ToLookup(w => w.TestId, StringComparer.Ordinal);
        var result = new List<InteractionRecord>(records.Count);
        var tagged = 0;

        foreach (var record in records)
        {
            if (record.IsMarker || record.ResolvedPhase != TestPhase.Unknown)
            {
                result.Add(record);
                continue;
            }

            var phase = record.RequestResponseId is { Length: > 0 } id && pairs.TryGetValue(id, out var pair)
                ? pair.Written ?? FindPhase(byTest[record.TestId], pair.Start)
                : FindPhase(byTest[record.TestId], record.Timestamp);
            if (phase is null)
            {
                result.Add(record);
                continue;
            }

            tagged++;
            result.Add(record with { Phase = phase.Value.ToString() });
        }

        return (result, tagged);
    }

    /// <summary>One pair's start (its earliest timestamp) and the phase a capturer wrote on it, for <see cref="ApplyPhaseFromSteps"/>.</summary>
    private sealed class PairPhase
    {
        public DateTimeOffset? Start { get; set; }
        public TestPhase? Written { get; set; }
        public bool WrittenOnRequest { get; set; }
    }

    private static TestPhase? FindPhase(IEnumerable<StepWindow> windows, DateTimeOffset? timestamp)
    {
        if (timestamp is not { } when)
            return null;

        StepWindow? best = null;
        foreach (var window in windows)
        {
            // As fine as the call was written, as the step it reads is decided (#240, F35).
            if (when.UtcTicks < IngestTime.AsFineAs(when.UtcTicks, window.Start.UtcTicks) || when > window.End)
                continue;
            if (best is null || window.Start > best.Start)
                best = window;
        }

        return best?.Phase;
    }
}
