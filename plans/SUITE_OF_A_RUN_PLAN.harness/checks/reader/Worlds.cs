using System.Globalization;
using Kronikol.History;
using Kronikol.Reports;

namespace Exp;

/// <summary>Random CI repositories, each played twice and compared reading by reading.</summary>
public static class Worlds
{
    public sealed class Options
    {
        public int Projects = 2, Runs = 24, MinTests = 6, MaxTests = 24;
        public bool OneByOne, Shared, Branches, Missing, Shards, Reruns, Churn, Renames, Quarantine, Prune, Compact, Calls, Skips, Filtered, Rare, Always, Local, Appends, Legs, Workflows, LegDropped, Uneven;
        /// <summary>Each workflow is of a commit of its own, as where each is started by hand or by its own paths, and not one of the three that a push starts.</summary>
        public bool Apart;
        /// <summary>Only the readings made once each project has run on the new version: from there on its own lines say whose the earlier runs are.</summary>
        public bool Settled;
        public double Shares = 0.2;
        /// <summary>1: the scenarios, the absent and the gate alone. 2: only another project's results, read without a doubt.</summary>
        public int Level;
        public int Window = 50;

        public static Options Of(IEnumerable<string> switches)
        {
            var o = new Options();
            foreach (var s in switches)
            {
                var parts = s.Split('=');
                var field = typeof(Options).GetField(parts[0], System.Reflection.BindingFlags.IgnoreCase | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance) ?? throw new ArgumentException(s);
                field.SetValue(o, field.FieldType == typeof(bool) ? (object)true : field.FieldType == typeof(int) ? (object)int.Parse(parts[1], CultureInfo.InvariantCulture) : double.Parse(parts[1], CultureInfo.InvariantCulture));
            }
            return o;
        }
    }

    public sealed class Test
    {
        public required string Feature, Name;
        public double FailRate;      // of a flaky one
        public bool Broken;
        public double Ms;
        public string[] Calls = [];
        public T Ran(Random r) => new(Feature, Name, Broken || r.NextDouble() < FailRate ? 'F' : 'P', Math.Round(Ms * (0.9 + 0.2 * r.NextDouble()), 3), Calls);
    }

    public sealed class Project
    {
        public required string Name;
        public List<Test> Tests = [];
        public int UpgradeAt;
        public bool Always;
        public int Shards = 1;
        public double Runs = 1;      // the share of runs it is in
        public bool RanUpgraded;     // while the script is written: whether a run of it has its name
    }

    // What is played: one CI run's jobs, then what somebody did after it.
    public sealed record Job(string Project, string Folder, List<T> Tests, bool Upgraded, bool Always, int Workflow = 0);
    public sealed record Step(int Run, int Attempt, string Branch, List<Job> Jobs, List<Action<Sim>> After, string Note, string? Target);

