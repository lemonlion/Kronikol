using System.Globalization;
using System.Text;
using Kronikol;
using Kronikol.History;
using Kronikol.Query;
using Kronikol.Reports;
using Kronikol.Tool;
using Kronikol.Tracking;

namespace Exp;

/// <summary>One scenario as a project ran it.</summary>
public sealed record T(string Feature, string Name, char Result = 'P', double Ms = 100, string[]? Calls = null)
{
    /// <summary>The key its id is computed from where that is not its name.</summary>
    public string? Key { get; init; }
    public string? Error { get; init; }
}

/// <summary>A story played in one of two ways: as it was, or with every project's name known from its first run.</summary>
public sealed class Sim : IDisposable
{
    public static readonly string Old = "5.38.1", New = HistoryFormat.SuitesFoundSince.ToString();
    public readonly bool Named;
    public readonly string Root;
    public string Ledger => Path.Combine(Root, ".kronikol", "history.jsonl");
    private int _folder;

    public Sim(bool named, string? root = null)
    {
        Named = named;
        Root = root ?? Directory.CreateTempSubdirectory("kr2-").FullName;
        Directory.CreateDirectory(Path.Combine(Root, ".kronikol"));
    }

    private bool _kept;
    /// <summary>The folder is somebody else's.</summary>
    public void Keep() => _kept = true;

