using System.Reflection;
using System.Runtime.Loader;
using System.Text;
using System.Text.Json;
using Kronikol.History;
using Kronikol.Reports;
using Xunit;

namespace Kronikol.Tests.History;

/// <summary>
/// Random ledgers: one written by the build under test in whatever forms, pruned, compacted, merged and marred, against one of whole lines that the
/// published release keeps. After every step every run of both is read, its verdicts, evidence, series and calls, and the two must agree.
/// </summary>
public class RandomLedgerTests
{
    /// <summary>The published tool's own assemblies: the folder of its Kronikol.dll.</summary>
    internal static readonly string Released = Environment.GetEnvironmentVariable("KRONIKOL_RELEASED") ?? throw new InvalidOperationException("KRONIKOL_RELEASED names the folder of a published tool's Kronikol.dll");
    private readonly ITestOutputHelper _out;
    public RandomLedgerTests(ITestOutputHelper output) => _out = output;

    private sealed class OldContext() : AssemblyLoadContext("5.37.0")
    {
        protected override Assembly? Load(AssemblyName name) { var p = Path.Combine(Released, name.Name + ".dll"); return File.Exists(p) ? LoadFromAssemblyPath(p) : null; }
    }
    private static readonly Type OldWriter = new OldContext().LoadFromAssemblyPath(Path.Combine(Released, "Kronikol.dll")).GetType("Kronikol.History.HistoryLedgerWriter")!;
    private static void Old(string verb, string path, int window) => OldWriter.GetMethod(verb)!.Invoke(null, [path, window, "5.37.0", null]);

    private static void OldAppend(string path, HistoryFragment f)
    {
        var fragment = OldWriter.Assembly.GetType("Kronikol.History.HistoryFragment")!;
        var read = fragment.GetMethod("Parse", [typeof(string)])!.Invoke(null, [HistoryFragment.Write(f.Roster, f.Run, f.Run.Generator!, f.Shapes)])!;
        object? Of(string name) => fragment.GetProperty(name)!.GetValue(read);
        var result = OldWriter.GetMethod("Append")!.Invoke(null, [path, Of("Roster"), Of("Run"), "5.37.0", null, Of("Shapes")])!;
        if (result.GetType().GetProperty("Outcome")!.GetValue(result)!.ToString() != "Appended") throw new InvalidOperationException("the older tool said " + result);
    }

    private sealed record Sc(string Id, string Name, string Feature, string[] Calls, string[]? Under11, char Result, char Attempt, string? Error, int Ms);

    private static (string[] Set, string[] Ordered, HistoryShapes Shapes, IReadOnlyList<int>?[] Sets) Shape(string[][] calls)
    {
        var shapes = HistoryShapes.Create(calls.SelectMany(c => c));
        var index = shapes.Calls.Select((line, i) => (line, i)).ToDictionary(p => p.line, p => p.i, StringComparer.Ordinal);
        return (calls.Select(HistorySets.Fingerprint).ToArray(), calls.Select(c => InteractionShape.Hash8(string.Join("\n", c))).ToArray(), shapes,
            calls.Select(c => (IReadOnlyList<int>?)c.Distinct().Select(l => index[l]).Order().ToArray()).ToArray());
    }

    private static HistoryFragment Make(string id, DateTimeOffset at, string? generator, string suite, string branch, Sc[] scs, bool keepsOrder, bool rule11, bool partial)
    {
        var roster = HistoryRoster.Create(suite, scs.Select(s => new HistoryRosterEntry(s.Id, s.Name, s.Feature, null)).ToArray());
        var own = Shape(scs.Select(s => s.Calls).ToArray());
        var texts = scs.Select(s => s.Error).OfType<string>().Distinct().ToList();
        Dictionary<string, HistoryBridge>? bridge = null;
        if (!rule11 && scs.Any(s => s.Under11 is not null))
        {
            var under = Shape(scs.Select(s => s.Under11 ?? s.Calls).ToArray());
            bridge = new() { ["11"] = under.Set.SequenceEqual(own.Set) ? new HistoryBridge() : new HistoryBridge { ShapeSet = under.Set, ShapeOrdered = under.Ordered, ShapesHash = under.Shapes.Hash, CallSets = under.Sets, Shapes = under.Shapes } };
        }
        return new HistoryFragment(HistoryFormat.Version, roster, new HistoryRun
        {
            Id = id, Suite = suite, Partial = partial, At = at, Branch = branch, Commit = "c", Provider = "GitHubActions", Url = null, Shards = 1, RosterHash = roster.Hash,
            Results = string.Concat(scs.Select(s => s.Result)), Attempts = string.Concat(scs.Select(s => s.Attempt)), Durations = scs.Select(s => (int?)s.Ms).ToArray(),
            Calls = scs.Select(s => s.Calls.Length).ToArray(), ShapeSet = own.Set, ShapeOrdered = own.Ordered, ShapeVersion = rule11 ? 11 : 12, ShapesHash = own.Shapes.Hash, CallSets = own.Sets,
            Errors = scs.Select(s => s.Error is null ? null : "e" + (texts.IndexOf(s.Error) + 1)).ToArray(),
            ErrorText = texts.Select((text, i) => (Key: "e" + (i + 1), text)).ToDictionary(p => p.Key, p => p.text), Deps = ["Caller>Api"], Generator = generator, KeepsOrder = keepsOrder, Bridge = bridge
        }, own.Shapes);
    }

