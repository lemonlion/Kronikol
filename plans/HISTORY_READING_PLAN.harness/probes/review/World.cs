using System.Net;
using Kronikol;
using Kronikol.History;
using Kronikol.Reports;
using Kronikol.Tool;
using Kronikol.Tracking;

namespace Probe;

/// <summary>Simulated runs, records, merges and gates in ONE process: each run is written by the library's own report
/// generation under an environment of its own, and each reader is the tool's own command.</summary>
sealed class World : IDisposable
{
    public string Root { get; }
    private readonly bool _keep;

    public World(string? root = null) { _keep = root is not null; Root = root ?? Directory.CreateTempSubdirectory("kron-231-").FullName; Directory.CreateDirectory(Root); }

    public string Ledger => Path.Combine(Root, "ledger", "history.jsonl");
    private readonly List<RequestResponseLog> _calls = [];
    private DateTimeOffset _at;

    public void Dispose() { if (!_keep) try { Directory.Delete(Root, true); } catch { } }

    public string Dir(params string[] parts) => Path.Combine([Root, .. parts]);

    /// <summary>The environment of a GitHub Actions job.</summary>
    public static Func<string, string?> Gh(int run, string branch = "main", int attempt = 1, string? baseRef = null)
    {
        var env = new Dictionary<string, string>
        {
            ["GITHUB_ACTIONS"] = "true", ["GITHUB_RUN_ID"] = (1000 + run).ToString(), ["GITHUB_RUN_ATTEMPT"] = attempt.ToString(), ["GITHUB_REF_NAME"] = branch,
            ["GITHUB_SHA"] = "abc" + run, ["GITHUB_REPOSITORY"] = "x/y", ["GITHUB_SERVER_URL"] = "https://github.example", ["GITHUB_RUN_NUMBER"] = run.ToString()
        };
        if (baseRef is not null) env["GITHUB_BASE_REF"] = baseRef;
        return name => env.GetValueOrDefault(name);
    }

    public static readonly Func<string, string?> Local = _ => null;

    public static DateTime EndOf(int run) => new DateTime(2026, 12, 1, 9, 0, 0, DateTimeKind.Utc).AddHours(run);

    public Scenario S(string id, string name, bool failed = false, int ms = 1000, params string[] uris)
    {
        foreach (var uri in uris.Length == 0 ? ["http://h/" + id] : uris)
        {
            var (trace, pair) = (Guid.NewGuid(), Guid.NewGuid());
            _at = _at.AddMilliseconds(3);
            _calls.Add(new RequestResponseLog(name, id, HttpMethod.Get, null, new Uri(uri), [], "Svc", "Caller", RequestResponseType.Request, trace, pair, false) { Timestamp = _at });
            _calls.Add(new RequestResponseLog(name, id, HttpMethod.Get, null, new Uri(uri), [], "Svc", "Caller", RequestResponseType.Response, trace, pair, false, HttpStatusCode.OK) { Timestamp = _at.AddMilliseconds(1) });
        }
        return new Scenario { Id = id, DisplayName = name, Result = failed ? ExecutionResult.Failed : ExecutionResult.Passed, ErrorMessage = failed ? "boom" : null, Duration = TimeSpan.FromMilliseconds(ms) };
    }

    private static readonly System.Diagnostics.ActivitySource Source = new("Review.Flows");
    private static readonly System.Diagnostics.ActivityListener Listener = Listen();
    private static System.Diagnostics.ActivityListener Listen()
    {
        var listener = new System.Diagnostics.ActivityListener { ShouldListenTo = s => s.Name == "Review.Flows", Sample = (ref System.Diagnostics.ActivityCreationOptions<System.Diagnostics.ActivityContext> _) => System.Diagnostics.ActivitySamplingResult.AllDataAndRecorded };
        System.Diagnostics.ActivitySource.AddActivityListener(listener);
        return listener;
    }
    private static DateTimeOffset _flowAt = new(2026, 12, 1, 8, 0, 0, TimeSpan.Zero);

