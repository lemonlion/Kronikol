using Kronikol.Reports;
using Kronikol.Tracking;

namespace Kronikol.Ingestion;

/// <summary>
/// #240 (plans/INGEST_STEP_TREE_PLAN.md §6, whose sections and findings the comments here name): one step tree per test, built
/// once from <c>level</c> as a depth, an id on every row from the process-wide step counter, and each call's step decided from
/// that tree's windows before the replay moves any time. The report then reads an ingested scenario by identity, as it reads an
/// in-process one.
/// </summary>
internal static class IngestStepTree
{
    /// <summary>The end of a step that has none: the calendar's.</summary>
    private static readonly long NoEnd = DateTimeOffset.MaxValue.UtcTicks;

    /// <summary>
    /// A deeper level reads as this one (F36). The report is written and drawn by recursion, so a producer that counts a level up and
    /// never down would otherwise take the whole report with it. At 25 the data file also stays within the 64 levels a JSON reader
    /// takes by default.
    /// </summary>
    internal const int DeepestLevel = 25;

    /// <summary>One row of a test's tree: a step or an assertion record.</summary>
    internal sealed class Row
    {
        public required TestRunRecord Record { get; init; }

        /// <summary>The record's place among the test's step and assertion records in the file.</summary>
        public required int FileIndex { get; init; }

        public bool IsAssertion { get; init; }

        /// <summary>A Background row: flagged in the file, or under a Background row (<see cref="FlagBackgroundChildren"/>).</summary>
        public bool Background { get; set; }

        /// <summary>The level as the stack reads it.</summary>
        public int Level { get; init; }

        public Row? Parent { get; set; }
        public List<Row> Children { get; } = [];

        /// <summary>An assertion's step, whether or not the step list shows assertions; null before the first step.</summary>
        public Row? Host { get; set; }

        public int Depth { get; set; }

        /// <summary>The row's place in start order.</summary>
        public int Order { get; set; }

        public int Id { get; set; }
        public long? Start { get; set; }
        public long End { get; set; } = NoEnd;

        /// <summary>The end its own fields give it, or the next step at its level or above: neither trimmed nor cut at its parent's.</summary>
        public long OwnEnd { get; set; } = NoEnd;

        /// <summary>A step that began while a step around it and a sibling of that one both ran: no call is read into it (§6.3 item 2).</summary>
        public bool Unreadable { get; set; }

        public ScenarioStep? Step { get; set; }

        public long? Time => Record.Timestamp?.UtcTicks;

        /// <summary>The top-level row this one is under, or is.</summary>
        public Row Top => Parent?.Top ?? this;

        /// <summary>Whether the row's window holds <paramref name="t"/>, its start included and its end not.</summary>
        public bool RunsAt(long t) => Start <= t && t < End;
    }

    /// <summary>A test's tree.</summary>
    internal sealed class Tree
    {
        public required string TestId { get; init; }

        /// <summary>The tests file draws the bars: windows decide, and the rows carry ids.</summary>
        public required bool Stamps { get; init; }

        public List<Row> BackgroundRoots { get; } = [];
        public List<Row> OwnRoots { get; } = [];

        /// <summary>Every step row, the Background's first, depth first, so siblings come in start order.</summary>
        public List<Row> StepsDepthFirst { get; } = [];

        public Dictionary<TestRunRecord, Row> RowOf { get; } = new(ReferenceEqualityComparer.Instance);

        /// <summary>Two sibling steps' windows share more than an instant (Q12).</summary>
        public bool StepsRanAtOnce { get; set; }

        /// <summary>What the file's order says (<see cref="IngestStepTree.OrderOf"/>).</summary>
        public required FileOrder FileOrder { get; init; }

        /// <summary>The steps at the top level: the Background's and the scenario's own are one family there.</summary>
        public IEnumerable<Row> TopLevel => BackgroundRoots.Concat(OwnRoots).Where(row => !row.IsAssertion);

        /// <summary>The top-level steps that have a time, in start order. Asked once per call, so kept.</summary>
        public Row[] TimedTopLevel => field ??= [.. TopLevel.Where(row => row.Time is not null).OrderBy(row => row.Order)];

        public ScenarioStep[]? Steps { get; set; }
        public ScenarioStep[]? BackgroundSteps { get; set; }

        /// <summary>The own rows that draw no bar where the tests file draws them (<see cref="Scenario.BarlessRows"/>).</summary>
        public List<int> Barless { get; } = [];
    }

    /// <summary>
    /// The trees of every test in <paramref name="current"/> (the attempt each test shows, in file order), but those the Cucumber
    /// messages own. A test whose capture draws its own step bars (<paramref name="barsInCapture"/>) gets the order and the top level
    /// published before #240, no ids and no windows: only its nesting below the first level changes.
    /// </summary>
    public static Dictionary<string, Tree> Build(List<TestRunRecord> current, IReadOnlySet<string> barsInCapture, Func<string, bool>? cucumberOwns)
    {
        var byTest = new Dictionary<string, List<TestRunRecord>>(StringComparer.Ordinal);
        foreach (var record in current)
        {
            if (string.IsNullOrWhiteSpace(record.TestId) || !(record.Is(TestRunRecord.Events.Step) || record.Is(TestRunRecord.Events.Assertion)))
                continue;
            if (cucumberOwns?.Invoke(record.TestId) == true)
                continue;
            if (!byTest.TryGetValue(record.TestId, out var list))
                byTest[record.TestId] = list = [];
            list.Add(record);
        }

        OldestFirst(byTest.Values);
        var fileOrder = OrderOf(byTest.Values);
        var trees = new Dictionary<string, Tree>(StringComparer.Ordinal);
        foreach (var (testId, records) in byTest)
        {
            var stamps = !barsInCapture.Contains(testId);
            trees[testId] = BuildOne(testId, records, stamps, splitBackground: true, mintIds: stamps, fileOrder);
        }

        return trees;
    }

