using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kronikol.History;
using Kronikol.Query;
using Kronikol.Reports;
using Kronikol.Tool;
using Kronikol.Tracking;

namespace Kronikol.Tests.History;

/// <summary>One scenario of a run: its result, how long it took and the calls it made (<c>GET /menu Menu</c>, the service last).</summary>
internal sealed record Ran(string Name, bool Failed = false, double Ms = 100, params string[] Calls)
{
    /// <summary>What its id is computed from where that is not its name: a title can change, and its scenario stays the one it was.</summary>
    public string? Key { get; init; }

    public Ran Fails() => this with { Failed = true };
}

/// <summary>
/// Runs as a host makes them, for the facts about which run a report is (#230, plans/RUN_IDENTITY_PLAN.md): each is written by
/// the generator itself, with the variables its CI provider sets injected, and every reader is the command a person runs. A
/// provider is one of <see cref="Kinds"/>, by where a run's id comes from.
/// </summary>
// Its runs draw through the process-wide diagram cache, so whoever makes one is in this collection.
[Collection("DiagramsFetcher")]
internal sealed class RunIdentityWorld : IDisposable
{
    /// <summary>
    /// Where a run's id comes from: GitHub Actions' and Azure DevOps' own variables, a <c>HistoryRunId</c> on a provider
    /// Kronikol does not detect, a machine off CI, and a <c>HistoryRunId</c> on GitHub Actions.
    /// </summary>
    public static readonly string[] Kinds = ["gh", "ado", "gitlab", "local", "gh-custom"];

    public static TheoryData<string> EveryKind => [.. Kinds];

    public const string Suite = "Shop.Tests";

    public string Root { get; } = Directory.CreateTempSubdirectory("kronikol-run-identity").FullName;

    public string Ledger => Path.Combine(Root, ".kronikol", "history.jsonl");

    public string In(params string[] parts) => Path.GetFullPath(Path.Combine([Root, .. parts]));

