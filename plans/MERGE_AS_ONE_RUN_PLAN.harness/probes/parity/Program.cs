// Which report options survive a merge? One option at a time: the run's own page with it and without it, then the same shard merged
//   cli: MergeableReportRenderer.Render(merged, path, options: new ReportConfigurationOptions())   (what `kronikol merge` calls)
//   lib: MergeableReportRenderer.Render(merged, path, options: the run's own options)
// parity <part> <parts> <outdir>
using System.Diagnostics;
using System.Net;
using System.Reflection;
using System.Text.RegularExpressions;
using Kronikol;
using Kronikol.ComponentDiagram;
using Kronikol.Constants;
using Kronikol.InternalFlow;
using Kronikol.Reports;
using Kronikol.Reports.Merge;
using Kronikol.Tracking;

var part = int.Parse(args[0]); var parts = int.Parse(args[1]); var root = Path.GetFullPath(args[2]);
Directory.CreateDirectory(root);
var hashOnly = args.Contains("hash");
var only = args.FirstOrDefault(a => a.StartsWith("only=")) is { } o0 ? new Regex(o0[5..]) : null;
Environment.SetEnvironmentVariable("GITHUB_ACTIONS", null); Environment.SetEnvironmentVariable("CI", null); Environment.SetEnvironmentVariable("TF_BUILD", null);
var stdout = Console.Out; Console.SetOut(TextWriter.Null);
var start = new DateTime(2026, 12, 27, 10, 0, 0, DateTimeKind.Utc);

using var source = new ActivitySource("Parity");
using var listener = new ActivityListener { ShouldListenTo = s => s.Name == "Parity", Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded };
ActivitySource.AddActivityListener(listener);

var n = 0;
var noiseSet = new HashSet<string>();
Guid G() { var b = new byte[16]; BitConverter.TryWriteBytes(b, ++n); b[15] = 7; return new Guid(b); }
Activity Span(string name, ActivityContext parent, int at, int ms)
{
    var a = source.StartActivity(name, ActivityKind.Internal, parent)!;
    a.SetStartTime(start.AddMilliseconds(at)); a.SetEndTime(start.AddMilliseconds(at + ms)); a.Stop();
    return a;
}
var trace = ActivityTraceId.CreateFromString("0af7651916cd43dd8448eb211c80319c".AsSpan());
var root1 = new ActivityContext(trace, ActivitySpanId.CreateFromString("b7ad6b7169203331".AsSpan()), ActivityTraceFlags.Recorded);

void Call(string test, string caller, string service, object method, string uri, object? code, string? body, int at, string? category = null, bool spans = false, TestPhase phase = TestPhase.Action)
{
    var t = G(); var p = G();
    OneOf<HttpMethod, string> m = method is HttpMethod h ? h : (string)method;
    (string, string?)[] headers = [("Content-Type", "application/json"), ("X-Correlation-Id", "abc")];
    var request = new RequestResponseLog(test, test, m, body, new Uri(uri), headers, service, caller, RequestResponseType.Request, t, p, false, DependencyCategory: category)
        { Timestamp = start.AddMilliseconds(at), Phase = phase, ActivityTraceId = spans ? trace.ToString() : null, ActivitySpanId = spans ? "b7ad6b7169203331" : null };
    RequestResponseLogger.Log(request);
    OneOf<HttpStatusCode, string>? s = code is HttpStatusCode c ? c : code is string text ? text : null;
    RequestResponseLogger.Log(new RequestResponseLog(test, test, m, body, new Uri(uri), headers, service, caller, RequestResponseType.Response, t, p, false, StatusCode: s, DependencyCategory: category)
        { Timestamp = start.AddMilliseconds(at + 30), Phase = phase });
}