    /// <summary>
    /// One test's tree from its step and assertion records in file order (<see cref="OldestFirst"/>). <paramref name="fileOrder"/> is what
    /// the whole file shows of that order (<see cref="OrderOf"/>), for what the test's own records do not.
    /// </summary>
    public static Tree BuildOne(string testId, IReadOnlyList<TestRunRecord> recordsInFile, bool testsFileRegime, bool splitBackground, bool mintIds,
        FileOrder fileOrder)
    {
        var tree = new Tree { TestId = testId, Stamps = testsFileRegime && mintIds, FileOrder = OrderOf([recordsInFile]).Or(fileOrder) };
        var rows = new List<Row>();
        foreach (var record in recordsInFile)
        {
            var isAssertion = record.Is(TestRunRecord.Events.Assertion);
            if (!isAssertion && !record.Is(TestRunRecord.Events.Step))
                continue;
            rows.Add(new Row
            {
                Record = record,
                FileIndex = rows.Count,
                IsAssertion = isAssertion,
                Background = splitBackground && !isAssertion && record.Background == true,
                // A negative level reads as 0 (Q3).
                Level = isAssertion ? 0 : Math.Clamp(record.Level ?? 0, 0, DeepestLevel),
            });
        }

        var order = testsFileRegime ? StartOrder(rows) : OrderAsPublished(rows);
        for (var i = 0; i < order.Count; i++)
            order[i].Order = i;
        foreach (var row in rows)
            tree.RowOf[row.Record] = row;

        var steps = order.Where(r => !r.IsAssertion).ToList();
        if (testsFileRegime)
            Nest(tree, steps);
        else
        {
            StackAsPublished(steps.Where(r => r.Background), tree.BackgroundRoots);
            StackAsPublished(steps.Where(r => !r.Background), tree.OwnRoots);
        }

        foreach (var row in Walk(tree.BackgroundRoots).Concat(Walk(tree.OwnRoots)))
            tree.StepsDepthFirst.Add(row);

        if (testsFileRegime)
        {
            Windows(steps);
            tree.StepsRanAtOnce = FirstToRunBeside(steps, tree) is not null;
            if (tree.StepsRanAtOnce)
                MarkUnreadable(tree, steps);
        }

        PlaceAssertions(tree, order, byWindow: testsFileRegime);

        if (mintIds)
        {
            // In start order, so ids rise as steps begin, as in-process; from the counter in-process steps use, so never 0 and
            // never a host's own step's.
            foreach (var row in order.Where(r => r.Step is not null || !r.IsAssertion))
                row.Id = StepCollector.NextStepId();
        }

        Materialise(tree, order);
        return tree;
    }

    // ─── 6.1 Start order ───────────

    /// <summary>
    /// Timed steps by (timestamp, level, file order), an assertion after the steps of its instant that are written before it, and an
    /// untimed record right after the record before it in the file, or for a step after the step before it: a file can write all its
    /// assertions first, and then their times say nothing of the step.
    /// </summary>
    private static List<Row> StartOrder(List<Row> inFile)
    {
        var order = inFile.Where(r => r.Time is not null && !r.IsAssertion)
            .OrderBy(r => r.Time!.Value).ThenBy(r => r.Level).ThenBy(r => r.FileIndex)
            .ToList();
        foreach (var assertion in inFile.Where(r => r.Time is not null && r.IsAssertion))
            order.Insert(order.FindLastIndex(r => r.Time < assertion.Time || (r.Time == assertion.Time && r.FileIndex < assertion.FileIndex)) + 1, assertion);

        for (var i = 0; i < inFile.Count; i++)
        {
            if (inFile[i].Time is not null)
                continue;
            var before = inFile[i].IsAssertion ? i - 1 : inFile.FindLastIndex(i, row => !row.IsAssertion && row.FileIndex < i);
            var at = before < 0 ? 0 : order.IndexOf(inFile[before]) + 1;
            while (at < order.Count && order[at] is { IsAssertion: true, Time: null } between && between.FileIndex < i)
                at++;
            order.Insert(at, inFile[i]);
        }

        return order;
    }

    /// <summary>The order before #240: untimed records first, ties in file order.</summary>
    private static List<Row> OrderAsPublished(List<Row> inFile) =>
        inFile.OrderBy(r => r.Time ?? long.MinValue).ThenBy(r => r.FileIndex).ToList();

    // ─── 6.1 The tree ───────────

    /// <summary>
    /// Gives each step the one it ran in (<see cref="ParentOf"/>). The Background's and the scenario's own are read alike, and a step in
    /// a Background step is a Background step too, so the two lists never split one tree: the reference Playwright reporter writes one
    /// nested in a playwright-bdd Background step with no <c>background</c> flag, which otherwise became a row of the scenario's own whose
    /// calls read none (F27).
    /// </summary>
    private static void Nest(Tree tree, List<Row> stepsInStartOrder)
    {
        var windows = OwnWindows(stepsInStartOrder, tree.FileOrder.StepsAsTheyEnd);
        var placed = new List<Row>();
        foreach (var row in stepsInStartOrder)
        {
            if (ParentOf(row, placed, windows, tree.FileOrder.StepsAsTheyEnd) is { } parent)
            {
                row.Background = parent.Background;
                Attach(row, parent);
            }
            else
            {
                (row.Background ? tree.BackgroundRoots : tree.OwnRoots).Add(row);
            }

            placed.Add(row);
        }
    }

