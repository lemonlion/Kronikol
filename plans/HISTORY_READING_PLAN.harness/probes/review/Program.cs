using Kronikol;
using Kronikol.History;
using Kronikol.Reports;
using Probe;

// One case per name given on the command line; World.cs writes runs with the library and reads them with the tool's own commands.
void Case(string name, Action<World> run)
{
    if (args.Length > 0 && !args.Contains(name)) return;
    Console.WriteLine($"\n=== {name}");
    using var world = new World();
    try { run(world); } catch (Exception e) { Console.WriteLine("  THREW " + e); }
}
void Say(string label, string text) => Console.WriteLine($"  {label,-52} {text}");
string MergedData(World w, string name) { var d = Path.GetDirectoryName(w.Out(name))!; var k = Path.Combine(d, "merged.krkl"); return File.Exists(k) ? k : Path.Combine(d, "merged.json"); }
void Diagnostics(World w, string name)
{
    foreach (var d in Kronikol.Reports.Merge.MergeableReportReader.ReadFile(MergedData(w, name)).Diagnostics) Say("  diagnostic", d.Message.Replace(w.Root, "<w>"));
}
void Warnings(World w, string all) { foreach (var l in all.Split('\n').Where(l => l.StartsWith("Warning", StringComparison.Ordinal))) Say("  stderr", l.Trim().Replace(w.Root, "<w>")); }
void Baseline(World w, int runs = 6, Action<ReportConfigurationOptions>? set = null)
{
    for (var run = 1; run <= runs; run++)
    {
        var (a, b) = (w.Dir("run" + run, "a"), w.Dir("run" + run, "b"));
        w.Run(a, run, World.Gh(run), [World.F("Feature A", w.S("a1", "a one"), w.S("a2", "a two"))], set);
        w.Run(b, run, World.Gh(run), [World.F("Feature B", w.S("b1", "b one"), w.S("b2", "b two"))], set);
        w.Record(World.Gh(run), a, b);
    }
}
string Digest(World w, string name) { var f = Path.Combine(Path.GetDirectoryName(w.Out(name))!, "Failures.md"); return File.Exists(f) ? string.Join(" | ", File.ReadAllLines(f).Where(l => l.Length > 0).Take(6)).Replace(w.Root, "<w>") : "(none)"; }

Case("example", w =>
{
    for (var run = 1; run <= 6; run++)
    {
        w.Run(w.Dir("run" + run), run, World.Gh(run), [World.F("Feature", w.S("a", "one"), w.S("b", "two"))]);
        w.Record(World.Gh(run), w.Dir("run" + run));
    }
    var dir = w.Dir("run7");
    w.Run(dir, 7, World.Gh(7), [World.F("Feature", w.S("a", "one", failed: true), w.S("b", "two"))]);
    w.Run(dir, 7, World.Gh(7), [World.F("Feature", w.S("a", "one", ms: 1100))], minutes: 3);
    var merged = w.Merge("m1", World.Gh(7), dir);
    Console.WriteLine("  merge: " + merged.History + "   rows " + w.RowsOf("m1"));
    Console.WriteLine("  gate:  " + w.Gate(World.Gh(7), dir));
    Console.WriteLine("  " + w.Record(World.Gh(7), dir));
    Console.WriteLine(w.LedgerLines().Split('\n').Last());
});

// 1. two report names in one folder; the FIRST is run again after the second wrote
Case("names-retry-late", w =>
{
    Baseline(w);
    var b = w.Dir("run7", "b");
    Action<ReportConfigurationOptions> unit = o => o.HtmlTestRunReportFileName = "Unit", integration = o => o.HtmlTestRunReportFileName = "Integration";
    w.Run(b, 7, World.Gh(7), [World.F("Feature B", w.S("b1", "b one", failed: true), w.S("b3", "b three", failed: true))], unit);
    w.Run(b, 7, World.Gh(7), [World.F("Feature B", w.S("b2", "b two"))], integration, minutes: 2);
    w.Run(b, 7, World.Gh(7), [World.F("Feature B", w.S("b1", "b one", ms: 1100))], unit, minutes: 4);
    Say("kept under runs/", Directory.Exists(Path.Combine(b, "runs")) ? string.Join(" ", Directory.GetDirectories(Path.Combine(b, "runs")).Select(Path.GetFileName)) : "(none)");
    var m = w.Merge("m1", World.Gh(7), b);
    Say("merge", m.History + "   rows " + w.RowsOf("m1")); Warnings(w, m.All); Diagnostics(w, "m1");
    Say("digest", Digest(w, "m1"));
});

// 2. off CI (GitLab, Jenkins, a laptop) with the host's HistoryRunId: KeepRuns is 3, so a run of six processes loses its first ones
Case("pruned-processes", w =>
{
    w.Baseline("run", 1);
    var dir = w.Dir("run7");
    for (var step = 1; step <= 6; step++)
        w.Run(dir, 7, World.Local, [World.F("Feature", w.S("s" + step, "step " + step, failed: step <= 2))], o => o.HistoryRunId = "gitlab:77:1", minutes: step);
    Say("kept under runs/", string.Join(" ", Directory.GetDirectories(Path.Combine(dir, "runs")).Select(Path.GetFileName)));
    var m = w.Merge("m1", World.Local, dir);
    if (!m.All.Contains("Wrote", StringComparison.Ordinal)) Console.WriteLine(m.All);
    Say("rows", w.RowsOf("m1")); Warnings(w, m.All); Diagnostics(w, "m1");
});

