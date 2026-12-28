using System.Text.RegularExpressions;
using Kronikol;
using Kronikol.History;
using Kronikol.Reports;
using Probe;

var cases = new List<(string Name, Action<World> Go)>();
void Case(string name, Action<World> go) => cases.Add((name, go));
void Say(string text = "") => Console.WriteLine(text);
void Lines(string text, int take = 40) { foreach (var l in text.TrimEnd().Split('\n').Take(take)) Say("    " + l.TrimEnd()); }
const string A = "Orders.Tests", B = "Payments.Tests";

Func<string, string?> Attempt(int run, int attempt) { var gh = World.Gh(run); return n => n == "GITHUB_RUN_ATTEMPT" ? attempt.ToString() : gh(n); }
Feature Orders(World w, int n, bool fails, string name = "Message Handler Tests") => World.F(name, w.S("o1", "Handles the message", fails, 1000 + n, "Orders API", "/orders"), w.S("o2", "Rejects a bad message", false, 500 + n, "Orders API", "/orders/bad"));
Feature Payments(World w, int n, bool fails, string name = "Message Handler Tests") => World.F(name, w.S("p1", "Handles the message", fails, 2000 + n, "Payments API", "/payments"), w.S("p2", "Retries twice", false, 700 + n, "Payments API", "/payments/retry"));

// 1. Orders' job was run again (attempt 2, green). Payments' job was not: its report, of attempt 1, holds a test that has just broken.
void Rerun(World w, string ordersFolder, string paymentsFolder)
{
    for (var n = 1; n <= 6; n++)
    {
        w.Run(A, w.Dir("r" + n, "orders"), n, World.Gh(n), [Orders(w, n, false)]);
        w.Run(B, w.Dir("r" + n, "payments"), n, World.Gh(n), [Payments(w, n, false)]);
        w.Record(World.Gh(n), w.Dir("r" + n));
    }
    // attempt 1: Orders' job failed for a reason of its own (its report has one failure), Payments' job ended green with a broken test (the gate decides)
    w.Run(A, w.Dir("a1", ordersFolder), 7, Attempt(7, 1), [Orders(w, 7, true)]);
    var pay = w.Run(B, w.Dir("a1", paymentsFolder), 7, Attempt(7, 1), [Payments(w, 7, true)], seconds: 1);
    Say("  Payments' own report:  " + pay);
    w.Merge("m1", Attempt(7, 1), w.Dir("a1"));
    Say("  attempt 1, merged gate:  " + w.Gate(Attempt(7, 1), w.Data("m1")));
    Lines(w.Record(Attempt(7, 1), w.Dir("a1")));
    // attempt 2: Orders alone again, green
    w.Run(A, w.Dir("a2", ordersFolder), 7, Attempt(7, 2), [Orders(w, 8, false)], seconds: 600);
    Directory.CreateDirectory(w.Dir("a2", paymentsFolder));
    foreach (var f in Directory.GetFiles(w.Dir("a1", paymentsFolder))) File.Copy(f, w.Dir("a2", paymentsFolder, Path.GetFileName(f)));
    var m = w.Merge("m2", Attempt(7, 2), w.Dir("a2"));
    Say("  attempt 2, the merge:    " + m.History);
    Say("  attempt 2, merged gate:  " + w.Gate(Attempt(7, 2), w.Data("m2")));
    Say("  attempt 2, Payments' own report gated:  " + w.Gate(Attempt(7, 1), w.Dir("a2", paymentsFolder)));
    var i = w.Tool(Attempt(7, 2), "history", "import", w.Data("m2"), "--history", w.Ledger); Say("  attempt 2, the merge imported:"); Lines(i.Text, 4);
}
Case("rerun", w => Rerun(w, "orders", "payments"));
Case("rerun-other-order", w => Rerun(w, "z-orders", "payments"));

