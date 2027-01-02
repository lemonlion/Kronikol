using Kronikol;
using Kronikol.History;
using Kronikol.Reports;
using Probe;

void Case(string name, Action<World> run)
{
    if (args.Length > 0 && !args.Contains(name)) return;
    Console.WriteLine($"\n=== {name}");
    using var world = new World();
    try { run(world); } catch (Exception e) { Console.WriteLine("  THREW " + e); }
}
void Say(string label, string text) => Console.WriteLine($"  {label,-46} {text}");
string MergedData(World w, string name) { var d = Path.GetDirectoryName(w.Out(name))!; var k = Path.Combine(d, "merged.krkl"); return File.Exists(k) ? k : Path.Combine(d, "merged.json"); }
void Diagnostics(World w, string name) { foreach (var d in Kronikol.Reports.Merge.MergeableReportReader.ReadFile(MergedData(w, name)).Diagnostics) Say("  diagnostic", d.Message.Replace(w.Root, "<w>")); }
void Warnings(World w, string all) { foreach (var l in all.Split('\n').Where(l => l.StartsWith("Warning", StringComparison.Ordinal))) Say("  stderr", l.Trim().Replace(w.Root, "<w>")); }
void Merge(World w, string label, string name, Func<string, string?> env, params string[] inputs)
{
    var m = w.Merge(name, env, inputs);
    if (!m.All.Contains("Wrote", StringComparison.Ordinal)) { Console.WriteLine("  " + label + ": " + m.All.Replace(w.Root, "<w>")); return; }
    Say(label, m.History + "   rows " + w.RowsOf(name)); Warnings(w, m.All);
}
void Baseline(World w, int runs, params string[] names)
{
    for (var run = 1; run <= runs; run++)
    {
        w.Run(w.Dir("run" + run), run, World.Gh(run), [World.F("Feature", names.Select((n, i) => w.S("t" + n, n)).ToArray())]);
        w.Record(World.Gh(run), w.Dir("run" + run));
    }
}
string Kept(string dir) => Directory.Exists(Path.Combine(dir, "runs")) ? string.Join(" ", Directory.GetDirectories(Path.Combine(dir, "runs")).Select(Path.GetFileName)) : "(none)";
string Last(World w) => w.LedgerLines().Split('\n').Last().Trim();
Action<ReportConfigurationOptions> Id(string id) => o => o.HistoryRunId = id;

// C1. Off CI (GitLab, Jenkins) with the host's run id and the default KeepRuns = 3: the LAST FAILING run is pinned, the passing retry is pruned
Case("pruned-recovered", w =>
{
    Baseline(w, 3, "A", "B", "C", "D", "E", "G");
    var dir = w.Dir("run7");
    var id = Id("gitlab:77:1");
    w.Run(dir, 7, World.Local, [World.F("Feature", w.S("tA", "A", failed: true), w.S("tB", "B"))], id);
    w.Run(dir, 7, World.Local, [World.F("Feature", w.S("tA", "A", ms: 1100))], id, minutes: 1);
    foreach (var (n, m) in new[] { ("C", 2), ("D", 3), ("E", 4), ("G", 5) })
        w.Run(dir, 7, World.Local, [World.F("Feature", w.S("t" + n, n))], id, minutes: m);
    Say("kept under runs/", Kept(dir));
    Merge(w, "merge of the folder", "m1", World.Local, dir);
    World.CopyOnly(dir, w.Dir("alone"), "TestRunReport.krkl");
    Merge(w, "merge of the report alone", "m2", World.Local, w.Dir("alone"));
    Say("gate on the folder", w.Gate(World.Local, dir));
    Say("record", w.Record(World.Local, dir)); Say("ledger", Last(w));
});

// C2. A test whose name holds a value made anew by each process (a Guid, a time, a port): its retry has another id
Case("name-moves", w =>
{
    Baseline(w, 3, "A", "B");
    var dir = w.Dir("run7");
    w.Run(dir, 7, World.Gh(7), [World.F("Feature", w.S("t1", "order 3f2a is placed", failed: true), w.S("tB", "B"))]);
    w.Run(dir, 7, World.Gh(7), [World.F("Feature", w.S("t1", "order 9c41 is placed", ms: 1100))], minutes: 1);
    World.CopyOnly(dir, w.Dir("alone"), "TestRunReport.krkl");
    Merge(w, "merge of the folder", "m1", World.Gh(7), dir);
    Merge(w, "merge of the report alone", "m2", World.Gh(7), w.Dir("alone"));
    Say("record", w.Record(World.Gh(7), dir)); Say("ledger", Last(w));
});

// C3. LightBDD's bypass: the scenario ran and its other steps passed. A retry of a failed one that ends Bypassed
Case("bypassed-retry", w =>
{
    for (var run = 1; run <= 3; run++) { w.Run(w.Dir("run" + run), run, World.Gh(run), [World.F("Feature", w.S("tA", "A") with { Result = ExecutionResult.Bypassed }, w.S("tB", "B"))]); w.Record(World.Gh(run), w.Dir("run" + run)); }
    var dir = w.Dir("run7");
    w.Run(dir, 7, World.Gh(7), [World.F("Feature", w.S("tA", "A", failed: true), w.S("tB", "B"))]);
    w.Run(dir, 7, World.Gh(7), [World.F("Feature", w.S("tA", "A", ms: 1100) with { Result = ExecutionResult.Bypassed }, w.S("tB", "B", ms: 1100))], minutes: 1);
    World.CopyOnly(dir, w.Dir("alone"), "TestRunReport.krkl");
    Merge(w, "merge of the folder", "m1", World.Gh(7), dir);
    Merge(w, "merge of the report alone", "m2", World.Gh(7), w.Dir("alone"));
    Say("gate on the folder", w.Gate(World.Gh(7), dir));
    Say("record", w.Record(World.Gh(7), dir)); Say("ledger", Last(w));
});

