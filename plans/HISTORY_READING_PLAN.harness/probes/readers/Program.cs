using Kronikol;
using Kronikol.History;
using Kronikol.Reports;
using Probe;

if (args.Length > 1 && args[0] == "size") { foreach (var folder in args[1..]) Size.Of(folder); return; }
if (args.Length > 0 && args[0] == "issue") { await Driver.Run(args.Length > 1 ? args[1..] : Driver.Cases); return; }
if (args.Length == 3 && args[0] == "property") { Property.Run(int.Parse(args[1]), int.Parse(args[2])); return; }
if (args.Length == 2 && args[0] is "write" or "read") { Versions.Run(args[0], args[1]); return; }
var wanted = args.Length == 0 ? null : args.ToHashSet(StringComparer.Ordinal);
Console.WriteLine("Kronikol " + typeof(HistoryFold).Assembly.GetName().Version);
void Case(string name, string what, Action<World> run)
{
    if (wanted is not null && !wanted.Contains(name)) return;
    Console.WriteLine($"\n=== {name}: {what}");
    using var world = new World();
    try { run(world); }
    catch (Exception e) { Console.WriteLine("  THREW " + (e.InnerException ?? e).GetType().Name + ": " + (e.InnerException ?? e).Message); }
}
void Say(string label, string text) => Console.WriteLine($"  {label,-46} {text}");

// Six recorded runs of two shards, every scenario passing.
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

Case("rerun", "GitHub's re-run failed jobs: shard b fails in attempt 1 and passes in attempt 2", w =>
{
    Baseline(w);
    var (a, b1, b2) = (w.Dir("run7", "a"), w.Dir("run7", "b-attempt1"), w.Dir("run7", "b-attempt2"));
    w.Run(a, 7, World.Gh(7), [World.F("Feature A", w.S("a1", "a one"), w.S("a2", "a two"))]);
    w.Run(b1, 7, World.Gh(7), [World.F("Feature B", w.S("b1", "b one", failed: true, ms: 900), w.S("b2", "b two", ms: 1000))]);
    w.Run(b2, 7, World.Gh(7, attempt: 2), [World.F("Feature B", w.S("b1", "b one", ms: 1010), w.S("b2", "b two", ms: 1020))], minutes: 30);
    Say("merge a + b(2), not recorded", w.Merge("m1", World.Gh(7, attempt: 2), a, b2).History);
    Say("merge b(2) + a, not recorded", w.Merge("m2", World.Gh(7, attempt: 2), b2, a).History);
    Say("merge a + b(1) + b(2), not recorded", w.Merge("m3", World.Gh(7, attempt: 2), a, b1, b2).History);
    Say("merge b(2) + b(1) + a, not recorded", w.Merge("m4", World.Gh(7, attempt: 2), b2, b1, a).History);
    Say("record of attempt 1 (a, b(1))", w.Record(World.Gh(7), a, b1));
    Say("record of attempt 2 (all three)", w.Record(World.Gh(7, attempt: 2), a, b1, b2));
    Console.WriteLine(w.LedgerLines());
});

Case("copy", "one fragment in two folders: the same artifact downloaded twice", w =>
{
    Baseline(w);
    var (a, b) = (w.Dir("run7", "a"), w.Dir("run7", "b"));
    w.Run(a, 7, World.Gh(7), [World.F("Feature A", w.S("a1", "a one"), w.S("a2", "a two"))]);
    w.Run(b, 7, World.Gh(7), [World.F("Feature B", w.S("b1", "b one"), w.S("b2", "b two"))]);
    World.CopyAll(b, w.Dir("run7", "b-again"));
    Say("merge of the folder", w.Merge("m1", World.Gh(7), w.Dir("run7")).History);
    Say("record of the folder", w.Record(World.Gh(7), w.Dir("run7")));
    Console.WriteLine(w.LedgerLines());
    var c = w.Dir("run8", "a"); var d = w.Dir("run8", "b");
    w.Run(c, 8, World.Gh(8), [World.F("Feature A", w.S("a1", "a one"), w.S("a2", "a two"))]);
    w.Run(d, 8, World.Gh(8), [World.F("Feature B", w.S("b1", "b one"), w.S("b2", "b two"))]);
    Say("the next run, merged", w.Merge("m2", World.Gh(8), c, d).History);
});

Case("pull-request", "a pull request against main: the run, and each reader outside it", w =>
{
    for (var run = 1; run <= 6; run++)
    {
        var dir = w.Dir("run" + run);
        w.Run(dir, run, World.Gh(run), [World.F("Feature", w.S("p1", "one"), w.S("p2", "two"))]);
        w.Record(World.Gh(run), dir);
    }
    var pr = w.Dir("run7");
    var env = World.Gh(7, branch: "7/merge", baseRef: "main");
    Say("the run's own console", w.Run(pr, 7, env, [World.F("Feature", w.S("p1", "one", failed: true), w.S("p2", "two"))]));
    Func<string, string?> With(Func<string, string?> e) => n => n == "KRONIKOL_HISTORY" ? w.Ledger : e(n);
    foreach (var (where, e) in new (string, Func<string, string?>)[] { ("on the pull request", env), ("on a developer's machine", World.Local) })
    {
        Say($"query history, {where}", w.Query("history", e, pr, "--history", w.Ledger));
        Say($"query failures, {where}", (World.Line(w.QueryAll("failures", With(e), pr), "history") ?? "(no history line)"));
        Say($"gate, {where}", w.Gate(e, pr));
        Say($"merge, {where}", w.Merge("m-" + where.Length, e, pr).History);
    }
});