Case("keep-off", w =>
{
    w.Baseline("run", 1);
    var dir = w.Dir("run7");
    Func<string, string?> env = n => n == "KRONIKOL_KEEP_RUNS" ? "off" : null;
    w.Run(dir, 7, env, [World.F("Feature", w.S("s1", "step 1", failed: true))], o => o.HistoryRunId = "gitlab:77:1");
    w.Run(dir, 7, env, [World.F("Feature", w.S("s2", "step 2"))], o => o.HistoryRunId = "gitlab:77:1", minutes: 1);
    var m = w.Merge("m1", World.Local, dir);
    Say("rows", w.RowsOf("m1")); Warnings(w, m.All); Diagnostics(w, "m1");
});

// 3. a kept middle process alone, and two kept ones without the top
Case("kept-by-name", w =>
{
    Baseline(w);
    var b = w.Dir("run7", "b");
    w.Run(b, 7, World.Gh(7), [World.F("Feature B", w.S("b1", "b one", failed: true), w.S("b2", "b two"))]);
    w.Run(b, 7, World.Gh(7), [World.F("Feature B", w.S("b1", "b one", failed: true, ms: 1100))], minutes: 2);
    w.Run(b, 7, World.Gh(7), [World.F("Feature B", w.S("b1", "b one", ms: 1200))], minutes: 4);
    var kept = Directory.GetDirectories(Path.Combine(b, "runs")).Order(StringComparer.Ordinal).ToArray();
    Say("kept", string.Join(" ", kept.Select(Path.GetFileName)));
    var m = w.Merge("m1", World.Gh(7), kept[1]);
    Say("the second of three alone", m.History + "   rows " + w.RowsOf("m1")); Warnings(w, m.All);
    var n = w.Merge("m2", World.Gh(7), kept[0], kept[1]);
    Say("the first two, by name", n.History + "   rows " + w.RowsOf("m2")); Warnings(w, n.All);
});

// 4. a retry of the whole suite, the reports alone: is anything missing?
Case("retry-all-alone", w =>
{
    Baseline(w);
    var b = w.Dir("run7", "b");
    w.Run(b, 7, World.Gh(7), [World.F("Feature B", w.S("b1", "b one", failed: true), w.S("b2", "b two"))]);
    w.Run(b, 7, World.Gh(7), [World.F("Feature B", w.S("b1", "b one", ms: 1100), w.S("b2", "b two", ms: 1100))], minutes: 3);
    World.CopyOnly(b, w.Dir("alone"), "TestRunReport.krkl");
    var m = w.Merge("m1", World.Gh(7), w.Dir("alone"));
    Say("merge of the report alone", m.History + "   rows " + w.RowsOf("m1")); Warnings(w, m.All);
});

// 5. what the merged report's own digest says when a failing process is known to be missing
Case("digest-when-missing", w =>
{
    Baseline(w);
    var b = w.Dir("run7", "b");
    w.Run(b, 7, World.Gh(7), [World.F("Feature B", w.S("b1", "b one", failed: true))]);
    w.Run(b, 7, World.Gh(7), [World.F("Feature B", w.S("b2", "b two"))], minutes: 3);
    World.CopyOnly(b, w.Dir("alone"), "TestRunReport.krkl");
    var m = w.Merge("m1", World.Gh(7), w.Dir("alone"));
    Say("rows", w.RowsOf("m1")); Warnings(w, m.All);
    Say("digest", Digest(w, "m1"));
    Say("query failures", string.Join(" | ", w.QueryAll("failures", World.Gh(7), Path.GetDirectoryName(w.Out("m1"))!).Split('\n').Where(l => l.Trim().Length > 0).Take(5)).Replace(w.Root, "<w>"));
});

// 6. look-alike rows of one id over two processes: what the merge's own diagnostics then say
Case("look-alike-diagnostics", w =>
{
    w.Baseline("run", 1);
    var last = w.Dir("run7");
    w.Run(last, 7, World.Gh(7), [World.F("Feature", w.S("l1", "alike"), w.S("l2", "alike", failed: true, ms: 1200))]);
    w.Run(last, 7, World.Gh(7), [World.F("Feature", w.S("l2", "alike", ms: 1100))], minutes: 3);
    var m = w.Merge("m1", World.Gh(7), last);
    Say("rows", w.RowsOf("m1")); Diagnostics(w, "m1");
});