// C4. A suite with one test that is always skipped, run whole again: is anything missing?
Case("retry-all-with-a-skip", w =>
{
    Baseline(w, 3, "A", "B");
    var dir = w.Dir("run7");
    Scenario K(int ms) => w.S("tK", "K", ms: ms) with { Result = ExecutionResult.Skipped };
    w.Run(dir, 7, World.Gh(7), [World.F("Feature", w.S("tA", "A", failed: true), w.S("tB", "B"), K(1))]);
    w.Run(dir, 7, World.Gh(7), [World.F("Feature", w.S("tA", "A", ms: 1100), w.S("tB", "B", ms: 1100), K(2))], minutes: 1);
    World.CopyOnly(dir, w.Dir("alone"), "TestRunReport.krkl");
    Merge(w, "merge of the report alone", "m2", World.Gh(7), w.Dir("alone"));
});

// C5. Three processes: all, the failed one, all again
Case("retry-then-all", w =>
{
    Baseline(w, 3, "A", "B");
    var dir = w.Dir("run7");
    w.Run(dir, 7, World.Gh(7), [World.F("Feature", w.S("tA", "A", failed: true), w.S("tB", "B"))]);
    w.Run(dir, 7, World.Gh(7), [World.F("Feature", w.S("tA", "A", failed: true, ms: 1100))], minutes: 1);
    w.Run(dir, 7, World.Gh(7), [World.F("Feature", w.S("tA", "A", ms: 1200), w.S("tB", "B", ms: 1200))], minutes: 2);
    World.CopyOnly(dir, w.Dir("alone"), "TestRunReport.krkl");
    Merge(w, "merge of the report alone", "m2", World.Gh(7), w.Dir("alone"));
    // the same with history off: no fragment, so no ids to compare with
    var c = w.Dir("run7c");
    w.Run(c, 7, World.Gh(7), [World.F("Feature", w.S("tA", "A", failed: true), w.S("tB", "B"))], o => o.GenerateHistoryFragment = false);
    w.Run(c, 7, World.Gh(7), [World.F("Feature", w.S("tA", "A", ms: 1100), w.S("tB", "B", ms: 1100))], o => o.GenerateHistoryFragment = false, minutes: 1);
    World.CopyOnly(c, w.Dir("alone2"), "TestRunReport.krkl");
    Merge(w, "two whole processes, no fragment", "m3", World.Gh(7), w.Dir("alone2"));
});

// C6. Section 5.1's day limit as it is written: the second run, two days on, names no earlier process, so it writes no key. The merge then takes it for an older library's.
Case("day-limit", w =>
{
    Baseline(w, 1, "A", "B", "C");
    var dir = w.Dir("dev");
    var id = Id("gitlab::1");   // $CI_PIPELINE_ID is empty on a developer's machine
    void Set(ReportConfigurationOptions o) { id(o); o.CompressTestRunReport = false; }
    w.Run(dir, 7, World.Local, [World.F("Feature", w.S("tA", "A", failed: true), w.S("tB", "B"))], Set);
    w.Run(dir, 55, World.Local, [World.F("Feature", w.S("tB", "B"), w.S("tC", "C"))], Set);
    // what the limit makes of the second run's two files: no key in either
    foreach (var name in new[] { "TestRunReport.json", "Run.json" })
    {
        var json = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(dir, name)))!.AsObject();
        Say(name + " names", json["earlierProcesses"]?.AsArray().Count.ToString() ?? "none"); json.Remove("earlierProcesses");
        File.WriteAllText(Path.Combine(dir, name), json.ToJsonString());
    }
    Merge(w, "merge of the folder, two days on", "m1", World.Local, dir);
});

// C7. A process that was pruned or never kept: record against the merge
Case("not-kept-record", w =>
{
    Baseline(w, 3, "A", "B", "C");
    var dir = w.Dir("run7");
    Func<string, string?> env = n => n == "KRONIKOL_KEEP_RUNS" ? "off" : null;
    w.Run(dir, 7, env, [World.F("Feature", w.S("tA", "A", failed: true), w.S("tB", "B"))], Id("gitlab:77:1"));
    w.Run(dir, 7, env, [World.F("Feature", w.S("tC", "C"))], Id("gitlab:77:1"), minutes: 1);
    Merge(w, "merge of the folder", "m1", World.Local, dir);
    Say("gate on the folder", w.Gate(World.Local, dir));
    Say("record", w.Record(World.Local, dir)); Say("ledger", Last(w));
});

// C8. Two SHARDS of one run, one after the other on an agent that keeps its workspace (Azure DevOps' default), each job uploading its data file
Case("shards-on-one-agent", w =>
{
    Baseline(w, 3, "A", "B", "C", "D");
    var ws = w.Dir("ws");
    w.Run(ws, 7, World.Gh(7), [World.F("Feature", w.S("tA", "A", failed: true), w.S("tB", "B"))]);
    World.CopyOnly(ws, w.Dir("artifacts", "shard1"), "TestRunReport.krkl"); World.CopyAll(ws, w.Dir("folders", "shard1"));
    w.Run(ws, 7, World.Gh(7), [World.F("Feature", w.S("tC", "C"), w.S("tD", "D"))], minutes: 1);
    World.CopyOnly(ws, w.Dir("artifacts", "shard2"), "TestRunReport.krkl"); World.CopyAll(ws, w.Dir("folders", "shard2"));
    Merge(w, "merge of the two data files", "m1", World.Gh(7), w.Dir("artifacts")); Diagnostics(w, "m1");
    Merge(w, "merge of the two folders", "m2", World.Gh(7), w.Dir("folders"));
    Say("record of the two folders", w.Record(World.Gh(7), w.Dir("folders"))); Say("ledger", Last(w));
});

