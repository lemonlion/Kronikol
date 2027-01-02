using Kronikol.Reports;

namespace Kronikol.History;

/// <summary>What the processes of one run that wrote into one reports folder come to, on one suite, host and report.</summary>
/// <param name="Fragment">The leg as one fragment, its processes laid over each other.</param>
/// <param name="Processes">How many they were.</param>
internal sealed record RunLeg(HistoryFragment Fragment, int Processes);

/// <summary>A run's legs in one reports folder, and the processes some of whose scenarios are in none of them: their own files were not kept, or not given.</summary>
internal sealed record RunLegs(IReadOnlyList<RunLeg> Legs, IReadOnlyList<EarlierProcess> Lacking)
{
    private sealed record Process(HistoryFragment Fragment, EarlierProcess? Named, bool IsHere, bool IsElsewhere, (string? Suite, string? Host, string? Report) Leg);

    /// <summary>
    /// The processes of one run in one reports folder as fragments (#231, plans/HISTORY_READING_PLAN.md 5.4), for whoever records them: the one on top,
    /// those a rotation kept beneath it, and those the one on top writes down whose own fragments are not there. It is what a merge makes of the reports
    /// (<see cref="Reports.Merge.RunsOwnProcesses"/>), so the ledger and the merged report have the same scenarios. The leg of the fragment on top is the first; one
    /// on another host is folded beside it as a shard is, and another suite's is a run of its own.
    /// </summary>
    /// <param name="top">The fragment on top of the folder.</param>
    /// <param name="kept">Those kept beneath it that go by the same run id.</param>
    /// <param name="given">The processes whose files the command was given.</param>
    /// <param name="holder">What those in this folder are held by there.</param>
    public static RunLegs Of(HistoryFragment top, IEnumerable<HistoryFragment> kept, ProcessesGiven given, object holder)
    {
        var fragments = kept.ToList();
        var left = fragments.Where(k => EarlierProcess.IsOneRun(top.Run.Id, k.Run.At, top.Run.At)).Select(fragment => (Fragment: fragment, Mark: ProcessMark.Of(fragment))).ToList();
        // Which report its process wrote one of an older Kronikol does not say, and where the others are all of one it is of that.
        var reports = top.EarlierProcesses.Select(named => named.Report).Concat(left.Select(k => k.Fragment.Report)).Append(top.Report).OfType<string>().Distinct(StringComparer.Ordinal).ToList();
        var report = top.Report ?? (reports.Count == 1 ? reports[0] : null);
        // In the order they ran, as the one on top has them: no clock says it that is set back between two of them.
        var (before, marks, gaps) = (new List<Process>(), new List<ProcessMark> { ProcessMark.Of(top) }, new List<((string?, string?, string?) Leg, EarlierProcess Named)>());
        foreach (var named in top.EarlierProcesses)
        {
            var (mark, leg) = (ProcessMark.Of(top.Run.Id, named, top.Host), (named.Suite, named.Host, report is not null && named.Wrote(report) ? report : named.Report));
            marks.Add(mark);
            var at = left.FindIndex(k => k.Mark.IsOne(mark) && IsIn(k.Fragment, named.Directory));
            if (at < 0)
                at = left.FindIndex(k => k.Mark.IsOne(mark) && (k.Fragment.Process is null || k.Fragment.Process == named.Number));
            if (at < 0)
                at = left.FindIndex(k => k.Mark.IsOne(mark) && !top.EarlierProcesses.Any(other => other.Number == k.Fragment.Process && ProcessMark.Of(top.Run.Id, other, top.Host).IsOne(k.Mark)));
            if (at >= 0)
            {
                before.Add(new Process(left[at].Fragment, named, IsHere: true, given.IsElsewhere(left[at].Mark, holder), leg));
                left.RemoveAt(at);
            }
            else if (!given.IsElsewhere(mark, holder) && given.SpeaksFor(mark, holder))
                // The folder its report was moved to can be here and hold another process's fragment, which had taken the place of its own by then.
                before.Add(new Process(FailuresOf(named, top), fragments.Exists(k => IsIn(k, named.Directory)) ? named with { Directory = null } : named, IsHere: false, IsElsewhere: false, leg));
            else
                // It counts with another's folder, and what it ran again of this one's no row here says.
                gaps.Add((leg, named));
        }
        // What the fragment on top does not name, an older Kronikol having written it or the process before it: by its clock. One run written again, a capture that was ingested
        // twice, is named by nobody, since it is the one that took its place.
        foreach (var (fragment, mark) in left.OrderBy(k => k.Mark.At).ThenBy(k => k.Fragment.Place?.Length).ThenBy(k => k.Fragment.Place, StringComparer.Ordinal))
        {
            if (marks.Exists(mark.IsWrittenAgain))
                continue;
            marks.Add(mark);
            var leg = (fragment.Run.Suite, HistoryHost.IsOne(fragment.Host, top.Host) ? top.Host : fragment.Host, fragment.Report ?? report);
            var at = before.FindIndex(process => process.Fragment.Run.At > mark.At);
            before.Insert(at < 0 ? before.Count : at, new Process(fragment, null, IsHere: true, given.IsElsewhere(mark, holder), leg));
        }

        var own = new Process(top, null, IsHere: true, IsElsewhere: false, (top.Run.Suite, top.Host, report));
        static bool HasPasses(HistoryFragment fragment) => fragment.Run.Results.Any(result => RunProcesses.IsVerdict(result) && !RunProcesses.IsFailure(result));
        var lacking = before.Select((process, n) => (process.Leg, process.IsHere, Process: process.Named?.Missing(
            [.. before.Take(n).Where(one => one.Leg == process.Leg).Select(one => (one.Named?.Failures ?? [], one.IsHere && HasPasses(one.Fragment))),
                .. gaps.Where(one => one.Leg == process.Leg && one.Named.Number < process.Named.Number).Select(one => (one.Named.Failures, one.Named.Scenarios > one.Named.Failed))])))
            .Where(one => !one.IsHere && one.Process!.RanAlone).ToList();
        var legs = before.Append(own).GroupBy(process => process.Leg).OrderByDescending(leg => leg.Key == own.Leg)
            .Select(leg => Laid([.. leg], own, top.Place, aGap: gaps.Exists(gap => gap.Leg == leg.Key))).OfType<RunLeg>()
            // Where scenarios are known to be missing the run is not whole, and what is not there was not taken out of the suite.
            .Select(leg => !lacking.Exists(process => process.Leg.Suite == leg.Fragment.Run.Suite) ? leg : leg with { Fragment = leg.Fragment with { Run = leg.Fragment.Run with { Partial = true } } });
        return new RunLegs([.. legs], [.. lacking.Select(one => one.Process!)]);
    }

