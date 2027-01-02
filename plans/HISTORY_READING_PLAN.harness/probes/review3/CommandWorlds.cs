using Kronikol.History;
using Kronikol.Reports;
using Kronikol.Tests.History;

namespace Kronikol.Tests;

/// <summary>Random jobs in one reports folder, of several suites, hosts and report names, through the generator and the commands: what failed last must be red, and nothing else.</summary>
internal static class CommandWorlds
{
    public static void Run(string[] args)
    {
        var (from, to) = (int.Parse(args[0]), int.Parse(args[1]));
        var mode = args.Length > 2 ? args[2] : "legs";
        for (var seed = from; seed <= to; seed++)
        {
            using var w = new ProcessWorld();
            var random = new Random(seed);
            var text = new List<string>();
            var truth = new Dictionary<(string Leg, string Test), char>();
            var suites = mode.StartsWith("one") ? 1 : random.Next(1, 3);
            var hosts = mode.StartsWith("one") ? 1 : random.Next(1, 3);
            var reports = mode.StartsWith("one") || mode.StartsWith("noreports") ? 1 : random.Next(1, 3);
            var nokeep = mode.EndsWith("-nokeep");
            var nodeaths = mode.Contains("-nodeaths");
            string? lastSuite = null, lastHost = null;
            var count = random.Next(2, 6);
            var alone = random.Next(3) == 0;
            for (var k = 0; k < count; k++)
            {
                var (suite, host, report) = (random.Next(suites) == 0 ? "Shop.Tests" : "Alpha.Tests", random.Next(hosts) == 0 ? "net10.0 linux x64" : "net8.0 linux x64", random.Next(reports) == 0 ? "TestRunReport" : "Unit");
                var did = Enumerable.Range(1, 4).Where(_ => random.Next(3) > 0).Select(t => (Name: "t" + t, Result: "PPFFS"[random.Next(5)])).ToArray();
                if (did.Length == 0) did = [("t1", 'P')];
                var dies = k > 0 && !nodeaths && random.Next(8) == 0;
                w.Run("job", did.Select(d => new Did(d.Name, d.Result, Id: d.Name + "x", Ms: 1000 + k)), minute: k, suite: suite, host: host, report: report,
                    env: nokeep ? ProcessWorld.Nowhere : null, set: nokeep ? o => (o.HistoryRunId, o.KeepRuns) = ("build:7", 0) : null);
                if (!dies) (lastSuite, lastHost) = (suite, host);
                if (dies) Program.DiesOwn(w.In("job"));
                var leg = $"{(suites > 1 ? suite.Split('.')[0] + " " : "")}{(hosts > 1 ? host.Split(' ')[0] + " " : "")}{(reports > 1 ? report : "")}".Trim();
                text.Add($"{leg}[{string.Join(",", did.Select(d => d.Name + "=" + d.Result))}]{(dies ? " DIED" : "")}");
                if (!dies)
                    foreach (var d in did)
                        if (!truth.TryGetValue((leg, d.Name), out var was) || RunProcesses.IsVerdict(d.Result) || !RunProcesses.IsVerdict(was))
                            truth[(leg, d.Name)] = d.Result;
            }
            static string Failed(IEnumerable<string> names) => string.Join(",", names.Order(StringComparer.Ordinal));
            var should = Failed(truth.Where(t => t.Value == 'F').Select(t => t.Key.Test));
            string merged, warned = "";
            try
            {
                w.MergedOn = ProcessWorld.Gh(7);
                var said = w.TryMerge("out", w.In("job"));
                if (said.Exit != 0) merged = $"exit {said.Exit} {said.Err.ReplaceLineEndings(" ")}";
                else
                {
                    var report = new ProcessWorld.Merged(w.In("out"), ReportFile.Resolve(Path.Combine(w.In("out"), "Combined.json")), said);
                    merged = Failed(report.Report.Features.SelectMany(f => f.Scenarios).Where(s => s.Result == ExecutionResult.Failed).Select(s => s.DisplayName));
                    warned = $"{said.Warnings.Length} warnings; rows {report.Rows}";
                }
            }
            catch (Exception e) { merged = e.GetType().Name + " " + e.Message; }
            string recorded;
            try
            {
                w.Record(7, w.In("job"));
                var ledger = HistoryLedgerReader.Read(w.Ledger, 0).Ledger!;
                recorded = Failed(ledger.Suites.SelectMany(suite => ledger.Runs(suite)).SelectMany(run => ledger.Roster(run.RosterHash)!.Entries().Where((_, i) => run.ResultAt(i) == 'F').Select(e => e.Name)));
            }
            catch (Exception e) { recorded = e.GetType().Name + " " + e.Message; }
            string imported;
            try
            {
                var other = w.In("other", "history.jsonl");
                Kronikol.Tool.HistoryCommand.Run(["import", w.In("job"), "--history", other], new StringWriter(), new StringWriter(), ProcessWorld.Nowhere);
                var ledger = HistoryLedgerReader.Read(other, 0).Ledger!;
                imported = Failed(ledger.Suites.SelectMany(suite => ledger.Runs(suite)).SelectMany(run => ledger.Roster(run.RosterHash)!.Entries().Where((_, i) => run.ResultAt(i) == 'F').Select(e => e.Name)));
            }
            catch (Exception e) { imported = e.GetType().Name + " " + e.Message; }
            var onlyData = should;
            if (reports == 1)
                try
                {
                    var said = w.TryMerge("outalone", w.Alone(w.In("job"), "alone"));
                    onlyData = said.Exit != 0 ? $"exit {said.Exit} {said.Err.ReplaceLineEndings(" ")}" : Failed(new ProcessWorld.Merged(w.In("outalone"), ReportFile.Resolve(Path.Combine(w.In("outalone"), "Combined.json")), said)
                        .Report.Features.SelectMany(f => f.Scenarios).Where(s => s.Result == ExecutionResult.Failed).Select(s => s.DisplayName));
                }
                catch (Exception e) { onlyData = e.GetType().Name + " " + e.Message; }
            var ok = merged == should && recorded == should && imported == should && onlyData == should;
            Console.WriteLine($"{(ok ? "ok  " : "DIFF")} {seed}: {string.Join(" | ", text)}{(ok ? "" : $"\n       should be red: {should}\n       merge:         {merged}   ({warned})\n       record:        {recorded}\n       import:        {imported}\n       data file alone: {onlyData}")}");
        }
    }
}
