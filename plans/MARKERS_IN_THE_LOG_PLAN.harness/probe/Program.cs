// What each surface of a run says about its log (#137). Everything goes through Kronikol's public API, as an adapter's run does:
// steps through StepCollector, assertion notes through Track.That, the boundary through StartAction, calls through LogPair.
using System.Net;
using System.Text.RegularExpressions;
using Kronikol;
using Kronikol.Ingestion;
using Kronikol.Reports;
using Kronikol.Tracking;

// probe <empty folder> [surfaces|untracked|pair|cost]   (surfaces when none is named)
Console.OutputEncoding = System.Text.Encoding.UTF8;
var root = Path.GetFullPath(args[0]);
var mode = args.Length > 1 ? args[1] : "surfaces";
Directory.CreateDirectory(root);
// Every run here is written with a ledger of its own: without one it goes into the checkout's, and is compared with the last probe's.
Environment.SetEnvironmentVariable("KRONIKOL_HISTORY", "off");
Environment.SetEnvironmentVariable("KRONIKOL_KEEP_RUNS", "off");
Console.WriteLine($"Kronikol {typeof(ReportGenerator).Assembly.GetName().Version}, {mode}");
if (mode == "cost") { Cost(root); return; }

const int Tests = 6, Steps = 5, CallsPerTest = 2, Assertions = 3;
var started = DateTime.UtcNow;
var scenarios = new List<Scenario>();
for (var t = 1; t <= Tests; t++)
{
    var (id, name) = ($"3f0c{t:0000}-id", $"Order {t} is placed");
    using (TestIdentityScope.Begin(name, id))
    {
        for (var s = 1; s <= Steps; s++)
        {
            StepCollector.StartStep(id, s < 3 ? "Given" : s == 3 ? "When" : "Then", $"step {s}", null, null);
            // The last test makes no call at all: it has steps and assertions only.
            if (mode != "untracked" && t < Tests && (s == 1 || s == 3))
                for (var c = 0; c < CallsPerTest; c++)
                    RequestResponseLogger.LogPair(name, id, HttpMethod.Post, new Uri("http://orders/api/orders"), "Orders API", "Test", "{}", "{}", HttpStatusCode.OK);
            if (s == 5)
                for (var a = 0; a < Assertions; a++)
                    Track.That(() => { if (a < 0) throw new Exception(); }, $"total.Should().Be({a})");
            StepCollector.CompleteStep(id, passed: true);
        }
    }
    scenarios.Add(new Scenario { Id = id, DisplayName = name, Result = ExecutionResult.Passed, Steps = StepCollector.GetSteps(id) });
}

if (mode == "untracked") { Untracked(root, scenarios, started); return; }

// One request nobody answered, in the first test: what the unpaired list is for.
RequestResponseLogger.Log(new RequestResponseLog("Order 1 is placed", "3f0c0001-id", HttpMethod.Get, null, new Uri("http://stock/api/stock/7"), [], "Stock API", "Orders API",
    RequestResponseType.Request, Guid.NewGuid(), Guid.NewGuid(), false));
// One user action, as a kind:ui record or a UI driver logs it: one record by design.
RequestResponseLogger.Log(new RequestResponseLog("Order 1 is placed", "3f0c0001-id", "Click \"Place order\"", null, new Uri("http://web/"), [], "Web", "User",
    RequestResponseType.Request, Guid.NewGuid(), Guid.NewGuid(), false) { IsUserAction = true });
// A test that ran steps and was never enqueued, so no scenario has its id: only bars were logged under it.
StepCollector.StartStep("9999-not-enqueued", "Given", "a step", null, null);
StepCollector.CompleteStep("9999-not-enqueued", true);
// A call nobody's test made.
RequestResponseLogger.LogPair("Unknown", "unknown", HttpMethod.Get, new Uri("http://poll/"), "Queue", "Orders API", null, "", HttpStatusCode.OK);

var logs = RequestResponseLogger.RequestAndResponseLogs;
var markers = logs.Where(l => l.IsDiagramMarker).ToArray();
Console.WriteLine($"\nIN THE LOG: {logs.Length} records = {markers.Length} markers ({string.Join(", ", markers.GroupBy(m => m.MarkerKind).Select(g => $"{g.Key} {g.Count()}"))}) + "
    + $"{logs.Length - markers.Length} others, of {logs.Where(l => !l.IsDiagramMarker).Select(l => l.RequestResponseId).Distinct().Count()} calls and actions");

if (mode == "pair") { Pair(root, scenarios, logs); return; }

var folder = Path.Combine(root, "run");
var console = Capture(() => ReportGenerator.CreateStandardReportsWithDiagrams([new Feature { DisplayName = "Orders", Scenarios = [.. scenarios] }], started, DateTime.UtcNow,
    new ReportConfigurationOptions { ReportsFolderPath = folder, DiagnosticMode = true, SeparateSetup = true }));