    /// <summary>A scenario of one call whose service recorded one span inside it: every such call shows the same flow.</summary>
    public Scenario Flow(string id, string name, bool failed = false, int ms = 1000)
    {
        _ = Listener;
        _flowAt = _flowAt.AddSeconds(5);
        var trace = System.Diagnostics.ActivityTraceId.CreateRandom();
        var pair = Guid.NewGuid();
        RequestResponseLog Call(RequestResponseType type, DateTimeOffset at) => new(name, id, HttpMethod.Get, null, new Uri("http://h/x"), [], "Svc", "Caller", type, Guid.NewGuid(), pair, false, type == RequestResponseType.Response ? HttpStatusCode.OK : null) { Timestamp = at, ActivityTraceId = trace.ToString() };
        _calls.Add(Call(RequestResponseType.Request, _flowAt));
        _calls.Add(Call(RequestResponseType.Response, _flowAt.AddMilliseconds(100)));
        System.Diagnostics.Activity.Current = null;
        var span = Source.StartActivity("SELECT orders", System.Diagnostics.ActivityKind.Internal, new System.Diagnostics.ActivityContext(trace, System.Diagnostics.ActivitySpanId.CreateRandom(), System.Diagnostics.ActivityTraceFlags.Recorded))!;
        span.SetStartTime(_flowAt.UtcDateTime.AddMilliseconds(1));
        span.SetEndTime(_flowAt.UtcDateTime.AddMilliseconds(61));
        Kronikol.InternalFlow.InternalFlowSpanStore.Add(span);
        return new Scenario { Id = id, DisplayName = name, Result = failed ? ExecutionResult.Failed : ExecutionResult.Passed, ErrorMessage = failed ? "boom" : null, Duration = TimeSpan.FromMilliseconds(ms) };
    }

    public static Feature F(string name, params Scenario[] scenarios) => new() { DisplayName = name, Scenarios = scenarios };

    /// <summary>One process of a run: writes the report and its fragment into <paramref name="folder"/>.</summary>
    public string Run(string folder, int run, Func<string, string?> env, Feature[] features, Action<ReportConfigurationOptions>? set = null, bool seesLedger = true, int minutes = 0, bool writesLedger = false)
    {
        Directory.CreateDirectory(folder);
        var options = new ReportConfigurationOptions
        {
            ReportsFolderPath = folder, PlantUmlRendering = PlantUmlRendering.BrowserJs, GenerateMergeableData = true, GenerateComponentDiagram = false,
            GenerateSpecificationsReport = false, GenerateSpecificationsData = false, GenerateTestRunReport = false, InternalFlowTracking = false,
            WriteRunSummaryToConsole = true, HistoryFilePath = seesLedger ? Ledger : null, WriteHistoryLedger = writesLedger, SuiteName = "suite",
        };
        set?.Invoke(options);
        RequestResponseLogger.Clear();
        foreach (var call in _calls) RequestResponseLogger.Log(call);
        _calls.Clear();
        DefaultDiagramsFetcher.Reset();
        RunRotation.ForgetForTests(folder);
        HistoryRunContext.ForgetAppendsForTests();
        var end = EndOf(run).AddMinutes(minutes);
        var previous = Console.Out;
        var text = new StringWriter();
        Console.SetOut(text);
        try { ReportGenerator.CreateStandardReportsWithDiagramsInEnvironment(features, end.AddSeconds(-30), end, options, null, env, historyBaseDirectory: folder); }
        finally { Console.SetOut(previous); }
        return Line(text.ToString(), "history:") ?? "(no history line)";
    }

    /// <summary>The host a run says it ran on, where this build records one (#246).</summary>
    public static void OnHost(string? host)
    {
        if (typeof(HistoryFold).Assembly.GetType("Kronikol.History.HistoryHost")?.GetField("ForTests", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)?.GetValue(null) is AsyncLocal<string?> local)
            local.Value = host;
        // The run's own name for it, without the architecture, which a data file does not say (R1).
        if (typeof(HistoryFold).Assembly.GetType("Kronikol.Reports.EarlierProcess")?.GetField("HostForTests", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)?.GetValue(null) is AsyncLocal<string?> own)
            own.Value = host is null ? null : string.Join(' ', host.Split(' ').Take(2));
    }

    /// <summary>The merged report's rows: name, result, and the verdict `query history` gives each.</summary>
    public string Rows(string name, Func<string, string?> env)
    {
        var dir = Path.GetDirectoryName(Out(name))!;
        using var index = Kronikol.Query.ReportScanner.Scan(Directory.GetFiles(dir, "merged.*").First(f => f.EndsWith(".krkl") || f.EndsWith(".json") && !f.EndsWith(".schema.json")));
        return string.Join(", ", index.Scenarios.Select(s => $"{s.Name}={s.Result[..1]}{(s.Attempt is { } a ? "@" + a : "")}"));
    }

    /// <summary>The same, whatever the merged data file's format.</summary>
    public string RowsOf(string name)
    {
        var dir = Path.GetDirectoryName(Out(name))!;
        var file = File.Exists(Path.Combine(dir, "merged.krkl")) ? Path.Combine(dir, "merged.krkl") : Path.Combine(dir, "merged.json");
        using var index = Kronikol.Query.ReportScanner.Scan(file);
        return string.Join(", ", index.Scenarios.Select(s => $"{s.Name}={s.Result[..1]}{(s.Attempt is { } a ? "@" + a : "")}"));
    }

