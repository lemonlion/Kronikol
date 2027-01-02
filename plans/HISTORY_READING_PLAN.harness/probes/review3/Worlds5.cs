using Kronikol.History;
using Kronikol.Reports;
using Kronikol.Tool;
using Kronikol.Tests.History;

namespace Kronikol.Tests;

/// <summary>Random jobs written in the case language, so that one that differs is a case by itself. What failed last must be red in every reader.</summary>
internal static class Worlds5
{
    private sealed record Proc(string Suite, string Host, string Report, List<(string Name, string? Id, int Which, char Result)> Did, string? Wrote, bool Older, bool HistoryOff, double Minute);

    public static void Run(string[] args)
    {
        var (from, to, mode) = (int.Parse(args[0]), int.Parse(args[1]), args.Length > 2 ? args[2] : "");
        Program.Fast = true;
        bool Has(string what) => mode.Split('-').Contains(what);
        var (ok, diff) = (0, 0);
        for (var seed = from; seed <= to; seed++)
        {
            var r = new Random(seed * 7919 + 13);
            var suites = Has("suites") ? r.Next(1, 3) : 1;
            var hosts = Has("hosts") ? r.Next(1, 3) : 1;
            var reports = Has("reports") ? r.Next(1, 3) : 1;
            var minted = Has("minted") || Has("ids") && r.Next(2) == 0;
            var alikes = Has("alike");
            var results = Has("undefined") ? "PPFFSU" : "PPFFS";
            var offCi = Has("nokeep") || Has("keep") && r.Next(2) == 0;
            var count = r.Next(2, Has("long") ? 8 : 5);
            var procs = new List<Proc>();
            var minute = 5.0;
            for (var k = 0; k < count; k++)
            {
                var did = new List<(string, string?, int, char)>();
                foreach (var name in new[] { "t1", "t2", "t3", "t4" })
                    if (r.Next(3) > 0) did.Add((name, minted ? "?" : "1", 0, results[r.Next(results.Length)]));
                if (alikes)
                    for (var which = 1; which <= 2; which++)
                        if (r.Next(3) > 0) did.Add(("x", minted ? "?" : which.ToString(), which, results[r.Next(results.Length)]));
                if (did.Count == 0) did.Add(("t1", minted ? "?" : "1", 0, 'P'));
                minute += Has("clock") ? new[] { 1, 1, 0, -3 }[r.Next(4)] : 1;
                var last = k == count - 1;
                var kill = Has("kill") && !(last && !Has("killlast")) && r.Next(4) == 0 ? new[] { "none", "data", "fragment", "data+fragment", "torn+fragment", "torn", "data+fragment+other" }[r.Next(7)] : null;
                procs.Add(new Proc(r.Next(suites) == 0 ? "Shop.Tests" : "Alpha.Tests", r.Next(hosts) == 0 ? "net10.0_linux_x64" : "net8.0_linux_x64", r.Next(reports) == 0 ? "TestRunReport" : "Unit", did,
                    kill, Has("older") && kill is null && !last && r.Next(3) == 0, Has("historyoff") && r.Next(4) == 0, minute));
            }

            var lines = new List<string> { $"case {seed}" };
            foreach (var p in procs)
            {
                lines.Add($"run job {string.Join(",", p.Did.Select(d => $"{d.Name}/{d.Id}={d.Result}"))} minute={p.Minute} suite={p.Suite} host={p.Host} report={p.Report}{(offCi ? " id=build:7 keep=0" : "")}{(p.Wrote is null ? "" : " wrote=" + p.Wrote)}{(p.HistoryOff ? " historyoff" : "")}");
                if (p.Older) lines.Add("oldtop job");
                if (Has("amend"))
                    lines.Add($"run appends {string.Join(",", p.Did.Select(d => $"{d.Name}/{d.Id}={d.Result}"))} minute={p.Minute} suite={p.Suite} host={p.Host} report={p.Report} run=8{(offCi ? " id=build:8 keep=0" : "")} recorded");
            }

            // ─── the truth ───
            var truth = new Dictionary<(string Leg, string Name, int Which), char>();
            foreach (var p in procs)
            {
                if (p.Wrote is not null && !p.Wrote.Split('+').Contains("data") && !p.Wrote.Contains("fragment")) continue;
                foreach (var d in p.Did)
                    if (!truth.TryGetValue(($"{p.Suite} {p.Host} {p.Report}", d.Name, d.Which), out var was) || RunProcesses.IsVerdict(d.Result) || !RunProcesses.IsVerdict(was))
                        truth[($"{p.Suite} {p.Host} {p.Report}", d.Name, d.Which)] = d.Result;
            }
            var topReport = procs[^1].Report;
            string Red(IEnumerable<string> names) => string.Join(",", names.Order(StringComparer.Ordinal));
            var should = Red(truth.Where(t => t.Value == 'F').Select(t => t.Key.Name));
            var shouldOfTop = Red(truth.Where(t => t.Value == 'F' && t.Key.Leg.EndsWith(" " + topReport)).Select(t => t.Key.Name));

            var said = new StringWriter();
            var console = Console.Out;
            Console.SetOut(said);
            var found = new List<(string Reader, string Red, string Should, string Note)>();
            try
            {
                foreach (var line in lines) Program.Do(line);
                var w = Program._w;
                w.MergedOn = ProcessWorld.Gh(7);
                (string, string) Merge(string to, params string[] inputs)
                {
                    try
                    {
                        var s = w.TryMerge(to, inputs);
                        if (s.Exit != 0) return ($"exit {s.Exit}", s.Err.ReplaceLineEndings(" "));
                        var m = new ProcessWorld.Merged(w.In(to), ReportFile.Resolve(Path.Combine(w.In(to), "Combined.json")), s);
                        return (Red(m.Report.Features.SelectMany(f => f.Scenarios).Where(x => x.Result == ExecutionResult.Failed).Select(x => x.DisplayName)), $"{s.Warnings.Length} warnings; {m.Rows}");
                    }
                    catch (Exception e) { return (e.GetType().Name, e.Message); }
                }
                (string, string) Ledger(string ledgerFile, string? id = null)
                {
                    var ledger = HistoryLedgerReader.Read(ledgerFile, 0).Ledger!;
                    var rows = ledger.Suites.SelectMany(suite => ledger.Runs(suite)).Where(run => id is null || run.Id == id).SelectMany(run => ledger.Roster(run.RosterHash)!.Entries().Select((e, i) => (e.Name, Result: run.ResultAt(i), Attempt: run.AttemptAt(i)))).ToList();
                    return (Red(rows.Where(x => x.Result == 'F').Select(x => x.Name)), string.Join(", ", rows.Select(x => $"{x.Name}={x.Result}{(x.Attempt is > 1 ? "@" + x.Attempt : "")}")));
                }
                var (red, note) = Merge("out", w.In("job"));
                found.Add(("merge", red, should, note));
                if (File.Exists(ReportFile.Resolve(Path.Combine(w.In("job"), topReport + ".json"))))
                {
                    (red, note) = Merge("outalone", w.Alone(w.In("job"), "alone", topReport));
                    found.Add(("alone", red, shouldOfTop, note));
                }
                if (!procs.Exists(p => p.HistoryOff))
                {
                    w.Record(7, w.In("job"));
                    try { (red, note) = Ledger(w.Ledger, offCi ? "build:7" : "gh:1007:1"); } catch (Exception e) { (red, note) = (e.GetType().Name, e.Message); }
                    found.Add(("record", red, should, note));
                }
                if (Has("amend"))
                {
                    try { (red, note) = Ledger(w.Ledger, offCi ? "build:8" : "gh:1008:1"); } catch (Exception e) { (red, note) = (e.GetType().Name, e.Message); }
                    // the ledger is per suite and says no report: all legs' rows
                    found.Add(("amend", red, should, note));
                }
                var other = w.In("other", "history.jsonl");
                HistoryCommand.Run(["import", w.In("job"), "--history", other], new StringWriter(), new StringWriter(), ProcessWorld.Nowhere);
                try { (red, note) = Ledger(other); } catch (Exception e) { (red, note) = (e.GetType().Name, e.Message); }
                found.Add(("import", red, should, note));
            }
            catch (Exception e) { found.Add(("crash", e.GetType().Name + " " + e.Message, "", e.StackTrace ?? "")); }
            finally { Console.SetOut(console); }

            var skip = mode.Split('-').Where(m => m.StartsWith('!')).Select(m => m[1..]).ToHashSet();
            var wrong = found.Where(f => f.Red != f.Should && !skip.Contains(f.Reader)).ToList();
            // where rows look alike and nothing says which ran again, a failure stays: more red than the truth is allowed there, less never
            if (alikes)
                wrong = [.. wrong.Where(f => Lost(f.Should, f.Red) || !minted && f.Red != f.Should)];
            // every row and its tries, whichever reader: a result the runner never gave is a pass in a data file
            static string Normal(string note) => string.Join(", ", (note.Contains("; ") ? note[(note.IndexOf("; ") + 2)..] : note).Split(", ").Select(x => x.Replace("=U", "=P")).Order(StringComparer.Ordinal));
            if (Has("full") && wrong.Count == 0)
            {
                var all = found.Where(f => f.Reader != "alone" && !skip.Contains(f.Reader)).Select(f => (f, Rows: Normal(f.Note))).ToList();
                if (all.Select(x => x.Rows).Distinct().Count() > 1)
                    wrong = [.. all.Where(x => x.Rows != all[0].Rows).Select(x => x.f)];
            }
            if (wrong.Count == 0) { ok++; continue; }
            diff++;
            console.WriteLine($"DIFF {seed}{(wrong.Exists(f => Lost(f.Should, f.Red)) ? " LOST" : "")}: should be red: {should}");
            foreach (var line in lines.Skip(1)) console.WriteLine("    " + line);
            foreach (var f in found) console.WriteLine($"      {(wrong.Contains(f) ? "XX" : "  ")} {f.Reader,-7} [{f.Red}]{(f.Should != should ? $" should [{f.Should}]" : "")}   {f.Note[..Math.Min(260, f.Note.Length)]}");
        }
        Program._w.Dispose();
        Console.WriteLine($"{ok} ok, {diff} differ ({mode}, {from} to {to})");
    }

    private static bool Lost(string should, string red)
    {
        var left = red.Split(',', StringSplitOptions.RemoveEmptyEntries).ToList();
        return should.Split(',', StringSplitOptions.RemoveEmptyEntries).Any(name => !left.Remove(name));
    }
}