// C9. A row put back from the list has no calls. Merged again, gated, imported: what does its empty call set say?
Case("remerge-row", w =>
{
    for (var run = 1; run <= 6; run++)
    {
        w.Run(w.Dir("run" + run), run, World.Gh(run), [World.F("Feature", w.S("tA", "A", false, 1000, "http://h/one", "http://h/two"), w.S("tB", "B"), w.S("tC", "C"), w.S("tD", "D"))]);
        w.Record(World.Gh(run), w.Dir("run" + run));
    }
    var dir = w.Dir("run7", "x");
    w.Run(dir, 7, World.Gh(7), [World.F("Feature", w.S("tA", "A", true, 1000, "http://h/one", "http://h/two"), w.S("tB", "B"))]);
    w.Run(dir, 7, World.Gh(7), [World.F("Feature", w.S("tC", "C"))], minutes: 1);
    World.CopyOnly(dir, w.Dir("alone"), "TestRunReport.krkl");
    Merge(w, "merge of the report alone", "m1", World.Gh(7), w.Dir("alone"));
    var other = w.Dir("run7", "y");
    w.Run(other, 7, World.Gh(7), [World.F("Feature", w.S("tD", "D"))]);
    World.CopyOnly(other, w.Dir("other"), "TestRunReport.krkl");
    Merge(w, "that merged file and another shard", "m2", World.Gh(7), Path.GetDirectoryName(w.Out("m1"))!, w.Dir("other"));
    Merge(w, "the last output left in the folder", "m3", World.Gh(7), Path.GetDirectoryName(w.Out("m1"))!, w.Dir("alone"));
    Merge(w, "the last output and the whole folder", "m4", World.Gh(7), Path.GetDirectoryName(w.Out("m1"))!, dir);
    Diagnostics(w, "m4");
    Say("gate on the merged report", w.Gate(World.Gh(7), Path.GetDirectoryName(w.Out("m1"))!));
    Say("query failures", string.Join(" | ", w.QueryAll("failures", World.Gh(7), Path.GetDirectoryName(w.Out("m1"))!).Split('\n').Where(l => l.Trim().Length > 0).Take(9)).Replace(w.Root, "<w>"));
    var digest = Path.Combine(Path.GetDirectoryName(w.Out("m1"))!, "Failures.md");
    Console.WriteLine(string.Join("\n", File.ReadAllLines(digest).Select(l => "      | " + l)).Replace(w.Root, "<w>"));
});

// C10. Digest and fragment both off
Case("no-names", w =>
{
    Baseline(w, 3, "A", "B", "C");
    var dir = w.Dir("run7");
    void Set(ReportConfigurationOptions o) { o.GenerateFailuresDigest = false; o.GenerateHistoryFragment = false; }
    w.Run(dir, 7, World.Gh(7), [World.F("Feature", w.S("tA", "A", failed: true), w.S("tB", "B"))], Set);
    w.Run(dir, 7, World.Gh(7), [World.F("Feature", w.S("tC", "C"))], Set, minutes: 1);
    World.CopyOnly(dir, w.Dir("alone"), "TestRunReport.krkl");
    Merge(w, "merge of the report alone", "m1", World.Gh(7), w.Dir("alone"));
});

// C11. The second process moved the first away and died: record against the merge
Case("died", w =>
{
    Baseline(w, 3, "A", "B", "C");
    var dir = w.Dir("run7", "x"); var other = w.Dir("run7", "y");
    w.Run(dir, 7, World.Gh(7), [World.F("Feature", w.S("tA", "A", failed: true), w.S("tB", "B"))]);
    w.Run(dir, 7, World.Gh(7), [World.F("Feature", w.S("tA", "A", ms: 1100))], minutes: 1);
    foreach (var f in Directory.GetFiles(dir)) File.Delete(f);
    w.Run(other, 7, World.Gh(7), [World.F("Feature", w.S("tC", "C"))]);
    Merge(w, "merge of the run's folder", "m1", World.Gh(7), w.Dir("run7"));
    Say("record", w.Record(World.Gh(7), w.Dir("run7"))); Say("ledger", Last(w));
});

// C12. Two frameworks in one folder: record against the merge
Case("two-frameworks-record", w =>
{
    void Both(string dir, int run, bool fails)
    {
        World.OnHost("net8.0 windows x64");
        w.Run(dir, run, World.Gh(run), [World.F("Feature", w.S("tA", "A", failed: fails), w.S("tB", "B"))]);
        World.OnHost("net10.0 windows x64");
        w.Run(dir, run, World.Gh(run), [World.F("Feature", w.S("tA", "A", ms: 1100), w.S("tB", "B", ms: 1100))], minutes: 3);
        World.OnHost(null);
    }
    for (var run = 1; run <= 6; run++) { Both(w.Dir("run" + run), run, false); w.Record(World.Gh(run), w.Dir("run" + run)); }
    Both(w.Dir("run7"), 7, true);
    Merge(w, "merge of the folder", "m1", World.Gh(7), w.Dir("run7"));
    Say("gate on the folder", w.Gate(World.Gh(7), w.Dir("run7")));
    Say("record", w.Record(World.Gh(7), w.Dir("run7"))); Say("ledger", Last(w));
});

// C14. Two rows alike, [P, F] and then the whole suite again with the same outcome: which row failed twice?
Case("alike-alone", w =>
{
    for (var run = 1; run <= 6; run++) { w.Run(w.Dir("run" + run), run, World.Gh(run), [World.F("Feature", w.S("t1", "alike"), w.S("t2", "alike"))]); w.Record(World.Gh(run), w.Dir("run" + run)); }
    var dir = w.Dir("run7");
    w.Run(dir, 7, World.Gh(7), [World.F("Feature", w.S("t1", "alike"), w.S("t2", "alike", failed: true))]);
    w.Run(dir, 7, World.Gh(7), [World.F("Feature", w.S("t1", "alike", ms: 1100), w.S("t2", "alike", failed: true, ms: 1100))], minutes: 1);
    World.CopyOnly(dir, w.Dir("alone"), "TestRunReport.krkl");
    Merge(w, "merge of the folder", "m1", World.Gh(7), dir);
    Merge(w, "merge of the report alone", "m2", World.Gh(7), w.Dir("alone"));
});