    private static string Reading(HistoryVerdicts v) => JsonSerializer.Serialize(new
    {
        Scenarios = v.Scenarios.Select(s => new { s.StableId, s.Slot, Primary = s.Primary.ToString(), All = s.Verdicts.Select(x => x.ToString()).Order(), s.Evidence, s.Series, s.NewCalls, s.GoneCalls, s.PreviousCalls, s.Calls, s.DurationP95,
            Points = s.Points.Select(p => $"{p.RunId}{p.Result}{p.DurationMs}{p.ShapeSet}{p.Calls}{p.Error}{p.Attempt}") }),
        Absent = v.Absent.Select(a => a.StableId), Outside = v.FailingOutside.Select(a => a.StableId), v.RunsRecorded, v.NewDependencies, v.Partial
    });

    private static List<string> Readings(string path, bool reorders)
    {
        var ledger = HistoryLedgerReader.Read(path, 0).Ledger!;
        return ledger.Suites.Order().SelectMany(s => ledger.Runs(s)).Select(run =>
        {
            var v = HistoryAnalyzer.Analyse(ledger, ledger.Roster(run.RosterHash)!, run, new HistoryAnalysisOptions { MinRuns = 2, CompareBranch = "main", ReportReordered = reorders }, shapes: run.ShapesHash is { } hash ? ledger.Shapes(hash) : null);
            return $"{run.Suite} {run.Id} {Reading(v)} COMPARE {(v.Compare is { } c ? Reading(c) : "")} CALLS " + string.Join(";", Enumerable.Range(0, run.Results.Length).Select(i =>
                string.Join(",", (run.CallSetAt(i) is { } set ? set.Select(n => ledger.Shapes(run.ShapesHash!)!.At(n)!) : ledger.CallsOf(run.ShapeSetAt(i) ?? "")) ?? ["UNNAMED"])));
        }).ToList();
    }

    private static Dictionary<(string? Suite, string Run, int At), (string Id, string Name)> Names(string path)
    {
        var ledger = HistoryLedgerReader.Read(path, 0).Ledger!;
        var names = new Dictionary<(string? Suite, string Run, int At), (string Id, string Name)>();
        foreach (var run in ledger.Suites.SelectMany(s => ledger.Runs(s)))
            if (ledger.Roster(run.RosterHash) is { } roster)
                for (var i = 0; i < roster.Count; i++)
                    names[(run.Suite, run.Id, i)] = (roster.Ids[i], roster.Names[i] + "/" + roster.Features[i]);
        return names;
    }