// 2. Off CI (or on a provider Kronikol does not detect) each run appends its own line as it ends, by default.
Case("local", w =>
{
    void Own(ReportConfigurationOptions o) => o.WriteHistoryLedger = null;
    string own = "", other = "";
    for (var n = 1; n <= 7; n++)
    {
        own = w.Run(A, w.Dir("r" + n, "orders"), n, World.Local, [Orders(w, n, n == 7)], Own);
        other = w.Run(B, w.Dir("r" + n, "payments"), n, World.Local, [Payments(w, n, false)], Own, seconds: 5);
    }
    Say("  Orders' own report:   " + own); Say("  Payments' own report: " + other);
    var m = w.Merge("m", World.Local, w.Dir("r7"));
    Say("  the merge:            " + m.History);
    Say("  gate, merged:         " + w.Gate(World.Local, w.Data("m")));
    Say("  gate, Orders:         " + w.Gate(World.Local, w.Dir("r7", "orders")));
    var q = w.Tool(World.Local, "query", "history", w.Data("m"), "--history", w.Ledger); Lines(q.Text, 12);
});

// 2b. a host that names its own run id (the wiki's GitLab setup), recorded before the merge
Case("own-id", w =>
{
    string own = "";
    for (var n = 1; n <= 7; n++)
    {
        var id = $"gitlab:{9000 + n}:1";
        void Own(ReportConfigurationOptions o) { o.WriteHistoryLedger = null; o.HistoryRunId = id; }
        own = w.Run(A, w.Dir("r" + n, "orders"), n, World.Local, [Orders(w, n, n == 7)], Own);
        w.Run(B, w.Dir("r" + n, "payments"), n, World.Local, [Payments(w, n, false)], Own, seconds: 5);
    }
    Say("  Orders' own report:   " + own);
    var m = w.Merge("m", World.Local, w.Dir("r7"));
    Say("  the merge:            " + m.History);
    Say("  gate, merged:         " + w.Gate(World.Local, w.Data("m")));
});

// 3. gate --suite over a merged report where the suite holds one id twice, and its rows are not the report's first
Case("suite-slots", w =>
{
    for (var n = 1; n <= 7; n++)
    {
        // Payments' feature sorts first; Orders ran one scenario twice (a [Theory] with repeated data, or a second leg): the second fails in the last run
        w.Run(B, w.Dir("r" + n, "payments"), n, World.Gh(n), [Payments(w, n, false, "Accounts")]);
        w.Run(A, w.Dir("r" + n, "orders"), n, World.Gh(n), [World.F("Checkout", w.S("o1", "Pays", false, 1000 + n, "Orders API"), w.S("o2", "Pays", n == 7, 1100 + n, "Orders API"))]);
        if (n < 7) w.Record(World.Gh(n), w.Dir("r" + n));
    }
    w.Merge("m", World.Gh(7), w.Dir("r7"));
    Say(w.Rows(w.Data("m")));
    Say("  gate, Orders' own:            " + w.Gate(World.Gh(7), w.Dir("r7", "orders")));
    Say("  gate, merged:                 " + w.Gate(World.Gh(7), w.Data("m")));
    Say("  gate, merged, --suite Orders: " + w.Gate(World.Gh(7), w.Data("m"), "--suite", A));
    var q = w.Tool(World.Gh(7), "query", "history", w.Data("m"), "--history", w.Ledger, "--suite", A); Say($"  query history --suite Orders: exit {q.Exit}"); Lines(q.Text, 14);
    q = w.Tool(World.Gh(7), "query", "history", w.Data("m"), "s3", "--history", w.Ledger, "--suite", A); Say($"  query history s3 --suite Orders: exit {q.Exit}"); Lines(q.Text, 5);
    q = w.Tool(World.Gh(7), "query", "history", w.Data("m"), "s0", "--history", w.Ledger, "--suite", A); Say($"  query history s0 --suite Orders: exit {q.Exit}"); Lines(q.Text, 5);
});