// 7. a job that uploads after each step: the first artifact holds process 1 on top, the second holds it under runs/
Case("upload-after-each-step", w =>
{
    foreach (var (first, second) in new[] { ("a-first", "b-second"), ("z-first", "b-second") })
    {
        using var v = new World();
        Baseline(v);
        var job = v.Dir("job");
        v.Run(job, 7, World.Gh(7), [World.F("Feature B", v.S("b1", "b one", failed: true), v.S("b2", "b two"))]);
        World.CopyAll(job, v.Dir("run7", first));
        v.Run(job, 7, World.Gh(7), [World.F("Feature B", v.S("b1", "b one", ms: 1100))], minutes: 3);
        World.CopyAll(job, v.Dir("run7", second));
        v.Run(v.Dir("run7", "c-other"), 7, World.Gh(7), [World.F("Feature A", v.S("a1", "a one"), v.S("a2", "a two"))]);
        var m = v.Merge("m1", World.Gh(7), v.Dir("run7"));
        Say($"merge ({first}, {second})", m.History + "   rows " + v.RowsOf("m1"));
        Say("record", v.Record(World.Gh(7), v.Dir("run7")));
        Console.WriteLine(v.LedgerLines().Split('\n').Last());
    }
});

// 8. two jobs of one workflow run on one self-hosted runner that keeps its workspace: a matrix by database, same OS and runtime
Case("reused-workspace", w =>
{
    foreach (var names in new[] { ("job-postgres", "job-sqlserver"), ("job-z-postgres", "job-sqlserver") })
    {
        using var v = new World();
        for (var run = 1; run <= 6; run++)
        {
            var ws = v.Dir("ws" + run);
            v.Run(ws, run, World.Gh(run), [World.F("Feature", v.S("m1", "one"), v.S("m2", "two"))]);
            World.CopyAll(ws, v.Dir("run" + run, names.Item1));
            v.Run(ws, run, World.Gh(run), [World.F("Feature", v.S("m1", "one", ms: 1100), v.S("m2", "two", ms: 1100))], minutes: 3);
            World.CopyAll(ws, v.Dir("run" + run, names.Item2));
            v.Record(World.Gh(run), v.Dir("run" + run));
        }
        var last = v.Dir("ws7");
        v.Run(last, 7, World.Gh(7), [World.F("Feature", v.S("m1", "one", failed: true), v.S("m2", "two"))]);
        World.CopyAll(last, v.Dir("run7", names.Item1));
        v.Run(last, 7, World.Gh(7), [World.F("Feature", v.S("m1", "one", ms: 1100), v.S("m2", "two", ms: 1100))], minutes: 3);
        World.CopyAll(last, v.Dir("run7", names.Item2));
        var m = v.Merge("m1", World.Gh(7), v.Dir("run7"));
        Say("merge " + names, m.History + "   rows " + v.RowsOf("m1"));
        Say("the second job's report alone, merged", v.Merge("m2", World.Gh(7), v.Dir("run7", names.Item2)).History + "   rows " + v.RowsOf("m2"));
        Say("record", v.Record(World.Gh(7), v.Dir("run7")));
        Console.WriteLine(v.LedgerLines().Split('\n').Last());
    }
});

// 9. two steps filtered to different tests that share an id (two classes shown under one feature name, one test name)
Case("two-tests-one-id", w =>
{
    for (var run = 1; run <= 6; run++)
    {
        w.Run(w.Dir("run" + run), run, World.Gh(run), [World.F("Orders", w.S("Web.Orders.Place", "place order"), w.S("Api.Orders.Place", "place order", ms: 1100))]);
        w.Record(World.Gh(run), w.Dir("run" + run));
    }
    var dir = w.Dir("run7");
    w.Run(dir, 7, World.Gh(7), [World.F("Orders", w.S("Web.Orders.Place", "place order", failed: true))]);
    w.Run(dir, 7, World.Gh(7), [World.F("Orders", w.S("Api.Orders.Place", "place order", ms: 1100))], minutes: 3);
    var m = w.Merge("m1", World.Gh(7), dir);
    Say("merge", m.History + "   rows " + w.RowsOf("m1")); Diagnostics(w, "m1");
    Say("record", w.Record(World.Gh(7), dir));
    Console.WriteLine(w.LedgerLines().Split('\n').Last());
});

// 10. the second process rotated the first away and died before its own report was on disk
Case("crash-after-rotation", w =>
{
    Baseline(w);
    var (a, b) = (w.Dir("run7", "a"), w.Dir("run7", "b"));
    w.Run(a, 7, World.Gh(7), [World.F("Feature A", w.S("a1", "a one"), w.S("a2", "a two"))]);
    w.Run(b, 7, World.Gh(7), [World.F("Feature B", w.S("b1", "b one", failed: true), w.S("b2", "b two"))]);
    w.Run(b, 7, World.Gh(7), [World.F("Feature B", w.S("b1", "b one", ms: 1100))], minutes: 3);
    foreach (var f in Directory.GetFiles(b)) File.Delete(f);
    var m = w.Merge("m1", World.Gh(7), w.Dir("run7"));
    Say("merge", m.History + "   rows " + w.RowsOf("m1")); Warnings(w, m.All); Diagnostics(w, "m1");
    Say("record", w.Record(World.Gh(7), w.Dir("run7")));
    Console.WriteLine(w.LedgerLines().Split('\n').Last());
});

