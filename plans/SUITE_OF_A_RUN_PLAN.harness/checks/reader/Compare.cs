using Kronikol.History;

namespace Exp;

/// <summary>How a reading of a story as it was differs from the reading of it with the name all along, by what kind of difference it is.</summary>
public static class Compare
{
    public sealed record Found(string Kind, string Text);

    private static string Key(ScenarioHistory e) => $"{e.SuiteShown}|{e.Feature} › {e.Name}#{e.Slot}";

    public static List<Found> Of(HistoryVerdicts was, HistoryVerdicts named)
    {
        var found = new List<Found>();
        var by = named.Scenarios.GroupBy(Key).ToDictionary(g => g.Key, g => g.ToList());
        var untouched = true;
        foreach (var e in was.Scenarios)
        {
            if (!by.TryGetValue(Key(e), out var list) || list.Count == 0) { found.Add(new("KEY", $"{Key(e)} is not in the other")); continue; }
            var o = list[0];
            var mine = e.Points.SkipLast(1).GroupBy(p => p.RunId).ToDictionary(g => g.Key, g => g.Last().Result);
            var theirs = o.Points.SkipLast(1).GroupBy(p => p.RunId).ToDictionary(g => g.Key, g => g.Last().Result);
            var text = $"{Key(e)}: {string.Concat(e.Points.Select(p => p.Result))} {e.VerdictNames} against {string.Concat(o.Points.Select(p => p.Result))} {o.VerdictNames}";
            var wrong = mine.Where(p => p.Value is 'P' or 'F' && (!theirs.TryGetValue(p.Key, out var t) || t != p.Value)).ToList();
            var gone = theirs.Where(p => p.Value is 'P' or 'F' && !mine.ContainsKey(p.Key)).ToList();
            var doubt = theirs.Where(p => p.Value is 'P' or 'F' && mine.TryGetValue(p.Key, out var m) && m is not ('P' or 'F')).ToList();
            if (wrong.Count > 0) found.Add(new("WRONG", $"{text} — {string.Join(", ", wrong.Take(4).Select(w => $"{w.Value} in {w.Key} where it is {(theirs.TryGetValue(w.Key, out var t) ? t : '-')}"))}"));
            if (gone.Count > 0) found.Add(new("LOST", $"{text} — {string.Join(", ", gone.Take(4).Select(w => $"{w.Value} in {w.Key}"))}"));
            if (doubt.Count > 0) found.Add(new("DOUBT", text));
            if (wrong.Count + gone.Count + doubt.Count == 0 && e.VerdictNames != o.VerdictNames) found.Add(new("VERDICT", $"{text} — {e.Evidence} | {o.Evidence}"));
            else if (wrong.Count + gone.Count + doubt.Count == 0 && e.Evidence != o.Evidence) found.Add(new("EVIDENCE", $"{Key(e)}: {e.Evidence} | {o.Evidence}"));
            untouched &= wrong.Count + gone.Count + doubt.Count == 0;
            list.RemoveAt(0);
        }
        static string A(AbsentScenario a) => $"{a.SuiteShown}|{a.Feature} › {a.Name} in {a.LastRunId}";
        foreach (var a in was.Absent.Select(A).Except(named.Absent.Select(A))) found.Add(new("ABSENT+", a));
        foreach (var a in named.Absent.Select(A).Except(was.Absent.Select(A))) found.Add(new("ABSENT-", a));
        static string F(FailingOutside a) => $"{a.SuiteShown}|{a.Feature} › {a.Name} in {a.RunId}";
        foreach (var a in was.FailingOutside.Select(F).Except(named.FailingOutside.Select(F))) found.Add(new("OUTSIDE+", a));
        foreach (var a in named.FailingOutside.Select(F).Except(was.FailingOutside.Select(F))) found.Add(new("OUTSIDE-", a));
        foreach (var d in was.NewDependencies.Except(named.NewDependencies)) found.Add(new("DEPENDENCY+", d));
        foreach (var d in named.NewDependencies.Except(was.NewDependencies)) found.Add(new("DEPENDENCY-", d));
        foreach (var (a, b) in Parts(was).Zip(Parts(named)))
        {
            var (x, y) = (a.Runs.SkipLast(1).Select(r => r.RunId).ToList(), b.Runs.SkipLast(1).Select(r => r.RunId).ToList());
            if (x.Except(y).ToList() is { Count: > 0 } more) found.Add(new("RUNS+", $"{a.Suite}: reads {string.Join(", ", more.Take(5))}"));
            if (y.Except(x).ToList() is { Count: > 0 } less) found.Add(new("RUNS-", $"{a.Suite}: does not read {string.Join(", ", less.Take(5))}"));
            if (x.Count == y.Count && !x.SequenceEqual(y) && !x.Except(y).Any()) found.Add(new("ORDER", $"{a.Suite}: {string.Join(", ", x)} | {string.Join(", ", y)}"));
            if (a.Partial != b.Partial) found.Add(new("PARTIAL", $"{a.Suite}: {a.Partial} against {b.Partial}"));
            if (a.PreviousFullCount != b.PreviousFullCount) found.Add(new("PREVIOUSFULL", $"{a.Suite}: {a.PreviousFullCount} against {b.PreviousFullCount}"));
            var pb = b.Runs.GroupBy(r => r.RunId).ToDictionary(g => g.Key, g => g.Last());
            foreach (var r in a.Runs)
                if (pb.TryGetValue(r.RunId, out var other) && r.Partial != other.Partial) { found.Add(new("RUNPARTIAL", $"{a.Suite}: {r.RunId} {r.Partial} against {other.Partial}")); break; }
            foreach (var r in a.Runs)
                if (pb.TryGetValue(r.RunId, out var other) && (r.Passed, r.Failed, r.Total) != (other.Passed, other.Failed, other.Total)) { found.Add(new("RUNCOUNTS", $"{a.Suite}: {r.RunId} {r.Passed}/{r.Failed}/{r.Total} against {other.Passed}/{other.Failed}/{other.Total}")); break; }
            foreach (var r in a.Runs)
                if (pb.TryGetValue(r.RunId, out var other) && r.Degraded != other.Degraded) { found.Add(new("RUNDEGRADED", $"{a.Suite}: {r.RunId} {r.Degraded} against {other.Degraded}")); break; }
        }
        var (tripped, trips) = (Sim.NewFailures(was), Sim.NewFailures(named));
        if (tripped.Count > 0 != trips.Count > 0)
            found.Add(new(untouched ? "GATE" : "GATE?", $"{(tripped.Count > 0 ? "FAILED on " + string.Join(", ", tripped.Take(3)) : "passed")} against {(trips.Count > 0 ? "FAILED on " + string.Join(", ", trips.Take(3)) : "passed")}"));
        return found;
    }

    private static IReadOnlyList<HistoryVerdicts> Parts(HistoryVerdicts v) => v.BySuite.Count > 0 ? v.BySuite : [v];
}
