using System.Text;

namespace Kronikol.History;

/// <summary>The size a ledger is held to when runs are added to it, and what of it may go (<see cref="HistoryLedgerCut.HoldTo"/>).</summary>
/// <param name="Bytes">The most the file may weigh.</param>
/// <param name="Window">The runs of each suite and branch that go only when nothing else is left to.</param>
/// <param name="KeepBranches">Branches that never go whole.</param>
internal sealed record HistoryLimit(long Bytes, int Window, IReadOnlyCollection<string> KeepBranches)
{
    /// <summary>
    /// The runs of a branch a reader looks back to by default, and one more: the next run looks back to 50, and the newest
    /// one's own report, read again, to the 50 before it.
    /// </summary>
    public const int DefaultWindow = 51;
}

/// <summary>
/// A ledger held open under its lock while runs are added to it: read once, however many runs there are, and written once at
/// the end (plans/HISTORY_SIZE_PLAN.md 5.3). <c>record</c> read it up to three times for each suite, 12.8 seconds for a run of
/// eighteen on a ledger of 32 MB. Nobody else writes between the read and the write, so what a line was made against is what
/// the file still holds.
/// </summary>
internal sealed class HistoryLedgerSession : IDisposable
{
    private readonly FileStream _stream;
    private readonly string _path;
    private readonly string _generator;
    private readonly bool _empty;
    private readonly StringBuilder _added = new();
    private readonly HashSet<string> _recorded = new(StringComparer.Ordinal);

    private readonly bool _made;
    private readonly List<string> _madeFolders;

    private HistoryLedgerSession(FileStream stream, string path, string generator, bool made, List<string> madeFolders)
    {
        (_stream, _path, _generator, _made, _madeFolders) = (stream, path, generator, made, madeFolders);
        Index = HistoryLedgerIndex.Read(stream);
        _empty = Index.IsEmpty;
    }

    /// <summary>
    /// Opens the ledger at <paramref name="path"/> for writing, made when there is none, and reads it. Throws
    /// <see cref="HistoryLockTimeoutException"/> when another writer keeps it past the budget.
    /// </summary>
    public static HistoryLedgerSession Open(string path, string generator, HistoryLockBudget? budget = null)
    {
        var made = false;
        var madeFolders = new List<string>();
        var stream = HistoryLock.Retry(budget ?? HistoryLockBudget.Default, () =>
        {
            made = !File.Exists(path);
            // The deepest first, so that they can be taken back in that order.
            madeFolders.Clear();
            for (var folder = Path.GetDirectoryName(Path.GetFullPath(path)); !string.IsNullOrEmpty(folder) && !Directory.Exists(folder); folder = Path.GetDirectoryName(folder))
                madeFolders.Add(folder);
            return HistoryLock.OpenOrMake(path);
        });
        try
        {
            return new HistoryLedgerSession(stream, path, generator, made, madeFolders);
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }

    /// <summary>The ledger as it was read, with the lines added since.</summary>
    public HistoryLedgerIndex Index { get; }

    /// <summary>The same as every reader has it: what each run added is judged and bridged by.</summary>
    public HistoryLedger Ledger => Index.Ledger;

    /// <summary>
    /// Adds a run, in memory until <see cref="Save"/>. Not when the ledger holds it, nor when it held it and let it go; nor
    /// when the file is one this build must not write to.
    /// </summary>
    public HistoryAppendResult Add(HistoryRoster roster, HistoryRun run, HistoryShapes? shapes)
    {
        if (HistoryLedgerWriter.Refusal(_path, Index, run) is { } refused)
            return refused;
        if (!string.Equals(roster.Hash, run.RosterHash, StringComparison.Ordinal))
            return new HistoryAppendResult(HistoryAppendOutcome.Failed, $"its run names scenario list {run.RosterHash} and holds {roster.Hash}", 1);
        // A caller with no list to give (a run rebuilt from a report) writes a line without the references.
        if (shapes is null && (run.ShapesHash is not null || run.CallSets is not null))
            run = run with { ShapesHash = null, CallSets = null };

        if (_added.Length == 0)
            _added.Append(HistoryLedgerWriter.Opening(Index, _generator));
        foreach (var line in HistoryLedgerWriter.LinesOf(roster, run, shapes, Index))
        {
            _added.Append(line).Append('\n');
            Index.Add(line);
        }
        _recorded.Add(run.Stream);
        return new HistoryAppendResult(HistoryAppendOutcome.Appended, null, 1);
    }

    /// <summary>
    /// Writes what was added, and nothing when nothing was. Where the ledger with it is over <paramref name="limit"/>, the file
    /// is written again held to it, and what that took is returned; otherwise the lines are appended, and nothing else of the
    /// file is touched. <paramref name="readAgainst"/> is a branch the runs were read against, which stays as the ones they were
    /// recorded on do.
    /// </summary>
    public HistoryHeld? Save(HistoryLimit? limit = null, string? readAgainst = null)
    {
        if (_added.Length == 0)
            return null;
        var added = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(_added.ToString());
        _added.Clear();
        // A file with no line in it had none to keep, whatever it weighed.
        var before = _empty ? 0 : Index.Text.Length;
        if (limit is null || before + added.Length <= limit.Bytes)
        {
            HistoryLedgerWriter.Settle(_stream, _path, Index.Text, _empty);
            _stream.Seek(0, SeekOrigin.End);
            _stream.Write(added);
            _stream.Flush(flushToDisk: true);
            return null;
        }

        using var whole = new MemoryStream(checked((int)(before + added.Length)));
        if (!_empty)
        {
            Index.Text.Seek(0, SeekOrigin.Begin);
            Index.Text.CopyTo(whole);
        }
        whole.Write(added);
        return HistoryLedgerWriter.HoldTo(_stream, _path, Index, whole, limit, [.. limit.KeepBranches, .. _recorded, .. new[] { readAgainst }.OfType<string>()], _generator);
    }

    /// <summary>What the file weighs now.</summary>
    public long Length => _stream.Length;

    /// <summary>
    /// Lets the ledger go. A file made for runs of which none was then added is no ledger and goes with it, and so do the folders
    /// made for it, one of which by itself turns history on for whatever runs below it.
    /// </summary>
    public void Dispose()
    {
        var unused = _made && _stream.Length == 0;
        // Taken away while it is held, where that can be done: a writer that opened it in between would write to a file that has no name.
        if (unused && !OperatingSystem.IsWindows())
            File.Delete(_path);
        _stream.Dispose();
        if (!unused)
            return;
        try
        {
            if (new FileInfo(_path) is { Exists: true, Length: 0 })
                File.Delete(_path);
            foreach (var folder in _madeFolders)
                Directory.Delete(folder);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Somebody else has it by now, or something in it.
        }
    }
}
