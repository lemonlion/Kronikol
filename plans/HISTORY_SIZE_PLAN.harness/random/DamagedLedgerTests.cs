using System.Reflection;
using System.Runtime.Loader;
using System.Text;
using System.Text.Json;
using Kronikol.History;
using Kronikol.Reports;
using Xunit;

namespace Kronikol.Tests.History;

/// <summary>One ledger of whole lines, marred by an edit or two, given to the published release's writer and to the one under test: what a reader reads after must be the same.</summary>
public class DamagedLedgerTests
{
    private readonly ITestOutputHelper _out;
    public DamagedLedgerTests(ITestOutputHelper output) => _out = output;
    private sealed class OldContext() : AssemblyLoadContext("5.37.0 again")
    {
        protected override Assembly? Load(AssemblyName name) { var p = Path.Combine(RandomLedgerTests.Released, name.Name + ".dll"); return File.Exists(p) ? LoadFromAssemblyPath(p) : null; }
    }
    private static readonly Assembly Old = new OldContext().LoadFromAssemblyPath(Path.Combine(RandomLedgerTests.Released, "Kronikol.dll"));
    private static readonly Type OldWriter = Old.GetType("Kronikol.History.HistoryLedgerWriter")!;

    private static string OldDo(string verb, string path, object? a, HistoryFragment? f)
    {
        try
        {
            if (f is null) { OldWriter.GetMethod(verb)!.Invoke(null, [path, a, "5.37.0", null]); return "done"; }
            var fragment = Old.GetType("Kronikol.History.HistoryFragment")!;
            var read = fragment.GetMethod("Parse", [typeof(string)])!.Invoke(null, [HistoryFragment.Write(f.Roster, f.Run, f.Run.Generator!, f.Shapes)])!;
            object? Of(string name) => fragment.GetProperty(name)!.GetValue(read);
            var result = OldWriter.GetMethod(verb)!.Invoke(null, [path, Of("Roster"), Of("Run"), "5.37.0", null, Of("Shapes")])!;
            return result.GetType().GetProperty("Outcome")!.GetValue(result)!.ToString()!;
        }
        catch (TargetInvocationException e) { return "threw " + e.InnerException!.GetType().Name; }
    }

    private static string NewDo(string verb, string path, int window, HistoryFragment? f)
    {
        try
        {
            switch (verb)
            {
                case "Prune": HistoryLedgerWriter.Prune(path, window, "5.37.0"); return "done";
                case "Compact": HistoryLedgerWriter.Compact(path, window, "5.37.0"); return "done";
                case "Append": return HistoryLedgerWriter.Append(path, f!.Roster, f.Run, "5.37.0", shapes: f.Shapes).Outcome.ToString();
                default: return HistoryLedgerWriter.Amend(path, f!.Roster, f.Run, "5.37.0", shapes: f.Shapes).Outcome.ToString();
            }
        }
        catch (Exception e) { return "threw " + e.GetType().Name; }
    }