// 4. history sN --calls over a merged report, once recorded
Case("calls", w =>
{
    for (var n = 1; n <= 7; n++)
    {
        w.Run(A, w.Dir("r" + n, "orders"), n, World.Gh(n), [World.F("Accounts", w.S("o1", "Opens", false, 1000 + n, "Orders API", "/orders/open")), World.F("Zones", w.S("o2", "Lists", false, 1100 + n, "Orders API", "/orders/zones"))]);
        w.Run(B, w.Dir("r" + n, "payments"), n, World.Gh(n), [World.F("Money", w.S("p1", "Pays", false, 1200 + n, "Payments API", "/payments/pay"))]);
        w.Record(World.Gh(n), w.Dir("r" + n));
    }
    w.Merge("m", World.Gh(7), w.Dir("r7"));
    Say(w.Rows(w.Data("m")));
    foreach (var s in new[] { "s0", "s1", "s2" }) { var q = w.Tool(World.Gh(7), "query", "history", w.Data("m"), s, "--calls", "--history", w.Ledger); Say($"  history {s} --calls: exit {q.Exit}"); Say(string.Join("\n", q.Text.Split('\n').SkipWhile(l => !l.StartsWith("distinct") && !l.StartsWith("no call")).Take(3).Select(l => "      " + l.TrimEnd()).Prepend("      " + q.Text.Split('\n').First(l => l.StartsWith(s)).TrimEnd()))); }
    var p = w.Tool(World.Gh(7), "query", "history", w.Dir("r7", "payments"), "s0", "--calls", "--history", w.Ledger); Say("  Payments' own report, s0 --calls:"); Say(string.Join("\n", p.Text.Split('\n').SkipWhile(l => !l.StartsWith("distinct") && !l.StartsWith("no call")).Take(3).Select(l => "      " + l.TrimEnd())));
});

// 5. a merged baseline written by 5.35.2 from one named and one unnamed project, against today's merge. MIXED=folder: base writes, proto reads.
Case("mixed-write", w =>
{
    var folder = Environment.GetEnvironmentVariable("MIXED")!; Directory.CreateDirectory(folder);
    w.Run(A, w.Dir("r1", "orders"), 1, World.Gh(1), [Orders(w, 1, false)]);
    w.Run(null, w.Dir("r1", "payments"), 1, World.Gh(1), [Payments(w, 1, false)]);
    w.Merge("m", World.Gh(1), w.Dir("r1"));
    File.Copy(w.Data("m"), Path.Combine(folder, "old-merged.json"), true);
    Say(w.Rows(w.Data("m")));
});
Case("mixed-diff", w =>
{
    var old = Path.Combine(Environment.GetEnvironmentVariable("MIXED")!, "old-merged.json");
    w.Run(A, w.Dir("r2", "orders"), 2, World.Gh(2), [Orders(w, 2, true)]);
    w.Run(null, w.Dir("r2", "payments"), 2, World.Gh(2), [Payments(w, 2, false)]);
    w.Merge("m", World.Gh(2), w.Dir("r2"));
    Say(w.Rows(w.Data("m")));
    var d = w.Tool(World.Gh(2), "query", "diff", old, w.Data("m")); Say($"  diff of the old merged baseline and today's merge: exit {d.Exit}"); Lines(d.Text, 24);
});

// 6. two projects that name no suite hold one skipped scenario of one name each
Scenario Skipped(World w, string id, string name) { var s = w.S(id, name); s.Result = ExecutionResult.Skipped; s.Duration = null; return s; }
Case("skipped-unnamed", w =>
{
    w.Run(null, w.Dir("r1", "orders"), 1, World.Gh(1), [World.F("Health", Skipped(w, "o1", "Returns 200"), w.S("o2", "Orders only"))]);
    w.Run(null, w.Dir("r1", "payments"), 1, World.Gh(1), [World.F("Health", Skipped(w, "p1", "Returns 200"), w.S("p2", "Payments only"))]);
    w.Merge("m", World.Gh(1), w.Dir("r1"));
    Say(w.Rows(w.Data("m"))); Say(w.Diagnostics(w.Data("m")));
});