// 11. internal-flow segments: each flow is stored once and later segments name the holder (sameAs); what a dropped holder takes with it
Case("shared-flows", w =>
{
    void Set(ReportConfigurationOptions o) { o.InternalFlowTracking = true; o.InternalFlowSpanGranularity = InternalFlowSpanGranularity.Full; o.CompressTestRunReport = false; }
    static string Map(string file)
    {
        var report = Kronikol.Reports.Merge.MergeableReportReader.ReadFile(file);
        var of = report.Interactions.Where(i => i.Type == Kronikol.Tracking.RequestResponseType.Request).ToDictionary(i => "iflow-" + i.RequestResponseId, i => i.TestName + (i.TestId.Contains('#') ? "#" : ""));
        string Name(string key) => of.TryGetValue(key, out var n) ? n : key.StartsWith('~') ? "(table)" : "(a call the file does not hold)";
        return string.Join("; ", report.InternalFlowSegments.Select(e => Name(e.Key) + (e.Value.TryGetProperty("sameAs", out var same) ? " -> " + Name(same.GetString()!) + (report.InternalFlowSegments.ContainsKey(same.GetString()!) ? "" : " MISSING") : e.Value.TryGetProperty("table", out _) ? " holds the flow" : "")));
    }
    w.Baseline("run", 1);
    var dir = w.Dir("run7");
    w.Run(dir, 7, World.Gh(7), [World.F("Feature", w.Flow("f1", "first", failed: true), w.Flow("f2", "second"), w.Flow("f3", "third"))], Set);
    Say("the first process's map", Map(Path.Combine(dir, "TestRunReport.json")));
    w.Run(dir, 7, World.Gh(7), [World.F("Feature", w.Flow("f1", "first", ms: 1100))], Set, minutes: 3);
    var m = w.Merge("m1", World.Gh(7), dir);
    Say("merged rows", w.RowsOf("m1"));
    Say("the merged map", Map(MergedData(w, "m1")));

    // The same through a copy: yesterday's merged file left in the folder, one of its scenarios gone the same way today.
    var x = w.Dir("run8", "x");
    w.Run(x, 8, World.Gh(8), [World.F("Feature", w.Flow("g1", "one"), w.Flow("g2", "two"), w.Flow("g3", "three"))], Set);
    var json = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(x, "TestRunReport.json")))!;
    var y = w.Dir("run8", "y"); Directory.CreateDirectory(y);
    // a second report holding the same first scenario and nothing else, read first
    w.Merge(Path.Combine("run8", "m"), World.Gh(8), x);
});

// ---- R2 ----

// A matrix whose reports and fragments travel as the wiki has them: the report under an artifact name of its own (its index),
// the fragments through the history action, kronikol-history-<job>-<attempt>-<hex>.
foreach (var quiet in new[] { false, true })
Case(quiet ? "two-layouts-nothing-new" : "two-layouts", w =>
{
    for (var run = 1; run <= 8; run++)
    {
        // windows is index 0, linux index 1; the action's hex is random
        var hex = run % 2 == 0 ? ("0a1b2c3d", "9f8e7d6c") : ("9f8e7d6c", "0a1b2c3d");
        var (win, lin) = (w.Dir("job", run + "-0"), w.Dir("job", run + "-1"));
        World.OnHost("net10.0 windows x64");
        w.Run(win, run, World.Gh(run), [World.F("Feature", w.S("m1", "always red on windows", failed: true, ms: 1200), w.S("m2", "breaks on linux", ms: 1300), w.S("m3", "green", ms: 1100))]);
        World.OnHost("net10.0 linux x64");
        w.Run(lin, run, World.Gh(run), [World.F("Feature", w.S("m1", "always red on windows"), w.S("m2", "breaks on linux", failed: run == 8 && !quiet), w.S("m3", "green"))]);
        World.OnHost(null);
        foreach (var (from, index, h) in new[] { (win, "0", hex.Item1), (lin, "1", hex.Item2) })
        {
            World.CopyOnly(from, w.Dir("reports" + run, "report-" + index), "TestRunReport.krkl");
            World.CopyOnly(from, w.Dir("fragments" + run, "kronikol-history-test-1-" + h, "Reports"), "History.run.json");
        }
        if (run < 8) { w.Record(World.Gh(run), w.Dir("fragments" + run)); continue; }
        Say("merge of the reports, before the record", w.Merge("m1", World.Gh(run), w.Dir("reports" + run)).History);
        Say("the gate on it", w.Gate(World.Gh(run), Path.GetDirectoryName(w.Out("m1"))!));
        Say("record of the fragments", w.Record(World.Gh(run), w.Dir("fragments" + run)));
        Say("the run as the ledger reads it", string.Join(" | ", w.QueryAll("history", World.Gh(run), w.Dir("fragments" + run), "--history", w.Ledger, "--run", "gh:1008:1").Split('\n').Where(l => l.Contains("history", StringComparison.Ordinal) || l.Contains("breaks", StringComparison.OrdinalIgnoreCase) || l.Contains("always red", StringComparison.OrdinalIgnoreCase)).Take(6).Select(l => l.Trim())));
    }
    Console.WriteLine(w.LedgerLines());
});

