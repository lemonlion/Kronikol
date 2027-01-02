using System.Globalization;
using System.Net;
using Kronikol.History;
using Kronikol.Reports;
using Kronikol.Tracking;
using static Kronikol.Constants.DependencyCategories;
using static Kronikol.Tests.History.StatementReadingTests;

namespace Kronikol.Tests.History;

/// <summary>
/// What a test sent is in no line of the ledger and no part of what a run is compared by (plans/HISTORY_SIZE_PLAN.md 5.4, #246): under rule 13,
/// and under a bridge from it to the rules that wrote it there. How a statement is read is <see cref="StatementReadingTests"/>'.
/// </summary>
public class SentTextTests : IDisposable
{
    private const string Sent = "sent-by-the-test";
    private static readonly DateTimeOffset At = new(2026, 12, 28, 9, 0, 0, TimeSpan.Zero);
    private readonly string _dir = Directory.CreateTempSubdirectory("kronikol-sent-text").FullName;
    private string Ledger => Path.Combine(_dir, "history.jsonl");

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private static RequestResponseLog[] Action(string label) =>
    [
        new RequestResponseLog("t", "t1", label, null, new Uri("ui://web/"), [], "web", "User", RequestResponseType.Request, Guid.NewGuid(), Guid.NewGuid(), TrackingIgnore: false,
            CallerDependencyCategory: User) { IsUserAction = true }
    ];

    /// <summary>The calls of a second scenario, <c>t2</c>.</summary>
    private static RequestResponseLog[] Second(params RequestResponseLog[][] calls) => [.. calls.SelectMany(c => c).Select(log => log with { TestId = "t2" })];

    private HistoryRunContext Run(int n, params RequestResponseLog[][] calls) => HistoryRunContext.Create(
        [new Feature { DisplayName = "Orders", Scenarios = [new Scenario { Id = "t1", DisplayName = "Take one", Result = ExecutionResult.Passed }, new Scenario { Id = "t2", DisplayName = "Take two", Result = ExecutionResult.Passed }] }],
        calls.SelectMany(c => c).ToArray(), "Suite", new CiMetadata(CiEnvironment.GitHubActions, n.ToString(), "main", "abc1234", null, "o/r", n.ToString(), "1"), At.AddHours(n),
        new ReportConfigurationOptions { HistoryFilePath = Ledger, HistoryMinRuns = 1 }, _dir, Kronikol.Tool.Commands.Version, _ => null, _dir)!;

    /// <summary>The run as an older release recorded it: its fingerprints and its calls under that rule, and no bridge.</summary>
    private void AppendUnder(int version, HistoryRunContext then, RequestResponseLog[][] calls, string suite = "Suite")
    {
        var lines = new[] { "t1", "t2" }.Select(id => InteractionShape.Calls(calls.SelectMany(c => c).Where(l => l.TestId == id), null, version)).ToArray();
        var shapes = HistoryShapes.Create(lines.SelectMany(l => l).Select(c => c.ToString()));
        var index = shapes.Calls.Select((line, i) => (line, i)).ToDictionary(p => p.line, p => p.i, StringComparer.Ordinal);
        Assert.Equal(HistoryAppendOutcome.Appended, HistoryLedgerWriter.Append(Ledger, then.Roster, then.Run with
        {
            Suite = suite, ShapeVersion = version, ShapeSet = [.. lines.Select(l => InteractionShape.Fingerprint(l).ShapeSet)], ShapeOrdered = [.. lines.Select(l => InteractionShape.Fingerprint(l).ShapeOrdered)],
            Calls = [.. lines.Select(l => l.Count)], CallSets = [.. lines.Select(l => (IReadOnlyList<int>?)[.. l.Select(c => index[c.ToString()]).Distinct().Order()])], ShapesHash = shapes.Hash,
            Bridge = null, Generator = "5.38.0"
        }, "5.38.0", shapes: shapes).Outcome);
    }

    private static readonly RequestResponseLog[][] Tells =
    [
        Call($"INSERT INTO T VALUES ('{Sent}\nmore')"), Call($"SELECT * FROM [Owner's] WHERE n = '{Sent}'"), Call(Sent, Redis, "Set"), Call("{}", MongoDB, "Find t filter={ \"a\" : \"" + Sent + "\" }"),
        Call("{\"query\":\"SELECT * FROM c WHERE c.n = @n\",\"parameters\":[{\"value\":\"" + string.Concat(Enumerable.Repeat(Sent + " ", 200)) + "\"}]}", CosmosDB),
        Call($"{{\"id\":\"1\",\"query\":\"select what {Sent} owes\"}}", CosmosDB), Call($"SET @a = 'x; {Sent}'; SELECT 1"), Call($"SET CONTEXT_INFO @a;\n-- Parameters: @a={Sent}"),
        Call($"SELECT * FROM T WHERE n IN ('a', '{Sent}\nmore')"), Call("{ \"a\" : { \"$in\" : [{ \"$oid\" : \"1\" }, { \"$oid\" : \"" + Sent + "\nmore\" }] } }", MongoDB),
        // Closed on the one line there is, past the 2,000 characters the older rules kept of it.
        Call("INSERT INTO T VALUES ('" + string.Concat(Enumerable.Repeat(Sent + " ", 200)) + "', 1)"), Call("{\"a\":\"" + string.Concat(Enumerable.Repeat(Sent + " ", 200)) + "\",\"b\":1}", MongoDB),
        Action($"Fill \"{Sent}\"")
    ];

