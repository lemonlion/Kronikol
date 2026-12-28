using System.Text.RegularExpressions;
using Kronikol;
using Kronikol.History;
using Kronikol.Reports;
using Probe;

Console.OutputEncoding = new System.Text.UTF8Encoding(false);
var cases = new List<(string Name, string What, Action<World> Go)>();
void Case(string name, string what, Action<World> go) => cases.Add((name, what, go));
void Say(string text = "") => Console.WriteLine(text);
const string A = "Orders.Tests", B = "Payments.Tests";

// Two projects of one repository. Each has a class of one name with a test of one name; Orders' breaks in the last run.
void TwoProjects(World w, string? a, string? b, int runs, Func<int, bool> aFails, Func<int, Func<string, string?>>? env = null)
{
    env ??= n => World.Gh(n);
    for (var n = 1; n <= runs; n++)
    {
        var last = n == runs;
        var own = w.Run(a, w.Dir("r" + n, "orders"), n, env(n), [World.F("Message Handler Tests", w.S("o1", "Handles the message", aFails(n), 1000 + n, "Orders API", "/orders"), w.S("o2", "Rejects a bad message", false, 500 + n, "Orders API", "/orders/bad"))]);
        var other = w.Run(b, w.Dir("r" + n, "payments"), n, env(n), [World.F("Message Handler Tests", w.S("p1", "Handles the message", false, 2000 + n, "Payments API", "/payments"), w.S("p2", "Retries twice", false, 700 + n, "Payments API", "/payments/retry"))], seconds: 1);
        if (last) { Say($"  Orders' own run:    {own}"); Say($"  Payments' own run:  {other}"); }
        else w.Record(env(n), w.Dir("r" + n));
    }
}

Case("names", "two suites share a feature and a scenario name; Orders breaks in the last run", w =>
{
    TwoProjects(w, A, B, 7, n => n == 7);
    var merge = w.Merge("m", World.Gh(7), w.Dir("r7"));
    Say($"  the merge:          {merge.History}");
    Say("  Orders' rows"); Say(w.Rows(w.Dir("r7", "orders", "TestRunReport.json"))); Say("  Payments' rows"); Say(w.Rows(w.Dir("r7", "payments", "TestRunReport.json")));
    Say("  the merged rows"); Say(w.Rows(w.Data("m"))); Say(w.Diagnostics(w.Data("m")));
});

Case("standing", "a test that has failed for six runs; the gate on its project and on the merge", w =>
{
    TwoProjects(w, A, B, 7, n => n >= 2);
    w.Merge("m", World.Gh(7), w.Dir("r7"));
    Say("  gate, Orders:   " + w.Gate(World.Gh(7), w.Dir("r7", "orders")));
    Say("  gate, Payments: " + w.Gate(World.Gh(7), w.Dir("r7", "payments")));
    Say("  gate, merged:   " + w.Gate(World.Gh(7), w.Data("m")));
});

Case("quarantine", "the failing test is quarantined by its id", w =>
{
    TwoProjects(w, A, B, 7, n => n == 7);
    var id = w.Ids(w.Dir("r7", "orders", "TestRunReport.json"))[0];
    var q = w.Tool(World.Gh(7), "history", "quarantine", id, "--reason", "known", "--by", "me", "--history", w.Ledger);
    Say("  " + q.Text.Trim().Split('\n')[0]);
    w.Merge("m", World.Gh(7), w.Dir("r7"));
    Say("  gate, Orders:   " + w.Gate(World.Gh(7), w.Dir("r7", "orders")));
    Say("  gate, merged:   " + w.Gate(World.Gh(7), w.Data("m")));
});

Case("remerge", "yesterday's habit: the merged file left in the folder being merged, or a merge of a merge", w =>
{
    TwoProjects(w, A, B, 1, _ => false);
    w.Merge("m", World.Gh(1), w.Dir("r1"));
    Say("  the merge's rows"); Say(w.Rows(w.Data("m")));
    w.Merge("again", World.Gh(1), w.Data("m"), w.Dir("r1"));
    Say("  merged with its own shards again"); Say(w.Rows(w.Data("again"))); Say(w.Diagnostics(w.Data("again")));
    w.Merge("same-suite", World.Gh(1), w.Dir("r1", "orders"));
    w.Merge("same-suite-again", World.Gh(1), w.Data("same-suite"), w.Dir("r1", "orders"));
    Say("  the same over one suite"); Say(w.Rows(w.Data("same-suite-again")));
});

