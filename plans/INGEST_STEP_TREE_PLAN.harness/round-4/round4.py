"""Round 4's corrections, on R1 as built with trim.py applied. Usage: python -I round4.py <folder src/Kronikol/Ingestion> [a] to [h]   (default abcdefgh)

a (F34): a nested step with no durationMs has no known end, so a call or assertion after it started reads the step above it.
b (F33): a step of durationMs 0 holds a call of its instant only if the call was answered in that instant too, or not at all.
c (F35): a call written in whole milliseconds is compared with the steps' edges in whole milliseconds, and drawn below its own step's bar.
d (F36, F38): a level above 25 reads as 25, and the siblings that ran at once are found in one pass over the steps that hold the time.
e (F41): where the capture draws the bars the tests file's times can be placeholders, so there a step with no durationMs keeps giving no phase.
f (F42 to F44): a step's parent is chosen by windows as written, their end included, and what begins in a step's last millisecond and runs on is the next's.
g (F43): an assertion in the millisecond a step ended in stays with that step, or with the step around it, and its note stays above the next bar.
h (F35, F45): phases compare a whole-millisecond call in whole milliseconds too, and a duration past the calendar's end is no end."""
import pathlib, sys
folder = pathlib.Path(sys.argv[1]); parts = sys.argv[2] if len(sys.argv) > 2 else "abcdefgh"
def edit(name, *pairs):
    p = folder / name; s = p.read_text(encoding="utf-8"); nl = "\r\n" if "\r\n" in s else "\n"; s = s.replace("\r\n", "\n")
    for old, new in pairs:
        assert s.count(old) == 1, (name, s.count(old), old[:70]); s = s.replace(old, new)
    p.write_text(s.replace("\n", nl), encoding="utf-8", newline="")
cut = "whole && x != NoEnd ? x - x % TimeSpan.TicksPerMillisecond : x" if "c" in parts else "x"
late = "!(answered >= t + TimeSpan.TicksPerMillisecond)" if "b" in parts else "true"
edit("IngestStepTree.cs",
("""    private static (Row? Row, bool Decided) Choose(Tree tree, long t)
    {
        List<Row>? held = null;
        foreach (var step in tree.StepsDepthFirst)
            if (step.Start is { } start && Holds((start, step.End, step.Record.DurationMs == 0), t))
                (held ??= []).Add(step);
""", """    private static (Row? Row, bool Decided) Choose(Tree tree, long t, long? answered = null)
    {
        // As fine as the call was written: a capture in whole milliseconds says no more than the millisecond.
        var whole = t %% TimeSpan.TicksPerMillisecond == 0;
        long Cut(long x) => %s;
        List<Row>? held = null;
        foreach (var step in tree.StepsDepthFirst)
        {
            if (step.Start is not { } start)
                continue;
            // A step over within an instant holds only what was answered in it: a step awaits its calls.
            var (from, to) = (Cut(start), Cut(step.End));
            if (step.Record.DurationMs == 0 || (from == to && start != step.End) ? from == t && %s : from <= t && t < to)
                (held ??= []).Add(step);
        }

""" % (cut, late)),
("    public static int StampAt(Tree tree, long t)\n    {\n        var (row, decided) = Choose(tree, t);", "    public static int StampAt(Tree tree, long t, long? answered = null)\n    {\n        var (row, decided) = Choose(tree, t, answered);"),
("                var stamp = StampAt(tree, times.Min());\n", "                var stamp = StampAt(tree, times.Min(), times.Count > 1 ? times.Max() : null);\n" + ("""                // Written before its own step's bar only because it was written in whole milliseconds: drawn below it.
                var bar = StartOfTopLevel(tree, stamp) is { } began && began > times.Min() ? new DateTimeOffset(began, TimeSpan.Zero) : (DateTimeOffset?)null;
""" if "c" in parts else "")))
if "a" in parts:
    edit("IngestStepTree.cs", ("""        return best is null ? (null, false) : (best, true);""", """        // A nested step with no durationMs may have ended before this, so nothing says it was the one: the step above it.
        while (best is { Parent: { } above, Record.DurationMs: null })
            best = above;
        return best is null ? (null, false) : (best, true);"""))
