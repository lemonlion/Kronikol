using System.Diagnostics;
using System.Globalization;
using Kronikol.History;

// What a run spends on its history at its end, and what its fragment weighs: the stand-in shard of 2,436 scenarios and 59,078 calls.
//
//   shard <dir> [rounds]   the run that read its ledger, without templates and with an edit of them; and the one that read none
//   write <dir> <from> <scenarios> <calls> <run id> [version]   one shard's fragment, by a run that read no ledger, for another version's tool to record
//   replay <ledger> <out> <version>   every run of a ledger appended to a new one, in its order, as if a Kronikol of that version had recorded it
//   compacted <ledger> <base> <out> <version>   a ledger with one more run of each suite by that version (base), and compact of it (out)
//   read <ledger>    one read of it with a window of 50, as a test run's end makes: time and peak memory of this process
//   readings <ledger> <out> [runs]   every reading this version makes of the last runs of each stream, one line a scenario
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
if (args is ["replay", var replayed, var replay, var recorder])
{
    File.Delete(replay);
    var clock = Stopwatch.StartNew();
    var appended = 0;
    foreach (var (roster, run, shapes) in Lines.RunsOf(replayed))
        appended += HistoryLedgerWriter.Append(replay, roster, run with { Generator = recorder }, recorder, shapes: shapes).Outcome == HistoryAppendOutcome.Appended ? 1 : 0;
    Console.WriteLine($"{Path.GetFileName(replayed)}: {new FileInfo(replayed).Length:N0} bytes, its {appended:N0} runs appended one by one by {recorder}: {new FileInfo(replay).Length:N0} bytes, {clock.Elapsed.TotalSeconds:N0} s");
    return 0;
}
if (args is ["compacted", var ledger0, var before0, var after0, var by])
{
    File.Copy(ledger0, before0, overwrite: true);
    foreach (var (roster, run, shapes) in Lines.RunsOf(ledger0).GroupBy(r => r.Run.Suite).Select(suite => suite.Last()).ToArray())
        HistoryLedgerWriter.Append(before0, roster, run with { Id = "gh:99999999999:1", At = run.At.AddDays(1), Generator = by }, by, shapes: shapes);
    File.Copy(before0, after0, overwrite: true);
    var peak = GC.GetTotalAllocatedBytes(precise: true);
    var clock = Stopwatch.StartNew();
    var result = HistoryLedgerWriter.Compact(after0, 0, by);
    Console.WriteLine($"{Path.GetFileName(ledger0)}: compact, {new FileInfo(before0).Length:N0} to {new FileInfo(after0).Length:N0} bytes, {result.GetType().GetProperty("RunsWrittenSmaller")?.GetValue(result) ?? 0:N0} of {result.RunsKept:N0} runs written smaller, "
                      + $"{clock.Elapsed.TotalSeconds:N1} s, {(GC.GetTotalAllocatedBytes(precise: true) - peak) / 1e6:N0} MB allocated; verify: {HistoryLedgerReader.Verify(after0).Count} findings");
    return 0;
}
if (args is ["read", var once])
{
    var clock = Stopwatch.StartNew();
    var runs = HistoryLedgerReader.Read(once, 50).Ledger!.Stats.RunsKept;
    Console.WriteLine($"{Path.GetFileName(once)}: {new FileInfo(once).Length:N0} bytes read in {clock.ElapsedMilliseconds:N0} ms, {runs:N0} runs in the window, peak {Process.GetCurrentProcess().PeakWorkingSet64 / 1e6:N0} MB");
    return 0;
}
if (args is ["readings", var read, var readings, .. var last])
{
    var ledger = HistoryLedgerReader.Read(read, 0).Ledger!;
    var lines = new List<string>();
    foreach (var suite in ledger.Suites)
        foreach (var stream in ledger.Runs(suite).Select(r => r.Stream).Distinct())
            foreach (var run in ledger.Runs(suite, stream).TakeLast(last.Length > 0 ? int.Parse(last[0]) : 3))
            {
                var v = HistoryAnalyzer.Analyse(ledger, ledger.Roster(run.RosterHash)!, run, new HistoryAnalysisOptions { Branch = stream }, shapes: run.ShapesHash is { } hash ? ledger.Shapes(hash) : null);
                lines.Add($"{suite}|{run.Id}|{HistorySummary.Line(v)}|partial {v.Partial}|new deps {string.Join(",", v.NewDependencies)}|full {v.PreviousFullCount}");
                foreach (var s in v.Scenarios)
                    lines.Add($"{suite}|{run.Id}|{s.StableId}/{s.Slot}|{s.Feature}|{s.Name}|{HistoryVerdictNames.Name(s.Primary)}|{string.Join(",", s.Verdicts.Order())}|{s.Series}|{s.RunsSeen},{s.Failures},{s.Flips},{s.Calls},{s.DurationMs}|{s.Evidence}|{string.Join(" ; ", s.NewCalls)}|{string.Join(" ; ", s.GoneCalls)}");
                foreach (var a in v.Absent)
                    lines.Add($"{suite}|{run.Id}|absent {a.StableId}|{a.Feature}|{a.Name}");
            }
    File.WriteAllLines(readings, lines);
    Console.WriteLine($"{Path.GetFileName(read)}: {lines.Count:N0} lines of readings");
    return 0;
}
if (args is ["write", var into, var from, var count, var made, var runId, .. var writtenBy])
{
    Directory.CreateDirectory(into);
    var part = Suite.Shard(int.Parse(count), int.Parse(made), int.Parse(from) + 3, int.Parse(from));
    File.WriteAllText(Path.Combine(into, HistoryFormat.FragmentFileName),
        Suite.Context(part.Features, part.Logs, Suite.Options("unused"), into, runId, hasLedger: false, generator: writtenBy.Length > 0 ? writtenBy[0] : "5.35.2").Fragment());
    return 0;
}
if (args is not ["shard", var dir, .. var rest])
{
    Console.Error.WriteLine("shard DIR [ROUNDS] | write DIR FROM SCENARIOS CALLS RUN [VERSION] | replay LEDGER OUT VERSION | compacted LEDGER BASE OUT VERSION | read LEDGER | readings LEDGER OUT [RUNS]");
    return 2;
}