Case("one-more", "a pipeline that ran two projects' reports through the merge gains or loses a project", w =>
{
    TwoProjects(w, A, B, 1, _ => false);
    w.Merge("both", World.Gh(1), w.Dir("r1"));
    w.Merge("orders-only", World.Gh(1), w.Dir("r1", "orders"));
    Say("  Orders merged alone"); Say(w.Rows(w.Data("orders-only"))); Say("  Orders merged with Payments"); Say(w.Rows(w.Data("both")));
    Say("  diff, yesterday both projects ran, today Orders alone:");
    var d = w.Tool(World.Gh(1), "query", "diff", w.Data("both"), w.Data("orders-only")); Say($"    exit {d.Exit}"); foreach (var l in d.Text.TrimEnd().Split('\n').Take(12)) Say("    " + l.TrimEnd());
    Say("  diff, a project's own report against the merged baseline:");
    d = w.Tool(World.Gh(1), "query", "diff", w.Data("both"), w.Dir("r1", "orders", "TestRunReport.json")); Say($"    exit {d.Exit}"); foreach (var l in d.Text.TrimEnd().Split('\n').Take(12)) Say("    " + l.TrimEnd());
});

Case("null-suites", "no suite was found for either project (#194): what the merge and the ledger make of them", w =>
{
    TwoProjects(w, null, null, 7, n => n == 7);
    Say("  recorded as: " + w.Record(World.Gh(7), w.Dir("r7")));
    var merge = w.Merge("m", World.Gh(7), w.Dir("r7"));
    Say($"  the merge:          {merge.History}");
    Say(w.Rows(w.Data("m"))); Say(w.Diagnostics(w.Data("m")));
});

Case("one-null", "one project's suite was found, the other's was not", w =>
{
    TwoProjects(w, A, null, 7, n => n == 7);
    var merge = w.Merge("m", World.Gh(7), w.Dir("r7"));
    Say($"  the merge:          {merge.History}");
    Say(w.Rows(w.Data("m"))); Say(w.Diagnostics(w.Data("m")));
});

Case("outline", "each project has a data-driven test of one name: are the rows one table?", w =>
{
    Feature Theory(string p, string service, string column, params string[] values) => World.F("Validation Tests", values.Select((v, i) =>
    {
        var s = w.S($"{p}{i}", $"Rejects invalid input [{column}: {v}]", false, 100 + i, service, "/" + v);
        s.OutlineId = "Rejects invalid input"; s.ExampleValues = new Dictionary<string, string> { [column] = v }; return s;
    }).ToArray());
    w.Run(A, w.Dir("r1", "orders"), 1, World.Gh(1), [Theory("o", "Orders API", "field", "sku", "qty")]);
    w.Run(B, w.Dir("r1", "payments"), 1, World.Gh(1), [Theory("p", "Payments API", "field", "iban", "amount")]);
    w.Merge("m", World.Gh(1), w.Dir("r1"));
    var html = File.ReadAllText(Path.Combine(w.Out("m"), "merged.html"));
    Say("  " + PageText.Tables(html));
});

Case("fields", "both projects' features carry a description, an endpoint, a source file and tags", w =>
{
    Feature Full(Feature f, string what) => f with { Description = $"What {what} does", Endpoint = $"/{what}", SourceFile = $"tests/{what}/Features/Messages.feature", Tags = [$"team-{what}", "messages"] };
    w.Run(A, w.Dir("r1", "orders"), 1, World.Gh(1), [Full(World.F("Messages", w.S("o1", "Handled")), "orders")]);
    w.Run(B, w.Dir("r1", "payments"), 1, World.Gh(1), [Full(World.F("Messages", w.S("p1", "Handled twice")), "payments")]);
    w.Merge("m", World.Gh(1), w.Dir("r1"));
    using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(w.Data("m")));
    foreach (var f in doc.RootElement.GetProperty("features").EnumerateArray())
        Say($"  feature {f.GetProperty("name")}: suite={(f.TryGetProperty("suite", out var s) ? s : "(no key)")} description={f.GetProperty("description")} endpoint={f.GetProperty("endpoint")} sourceFile={f.GetProperty("sourceFile")} tags={f.GetProperty("tags")}; scenarios "
            + string.Join(", ", f.GetProperty("scenarios").EnumerateArray().Select(x => $"{x.GetProperty("name")} {x.GetProperty("tags")}")));
});