if "c" in parts:
    edit("IngestStepTree.cs", ("            if (root.IsAssertion || root.Time is not { } at || at > t)", "            if (root.IsAssertion || root.Time is not { } at || (t % TimeSpan.TicksPerMillisecond == 0 ? at - at % TimeSpan.TicksPerMillisecond : at) > t)"),
    ("records[i] = records[i] with { IngestStep = stamp };", "records[i] = records[i] with { IngestStep = stamp, BelowBar = records[i].Timestamp < bar ? bar : null };"),
    ("    private static bool RanAtOnce(Row a, Row b)", """    private static long? StartOfTopLevel(Tree tree, int stamp)
    {
        var row = stamp == 0 ? null : tree.StepsDepthFirst.FirstOrDefault(step => step.Id == stamp);
        while (row?.Parent is { } above)
            row = above;
        return row?.Start;
    }

    private static bool RanAtOnce(Row a, Row b)"""))
    edit("InteractionRecord.cs", ("    [JsonIgnore] internal int? IngestStep { get; init; }\n", """    [JsonIgnore] internal int? IngestStep { get; init; }

    /// <summary>The time of the call's own step's bar, where the capture's whole milliseconds put the call before it; the replay's order alone.</summary>
    [JsonIgnore] internal DateTimeOffset? BelowBar { get; init; }
"""))
    edit("IngestPipeline.cs", ("            .OrderBy(x => x.record.Timestamp ?? DateTimeOffset.MinValue)\n            .ThenBy(x => x.record.IsMarker && x.record.IngestStep is not null ? 0 : 1)\n", "            .OrderBy(x => x.record.BelowBar ?? x.record.Timestamp ?? DateTimeOffset.MinValue)\n            .ThenBy(x => x.record.IsMarker && x.record.IngestStep is not null ? 0 : 1)\n"))
if "d" in parts:
    edit("IngestStepTree.cs", ("Level = isAssertion ? 0 : Math.Max(record.Level ?? 0, 0),", "Level = isAssertion ? 0 : Math.Clamp(record.Level ?? 0, 0, DeepestLevel),"),
    ("    private const long NoEnd = long.MaxValue;\n", """    private const long NoEnd = long.MaxValue;

    /// <summary>A deeper level reads as this one. The report is written and drawn by recursion, and a producer that counts a level up
    /// and never down would otherwise take the whole report with it; at 25 the data file also stays within a JSON reader's usual 64.</summary>
    internal const int DeepestLevel = 25;
"""),
    ("""        (Row A, Row B)? first = null;
        for (var i = 0; i < held.Count; i++)
            for (var j = i + 1; j < held.Count; j++)
                if (ReferenceEquals(held[i].Parent, held[j].Parent) && RanAtOnce(held[i], held[j])
                    && (first is null || held[i].Depth < first.Value.A.Depth))
                    first = (held[i], held[j]);
        if (first is { } pair)
        {
            var shared = pair.A.Parent;
""", """        // One pass: the steps come depth first, so siblings come in start order, and one that began before an earlier sibling ended
        // ran with it. Of such siblings the shallowest decide.
        Row? together = null;
        var ends = new Dictionary<object, long>(ReferenceEqualityComparer.Instance);
        foreach (var step in held)
        {
            object family = step.Parent ?? (object)tree;
            var before = ends.GetValueOrDefault(family, long.MinValue);
            if (before > step.Start && step.End > step.Start && (together is null || step.Depth < together.Depth))
                together = step;
            ends[family] = Math.Max(before, step.End);
        }

        if (together is not null)
        {
            var shared = together.Parent;
"""),
    ("        foreach (var x in steps.Where(s => s.Start is not null))\n        {\n            if (x.Parent is { Unreadable: true })", "        // Only a pair above the step can hide it, so they are read shallowest first and no further than the step.\n        var pairs = tree.RanAtOnce.OrderBy(pair => pair.A.Depth).ToList();\n        foreach (var x in steps.Where(s => s.Start is not null))\n        {\n            if (x.Parent is { Unreadable: true })"),
    ("            foreach (var (a, b) in tree.RanAtOnce)\n            {\n                if (a.Depth >= x.Depth)\n                    continue;", "            foreach (var (a, b) in pairs)\n            {\n                if (a.Depth >= x.Depth)\n                    break;"))