// 7. an old merge of a named and an unnamed project, each with a skipped scenario of one name, beside its shards
Case("old-skipped-write", w =>
{
    var folder = Path.Combine(Environment.GetEnvironmentVariable("MIXED")!, "skipped");
    foreach (var (suite, name) in new[] { (A, "orders"), ((string?)null, "payments") })
    {
        w.Run(suite, w.Dir("r1", name), 1, World.Gh(1), [World.F("Health", Skipped(w, name[..1] + "1", "Returns 200"), w.S(name[..1] + "2", name + " only"))]);
        Directory.CreateDirectory(Path.Combine(folder, "shards", name)); File.Copy(w.Dir("r1", name, "TestRunReport.json"), Path.Combine(folder, "shards", name, "TestRunReport.json"), true);
    }
    w.Merge("m", World.Gh(1), w.Dir("r1"));
    File.Copy(w.Data("m"), Path.Combine(folder, "merged.json"), true);
    Say(w.Rows(w.Data("m")));
});
Case("old-skipped", w =>
{
    var folder = Path.Combine(Environment.GetEnvironmentVariable("MIXED")!, "skipped");
    foreach (var order in new[] { "first", "last" })
    {
        var shards = Path.Combine(folder, "shards"); var old = Path.Combine(folder, "merged.json");
        w.Merge(order, World.Gh(1), order == "first" ? [old, shards] : [shards, old]);
        Say($"  the old merge given {order}:"); Say(w.Rows(w.Data(order)));
    }
});

// 8. JSON of an ordinary report's rows
Case("json-one", w =>
{
    w.Run(A, w.Dir("r1", "orders"), 1, World.Gh(1), [Orders(w, 1, false)]); w.Record(World.Gh(1), w.Dir("r1"));
    w.Run(A, w.Dir("r2", "orders"), 2, World.Gh(2), [Orders(w, 2, true)]);
    foreach (var verb in new[] { "scenarios", "failures", "history", "summary" })
    {
        var q = w.Tool(World.Gh(2), "query", verb, w.Dir("r2", "orders"), "--json", "--history", w.Ledger);
        if (q.Exit != 0) q = w.Tool(World.Gh(2), "query", verb, w.Dir("r2", "orders"), "--json");
        Say($"  {verb}: exit {q.Exit}, suite members: " + string.Join(" ", Regex.Matches(q.Text, "\"suites?\"\\s*:\\s*[^,}\\n]+").Select(m => m.Value).Distinct()));
    }
});

// 9. a suite missing scenarios, partial, absent, and the hint that names a run
Case("partial", w =>
{
    for (var n = 1; n <= 7; n++)
    {
        var last = n == 7;
        w.Run(A, w.Dir("r" + n, "orders"), n, World.Gh(n), [World.F("Checkout", Enumerable.Range(1, last ? 2 : 6).Select(i => w.S("o" + i, "Step " + i, !last && n == 6 && i == 5, 100 * i + n, "Orders API", "/o" + i)).ToArray())]);
        w.Run(B, w.Dir("r" + n, "payments"), n, World.Gh(n), [World.F("Pay", Enumerable.Range(1, last ? 19 : 20).Select(i => w.S("p" + i, "Pays " + i, false, 100 * i + n, "Payments API", "/p" + i)).ToArray())]);
        if (n < 7) w.Record(World.Gh(n), w.Dir("r" + n));
    }
    w.Merge("m", World.Gh(7), w.Dir("r7"));
    var q = w.Tool(World.Gh(7), "query", "history", w.Data("m"), "--history", w.Ledger); Say($"  query history: exit {q.Exit}"); Lines(q.Text, 30);
    var hint = Regex.Match(q.Text, "next: (history --run \\S+)").Groups[1].Value;
    if (hint.Length > 0) { var parts = hint.Split(' '); q = w.Tool(World.Gh(7), "query", "history", w.Data("m"), parts[1], parts[2], "--history", w.Ledger); Say($"  the hint, `{hint}`: exit {q.Exit}"); Lines(q.Text, 3); }
});