Case("shards", "each suite in two shards, all four in one merge", w =>
{
    for (var n = 1; n <= 7; n++)
    {
        for (var shard = 1; shard <= 2; shard++)
        {
            w.Run(A, w.Dir("r" + n, "orders-" + shard), n, World.Gh(n), [World.F("Messages", w.S($"o{shard}", $"Handles kind {shard}", n == 7 && shard == 2, 1000 + n, "Orders API", "/o" + shard))]);
            w.Run(B, w.Dir("r" + n, "payments-" + shard), n, World.Gh(n), [World.F("Messages", w.S($"p{shard}", $"Handles kind {shard}", false, 2000 + n, "Payments API", "/p" + shard))]);
        }
        if (n < 7) w.Record(World.Gh(n), w.Dir("r" + n));
    }
    var merge = w.Merge("m", World.Gh(7), w.Dir("r7"));
    Say($"  the merge: {merge.History}"); Say(w.Rows(w.Data("m"))); Say(w.Diagnostics(w.Data("m")));
    Say("  recorded as:\n" + string.Join("\n", w.Record(World.Gh(7), w.Dir("r7")).Split('\n').Select(l => "    " + l)));
});

Case("import", "a merged report imported into a ledger", w =>
{
    TwoProjects(w, A, B, 2, _ => false);
    w.Merge("m", World.Gh(2), w.Dir("r2"));
    var ledger = w.Dir("other.jsonl");
    var i = w.Tool(World.Gh(2), "history", "import", w.Data("m"), "--history", ledger);
    foreach (var l in i.Text.TrimEnd().Split('\n').Take(6)) Say("  " + l.TrimEnd());
});

Case("parties", "each project stubs the other's service, and declares what its parties are", w =>
{
    void Declare(ReportConfigurationOptions o, string mine, string theirs) { o.ServiceId = mine; o.Parties.Add(new(mine) { Kind = Kronikol.Parties.PartyKind.UnderTest }); o.Parties.Add(new(theirs) { Kind = Kronikol.Parties.PartyKind.Double }); }
    w.Run(A, w.Dir("r1", "orders"), 1, World.Gh(1), [World.F("Orders", w.S("o1", "Places an order", false, 1000, "Orders API"), w.S("o2", "Takes the payment", false, 1000, "Payments API"))], o => Declare(o, "Orders API", "Payments API"));
    w.Run(B, w.Dir("r1", "payments"), 1, World.Gh(1), [World.F("Payments", w.S("p1", "Pays", false, 1000, "Payments API"), w.S("p2", "Tells the order", false, 1000, "Orders API"))], o => Declare(o, "Payments API", "Orders API"));
    w.Merge("m", World.Gh(1), w.Dir("r1"));
    Say(w.Diagnostics(w.Data("m")));
});

Case("nine", "nine projects with one class name each, seven runs; one breaks, one has failed for long, one is new and has two runs", w =>
{
    string[] services = ["Accounts", "Billing", "Catalogue", "Delivery", "Email", "Fraud", "Gateway", "Orders", "Payments"];
    for (var n = 1; n <= 7; n++)
    {
        foreach (var s in services)
        {
            if (s == "Fraud" && n < 5) continue;
            var fails = (s == "Orders" && n == 7) || (s == "Billing" && n >= 3);
            w.Run($"Shop.{s}.Api.ComponentTests", w.Dir("r" + n, s), n, World.Gh(n), [World.F("Message Handler Tests", w.S(s + "1", "Handles the message", fails, 1000 + n, s + " API", "/" + s), w.S(s + "2", "Rejects a bad message", false, 500 + n, s + " API", "/bad"))], json: false);
        }
        if (n < 7) w.Record(World.Gh(n), w.Dir("r" + n));
    }
    var merge = w.Merge("m", World.Gh(7), w.Dir("r7"));
    Say($"  the merge: {merge.History}");
    var q = w.Tool(World.Gh(7), "query", "history", w.Data("m"), "--history", w.Ledger); foreach (var l in q.Text.TrimEnd().Split('\n').Take(30)) Say("    " + l.TrimEnd());
    Say("  gate, merged: " + w.Gate(World.Gh(7), w.Data("m"), "--fail-on", "new-failures,flaky,behaviour-change"));
    if (Environment.GetEnvironmentVariable("KEEP") is { } keep) { Directory.CreateDirectory(keep); foreach (var f in Directory.GetFiles(w.Out("m"))) File.Copy(f, Path.Combine(keep, Path.GetFileName(f)), true); }
});