Case("local-shards", "two shards off CI, each with an id of its own", w =>
{
    for (var run = 1; run <= 6; run++)
    {
        var (a, b) = (w.Dir("run" + run, "a"), w.Dir("run" + run, "b"));
        w.Run(a, run, World.Local, [World.F("Feature A", w.S("a1", "a one"), w.S("a2", "a two"))], o => o.HistoryRunId = "local-a-" + run);
        w.Run(b, run, World.Local, [World.F("Feature B", w.S("b1", "b one"), w.S("b2", "b two"))], o => o.HistoryRunId = "local-b-" + run);
        w.Record(World.Local, a, b);
    }
    Console.WriteLine(w.LedgerLines());
    var (c, d) = (w.Dir("run7", "a"), w.Dir("run7", "b"));
    w.Run(c, 7, World.Local, [World.F("Feature A", w.S("a1", "a one"), w.S("a2", "a two"))], o => o.HistoryRunId = "local-a-7");
    w.Run(d, 7, World.Local, [World.F("Feature B", w.S("b1", "b one", failed: true), w.S("b2", "b two"))], o => o.HistoryRunId = "local-b-7");
    Say("merge, not recorded", w.Merge("m1", World.Local, c, d).History);
    Say("record", w.Record(World.Local, c, d));
    Say("merge, recorded", w.Merge("m2", World.Local, c, d).History);
});

Case("recipe", "the wiki's recipe: the report files alone reach the merge, the fragments are an artifact of their own", w =>
{
    void Set(ReportConfigurationOptions o) => o.HistoryCountRuns = 1;
    Baseline(w, set: Set);
    var (a, b) = (w.Dir("run7", "a"), w.Dir("run7", "b"));
    w.Run(a, 7, World.Gh(7), [World.F("Feature A", w.S("a1", "a one"), w.S("a2", "a two", uris: ["http://h/a2", "http://h/a2"]))], Set);
    w.Run(b, 7, World.Gh(7), [World.F("Feature B", w.S("b1", "b one"), w.S("b2", "b two"))], Set);
    Say("merge of the whole folders", w.Merge("m1", World.Gh(7), a, b).History);
    foreach (var (from, to) in new[] { (a, "a"), (b, "b") })
    {
        World.CopyOnly(from, w.Dir("reports", to), "TestRunReport.krkl", "TestRunReport.json");
        World.CopyOnly(from, w.Dir("fragments", to), "History.run.json");
    }
    Say("merge of the report files alone", w.Merge("m2", World.Gh(7), w.Dir("reports")).History);
    Say("gate on the merged report", w.Gate(World.Gh(7), Path.GetDirectoryName(w.Out("m1"))!));
    Say("gate on shard a's folder", w.Gate(World.Gh(7), a));
    Say("gate on shard a's folder, --count-runs 1", w.Gate(World.Gh(7), a, "--count-runs", "1"));
    Say("query history on the merged report", w.Query("history", World.Gh(7), Path.GetDirectoryName(w.Out("m1"))!, "--history", w.Ledger));
});

Case("matrix", "one suite run whole by two jobs (an OS matrix): a scenario always fails on one, and the folders sort at random", w =>
{
    (string, string) Legs(int run) => run % 2 == 0 ? ("k1", "k2") : ("k2", "k1");
    for (var run = 1; run <= 7; run++)
    {
        var (linux, windows) = Legs(run);
        var (l, x) = (w.Dir("run" + run, linux), w.Dir("run" + run, windows));
        w.Run(l, run, World.Gh(run), [World.F("Feature", w.S("m1", "one", failed: true), w.S("m2", "two"))]);
        w.Run(x, run, World.Gh(run), [World.F("Feature", w.S("m1", "one", ms: 1200), w.S("m2", "two", ms: 1300))]);
        if (run < 7) w.Record(World.Gh(run), w.Dir("run" + run));
        else
        {
            Say("merge, linux first", w.Merge("m1", World.Gh(run), l, x).History);
            Say("merge, windows first", w.Merge("m2", World.Gh(run), x, l).History);
        }
    }
    Console.WriteLine(w.LedgerLines());
});