    private string? One(int seed, int steps, bool reorders, bool slots, bool oldTools, bool merges, out string log)
    {
        var random = new Random(seed);
        var said = new StringBuilder();
        log = "";
        var dir = Directory.CreateTempSubdirectory("kronikol-random").FullName;
        try
        {
            var (ledger, oracle) = (Path.Combine(dir, "history.jsonl"), Path.Combine(dir, "oracle.jsonl"));
            var n = 0;
            var titles = new Dictionary<string, int>();
            var made = new List<(string Suite, string Id, DateTimeOffset At, string Branch)>();
            string[] pool = ["a", "b", "c", "d", "e", "f"];
            string[] calls = Enumerable.Range(0, 9).Select(i => $"Caller>Api GET /{i} 200").ToArray();
            string[] Calls() => Enumerable.Range(0, random.Next(0, 4)).Select(_ => calls[random.Next(calls.Length)]).ToArray();
            var usual = new Dictionary<string, string[]>();
            var last = new Dictionary<string, string>();
            var shuffled = false;
            var again = false;
            var amended = new HashSet<string>();

            Sc[] Scenarios(string suite)
            {
                var ids = pool.Where(_ => random.Next(4) > 0).ToList();
                if (ids.Count == 0) ids.Add("a");
                if (random.Next(5) == 0) ids.Reverse();
                if (slots && random.Next(3) == 0) ids.Add(ids[random.Next(ids.Count)]);
                return ids.Select(id =>
                {
                    if (random.Next(12) == 0) titles[suite + id] = titles.GetValueOrDefault(suite + id) + 1;
                    if (!usual.TryGetValue(suite + id, out var own) || random.Next(6) == 0) usual[suite + id] = own = Calls();
                    var fails = random.Next(4) == 0;
                    var made = random.Next(6) == 0 ? Calls() : own;
                    return new Sc(suite + id, $"Title {id} {titles.GetValueOrDefault(suite + id)}", "F" + titles.GetValueOrDefault(suite + id) / 2, made, random.Next(3) == 0 ? Calls() : null, fails ? 'F' : 'P',
                        random.Next(8) == 0 ? '2' : '-', fails || random.Next(9) == 0 ? "error " + random.Next(3) : null, random.Next(1, 500));
                }).ToArray();
            }

            string Generator() => random.Next(3) switch { 0 => "5.37.0", _ => "5.38.0" };
            void Append(string to, string toOracle)
            {
                n++;
                var suite = random.Next(4) == 0 ? "Q" : "P";
                var branch = random.Next(3) == 0 ? "feature" : "main";
                var scs = Scenarios(suite);
                var (rule11, partial, generator) = (random.Next(4) == 0, random.Next(6) == 0, Generator());
                var id = $"gh:{n}:1";
                var at = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero).AddHours(n);
                var f = Make(id, at, generator, suite, branch, scs, reorders, rule11, partial);
                var o = Make(id, at, "5.37.0", suite, branch, scs, reorders, rule11, partial);
                last = scs.DistinctBy(s => s.Id).ToDictionary(s => s.Id, s => s.Name + "/" + s.Feature);
                said.AppendLine($"append {id} {suite}/{branch} by {generator}{(rule11 ? " rule 11" : "")}: {string.Join(", ", scs.Select(s => $"{s.Id}='{s.Name}'{s.Result}"))}");
                if (HistoryLedgerWriter.Append(to, f.Roster, f.Run, generator, shapes: f.Shapes).Outcome != HistoryAppendOutcome.Appended) throw new InvalidOperationException("not appended");
                HistoryLedgerWriter.Append(toOracle, o.Roster, o.Run, "5.37.0", shapes: o.Shapes);
                made.Add((suite, id, at, branch));
            }

            // An older tool records what a newer package ran: the larger form, whatever the run's Kronikol.
            void OldRecord()
            {
                n++;
                var scs = Scenarios("P");
                var id = $"gh:{n}:1";
                var at = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero).AddHours(n);
                var generator = Generator();
                var f = Make(id, at, generator, "P", "main", scs, reorders, false, false);
                last = scs.DistinctBy(s => s.Id).ToDictionary(s => s.Id, s => s.Name + "/" + s.Feature);
                said.AppendLine($"5.37.0 records {id} P/main by {generator}: {string.Join(", ", scs.Select(s => $"{s.Id}='{s.Name}'{s.Result}"))}");
                OldAppend(ledger, f);
                HistoryLedgerWriter.Append(oracle, f.Roster, f.Run with { Generator = "5.37.0" }, "5.37.0", shapes: f.Shapes);
                made.Add(("P", id, at, "main"));
            }