    public void Dispose()
    {
        if (_kept) return;
        try { Directory.Delete(Root, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    public static Feature[] Model(IEnumerable<T> tests, List<RequestResponseLog>? calls = null, DateTimeOffset? at = null)
    {
        var clock = at ?? DateTimeOffset.UnixEpoch;
        return [.. tests.GroupBy(t => t.Feature).Select(g => new Feature
        {
            DisplayName = g.Key,
            Scenarios = [.. g.Select(t =>
            {
                var id = Guid.NewGuid().ToString("N");
                foreach (var call in t.Calls ?? [])
                {
                    var parts = call.Split(' ');
                    var uri = new Uri("http://" + parts[2].ToLowerInvariant() + parts[1]);
                    var (trace, pair) = (Guid.NewGuid(), Guid.NewGuid());
                    calls?.Add(new RequestResponseLog(t.Name, id, new HttpMethod(parts[0]), "", uri, [], parts[2], "Shop Api", RequestResponseType.Request, trace, pair, false) { Timestamp = clock });
                    calls?.Add(new RequestResponseLog(t.Name, id, new HttpMethod(parts[0]), "", uri, [], parts[2], "Shop Api", RequestResponseType.Response, trace, pair, false, System.Net.HttpStatusCode.OK) { Timestamp = clock.AddMilliseconds(5) });
                    clock = clock.AddMilliseconds(10);
                }
                return new Scenario
                {
                    Id = id, DisplayName = t.Name, Duration = TimeSpan.FromMilliseconds(t.Ms),
                    StableIdKey = t.Key is { } key ? new ScenarioIdKey(key, null, null) : null,
                    Result = t.Result switch { 'F' => ExecutionResult.Failed, 'S' => ExecutionResult.Skipped, _ => ExecutionResult.Passed },
                    ResultDefaulted = t.Result == '?',
                    ErrorMessage = t.Result == 'F' ? t.Error ?? "Expected 201 but found 500" : null
                };
            })]
        })];
    }

    /// <summary>A CI run's metadata on a branch.</summary>
    /// <param name="commit">What the run is of; a commit of its own when null, which no two workflows of one push have.</param>
    public static CiMetadata Gh(int run, string branch = "main", int attempt = 1, int? commit = null) =>
        new(CiEnvironment.GitHubActions, run.ToString(CultureInfo.InvariantCulture), branch, "abc" + (commit ?? run).ToString("0000", CultureInfo.InvariantCulture), null, "o/r", run.ToString(CultureInfo.InvariantCulture), attempt.ToString(CultureInfo.InvariantCulture));

    public static DateTimeOffset At(int run, int second = 0) => new DateTimeOffset(2026, 11, 1, 10, 0, 0, TimeSpan.Zero).AddHours(run).AddSeconds(second);

    public static string LocalId(int run, string folder, int second = 0) => HistoryRunBuilder.RunId(null, At(run, second), "machine|" + folder);

    /// <summary>
    /// One process of a project: reads the ledger as a test job does and gives its verdicts and its fragment.
    /// </summary>
    /// <param name="project">The assembly's name.</param>
    /// <param name="upgraded">Whether it runs on the Kronikol that finds every suite.</param>
    /// <param name="always">Whether its suite was always found (a name set by hand, or a lone deps.json).</param>
    public HistoryRunContext Process(string project, IEnumerable<T> tests, bool upgraded, CiMetadata? ci, DateTimeOffset at, bool always = false, string? runId = null, string? ledger = null,
        Action<ReportConfigurationOptions>? configure = null, Func<string, string?>? env = null, bool writes = false, string? suiteName = null, string? version = null)
    {
        var options = new ReportConfigurationOptions { HistoryFilePath = ledger ?? Ledger, WriteHistoryLedger = writes, HistoryRunId = runId };
        configure?.Invoke(options);
        var logs = new List<RequestResponseLog>();
        var features = Model(tests, logs, at.AddSeconds(-20));
        var suite = suiteName ?? (Named || upgraded || always ? project : null);
        var newly = !Named && !always && suiteName is null && upgraded;
        var rules = options.HistoryShapes ? HistoryShapeRules.Create(options.HistoryShapeTemplates) : null;
        HistoryRunContext.ForgetAppendsForTests();
        return HistoryRunContext.Create(features, [.. logs], suite, ci, at, options, Root, version ?? (upgraded ? New : Old), rules, env ?? (_ => null), Root, suiteIsNewlyFound: newly)
               ?? throw new InvalidOperationException("no context");
    }

    /// <summary>Writes fragments as the jobs of one CI run leave them, a folder each, and records them as the History action does.</summary>
    public string Record(IEnumerable<(string Folder, HistoryRunContext Context)> parts, Func<string, string?>? env = null, bool acceptRenames = false, string? ledger = null)
    {
        var root = Path.Combine(Root, "f" + (_folder++).ToString(CultureInfo.InvariantCulture));
        foreach (var (folder, context) in parts)
        {
            var at = Path.Combine(root, folder);
            Directory.CreateDirectory(at);
            File.WriteAllText(Path.Combine(at, "History.run.json"), context.Fragment());
        }
        var said = Tool(env, ["record", root, .. acceptRenames ? new[] { "--accept-renames" } : [], "--history", ledger ?? Ledger]);
        Directory.Delete(root, true);
        if (said.Exit != 0) throw new InvalidOperationException("record: " + said);
        return said.Out;
    }

    public sealed record Said(int Exit, string Out, string Err)
    {
        public override string ToString() => $"exit {Exit}\n{Out}\n{Err}";
    }

    public Said Tool(Func<string, string?>? env, params string[] args)
    {
        var (o, e) = (new StringWriter(), new StringWriter());
        var exit = HistoryCommand.Run(args, o, e, env ?? (_ => null));
        return new Said(exit, o.ToString(), e.ToString());
    }

    public Said History(params string[] args) => Tool(null, [.. args, "--history", Ledger]);

    public Said Query(params string[] args)
    {
        var (o, e) = (new StringWriter(), new StringWriter());
        var exit = QueryCommand.Run(args, o, e, name => name == HistoryFormat.EnvironmentVariable ? Ledger : null, workingDirectory: Root);
        return new Said(exit, o.ToString(), e.ToString());
    }

    public HistoryLedger Read(int window = 50, string? ledger = null) => HistoryLedgerReader.Read(ledger ?? Ledger, window).Ledger!;

    public HistoryQuarantineList Quarantines => HistoryQuarantineList.Load(HistoryQuarantineList.PathBeside(Ledger));
    public HistoryAliases Renames => HistoryAliases.Load(HistoryAliases.PathBeside(Ledger));

    /// <summary>The gate's reading of the runs of a report whose fragments are beside it: the reading of `gate`, `query history` and `query failures`.</summary>
    public HistoryVerdicts GateOf(HistoryFragment fragment, string? branch = null, int window = 50)
    {
        var ledger = Read(window + 1);
        IReadOnlyList<SuiteRun> runs = [new SuiteRun(fragment, [.. Enumerable.Range(0, fragment.Roster.Count)], true)];
        runs = ReportHistory.InLedger(ledger, runs, Renames);
        return HistorySuites.Analyse(ledger, runs, new HistoryAnalysisOptions { Branch = branch, Window = window }, Quarantines, Renames);
    }

    /// <summary>The same of a merged report, which has no fragment: its runs are built again, without the ids they had, and one a suite.</summary>
    public HistoryVerdicts MergedGateOf(IReadOnlyList<HistoryFragment> fragments, string? branch = null, bool newlyKnown = true, int window = 50)
    {
        var ledger = Read(window + 1);
        var folded = HistoryFold.Fold(fragments);
        var row = 0;
        var runs = new List<SuiteRun>();
        foreach (var each in folded)
        {
            var run = each.Run with
            {
                Shards = 1, Partial = null, Ids = [each.Run.Id]
            };
            runs.Add(new SuiteRun(new HistoryFragment(HistoryFormat.Version, each.Roster, run, each.Shapes), [.. Enumerable.Range(row, each.Roster.Count)], true));
            row += each.Roster.Count;
        }
        return HistorySuites.Analyse(ledger, ReportHistory.InLedger(ledger, runs, Renames), new HistoryAnalysisOptions { Branch = branch, Window = window }, Quarantines, Renames);
    }

    /// <summary>What the gate says of a reading, by its own rule: the new failures it trips on.</summary>
    public static List<string> NewFailures(HistoryVerdicts verdicts) =>
        [.. verdicts.Scenarios.Where(e => e.Current == 'F' && !e.Has(HistoryVerdictKind.Quarantined) && !e.Has(HistoryVerdictKind.Flaky)
                                          && (e.Has(HistoryVerdictKind.Broke) || e.Has(HistoryVerdictKind.New) || e.Has(HistoryVerdictKind.Unknown)))
            .Select(e => $"{e.Feature} › {e.Name}#{e.Slot}").Order(StringComparer.Ordinal)];

    /// <summary>A reading as text that has no id in it: what two ways of playing a story are compared by.</summary>
    public static List<string> Lines(HistoryVerdicts verdicts, bool evidence = true, bool runs = true)
    {
        var lines = new List<string> { $"against {verdicts.RunsRecorded} on {verdicts.Stream}, partial {verdicts.Partial}, of {verdicts.PreviousFullCount}, cold {verdicts.ColdStart}" };
        lines.AddRange(verdicts.Scenarios.Select(e => $"{e.Feature} › {e.Name}#{e.Slot}: {e.VerdictNames} {e.Series} seen {e.RunsSeen}" + (evidence ? " — " + e.Evidence : "")).Order(StringComparer.Ordinal));
        lines.AddRange(verdicts.Absent.Select(a => $"absent {a.Feature} › {a.Name}, last in {a.LastRunId}").Order(StringComparer.Ordinal));
        lines.AddRange(verdicts.FailingOutside.Select(a => $"outside {a.Feature} › {a.Name}, in {a.RunId}, {a.RunsAgo} ago").Order(StringComparer.Ordinal));
        lines.AddRange(verdicts.NewDependencies.Select(d => "dependency " + d));
        if (runs)
            lines.AddRange(verdicts.Runs.Select(r => $"run {r.RunId} {r.Passed}/{r.Failed}/{r.Total}{(r.Partial ? " partial" : "")}{(r.Degraded ? " degraded" : "")}"));
        lines.Add("gate " + (NewFailures(verdicts) is { Count: > 0 } tripped ? "FAILED: " + string.Join(", ", tripped) : "passed"));
        return lines;
    }

    /// <summary>The lines only one of two readings has.</summary>
    public static List<string> Differ(IReadOnlyList<string> was, IReadOnlyList<string> named) =>
        [.. was.Except(named).Select(l => "  as it was:       " + l), .. named.Except(was).Select(l => "  named all along: " + l)];
}

public static class Program
{
    public static int Main(string[] args)
    {
        Environment.SetEnvironmentVariable("KRONIKOL_HISTORY", null);
        var name = args.Length > 0 ? args[0] : "";
        var story = typeof(Program).Assembly.GetTypes().SelectMany(t => t.GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static))
            .FirstOrDefault(m => m.GetCustomAttributes(typeof(StoryAttribute), false).Length > 0 && m.Name == name);
        if (story is null)
        {
            foreach (var m in typeof(Program).Assembly.GetTypes().SelectMany(t => t.GetMethods()).Where(m => m.GetCustomAttributes(typeof(StoryAttribute), false).Length > 0))
                Console.WriteLine(m.DeclaringType!.Name + "." + m.Name);
            return 2;
        }
        var watch = System.Diagnostics.Stopwatch.StartNew();
        story.Invoke(null, [args.Skip(1).ToArray()]);
        Console.WriteLine($"[{name}: {watch.Elapsed.TotalSeconds:0.0} s]");
        return 0;
    }
}

[AttributeUsage(AttributeTargets.Method)]
public sealed class StoryAttribute : Attribute;
