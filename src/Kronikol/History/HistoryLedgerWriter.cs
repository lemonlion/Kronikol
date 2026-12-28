using System.Text;

namespace Kronikol.History;

/// <summary>How an append ended.</summary>
public enum HistoryAppendOutcome
{
    /// <summary>The run line (and its roster, if new) was written and flushed.</summary>
    Appended,

    /// <summary>A run with the same suite and id is already in the file; nothing was written (§6.5).</summary>
    Duplicate,

    /// <summary>
    /// A run with the same suite and id was already in the file from an EARLIER attempt of the same run,
    /// and this attempt was overlaid on its line (<see cref="HistoryLedgerWriter.Amend"/>).
    /// </summary>
    Amended,

    /// <summary>The file declares a version this build does not write; nothing was written (§3.5).</summary>
    UnsupportedVersion,

    /// <summary>The lock could not be won within the budget; nothing was written, and the caller keeps the fragment (§6.5).</summary>
    LockTimeout,

    /// <summary>The write failed for another reason, named in the message.</summary>
    Failed
}

/// <summary>The result of an append.</summary>
/// <param name="Outcome">How it ended.</param>
/// <param name="Message">What to tell a person, when it did not simply succeed.</param>
/// <param name="Attempts">How many lock attempts it took.</param>
public sealed record HistoryAppendResult(HistoryAppendOutcome Outcome, string? Message, int Attempts);

/// <summary>What a prune or compact did.</summary>
/// <param name="RunsKept">Run lines that survived.</param>
/// <param name="RunsDropped">Run lines outside the window that were removed.</param>
/// <param name="RostersDropped">Rosters no surviving run referenced.</param>
/// <param name="Version">The format version the file now declares.</param>
/// <param name="ShapesDropped">Shapes lists no surviving run referenced.</param>
public sealed record HistoryRewriteResult(int RunsKept, int RunsDropped, int RostersDropped, int Version, int ShapesDropped = 0);