Feature[] Model()
{
    RequestResponseLogger.Clear(); DefaultDiagramsFetcher.Reset(); InternalFlowSpanStore.Clear(); n = 0;
    InternalFlowSpanStore.Add(Span("SELECT orders", root1, 5, 6)); InternalFlowSpanStore.Add(Span("Publish order", root1, 14, 4));
    const string json = "{\"orderId\":1,\"customer\":{\"name\":\"Ada\",\"tier\":\"gold\"},\"lines\":[{\"sku\":\"a\",\"qty\":2}]}";
    Call("t-create", "Caller", "Orders", HttpMethod.Post, "http://orders/orders", HttpStatusCode.Created, json, 0, spans: true, phase: TestPhase.Setup);
    Call("t-create", "Orders", "Orders DB", "Insert", "sql://orders-db/orders", "OK", null, 40, DependencyCategories.SqlServer);
    Call("t-create", "Orders", "Telemetry", HttpMethod.Post, "http://telemetry/v1", HttpStatusCode.OK, null, 80);
    Call("t-create", "Orders", "Stock", HttpMethod.Get, "http://stock/stock/1", HttpStatusCode.OK, json, 120);
    Call("t-create", "Orders", "Stock", HttpMethod.Get, "http://stock/stock/1", HttpStatusCode.OK, json, 160);
    foreach (var row in new[] { "a", "b" }) Call("t-row-" + row, "Caller", "Orders", HttpMethod.Get, "http://orders/orders/" + row, HttpStatusCode.OK, json, 200);
    Call("t-fails", "Caller", "Orders", HttpMethod.Get, "http://orders/orders/404", HttpStatusCode.InternalServerError, json, 260);
    Call("unknown", "Orders", "Stock", HttpMethod.Get, "http://stock/warmup/77", HttpStatusCode.OK, null, 300);
    ScenarioStep St(string k, string x, ExecutionResult r = ExecutionResult.Passed, params ScenarioStep[] sub) => new() { Keyword = k, Text = x, Status = r, Duration = TimeSpan.FromMilliseconds(3), SubSteps = sub.Length > 0 ? sub : null };
    Scenario Row(string id, string v) => new() { Id = "t-row-" + id, DisplayName = $"Reads an order (orderKey: {v}, api_version: 2)", Result = ExecutionResult.Passed, Duration = TimeSpan.FromMilliseconds(20), OutlineId = "Reads an order",
        ExampleValues = new() { ["orderKey"] = v, ["api_version"] = "2" }, Steps = [St("Given", "an order " + v), St("When", "it is read")] };
    return
    [
        new Feature { DisplayName = "Orders API", Tags = ["orders"], Scenarios =
        [
            new Scenario { Id = "t-create", DisplayName = "Creates an order in postgresql", IsHappyPath = true, Result = ExecutionResult.Passed, Duration = TimeSpan.FromMilliseconds(200), Tags = ["smoke"],
                BackgroundSteps = [St("Given", "a clean database")],
                Steps = [St("Given", "a customer"), St("Given", "a basket"), St("When", "the order is placed", ExecutionResult.Passed, St("When", "the client posts it")), St("Then", "it is created")] },
            Row("a", "a"), Row("b", "b"),
            new Scenario { Id = "t-fails", DisplayName = "Refuses a missing order", Result = ExecutionResult.Failed, Duration = TimeSpan.FromMilliseconds(30), ErrorMessage = "Expected 404 but got 500", ErrorStackTrace = "at X()",
                BackgroundSteps = [St("Given", "a clean database")], Steps = [St("When", "it is read"), St("Then", "404 comes back", ExecutionResult.Failed)] },
            new Scenario { Id = "t-silent", DisplayName = "Validates in memory", Result = ExecutionResult.Passed, Duration = TimeSpan.FromMilliseconds(2), Steps = [St("Then", "nothing is called")] },
        ] }
    ];
}

ReportConfigurationOptions Base(string dir) => new()
{
    ReportsFolderPath = dir, SuiteName = "Parity", GenerateMergeableData = true, CompressTestRunReport = false, WriteHistoryLedger = false, GenerateHistoryFragment = false,
    GenerateSpecificationsReport = false, GenerateSpecificationsData = false, WriteQueryScript = false, WriteAgentInstructions = false, GenerateServiceCard = false, WriteRunSummaryToConsole = false,
    GenerateFailuresDigest = false, GenerateLabsReport = false, InternalFlowSpanGranularity = InternalFlowSpanGranularity.Full, HistoryRunId = "r1", KeepRuns = 0, ComponentDiagramOptions = new(),
};