// C17. An ingest's row that is not a test, in both processes, each with calls of its own
Case("not-a-test", w =>
{
    Baseline(w, 1, "A", "B");
    var dir = w.Dir("run7");
    w.Run(dir, 7, World.Gh(7), [World.F("Feature", w.S("tA", "A", failed: true), w.S("n", "Unattributed", false, 1, "http://h/first", "http://h/second") with { NotATest = true })]);
    w.Run(dir, 7, World.Gh(7), [World.F("Feature", w.S("tA", "A", ms: 1100), w.S("n", "Unattributed", false, 1, "http://h/third") with { NotATest = true })], minutes: 1);
    Merge(w, "merge of the folder", "m1", World.Gh(7), dir);
    var report = Kronikol.Reports.Merge.MergeableReportReader.ReadFile(MergedData(w, "m1"));
    foreach (var s in report.Features.SelectMany(f => f.Scenarios)) Say("  " + s.DisplayName, string.Join(" ", report.Interactions.Where(i => i.TestId == s.Id && i.Type == Kronikol.Tracking.RequestResponseType.Request).Select(i => i.Uri.ToString())));
    // the same two as two shards
    var (a, b) = (w.Dir("run8", "a"), w.Dir("run8", "b"));
    w.Run(a, 8, World.Gh(8), [World.F("Feature", w.S("tA", "A"), w.S("n", "Unattributed", false, 1, "http://h/first", "http://h/second") with { NotATest = true })]);
    w.Run(b, 8, World.Gh(8), [World.F("Feature", w.S("tB", "B"), w.S("n", "Unattributed", false, 2, "http://h/third") with { NotATest = true })]);
    Merge(w, "the same as two shards", "m2", World.Gh(8), a, b);
});

