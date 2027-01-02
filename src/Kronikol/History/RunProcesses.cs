namespace Kronikol.History;

/// <summary>A scenario as one process of a run ran it: what laying a run's processes over each other reads of it.</summary>
/// <param name="Id">Its stable id. Two rows of a data-driven test that look alike share one.</param>
/// <param name="Test">The id the framework gave the test, as <see cref="RunProcesses.TestKey"/> writes it; null where nothing says.</param>
/// <param name="Result">What it ended as, in the ledger's alphabet (<see cref="HistoryFormat"/>).</param>
/// <param name="Attempt">The tries it took in that process, where the runner says.</param>
/// <param name="RanAgain">
/// Where a process of the run is not among those given, whether a later one gave it a verdict too, as that one wrote it down (<see cref="Reports.EarlierProcess"/>): false
/// where none did, and it stands; true where one did, and what it then ended as is not known where that one is not here; and null where nothing says.
/// </param>
/// <param name="IsAnothers">Whether it is known to be of another leg of the run, a shard or a target framework, whose tests none of the processes given runs again.</param>
internal readonly record struct ProcessRow(string Id, string? Test, char Result, int? Attempt, bool? RanAgain = null, bool IsAnothers = false);

/// <summary>A scenario of the whole run: where the result that stands for it was given.</summary>
/// <param name="Process">The process, by its place among those given.</param>
/// <param name="Position">Its place in that process.</param>
/// <param name="Attempt">The tries it took over all the processes, null where one of them says and it took one.</param>
/// <param name="Failure">The last failure before it, which a pass on a second try keeps as the evidence of the first; null where there was none.</param>
/// <param name="First">Where the run first ran it, by whose name it goes.</param>
internal sealed record RunRow(int Process, int Position, int? Attempt, (int Process, int Position)? Failure, (int Process, int Position) First);

/// <summary>
/// The processes of one run laid over each other (#231, plans/HISTORY_READING_PLAN.md 5.4): a runner's retry extension, or a second step of
/// one CI job, runs again in a new process under the same run id and in the same reports folder. The one place that says what the run
/// makes of a scenario more than one of them ran, so the merged report, the line <c>history record</c> writes and the one a run amends itself
/// cannot say three things:
/// <list type="bullet">
/// <item>A verdict is replaced only by a verdict. A second step whose tests skip themselves for want of an environment does not take the
/// place of the first one's failure, or of its pass.</item>
/// <item>A try counts where the one before it failed. A pass that is run again is a pass, and not a pass on a second try.</item>
/// <item>Two rows that share a stable id are told apart by the id the framework gave each test. Where that does not settle which of them ran
/// again, a failure stays.</item>
/// </list>
/// </summary>
internal static class RunProcesses
{
    /// <summary>
    /// A test that never ended, on a host that has such reported as failed (<c>IngestRequest.ResultWhenUnknown</c>): a failure to whoever has the run's report, and to the ledger,
    /// which has its own word for it (<see cref="HistoryFormat.Unknown"/>), a result nobody knows. No ledger and no fragment has this one.
    /// </summary>
    public const char NeverEnded = 'X';

    /// <summary>
    /// Whether a result says how the scenario ended: a pass, a failure, or a pass with a bypassed step. A skip does not, nor does a result the
    /// runner never gave. Wider than <see cref="HistoryFormat.IsRealVerdict"/>, which is what the rates are counted over.
    /// </summary>
    public static bool IsVerdict(char result) => IsFailure(result) || result is HistoryFormat.Passed or HistoryFormat.Bypassed;

    /// <summary>Whether a result is a failure, given by the runner or by the host's word.</summary>
    public static bool IsFailure(char result) => result is HistoryFormat.Failed or NeverEnded;

    /// <summary>
    /// The framework's own id for a test as a fragment and <c>Run.json</c> hold it: eight digits are enough among the few rows that share a
    /// stable id, and a framework's ids run to hundreds of characters.
    /// </summary>
    public static string? TestKey(string? testId) => string.IsNullOrEmpty(testId) ? null : InteractionShape.Hash8(testId);

    /// <summary>
    /// The tries two processes made of one scenario: every failure, and the pass at the end where there is one. The pass an earlier process
    /// ended on is not a try of the later one's. Null where neither says and it was one.
    /// </summary>
    public static int? Tries(char earlierResult, int? earlier, int? later)
    {
        var tries = (earlier ?? 1) + (later ?? 1) - (IsFailure(earlierResult) ? 0 : 1);
        return tries == 1 && earlier is null && later is null ? null : tries;
    }

