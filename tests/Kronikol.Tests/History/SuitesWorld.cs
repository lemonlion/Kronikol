using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Kronikol.History;
using Kronikol.Query;
using Kronikol.Reports;
using Kronikol.Tool;
using Kronikol.Tracking;
using static Kronikol.Tests.History.RunIdentityWorld;

namespace Kronikol.Tests.History;

/// <summary>
/// The test projects of one repository, each a suite of its own, and a merge of their reports (#152, plans/MERGED_SUITES_PLAN.md). A
/// project's run is written by the library: its data file, the history fragment beside it and its own reading of the ledger, which is
/// what the merged report has to say of that project too. Every other reader is the command a person runs, so these facts read the
/// same on a release from before a feature named its suite.
/// </summary>
internal sealed class SuitesWorld : IDisposable
{
    public const string Orders = "Orders.Tests", Payments = "Payments.Tests";

    public string Root { get; } = Directory.CreateTempSubdirectory("kronikol-suites").FullName;

    public string Ledger => Path.Combine(Root, ".kronikol", "history.jsonl");

    public string In(params string[] parts) => Path.GetFullPath(Path.Combine([Root, .. parts]));

    public void Dispose()
    {
        try { Directory.Delete(Root, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    // ─── A project's run ───────────────────────────────────────

    /// <summary>One project's run: its folder, its data file, its line, and what its own report says of its history.</summary>
    public sealed record ProjectRun(string Folder, string Data, HistoryRun Run, HistoryVerdicts? Verdicts)
    {
        public string Line => Verdicts is null ? "" : HistorySummary.Line(Verdicts);
    }

    /// <summary>The scenarios of one feature, and the calls each made: <c>GET /menu Menu</c>, or <c>GET /menu Menu late</c> for one that came after its test had ended.</summary>
    public static (Feature Feature, RequestResponseLog[] Calls) Feature(string name, DateTime at, IEnumerable<Ran> ran, string idPrefix = "")
    {
        var scenarios = new List<Scenario>();
        var calls = new List<RequestResponseLog>();
        var clock = new DateTimeOffset(at).AddSeconds(-20);
        foreach (var one in ran)
        {
            var id = idPrefix + Guid.NewGuid().ToString("N");
            foreach (var call in one.Calls)
            {
                var parts = call.Split(' ');
                var uri = new Uri("http://" + parts[2].ToLowerInvariant() + parts[1]);
                var (trace, pair) = (Guid.NewGuid(), Guid.NewGuid());
                var late = parts.Length > 3;
                RequestResponseLog Side(RequestResponseType type) => new(late ? TestIdentityScope.UnknownTestName : one.Name, late ? TestIdentityScope.UnknownTestId : id, new HttpMethod(parts[0]), "", uri, [], parts[2], "Caller", type,
                    trace, pair, false, type == RequestResponseType.Response ? HttpStatusCode.OK : null)
                {
                    Timestamp = type == RequestResponseType.Response ? clock.AddMilliseconds(5) : clock,
                    AttributionSource = late ? AttributionSource.Expired : null, ExpiredFromTestId = late ? id : null
                };
                calls.Add(Side(RequestResponseType.Request));
                calls.Add(Side(RequestResponseType.Response));
                clock = clock.AddMilliseconds(10);
            }
            scenarios.Add(new Scenario
            {
                Id = id, DisplayName = one.Name, Duration = one.Ms > 0 ? TimeSpan.FromMilliseconds(one.Ms) : null,
                Result = one.Failed ? ExecutionResult.Failed : one.Ms > 0 ? ExecutionResult.Passed : ExecutionResult.Skipped,
                ErrorMessage = one.Failed ? "Expected 201 but found 500" : null
            });
        }
        return (new Feature { DisplayName = name, Scenarios = [.. scenarios] }, [.. calls]);
    }

    /// <summary>The run of a project whose tests are all in one feature, <c>Messages</c>.</summary>
    /// <inheritdoc cref="Run(string?, int, string, Feature[], RequestResponseLog[], string, int, int, Action{ReportConfigurationOptions}?, bool, string)"/>
    public ProjectRun Run(string? suite, int run, string folder, IEnumerable<Ran> ran, string kind = "gh", int attempt = 1, int second = 0,
        Action<ReportConfigurationOptions>? configure = null, bool saysItsRun = true, string branch = "main")
    {
        var (feature, calls) = Feature("Messages", At(run, second), ran);
        return Run(suite, run, folder, [feature], calls, kind, attempt, second, configure, saysItsRun, branch);
    }

    /// <summary>
    /// A project's run in a process of its own: it reads the ledger, as a test job does, and leaves its data file and its fragment in
    /// <paramref name="folder"/>. A null <paramref name="suite"/> is a project no suite was found for.
    /// </summary>
    /// <param name="suite">The project's suite.</param>
    /// <param name="run">The number of the CI run.</param>
    /// <param name="folder">Where it writes, under <see cref="Root"/>.</param>
    /// <param name="features">Its features.</param>
    /// <param name="calls">The calls they made.</param>
    /// <param name="kind">Where the run's id comes from (<see cref="Kinds"/>).</param>
    /// <param name="attempt">The attempt of the CI run.</param>
    /// <param name="second">How many seconds after the run's time it ended.</param>
    /// <param name="configure">What else its host sets.</param>
    /// <param name="saysItsRun">Whether the data file says which run it is, as every file from 5.36.5 on does.</param>
    /// <param name="branch">The branch the CI run is on.</param>
    public ProjectRun Run(string? suite, int run, string folder, Feature[] features, RequestResponseLog[] calls, string kind = "gh", int attempt = 1, int second = 0,
        Action<ReportConfigurationOptions>? configure = null, bool saysItsRun = true, string branch = "main")
    {
        var at = At(run, second);
        var ci = CiMetadataDetector.Detect(name => name == "GITHUB_REF_NAME" && kind.StartsWith("gh", StringComparison.Ordinal) ? branch : Env(kind, run, attempt)(name));
        var options = new ReportConfigurationOptions { SuiteName = suite, HistoryFilePath = Ledger, WriteHistoryLedger = false, HistoryBranch = "", HistoryRunId = HostId(kind, run) };
        configure?.Invoke(options);
        var target = Directory.CreateDirectory(In(folder)).FullName;
        // The salt of an id minted off CI is the machine and the process's folder, so two projects that end in one second get two ids only by that second.
        var context = HistoryRunContext.Create(features, calls, suite, ci, new DateTimeOffset(at), options, target, "5.37.0", _ => null, Root);
        Assert.NotNull(context);
        File.WriteAllText(Path.Combine(target, HistoryFormat.FragmentFileName), context.Fragment());
        var data = Path.Combine(target, "TestRunReport.json");
        File.WriteAllText(data, ReportGenerator.GenerateMergeableReportJson(features, at.AddSeconds(-30), at, null, null, null, null, WholeTestFlowVisualization.None, ci,
            trackedLogs: calls, suite: suite, environment: new RunEnvironment("Linux", ".NET 10.0"),
            shapeTemplates: options.HistoryShapeTemplates is { Count: > 0 } templates ? [.. templates] : null,
            runIds: saysItsRun ? [context.Run.Id] : null));
        return new ProjectRun(target, data, context.Run, context.Verdicts);
    }

    /// <summary>Records what the folders hold, as the job after the tests does.</summary>
    public Said Record(params string[] folders)
    {
        var said = History(_ => null, ["record", .. folders]);
        Assert.True(said.Exit == 0, said.ToString());
        return said;
    }

    // ─── The commands ──────────────────────────────────────────

    private static Said Ask(Func<TextWriter, TextWriter, int> command)
    {
        var (output, error) = (new StringWriter(), new StringWriter());
        var exit = command(output, error);
        return new Said(output.ToString(), error.ToString(), exit);
    }

    public Said History(Func<string, string?> env, params string[] args) =>
        Ask((output, error) => HistoryCommand.Run([.. args, "--history", Ledger], output, error, env));

    public Said History(params string[] args) => History(_ => null, args);

    public Said Query(Func<string, string?> env, params string[] args) =>
        Ask((output, error) => QueryCommand.Run(args, output, error, name => name == HistoryFormat.EnvironmentVariable ? Ledger : env(name), workingDirectory: Root));

    public static Said Ctrf(params string[] args) => Ask((output, error) => CtrfCommand.Run(args, output, error));

    /// <summary>What a merge wrote and said.</summary>
    public sealed record Merged(string Folder, string Data, Said Said)
    {
        public string Html => ReportHtml.Read(Path.Combine(Folder, "Combined.html"));
        public string LabsPage => Path.Combine(Folder, "Combined.labs.html") is var labs && File.Exists(labs) ? ReportHtml.Read(labs) : "";
        public string Digest => File.ReadAllText(Path.Combine(Folder, "Failures.md"));
        public string[] Records => [.. File.ReadLines(Path.Combine(Folder, "Failures.jsonl")).Where(l => l.Length > 0)];
        public JsonElement Root => JsonDocument.Parse(ReportFile.Read(Data)).RootElement;

        /// <summary>The features the data file holds, in its order.</summary>
        public FileFeature[] Features => FeaturesOf(Data);

        public string[] Diagnostics => [.. Root.GetProperty("diagnostics").EnumerateArray().Select(d => d.GetProperty("message").GetString()!)];

        /// <summary>What the labs page lists as new dependencies, and whose each is.</summary>
        public (string Pair, string Suite)[] NewDependencies =>
            [.. Regex.Matches(Regex.Match(LabsPage, "<h4>New dependencies .*?</ul>", RegexOptions.Singleline).Value.Replace("<wbr>", ""), "<li><code>([^<]*)</code> <span class=\"feature-suite\">([^<]*)</span>")
                .Select(m => (WebUtility.HtmlDecode(m.Groups[1].Value), WebUtility.HtmlDecode(m.Groups[2].Value)))];

        /// <summary>What the labs page says of each suite, a row each.</summary>
        public (string Suite, string Run, string Line)[] Suites =>
            [.. Regex.Matches(LabsPage.Replace("<wbr>", ""), "<tr><td>([^<]*)</td><td>([^<]*)</td><td>([^<]*)</td></tr>").Select(m => (WebUtility.HtmlDecode(m.Groups[1].Value), WebUtility.HtmlDecode(m.Groups[2].Value), WebUtility.HtmlDecode(m.Groups[3].Value)))];

        public string LineOf(string suite) => Suites.FirstOrDefault(s => s.Suite == suite).Line ?? "";
    }

    /// <summary>A merge into <paramref name="to"/>, read against the ledger once there is one, in the environment of a job of the run.</summary>
    public Merged Merge(Func<string, string?> env, string to, params string[] inputs)
    {
        var folder = In(to);
        if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        string[] history = File.Exists(Ledger) ? ["--history", Ledger] : [];
        var said = Ask((output, error) => MergeCommand.Run([.. inputs, "-o", Path.Combine(folder, "Combined.html"), .. history], output, error, env));
        Assert.True(said.Exit == 0, said.ToString());
        return new Merged(folder, ReportFile.Resolve(Path.Combine(folder, "Combined.json")), said);
    }

    // ─── A data file as a reader of the file sees it ───────────

    public sealed record FileScenario(string Name, string StableId, string Result);

    public sealed record FileFeature(string? Suite, string Name, FileScenario[] Scenarios, JsonElement Json)
    {
        public string? Text(string key) => Json.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        public string[] List(string key) => [.. ReportFile.Items(Json, key).Select(v => v.GetString()!)];
    }

    public static FileFeature[] FeaturesOf(string data)
    {
        var root = JsonDocument.Parse(ReportFile.Read(data)).RootElement;
        return [.. root.GetProperty("features").EnumerateArray().Select(f => new FileFeature(
            f.TryGetProperty("suite", out var suite) ? suite.GetString() : null, f.GetProperty("name").GetString()!,
            [.. f.GetProperty("scenarios").EnumerateArray().Select(s => new FileScenario(s.GetProperty("name").GetString()!, s.GetProperty("stableId").GetString()!, s.GetProperty("result").GetString()!))], f))];
    }

    /// <summary>The suite a file names at its root, or null.</summary>
    public static string? SuiteOf(string data) =>
        JsonDocument.Parse(ReportFile.Read(data)).RootElement.TryGetProperty("suite", out var suite) ? suite.GetString() : null;

    /// <summary>The id a project's own report gives a scenario.</summary>
    public static string IdIn(string data, string scenario) => FeaturesOf(data).SelectMany(f => f.Scenarios).Single(s => s.Name == scenario).StableId;
}
