"""F33 and F34 on R1 as built with trim.py applied. Usage: python -I answered.py <folder src/Kronikol/Ingestion>

F33: steps written in whole milliseconds share the millisecond one ended and the next began in, and when the call was answered tells whose it is.
F34: a nested step with no durationMs has no known end, so what happened after it started reads the step above it."""
import pathlib, sys
folder = pathlib.Path(sys.argv[1])
def edit(name, *pairs):
    p = folder / name; s = p.read_text(encoding="utf-8"); nl = "\r\n" if "\r\n" in s else "\n"; s = s.replace("\r\n", "\n")
    for old, new in pairs:
        assert s.count(old) == 1, (name, s.count(old), old[:70]); s = s.replace(old, new)
    p.write_text(s.replace("\n", nl), encoding="utf-8", newline="")
edit("IngestStepTree.cs",
("""    private static (Row? Row, bool Decided) Choose(Tree tree, long t)
    {
        List<Row>? held = null;
        foreach (var step in tree.StepsDepthFirst)
            if (step.Start is { } start && Holds((start, step.End, step.Record.DurationMs == 0), t))
                (held ??= []).Add(step);
        if (held is null)
            return (null, false);
""", """    private static (Row? Row, bool Decided) Choose(Tree tree, long t, long? answered = null)
    {
        // Steps are written in whole milliseconds, so one that ended and one that began in the same millisecond share it, and the
        // call's answer says whose it is: a step awaits its calls, so one answered later is not the ended step's, and one sent and
        // answered within it was the last thing the ended step, or the step around the new one, did.
        var ms = MillisecondOf(t);
        var whole = answered is { } last && MillisecondOf(last) == ms;
        List<Row>? held = null, began = null;
        foreach (var step in tree.StepsDepthFirst)
        {
            if (step.Start is not { } start)
                continue;
            if (step.Record.DurationMs == 0 ? start == t ? whole || answered is null : whole && start == ms
                : whole && step.End == ms && start < ms || start <= t && t < step.End && !(whole && start == ms))
                (held ??= []).Add(step);
            else if (whole && start == ms && t < step.End)
                (began ??= []).Add(step);
        }

        // Nothing else holds it: the outermost of those that began in it, as the call may have come before the ones inside.
        if (held is null && began is not null)
            held = [began.MinBy(step => (step.Depth, step.Order))!];
        if (held is null)
            return (null, false);
"""),
("""        return best is null ? (null, false) : (best, true);""", """        // A nested step with no durationMs may have ended before this, so it and the step above it are as likely: the step above it.
        while (best is { Parent: { } above, Record.DurationMs: null })
            best = above;
        return best is null ? (null, false) : (best, true);"""),
("    public static int StampAt(Tree tree, long t)\n    {\n        var (row, decided) = Choose(tree, t);", "    public static int StampAt(Tree tree, long t, long? answered = null)\n    {\n        var (row, decided) = Choose(tree, t, answered);"),
("""                var stamp = StampAt(tree, times.Min());
                foreach (var i in unit)
                    records[i] = records[i] with { IngestStep = stamp };""", """                var (sent, answered) = (times.Min(), times.Count > 1 ? times.Max() : (long?)null);
                var stamp = StampAt(tree, sent, answered);
                var aboveTheBar = answered is { } last && MillisecondOf(last) == MillisecondOf(sent) && BeganBefore(tree, stamp, MillisecondOf(sent));
                foreach (var i in unit)
                    records[i] = records[i] with { IngestStep = stamp, AboveTheBar = aboveTheBar };"""),
("    private static bool RanAtOnce(Row a, Row b)", """    private static long MillisecondOf(long ticks) => ticks - ticks % TimeSpan.TicksPerMillisecond;

    /// <summary>Whether another top-level step began in <paramref name="ms"/> and the stamped step's own began before it.</summary>
    private static bool BeganBefore(Tree tree, int stamp, long ms)
    {
        if (stamp == 0)
            return false;
        Row? own = tree.StepsDepthFirst.FirstOrDefault(row => row.Id == stamp);
        while (own?.Parent is { } above)
            own = above;
        return own?.Start < ms && tree.BackgroundRoots.Concat(tree.OwnRoots).Any(root => root.Start == ms);
    }

    private static bool RanAtOnce(Row a, Row b)"""))
edit("InteractionRecord.cs", ("    [JsonIgnore] internal int? IngestStep { get; init; }\n", """    [JsonIgnore] internal int? IngestStep { get; init; }

    /// <summary>The call was sent and answered in the millisecond the next top-level step began in, and is not that step's: it is drawn above its bar.</summary>
    [JsonIgnore] internal bool AboveTheBar { get; init; }
"""))
edit("IngestPipeline.cs", ("""            .OrderBy(x => x.record.Timestamp ?? DateTimeOffset.MinValue)
            .ThenBy(x => x.record.IsMarker && x.record.IngestStep is not null ? 0 : 1)
""", """            .OrderBy(x => x.record is { AboveTheBar: true, Timestamp: { } at } ? at.AddTicks(-(at.UtcTicks % TimeSpan.TicksPerMillisecond) - 1) : x.record.Timestamp ?? DateTimeOffset.MinValue)
            .ThenBy(x => x.record.IsMarker && x.record.IngestStep is not null ? 0 : 1)
            .ThenBy(x => x.record.AboveTheBar ? x.record.Timestamp : null)
"""))
print("answered rule applied")
