"""#240 R1's mutations (plans/INGEST_STEP_TREE_PLAN.md 8.4): each rule taken out or bent in turn. The project the mutant is in is compiled again and
put into a copy of the tests' output folder, and the step and ingest classes run on it. A mutant is killed when a fact fails or the run dies.

    python -I -u mutate.py <checkout> <results file> [--shard 0/10] [name ...]      # all, a shard of them, or the named ones

The checkout must be one of its own, with tests/Kronikol.Tests built (Debug): its source is edited in place, and put back after each mutant."""
import os, pathlib, re, shutil, subprocess, sys, time

sys.stdout.reconfigure(encoding="utf-8")
args = sys.argv[1:]
shard = args.pop(args.index("--shard") + 1) if "--shard" in args else "0/1"
args = [a for a in args if a != "--shard"]
SOURCE, OUT = (pathlib.Path(a).resolve() for a in args[:2])
TESTS = SOURCE / "tests/Kronikol.Tests/bin/Debug/net10.0"
MUTANT = TESTS.parent / "mutant"
EXE = "Kronikol.Tests.exe" if os.name == "nt" else "Kronikol.Tests"
TREE, PIPE, PHASE = ("src/Kronikol/Ingestion/" + f for f in ("IngestStepTree.cs", "IngestPipeline.cs", "IngestAttribution.cs"))
SYNTH, LINE = "src/Kronikol/Ingestion/FeatureSynthesizer.cs", "src/Kronikol.Tool/IngestCommand.cs"
TIME, LOGGER, RECORD = "src/Kronikol/Ingestion/IngestTime.cs", "src/Kronikol/Tracking/RequestResponseLogger.cs", "src/Kronikol/Ingestion/TestRunRecord.cs"
CALL = "src/Kronikol/Ingestion/InteractionRecord.cs"
# The quick classes first: most mutants fall there, and the second list is run only for one that did not.
CLASSES = [["Ingestion.IngestStepTreeTests", "Ingestion.FeatureSynthesizerStepTreeTests", "Ingestion.IngestHostStepTests", "Ingestion.IngestSetupBoundaryTests"],
           ["Ingestion.StepWalkTests", "Ingestion.IngestPipelineTests", "Ingestion.IngestAttachmentTests", "Ingestion.IngestAttributionTests",
            "Tool.IngestCommandTests", "Reports.StepIdentityIsNeverWrittenTests"]]
ASKS = """        if (replayedAt is null)
        {
            if (log.OpenStep is null && StepCollector.OpenStepOf(log.TestId, out var isItsFlows) is { } openStep)
                log = log with { OpenStep = openStep, OpenStepIsItsFlows = isItsFlows };
            StepCollector.NoteCall(log);
        }"""
BAR_RANK = "            .ThenBy(x => x.record.IsMarker && x.record.IngestStep is not null ? 0 : 1)\n"
CUT = "                step.End = Math.Min(step.End, parent.End);\n"
HELD = "            if (instant ? from == t && !(answered >= t + TimeSpan.TicksPerMillisecond) : from <= t && t < to)"