/// <summary>
/// Appends to a ledger under an exclusive lock.
///
/// <para><b>The lock is the mechanism, not decoration.</b> Measured on NTFS, overlayfs and ext4: a plain
/// append from thirty-two processes silently loses a third to two-thirds of its lines, because each seeks
/// to a stale end offset and overwrites the others, and believes it succeeded. <c>FileShare.None</c> with a
/// jittered retry kept 320 of 320 everywhere. Starvation is detectable — a writer that exhausts its budget
/// says so — which is what makes "keep the fragment, diagnose, let the next run fold it" safe (§6.5).</para>
///
/// <para><b>What happens under the lock.</b> An empty file gets a header. A file whose header declares a
/// newer version is left exactly as it is: an older line in a newer file is a file neither version reads
/// correctly, and no later diagnostic would catch it. Otherwise the existing lines are peeked for the run's
/// (suite, id) and the roster's hash, the roster line is written only when new, the run line always, and
/// both are flushed to disk before the lock is released.</para>
/// </summary>
public static class HistoryLedgerWriter
{
    /// <summary>Appends one run to the ledger at <paramref name="path"/>, creating the file and its directory when absent.</summary>
    public static HistoryAppendResult Append(string path, HistoryRoster roster, HistoryRun run, string generator, HistoryLockBudget? budget = null,
        HistoryShapes? shapes = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(roster);
        ArgumentNullException.ThrowIfNull(run);
        budget ??= HistoryLockBudget.Default;

        if (!string.Equals(roster.Hash, run.RosterHash, StringComparison.Ordinal))
            throw new ArgumentException("The run does not reference the roster it was given.", nameof(run));
        if (run.ShapesHash is { } shapesHash && shapes is not null && !string.Equals(shapes.Hash, shapesHash, StringComparison.Ordinal))
            throw new ArgumentException("The run references a different shapes list from the one it was given.", nameof(shapes));
        // A caller with no list to give (an older caller, a run rebuilt from a report) writes a line without
        // the references: the hash and the call sets are only meaningful beside the list they index into.
        if (shapes is null && (run.ShapesHash is not null || run.CallSets is not null))
            run = run with { ShapesHash = null, CallSets = null };

        var attempts = 0;
        try
        {
            var directory = Path.GetDirectoryName(Path.GetFullPath(path));
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);

            return HistoryLock.Retry(budget, () =>
            {
                attempts++;
                using var stream = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
                return AppendLocked(stream, path, roster, run, generator, attempts, shapes);
            });
        }
        catch (HistoryLockTimeoutException exception)
        {
            return new HistoryAppendResult(HistoryAppendOutcome.LockTimeout,
                $"the ledger at {path} stayed locked by another writer for {exception.Attempts} attempts; the run's fragment is kept and the next run folds it",
                exception.Attempts);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return new HistoryAppendResult(HistoryAppendOutcome.Failed, $"could not append to the ledger at {path}: {exception.Message}", attempts);
        }
    }

    /// <summary>
    /// Appends a run, or - when the ledger already holds a line for its suite and id, written EARLIER than
    /// this run ended - overlays this run on that line as a later attempt of the same run and replaces the
    /// line (plans/EVIDENCE_SURVIVES_A_RERUN_PLAN.md §6.3). For the job that appends to the ledger itself
    /// under a retry extension: the retry is a new process with the same CI run id, <see cref="Append"/>
    /// calls its line a <see cref="HistoryAppendOutcome.Duplicate"/>, and the ledger keeps attempt 1's
    /// failure for a job that went green.
    ///
    /// <para>The one rewrite a test run performs, and a narrow one: only the run's OWN line changes, in
    /// place, under the writer's lock, and every other line keeps its bytes and its order - so the file is
    /// still append-only to everybody but the run amending itself. A line whose <c>at</c> is not earlier
    /// than the run's is the same attempt written twice, and stays a duplicate.</para>
    /// </summary>
    public static HistoryAppendResult Amend(string path, HistoryRoster roster, HistoryRun run, string generator, HistoryLockBudget? budget = null, HistoryShapes? shapes = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(roster);
        ArgumentNullException.ThrowIfNull(run);
        budget ??= HistoryLockBudget.Default;
        if (!File.Exists(path))
            return Append(path, roster, run, generator, budget, shapes);

        var attempts = 0;
        try
        {
            return HistoryLock.Retry(budget, () =>
            {
                attempts++;
                using var stream = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
                var text = ReadAll(stream);
                var lines = text.Split('\n');
                var at = -1;
                for (var i = 0; i < lines.Length && at < 0; i++)
                {
                    var line = lines[i].TrimEnd('\r');
                    if (line.Length == 0) continue;
                    var (kind, id, suite, suiteIsNull) = HistoryJson.Peek(line);
                    if (kind == HistoryLineKind.Run && string.Equals(id, run.Id, StringComparison.Ordinal) && SameSuite(suite, suiteIsNull, run.Suite)
                        && HistoryLedgerReader.IsWhole(line))
                        at = i;
                }

                if (at < 0)
                    return AppendLocked(stream, path, roster, run, generator, attempts, shapes);

                var ledger = HistoryLedgerReader.Parse(text, window: 0).Ledger;
                var existing = ledger?.Runs(run.Suite).LastOrDefault(r => string.Equals(r.Id, run.Id, StringComparison.Ordinal));
                if (ledger is null || existing is null || ledger.Roster(existing.RosterHash) is not { } existingRoster || existing.At >= run.At)
                    return new HistoryAppendResult(HistoryAppendOutcome.Duplicate, $"run {run.Id} of suite {run.Suite ?? "(null)"} is already in the ledger", attempts);

                var combined = HistoryFold.Attempts([
                    new HistoryFragment(HistoryFormat.Version, existingRoster, HistoryBridges.WithShapes(existing, ledger.Shapes), existing.ShapesHash is { } hash ? ledger.Shapes(hash) : null),
                    new HistoryFragment(HistoryFormat.Version, roster, run, shapes)
                ]);
                // The earlier attempt judged whether the run was partial against the ledger; the retry is a
                // handful of scenarios and would be "partial" by any measure. The run is what attempt 1 was.
                var amended = combined.Run with { Partial = existing.Partial };

                var builder = new StringBuilder();
                for (var i = 0; i < lines.Length; i++)
                {
                    if (i == at)
                    {
                        // The roster and the calls the new line references go in front of it, when the file
                        // does not have them yet: a reader meets a run's roster before the run.
                        if (ledger.Roster(combined.Roster.Hash) is null)
                            builder.Append(HistoryJson.RosterLine(combined.Roster)).Append('\n');
                        if (combined.Shapes is { } combinedShapes && ledger.Shapes(combinedShapes.Hash) is null)
                            builder.Append(HistoryJson.ShapesLine(combinedShapes)).Append('\n');
                        foreach (var bridgeShapes in HistoryJson.BridgeShapes(amended))
                            if (ledger.Shapes(bridgeShapes.Hash) is null && !string.Equals(bridgeShapes.Hash, combined.Shapes?.Hash, StringComparison.Ordinal))
                                builder.Append(HistoryJson.ShapesLine(bridgeShapes)).Append('\n');
                        builder.Append(HistoryJson.RunLine(combined.Shapes is null ? amended with { ShapesHash = null, CallSets = null } : amended)).Append('\n');
                        continue;
                    }

                    if (i == lines.Length - 1 && lines[i].Length == 0) continue;
                    builder.Append(lines[i].TrimEnd('\r')).Append('\n');
                }

                stream.SetLength(0);
                Write(stream, builder.ToString());
                return new HistoryAppendResult(HistoryAppendOutcome.Amended, $"run {run.Id} was already in the ledger from an earlier attempt; this attempt was overlaid on its line", attempts);
            });
        }
        catch (HistoryLockTimeoutException exception)
        {
            return new HistoryAppendResult(HistoryAppendOutcome.LockTimeout,
                $"the ledger at {path} stayed locked by another writer for {exception.Attempts} attempts; the run's fragment is kept and the next run folds it",
                exception.Attempts);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return new HistoryAppendResult(HistoryAppendOutcome.Failed, $"could not amend the ledger at {path}: {exception.Message}", attempts);
        }
    }

    /// <summary>Whether a roster line the ledger holds names its scenarios as <paramref name="roster"/> does.</summary>
    private static bool SameNames(string rosterLine, HistoryRoster roster)
    {
        try
        {
            return HistoryJson.Parse(rosterLine).Roster is { } held && held.SameNamesAs(roster);
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private static HistoryAppendResult AppendLocked(FileStream stream, string path, HistoryRoster roster, HistoryRun run, string generator, int attempts,
        HistoryShapes? shapes)
    {
        var text = ReadAll(stream);
        var builder = new StringBuilder();

        if (text.Length == 0)
        {
            builder.Append(HistoryJson.HeaderLine(generator)).Append('\n');
        }
        else
        {
            var lines = text.Split('\n');
            var header = HistoryJson.Peek(lines[0].TrimEnd('\r'));
            if (header.Kind == HistoryLineKind.Header)
            {
                int? declared = null;
                try { declared = HistoryJson.Parse(lines[0].TrimEnd('\r')).Version; } catch (FormatException) { }
                if (declared is { } version && version > HistoryFormat.Version)
                    return new HistoryAppendResult(HistoryAppendOutcome.UnsupportedVersion,
                        $"the ledger at {path} declares historyFormatVersion {version}; this build writes {HistoryFormat.Version} and will not append to it. Upgrade Kronikol, or run kronikol history compact with the newer tool.",
                        attempts);
            }

            string? lastRosterLine = null;
            var shapesPresent = shapes is null;
            var presentShapes = new HashSet<string>(StringComparer.Ordinal);
            foreach (var raw in lines)
            {
                var line = raw.TrimEnd('\r');
                if (line.Length == 0) continue;
                var (kind, id, suite, suiteIsNull) = HistoryJson.Peek(line);
                if (kind == HistoryLineKind.Roster && string.Equals(id, roster.Hash, StringComparison.Ordinal))
                    lastRosterLine = line;
                if (kind == HistoryLineKind.Shapes && id is not null)
                    presentShapes.Add(id);
                if (kind == HistoryLineKind.Shapes && shapes is not null && string.Equals(id, shapes.Hash, StringComparison.Ordinal))
                    shapesPresent = true;
                // A line a killed writer left half written is skipped by every reader, so it does not hold the run (#230).
                if (kind == HistoryLineKind.Run && string.Equals(id, run.Id, StringComparison.Ordinal)
                    && SameSuite(suite, suiteIsNull, run.Suite) && HistoryLedgerReader.IsWhole(line))
                    return new HistoryAppendResult(HistoryAppendOutcome.Duplicate, $"run {run.Id} of suite {run.Suite ?? "(null)"} is already in the ledger", attempts);
            }

            // A torn tail from a killed writer: start on a fresh line rather than gluing onto the stub,
            // which the reader would then count as one damaged line instead of two.
            if (!text.EndsWith('\n'))
                builder.Append('\n');

            // The reader keeps the last roster line of each hash, so one written before under other names is written again.
            if (lastRosterLine is null || !SameNames(lastRosterLine, roster))
                builder.Append(HistoryJson.RosterLine(roster)).Append('\n');
            if (!shapesPresent)
                builder.Append(HistoryJson.ShapesLine(shapes!)).Append('\n');
            if (shapes is not null)
                presentShapes.Add(shapes.Hash);
            builder.Append(BridgeShapesLines(run, presentShapes));
            builder.Append(HistoryJson.RunLine(HistoryBridges.WithoutMissingShapes(run, presentShapes))).Append('\n');
            Write(stream, builder.ToString());
            return new HistoryAppendResult(HistoryAppendOutcome.Appended, null, attempts);
        }

        builder.Append(HistoryJson.RosterLine(roster)).Append('\n');
        var written = new HashSet<string>(StringComparer.Ordinal);
        if (shapes is not null)
        {
            builder.Append(HistoryJson.ShapesLine(shapes)).Append('\n');
            written.Add(shapes.Hash);
        }
        builder.Append(BridgeShapesLines(run, written));
        builder.Append(HistoryJson.RunLine(HistoryBridges.WithoutMissingShapes(run, written))).Append('\n');
        Write(stream, builder.ToString());
        return new HistoryAppendResult(HistoryAppendOutcome.Appended, null, attempts);
    }

    /// <summary>
    /// The shapes lines a run's bridges name and the file lacks (<paramref name="present"/>), each once; written in front
    /// of the run, as its own are. Adds what it writes to <paramref name="present"/>.
    /// </summary>
    private static string BridgeShapesLines(HistoryRun run, HashSet<string> present)
    {
        var builder = new StringBuilder();
        foreach (var bridgeShapes in HistoryJson.BridgeShapes(run))
            if (present.Add(bridgeShapes.Hash))
                builder.Append(HistoryJson.ShapesLine(bridgeShapes)).Append('\n');
        return builder.ToString();
    }

    private static bool SameSuite(string? peeked, bool peekedNull, string? suite) =>
        suite is null ? peekedNull : string.Equals(peeked, suite, StringComparison.Ordinal);

    private static string ReadAll(FileStream stream)
    {
        stream.Seek(0, SeekOrigin.Begin);
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, leaveOpen: true);
        return reader.ReadToEnd();
    }

    private static void Write(FileStream stream, string text)
    {
        stream.Seek(0, SeekOrigin.End);
        var bytes = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(text);
        stream.Write(bytes, 0, bytes.Length);
        // To the disk, not to the OS cache: the reader on the other side of the lock reads what reached
        // disk, and a killed process loses only what it had not flushed.
        stream.Flush(flushToDisk: true);
    }

    /// <summary>
    /// Rewrites the ledger without the runs outside <paramref name="window"/> per suite, and without the
    /// rosters those runs alone referenced. With <see cref="Compact"/>, the one wholesale rewrite the design
    /// allows (<see cref="Amend"/> replaces a single line, the amending run's own), and an explicit one: it is
    /// what keeps the scan cheap (§2.6), and it makes the repository <i>larger</i>, not smaller, because
    /// dropping the oldest line breaks git's delta chains (§5.10) — so it is a read-cost control, never a
    /// storage one.
    /// </summary>
    public static HistoryRewriteResult Prune(string path, int window, string generator, HistoryLockBudget? budget = null) =>
        Rewrite(path, window, generator, dropOldErrorText: false, budget);

    /// <summary>
    /// Rewrites the ledger to the current format version, folds every roster and drops the error text of
    /// runs outside <paramref name="window"/>. Explicit only: nothing migrates during a test run, because a
    /// silent rewrite would destroy the append-only shape git deltas cheaply and <c>merge=union</c> relies
    /// on (§3.5). The one thing a test run does change is its own line, on a retry: <see cref="Amend"/>.
    /// </summary>
    public static HistoryRewriteResult Compact(string path, int window, string generator, HistoryLockBudget? budget = null) =>
        Rewrite(path, window, generator, dropOldErrorText: true, budget);

    private static HistoryRewriteResult Rewrite(string path, int window, string generator, bool dropOldErrorText, HistoryLockBudget? budget)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        budget ??= HistoryLockBudget.Default;

        return HistoryLock.Retry(budget, () =>
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            var text = ReadAll(stream);
            var all = HistoryLedgerReader.Parse(text, window: 0);
            if (all.Ledger is null)
                throw new InvalidOperationException(all.Message ?? "the ledger could not be read");

            var kept = new List<(HistoryRun Run, bool InWindow)>();
            var dropped = 0;
            foreach (var suite in all.Ledger.Suites)
            {
                var runs = all.Ledger.Runs(suite);
                var start = window > 0 && runs.Count > window ? runs.Count - window : 0;
                for (var i = 0; i < runs.Count; i++)
                {
                    if (dropOldErrorText || i >= start)
                        kept.Add((runs[i], i >= start));
                    else
                        dropped++;
                }
            }

            // Append order across suites is what the file had; the per-suite lists are already in it, so
            // the rewrite interleaves by the original position of each run.
            var order = OriginalOrder(text);
            kept.Sort((a, b) => order.GetValueOrDefault((a.Run.Suite, a.Run.Id), int.MaxValue).CompareTo(order.GetValueOrDefault((b.Run.Suite, b.Run.Id), int.MaxValue)));

            var referenced = kept.Select(k => k.Run.RosterHash).ToHashSet(StringComparer.Ordinal);
            var rosters = all.Ledger.Rosters.Where(r => referenced.Contains(r.Hash)).ToArray();
            var rostersDropped = all.Ledger.Rosters.Count - rosters.Length;
            var referencedShapes = kept.Select(k => k.Run.ShapesHash)
                .Concat(kept.SelectMany(k => k.Run.Bridge?.Values.Select(b => b.ShapesHash) ?? []))
                .Where(h => h is not null).ToHashSet(StringComparer.Ordinal);
            var shapesLines = all.Ledger.AllShapes.Where(s => referencedShapes.Contains(s.Hash)).OrderBy(s => s.Hash, StringComparer.Ordinal).ToArray();
            var shapesDropped = all.Ledger.AllShapes.Count - shapesLines.Length;

            // The header names the Kronikol that made the ledger, which a rewrite by a later tool keeps (#192 R1).
            var builder = new StringBuilder();
            builder.Append(HistoryJson.HeaderLine(all.Ledger.Generator is { Length: > 0 } made ? made : generator)).Append('\n');
            foreach (var roster in rosters.OrderBy(r => order.GetValueOrDefault((r.Suite, "roster:" + r.Hash), int.MaxValue)))
                builder.Append(HistoryJson.RosterLine(roster)).Append('\n');
            foreach (var shapesLine in shapesLines)
                builder.Append(HistoryJson.ShapesLine(shapesLine)).Append('\n');
            foreach (var (run, inWindow) in kept)
            {
                var line = dropOldErrorText && !inWindow
                    ? run with { ErrorText = new Dictionary<string, string>(), Errors = run.Errors?.Select(_ => (string?)null).ToArray() }
                    : run;
                builder.Append(HistoryJson.RunLine(line)).Append('\n');
            }
            // A newer Kronikol's lines, as they were (#192 R1).
            foreach (var other in all.Ledger.OtherLines)
                builder.Append(other).Append('\n');

            stream.SetLength(0);
            Write(stream, builder.ToString());
            return new HistoryRewriteResult(kept.Count, dropped, rostersDropped, HistoryFormat.Version, shapesDropped);
        });
    }

    private static Dictionary<(string?, string), int> OriginalOrder(string text)
    {
        var order = new Dictionary<(string?, string), int>();
        var position = 0;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.Length == 0) continue;
            position++;
            var (kind, id, suite, suiteIsNull) = HistoryJson.Peek(line);
            if (id is null) continue;
            var key = kind == HistoryLineKind.Roster ? "roster:" + id : id;
            order.TryAdd((suiteIsNull ? null : suite, key), position);
        }
        return order;
    }
}