// A merge of a merge, where the shards are legs of a matrix and not a partition
Case("re-merge-legs", w =>
{
    for (var run = 1; run <= 7; run++)
    {
        foreach (var (leg, bad) in new[] { ("a", false), ("b", true), ("c", false) })
        {
            World.OnHost("net10.0 " + leg);
            w.Run(w.Dir("run" + run, leg), run, World.Gh(run), [World.F("Feature", w.S("m1", "always red on b", failed: bad, ms: 1000 + leg[0]), w.S("m2", "green", ms: 1100 + leg[0]))]);
        }
        World.OnHost(null);
        if (run < 7) w.Record(World.Gh(run), w.Dir("run" + run));
    }
    Say("merge of the three", w.Merge("all", World.Gh(7), w.Dir("run7")).History);
    w.Merge("two", World.Gh(7), w.Dir("run7", "a"), w.Dir("run7", "c"));
    Say("merge of (a and c) and b", w.Merge("again", World.Gh(7), Path.GetDirectoryName(w.Out("two"))!, w.Dir("run7", "b")).History);
    w.Merge("zz", World.Gh(7), w.Dir("run7", "b"), w.Dir("run7", "c"));
    Say("merge of a and (b and c)", w.Merge("again2", World.Gh(7), w.Dir("run7", "a"), Path.GetDirectoryName(w.Out("zz"))!).History);
    w.Merge(Path.Combine("run7", "0ut"), World.Gh(7), w.Dir("run7", "b"), w.Dir("run7", "c"));
    Say("the folder with a merge of two left in it", w.Merge("fed", World.Gh(7), w.Dir("run7")).History + "   rows " + w.RowsOf("fed"));
});

// Two report names in one folder: what the gate and record read beneath the report on top
Case("names-gate", w =>
{
    Action<ReportConfigurationOptions> unit = o => o.HtmlTestRunReportFileName = "Unit", integration = o => o.HtmlTestRunReportFileName = "Integration";
    for (var run = 1; run <= 6; run++)
    {
        var (u, i) = (w.Dir("run" + run, "u"), w.Dir("run" + run, "i"));
        w.Run(u, run, World.Gh(run), [World.F("Feature U", w.S("u1", "u one"), w.S("u2", "u two"))], unit);
        w.Run(i, run, World.Gh(run), [World.F("Feature I", w.S("i1", "i one"))], integration);
        w.Record(World.Gh(run), u, i);
    }
    var b = w.Dir("run7");
    w.Run(b, 7, World.Gh(7), [World.F("Feature U", w.S("u1", "u one", failed: true), w.S("u2", "u two"))], unit);
    w.Run(b, 7, World.Gh(7), [World.F("Feature U", w.S("u1", "u one", ms: 1100))], unit, minutes: 2);
    w.Run(b, 7, World.Gh(7), [World.F("Feature I", w.S("i1", "i one"))], integration, minutes: 4);
    var m = w.Merge("m1", World.Gh(7), b);
    Say("merge", m.History + "   rows " + w.RowsOf("m1")); Warnings(w, m.All);
    Say("gate on Integration.krkl", w.Gate(World.Gh(7), Path.Combine(b, "Integration.krkl")));
    Say("gate on Unit.krkl", w.Gate(World.Gh(7), Path.Combine(b, "Unit.krkl")));
    Say("record", w.Record(World.Gh(7), b));
    Console.WriteLine(w.LedgerLines().Split('\n').Last());
});

