// Every database call in the reports on a machine, its statement keyed by rule 12 and by rule 13, and each pair of keys that differs once: what a new
// reading rule changes for suites that exist, before it is released. usage: rg --files --no-ignore --hidden -g '*.krkl' -g 'TestRunReport.json' DIR... > list.txt,
// then sweep list.txt [--where]. --where names a report of each pair and shows the statement as it was sent, which is recorded data: not for a file that is kept.
using System.Collections.Concurrent;
using System.Text;
using System.Text.RegularExpressions;
using Kronikol.Constants;
using Kronikol.History;
using Kronikol.Query;

var where = args.Contains("--where");
var files = args.Where(a => a != "--where").SelectMany(File.ReadAllLines).Where(f => f.Length > 0).Distinct().ToArray();
var pairs = new ConcurrentDictionary<string, (int Calls, string File, string Sent)>(StringComparer.Ordinal);
var categories = new ConcurrentDictionary<string, int>();
int reports = 0, others = 0, statements = 0, alike = 0;
Parallel.ForEach(files, new ParallelOptions { MaxDegreeOfParallelism = 6 }, file =>
{
    try
    {
        var index = ReportScanner.Scan(file);
        using var bodies = new BodyCache(index);
        foreach (var call in index.Scenarios.SelectMany(s => s.Interactions).Concat(index.BackgroundInteractions))
        {
            if (!call.Type.Equals("Request", StringComparison.OrdinalIgnoreCase) || !DependencyCategories.IsStatementShaped(call.DependencyCategory)) continue;
            if ((call.BodyHash is { } hash ? bodies.Raw(hash) : null) is not { } sent || string.IsNullOrWhiteSpace(sent)) continue;
            Interlocked.Increment(ref statements);
            categories.AddOrUpdate(call.DependencyCategory ?? "", 1, (_, n) => n + 1);
            var untemplated = CallOperation.Untemplated(call.Method, call.Uri, call.DependencyCategory, sent, queryKeys: false);
            var (before, now) = (InteractionShape.StatementHead(untemplated.Head!, null), CallOperation.HeadOf(untemplated, null));
            if (before == now)
                Interlocked.Increment(ref alike);
            else
                pairs.AddOrUpdate($"{call.DependencyCategory}\n   12: {before}\n   13: {now}", (1, file, sent), (_, p) => p with { Calls = p.Calls + 1 });
        }
        Interlocked.Increment(ref reports);
    }
    catch (Exception e) when (e is IOException or System.Text.Json.JsonException)
    {
        Interlocked.Increment(ref others);
    }
});
Console.OutputEncoding = Encoding.UTF8;
Console.WriteLine($"{reports} reports ({others} files were none); {statements} calls with a statement, {alike} with one key under both rules, {statements - alike} with another, {pairs.Count} such pairs of keys");
Console.WriteLine(string.Join(", ", categories.OrderByDescending(c => c.Value).Select(c => $"{c.Key} {c.Value}")));
foreach (var (keys, pair) in pairs.OrderByDescending(p => p.Value.Calls).ThenBy(p => p.Key, StringComparer.Ordinal))
{
    Console.WriteLine($"[{pair.Calls}] {keys}");
    if (where)
        Console.WriteLine($"   sent: {Regex.Replace(pair.Sent[..Math.Min(260, pair.Sent.Length)], @"\s+", " ")}\n   {pair.File}");
}