    /// <summary>Whether a fragment was found in the folder a later process names.</summary>
    private static bool IsIn(HistoryFragment fragment, string? directory) =>
        directory is not null && fragment.Place is { } place && string.Equals(Path.GetFileName(Path.GetDirectoryName(place)), Path.GetFileName(directory), StringComparison.OrdinalIgnoreCase);

    private static RunLeg? Laid(IReadOnlyList<Process> processes, Process own, string? place, bool aGap)
    {
        // Where one of them is not here, what is written down says which failures ran again; where all are, their rows do.
        var allAreHere = !aGap && processes.All(process => process.IsHere);
        var fragments = processes.Select(process => process.Fragment with
        {
            // A row of one that counts with another folder's is that one's, but where a process here ran it again.
            RanAgain = process.IsElsewhere ? [.. Enumerable.Repeat<bool?>(true, process.Fragment.Roster.Count)]
                : processes.Count == 1 && allAreHere ? null
                : process.Named?.RanAgain([.. Enumerable.Range(0, process.Fragment.Roster.Count).Select(i => (process.Fragment.Roster.Ids[i], process.Fragment.TestKeys?[i], process.Fragment.Run.ResultAt(i)))], allAreHere)
        }).ToList();
        var laid = fragments.Count == 1 && fragments[0].RanAgain is null ? fragments[0] : HistoryFold.Attempts(fragments, processes.Any(process => process.Named?.TestIdsHold == true));
        return laid.Roster.Count == 0 && !processes.Contains(own) ? null : new RunLeg(laid with { Host = processes[0].Leg.Host, Place = place }, processes.Count);
    }

    /// <summary>
    /// A process known only by what a later one wrote down of it, as a fragment: a position for each failure, with no fingerprint, no time and no calls, and with no known end where the
    /// test never had one. What the run is (its branch, its commit) is what it is for the one on top.
    /// </summary>
    private static HistoryFragment FailuresOf(EarlierProcess named, HistoryFragment top)
    {
        var roster = HistoryRoster.Create(named.Suite, [.. named.Failures.Select(f => new HistoryRosterEntry(f.StableId, f.Name, f.Feature, null))]);
        var keys = named.Failures.Select(f => f.NeverEnded ? null : HistoryRunBuilder.ErrorKey(f.Error)).ToArray();
        var texts = keys.OfType<string>().Distinct(StringComparer.Ordinal).Select((text, n) => (Text: text, Key: "e" + (n + 1).ToString(System.Globalization.CultureInfo.InvariantCulture))).ToArray();
        var of = texts.ToDictionary(t => t.Text, t => t.Key, StringComparer.Ordinal);
        return new HistoryFragment(top.Version, roster, new HistoryRun
        {
            Id = top.Run.Id, Suite = named.Suite, Partial = top.Run.Partial, PartialThreshold = top.Run.PartialThreshold, At = named.At,
            Branch = top.Run.Branch, Commit = top.Run.Commit, Provider = top.Run.Provider, Url = top.Run.Url, Shards = 1, RosterHash = roster.Hash,
            Results = string.Concat(named.Failures.Select(f => f.NeverEnded ? HistoryFormat.Unknown : HistoryFormat.Failed)), Attempts = string.Concat(named.Failures.Select(f => HistoryFormat.AttemptChar(f.Attempt))),
            Errors = [.. keys.Select(key => key is null ? null : of[key])], ErrorText = texts.ToDictionary(t => t.Key, t => t.Text, StringComparer.Ordinal),
            ServiceId = top.Run.ServiceId, Generator = top.Run.Generator
        }) { Generator = top.Generator, Host = named.Host, Report = named.Report, Place = top.Place, TestKeys = [.. named.Failures.Select(f => f.Test)] };
    }
}