(string Run, string Cli, string Lib) Measure(string name, Action<ReportConfigurationOptions> apply)
{
    var dir = Path.Combine(root, "w");   // one folder for every option: a diagnostic names it on the page
    if (Directory.Exists(dir)) Directory.Delete(dir, true);
    var options = Base(Path.Combine(dir, "run")); apply(options);
    ReportGenerator.CreateStandardReportsWithDiagrams(Model(), start, start.AddSeconds(2), options);
    var run = HtmlReportFile.ReadPlain(Path.Combine(dir, "run", options.HtmlTestRunReportFileName + ".html"));
    var shard = Path.Combine(dir, "run", options.HtmlTestRunReportFileName + (options.CompressTestRunReport ? ".krkl" : ".json"));
    var cli = HtmlReportFile.ReadPlain(MergeableReportRenderer.Render(MergeableReportRenderer.MergeFiles([shard]), Path.Combine(dir, "cli", "TestRunReport.html"), options: new ReportConfigurationOptions()));
    var again = Base(Path.Combine(dir, "run")); apply(again);
    var lib = HtmlReportFile.ReadPlain(MergeableReportRenderer.Render(MergeableReportRenderer.MergeFiles([shard]), Path.Combine(dir, "lib", "TestRunReport.html"), options: again));
        return (run, cli, lib);
}

// every diagram's source, decoded, stands for the one element that holds them all compressed
string Unpacked(string html) => Regex.Replace(html, "<script id=\"puml-data\" type=\"application/json\">(.*?)</script>", m =>
{
    var text = new System.Text.StringBuilder();
    foreach (var e in System.Text.Json.JsonDocument.Parse(m.Groups[1].Value).RootElement.EnumerateObject().Where(e => e.Value.ValueKind == System.Text.Json.JsonValueKind.String))
    {
        using var zip = new System.IO.Compression.GZipStream(new MemoryStream(Convert.FromBase64String(e.Value.GetString()!)), System.IO.Compression.CompressionMode.Decompress);
        foreach (var line in new StreamReader(zip).ReadToEnd().Split('\n')) text.Append('\n').Append(e.Name).Append(": ").Append(line.Replace("<", "&lt;"));
    }
    return text.Append('\n').ToString();
}, RegexOptions.Singleline);
Dictionary<string, int> Tokens(string html) => Regex.Split(Unpacked(html), @"(?=<)|\n").Select(t => t.Trim()).Where(t => t.Length > 0).GroupBy(t => t).ToDictionary(g => g.Key, g => g.Count());
Dictionary<string, int> Minus(Dictionary<string, int> a, Dictionary<string, int> b) => a.Select(e => (e.Key, Left: e.Value - b.GetValueOrDefault(e.Key))).Where(e => e.Left > 0).ToDictionary(e => e.Key, e => e.Left);
int Shared(Dictionary<string, int> a, Dictionary<string, int> b) => a.Sum(e => Math.Min(e.Value, b.GetValueOrDefault(e.Key)));