if "e" in parts:
    edit("IngestAttribution.cs", ("""    public static List<StepWindow> BuildStepWindows(IEnumerable<TestRunRecord>? testRecords)
    {
""", """    public static List<StepWindow> BuildStepWindows(IEnumerable<TestRunRecord>? testRecords) => BuildStepWindows(testRecords, _ => false);

    /// <summary>As the public one, but a step with no duration of a test whose capture draws the bars (<paramref name="barsInCapture"/>)
    /// keeps its one instant: that tests file's times can be placeholders, and its last step would give its phase to every call.</summary>
    internal static List<StepWindow> BuildStepWindows(IEnumerable<TestRunRecord>? testRecords, Func<string, bool> barsInCapture)
    {
"""), ("                0 => start,\n                _ => nextTopLevel", "                0 => start,\n                _ when barsInCapture(record.TestId) => start,\n                _ => nextTopLevel"))
    edit("IngestPipeline.cs", ("IngestAttribution.BuildStepWindows(currentAttempts);", "IngestAttribution.BuildStepWindows(currentAttempts, BarsInCapture(records).Contains);"))
if "f" in parts:
    edit("IngestStepTree.cs",
    ("windows[step] = (start, Trim(step.Record.Timestamp!.Value.AddMilliseconds(duration.Value).UtcTicks, timed.Skip(i + 1).Where(n => n.Level <= step.Level)), false);",
     "windows[step] = (start, step.Record.Timestamp!.Value.AddMilliseconds(duration.Value).UtcTicks, false);"),
    ("            if (candidate.Level != row.Level - 1 || !own.TryGetValue(candidate, out var window) || !Holds(window, t))\n                continue;", """            // Its end included, and as written: the last thing a step runs can begin in the millisecond the step ends in, and a step can be
            // written shorter than the trim. In a file that writes steps as they end, what begins there and runs on is the next step's.
            if (candidate.Level != row.Level - 1 || !own.TryGetValue(candidate, out var window) || t < window.Start || t > window.End
                || (endsFirst && window.End != NoEnd && t >= window.End - TimeSpan.TicksPerMillisecond && own[row].End > window.End + TimeSpan.TicksPerMillisecond))
                continue;"""),
    ("    /// <summary>(g): a window holds its start and not its end, but a step of durationMs 0 holds its one instant.</summary>\n    private static bool Holds((long Start, long End, bool Instant) window, long t) =>\n        window.Start <= t && (t < window.End || (window.Instant && t == window.Start));\n\n", """    /// <summary>Whether the file writes steps as they end: it has a step deeper than one below the step before it, which no file that writes a step
    /// after its parent has.</summary>
    private static bool EndsFirst(List<Row> steps)
    {
        var before = -1;
        foreach (var step in steps.OrderBy(step => step.FileIndex))
        {
            if (step.Level > before + 1)
                return true;
            before = step.Level;
        }

        return false;
    }

"""),
    ("    private static Row? ParentByWindow(Row row, long t, List<Row> placed, Dictionary<Row, (long Start, long End, bool Instant)> own)", "    private static Row? ParentByWindow(Row row, long t, List<Row> placed, Dictionary<Row, (long Start, long End, bool Instant)> own, bool endsFirst)"),
    ("ParentByWindow(row, t, placed, own) is { } byWindow)", "ParentByWindow(row, t, placed, own, endsFirst) is { } byWindow)"),
    ("ParentByWindow(row, t, placed, own) is { Background: true })", "ParentByWindow(row, t, placed, own, endsFirst) is { Background: true })"),
    ("        var own = OwnWindows(inOrder);\n", "        var own = OwnWindows(inOrder);\n        var endsFirst = EndsFirst(inOrder);\n"),
    ("        var own = OwnWindows(stepsInStartOrder);\n", "        var own = OwnWindows(stepsInStartOrder);\n        var endsFirst = EndsFirst(stepsInStartOrder);\n"))