    /// <summary>
    /// The scenarios of the run, each once, in the order the run first ran them. One that is known to have been given another verdict, by a
    /// process that is not among those given, is left out: what it ended as is not known.
    /// </summary>
    /// <param name="oldestFirst">The processes, oldest first.</param>
    /// <param name="idsHold">Whether the framework's ids are known to be the same from process to process, by one that is not among these.</param>
    public static IReadOnlyList<RunRow> Lay(IReadOnlyList<IReadOnlyList<ProcessRow>> oldestFirst, bool idsHold = false)
    {
        ArgumentNullException.ThrowIfNull(oldestFirst);
        var rows = new List<Row>();
        // Whether the ids the framework gives its tests are the same from process to process at all: one that two of them have says so of every other, wherever
        // among them they are. What is not a test has an id its host gave it, which says nothing of the framework's.
        idsHold = idsHold || oldestFirst.SelectMany(ran => ran.Where(r => r.Result != HistoryFormat.NotATest && r.Test is not null).Select(r => (r.Id, r.Test)).Distinct())
            .GroupBy(test => test).Any(test => test.Skip(1).Any());

        for (var process = 0; process < oldestFirst.Count; process++)
        {
            var ran = oldestFirst[process];
            var goesTo = Over([.. rows.Select(row => new HeldRow(row.Id, row.Tests, row.Result, row.RanAgain == false, row.IsAnothers))], ran, idsHold);

            for (var position = 0; position < ran.Count; position++)
            {
                var it = ran[position];
                if (goesTo[position] is { } known)
                    rows[known].RunAgain(process, position, it);
                else
                    rows.Add(new Row(process, position, it));
            }
        }

        return [.. rows.Where(row => row.RanAgain != true).Select(row => new RunRow(row.Process, row.Position, row.Attempt, row.Failure, row.First))];
    }

    /// <summary>
    /// Which of a run's scenarios so far each row of a later process is, null for one that had not run before. The one step both the reader takes who lays a
    /// run's processes over each other, and a process that writes down which of the scenarios before it it ran again (<see cref="Reports.EarlierProcess"/>),
    /// so that the two agree.
    /// </summary>
    /// <param name="held">The scenarios so far.</param>
    /// <param name="ran">The later process's rows.</param>
    /// <param name="idsHold">Whether the framework's ids are known to be the same from process to process, by any test.</param>
    public static int?[] Over(IReadOnlyList<HeldRow> held, IReadOnlyList<ProcessRow> ran, bool idsHold)
    {
        var goesTo = new int?[ran.Count];
        // What is not a test is each process's own: the traffic an ingest could not attribute, which no later process ran again.
        var again = Enumerable.Range(0, ran.Count).Where(i => ran[i].Result != HistoryFormat.NotATest).ToLookup(i => ran[i].Id, StringComparer.Ordinal);
        foreach (var alike in Enumerable.Range(0, held.Count).Where(h => held[h].Result != HistoryFormat.NotATest && !held[h].IsAnothers && again.Contains(held[h].Id)).GroupBy(h => held[h].Id, StringComparer.Ordinal))
        {
            // First those that ended in a verdict, over the scenarios no process is known to have left as they are; then those that did not, which
            // change no verdict and may be any that is left.
            var open = alike.Where(h => !held[h].IsLast).ToList();
            var taken = new HashSet<int>();
            foreach (var round in new[] { again[alike.Key].Where(i => IsVerdict(ran[i].Result)).ToList(), again[alike.Key].Where(i => !IsVerdict(ran[i].Result)).ToList() })
            {
                var pairs = Pair([.. open.Select(h => held[h])], [.. round.Select(i => ran[i])], idsHold);
                for (var i = 0; i < round.Count; i++)
                    if (pairs[i] is { } at)
                        taken.Add((goesTo[round[i]] = open[at])!.Value);
                open = [.. alike.Where(h => !taken.Contains(h))];
            }
        }
        return goesTo;
    }

