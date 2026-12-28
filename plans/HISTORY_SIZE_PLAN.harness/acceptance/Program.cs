using System.Diagnostics;
using System.Globalization;
using Kronikol.History;

// What a run spends on its history at its end, and what its fragment weighs: the stand-in shard of 2,436 scenarios and 59,078 calls.
//
//   shard <dir> [rounds]   the run that read its ledger, without templates and with an edit of them; and the one that read none
//   write <dir> <from> <scenarios> <calls> <run id>   one shard's fragment, by a run that read no ledger, for another version's tool to record
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
if (args is ["write", var into, var from, var count, var made, var runId])
{
    Directory.CreateDirectory(into);
    var part = Suite.Shard(int.Parse(count), int.Parse(made), int.Parse(from) + 3, int.Parse(from));
    File.WriteAllText(Path.Combine(into, HistoryFormat.FragmentFileName),
        Suite.Context(part.Features, part.Logs, Suite.Options("unused"), into, runId, hasLedger: false).Fragment());
    return 0;
}
if (args is not ["shard", var dir, .. var rest])
{
    Console.Error.WriteLine("shard DIR [ROUNDS] | write DIR FROM SCENARIOS CALLS RUN");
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