MUTANTS = {
    "control": [],
    # 6.1 the tree
    "no-level-tie": [(TREE, ".OrderBy(r => r.Time!.Value).ThenBy(r => r.Level).ThenBy(r => r.FileIndex)", ".OrderBy(r => r.Time!.Value).ThenBy(r => r.FileIndex)")],
    "no-deepest-level": [(TREE, "Math.Clamp(record.Level ?? 0, 0, DeepestLevel)", "Math.Max(record.Level ?? 0, 0)")],
    "negative-level-draws-no-bar": [(RECORD, "            || (Is(Events.Step) && (Level ?? 0) <= 0 && Background != true));\n\n", "            || (Is(Events.Step) && (Level ?? 0) == 0 && Background != true));\n\n")],
    "an-assertion-before-the-steps-of-its-instant": [(TREE, " || (r.Time == assertion.Time && r.FileIndex < assertion.FileIndex)) + 1", ") + 1")],
    "a-public-build-reads-each-tests-order": [(SYNTH, "        var fileOrder = IngestStepTree.OrderOf(inFile.Values);", "        var fileOrder = default(IngestStepTree.FileOrder);")],
    "untimed-first": [(TREE, "            order.Insert(at, inFile[i]);", "            order.Insert(0, inFile[i]);")],
    "an-untimed-step-after-any-record": [(TREE, "inFile[i].IsAssertion ? i - 1 : inFile.FindLastIndex(i, row => !row.IsAssertion && row.FileIndex < i);", "i - 1;")],
    "an-untimed-step-before-the-untimed-assertion-before-it": [(TREE, "            while (at < order.Count && order[at] is { IsAssertion: true, Time: null } between && between.FileIndex < i)\n                at++;\n", "")],
    "one-pointer": [(TREE, "            if (ParentOf(row, placed, windows, tree.FileOrder.StepsAsTheyEnd) is { } parent)", "            if ((row.Level > 0 ? placed.FindLast(step => step.Level == 0 && step.Background == row.Background) : null) is { } parent)")],
    "parent-by-start-order-alone": [(TREE, "            if (ParentOf(row, placed, windows, tree.FileOrder.StepsAsTheyEnd) is { } parent)", "            if ((row.Level > 0 ? placed.FindLast(step => step.Level < row.Level && step.Background == row.Background) : null) is { } parent)")],
    "parent-the-latest-started": [(TREE, "                    && (nearest is null || Math.Abs(step.FileIndex - row.FileIndex) < Math.Abs(nearest.FileIndex - row.FileIndex)) && which(step))", "                    && which(step))")],
    "parent-on-either-side": [(TREE, "                if ((writtenAsTheyEnd ? step.FileIndex > row.FileIndex : step.FileIndex < row.FileIndex) && Above(step)", "                if (Above(step)")],
    "parent-window-to-its-written-end": [(TREE, "(!EndKnown || t <= End + TimeSpan.TicksPerMillisecond)", "(!EndKnown || t <= End)")],
    "parent-window-without-its-end": [(TREE, "(!EndKnown || t <= End + TimeSpan.TicksPerMillisecond)", "(!EndKnown || t < End)")],
    "parent-window-trimmed": [(TREE, "            step.OwnEnd = EndOf(step, later.Where(next => next.Time is not null));", "            step.OwnEnd = Trim(EndOf(step, later.Where(next => next.Time is not null)), later.Where(next => next.Time is not null));")],
    "a-step-with-no-duration-runs-past-an-untimed-one": [(TREE, "EndKnown: step.Record.DurationMs is not null || later.FirstOrDefault() is not { Time: null }", "EndKnown: true")],
    "a-step-with-no-duration-runs-past-one-of-its-instant": [(TREE, "\n                && (at > i || (at < i && !writtenAsTheyEnd && next.Time == start && next.FileIndex > step.FileIndex))).ToList();", " && at > i).ToList();")],
    "the-parent-closes-a-step-with-no-duration-written-as-it-ended": [(TREE, "(at < i && !writtenAsTheyEnd && next.Time == start", "(at < i && next.Time == start")],
    "a-step-that-was-over-hides-one-that-ran": [(TREE, "step.Level > ran.Level && (Runs(step) || (!Runs(ran) && MayRun(step) && (writtenAsTheyEnd || windows[step].End > ran.Time)))", "step.Level > ran.Level && MayRun(step)")],
    "a-step-that-ended-as-another-began-hides-it": [(TREE, " && (writtenAsTheyEnd || windows[step].End > ran.Time)", "")],
    "a-step-written-later-has-closed-one-written-as-it-ended": [(TREE, "(writtenAsTheyEnd || windows[step].End > ran.Time)", "windows[step].End > ran.Time")],
    "a-step-further-up-hides-a-deeper-one-no-surer": [(TREE, "(Runs(step) || (!Runs(ran) && MayRun(step) && (writtenAsTheyEnd || windows[step].End > ran.Time)))", "Runs(step)")],
    "a-step-further-up-hides-a-deeper-one-that-ran": [(TREE, "            : step.Level > ran.Level && (Runs(step)", "            : step.Level > ran.Level && ((Runs(step) && !Runs(ran))")],
    "an-untimed-step-hides-one-that-ran": [(TREE, "ran.Time is null ? step.Level >= ran.Level && Runs(step)", "ran.Time is null ? false")],
    "a-level-is-no-word-against-the-time": [(TREE, "is not { } ran || ran.Level < written.Level)\n            return written;", "is not { } ran)\n            return written;")],
    "none-on-its-side-is-no-parent": [(TREE, "            return placed.FindLast(step => Above(step) && MayRun(step)) ?? placed.FindLast(Above);", "            return null;")],
    "none-on-its-side-is-the-last-that-began": [(TREE, "            return placed.FindLast(step => Above(step) && MayRun(step)) ?? placed.FindLast(Above);", "            return placed.FindLast(Above);")],
    "none-on-its-side-is-what-ran-alone": [(TREE, "            return placed.FindLast(step => Above(step) && MayRun(step)) ?? placed.FindLast(Above);", "            return placed.FindLast(step => Above(step) && MayRun(step));")],
    "an-untimed-steps-parent-by-start-order": [(TREE, "            while (above is not null && above.Level >= row.Level)\n                above = above.Parent;\n            return above;", "            return placed.FindLast(step => step.Level < row.Level && Seen(step));")],
    "no-background-child-rule": [(TREE, "row.Background ? step.Background : !step.Background || step.Time is null || row.Time is null || MayRun(step);", "step.Background == row.Background;")],
    "a-background-step-that-was-over-takes-a-sub-step": [(TREE, "row.Background ? step.Background : !step.Background || step.Time is null || row.Time is null || MayRun(step);", "!row.Background || step.Background;")],
    "a-background-step-under-one-of-the-scenarios-own": [(TREE, "row.Background ? step.Background : !step.Background", "row.Background || !step.Background")],
    "a-test-shows-nothing-of-its-own-order": [(TREE, "FileOrder = OrderOf([recordsInFile]).Or(fileOrder)", "FileOrder = fileOrder")],
    "each-test-shows-its-own-order-alone": [(TREE, "FileOrder = OrderOf([recordsInFile]).Or(fileOrder)", "FileOrder = OrderOf([recordsInFile])")],
    "the-files-order-comes-first": [(TREE, "FileOrder = OrderOf([recordsInFile]).Or(fileOrder)", "FileOrder = fileOrder.Or(OrderOf([recordsInFile]))")],
    "any-one-sub-step-shows-the-order": [(TREE, "                    asTheyEnd += after ? 1 : -1;", "                    asTheyEnd += after ? 1000 : -1;")],
    "nothing-before-it-says-nothing": [(TREE, "                if (anyAfter && NoneAbove(0, sub.Index))\n                    asTheyEnd++;\n                else if", "                if")],
    "nothing-after-it-says-nothing": [(TREE, "                else if (anyBefore && NoneAbove(sub.Index + 1, test.Count))\n                    asTheyEnd--;\n", "")],
    "what-ran-around-it-says-nothing": [(TREE, "                else if (inside && before != after)\n                    asTheyEnd += after ? 1 : -1;\n", "")],
    "one-that-began-as-another-ended-says-it-all": [(TREE, "                else if (inside && before != after)", "                else if (before != after)")],
    "both-sides-say-after": [(TREE, "                else if (inside && before != after)", "                else if (inside)")],
    "written-after-the-steps-not-seen": [(TREE, "                    inPlace--;", "                    _ = i;")],
    "written-among-the-steps-not-seen": [(TREE, "                    inPlace++;", "                    _ = i;")],
    "between-two-steps-is-in-place": [(TREE, "steps.Exists(step => step.Index > i && HadBegun(step))", "steps.Exists(step => step.Index > i)")],
    "before-the-steps-is-in-place": [(TREE, " || steps[0].Index > i)", ")")],
    "a-whole-millisecond-against-finer-steps-says-the-other": [(TREE, "IngestTime.AsFineAs(at.UtcTicks, step.Start) <= at.UtcTicks;", "step.Start <= at.UtcTicks;")],
    "newest-first-not-seen": [(TREE, "foreach (var test in newestFirst > 0 ? tests : [])", "foreach (var test in newestFirst > int.MaxValue - 1 ? tests : [])")],
    "any-file-sorted-by-time": [(TREE, "foreach (var test in newestFirst > 0 ? tests : [])", "foreach (var test in tests)")],
    "steps-of-one-instant-are-newest-first": [(TREE, "newestFirst += (end <= last.Start ? 1 : 0) - (last.End <= start ? 1 : 0);", "newestFirst += end <= last.Start ? 1 : last.End <= start ? -1 : 0;")],
    "newest-first-not-asked-of-an-ingest": [(TREE, "        OldestFirst(byTest.Values);\n", "")],
    "newest-first-not-asked-of-a-public-build": [(SYNTH, "        IngestStepTree.OldestFirst(inFile.Values);\n", "")],
    "nor-of-a-step-tree-alone": [(SYNTH, "        IngestStepTree.OldestFirst([inFile]);\n", "")],
    # 6.2 ids
    "no-id-on-a-barless-row": [(TREE, "                row.Id = StepCollector.NextStepId();", "                row.Id = row.IsAssertion || row.Record.IsDiagramMarker ? StepCollector.NextStepId() : 0;")],
    # 6.3 windows
    "no-cut-at-the-parents-end": [(TREE, "            if (step.Parent is { Start: not null } parent)\n" + CUT, "")],
    "open-end-with-no-duration": [(TREE, "is null ? later.FirstOrDefault()?.Time ?? NoEnd\n", "is null ? NoEnd\n")],
    "a-negative-duration-is-an-instant": [(TREE, "        IngestTime.Duration(step.Record.DurationMs) is null ? later", "        IngestTime.Duration(step.Record.DurationMs) is null && step.Record.DurationMs is not < 0 ? later")],
    "a-duration-longer-than-any-time-span-has-no-end": [(TREE, "        IngestTime.Duration(step.Record.DurationMs) is null ? later", "        step.Record.DurationMs is not >= 0 ? later")],
    "and-gives-its-phase-to-every-call": [(PHASE, "            var end = IngestTime.Duration(record.DurationMs) is not null ?", "            var end = record.DurationMs is >= 0 ?")],
    "no-trim": [(TREE, "            step.End = Trim(EndOf(step, later), later);", "            step.End = EndOf(step, later);")],
    "trim-takes-two-milliseconds": [(TREE, "            if (end - start <= TimeSpan.TicksPerMillisecond)\n                return start;", "            if (end - start <= 2 * TimeSpan.TicksPerMillisecond)\n                return start;")],
    "tolerance-in-place-of-the-trim": [(TREE, "            step.End = Trim(EndOf(step, later), later);", "            step.End = EndOf(step, later);"), (TREE, "            if (before > step.Start && step.End > step.Start", "            if (before > step.Start + TimeSpan.TicksPerMillisecond && step.End > step.Start")],
    "sibling-cut-at-the-next-siblings-start": [(TREE, CUT, CUT + "            if (timed.Skip(i + 1).FirstOrDefault(s => ReferenceEquals(s.Parent, step.Parent)) is { } nextSibling)\n                step.End = Math.Min(step.End, nextSibling.Time!.Value);\n")],
    "windows-hold-their-end": [(TREE, HELD, HELD.replace("t < to)", "t <= to)"))],
    "an-instant-holds-a-call-answered-later": [(TREE, " && !(answered >= t + TimeSpan.TicksPerMillisecond)", "")],
    "a-step-within-a-millisecond-holds-nothing": [(TREE, "            var instant = step.Record.DurationMs == 0 || (from == to && start != step.End);", "            var instant = step.Record.DurationMs == 0;")],
    "whole-milliseconds-compared-as-written": [(TIME, "time % TimeSpan.TicksPerMillisecond == 0 ? edge - edge % TimeSpan.TicksPerMillisecond : edge;", "edge;")],
    "every-call-compared-in-whole-milliseconds": [(TIME, "time % TimeSpan.TicksPerMillisecond == 0 ? edge - edge % TimeSpan.TicksPerMillisecond : edge;", "edge - edge % TimeSpan.TicksPerMillisecond;")],
    "a-duration-past-any-time-span-throws": [(TIME, " && known * TimeSpan.TicksPerMillisecond < long.MaxValue ? ", " ? ")],
    "a-step-that-never-ended-took-its-opposite": [(TIME, "ms is >= 0 and var known", "ms is { } known")],
    "a-calls-duration-as-written": [(CALL, "            DurationMs = IngestTime.Duration(DurationMs) is null ? null : DurationMs,", "            DurationMs = DurationMs,")],
    "a-negative-duration-ends-before-its-start": [(TIME, "        ms <= 0 ? start\n", "        ms == 0 ? start\n")],
    "a-nested-step-with-no-duration-keeps-its-calls": [(TREE, "        while (step is { Parent: { } above, Record.DurationMs: null })\n            step = above;\n", "")],
    "deepest-window-wins": [(TREE, ".OrderBy(step => step.Start).ThenBy(step => step.Depth).ThenBy(step => step.Order).LastOrDefault();\n        return (KnownToRun", ".OrderBy(step => step.Depth).ThenBy(step => step.Start).LastOrDefault();\n        return (KnownToRun")],
    "a-duration-past-the-calendar-throws": [(TIME, "        : ms * TimeSpan.TicksPerMillisecond < DateTimeOffset.MaxValue.UtcTicks - start.UtcTicks - TimeSpan.TicksPerDay\n            ? start.AddTicks((long)Math.Round(ms * TimeSpan.TicksPerMillisecond))\n            : DateTimeOffset.MaxValue;", "        : start.AddMilliseconds(ms);")],
    "a-lone-record-is-never-answered": [(TREE, "records[unit[0]] is { Timestamp: { } asked, DurationMs: > 0 and var ms } ? IngestTime.EndOf(asked, ms).UtcTicks : (long?)null;", "(long?)null;")],
    # 6.3 steps at once
    "steps-at-once-read-the-latest": [(TREE, "        if (FirstToRunBeside(held, tree) is { } beside)\n", "        if (FirstToRunBeside(held, tree) is { Depth: < 0 } beside)\n")],
    "only-the-sibling-before-is-seen": [(TREE, "            lastEnd[family] = Math.Max(before, step.End);", "            lastEnd[family] = step.End;")],
    "a-step-begun-beside-two-is-readable": [(TREE, "                MarkUnreadable(tree, steps);\n", "                _ = steps;\n")],
    "no-step-ran-at-once-is-said": [(TREE, "            tree.StepsRanAtOnce = FirstToRunBeside(steps, tree) is not null;", "            tree.StepsRanAtOnce = false;")],
    # 6.3 which step
    "judged-at-the-request-alone": [(TREE, "                var times = unit.Select(i => records[i].Timestamp)", "                var times = unit.Take(1).Select(i => records[i].Timestamp)")],
    "fallback-skips-background": [(TREE, "        var above = tree.TopLevel.Where(", "        var above = tree.OwnRoots.Where(root => !root.IsAssertion).Where(")],
    "no-regime-check": [(TREE, "            var stamps = !barsInCapture.Contains(testId);", "            var stamps = true;")],
    "stamps-joined-by-the-trace-join": [(PIPE, "replayed with { OpenStep = step, OpenStepIsItsFlows = true }", "replayed with { OpenStep = step }")],
    "no-fallback": [(TREE, "        return above is { Background: true } && tree.OwnRoots.FirstOrDefault(own => !own.IsAssertion) is { Time: null } ? null : above;", "        return above is null ? above : null;")],
    "fallback-ignores-an-untimed-row": [(TREE, "        return above is { Background: true } && tree.OwnRoots.FirstOrDefault(own => !own.IsAssertion) is { Time: null } ? null : above;", "        return above;")],
    "an-untimed-step-takes-the-call-from-any-step": [(TREE, "        return above is { Background: true } && ", "        return above is not null && ")],
    # 6.3 the capture's bars
    "capture-bars-in-the-new-order": [(TREE, "        var order = testsFileRegime ? StartOrder(rows) : OrderAsPublished(rows);", "        var order = StartOrder(rows);")],
    "capture-bars-under-a-plain-stack": [(TREE, "            StackAsPublished(steps.Where(r => !r.Background), tree.OwnRoots);", "            Nest(tree, steps.Where(r => !r.Background).ToList());")],
    # 6.3 the drawing
    "no-bar-tie": [(PIPE, BAR_RANK, "")],
    "a-call-drawn-where-it-was-written": [(PIPE, "x.record.BelowBar ?? x.record.Timestamp", "x.record.Timestamp")],
    "boundary-ranked-first": [(PIPE, "            .ThenBy(x => x.record.IsMarker && x.record.IngestStep is not null ? 0 : 1)\n", "            .ThenBy(x => x.record.IsRawMarker && x.record.ResolvedMarkerKind == DiagramMarkerKind.Phase ? 0 : x.record.IsMarker && x.record.IngestStep is not null ? 1 : 2)\n")],
    "an-instant-drawn-bars-first": [(PIPE, "            .ThenBy(x => x.record.Place ?? 0)\n", "")],
    "a-note-drawn-where-it-was-written": [(TREE, ", BelowBar = BarBelowWhich(top, row.Time!.Value) };", " };")],
    "the-captures-own-note-below-the-bar": [(TREE, "marker.ResolvedMarkerKind == DiagramMarkerKind.Phase ? at.UtcTicks : at.UtcTicks - 1", "at.UtcTicks")],
    "the-boundary-above-the-bar": [(TREE, "marker.ResolvedMarkerKind == DiagramMarkerKind.Phase ? at.UtcTicks : at.UtcTicks - 1", "at.UtcTicks - 1")],
    "a-bar-in-the-action-that-ended": [(PIPE, "candidate.End <= unit.Start.Value.AddTicks(TimeSpan.TicksPerMillisecond)", "candidate.End < unit.Start")],
    "a-bar-in-the-action-rounded-past-it": [(PIPE, "candidate.End <= unit.Start.Value.AddTicks(TimeSpan.TicksPerMillisecond)", "candidate.End <= unit.Start")],
    "no-bar-in-an-action": [(PIPE, "(!candidate.Request.IsUserAction || candidate.End <= unit.Start.Value.AddTicks(TimeSpan.TicksPerMillisecond))", "candidate.Start <= unit.Start")],
    # Q4 assertions
    "assertions-under-the-top-level": [(TREE, "        PlaceAssertions(tree, order, byWindow: testsFileRegime);", "        PlaceAssertions(tree, order, byWindow: false);")],
    "no-place-for-an-assertion-the-list-leaves-out": [(TREE, "            if (row.IsAssertion)\n                row.Host = ", "            if (row.IsAssertion && StepCollector.Options.IncludeTrackedAssertionsInStepList)\n                row.Host = ")],
    "an-assertion-in-a-shared-instant-is-the-next-steps": [(TREE, "        return begun is null && EndedAt(tree, assertion, t) is (true, var host) ? host : Choose(tree, t, assertion: assertion).Row;", "        return Choose(tree, t, assertion: assertion).Row;")],
    "an-assertion-in-a-shared-instant-stays-with-the-nested-step": [(TREE, "        return (true, around ?? (alone ? ended[0] : null));", "        return (true, ended.Count == 1 ? ended[0] : around);")],
    "an-assertion-in-a-shared-instant-leaves-an-untimed-parent": [(TREE, "        return (true, around ?? (alone ? ended[0] : null));", "        return (true, alone ? ended[0] : around);")],
    "a-step-that-ended-as-another-began-still-takes-it": [(TREE, "        return begun is null && EndedAt(tree, assertion, t) is (true, var host) ? host", "        return EndedAt(tree, assertion, t) is (true, var host) ? host")],
    "of-the-branches-steps-that-ended-the-first-takes-it": [(TREE, "        while (around is not null && !ended.TrueForAll(step => Under(step, around)))\n            around = around.Parent;\n", "        _ = Under(ended[0], ended[0]);\n")],
    "of-the-top-level-steps-that-ended-the-first-takes-it": [(TREE, "        var alone = ended.Count == 1 && ", "        var alone = ")],
    "the-files-order-says-nothing-of-an-assertion": [(TREE, "        var begun = BegunBy(tree, assertion, t);", "        var begun = BegunBy(tree, assertion, long.MinValue);")],
    "an-assertion-as-if-written-parent-first": [(TREE, "        if (!tree.FileOrder.StepsAsTheyEnd)\n            return began", "        if (!tree.FileOrder.StepsAsTheyEnd || tree.FileOrder.StepsAsTheyEnd)\n            return began")],
    "a-step-begun-beside-two-takes-the-assertion": [(TREE, "        if (begun is { Unreadable: false }\n", "        if (begun is not null\n")],
    "a-branch-written-later-takes-the-assertion": [(TREE, "step.FileIndex < assertion.FileIndex || (tree.FileOrder.Steps == 0 && !BeganAt(step, assertion.Time!.Value))", "step.FileIndex < assertion.FileIndex || !BeganAt(step, assertion.Time!.Value)")],
    "a-flat-file-is-read-parent-first": [(TREE, "step.FileIndex < assertion.FileIndex || (tree.FileOrder.Steps == 0 && !BeganAt(step, assertion.Time!.Value))", "step.FileIndex < assertion.FileIndex")],
    "a-step-begun-in-its-instant-always-takes-it": [(TREE, "        : step.Parent is null || !BeganAt(step, assertion.Time!.Value);", "        : true;")],
    "an-assertion-compared-as-written": [(TREE, "step.Start % TimeSpan.TicksPerMillisecond == 0 ? edge : IngestTime.AsFineAs(t, edge);", "edge;")],
    "a-whole-millisecond-step-cut-to-one-again": [(TREE, "step.Start % TimeSpan.TicksPerMillisecond == 0 ? edge : IngestTime.AsFineAs(t, edge);", "IngestTime.AsFineAs(t, edge);")],
    "an-end-cut-short-is-not-the-instants": [(TREE, "tree.StepsDepthFirst.Exists(step => BeganAt(step, t)) ? t - TimeSpan.TicksPerMillisecond + 1 : t;", "t;")],
    "an-end-a-whole-millisecond-before-is-the-instants": [(TREE, "? t - TimeSpan.TicksPerMillisecond + 1 : t;", "? t - TimeSpan.TicksPerMillisecond : t;")],
    "an-end-cut-short-with-nothing-begun": [(TREE, "tree.StepsDepthFirst.Exists(step => BeganAt(step, t)) ? t - TimeSpan.TicksPerMillisecond + 1 : t;", "t - TimeSpan.TicksPerMillisecond + 1;")],
    "every-step-that-ended-near-takes-it": [(TREE, "over.Where(step => EndIn(step) == last && ", "over.Where(step => last is not null && ")],
    "over-by-its-parents-end": [(TREE, "BeganAt(step, t) ? IngestTime.AsFineAs(t, step.OwnEnd) <= t ? t : null", "BeganAt(step, t) ? IngestTime.AsFineAs(t, step.End) <= t ? t : null")],
    "over-within-its-instant-is-not-ended": [(TREE, "BeganAt(step, t) ? IngestTime.AsFineAs(t, step.OwnEnd) <= t ? t : null", "BeganAt(step, t) ? null")],
    "ended-whenever-it-began": [(TREE, "EndIn(step) is not null && MayHaveBegun(tree, step, assertion)", "EndIn(step) is not null")],
    "a-sibling-that-ran-on-is-ignored": [(TREE, "        var alone = ended.Count == 1 && !tree.TopLevel.Any(step => step.Start < t && AsFine(step, t, step.End) > t && !BeganAt(step, t) && MayHaveBegun(tree, step, assertion));", "        var alone = ended.Count == 1;")],
    "assertions-after-the-steps-go-by-their-place": [(TREE, "step.Parent is null ? tree.FileOrder.Assertions >= 0 : ", "step.Parent is null ? true : ")],
    "assertions-written-apart-read-as-in-place": [(TREE, "tree.FileOrder.AssertionsInPlace && IngestTime.AsFineAs(t, step.End) > t", "IngestTime.AsFineAs(t, step.End) > t")],
    "a-step-of-less-than-a-millisecond-takes-the-assertion": [(TREE, "tree.FileOrder.AssertionsInPlace && IngestTime.AsFineAs(t, step.End) > t", "tree.FileOrder.AssertionsInPlace && step.End > t")],
    "a-step-still-open-does-not-keep-an-assertion": [(TREE, "step.Start < t && step.End >= t - TimeSpan.TicksPerMillisecond && step.FileIndex > assertion.FileIndex)", "step.Start < t && step.End > t && step.FileIndex > assertion.FileIndex)")],
    "nor-one-cut-short": [(TREE, "step.Start < t && step.End >= t - TimeSpan.TicksPerMillisecond && step.FileIndex > assertion.FileIndex)", "step.Start < t && step.End >= t && step.FileIndex > assertion.FileIndex)")],
    "a-branch-that-began-beside-another-takes-the-assertion": [(TREE, "            && (begun.End <= t || !(begun.Parent?.Children ?? tree.TopLevel).Any(beside => !ReferenceEquals(beside, begun) && beside.RunsAt(t) && MayHaveBegun(tree, beside, assertion))))\n", "            && begun.End >= long.MinValue)\n")],
    "a-branch-written-after-it-ran-beside-it": [(TREE, "beside.RunsAt(t) && MayHaveBegun(tree, beside, assertion)", "beside.RunsAt(t)")],
    "a-step-over-within-the-instant-takes-the-assertion": [(TREE, "assertion is not null && (to <= from || ", "assertion is not null && (")],
    "a-skipped-step-takes-the-assertion": [(TREE, "asPublished || !(NeverRan(step) || HadNotBegun(step))", "asPublished || !HadNotBegun(step)")],
    "a-step-with-no-time-never-takes-it": [(TREE, "step.Time is null && step.Record.Status is { } status\n            && FeatureSynthesizer.MapStatus(status) is ExecutionResult.Skipped or ExecutionResult.SkippedAfterFailure or ExecutionResult.Bypassed;", "step.Time is null;")],
    "a-step-written-after-it-with-no-time-takes-it": [(TREE, "(step.Time is null ? among : ", "(step.Time is null ? false : ")],
    "a-step-with-no-time-written-after-all-assertions-takes-none": [(TREE, "(step.Time is null ? among : ", "(step.Time is null ? true : ")],
    "a-branch-written-later-was-the-last-before-it": [(TREE, "step.Time == assertion.Time || branchesInPlace);", "step.Time == assertion.Time);")],
    "an-assertion-under-a-step-written-after-it": [(TREE, "step.Time == assertion.Time || branchesInPlace);", "branchesInPlace);")],
    "capture-bars-with-the-new-last-step": [(TREE, "asPublished: !byWindow);", "asPublished: false);")],
    # Q8 phases
    "phase-window-ends-as-published": [(PHASE, "                : nextTopLevel.GetValueOrDefault(record, DateTimeOffset.MaxValue);", "                : start;")],
    "phases-from-placeholder-times": [(PHASE, "                : barsInCapture(record.TestId) ? start\n", "")],
    "phases-compared-as-written": [(PHASE, "when.UtcTicks < IngestTime.AsFineAs(when.UtcTicks, window.Start.UtcTicks)", "when < window.Start")],
    # The replay (F14, F18)
    "replay-asks-the-step-collector": [(LOGGER, ASKS, """        if (log.OpenStep is null && StepCollector.OpenStepOf(log.TestId, out var isItsFlows) is { } openStep)
            log = log with { OpenStep = openStep, OpenStepIsItsFlows = isItsFlows };
        if (replayedAt is null)
            StepCollector.NoteCall(log);""")],
    "replay-notes-its-calls": [(LOGGER, ASKS, """        if (replayedAt is null && log.OpenStep is null && StepCollector.OpenStepOf(log.TestId, out var isItsFlows) is { } openStep)
            log = log with { OpenStep = openStep, OpenStepIsItsFlows = isItsFlows };
        StepCollector.NoteCall(log);""")],
    # Q12 the line
    "no-line-for-steps-at-once": [(LINE, "            ExplainStepsAtOnce(result, @out);\n", "")],
    "the-line-names-every-scenario": [(LINE, "names.Take(MaxScenariosNamed)", "names")],
    "the-line-does-not-count-the-rest": [(LINE, "names.Length > MaxScenariosNamed ? $\" … and {names.Length - MaxScenariosNamed} more\" : \"\"", "\"\"")],
    "the-line-counts-titles": [(LINE, "Steps ran at once in {scenarios.Length} scenario(s)", "Steps ran at once in {names.Length} scenario(s)")],
    "a-clock-per-record": [(PIPE, "                RequestResponseLogger.LogReplayed(log, replayedAt);", "                RequestResponseLogger.LogReplayed(log, DateTimeOffset.UtcNow);")],
}


