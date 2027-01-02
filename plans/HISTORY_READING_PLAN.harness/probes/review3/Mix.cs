using Kronikol.ComponentDiagram;
using Kronikol.History;
using Kronikol.Reports;
using Kronikol.Reports.Merge;
using Kronikol.Tool;
using Kronikol.Tests.History;

namespace Kronikol.Tests;

/// <summary>
/// Jobs of several suites, hosts and processes, merged at once and in stages, and the staged one again with some of its parts: every merge has the same rows, what failed last in each
/// is red, and the relationships of the merged file are the calls it holds, suite by suite.
/// </summary>
internal static class Mix
{
    public static void Run(string[] args)
    {
        var (from, to, mode) = (int.Parse(args[0]), int.Parse(args[1]), args.Length > 2 ? args[2] : "");
        Program.Fast = true;
        bool Has(string what) => mode.Split('-').Contains(what);
        var (ok, diff) = (0, 0);
        var console = Console.Out;
        for (var seed = from; seed <= to; seed++)
        {
            var r = new Random(seed * 15485863 + 11);
            var lines = new List<string> { $"case {seed}" };
            var jobs = r.Next(2, 4);
            var suites = new[] { "Shop.Tests", "Alpha.Tests", "none" }[..(Has("unnamed") ? 3 : 2)];
            var truth = new List<(string Suite, string Name, char Result)>();
            var arts = new List<string>();
            for (var j = 0; j < jobs; j++)
            {
                var name = $"{(char)('A' + j)}";
                var last = new Dictionary<(string Suite, string Host, string Name), char>();
                var count = r.Next(1, Has("long") ? 6 : 4);
                for (var k = 0; k < count; k++)
                {
                    var suite = suites[r.Next(suites.Length)];
                    var host = Has("hosts") && r.Next(3) == 0 ? "net8.0_linux_x64" : "net10.0_linux_x64";
                    var did = Enumerable.Range(1, 4).Where(_ => r.Next(3) > 0).Select(t => (Name: "t" + t, Result: "PPFFS"[r.Next(5)])).ToArray();
                    if (did.Length == 0) did = [("t1", 'P')];
                    lines.Add($"run {name} {string.Join(",", did.Select(d => $"{d.Name}/1={d.Result}"))} minute={k + 1} host={host} suite={suite}{(suite == "none" ? " found=-" : "")} calls={r.Next(1, 4)}{(Has("expected") ? $" expected={r.Next(1, 7)}" : "")}");
                    foreach (var d in did)
                        if (!last.TryGetValue((suite, host, d.Name), out var was) || RunProcesses.IsVerdict(d.Result) || !RunProcesses.IsVerdict(was)) last[(suite, host, d.Name)] = d.Result;
                }
                truth.AddRange(last.Select(t => (t.Key.Suite, t.Key.Name, t.Value)));
                var art = $"art/{name}";
                switch (Has("whole") ? 4 : r.Next(5))
                {
                    case 0: lines.Add($"alone {name} {art}"); break;
                    case 1: lines.Add($"copy {name} {art}"); lines.Add($"delif {art}/Run.json"); break;
                    case 2: lines.Add($"reports {name} {art}"); break;
                    default: lines.Add($"copy {name} {art}"); break;
                }
                arts.Add(art);
            }

            var problems = new List<string>();
            string Key(string? suite) => suite is null or "" ? "none" : suite;
            List<(string Suite, string Name, string Row)> RowsOf(MergeableReport m) => [.. m.Features.SelectMany(f => f.Scenarios.Select(s => (Key(f.Suite ?? m.Suite), s.DisplayName, ProcessWorld.RowOf(s)))).Order()];
            string Text(List<(string Suite, string Name, string Row)> rows) => string.Join(", ", rows.Select(x => $"{x.Suite[..1]}:{x.Row}"));
            void Check(string what, MergeableReport m)
            {
                // the relationships against the calls in the file
                var several = m.Features.Select(f => f.Suite).Distinct().Count() > 1;
                var suiteOf = m.Features.SelectMany(f => f.Scenarios.Select(s => (s.Id, Suite: several ? f.Suite : null))).ToList();
                if (suiteOf.GroupBy(x => x.Id).Any(g => g.Count() > 1)) problems.Add($"{what}: an id twice");
                var byId = suiteOf.DistinctBy(x => x.Id).ToDictionary(x => x.Id, x => x.Suite);
                var should = m.Interactions.Where(i => byId.ContainsKey(i.TestId)).GroupBy(i => byId[i.TestId] ?? "").SelectMany(g => ComponentDiagramGenerator.ExtractRelationships(g).Select(e => $"{g.Key}|{e.Caller}>{e.Service}|{e.Protocol} {e.CallCount}/{e.TestCount} {string.Join("+", e.Methods.Order())}")).Order(StringComparer.Ordinal).ToList();
                var has = m.ComponentRelationships.Select(e => $"{e.Suite}|{e.Caller}>{e.Service}|{e.Protocol} {e.CallCount}/{e.TestCount} {string.Join("+", e.Methods.Order())}").Order(StringComparer.Ordinal).ToList();
                if (!should.SequenceEqual(has)) problems.Add($"{what}: relationships [{string.Join("; ", has)}] of calls [{string.Join("; ", should)}]");
                var orphans = m.Interactions.Count(i => !byId.ContainsKey(i.TestId));
                if (orphans > 0) problems.Add($"{what}: {orphans} calls of nobody");
            }
            Console.SetOut(TextWriter.Null);
            string note = "";
            try
            {
                foreach (var line in lines) Program.Do(line);
                var w = Program._w;
                w.MergedOn = ProcessWorld.Gh(7);
                MergeableReport Merge(string into, params string[] inputs)
                {
                    var found = MergeInputs.Resolve(inputs, TextWriter.Null, "gh:1007:1");
                    var merged = MergeableReportRenderer.MergeFiles(found.Files);
                    Directory.CreateDirectory(w.In(into));
                    var file = Path.Combine(w.In(into), "Combined.krkl");
                    using (var stream = File.Create(file)) MergeableReportRenderer.WriteCompressed(merged, stream);
                    return MergeableReportReader.ReadFile(file);
                }
                var once = Merge("once", w.In("art"));
                var rows = RowsOf(once);
                Check("once", once);
                string Red(IEnumerable<(string Suite, string Name)> x) => string.Join(",", x.Select(y => $"{y.Suite[..1]}:{y.Name}").Order(StringComparer.Ordinal));
                var shouldBe = Red(truth.Where(t => t.Result == 'F').Select(t => (t.Suite, t.Name)));
                var red = Red(once.Features.SelectMany(f => f.Scenarios.Where(s => s.Result == ExecutionResult.Failed).Select(s => (Key(f.Suite ?? once.Suite), s.DisplayName))));
                if (red != shouldBe) problems.Add($"red [{red}] should be [{shouldBe}]");
                // in stages: two of them, then the rest
                var first = Merge("first", [.. arts.Take(2).Select(a => w.In(a))]);
                Check("first", first);
                var staged = Merge("staged", [w.In("first"), .. arts.Skip(2).Select(a => w.In(a))]);
                Check("staged", staged);
                if (Text(RowsOf(staged)) != Text(rows)) problems.Add($"in stages {Text(RowsOf(staged))}");
                if (Has("meta"))
                {
                    string Meta(MergeableReport m) => $"suite {m.Suite ?? "-"} {m.StartTime:HH:mm:ss}-{m.EndTime:HH:mm:ss} runs {string.Join("+", m.RunIds)} partial {m.LacksTestsOf.Count > 0} tests {m.TestsOfItsSuites} incomplete {string.Join("+", m.Incomplete.Select(i => $"{i.Suite}:{i.Held}/{i.Expected}"))} parts {string.Join(" ", m.Suites.Select(x => $"[{x.Suite ?? "-"} {x.StartTime:HH:mm:ss}-{x.EndTime:HH:mm:ss} {string.Join("+", x.RunIds)} {x.ExpectedTests}]"))} options {string.Join(",", (m.OptionsSet ?? new Dictionary<string, string>()).Select(o => $"{o.Key}={o.Value}"))} again {m.Features.Sum(f => f.Scenarios.Count(x => x.RanAgain))}";
                    if (Meta(staged) != Meta(once)) problems.Add($"meta once   {Meta(once)}\n         staged {Meta(staged)}");
                }
                // and again with its parts
                var again = Merge("again", [w.In("once"), w.In(arts[r.Next(arts.Count)])]);
                Check("again", again);
                if (!Has("whole")) { /* a part given whole in a later merge has more than a list said */ }
                if (Text(RowsOf(again)) != Text(rows)) problems.Add($"again {Text(RowsOf(again))}");
                var theOther = Merge("other", [w.In(arts[r.Next(arts.Count)]), w.In("staged")]);
                Check("other", theOther);
                if (Text(RowsOf(theOther)) != Text(rows)) problems.Add($"with a part first {Text(RowsOf(theOther))}");
                note = Text(rows);
            }
            catch (Exception e) { problems.Add($"{e.GetType().Name} {e.Message} {e.StackTrace}"); }
            finally { Console.SetOut(console); }
            if (problems.Count == 0) { ok++; continue; }
            diff++;
            console.WriteLine($"DIFF {seed}:");
            foreach (var line in lines.Skip(1)) console.WriteLine("    " + line);
            console.WriteLine($"      rows {note}");
            foreach (var p in problems) console.WriteLine($"      XX {p[..Math.Min(900, p.Length)]}");
        }
        Program._w.Dispose();
        console.WriteLine($"{ok} ok, {diff} differ (mix {mode}, {from} to {to})");
    }
}