Case("retry-all", "a second process runs the whole suite again under one run id: one scenario failed, the other passed both times", w =>
{
    for (var run = 1; run <= 6; run++)
    {
        var dir = w.Dir("run" + run);
        w.Run(dir, run, World.Gh(run), [World.F("Feature", w.S("r1", "retried"), w.S("r2", "control"))]);
        w.Record(World.Gh(run), dir);
    }
    var last = w.Dir("run7");
    w.Run(last, 7, World.Gh(7), [World.F("Feature", w.S("r1", "retried", failed: true), w.S("r2", "control"))]);
    Say("the second process's own console", w.Run(last, 7, World.Gh(7), [World.F("Feature", w.S("r1", "retried", ms: 1100), w.S("r2", "control", ms: 1100))], minutes: 3));
    Say("merge of the folder", w.Merge("m1", World.Gh(7), last).History);
    Say("gate on the folder", w.Gate(World.Gh(7), last));
    Say("record of the folder", w.Record(World.Gh(7), last));
    Console.WriteLine(w.LedgerLines());
    Say("query history, recorded", w.Query("history", World.Gh(7), last, "--history", w.Ledger));
});

Case("retry-failed", "a second process runs the failed test alone, in a sharded run", w =>
{
    Baseline(w);
    var (a, b) = (w.Dir("run7", "a"), w.Dir("run7", "b"));
    w.Run(a, 7, World.Gh(7), [World.F("Feature A", w.S("a1", "a one"), w.S("a2", "a two"))]);
    w.Run(b, 7, World.Gh(7), [World.F("Feature B", w.S("b1", "b one", failed: true), w.S("b2", "b two"))]);
    w.Run(b, 7, World.Gh(7), [World.F("Feature B", w.S("b1", "b one", ms: 1100))], minutes: 3);
    var merged = w.Merge("m1", World.Gh(7), w.Dir("run7"));
    Say("merge of the folders", merged.History);
    Say("scenarios in the merged report", w.QueryAll("scenarios", World.Gh(7), Path.GetDirectoryName(w.Out("m1"))!).Split('\n').Count(l => l.TrimStart().StartsWith("s", StringComparison.Ordinal) && l.Contains("one", StringComparison.Ordinal) | l.Contains("two", StringComparison.Ordinal)) + " of 4");
    foreach (var line in merged.All.Split('\n').Where(l => l.Contains("runs", StringComparison.Ordinal))) Say("  the merge says", line.Trim());
    Say("record of the folders", w.Record(World.Gh(7), w.Dir("run7")));
    Console.WriteLine(w.LedgerLines());
});

// ---- cases that try to break the design ----

Case("two-steps", "one CI job runs its tests in two filtered steps, one reports folder and one run id", w =>
{
    Baseline(w);
    var (a, b) = (w.Dir("run7", "a"), w.Dir("run7", "b"));
    w.Run(a, 7, World.Gh(7), [World.F("Feature A", w.S("a1", "a one"), w.S("a2", "a two"))]);
    w.Run(b, 7, World.Gh(7), [World.F("Feature B", w.S("b1", "b one", failed: true))]);
    w.Run(b, 7, World.Gh(7), [World.F("Feature B", w.S("b2", "b two"))], minutes: 3);
    var merged = w.Merge("m1", World.Gh(7), w.Dir("run7"));
    Say("merge of the folders", merged.History);
    Say("rows of the merged report", w.Rows("m1", World.Gh(7)));
    Say("record", w.Record(World.Gh(7), w.Dir("run7")));
});

Case("three-attempts", "a scenario fails twice and passes in the third process; another passes in the first and is run again in the second", w =>
{
    Baseline(w);
    var (a, b) = (w.Dir("run7", "a"), w.Dir("run7", "b"));
    w.Run(a, 7, World.Gh(7), [World.F("Feature A", w.S("a1", "a one"), w.S("a2", "a two"))]);
    w.Run(b, 7, World.Gh(7), [World.F("Feature B", w.S("b1", "b one", failed: true), w.S("b2", "b two"))]);
    w.Run(b, 7, World.Gh(7), [World.F("Feature B", w.S("b1", "b one", failed: true, ms: 1100), w.S("b2", "b two", ms: 1200))], minutes: 2);
    w.Run(b, 7, World.Gh(7), [World.F("Feature B", w.S("b1", "b one", ms: 1300))], minutes: 4);
    var merged = w.Merge("m1", World.Gh(7), w.Dir("run7"));
    Say("merge of the folders", merged.History);
    Say("rows of the merged report", w.Rows("m1", World.Gh(7)));
    foreach (var line in merged.All.Split('\n').Where(l => l.Contains("process", StringComparison.Ordinal))) Say("  the merge says", line.Trim());
    Say("record", w.Record(World.Gh(7), w.Dir("run7")));
    Console.WriteLine(w.LedgerLines().Split('\n').Last());
});

