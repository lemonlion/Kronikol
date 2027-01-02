using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using Kronikol.History;
using Kronikol.Query;
using Kronikol.Reports;
using Kronikol.Reports.Merge;
using Kronikol.Tool;
using Kronikol.Tracking;

namespace Kronikol.Tests.History;

/// <summary>
/// One scenario as one process of a run ran it. <paramref name="Result"/> is the ledger's character for it (P, F, S, B, A, and N for
/// what is not a test), <paramref name="Id"/> the framework's own id for the test, null for one minted anew in each process, as xUnit v2
/// and TUnit do.
/// </summary>
internal sealed record Did(string Name, char Result = 'P', string? Id = null, string Feature = "Orders", int Ms = 1000, int? Attempt = null, string? Error = null, params string[] Calls)
{
    /// <summary>What the test's name says it is, where it is a row whose name the values do not tell: two of them share one stable id.</summary>
    public Action<Scenario>? With { get; init; }
}

/// <summary>
/// Runs of several processes in one reports folder, for the facts of plans/HISTORY_READING_PLAN.md (#231): each process is written by
/// the generator itself, as a retry extension's or a second step's is, and every reader is the command a person runs.
/// </summary>
// Its runs draw through the process-wide diagram cache, so whoever makes one is in this collection.
[Collection("DiagramsFetcher")]
internal sealed class ProcessWorld : IDisposable
{
    public const string Suite = "Shop.Tests";

    /// <summary>The result of a test that never ended, on a host that has such reported as failed.</summary>
    public const char NeverEnded = 'X';

    public string Root { get; } = Directory.CreateTempSubdirectory("kronikol-processes").FullName;

    public string Ledger => Path.Combine(Root, "ledger", "history.jsonl");

    public string In(params string[] parts) => Path.GetFullPath(Path.Combine([Root, .. parts]));