    public static List<Step> Script(int seed, Options o, out List<Project> projects)
    {
        var r = new Random(seed);
        projects = [];
        var upgrade = r.Next(o.Runs / 3, o.Runs * 3 / 4);
        for (var p = 0; p < o.Projects; p++)
        {
            var project = new Project
            {
                Name = "P" + (p + 1) + ".Tests", UpgradeAt = o.OneByOne ? r.Next(o.Runs / 3, o.Runs * 3 / 4) : upgrade, Always = o.Always && p == 0,
                Shards = o.Shards ? r.Next(1, 4) : 1, Runs = o.Rare && r.Next(2) == 0 ? 0.4 : 1
            };
            var count = r.Next(o.MinTests, o.MaxTests + 1);
            for (var i = 0; i < count; i++)
                project.Tests.Add(NewTest(r, project, i, o));
            projects.Add(project);
        }
        if (o.Shared)
            for (var p = 1; p < projects.Count; p++)
                foreach (var t in projects[p].Tests)
                    if (r.NextDouble() < o.Shares && projects[0].Tests[r.Next(projects[0].Tests.Count)] is var other && !projects[p].Tests.Any(x => x.Feature == other.Feature && x.Name == other.Name))
                        (t.Feature, t.Name) = (other.Feature, other.Name);

        var steps = new List<Step>();
        var next = 1000;
        for (var run = 1; run <= o.Runs; run++)
        {
            var notes = new List<string>();
            var after = new List<Action<Sim>>();
            var branch = o.Branches && r.Next(3) == 0 ? "pr-" + r.Next(1, 3) : "main";
            bool On(Project p) => o.Uneven && branch == "pr-1" ? run >= p.UpgradeAt - 5 : o.Uneven && branch == "pr-2" ? false : run >= p.UpgradeAt;
            // What the commit changed.
            foreach (var project in projects)
                foreach (var test in project.Tests.ToArray())
                {
                    if (r.NextDouble() < 0.02) { test.Broken = !test.Broken; }
                    if (o.Calls && r.NextDouble() < 0.02) test.Calls = [.. test.Calls, $"GET /x{r.Next(100)}y Menu"];
                    if (o.Churn && r.NextDouble() < 0.004) { project.Tests.Remove(test); notes.Add($"{project.Name} deletes {test.Name}"); }
                    else if (o.Renames && r.NextDouble() < 0.006)
                    {
                        var (feature, old, now) = (test.Feature, test.Name, test.Name + " r" + run);
                        var (before, since) = (project.RanUpgraded || project.Always, run >= project.UpgradeAt || project.Always);
                        test.Name = now;
                        notes.Add($"{project.Name} renames {old} to {now}");
                        after.Add(sim => sim.History("rename", Id(sim, project, feature, old, before), Id(sim, project, feature, now, since)));
                    }
                    else if (o.Quarantine && test.FailRate > 0 && r.NextDouble() < 0.05)
                    {
                        var (feature, name, since) = (test.Feature, test.Name, run >= project.UpgradeAt || project.Always);
                        notes.Add($"{project.Name} quarantines {name}");
                        after.Add(sim => sim.History("quarantine", Id(sim, project, feature, name, since), "--reason", "flaky"));
                    }
                }
            if (o.Churn && r.Next(6) == 0)
            {
                var project = projects[r.Next(projects.Count)];
                project.Tests.Add(NewTest(r, project, next++, o));
                notes.Add($"{project.Name} adds {project.Tests[^1].Name}");
            }

            var ran = projects.Where(p => (!o.Missing || r.NextDouble() < 0.9) && r.NextDouble() < p.Runs).ToList();
            var jobs = new List<Job>();
            foreach (var project in ran)
            {
                var tests = project.Tests.Select(t => t.Ran(r)).ToList();
                if (o.Skips) tests = [.. tests.Select(t => r.NextDouble() < 0.03 ? t with { Result = 'S' } : r.NextDouble() < 0.01 ? t with { Result = '?' } : t)];
                if (o.Filtered && r.Next(8) == 0) tests = [.. tests.Take(Math.Max(1, tests.Count / 3))];
                if (o.Legs)
                {
                    // The same tests on two or three legs, with failures of a leg's own.
                    for (var leg = 0; leg < (project.Name == "P1.Tests" ? 2 : 1) + (o.LegDropped && run < project.UpgradeAt + 2 ? 1 : 0); leg++)
                    {
                        var its = project.Tests.Select((t, i) => t.Ran(r) is var ran && (i + leg) % 5 == 0 && run % 7 < 3 ? ran with { Result = 'F' } : ran).ToList();
                        jobs.Add(new Job(project.Name, project.Name + "-leg" + leg, its, On(project), project.Always));
                    }
                    continue;
                }
                for (var shard = 0; shard < project.Shards; shard++)
                    if (tests.Where((_, i) => i % project.Shards == shard).ToList() is { Count: > 0 } part)
                        jobs.Add(new Job(project.Name, project.Name + (project.Shards > 1 ? "-" + shard : ""), part, On(project), project.Always, o.Workflows ? projects.IndexOf(project) : 0));
            }
            if (jobs.Count == 0) continue;
            foreach (var project in ran.Where(On)) project.RanUpgraded = true;
            if (o.Prune && r.Next(10) == 0) { notes.Add("prune"); after.Add(sim => sim.History("prune", "--window", o.Window.ToString(CultureInfo.InvariantCulture))); }
            if (o.Compact && r.Next(10) == 0) { notes.Add("compact"); after.Add(sim => sim.History("compact")); }
            steps.Add(new Step(run, 1, branch, jobs, after, string.Join("; ", notes), branch == "main" ? null : "main"));
            // Re-run of the jobs that failed: each whole, as the provider runs them again.
            if (o.Reruns && r.Next(5) == 0 && jobs.Where(j => j.Tests.Any(t => t.Result == 'F')).ToList() is { Count: > 0 } failed)
                steps.Add(new Step(run, 2, branch, [.. failed.Select(j => j with { Tests = [.. j.Tests.Select(t => t.Result == 'F' && r.Next(2) == 0 ? t with { Result = 'P' } : t)] })], [], "re-run", branch == "main" ? null : "main"));
        }
        return steps;
    }

