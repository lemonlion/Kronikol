using System.Net;
using System.Reflection;
using Kronikol;
using Kronikol.History;
using Kronikol.Reports;
using Kronikol.Tool;
using Kronikol.Tracking;

namespace Probe;

/// <summary>Simulated test projects of one repository: each run is written by the library's own report generation, in a
/// folder and under a suite of its own, and every reader is the tool's own command. Modelled on the harness of
/// HISTORY_READING_PLAN.md (#231).</summary>
sealed class World : IDisposable
{
    public string Root { get; } = Directory.CreateTempSubdirectory("kron-152-").FullName;
    public string Ledger => Path.Combine(Root, "ledger", "history.jsonl");
    private readonly List<RequestResponseLog> _calls = [];
    private DateTimeOffset _at;
    public void Dispose() { try { Directory.Delete(Root, true); } catch { } }
    public string Dir(params string[] parts) => Path.Combine([Root, .. parts]);

    public static Func<string, string?> Gh(int run, string branch = "main")
    {
        var env = new Dictionary<string, string>
        {
            ["GITHUB_ACTIONS"] = "true", ["GITHUB_RUN_ID"] = (1000 + run).ToString(), ["GITHUB_RUN_ATTEMPT"] = "1", ["GITHUB_REF_NAME"] = branch,
            ["GITHUB_SHA"] = "abc" + run, ["GITHUB_REPOSITORY"] = "x/y", ["GITHUB_SERVER_URL"] = "https://github.example", ["GITHUB_RUN_NUMBER"] = run.ToString()
        };
        return name => env.GetValueOrDefault(name);
    }
    public static readonly Func<string, string?> Local = _ => null;
    public static DateTime EndOf(int run) => new DateTime(2026, 12, 1, 9, 0, 0, DateTimeKind.Utc).AddHours(run);