    /// <summary>
    /// The step a row ran in, of those <paramref name="placed"/> so far, each of which began no later. Time says which steps may have
    /// been running when it began, up to a millisecond past the end each is written with: the last thing a step does can begin in the
    /// millisecond the step ends in (F43), and a duration rounded down ends the step up to one early (F46). Where that leaves several, as in
    /// the millisecond one ended and the next began in, the file's order names one: the nearest before the row, or where steps are
    /// written as they end the nearest after it (F42), at the level above or, where a level jumps, the nearest above that (Q2).
    /// </summary>
    private static Row? ParentOf(Row row, List<Row> placed, Dictionary<Row, Window> windows, bool writtenAsTheyEnd)
    {
        if (row.Level == 0)
            return null;
        if (row.Time is not { } t)
        {
            // The file alone says where it ran: in the step before it there, or in one around that.
            var above = placed.Where(Seen).Where(step => step.FileIndex < row.FileIndex).MaxBy(step => step.FileIndex);
            while (above is not null && above.Level >= row.Level)
                above = above.Parent;
            return above;
        }

        // With none where the file writes a step's parent, it is the last that ran, wherever that is written, or that began.
        if (Nearest(_ => true) is not { } written)
            return placed.FindLast(step => Above(step) && MayRun(step)) ?? placed.FindLast(Above);
        // Where what may have run is further up than the one its place says, its level says so too: that one, though it was over.
        if (Nearest(step => step.Time is null || MayRun(step)) is not { } ran || ran.Level < written.Level)
            return written;
        // One written between, further up or with no time, does not hide a deeper one that surely ran, nor one no surer than itself, but
        // where the file has it begin after that one had ended.
        return Nearest(step => ran.Time is null ? step.Level >= ran.Level && Runs(step)
            : step.Level > ran.Level && (Runs(step) || (!Runs(ran) && MayRun(step) && (writtenAsTheyEnd || windows[step].End > ran.Time)))) ?? ran;

        bool Runs(Row step) => windows.GetValueOrDefault(step).RunsAt(t);
        bool MayRun(Row step) => row.Time is { } began && step.Time is not null && windows[step].MayRunAt(began);
        // A row of the scenario's own goes under a Background step only where that may have been running, and a Background one under no other.
        bool Seen(Row step) => row.Background ? step.Background : !step.Background || step.Time is null || row.Time is null || MayRun(step);
        bool Above(Row step) => step.Level < row.Level && Seen(step);
        Row? Nearest(Func<Row, bool> which)
        {
            Row? nearest = null;
            foreach (var step in placed)
                if ((writtenAsTheyEnd ? step.FileIndex > row.FileIndex : step.FileIndex < row.FileIndex) && Above(step)
                    && (nearest is null || Math.Abs(step.FileIndex - row.FileIndex) < Math.Abs(nearest.FileIndex - row.FileIndex)) && which(step))
                    nearest = step;
            return nearest;
        }
    }

    /// <summary>
    /// What the order of a tests file's records says, as votes. One producer writes a file, so its tests vote together, and a test's own
    /// come first: two producers' files can be put together, and one odd test turns no other.
    /// </summary>
    /// <param name="Steps">
    /// Above 0, it writes steps as they end, a step's sub-steps before it, and below 0 each step after the one it ran in. A sub-step votes
    /// where it began inside a step one level up and all that may have run there are written on the one side of it, or where no step
    /// above it at all is written on the other.
    /// </param>
    /// <param name="Assertions">
    /// Above 0, it writes each assertion where it was made among the steps, and below 0 after them. One written after one step and before
    /// another that had begun by then votes for the first, and one whose last step before it began later for the second. One that
    /// stands between two steps in the order of their times votes for neither: a file sorted by time has it there too.
    /// </param>
    internal readonly record struct FileOrder(int Steps, int Assertions)
    {
        public bool StepsAsTheyEnd => Steps > 0;

        /// <summary>What is written after an assertion had not begun when it was made.</summary>
        public bool AssertionsInPlace => Steps <= 0 && Assertions > 0;

        public FileOrder Or(FileOrder other) => new(Steps != 0 ? Steps : other.Steps, Assertions != 0 ? Assertions : other.Assertions);
    }

