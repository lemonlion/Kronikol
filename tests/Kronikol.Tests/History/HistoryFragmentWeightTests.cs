using System.Net;
using System.Runtime.CompilerServices;
using Kronikol.History;
using Kronikol.Query;
using Kronikol.Reports;
using Kronikol.Tool;
using Kronikol.Tracking;
using DependencyCategories = Kronikol.Constants.DependencyCategories;

namespace Kronikol.Tests.History;

/// <summary>
/// What a run writes into its fragment (plans/HISTORY_SIZE_PLAN.md 5.1 a and b). The raw calls let a reader fingerprint a run
/// under the consumer's templates as an earlier run had them, and were most of the fragment: 31.4 of 33.4 MB on a shard of
/// 2,436 scenarios. A run that read its ledger has done that itself, for every rule any line of its suite was made under, so
/// only a run that read none, in a suite that has templates, still carries them. The run bridges every rule Kronikol keeps
/// all the same, since two shards on two versions fold through one of those bridges, and pays only for what differs.
/// </summary>
public class HistoryFragmentWeightTests : IDisposable
{
    private static readonly DateTimeOffset At = new(2026, 12, 27, 9, 0, 0, TimeSpan.Zero);
    private readonly string _dir = Directory.CreateTempSubdirectory("kronikol-fragment-weight").FullName;
    private string Ledger => Path.Combine(_dir, "ledger", "history.jsonl");

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    // The per-run part of the cache key is "tenant{n}x": each pattern folds it, in its own words.
    private static readonly HistoryShapeTemplate Narrow = new(@"tenant\d+x", "{tenant}");
    private static readonly HistoryShapeTemplate Wide = new(@"key-tenant\d+x", "key-{tenant}");
    private static readonly HistoryShapeTemplate Third = new(@"tenant\d+x$", "{who}");

    private static string HashOf(params HistoryShapeTemplate[] templates) => HistoryShapeRules.Create(templates)!.Hash;

    private static Feature[] Features() =>
    [
        new Feature { DisplayName = "Cache", Scenarios = [new Scenario { Id = "t1", DisplayName = "Read the menu", Result = ExecutionResult.Passed }] }
    ];

    private static RequestResponseLog[] Pair(OneOf<HttpMethod, string> method, string uri, string service, string? content = null, string? category = null)
    {
        var pair = Guid.NewGuid();
        return
        [
            new RequestResponseLog("t", "t1", method, content, new Uri(uri), [], service, "Caller", RequestResponseType.Request, Guid.NewGuid(), pair, TrackingIgnore: false, DependencyCategory: category),
            new RequestResponseLog("t", "t1", method, null, new Uri(uri), [], service, "Caller", RequestResponseType.Response, Guid.NewGuid(), pair, TrackingIgnore: false, StatusCode: HttpStatusCode.OK, DependencyCategory: category)
        ];
    }

    /// <summary>
    /// A run on <paramref name="branch"/>, given <paramref name="ledger"/> to read; null for a run that is given none. It reads
    /// <paramref name="path"/> under a cache key holding <paramref name="tenant"/>, the run's own number unless another is given.
    /// </summary>
    private HistoryRunContext Run(int n, HistoryShapeTemplate[] templates, string? ledger, string branch = "main", string path = "menu", int window = 50, int? tenant = null)
    {
        var options = new ReportConfigurationOptions { HistoryFilePath = ledger, HistoryBranch = "", HistoryMinRuns = 2, HistoryWindow = window };
        foreach (var template in templates)
            options.HistoryShapeTemplates.Add(template);
        var id = n.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var ci = new CiMetadata(CiEnvironment.GitHubActions, id, branch, "abc" + id, null, "o/r", id, "1");
        var context = HistoryRunContext.Create(Features(), Pair(HttpMethod.Get, $"http://cache/{path}/key-tenant{tenant ?? n}x", "Cache"), "Suite", ci, At.AddHours(n), options,
            _dir, "5.36.0", _ => null, _dir)!;
        // No ledger named, and none found above a directory of its own under the system's temporary folder.
        Assert.Equal(ledger is null, context.Location.Path is null);
        return context;
    }

    private void Append(int n, HistoryShapeTemplate[] templates, string branch = "main", int? tenant = null) =>
        Assert.Equal(HistoryAppendOutcome.Appended, Run(n, templates, Ledger, branch, tenant: tenant).Append()!.Outcome);