    public void Dispose()
    {
        try { Directory.Delete(Root, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    // ─── What a provider gives a job ───────────────────────────

    /// <summary>The variables of a job of run <paramref name="run"/>, and none of this process's own.</summary>
    public static Func<string, string?> Env(string kind, int run, int attempt = 1) => name => (kind, name) switch
    {
        ("gh" or "gh-custom", "GITHUB_ACTIONS") => "true",
        ("gh" or "gh-custom", "GITHUB_RUN_ID") => Number(run),
        ("gh" or "gh-custom", "GITHUB_RUN_ATTEMPT") => attempt.ToString(CultureInfo.InvariantCulture),
        ("gh" or "gh-custom", "GITHUB_REF_NAME") => "main",
        ("gh" or "gh-custom", "GITHUB_SHA") => "abc" + run.ToString(CultureInfo.InvariantCulture),
        ("gh" or "gh-custom", "GITHUB_REPOSITORY") => "o/r",
        ("ado", "TF_BUILD") => "True",
        ("ado", "BUILD_BUILDID") => Number(run),
        ("ado", "BUILD_SOURCEBRANCH") => "refs/heads/main",
        ("ado", "BUILD_SOURCEVERSION") => "abc" + run.ToString(CultureInfo.InvariantCulture),
        _ => null
    };

    private static string Number(int run) => (9000 + run).ToString(CultureInfo.InvariantCulture);

    /// <summary>The <c>HistoryRunId</c> the host sets, where the kind is one that sets one.</summary>
    public static string? HostId(string kind, int run) => kind switch
    {
        "gitlab" => $"gitlab:{Number(run)}:1",
        "gh-custom" => $"custom:{run.ToString(CultureInfo.InvariantCulture)}:1",
        _ => null
    };

    /// <summary>When run <paramref name="run"/> ended: a day apart, so a local id has a stamp of its own.</summary>
    public static DateTime At(int run, int second = 0) => new DateTime(2026, 11, 30, 10, 0, 0, DateTimeKind.Utc).AddDays(run).AddSeconds(second);

    /// <summary>The id a run of <paramref name="kind"/> records itself under.</summary>
    public static string IdOf(string kind, int run, int attempt = 1, int second = 0) =>
        HostId(kind, run) ?? HistoryRunBuilder.RunId(CiMetadataDetector.Detect(Env(kind, run, attempt)), new DateTimeOffset(At(run, second)));

    // ─── Runs ──────────────────────────────────────────────────

    /// <summary>Scenarios that never change, so that one that is missing does not make a run partial.</summary>
    public static Ran[] Steady(string prefix = "Steady", int count = 12) =>
        [.. Enumerable.Range(1, count).Select(n => new Ran($"{prefix} {n:D2}", Ms: 10 + n * 1.23457, Calls: "GET /health Menu"))];

    private static (Feature[] Features, RequestResponseLog[] Calls) Model(IEnumerable<Ran> ran, DateTime at)
    {
        var scenarios = new List<Scenario>();
        var calls = new List<RequestResponseLog>();
        var clock = new DateTimeOffset(at).AddSeconds(-20);
        foreach (var one in ran)
        {
            var id = Guid.NewGuid().ToString("N");
            foreach (var call in one.Calls)
            {
                var parts = call.Split(' ');
                var uri = new Uri("http://" + parts[2].ToLowerInvariant() + parts[1]);
                var (trace, pair) = (Guid.NewGuid(), Guid.NewGuid());
                calls.Add(new RequestResponseLog(one.Name, id, new HttpMethod(parts[0]), "", uri, [], parts[2], "Shop Api", RequestResponseType.Request, trace, pair, false) { Timestamp = clock });
                calls.Add(new RequestResponseLog(one.Name, id, new HttpMethod(parts[0]), "", uri, [], parts[2], "Shop Api", RequestResponseType.Response, trace, pair, false, HttpStatusCode.OK) { Timestamp = clock.AddMilliseconds(5) });
                clock = clock.AddMilliseconds(10);
            }
            scenarios.Add(new Scenario
            {
                Id = id, DisplayName = one.Name, Duration = TimeSpan.FromMilliseconds(one.Ms), StableIdKey = one.Key is { } key ? new ScenarioIdKey(key, null, null) : null,
                Result = one.Failed ? ExecutionResult.Failed : ExecutionResult.Passed,
                ErrorMessage = one.Failed ? "Expected 201 but found 500" : null
            });
        }
        return ([new Feature { DisplayName = "Orders", Scenarios = [.. scenarios] }], [.. calls]);
    }

    private ReportConfigurationOptions Options(string kind, int run, string folder) => new()
    {
        ReportsFolderPath = folder,
        SuiteName = Suite,
        HistoryRunId = HostId(kind, run),
        HistoryFilePath = Ledger,
        WriteHistoryLedger = false,
        GenerateMergeableData = true,
        // What none of these facts reads, and most of what a run costs.
        GenerateTestRunReport = false,
        GenerateLabsReport = false,
        WriteAgentInstructions = false,
        PlantUmlRendering = PlantUmlRendering.BrowserJs,
        InternalFlowTracking = false,
        GenerateComponentDiagram = false,
        GenerateSpecificationsReport = false,
        GenerateSpecificationsData = false,
        WriteCiSummary = false,
        PublishCiArtifacts = false,
        WriteRunSummaryToConsole = false,
        KeepRuns = 0
    };

    /// <summary>
    /// A run in a process of its own, its files in <paramref name="folder"/> under <see cref="Root"/>. It reads the ledger, as a
    /// test job does, and appends its own line only when <paramref name="appends"/> says so; <paramref name="more"/> is what else its
    /// environment holds, and <paramref name="lasts"/> how many seconds it took.
    /// </summary>
    /// <returns>The reports folder.</returns>
    public string Run(string kind, int run, string folder, IEnumerable<Ran> ran, int attempt = 1, int second = 0, bool appends = false,
        Action<ReportConfigurationOptions>? configure = null, Func<string, string?>? more = null, int lasts = 30)
    {
        var at = At(run, second);
        var reports = In(folder);
        // This process stands for every host here: what it remembers of a folder it wrote or a line it appended is another's.
        RunRotation.ForgetForTests(reports);
        var options = Options(kind, run, reports);
        options.WriteHistoryLedger = appends;
        configure?.Invoke(options);
        var (features, calls) = Model(ran, at);
        using var isolation = RequestResponseLogger.IsolateForTests();
        foreach (var call in calls)
            RequestResponseLogger.Log(call);
        var env = Env(kind, run, attempt);
        ReportGenerator.CreateStandardReportsWithDiagramsInEnvironment(features, at.AddSeconds(-lasts), at, options, RunEnvironment.Unrecorded, name => more?.Invoke(name) ?? env(name), historyBaseDirectory: Root);
        Assert.True(File.Exists(Path.Combine(reports, RunManifest.FileName)), $"run {run} did not finish");
        return reports;
    }

    /// <summary>A run of the past, recorded by itself, with no report to read: its line alone.</summary>
    public void Recorded(string kind, int run, IEnumerable<Ran> ran, int attempt = 1, int second = 0)
    {
        var at = At(run, second);
        var (features, calls) = Model(ran, at);
        var options = Options(kind, run, In("recorded"));
        options.WriteHistoryLedger = true;
        var context = HistoryRunContext.Create(features, calls, Suite, CiMetadataDetector.Detect(Env(kind, run, attempt)), new DateTimeOffset(at), options, Root, "5.35.2", _ => null, Root);
        Assert.Equal(HistoryAppendOutcome.Appended, context?.Append()?.Outcome);
    }

    /// <summary>The data file a run wrote.</summary>
    public static string DataFileOf(string reports) => ReportFile.Resolve(Path.Combine(reports, "TestRunReport.json"));

    /// <summary>The data file copied on its own, as an artifact upload of it is: nothing its run wrote is beside it.</summary>
    /// <returns>The folder it was copied into.</returns>
    public string Copy(string reports, string to)
    {
        var target = Directory.CreateDirectory(In(to)).FullName;
        File.Copy(DataFileOf(reports), Path.Combine(target, Path.GetFileName(DataFileOf(reports))), overwrite: true);
        return target;
    }

    /// <summary>The run's data file as every Kronikol before the key wrote it: it does not say which run it is.</summary>
    public static void AsAnOlderLibraryWroteIt(string reports)
    {
        var path = DataFileOf(reports);
        var root = JsonNode.Parse(ReportFile.Read(path))!.AsObject();
        root.Remove("runIds");
        File.Delete(path);
        File.WriteAllText(Path.ChangeExtension(path, ".json"), root.ToJsonString());
        if (RunManifest.TryRead(reports) is { } manifest)
            (manifest with { Files = [.. manifest.Files.Select(f => f == "TestRunReport.krkl" ? "TestRunReport.json" : f)] }).Write(reports);
    }

    /// <summary>What a data file says at <paramref name="key"/> of its root, or null.</summary>
    public static JsonNode? RootOf(string path, string key) => JsonNode.Parse(ReportFile.Read(path))![key];

    /// <summary>The ids a data file says it is.</summary>
    public static string[] RunIdsIn(string path) => RootOf(path, "runIds")?.AsArray().Select(id => id!.GetValue<string>()).ToArray() ?? [];

    // ─── The commands ──────────────────────────────────────────

    public sealed record Said(string Out, string Err, int Exit)
    {
        public override string ToString() => $"exit {Exit}{Environment.NewLine}{Out}{Environment.NewLine}{Err}";

        /// <summary>The first line that has a run's history in it, from <c>history:</c> on; empty when none does.</summary>
        public string History => Out.Split('\n').Select(l => l.TrimEnd('\r')).FirstOrDefault(l => l.Contains("history: ", StringComparison.Ordinal)) is { } line
            ? line[line.IndexOf("history: ", StringComparison.Ordinal)..] : "";

        public string[] Lines(string starts) => [.. Out.Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.StartsWith(starts, StringComparison.Ordinal))];
    }

    private static Said Ask(Func<TextWriter, TextWriter, int> command)
    {
        var (output, error) = (new StringWriter(), new StringWriter());
        var exit = command(output, error);
        return new Said(output.ToString(), error.ToString(), exit);
    }

    public Said History(Func<string, string?> env, params string[] args) =>
        Ask((output, error) => HistoryCommand.Run([.. args, "--history", Ledger], output, error, env));

    public Said History(params string[] args) => History(_ => null, args);

    /// <summary>What a merge says and writes: the pointer's history line, the labs page where it wrote one, and the digest.</summary>
    public sealed record Merged(string Folder, string Data, Said Said, string LabsPage, string Digest);

    /// <summary>A merge into <paramref name="to"/>, read against the ledger once there is one, in the environment of a job of the run.</summary>
    public Merged Merge(Func<string, string?> env, string to, params string[] inputs)
    {
        var folder = In(to);
        if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        string[] history = File.Exists(Ledger) ? ["--history", Ledger] : [];
        var said = Ask((output, error) => MergeCommand.Run([.. inputs, "-o", Path.Combine(folder, "Combined.html"), .. history], output, error, env));
        Assert.True(said.Exit == 0, said.ToString());
        var labs = Path.Combine(folder, "Combined.labs.html");
        return new Merged(folder, ReportFile.Resolve(Path.Combine(folder, "Combined.json")), said, File.Exists(labs) ? ReportHtml.Read(labs) : "",
            File.ReadAllText(Path.Combine(folder, "Failures.md")));
    }

    public Said Query(Func<string, string?> env, params string[] args) =>
        Ask((output, error) => QueryCommand.Run(args, output, error, name => name == HistoryFormat.EnvironmentVariable ? Ledger : env(name), workingDirectory: Root));

    /// <summary>
    /// <c>query history</c>'s answer for a report, one line a scenario and one for the run: what a reading is compared by,
    /// without the ids and times that a row of runs carries.
    /// </summary>
    public string Reading(Func<string, string?> env, string report)
    {
        var said = Query(env, "history", report, "--json");
        Assert.True(said.Exit == 0, said.ToString());
        using var answer = JsonDocument.Parse(said.Out);
        var run = answer.RootElement.GetProperty("history");
        var rows = answer.RootElement.GetProperty("items").EnumerateArray()
            .Select(row => $"{row.GetProperty("scenario").GetString()}: {row.GetProperty("primary").GetString()} {row.GetProperty("series").GetString()} — {row.GetProperty("evidence").GetString()}")
            .Order(StringComparer.Ordinal);
        return $"against {run.GetProperty("runsRecorded").GetInt32()}, absent {run.GetProperty("absent").GetArrayLength()}{Environment.NewLine}{string.Join(Environment.NewLine, rows)}";
    }

    // ─── The ledger ────────────────────────────────────────────

    /// <summary>The runs of the ledger, each with an attempt a position: a line leaves them out where nobody counted any (#246).</summary>
    public IReadOnlyList<HistoryRun> Lines() =>
    [
        .. HistoryLedgerReader.Read(Ledger, 0).Ledger!.Runs(Suite)
            .Select(r => r.Attempts.Length == 0 ? r with { Attempts = new string(HistoryFormat.AttemptUnknown, r.Results.Length) } : r)
    ];

    public string[] Ids() => [.. Lines().Select(r => r.Id)];

    /// <summary>The ledger as text, a run line's <c>partial</c> and all, for comparing two ways of recording one folder.</summary>
    public string[] RunLines() => [.. File.ReadLines(Ledger).Where(l => l.Contains("\"t\":\"run\"", StringComparison.Ordinal))];
}