    public void Dispose()
    {
        HistoryHost.ForTests.Value = null;
        try { Directory.Delete(Root, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    // ─── Where a run is ────────────────────────────────────────

    /// <summary>A job of GitHub Actions' run <paramref name="run"/>, and none of this process's own variables.</summary>
    public static Func<string, string?> Gh(int run, int attempt = 1) => name => name switch
    {
        "GITHUB_ACTIONS" => "true",
        "GITHUB_RUN_ID" => (1000 + run).ToString(CultureInfo.InvariantCulture),
        "GITHUB_RUN_ATTEMPT" => attempt.ToString(CultureInfo.InvariantCulture),
        "GITHUB_REF_NAME" => "main",
        "GITHUB_SHA" => "abc" + run.ToString(CultureInfo.InvariantCulture),
        "GITHUB_REPOSITORY" => "o/r",
        _ => null
    };

    /// <summary>A machine off CI, or a provider Kronikol does not detect.</summary>
    public static readonly Func<string, string?> Nowhere = _ => null;

    /// <summary>When run <paramref name="run"/>'s first process ended: a day apart.</summary>
    public static DateTime EndOf(int run) => new DateTime(2026, 12, 1, 9, 0, 0, DateTimeKind.Utc).AddDays(run);

    // ─── A process ─────────────────────────────────────────────

    private static (Feature[] Features, RequestResponseLog[] Calls) Model(IEnumerable<Did> did, DateTime at)
    {
        var features = new Dictionary<string, List<Scenario>>(StringComparer.Ordinal);
        var calls = new List<RequestResponseLog>();
        var clock = new DateTimeOffset(at).AddSeconds(-20);
        foreach (var one in did)
        {
            var id = one.Id ?? Guid.NewGuid().ToString("N");
            foreach (var call in one.Calls)
            {
                var parts = call.Split(' ');
                var uri = new Uri("http://" + parts[2].ToLowerInvariant() + parts[1]);
                var (trace, pair) = (Guid.NewGuid(), Guid.NewGuid());
                calls.Add(new RequestResponseLog(one.Name, id, new HttpMethod(parts[0]), "", uri, [], parts[2], "Shop Api", RequestResponseType.Request, trace, pair, false) { Timestamp = clock });
                calls.Add(new RequestResponseLog(one.Name, id, new HttpMethod(parts[0]), "", uri, [], parts[2], "Shop Api", RequestResponseType.Response, trace, pair, false, HttpStatusCode.OK) { Timestamp = clock.AddMilliseconds(5) });
                clock = clock.AddMilliseconds(10);
            }
            var scenario = new Scenario
            {
                Id = id, DisplayName = one.Name, Duration = TimeSpan.FromMilliseconds(one.Ms), Attempt = one.Attempt, NotATest = one.Result == HistoryFormat.NotATest,
                // One the runner never gave a result: reported as passed, or as failed where the host asked for that.
                ResultDefaulted = one.Result is NeverEnded or HistoryFormat.Unknown,
                Result = one.Result switch
                {
                    HistoryFormat.Failed or NeverEnded => ExecutionResult.Failed,
                    HistoryFormat.Skipped => ExecutionResult.Skipped,
                    HistoryFormat.Bypassed => ExecutionResult.Bypassed,
                    HistoryFormat.SkippedAfterFailure => ExecutionResult.SkippedAfterFailure,
                    _ => ExecutionResult.Passed
                },
                ErrorMessage = one.Error ?? (one.Result == HistoryFormat.Failed ? "Expected 201 but found 500" : null),
                Steps = [new ScenarioStep { Keyword = "Given", Text = $"{one.Name} at {at:HH:mm}", Status = one.Result == HistoryFormat.Failed ? ExecutionResult.Failed : ExecutionResult.Passed }]
            };
            one.With?.Invoke(scenario);
            if (!features.TryGetValue(one.Feature, out var scenarios))
                features[one.Feature] = scenarios = [];
            scenarios.Add(scenario);
        }
        return ([.. features.Select(f => new Feature { DisplayName = f.Key, Scenarios = [.. f.Value] })], [.. calls]);
    }

    /// <summary>The environment a data file records for a host as a fragment names it (<c>net8.0 linux x64</c>).</summary>
    private static RunEnvironment EnvironmentOf(string host) =>
        new(host.Split(' ')[1] switch { "windows" => "Microsoft Windows 10.0.26100", "macos" => "Darwin 24.1.0", _ => "Ubuntu 24.04.1 LTS" }, $".NET {host.Split(' ')[0]["net".Length..]}.4");

    /// <summary>
    /// One process of run <paramref name="run"/>, its files in <paramref name="folder"/>: it ended <paramref name="minute"/> minutes after
    /// the run's first did, on <paramref name="host"/>, and what this process remembers of the folder is another's, unless it is said to be the
    /// same one writing again (<paramref name="sameProcess"/>). One that does not finish (<paramref name="finishes"/>) moved the files of the one
    /// before it and left none of its own; another report's files stay where they are.
    /// </summary>
    /// <param name="wrote">
    /// For a process that was killed while it wrote: which of its files it had written by then, <c>data</c>, <c>fragment</c> and <c>other</c>, and never its <c>Run.json</c>. What
    /// it had not written is as a kill leaves it, the file of the process before it where nothing had moved that away, and else none. Null for one that finished.
    /// </param>
    /// <param name="runtime">What the tests ran on where that is no .NET, as an ingest says it of a suite in another language; empty where it says nothing.</param>
    /// <returns>The reports folder.</returns>
    public string Run(string folder, IEnumerable<Did> did, int run = 7, double minute = 0, Func<string, string?>? env = null, Action<ReportConfigurationOptions>? set = null,
        string host = "net10.0 linux x64", string? suite = Suite, string? report = null, bool recorded = false, bool finishes = true, bool sameProcess = false,
        Func<Feature[], Feature[]>? model = null, string? wrote = null, string? runtime = null)
    {
        // No run ends on a whole second, which is all that its files say of when it did.
        var at = EndOf(run).AddMinutes(minute).AddMilliseconds(437);
        var reports = In(folder);
        string[] Kept() => Directory.Exists(Path.Combine(reports, "runs")) ? Directory.GetDirectories(Path.Combine(reports, "runs")) : [];
        var (kept, onTop) = (Kept().Length, wrote is null || !Directory.Exists(reports) ? [] : Directory.GetFiles(reports).ToDictionary(file => Path.GetFileName(file), File.ReadAllBytes));
        if (!sameProcess)
        {
            RunRotation.ForgetForTests(reports);
            HistoryRunContext.ForgetAppendsForTests();
        }
        var options = new ReportConfigurationOptions
        {
            ReportsFolderPath = reports, SuiteName = suite, HistoryFilePath = Ledger, WriteHistoryLedger = recorded, GenerateMergeableData = true,
            // What few of these facts read, and most of what a run costs.
            GenerateTestRunReport = false, GenerateLabsReport = false, WriteAgentInstructions = false, PlantUmlRendering = PlantUmlRendering.BrowserJs, InternalFlowTracking = false,
            GenerateComponentDiagram = false, GenerateSpecificationsReport = false, GenerateSpecificationsData = false, WriteCiSummary = false, PublishCiArtifacts = false,
            WriteRunSummaryToConsole = false, WriteCiDebugSection = false,
            // A scenario's name is as it is written here.
            CapitaliseTitles = false
        };
        if (report is not null) options.HtmlTestRunReportFileName = report;
        set?.Invoke(options);
        var (features, calls) = Model(did, at);
        features = model?.Invoke(features) ?? features;
        using var isolation = RequestResponseLogger.IsolateForTests();
        foreach (var call in calls)
            RequestResponseLogger.Log(call);
        HistoryHost.ForTests.Value = host;
        try
        {
            ReportGenerator.CreateStandardReportsWithDiagramsInEnvironment(features, at.AddSeconds(-30), at, options, runtime switch
            {
                null => EnvironmentOf(host), "" => RunEnvironment.Unrecorded, _ => EnvironmentOf(host) with { Runtime = runtime }
            }, env ?? Gh(run), historyBaseDirectory: Root);
        }
        finally
        {
            HistoryHost.ForTests.Value = null;
        }
        Assert.True(File.Exists(Path.Combine(reports, RunManifest.FileName)), "the process did not finish");
        if (!finishes)
        {
            // Killed while it wrote: the files of the run before it were moved, and nothing of its own is whole.
            foreach (var file in RunManifest.TryRead(reports)!.Files.Append(RunManifest.FileName))
                File.Delete(Path.Combine(reports, file));
        }
        if (wrote is not null)
        {
            var moved = Kept().Length > kept;
            foreach (var file in RunManifest.TryRead(reports)!.Files.Append(RunManifest.FileName))
            {
                var what = file == RunManifest.FileName ? "manifest" : file == HistoryFormat.FragmentFileName ? "fragment"
                    : file == Path.GetFileName(DataFileOf(reports, options.HtmlTestRunReportFileName)) ? "data" : "other";
                if (wrote.Split(' ').Contains(what))
                    continue;
                if (!moved && what != "manifest" && onTop.TryGetValue(file, out var bytes))
                    File.WriteAllBytes(Path.Combine(reports, file), bytes);
                else
                    File.Delete(Path.Combine(reports, file));
            }
        }
        return reports;
    }

    /// <summary>Runs <paramref name="first"/> to <paramref name="last"/> of one process each, recorded: what a later run is read against.</summary>
    public void Baseline(IEnumerable<Did> did, int first = 1, int last = 4, string? suite = Suite, string host = "net10.0 linux x64", Action<ReportConfigurationOptions>? set = null)
    {
        var all = did.ToArray();
        for (var run = first; run <= last; run++)
            Assert.StartsWith("recorded", Record(run, Run($"baseline-{suite}-{run}", all, run, suite: suite, host: host, set: set)).Out, StringComparison.Ordinal);
    }

    // ─── Folders as artifacts ──────────────────────────────────

    public static string DataFileOf(string reports, string report = "TestRunReport") => ReportFile.Resolve(Path.Combine(reports, report + ".json"));

    /// <summary>The data file alone, as the wiki's recipe uploads it.</summary>
    public string Alone(string reports, string to, string report = "TestRunReport")
    {
        var target = Directory.CreateDirectory(In(to)).FullName;
        var data = DataFileOf(reports, report);
        File.Copy(data, Path.Combine(target, Path.GetFileName(data)));
        return target;
    }

    /// <summary>The fragment on top alone, as a history action saves it of a job that kept no earlier process's.</summary>
    public string TopFragment(string reports, string to)
    {
        var target = Directory.CreateDirectory(In(to)).FullName;
        File.Copy(Path.Combine(reports, HistoryFormat.FragmentFileName), Path.Combine(target, HistoryFormat.FragmentFileName));
        return target;
    }

    /// <summary>
    /// Processes as a line of text, oldest first, a scenario as <c>name=F</c>: <c>x/1=P</c> and <c>x/2=F</c> are two tests that share the id <c>x</c> has, by the framework's
    /// ids <c>1</c> and <c>2</c>, <c>x/?=P</c> one whose framework gives it another in each process, <c>a=P@2</c> one the runner itself ran twice, and <c>50*a=F</c>
    /// fifty of them, <c>a001</c> to <c>a050</c>.
    /// </summary>
    public static Did[][] Processes(string text) => [.. text.Split(" | ").Select(process => process.Split(", ").SelectMany(scenario =>
    {
        var times = scenario.IndexOf('*', StringComparison.Ordinal) is > 0 and var star ? int.Parse(scenario[..star], CultureInfo.InvariantCulture) : 1;
        var (what, result) = (scenario[(scenario.IndexOf('*', StringComparison.Ordinal) + 1)..].Split('=')[0], scenario.Split('=')[1]);
        var (name, test) = (what.Split('/')[0], what.Split('/') is [_, var id] ? id : "1");
        return Enumerable.Range(1, times).Select(n => times == 1 ? name : $"{name}{n:000}")
            .Select(one => new Did(one, result[0], Id: test == "?" ? null : one + test, Attempt: result.Contains('@', StringComparison.Ordinal) ? int.Parse(result[2..], CultureInfo.InvariantCulture) : null));
    }).ToArray())];

    /// <summary>The rows of a text that failed, in name order.</summary>
    public static string Red(string rows) => string.Join(", ", rows.Split(", ").Where(row => row.Contains("=F", StringComparison.Ordinal)).Order(StringComparer.Ordinal));

    /// <summary>The whole folder, copied.</summary>
    public string Copied(string reports, string to)
    {
        var target = In(to);
        foreach (var file in Directory.EnumerateFiles(reports, "*", SearchOption.AllDirectories))
        {
            var copy = Path.Combine(target, Path.GetRelativePath(reports, file));
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            File.Copy(file, copy);
        }
        return target;
    }

    /// <summary>What a process's <c>Run.json</c> says of the ones before it: <c>runs/x 2 ran 1 failed 1 left: a one, b one again</c> each.</summary>
    public static string[] Before(string reports) => [.. (JsonNode.Parse(File.ReadAllText(Path.Combine(reports, RunManifest.FileName)))!["earlierProcesses"]?.AsArray() ?? []).Select(process =>
        $"{process!["directory"]?.GetValue<string>() ?? "nowhere"} {process["scenarios"]} ran {process["failed"]} failed "
        + $"{(process["passedAlone"]?.GetValue<int>() is { } passed ? passed + (process["skippedAlone"]?.GetValue<int>() ?? 0) + (process["failures"]?.AsArray() ?? []).Count(f => f!["ranAgainBy"] is null) : "?")} left: "
        + string.Join(", ", (process["failures"]?.AsArray() ?? []).Select(f => f!["name"]!.GetValue<string>() + (f["ranAgainBy"] is null ? "" : " again"))))];

    /// <summary>A data file's root, read whatever its form.</summary>
    public static JsonObject Json(string dataFile) => JsonNode.Parse(ReportFile.Read(dataFile))!.AsObject();

    /// <summary>What <c>Run.json</c> holds for the next process of the run alone.</summary>
    public static readonly string[] ProcessMembers = ["processId", "report", "alsoReports", "host", "process", "resultsHash", "timesHash", "scenarioResults", "failures", "earlierProcesses"];

    /// <summary>A reports folder as a Kronikol before this release left it: nothing in it names an earlier process.</summary>
    /// <param name="reports">The folder.</param>
    /// <param name="lastAlone">Whether only the process that wrote what is on top was an older one's.</param>
    /// <param name="namesNoHost">Whether it was one from before 5.36.4, whose fragment does not say what it ran on.</param>
    /// <param name="saysItsRun">Whether it was 5.36.5 or later, whose report says the id its run goes by.</param>
    public static void AsAnOlderLibraryWroteIt(string reports, bool lastAlone = false, bool namesNoHost = false, bool saysItsRun = false)
    {
        var where = lastAlone ? SearchOption.TopDirectoryOnly : SearchOption.AllDirectories;
        foreach (var data in Directory.EnumerateFiles(reports, "TestRunReport.*", where).ToList())
        {
            var root = Json(data);
            root.Remove("earlierProcesses");
            if (!saysItsRun)
                root.Remove("runIds");
            File.Delete(data);
            File.WriteAllText(Path.ChangeExtension(data, ".json"), root.ToJsonString());
        }
        foreach (var file in Directory.EnumerateFiles(reports, RunManifest.FileName, where).ToList())
        {
            var root = JsonNode.Parse(File.ReadAllText(file))!.AsObject();
            foreach (var member in ProcessMembers)
                root.Remove(member);
            File.WriteAllText(file, root.ToJsonString().Replace("TestRunReport.krkl", "TestRunReport.json", StringComparison.Ordinal));
        }
        foreach (var file in Directory.EnumerateFiles(reports, HistoryFormat.FragmentFileName, where).ToList())
        {
            var root = JsonNode.Parse(File.ReadAllText(file))!.AsObject();
            foreach (var member in new[] { "processId", "report", "testIds", "resultsHash", "earlierProcesses", namesNoHost ? "host" : "report" })
                root.Remove(member);
            File.WriteAllText(file, root.ToJsonString());
        }
    }

    // ─── The commands ──────────────────────────────────────────

    public sealed record Said(string Out, string Err, int Exit)
    {
        public override string ToString() => $"exit {Exit}{Environment.NewLine}{Out}{Environment.NewLine}{Err}";

        /// <summary>The history a pointer or a verb prints, from the verdicts on: <c>1 broke</c>, or empty where nothing changed.</summary>
        public string Verdicts => Out.Split('\n').Select(l => l.TrimEnd('\r')).FirstOrDefault(l => l.Contains("history: ", StringComparison.Ordinal)) is { } line
            ? line[(line.IndexOf("history: ", StringComparison.Ordinal) + "history: ".Length)..].Split(" (")[0] : "";

        public string[] Warnings => [.. Err.Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.StartsWith("Warning: ", StringComparison.Ordinal))];
    }

    private static Said Ask(Func<TextWriter, TextWriter, int> command)
    {
        var (output, error) = (new StringWriter(), new StringWriter());
        var exit = command(output, error);
        return new Said(output.ToString(), error.ToString(), exit);
    }

    /// <summary>What a merge wrote and said. <see cref="Rows"/> is <c>name=P</c>, with <c>@2</c> behind a scenario that took two tries.</summary>
    public sealed record Merged(string Folder, string Data, Said Said)
    {
        public MergeableReport Report => MergeableReportReader.ReadFile(Data);

        public string Rows => string.Join(", ", Report.Features.SelectMany(f => f.Scenarios).Select(RowOf));

        public string Digest => File.ReadAllText(Path.Combine(Folder, "Failures.md"));

        public string Html => ReportHtml.Read(Path.Combine(Folder, "Combined.html"));

        public string[] Diagnostics => [.. Report.Diagnostics.Select(d => d.Message)];

        public Scenario Row(string name) => Assert.Single(Report.Features.SelectMany(f => f.Scenarios), s => s.DisplayName == name);
    }

    public static string RowOf(Scenario scenario) =>
        $"{scenario.DisplayName}={(scenario.NotATest ? HistoryFormat.NotATest : HistoryFormat.ResultChar(scenario.Result))}{(scenario.Attempt is > 1 ? "@" + scenario.Attempt : "")}";

    /// <summary>A merge into <paramref name="to"/>, read against the ledger once there is one.</summary>
    public Merged Merge(string to, params string[] inputs)
    {
        var said = TryMerge(to, inputs);
        Assert.True(said.Exit == 0, said.ToString());
        return new Merged(In(to), ReportFile.Resolve(Path.Combine(In(to), "Combined.json")), said);
    }

    /// <summary>Where the merge itself runs: a step of a workflow run says which, and a person's machine does not.</summary>
    public Func<string, string?> MergedOn { get; set; } = Nowhere;

    public Said TryMerge(string to, params string[] inputs) => TryMergeInto(Path.Combine(In(to), "Combined.html"), inputs);

    /// <summary>A merge whose <c>-o</c> is a file of its own naming.</summary>
    public Said TryMergeInto(string output, params string[] inputs)
    {
        string[] history = File.Exists(Ledger) ? ["--history", Ledger] : [];
        return Ask((@out, error) => MergeCommand.Run([.. inputs, "-o", output, .. history], @out, error, MergedOn));
    }

    public Said Record(int run, params string[] inputs) =>
        Ask((output, error) => HistoryCommand.Run(["record", .. inputs, "--history", Ledger], output, error, Gh(run)));

    public Said Import(params string[] inputs) =>
        Ask((output, error) => HistoryCommand.Run(["import", .. inputs, "--history", Ledger], output, error, Nowhere));

    public Said Gate(string report, string failOn = "new-failures") =>
        Ask((output, error) => HistoryCommand.Run(["gate", report, "--history", Ledger, "--fail-on", failOn], output, error, Nowhere));

    public Said Query(params string[] args) =>
        Ask((output, error) => QueryCommand.Run(args, output, error, name => name == HistoryFormat.EnvironmentVariable ? Ledger : null, workingDirectory: Root));

    // ─── The ledger ────────────────────────────────────────────

    /// <summary>A run's line, as a merge's rows are written: <c>name=P@2</c>, in the line's order.</summary>
    public string Line(int run = 7, string? suite = Suite, int attempt = 1) => Line($"gh:{(1000 + run).ToString(CultureInfo.InvariantCulture)}:{attempt.ToString(CultureInfo.InvariantCulture)}", suite);

    public string Line(string id, string? suite = Suite)
    {
        var ledger = HistoryLedgerReader.Read(Ledger, 0).Ledger!;
        var line = Assert.Single(ledger.Runs(suite), r => r.Id == id);
        return Text(line, ledger.Roster(line.RosterHash)!);
    }

    public static string Text(HistoryRun run, HistoryRoster roster) => string.Join(", ", roster.Entries().Select((entry, i) =>
        $"{entry.Name}={run.ResultAt(i)}{(run.AttemptAt(i) is > 1 and var tries ? "@" + tries : "")}"));

    public HistoryRun RunOf(string id, string? suite = Suite) => Assert.Single(HistoryLedgerReader.Read(Ledger, 0).Ledger!.Runs(suite), r => r.Id == id);
}