    /// <summary>The run's fragment and its report in a directory of their own, for record, import, gate and query history.</summary>
    private string Report(HistoryRunContext context, int run, string branch = "main")
    {
        var directory = Path.Combine(_dir, "run" + run);
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, HistoryFormat.FragmentFileName), context.Fragment());
        File.WriteAllText(Path.Combine(directory, "TestRunReport.json"), $$"""
            {
              "kronikolVersion": "5.36.0", "formatVersion": 1, "suite": "Suite",
              "startTime": "2026-12-27T09:00:00Z", "endTime": "2026-12-27T13:00:00Z",
              "ciMetadata": { "provider": "GitHubActions", "buildNumber": "{{run}}", "branch": "{{branch}}", "commitSha": "abc1234", "pipelineUrl": null, "repository": "o/r", "runId": "{{run}}", "runAttempt": "1" },
              "features": [ { "name": "Cache", "labels": [], "scenarios": [
                { "id": "t1", "stableId": "{{context.Roster.Ids[0]}}", "name": "Read the menu", "result": "Passed", "durationSeconds": 0.1, "labels": [], "categories": [], "steps": [], "httpInteractions": [] }
              ] } ]
            }
            """);
        return directory;
    }

    // ─── a. Raw calls only where a reader can need them ─────────

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_run_that_read_its_ledger_writes_no_raw_calls(bool edited)
    {
        // With an edit of the templates in its window too: the run fingerprints itself under the earlier ones.
        for (var n = 1; n <= 3; n++)
            Append(n, [Narrow]);

        var context = Run(4, edited ? [Wide] : [Narrow], Ledger);

        var fragment = HistoryFragment.Parse(context.Fragment());
        Assert.Null(fragment.RawCalls);
        Assert.DoesNotContain("rawCalls", context.Fragment(), StringComparison.Ordinal);
        Assert.Contains(HistoryBridge.RuleKey(InteractionShape.Version, HashOf(Narrow)), fragment.Run.Bridge!.Keys.Append(HistoryBridge.RuleOf(fragment.Run)));
    }

    [Fact]
    public void A_run_with_no_templates_writes_none()
    {
        // No ledger, and nothing of the consumer's to edit: every reader has the kept rules' bridges, and needs no more.
        Assert.Null(HistoryFragment.Parse(Run(1, [], ledger: null).Fragment()).RawCalls);
        Assert.Null(HistoryFragment.Parse(Run(1, [], Ledger).Fragment()).RawCalls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_run_with_templates_that_read_no_ledger_still_writes_them(bool pathWithNoFileYet)
    {
        // A path with no file yet is an empty ledger to read against, and says nothing of what an earlier run was made under.
        var context = Run(1, [Narrow], pathWithNoFileYet ? Ledger : null);

        var raw = Assert.IsType<HistoryRawCalls>(HistoryFragment.Parse(context.Fragment()).RawCalls);
        Assert.Contains(raw.At(0), call => call.Path == "/menu/key-tenant1x");
    }

    [Fact]
    public void A_ledger_that_holds_no_run_of_the_suite_says_nothing_of_its_templates()
    {
        // A file another test project of the job has just made, say, because the real ledger could not be fetched.
        Append(1, [Wide]);
        File.WriteAllText(Ledger, File.ReadAllText(Ledger).Replace("\"suite\":\"Suite\"", "\"suite\":\"Another\"", StringComparison.Ordinal));

        Assert.NotNull(HistoryFragment.Parse(Run(2, [Narrow], Ledger).Fragment()).RawCalls);
    }

    [Fact]
    public void Templates_no_branch_has_used_in_its_last_runs_are_no_longer_bridged()
    {
        // Every set a line ever held would be fingerprinted under at the end of every run, for as long as the ledger lives.
        Append(1, [Third]);
        Append(2, [Narrow], "quiet");
        for (var n = 3; n <= 53; n++) Append(n, [Wide]);

        Assert.Equal([HashOf(Narrow), HashOf(Wide)], HistoryLedgerReader.Read(Ledger, 5).Ledger!.RulesOf("Suite").Select(r => r.Patterns!.Hash).OrderBy(h => h == HashOf(Wide)));
        // Reading the whole ledger, which a person asks for, reaches them all.
        Assert.Equal(3, HistoryLedgerReader.Read(Ledger, 0).Ledger!.RulesOf("Suite").Count);
    }

    [Fact]
    public void A_run_whose_ledger_could_not_be_read_still_writes_them()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Ledger)!);
        File.WriteAllText(Ledger, "{\"t\":\"header\",\"historyFormatVersion\":99,\"generator\":\"99.0.0\"}\n");

        Assert.NotNull(HistoryFragment.Parse(Run(1, [Narrow], Ledger).Fragment()).RawCalls);
    }

    // ─── An edit of the templates, read across without them ─────

    public static TheoryData<string, string, bool, bool> Edits()
    {
        var data = new TheoryData<string, string, bool, bool>();
        foreach (var (before, after) in new[] { ("none", "narrow"), ("narrow", "wide"), ("narrow", "none"), ("third", "wide") })
            foreach (var readItsLedger in new[] { true, false })
                foreach (var changed in new[] { true, false })
                    // A run that read no ledger and has no templates of its own carries no raw calls, and its suite's last
                    // template going is the one edit it reads no verdict across (Q1).
                    if (readItsLedger || after != "none")
                        data.Add(before, after, readItsLedger, changed);
        return data;
    }

    private static HistoryShapeTemplate[] Named(string name) => name switch { "narrow" => [Narrow], "wide" => [Wide], "third" => [Third], _ => [] };

    [Theory]
    [MemberData(nameof(Edits))]
    public void An_edit_of_the_templates_is_read_across(string before, string after, bool readItsLedger, bool changed)
    {
        // Under a template every run has a tenant of its own, which it folds; without one they share a tenant, since that is
        // the only way two runs without a template make the same call.
        int? tenant = before == "none" || after == "none" ? 5 : null;
        for (var n = 1; n <= 3; n++)
            Append(n, Named(before), tenant: tenant);
        const int run = 4;
        var context = Run(run, Named(after), readItsLedger ? Ledger : null, path: changed ? "orders" : "menu", tenant: tenant);
        Assert.Equal(!readItsLedger, HistoryFragment.Parse(context.Fragment()).RawCalls is not null);
        var directory = Report(context, run);

        // query history and gate, against the ledger as it stands.
        var (json, error) = (new StringWriter(), new StringWriter());
        Assert.Equal(0, QueryCommand.Run(["history", Path.Combine(directory, "TestRunReport.json"), "--history", Ledger, "--json"], json, error, _ => null, workingDirectory: _dir));
        Assert.Equal(changed, json.ToString().Contains("\"behaviour-changed\"", StringComparison.Ordinal));
        Assert.DoesNotContain("earlier rule", json.ToString(), StringComparison.Ordinal);
        Assert.Equal(changed ? 1 : 0, HistoryCommand.Run(["gate", directory, "--history", Ledger, "--fail-on", "behaviour-change", "--min-runs", "2"], new StringWriter(), error, _ => null));

        // record and import, whose lines the next run is read against.
        foreach (var verb in new[] { "record", "import" })
        {
            var copy = Path.Combine(_dir, verb, "history.jsonl");
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            File.Copy(Ledger, copy);
            Assert.True(HistoryCommand.Run([verb, directory, "--history", copy], new StringWriter(), error, _ => null) == 0, error.ToString());
            var ledger = HistoryLedgerReader.Read(copy, 50).Ledger!;
            var line = ledger.LatestRun("Suite")!;
            Assert.Equal($"gh:{run}:1", line.Id);
            var verdicts = HistoryAnalyzer.Analyse(ledger, ledger.Roster(line.RosterHash)!, line, new HistoryAnalysisOptions { Window = 50, MinRuns = 2 });
            Assert.Equal(changed, Assert.Single(verdicts.Scenarios).Has(HistoryVerdictKind.BehaviourChanged));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_gate_told_to_read_another_branch_reads_across_that_branchs_templates(bool theOtherHadNone)
    {
        // The other branch's runs lie further back than the run's own window reaches, and were made under other templates,
        // or none: the run bridges the rules of every line of its suite, not only those of the window it was read against.
        for (var n = 1; n <= 3; n++)
            Append(n, theOtherHadNone ? [] : [Third], "release/1", tenant: theOtherHadNone ? 9 : n);
        for (var n = 4; n <= 8; n++)
            Append(n, [Wide], "main");
        var context = Run(9, [Wide], Ledger, "main", window: 3);
        Assert.Null(HistoryFragment.Parse(context.Fragment()).RawCalls);
        var directory = Report(context, 9);
        var changedDirectory = Report(Run(10, [Wide], Ledger, "main", path: "orders", window: 3, tenant: 9), 10);

        foreach (var (at, exit) in new[] { (directory, 0), (changedDirectory, 1) })
        {
            var (output, error) = (new StringWriter(), new StringWriter());
            Assert.Equal(exit, HistoryCommand.Run(["gate", at, "--history", Ledger, "--branch", "release/1", "--fail-on", "behaviour-change", "--min-runs", "1"], output, error, _ => null));
            Assert.DoesNotContain("earlier rule", output.ToString(), StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Templates_a_line_recorded_no_patterns_for_are_left_out_and_nothing_else_is()
    {
        // A line from before 5.17.0 holds its templates' hash alone, so nothing can be made under them.
        Append(1, [Narrow]);
        var lines = File.ReadAllLines(Ledger);
        var run = HistoryJson.Parse(lines[^1]).Run!;
        File.WriteAllLines(Ledger, [.. lines, HistoryJson.RunLine(run with { Id = "gh:2:1", ShapeRules = "deadbeef", ShapeTemplates = null })]);

        var rules = HistoryLedgerReader.Read(Ledger, 1).Ledger!.RulesOf("Suite");

        Assert.Equal([(InteractionShape.Version, HashOf(Narrow))], rules.Select(r => (r.Version, r.Patterns?.Hash)));
    }

    [Fact]
    public void Templates_that_are_no_text_are_left_out_and_nothing_else_is()
    {
        // Half a character, which JSON may spell and no string can hold: that line's patterns are lost, and the read goes on.
        Append(1, [Narrow]);
        Append(2, [Wide]);
        var lines = File.ReadAllLines(Ledger);
        var first = Array.FindIndex(lines, l => l.Contains("\"gh:1:1\"", StringComparison.Ordinal));
        Assert.Contains("\"{tenant}\"", lines[first], StringComparison.Ordinal);
        lines[first] = lines[first].Replace("\"{tenant}\"", @"""\ud800""", StringComparison.Ordinal);
        File.WriteAllLines(Ledger, lines);

        var read = HistoryLedgerReader.Read(Ledger, 1);

        Assert.Equal(HistoryReadOutcome.Read, read.Outcome);
        Assert.Equal([(InteractionShape.Version, HashOf(Wide))], read.Ledger!.RulesOf("Suite").Select(r => (r.Version, r.Patterns?.Hash)));
    }

    [Fact]
    public void The_rules_of_a_suite_are_each_pair_of_version_and_templates_its_lines_were_made_under()
    {
        // The pairs there are, not every version crossed with every set of templates: a pair nobody used has nothing to be compared with.
        Append(1, [Narrow]);
        Append(2, [Wide]);
        Append(3, []);
        var lines = File.ReadAllLines(Ledger).ToList();
        var narrow = HistoryJson.Parse(lines.First(l => l.Contains("gh:1:1", StringComparison.Ordinal))).Run!;
        lines.Add(HistoryJson.RunLine(narrow with { Id = "gh:4:1", ShapeVersion = 8 }));
        lines.Add(HistoryJson.RunLine(narrow with { Id = "gh:5:1", ShapeVersion = 5 }));
        lines.Add(HistoryJson.RunLine(narrow with { Id = "gh:6:1", Suite = "Other", ShapeVersion = 9 }));
        File.WriteAllLines(Ledger, lines);

        // A window of one: the lines are searched, never parsed for it. Rule 5 is not one Kronikol keeps.
        var ledger = HistoryLedgerReader.Read(Ledger, 1).Ledger!;

        Assert.Equal(new HashSet<(int, string?)> { (InteractionShape.Version, HashOf(Narrow)), (InteractionShape.Version, HashOf(Wide)), (InteractionShape.Version, null), (8, HashOf(Narrow)) },
            ledger.RulesOf("Suite").Select(r => (r.Version, r.Patterns?.Hash)).ToHashSet());
        Assert.Equal(1, ledger.Stats.RunsKept - ledger.Runs("Other").Count);
        Assert.Equal(0, ledger.LinesParsedOnDemand);
    }

    // ─── b. Every kept rule bridged, for the price of the ones that differ ──

    private static int HeadsTemplated(Action work)
    {
        var counter = new StrongBox<int>();
        InteractionShape.HeadCounter.Value = counter;
        try { work(); }
        finally { InteractionShape.HeadCounter.Value = null; }
        return counter.Value;
    }

    /// <summary>Five statements, each made twice, no call of which any tracker recorded otherwise before rule 12.</summary>
    private static RequestResponseLog[] Statements() => Enumerable.Range(0, 10)
        .SelectMany(i => Pair("SELECT", $"sql:///Orders/T{i % 5}", "Orders", $"SELECT [o].[Id] FROM [T{i % 5}] AS [o] WHERE [o].[Name] = 'tenant{i % 5}x' AND [o].[Id] = {i % 5}", DependencyCategories.SqlServer))
        .ToArray();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_rule_no_call_is_marked_for_costs_no_templating(bool templates)
    {
        var rules = templates ? HistoryShapeRules.Create([Narrow]) : null;
        HistoryBuildResult built = null!;

        var heads = HeadsTemplated(() => built = HistoryRunBuilder.Build(Features(), Statements(), "Suite", null, At, new HistoryBuildOptions { Bridges = true, ShapeRules = rules }));

        // Each distinct statement once, whatever the number of calls and of rules kept.
        Assert.Equal(5, heads);
        Assert.Equal(InteractionShape.KeptVersions.Count - 1, built.Run.Bridge!.Count);
        // The rules from 8 on read such a run as the current one does.
        Assert.All(InteractionShape.KeptVersions.Where(v => v >= 8 && v < InteractionShape.Version), v => Assert.True(built.Run.Bridge[HistoryBridge.RuleKey(v, rules?.Hash)].IsEmpty));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Every_kept_rule_reads_the_same_calls_with_the_heads_templated_once(bool templates)
    {
        var rules = templates ? HistoryShapeRules.Create([Narrow]) : null;
        // A call of each rule's own among them, so no bridge from 8 on is empty, up to 12, which reads these as 13 does (StatementReadingTests has what it does not).
        RequestResponseLog[] marked =
        [
            .. Pair(HttpMethod.Get, "http://cache/a", "Cache").Select(l => l.Type == RequestResponseType.Request ? l with { RecordedBefore9 = new RecordedBefore("Other", new Uri("http://cache/b8")) } : l),
            .. Pair(HttpMethod.Get, "http://cache/c", "Cache").Select(l => l.Type == RequestResponseType.Request ? l with { RecordedBefore10 = new RecordedBefore("Other", new Uri("http://cache/b9")) } : l),
            .. Pair(HttpMethod.Get, "http://cache/d", "Cache").Select(l => l.Type == RequestResponseType.Request ? l with { RecordedBefore11 = new RecordedBefore("Other", new Uri("http://cache/b10")) } : l),
            .. Pair(HttpMethod.Get, "http://cache/e", "Cache").Select(l => l.Type == RequestResponseType.Request ? l with { RecordedBefore12 = RecordedBefore.NotRecorded } : l)
        ];
        RequestResponseLog[] logs = [.. Statements(), .. marked];

        var built = HistoryRunBuilder.Build(Features(), logs, "Suite", null, At, new HistoryBuildOptions { Bridges = true, ShapeRules = rules });

        Assert.True(built.Run.Bridge![HistoryBridge.RuleKey(12, rules?.Hash)].IsEmpty);
        foreach (var version in InteractionShape.KeptVersions.Where(v => v < 12))
        {
            var calls = InteractionShape.Calls(logs, rules, version);
            var (set, ordered, count) = InteractionShape.Fingerprint(calls);
            var bridge = built.Run.Bridge![HistoryBridge.RuleKey(version, rules?.Hash)];
            Assert.False(bridge.IsEmpty);
            Assert.Equal((set, ordered, count), (bridge.ShapeSet![0], bridge.ShapeOrdered![0], bridge.Calls?[0] ?? built.Run.Calls![0]));
            Assert.Equal(calls.Select(c => c.ToString()).Distinct().Order(StringComparer.Ordinal), bridge.CallSets![0].Select(i => bridge.Shapes!.Calls[i]).Order(StringComparer.Ordinal));
        }
    }

    [Fact]
    public void Each_set_of_templates_reads_a_statements_head_for_itself()
    {
        // The sets are bridged in one go and share what they work out, and one set's reading of a head is not another's.
        var logs = Pair("SELECT", "sql:///Orders/Menu", "Orders", "SELECT * FROM key_tenant5x", DependencyCategories.SqlServer);
        var built = HistoryRunBuilder.Build(Features(), logs, "Suite", null, At, new HistoryBuildOptions { Bridges = true });
        var sets = new[] { HistoryShapeRules.Create([Narrow])!, HistoryShapeRules.Create([new HistoryShapeTemplate(@"key_tenant\d+x", "{key}")])! };

        var run = HistoryBridges.WithRules(built.Run, built.RawCalls, sets.Select(set => new HistoryRule(InteractionShape.Version, set)).ToArray());

        var lines = sets.Select(set =>
        {
            var calls = InteractionShape.Calls(logs, set, InteractionShape.Version);
            var bridge = run.Bridge![HistoryBridge.RuleKey(InteractionShape.Version, set.Hash)];
            Assert.Equal(InteractionShape.Fingerprint(calls).ShapeSet, bridge.ShapeSet![0]);
            return Assert.Single(bridge.CallSets![0].Select(i => bridge.Shapes!.Calls[i]));
        }).ToArray();
        Assert.Contains("key_{tenant}", lines[0], StringComparison.Ordinal);
        Assert.Contains("{key}", lines[1], StringComparison.Ordinal);
    }

    [Fact]
    public void The_rules_from_8_on_read_an_unmarked_call_as_the_current_one_does()
    {
        // Asked of the marks alone, so nothing is keyed to find it out.
        IReadOnlyList<HistoryRawCall>[] plain = [[new HistoryRawCall("Caller", "Api", "GET", "/a", null, null, "200")], []];
        Assert.All(InteractionShape.KeptVersions, v => Assert.Equal(v >= 8, InteractionShape.ReadsAsTheCurrentRule(v, plain)));

        // A status another before 12 is read by 11 and earlier; a statement or a label rule 13 reads otherwise, or a user action, by 12 and earlier.
        foreach (var (marked, since) in new[]
                 {
                     (plain[0][0] with { Status11 = "500" }, 12), (plain[0][0] with { Head13 = "SELECT '{s}'" }, 13), (plain[0][0] with { Method13 = "Find t" }, 13), (plain[0][0] with { UserAction = true }, 13),
                     // What a Spanner call was before 14, by 13 and earlier.
                     (plain[0][0] with { Absent13 = true }, 14), (plain[0][0] with { Before14 = plain[0][0] with { Status = null } }, 14)
                 })
            Assert.All(InteractionShape.KeptVersions, v => Assert.Equal(v >= since, InteractionShape.ReadsAsTheCurrentRule(v, [plain[0], [marked]])));
    }

    [Fact]
    public void A_call_that_was_before_14_what_it_is_now_carries_nothing_of_it()
    {
        // A tracker says what a call was without asking whether it still is: an empty batch of writes has the one name it had.
        var pair = Pair(HttpMethod.Get, "http://cache/a", "Cache");

        var same = InteractionShape.RawCalls([pair[0] with { RecordedBefore14 = new RecordedBefore(pair[0].Method, pair[0].Uri) }, pair[1]]).Single();
        var other = InteractionShape.RawCalls([pair[0] with { RecordedBefore14 = new RecordedBefore("Other", pair[0].Uri) }, pair[1]]).Single();

        Assert.Null(same.Before14);
        Assert.Equal("Other", other.Before14!.Method);
    }

    [Fact]
    public void The_rules_from_8_to_11_judge_a_call_by_what_it_was_before_14()
    {
        // Asked of the marks alone: whatever else is marked on a call that was not there, no rule before 14 reads it, and one that was another has the marks it had then.
        var call = new HistoryRawCall("Caller", "Spanner", "BatchDml", "/orders-db", null, null, "Error");

        Assert.All([8, 9, 10, 11], version =>
        {
            Assert.True(InteractionShape.ReadsAsRule12(version, [[call with { Absent13 = true, Status11 = "500" }]]));
            Assert.True(InteractionShape.ReadsAsRule12(version, [[call with { Status11 = "500", Before14 = call with { Status = null } }]]));
            Assert.False(InteractionShape.ReadsAsRule12(version, [[call with { Before14 = call with { Status = null, Status11 = "500" } }]]));
        });
    }

    [Theory]
    [InlineData("recorded-before-9")]
    [InlineData("unanswered-before-9")]
    [InlineData("recorded-before-10")]
    [InlineData("recorded-before-11")]
    [InlineData("unanswered-before-11")]
    [InlineData("recorded-before-12")]
    [InlineData("unanswered-before-12")]
    [InlineData("status-before-12")]
    [InlineData("recorded-before-14")]
    [InlineData("unanswered-before-14")]
    [InlineData("named-before-14")]
    public void One_marked_call_is_enough_for_its_rules_to_be_worked_out(string mark)
    {
        var pair = Pair(HttpMethod.Get, "http://cache/a", "Cache");
        RequestResponseLog[] logs = mark switch
        {
            "recorded-before-9" => [pair[0] with { RecordedBefore9 = RecordedBefore.NotRecorded }, pair[1]],
            "unanswered-before-9" => [pair[0], pair[1] with { RecordedBefore9 = RecordedBefore.NotRecorded }],
            "recorded-before-10" => [pair[0] with { RecordedBefore10 = new RecordedBefore("Other", new Uri("http://cache/b")) }, pair[1]],
            "recorded-before-11" => [pair[0] with { RecordedBefore11 = RecordedBefore.NotRecorded }, pair[1]],
            "unanswered-before-11" => [pair[0], pair[1] with { RecordedBefore11 = RecordedBefore.NotRecorded }],
            "recorded-before-12" => [pair[0] with { RecordedBefore12 = RecordedBefore.NotRecorded }, pair[1]],
            "unanswered-before-12" => [pair[0], pair[1] with { RecordedBefore12 = RecordedBefore.NotRecorded }],
            "recorded-before-14" => [pair[0] with { RecordedBefore14 = RecordedBefore.NotRecorded }, pair[1]],
            "unanswered-before-14" => [pair[0], pair[1] with { RecordedBefore14 = RecordedBefore.NotRecorded }],
            // And one that an older rule read otherwise as well.
            "named-before-14" => [pair[0] with { RecordedBefore14 = new RecordedBefore("Other", new Uri("http://cache/b")) { WithoutContent = true }, RecordedBefore11 = new RecordedBefore("Older", new Uri("http://cache/c")) },
                pair[1] with { RecordedBefore12 = RecordedBefore.NotRecorded }],
            _ => [pair[0], pair[1] with { RecordedBefore12 = RecordedBefore.AnsweredWith(HttpStatusCode.InternalServerError) }]
        };

        // The marked call last, in a second scenario's place, so a rule is not judged by the first call alone. And with a statement that
        // rule 13 reads otherwise before it: then no rule reads the run as the current one does, and one with no mark reads it as 12 does.
        foreach (var statement in new[] { "SELECT 1", "SELECT 'a\nb'" })
        {
            RequestResponseLog[] all = [.. Pair("SELECT", "sql:///Orders/T", "Orders", statement, DependencyCategories.SqlServer), .. logs];
            var built = HistoryRunBuilder.Build(Features(), all, "Suite", null, At, new HistoryBuildOptions { Bridges = true });

            foreach (var version in InteractionShape.KeptVersions.Where(v => v != InteractionShape.Version))
            {
                var (set, _, count) = InteractionShape.Fingerprint(InteractionShape.Calls(all, null, version));
                var bridge = built.Run.Bridge![HistoryBridge.RuleKey(version, null)];
                Assert.Equal((version, set, count), (version, bridge.ShapeSet?[0] ?? built.Run.ShapeSet![0], bridge.Calls?[0] ?? built.Run.Calls![0]));
            }
        }
    }

    [Fact]
    public void Shards_on_two_versions_still_fold_under_the_older_rule()
    {
        // The window holds this build's rule alone, and the fragment bridges the kept ones all the same: beside it is a
        // shard an older package wrote, which reaches no newer rule.
        Append(1, []);
        var newer = HistoryFragment.Parse(Run(2, [], Ledger).Fragment());
        var under7 = newer.Run.Bridge!["7"];
        var older = newer with
        {
            Roster = HistoryRoster.Create("Suite", [new HistoryRosterEntry("ffffffffffffffff", "Read the prices", "Cache", null)]),
            Run = newer.Run with { ShapeVersion = 7, ShapeSet = under7.ShapeSet ?? newer.Run.ShapeSet, ShapeOrdered = under7.ShapeOrdered ?? newer.Run.ShapeOrdered, Bridge = null, Generator = "5.16.1" }
        };

        var folded = Assert.Single(HistoryFold.Fold([newer, older]));

        Assert.Null(folded.Note);
        Assert.Equal(7, folded.Run.ShapeVersion);
        Assert.Equal(2, folded.Run.ShapeSet!.Count(s => s.Length > 0));
    }

    // ─── d. The host, and a fragment read from its bytes ────────

    [Fact]
    public void A_fragment_names_the_host_it_ran_on_and_the_ledger_does_not()
    {
        var context = Run(1, [], Ledger);
        context.Append();

        var host = HistoryFragment.Parse(context.Fragment()).Host;

        Assert.Matches(@"^net\d+\.\d+ (windows|linux|macos|[a-z0-9]+) [a-z0-9]+$", host);
        Assert.StartsWith($"net{Environment.Version.Major}.{Environment.Version.Minor} ", host, StringComparison.Ordinal);
        Assert.DoesNotContain(host!, File.ReadAllText(Ledger), StringComparison.Ordinal);
        Assert.Null(HistoryFragment.Parse(HistoryFragment.Write(context.Roster, context.Run, "5.36.0", context.Shapes)).Host);
    }

    [Theory]
    [InlineData("")]
    [InlineData("\uFEFF")]
    public void A_fragment_read_from_its_file_is_the_one_read_from_its_text(string mark)
    {
        var text = Run(1, [Narrow], ledger: null).Fragment();
        var path = Path.Combine(_dir, HistoryFormat.FragmentFileName);
        File.WriteAllText(path, mark + text, new System.Text.UTF8Encoding(false));

        var read = HistoryFragment.Read(path);
        var parsed = HistoryFragment.Parse(text);

        Assert.Equal(HistoryJson.RunLine(parsed.Run), HistoryJson.RunLine(read.Run));
        Assert.Equal(HistoryJson.RosterLine(parsed.Roster), HistoryJson.RosterLine(read.Roster));
        Assert.Equal((parsed.Host, parsed.Generator, parsed.Version), (read.Host, read.Generator, read.Version));
        Assert.Equal(parsed.RawCalls!.Calls, read.RawCalls!.Calls);
    }

    [Fact]
    public void A_fragment_a_shell_saved_again_as_UTF_16_is_still_read()
    {
        var context = Run(1, [], ledger: null);
        var path = Path.Combine(_dir, HistoryFormat.FragmentFileName);
        File.WriteAllText(path, context.Fragment(), System.Text.Encoding.Unicode);

        Assert.Equal(context.Roster.Hash, HistoryFragment.Read(path).Roster.Hash);
    }

    [Theory]
    [InlineData(new byte[] { 0x28, 0xB5, 0x2F, 0xFD, 0x04 })]
    [InlineData(new byte[] { (byte)'{', (byte)'}' })]
    [InlineData(new byte[0])]
    public void What_is_no_fragment_is_a_format_exception(byte[] bytes)
    {
        var path = Path.Combine(_dir, HistoryFormat.FragmentFileName);
        File.WriteAllBytes(path, bytes);

        Assert.Throws<FormatException>(() => HistoryFragment.Read(path));
    }

    [Fact]
    public void A_byte_that_is_no_text_costs_a_character_and_not_the_run()
    {
        // As it did when the file was read as text: the run is recorded, with a replacement character where the byte was.
        var bytes = System.Text.Encoding.UTF8.GetBytes(Run(1, [], ledger: null).Fragment());
        bytes[bytes.AsSpan().IndexOf("Read the menu"u8)] = 0xFF;
        var path = Path.Combine(_dir, HistoryFormat.FragmentFileName);
        File.WriteAllBytes(path, bytes);

        Assert.Equal(["\uFFFDead the menu"], HistoryFragment.Read(path).Roster.Names);
    }
}