    /// <summary>The votes of every test in a file (<see cref="FileOrder"/>).</summary>
    internal static FileOrder OrderOf(IReadOnlyCollection<IReadOnlyList<TestRunRecord>> tests)
    {
        var (asTheyEnd, inPlace) = (0, 0);
        foreach (var test in tests)
        {
            var steps = new List<(int Index, int Level, long Start, long End)>();
            for (var i = 0; i < test.Count; i++)
                if (test[i] is { Timestamp: { } start } step && step.Is(TestRunRecord.Events.Step))
                    steps.Add((i, LevelOf(step), start.UtcTicks, step.DurationMs is >= 0 and var ms ? IngestTime.EndOf(start, ms).UtcTicks : NoEnd));

            foreach (var sub in steps.Where(step => step.Level > 0))
            {
                bool before = false, after = false, inside = false, anyBefore = false, anyAfter = false;
                foreach (var up in steps)
                {
                    if (up.Level >= sub.Level || up.Start > sub.Start || sub.Start - TimeSpan.TicksPerMillisecond > up.End)
                        continue;
                    anyBefore |= up.Index < sub.Index;
                    anyAfter |= up.Index > sub.Index;
                    if (up.Level != sub.Level - 1)
                        continue;
                    before |= up.Index < sub.Index;
                    after |= up.Index > sub.Index;
                    inside |= up.Start < sub.Start && sub.Start < up.End;
                }

                bool NoneAbove(int from, int to) => !test.Skip(from).Take(to - from).Any(record => record.Is(TestRunRecord.Events.Step) && LevelOf(record) < sub.Level);
                if (anyAfter && NoneAbove(0, sub.Index))
                    asTheyEnd++;
                else if (anyBefore && NoneAbove(sub.Index + 1, test.Count))
                    asTheyEnd--;
                else if (inside && before != after)
                    asTheyEnd += after ? 1 : -1;
            }

            for (var i = 0; i < test.Count && steps.Count > 0; i++)
            {
                if (test[i] is not { Timestamp: { } at } assertion || !assertion.Is(TestRunRecord.Events.Assertion) || steps[0].Index > i)
                    continue;
                bool HadBegun((int Index, int Level, long Start, long End) step) => IngestTime.AsFineAs(at.UtcTicks, step.Start) <= at.UtcTicks;
                if (!HadBegun(steps.FindLast(step => step.Index < i)))
                    inPlace--;
                else if (steps.Exists(step => step.Index > i && HadBegun(step)))
                    inPlace++;
            }
        }

        return new FileOrder(asTheyEnd, inPlace);

        static int LevelOf(TestRunRecord step) => Math.Max(step.Level ?? 0, 0);
    }

    /// <summary>
    /// Puts each test's records in the order they were made, where the file has them newest first, as a log store can return them: sorted
    /// by time, and what shares an instant as the file has it. It has them so where more top-level steps are written after one that began
    /// once they had ended than before it, which no order of a step's sub-steps, or of steps that ran at once, brings about.
    /// </summary>
    internal static void OldestFirst(IReadOnlyCollection<List<TestRunRecord>> tests)
    {
        var newestFirst = 0;
        foreach (var test in tests)
        {
            (DateTimeOffset Start, DateTimeOffset End)? before = null;
            foreach (var step in test)
            {
                if (step is not { Timestamp: { } start, Level: null or <= 0, DurationMs: >= 0 and var ms } || !step.Is(TestRunRecord.Events.Step))
                    continue;
                // Each is over as the other begins where both are of 0 ms, in one instant, which says nothing.
                var end = IngestTime.EndOf(start, ms);
                if (before is { } last)
                    newestFirst += (end <= last.Start ? 1 : 0) - (last.End <= start ? 1 : 0);
                before = (start, end);
            }
        }

        foreach (var test in newestFirst > 0 ? tests : [])
        {
            // One with no time stays after the one it follows.
            var at = DateTimeOffset.MinValue;
            var times = test.ConvertAll(record => at = record.Timestamp ?? at);
            TestRunRecord[] sorted = [.. test.Select((record, i) => (record, i)).OrderBy(x => times[x.i]).Select(x => x.record)];
            test.Clear();
            test.AddRange(sorted);
        }
    }

    /// <summary>A step's window as written, from its fields and the steps after it alone, never trimmed and never cut at a parent's end.</summary>
    /// <param name="EndKnown">False where a step with no <c>durationMs</c> runs to one with no time: nothing says when it ended.</param>
    private readonly record struct Window(long Start, long End, bool EndKnown)
    {
        public bool RunsAt(long t) => EndKnown && Start <= t && t < End;
        public bool MayRunAt(long t) => Start <= t && (!EndKnown || t <= End + TimeSpan.TicksPerMillisecond);
    }

    /// <summary>
    /// Each timed step's own window, which chooses the parent. One with no <c>durationMs</c> runs to the next step at its level or above,
    /// which one further up of its own instant is too where it is written after it, unless steps are written as they end: there that is
    /// the step it ran in.
    /// </summary>
    private static Dictionary<Row, Window> OwnWindows(List<Row> stepsInStartOrder, bool writtenAsTheyEnd)
    {
        var windows = new Dictionary<Row, Window>(ReferenceEqualityComparer.Instance);
        for (var i = 0; i < stepsInStartOrder.Count; i++)
        {
            var step = stepsInStartOrder[i];
            if (step.Time is not { } start)
                continue;
            var later = stepsInStartOrder.Where((next, at) => next.Level <= step.Level
                && (at > i || (at < i && !writtenAsTheyEnd && next.Time == start && next.FileIndex > step.FileIndex))).ToList();
            step.OwnEnd = EndOf(step, later.Where(next => next.Time is not null));
            windows[step] = new Window(start, step.OwnEnd, EndKnown: step.Record.DurationMs is not null || later.FirstOrDefault() is not { Time: null });
        }

        return windows;
    }

    /// <summary>
    /// The top level as it was before #240 (any level above 0 under the last root, any other step a root), with the stack inside the
    /// current root only, so a step at level 2 or deeper goes under its level-1 step and no top-level row changes.
    /// </summary>
    private static void StackAsPublished(IEnumerable<Row> steps, List<Row> roots)
    {
        var stack = new List<Row>();
        foreach (var row in steps)
        {
            var nested = (row.Record.Level ?? 0) > 0;
            if (!nested || stack.Count == 0)
            {
                roots.Add(row);
                stack.Clear();
                stack.Add(row);
                continue;
            }

            while (stack.Count > 1 && stack[^1].Level >= row.Level)
                stack.RemoveAt(stack.Count - 1);
            Attach(row, stack[^1]);
            stack.Add(row);
        }
    }

