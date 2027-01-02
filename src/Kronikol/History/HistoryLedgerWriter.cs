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
    Failed,

    /// <summary>
    /// The run was in the file and was dropped from it, to hold it to a size or to a window; nothing was written. Appended
    /// again it would be the newest of its suite, and the next run would be read against it.
    /// </summary>
    Dropped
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
public sealed record HistoryRewriteResult(int RunsKept, int RunsDropped, int RostersDropped, int Version, int ShapesDropped = 0)
{
    /// <summary>Run lines a compact wrote again in the smaller form, saying only what each run adds.</summary>
    public int RunsWrittenSmaller { get; init; }
}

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
/// correctly, and no later diagnostic would catch it. Otherwise the existing lines are read once
/// (<see cref="HistoryLedgerIndex"/>), what the file lacks of the run is written in front of it - its roster, what its
/// scenarios are called, the sets of calls nobody made before - and the run line last, and all of it is flushed to
/// disk before the lock is released.</para>
///
/// <para><b>Two forms.</b> A run recorded by a Kronikol that reads the smaller lines gets those
/// (<see cref="HistorySmallerLines"/>), each saying only what the run adds; any other gets the lines that
/// name their scenarios and calls themselves, which every released Kronikol reads. One file can hold both.</para>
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
        (run, shapes) = FromAnotherLedger(run, shapes);
        // A caller with no list to give (an older caller, a run rebuilt from a report) writes a line without
        // the references: the hash and the call sets are only meaningful beside the list they index into.
        if (shapes is null && (run.ShapesHash is not null || run.CallSets is not null))
            run = run with { ShapesHash = null, CallSets = null };

        var attempts = 0;
        try
        {
            return HistoryLock.Retry(budget, () =>
            {
                attempts++;
                using var stream = HistoryLock.OpenOrMake(path);
                return AppendLocked(stream, path, HistoryLedgerIndex.Read(stream), roster, run, generator, attempts, shapes);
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
    public static HistoryAppendResult Amend(string path, HistoryRoster roster, HistoryRun run, string generator, HistoryLockBudget? budget = null, HistoryShapes? shapes = null) =>
        Amend(path, roster, run, generator, budget, shapes, knows: null);

    /// <summary>
    /// The same, for a process that knows which of its run ran before it, whose results the line holds (<see cref="AmendingProcess"/>): the line's time does not say whether the run is in it, its
    /// rows do.
    /// </summary>
    internal static HistoryAppendResult Amend(string path, HistoryRoster roster, HistoryRun run, string generator, HistoryLockBudget? budget, HistoryShapes? shapes, AmendingProcess? knows)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(roster);
        ArgumentNullException.ThrowIfNull(run);
        budget ??= HistoryLockBudget.Default;
        if (!File.Exists(path))
            return Append(path, roster, run, generator, budget, shapes);
        (run, shapes) = FromAnotherLedger(run, shapes);

        var attempts = 0;
        try
        {
            return HistoryLock.Retry(budget, () =>
            {
                attempts++;
                using var stream = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
                var index = HistoryLedgerIndex.Read(stream);
                if ((NewerThanThisBuild(index, path, attempts) ?? CutShort(path, attempts)) is { } refused)
                    return refused;
                if (index.LineOf(run) is not { } found)
                    return AppendLocked(stream, path, index, roster, run, generator, attempts, shapes);

                var existing = found.Run;
                if (knows is null && existing.At >= run.At || index.RosterLine(existing.RosterHash) is not { } existingRoster)
                    return new HistoryAppendResult(HistoryAppendOutcome.Duplicate, $"run {run.Id} of suite {run.Suite ?? "(null)"} is already in the ledger", attempts);

                var (first, firstShapes) = HistorySmallerLines.Spelled(existing, index.Known, index.Shapes);
                // A line in the larger form can be one for a shard on an older Kronikol, which an older tool's does not name: it stays in that form.
                if (HistorySmallerLines.MayBe(existing) && !HistorySmallerLines.MayBeWritten(existing))
                    first = first with { OldestGenerator = "" };
                var (line, own) = (new HistoryFragment(HistoryFormat.Version, index.Known.Name(existingRoster), first, firstShapes), new HistoryFragment(HistoryFormat.Version, roster, run, shapes));
                if (knows?.IsWrittenAgain(line, own) == true)
                    return new HistoryAppendResult(HistoryAppendOutcome.Duplicate, $"run {run.Id} of suite {run.Suite ?? "(null)"} is already in the ledger", attempts);
                var combined = knows is null ? HistoryFold.Attempts([line, own]) : knows.Over(line, own);
                // The earlier attempt judged whether the run was partial against the ledger; the retry is a
                // handful of scenarios and would be "partial" by any measure. The run is what attempt 1 was, unless
                // that one was a part of the suite and this is another: then both together are judged.
                var amended = ReferenceEquals(combined, own) ? run : combined.Run with { Partial = existing.Partial == false ? false : knows?.IsPartial?.Invoke(combined.Roster) ?? existing.Partial };
                if (combined.Shapes is null)
                    amended = amended with { ShapesHash = null, CallSets = null };

                // Written over the file from the amended line on, what the new line needs in front of it, and the lines after it
                // as they were: nothing before it is touched, and the file is cut to its new length last.
                Settle(stream, path, index.Text, index.IsEmpty);
                var after = found.At + found.Length;
                var rest = HistoryLines.Bytes(stream, after, checked((int)(stream.Length - after)));
                var text = new StringBuilder();
                foreach (var its in LinesOf(combined.Roster, amended, combined.Shapes, index))
                    text.Append(text.Length > 0 ? "\n" : "").Append(its);
                stream.Seek(found.At, SeekOrigin.Begin);
                // In one write: between two, the new line would run into what is left of the next one's.
                stream.Write([.. new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(text.ToString()), .. rest.Length > 0 ? rest : "\n"u8]);
                stream.SetLength(stream.Position);
                stream.Flush(flushToDisk: true);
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

    /// <summary>
    /// A run read from another ledger with what its line leaves to that one, or says by what it has (<see cref="HistorySmallerLines"/>):
    /// its calls, without which it would read as a run whose calls nobody named, and that it asked for reorders where it has the
    /// ordered fingerprints. Any other run as it is.
    /// </summary>
    private static (HistoryRun Run, HistoryShapes? Shapes) FromAnotherLedger(HistoryRun run, HistoryShapes? shapes)
    {
        if (run.NamedBy is not { } known)
            return (run, shapes);
        if (run.ShapeOrdered is not null && HistorySmallerLines.MayBeWritten(run))
            run = run with { KeepsOrder = true };
        return run.CallSets is null && shapes is null ? HistorySmallerLines.Spelled(run, known, _ => null) : (run, shapes);
    }

    /// <summary>
    /// Why <paramref name="run"/> is not added to the ledger <paramref name="index"/> is of, or null when it is: a file whose
    /// header declares a version this build does not write (§3.5), a rewrite of it that was cut short, a run it holds, and a
    /// run it held and let go.
    /// </summary>
    internal static HistoryAppendResult? Refusal(string path, HistoryLedgerIndex index, HistoryRun run, int attempts = 1) =>
        NewerThanThisBuild(index, path, attempts) ?? CutShort(path, attempts)
        ?? (index.Holds(run) ? new HistoryAppendResult(HistoryAppendOutcome.Duplicate, $"run {run.Id} of suite {run.Suite ?? "(null)"} is already in the ledger", attempts)
            : index.Dropped.Contains(run.Id) && index.Ledger.WouldStandAsTheNewest(run) ? new HistoryAppendResult(HistoryAppendOutcome.Dropped, $"run {run.Id} was recorded and has left the ledger since; recorded again it would stand as the newest run", attempts)
            : null);

    /// <summary>The refusal of a file whose header declares a version this build does not write; null for any other file (§3.5).</summary>
    private static HistoryAppendResult? NewerThanThisBuild(HistoryLedgerIndex index, string path, int attempts) =>
        index.Version is { } version && version > HistoryFormat.Version
            ? new HistoryAppendResult(HistoryAppendOutcome.UnsupportedVersion,
                $"the ledger at {path} declares historyFormatVersion {version}; this build writes {HistoryFormat.Version} and will not append to it. Upgrade Kronikol, or run kronikol history compact with the newer tool.",
                attempts)
            : null;

    /// <summary>The whole copy a rewrite keeps beside the ledger while it writes over it, which is there afterwards only if it was cut short.</summary>
    internal static string CopyBeside(string path) => path + ".new";

    /// <summary>What to do about a rewrite that was cut short, or null when none was: the copy beside the ledger is whole, and the ledger may not be.</summary>
    internal static string? CutShort(string path) =>
        File.Exists(CopyBeside(path))
            ? $"a rewrite of {path} was cut short, and may have left it torn; {CopyBeside(path)} beside it is whole. Move that file over it, or delete it if the ledger is the one to keep, and run this again"
            : null;

    private static HistoryAppendResult? CutShort(string path, int attempts) =>
        CutShort(path) is { } message ? new HistoryAppendResult(HistoryAppendOutcome.Failed, message, attempts) : null;

    private static HistoryAppendResult AppendLocked(FileStream stream, string path, HistoryLedgerIndex index, HistoryRoster roster, HistoryRun run, string generator, int attempts,
        HistoryShapes? shapes)
    {
        if (Refusal(path, index, run, attempts) is { } refused)
            return refused;

        Settle(stream, path, index.Text, index.IsEmpty);
        var text = new StringBuilder(Opening(index, generator));
        foreach (var line in LinesOf(roster, run, shapes, index))
            text.Append(line).Append('\n');
        Write(stream, text.ToString());
        return new HistoryAppendResult(HistoryAppendOutcome.Appended, null, attempts);
    }

    /// <summary>What a file needs in front of the lines added to it: a header when it has no line, a line break after a torn tail.</summary>
    internal static string Opening(HistoryLedgerIndex index, string generator) =>
        // A torn tail from a killed writer: start on a fresh line rather than gluing onto the stub,
        // which the reader would then count as one damaged line instead of two.
        index.IsEmpty ? HistoryJson.HeaderLine(generator) + "\n" : index.EndsInALine ? "" : "\n";

    /// <summary>
    /// Makes the file the text it was read as (<see cref="HistoryLedgerIndex.Text"/>), before anything is added to it: one a shell
    /// saved in another encoding is written over in UTF-8, since a line added in a second encoding would be read by nobody, and
    /// one that had no line in it (<paramref name="empty"/>) is emptied of the mark or the line breaks it had.
    /// </summary>
    internal static void Settle(FileStream stream, string path, Stream text, bool empty)
    {
        if (empty)
            stream.SetLength(0);
        else if (text != stream)
            WriteOver(stream, path, target =>
            {
                text.Seek(0, SeekOrigin.Begin);
                text.CopyTo(target);
            });
    }

    /// <summary>
    /// The lines that add a run to the ledger <paramref name="index"/> is of: what the ledger lacks of it, and the run last,
    /// so a reader meets a run's roster before the run. In the smaller form where every shard's Kronikol reads that and it can
    /// say the line exactly, each line on its own; else as every released Kronikol wrote them.
    /// </summary>
    internal static List<string> LinesOf(HistoryRoster roster, HistoryRun run, HistoryShapes? shapes, HistoryLedgerIndex index)
    {
        var lines = new List<string>();
        var smaller = HistorySmallerLines.MayBe(run);
        // The reader keeps the last roster line of each hash, so one written before under other names is written again, and for a
        // suite whose own Kronikol names nothing from the smaller lines, so is one in that form.
        var held = index.RosterLine(roster.Hash);
        if (smaller && HistorySmallerLines.Of(roster, index.Known, held) is { } described)
            lines.AddRange(described);
        else if (held is null || !held.SameNamesAs(roster))
            lines.Add(HistoryJson.RosterLine(roster));

        if (smaller && HistorySmallerLines.Of(run, shapes, index.Known, run.KeepsOrder) is { } named)
        {
            lines.AddRange(named);
            return lines;
        }

        // Every Kronikol before 5.38.0 takes a position with no list for one that made no calls, and would say of each that it is gone. So
        // where a shard left some out, on a version whose calls the run's rule may not name, the line names none.
        if (run.CallSets is { } sets && sets.Where((set, i) => set is null && run.ShapeSetAt(i) is { Length: > 0 }).Any())
            (run, shapes) = (run with { ShapesHash = null, CallSets = null }, null);

        // Its own calls, and those of its bridges, each list once, and only what a reader does not find in the file.
        var present = (run.Bridge?.Values.Select(b => b.ShapesHash) ?? []).Append(run.ShapesHash).OfType<string>().Distinct(StringComparer.Ordinal)
            .Where(hash => index.Shapes(hash) is not null).ToHashSet(StringComparer.Ordinal);
        foreach (var list in new[] { shapes }.OfType<HistoryShapes>().Concat(HistoryJson.BridgeShapes(run)))
            if (present.Add(list.Hash))
                lines.Add(HistoryJson.ShapesLine(list));
        lines.Add(HistoryJson.RunLine(HistoryBridges.WithoutMissingShapes(run, present)));
        return lines;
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

    /// <summary>The run lines <see cref="Compact"/> would write smaller, found by trying: a line the smaller form cannot say stays as it is.</summary>
    internal static int WouldWriteSmaller(string path, HistoryLockBudget? budget = null) =>
        HistoryLock.Retry(budget ?? HistoryLockBudget.Default, () =>
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            return HistoryLedgerConversion.Convert(HistoryLines.InUtf8(stream), Stream.Null).Runs;
        });

    /// <summary>
    /// Rewrites the ledger without the runs outside the last <paramref name="window"/> of each suite and branch, and without what
    /// those runs alone referenced: rosters, shapes lines, and the entries of the lines that name scenarios and calls. Every
    /// line that stays keeps its bytes and its place. With <see cref="Compact"/>, the one wholesale rewrite the design
    /// allows (<see cref="Amend"/> replaces a single line, the amending run's own), and an explicit one: it is
    /// what keeps the scan cheap (§2.6), and it makes the repository <i>larger</i>, not smaller, because
    /// dropping the oldest line breaks git's delta chains (§5.10) — so it is a read-cost control, never a
    /// storage one.
    /// </summary>
    public static HistoryRewriteResult Prune(string path, int window, string generator, HistoryLockBudget? budget = null) =>
        Rewrite(path, window, generator, compact: false, budget);

    /// <summary>
    /// Rewrites the ledger in the current format, every run kept: the lines of a suite whose own Kronikol reads the smaller
    /// form are written in it (<see cref="HistoryLedgerConversion"/>), what no run references goes, and so does the error text of
    /// runs outside <paramref name="window"/>. Explicit only: nothing migrates during a test run, because a
    /// silent rewrite would destroy the append-only shape git deltas cheaply and <c>merge=union</c> relies
    /// on (§3.5). The one thing a test run does change is its own line, on a retry: <see cref="Amend"/>.
    /// </summary>
    public static HistoryRewriteResult Compact(string path, int window, string generator, HistoryLockBudget? budget = null) =>
        Rewrite(path, window, generator, compact: true, budget);

    private static HistoryRewriteResult Rewrite(string path, int window, string generator, bool compact, HistoryLockBudget? budget)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        budget ??= HistoryLockBudget.Default;

        return HistoryLock.Retry(budget, () =>
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            var index = ToRewrite(stream, path);

            var source = index.Text;
            var smaller = 0;
            if (compact)
            {
                source = new MemoryStream();
                (smaller, _) = HistoryLedgerConversion.Convert(index.Text, source, errorTextOfTheLast: window);
            }
            var cut = HistoryLedgerCut.Read(source, generator);
            RefuseNoLedger(cut, index);
            var dropped = compact ? 0 : cut.KeepTheLast(window);

            WriteOver(stream, path, cut.Write);
            return new HistoryRewriteResult(cut.RunsLeft, dropped, cut.GoneOf(HistoryLineKind.Roster), HistoryFormat.Version, cut.GoneOf(HistoryLineKind.Shapes)) { RunsWrittenSmaller = smaller };
        });
    }

    /// <summary>
    /// Holds the ledger at <paramref name="path"/> to <paramref name="limit"/> as it stands; null when it is no larger, and
    /// nothing is written. Throws <see cref="InvalidOperationException"/> for a file this build must not rewrite.
    /// </summary>
    internal static HistoryHeld? HoldTo(string path, HistoryLimit limit, string generator, HistoryLockBudget? budget = null) =>
        HistoryLock.Retry(budget ?? HistoryLockBudget.Default, () =>
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            var index = ToRewrite(stream, path);
            return stream.Length <= limit.Bytes ? null : HoldTo(stream, path, index, index.Text, limit, limit.KeepBranches, generator);
        });

    /// <summary>The ledger to be rewritten, read. Throws for a file a rewrite must leave alone: a newer format's, and one whose last rewrite was cut short.</summary>
    private static HistoryLedgerIndex ToRewrite(FileStream stream, string path)
    {
        var index = HistoryLedgerIndex.Read(stream);
        if (index.Version is { } version && version > HistoryFormat.Version)
            throw new InvalidOperationException($"the ledger at {path} declares historyFormatVersion {version}; this build understands {HistoryFormat.Version}. Upgrade Kronikol.");
        if (CutShort(path) is { } cutShort)
            throw new InvalidOperationException(cutShort);
        return index;
    }

    /// <summary>What is left out of a rewrite is damage. Of a file that is all damage nothing would be left.</summary>
    private static void RefuseNoLedger(HistoryLedgerCut cut, HistoryLedgerIndex index)
    {
        if (cut.HoldsNothing && !index.IsEmpty)
            throw new InvalidOperationException("it holds no line of a ledger, and was left as it is");
    }

    /// <summary>
    /// Holds a ledger to <paramref name="limit"/>: writes the lines of the larger form smaller, and only then drops what
    /// <see cref="HistoryLedgerCut.HoldTo"/> drops, no more of either than the size asks. <paramref name="whole"/> is the
    /// text of the ledger <paramref name="index"/> is of with what is being added to it, and <paramref name="stream"/> the file under its lock.
    /// </summary>
    internal static HistoryHeld HoldTo(FileStream stream, string path, HistoryLedgerIndex index, Stream whole, HistoryLimit limit, IEnumerable<string> keep, string generator)
    {
        // Parsed whole to be written smaller, and not when it holds nothing that could be: near its limit a ledger comes here
        // with every record.
        using var converted = new MemoryStream();
        var (runs, lists) = HistoryLedgerConversion.HasLargerLines(whole) ? HistoryLedgerConversion.Convert(whole, converted) : (0, 0);
        // Two scenario lists with few names in common are no smaller for it.
        if (converted.Length >= whole.Length)
            (runs, lists) = (0, 0);
        var cut = HistoryLedgerCut.Read(runs + lists > 0 ? converted : whole, generator);
        RefuseNoLedger(cut, index);
        var held = cut.HoldTo(limit.Bytes, limit.Window, keep.ToHashSet(StringComparer.Ordinal));
        WriteOver(stream, path, cut.Write);
        return held with { WrittenSmaller = runs, ListsWrittenSmaller = lists, Bytes = stream.Length };
    }

    /// <summary>Called between the copy and the ledger being written over, so a fact can stop there as a killed process does.</summary>
    internal static readonly AsyncLocal<Action?> BeforeWritingOver = new();

    /// <summary>
    /// Writes a ledger over itself. The new text goes to a file beside it and to the disk first, under a name that says it is
    /// not whole; then it takes the name of the copy (<see cref="CopyBeside"/>), and only then is the ledger written over and
    /// the copy deleted. Emptied and written again, as every rewrite did before, a ledger whose writer was killed in between
    /// was gone. It is not renamed over the ledger, since Windows refuses that while the writer holds it, and letting go
    /// first would let another writer in (plans/HISTORY_SIZE_PLAN.md 2.7).
    /// </summary>
    internal static void WriteOver(FileStream stream, string path, Action<Stream> write)
    {
        var copy = CopyBeside(path);
        var unfinished = path + ".writing";
        try
        {
            using (var target = new FileStream(unfinished, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                write(target);
                target.Flush(flushToDisk: true);
            }
            File.Move(unfinished, copy);
        }
        catch
        {
            // Of no use to anybody. A killed process leaves it, and the next rewrite writes over it.
            try { File.Delete(unfinished); } catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
            throw;
        }
        BeforeWritingOver.Value?.Invoke();

        using (var whole = new FileStream(copy, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            stream.Seek(0, SeekOrigin.Begin);
            whole.CopyTo(stream);
            stream.SetLength(stream.Position);
            stream.Flush(flushToDisk: true);
        }
        File.Delete(copy);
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
    /// last verdict it was given, and counts its tries, which is what <c>attempts</c> has meant since v1
    /// and what the analyzer already reads as "passed on retry". A scenario only one attempt ran is kept
    /// as it is. What the attempts make of a scenario more than one ran, <see cref="RunProcesses"/> says.
    /// </summary>
    /// <param name="oldestFirst">The attempts, oldest first - by the run's <c>at</c>, never by path.</param>
    public static HistoryFragment Attempts(IReadOnlyList<HistoryFragment> oldestFirst) => Attempts(oldestFirst, idsHold: false);

    /// <summary>The same, where an attempt that is not among these may have shown that a test keeps its framework's id from one to the next (<see cref="RunProcesses.Lay"/>).</summary>
    internal static HistoryFragment Attempts(IReadOnlyList<HistoryFragment> oldestFirst, bool idsHold)
    {
        ArgumentNullException.ThrowIfNull(oldestFirst);
        if (oldestFirst.Count == 0) throw new ArgumentException("at least one attempt is needed", nameof(oldestFirst));
        if (oldestFirst.Count == 1 && oldestFirst[0].RanAgain is null) return oldestFirst[0];

        var deps = new SortedSet<string>(StringComparer.Ordinal);
        var anyDeps = false;
        var rows = RunProcesses.Lay([.. oldestFirst.Select(attempt => (IReadOnlyList<ProcessRow>)[.. Enumerable.Range(0, attempt.Roster.Count)
            .Select(i => new ProcessRow(attempt.Roster.Ids[i], attempt.TestKeys?[i], attempt.Run.ResultAt(i), attempt.Run.AttemptAt(i), attempt.RanAgain?[i], attempt.IsAnothers?[i] == true))])], idsHold);
        // The rule the line claims, one every attempt reaches (an attempt on an older package is reached through the
        // newer one's bridge, #192 R1), the rules it bridges besides, and each position as its attempt made it under each.
        // Attempts that share none, a step with patterns of its own, say, cannot all have their fingerprints on a line that claims one: it claims the
        // rule most of its rows can be read under, and a row of an attempt that does not reach that has none (#231).
        var foldRule = HistoryBridges.FoldRule(oldestFirst.Select(a => a.Run)) ?? HistoryBridges.WidestRule(rows.Select(row => oldestFirst[row.Process].Run));
        bool Reaches(HistoryRun run) => foldRule is null || run.ShapeSet is null || HistoryBridges.RulesOf(run).Contains(foldRule);
        var bridgeRules = foldRule is null ? [] : HistoryBridges.FoldBridges(oldestFirst.Select(a => a.Run).Where(Reaches), foldRule);
        var none = new HistoryBridges.Cell("", "", null, 0);

        var rosters = oldestFirst.Select(attempt => attempt.Roster.Entries().ToArray()).ToArray();
        var entries = rows.Select(row => rosters[row.First.Process][row.First.Position]).ToList();
        string[]? LinesOf(RunRow row) => oldestFirst[row.Process] is { Shapes: { } shapes } attempt && attempt.Run.CallSetAt(row.Position) is { } set
            ? set.Select(shapes.At).OfType<string>().ToArray()
            : null;
        var lines = rows.Select(LinesOf).ToArray();
        // A pass on a second try keeps the failure it recovered from - the evidence is the point.
        string? ErrorOf(RunRow row) => oldestFirst[row.Process].Run.ErrorAt(row.Position) ?? (row.Failure is { } failure ? oldestFirst[failure.Process].Run.ErrorAt(failure.Position) : null);
        var cells = rows.Select((row, n) =>
        {
            var (run, i) = (oldestFirst[row.Process].Run, row.Position);
            var under = foldRule is null || run.ShapeSet is null ? new HistoryBridges.Cell(run.ShapeSetAt(i), run.ShapeOrderedAt(i), lines[n])
                : Reaches(run) ? HistoryBridges.CellUnder(run, foldRule, i, lines[n]) : none;
            return (Result: run.ResultAt(i), row.Attempt, Duration: run.DurationAt(i), Calls: under.Calls ?? run.CallsAt(i), ShapeSet: under.Set, ShapeOrdered: under.Ordered, CallLines: under.Lines, Error: ErrorOf(row));
        }).ToList();
        var bridgeCells = bridgeRules.ToDictionary(rule => rule, rule => rows.Select((row, n) =>
            Reaches(oldestFirst[row.Process].Run) ? HistoryBridges.CellUnder(oldestFirst[row.Process].Run, rule, row.Position, lines[n]) : none).ToList(), StringComparer.Ordinal);
        foreach (var run in oldestFirst.Select(a => a.Run))
            if (run.Deps is { } attemptDeps)
            {
                anyDeps = true;
                foreach (var dep in attemptDeps) deps.Add(foldRule is null ? dep : HistoryBridges.PairUnder(run, foldRule, dep));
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
            PartialThreshold = oldestFirst.Select(a => a.Run.PartialThreshold).FirstOrDefault(threshold => threshold is not null),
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
            CallSets = index is null ? null : cells.Select(c => (IReadOnlyList<int>?)c.CallLines?.Select(l => index[l]).OrderBy(n => n).ToArray()).ToArray(),
            Errors = oldestFirst.Any(a => a.Run.Errors is not null) ? cells.Select(c => KeyOf(c.Error)).ToArray() : null,
            ErrorText = errorText,
            Deps = anyDeps ? deps.ToArray() : null,
            ServiceId = SharedServiceId(oldestFirst.Select(a => a.Run)),
            Generator = NewestGenerator(oldestFirst.Select(a => a.Run)),
            OldestGenerator = OldestGenerator(oldestFirst.Select(a => a.Run)),
            KeepsOrder = oldestFirst.Any(a => a.Run.KeepsOrder),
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
        IReadOnlyList<string>? Lines, string? Error, IReadOnlyList<HistoryBridges.Cell> Bridged);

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
                // A shard that does not name them leaves them unnamed, which is not the same as calls nobody made.
                IReadOnlyList<string>? own = run.CallSetAt(i) is { } set && shard.Shapes is { } shardShapes
                    ? set.Select(shardShapes.At).Where(line => line is not null).Select(line => line!).ToArray()
                    : null;
                var under = foldRule is null || run.ShapeSet is null ? new HistoryBridges.Cell(run.ShapeSetAt(i), run.ShapeOrderedAt(i), own) : HistoryBridges.CellUnder(run, foldRule, i, own);
                gathered.Add(new Held(s, i, entry, run.ResultAt(i), i < run.Attempts.Length ? run.Attempts[i] : HistoryFormat.AttemptUnknown, run.DurationAt(i),
                    under.Calls ?? run.CallsAt(i) ?? 0, under.Set ?? "", under.Ordered ?? "", under.Lines, run.ErrorAt(i),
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
        var foldedShapes = anyCallSets ? HistoryShapes.Create(held.SelectMany(h => h.Lines ?? [])) : null;
        var index = foldedShapes is null ? null : foldedShapes.Calls.Select((line, i) => (line, i)).ToDictionary(p => p.line, p => p.i, StringComparer.Ordinal);
        var callSets = index is null ? null
            : held.Select(h => (IReadOnlyList<int>?)h.Lines?.Select(line => index[line]).OrderBy(i => i).ToArray()).ToArray();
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
            OldestGenerator = OldestGenerator(shards.Select(s => s.Run)),
            KeepsOrder = shards.Any(s => s.Run.KeepsOrder),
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

    /// <summary>
    /// The oldest Kronikol of the lines being folded, empty when one of them names none: a shard that cannot read the smaller
    /// lines decides the form of the whole run's, whichever shard is the newest.
    /// </summary>
    private static string OldestGenerator(IEnumerable<HistoryRun> runs) => HistoryVersions.Oldest(runs.Select(r => r.OldestGenerator ?? r.Generator)) ?? "";

    /// <summary>
    /// The newest Kronikol of the lines being folded, as a run line names it (#192 R1), whichever of them ended last: beside
    /// <see cref="OldestGenerator"/> it says that the run is of two.
    /// </summary>
    private static string? NewestGenerator(IEnumerable<HistoryRun> runs) =>
        runs.Where(r => r.Generator is not null).OrderBy(r => HistoryVersions.Parse(r.Generator)).ThenBy(r => r.At).LastOrDefault()?.Generator;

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