// Random sequences of one folder against what the run did: the last verdict of each scenario, and its tries.
// MODE: ci (everything kept) | keepN (off CI with the host's run id, KeepRuns = N) | off. ROWS: unique | alike. NAMES=2: two report names.
Case("random", w0 =>
{
    string Env(string n, string d) => Environment.GetEnvironmentVariable(n) is { Length: > 0 } v ? v : d;
    var mode = Env("MODE", "ci"); var alike = Env("ROWS", "unique") == "alike"; var twoNames = Env("NAMES", "1") == "2"; var skips = Env("SKIPS", "1") == "1"; var twoSuites = Env("SUITES", "1") == "2";
    var range = Env("SEEDS", "1-20").Split('-').Select(int.Parse).ToArray();
    var bad = new Dictionary<string, int>(); var shown = new Dictionary<string, int>();
    for (var seed = range[0]; seed <= range[1]; seed++)
    {
        var random = new Random(seed);
        using var w = new World();
        w.Baseline("run", 1);
        var dir = w.Dir("run7");
        Func<string, string?> env = mode == "ci" ? World.Gh(7) : mode == "off" ? n => n == "KRONIKOL_KEEP_RUNS" ? "off" : null : World.Local;
        var pool = new List<string> { "A", "B", "C", "D" }; if (alike) { pool.Add("A"); pool.Add("A"); }
        var truth = new Dictionary<string, (char Result, int? Tries)>();   // by name (and name of report)
        var story = new List<string>();
        var processes = random.Next(2, 7);
        for (var p = 0; p < processes; p++)
        {
            var name = twoNames && random.Next(2) == 0 ? "Integration" : "TestRunReport";
            var suite = twoSuites && random.Next(2) == 0 ? "other" : "suite";
            var ran = p == 0 ? pool.ToList() : pool.Where(_ => random.Next(2) == 0).ToList();
            if (p == 0 && random.Next(2) == 0) ran = pool.Where(_ => random.Next(3) != 0).ToList();
            if (ran.Count == 0) ran.Add("A");
            var scenarios = new List<Scenario>(); var said = new List<string>(); var i = 0;
            foreach (var n in ran)
            {
                var roll = random.Next(skips ? 7 : 6); var result = roll < 3 ? ExecutionResult.Passed : roll < 6 ? ExecutionResult.Failed : ExecutionResult.Skipped;
                scenarios.Add(w.S($"p{p}-{i++}", n, result == ExecutionResult.Failed, random.Next(900, 5000)) with { Result = result });
                var c = result == ExecutionResult.Passed ? 'P' : result == ExecutionResult.Failed ? 'F' : 'S'; said.Add(n + c);
                if (alike) continue;
                var key = suite + "/" + name + "/" + n;
                if (!truth.TryGetValue(key, out var was)) truth[key] = (c, null);
                else if (was.Result is 'P' or 'F' && c == 'S') { }
                else truth[key] = (c, was.Result == 'F' ? (was.Tries ?? 1) + 1 : was.Tries);
            }
            story.Add($"[{(twoSuites ? suite + " " : "")}{(twoNames ? name + " " : "")}{string.Join(" ", said)}]");
            w.Run(dir, 7, env, [World.F("Feature", scenarios.ToArray())], o =>
            {
                o.HtmlTestRunReportFileName = name; o.SuiteName = suite;
                if (mode != "ci") o.HistoryRunId = "gitlab:77:1";
                if (mode.StartsWith("keep")) o.KeepRuns = int.Parse(mode[4..]);
            }, minutes: p * 2);
        }
        void Check(string what, IEnumerable<string> got, IEnumerable<string> want)
        {
            var (g, t) = (string.Join(" ", got.Order(StringComparer.Ordinal)), string.Join(" ", want.Order(StringComparer.Ordinal)));
            if (g == t) return;
            bad[what] = bad.GetValueOrDefault(what) + 1;
            if ((shown[what] = shown.GetValueOrDefault(what) + 1) <= 3) { Say($"seed {seed} {what}", string.Join(" ", story)); Say("    got", g); Say("    want", t); }
        }
        string[] RowsOf(string name) => w.RowsOf(name).Split(", ");
        if (!alike)
        {
            var want = truth.Select(t => $"{t.Key.Split('/')[2]}={t.Value.Result}{(t.Value.Tries is { } n ? "@" + n : "")}").ToList();
            if (Env("DROP", "") != "" && Directory.Exists(Path.Combine(dir, "runs")))
            {
                // an artifact that holds some of the kept reports: what is red has to stay what the run left red
                var part = w.Dir("part"); World.CopyAll(dir, part);
                foreach (var k in Directory.GetDirectories(Path.Combine(part, "runs"))) if (random.Next(2) == 0) { Directory.Delete(k, true); story.Add("without " + Path.GetFileName(k)[9..]); }
                w.Merge("m3", World.Local, part);
                Check("part of the kept reports, what is red", w.RowsOf("m3").Split(", ").Where(r => r.Contains("=F")).Select(r => r.Split('@')[0]), want.Where(r => r.Contains("=F")).Select(r => r.Split('@')[0]));
                continue;
            }
            string[] Red(IEnumerable<string> rows) => rows.Where(r => r.Contains("=F")).Select(r => r.Split('@')[0]).ToArray();
            string[] There(string[] rows) => want.Where(x => rows.Any(r => r.Split('=')[0] == x.Split('=')[0])).ToArray();
            w.Merge("m1", World.Local, dir); var one = RowsOf("m1");
            if (mode == "ci") Check("whole", one, want); else { Check("whole, what is red", Red(one), Red(want)); Check("whole, what is there", one, There(one)); }
            foreach (var f in Directory.GetFiles(dir, "*.krkl")) { Directory.CreateDirectory(w.Dir("alone")); File.Copy(f, Path.Combine(w.Dir("alone"), Path.GetFileName(f))); }
            w.Merge("m2", World.Local, w.Dir("alone"));
            var two = RowsOf("m2");
            Check("alone, what is red", two.Where(r => r.Contains("=F")).Select(r => r.Split('@')[0]), want.Where(r => r.Contains("=F")).Select(r => r.Split('@')[0]));
            Check("alone, tries of what is there", two, want.Where(x => two.Any(r => r.Split('=')[0] == x.Split('=')[0])));
            if (!twoNames && !twoSuites)
            {
                w.Record(env, dir);
                var read = HistoryLedgerReader.Read(w.Ledger, 0).Ledger!; var own = read.Runs("suite").Last(); var roster = read.Roster(own.RosterHash)!;
                Check(mode == "ci" ? "record" : "record, what is red", mode != "ci" ? Red(roster.Entries().Select((e, i) => $"{e.Name}={own.Results[i]}")) : roster.Entries().Select((e, i) => $"{e.Name}={own.Results[i]}{(own.Attempts.Length > i && own.Attempts[i] != '-' ? "@" + own.Attempts[i] : "")}"), mode == "ci" ? want : Red(want));
                if (Env("GATE", "") == "") continue;
                var gate = w.Gate(World.Local, dir);
                Check("gate exit", [gate.Contains("exit 1") ? "red" : "green"], [want.Any(x => x.Contains("=F")) ? "red" : "green"]);
            }
        }
        else
        {
            // rows alike: the merge of everything against record, and the report alone against everything, by what is red
            w.Merge("m1", World.Local, dir); World.CopyOnly(dir, w.Dir("alone"), "TestRunReport.krkl"); w.Merge("m2", World.Local, w.Dir("alone")); w.Record(env, dir);
            var read = HistoryLedgerReader.Read(w.Ledger, 0).Ledger!; var own = read.Runs("suite").Last(); var roster = read.Roster(own.RosterHash)!;
            Check("record against whole", roster.Entries().Select((e, i) => $"{e.Name}={own.Results[i]}{(own.Attempts.Length > i && own.Attempts[i] != '-' ? "@" + own.Attempts[i] : "")}"), RowsOf("m1"));
            Check("alone, what is red", RowsOf("m2").Where(r => r.Contains("=F")).Select(r => r.Split('@')[0]), RowsOf("m1").Where(r => r.Contains("=F")).Select(r => r.Split('@')[0]));
        }
    }
    Say("differ", string.Join(", ", bad.Select(b => $"{b.Key}: {b.Value}")) + $" of {range[1] - range[0] + 1}");
});

// C18. A test that has failed all along, put back from the list, and that merged file merged once more
Case("remerge-failing", w =>
{
    for (var run = 1; run <= 6; run++) { w.Run(w.Dir("run" + run), run, World.Gh(run), [World.F("Feature", w.S("tA", "A", true, 1000, "http://h/one", "http://h/two"), w.S("tC", "C"), w.S("tD", "D"))]); w.Record(World.Gh(run), w.Dir("run" + run)); }
    var dir = w.Dir("run7", "x"); var other = w.Dir("run7", "y");
    w.Run(dir, 7, World.Gh(7), [World.F("Feature", w.S("tA", "A", true, 1000, "http://h/one", "http://h/two"))]);
    w.Run(dir, 7, World.Gh(7), [World.F("Feature", w.S("tC", "C"))], minutes: 1);
    w.Run(other, 7, World.Gh(7), [World.F("Feature", w.S("tD", "D"))]);
    World.CopyOnly(dir, w.Dir("alone"), "TestRunReport.krkl"); World.CopyOnly(other, w.Dir("other"), "TestRunReport.krkl");
    Merge(w, "merge of the two reports", "m0", World.Gh(7), w.Dir("alone"), w.Dir("other"));
    Merge(w, "merge of the first alone", "m1", World.Gh(7), w.Dir("alone"));
    Merge(w, "that merged file and the other shard", "m2", World.Gh(7), Path.GetDirectoryName(w.Out("m1"))!, w.Dir("other"));
    Say("query history on m0", w.Query("history", World.Gh(7), Path.GetDirectoryName(w.Out("m0"))!, "--history", w.Ledger));
});