    private static void Attach(Row row, Row parent)
    {
        row.Parent = parent;
        row.Depth = parent.Depth + 1;
        parent.Children.Add(row);
    }

    private static IEnumerable<Row> Walk(List<Row> rows)
    {
        foreach (var row in rows)
        {
            if (row.IsAssertion)
                continue;
            yield return row;
            foreach (var child in Walk(row.Children))
                yield return child;
        }
    }

    // ─── 6.3 Windows ───────────

    /// <summary>
    /// A step's window opens at its timestamp and ends where its fields say (<see cref="EndOf"/>), up to a
    /// millisecond of rounding, and no later than its parent.
    /// </summary>
    private static void Windows(List<Row> stepsInStartOrder)
    {
        var timed = stepsInStartOrder.Where(s => s.Time is not null).ToList();
        for (var i = 0; i < timed.Count; i++)
        {
            var step = timed[i];
            var later = timed.Skip(i + 1).Where(next => next.Depth <= step.Depth);
            step.Start = step.Time;
            step.End = Trim(EndOf(step, later), later);
            if (step.Parent is { Start: not null } parent)
                step.End = Math.Min(step.End, parent.End);
        }
    }

    /// <summary>
    /// Where a step's own fields end it: timestamp + <c>durationMs</c>, which for 0 is its one instant. With no <c>durationMs</c>, or one
    /// that measures nothing (<see cref="IngestTime.Duration"/>, F40), the start of the first of <paramref name="later"/>, the steps after
    /// it at its depth or above, or no end.
    /// </summary>
    private static long EndOf(Row step, IEnumerable<Row> later) =>
        IngestTime.Duration(step.Record.DurationMs) is null ? later.FirstOrDefault()?.Time ?? NoEnd
            : IngestTime.EndOf(step.Record.Timestamp!.Value, step.Record.DurationMs!.Value).UtcTicks;

    /// <summary>
    /// An end up to 1 ms past the start of a later step at its depth or above is that start (F29). A time and a duration are rounded to
    /// the millisecond apart, which makes that much overlap out of steps that ran one after the other, and no more.
    /// </summary>
    private static long Trim(long end, IEnumerable<Row> later)
    {
        foreach (var next in later)
        {
            var start = next.Time!.Value;
            if (start >= end)
                break;
            if (end - start <= TimeSpan.TicksPerMillisecond)
                return start;
        }

        return end;
    }

    /// <summary>
    /// The shallowest step that began before an earlier sibling had ended, so ran at once with it; null when none did. The steps come
    /// with siblings in start order, so one pass finds it.
    /// </summary>
    private static Row? FirstToRunBeside(IEnumerable<Row> steps, Tree tree)
    {
        Row? found = null;
        var lastEnd = new Dictionary<object, long>(ReferenceEqualityComparer.Instance);
        foreach (var step in steps.Where(s => s.Start is not null))
        {
            var family = step.Parent ?? (object)tree;
            var before = lastEnd.GetValueOrDefault(family, long.MinValue);
            if (before > step.Start && step.End > step.Start && (found is null || step.Depth < found.Depth))
                found = step;
            // None is shallower, and every call of a test whose top-level steps overlap asks.
            if (found is { Depth: 0 })
                break;
            lastEnd[family] = Math.Max(before, step.End);
        }

        return found;
    }

    /// <summary>
    /// A step that began while a step around it and a sibling of that one both ran, and anything under it, takes no call: which of the
    /// two it ran in is the file's word alone (6.1), and a call there reads the step they share.
    /// </summary>
    private static void MarkUnreadable(Tree tree, List<Row> steps)
    {
        foreach (var step in steps.Where(s => s.Start is not null))
        {
            step.Unreadable = step.Parent is { Unreadable: true };
            for (var above = step.Parent; above is not null && !step.Unreadable; above = above.Parent)
                step.Unreadable = above.RunsAt(step.Start!.Value)
                                  && (above.Parent?.Children ?? tree.TopLevel).Any(sibling => !ReferenceEquals(sibling, above) && sibling.RunsAt(step.Start!.Value));
        }
    }

    // ─── 6.3 The step a time reads ───────────

    /// <summary>
    /// The row a time reads, and whether any window decided it: of the windows that hold it, the latest-started, the deeper on
    /// equal starts; where two siblings that hold it ran at once, their nearest readable parent, or none at the top level.
    /// <paramref name="answered"/> is when a call made then was answered, null for one that was not. For an
    /// <paramref name="assertion"/> a step counts only where it had begun (<see cref="MayHaveBegun"/>), and none that was over within the
    /// instant: where that is the assertion's, the file's order has said so (<see cref="HostAt"/>).
    /// </summary>
    private static (Row? Row, bool Decided) Choose(Tree tree, long t, long? answered = null, Row? assertion = null)
    {
        var held = new List<Row>();
        foreach (var step in tree.StepsDepthFirst)
        {
            if (step.Start is not { } start)
                continue;
            // As fine as the call was written (F35).
            var (from, to) = (IngestTime.AsFineAs(t, start), IngestTime.AsFineAs(t, step.End));
            if (assertion is not null && (to <= from || !MayHaveBegun(tree, step, assertion)))
                continue;
            // A step over within an instant holds only what was answered in it, as a step awaits its calls (F33).
            var instant = step.Record.DurationMs == 0 || (from == to && start != step.End);
            if (instant ? from == t && !(answered >= t + TimeSpan.TicksPerMillisecond) : from <= t && t < to)
                held.Add(step);
        }

        if (FirstToRunBeside(held, tree) is { } beside)
        {
            var shared = beside.Parent;
            while (shared is { Unreadable: true })
                shared = shared.Parent;
            return (shared, true);
        }

        var best = held.Where(step => !step.Unreadable).OrderBy(step => step.Start).ThenBy(step => step.Depth).ThenBy(step => step.Order).LastOrDefault();
        return (KnownToRun(best), best is not null);
    }