Case("re-merge", "a merge of a merge and a third shard, against a merge of the three; and the last merge's output left in the folder", w =>
{
    void Set(ReportConfigurationOptions o) => o.HistoryCountRuns = 1;
    for (var run = 1; run <= 7; run++)
    {
        foreach (var shard in new[] { "a", "b", "c" })
            w.Run(w.Dir("run" + run, shard), run, World.Gh(run), [World.F("Feature", w.S(shard + "1", shard + " one"), w.S(shard + "2", shard + " two", uris: run == 7 && shard == "c" ? ["http://h/c2", "http://h/c2"] : ["http://h/" + shard + "2"]))], Set);
        if (run < 7) w.Record(World.Gh(run), w.Dir("run" + run));
    }
    var (a, b, c) = (w.Dir("run7", "a"), w.Dir("run7", "b"), w.Dir("run7", "c"));
    Say("merge of the three", w.Merge("all", World.Gh(7), a, b, c).History);
    w.Merge("two", World.Gh(7), a, b);
    Say("merge of the merge of two, and the third", w.Merge("again", World.Gh(7), Path.GetDirectoryName(w.Out("two"))!, c).History);
    w.Merge(Path.Combine("run7", "combined"), World.Gh(7), a, b, c);
    Say("merge of the folder that holds the last merge", w.Merge("fed-back", World.Gh(7), w.Dir("run7")).History);
    Say("  its rows", w.Rows("fed-back", World.Gh(7)));
    Say("gate on the merge of a merge", w.Gate(World.Gh(7), Path.GetDirectoryName(w.Out("again"))!));
});

Case("disagree", "two shards that set HistoryCountRuns and HistoryMinRuns differently", w =>
{
    Baseline(w);
    var (a, b) = (w.Dir("run7", "a"), w.Dir("run7", "b"));
    w.Run(a, 7, World.Gh(7), [World.F("Feature A", w.S("a1", "a one"), w.S("a2", "a two", uris: ["http://h/a2", "http://h/a2"]))], o => { o.HistoryCountRuns = 1; o.HistoryMinRuns = 3; });
    w.Run(b, 7, World.Gh(7), [World.F("Feature B", w.S("b1", "b one"), w.S("b2", "b two"))], o => o.HistoryMinRuns = 3);
    var merged = w.Merge("m1", World.Gh(7), a, b);
    Say("merge", merged.History);
    foreach (var line in merged.All.Split('\n').Where(l => l.Contains("record the same", StringComparison.Ordinal))) Say("  the merge says", line.Trim());
});

Case("suites", "reports of two suites that share a feature and a scenario name", w =>
{
    for (var run = 1; run <= 7; run++)
    {
        w.Run(w.Dir("run" + run, "x"), run, World.Gh(run), [World.F("Orders", w.S("x1", "place order"))], o => o.SuiteName = "Alpha");
        w.Run(w.Dir("run" + run, "y"), run, World.Gh(run), [World.F("Orders", w.S("y1", "place order", failed: run == 7, ms: 1100))], o => o.SuiteName = "Beta");
        if (run < 7) w.Record(World.Gh(run), w.Dir("run" + run));
    }
    Say("merge", w.Merge("m1", World.Gh(7), w.Dir("run7")).History);
    var dir = Path.GetDirectoryName(w.Out("m1"))!;
    string Ids(string folder) { using var index = Kronikol.Query.ReportScanner.Scan(Directory.GetFiles(folder).First(f => f.EndsWith(".krkl"))); return string.Join(" ", index.Scenarios.Select(s => s.StableId)); }
    Say("ids in the two reports", Ids(w.Dir("run7", "x")) + " " + Ids(w.Dir("run7", "y")));
    Say("ids in the merged report", Ids(dir));
});

Case("matrix-hosts", "an OS matrix with folders in random order, each leg saying its host; one scenario starts to fail on windows, and another swaps", w =>
{
    for (var run = 1; run <= 8; run++)
    {
        var (l, x) = run % 3 == 0 ? (w.Dir("run" + run, "kronikol-history-test-1-0a1b2c3d"), w.Dir("run" + run, "kronikol-history-test-1-9f8e7d6c")) : (w.Dir("run" + run, "kronikol-history-test-1-9f8e7d6c"), w.Dir("run" + run, "kronikol-history-test-1-0a1b2c3d"));
        World.OnHost("net10.0 linux x64");
        w.Run(l, run, World.Gh(run), [World.F("Feature", w.S("m1", "always red on linux", failed: true), w.S("m2", "breaks on windows"), w.S("m3", "green"))]);
        World.OnHost("net10.0 windows x64");
        w.Run(x, run, World.Gh(run), [World.F("Feature", w.S("m1", "always red on linux", ms: 1200), w.S("m2", "breaks on windows", failed: run == 8, ms: 1300), w.S("m3", "green", ms: 1100))]);
        World.OnHost(null);
        if (run < 8) { w.Record(World.Gh(run), w.Dir("run" + run)); continue; }
        Say("merge, linux first", w.Merge("m1", World.Gh(run), l, x).History);
        Say("merge, windows first", w.Merge("m2", World.Gh(run), x, l).History);
        Say("gate on the merge, windows first", w.Gate(World.Gh(run), Path.GetDirectoryName(w.Out("m2"))!));
        var labs = File.ReadAllText(Path.ChangeExtension(w.Out("m2"), ".labs.html"));
        Say("record", w.Record(World.Gh(run), w.Dir("run" + run)));
    }
    Console.WriteLine(w.LedgerLines());
});

