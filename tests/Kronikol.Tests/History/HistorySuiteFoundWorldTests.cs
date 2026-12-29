using System.Globalization;
using System.Net;
using System.Text;
using Kronikol.History;
using Kronikol.Reports;
using Kronikol.Tool;
using Kronikol.Tracking;

namespace Kronikol.Tests.History;

/// <summary>
/// Random repositories whose projects had no suite until an upgrade, each recorded twice: as they were, and as they would have been had
/// each project had its name from its first run (#194). After the upgrade a run has to read the same history in both, wherever the ledger
/// it was recorded in did not lose something on the way (plans/SUITE_OF_A_RUN_PLAN.md 5.6). What it did lose, no world holds:
/// a line of several projects does not say whose a deleted test was, which of two projects' tests of one name passed, or that a project with
/// under half of today's tests was in it; a folder a project has not run in since is told by nine tenths of what it last held, as a run is
/// in a folder two projects are built into; of two renames of one id the file keeps the last; and a quarantine made under an id without a suite
/// is known from the ledger alone for as long as that has the line that says whose the id was, which <c>prune</c> may drop.
///
/// <para>The runs from before are in the lines of either form (#246), as the release that made them writes them, beside those of an ingest that
/// has no suite before or after, and now and then the ledger is written again by <c>compact</c> or cut by <c>prune</c>. Once every project has upgraded one more
/// is made, as a copy of another or with a few of its tests, which has none of its runs from before and takes none away.</para>
/// </summary>
public class HistorySuiteFoundWorldTests
{
    /// <summary>More worlds than a suite's run has time for: <c>KRONIKOL_WORLDS=2000</c>.</summary>
    private static readonly int Worlds = int.TryParse(Environment.GetEnvironmentVariable("KRONIKOL_WORLDS"), out var n) ? n : 4;

    private static readonly int First = int.TryParse(Environment.GetEnvironmentVariable("KRONIKOL_WORLDS_FROM"), out var n) ? n : 0;

    /// <summary>The releases from before: one whose lines name every scenario and call themselves, and one whose lines say what a run adds.</summary>
    private const string Before = "5.35.2", BeforeInSmallerLines = "5.38.1";
    private static readonly string Now = HistoryFormat.SuitesFoundSince.ToString();

    /// <summary>A lane that has no suite before the upgrade and none after it: what another runner's tests are ingested by.</summary>
    private const string Ingest = "an ingest";

    public enum Where
    {
        /// <summary>On developers' machines, each run appending to the repository's ledger itself: a project's in one folder, a large one's in two.</summary>
        Local,

        /// <summary>One project on CI, its fragments recorded by a later step, with pull requests.</summary>
        OneOnCi,

        /// <summary>Several projects of one CI run, which <c>history record</c> folds into one line while they have no suite.</summary>
        SeveralOnCi,

        /// <summary>The same where each writes the ledger itself: while they have no suite each lays its run over the line of the one before it, as a retry does.</summary>
        SeveralThatAppend,

        /// <summary>Two projects of much the same size built into one output folder on a developer's machine, run one after the other.</summary>
        InOneFolder,

        /// <summary>Several projects made from one template, so that many of their tests have one name, each in a workflow of its own: a push starts one CI run for each, of one commit.</summary>
        AWorkflowEach
    }

    private sealed class Test(string name, Random random, bool shared = false)
    {
        public string Name = name;
        public readonly HashSet<string> Names = [name];

        /// <summary>Whether other projects have a test of the name it had first.</summary>
        public readonly bool Shared = shared;

        /// <summary>Its id and its name in the last report that held it, which is where a person takes the id from.</summary>
        public (string Id, string Name)? Reported;

        /// <summary>Whether it was set aside under the id it has with a suite, which nothing said of the old one changes.</summary>
        public bool SetAside;
        public bool Fails;
        public int Calls = random.Next(3);
        public readonly double Flips = random.Next(4) == 0 ? 0.3 : 0.06;
    }

    private sealed class Project(string suite, bool alwaysNamed, int smallerFrom)
    {
        public readonly string Suite = suite;