// 10. a run degraded in one suite: does the merged gate say it?
Case("degraded", w =>
{
    Feature Many(string p, string service, int n, double factor) => World.F("Many " + p, Enumerable.Range(1, 10).Select(i => w.S(p + i, "Case " + i, false, (int)((200 + 10 * i + n) * factor), service, "/" + p + i)).ToArray());
    for (var n = 1; n <= 9; n++)
    {
        w.Run(A, w.Dir("r" + n, "orders"), n, World.Gh(n), [Many("o", "Orders API", n, n == 9 ? 4 : 1)]);
        w.Run(B, w.Dir("r" + n, "payments"), n, World.Gh(n), [Many("p", "Payments API", n, 1)]);
        if (n < 9) w.Record(World.Gh(n), w.Dir("r" + n));
    }
    w.Merge("m", World.Gh(9), w.Dir("r9"));
    var g = w.Tool(World.Gh(9), "history", "gate", w.Dir("r9", "orders"), "--history", w.Ledger, "--fail-on", "new-failures,duration-regression"); Say($"  gate, Orders' own: exit {g.Exit}"); Lines(g.Text, 6);
    g = w.Tool(World.Gh(9), "history", "gate", w.Data("m"), "--history", w.Ledger, "--fail-on", "new-failures,duration-regression"); Say($"  gate, merged: exit {g.Exit}"); Lines(g.Text, 8);
});

// 11. templates
Case("templates", w =>
{
    string[] words = ["", "alpha", "beta", "gamma", "delta", "epsilon", "zeta", "eta"];
    for (var n = 1; n <= 7; n++)
    {
        var own = w.Run(A, w.Dir("r" + n, "orders"), n, World.Gh(n), [World.F("Messages", w.S("o1", "Handled", false, 1000 + n, "Orders API", "/orders/" + words[n]))], o => o.HistoryShapeTemplates.Add(new("/orders/[a-z]+", "/orders/{word}")));
        var other = w.Run(B, w.Dir("r" + n, "payments"), n, World.Gh(n), [World.F("Messages", w.S("p1", "Handled", false, 2000 + n, "Payments API", "/payments"))]);
        if (n < 7) w.Record(World.Gh(n), w.Dir("r" + n)); else { Say($"  Orders' own run:    {own}"); Say($"  Payments' own run:  {other}"); }
    }
    var merge = w.Merge("m", World.Gh(7), w.Dir("r7"));
    Say($"  the merge:          {merge.History}"); Say(w.Diagnostics(w.Data("m")));
});

// 12. a merge of reports that ran no scenario, with a ledger
Case("empty", w =>
{
    w.Run(A, w.Dir("r1", "orders"), 1, World.Gh(1), [Orders(w, 1, false)]); w.Record(World.Gh(1), w.Dir("r1"));
    w.Run(A, w.Dir("r2", "orders"), 2, World.Gh(2), []); w.Run(B, w.Dir("r2", "payments"), 2, World.Gh(2), []);
    try { var m = w.Merge("m", World.Gh(2), w.Dir("r2")); Say($"  the merge: exit {m.Exit}"); Lines(m.Text, 12); } catch (Exception e) { Say("  the merge threw " + e.GetType().Name + ": " + e.Message); }
});

// 13. --suite over a merge that held one project today: the pipeline names Orders, and only Payments ran
Case("suite-one", w =>
{
    for (var n = 1; n <= 7; n++)
    {
        w.Run(A, w.Dir("r" + n, "orders"), n, World.Gh(n), [Orders(w, n, false)]); w.Run(B, w.Dir("r" + n, "payments"), n, World.Gh(n), [Payments(w, n, n >= 3)]);
        if (n < 7) w.Record(World.Gh(n), w.Dir("r" + n));
    }
    w.Merge("both", World.Gh(7), w.Dir("r7")); w.Merge("one", World.Gh(7), w.Dir("r7", "payments"));
    foreach (var m in new[] { "both", "one" })
    {
        var g = w.Tool(World.Gh(7), "history", "gate", w.Data(m), "--history", w.Ledger, "--suite", A); Say($"  {m}: gate --suite Orders: exit {g.Exit}"); Lines(g.Text, 5);
        var q = w.Tool(World.Gh(7), "query", "history", w.Data(m), "--history", w.Ledger, "--suite", A); Say($"  {m}: query history --suite Orders: exit {q.Exit}"); Say("    " + q.Text.Split('\n').FirstOrDefault(l => l.StartsWith("history:") || l.StartsWith("No suite"))?.TrimEnd());
    }
    var none = w.Tool(World.Gh(7), "history", "gate", w.Data("both"), "--history", w.Ledger, "--suite", "Nobody.Tests"); Say($"  both: gate --suite Nobody: exit {none.Exit}");
});