    [Theory]
    [InlineData(null)]
    [InlineData(12)]
    [InlineData(7)]
    public void What_a_test_sent_is_in_no_line_of_the_ledger_nor_in_the_fragment(int? before)
    {
        // With a run of an older rule in the window every later one bridges to it, and the bridge says nothing of it either. Each by itself
        // as well as all of them, since one call that tells is enough for a bridge to name none.
        RequestResponseLog[][] plain = [Call("SELECT 1"), Second(Call("SELECT 2"))];
        foreach (var sent in Tells.Select(call => new[] { call }).Append(Tells))
        {
            File.Delete(Ledger);
            if (before is { } rule)
                AppendUnder(rule, Run(1, plain), plain);
            else
                Run(1, plain).Append();
            var context = Run(2, [.. sent, Second(Call("SELECT 2"))]);
            Assert.Equal(HistoryAppendOutcome.Appended, context.Append()!.Outcome);

            foreach (var text in new[] { File.ReadAllText(Ledger), context.Fragment() })
                Assert.DoesNotContain(Sent, text, StringComparison.Ordinal);
            var line = HistoryLedgerReader.Read(Ledger, 50).Ledger!.LatestRun("Suite")!;
            Assert.Equal(before is null ? null : [before.Value.ToString(CultureInfo.InvariantCulture)], line.Bridge?.Keys);
            // The fingerprint under the older rule is there, and is not that of a scenario that made no call.
            foreach (var version in InteractionShape.KeptVersions.Where(v => v < 13))
                Assert.Equal(InteractionShape.Fingerprint(InteractionShape.Calls(sent.SelectMany(c => c), null, version)).ShapeSet,
                    context.Run.Bridge![version.ToString(CultureInfo.InvariantCulture)] is { ShapeSet: { } set } ? set[0] : context.Run.ShapeSet![0]);
            Assert.Empty(HistoryLedgerReader.Verify(Ledger));
        }
    }

    [Fact]
    public void A_move_to_rule_13_changes_no_scenario_and_names_what_the_rules_read_alike()
    {
        RequestResponseLog[][] Does(string value, string second) => [Call($"INSERT INTO T VALUES ('{value}\nmore')"), Action("Click"), Second(Call(second))];
        for (var n = 1; n <= 2; n++)
            AppendUnder(12, Run(n, Does("same", "SELECT 1")), Does("same", "SELECT 1"));

        var same = Run(3, Does("same", "SELECT 1")).Verdicts!.Scenarios;
        Assert.All(same, s => Assert.False(s.Has(HistoryVerdictKind.BehaviourChanged)));
        Assert.All(same, s => Assert.DoesNotContain("earlier rule", s.Evidence, StringComparison.Ordinal));

        // Against a run under 12 another value still reads as a change, as it did then, and what changed is not named. The second scenario has
        // nothing the rules read apart, so its change is named from the first run after the move on.
        var other = Run(3, Does("other", "SELECT 1 FROM T")).Verdicts!.Scenarios;
        Assert.All(other, s => Assert.True(s.Has(HistoryVerdictKind.BehaviourChanged)));
        Assert.Empty(other[0].NewCalls.Concat(other[0].GoneCalls));
        Assert.Equal((["Api>Db Query /Orders SELECT {n} FROM T 200"], ["Api>Db Query /Orders SELECT {n} 200"]), (other[1].NewCalls, other[1].GoneCalls), new Pairs());

        // And under 13 another value is the same call.
        Run(3, Does("same", "SELECT 1")).Append();
        Assert.All(Run(4, Does("other", "SELECT 1")).Verdicts!.Scenarios, s => Assert.False(s.Has(HistoryVerdictKind.BehaviourChanged)));
    }

