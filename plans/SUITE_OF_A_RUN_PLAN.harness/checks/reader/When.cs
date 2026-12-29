using System.Text.RegularExpressions;
namespace Exp;
/// <summary>When, counted from a project's own upgrade and from the last one's, a reading still differs.</summary>
public static class Whens
{
    [Story]
    public static void When(string[] args)
    {
        var (from, count, seconds) = (int.Parse(args[0]), int.Parse(args[1]), int.Parse(args[2]));
        var o = Worlds.Options.Of(args.Skip(3));
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var by = new SortedDictionary<string, (int N, SortedSet<int> Seeds)>(StringComparer.Ordinal);
        var worlds = 0; var read = 0;
        for (var seed = from; seed < from + count && watch.Elapsed.TotalSeconds < seconds; seed++)
        {
            worlds++;
            var steps = Worlds.Script(seed, o, out var projects);
            var last = projects.Max(p => p.Always ? 0 : p.UpgradeAt);
            using var one = new Sim(false); using var two = new Sim(true);
            var was = Worlds.Play(one, steps, projects, o); var all = Worlds.Play(two, steps, projects, o);
            read += was.Count;
            for (var i = 0; i < was.Count; i++)
                foreach (var kind in Compare.Of(was[i].Verdicts, all[i].Verdicts).Select(f => f.Kind.StartsWith("GATE") ? f.Kind + (f.Text.StartsWith("passed") ? " misses a break" : " false alarm") : f.Kind).Distinct().Where(k => k.StartsWith("GATE") || k is "WRONG" or "LOST"))
                {
                    var m = Regex.Match(was[i].Title, @"^run (\d+)\.\d+ (\S+?)(-\S+)? (in process|gated after)"); if (!m.Success || !projects.Exists(p => p.Name == m.Groups[2].Value)) continue;
                    var p = projects.First(p => p.Name == m.Groups[2].Value); var run = int.Parse(m.Groups[1].Value);
                    var own = run - p.UpgradeAt; var end = run - last;
                    var key = $"{kind,-20} {(m.Groups[4].Value == "in process" ? "in process" : "after     ")} own {(own <= 3 ? own.ToString() : "4+"),2}  {(end < 0 ? "before the last upgrade" : end == 0 ? "in the last upgrade's run" : "after it")}";
                    var known = by.GetValueOrDefault(key, (0, [])); known.Item2.Add(seed); by[key] = (known.Item1 + 1, known.Item2);
                }
        }
        Console.WriteLine($"{worlds} worlds, {read} readings [{string.Join(" ", args)}]");
        foreach (var (key, (n, seeds)) in by) Console.WriteLine($"  {key}: {n} in {seeds.Count} worlds ({string.Join(" ", seeds.Take(4))})");
    }
}
