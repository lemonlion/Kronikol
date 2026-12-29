using Kronikol.History;
using Kronikol.Reports;
namespace Exp;
public static class Looking
{
    [Story]
    public static void Look(string[] args)
    {
        var (seed, upTo) = (int.Parse(args[0]), int.Parse(args[1]));
        var o = Worlds.Options.Of(args.Skip(2));
        var steps = Worlds.Script(seed, o, out var projects);
        foreach (var p in projects) Console.WriteLine($"{p.Name}: upgrade {p.UpgradeAt}, {p.Tests.Count} tests, {p.Tests.Count(t => projects.Any(q => q != p && q.Tests.Any(x => x.Name == t.Name)))} of names others have: {string.Join(", ", projects.Where(q => q != p).Select(q => $"{q.Name} {p.Tests.Count(t => q.Tests.Any(x => x.Name == t.Name))}"))}");
        using var sim = new Sim(false);
        Worlds.Play(sim, [.. steps.Where(s => s.Run <= upTo)], projects, o);
        var ledger = HistoryLedgerReader.Read(sim.Ledger, 0).Ledger!;
        foreach (var suite in ledger.Suites)
            foreach (var run in ledger.Runs(suite))
                Console.WriteLine($"{suite ?? "-"} {run.Id} {run.Branch} {run.Commit} tests {run.Results.Length} partial {run.Partial} aliases {run.Aliases?.Count ?? 0} by {run.Generator}");
        foreach (var suite in ledger.Suites.Where(s => s is not null))
        {
            var last = ledger.LatestRun(suite)!;
            var reading = ledger.For(last, aliases: sim.Renames);
            Console.WriteLine($"{suite} reads: {string.Join(" ", reading.PriorRuns(last, last.Stream, 50).Select(r => r.Id + "(" + r.Results.Length + ")"))}");
        }
    }

    /// <summary>Series [seed] [start of a reading's title, _ for a blank] [part of a test's name, _ for a blank] [switches]: the test in that reading, as it was and named all along.</summary>
    [Story]
    public static void Series(string[] args)
    {
        var o = Worlds.Options.Of(args.Skip(3));
        var steps = Worlds.Script(int.Parse(args[0]), o, out var projects);
        using var one = new Sim(false); using var two = new Sim(true);
        var was = Worlds.Play(one, steps, projects, o); var all = Worlds.Play(two, steps, projects, o);
        for (var i = 0; i < was.Count; i++)
            if (was[i].Title.StartsWith(args[1].Replace('_', ' ')))
                foreach (var (which, verdicts) in new[] { ("as it was  ", was[i].Verdicts), ("named      ", all[i].Verdicts) })
                    foreach (var e in (verdicts.BySuite.Count > 0 ? verdicts.BySuite.SelectMany(s => s.Scenarios) : verdicts.Scenarios).Where(e => e.Name.Contains(args[2].Replace('_', ' '))))
                        Console.WriteLine($"{was[i].Title} | {which} {string.Concat(e.Points.Select(p => p.Result))} {e.VerdictNames}: {e.Evidence} | reads {string.Join(" ", verdicts.Runs.Select(r => r.RunId.Replace("gh:", "").Replace(":1", "") + (r.Partial ? "p" : "")))}");
    }
}