    /// <summary>
    /// Which of the scenarios held under one stable id each row of a later process is, null for one that had not run before. By the framework's
    /// ids where the two share one; and where those say nothing (a framework that mints them anew in each process, a file that does not hold
    /// them) the k-th for the k-th when the later process ran as many, for it then ran them all.
    /// </summary>
    private static int?[] Pair(IReadOnlyList<HeldRow> held, IReadOnlyList<ProcessRow> again, bool idsHold)
    {
        var pairs = new int?[again.Count];
        // One of each is one test, whatever its framework calls it this time: unless its ids are known to hold, and say that these are two.
        if (held.Count == 1 && again.Count == 1 && (!idsHold || again[0].Test is not { } one || held[0].Tests.Count == 0 || held[0].Tests.Contains(one)))
        {
            pairs[0] = 0;
            return pairs;
        }

        var heldLeft = Enumerable.Range(0, held.Count).ToList();
        var againLeft = Enumerable.Range(0, again.Count).ToList();
        foreach (var test in again.Select(a => a.Test).OfType<string>().Distinct(StringComparer.Ordinal).ToList())
        {
            var its = heldLeft.Where(h => held[h].Tests.Contains(test)).ToArray();
            if (its.Length > 0)
                Settle(its, [.. againLeft.Where(a => string.Equals(again[a].Test, test, StringComparison.Ordinal))]);
        }

        // Where the ids tell these tests apart, one that has an id no other goes by can only be one whose id is not known, as a ledger's line does not say
        // it of a pass.
        if (idsHold || pairs.Any(p => p is not null))
            Settle([.. heldLeft.Where(h => held[h].Tests.Count == 0)], [.. againLeft.Where(a => again[a].Test is not null)]);
        else
            Settle([.. heldLeft], [.. againLeft]);
        Settle([.. heldLeft], [.. againLeft.Where(a => again[a].Test is null)]);
        return pairs;

        void Settle(int[] theirs, int[] ours)
        {
            var all = ours.Length >= theirs.Length;
            var open = theirs.ToList();
            for (var k = 0; k < ours.Length && open.Count > 0; k++)
            {
                var a = ours[k];
                // Fewer ran again than are held, and nothing says which: like goes to like, so that a pass is laid over a pass and the failure stays.
                var h = all ? theirs[k] : open.OrderBy(h => Unlike(held[h].Result, again[a].Result)).First();
                pairs[a] = h;
                open.Remove(h);
                heldLeft.Remove(h);
                againLeft.Remove(a);
            }
        }

        static int Unlike(char held, char again) =>
            IsFailure(held) == IsFailure(again) && IsVerdict(held) == IsVerdict(again) ? 0 : !IsVerdict(held) ? 1 : 2;
    }

    /// <summary>A scenario of the run so far, which a later process's rows are compared with.</summary>
    /// <param name="Id">Its stable id.</param>
    /// <param name="Tests">The ids its test went by in the processes that ran it; none where nothing says.</param>
    /// <param name="Result">What it ended as.</param>
    /// <param name="IsLast">Whether no later process is known to have given it another verdict.</param>
    /// <param name="IsAnothers">Whether it is another leg's, and no later process's here to run again (<see cref="ProcessRow.IsAnothers"/>).</param>
    public readonly record struct HeldRow(string Id, IReadOnlyCollection<string> Tests, char Result, bool IsLast = false, bool IsAnothers = false);

    /// <summary>A scenario of the run while its processes are laid over each other.</summary>
    private sealed class Row(int process, int position, ProcessRow first)
    {
        private readonly HashSet<string> _tests = first.Test is { } test ? [test] : [];

        public string Id => first.Id;
        public bool IsAnothers => first.IsAnothers;
        public (int, int) First { get; } = (process, position);
        public int Process { get; private set; } = process;
        public int Position { get; private set; } = position;
        public char Result { get; private set; } = first.Result;
        public int? Attempt { get; private set; } = first.Attempt;
        public bool? RanAgain { get; private set; } = first.RanAgain;
        public (int, int)? Failure { get; private set; }
        public IReadOnlyCollection<string> Tests => _tests;

        public void RunAgain(int process, int position, ProcessRow later)
        {
            if (later.Test is { } test)
                _tests.Add(test);
            // No verdict takes the place of none, and none of a verdict.
            if (IsVerdict(Result) && !IsVerdict(later.Result))
                return;
            Attempt = IsVerdict(Result) ? Tries(Result, Attempt, later.Attempt) : later.Attempt;
            if (IsFailure(Result))
                Failure = (Process, Position);
            (Process, Position, Result, RanAgain) = (process, position, later.Result, later.RanAgain);
        }
    }
}