Case("off-ci", "both projects run and recorded on one machine, off CI", w =>
{
    TwoProjects(w, A, B, 7, n => n == 7, _ => World.Local);
    var merge = w.Merge("m", World.Local, w.Dir("r7"));
    Say($"  the merge:          {merge.History}");
});

Case("after-record", "the merge, the query and the gate after the run was recorded", w =>
{
    TwoProjects(w, A, B, 7, n => n == 7);
    w.Record(World.Gh(7), w.Dir("r7"));
    var merge = w.Merge("m", World.Gh(7), w.Dir("r7"));
    Say($"  the merge:    {merge.History}");
    Say("  gate, merged: " + w.Gate(World.Gh(7), w.Data("m"), "--fail-on", "new-failures,behaviour-change"));
    var q = w.Tool(World.Gh(7), "query", "history", w.Data("m"), "--history", w.Ledger); foreach (var l in q.Text.TrimEnd().Split('\n').Take(14)) Say("    " + l.TrimEnd());
    foreach (var suite in new[] { A, "Nobody.Tests" }) { q = w.Tool(World.Gh(7), "query", "history", w.Data("m"), "--history", w.Ledger, "--suite", suite); Say($"  --suite {suite}: exit {q.Exit}"); foreach (var l in q.Text.TrimEnd().Split('\n').Take(8)) Say("    " + l.TrimEnd()); }
});

Case("behaviour", "Payments makes another call in the last run: does the merge see the changed behaviour?", w =>
{
    for (var n = 1; n <= 7; n++)
    {
        var own = w.Run(A, w.Dir("r" + n, "orders"), n, World.Gh(n), [World.F("Messages", w.S("o1", "Handled", false, 1000 + n, "Orders API", "/orders"))]);
        var other = w.Run(B, w.Dir("r" + n, "payments"), n, World.Gh(n), [World.F("Messages", w.S("p1", "Handled", false, 2000 + n, "Payments API", n == 7 ? "/refunds" : "/payments"))]);
        if (n < 7) w.Record(World.Gh(n), w.Dir("r" + n)); else { Say($"  Orders' own run:    {own}"); Say($"  Payments' own run:  {other}"); }
    }
    Say($"  the merge:          {w.Merge("m", World.Gh(7), w.Dir("r7")).History}");
});

Case("old-merge", "a merged file 5.35.2 wrote, left beside its shards", w =>
{
    if (Environment.GetEnvironmentVariable("OLD_MERGE") is not { } folder || !Directory.Exists(folder)) { Say("  (set OLD_MERGE to a folder holding shards/ and merged.json written by 5.35.2)"); return; }
    foreach (var order in new[] { "first", "last" })
    {
        var shards = Path.Combine(folder, "shards"); var old = Path.Combine(folder, "merged.json");
        w.Merge(order, World.Gh(1), order == "first" ? [old, shards] : [shards, old]);
        Say($"  the old merge given {order}: {w.Ids(w.Data(order)).Length} scenarios"); Say(w.Diagnostics(w.Data(order)));
    }
});

Case("write-old-merge", "writes the input of old-merge into OLD_MERGE", w =>
{
    var folder = Environment.GetEnvironmentVariable("OLD_MERGE")!;
    TwoProjects(w, A, B, 1, _ => false);
    w.Merge("m", World.Gh(1), w.Dir("r1"));
    foreach (var s in new[] { "orders", "payments" }) { Directory.CreateDirectory(Path.Combine(folder, "shards", s)); File.Copy(w.Dir("r1", s, "TestRunReport.json"), Path.Combine(folder, "shards", s, "TestRunReport.json"), true); }
    File.Copy(w.Data("m"), Path.Combine(folder, "merged.json"), true);
    Say("  written");
});