Case("history-off", "one shard ran with KRONIKOL_HISTORY=off", w =>
{
    Baseline(w);
    var (a, b) = (w.Dir("run7", "a"), w.Dir("run7", "b"));
    w.Run(a, 7, World.Gh(7), [World.F("Feature A", w.S("a1", "a one"), w.S("a2", "a two", uris: ["http://h/changed"]))]);
    var env = World.Gh(7);
    w.Run(b, 7, n => n == "KRONIKOL_HISTORY" ? "off" : env(n), [World.F("Feature B", w.S("b1", "b one"), w.S("b2", "b two", uris: ["http://h/changed"]))], seesLedger: false);
    var merged = w.Merge("m1", World.Gh(7), a, b);
    Say("merge", merged.History);
    foreach (var line in merged.All.Split('\n').Where(l => l.Contains("no line of history", StringComparison.Ordinal))) Say("  the merge says", line.Trim());
});

// ---- cases added after the second pause ----

Case("two-features", "the two steps of one job run different features; the first step's fails, and sorts after the second's", w =>
{
    Baseline(w);
    var (a, b) = (w.Dir("run7", "a"), w.Dir("run7", "b"));
    w.Run(a, 7, World.Gh(7), [World.F("Feature A", w.S("a1", "a one"), w.S("a2", "a two"))]);
    w.Run(b, 7, World.Gh(7), [World.F("Feature Z", w.S("z1", "z one"), w.S("z2", "z two")), World.F("Feature B", w.S("b1", "b one", failed: true))]);
    w.Run(b, 7, World.Gh(7), [World.F("Feature B", w.S("b2", "b two")), World.F("Feature 0", w.S("o1", "o one"))], minutes: 3);
    Say("merge of the folders", w.Merge("m1", World.Gh(7), w.Dir("run7")).History);
    Say("rows of the merged report", w.Rows("m1", World.Gh(7)));
    Say("which scenario broke", string.Join(" / ", w.QueryAll("history", World.Gh(7), Path.GetDirectoryName(w.Out("m1"))!, "--history", w.Ledger).Split('\n').Where(l => l.Contains(" one", StringComparison.Ordinal) || l.Contains(" two", StringComparison.Ordinal)).Select(l => l.Trim())));
    Say("record", w.Record(World.Gh(7), w.Dir("run7")));
    Console.WriteLine(w.LedgerLines().Split('\n').Last());
});

Case("counts", "the component diagram's counts and the internal-flow map after a second process ran the whole suite again, and with yesterday's merged file in the folder", w =>
{
    void Set(ReportConfigurationOptions o) { o.GenerateComponentDiagram = true; o.CompressTestRunReport = false; }
    static string Counts(string file)
    {
        var report = Kronikol.Reports.Merge.MergeableReportReader.ReadFile(file);
        var calls = report.Interactions.Count(i => i.Type == Kronikol.Tracking.RequestResponseType.Request);
        return string.Join("; ", report.ComponentRelationships.Select(r => $"{r.Caller}>{r.Service} {r.CallCount} calls across {r.TestCount} tests")) + $"; the file holds {calls} calls of {report.Features.Sum(f => f.Scenarios.Length)} scenarios, and {report.InternalFlowSegments.Count} internal-flow segments";
    }
    // One internal-flow entry per call, as a run with internal flow writes.
    static void Segments(string file)
    {
        var json = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(file))!;
        var map = new System.Text.Json.Nodes.JsonObject();
        foreach (var call in json["features"]!.AsArray().SelectMany(f => f!["scenarios"]!.AsArray()).SelectMany(s => s!["httpInteractions"]!.AsArray()))
            if (call!["requestResponseId"] is { } id && !map.ContainsKey("iflow-" + id)) map["iflow-" + id] = new System.Text.Json.Nodes.JsonObject { ["x"] = 1 };
        json["internalFlowSegments"] = map;
        File.WriteAllText(file, json.ToJsonString());
    }
    string Data(string dir) => Path.Combine(dir, "TestRunReport.json");
    Baseline(w);
    var a = w.Dir("run7", "a");
    w.Run(a, 7, World.Gh(7), [World.F("Feature A", w.S("a1", "a one", failed: true, uris: ["http://h/1", "http://h/2"]), w.S("a2", "a two"))], Set);
    Segments(Data(a));
    Say("the first process's report", Counts(Data(a)));
    w.Run(a, 7, World.Gh(7), [World.F("Feature A", w.S("a1", "a one", ms: 1100, uris: ["http://h/1", "http://h/2"]), w.S("a2", "a two", ms: 1100))], Set, minutes: 3);
    Segments(Data(a));
    Say("the second process's report", Counts(Data(a)));
    w.Merge("m1", World.Gh(7), a);
    Say("the merged report", Counts(Path.ChangeExtension(w.Out("m1"), ".json")));
    // Yesterday's merged file: one of its scenarios went the same way today, the other did not.
    var (x, y) = (w.Dir("run8", "x"), w.Dir("run8", "y"));
    w.Run(x, 8, World.Gh(8), [World.F("Feature X", w.S("x1", "x one"), w.S("x2", "x two"))], Set);
    w.Run(y, 8, World.Gh(8), [World.F("Feature Y", w.S("y1", "y one"))], Set);
    w.Merge(Path.Combine("run8", "zz-yesterday"), World.Gh(8), x, y);
    w.Run(y, 9, World.Gh(9), [World.F("Feature Y", w.S("y1", "y one", ms: 1500))], Set);
    w.Merge("m2", World.Gh(9), w.Dir("run8"));
    Say("with yesterday's merged file left there", Counts(Path.ChangeExtension(w.Out("m2"), ".json")));
});