// 14. one project sharded into two jobs, each with a SuiteName of its own (what SuiteName's own documentation gives as a reason to set it)
Case("shard-names", w =>
{
    Feature Half(int shard) => World.F("Validation Tests", Enumerable.Range(shard * 2 - 1, 2).Select(i => { var s = w.S("v" + i, $"Rejects invalid input [field: f{i}]", false, 100 + i, "Orders API", "/f" + i); s.OutlineId = "Rejects invalid input"; s.ExampleValues = new Dictionary<string, string> { ["field"] = "f" + i }; return s; }).ToArray());
    w.Run("Orders.Tests (shard 1)", w.Dir("r1", "s1"), 1, World.Gh(1), [Half(1)]); w.Run("Orders.Tests (shard 2)", w.Dir("r1", "s2"), 1, World.Gh(1), [Half(2)]);
    w.Merge("m", World.Gh(1), w.Dir("r1"));
    Say(w.Rows(w.Data("m"))); Say("  " + PageText.Tables(File.ReadAllText(Path.Combine(w.Out("m"), "merged.html")))); Say(w.Diagnostics(w.Data("m")));
});

// 15. off CI, the merge imported after each run appended its own line
Case("local-import", w =>
{
    void Own(ReportConfigurationOptions o) => o.WriteHistoryLedger = null;
    for (var n = 1; n <= 7; n++) { w.Run(A, w.Dir("r" + n, "orders"), n, World.Local, [Orders(w, n, n == 7)], Own); w.Run(B, w.Dir("r" + n, "payments"), n, World.Local, [Payments(w, n, false)], Own, seconds: 5); }
    w.Merge("m", World.Local, w.Dir("r7"));
    var before = File.ReadLines(w.Ledger).Count(l => l.Contains("\"t\":\"run\""));
    var i = w.Tool(World.Local, "history", "import", w.Data("m"), "--history", w.Ledger); Lines(i.Text, 3);
    Say($"  run lines before {before}, after {File.ReadLines(w.Ledger).Count(l => l.Contains("\"t\":\"run\""))}");
    var own = w.Run(A, w.Dir("r8", "orders"), 8, World.Local, [Orders(w, 8, true)], Own); Say("  Orders' next own report: " + own);
});

// 16. a suite that ran before and is not in this merge
Case("suite-missing", w =>
{
    for (var n = 1; n <= 7; n++) { w.Run(A, w.Dir("r" + n, "orders"), n, World.Gh(n), [Orders(w, n, false)]); w.Run(B, w.Dir("r" + n, "payments"), n, World.Gh(n), [Payments(w, n, false)]); w.Run("Third.Tests", w.Dir("r" + n, "third"), n, World.Gh(n), [World.F("Third", w.S("t1", "Third", false, 900 + n, "Third API"))]); if (n < 7) w.Record(World.Gh(n), w.Dir("r" + n)); }
    var m = w.Merge("m", World.Gh(7), w.Dir("r7", "orders"), w.Dir("r7", "third"));
    Say("  the merge without Payments: " + m.History); Say("  gate: " + w.Gate(World.Gh(7), w.Data("m")));
    var q = w.Tool(World.Gh(7), "query", "history", w.Data("m"), "--history", w.Ledger); Lines(q.Text, 10);
});