    /// <summary>
    /// Whether a step that began by an assertion's time can have begun before the assertion was made. Where the file writes assertions as
    /// they are made, one written before the assertion had, and one after it had not: it began in the same instant, or it is a step of
    /// another branch, written after all of this one's. (In a flat file that says nothing, as each step may be written as it ends.)
    /// Elsewhere nothing says so of one that began in the instant: a nested one is left out, as the step around both is no wrong
    /// answer, and one at the top level is taken by the time alone.
    /// </summary>
    private static bool MayHaveBegun(Tree tree, Row step, Row assertion) => tree.FileOrder.AssertionsInPlace
        ? step.FileIndex < assertion.FileIndex || (tree.FileOrder.Steps == 0 && !BeganAt(step, assertion.Time!.Value))
        : step.Parent is null || !BeganAt(step, assertion.Time!.Value);

    /// <summary>Whether a step began in the instant <paramref name="t"/>, as fine as both were written.</summary>
    private static bool BeganAt(Row step, long t) => step.Start is { } start && AsFine(step, t, start) == t;

    /// <summary>
    /// An edge of a step written more finely than in whole milliseconds, beside a time written in them (<see cref="IngestTime.AsFineAs"/>).
    /// A step written in them itself keeps the end its duration gives it, which can be finer.
    /// </summary>
    private static long AsFine(Row step, long t, long edge) => step.Start % TimeSpan.TicksPerMillisecond == 0 ? edge : IngestTime.AsFineAs(t, edge);

    /// <summary>A nested step with no durationMs may have ended by then, so nothing says it was the one: the step above it (F34, Q16).</summary>
    private static Row? KnownToRun(Row? step)
    {
        while (step is { Parent: { } above, Record.DurationMs: null })
            step = above;
        return step;
    }

    /// <summary>
    /// The step of a call judged at <paramref name="t"/>: its window's, else the last top-level row that started before it. There is
    /// none before any, nor after a Background row that an untimed step of the scenario's own follows, as the call may be that step's.
    /// </summary>
    private static Row? StepAt(Tree tree, long t, long? answered)
    {
        var (row, decided) = Choose(tree, t, answered);
        if (decided)
            return row;

        var above = tree.TopLevel.Where(root => root.Time is { } at && IngestTime.AsFineAs(t, at) <= t).OrderBy(root => root.Time).ThenBy(root => root.Order).LastOrDefault();
        return above is { Background: true } && tree.OwnRoots.FirstOrDefault(own => !own.IsAssertion) is { Time: null } ? null : above;
    }

    // ─── Q4 Assertions ───────────

    /// <summary>
    /// Where an assertion goes in an instant that a step ended in, the outermost one that did (F43). It is most often the last thing a
    /// step did, but the next step can have begun in the same millisecond. So it goes where both would put it: under the step around them,
    /// or at the top level under the step that ended. Where a step of another branch ended then too, it goes under the step around them
    /// all, and at the top level, or beside one that ran on there, under none. Where a step began in the instant, the last that ended less than
    /// a millisecond before it ended then: a start cut to its millisecond and a duration that is not say so of it (F46).
    /// </summary>
    private static (bool Ended, Row? Host) EndedAt(Tree tree, Row assertion, long t)
    {
        var from = tree.StepsDepthFirst.Exists(step => BeganAt(step, t)) ? t - TimeSpan.TicksPerMillisecond + 1 : t;
        var over = tree.StepsDepthFirst.Where(step => EndIn(step) is not null && MayHaveBegun(tree, step, assertion)).ToList();
        if (over.Count == 0)
            return (false, null);

        var last = over.Max(EndIn);
        var ended = over.Where(step => EndIn(step) == last && !(step.Parent is { } parent && over.Contains(parent) && EndIn(parent) == last)).ToList();
        var around = ended[0].Parent;
        while (around is not null && !ended.TrueForAll(step => Under(step, around)))
            around = around.Parent;
        var alone = ended.Count == 1 && !tree.TopLevel.Any(step => step.Start < t && AsFine(step, t, step.End) > t && !BeganAt(step, t) && MayHaveBegun(tree, step, assertion));
        return (true, around ?? (alone ? ended[0] : null));

        // One that began in the instant ended in it by its own end alone: a parent that was over by then ends no step that began after it.
        long? EndIn(Row step) => BeganAt(step, t) ? IngestTime.AsFineAs(t, step.OwnEnd) <= t ? t : null
            : step.Start < t && AsFine(step, t, step.End) is var end && from <= end && end <= t ? end : null;
        bool Under(Row step, Row above) => step.Parent is { } parent && (ReferenceEquals(parent, above) || Under(parent, above));
    }