    private static Test NewTest(Random r, Project project, int i, Options o) => new()
    {
        Feature = $"{project.Name} feature {i % 4}", Name = $"{project.Name} test {i:000}", FailRate = r.Next(6) == 0 ? 0.3 : 0, Broken = r.Next(10) == 0, Ms = 20 + r.Next(400),
        Calls = o.Calls ? ["GET /menu Menu", $"POST /orders{(char)('a' + r.Next(5))} Orders"] : []
    };

    public static string Id(Sim sim, Project project, string feature, string name, bool named) => ScenarioStableId.Compute(sim.Named || named || project.Always ? project.Name : null, feature, name);

    /// <summary>Plays a script and gives every reading made from the first upgrade on, each under a title.</summary>
    public static List<(string Title, HistoryVerdicts Verdicts, bool FirstShard)> Play(Sim sim, List<Step> steps, List<Project> projects, Options o)
    {
        var readings = new List<(string, HistoryVerdicts, bool)>();
        var seen = new HashSet<string>();
        foreach (var step in steps)
        {
            if (o.Settled && !projects.All(p => p.Always || seen.Contains(p.Name))) readings.Clear();
            var parts = new List<(string Folder, HistoryRunContext Context)>();
            Func<string, string?> env = name => name == "GITHUB_BASE_REF" ? step.Target : name == "GITHUB_ACTIONS" ? "true" : null;
            foreach (var job in step.Jobs)
            {
                var context = sim.Process(job.Project, job.Tests, job.Upgraded, Sim.Gh(step.Run * (o.Workflows ? 10 : 1) + job.Workflow, step.Branch, step.Attempt, o.Workflows && !o.Apart ? step.Run : null), Sim.At(step.Run, step.Attempt * 60 + (o.Appends ? parts.Count : 0)), job.Always, env: env,
                    configure: c => c.HistoryWindow = o.Window, writes: o.Appends);
                if (o.Appends && context.Append() is { Outcome: not (HistoryAppendOutcome.Appended or HistoryAppendOutcome.Amended) } said)
                    throw new InvalidOperationException($"run {step.Run}.{step.Attempt} {job.Folder}: {said.Outcome} {said.Message}");
                parts.Add((job.Folder, context));
                if (job.Upgraded || job.Always)
                {
                    // Accepted limit 2: the first run after the upgrade, a shard of the project, reads as a whole one.
                    var project = projects.First(p => p.Name == job.Project);
                    readings.Add(($"run {step.Run}.{step.Attempt} {job.Folder} in process ({step.Branch}) {step.Note}", context.Verdicts!, !job.Always && (project.Shards > 1 || o.Filtered) && !seen.Contains(job.Project)));
                }
            }
            // The merged report gated before the run is recorded, and each job's own report after.
            var named = parts.Zip(step.Jobs).Where(p => p.Second.Upgraded || p.Second.Always).Select(p => p.First).ToList();
            if (named.Count > 0 && !o.Appends)
                readings.Add(($"run {step.Run}.{step.Attempt} merged, gated before record ({step.Branch}) {step.Note}", sim.MergedGateOf([.. named.Select(p => HistoryFragment.Parse(p.Context.Fragment()))], step.Target, window: o.Window), false));
            if (!o.Appends && !o.Workflows) sim.Record(parts, env);
            if (o.Workflows)
                foreach (var workflow in parts.Zip(step.Jobs).GroupBy(p => p.Second.Workflow))
                    sim.Record(workflow.Select(p => p.First), env);
            foreach (var job in step.Jobs.Where(j => j.Upgraded)) seen.Add(job.Project);
            foreach (var act in step.After) act(sim);
            foreach (var (folder, context) in named)
                readings.Add(($"run {step.Run}.{step.Attempt} {folder} gated after record ({step.Branch}) {step.Note}", sim.GateOf(HistoryFragment.Parse(context.Fragment()), step.Target, o.Window), false));
            if (named.Count > 0)
                readings.Add(($"run {step.Run}.{step.Attempt} merged, gated after record ({step.Branch}) {step.Note}", sim.MergedGateOf([.. named.Select(p => HistoryFragment.Parse(p.Context.Fragment()))], step.Target, window: o.Window), false));
        }
        return readings;
    }