    /// <summary>What the library found when it looked for the suite: null, as in a WebApplicationFactory project (#194).</summary>
    public static void SuiteProbedAs(string? value)
    {
        var lazy = typeof(RunSuite).GetField("Probed", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
        lazy.GetType().GetField("_value", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(lazy, value);
        lazy.GetType().GetField("_state", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(lazy, null);
    }

    public Scenario S(string id, string name, bool failed = false, int ms = 1000, string service = "Svc", string path = "/x")
    {
        var (trace, pair) = (Guid.NewGuid(), Guid.NewGuid());
        _at = _at.AddMilliseconds(3);
        var uri = new Uri("http://h" + path);
        _calls.Add(new RequestResponseLog(name, id, HttpMethod.Get, null, uri, [], service, "Caller", RequestResponseType.Request, trace, pair, false) { Timestamp = _at });
        _calls.Add(new RequestResponseLog(name, id, HttpMethod.Get, null, uri, [], service, "Caller", RequestResponseType.Response, trace, pair, false, HttpStatusCode.OK) { Timestamp = _at.AddMilliseconds(1) });
        return new Scenario { Id = id, DisplayName = name, Result = failed ? ExecutionResult.Failed : ExecutionResult.Passed, ErrorMessage = failed ? "boom" : null, Duration = TimeSpan.FromMilliseconds(ms) };
    }

    public static Feature F(string name, params Scenario[] scenarios) => new() { DisplayName = name, Scenarios = scenarios };

    /// <summary>One project's run into <paramref name="folder"/>; a null suite is one the library could not find.</summary>
    public string Run(string? suite, string folder, int run, Func<string, string?> env, Feature[] features, Action<ReportConfigurationOptions>? set = null, bool json = true, int seconds = 0)
    {
        Directory.CreateDirectory(folder);
        SuiteProbedAs(null);
        var options = new ReportConfigurationOptions
        {
            ReportsFolderPath = folder, PlantUmlRendering = PlantUmlRendering.BrowserJs, GenerateMergeableData = true, GenerateSpecificationsReport = false,
            GenerateSpecificationsData = false, InternalFlowTracking = false, WriteRunSummaryToConsole = true, HistoryFilePath = Ledger, WriteHistoryLedger = false,
            SuiteName = suite, CompressTestRunReport = !json, WriteQueryScript = false, GenerateServiceCard = false,
        };
        set?.Invoke(options);
        RequestResponseLogger.Clear();
        foreach (var call in _calls) RequestResponseLogger.Log(call);
        _calls.Clear();
        DefaultDiagramsFetcher.Reset();
        RunRotation.ForgetForTests(folder);
        HistoryRunContext.ForgetAppendsForTests();
        var end = EndOf(run).AddSeconds(seconds);
        var previous = Console.Out;
        var text = new StringWriter();
        Console.SetOut(text);
        try { ReportGenerator.CreateStandardReportsWithDiagramsInEnvironment(features, end.AddSeconds(-30), end, options, null, env, historyBaseDirectory: folder); }
        finally { Console.SetOut(previous); }
        return Line(text.ToString(), "history:") ?? "history: nothing changed (not printed)";
    }

    public static string? Line(string text, string starts) => text.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.StartsWith(starts, StringComparison.Ordinal));

    public (int Exit, string Text) Tool(Func<string, string?> env, params string[] args)
    {
        var (o, e) = (new StringWriter(), new StringWriter());
        var rest = args[1..];
        var exit = args[0] switch
        {
            "history" => HistoryCommand.Run(rest, o, e, env),
            "merge" => MergeCommand.Run(rest, o, e, env),
            "query" => Kronikol.Query.QueryCommand.Run(rest, o, e, env, Root),
            _ => throw new ArgumentException(args[0])
        };
        return (exit, o + e.ToString());
    }

    public string Record(Func<string, string?> env, params string[] folders) =>
        string.Join("\n", Tool(env, ["history", "record", .. folders, "--history", Ledger]).Text.Split('\n').Where(l => l.StartsWith("recorded") || l.StartsWith("duplicate")).Select(l => l.TrimEnd()));

    /// <summary>The folder a merge wrote, holding merged.html and merged.json.</summary>
    public string Out(string name) { var d = Dir("out", name); Directory.CreateDirectory(d); return d; }
    public string Data(string name) => File.Exists(Path.Combine(Out(name), "merged.krkl")) ? Path.Combine(Out(name), "merged.krkl") : Path.Combine(Out(name), "merged.json");

    public (int Exit, string Text, string History) Merge(string name, Func<string, string?> env, params string[] inputs)
    {
        var (exit, text) = Tool(env, ["merge", .. inputs, "-o", Path.Combine(Out(name), "merged.html"), .. File.Exists(Ledger) ? new[] { "--history", Ledger } : []]);
        return (exit, text, Line(text, "history:") ?? "(no history line)");
    }

    public string Gate(Func<string, string?> env, string report, params string[] more)
    {
        var (exit, text) = Tool(env, ["history", "gate", report, "--history", Ledger, .. more]);
        return $"exit {exit}  {Line(text, "new-failures:")} · {Line(text, "quarantined:")} · {Line(text, "gate:")}" + string.Concat(text.Split('\n').Where(l => l.StartsWith("  s")).Select(l => "\n        " + l.Trim()));
    }

    public string Rows(string report)
    {
        using var index = Kronikol.Query.ReportScanner.Scan(report);
        return string.Join("\n", index.Scenarios.Select(s => $"    {s.Address,-3} {s.StableId}  {s.FeatureName} › {s.Name}  {s.Result}"));
    }
    public string[] Ids(string report) { using var index = Kronikol.Query.ReportScanner.Scan(report); return index.Scenarios.Select(s => s.StableId).ToArray(); }
    public string Diagnostics(string report)
    {
        using var index = Kronikol.Query.ReportScanner.Scan(report);
        var all = index.Diagnostics.Where(d => d.Kind != "HistoryUnavailable").Select(d => $"    ! {d.Kind}: {d.Message}").ToArray();
        return all.Length == 0 ? "    (no diagnostics)" : string.Join("\n", all);
    }
}