            void Shards()
            {
                n++;
                var id = $"gh:{n}:1";
                var at = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero).AddHours(n);
                HistoryFragment[] shards = Enumerable.Range(0, random.Next(2, 4)).Select(k => Make(id, at.AddSeconds(k), Generator(), "P", "main", Scenarios("P"), reorders, false, false) with { Host = "h" + k }).ToArray();
                said.AppendLine($"shards {id}: " + string.Join(" + ", shards.Select(f => f.Run.Generator + " " + string.Join(", ", f.Roster.Names))));
                var folded = HistoryFold.Fold(shards).Single();
                HistoryLedgerWriter.Append(ledger, folded.Roster, folded.Run, "5.38.0", shapes: folded.Shapes);
                HistoryLedgerWriter.Append(oracle, folded.Roster, folded.Run with { Generator = "5.37.0", OldestGenerator = null }, "5.37.0", shapes: folded.Shapes);
                last = [];
                made.Add(("P", id, at, "main"));
            }

            for (var step = 0; step < steps; step++)
            {
                var beforeNames = File.Exists(ledger) ? Names(ledger) : [];
                var keepsNames = false;
                var compacted = false;
                var op = random.Next(100);
                if (op < 40 || n < 2) Append(ledger, oracle);
                else if (op < 48) { if (oldTools) OldRecord(); else Append(ledger, oracle); }
                else if (op < 55) { if (slots) Shards(); else Append(ledger, oracle); }
                else if (op < 65)
                {
                    // A later attempt of a run that is there still.
                    var there = HistoryLedgerReader.Read(ledger, 0).Ledger!;
                    var left = made.Where(m => there.Runs(m.Suite).Any(r => r.Id == m.Id)).ToList();
                    if (left.Count == 0) continue;
                    var which = left[random.Next(left.Count)];
                    var scs = Scenarios(which.Suite).DistinctBy(s => s.Id).ToArray();
                    var at = there.Runs(which.Suite).First(r => r.Id == which.Id).At.AddMinutes(1);
                    var generator = Generator();
                    // The first attempt's names stand, so say them.
                    var roster = there.Roster(there.Runs(which.Suite).First(r => r.Id == which.Id).RosterHash)!;
                    scs = scs.Select(s => roster.IndexOf(s.Id) is >= 0 and var i ? s with { Name = roster.Names[i], Feature = roster.Features[i] } : s).ToArray();
                    var f = Make(which.Id, at, generator, which.Suite, which.Branch, scs, reorders, false, false);
                    var o = Make(which.Id, at, "5.37.0", which.Suite, which.Branch, scs, reorders, false, false);
                    said.AppendLine($"amend {which.Id} by {generator}: {string.Join(", ", scs.Select(s => $"{s.Id}='{s.Name}'{s.Result}"))}");
                    var a = HistoryLedgerWriter.Amend(ledger, f.Roster, f.Run, generator, shapes: f.Shapes).Outcome;
                    var b = HistoryLedgerWriter.Amend(oracle, o.Roster, o.Run, "5.37.0", shapes: o.Shapes).Outcome;
                    if (a != b) return $"amend said {a}, and {b} of whole lines";
                    amended.Add(which.Suite + which.Id);
                }
                else if (op < 73)
                {
                    var window = random.Next(1, 8);
                    said.AppendLine($"prune {window}");
                    HistoryLedgerWriter.Prune(ledger, window, "5.38.0");
                    again = false;
                    Old("Prune", oracle, window);
                    keepsNames = true;
                }
                else if (op < 81)
                {
                    said.AppendLine("compact");
                    HistoryLedgerWriter.Compact(ledger, 50, "5.38.0");
                    again = false;
                    keepsNames = compacted = true;
                }
                else if (op < 86 && oldTools)
                {
                    var verb = random.Next(2) == 0 ? "Prune" : "Compact";
                    said.AppendLine($"5.37.0 {verb}");
                    Old(verb, ledger, 1000);
                    last = [];
                }
                else if (op < 92 && merges)
                {
                    var (t, u) = (File.ReadAllText(ledger), File.ReadAllText(oracle));
                    if (!t.EndsWith('\n')) continue;
                    said.AppendLine("merge: ours");
                    for (var i = random.Next(1, 3); i > 0; i--) Append(ledger, oracle);
                    var (x, xo) = (File.ReadAllText(ledger)[t.Length..], File.ReadAllText(oracle)[u.Length..]);
                    File.WriteAllText(ledger, t); File.WriteAllText(oracle, u);
                    said.AppendLine("merge: theirs");
                    if (random.Next(3) == 0)
                    {
                        // The newest of ours again.
                        var which = made[^1];
                        var torn = random.Next(3) == 0;
                        var scs = Scenarios(which.Suite);
                        var generator = Generator();
                        var minutes = random.Next(-1, 2);
                        said.AppendLine($"{which.Id} {which.Suite}/{which.Branch} again by {generator}, {minutes} minutes later{(torn ? ", ours torn" : "")}: {string.Join(", ", scs.Select(s => $"{s.Id}='{s.Name}'{s.Result}"))}");
                        var f = Make(which.Id, which.At.AddMinutes(minutes), generator, which.Suite, which.Branch, scs, reorders, false, false);
                        var o = Make(which.Id, which.At.AddMinutes(minutes), "5.37.0", which.Suite, which.Branch, scs, reorders, false, false);
                        HistoryLedgerWriter.Append(ledger, f.Roster, f.Run, generator, shapes: f.Shapes);
                        HistoryLedgerWriter.Append(oracle, o.Roster, o.Run, "5.37.0", shapes: o.Shapes);
                        if (torn) (x, xo) = (x[..^random.Next(2, 30)] + "\n", xo[..^random.Next(2, 30)] + "\n");
                        last = [];
                        again = true;
                    }
                    else
                    for (var i = random.Next(1, 3); i > 0; i--) Append(ledger, oracle);
                    var (y, yo) = (File.ReadAllText(ledger)[t.Length..], File.ReadAllText(oracle)[u.Length..]);
                    File.WriteAllText(ledger, t + x + y); File.WriteAllText(oracle, u + xo + yo);
                    said.AppendLine("merged");
                }
                else
                {
                    var bytes = File.ReadAllText(ledger);
                    switch (random.Next(merges ? 5 : 3))
                    {
                        case 0: said.AppendLine("crlf"); File.WriteAllText(ledger, bytes.Replace("\r\n", "\n").Replace("\n", "\r\n")); break;
                        case 3 or 4:
                            // Lines of every kind but a run's twice, and in another order; the runs in theirs, and the header first.
                            said.AppendLine("shuffled");
                            var all = bytes.TrimStart('\uFEFF').Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.Length > 0).ToList();
                            var others = all.Skip(1).Where(l => !l.Contains("\"t\":\"run\"")).ToList();
                            others.AddRange(others.Where(_ => random.Next(5) == 0).ToList());
                            var runs = all.Where(l => l.Contains("\"t\":\"run\"")).ToList();
                            var mixed = new List<string> { all[0] };
                            while (others.Count + runs.Count > 0)
                                if (runs.Count > 0 && (others.Count == 0 || random.Next(3) == 0)) { mixed.Add(runs[0]); runs.RemoveAt(0); }
                                else { var k = random.Next(others.Count); mixed.Add(others[k]); others.RemoveAt(k); }
                            File.WriteAllText(ledger, string.Join("\n", mixed) + "\n");
                            shuffled = true;
                            break;
                        case 1: said.AppendLine("mark"); File.WriteAllText(ledger, bytes, new UTF8Encoding(true)); break;
                        default:
                            var lines = bytes.Split('\n').Where(l => l.Length > 10).ToArray();
                            var line = lines[random.Next(lines.Length)].TrimEnd('\r');
                            said.AppendLine("torn tail of " + line[..20]);
                            File.WriteAllText(ledger, bytes + (bytes.EndsWith('\n') ? "" : "\n") + line[..random.Next(5, line.Length)]);
                            break;
                    }
                    keepsNames = !shuffled;
                }

                log = said + "\n--- ledger ---\n" + File.ReadAllText(ledger);
                var (got, want) = (Readings(ledger, reorders), Readings(oracle, reorders));
                if (got.Count != want.Count) return $"step {step}: {got.Count} runs for {want.Count}";
                for (var i = 0; i < got.Count; i++)
                    if (got[i] != want[i])
                    {
                        var at = Enumerable.Range(0, Math.Min(got[i].Length, want[i].Length)).FirstOrDefault(k => got[i][k] != want[i][k]);
                        return $"step {step}: run {want[i][..12]}\n   got  ...{got[i][Math.Max(0, at - 150)..Math.Min(got[i].Length, at + 200)]}\n   want ...{want[i][Math.Max(0, at - 150)..Math.Min(want[i].Length, at + 200)]}";
                    }
                var findings = HistoryLedgerReader.Verify(ledger).Where(f => !f.Contains("unreadable") && !(again && f.Contains("appears more than once")) && !(merges && f.Contains("header that is not"))).ToList();
                if (findings.Count > 0) return $"step {step}: verify: " + string.Join("; ", findings);
                var names = Names(ledger);
                if (names.FirstOrDefault(p => p.Value.Name.StartsWith('/')) is { Value.Id: not null } blank) return $"step {step}: no name for {blank.Key} {blank.Value.Id}";
                if (keepsNames && !shuffled)
                    foreach (var (key, value) in names)
                        if (beforeNames.TryGetValue(key, out var was) && was != value && !(compacted && (beforeNames.Last(b => b.Value.Id == value.Id).Value == value || slots && beforeNames.Any(b => b.Value == value)))) return $"step {step}: {key} was called {was}, and is called {value}";
                if (!slots && (op < 55 || n < 3) && made.Count > 0)
                    foreach (var (id, name) in last)
                        if (names.LastOrDefault(v => v.Key.Run == made[^1].Id && v.Value.Id == id).Value is { Name: { } shown } && shown != name) return $"step {step}: the run just recorded calls {id} {name}, and it is shown as {shown}";
                if (!merges && !shuffled)
                {
                    var whole = Names(oracle);
                    foreach (var suite in names.Keys.Select(k => k.Suite).Distinct().ToList())
                        if (whole.Keys.Last(k => k.Suite == suite).Run is var newest && !amended.Contains(suite + newest))
                            foreach (var (key, value) in whole.Where(w => w.Key.Suite == suite && w.Key.Run == newest))
                                if (names.GetValueOrDefault(key) != value) return $"step {step}: {key} is {value} in whole lines, and {names.GetValueOrDefault(key)}";
                }
            }
            return null;
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch (IOException) { }
        }
    }

    public static TheoryData<bool, bool, bool, bool, int> Modes => new()
    {
        { false, false, false, false, 0 }, { false, true, false, true, 0 }, { true, true, true, true, 0 }, { false, true, true, true, 0 }, { false, true, true, false, 40 }, { true, true, true, false, 12 }, { false, false, true, false, 5 }
    };

    [Theory]
    [MemberData(nameof(Modes))]
    public void Stories(bool reorders, bool slots, bool oldTools, bool merges, int weak)
    {
        WeakHashes.Of = weak;
        try
        {
            var seeds = int.TryParse(Environment.GetEnvironmentVariable("KRONIKOL_RANDOM_SEEDS"), out var s) ? s : 200;
            var kinds = new Dictionary<string, (int Count, int Steps, int Seed, string What, string Log)>();
            var bad = 0;
            var from = int.TryParse(Environment.GetEnvironmentVariable("KRONIKOL_RANDOM_FROM"), out var fr) ? fr : 1;
            var length = int.TryParse(Environment.GetEnvironmentVariable("KRONIKOL_RANDOM_STEPS"), out var le) ? le : 25;
            Parallel.For(from, from + seeds, new ParallelOptions { MaxDegreeOfParallelism = int.TryParse(Environment.GetEnvironmentVariable("KRONIKOL_RANDOM_LANES"), out var la) ? la : 4 }, seed =>
            {
                string? what;
                string log;
                try { what = One(seed, length, reorders, slots, oldTools, merges, out log); }
                catch (Exception e) { what = "threw " + e; log = ""; }
                if (what is null) return;
                lock (kinds) {
                bad++;
                var kind = System.Text.RegularExpressions.Regex.Replace(what.Split('\n')[0], "[0-9a-f]{8,}|[0-9]+", "#");
                kind = kind.Length > 60 ? kind[..60] : kind;
                var steps = log.Split('\n').TakeWhile(l => !l.StartsWith("---")).Count();
                if (!kinds.TryGetValue(kind, out var held) || steps < held.Steps) kinds[kind] = (held.Count + 1, steps, seed, what, log);
                else kinds[kind] = held with { Count = held.Count + 1 };
                }
            });
            _out.WriteLine($"{bad} of {seeds} seeds differ");
            foreach (var (kind, held) in kinds.OrderByDescending(k => k.Value.Count).Take(6))
                _out.WriteLine($"=== {held.Count}x {kind}\nseed {held.Seed}: {held.What}\n{(held.Log.Length > 6000 ? held.Log[..6000] : held.Log)}");
            Assert.Equal(0, bad);
        }
        finally { WeakHashes.Of = 0; }
    }
}