// T30, generated: for one set of folders the line a merge reads is the line record writes (order of rows aside).
Case("generated", w0 =>
{
    var seeds = Environment.GetEnvironmentVariable("SEEDS") is { } s ? s.Split('-').Select(int.Parse).ToArray() : [1, 40];
    var bad = 0;
    for (var seed = seeds[0]; seed <= seeds[1]; seed++)
    {
        var random = new Random(seed);
        using var w = new World();
        w.Baseline("run", 1);
        var root = w.Dir("run7");
        var folders = random.Next(1, 4);
        var story = new List<string>();
        for (var f = 0; f < folders; f++)
        {
            var dir = Path.Combine(root, "abc"[f].ToString());
            World.OnHost(random.Next(2) == 0 ? "net10.0 linux x64" : "net10.0 host" + f);
            // a pool with a scenario more than one leg may hold, and rows that look alike
            var names = new List<string>();
            foreach (var n in new[] { "one", "two", "three", "alike", "alike", "own" + f }) if (random.Next(4) != 0) names.Add(n);
            if (names.Count == 0) names.Add("one");
            var state = names.Select((n, i) => (Name: n, Id: $"f{f}-{i}", Failed: random.Next(3) == 0)).ToList();
            var processes = random.Next(1, 4);
            var run = state;
            for (var p = 0; p < processes; p++)
            {
                story.Add($"{"abc"[f]}{p}: " + string.Join(" ", run.Select(x => x.Name + (x.Failed ? "!" : ""))));
                w.Run(dir, 7, World.Gh(7), [World.F("Feature", run.Select(x => w.S(x.Id, x.Name, x.Failed, random.Next(900, 5000))).ToArray())], o => { o.SuiteName = "Alpha"; o.CompressTestRunReport = false; }, minutes: p * 2 + f * 10);
                // EARLY=1: the job uploads after each step, so an artifact of an earlier process stands beside the later one's
                if (Environment.GetEnvironmentVariable("EARLY") is not null && p == 0 && processes > 1 && random.Next(2) == 0) { World.CopyAll(dir, Path.Combine(root, (random.Next(2) == 0 ? "0-early-" : "x-early-") + f)); story.Add("early copy of " + "abc"[f]); }
                // the next process: the failed ones, the whole suite again, or another part of it
                var kind = random.Next(3);
                run = (kind switch { 0 => run.Where(x => x.Failed), 1 => run, _ => state.Where(_ => random.Next(2) == 0) }).Select(x => (x.Name, x.Id, Failed: random.Next(3) == 0)).ToList();
                if (run.Count == 0) break;
            }
            World.OnHost(null);
            if (random.Next(4) == 0) { World.CopyAll(dir, Path.Combine(root, "x-copy-" + f)); story.Add("copy of " + "abc"[f]); }
        }
        w.Merge("m1", World.Gh(7), root);
        var json = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(MergedData(w, "m1")))!;
        string Merged()
        {
            if (json["historyRun"] is not { } line) return "(no line)";
            var ids = json["features"]!.AsArray().SelectMany(f => f!["scenarios"]!.AsArray()).Select(s => (string)s!["stableId"]!).ToArray();
            var names = json["features"]!.AsArray().SelectMany(f => f!["scenarios"]!.AsArray()).Select(s => (string)s!["name"]!).ToArray();
            var seen = new Dictionary<string, int>();
            var slots = line["slots"] is { } said ? said.AsArray().Select(n => (int)n!).ToArray() : ids.Select(i => { var k = seen.GetValueOrDefault(i); seen[i] = k + 1; return k; }).ToArray();
            var run = line["run"]!; var results = (string)run["results"]!; var attempts = (string?)run["attempts"] ?? new string('-', ids.Length);
            return string.Join(" ", ids.Select((id, i) => $"{names[i]}/{slots[i]}={results[i]}{attempts[i]}").Order(StringComparer.Ordinal));
        }
        var merged = Merged();
        w.Record(World.Gh(7), root);
        var read = HistoryLedgerReader.Read(w.Ledger, 0).Ledger!;
        var own = read.Runs("Alpha").Last();
        var roster = read.Roster(own.RosterHash)!;
        var recorded = string.Join(" ", roster.Entries().Select((e, i) => $"{e.Name}/{roster.Slots[i]}={own.Results[i]}{(own.Attempts.Length > i ? own.Attempts[i] : '-')}").Order(StringComparer.Ordinal));
        var rows = w.RowsOf("m1");
        if (merged == recorded) continue;
        bad++;
        if (bad <= 6) { Say("seed " + seed, string.Join("; ", story)); Say("  merged line", merged); Say("  recorded   ", recorded); Say("  rows", rows); }
    }
    Say("differ", $"{bad} of {seeds[1] - seeds[0] + 1}");
});

// The two names of section 5.1, each run once: the line the merge reads against the line record writes
Case("names-record", w =>
{
    Baseline(w);
    var (a, b) = (w.Dir("run7", "a"), w.Dir("run7", "b"));
    w.Run(a, 7, World.Gh(7), [World.F("Feature A", w.S("a1", "a one"), w.S("a2", "a two"))]);
    w.Run(b, 7, World.Gh(7), [World.F("Feature B", w.S("b1", "b one", failed: true))], o => o.HtmlTestRunReportFileName = "Unit");
    w.Run(b, 7, World.Gh(7), [World.F("Feature B", w.S("b2", "b two"))], o => o.HtmlTestRunReportFileName = "Integration", minutes: 3);
    Say("merge", w.Merge("m1", World.Gh(7), w.Dir("run7")).History + "   rows " + w.RowsOf("m1"));
    Say("record", w.Record(World.Gh(7), w.Dir("run7")));
    Console.WriteLine(w.LedgerLines().Split('\n').Last());
});