// 17. every file of one merge, against its data file: ids, addresses, order; three suites, one of them unnamed, names that interleave and differ in case
Case("agree", w =>
{
    Feature Outline(string p, string service) => World.F("Validation Tests", new[] { "a", "b" }.Select((v, i) => { var s = w.S($"{p}v{i}", $"Rejects [field: {v}]", p == "o" && i == 1, 100 + i, service, "/" + v); s.OutlineId = "Rejects"; s.ExampleValues = new Dictionary<string, string> { ["field"] = v }; return s; }).ToArray());
    Feature[] Of(string p, string service, bool fails) => [World.F("Order API", w.S(p + "1", "Handles", fails, 1000, service), Skipped(w, p + "2", "Returns 200")), World.F("Order api", w.S(p + "3", "Handles", false, 1100, service)), World.F("Zed " + p, w.S(p + "4", "Only here", fails, 900, service)), Outline(p, service)];
    void Runs(int n, bool last) { w.Run(A, w.Dir("r" + n, "orders"), n, World.Gh(n), Of("o", "Orders API", last)); w.Run(B, w.Dir("r" + n, "payments"), n, World.Gh(n), Of("p", "Payments API", false)); w.Run(null, w.Dir("r" + n, "third"), n, World.Gh(n), Of("t", "Third API", last)); }
    for (var n = 1; n <= 6; n++) { Runs(n, false); w.Record(World.Gh(n), w.Dir("r" + n)); }
    Runs(7, true);
    var own = new[] { "orders", "payments", "third" }.SelectMany(p => w.Ids(w.Dir("r7", p, "TestRunReport.json"))).ToHashSet();
    foreach (var (name, inputs) in new[] { ("a", new[] { "orders", "payments", "third" }), ("b", new[] { "third", "payments", "orders" }) })
    {
        var m = w.Merge(name, World.Gh(7), inputs.Select(i => w.Dir("r7", i)).ToArray());
        using var index = Kronikol.Query.ReportScanner.Scan(w.Data(name));
        var ids = index.Scenarios.Select(s => s.StableId).ToArray();
        Say($"  {name}: {m.History}");
        Say($"  {name}: {ids.Length} scenarios, {ids.Distinct().Count()} ids, all of them the projects' own: {ids.All(own.Contains) && own.Count == ids.Distinct().Count()}");
        Say("     order: " + string.Join(" ", index.Scenarios.Select(s => s.Address + ":" + s.StableId[..4])));
        var html = PageText.Decode(File.ReadAllText(Path.Combine(w.Out(name), "merged.html")));
        var inPage = Regex.Matches(html, "data-(?:stable-id|sid)=\"([0-9a-f]{16})").Select(x => x.Groups[1].Value).ToHashSet();
        Say($"     page ids not in the data file: {inPage.Except(ids).Count()}, data file ids not in the page: {ids.Except(inPage).Count()}");
        var labs = Path.Combine(w.Out(name), "merged.labs.html"); if (File.Exists(labs)) { var l = Regex.Matches(File.ReadAllText(labs), "#sid-([0-9a-f]{16})").Select(x => x.Groups[1].Value).ToHashSet(); Say($"     labs ids not in the data file: {l.Except(ids).Count()}, not in labs: {ids.Except(l).Count()}"); }
        var wrong = 0; var failures = 0;
        foreach (var line in File.ReadLines(Path.Combine(w.Out(name), "Failures.jsonl")).Where(l => l.Contains("\"kind\":\"failure\"")))
        {
            using var d = System.Text.Json.JsonDocument.Parse(line); failures++;
            var at = d.RootElement.GetProperty("address").GetString()!; var id = d.RootElement.GetProperty("stableId").GetString();
            if (index.Scenarios[int.Parse(at[1..])].StableId != id) wrong++;
        }
        Say($"     Failures.jsonl: {failures} failures, {wrong} at an address that is another scenario's");
        var q = w.Tool(World.Gh(7), "query", "history", w.Data(name), "--history", w.Ledger); Lines(q.Text, 22);
    }
    foreach (var (name, inputs) in new[] { ("again1", new[] { w.Data("a"), w.Dir("r7") }), ("again2", new[] { w.Dir("r7"), w.Data("a") }) })
    { w.Merge(name, World.Gh(7), inputs); Say($"  the merge beside its shards, {name}: {w.Ids(w.Data(name)).Length} scenarios, same order {w.Ids(w.Data(name)).SequenceEqual(w.Ids(w.Data("a")))}"); }
});

var wanted = args.Length > 0 ? args : cases.Select(c => c.Name).ToArray();
foreach (var (name, go) in cases.Where(c => wanted.Contains(c.Name)))
{
    Say($"== {name}");
    using var w = new World();
    try { go(w); } catch (Exception e) { Say("  THREW " + e); }
    Say();
}