/// <summary>
/// Folds fragments into runs: shards sharing a suite and a run id become one line (§5.4). The runs come in the
/// order their first fragments were given in. The positions of a run made of several fragments come in an order of their
/// own, whatever the order those were given in: by feature, name and id, and the holders of one id by where their fragments
/// were found, then the host they ran on, then what they recorded (plans/HISTORY_SIZE_PLAN.md 5.1 c). A run of one fragment
/// keeps its report's.
///
/// <para>The order the fragments were found in is not one to keep: the history action puts random digits in each
/// artifact's name, so an unchanged suite in four shards wrote twenty-four rosters, and two legs of a matrix, which hold the
/// same scenarios, took each other's positions from run to run and read <c>broke</c> and <c>fixed</c> for it.</para>
/// </summary>
public static class HistoryFold
{
    /// <summary>The runs the fragments describe, each with the roster it references and the shapes list its call sets index into.</summary>
    public static IReadOnlyList<HistoryFoldedRun> Fold(IEnumerable<HistoryFragment> fragments)
    {
        ArgumentNullException.ThrowIfNull(fragments);

        var groups = new List<(string? Suite, string Id, List<HistoryFragment> Shards)>();
        foreach (var fragment in fragments)
        {
            var group = groups.FirstOrDefault(g => string.Equals(g.Suite, fragment.Run.Suite, StringComparison.Ordinal)
                                                   && string.Equals(g.Id, fragment.Run.Id, StringComparison.Ordinal));
            if (group.Shards is null)
            {
                group = (fragment.Run.Suite, fragment.Run.Id, []);
                groups.Add(group);
            }
            group.Shards.Add(fragment);
        }

        return groups.Select(g => FoldGroup(g.Shards)).ToArray();
    }