Case("templates", "Orders templates its own routes, which name another word each run; Payments has no template", w =>
{
    string[] words = ["", "alpha", "beta", "gamma", "delta", "epsilon", "zeta", "eta"];
    for (var n = 1; n <= 7; n++)
    {
        var own = w.Run(A, w.Dir("r" + n, "orders"), n, World.Gh(n), [World.F("Messages", w.S("o1", "Handled", false, 1000 + n, "Orders API", "/orders/" + words[n]))], o => o.HistoryShapeTemplates.Add(new("/orders/[a-z]+", "/orders/{word}")));
        var other = w.Run(B, w.Dir("r" + n, "payments"), n, World.Gh(n), [World.F("Messages", w.S("p1", "Handled", false, 2000 + n, "Payments API", "/payments"))]);
        if (n < 7) w.Record(World.Gh(n), w.Dir("r" + n)); else { Say($"  Orders' own run:    {own}"); Say($"  Payments' own run:  {other}"); }
    }
    var merge = w.Merge("m", World.Gh(7), w.Dir("r7"));
    Say($"  the merge:          {merge.History}{(merge.Exit == 0 ? "" : " exit " + merge.Exit)}"); Say(w.Diagnostics(w.Data("m")));
});

// Runs 1 to 6 are recorded with no suite found. From run 7 each project has one (#194 alone, or SuiteName), and Orders' test fails from then on.
void Upgrade(World w, string? paymentsAfter, Func<int, bool> ordersFails)
{
    for (var n = 1; n <= 9; n++)
    {
        var own = w.Run(n <= 6 ? null : A, w.Dir("r" + n, "orders"), n, World.Gh(n), [World.F("Message Handler Tests", w.S("o1", "Handles the message", ordersFails(n), 1000 + n, "Orders API", "/orders"))]);
        var other = w.Run(n <= 6 ? null : paymentsAfter, w.Dir("r" + n, "payments"), n, World.Gh(n), [World.F("Message Handler Tests", w.S("p1", "Handles the message", false, 2000 + n, "Payments API", "/payments"))], seconds: 1);
        if (n < 9) w.Record(World.Gh(n), w.Dir("r" + n)); else { Say($"  Orders' own run 9:   {own}"); Say($"  Payments' own run 9: {other}"); }
    }
    Say($"  the merge of run 9:  {w.Merge("m", World.Gh(9), w.Dir("r9")).History}");
    var q = w.Tool(World.Gh(9), "query", "history", w.Data("m"), "--history", w.Ledger); foreach (var l in q.Text.Split('\n').Where(l => l.Contains("  broke") || l.Contains("  failing") || l.Contains("  fixed") || l.Contains("  flaky") || l.Contains("  new"))) Say("    " + l.Trim());
    Say("  gate, merged: " + w.Gate(World.Gh(9), w.Data("m")).Split('\n')[0]);
    foreach (var row in new[] { "s0", "s1" })
        Say($"  {row}: " + string.Join(" | ", w.Tool(World.Gh(9), "query", "history", w.Data("m"), row, "--history", w.Ledger).Text.Split('\n').Where(l => l.StartsWith("s") && l.Contains("sid:") || l.StartsWith("runs seen")).Select(l => l.Trim())));
}

Case("upgrade", "six runs with no suite, then a suite each; Orders fails since run 7", w => Upgrade(w, B, n => n >= 7));
Case("upgrade-mixed", "the same, but Payments still has none, and it was Orders that failed in runs 3 to 6", w => Upgrade(w, null, n => n is >= 3 and <= 6));

var wanted = args.Length > 0 ? args : cases.Select(c => c.Name).ToArray();
foreach (var (name, what, go) in cases.Where(c => wanted.Contains(c.Name)))
{
    Say($"== {name}: {what}");
    using var w = new World();
    try { go(w); } catch (Exception e) { Say("  THREW " + e); }
    Say();
}