    [Fact]
    public void A_scenario_that_did_not_change_across_the_move_shows_no_other_figures()
    {
        // `kronikol query history <report> s1` writes "calls: 1 (was 2) · set of calls changed since the previous run" from these.
        RequestResponseLog[][] does = [Action("Click"), Call("SELECT 1")];
        for (var n = 1; n <= 3; n++) AppendUnder(12, Run(n, does), does);

        var same = Run(4, does).Verdicts!.Scenarios[0];
        Assert.Equal(1, same.Calls);
        Assert.Equal((same.Calls, same.ShapeSet), (same.PreviousCalls, same.PreviousShapeSet));

        // Three calls to the older rule, and two to this one, which says what it knows and not `was 2`: the evidence compares them by a rule both have.
        var more = Run(4, [.. does, Call("SELECT 2 FROM T")]).Verdicts!.Scenarios[0];
        Assert.Equal((2, null), (more.Calls, more.PreviousCalls));
        Assert.NotEqual(more.ShapeSet, more.PreviousShapeSet);
        Assert.Contains("calls 2 in gh:3:1 to 3 now", more.Evidence, StringComparison.Ordinal);
    }

    [Fact]
    public void A_report_repeats_no_line_of_an_older_run_that_can_hold_what_was_sent()
    {
        RequestResponseLog[][] did = [Call($"INSERT INTO T VALUES ('{Sent}\nmore')"), Call(Sent, Redis, "Set"), Action($"Click {Sent}"), Call("SELECT 1 FROM Before"), Second(Call("SELECT 2"))];
        for (var n = 1; n <= 2; n++) AppendUnder(12, Run(n, did), did);

        var now = Run(3, Call("SELECT 1"), Second(Call("SELECT 2"))).Verdicts!.Scenarios[0];

        Assert.True(now.Has(HistoryVerdictKind.BehaviourChanged));
        Assert.Equal(["Api>Db Query /Orders SELECT {n} 200"], now.NewCalls);
        Assert.Equal(["Api>Db Query /Orders SELECT {n} FROM Before 200"], now.GoneCalls);
        Assert.Contains("; gone: Api>Db Query /Orders SELECT {n} FROM Before 200 and 3 not shown, since an earlier Kronikol's lines can hold what a test sent", now.Evidence, StringComparison.Ordinal);
        Assert.DoesNotContain(Sent, now.Evidence, StringComparison.Ordinal);

        // Where none of them can be shown, it says how many there are.
        File.Delete(Ledger);
        AppendUnder(12, Run(1, [did[0], Second(Call("SELECT 2"))]), [did[0], Second(Call("SELECT 2"))]);
        Assert.EndsWith("; gone: 1 not shown, since an earlier Kronikol's lines can hold what a test sent", Run(2, Call("SELECT 1"), Second(Call("SELECT 2"))).Verdicts!.Scenarios[0].Evidence, StringComparison.Ordinal);

        // A run under 13 holds nothing of the kind, so its calls are named with their quotes.
        File.Delete(Ledger);
        Run(1, Call($"SELECT * FROM T WHERE n = '{Sent}'"), Second(Call("SELECT 2"))).Append();
        Assert.Equal(["Api>Db Query /Orders SELECT * FROM T WHERE n = '{s}' 200"], Run(2, Call("SELECT 1"), Second(Call("SELECT 2"))).Verdicts!.Scenarios[0].GoneCalls);

        // Back on a set of an older run, with another in between: what that one made is not repeated either.
        RequestResponseLog[][] plain = [Call("SELECT 1"), Second(Call("SELECT 2"))];
        File.Delete(Ledger);
        AppendUnder(12, Run(1, plain), plain);
        AppendUnder(12, Run(2, did), did);
        AppendUnder(12, Run(3, plain), plain);
        var back = Run(4, plain).Verdicts!.Scenarios[0];
        Assert.True(back.Has(HistoryVerdictKind.Alternating), back.Evidence);
        Assert.Contains("; new there: Api>Db Query /Orders SELECT {n} FROM Before 200 and 3 not shown", back.Evidence, StringComparison.Ordinal);
        Assert.DoesNotContain(Sent, back.Evidence, StringComparison.Ordinal);

        // And where this run does again what an older one did, the ledger has the calls by the fingerprint its bridge gives, in the older rule's words.
        foreach (var (again, last) in new[] { ("ab", 'a'), ("aba", 'b'), ("aba", 'a'), ("abbbbbbbbbbbbbbb", 'a') })
        {
            File.Delete(Ledger);
            foreach (var (which, n) in again.Select((which, n) => (which, n + 1)))
                AppendUnder(12, Run(n, which == 'a' ? did : plain), which == 'a' ? did : plain);
            var here = Run(20, last == 'a' ? did : plain).Verdicts!.Scenarios[0];
            Assert.DoesNotContain(Sent, here.Evidence + string.Join('\n', here.NewCalls) + string.Join('\n', here.GoneCalls), StringComparison.Ordinal);
            Assert.Contains("not shown", here.Evidence, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("Api>Stock GET /stock/{id}?a&b 200", true)]
    [InlineData("Api>Db Query /Orders SELECT [o].[Id] FROM [Orders] WHERE [o].[Id] = @p0 200", true)]
    [InlineData("Api>Db Query /Orders INSERT INTO T VALUES ('sent 200", false)]
    [InlineData("Api>Db Query /Orders INSERT INTO T VALUES ('{s}'s sent'{s}') 200", false)]
    [InlineData("Api>Db Query /Orders SELECT f(\"sent\") 200", false)]
    [InlineData("Api>Redis Set /db0/k sent by it 200", false)]
    [InlineData("Api>Redis Set /db0/k call it back 200", false)]
    [InlineData("Api>Db Query /Orders INSERT INTO T VALUES ($$sent$$, ${n}) 200", false)]
    [InlineData("Api>Db Query /Orders INSERT INTO T VALUES (${n}) 200", true)]
    [InlineData("Web>Api POST /graphql query GetUser 200", true)]
    [InlineData("Web>Api POST /graphql batch 200", true)]
    [InlineData("Api>Rows ReadRows table=t row=sent /t 200", false)]
    [InlineData("Api>Es IndexDocument /orders/sent /orders 200", false)]
    [InlineData("User>web Click it / -", false)]
    [InlineData("User>web Fill it", false)]
    public void An_older_line_is_shown_where_it_holds_a_path_alone_or_a_statement_without_a_quote(string line, bool shown) => Assert.Equal(shown, InteractionShape.HoldsNothingSent(line));

    [Theory]
    [InlineData(SqlServer, "INSERT INTO [tenant_blue_mountain_coffee_company_of_the_north].[Orders] ([CustomerName], [DeliveryAddress], [Notes]) VALUES ('" + Sent + "\nmore', 1)")]
    [InlineData(CosmosDB, "SELECT * FROM c WHERE c[\"kind\"] = 1 AND c[\"tenant_blue_mountain_coffee_company_of_the_north_and_the_south\"] = 1 AND CONTAINS(c[\"n\"], \"" + Sent + "\")")]
    public void A_pattern_that_shortens_a_statement_brings_no_value_into_its_line(string category, string statement)
    {
        var rules = HistoryShapeRules.Create([new HistoryShapeTemplate("tenant_[a-z_]+", "{tenant}")]);
        var calls = InteractionShape.RawCalls(Call(statement, category));
        var line = InteractionShape.Calls(calls, rules, 13).Single().ToString();
        Assert.Contains("{tenant}", line, StringComparison.Ordinal);
        Assert.DoesNotContain(Sent, line, StringComparison.Ordinal);
        // Rule 12's line has it, and a bridge to 12 under those patterns names no call; under none the value is past the cut, and nothing is told.
        Assert.Contains(Sent, InteractionShape.Calls(calls, rules, 12).Single().ToString(), StringComparison.Ordinal);
        Assert.Null(To12(statement, category, rules).CallSets);
        Assert.Equal(2, To12(statement, category, null).Shapes!.Count);
        Assert.DoesNotContain(To12(statement, category, null).Shapes!.Calls, call => call.Contains(Sent, StringComparison.Ordinal));
    }

    /// <summary>The bridge to rule 12 of a scenario that made a call and one the rules read apart.</summary>
    private static HistoryBridge To12(string statement, string category, HistoryShapeRules? patterns) =>
        HistoryBridges.Under(12, patterns, [[.. InteractionShape.RawCalls(Call(statement, category)), .. InteractionShape.RawCalls(Call("SELECT 1.5"))]], null, [""], [""], null, new StatementHeads());

    [Fact]
    public void A_value_behind_the_cut_costs_a_bridge_no_names_whatever_the_patterns()
    {
        var rules = HistoryShapeRules.Create([new HistoryShapeTemplate("tenant_[a-z_]+", "{tenant}")]);
        var named = To12($"INSERT INTO [tenant_north].[Orders] ([CustomerName], [DeliveryAddress], [InvoiceAddress], [PostalCode], [Country], [Telephone], [Notes]) VALUES ('{Sent}\nmore', 1)", SqlServer, rules).Shapes!.Calls;

        Assert.Equal(2, named.Count);
        Assert.Contains(named, call => call.Contains("[{tenant}].[Orders]", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(4, true)]
    [InlineData(3, false)]
    public void What_was_recorded_before_leaves_with_the_last_run_of_its_rule(int window, bool stays)
    {
        // Two runs under 12, which wrote what was sent, and three since, each bridged to them by the same fingerprint.
        RequestResponseLog[][] does = [Call($"INSERT INTO T VALUES ('{Sent}\nmore')"), Second(Call("SELECT 1"))], beside = [Call("SELECT 3 FROM T")];
        // Another suite in the file is on 12 still, and holds nothing of this one's.
        AppendUnder(12, Run(9, beside), beside, "Beside");
        for (var n = 1; n <= 2; n++) AppendUnder(12, Run(n, does), does);
        for (var n = 3; n <= 5; n++) Run(n, does).Append();
        var before = HistoryLedgerReader.Read(Ledger, 0).Ledger!.Runs("Suite");
        Assert.All(before.Skip(2), run => Assert.Equal(before[0].ShapeSet![0], run.Bridge!["12"].ShapeSet![0]));

        HistoryLedgerWriter.Prune(Ledger, window, "5.99.0");

        Assert.Equal(stays, File.ReadAllText(Ledger).Contains(Sent, StringComparison.Ordinal));
        var ledger = HistoryLedgerReader.Read(Ledger, 0).Ledger!;
        Assert.Equal(window, ledger.Runs("Suite").Count);
        // Every other call the runs made is named still, by either rule.
        Assert.Equal(["Api>Db Query /Orders SELECT {n} 200"], ledger.CallsOf(ledger.LatestRun("Suite")!.Bridge!["12"].ShapeSet![1]));
        Assert.Empty(HistoryLedgerReader.Verify(Ledger));
    }

    [Theory]
    [InlineData(12, InteractionShape.Version, 12, InteractionShape.Version)]
    [InlineData(12, 12, InteractionShape.Version, InteractionShape.Version)]
    public void A_run_that_leaves_before_or_behind_the_last_of_a_rule_lets_go_of_what_its_bridge_names_once(params int[] rules)
    {
        // The set of the second scenario is one under both rules, so four runs and two bridges name it. Let go of twice, it left with the run that stays.
        RequestResponseLog[][] does = [Call($"INSERT INTO T VALUES ('{Sent}\nmore')"), Second(Call("SELECT 1"))];
        for (var n = 1; n <= rules.Length; n++)
            if (rules[n - 1] == 12) AppendUnder(12, Run(n, does), does);
            else Run(n, does).Append();

        HistoryLedgerWriter.Prune(Ledger, 1, "5.99.0");

        var ledger = HistoryLedgerReader.Read(Ledger, 0).Ledger!;
        var stays = Assert.Single(ledger.Runs("Suite"));
        Assert.Equal(("gh:4:1", InteractionShape.Version), (stays.Id, stays.ShapeVersion));
        Assert.Equal([["Api>Db Query /Orders INSERT INTO T VALUES ('{s}') 200"], ["Api>Db Query /Orders SELECT {n} 200"]], stays.ShapeSet!.Select(ledger.CallsOf));
        Assert.Empty(HistoryLedgerReader.Verify(Ledger));
    }

    private sealed class Pairs : IEqualityComparer<(IReadOnlyList<string>, IReadOnlyList<string>)>
    {
        public bool Equals((IReadOnlyList<string>, IReadOnlyList<string>) x, (IReadOnlyList<string>, IReadOnlyList<string>) y) => x.Item1.SequenceEqual(y.Item1) && x.Item2.SequenceEqual(y.Item2);
        public int GetHashCode((IReadOnlyList<string>, IReadOnlyList<string>) pair) => pair.Item1.Count;
    }

    [Fact]
    public void A_user_action_is_no_call_and_stays_a_dependency()
    {
        // An ingest names the element it clicked, and with it an id that is new in every run.
        for (var n = 1; n <= 2; n++)
            Run(n, Call("SELECT 1"), Action($"Click order-{n}a7f")).Append();
        var third = Run(3, Call("SELECT 1"), Action("Click order-3a7f"));

        Assert.False(third.Verdicts!.Scenarios[0].Has(HistoryVerdictKind.BehaviourChanged));
        Assert.Equal([1, 0], third.Run.Calls!);
        Assert.Contains("User>web", third.Run.Deps!);
    }

    [Fact]
    public void A_count_is_no_verdict_where_the_runs_share_no_rule()
    {
        // Four runs under 12, one by a package left behind under 11, then this one: no rule reaches them all, and 13 counts a click for no call.
        RequestResponseLog[][] does = [Action("Click"), Call("SELECT 1")];
        for (var n = 1; n <= 4; n++)
            AppendUnder(12, Run(n, does), does);
        AppendUnder(11, Run(5, does), does);
        Run(6, does).Append();

        var now = Run(7, does).Verdicts!.Scenarios[0];

        Assert.False(now.Has(HistoryVerdictKind.BehaviourChanged), now.Evidence);
        Assert.DoesNotContain("calls", now.Evidence, StringComparison.Ordinal);

        // Two runs that do share one are compared by it, whatever the others were made under.
        var more = Run(7, [.. does, Call("SELECT 2 FROM T")]).Verdicts!.Scenarios[0];
        Assert.Contains("same status, different calls: calls 1 in gh:6:1 to 2 now", more.Evidence, StringComparison.Ordinal);
    }

    [Fact]
    public void The_run_before_is_counted_against_though_most_others_are_of_another_rule()
    {
        RequestResponseLog[][] once = [Action("Click"), Call("SELECT 1")];
        for (var n = 1; n <= 4; n++) AppendUnder(12, Run(n, once), once);
        AppendUnder(11, Run(5, once), once);

        Assert.Contains("calls 2 in gh:5:1 to 3 now", Run(6, [.. once, Call("SELECT 1")]).Verdicts!.Scenarios[0].Evidence, StringComparison.Ordinal);
    }

    [Fact]
    public void A_run_no_rule_leads_to_is_left_out_of_the_count()
    {
        // The first run on this version, with nothing before it to bridge to, and then a branch left behind on 12.
        RequestResponseLog[][] once = [Action("Click"), Call("SELECT 1")], twice = [.. once, Call("SELECT 1")];
        Run(1, once).Append();
        for (var n = 2; n <= 6; n++) AppendUnder(12, Run(n, once), once);
        Run(7, twice).Append();

        var now = Run(8, twice).Verdicts!.Scenarios[0];

        Assert.True(now.Has(HistoryVerdictKind.BehaviourChanged), now.Evidence);
        Assert.Contains("the same calls made a different number of times: calls 2 to 3 in gh:7:1 and now, constant over the 5 runs before", now.Evidence, StringComparison.Ordinal);
    }

    [Fact]
    public void Where_no_count_was_recorded_none_is_said_to_be_the_same()
    {
        RequestResponseLog[][] before = [Call("SELECT 1")];
        var first = Run(1, before);
        HistoryLedgerWriter.Append(Ledger, first.Roster, first.Run with { Calls = null }, "5.38.0", shapes: first.Shapes);

        var changed = Run(2, Call("SELECT 1"), Call("SELECT 2 FROM T")).Verdicts!.Scenarios[0];

        Assert.Contains("same status, different calls: another set than in gh:1:1", changed.Evidence, StringComparison.Ordinal);
        Assert.DoesNotContain("same number", changed.Evidence, StringComparison.Ordinal);
    }

    [Fact]
    public void A_fragment_says_what_rule_13_reads_of_a_call_for_whoever_reads_it_later()
    {
        // The last four hold nothing the older rules can have written: no value, a number they read in two parts, and a value behind a line break, where they read nothing.
        var calls = InteractionShape.RawCalls([.. Tells.SelectMany(c => c), .. Call("\nINSERT INTO T VALUES ('a\nb')"), .. Call("SELECT 1"), .. Call("{\"n\":1.5}", CosmosDB), .. Call("19.99", Redis, "Set")]);
        Assert.Equal([true, true, true, false, false, true, true, true, true, true, true, true, false, false, false, false, false], calls.Select(c => c.Tells12));
        Assert.Equal([true, true, true, false, true, false, false, false, true, true, true, true, false, false, false, false, false], calls.Select(c => c.Tells7));
        Assert.Equal("INSERT INTO T VALUES ('{s}')", calls[^4].Head13);
        Assert.Equal(["Find t"], calls.Select(c => c.Method13).OfType<string>());
        Assert.Equal((null, "{\"n\":{n}}", "{n}"), (calls[^3].Head13, calls[^2].Head13, calls[^1].Head13));
        // The settings in front of a statement hold nothing, nor does a label for how many were written; a value in one of either does.
        Assert.Equal([false, true, false], InteractionShape.RawCalls([.. Call("SET NOCOUNT ON\nINSERT INTO T (a) VALUES (@p)"), .. Call("SET @a = 'x'\nSELECT 1"), .. Call("{}", MongoDB, "Insert (×3) → t")])
            .Select(call => InteractionShape.TellsWhatWasSent(call, null, 12, new StatementHeads())));
        // Bytes are text too, in another spelling.
        Assert.True(InteractionShape.RawCalls(Call("INSERT INTO F VALUES (0x7A7173656E74, 1)")).Single().Tells12);

        var context = Run(1, Call("SELECT 1"));
        // And what rule 14 knows of a call the earlier rules read otherwise: that it was not there, or the whole of what it was.
        calls = [.. calls, calls[0] with { Absent13 = true }, calls[1] with { Before14 = calls[2] with { Status = null } }];
        var written = HistoryFragment.Write(context.Roster, context.Run, "5.99.0", context.Shapes, HistoryRawCalls.Create([calls, []]));

        Assert.Equal(calls, HistoryFragment.Parse(written).RawCalls!.At(0));
    }

    [Fact]
    public void A_bridge_that_cannot_name_a_call_names_none_and_weighs_little()
    {
        // Every Kronikol before 5.38.0 takes a position left out for one that made no calls, and a bridge that names none for one whose calls are the run's.
        var context = Run(1, Call($"INSERT INTO T VALUES ('{Sent}\nmore')"), Second(Call("SELECT 2")));

        // 13 reads a statement as the current rule does, and what it recorded otherwise is none of these calls.
        Assert.True(context.Run.Bridge!["13"].IsEmpty);
        foreach (var (rule, bridge) in context.Run.Bridge.Where(pair => pair.Key != "13"))
        {
            Assert.True(bridge is { CallSets: null, ShapesHash: null, Shapes: null }, rule);
            Assert.NotEqual(context.Run.ShapeSet![0], bridge.ShapeSet![0]);
        }
        Assert.Equal(context.Run.ShapeSet![1], context.Run.Bridge["12"].ShapeSet![1]);
    }

    [Fact]
    public void What_an_older_line_holds_of_a_call_is_what_the_call_was_then()
    {
        // The line of this statement holds what was sent under 12. One of a call that was not recorded before 14, or had no note then, was never written.
        var call = Call($"INSERT INTO T VALUES ('{Sent}\nmore')");
        bool Tells(RecordedBefore? before) => InteractionShape.TellsWhatWasSent(
            InteractionShape.RawCalls(call.Select(log => log.Type == RequestResponseType.Request ? log with { RecordedBefore14 = before } : log)).Single(), null, 12, new StatementHeads());

        Assert.True(Tells(null));
        Assert.False(Tells(RecordedBefore.NotRecorded));
        Assert.False(Tells(new RecordedBefore("Other", call[0].Uri) { WithoutContent = true }));
        Assert.True(Tells(new RecordedBefore("Other", call[0].Uri)));
    }

    /// <summary>A shard of one call or none a scenario, by a Kronikol of a version and its rule.</summary>
    private static HistoryFragment Shard(string generator, int version, params (string Id, RequestResponseLog[] Calls)[] scenarios) => Shard(generator, version, 0, scenarios);

    private static HistoryFragment Shard(string generator, int version, int minute, params (string Id, RequestResponseLog[] Calls)[] scenarios)
    {
        var built = HistoryRunBuilder.Build([new Feature { DisplayName = "Orders", Scenarios = [.. scenarios.Select(s => new Scenario { Id = s.Id, DisplayName = s.Id, Result = ExecutionResult.Passed })] }],
            [.. scenarios.SelectMany(s => s.Calls.Select(log => log with { TestId = s.Id }))], "Suite", null, At.AddMinutes(minute), new HistoryBuildOptions { Bridges = true }, "gh:1:1");
        var run = built.Run with { Generator = generator };
        if (version == InteractionShape.Version)
            return new HistoryFragment(HistoryFormat.Version, built.Roster, run, built.Shapes);
        var under = scenarios.Select(s => InteractionShape.Calls(s.Calls, null, version)).ToArray();
        var shapes = HistoryShapes.Create(under.SelectMany(c => c).Select(c => c.ToString()));
        return new HistoryFragment(HistoryFormat.Version, built.Roster, run with
        {
            ShapeVersion = version, ShapeSet = [.. under.Select(c => InteractionShape.Fingerprint(c).ShapeSet)], ShapeOrdered = [.. under.Select(c => InteractionShape.Fingerprint(c).ShapeOrdered)], ShapesHash = shapes.Hash,
            CallSets = [.. under.Select(c => (IReadOnlyList<int>?)[.. c.Select(call => shapes.Calls.ToList().IndexOf(call.ToString()))])], Bridge = null
        }, shapes);
    }

    [Fact]
    public void A_run_of_two_versions_names_the_calls_the_rules_read_alike()
    {
        // Folded under 12, which the older shard's Kronikol wrote. The newer one's bridge to it names nothing, as one of its scenarios clicked.
        var folded = Assert.Single(HistoryFold.Fold([Shard("5.38.0", 12, ("t1", Call("SELECT 1"))), Shard("5.99.0", InteractionShape.Version, ("t2", Action($"Click \"{Sent}\"")), ("t3", Call("SELECT 3 FROM T")))]));
        Assert.Equal((12, "5.38.0"), (folded.Run.ShapeVersion, folded.Run.OldestGenerator));

        HistoryLedgerWriter.Append(Ledger, folded.Roster, folded.Run, "5.99.0", shapes: folded.Shapes);

        var ledger = HistoryLedgerReader.Read(Ledger, 0).Ledger!;
        var line = ledger.LatestRun("Suite")!;
        Assert.Equal([["Api>Db Query /Orders SELECT {n} 200"], null, ["Api>Db Query /Orders SELECT {n} FROM T 200"]], line.ShapeSet!.Select(ledger.CallsOf));
        Assert.DoesNotContain(Sent, File.ReadAllText(Ledger), StringComparison.Ordinal);
        Assert.Empty(HistoryLedgerReader.Verify(Ledger));
    }

    [Fact]
    public void Shards_of_which_one_cannot_name_its_calls_are_folded_to_a_bridge_that_names_none()
    {
        var folded = Assert.Single(HistoryFold.Fold([Shard("5.99.0", InteractionShape.Version, ("t1", Call($"INSERT INTO T VALUES ('{Sent}\nmore')"))), Shard("5.99.0", InteractionShape.Version, ("t2", Call("SELECT 1.5")))]));

        // Not one that says of the first shard's scenario that it made no call.
        var bridge = folded.Run.Bridge!["12"];
        Assert.Equal((null, null, null), (bridge.CallSets, bridge.ShapesHash, bridge.Shapes));
        Assert.All(bridge.ShapeSet!, (set, i) => Assert.NotEqual(folded.Run.ShapeSet![i], set));
    }

    [Theory]
    [InlineData(0, 5)]
    [InlineData(5, 0)]
    public void A_run_of_two_versions_is_sound_whichever_shard_ended_last(int older, int newer)
    {
        // The line names the newest version, and the oldest beside it: that is how `verify` knows why a fingerprint has no calls. It named the shard's that ended last.
        var folded = Assert.Single(HistoryFold.Fold([Shard("5.42.0", 12, older, ("t1", Call("SELECT 1"))), Shard("5.99.0", InteractionShape.Version, newer, ("t2", Call($"INSERT INTO T VALUES ('{Sent}\nmore')")))]));
        Assert.Equal(("5.99.0", "5.42.0"), (folded.Run.Generator, folded.Run.OldestGenerator));

        HistoryLedgerWriter.Append(Ledger, folded.Roster, folded.Run, "5.99.0", shapes: folded.Shapes);

        Assert.Equal(("5.99.0", "5.42.0"), HistoryLedgerReader.Read(Ledger, 0).Ledger!.LatestRun("Suite") is { } line ? (line.Generator, line.OldestGenerator) : default);
        Assert.Empty(HistoryLedgerReader.Verify(Ledger));
    }

    [Fact]
    public void A_run_of_two_versions_that_5_42_0_folded_is_sound_though_it_names_the_older_alone()
    {
        // Its `history record` wrote the version of the shard that ended last, and the oldest only beside another.
        var folded = Assert.Single(HistoryFold.Fold([Shard("5.42.0", 12, ("t1", Call("SELECT 1"))), Shard("5.99.0", InteractionShape.Version, ("t2", Call($"INSERT INTO T VALUES ('{Sent}\nmore')")))]));
        var line = folded.Run with { Generator = "5.42.0", OldestGenerator = null };
        Assert.Equal((2, 12), (line.Shards, line.ShapeVersion));
        HistoryLedgerWriter.Append(Ledger, folded.Roster, line, "5.42.0", shapes: folded.Shapes);
        Assert.Empty(HistoryLedgerReader.Verify(Ledger));

        // One shard has nobody else's calls to leave out, so there a set without its line is a line that is gone. So are all of them, whatever the shards.
        HistoryLedgerWriter.Append(Ledger, folded.Roster, line with { Id = "gh:2:1", Shards = 1 }, "5.42.0", shapes: folded.Shapes);
        Assert.Contains("whose calls no line names", Assert.Single(HistoryLedgerReader.Verify(Ledger)), StringComparison.Ordinal);
        File.Delete(Ledger);
        HistoryLedgerWriter.Append(Ledger, folded.Roster, line with { ShapeSet = ["0badc0de", "1badc0de"], CallSets = null, ShapesHash = null }, "5.42.0");
        Assert.Contains("2 fingerprint(s) whose calls no line names", Assert.Single(HistoryLedgerReader.Verify(Ledger)), StringComparison.Ordinal);
    }

    [Fact]
    public void A_run_of_two_versions_for_an_older_shard_names_no_calls_rather_than_none_made()
    {
        // The older shard's Kronikol reads the larger lines, and takes a position with no list for a scenario that made no calls.
        var folded = Assert.Single(HistoryFold.Fold([Shard("5.37.0", 12, ("t1", Call("SELECT 1"))), Shard("5.99.0", InteractionShape.Version, ("t2", Action("Click \"x\"")))]));
        Assert.Equal((12, "5.37.0"), (folded.Run.ShapeVersion, folded.Run.OldestGenerator));

        HistoryLedgerWriter.Append(Ledger, folded.Roster, folded.Run, "5.99.0", shapes: folded.Shapes);

        var line = HistoryLedgerReader.Read(Ledger, 0).Ledger!.LatestRun("Suite")!;
        Assert.Equal((null, null), (line.CallSets, line.ShapesHash));
        Assert.All(line.ShapeSet!, set => Assert.NotEmpty(set));
        Assert.DoesNotContain("Click", File.ReadAllText(Ledger), StringComparison.Ordinal);
        Assert.Empty(HistoryLedgerReader.Verify(Ledger));
    }
}