        /// <summary>The release a run of it is on, which was changed once before the one that finds its suite, or never.</summary>
        public string PackageIn(int run) => Upgraded ? Now : run >= smallerFrom ? BeforeInSmallerLines : Before;
        public readonly bool AlwaysNamed = alwaysNamed;
        public readonly List<Test> Tests = [];

        /// <summary>How many more tests it may be given, and how many may be deleted, before it is not known by its earlier runs.</summary>
        public int Room, Spare;

        /// <summary>Whether it is run in two folders, and in which of them all of it was.</summary>
        public bool InTwo;
        public readonly HashSet<string> WholeIn = [];

        public bool Upgraded = alwaysNamed;
        public int Next;

        /// <summary>Whether it was made once every other project was on the new version: no run from before is its, whatever its tests are called.</summary>
        public bool MadeSince;
    }

    /// <summary>One of the two ledgers, with its companions.</summary>
    private sealed class Books(string directory, bool namedAllAlong)
    {
        public readonly bool NamedAllAlong = namedAllAlong;
        public string Ledger => Path.Combine(directory, "history.jsonl");
        public string Fragments(int run) => Path.Combine(directory, "fragments-" + run.ToString(CultureInfo.InvariantCulture));
        public readonly HistoryAliases Aliases = new();
        public readonly HistoryQuarantineList Quarantine = new();

        public string? SuiteOf(Project project) => project.Suite != Ingest && (NamedAllAlong || project.Upgraded) ? project.Suite : null;

        public void Save()
        {
            Directory.CreateDirectory(directory);
            Aliases.Save(HistoryAliases.PathBeside(Ledger));
            Quarantine.Save(HistoryQuarantineList.PathBeside(Ledger));
        }
    }

    private sealed class World(Where where, int seed) : IDisposable
    {
        private readonly Random _random = new(seed);

        /// <summary>What was added to a world since is drawn from here, so that a seed's story is the one it was.</summary>
        private readonly Random _added = new(seed + 1_000_003);
        private Project? _ingest;

        /// <summary>On how many systems a CI job runs every project, each leg with a report of its own; what fails on the first does not always on the second.</summary>
        private int _legs = 1;

        private static bool Fails(Test test, int leg) => test.Fails && (leg == 0 || test.Names.First().Sum(c => c) % 3 > 0);
        private readonly string _root = Directory.CreateTempSubdirectory("kronikol-suite-worlds").FullName;
        private readonly StringBuilder _story = new();
        private Books _asItWas = null!, _namedAllAlong = null!;
        private readonly List<Project> _projects = [];
        private readonly List<string> _shared = ["Handles the message", "Starts", "Stops"];
        public int Compared, Bridged, WithVerdicts;

        private readonly bool _offCi = where is Where.Local or Where.InOneFolder, _appends = where is not (Where.OneOnCi or Where.SeveralOnCi or Where.AWorkflowEach), _several = where is Where.SeveralOnCi or Where.SeveralThatAppend;