Case("own-retry", "a scenario fails in the first process, and takes two tries in the second", w =>
{
    Baseline(w);
    var (a, b) = (w.Dir("run7", "a"), w.Dir("run7", "b"));
    w.Run(a, 7, World.Gh(7), [World.F("Feature A", w.S("a1", "a one"), w.S("a2", "a two"))]);
    w.Run(b, 7, World.Gh(7), [World.F("Feature B", w.S("b1", "b one", failed: true), w.S("b2", "b two"))]);
    w.Run(b, 7, World.Gh(7), [World.F("Feature B", w.S("b1", "b one", ms: 1100) with { Attempt = 2 })], minutes: 3);
    Say("merge of the folders", w.Merge("m1", World.Gh(7), w.Dir("run7")).History);
    Say("rows of the merged report", w.Rows("m1", World.Gh(7)));
    Say("record", w.Record(World.Gh(7), w.Dir("run7")));
    Console.WriteLine(w.LedgerLines().Split('\n').Last());
});

Case("look-alikes", "two rows of one id: the second fails, and the second process runs that one alone", w =>
{
    for (var run = 1; run <= 6; run++)
    {
        var dir = w.Dir("run" + run);
        w.Run(dir, run, World.Gh(run), [World.F("Feature", w.S("l1", "alike"), w.S("l2", "alike", ms: 1200))]);
        w.Record(World.Gh(run), dir);
    }
    foreach (var (name, first) in new[] { ("the second row failed", false), ("the first row failed", true) })
    {
        var last = w.Dir("run7-" + first);
        w.Run(last, 7, World.Gh(7), [World.F("Feature", w.S("l1", "alike", failed: first), w.S("l2", "alike", failed: !first, ms: 1200))]);
        w.Run(last, 7, World.Gh(7), [World.F("Feature", w.S(first ? "l1" : "l2", "alike", ms: 1100))], minutes: 3);
        Say($"merge, {name}", w.Merge("m-" + first, World.Gh(7), last).History + "   rows " + w.Rows("m-" + first, World.Gh(7)));
        var ledger = File.ReadAllText(w.Ledger);
        w.Record(World.Gh(7), last);
        Say($"record, {name}", w.LedgerLines().Split('\n').Last().Trim());
        File.WriteAllText(w.Ledger, ledger);
    }
});

Case("two-steps-readers", "the two-step job as each reader sees it: the whole folder, the report alone, the report with Run.json and runs/", w =>
{
    Baseline(w);
    var (a, b) = (w.Dir("run7", "a"), w.Dir("run7", "b"));
    w.Run(a, 7, World.Gh(7), [World.F("Feature A", w.S("a1", "a one"), w.S("a2", "a two"))]);
    w.Run(b, 7, World.Gh(7), [World.F("Feature B", w.S("b1", "b one", failed: true))]);
    Say("the second step's own console", w.Run(b, 7, World.Gh(7), [World.F("Feature B", w.S("b2", "b two"))], minutes: 3));
    Say("gate on the job's reports folder", w.Gate(World.Gh(7), b));
    foreach (var line in w.GateAll(World.Gh(7), b).Split('\n').Where(l => l.Contains("b one", StringComparison.Ordinal) || l.Contains("process", StringComparison.Ordinal))) Say("  the gate says", line.Trim());
    Say("query history on it", w.Query("history", World.Gh(7), b, "--history", w.Ledger));
    foreach (var line in w.QueryAll("history", World.Gh(7), b, "--history", w.Ledger).Split('\n').Where(l => l.Contains("b one", StringComparison.Ordinal) || l.Contains("process", StringComparison.Ordinal))) Say("  the query says", line.Trim());
    foreach (var (how, files) in new[] { ("the reports alone", new[] { "TestRunReport.krkl" }), ("with Run.json and runs/", new[] { "TestRunReport.krkl", "Run.json" }) })
    {
        var to = w.Dir("artifact-" + files.Length);
        foreach (var (from, name) in new[] { (a, "a"), (b, "b") })
        {
            World.CopyOnly(from, Path.Combine(to, name), files);
            if (files.Length > 1 && Directory.Exists(Path.Combine(from, "runs")))
                foreach (var kept in Directory.GetDirectories(Path.Combine(from, "runs"))) World.CopyOnly(kept, Path.Combine(to, name, "runs", Path.GetFileName(kept)), files);
        }
        var merged = w.Merge("m-" + files.Length, World.Gh(7), to);
        Say($"merge, {how}", merged.History + "   rows " + w.Rows("m-" + files.Length, World.Gh(7)));
        foreach (var line in merged.All.Split('\n').Where(l => l.Contains("process", StringComparison.Ordinal))) Say("  the merge says", line.Trim());
    }
    Say("kept under runs/", string.Join(" ", Directory.GetDirectories(Path.Combine(b, "runs")).Select(Path.GetFileName)) + " holding " + string.Join(" ", Directory.GetFiles(Directory.GetDirectories(Path.Combine(b, "runs"))[0]).Select(Path.GetFileName)));
});

