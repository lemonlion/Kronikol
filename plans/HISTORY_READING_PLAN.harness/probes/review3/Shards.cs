using Kronikol.History;
using Kronikol.Reports;
using Kronikol.Tool;
using Kronikol.Tests.History;

namespace Kronikol.Tests;

/// <summary>A matrix of two or three jobs, retries in each, their processes ending together, each uploaded in a form of its own and some twice: what failed last in each must be red once.</summary>
internal static class Shards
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
            var r = new Random(seed * 104729 + 7);
            var lines = new List<string> { $"case {seed}" };
            var shards = r.Next(2, 4);
            var truth = new List<string>();
            var art = new List<string>();
            var offCi = Has("keep") && r.Next(2) == 0;
            var notes = new List<string>();
            for (var s = 0; s < shards; s++)
            {
                var name = $"{(char)('A' + s)}";
                var last = new Dictionary<string, char>();
                var count = r.Next(1, 5);
                var host = Has("hosts") && r.Next(2) == 0 ? "net8.0_linux_x64" : "net10.0_linux_x64";
                for (var k = 0; k < count; k++)
                {
                    var did = Enumerable.Range(1, 4).Where(_ => r.Next(3) > 0).Select(t => (Name: "t" + t, Result: "PPFFS"[r.Next(5)])).ToArray();
                    if (did.Length == 0) did = [("t1", 'P')];
                    lines.Add($"run {name} {string.Join(",", did.Select(d => $"{d.Name}/1={d.Result}"))} minute={k + 1} host={host}{(offCi ? " id=build:7 keep=0" : "")}");
                    foreach (var d in did)
                        if (!last.TryGetValue(d.Name, out var was) || RunProcesses.IsVerdict(d.Result) || !RunProcesses.IsVerdict(was)) last[d.Name] = d.Result;
                }
                truth.AddRange(last.Where(t => t.Value == 'F').Select(t => t.Key));
                var times = r.Next(4) == 0 ? 2 : 1;
                for (var copy = 0; copy < times; copy++)
                {
                    var to_ = $"art/{name}{copy}";
                    switch (r.Next(5))
                    {
                        case 0: lines.Add($"alone {name} {to_}"); break;
                        case 1: lines.Add($"copy {name} {to_}"); lines.Add($"delif {to_}/Run.json"); break;
                        case 2: lines.Add($"copy {name} {to_}"); lines.Add($"delif {to_}/runs/gh_1007_1{(r.Next(2) == 0 ? "" : "-2")}"); break;
                        case 3: lines.Add($"reports {name} {to_}"); break;
                        default: lines.Add($"copy {name} {to_}"); break;
                    }
                }
            }
            static string Red(IEnumerable<string> names) => string.Join(",", names.Order(StringComparer.Ordinal));
            var should = Red(truth);
            string red, note;
            string importRed, importNote;
            Console.SetOut(TextWriter.Null);
            try
            {
                foreach (var line in lines) Program.Do(line);
                var w = Program._w;
                w.MergedOn = ProcessWorld.Gh(7);
                var said = w.TryMerge("out", w.In("art"));
                if (said.Exit != 0) (red, note) = ($"exit {said.Exit}", said.Err.ReplaceLineEndings(" "));
                else
                {
                    var m = new ProcessWorld.Merged(w.In("out"), ReportFile.Resolve(Path.Combine(w.In("out"), "Combined.json")), said);
                    (red, note) = (Red(m.Report.Features.SelectMany(f => f.Scenarios).Where(x => x.Result == ExecutionResult.Failed).Select(x => x.DisplayName)), $"{said.Warnings.Length} warnings; {m.Rows}");
                    if (Has("again"))
                    {
                        // the merged file with one of the shards again
                        var twice = w.TryMerge("out2", w.In("out"), w.In("art", "A0"));
                        var m2 = new ProcessWorld.Merged(w.In("out2"), ReportFile.Resolve(Path.Combine(w.In("out2"), "Combined.json")), twice);
                        var red2 = Red(m2.Report.Features.SelectMany(f => f.Scenarios).Where(x => x.Result == ExecutionResult.Failed).Select(x => x.DisplayName));
                        if (red2 != red) (red, note) = (red + " AGAIN " + red2, note + " || " + m2.Rows);
                    }
                }
                var other = w.In("other", "history.jsonl");
                HistoryCommand.Run(["import", w.In("art"), "--history", other], new StringWriter(), new StringWriter(), ProcessWorld.Nowhere);
                var ledger = HistoryLedgerReader.Read(other, 0).Ledger!;
                var rows = ledger.Suites.SelectMany(suite => ledger.Runs(suite)).SelectMany(run => ledger.Roster(run.RosterHash)!.Entries().Select((e, i) => (e.Name, Result: run.ResultAt(i), Attempt: run.AttemptAt(i)))).ToList();
                (importRed, importNote) = (Red(rows.Where(x => x.Result == 'F').Select(x => x.Name)), string.Join(", ", rows.Select(x => $"{x.Name}={x.Result}{(x.Attempt is > 1 ? "@" + x.Attempt : "")}")));
            }
            catch (Exception e) { (red, note, importRed, importNote) = (e.GetType().Name, e.Message + e.StackTrace, "", ""); }
            finally { Console.SetOut(console); }
            if (red == should && (importRed == should || Has("!import"))) { ok++; continue; }
            diff++;
            console.WriteLine($"DIFF {seed}: should be red: {should}");
            foreach (var line in lines.Skip(1)) console.WriteLine("    " + line);
            console.WriteLine($"      {(red == should ? "  " : "XX")} merge  [{red}]   {note[..Math.Min(500, note.Length)]}");
            console.WriteLine($"      {(importRed == should ? "  " : "XX")} import [{importRed}]   {importNote[..Math.Min(300, importNote.Length)]}");
        }
        Program._w.Dispose();
        Console.WriteLine($"{ok} ok, {diff} differ (shards {mode}, {from} to {to})");
    }
}
