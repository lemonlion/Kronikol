// kinds <folder holding a build> <jobs.jsonl>: each job {"tests","calls","out","chrono","pfs","setup","noassertlist"} is one IngestPipeline.Run of that
// build. "out" gets, per test, the rows by address and the replayed stream (bars, notes, boundary, calls with the step each reads), as JSON.
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Text.Encodings.Web;
using System.Text.Json;
using Kronikol.Ingestion;
using Kronikol.Reports;
using Kronikol.Tracking;

var build = Path.GetFullPath(args[0]);
AssemblyLoadContext.Default.Resolving += (_, name) =>
    Path.Combine(build, name.Name + ".dll") is var path && File.Exists(path) ? AssemblyLoadContext.Default.LoadFromAssemblyPath(path) : null;
foreach (var line in File.ReadLines(args[1]).Where(line => line.Length > 0))
{
    using var job = JsonDocument.Parse(line);
    One.Run(job.RootElement);
}

internal static class One
{
    private static readonly JsonSerializerOptions Json = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    // Not inlined, so that the library is asked for once the handler above is there.
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void Run(JsonElement job)
    {
        bool Flag(string name) => job.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;
        var into = job.GetProperty("out").GetString()!;
        var options = IngestPipeline.DefaultOptions();
        options.ReportsFolderPath = into + ".reports";
        options.GenerateComponentDiagram = false;
        options.WriteRunSummaryToConsole = false;
        options.SeparateSetup = Flag("setup");
        StepCollector.Options.IncludeTrackedAssertionsInStepList = !Flag("noassertlist");

        var output = new Dictionary<string, object?>();
        try
        {
            var result = IngestPipeline.Run(new IngestRequest
            {
                InteractionFiles = [job.GetProperty("calls").GetString()!],
                TestsFile = job.GetProperty("tests").GetString(),
                Options = options,
                CallTreeOrdering = !Flag("chrono"),
                PhaseFromSteps = Flag("pfs"),
            });
            var logs = RequestResponseLogger.RequestAndResponseLogs;
            var paths = ReportGenerator.AttributeInteractionsToStepPaths(logs, result.Features);
            output["tests"] = result.Features.SelectMany(feature => feature.Scenarios).ToDictionary(scenario => scenario.Id,
                scenario => (object)new { rows = Rows(scenario), stream = Stream([.. logs.Where(log => log.TestId == scenario.Id)], paths.GetValueOrDefault(scenario.Id) ?? []) });
        }
        catch (Exception exception)
        {
            output["threw"] = exception.ToString();
        }

        File.WriteAllText(into, JsonSerializer.Serialize(output, Json));
        if (Directory.Exists(options.ReportsFolderPath))
            Directory.Delete(options.ReportsFolderPath, true);
    }

    private static Dictionary<string, string> Rows(Scenario scenario)
    {
        var rows = new Dictionary<string, string>();
        void Add(string address, ScenarioStep step)
        {
            rows[address] = step.Text;
            foreach (var (child, i) in (step.SubSteps ?? []).Select((child, i) => (child, i)))
                Add($"{address}.{i}", child);
        }

        foreach (var (step, i) in (scenario.BackgroundSteps ?? []).Select((step, i) => (step, i)))
            Add($"b{i}", step);
        foreach (var (step, i) in (scenario.Steps ?? []).Select((step, i) => (step, i)))
            Add($"{i}", step);
        return rows;
    }

    private static List<string[]> Stream(RequestResponseLog[] logs, IReadOnlyList<string?> paths)
    {
        var stream = new List<string[]>();
        var call = 0;
        foreach (var log in logs)
            if (!log.IsDiagramMarker)
                stream.Add([log.Type == RequestResponseType.Request ? log.IsUserAction ? "ui" : "req" : "res", log.Uri.ToString().Split('/')[^1], paths[call++] ?? "-", log.Phase.ToString()]);
            else if (log.IsActionStart)
                stream.Add(["phase"]);
            else if (log.IsOverrideStart && log.PlantUml is { } drawn)
                stream.Add([log.MarkerKind switch { DiagramMarkerKind.Step => "bar", DiagramMarkerKind.Assertion => "note", _ => "mark" }, Text(drawn)]);
        return stream;
    }

    private static string Text(string plantUml) => plantUml.IndexOf("<color:white>", StringComparison.Ordinal) is >= 0 and var at ? plantUml[(at + 13)..].Trim()
        : plantUml.Split('\n').FirstOrDefault(line => line.StartsWith('✓') || line.StartsWith('✗'))?.Trim() ?? plantUml.Trim();
}