// C19. Two frameworks in one folder, the first one's file naming its own runtime as it would: record against the merge
Case("frameworks", w =>
{
    void Both(string dir, int run, bool fails)
    {
        void Set(ReportConfigurationOptions o) => o.CompressTestRunReport = false;
        World.OnHost("net8.0 windows x64");
        w.Run(dir, run, World.Gh(run), [World.F("Feature", w.S("tA", "A", failed: fails), w.S("tB", "B"))], Set);
        var file = Path.Combine(dir, "TestRunReport.json");
        File.WriteAllText(file, File.ReadAllText(file).Replace(System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription, ".NET 8.0.11"));
        World.OnHost("net10.0 windows x64");
        w.Run(dir, run, World.Gh(run), [World.F("Feature", w.S("tA", "A", ms: 1100), w.S("tB", "B", ms: 1100))], Set, minutes: 3);
        World.OnHost(null);
    }
    for (var run = 1; run <= 6; run++) { Both(w.Dir("run" + run), run, false); w.Record(World.Gh(run), w.Dir("run" + run)); }
    Both(w.Dir("run7"), 7, true);
    Merge(w, "merge of the folder", "m1", World.Gh(7), w.Dir("run7"));
    Say("gate on the folder", w.Gate(World.Gh(7), w.Dir("run7")));
    Say("record", w.Record(World.Gh(7), w.Dir("run7"))); Say("ledger", Last(w));
});

// C23. How large the list gets: one process whose environment is down, then two small steps
Case("list-size", w =>
{
    var dir = w.Dir("run7");
    var message = string.Join("\n", Enumerable.Range(0, 60).Select(i => $"   at Some.Service.Client.Call{i}(String path, CancellationToken token) in /src/Client.cs:line {i}"));
    w.Run(dir, 7, World.Gh(7), [World.F("Feature", Enumerable.Range(0, 200).Select(i => w.S("t" + i, "scenario " + i, failed: true) with { ErrorMessage = "Connection refused\n" + message }).ToArray())], o => o.CompressTestRunReport = false);
    void Sizes(string label) => Say(label, $"Run.json {new FileInfo(Path.Combine(dir, "Run.json")).Length:N0} bytes, data file {new FileInfo(Path.Combine(dir, "TestRunReport.json")).Length:N0} bytes");
    Sizes("the first process");
    w.Run(dir, 7, World.Gh(7), [World.F("Feature", w.S("a", "A"))], o => o.CompressTestRunReport = false, minutes: 1); Sizes("the second, of one scenario");
    w.Run(dir, 7, World.Gh(7), [World.F("Feature", w.S("b", "B"))], o => o.CompressTestRunReport = false, minutes: 2); Sizes("the third, of one scenario");
});

// C25. A run that appends its own line, amended by each later process
Case("amend", w =>
{
    var id = Id("gitlab:77:1");
    void P(string dir, int minutes, params (string Name, ExecutionResult Result)[] ran) =>
        w.Run(dir, 7, World.Local, [World.F("Feature", ran.Select((r, i) => w.S("t" + r.Name, r.Name, r.Result == ExecutionResult.Failed) with { Result = r.Result }).ToArray())], id, minutes: minutes, writesLedger: true);
    P(w.Dir("x"), 0, ("A", ExecutionResult.Failed), ("B", ExecutionResult.Passed), ("K", ExecutionResult.Skipped));
    Say("after 1", Last(w));
    P(w.Dir("x"), 1, ("A", ExecutionResult.Bypassed), ("B", ExecutionResult.Passed), ("K", ExecutionResult.Skipped));
    Say("after 2: A bypassed, B passed again", Last(w));
    P(w.Dir("x"), 2, ("A", ExecutionResult.Skipped), ("B", ExecutionResult.Failed));
    Say("after 3: A skipped, B failed", Last(w));
});

// C27. The first process by an older library: its Run.json has none of the new members
Case("older-first", w =>
{
    Baseline(w, 3, "A", "B", "C");
    var dir = w.Dir("run7");
    void Strip() { var f = Path.Combine(dir, "Run.json"); var json = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(f))!.AsObject(); foreach (var m in new[] { "report", "host", "earlierProcesses" }) json.Remove(m); File.WriteAllText(f, json.ToJsonString()); }
    w.Run(dir, 7, World.Gh(7), [World.F("Feature", w.S("tA", "A", failed: true), w.S("tB", "B"))]); Strip();
    w.Run(dir, 7, World.Gh(7), [World.F("Feature", w.S("tA", "A", ms: 1100))], minutes: 1);
    World.CopyOnly(dir, w.Dir("two"), "TestRunReport.krkl");
    w.Run(dir, 7, World.Gh(7), [World.F("Feature", w.S("tC", "C"))], minutes: 2);
    World.CopyOnly(dir, w.Dir("three"), "TestRunReport.krkl");
    Merge(w, "the second's report alone", "m1", World.Gh(7), w.Dir("two"));
    Merge(w, "the third's report alone", "m2", World.Gh(7), w.Dir("three"));
    Merge(w, "the third's folder", "m3", World.Gh(7), dir);
});

// C30. Two legs of a matrix, on each of which the first step fails the same test the same way; the reports alone
Case("legs-alone", w =>
{
    for (var run = 1; run <= 6; run++)
    {
        foreach (var leg in new[] { "linux", "windows" }) w.Run(w.Dir("run" + run, leg), run, World.Gh(run), [World.F("Feature", w.S("tA", "A", ms: leg.Length * 200), w.S("tB", "B", ms: leg.Length * 200))]);
        w.Record(World.Gh(run), w.Dir("run" + run));
    }
    foreach (var leg in new[] { "linux", "windows" })
    {
        var dir = w.Dir("run7", leg);
        w.Run(dir, 7, World.Gh(7), [World.F("Feature", w.S("tA", "A", failed: true, ms: leg.Length * 200))]);
        w.Run(dir, 7, World.Gh(7), [World.F("Feature", w.S("tB", "B", ms: leg.Length * 200))], minutes: 1);
        World.CopyOnly(dir, w.Dir("alone", leg), "TestRunReport.krkl");
    }
    Merge(w, "merge of the two folders", "m1", World.Gh(7), w.Dir("run7"));
    Merge(w, "merge of the two reports alone", "m2", World.Gh(7), w.Dir("alone")); Diagnostics(w, "m2");
    Say("record", w.Record(World.Gh(7), w.Dir("run7"))); Say("ledger", Last(w));
});

