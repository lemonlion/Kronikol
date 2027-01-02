using System.Reflection;
using Kronikol.History;
using Kronikol.Reports;
using Kronikol.Reports.Merge;

namespace Probe;

/// <summary>
/// For one set of folders, the line a merged report carries is the line `history record` writes: random layouts of one run
/// (shards that split the suite, legs that each run all of it, one to three processes a folder that run random parts of it,
/// a folder copied, rows that share an id), each merged and recorded, and the two lines compared holder by holder.
/// </summary>
static class Property
{
    public static void Run(int from, int count)
    {
        var (same, differ) = (0, 0);
        for (var seed = from; seed < from + count; seed++)
        {
            using var w = new World();
            var random = new Random(seed);
            var layout = new List<string>();
            // The suite: features of rows, some of which share a name and so an id.
            var suite = Enumerable.Range(0, random.Next(1, 4)).SelectMany(f => Enumerable.Range(0, random.Next(1, 5)).Select(r => (Feature: "Feature " + f, Name: random.Next(4) == 0 ? "row 0" : "row " + r))).ToList();
            var shards = random.Next(1, 4);
            var legs = random.Next(3) == 0 ? 2 : 1;
            var minutes = 0;
            for (var shard = 0; shard < shards; shard++)
                for (var leg = 0; leg < legs; leg++)
                {
                    var mine = suite.Select((s, i) => (s, i)).Where(x => x.i % shards == shard).ToList();
                    if (mine.Count == 0) continue;
                    var folder = w.Dir("run", legs == 1 ? "shard-" + shard : $"history-test{shard}-1-{random.Next(0x10000000, 0x7fffffff):x8}");
                    World.OnHost(leg == 0 ? "net10.0 linux x64" : "net10.0 windows x64");
                    var processes = random.Next(1, 4);
                    for (var process = 0; process < processes; process++)
                    {
                        // The first process runs all or a part, a later one all, what comes at random, or a single row.
                        var ran = process == 0 && random.Next(3) > 0 ? mine : mine.Where(_ => random.Next(2) == 0).ToList();
                        if (ran.Count == 0) ran = [mine[random.Next(mine.Count)]];
                        var features = ran.GroupBy(x => x.s.Feature).Select(g => World.F(g.Key, g.Select(x =>
                        {
                            var scenario = w.S($"{leg}-{x.i}-{process}", x.s.Name, failed: random.Next(3) == 0, ms: 500 + random.Next(2000), uris: random.Next(4) == 0 ? ["http://h/a", "http://h/b"] : ["http://h/" + x.i]);
                            return random.Next(12) == 0 ? scenario with { Result = ExecutionResult.Skipped, ErrorMessage = null } : scenario;
                        }).ToArray())).ToArray();
                        w.Run(folder, 7, World.Gh(7), features, seesLedger: false, minutes: minutes++);
                        layout.Add($"s{shard}{(legs > 1 ? "l" + leg : "")}p{process}:{ran.Count}");
                    }
                    if (random.Next(5) == 0) { World.CopyAll(folder, folder + "-copy"); layout.Add("copied"); }
                }
            World.OnHost(null);
            Directory.CreateDirectory(Path.GetDirectoryName(w.Ledger)!);
            w.Record(World.Gh(7), w.Dir("run"));
            var ledger = HistoryLedgerReader.Read(w.Ledger, 0).Ledger!;
            var recorded = ledger.Runs("suite").Last();
            var written = Cells(ledger.Roster(recorded.RosterHash)!, recorded, ledger.Shapes(recorded.ShapesHash!)!);
            w.Merge("m", World.Gh(7), w.Dir("run"));
            var merged = MergeableReportReader.ReadFile(Path.ChangeExtension(w.Out("m"), ".krkl"));
            var carried = (HistoryFragment?)typeof(MergeableReport).GetProperty("HistoryRun", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(merged);
            var read = carried is null ? [] : Cells(carried.Roster, carried.Run, carried.Shapes!);
            var wrong = written.Keys.Union(read.Keys).Where(k => written.GetValueOrDefault(k) != read.GetValueOrDefault(k)).ToList();
            // and the rows of the merged report are the line's own, result by result
            var rows = merged.Features.SelectMany(f => f.Scenarios).Select(s => HistoryFormat.ResultChar(s.Result)).ToArray();
            var ofLine = carried is null ? "" : carried.Run.Results;
            if (wrong.Count == 0 && new string(rows) == ofLine) { same++; continue; }
            differ++;
            Console.WriteLine($"  seed {seed}: {string.Join(" ", layout)}; recorded {recorded.Results}/{recorded.Attempts} shards {recorded.Shards}, carried {ofLine}/{carried?.Run.Attempts} shards {carried?.Run.Shards}, rows {new string(rows)}");
            foreach (var k in wrong.Take(3)) Console.WriteLine($"      {k}: recorded {written.GetValueOrDefault(k) ?? "(none)"}  carried {read.GetValueOrDefault(k) ?? "(none)"}");
        }
        Console.WriteLine($"{same} of {same + differ} random layouts: the merged report's line is the one record writes, holder by holder, and its rows are the line's");
    }

    private static Dictionary<(string, int), string> Cells(HistoryRoster roster, HistoryRun run, HistoryShapes shapes) => Enumerable.Range(0, roster.Count).ToDictionary(i => (roster.Ids[i], roster.Slots[i]), i =>
        $"{run.ResultAt(i)} tries {run.AttemptAt(i)} {run.DurationAt(i)} ms {run.CallsAt(i)} calls {run.ShapeSetAt(i)} [{string.Join(";", (run.CallSetAt(i) ?? []).Select(shapes.At))}] {(run.ErrorAt(i) is { } key ? run.ErrorText.GetValueOrDefault(key, key) : "")}");
}