var rounds = rest.Length > 0 ? int.Parse(rest[0]) : 5;
Directory.CreateDirectory(dir);
var version = typeof(HistoryRunContext).Assembly.GetName().Version!.ToString(3);
var (features, logs) = Suite.Shard(2436, 59078, 2);
var before = new HistoryShapeTemplate(@"case \d+", "case {n}");
var after = new HistoryShapeTemplate(@"case \d+", "case {case}");

// The ledger the run reads: one earlier run of the same suite, made under the templates named.
string LedgerOf(string name, params HistoryShapeTemplate[] templates)
{
    var path = Path.Combine(dir, name + ".jsonl");
    File.Delete(path);
    var options = Suite.Options(path, templates);
    options.WriteHistoryLedger = true;
    Suite.Context(features, logs, options, dir, "gh:1:1").Append();
    return path;
}

(long Bytes, double Ms, double Mb) Run(string? ledger, params HistoryShapeTemplate[] templates)
{
    var options = Suite.Options(ledger ?? "unused", templates);
    var allocated = GC.GetTotalAllocatedBytes(precise: true);
    var watch = Stopwatch.StartNew();
    var fragment = Suite.Context(features, logs, options, dir, "gh:2:1", hasLedger: ledger is not null).Fragment();
    var path = Path.Combine(dir, HistoryFormat.FragmentFileName);
    File.WriteAllText(path, fragment);
    return (new FileInfo(path).Length, watch.Elapsed.TotalMilliseconds, (GC.GetTotalAllocatedBytes(precise: true) - allocated) / 1e6);
}

Console.WriteLine($"Kronikol {version}, {features.Sum(f => f.Scenarios.Length):N0} scenarios, {logs.Length / 2:N0} calls; the end of the run up to its fragment on the disk");
// The first is the one a test run makes: its code is not compiled yet.
var plain = LedgerOf("plain");
var templated = LedgerOf("templated", before);
foreach (var (what, ledger, templates) in new (string, string?, HistoryShapeTemplate[])[]
{
    ("read its ledger, no templates", plain, []), ("read its ledger, its templates edited", templated, [after]),
    ("read no ledger, no templates", null, []), ("read no ledger, with templates", null, [after])
})
{
    var runs = Enumerable.Range(0, rounds).Select(_ => Run(ledger, templates)).ToArray();
    Console.WriteLine($"  {what,-40} {runs[0].Bytes,12:N0} bytes   {string.Join(", ", runs.Select(r => r.Ms.ToString("N0")))} ms, median {runs.Select(r => r.Ms).Order().ElementAt(rounds / 2):N0}   {runs[^1].Mb:N0} MB allocated");
}
return 0;

/// <summary>A ledger's runs as their own lines say them, each with its roster and its calls: what a fragment of the run would have held.</summary>
static class Lines
{
    public static IEnumerable<(HistoryRoster Roster, HistoryRun Run, HistoryShapes? Shapes)> RunsOf(string ledger)
    {
        var rosters = new Dictionary<string, HistoryRoster>(StringComparer.Ordinal);
        var shapes = new Dictionary<string, HistoryShapes>(StringComparer.Ordinal);
        foreach (var line in File.ReadLines(ledger).Where(l => l.Length > 0))
        {
            var parsed = HistoryJson.Parse(line);
            if (parsed.Roster is { } roster)
                rosters[roster.Hash] = roster;
            else if (parsed.Shapes is { } list)
                shapes[list.Hash] = list;
            else if (parsed.Run is { } run)
                yield return (rosters[run.RosterHash], HistoryBridges.WithShapes(run, shapes.GetValueOrDefault), run.ShapesHash is { } hash ? shapes.GetValueOrDefault(hash) : null);
        }
    }
}