Console.WriteLine("\nTHE CONSOLE SAYS");
foreach (var line in console.Split('\n').Where(l => l.Contains("log entries") || l.Contains("unpaired") || l.Contains("orphaned")))
    Console.WriteLine("  " + line.Trim());
Page(folder);

Console.WriteLine("\nAN INGEST OF 2 CALLS (4 lines) AND 1 TEST WITH 5 STEPS AND 1 ASSERTION");
var at = DateTimeOffset.UtcNow.AddMinutes(-1);
InteractionRecord Line(string type, string rr, double ms, int? status = null) => new()
    { Type = type, Method = "GET", Uri = "http://orders/api/orders/1", ServiceName = "Orders API", CallerName = "Web", TraceId = Guid.NewGuid().ToString(), RequestResponseId = rr,
      TestId = "i1", TestName = "Ingested test", Timestamp = at.AddMilliseconds(ms), StatusCode = status?.ToString() };
var (r1, r2) = (Guid.NewGuid().ToString(), Guid.NewGuid().ToString());
var tests = new List<TestRunRecord> { new() { Event = "start", TestId = "i1", TestName = "Ingested test", Timestamp = at } };
for (var s = 0; s < 5; s++) tests.Add(new() { Event = "step", TestId = "i1", Keyword = "Given", Text = $"step {s}", Status = "passed", Timestamp = at.AddMilliseconds(1 + s * 10) });
tests.Add(new() { Event = "assertion", TestId = "i1", Text = "total is 3", Status = "passed", Timestamp = at.AddMilliseconds(60) });
tests.Add(new() { Event = "end", TestId = "i1", Status = "passed", Timestamp = at.AddMilliseconds(100) });
IngestResult? result = null;
var ingestFolder = Path.Combine(root, "ingest");
Capture(() => result = IngestPipeline.Run(new IngestRequest
{
    Interactions = [Line("Request", r1, 5), Line("Response", r1, 8, 200), Line("Request", r2, 25), Line("Response", r2, 28, 200)],
    TestRecords = tests, Options = new ReportConfigurationOptions { ReportsFolderPath = ingestFolder, DiagnosticMode = true }
}));
Console.WriteLine($"  IngestResult.InteractionCount = {result!.InteractionCount}   (kronikol ingest prints: Replayed {result.InteractionCount} interaction record(s) into {result.ScenarioCount} scenario(s).)");

static string Capture(Action act)
{
    var (was, into) = (Console.Out, new StringWriter());
    Console.SetOut(into);
    try { act(); } finally { Console.SetOut(was); }
    return into.ToString();
}

static void Page(string folder)
{
    var html = File.ReadAllText(Path.Combine(folder, "DiagnosticReport.html"));
    var from = html.IndexOf("Request/Response Log Summary", StringComparison.Ordinal);
    var to = html.IndexOf("Activity Spans", StringComparison.Ordinal);
    Console.WriteLine("\nTHE PAGE SAYS");
    var text = html[(from - 4)..to];
    text = Regex.Replace(text, "</tr>|</h2>|</h3>|</p>|</li>|<table>", "\n");
    text = Regex.Replace(text, "</t[dh]>", " | ");
    text = WebUtility.HtmlDecode(Regex.Replace(text, "<[^>]+>", ""));
    foreach (var line in text.Split('\n').Select(l => l.TrimEnd()).Where(l => l.Trim().Length > 0))
        Console.WriteLine("  " + line);
}

// A suite whose steps are tracked and whose clients are not: nothing was captured. Does anything say so?
static void Untracked(string root, List<Scenario> scenarios, DateTime started)
{
    var folder = Path.Combine(root, "untracked");
    var said = Capture(() => ReportGenerator.CreateStandardReportsWithDiagrams([new Feature { DisplayName = "Orders", Scenarios = [.. scenarios] }], started, DateTime.UtcNow,
        new ReportConfigurationOptions { ReportsFolderPath = folder, DiagnosticMode = true }));
    Console.WriteLine($"IN THE LOG: {RequestResponseLogger.RequestAndResponseLogs.Length} records, of them calls: {RequestResponseLogger.RequestAndResponseLogs.Count(l => !l.IsDiagramMarker)}");
    foreach (var line in said.Split('\n').Where(l => l.Contains("log entries") || l.Contains("Warning", StringComparison.OrdinalIgnoreCase)))
        Console.WriteLine("  " + line.Trim());
    Page(folder);
}