def shell(command, cwd, env=None):
    return subprocess.run([str(c) for c in command], cwd=cwd, capture_output=True, text=True, encoding="utf-8", errors="replace", env=dict(os.environ, **(env or {})))


def facts(classes):
    """The failed facts, and how many ran: None when the run died."""
    ran = shell([MUTANT / EXE, "-noColor", "-stopOnFail", *(a for c in classes for a in ("-class", "Kronikol.Tests." + c))], MUTANT, {"KRONIKOL_HISTORY": "off", "KRONIKOL_KEEP_RUNS": "off"})
    failed = [re.sub(r"^\s*Kronikol\.Tests\.", "", l).replace(" [FAIL]", "")[:170] for l in ran.stdout.splitlines() if l.rstrip().endswith("[FAIL]")]
    total = re.search(r"Total: (\d+), Errors: (\d+), Failed: (\d+)", ran.stdout)
    return failed, int(total.group(1)) if total else None


def run(name, edits):
    started, was = time.time(), {}
    try:
        for path, old, new in edits:
            f = SOURCE / path; text = f.read_bytes().decode("utf-8").replace("\r\n", "\n"); was.setdefault(f, f.read_bytes())
            if text.count(old) != 1:
                return f"{name}: NOT APPLIED ({path}: {text.count(old)} matches)"
            f.write_bytes(text.replace(old, new).encode("utf-8"))
        for project in ("Kronikol", "Kronikol.Tool"):
            if edits and not any(path.startswith(f"src/{project}/") for path, _, _ in edits):
                continue
            build = shell(["dotnet", "build", SOURCE / f"src/{project}/{project}.csproj", "-c", "Debug", "--no-restore", "-v", "q", "-nologo"], SOURCE)
            if build.returncode:
                return f"{name}: BUILD FAILED {sorted(set(re.findall(r'error [A-Z]+[0-9]+: [^[]+', build.stdout)))[:3]}"
            shutil.copy(SOURCE / f"src/{project}/bin/Debug/net10.0/{project}.dll", MUTANT / f"{project}.dll")
        ran = 0
        for classes in CLASSES:
            failed, count = facts(classes)
            if failed or count is None:
                return f"{name}: KILLED{'' if failed else ', the run died'} ({time.time() - started:.0f} s)" + "".join(f"\n    {f}" for f in failed[:4])
            ran += count
        return f"{name}: SURVIVED {ran} facts ({time.time() - started:.0f} s)" if ran > 300 else f"{name}: ONLY {ran} FACTS RAN"
    finally:
        for f, bytes_ in was.items():
            f.write_bytes(bytes_)
        for project in ("Kronikol", "Kronikol.Tool"):
            shutil.copy(TESTS / f"{project}.dll", MUTANT / f"{project}.dll")


names = args[2:] or list(MUTANTS)[int(shard.split("/")[0])::int(shard.split("/")[1])]
unknown = [n for n in names if n not in MUTANTS]
assert not unknown, unknown
shutil.copytree(TESTS, MUTANT, dirs_exist_ok=True)
lines = []
for name in names:
    lines.append(run(name, MUTANTS[name])); print(lines[-1], flush=True)
    with open(OUT, "a", encoding="utf-8", newline="\n") as f:
        f.write(lines[-1] + "\n")
shutil.rmtree(MUTANT, ignore_errors=True)
print("done:", sum(": KILLED" in l for l in lines), "killed of", len(lines))