// C31. The merged report against last-green: what diff says of a row whose calls are not here
Case("diff-row", w =>
{
    var green = w.Dir("green");
    w.Run(green, 6, World.Gh(6), [World.F("Feature", w.S("tA", "A", false, 1000, "http://h/one", "http://h/two"), w.S("tC", "C"))]); w.Record(World.Gh(6), green);
    var dir = w.Dir("run7");
    w.Run(dir, 7, World.Gh(7), [World.F("Feature", w.S("tA", "A", true, 1000, "http://h/one", "http://h/two"))]);
    w.Run(dir, 7, World.Gh(7), [World.F("Feature", w.S("tC", "C"))], minutes: 1);
    World.CopyOnly(dir, w.Dir("alone"), "TestRunReport.krkl");
    Merge(w, "merge of the report alone", "m1", World.Gh(7), w.Dir("alone"));
    var merged = MergedData(w, "m1");
    foreach (var q in new[] { new[] { "diff", Path.Combine(green, "TestRunReport.krkl"), merged }, ["flow", merged, "s0"], ["steps", merged, "s0"], ["show", merged, "s0"] })
    {
        var (o, e) = (new StringWriter(), new StringWriter());
        var exit = Kronikol.Query.QueryCommand.Run(q, o, e, World.Gh(7), w.Root);
        Console.WriteLine($"  -- {q[0]} (exit {exit})"); Console.WriteLine(string.Join("\n", (o + e.ToString()).Split('\n').Where(l => l.Trim().Length > 0).Take(16).Select(l => "      | " + l.TrimEnd())).Replace(w.Root, "<w>"));
    }
    var html = File.ReadAllText(w.Out("m1")); if (Environment.GetEnvironmentVariable("KEEP") is { } keep) World.CopyAll(Path.GetDirectoryName(w.Out("m1"))!, keep);
    Say("the page says where its steps are", html.Contains("An earlier process of this run failed it", StringComparison.Ordinal).ToString());
    Say("Failures.md says so", File.ReadAllText(Path.Combine(Path.GetDirectoryName(w.Out("m1"))!, "Failures.md")).Contains("earlier process", StringComparison.OrdinalIgnoreCase).ToString());
});

// C34. The retry's worker died before the test ended: its result is a default (an ingest, xUnit 2)
Case("defaulted-retry", w =>
{
    Baseline(w, 3, "A", "B");
    var dir = w.Dir("run7");
    w.Run(dir, 7, World.Gh(7), [World.F("Feature", w.S("tA", "A", failed: true), w.S("tB", "B"))]);
    w.Run(dir, 7, World.Gh(7), [World.F("Feature", w.S("tA", "A", ms: 1100) with { ResultDefaulted = true })], minutes: 1);
    World.CopyOnly(dir, w.Dir("alone"), "TestRunReport.krkl");
    Merge(w, "merge of the folder", "m1", World.Gh(7), dir);
    Merge(w, "merge of the report alone", "m2", World.Gh(7), w.Dir("alone"));
    Say("gate on the folder", w.Gate(World.Gh(7), dir));
    Say("record", w.Record(World.Gh(7), dir)); Say("ledger", Last(w));
});

// C32. The suite's templates changed and the run read no ledger; an earlier process known by its failures alone, of a test that has always failed
Case("templates-missing", w =>
{
    Action<ReportConfigurationOptions> With(string placeholder) => o => o.HistoryShapeTemplates = [new HistoryShapeTemplate("sess_[a-z0-9]+", placeholder)];
    for (var run = 1; run <= 6; run++) { w.Run(w.Dir("run" + run), run, World.Gh(run), [World.F("Feature", w.S("x", "always failing", true, 1000, "http://h/sess_ab12/x"), w.S("y", "other", false, 1000, "http://h/sess_ab12/y"))], With("{sess}")); w.Record(World.Gh(run), w.Dir("run" + run)); }
    var dir = w.Dir("run7");
    w.Run(dir, 7, World.Gh(7), [World.F("Feature", w.S("x", "always failing", true, 1000, "http://h/sess_ab12/x"))], With("{session}"), seesLedger: false);
    w.Run(dir, 7, World.Gh(7), [World.F("Feature", w.S("y", "other", false, 1100, "http://h/sess_ab12/y"))], With("{session}"), seesLedger: false, minutes: 3);
    World.CopyOnly(dir, w.Dir("alone"), "TestRunReport.krkl");
    Merge(w, "merge of the folder", "m1", World.Gh(7), dir);
    Merge(w, "merge of the report alone", "m2", World.Gh(7), w.Dir("alone"));
    Say("gate on the report alone", w.Gate(World.Gh(7), w.Dir("alone")));
    Say("gate on that merged report", w.Gate(World.Gh(7), Path.GetDirectoryName(w.Out("m2"))!));
    Say("gate on the folder", w.Gate(World.Gh(7), dir));
});