Dictionary<string, int> Quiet(Dictionary<string, int> d) => d.Where(e => !noiseSet.Contains(Masked2(e.Key))).ToDictionary(e => e.Key, e => e.Value);
string Masked2(string t) => Regex.Replace(t, @"[0-9A-Za-z+/=_-]{60,}", "<long>");
var toggles = new (string, Action<ReportToggleDefaults>)[]
{
    ("Details", t => t.Details = ReportDetailsState.Collapsed), ("TruncateLines", t => t.TruncateLines = Enum.GetValues<TruncateLineCount>().Last()), ("HeadersShown", t => t.HeadersShown = true),
    ("AssertionsShown", t => t.AssertionsShown = false), ("StepsShown", t => t.StepsShown = false), ("DatabasesShown", t => t.DatabasesShown = false), ("EventsShown", t => t.EventsShown = false),
    ("SetupShown", t => t.SetupShown = false), ("NotePayloadFormat", t => t.NotePayloadFormat = NotePayloadFormat.Json), ("NoteWidth", t => t.NoteWidth = Enum.GetValues<NoteWidthMode>().Last()),
    ("FeaturesExpanded", t => t.FeaturesExpanded = true), ("ScenariosExpanded", t => t.ScenariosExpanded = true), ("DiagramTab", t => t.DiagramTab = Enum.GetValues<DiagramTabKind>().Last()),
    ("ScenarioTimelineVisible", t => t.ScenarioTimelineVisible = true), ("ComponentDiagramVisible", t => t.ComponentDiagramVisible = true), ("DependencyFilterMode", t => t.DependencyFilterMode = FilterCombinationMode.And),
    ("TagFilterMode", t => t.TagFilterMode = FilterCombinationMode.And), ("FeaturesSummaryOpen", t => t.FeaturesSummaryOpen = true), ("FailureClustersOpen", t => t.FailureClustersOpen = false),
    ("StepsSectionOpen", t => t.StepsSectionOpen = false), ("DiagramsSectionOpen", t => t.DiagramsSectionOpen = false), ("DiagnosticsOpen", t => t.DiagnosticsOpen = false), ("RulesOpen", t => t.RulesOpen = false),
    ("BackgroundStepsOpen", t => t.BackgroundStepsOpen = true), ("RawPlantUmlOpen", t => t.RawPlantUmlOpen = true), ("ParameterTableView", t => t.ParameterTableView = Enum.GetValues<ParameterTableView>().Last()),
    ("InternalFlowTab", t => t.InternalFlowTab = Enum.GetValues<InternalFlowTab>().Last()),
};
#pragma warning disable CS0618
var list = new List<(string Name, Action<ReportConfigurationOptions> Apply)>
{
    ("ComponentDiagramOptions.Title", o => o.ComponentDiagramOptions!.Title = "Orders architecture"),
    ("ComponentDiagramOptions.EmbedInTestRunReport", o => o.ComponentDiagramOptions!.EmbedInTestRunReport = false),
    ("ComponentDiagramOptions.ParticipantFilter", o => o.ComponentDiagramOptions!.ParticipantFilter = p => p != "Telemetry"),
    ("ComponentDiagramOptions.RelationshipLabelFormatter", o => o.ComponentDiagramOptions!.RelationshipLabelFormatter = r => "calls " + r.Service),
    ("ComponentDiagramOptions.ArrowColorMode", o => o.ComponentDiagramOptions!.ArrowColorMode = ArrowColorMode.Performance),
    ("ComponentDiagramOptions.DependencyColors", o => o.ComponentDiagramOptions!.DependencyColors = new() { ["SqlServer"] = "#123456" }),
    ("ComponentDiagramOptions.PlantUmlTheme", o => o.ComponentDiagramOptions!.PlantUmlTheme = "plain"),
    ("GenerateComponentDiagram", o => o.GenerateComponentDiagram = false),
    ("RequestResponsePostProcessor", o => o.RequestResponsePostProcessor = s => s.Replace("gold", "GOLD")), ("RequestResponseMidProcessor", o => o.RequestResponseMidProcessor = s => s.Replace("gold", "GOLD")),
    ("TestRunReportTitle", o => o.TestRunReportTitle = "Orders tests"), ("FixedNameForReceivingService", o => { o.ComponentDiagramOptions!.Title = ""; o.FixedNameForReceivingService = "Orders"; }),
    ("SuiteName", o => o.SuiteName = "Other.Suite"), ("ServiceId", o => o.ServiceId = "orders"), ("Parties", o => o.Parties.Add(new("Stock") { Kind = Kronikol.Parties.PartyKind.Double })),
    ("ExcludedHeaders", o => o.ExcludedHeaders = ["X-Correlation-Id"]), ("SeparateSetup", o => o.SeparateSetup = true), ("HighlightSetup", o => o.HighlightSetup = false), ("SetupHighlightColor", o => o.SetupHighlightColor = "#ABCDEF"),
    ("LazyLoadDiagramImages", o => o.LazyLoadDiagramImages = false), ("FullSearchIndex", o => o.FullSearchIndex = false), ("FocusEmphasis", o => o.FocusEmphasis = Enum.GetValues<FocusEmphasis>().Last()),
    ("FocusDeEmphasis", o => o.FocusDeEmphasis = Enum.GetValues<FocusDeEmphasis>().Last()), ("PlantUmlTheme", o => o.PlantUmlTheme = "plain"),
    ("BrowserRenderWorkers", o => o.BrowserRenderWorkers = 1), ("BrowserRenderCacheMegabytes", o => o.BrowserRenderCacheMegabytes = 7), ("BrowserFragmentMaxHeight", o => o.BrowserFragmentMaxHeight = 1234), ("PayloadScrollLines", o => o.PayloadScrollLines = 12),
    ("InternalFlowTracking", o => o.InternalFlowTracking = false), ("InternalFlowDisplay", o => o.InternalFlowDisplay = Enum.GetValues<InternalFlowDisplay>().Last()), ("InternalFlowTrigger", o => o.InternalFlowTrigger = Enum.GetValues<InternalFlowTrigger>().Last()),
    ("InternalFlowDiagramStyle", o => o.InternalFlowDiagramStyle = Enum.GetValues<InternalFlowDiagramStyle>().Last()), ("InternalFlowSpanGranularity", o => o.InternalFlowSpanGranularity = InternalFlowSpanGranularity.AutoInstrumentation),
    ("InternalFlowNoDataBehavior", o => o.InternalFlowNoDataBehavior = InternalFlowNoDataBehavior.ShowMessage), ("InternalFlowHasDataBehavior", o => o.InternalFlowHasDataBehavior = InternalFlowHasDataBehavior.ShowLink),
    ("InternalFlowShowFlameChart", o => o.InternalFlowShowFlameChart = false), ("InternalFlowFlameChartPosition", o => o.InternalFlowFlameChartPosition = Enum.GetValues<InternalFlowFlameChartPosition>().Last()),
    ("InternalFlowPopupCustomStyleSheet", o => o.InternalFlowPopupCustomStyleSheet = ".iflow-popup{color:#010203}"), ("WholeTestFlowVisualization", o => o.WholeTestFlowVisualization = WholeTestFlowVisualization.None),
    ("TestRunReportShowStepNumbers", o => o.TestRunReportShowStepNumbers = true), ("CustomCss", o => o.CustomCss = ".probe{color:#010203}"), ("CustomFaviconBase64", o => o.CustomFaviconBase64 = "UFJPQkU="), ("CustomLogoHtml", o => o.CustomLogoHtml = "<b>LOGO-PROBE</b>"),
    ("RenderCollapsedSubStepsOnExpand", o => o.RenderCollapsedSubStepsOnExpand = false), ("ShowReportDiagnosticsSection", o => o.ShowReportDiagnosticsSection = false),
    ("InlineBackgroundSteps", o => o.InlineBackgroundSteps = true), ("SeparateBackgroundSteps", o => o.SeparateBackgroundSteps = true), ("CollapseRepeatedStepKeywords", o => o.CollapseRepeatedStepKeywords = false),
    ("GroupParameterizedTests", o => o.GroupParameterizedTests = false), ("SequenceDiagramArrowColors", o => o.SequenceDiagramArrowColors = false), ("SequenceDiagramParticipantColors", o => o.SequenceDiagramParticipantColors = true),
    ("CollapseConsecutiveIdenticalCalls", o => o.CollapseConsecutiveIdenticalCalls = true), ("MaxArrowsPerDiagram", o => o.MaxArrowsPerDiagram = 1), ("ShowNoInteractionsMarker", o => o.ShowNoInteractionsMarker = false),
    ("DependencyColors", o => o.DependencyColors = new() { ["SqlServer"] = "#123456" }), ("ServiceTypeOverrides", o => o.ServiceTypeOverrides = new() { ["Stock"] = "Redis" }), ("NotePayloadFormat", o => o.NotePayloadFormat = NotePayloadFormat.Json),
    ("DiagramNoteWrapWidth", o => o.DiagramNoteWrapWidth = 300), ("MaxParameterColumns", o => o.MaxParameterColumns = 1), ("TitleizeParameterNames", o => o.TitleizeParameterNames = false), ("CapitaliseStepText", o => o.CapitaliseStepText = false),
    ("CapitaliseTitles", o => o.CapitaliseTitles = false), ("TitleWords", o => o.TitleWords = ["PostgreSQL", "APIVersion"]), ("HistoryShapeTemplates", o => o.HistoryShapeTemplates.Add(new(@"/warmup/\d+", "/warmup/{n}"))),
};
#pragma warning restore CS0618
list.AddRange(toggles.Select(t => ("TestRunReportToggleDefaults." + t.Item1, (Action<ReportConfigurationOptions>)(o => t.Item2(o.TestRunReportToggleDefaults)))));