    /// <summary>
    /// The step that began in the instant <paramref name="t"/>, where the file's order says that it had begun when the assertion was made:
    /// the nearest written before the assertion. Where steps are written as they end, what is written before the assertion had ended, so
    /// it is the nearest written after it, unless a step that began earlier is written after it too. Null where the order says nothing,
    /// as where the assertions are written before the steps, as the reference reporter writes them, or after. A nested step is named
    /// only where the file is known to write assertions as they are made, as the wrong one would be a wrong step where the step around both
    /// is not.
    /// </summary>
    private static Row? BegunBy(Tree tree, Row assertion, long t)
    {
        var began = tree.StepsDepthFirst.Where(step => BeganAt(step, t));
        if (!tree.FileOrder.StepsAsTheyEnd)
            return began.Where(step => step.FileIndex < assertion.FileIndex
                    && (step.Parent is null ? tree.FileOrder.Assertions >= 0 : tree.FileOrder.AssertionsInPlace && IngestTime.AsFineAs(t, step.End) > t))
                .MaxBy(step => step.FileIndex);
        return tree.TopLevel.Any(step => step.Start < t && step.End >= t - TimeSpan.TicksPerMillisecond && step.FileIndex > assertion.FileIndex)
            ? null
            : began.Where(step => step.Parent is null && step.FileIndex > assertion.FileIndex).MinBy(step => step.FileIndex);
    }

    /// <summary>
    /// The step of an assertion made at <paramref name="t"/>: the one a call made then would read, but in an instant that steps share the
    /// one the file's order says had begun (<see cref="BegunBy"/>), or where it says nothing the one that ended (<see cref="EndedAt"/>).
    /// Null when none ran, or several did.
    /// </summary>
    private static Row? HostAt(Tree tree, Row assertion, long t)
    {
        var begun = BegunBy(tree, assertion, t);
        if (begun is { Unreadable: false }
            && (begun.End <= t || !(begun.Parent?.Children ?? tree.TopLevel).Any(beside => !ReferenceEquals(beside, begun) && beside.RunsAt(t) && MayHaveBegun(tree, beside, assertion))))
            return KnownToRun(begun);
        // One that began beside another leaves which of them it was open, but it was not the step that had ended before them.
        return begun is null && EndedAt(tree, assertion, t) is (true, var host) ? host : Choose(tree, t, assertion: assertion).Row;
    }

    /// <summary>
    /// The last top-level step of the scenario's own before an assertion that had begun by then: not one that was skipped, nor one that the
    /// file's order says had not. Where the capture draws the bars, any before it, as before #240.
    /// </summary>
    private static Row? LastBefore(Tree tree, List<Row> order, int at, bool asPublished)
    {
        var assertion = order[at];
        // Written after a step, so among the steps, where one with no time is written after what came before it.
        var among = order.Exists(step => !step.IsAssertion && step.FileIndex < assertion.FileIndex);
        var branchesInPlace = tree.FileOrder is { AssertionsInPlace: true, Steps: < 0 };
        for (var i = at - 1; i >= 0; i--)
            if (order[i] is { IsAssertion: false, Parent: null, Background: false } step && (asPublished || !(NeverRan(step) || HadNotBegun(step))))
                return step;
        return null;

        static bool NeverRan(Row step) => step.Time is null && step.Record.Status is { } status
            && FeatureSynthesizer.MapStatus(status) is ExecutionResult.Skipped or ExecutionResult.SkippedAfterFailure or ExecutionResult.Bypassed;
        bool HadNotBegun(Row step) => step.FileIndex > assertion.FileIndex && (step.Time is null ? among : step.Time == assertion.Time || branchesInPlace);
    }

    /// <summary>
    /// Gives each assertion its step (<see cref="HostAt"/>), and with none running, or several at once, the last top-level step before it
    /// (<see cref="LastBefore"/>).
    /// </summary>
    private static void PlaceAssertions(Tree tree, List<Row> order, bool byWindow)
    {
        for (var i = 0; i < order.Count; i++)
        {
            var row = order[i];
            if (row.IsAssertion)
                row.Host = (byWindow && row.Time is { } t ? HostAt(tree, row, t) : null) ?? LastBefore(tree, order, i, asPublished: !byWindow);
        }

        if (!StepCollector.Options.IncludeTrackedAssertionsInStepList)
            return;

        // After every one has its step: an assertion is no step, and no other's.
        foreach (var assertion in order.Where(row => row.IsAssertion))
        {
            assertion.Step = FeatureSynthesizer.BuildAssertionStep(assertion.Record);
            if (assertion.Host is { } host)
                Attach(assertion, host);
            else
                tree.OwnRoots.Add(assertion);
        }

        tree.OwnRoots.Sort((a, b) => a.Order.CompareTo(b.Order));
        foreach (var row in Walk(tree.BackgroundRoots).Concat(Walk(tree.OwnRoots)))
            row.Children.Sort((a, b) => a.Order.CompareTo(b.Order));
    }

    // ─── The rows the report lists ───────────

    private static void Materialise(Tree tree, List<Row> order)
    {
        foreach (var row in order)
        {
            if (row.IsAssertion && row.Step is null)
                continue;
            var step = row.IsAssertion ? row.Step! : FeatureSynthesizer.BuildStep(row.Record);
            row.Step = row.Id != 0 ? step with { CollectedId = row.Id } : step;
        }

        // Children first, so a parent's SubSteps holds its children's final steps.
        foreach (var row in order.OrderByDescending(r => r.Depth))
        {
            var children = row.Children.Where(c => c.Step is not null).Select(c => c.Step!).ToArray();
            if (children.Length > 0)
                row.Step!.SubSteps = children;
        }

        tree.BackgroundSteps = tree.BackgroundRoots.Count == 0 ? null : [.. tree.BackgroundRoots.Select(r => r.Step!)];
        var own = tree.OwnRoots.Where(r => r.Step is not null).ToList();
        tree.Steps = own.Count == 0 ? null : [.. own.Select(r => r.Step!)];
        for (var i = 0; i < own.Count; i++)
            if (own[i].IsAssertion || !own[i].Record.IsDiagramMarker)
                tree.Barless.Add(i);
    }