    /// <summary>
    /// The attempts of one run as one fragment (plans/EVIDENCE_SURVIVES_A_RERUN_PLAN.md F13/F15): a runner's
    /// retry extension, or a second step of one CI job, runs again in a new process under the SAME run id
    /// and in the SAME reports directory. Those are not shards - shards hold different scenarios - and
    /// folding them as shards gives the retried scenario a second slot: a phantom scenario that reads as
    /// new in this run and absent in the next. Here a scenario run again keeps its one position, takes the
    /// later attempt's result, and counts the attempts, which is what <c>attempts</c> has meant since v1
    /// and what the analyzer already reads as "passed on retry". A scenario only one attempt ran is kept
    /// as it is.
    /// </summary>
    /// <param name="oldestFirst">The attempts, oldest first - by the run's <c>at</c>, never by path.</param>
    public static HistoryFragment Attempts(IReadOnlyList<HistoryFragment> oldestFirst)
    {
        ArgumentNullException.ThrowIfNull(oldestFirst);
        if (oldestFirst.Count == 0) throw new ArgumentException("at least one attempt is needed", nameof(oldestFirst));
        if (oldestFirst.Count == 1) return oldestFirst[0];

        var positions = new Dictionary<(string Id, int Slot), int>();
        var entries = new List<HistoryRosterEntry>();
        var cells = new List<(char Result, int? Attempt, int? Duration, int? Calls, string? ShapeSet, string? ShapeOrdered, IReadOnlyList<string>? CallLines, string? Error)>();
        var deps = new SortedSet<string>(StringComparer.Ordinal);
        var anyDeps = false;
        // The rule the line claims, one every attempt reaches (an attempt on an older package is reached through the
        // newer one's bridge, #192 R1), the rules it bridges besides, and each position as its attempt made it under each.
        var foldRule = HistoryBridges.FoldRule(oldestFirst.Select(a => a.Run));
        var bridgeRules = foldRule is null ? [] : HistoryBridges.FoldBridges(oldestFirst.Select(a => a.Run), foldRule);
        var bridgeCells = bridgeRules.ToDictionary(r => r, _ => new List<HistoryBridges.Cell>(), StringComparer.Ordinal);

        foreach (var attempt in oldestFirst)
        {
            var roster = attempt.Roster;
            var run = attempt.Run;
            var i = 0;
            foreach (var entry in roster.Entries())
            {
                var lines = run.CallSetAt(i) is { } set && attempt.Shapes is { } shapes
                    ? set.Select(shapes.At).Where(line => line is not null).Select(line => line!).ToArray()
                    : null;
                var under = foldRule is null || run.ShapeSet is null ? new HistoryBridges.Cell(run.ShapeSetAt(i), run.ShapeOrderedAt(i), lines) : HistoryBridges.CellUnder(run, foldRule, i, lines);
                var cell = (run.ResultAt(i), run.AttemptAt(i), run.DurationAt(i), under.Calls ?? run.CallsAt(i), under.Set, under.Ordered, under.Lines, run.ErrorAt(i));
                if (positions.TryGetValue((roster.Ids[i], roster.Slots[i]), out var at))
                {
                    // Run again: the later attempt is the verdict, the count says it took more than one, and
                    // a pass on retry keeps the failure it recovered from - the evidence is the point.
                    var earlier = cells[at];
                    cells[at] = cell with
                    {
                        Item2 = (earlier.Attempt ?? 1) + (cell.Item2 ?? 1),
                        Item8 = cell.Item8 ?? earlier.Error
                    };
                    foreach (var rule in bridgeRules)
                        bridgeCells[rule][at] = HistoryBridges.CellUnder(run, rule, i, lines);
                }
                else
                {
                    positions[(roster.Ids[i], roster.Slots[i])] = entries.Count;
                    entries.Add(entry);
                    cells.Add(cell);
                    foreach (var rule in bridgeRules)
                        bridgeCells[rule].Add(HistoryBridges.CellUnder(run, rule, i, lines));
                }
                i++;
            }
            if (run.Deps is { } attemptDeps)
            {
                anyDeps = true;
                foreach (var dep in attemptDeps) deps.Add(foldRule is null ? dep : HistoryBridges.PairUnder(run, foldRule, dep));
            }
        }

        var first = oldestFirst[0].Run;
        var last = oldestFirst[^1].Run;
        var combined = HistoryRoster.Create(first.Suite, entries);
        var anyCallSets = cells.Any(c => c.CallLines is not null);
        var combinedShapes = anyCallSets ? HistoryShapes.Create(cells.SelectMany(c => c.CallLines ?? [])) : null;
        var index = combinedShapes?.Calls.Select((line, n) => (line, n)).ToDictionary(p => p.line, p => p.n, StringComparer.Ordinal);
        var errorKeys = new Dictionary<string, string>(StringComparer.Ordinal);
        var errorText = new Dictionary<string, string>(StringComparer.Ordinal);
        string? KeyOf(string? text)
        {
            if (text is null) return null;
            if (!errorKeys.TryGetValue(text, out var key))
            {
                key = "e" + (errorKeys.Count + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
                errorKeys[text] = key;
                errorText[key] = text;
            }
            return key;
        }

        var line = new HistoryRun
        {
            Id = first.Id,
            Suite = first.Suite,
            Partial = first.Partial,
            At = oldestFirst.Max(a => a.Run.At),
            Branch = first.Branch,
            Commit = first.Commit,
            Provider = first.Provider,
            Url = first.Url ?? last.Url,
            Shards = Math.Max(1, first.Shards),
            RosterHash = combined.Hash,
            Results = new string(cells.Select(c => c.Result).ToArray()),
            Attempts = new string(cells.Select(c => HistoryFormat.AttemptChar(c.Attempt)).ToArray()),
            Durations = oldestFirst.Any(a => a.Run.Durations is not null) ? cells.Select(c => c.Duration).ToArray() : null,
            Calls = oldestFirst.Any(a => a.Run.Calls is not null) ? cells.Select(c => c.Calls ?? 0).ToArray() : null,
            ShapeSet = oldestFirst.Any(a => a.Run.ShapeSet is not null) ? cells.Select(c => c.ShapeSet ?? "").ToArray() : null,
            ShapeOrdered = oldestFirst.Any(a => a.Run.ShapeSet is not null) ? cells.Select(c => c.ShapeOrdered ?? "").ToArray() : null,
            ShapeVersion = foldRule is null ? oldestFirst.Select(a => a.Run.ShapeVersion).FirstOrDefault(v => v is not null) : HistoryBridges.Parts(foldRule).Version,
            // The consumer's rules ride with the fingerprints they made (3.9: until #192 R1 a retried run dropped them).
            ShapeRules = foldRule is null ? oldestFirst.Select(a => a.Run.ShapeRules).FirstOrDefault(r => r is not null) : HistoryBridges.Parts(foldRule).ShapeRules,
            ShapesHash = combinedShapes?.Hash,
            CallSets = index is null ? null : cells.Select(c => (IReadOnlyList<int>)(c.CallLines ?? []).Select(l => index[l]).OrderBy(n => n).ToArray()).ToArray(),
            Errors = oldestFirst.Any(a => a.Run.Errors is not null) ? cells.Select(c => KeyOf(c.Error)).ToArray() : null,
            ErrorText = errorText,
            Deps = anyDeps ? deps.ToArray() : null,
            ServiceId = SharedServiceId(oldestFirst.Select(a => a.Run)),
            Generator = NewestGenerator(oldestFirst.Select(a => a.Run)),
            ShapeTemplates = TemplatesOf(foldRule, oldestFirst.Select(a => a.Run)),
            Aliases = AliasesOf(oldestFirst.Select(a => a.Run)),
            Unknown = UnknownOf(oldestFirst.Select(a => a.Run))
        };
        if (bridgeRules.Count > 0 && line.ShapeSet is { } lineSet && line.ShapeOrdered is { } lineOrdered)
            line = line with
            {
                Bridge = bridgeRules.ToDictionary(r => r,
                    r => HistoryBridges.Entry(bridgeCells[r], lineSet, lineOrdered, HistoryBridges.FoldDeps(oldestFirst.Select(a => a.Run), foldRule!, r), line.Calls),
                    StringComparer.Ordinal)
            };
        // Found where the newest attempt was, and run where it was: a leg with a kept retry sorts among the others as it does
        // in a run without one.
        return new HistoryFragment(oldestFirst.Max(a => a.Version), combined, line, combinedShapes) { Host = oldestFirst[^1].Host, Place = oldestFirst[^1].Place };
    }

    /// <summary>
    /// One position of a run being folded: which shard it is from and where it stood there, and what the shard recorded, under
    /// the rule the folded line claims and under each rule it bridges.
    /// </summary>
    private sealed record Held(int Shard, int Position, HistoryRosterEntry Entry, char Result, char Attempt, int? Duration, int Calls, string ShapeSet, string ShapeOrdered,
        IReadOnlyList<string> Lines, string? Error, IReadOnlyList<HistoryBridges.Cell> Bridged);

    /// <summary>
    /// The shards of a run in an order that does not depend on the one they were given in: by place, by host, and those that
    /// tie on both by what their lines say, the one that ended first in front. What the folded line takes from one shard alone
    /// (the pipeline's link, the commit) it takes from the first of these.
    /// </summary>
    private static int[] InOrder(IReadOnlyList<HistoryFragment> given)
    {
        var texts = new string?[given.Count];
        string TextOf(int shard) => texts[shard] ??= HistoryJson.RunLine(given[shard].Run) + "\n" + HistoryJson.RosterLine(given[shard].Roster);
        var order = Enumerable.Range(0, given.Count).ToArray();
        Array.Sort(order, (a, b) =>
        {
            var by = string.CompareOrdinal(given[a].Place, given[b].Place);
            if (by == 0) by = string.CompareOrdinal(given[a].Host, given[b].Host);
            if (by == 0) by = given[a].Run.At.CompareTo(given[b].Run.At);
            if (by == 0 && a != b) by = string.CompareOrdinal(TextOf(a), TextOf(b));
            return by != 0 ? by : a.CompareTo(b);
        });
        return order;
    }

    /// <summary>Whether nothing but what they recorded tells two shards apart: a matrix's legs on one host, or the shards of one suite.</summary>
    private static bool Tied(HistoryFragment a, HistoryFragment b) =>
        string.Equals(a.Place, b.Place, StringComparison.Ordinal) && string.Equals(a.Host, b.Host, StringComparison.Ordinal);

    /// <summary>
    /// The positions of a folded run in their order (<paramref name="held"/> comes shard by shard, the shards in theirs): by
    /// the feature and the name of the id, the least of what its holders call it, then by the id. Among the holders of one id
    /// the shards' order stands, and each shard's own order for an id it holds twice. Shards nothing tells apart are ordered
    /// for that id by what they recorded there, and what they call it by itself, so that two that name it differently do not
    /// swap names, and with them a roster line, whenever their results do.
    /// </summary>
    private static List<Held> InOrder(IReadOnlyList<Held> held, IReadOnlyList<HistoryFragment> shards)
    {
        var ids = held.GroupBy(h => h.Entry.StableId, StringComparer.Ordinal)
            .Select(g => (Id: g.Key, Holders: g.ToList(), Label: g.Select(h => h.Entry).Aggregate((least, next) => CompareLabels(next, least) < 0 ? next : least)))
            .ToList();
        ids.Sort((a, b) => CompareLabels(a.Label, b.Label) is var by and not 0 ? by : string.CompareOrdinal(a.Id, b.Id));

        var ordered = new List<Held>(held.Count);
        foreach (var (_, holders, _) in ids)
        {
            for (var from = 0; from < holders.Count;)
            {
                var to = from + 1;
                while (to < holders.Count && Tied(shards[holders[to].Shard], shards[holders[from].Shard]))
                    to++;
                var tied = holders.GetRange(from, to - from);
                from = to;
                if (tied[0].Shard == tied[^1].Shard)
                {
                    ordered.AddRange(tied);
                    continue;
                }

                var names = tied.Select(h => h.Entry).ToList();
                names.Sort((a, b) => CompareLabels(a, b) is var by and not 0 ? by : string.CompareOrdinal(a.Source, b.Source));
                var recorded = tied.GroupBy(h => h.Shard).Select(g => g.ToList()).ToList();
                recorded.Sort(CompareRecorded);
                ordered.AddRange(recorded.SelectMany(h => h).Select((h, i) => h with { Entry = names[i] }));
            }
        }
        return ordered;
    }

    private static int CompareLabels(HistoryRosterEntry a, HistoryRosterEntry b) =>
        string.CompareOrdinal(a.Feature, b.Feature) is var by and not 0 ? by : string.CompareOrdinal(a.Name, b.Name);

    /// <summary>What two shards recorded for one id, position by position: a pass, a failure, then no verdict, and then everything else a line holds of it.</summary>
    private static int CompareRecorded(List<Held> a, List<Held> b)
    {
        static int Rank(char result) => result switch { HistoryFormat.Passed => 0, HistoryFormat.Failed => 1, _ => 2 };
        for (var i = 0; i < a.Count && i < b.Count; i++)
        {
            var (x, y) = (a[i], b[i]);
            var by = Rank(x.Result).CompareTo(Rank(y.Result));
            if (by == 0) by = x.Result.CompareTo(y.Result);
            if (by == 0) by = string.CompareOrdinal(x.ShapeSet, y.ShapeSet);
            if (by == 0) by = string.CompareOrdinal(x.ShapeOrdered, y.ShapeOrdered);
            if (by == 0) by = x.Calls.CompareTo(y.Calls);
            if (by == 0) by = Nullable.Compare(x.Duration, y.Duration);
            if (by == 0) by = x.Attempt.CompareTo(y.Attempt);
            if (by == 0) by = string.CompareOrdinal(x.Error, y.Error);
            for (var rule = 0; by == 0 && rule < x.Bridged.Count; rule++)
            {
                by = string.CompareOrdinal(x.Bridged[rule].Set, y.Bridged[rule].Set);
                if (by == 0) by = string.CompareOrdinal(x.Bridged[rule].Ordered, y.Bridged[rule].Ordered);
                if (by == 0) by = Nullable.Compare(x.Bridged[rule].Calls, y.Bridged[rule].Calls);
            }
            if (by != 0)
                return by;
        }
        return a.Count.CompareTo(b.Count);
    }

    private static HistoryFoldedRun FoldGroup(List<HistoryFragment> given)
    {
        if (given.Count == 1)
        {
            var only = given[0];
            return new HistoryFoldedRun(only.Roster, only.Run with { Shards = Math.Max(1, only.Run.Shards) }, only.Shapes)
                { Positions = [(only, Enumerable.Range(0, only.Roster.Count).ToArray())] };
        }

        var order = InOrder(given);
        var shards = order.Select(i => given[i]).ToList();
        var deps = new SortedSet<string>(StringComparer.Ordinal);
        var anyDurations = false;
        var anyCalls = false;
        var anyShapes = false;
        var anyCallSets = false;
        var anyErrors = false;
        bool? partial = null;
        var everyShardSaidNo = true;
        double? threshold = null;
        // The rule the line claims, one every shard reaches (a shard on an older package is reached through the newer
        // shards' bridges, #192 R1), the rules it bridges besides, and each position as its shard made it under each.
        var foldRule = HistoryBridges.FoldRule(shards.Select(s => s.Run));
        var bridgeRules = foldRule is null ? [] : HistoryBridges.FoldBridges(shards.Select(s => s.Run), foldRule);

        var gathered = new List<Held>();
        for (var s = 0; s < shards.Count; s++)
        {
            var shard = shards[s];
            var run = shard.Run;
            var i = 0;
            foreach (var entry in shard.Roster.Entries())
            {
                // Each shard's call sets index its own shapes list; the folded run gets one list over all of them, so the
                // calls are resolved to their lines here and indexed again once the list is known.
                IReadOnlyList<string> own = run.CallSetAt(i) is { } set && shard.Shapes is { } shardShapes
                    ? set.Select(shardShapes.At).Where(line => line is not null).Select(line => line!).ToArray()
                    : [];
                var under = foldRule is null || run.ShapeSet is null ? new HistoryBridges.Cell(run.ShapeSetAt(i), run.ShapeOrderedAt(i), own) : HistoryBridges.CellUnder(run, foldRule, i, own);
                gathered.Add(new Held(s, i, entry, run.ResultAt(i), i < run.Attempts.Length ? run.Attempts[i] : HistoryFormat.AttemptUnknown, run.DurationAt(i),
                    under.Calls ?? run.CallsAt(i) ?? 0, under.Set ?? "", under.Ordered ?? "", under.Lines ?? [], run.ErrorAt(i),
                    bridgeRules.Select(rule => HistoryBridges.CellUnder(run, rule, i, own)).ToArray()));
                i++;
            }

            anyDurations |= run.Durations is not null;
            anyCalls |= run.Calls is not null;
            anyShapes |= run.ShapeSet is not null;
            anyCallSets |= run.CallSets is not null;
            anyErrors |= run.Errors is not null;
            if (run.Deps is { } shardDeps)
                foreach (var dep in shardDeps) deps.Add(foldRule is null ? dep : HistoryBridges.PairUnder(run, foldRule, dep));
            everyShardSaidNo &= run.Partial == false;
            // An explicit partial on any shard makes the whole run partial; undecided shards stay so and
            // the append resolves the run against the ledger.
            if (run.Partial == true) partial = true;
            threshold ??= run.PartialThreshold;
        }

        var held = InOrder(gathered, shards);
        var went = shards.Select(s => new int[s.Roster.Count]).ToArray();
        for (var at = 0; at < held.Count; at++)
            went[held[at].Shard][held[at].Position] = at;

        var errorText = new Dictionary<string, string>(StringComparer.Ordinal);
        var errorKeys = new Dictionary<string, string>(StringComparer.Ordinal);
        var errors = new List<string?>(held.Count);
        foreach (var position in held)
        {
            if (position.Error is not { } text)
            {
                errors.Add(null);
                continue;
            }
            if (!errorKeys.TryGetValue(text, out var key))
            {
                key = "e" + (errorKeys.Count + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
                errorKeys[text] = key;
                errorText[key] = text;
            }
            errors.Add(key);
        }

        // A fingerprint is comparable only with one the same rule made, and the rule is the pair of the
        // built-in version and the consumer's rules. Shards that reach no rule in common (one job configured
        // differently) cannot fold into a line that claims one rule: the fingerprints are blanked, which costs
        // the run its behaviour verdicts and nothing else, and the fold says so. A shard on an older package is
        // reached through a newer shard's bridge, and folds (#192 R1).
        string? note = null;
        var shapedShards = shards.Where(s => s.Run.ShapeSet is not null).ToList();
        if (foldRule is null && shapedShards.Select(s => (s.Run.ShapeVersion ?? 1, s.Run.ShapeRules)).Distinct().Count() > 1)
        {
            note = $"the shards of {shards[0].Run.Id} were fingerprinted under different templating rules ({string.Join(", ", shapedShards.Select(s => $"v{s.Run.ShapeVersion ?? 1}{(s.Run.ShapeRules is { } h ? "+" + h : "")}").Distinct())}); their fingerprints are not comparable, so none are recorded for this run and it reads no behaviour verdict. Give every shard the same HistoryShapeTemplates and the same Kronikol version.";
            anyShapes = false;
            anyCalls = false;
            anyCallSets = false;
        }

        var first = shards[0].Run;
        var folded = HistoryRoster.Create(first.Suite, held.Select(h => h.Entry).ToList());
        var foldedShapes = anyCallSets ? HistoryShapes.Create(held.SelectMany(h => h.Lines)) : null;
        var index = foldedShapes is null ? null : foldedShapes.Calls.Select((line, i) => (line, i)).ToDictionary(p => p.line, p => p.i, StringComparer.Ordinal);
        var callSets = index is null ? null
            : held.Select(h => (IReadOnlyList<int>)h.Lines.Select(line => index[line]).OrderBy(i => i).ToArray()).ToArray();
        var run2 = new HistoryRun
        {
            Id = first.Id,
            Suite = first.Suite,
            Partial = partial ?? (everyShardSaidNo ? false : null),
            PartialThreshold = threshold,
            At = shards.Max(s => s.Run.At),
            Branch = first.Branch,
            Commit = first.Commit,
            Provider = first.Provider,
            Url = first.Url,
            Shards = shards.Count,
            RosterHash = folded.Hash,
            Results = string.Concat(held.Select(h => h.Result)),
            Attempts = string.Concat(held.Select(h => h.Attempt)),
            Durations = anyDurations ? held.Select(h => h.Duration).ToArray() : null,
            Calls = anyCalls ? held.Select(h => h.Calls).ToArray() : null,
            ShapeSet = anyShapes ? held.Select(h => h.ShapeSet).ToArray() : null,
            ShapeOrdered = anyShapes ? held.Select(h => h.ShapeOrdered).ToArray() : null,
            ShapeVersion = !anyShapes ? null : foldRule is null ? shards.Select(s => s.Run.ShapeVersion).FirstOrDefault(v => v is not null) : HistoryBridges.Parts(foldRule).Version,
            ShapeRules = !anyShapes ? null : foldRule is null ? shapedShards.Select(s => s.Run.ShapeRules).FirstOrDefault() : HistoryBridges.Parts(foldRule).ShapeRules,
            ShapesHash = foldedShapes?.Hash,
            CallSets = callSets,
            Errors = anyErrors ? errors : null,
            ErrorText = errorText,
            Deps = deps.Count > 0 || shards.Any(s => s.Run.Deps is not null) ? deps.ToArray() : null,
            ServiceId = SharedServiceId(shards.Select(s => s.Run)),
            Generator = NewestGenerator(shards.Select(s => s.Run)),
            ShapeTemplates = anyShapes ? TemplatesOf(foldRule, shapedShards.Select(s => s.Run)) : null,
            Aliases = AliasesOf(shards.Select(s => s.Run)),
            Unknown = UnknownOf(shards.Select(s => s.Run))
        };
        // Shards made by different rules keep no fingerprints above, and so no bridges.
        if (bridgeRules.Count > 0 && run2.ShapeSet is { } foldedSet && run2.ShapeOrdered is { } foldedOrdered)
            run2 = run2 with
            {
                Bridge = bridgeRules.Select((rule, n) => (rule, n)).ToDictionary(r => r.rule,
                    r => HistoryBridges.Entry(held.Select(h => h.Bridged[r.n]).ToArray(), foldedSet, foldedOrdered, HistoryBridges.FoldDeps(shards.Select(s => s.Run), foldRule!, r.rule), run2.Calls),
                    StringComparer.Ordinal)
            };
        return new HistoryFoldedRun(folded, run2, foldedShapes)
        {
            Note = note,
            // In the order the fragments were given in, which is the caller's own.
            Positions = given.Select((fragment, i) => (fragment, (IReadOnlyList<int>)went[Array.IndexOf(order, i)])).ToArray()
        };
    }

    /// <summary>
    /// A run's line with its positions in the order of <paramref name="to"/>, for a reader whose report holds the same scenarios
    /// in an order of its own: a merged report's is its shards', and the line of a folded run has the fold's. The first
    /// holder of an id goes to the first, and so on. Null when the two do not hold the same scenarios.
    /// </summary>
    internal static HistoryRun? InTheOrderOf(HistoryRun run, HistoryRoster from, HistoryRoster to)
    {
        if (from.Ids.SequenceEqual(to.Ids, StringComparer.Ordinal))
            return run;
        if (from.Count != to.Count)
            return null;
        var at = new Dictionary<(string Id, int Slot), int>(from.Count);
        for (var i = 0; i < from.Count; i++)
            at.TryAdd((from.Ids[i], from.Slots[i]), i);
        var order = new int[to.Count];
        for (var i = 0; i < order.Length; i++)
            if (!at.TryGetValue((to.Ids[i], to.Slots[i]), out order[i]))
                return null;

        IReadOnlyList<T>? Moved<T>(IReadOnlyList<T>? list) => list is null || list.Count != order.Length ? list : order.Select(i => list[i]).ToArray();
        return run with
        {
            RosterHash = to.Hash,
            Results = string.Concat(order.Select(run.ResultAt)),
            Attempts = run.Attempts.Length != order.Length ? run.Attempts : string.Concat(order.Select(i => run.Attempts[i])),
            Durations = Moved(run.Durations),
            Calls = Moved(run.Calls),
            ShapeSet = Moved(run.ShapeSet),
            ShapeOrdered = Moved(run.ShapeOrdered),
            CallSets = Moved(run.CallSets),
            Errors = Moved(run.Errors),
            Bridge = run.Bridge?.ToDictionary(p => p.Key, p => p.Value with
            {
                ShapeSet = Moved(p.Value.ShapeSet), ShapeOrdered = Moved(p.Value.ShapeOrdered), CallSets = Moved(p.Value.CallSets), Calls = Moved(p.Value.Calls)
            }, StringComparer.Ordinal)
        };
    }

    /// <summary>The Kronikol that recorded the newest of the lines being folded, as a run line names it (#192 R1).</summary>
    private static string? NewestGenerator(IEnumerable<HistoryRun> runs) =>
        runs.Where(r => r.Generator is not null).OrderBy(r => r.At).LastOrDefault()?.Generator;

    /// <summary>
    /// The consumer's patterns of the rule the fold records (<paramref name="foldRule"/>), from a line made under it; with
    /// no fold rule, the first line's that has any.
    /// </summary>
    private static IReadOnlyList<HistoryShapeTemplate>? TemplatesOf(string? foldRule, IEnumerable<HistoryRun> runs) =>
        (foldRule is null
            ? runs.FirstOrDefault(r => r.ShapeTemplates is not null)
            : runs.FirstOrDefault(r => r.ShapeTemplates is not null && string.Equals(HistoryBridge.RuleOf(r), foldRule, StringComparison.Ordinal)))
        ?.ShapeTemplates;

    /// <summary>Every alias the runs being folded wrote (<see cref="HistoryRun.Aliases"/>, Q15); null when none did.</summary>
    private static IReadOnlyDictionary<string, string>? AliasesOf(IEnumerable<HistoryRun> runs)
    {
        Dictionary<string, string>? aliases = null;
        foreach (var run in runs)
            foreach (var pair in run.Aliases ?? new Dictionary<string, string>())
                (aliases ??= new Dictionary<string, string>(StringComparer.Ordinal))[pair.Key] = pair.Value;
        return aliases;
    }

    /// <summary>The members a newer writer added to any of the lines being folded, each as the first line holding it had it (#192 R1).</summary>
    private static IReadOnlyList<KeyValuePair<string, string>>? UnknownOf(IEnumerable<HistoryRun> runs)
    {
        var members = new List<KeyValuePair<string, string>>();
        foreach (var run in runs)
            foreach (var member in run.Unknown ?? [])
                if (!members.Exists(m => string.Equals(m.Key, member.Key, StringComparison.Ordinal)))
                    members.Add(member);
        return members.Count > 0 ? members : null;
    }

    /// <summary>The service id every run being folded has, a run without one included, as merge keeps <c>suite</c>; else none (#190).</summary>
    private static string? SharedServiceId(IEnumerable<HistoryRun> runs)
    {
        var ids = runs.Select(r => r.ServiceId).Distinct(StringComparer.Ordinal).ToList();
        return ids.Count == 1 ? ids[0] : null;
    }
}

/// <summary>One folded run: its roster, its line, and the shapes list the line's call sets index into (null when no shard recorded one).</summary>
public sealed record HistoryFoldedRun(HistoryRoster Roster, HistoryRun Run, HistoryShapes? Shapes)
{
    /// <summary>Something the fold had to give up, in words; null when it gave up nothing. Shards fingerprinted under different templating rules lose their fingerprints (3.25.0).</summary>
    public string? Note { get; init; }

    /// <summary>
    /// Each fragment the run was folded from, in the order given, and for each of its positions the position it took in the
    /// folded run: what lets a reader of one shard's report find its own scenarios on the line, where several shards hold
    /// the same one (plans/HISTORY_SIZE_PLAN.md 5.1 c).
    /// </summary>
    internal IReadOnlyList<(HistoryFragment Fragment, IReadOnlyList<int> Positions)> Positions { get; init; } = [];

    /// <summary>The pair a caller that has no use for the shapes takes.</summary>
    public void Deconstruct(out HistoryRoster roster, out HistoryRun run)
    {
        roster = Roster;
        run = Run;
    }
}