if (only is not null) list = list.Where(x => only.IsMatch(x.Name)).ToList();
if (args.Contains("filterOnly"))
{
    // #153's own claim: a filter given to the merge alone gives what the same filter gives a run
    string Tab(string html)
    {
        var at = html.IndexOf("id=\"component-diagram\"", StringComparison.Ordinal);
        if (at < 0) return "no Components tab";
        var model = Regex.Match(html, "<script id=\"component-diagram-model\" type=\"application/json\">(.*?)</script>", RegexOptions.Singleline).Groups[1].Value;
        var root0 = System.Text.Json.JsonDocument.Parse(model).RootElement;
        return $"{root0.GetProperty("components").GetArrayLength()} components, {root0.GetProperty("connections").GetArrayLength()} connections, Filtered control {(html.IndexOf("aria-label=\"Show\"", at, StringComparison.Ordinal) > 0 ? "yes" : "no")}";
    }
    Func<string, bool> keep = p => p != "Telemetry";
    string Page(Func<string, bool>? runs, Func<string, bool>? merges, bool merge)
    {
        var dir = Path.Combine(root, "f"); if (Directory.Exists(dir)) Directory.Delete(dir, true);
        var options = Base(Path.Combine(dir, "run")); options.ComponentDiagramOptions!.ParticipantFilter = runs;
        ReportGenerator.CreateStandardReportsWithDiagrams(Model(), start, start.AddSeconds(2), options);
        if (!merge) return HtmlReportFile.ReadPlain(Path.Combine(dir, "run", "TestRunReport.html"));
        var given = Base(Path.Combine(dir, "run")); given.ComponentDiagramOptions!.ParticipantFilter = merges;
        return HtmlReportFile.ReadPlain(MergeableReportRenderer.Render(MergeableReportRenderer.MergeFiles([Path.Combine(dir, "run", "TestRunReport.json")]), Path.Combine(dir, "lib", "TestRunReport.html"), options: given));
    }
    stdout.WriteLine("a run without a filter             : " + Tab(Page(null, null, false)));
    stdout.WriteLine("a run with the filter              : " + Tab(Page(keep, null, false)));
    stdout.WriteLine("Render, no filter anywhere         : " + Tab(Page(null, null, true)));
    stdout.WriteLine("Render given the filter            : " + Tab(Page(null, keep, true)));
    stdout.WriteLine("Render of a run that had the filter: " + Tab(Page(keep, null, true)));
    return;
}
if (hashOnly)
{
    list.Insert(0, ("(defaults)", _ => { }));
    // the run's own two pages under each option, hashed without the build's own version
    string Hash(string file) => !File.Exists(file) ? "none" : Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(
        Regex.Replace(HtmlReportFile.ReadPlain(file), "<meta name=\"generator\"[^>]*>", ""))))[..16];
    for (var i = part; i < list.Count; i += parts)
    {
        var dir = Path.Combine(root, "w");
        if (Directory.Exists(dir)) Directory.Delete(dir, true);
        var options = Base(Path.Combine(dir, "run")); options.GenerateSpecificationsReport = true;
        // a failure blanks the Specifications page: no scenario fails here
        list[i].Apply(options);
        var model = Model(); foreach (var f in model) foreach (var sc in f.Scenarios) { sc.Result = ExecutionResult.Passed; sc.ErrorMessage = null; }
        ReportGenerator.CreateStandardReportsWithDiagrams(model, start, start.AddSeconds(2), options);
        stdout.WriteLine($"{list[i].Name}\t{Hash(Path.Combine(dir, "run", "TestRunReport.html"))}\t{Hash(Path.Combine(dir, "run", "Specifications.html"))}");
    }
    return;
}
var zero = Measure("(defaults)", _ => { });
var (run0, cli0, lib0) = (Tokens(zero.Run), Tokens(zero.Cli), Tokens(zero.Lib));
string Masked(string t) => Regex.Replace(t, @"[0-9A-Za-z+/=_-]{60,}", "<long>");
var other = Measure("(defaults again)", _ => { });
var noise = Minus(run0, Tokens(other.Run)).Keys.Concat(Minus(Tokens(other.Run), run0).Keys).Select(Masked).ToHashSet();
noiseSet = noise;
if (part == 0) foreach (var t in noise) stdout.WriteLine($"#noise\t{t[..Math.Min(300, t.Length)]}");
for (var i = part; i < list.Count; i += parts)
{
    var (name, apply) = list[i];
    try
    {
        var m = Measure(name, apply);
        var (r, c, l) = (Tokens(m.Run), Tokens(m.Cli), Tokens(m.Lib));
        var (rp, rm) = (Quiet(Minus(r, run0)), Quiet(Minus(run0, r)));
        var size = rp.Sum(e => e.Value) + rm.Sum(e => e.Value);
        string Kept(Dictionary<string, int> x, Dictionary<string, int> x0) => size == 0 ? "-" : $"{100.0 * (Shared(rp, Minus(x, x0)) + Shared(rm, Minus(x0, x))) / size:F0}%";
        stdout.WriteLine($"{name}\t{size}\t{Kept(c, cli0)}\t{Kept(l, lib0)}");
        foreach (var (t, k) in Minus(rp, Minus(l, lib0)).Take(4)) stdout.WriteLine($"#lib-lost\t{name}\t{t[..Math.Min(160, t.Length)]}");
    }
    catch (Exception e) { stdout.WriteLine($"{name}\tERROR\t{e.GetType().Name}: {e.Message}"); }
    stdout.Flush();
}