if "g" in parts:
    edit("IngestStepTree.cs", ("            if (byWindow && row.Time is { } t && Choose(tree, t) is { Row: { } found })\n                host = found;", """            if (byWindow && row.Time is { } t)
            {
                if (EndedAt(tree, t) is { } ended)
                    host = ended.Parent ?? ended;
                else if (Choose(tree, t) is { Row: { } found })
                    host = found;
            }
"""), ("    private static void PlaceAssertions(Tree tree, List<Row> order, bool byWindow)", """    /// <summary>
    /// The outermost step that ended in the instant <paramref name="t"/>, unless a sibling of it ran on. An assertion there is most often the
    /// last thing a step did, and the next step can have begun in the same millisecond, so it goes where both would put it: under the step
    /// around them, or at the top level under the step that ended, as it always has.
    /// </summary>
    private static Row? EndedAt(Tree tree, long t)
    {
        var ended = tree.StepsDepthFirst.Where(step => step.End == t && (step.Start < t || step.Record.DurationMs == 0)).MinBy(step => step.Depth);
        return ended is null || tree.StepsDepthFirst.Any(step => ReferenceEquals(step.Parent, ended.Parent) && step.Start < t && step.End > t) ? null : ended;
    }

    /// <summary>Whether an assertion belongs to a top-level step that began before the one that began in its instant, so its note goes above that bar.</summary>
    public static bool NoteGoesAboveTheBar(Tree tree, TestRunRecord assertion)
    {
        if (!tree.RowOf.TryGetValue(assertion, out var row) || row.Parent is null || row.Time is not { } t)
            return false;
        while (row.Parent is { } above)
            row = above;
        return row.Time < t && tree.BackgroundRoots.Concat(tree.OwnRoots).Any(root => !root.IsAssertion && root.Start == t);
    }

    private static void PlaceAssertions(Tree tree, List<Row> order, bool byWindow)"""))
    edit("InteractionRecord.cs", ("    [JsonIgnore] internal int? IngestStep { get; init; }\n", """    [JsonIgnore] internal int? IngestStep { get; init; }

    /// <summary>An assertion note of the step before the one whose bar stands at its instant: drawn above that bar. The replay's order alone.</summary>
    [JsonIgnore] internal bool AboveBar { get; init; }
"""))
    edit("IngestPipeline.cs", ("            .ThenBy(x => x.record.IsMarker && x.record.IngestStep is not null ? 0 : 1)\n", "            .ThenBy(x => x.record.AboveBar ? 0 : x.record.IsMarker && x.record.IngestStep is not null ? 1 : 2)\n"),
    ("                    record.Timestamp!.Value, record.Error)\n", "                    record.Timestamp!.Value, record.Error) with\n                {\n                    AboveBar = trees.TryGetValue(record.TestId, out var its) && its.Stamps && IngestStepTree.NoteGoesAboveTheBar(its, record),\n                }\n"))
if "h" in parts:
    edit("IngestAttribution.cs", ("        StepWindow? best = null;\n        foreach (var window in windows)\n        {\n            if (when < window.Start || when > window.End)\n                continue;\n            if (best is null", "        StepWindow? best = null;\n        foreach (var window in windows)\n        {\n            // A call written in whole milliseconds is compared in them, as the step it reads is (F35).\n            var start = when.Ticks % TimeSpan.TicksPerMillisecond == 0 ? window.Start.AddTicks(-(window.Start.Ticks % TimeSpan.TicksPerMillisecond)) : window.Start;\n            if (when < start || when > window.End)\n                continue;\n            if (best is null"))
    p = folder / "IngestStepTree.cs"; s = p.read_text(encoding="utf-8"); old = "step.Record.Timestamp!.Value.AddMilliseconds(duration.Value).UtcTicks"; assert s.count(old) == 2, s.count(old)
    p.write_text(s.replace(old, "EndOf(step.Record.Timestamp!.Value, duration.Value)"), encoding="utf-8", newline="")
    edit("IngestStepTree.cs", ("    private static void Attach(Row row, Row parent)", """    /// <summary>A step's end; a duration that runs past the calendar's last day is no end.</summary>
    private static long EndOf(DateTimeOffset start, double duration) =>
        duration * TimeSpan.TicksPerMillisecond >= DateTimeOffset.MaxValue.UtcTicks - start.UtcTicks ? NoEnd : start.AddMilliseconds(duration).UtcTicks;

    private static void Attach(Row row, Row parent)"""))
print("applied", parts)