Case("matrix-index", "an OS matrix, windows first, each artifact named by its place in the matrix, as the wiki's recipe names them", w =>
{
    for (var run = 1; run <= 8; run++)
    {
        var (x, l) = (w.Dir("run" + run, "history-0"), w.Dir("run" + run, "history-1"));
        World.OnHost("net10.0 linux x64");
        w.Run(l, run, World.Gh(run), [World.F("Feature", w.S("m1", "always red on windows"), w.S("m2", "breaks on linux", failed: run == 8), w.S("m3", "green"))]);
        World.OnHost("net10.0 windows x64");
        w.Run(x, run, World.Gh(run), [World.F("Feature", w.S("m1", "always red on windows", failed: true, ms: 1200), w.S("m2", "breaks on linux", ms: 1300), w.S("m3", "green", ms: 1100))]);
        World.OnHost(null);
        if (run < 8) { w.Record(World.Gh(run), w.Dir("run" + run)); continue; }
        Say("merge, linux given first", w.Merge("m1", World.Gh(run), l, x).History);
        Say("merge, windows given first", w.Merge("m2", World.Gh(run), x, l).History);
        Say("merge of the folder", w.Merge("m3", World.Gh(run), w.Dir("run" + run)).History);
    }
});

Case("given-by-name", "a consumer that already gives the merge both processes' reports", w =>
{
    Baseline(w);
    var (a, b) = (w.Dir("run7", "a"), w.Dir("run7", "b"));
    w.Run(a, 7, World.Gh(7), [World.F("Feature A", w.S("a1", "a one"), w.S("a2", "a two"))]);
    w.Run(b, 7, World.Gh(7), [World.F("Feature B", w.S("b1", "b one", failed: true), w.S("b2", "b two"))]);
    w.Run(b, 7, World.Gh(7), [World.F("Feature B", w.S("b1", "b one", ms: 1100))], minutes: 3);
    var kept = Directory.GetDirectories(Path.Combine(b, "runs")).Single();
    Say("merge of a, runs/<run> and b", w.Merge("m1", World.Gh(7), a, kept, b).History + "   rows " + w.Rows("m1", World.Gh(7)));
    Say("merge of runs/<run> alone", w.Merge("m2", World.Gh(7), kept).History + "   rows " + w.Rows("m2", World.Gh(7)));
});

Case("shared-folder", "two test projects of one CI run write into one reports folder; the first one's test fails", w =>
{
    var b = w.Dir("run7");
    w.Baseline("run", 6);
    w.Run(b, 7, World.Gh(7), [World.F("Orders", w.S("o1", "place order", failed: true))], o => o.SuiteName = "Alpha");
    w.Run(b, 7, World.Gh(7), [World.F("Stock", w.S("t1", "count stock"))], o => o.SuiteName = "Beta", minutes: 3);
    var merged = w.Merge("m1", World.Gh(7), b);
    Say("merge of the folder", merged.History + "   rows " + w.Rows("m1", World.Gh(7)));
    foreach (var line in merged.All.Split('\n').Where(l => l.Contains("suite", StringComparison.OrdinalIgnoreCase))) Say("  the merge says", line.Trim());
});

Case("partial-copied", "HistoryPartialRun set, and the data file alone read by the gate, mergeable and not", w =>
{
    foreach (var mergeable in new[] { true, false })
    {
        using var v = new World();
        void Set(ReportConfigurationOptions o) => o.GenerateMergeableData = mergeable;
        Scenario[] All(int count) => Enumerable.Range(1, count).Select(i => v.S("p" + i, "scenario " + i)).ToArray();
        for (var run = 1; run <= 6; run++) { v.Run(v.Dir("run" + run), run, World.Gh(run), [World.F("Feature", All(20))], Set); v.Record(World.Gh(run), v.Dir("run" + run)); }
        var own = v.Run(v.Dir("run7"), 7, World.Gh(7), [World.F("Feature", All(10))], o => { Set(o); o.HistoryPartialRun = false; });
        World.CopyOnly(v.Dir("run7"), v.Dir("copied"), "TestRunReport.krkl");
        Say($"{(mergeable ? "mergeable" : "standard")}: the run's console, the gate on its folder, the gate on the file alone", own + " / " + v.Gate(World.Gh(7), v.Dir("run7")) + " / " + v.Gate(World.Gh(7), v.Dir("copied")));
    }
});