// The artifact the plan's own recipe uploads (5.2): the data file, Run.json, runs/*/Run.json and runs/*/TestRunReport.krkl
Case("gate-on-recipe", w =>
{
    Baseline(w);
    var b = w.Dir("run7", "b");
    w.Run(b, 7, World.Gh(7), [World.F("Feature B", w.S("b1", "b one", failed: true))]);
    w.Run(b, 7, World.Gh(7), [World.F("Feature B", w.S("b2", "b two"))], minutes: 3);
    var to = w.Dir("artifacts", "report-shard-2");
    World.CopyOnly(b, to, "TestRunReport.krkl", "Run.json");
    foreach (var kept in Directory.GetDirectories(Path.Combine(b, "runs"))) World.CopyOnly(kept, Path.Combine(to, "runs", Path.GetFileName(kept)), "TestRunReport.krkl", "Run.json");
    Say("merge of the artifact", w.Merge("m1", World.Gh(7), to).History + "   rows " + w.RowsOf("m1"));
    Say("gate on the artifact", w.Gate(World.Gh(7), to));
    Say("query history on the artifact", w.Query("history", World.Gh(7), to, "--history", w.Ledger));
    Say("gate on the job's own folder", w.Gate(World.Gh(7), b));
    // the run writes no fragment at all
    var c = w.Dir("run7", "c");
    w.Run(c, 7, World.Gh(7), [World.F("Feature B", w.S("b1", "b one", failed: true))], o => o.GenerateHistoryFragment = false);
    w.Run(c, 7, World.Gh(7), [World.F("Feature B", w.S("b2", "b two"))], o => o.GenerateHistoryFragment = false, minutes: 3);
    Say("gate, GenerateHistoryFragment = false", w.Gate(World.Gh(7), c));
});

Case("gate-two-frameworks", w =>
{
    void Both(string dir, int run, bool fails)
    {
        World.OnHost("net8.0 windows x64");
        w.Run(dir, run, World.Gh(run), [World.F("Feature", w.S("f1", "culture sensitive", failed: fails), w.S("f2", "plain"))]);
        World.OnHost("net10.0 windows x64");
        w.Run(dir, run, World.Gh(run), [World.F("Feature", w.S("f1", "culture sensitive", ms: 1100), w.S("f2", "plain", ms: 1100))], minutes: 3);
        World.OnHost(null);
    }
    for (var run = 1; run <= 6; run++) { Both(w.Dir("run" + run), run, false); w.Record(World.Gh(run), w.Dir("run" + run)); }
    Both(w.Dir("run7"), 7, true);
    Say("gate on the folder", w.Gate(World.Gh(7), w.Dir("run7")));
    Console.WriteLine(string.Join("\n", w.GateAll(World.Gh(7), w.Dir("run7")).Split('\n').Take(6).Select(l => "      " + l.Trim())));
});

// What #230's import lays under the report on top (its 5.5), when TryBuild has laid it there already (6.4)
Case("import-lays-twice", w =>
{
    Baseline(w, 1);
    var b = w.Dir("run7", "b");
    w.Run(b, 7, World.Gh(7), [World.F("Feature B", w.S("b1", "b one", failed: true), w.S("b2", "b two"))]);
    w.Run(b, 7, World.Gh(7), [World.F("Feature B", w.S("b1", "b one", ms: 1100))], minutes: 3);
    HistoryFragment Built(string dir)
    {
        using var index = Kronikol.Query.ReportScanner.Scan(Path.Combine(dir, "TestRunReport.krkl"));
        Kronikol.Query.ReportHistory.TryBuild(index, null, TextWriter.Null, out var roster, out var run, out _, out var shapes);
        return new HistoryFragment(1, roster, run, shapes);
    }
    var (kept, top) = (Built(Directory.GetDirectories(Path.Combine(b, "runs")).Single()), Built(b));
    var laid = HistoryFold.Attempts([kept, top]);
    Say("TryBuild of the report on top", $"{top.Run.Results} attempts {top.Run.Attempts}");
    Say("the kept process laid under it, as import will", $"{string.Join(",", laid.Roster.Names)} {laid.Run.Results} attempts {laid.Run.Attempts}");
});

// One job, two processes on one host whose data files name the runtime or the system a little differently (a patch, a container)
Case("environment-against-host", w =>
{
    Baseline(w);
    var b = w.Dir("run7", "b");
    void Set(ReportConfigurationOptions o) => o.CompressTestRunReport = false;
    w.Run(b, 7, World.Gh(7), [World.F("Feature B", w.S("b1", "b one", failed: true), w.S("b2", "b two"))], Set);
    var file = Path.Combine(b, "TestRunReport.json");
    File.WriteAllText(file, File.ReadAllText(file).Replace(System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription, ".NET 10.0.99"));
    w.Run(b, 7, World.Gh(7), [World.F("Feature B", w.S("b1", "b one", ms: 1100))], Set, minutes: 3);
    Say("merge", w.Merge("m1", World.Gh(7), b).History + "   rows " + w.RowsOf("m1"));
    Say("gate on the folder", w.Gate(World.Gh(7), b));
    Say("record", w.Record(World.Gh(7), b));
    Console.WriteLine(w.LedgerLines().Split('\n').Last());
});

