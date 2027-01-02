using Kronikol.Reports;

namespace Kronikol.History;

/// <summary>
/// What a process that goes over its run's line in the ledger knows of the ones whose results the line holds (#231, plans/HISTORY_READING_PLAN.md 5.4). The line says what each
/// scenario came to, and neither which test a row is nor which process ran it: another suite's leg, a target framework with a folder of its own, or an earlier
/// try of this one. Without it the pass of one target framework went over another's failure as its second try.
/// </summary>
/// <param name="TestKeys">The framework's own id of each of its tests (<see cref="HistoryFragment.TestKeys"/>).</param>
/// <param name="Before">The processes of the run that wrote into its reports folder before it, with every scenario they left (<see cref="EarlierProcess.Left"/>).</param>
/// <param name="Report">The report it writes.</param>
/// <param name="Host">What it runs on.</param>
/// <param name="IsPartial">Whether scenarios are a part of the suite's, by the ledger and the host's word.</param>
internal sealed record AmendingProcess(IReadOnlyList<string?>? TestKeys, IReadOnlyList<EarlierProcess> Before, string? Report, string? Host, Func<HistoryRoster, bool?>? IsPartial)
{
    /// <summary>Whether this process has a part in the line already, by a report it wrote under another name.</summary>
    public bool WroteTheLine { get; init; }

    /// <summary>
    /// Whether the line has the run already, and this is the run written again: a capture that was ingested a second time, or one run drawn twice. It then holds a row for each of
    /// the run's, with the same end and the same time it took, and ended no earlier, but where this very process wrote both. Two shards that end together took each their own time.
    /// </summary>
    public bool IsWrittenAgain(HistoryFragment line, HistoryFragment own)
    {
        if (!WroteTheLine && line.Run.At.ToUnixTimeSeconds() < own.Run.At.ToUnixTimeSeconds())
            return false;
        static (string, char, int?, int?) Row(HistoryFragment of, int i) => (of.Roster.Ids[i], of.Run.ResultAt(i), of.Run.AttemptAt(i), of.Run.DurationAt(i));
        var there = Enumerable.Range(0, line.Roster.Count).GroupBy(i => Row(line, i)).ToDictionary(alike => alike.Key, alike => alike.Count());
        return Enumerable.Range(0, own.Roster.Count).All(i => there.TryGetValue(Row(own, i), out var left) && (there[Row(own, i)] = left - 1) >= 0);
    }

    /// <summary>
    /// The line with this process's results: over those of its own leg's earlier tries, and beside every other, as a shard is. A line of more than a day
    /// before is another run's that has the id, where a host sets one id for all its runs, and the newest run is what the id stands for.
    /// </summary>
    public HistoryFragment Over(HistoryFragment line, HistoryFragment own)
    {
        if (!EarlierProcess.IsOneRun(own.Run.Id, line.Run.At, own.Run.At))
            return own;
        var leg = Before.Where(process => process.IsOf(Report, own.Run.Suite, Host)).ToList();
        if (leg.Count == 0)
        {
            var folded = HistoryFold.Fold([line, own])[0];
            return new HistoryFragment(HistoryFormat.Version, folded.Roster, folded.Run, folded.Shapes);
        }

        own = own with { TestKeys = TestKeys };
        // One an older Kronikol wrote does not say what it ran, so any row can be its.
        if (leg.Exists(process => process.Left is null))
            return HistoryFold.Attempts([line, own]);

        // Each row the leg left is one of the line's that ended as it did; the others are another's, and nothing goes over them. A test that never ended is that in the line,
        // whether the run's report has it as passed or as failed.
        var left = leg.SelectMany(process => process.Left!).GroupBy(ran => (ran.StableId, Result: ran.Result == RunProcesses.NeverEnded ? HistoryFormat.Unknown : ran.Result))
            .ToDictionary(its => its.Key, its => new Queue<EarlierProcess.RanScenario>(its));
        var (keys, isAnothers) = (new string?[line.Roster.Count], new bool[line.Roster.Count]);
        for (var i = 0; i < line.Roster.Count; i++)
        {
            if (line.Run.ResultAt(i) == HistoryFormat.NotATest)
                continue;
            if (left.TryGetValue((line.Roster.Ids[i], line.Run.ResultAt(i)), out var its) && its.TryDequeue(out var ran))
                keys[i] = ran.Test;
            else
                isAnothers[i] = true;
        }
        return HistoryFold.Attempts([line with { TestKeys = keys, IsAnothers = isAnothers }, own], leg.Exists(process => process.TestIdsHold));
    }
}