        public void Dispose()
        {
            try { Directory.Delete(_root, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        public void Play()
        {
            _asItWas = new Books(Path.Combine(_root, "was"), namedAllAlong: false);
            _namedAllAlong = new Books(Path.Combine(_root, "named"), namedAllAlong: true);
            var count = where switch { Where.OneOnCi => 1, Where.InOneFolder => 2, Where.AWorkflowEach => _random.Next(2, 5), _ => _random.Next(1, 5) };
            if (where == Where.AWorkflowEach)
                _shared.AddRange(["Responds", "Serves the docs", "Checks its health", "Says its version", "Reads its settings", "Refuses a stranger", "Limits a caller"]);
            for (var p = 0; p < count; p++)
            {
                var project = new Project($"Project{p}.Tests", alwaysNamed: p > 0 && where != Where.InOneFolder && _random.Next(4) == 0, SmallerFrom());
                foreach (var name in _shared.Where(_ => _random.Next(2) == 0))
                    project.Tests.Add(new Test(name, _random, shared: true));
                project.InTwo = where == Where.Local && _random.Next(4) == 0;
                for (var t = project.InTwo ? 33 : where switch { Where.InOneFolder => _random.Next(7, 10), Where.AWorkflowEach => _random.Next(1, 5), _ => _random.Next(2, 12) }; t > 0; t--)
                    project.Tests.Add(new Test($"Does {p}.{project.Next++}", _random));
                project.Room = _several ? project.Tests.Count - 1 : project.InTwo || where == Where.InOneFolder ? 2 : int.MaxValue;
                project.Spare = where != Where.Local ? 0 : project.InTwo ? 1 : int.MaxValue;
                _projects.Add(project);
                Say($"{project.Suite}{(project.AlwaysNamed ? " (always named)" : "")}: {string.Join(", ", project.Tests.Select(t => t.Name))}");
            }
            if (where == Where.SeveralOnCi && _added.Next(2) == 0)
            {
                _ingest = new Project(Ingest, alwaysNamed: false, SmallerFrom());
                // A test of a name another project has is read by whoever has it, as it was, so the ones without are the ones compared.
                var shares = _added.Next(3) == 0;
                foreach (var name in _shared.Where(_ => shares && _added.Next(3) == 0))
                    _ingest.Tests.Add(new Test(name, _added, shared: true));
                for (var t = _added.Next(3, 8); t > 0; t--)
                    _ingest.Tests.Add(new Test($"Opens {t}", _added));
            }
            var toolAt = _added.Next(2, 14);
            // The ingest runs on none of them, which would say of its tests that they are another project's.
            if (!_offCi && !_appends && _ingest is null && _added.Next(3) == 0)
                Say($"every project runs on {_legs = 2} legs");

            var upgradeAt = _random.Next(3, 12);
            for (var run = 1; run <= upgradeAt + _random.Next(3, 10); run++)
            {
                // All of a repository's projects move at once, with its one version of the package, or one by one.
                foreach (var project in _projects.Where(p => !p.Upgraded && run >= upgradeAt && (seed % 2 == 0 || _random.Next(2) == 0)))
                {
                    project.Upgraded = true;
                    Say($"-- {project.Suite} upgrades before run {run}");
                }
                if (_ingest is { Upgraded: false } && run >= toolAt)
                {
                    _ingest.Upgraded = true;
                    Say($"-- the tool is upgraded before run {run}");
                }
                if (_offCi)
                    foreach (var project in _projects.Where(p => p.MadeSince ? _added.Next(3) > 0 : where == Where.InOneFolder || _random.Next(3) > 0).OrderBy(p => p.MadeSince ? int.MaxValue : _random.Next()).ToList())
                        Step(run, [project]);
                else
                    Step(run, _projects.Where(p => p.MadeSince ? _added.Next(4) > 0 : count == 1 || _random.Next(6) > 0).ToList());
                WriteAgain(run);
                if (AllSaidTheirs && where != Where.InOneFolder && !_projects.Exists(p => p.MadeSince || p.InTwo) && _added.Next(4) == 0)
                    MakeOne(run);
            }
        }

        /// <summary>Whether every project that had no suite has said by now what its tests' ids were.</summary>
        private bool AllSaidTheirs => _projects.TrueForAll(p => p.AlwaysNamed || _ranSince.Contains(p));

        /// <summary>A project made from another one: a copy of it, or of a few of its tests, as of a template, with some of its own.</summary>
        private void MakeOne(int run)
        {
            var (from, few) = (_projects[_added.Next(_projects.Count)], _added.Next(2) == 0);
            var made = new Project($"Project{_projects.Count}.Tests", alwaysNamed: false, int.MaxValue) { Upgraded = true, MadeSince = true };
            made.Tests.AddRange(from.Tests.Take(few ? 2 : from.Tests.Count).Select(test => new Test(test.Name, _added)));
            for (var t = few ? _added.Next(1, 4) : 0; t > 0; t--)
                made.Tests.Add(new Test($"Does {_projects.Count}.{made.Next++}", _added));
            _projects.Add(made);
            Say($"-- {made.Suite} is made after run {run} from {from.Suite}: {string.Join(", ", made.Tests.Select(t => t.Name))}");
        }

        private int SmallerFrom() => _added.Next(3) switch { 0 => int.MaxValue, 1 => 1, _ => _added.Next(2, 10) };

        private void Say(string line) => _story.AppendLine(line);

        /// <summary>How far back a run reads: no further than the ledger was cut to, as the runs without a suite and those with one are each cut to that.</summary>
        private int _window = 50;

        /// <summary>The ledger written again: every line kept, or, where both hold the runs of one project and no others, the last of them.</summary>
        private void WriteAgain(int run)
        {
            var (again, cuts, window) = (_added.Next(6) == 0, _added.Next(2) == 0, _added.Next(4, 12));
            if (!again || !File.Exists(_asItWas.Ledger))
                return;
            cuts &= _projects is [{ InTwo: false }] && _ingest is null;
            if (cuts) _window = Math.Min(_window, window);
            Say($"-- {(cuts ? $"prune --window {window}" : "compact")} after run {run}");
            foreach (var books in new[] { _asItWas, _namedAllAlong })
            {
                var (output, error) = (new StringWriter(), new StringWriter());
                var exit = HistoryCommand.Run([.. cuts ? new[] { "prune", "--window", window.ToString(CultureInfo.InvariantCulture) } : ["compact"], "--history", books.Ledger], output, error, _ => null);
                Assert.True(exit == 0, $"{output}{error}{_story}");
            }
        }

        private int _second;

        private void Step(int run, List<Project> ran)
        {
            if (ran.Count == 0)
                return;
            var at = new DateTimeOffset(2026, 12, 1, 8, 0, 0, TimeSpan.Zero).AddHours(run).AddSeconds(_second++ % 50);
            var machine = ran[0].InTwo && _random.Next(3) == 0 ? "theirs" : "mine";
            var branch = !_offCi && _random.Next(4) == 0 ? "pr/" + _random.Next(2) : "main";
            var allSaidTheirs = AllSaidTheirs;
            var runs = ran.Select(project => (Project: project, Ran: Change(project, run, machine))).ToList();

            var read = new List<(Project Project, HistoryVerdicts Was, HistoryVerdicts Named, int Bridged, int Leg)>();
            foreach (var ((project, tests), leg) in runs.SelectMany(run => Enumerable.Range(0, _legs).Select(leg => (run, leg))))
            {
                Say($"run {run} {branch} {(_offCi ? machine : "ci")} {project.Suite}: {string.Join(" ", tests.Select(t => $"{t.Name}={(Fails(t, leg) ? 'F' : 'P')}{t.Calls}"))}");
                // One after the other, as the steps of a job are: a line is laid over by a later run alone.
                if (where == Where.SeveralThatAppend)
                    at = at.AddSeconds(40);
                var (was, bridged) = Run(_asItWas, project, tests, run, at, branch, machine, _appends, leg);
                var (named, _) = Run(_namedAllAlong, project, tests, run, at, branch, machine, _appends, leg);
                if (project is { Upgraded: true, AlwaysNamed: false })
                    read.Add((project, was, named, bridged, leg));
                if (project.AlwaysNamed)
                    Same(project, was, named, tests, exact: true);
                foreach (var test in tests)
                    test.Reported = (IdOf(_asItWas, project, test.Name), test.Name);
            }
            (HistoryVerdicts Was, HistoryVerdicts Named, DateTimeOffset At)? ingested = null;
            if (_ingest is not null && _added.Next(6) > 0)
            {
                foreach (var test in _ingest.Tests.Where(_ => _added.Next(8) == 0))
                    test.Fails = !test.Fails;
                Say($"run {run} {branch} ci {Ingest}: {string.Join(" ", _ingest.Tests.Select(t => $"{t.Name}={(t.Fails ? 'F' : 'P')}{t.Calls}"))}");
                var ended = at.AddMinutes(_added.Next(2) == 0 ? -1 : 1);
                ingested = (Run(_asItWas, _ingest, _ingest.Tests, run, ended, branch, machine, appends: false).Verdicts,
                    Run(_namedAllAlong, _ingest, _ingest.Tests, run, ended, branch, machine, appends: false).Verdicts, ended);
            }
            if (!_appends)
                foreach (var books in new[] { _asItWas, _namedAllAlong })
                    foreach (var workflow in where == Where.AWorkflowEach ? ran.Select(project => (Project?)project) : [null])
                    {
                        var (output, error) = (new StringWriter(), new StringWriter());
                        var exit = HistoryCommand.Run(["record", workflow is null ? books.Fragments(run) : Path.Combine(books.Fragments(run), workflow.Suite), "--history", books.Ledger], output, error, Env(run, branch, workflow));
                        Assert.True(exit == 0, $"{output}{error}{_story}");
                        Assert.DoesNotContain("renamed", output.ToString(), StringComparison.Ordinal);
                    }
            // What has no suite before or after the upgrade reads what it would have, once the projects it was recorded with have theirs.
            if (ingested is var (ingestWas, ingestNamed, ingestedAt) && allSaidTheirs && !_ingest!.Tests.Exists(t => t.Shared))
            {
                Compared++;
                Same(_ingest, ingestWas, ingestNamed, _ingest.Tests, exact: true);
                Say($"-- run {run} of {Ingest} is read again");
                Same(_ingest, Run(_asItWas, _ingest, _ingest.Tests, run, ingestedAt, branch, machine, appends: null).Verdicts, Run(_namedAllAlong, _ingest, _ingest.Tests, run, ingestedAt, branch, machine, appends: null).Verdicts, _ingest.Tests, exact: true);
            }
            foreach (var (project, was, named, bridged, leg) in read)
            {
                // Until each of them has run on the new version, a run of one's own workflow can be another's of the same names (plan 5.6).
                if (where == Where.AWorkflowEach && !allSaidTheirs)
                    continue;
                Compared++;
                Bridged += bridged;
                WithVerdicts += named.Scenarios.Count(s => s.Primary != HistoryVerdictKind.Stable) + named.Absent.Count + named.FailingOutside.Count;
                var tests = runs.Single(r => r.Project == project).Ran;
                Same(project, was, named, tests, exact: !_several);
                // Read again once it is recorded, as a gate behind the record step does, and from the ledger alone, with no report.
                Say($"-- run {run} of {project.Suite} is read again{(leg > 0 ? ", its second leg" : "")}");
                Same(project, Run(_asItWas, project, tests, run, at, branch, machine, appends: null, leg).Verdicts, Run(_namedAllAlong, project, tests, run, at, branch, machine, appends: null, leg).Verdicts, tests, exact: !_several);
                if (!_several && (!_setAsideBefore || File.ReadLines(_asItWas.Ledger).Any(HistoryJson.HasAliases)))
                    Assert.True(Asked(_asItWas, project) is var a && Asked(_namedAllAlong, project) is var b && a == b, $"world {where} {seed}, {project.Suite}, {tests.Count} tests{Environment.NewLine}AS IT WAS{Environment.NewLine}{Asked(_asItWas, project)}{Environment.NewLine}NAMED ALL ALONG{Environment.NewLine}{Asked(_namedAllAlong, project)}{Environment.NewLine}{_story}");
            }
        }

        /// <summary><c>kronikol query history</c> with no report, but for where the ledger is and what an id is.</summary>
        private string Asked(Books books, Project project)
        {
            var (output, error) = (new StringWriter(), new StringWriter());
            Assert.Equal(0, Kronikol.Query.QueryCommand.Run(["history", "--history", books.Ledger, "--suite", project.Suite, "--window", _window.ToString(CultureInfo.InvariantCulture)], output, error, _ => null));
            return System.Text.RegularExpressions.Regex.Replace(output.ToString().Replace(books.Ledger, "the ledger", StringComparison.Ordinal), "[0-9a-f]{16}", "an id");
        }

        /// <summary>What a commit changed of a project, and which of its tests ran.</summary>
        private List<Test> Change(Project project, int run, string machine)
        {
            foreach (var test in project.Tests)
            {
                if (_random.NextDouble() < test.Flips) test.Fails = !test.Fails;
                if (_random.Next(25) == 0) test.Calls = _random.Next(4);
            }
            var justUpgraded = project is { Upgraded: true, AlwaysNamed: false } && _ranSince.Add(project);
            var settled = _offCi || !_projects.Exists(p => p.Upgraded != p.AlwaysNamed) || _projects.TrueForAll(p => p.Upgraded);
            if (settled && !justUpgraded)
            {
                if (_random.Next(5) == 0 && project.Room-- > 0) project.Tests.Add(new Test($"Does {project.Suite[7]}.{project.Next++}", _random));
                if (_random.Next(8) == 0 && project.Tests.Count > 4 && (project.Upgraded || project.Spare-- > 0)) project.Tests.RemoveAt(_random.Next(project.Tests.Count));
                if (_random.Next(8) == 0) Rename(project, project.Tests[_random.Next(project.Tests.Count)]);
                if (_random.Next(8) == 0) SetAside(project, project.Tests[_random.Next(project.Tests.Count)], run);
            }
            // A few of its tests alone. Not on CI in its first run on the new version, which knows of no others, nor where a few of them in a
            // line of several projects, or in a folder of two, are not told from another's of the same names.
            var filtered = _random.Next(6) == 0 && where switch
            {
                Where.Local => !project.InTwo || project.WholeIn.Contains(machine),
                Where.OneOnCi => !justUpgraded,
                _ => project.Upgraded && !justUpgraded
            };
            if (!filtered)
            {
                project.WholeIn.Add(machine);
                return [.. project.Tests];
            }
            // On one's own machine that can be a test that is new and has never run.
            if (where == Where.Local && !project.InTwo && _random.Next(2) == 0 && project.Tests.Find(t => t.Reported is null) is { } written)
                return [written];
            var known = project.Tests.Find(t => t.Reported is not null) ?? project.Tests[0];
            return [.. project.Tests.Where(t => t == known || _random.Next(3) == 0)];
        }

        /// <summary>Whether a test was set aside under an id without a suite.</summary>
        private bool _setAsideBefore;

        /// <summary>The projects that have run on the new version.</summary>
        private readonly HashSet<Project> _ranSince = [];

        private void Rename(Project project, Test test)
        {
            if (test.Reported is not var (id, was) || _asItWas.Aliases.Mappings.ContainsKey(id))
                return;
            var name = $"Does {project.Suite[7]}.{project.Next++} now";
            _asItWas.Aliases.Add(id, IdOf(_asItWas, project, name));
            _namedAllAlong.Aliases.Add(IdOf(_namedAllAlong, project, was), IdOf(_namedAllAlong, project, name));
            Say($"-- {project.Suite}: {test.Name} is renamed {name}");
            test.Names.Add(test.Name = name);
        }

        private void SetAside(Project project, Test test, int run)
        {
            if (test.Reported is not var (id, was))
                return;
            void Add(Books books, string of) => books.Quarantine.Add(of, $"ticket {run}", "team", new DateOnly(2026, 11, 1), null);
            Add(_asItWas, id);
            test.SetAside |= id == IdOf(_namedAllAlong, project, was);
            _setAsideBefore |= !test.SetAside;
            // Under an id without a suite it is that of every project that had none, before the upgrade as after it.
            foreach (var one in test.SetAside ? [project] : _projects.Where(p => !p.AlwaysNamed && !p.MadeSince && !p.Tests.Exists(t => t.SetAside && t.Names.Contains(was))))
                Add(_namedAllAlong, IdOf(_namedAllAlong, one, was));
            Say($"-- {project.Suite}: {test.Name} is quarantined{(test.SetAside ? "" : ", for every project without a suite")}");
        }

        private static string IdOf(Books books, Project project, string name) => ScenarioStableId.Compute(books.SuiteOf(project), "Messages", name);

        private Func<string, string?> Env(int run, string branch, Project? workflow = null) => name => name switch
        {
            "GITHUB_ACTIONS" => "true",
            "GITHUB_RUN_ID" => (workflow is null ? 9000 + run : 9000 + 10 * run + _projects.IndexOf(workflow)).ToString(CultureInfo.InvariantCulture),
            "GITHUB_RUN_ATTEMPT" => "1",
            "GITHUB_REF_NAME" => branch,
            "GITHUB_BASE_REF" => branch == "main" ? null : "main",
            "GITHUB_EVENT_NAME" => branch == "main" ? "push" : "pull_request",
            "GITHUB_HEAD_REF" => branch == "main" ? null : branch,
            "GITHUB_SHA" => "abc" + run.ToString(CultureInfo.InvariantCulture),
            "GITHUB_REPOSITORY" => "x/y",
            _ => null
        };

        /// <summary>A run in process: what it reads, and its line where it <paramref name="appends"/> one, its fragment where it does not, and neither where it is read again.</summary>
        private (HistoryVerdicts Verdicts, int Bridged) Run(Books books, Project project, List<Test> tests, int run, DateTimeOffset at, string branch, string machine, bool? appends, int leg = 0)
        {
            books.Save();
            if (!File.Exists(books.Ledger))
                File.WriteAllText(books.Ledger, HistoryJson.HeaderLine(Before) + "\n");
            var suite = books.SuiteOf(project);
            var env = _offCi ? _ => null : Env(run, branch, where == Where.AWorkflowEach ? project : null);
            var features = new[]
            {
                new Feature
                {
                    DisplayName = "Messages",
                    Scenarios = tests.Select(t => new Scenario
                    {
                        Id = t.Name, DisplayName = t.Name, Result = Fails(t, leg) ? ExecutionResult.Failed : ExecutionResult.Passed, ErrorMessage = Fails(t, leg) ? "boom in " + t.Name : null,
                        Duration = TimeSpan.FromMilliseconds(20 + t.Name.Length)
                    }).ToArray()
                }
            };
            var options = new ReportConfigurationOptions
            {
                HistoryFilePath = books.Ledger, HistoryMinRuns = 3, HistoryWindow = _window, WriteHistoryLedger = appends == true,
                HistoryRunId = _offCi ? HistoryRunBuilder.RunId(null, at, machine + "|" + (where == Where.InOneFolder ? "out" : project.Suite)) : null
            };
            // Each is a process of its own.
            HistoryRunContext.ForgetAppendsForTests(books.Ledger);
            var context = HistoryRunContext.Create(features, Logs(tests, at), suite, CiMetadataDetector.Detect(env), at, options, _root, project.PackageIn(run), null, env, _root,
                suiteIsNewlyFound: suite is not null && !books.NamedAllAlong && !project.AlwaysNamed)!;
            if (appends == true)
                Assert.True(context.Append()!.Outcome is HistoryAppendOutcome.Appended or HistoryAppendOutcome.Amended, _story.ToString());
            else if (appends == false)
            {
                var folder = Directory.CreateDirectory(Path.Combine(books.Fragments(run), project.Suite, "leg" + leg.ToString(CultureInfo.InvariantCulture))).FullName;
                File.WriteAllText(Path.Combine(folder, HistoryFormat.FragmentFileName), context.Fragment());
            }
            return (context.Verdicts!, context.Ledger!.PriorRuns(context.Run, context.Verdicts!.Stream, 50).Count(r => r.RecordedRoster is not null));
        }

        private static RequestResponseLog[] Logs(List<Test> tests, DateTimeOffset at) =>
            [.. tests.SelectMany(t => Enumerable.Range(0, t.Calls).SelectMany(call =>
            {
                var (trace, pair, uri) = (Guid.NewGuid(), Guid.NewGuid(), new Uri("http://orders/" + (char)('a' + call)));
                return new[]
                {
                    new RequestResponseLog(t.Name, t.Name, HttpMethod.Get, "", uri, [], "Orders", "Tests", RequestResponseType.Request, trace, pair, false) { Timestamp = at.AddSeconds(-9) },
                    new RequestResponseLog(t.Name, t.Name, HttpMethod.Get, "", uri, [], "Orders", "Tests", RequestResponseType.Response, trace, pair, false, HttpStatusCode.OK) { Timestamp = at.AddSeconds(-8) }
                };
            }))];

        /// <summary>
        /// Whether both ledgers say the same of a run. <paramref name="exact"/> is not for a line folded from several projects: what it says
        /// of a test two of them have, or had until one was renamed, is read only where they agree, so the tests only this one ever had are
        /// what is compared.
        /// </summary>
        private void Same(Project project, HistoryVerdicts was, HistoryVerdicts named, List<Test> tests, bool exact)
        {
            var others = _projects.Where(p => p != project && !p.MadeSince && !project.MadeSince).SelectMany(p => p.Tests).Concat(project.Tests.Where(t => t.Shared)).Select(t => t.Name)
                .Concat(project.MadeSince ? [] : _shared).ToHashSet(StringComparer.Ordinal);
            string Told(HistoryVerdicts verdicts)
            {
                var text = new StringBuilder();
                text.AppendLine($"{verdicts.Stream}: against {string.Join(" ", verdicts.Runs.SkipLast(1).Select(r => r.RunId + (exact && r.Partial ? "(partial)" : "")))}{(verdicts.Partial ? " PARTIAL" : "")}");
                foreach (var s in verdicts.Scenarios.Where(s => exact || !others.Contains(s.Name)))
                    text.AppendLine($"  {s.Name}: {string.Join(",", s.Verdicts.Order())} {string.Concat(s.Points.Select(p => p.Result))} {s.Evidence} {string.Join(",", s.Points.Select(p => p.Calls))} {string.Join(",", s.Points.Select(p => p.DurationMs))} {s.Quarantine?.Reason}");
                text.AppendLine("  absent: " + string.Join(", ", verdicts.Absent.Select(a => a.Name).Where(name => exact || !others.Contains(name)).Order(StringComparer.Ordinal)));
                text.AppendLine("  outside: " + string.Join(", ", verdicts.FailingOutside.Select(o => $"{o.Name} {o.RunId}").Where(name => exact || !others.Any(name.StartsWith)).Order(StringComparer.Ordinal)));
                if (exact)
                    text.AppendLine("  new dependencies: " + string.Join(", ", verdicts.NewDependencies) + $"; the last whole run had {verdicts.PreviousFullCount}");
                return text.ToString();
            }

            var (a, b) = (Told(was), Told(named));
            Assert.True(a == b, $"world {where} {seed}, {project.Suite}, {tests.Count} tests{Environment.NewLine}AS IT WAS{Environment.NewLine}{a}{Environment.NewLine}NAMED ALL ALONG{Environment.NewLine}{b}{Environment.NewLine}{_story}");
        }
    }

    [Theory]
    [InlineData(Where.Local)]
    [InlineData(Where.OneOnCi)]
    [InlineData(Where.SeveralOnCi)]
    [InlineData(Where.SeveralThatAppend)]
    [InlineData(Where.InOneFolder)]
    [InlineData(Where.AWorkflowEach)]
    public void A_project_reads_after_the_upgrade_what_it_would_have_read_with_a_name_all_along(Where where)
    {
        var (compared, bridged, verdicts) = (0, 0, 0);
        var differing = new List<(int Seed, string What)>();
        for (var seed = First; seed < First + Worlds; seed++)
        {
            using var world = new World(where, seed);
            try
            {
                world.Play();
            }
            catch (Xunit.Sdk.XunitException difference)
            {
                differing.Add((seed, difference.Message));
            }
            compared += world.Compared;
            bridged += world.Bridged;
            verdicts += world.WithVerdicts;
        }

        Assert.True(differing.Count == 0, $"{differing.Count} of {Worlds} worlds read otherwise: {string.Join(", ", differing.Select(d => d.Seed))}{Environment.NewLine}{string.Join(Environment.NewLine, differing.Take(4).Select(d => d.What))}");
        // That they were about something: runs from before were read, and there was something to say.
        Assert.InRange(compared, Worlds, int.MaxValue);
        Assert.InRange(bridged, Worlds * 3, int.MaxValue);
        Assert.InRange(verdicts, Worlds * 3, int.MaxValue);
        TestContext.Current.TestOutputHelper?.WriteLine($"{where}: {Worlds} worlds, {compared} runs compared, {bridged} runs from before read, {verdicts} verdicts");
    }
}