// The suite's templates change, the run read no ledger, and a second process ran the suite again: whose raw calls bridge the window?
Case("templates-and-processes", w =>
{
    Action<ReportConfigurationOptions> With(string placeholder) => o => o.HistoryShapeTemplates = [new HistoryShapeTemplate("sess_[a-z0-9]+", placeholder)];
    Feature[] Suite(bool changed, bool failed, int ms) => [World.F("Feature", w.S("x", "fails once", failed: failed, ms: ms, "http://h/sess_ab12/x"), w.S("y", "changes", false, ms, changed ? ["http://h/sess_ab12/y", "http://h/extra"] : ["http://h/sess_ab12/y"]))];
    for (var run = 1; run <= 6; run++) { w.Run(w.Dir("run" + run), run, World.Gh(run), Suite(false, false, 1000), With("{sess}")); w.Record(World.Gh(run), w.Dir("run" + run)); }
    foreach (var processes in new[] { 1, 2 })
    {
        var dir = w.Dir("run7-" + processes);
        if (processes == 2) w.Run(dir, 7, World.Gh(7), Suite(true, true, 1000), With("{session}"), seesLedger: false);
        w.Run(dir, 7, World.Gh(7), Suite(true, false, 1100), With("{session}"), seesLedger: false, minutes: 3);
        Say($"gate, {processes} process(es)", w.Gate(World.Gh(7), dir));
        var m = w.Merge("m" + processes, World.Gh(7), dir);
        Say($"merge, {processes} process(es)", m.History);
        Say($"gate on the merged report", w.Gate(World.Gh(7), Path.GetDirectoryName(w.Out("m" + processes))!));
    }
    Say("record", w.Record(World.Gh(7), w.Dir("run7-2")));
    Say("query history after the record", w.Query("history", World.Gh(7), w.Dir("run7-2"), "--history", w.Ledger));
});

// Step 1 runs the integration tests with what they need; step 2 runs the whole suite without it, where they skip themselves
Case("failed-then-skipped", w =>
{
    for (var run = 1; run <= 6; run++)
    {
        var dir = w.Dir("run" + run);
        w.Run(dir, run, World.Gh(run), [World.F("Feature", w.S("i1", "integration"))]);
        w.Run(dir, run, World.Gh(run), [World.F("Feature", w.S("i1", "integration") with { Result = ExecutionResult.Skipped }, w.S("u1", "unit"))], minutes: 3);
        w.Record(World.Gh(run), dir);
    }
    var last = w.Dir("run7");
    w.Run(last, 7, World.Gh(7), [World.F("Feature", w.S("i1", "integration", failed: true))]);
    w.Run(last, 7, World.Gh(7), [World.F("Feature", w.S("i1", "integration") with { Result = ExecutionResult.Skipped }, w.S("u1", "unit"))], minutes: 3);
    var m = w.Merge("m1", World.Gh(7), last);
    Say("merge", m.History + "   rows " + w.RowsOf("m1")); Warnings(w, m.All); Diagnostics(w, "m1");
    Say("digest", Digest(w, "m1"));
    Say("gate on the folder", w.Gate(World.Gh(7), last));
    Say("record", w.Record(World.Gh(7), last));
    Console.WriteLine(w.LedgerLines());
});

// A retried pass, and a gate with --fail-on flaky over the MERGED report: which release starts to fail it?
Case("gate-on-merged-retry", w =>
{
    Baseline(w);
    var (a, b) = (w.Dir("run7", "a"), w.Dir("run7", "b"));
    w.Run(a, 7, World.Gh(7), [World.F("Feature A", w.S("a1", "a one"), w.S("a2", "a two"))]);
    w.Run(b, 7, World.Gh(7), [World.F("Feature B", w.S("b1", "b one", failed: true), w.S("b2", "b two"))]);
    w.Run(b, 7, World.Gh(7), [World.F("Feature B", w.S("b1", "b one", ms: 1100), w.S("b2", "b two", ms: 1100))], minutes: 3);
    w.Merge("m1", World.Gh(7), w.Dir("run7"));
    Say("gate on the merged report", w.Gate(World.Gh(7), Path.GetDirectoryName(w.Out("m1"))!));
});

// NUnit's counter: the retry's only test takes the id another test had in the first process
Case("counter-ids", w =>
{
    Baseline(w, 1);
    var b = w.Dir("run7", "b");
    void Set(ReportConfigurationOptions o) { o.CompressTestRunReport = false; o.GenerateComponentDiagram = true; }
    w.Run(b, 7, World.Gh(7), [World.F("Feature B", w.S("0-1001", "b one", uris: ["http://h/one"]), w.S("0-1002", "b two", failed: true, uris: ["http://h/two", "http://h/gone"]))], Set);
    w.Run(b, 7, World.Gh(7), [World.F("Feature B", w.S("0-1001", "b two", ms: 1100, uris: ["http://h/two"]))], Set, minutes: 3);
    w.Merge("m1", World.Gh(7), b);
    var report = Kronikol.Reports.Merge.MergeableReportReader.ReadFile(MergedData(w, "m1"));
    foreach (var s in report.Features.SelectMany(f => f.Scenarios))
        Say(s.DisplayName + " " + s.Id + " " + s.Result, string.Join(" ", report.Interactions.Where(i => i.TestId == s.Id && i.Type == Kronikol.Tracking.RequestResponseType.Request).Select(i => i.Uri.ToString())));
    Say("relationships", string.Join("; ", report.ComponentRelationships.Select(r => $"{r.Caller}>{r.Service} {r.CallCount} calls across {r.TestCount} tests [{string.Join(",", r.Methods)}]")));
});