    private static DateTimeOffset _clock = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);

    /// <summary>A clock that moves on an hour each time it is read, as runs do and one process does not.</summary>
    public static DateTimeOffset Clock() => _clock = _clock.AddHours(1);

    /// <summary>What a new process starts without.</summary>
    public static void Fresh(string folder)
    {
        RequestResponseLogger.Clear();
        DefaultDiagramsFetcher.Reset();
        RunRotation.ForgetForTests(folder);
        HistoryRunContext.ForgetAppendsForTests();
    }

    public static string? Line(string text, string starts) => text.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.StartsWith(starts, StringComparison.Ordinal));

    public string Record(Func<string, string?> env, params string[] inputs)
    {
        var (o, e) = (new StringWriter(), new StringWriter());
        var exit = HistoryCommand.Run(["record", .. inputs, "--history", Ledger], o, e, env);
        return $"exit {exit}: " + string.Join(" | ", (o + e.ToString()).Split('\n').Select(l => l.Trim()).Where(l => l.StartsWith("recorded") || l.StartsWith("duplicate") || l.StartsWith("not recorded") || l.StartsWith("Skipped")));
    }

    public string Out(string name) { var d = Dir(name); Directory.CreateDirectory(d); return Path.Combine(d, "merged.html"); }

    public (string History, string All) Merge(string name, Func<string, string?> env, params string[] inputs)
    {
        var (o, e) = (new StringWriter(), new StringWriter());
        var exit = MergeCommand.Run([.. inputs, "-o", Out(name), "--history", Ledger], o, e, env);
        var all = o + e.ToString();
        return ((exit == 0 ? "" : $"exit {exit} ") + (Line(all, "history:") ?? "(no history line)"), all);
    }

    public string Query(string verb, Func<string, string?> env, string report, params string[] more)
    {
        var (o, e) = (new StringWriter(), new StringWriter());
        var exit = Kronikol.Query.QueryCommand.Run([verb, report, .. more], o, e, env, Root);
        var all = o + e.ToString();
        return (exit == 0 ? "" : $"exit {exit} ") + (Line(all, "history:") ?? "(no history line)");
    }

    public string QueryAll(string verb, Func<string, string?> env, string report, params string[] more)
    {
        var (o, e) = (new StringWriter(), new StringWriter());
        Kronikol.Query.QueryCommand.Run([verb, report, .. more], o, e, env, Root);
        return o + e.ToString();
    }

    public string Gate(Func<string, string?> env, string report, params string[] more)
    {
        var (o, e) = (new StringWriter(), new StringWriter());
        var exit = HistoryCommand.Run(["gate", report, "--history", Ledger, "--fail-on", "new-failures,flaky,duration-regression,behaviour-change", .. more], o, e, env);
        var all = o + e.ToString();
        return $"exit {exit} {Line(all, "history:")} | {Line(all, "gate:")}" + (all.Contains("behaviour verdicts off", StringComparison.Ordinal) ? " | behaviour verdicts off" : "");
    }

    /// <summary>One scenario recorded so many times, so there is a ledger to read.</summary>
    public void Baseline(string folder, int runs)
    {
        for (var run = 1; run <= runs; run++) { Run(Dir(folder + run), run, Gh(run), [F("Orders", S("o1", "place order"))], o => o.SuiteName = "Alpha"); Record(Gh(run), Dir(folder + run)); }
    }

    public string GateAll(Func<string, string?> env, string report, params string[] more)
    {
        var (o, e) = (new StringWriter(), new StringWriter());
        HistoryCommand.Run(["gate", report, "--history", Ledger, "--fail-on", "new-failures,flaky,duration-regression,behaviour-change", .. more], o, e, env);
        return o + e.ToString();
    }

    /// <summary>The ledger's lines for the suite, one per run: id, partial, results, attempts.</summary>
    public string LedgerLines()
    {
        var read = HistoryLedgerReader.Read(Ledger, 0).Ledger!;
        return string.Join("\n", read.Suites.SelectMany(s => read.Runs(s).Select(r => $"      {r.Id,-14} {r.Suite,-8} {r.Results,-10} attempts {r.Attempts,-10} shards {r.Shards} partial {r.Partial}")));
    }

    public static void CopyAll(string from, string to)
    {
        foreach (var file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(to, Path.GetRelativePath(from, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target, true);
        }
    }

    public static void CopyOnly(string from, string to, params string[] names)
    {
        Directory.CreateDirectory(to);
        foreach (var name in names)
            if (File.Exists(Path.Combine(from, name))) File.Copy(Path.Combine(from, name), Path.Combine(to, name), true);
    }
}