    private static HistoryFragment Make(Random random, int n, string suite, string[] ids, string? error)
    {
        string[] calls = Enumerable.Range(0, 5).Select(i => $"Caller>Api GET /{i} 200").ToArray();
        var made = ids.Select(_ => Enumerable.Range(0, random.Next(0, 3)).Select(_ => calls[random.Next(5)]).ToArray()).ToArray();
        var roster = HistoryRoster.Create(suite, ids.Select(i => new HistoryRosterEntry(suite + i, "Title " + i, "F", null)).ToArray());
        var shapes = HistoryShapes.Create(made.SelectMany(c => c));
        return new HistoryFragment(1, roster, new HistoryRun
        {
            Id = $"gh:{n}:1", Suite = suite, Partial = false, At = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero).AddHours(n), Branch = "main", Commit = null, Provider = null, Url = null, Shards = 1, RosterHash = roster.Hash,
            Results = string.Concat(ids.Select(_ => random.Next(4) == 0 ? 'F' : 'P')), Attempts = new string('-', ids.Length), Durations = ids.Select(_ => (int?)random.Next(100)).ToArray(), Calls = made.Select(c => c.Length).ToArray(),
            ShapeSet = made.Select(HistorySets.Fingerprint).ToArray(), ShapeOrdered = made.Select(c => InteractionShape.Hash8(string.Join("\n", c))).ToArray(), ShapeVersion = 12, ShapesHash = shapes.Hash,
            CallSets = made.Select(c => (IReadOnlyList<int>?)c.Distinct().Select(l => shapes.Calls.ToList().IndexOf(l)).Order().ToArray()).ToArray(),
            Errors = ids.Select((_, i) => i == 0 && error is not null ? "e1" : null).ToArray(), ErrorText = error is null ? new Dictionary<string, string>() : new() { ["e1"] = error }, Generator = "5.37.0"
        }, shapes);
    }

    private static string Says(string path)
    {
        var read = HistoryLedgerReader.Read(path, 0);
        if (read.Ledger is not { } ledger) return "no ledger: " + read.Outcome;
        return string.Join("\n", ledger.Suites.Order().SelectMany(s => ledger.Runs(s)).Select(r => $"{r.Suite} {r.Id} {r.At:s} {r.Branch} {r.Results} {r.Attempts.Trim('-')} {string.Join(",", r.Durations ?? [])} {string.Join(",", r.ShapeSet ?? [])} "
            + $"{string.Join(",", Enumerable.Range(0, r.Results.Length).Select(r.ErrorAt))} {string.Join(",", ledger.Roster(r.RosterHash)?.Names ?? ["NO ROSTER"])} "
            + string.Join(";", Enumerable.Range(0, r.Results.Length).Select(i => r.CallSetAt(i) is { } set && r.ShapesHash is { } h && ledger.Shapes(h) is { } shapes ? string.Join(",", set.Select(shapes.At)) : "?"))))
            + $"\ndamaged {ledger.Stats.DamagedLines} header {(ledger.Version is null ? "gone" : "there")}";
    }

    [Theory]
    [InlineData("Prune")]
    [InlineData("Compact")]
    [InlineData("Append")]
    [InlineData("Amend")]
    public void Same_after_damage(string verb)
    {
        var seeds = int.TryParse(Environment.GetEnvironmentVariable("KRONIKOL_RANDOM_SEEDS"), out var s) ? s : 300;
        var kinds = new Dictionary<string, (int Count, string What)>();
        for (var seed = 1; seed <= seeds; seed++)
        {
            var random = new Random(seed);
            var dir = Directory.CreateTempSubdirectory("kronikol-damage").FullName;
            try
            {
                var (first, mine) = (Path.Combine(dir, "old.jsonl"), Path.Combine(dir, "new.jsonl"));
                string[][] rosters = [["a", "b"], ["a", "b", "c"], ["c"]];
                for (var n = 1; n <= 6; n++)
                {
                    var f = Make(random, n, random.Next(3) == 0 ? "Q" : "P", rosters[random.Next(3)], random.Next(2) == 0 ? "err" + n : null);
                    HistoryLedgerWriter.Append(first, f.Roster, f.Run, "5.37.0", shapes: f.Shapes);
                }
                var bytes = File.ReadAllBytes(first).ToList();
                var did = new List<string>();
                for (var edits = random.Next(1, 3); edits > 0; edits--)
                {
                    var at = random.Next(bytes.Count);
                    switch (random.Next(8))
                    {
                        case 0: { var put = (byte)random.Next(32, 127); did.Add($"byte {at} '{(char)bytes[at]}' to '{(char)put}'"); bytes[at] = put; break; }
                        case 1: { var len = Math.Min(random.Next(1, 40), bytes.Count - at); did.Add($"{len} bytes gone at {at}"); bytes.RemoveRange(at, len); break; }
                        case 2: { bytes.RemoveRange(at, bytes.Count - at); did.Add($"cut at {at}"); if (bytes.Count == 0) bytes.Add((byte)'\n'); break; }
                        case 3: { bytes[at] = 0; did.Add($"NUL at {at}"); break; }
                        case 4: { bytes.Insert(at, (byte)'\n'); did.Add($"line break at {at}"); break; }
                        case 5:
                        case 6:
                        {
                            var lines = Encoding.UTF8.GetString(bytes.ToArray()).Split('\n').Where(l => l.Length > 0).ToList();
                            if (lines.Count < 3) break;
                            var (from, to) = (random.Next(lines.Count), random.Next(lines.Count));
                            var line = lines[from];
                            var run = line.Contains("\"t\":\"run\"");
                            if (random.Next(2) == 0 && !run) { lines.Insert(to, line); did.Add($"line {from} twice, at {to}: {line[..Math.Min(24, line.Length)]}"); }
                            else { lines.RemoveAt(from); if (random.Next(2) == 0) { lines.Insert(Math.Min(to, lines.Count), line); did.Add($"line {from} moved to {to}: {line[..Math.Min(24, line.Length)]}"); } else did.Add($"line {from} gone: {line[..Math.Min(24, line.Length)]}"); }
                            bytes = Encoding.UTF8.GetBytes(string.Join("\n", lines) + "\n").ToList();
                            break;
                        }
                        default: { var nl = bytes.IndexOf((byte)'\n', at); if (nl >= 0) { bytes.RemoveAt(nl); did.Add($"lines joined at {nl}"); } break; }
                    }
                }
                File.WriteAllBytes(first, bytes.ToArray());
                File.WriteAllBytes(mine, bytes.ToArray());
                var before = Says(first);
                var fragment = verb == "Append" ? Make(random, 9, "P", rosters[random.Next(3)], null) : verb == "Amend" ? Make(random, random.Next(1, 7), random.Next(3) == 0 ? "Q" : "P", rosters[random.Next(3)], null) : null;
                if (verb == "Amend") fragment = fragment! with { Run = fragment.Run with { At = fragment.Run.At.AddMinutes(1) } };
                var window = random.Next(1, 4);
                var (a, b) = (OldDo(verb, first, window, fragment), NewDo(verb, mine, window, fragment));
                var (x, y) = (a + "\n" + Says(first), b + "\n" + Says(mine));
                if (x == y) continue;
                var kind = a != b ? $"{a} / {b}" : "says otherwise";
                var held = kinds.GetValueOrDefault(kind);
                var text = $"seed {seed} ({string.Join("; ", did)})\n  before:\n{before}\n  5.37.0: {x}\n  R2: {y}";
                kinds[kind] = (held.Count + 1, held.What is null || (held.Count < 4) ? held.What + "\n" + text : held.What);
            }
            finally { try { Directory.Delete(dir, true); } catch (IOException) { } }
        }
        foreach (var (kind, held) in kinds) _out.WriteLine($"=== {held.Count} of {seeds}: {kind}\n{(held.What.Length > 9000 ? held.What[..9000] : held.What)}");
        Assert.Empty(kinds);
    }
}