Case("two-frameworks", "two target frameworks of one project write into one folder; one test fails on the first and passes on the second", w =>
{
    var last = w.Dir("run7");
    void Set(ReportConfigurationOptions o) => o.CompressTestRunReport = false;
    void Both(string dir, int run, bool fails)
    {
        World.OnHost("net8.0 windows x64");
        w.Run(dir, run, World.Gh(run), [World.F("Feature", w.S("f1", "culture sensitive", failed: fails), w.S("f2", "plain"))], Set);
        var file = Path.Combine(dir, "TestRunReport.json");
        File.WriteAllText(file, File.ReadAllText(file).Replace(System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription, ".NET 8.0.22"));
        World.OnHost("net10.0 windows x64");
        w.Run(dir, run, World.Gh(run), [World.F("Feature", w.S("f1", "culture sensitive", ms: 1100), w.S("f2", "plain", ms: 1100))], Set, minutes: 3);
        World.OnHost(null);
    }
    for (var run = 1; run <= 6; run++) { Both(w.Dir("run" + run), run, false); w.Record(World.Gh(run), w.Dir("run" + run)); }
    Both(last, 7, true);
    var merged = w.Merge("m1", World.Gh(7), last);
    Say("merge of the folder", merged.History + "   rows " + w.RowsOf("m1"));
    Say("record", w.Record(World.Gh(7), last));
    Console.WriteLine(w.LedgerLines().Split('\n').Last());
});

Case("two-names", "the two steps of one job name their reports differently", w =>
{
    Baseline(w);
    var (a, b) = (w.Dir("run7", "a"), w.Dir("run7", "b"));
    w.Run(a, 7, World.Gh(7), [World.F("Feature A", w.S("a1", "a one"), w.S("a2", "a two"))]);
    w.Run(b, 7, World.Gh(7), [World.F("Feature B", w.S("b1", "b one", failed: true))], o => o.HtmlTestRunReportFileName = "Unit");
    w.Run(b, 7, World.Gh(7), [World.F("Feature B", w.S("b2", "b two"))], o => o.HtmlTestRunReportFileName = "Integration", minutes: 3);
    var merged = w.Merge("m1", World.Gh(7), w.Dir("run7"));
    Say("merge of the folders", merged.History + "   rows " + w.RowsOf("m1"));
    foreach (var line in merged.All.Split('\n').Where(l => l.Contains("Warning", StringComparison.Ordinal))) Say("  the merge says", line.Trim());
});

Case("two-names-retry", "the same, and the first step is retried before the second runs: the retry's first process belongs beneath the retried report alone", w =>
{
    Baseline(w);
    var (a, b) = (w.Dir("run7", "a"), w.Dir("run7", "b"));
    w.Run(a, 7, World.Gh(7), [World.F("Feature A", w.S("a1", "a one"), w.S("a2", "a two"))]);
    w.Run(b, 7, World.Gh(7), [World.F("Feature B", w.S("b1", "b one", failed: true), w.S("b3", "b three"))], o => o.HtmlTestRunReportFileName = "Unit");
    w.Run(b, 7, World.Gh(7), [World.F("Feature B", w.S("b1", "b one", ms: 1100))], o => o.HtmlTestRunReportFileName = "Unit", minutes: 2);
    w.Run(b, 7, World.Gh(7), [World.F("Feature B", w.S("b2", "b two"))], o => o.HtmlTestRunReportFileName = "Integration", minutes: 4);
    var merged = w.Merge("m1", World.Gh(7), w.Dir("run7"));
    Say("merge of the folders", merged.History + "   rows " + w.RowsOf("m1"));
    foreach (var line in merged.All.Split('\n').Where(l => l.Contains("Warning", StringComparison.Ordinal))) Say("  the merge says", line.Trim());
});

Case("keys", "the root keys of the data file, in order: mergeable and not, options set and not, a first process and a second", w =>
{
    string Keys(string dir) { using var json = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(dir, "TestRunReport.json"))); return string.Join(" ", json.RootElement.EnumerateObject().Select(p => p.Name)); }
    // The same calls each time, so two builds' files can be told apart by nothing but what they write.
    long Size(string dir) => new FileInfo(Path.Combine(dir, "TestRunReport.json")).Length;
    foreach (var mergeable in new[] { true, false })
        foreach (var set in new[] { false, true })
        {
            var dir = w.Dir($"{mergeable}-{set}");
            void Set(ReportConfigurationOptions o) { o.CompressTestRunReport = false; o.GenerateMergeableData = mergeable; if (set) { o.HistoryCountRuns = 1; o.HistoryBranch = "main"; } }
            w.Run(dir, 7, World.Gh(7), [World.F("Feature", w.S("a", "one"))], Set, seesLedger: false);
            if (Environment.GetEnvironmentVariable("KEEP_KEYS") is { } keep) File.Copy(Path.Combine(dir, "TestRunReport.json"), Path.Combine(keep, $"{mergeable}-{set}.json"), true);
            Say($"{(mergeable ? "mergeable" : "standard")}, {(set ? "two options set" : "nothing set")}", $"{Size(dir)} bytes: {Keys(dir)}");
            if (set || !mergeable) continue;
            w.Run(dir, 7, World.Gh(7), [World.F("Feature", w.S("a", "one", ms: 1100))], Set, seesLedger: false, minutes: 3);
            Say("  a second process of it", $"{Size(dir)} bytes: {Keys(dir)}");
        }
});