// One run written twice, with its markers and without them: a file that differs reads the markers. The sequence diagrams must; what
// else does is a reader that takes a marker for something it is not.
static void Pair(string root, List<Scenario> scenarios, RequestResponseLog[] logs)
{
    var at = new DateTime(2026, 12, 27, 10, 0, 0, DateTimeKind.Utc);
    foreach (var (name, records) in new[] { ("with", logs), ("without", logs.Where(l => !l.IsDiagramMarker).ToArray()) })
    {
        RequestResponseLogger.Clear();
        foreach (var record in records) RequestResponseLogger.Log(record);
        var said = Capture(() => ReportGenerator.CreateStandardReportsWithDiagrams([new Feature { DisplayName = "Orders", Scenarios = [.. scenarios] }], at, at.AddSeconds(5),
            new ReportConfigurationOptions
            {
                ReportsFolderPath = Path.Combine(root, name), DiagnosticMode = true, SeparateSetup = true, HistoryRunId = "the-run", HistoryFilePath = Path.Combine(root, name + ".jsonl"),
                CompressTestRunReport = false, GenerateCtrfReport = true, GenerateSpecificationsMarkdown = true, GenerateComponentDiagram = true
            }));
        File.WriteAllText(Path.Combine(root, name, "console.txt"), said.Replace(Path.Combine(root, name), "REPORTS"));
    }
    var files = new[] { "with", "without" }.SelectMany(d => Directory.GetFiles(Path.Combine(root, d), "*", SearchOption.AllDirectories)
        .Select(f => Path.GetRelativePath(Path.Combine(root, d), f))).Distinct().Order(StringComparer.Ordinal).ToArray();
    foreach (var file in files)
    {
        var (a, b) = (Path.Combine(root, "with", file), Path.Combine(root, "without", file));
        if (!File.Exists(a) || !File.Exists(b)) { Console.WriteLine($"  ONE ONLY   {file}"); continue; }
        if (File.ReadAllBytes(a).AsSpan().SequenceEqual(File.ReadAllBytes(b))) { Console.WriteLine($"  same       {file}"); continue; }
        var (la, lb) = (File.ReadAllLines(a), File.ReadAllLines(b));
        var changed = la.Except(lb).Count() + lb.Except(la).Count();
        Console.WriteLine($"  DIFFERENT  {file}: {changed} line(s)");
        foreach (var line in la.Except(lb).Take(4)) Console.WriteLine($"      with     {Cut(line)}");
        foreach (var line in lb.Except(la).Take(4)) Console.WriteLine($"      without  {Cut(line)}");
    }
    static string Cut(string s) => s.Trim() is var t && t.Length > 170 ? t[..170] + "..." : t;
}

// What looking for each scenario's first call by walking the log again costs (DiagnosticReportGenerator.cs:151 at 5.35.2), on a run of the
// size of #137's third: 72,885 records, 11,493 of them markers, the tests one after another. Counted and in CPU time, as a wall clock reads
// the machine's load. The size of the suite is not in the issue: 1,400 is the reference consumer's, 5,000 the larger one of #244 and #246.
static void Cost(string root)
{
    foreach (var scenarios in new[] { 1400, 5000 })
    {
        const int records = 72885, markers = 11493;
        string Id(int i) => $"0f5e2c1a-7d1b-4a57-9a53-{i:000000000000}";
        var logs = Enumerable.Range(0, records).Select(i =>
        {
            var marker = i % 19 < 3 && i < records; // 3 of 19 is 15.8%, as 11,493 of 72,885 is
            var id = Id((int)((long)i * scenarios / records));
            return new RequestResponseLog(id, id, "", "", new Uri("http://orders/api"), [], "Orders", "Test", RequestResponseType.Request, Guid.Empty, Guid.NewGuid(), false) { IsOverrideStart = marker };
        }).ToArray();
        Feature[] features = [new() { DisplayName = "F", Scenarios = [.. Enumerable.Range(0, scenarios).Select(i => new Scenario { Id = Id(i), DisplayName = $"S{i}", Result = ExecutionResult.Passed })] }];

        long looked = 0;
        var walked = Cpu(() => features.SelectMany(f => f.Scenarios).Where(s => !logs.Any(l => { looked++; return l.TestId == s.Id && !l.IsDiagramMarker; })).ToArray());
        var once = Cpu(() =>
        {
            var ids = logs.Where(l => !l.IsDiagramMarker).Select(l => l.TestId).ToHashSet(StringComparer.Ordinal);
            return features.SelectMany(f => f.Scenarios).Where(s => !ids.Contains(s.Id)).ToArray();
        });
        Console.WriteLine($"  {records} records ({markers} markers in the issue's run), {scenarios} scenarios: walked again for each, {looked / 2:N0} records looked at, {walked:0} ms of CPU; one pass, {once:0} ms");
    }
    static double Cpu(Func<Scenario[]> act)
    {
        act();
        var before = System.Diagnostics.Process.GetCurrentProcess().TotalProcessorTime;
        act();
        return (System.Diagnostics.Process.GetCurrentProcess().TotalProcessorTime - before).TotalMilliseconds;
    }
}