// C35. Two projects in one folder: the merge has both, and record?
Case("suites-record", w =>
{
    var dir = w.Dir("run7");
    w.Run(dir, 7, World.Gh(7), [World.F("Orders", w.S("tA", "A", failed: true), w.S("tB", "B"))], o => o.SuiteName = "Orders.Tests");
    w.Run(dir, 7, World.Gh(7), [World.F("Payments", w.S("tC", "C"))], o => o.SuiteName = "Payments.Tests", minutes: 1);
    var (o, e) = (new StringWriter(), new StringWriter());
    Kronikol.Tool.HistoryCommand.Run(["record", dir, "--history", w.Ledger], o, e, World.Gh(7));
    foreach (var l in (o + e.ToString()).Split('\n').Where(l => l.Trim().Length > 0)) Say("record", l.Trim().Replace(w.Root, "<w>"));
    Console.WriteLine(w.LedgerLines());
    Merge(w, "merge of the folder", "m1", World.Gh(7), dir);
    Say("gate on the folder", w.Gate(World.Gh(7), dir));
});

// C36. A merge that knows a scenario ran and is not here still calls it absent
Case("known-missing-absent", w =>
{
    Scenario[] Many(int ms) => Enumerable.Range(0, 18).Select(i => w.S("m" + i, "many " + i, ms: ms + i)).ToArray();
    for (var run = 1; run <= 3; run++) { w.Run(w.Dir("run" + run, "a"), run, World.Gh(run), [World.F("Feature A", Many(1000))]); w.Run(w.Dir("run" + run, "b"), run, World.Gh(run), [World.F("Feature B", w.S("tA", "A"), w.S("tB", "B"))]); w.Record(World.Gh(run), w.Dir("run" + run)); }
    w.Run(w.Dir("run7", "a"), 7, World.Gh(7), [World.F("Feature A", Many(1000))]);
    var b = w.Dir("run7", "b");
    w.Run(b, 7, World.Gh(7), [World.F("Feature B", w.S("tA", "A", failed: true), w.S("tB", "B"))]);
    w.Run(b, 7, World.Gh(7), [World.F("Feature B", w.S("tA", "A", ms: 1100))], minutes: 1);
    World.CopyOnly(w.Dir("run7", "a"), w.Dir("alone", "a"), "TestRunReport.krkl"); World.CopyOnly(b, w.Dir("alone", "b"), "TestRunReport.krkl");
    var m = w.Merge("m1", World.Gh(7), w.Dir("alone")); Say("the two reports alone", m.History); Warnings(w, m.All);
});

// C37. Two tests of one id (two classes shown under one feature name); step 1 runs both and the second fails; step 2 runs the FIRST alone
Case("alike-second-step", w =>
{
    for (var run = 1; run <= 6; run++) { w.Run(w.Dir("run" + run), run, World.Gh(run), [World.F("Orders", w.S("Web.Orders.Place", "place order"), w.S("Api.Orders.Place", "place order", ms: 1500))]); w.Record(World.Gh(run), w.Dir("run" + run)); }
    var dir = w.Dir("run7");
    w.Run(dir, 7, World.Gh(7), [World.F("Orders", w.S("Web.Orders.Place", "place order"), w.S("Api.Orders.Place", "place order", failed: true, ms: 1500))]);
    w.Run(dir, 7, World.Gh(7), [World.F("Orders", w.S("Web.Orders.Place", "place order", ms: 1100))], minutes: 1);
    Merge(w, "merge of the folder", "m1", World.Gh(7), dir);
    Merge(w, "merge of both reports, given by name", "m2", World.Gh(7), Directory.GetDirectories(Path.Combine(dir, "runs"))[0], dir);
    Say("gate on the folder", w.Gate(World.Gh(7), dir));
    Say("record", w.Record(World.Gh(7), dir)); Say("ledger", Last(w));
});

// C38. The gate over a run whose retry recovered, where the test's name holds a value made anew
Case("name-moves-gate", w =>
{
    Baseline(w, 6, "A", "B");
    var dir = w.Dir("run7");
    w.Run(dir, 7, World.Gh(7), [World.F("Feature", w.S("tA", "A"), w.S("tB", "B"), w.S("t1", "order 3f2a is placed", failed: true))]);
    w.Run(dir, 7, World.Gh(7), [World.F("Feature", w.S("t1", "order 9c41 is placed", ms: 1100))], minutes: 1);
    Merge(w, "merge of the folder", "m1", World.Gh(7), dir);
    Say("gate on the folder", w.Gate(World.Gh(7), dir));
    Say("gate on the merged report", w.Gate(World.Gh(7), Path.GetDirectoryName(w.Out("m1"))!));
});

// C39. Two frameworks in one folder and nothing failing anywhere; then the first one's failure with the last report alone
Case("frameworks-quiet", w =>
{
    void Both(string dir, int run, bool fails)
    {
        void Set(ReportConfigurationOptions o) { o.CompressTestRunReport = false; o.HistoryMinRuns = 3; }
        World.OnHost("net8.0 windows x64");
        w.Run(dir, run, World.Gh(run), [World.F("Feature", w.S("tA", "A", failed: fails), w.S("tB", "B"))], Set);
        var file = Path.Combine(dir, "TestRunReport.json");
        File.WriteAllText(file, File.ReadAllText(file).Replace(System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription, ".NET 8.0.11"));
        World.OnHost("net10.0 windows x64");
        w.Run(dir, run, World.Gh(run), [World.F("Feature", w.S("tA", "A", ms: 1100), w.S("tB", "B", ms: 1100))], Set, minutes: 3);
        World.OnHost(null);
    }
    for (var run = 1; run <= 6; run++) { Both(w.Dir("run" + run), run, false); w.Record(World.Gh(run), w.Dir("run" + run)); }
    Both(w.Dir("run7"), 7, false);
    Merge(w, "merge of the folder, all green", "m1", World.Gh(7), w.Dir("run7"));
    Both(w.Dir("run8"), 8, true);
    World.CopyOnly(w.Dir("run8"), w.Dir("alone"), "TestRunReport.json");
    var m = w.Merge("m2", World.Gh(8), w.Dir("alone"));
    Say("the last report alone", m.History + "   rows " + w.RowsOf("m2"));
    foreach (var l in m.All.Split('\n').Where(l => l.StartsWith("history:") || l.StartsWith("settings"))) Say("  said", l.Trim());
});