    [Story]
    public static void World(string[] args)
    {
        // World <from seed> <count> <seconds> [switches] [only=KIND,KIND] [full]
        var (from, count, seconds) = (int.Parse(args[0]), int.Parse(args[1]), int.Parse(args[2]));
        var only = args.FirstOrDefault(a => a.StartsWith("only="))?[5..].Split(',');
        var not = args.FirstOrDefault(a => a.StartsWith("not="))?[4..].Split(',') ?? [];
        var o = Options.Of(args.Skip(3).Where(a => a is not "full" && !a.StartsWith("only=") && !a.StartsWith("not=")));
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var (worlds, read) = (0, 0);
        var kinds = new SortedDictionary<string, (int Readings, HashSet<int> Seeds, List<string> Examples)>(StringComparer.Ordinal);
        for (var seed = from; seed < from + count && watch.Elapsed.TotalSeconds < seconds; seed++)
        {
            worlds++;
            var steps = Script(seed, o, out var projects);
            List<(string Title, HistoryVerdicts Verdicts, bool FirstShard)> was, all;
            using (var sim = new Sim(false)) was = Play(sim, steps, projects, o);
            using (var sim = new Sim(true)) all = Play(sim, steps, projects, o);
            read += was.Count;
            for (var i = 0; i < was.Count; i++)
                foreach (var kind in Compare.Of(was[i].Verdicts, all[i].Verdicts).GroupBy(f => f.Kind))
                {
                    if (was[i].FirstShard && kind.Key is "PARTIAL" or "PREVIOUSFULL" or "RUNCOUNTS" or "RUNPARTIAL" or "OUTSIDE-" or "ABSENT+" && was[i].FirstShard) continue;
                    if (only is not null && !only.Contains(kind.Key) || not.Contains(kind.Key)) continue;
                    if (!kinds.TryGetValue(kind.Key, out var known)) kinds[kind.Key] = known = (0, [], []);
                    if (known.Seeds.Add(seed) || args.Contains("full"))
                        known.Examples.Add($"seed {seed} [{string.Join(", ", projects.Select(p => $"{p.Name}:{(p.Always ? "always" : p.UpgradeAt)}"))}] {was[i].Title}\n" + string.Join("\n", kind.Take(2).Select(f => "        " + f.Text)));
                    kinds[kind.Key] = (known.Readings + 1, known.Seeds, known.Examples);
                }
        }
        Console.WriteLine($"{worlds} worlds, {read} readings [{string.Join(" ", args)}]");
        foreach (var (kind, (readings, seeds, examples)) in kinds)
        {
            Console.WriteLine($"{kind}: {readings} readings in {seeds.Count} worlds");
            foreach (var example in examples.Take(args.Contains("full") ? 12 : 3)) Console.WriteLine("    " + example);
        }
    }
}