    /// <summary>The tests two of whose sibling steps ran at once (Q12), in the order their trees were built.</summary>
    public static string[] TestsWithStepsAtOnce(IReadOnlyDictionary<string, Tree> trees) =>
        [.. trees.Values.Where(tree => tree.StepsRanAtOnce).Select(tree => tree.TestId)];

    // ─── 6.3 Stamping the calls ───────────

    /// <summary>
    /// A bar or a note the tests file draws, with its place among the test's top-level steps (<see cref="InteractionRecord.Place"/>), below the
    /// bar of its own (<see cref="InteractionRecord.BelowBar"/>). A bar names its row by id, never by its text.
    /// </summary>
    public static InteractionRecord Placed(InteractionRecord marker, TestRunRecord record, IReadOnlyDictionary<string, Tree> trees)
    {
        if (!trees.TryGetValue(record.TestId!, out var tree) || !tree.Stamps || !tree.RowOf.TryGetValue(record, out var row))
            return marker;
        var top = (row.IsAssertion ? row.Host : row)?.Top;
        return marker with { Place = top?.Order ?? BeforeAnyStep, IngestStep = row.IsAssertion ? null : row.Id, BelowBar = BarBelowWhich(top, row.Time!.Value) };
    }

    /// <summary>The start of the top-level step of what was written at <paramref name="t"/>, where that is before it only because it was written in whole milliseconds (F35).</summary>
    private static DateTimeOffset? BarBelowWhich(Row? top, long t) => top?.Start is { } began && began > t ? new DateTimeOffset(began, TimeSpan.Zero) : null;

    /// <summary>The place of what comes before the first step.</summary>
    private const int BeforeAnyStep = -1;

    /// <summary>The place of the last top-level step that had begun by <paramref name="t"/>.</summary>
    private static int LastBegun(Tree tree, long t)
    {
        var (steps, from, to) = (tree.TimedTopLevel, 0, tree.TimedTopLevel.Length);
        while (from < to)
        {
            var middle = (from + to) / 2;
            (from, to) = steps[middle].Time <= t ? (middle + 1, to) : (from, middle);
        }

        return from == 0 ? BeforeAnyStep : steps[from - 1].Order;
    }

    /// <summary>
    /// Stamps every call of a test whose tests file draws the bars with the step its window gives it, judged at the earliest
    /// timestamp of its pair, paired as the resolver pairs them: in listing order, a response with the latest earlier request
    /// of the same id. A call with no timestamp at all gets no stamp. Each record is also given its place among the test's
    /// top-level steps, which orders what shares an instant when it is drawn.
    /// </summary>
    public static void StampCalls(List<InteractionRecord> records, IReadOnlyDictionary<string, Tree> trees)
    {
        // A marker that is no step's bar or note: the Setup boundary comes after the bar of its instant, as in-process, and one of the
        // capture's own before it, where it was drawn before #240, as no file's order says whose it is.
        for (var i = 0; i < records.Count; i++)
            if (records[i] is { IsMarker: true, Place: null, Timestamp: { } at } marker && trees.TryGetValue(marker.TestId, out var its) && its.Stamps)
                records[i] = marker with { Place = LastBegun(its, marker.ResolvedMarkerKind == DiagramMarkerKind.Phase ? at.UtcTicks : at.UtcTicks - 1) };

        var listing = records
            .Select((record, index) => (Record: record, Index: index))
            .Where(x => !x.Record.IsMarker && trees.TryGetValue(x.Record.TestId, out var tree) && tree.Stamps)
            .OrderBy(x => x.Record.Timestamp ?? DateTimeOffset.MinValue)
            .ThenBy(x => x.Index);

        foreach (var test in listing.GroupBy(x => x.Record.TestId, StringComparer.Ordinal))
        {
            var tree = trees[test.Key];
            var units = new List<List<int>>();
            var requestAt = new Dictionary<Guid, List<int>>();
            foreach (var (record, index) in test)
            {
                var key = record.PairKey;
                var isResponse = string.Equals(record.Type, "Response", StringComparison.OrdinalIgnoreCase);
                if (isResponse && requestAt.TryGetValue(key, out var unit))
                {
                    unit.Add(index);
                    continue;
                }

                unit = [index];
                units.Add(unit);
                if (!isResponse)
                    requestAt[key] = unit;
            }

            foreach (var unit in units)
            {
                var times = unit.Select(i => records[i].Timestamp).Where(t => t is not null).Select(t => t!.Value.UtcTicks).ToList();
                if (times.Count == 0)
                    continue;
                // A request with the only time, a user action's for one, says when it was answered by its durationMs.
                var answered = times.Count > 1 ? times.Max()
                    : records[unit[0]] is { Timestamp: { } asked, DurationMs: > 0 and var ms } ? IngestTime.EndOf(asked, ms).UtcTicks : (long?)null;
                var step = StepAt(tree, times.Min(), answered);
                var bar = BarBelowWhich(step?.Top, times.Min());
                foreach (var i in unit)
                    records[i] = records[i] with { IngestStep = step?.Id ?? 0, BelowBar = records[i].Timestamp < bar ? bar : null, Place = step?.Top.Order ?? LastBegun(tree, times.Min()) };
            }
        }
    }
}
