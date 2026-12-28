using System.Text.Json;
using Kronikol.History;
using Kronikol.Reports;
using Kronikol.Tool;

namespace Kronikol.Tests.History;

/// <summary>
/// The order of a run folded from several fragments (plans/HISTORY_SIZE_PLAN.md 5.1 c). <c>record</c> took the fragments by
/// the paths they were found at, and the history action puts eight random hex digits in each artifact's name, so one
/// unchanged suite in four shards wrote up to twenty-four rosters. Two legs of a matrix hold the same scenarios, so each has
/// two positions, and which leg was at the first changed from run to run: a scenario nothing happened to read
/// <c>broke</c> at one and <c>fixed</c> at the other. A folded run's order now comes from what ran and where: positions by
/// feature, name and id; the holders of one id by the place their fragment was found at, then its host, then what they recorded.
/// </summary>
public class HistoryFoldOrderTests : IDisposable
{
    private static readonly DateTimeOffset At = new(2026, 12, 27, 9, 0, 0, TimeSpan.Zero);
    private readonly string _dir = Directory.CreateTempSubdirectory("kronikol-fold-order").FullName;
    private string Ledger => Path.Combine(_dir, "ledger", "history.jsonl");

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private static string Id(string name) => InteractionShape.Hash8(name) + InteractionShape.Hash8(name + ".");

    /// <summary>One position of a fragment: its scenario, its result, and what it recorded there.</summary>
    private sealed record Cell(string Feature, string Name, char Result = 'P', int Ms = 100, string Call = "GET /orders 200", string? Error = null, string? Label = null, string? Key = null);

    private static HistoryFragment Fragment(IReadOnlyList<Cell> cells, string? place = null, string? host = null, string runId = "gh:1:1", int second = 0, string? url = null, char attempt = '-')
    {
        // The id is the scenario's own; Label is what this fragment calls it, where two legs name one scenario differently,
        // and Key what its id is made from, where two scenarios have one name.
        var roster = HistoryRoster.Create("Suite", cells.Select(c => new HistoryRosterEntry(Id(c.Key ?? c.Feature + "|" + c.Name), c.Label ?? c.Name, c.Feature, null)).ToArray());
        var shapes = HistoryShapes.Create(cells.Select(c => "Caller>Api " + c.Call));
        var index = shapes.Calls.Select((line, i) => (line, i)).ToDictionary(p => p.line, p => p.i, StringComparer.Ordinal);
        var texts = cells.Select(c => c.Error).OfType<string>().Distinct().ToList();
        return new HistoryFragment(HistoryFormat.Version, roster, new HistoryRun
        {
            Id = runId, Suite = "Suite", Partial = null, At = At.AddSeconds(second), Branch = "main", Commit = "0123456", Provider = "GitHubActions", Url = url, Shards = 1,
            RosterHash = roster.Hash, Results = string.Concat(cells.Select(c => c.Result)), Attempts = new string(attempt, cells.Count),
            Durations = cells.Select(c => (int?)c.Ms).ToArray(), Calls = cells.Select(_ => 1).ToArray(),
            ShapeSet = cells.Select(c => InteractionShape.Hash8("Caller>Api " + c.Call)).ToArray(), ShapeOrdered = cells.Select(c => InteractionShape.Hash8("Caller>Api " + c.Call)).ToArray(),
            ShapeVersion = InteractionShape.Version, ShapesHash = shapes.Hash, CallSets = cells.Select(c => (IReadOnlyList<int>)[index["Caller>Api " + c.Call]]).ToArray(),
            Errors = cells.Select(c => c.Error is null ? null : "e" + (texts.IndexOf(c.Error) + 1)).ToArray(),
            ErrorText = texts.Select((text, i) => (Key: "e" + (i + 1), text)).ToDictionary(p => p.Key, p => p.text),
            Deps = ["Caller>Api"], Generator = "5.36.0"
        }, shapes) { Place = place, Host = host };
    }

    private static string Lines(HistoryFoldedRun folded) =>
        HistoryJson.RosterLine(folded.Roster) + "\n" + HistoryJson.ShapesLine(folded.Shapes!) + "\n" + HistoryJson.RunLine(folded.Run);

    /// <summary>A suite of 240 scenarios over twelve features, some failing, each making a call of its own.</summary>
    private static Cell[] Suite() => Enumerable.Range(0, 240)
        .Select(i => new Cell($"Feature {i * 7 % 12:00}", $"Scenario {i * 11 % 240:000}", i % 17 == 0 ? 'F' : 'P', 50 + i, $"GET /orders/{i % 40} 200", i % 17 == 0 ? $"expected {i}" : null))
        .ToArray();

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(8)]
    [InlineData(16)]
    public void Shards_fold_to_one_roster_whatever_order_they_come_in(int shards)
    {
        // Every tenth scenario runs in two shards, as a suite whose split overlaps does.
        var suite = Suite();
        var parts = Enumerable.Range(0, shards)
            .Select(s => Fragment(suite.Where((_, i) => i % shards == s || (i % 10 == 0 && (i + 1) % shards == s)).ToArray(), second: s % 3, url: s % 2 == 0 ? null : "https://ci/" + s)).ToArray();
        var random = new Random(7);

        var lines = Enumerable.Range(0, 60).Select(_ => Lines(Assert.Single(HistoryFold.Fold(parts.OrderBy(_ => random.Next()).ToArray())))).ToHashSet();

        Assert.Single(lines);
    }

    [Fact]
    public void Shards_fold_to_one_roster_whatever_the_split()
    {
        var suite = Suite();
        var random = new Random(3);
        var lines = new HashSet<string>();
        for (var split = 0; split < 40; split++)
        {
            var into = 2 + random.Next(6);
            var parts = suite.GroupBy(_ => random.Next(into)).Select(g => Fragment(g.ToArray())).ToArray();
            var folded = Assert.Single(HistoryFold.Fold(parts));
            // How many shards there were is what the line says of the split, and all it says.
            lines.Add(Lines(folded with { Run = folded.Run with { Shards = 1 } }));
        }

        Assert.Single(lines);
    }

    [Fact]
    public void Positions_go_by_feature_then_name_then_id()
    {
        var folded = Assert.Single(HistoryFold.Fold(
        [
            Fragment([new Cell("Orders", "b"), new Cell("Billing", "z")]),
            Fragment([new Cell("Orders", "a"), new Cell("billing", "a"), new Cell("Billing", "c")])
        ]));

        // Ordinally, so the same on every machine whatever its culture.
        Assert.Equal(["Billing/c", "Billing/z", "Orders/a", "Orders/b", "billing/a"], folded.Roster.Entries().Select(e => e.Feature + "/" + e.Name));
    }

    [Fact]
    public void Two_scenarios_of_one_name_go_by_their_ids()
    {
        // As two methods of one name in two files are: by the name alone they would lie as their shards came.
        var parts = Enumerable.Range(0, 6).Select(i => Fragment([new Cell("Orders", "X", Ms: i, Key: "X in file " + i)])).ToArray();

        foreach (var order in new[] { parts, parts.Reverse().ToArray(), [parts[3], parts[0], parts[5], parts[1], parts[4], parts[2]] })
            Assert.Equal(parts.Select(p => p.Roster.Ids[0]).Order(StringComparer.Ordinal), Assert.Single(HistoryFold.Fold(order)).Roster.Ids);
    }

    [Fact]
    public void A_run_of_one_fragment_keeps_its_reports_order()
    {
        var folded = Assert.Single(HistoryFold.Fold([Fragment([new Cell("Orders", "b"), new Cell("Billing", "z"), new Cell("Orders", "a")])]));

        Assert.Equal(["b", "z", "a"], folded.Roster.Names);
    }

    // ─── One scenario on two legs ───────────────────────────────

    private static readonly string[] Hosts = ["net10.0 linux x64", "net10.0 windows x64"];

    /// <summary>What each leg recorded for scenario X, in ledger order, over both ways round the legs can come.</summary>
    private static HashSet<string> OrderOfX(Func<HistoryFragment> first, Func<HistoryFragment> second) =>
    [
        .. new[] { new[] { first(), second() }, [second(), first()] }.Select(legs =>
        {
            var folded = Assert.Single(HistoryFold.Fold(legs));
            return string.Join(" ", Enumerable.Range(0, folded.Roster.Count).Where(i => folded.Roster.Ids[i] == Id("Orders|X")).Select(i => $"{folded.Run.Results[i]}{folded.Run.DurationAt(i)}"));
        })
    ];

    [Fact]
    public void A_scenario_on_two_legs_keeps_its_place_by_where_its_fragment_was_found()
    {
        // The leg that fails is first or second by its place alone, though the other leg's host sorts first.
        HistoryFragment Leg(string name, string hex, char result, string host) =>
            Fragment([new Cell("Orders", "X", result), new Cell("Orders", "Y")], HistoryFragment.PlaceOf($"/w/fold/kronikol-history-{name}-1-{hex}/Reports/History.run.json"), host);

        Assert.Equal(["F100 P100"], OrderOfX(() => Leg("a", "ffffffff", 'F', Hosts[1]), () => Leg("b", "00000000", 'P', Hosts[0])));
        Assert.Equal(["P100 F100"], OrderOfX(() => Leg("a", "ffffffff", 'P', Hosts[1]), () => Leg("b", "00000000", 'F', Hosts[0])));
    }

    [Fact]
    public void Legs_of_one_job_go_by_the_host_they_ran_on()
    {
        // A matrix gives its legs one job's name, so save's artifacts differ in their random digits alone.
        HistoryFragment Leg(string hex, char result, string host) =>
            Fragment([new Cell("Orders", "X", result), new Cell("Orders", "Y")], HistoryFragment.PlaceOf($"/w/fold/kronikol-history-test-1-{hex}/Reports/History.run.json"), host);

        Assert.Equal(["F100 P100"], OrderOfX(() => Leg("ffffffff", 'F', Hosts[0]), () => Leg("00000000", 'P', Hosts[1])));
        Assert.Equal(["P100 F100"], OrderOfX(() => Leg("ffffffff", 'P', Hosts[0]), () => Leg("00000000", 'F', Hosts[1])));
    }

    [Fact]
    public void Legs_nothing_tells_apart_go_by_what_they_recorded()
    {
        HistoryFragment Leg(params Cell[] cells) => Fragment([.. cells, new Cell("Orders", "Y")], "/w/fold/Reports/History.run.json", Hosts[0]);

        // A pass, a failure, then no verdict; among passes by the calls, how many, and how long they took.
        Assert.Equal(["P100 F50"], OrderOfX(() => Leg(new Cell("Orders", "X", 'F', 50)), () => Leg(new Cell("Orders", "X"))));
        Assert.Equal(["F100 ?50"], OrderOfX(() => Leg(new Cell("Orders", "X", '?', 50)), () => Leg(new Cell("Orders", "X", 'F'))));
        Assert.Equal(["P50 P100"], OrderOfX(() => Leg(new Cell("Orders", "X")), () => Leg(new Cell("Orders", "X", Ms: 50))));
    }

    [Fact]
    public void What_tied_legs_call_a_scenario_does_not_move_with_what_they_recorded()
    {
        // The roster is written again whenever a name in it moves, so names that followed the results would write it every run.
        HistoryFragment Leg(string label, char result) => Fragment([new Cell("Orders", "X", result, Label: label)], "/w/fold/Reports/History.run.json", Hosts[0]);

        var one = Assert.Single(HistoryFold.Fold([Leg("X on Linux", 'P'), Leg("X on Windows", 'F')]));
        var two = Assert.Single(HistoryFold.Fold([Leg("X on Linux", 'F'), Leg("X on Windows", 'P')]));

        Assert.Equal(["X on Linux", "X on Windows"], one.Roster.Names);
        Assert.Equal(HistoryJson.RosterLine(one.Roster), HistoryJson.RosterLine(two.Roster));
        Assert.Equal(("PF", "PF"), (one.Run.Results, two.Run.Results));
    }

    [Fact]
    public void Two_scenarios_a_leg_cannot_tell_apart_keep_the_order_it_ran_them_in()
    {
        // The same row twice in one leg: a failure first there stays first, and only the legs are ordered.
        HistoryFragment Leg(string host, params char[] results) =>
            Fragment(results.Select((r, i) => new Cell("Orders", "X", r, 100 + i)).ToArray(), "/w/fold/Reports/History.run.json", host);

        Assert.Equal(["F100 P101 P100 F101"], OrderOfX(() => Leg(Hosts[1], 'P', 'F'), () => Leg(Hosts[0], 'F', 'P')));
        Assert.Equal(["F100 P101 F100 F101"], OrderOfX(() => Leg(Hosts[0], 'F', 'F'), () => Leg(Hosts[0], 'F', 'P')));
    }

    [Fact]
    public void A_leg_that_names_one_scenario_two_ways_keeps_each_name_with_what_it_recorded()
    {
        // No other leg ties with it, so there is nothing to order: its rows stay as they are, names and all.
        var leg = Fragment([new Cell("Orders", "X", 'F', Label: "X twice"), new Cell("Orders", "X", Label: "X once")], host: Hosts[0]);

        var folded = Assert.Single(HistoryFold.Fold([Fragment([new Cell("Orders", "Y")], host: Hosts[1]), leg]));

        Assert.Equal(["X twice", "X once", "Y"], folded.Roster.Names);
        Assert.Equal("FPP", folded.Run.Results);
    }

    [Theory]
    [InlineData("/tmp/x/kronikol-history-test-1-0a1b2c3d/tests/Reports/History.run.json", "/tmp/x/kronikol-history-test-1/tests/Reports/History.run.json")]
    [InlineData(@"C:\x\kronikol-history-e2e-shard-2-12-ffffffff\Reports\History.run.json", @"C:\x\kronikol-history-e2e-shard-2-1\Reports\History.run.json")]
    // The wiki's recipe, a folder of the consumer's own, and a report under another name stay as they are.
    [InlineData("/tmp/x/kronikol-history-test-0-1/Reports/History.run.json", "/tmp/x/kronikol-history-test-0-1/Reports/History.run.json")]
    [InlineData("/tmp/x/results-1-0a1b2c3d/Reports/History.run.json", "/tmp/x/results-1-0a1b2c3d/Reports/History.run.json")]
    public void A_fragments_place_is_its_path_without_what_save_adds_at_random(string path, string place) =>
        Assert.Equal(place, HistoryFragment.PlaceOf(path));

    [Theory]
    [InlineData("test", "test-windows")]
    [InlineData("test", "test.net8")]
    [InlineData("e2e", "e2e-shard")]
    [InlineData("a", "b")]
    public void Jobs_whose_names_extend_one_another_keep_the_order_their_paths_had(string first, string second)
    {
        // As 5.35.2 took them, whose order every ledger recorded so far holds: a leg that changed places would read the other's results.
        static string PathOf(string job, int attempt) => $"/w/fold/kronikol-history-{job}-{attempt}-0a1b2c3d/Reports/History.run.json";
        Assert.True(string.CompareOrdinal(PathOf(first, 1), PathOf(second, 1)) < 0);

        // And whatever the attempt: a run's fragments all carry the one it is.
        foreach (var attempt in new[] { 1, 2, 10 })
            Assert.True(string.CompareOrdinal(HistoryFragment.PlaceOf(PathOf(first, attempt)), HistoryFragment.PlaceOf(PathOf(second, attempt))) < 0);
    }

    [Fact]
    public void Legs_nothing_tells_apart_go_by_their_calls_before_their_times()
    {
        HistoryFragment Leg(string call, int calls, int ms, string ordered = "") => Fragment([new Cell("Orders", "X", Ms: ms, Call: call)], "/w/fold/Reports/History.run.json", Hosts[0]) is var f
            ? f with { Run = f.Run with { Calls = [calls], ShapeOrdered = [ordered.Length > 0 ? ordered : f.Run.ShapeOrdered![0]] } } : f;

        // The leg that makes the same calls each run keeps its place, though it is the slower one this time and the quicker the next.
        foreach (var (slow, quick) in new[] { (900, 1), (1, 900) })
        {
            string First(HistoryFragment a, HistoryFragment b) => Assert.Single(OrderOfX(() => a, () => b)).Split(' ')[0];
            var (one, two) = (Leg("GET /a 200", 1, slow), Leg("GET /b 200", 1, quick));
            Assert.Equal(string.CompareOrdinal(one.Run.ShapeSet![0], two.Run.ShapeSet![0]) < 0 ? $"P{slow}" : $"P{quick}", First(one, two));
            Assert.Equal($"P{slow}", First(Leg("GET /a 200", 2, slow, "11111111"), Leg("GET /a 200", 2, quick, "22222222")));
            Assert.Equal($"P{slow}", First(Leg("GET /a 200", 2, slow), Leg("GET /a 200", 3, quick)));
        }
    }

    [Fact]
    public void A_merged_reports_order_finds_its_line_and_puts_it_in_its_own()
    {
        // The line of a folded run has an order of its own, and the report merged from the same shards has the shards'.
        var folded = Assert.Single(HistoryFold.Fold(
        [
            Fragment([new Cell("Billing", "Refund an order", Ms: 1), new Cell("Billing", "Charge a card", 'F', 2, Error: "boom")]),
            Fragment([new Cell("Orders", "Place", Ms: 3), new Cell("Orders", "Cancel", Ms: 4, Call: "GET /cancel 200")])
        ]));
        var report = HistoryRoster.Create("Suite", new[] { ("Billing", "Refund an order"), ("Billing", "Charge a card"), ("Orders", "Place"), ("Orders", "Cancel") }
            .Select(s => new HistoryRosterEntry(Id(s.Item1 + "|" + s.Item2), s.Item2, s.Item1, null)).ToArray());

        var line = HistoryFold.InTheOrderOf(folded.Run, folded.Roster, report)!;

        Assert.NotEqual(folded.Roster.Ids, report.Ids);
        Assert.Equal(("PFPP", report.Hash), (line.Results, line.RosterHash));
        Assert.Equal([1, 2, 3, 4], line.Durations);
        Assert.Equal(new string?[] { null, "boom", null, null }, Enumerable.Range(0, 4).Select(line.ErrorAt));
        Assert.Equal(["Caller>Api GET /cancel 200"], line.CallSetAt(3)!.Select(i => folded.Shapes!.Calls[i]));
        // Another shard's report is not this run's.
        Assert.Null(HistoryFold.InTheOrderOf(folded.Run, folded.Roster, HistoryRoster.Create("Suite", report.Entries().Take(2).ToArray())));
    }

    [Fact]
    public void Everything_a_line_says_by_position_moves_with_its_scenario()
    {
        string[] names = ["a", "b", "c", "d"];
        HistoryRoster Roster(params int[] order) => HistoryRoster.Create("Suite", order.Select(i => new HistoryRosterEntry(Id(names[i]), names[i], "Orders", null)).ToArray());
        T[] Four<T>(Func<int, T> of) => [.. Enumerable.Range(0, 4).Select(of)];
        // Each member says which position it is from, so one left behind shows.
        var bridge = new HistoryBridge { ShapeSet = Four(i => "bs" + i), ShapeOrdered = Four(i => "bo" + i), ShapesHash = "b", CallSets = Four(i => (IReadOnlyList<int>)[i + 4]), Calls = Four(i => i + 40) };
        var run = Fragment(Four(i => new Cell("Orders", names[i]))).Run with
        {
            Results = "PFS?", Attempts = "1234", Durations = Four(i => (int?)i), Calls = Four(i => i + 10), ShapeSet = Four(i => "s" + i), ShapeOrdered = Four(i => "o" + i),
            CallSets = Four(i => (IReadOnlyList<int>)[i]), Errors = Four(i => i == 1 ? "e1" : null), Bridge = new Dictionary<string, HistoryBridge> { ["11"] = bridge, ["8"] = new() }
        };
        int[] order = [2, 0, 3, 1];

        var moved = HistoryFold.InTheOrderOf(run, Roster(0, 1, 2, 3), Roster(order))!;

        Assert.Equal(("SP?F", "3142", Roster(order).Hash), (moved.Results, moved.Attempts, moved.RosterHash));
        Assert.Equal(order.Select(i => (int?)i), moved.Durations);
        Assert.Equal(order.Select(i => i + 10), moved.Calls);
        Assert.Equal(order.Select(i => "s" + i), moved.ShapeSet);
        Assert.Equal(order.Select(i => "o" + i), moved.ShapeOrdered);
        Assert.Equal(order, moved.CallSets!.Select(set => set[0]));
        Assert.Equal([null, null, null, "e1"], moved.Errors);
        var under = moved.Bridge!["11"];
        Assert.Equal(order.Select(i => "bs" + i), under.ShapeSet);
        Assert.Equal(order.Select(i => "bo" + i), under.ShapeOrdered);
        Assert.Equal(order.Select(i => i + 4), under.CallSets!.Select(set => set[0]));
        Assert.Equal(order.Select(i => i + 40), under.Calls);
        Assert.True(moved.Bridge["8"].IsEmpty);
    }

    // ─── Through record ─────────────────────────────────────────

    private void Write(string directory, HistoryFragment fragment)
    {
        var at = Path.Combine(_dir, "in", directory.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(at);
        File.WriteAllText(Path.Combine(at, HistoryFormat.FragmentFileName), HistoryFragment.Write(fragment.Roster, fragment.Run, "5.36.0", fragment.Shapes, rawCalls: null, fragment.Host));
    }

    private void Record()
    {
        var (output, error) = (new StringWriter(), new StringWriter());
        Assert.True(HistoryCommand.Run(["record", Path.Combine(_dir, "in"), "--history", Ledger], output, error, _ => null) == 0, error.ToString() + output);
        Directory.Delete(Path.Combine(_dir, "in"), recursive: true);
    }

    private IReadOnlyList<ScenarioHistory> LatestReading()
    {
        var ledger = HistoryLedgerReader.Read(Ledger, 50).Ledger!;
        var current = ledger.LatestRun("Suite")!;
        return HistoryAnalyzer.Analyse(ledger, ledger.Roster(current.RosterHash)!, current, new HistoryAnalysisOptions { Window = 50, MinRuns = 2 }).Scenarios;
    }

    [Fact]
    public void Two_legs_whose_artifacts_sort_the_other_way_read_as_unchanged()
    {
        // X fails on Windows and passes on Linux in both runs. Only the random digits in the artifacts' names differ.
        foreach (var (run, linux, windows) in new[] { (1, "0000000a", "0000000b"), (2, "0000000b", "0000000a") })
        {
            Write($"kronikol-history-test-1-{linux}/Reports", Fragment([new Cell("Orders", "X"), new Cell("Orders", "Y")], host: Hosts[0], runId: $"gh:{run}:1", second: run * 60));
            Write($"kronikol-history-test-1-{windows}/Reports", Fragment([new Cell("Orders", "X", 'F', Error: "boom"), new Cell("Orders", "Y")], host: Hosts[1], runId: $"gh:{run}:1", second: run * 60));
            Record();
        }

        var x = LatestReading().Where(s => s.Name == "X").ToList();

        Assert.Equal(2, x.Count);
        Assert.All(x, s => Assert.DoesNotContain(s.Verdicts, v => v is HistoryVerdictKind.Broke or HistoryVerdictKind.Fixed));
        Assert.Equal(1, File.ReadLines(Ledger).Count(l => l.Contains("\"t\":\"roster\"", StringComparison.Ordinal)));
    }

    [Fact]
    public void A_leg_with_a_kept_retry_sorts_where_it_does_without_one()
    {
        // Attempt one under runs/ and the retry on top are one fragment, which must not forget where it was found or its host.
        void Run(int run, bool retried)
        {
            var linux = Fragment([new Cell("Orders", "X"), new Cell("Orders", "Y")], host: Hosts[0], runId: $"gh:{run}:1", second: run * 60);
            var windows = Fragment([new Cell("Orders", "X", 'F', Error: "boom"), new Cell("Orders", "Y")], host: Hosts[1], runId: $"gh:{run}:1", second: run * 60);
            Write("kronikol-history-test-1-00000001/Reports", windows);
            Write("kronikol-history-test-1-00000002/Reports", linux);
            // The leg that sorts last, so one that forgot its host, or where it was found, would go in front of the other.
            if (retried)
                Write("kronikol-history-test-1-00000001/Reports/runs/one", Fragment([new Cell("Orders", "X", 'F', Error: "boom"), new Cell("Orders", "Y", 'F', Error: "slow")], host: Hosts[1], runId: $"gh:{run}:1", second: run * 60 - 30));
            Record();
        }

        Run(1, retried: false);
        Run(2, retried: true);

        var results = File.ReadLines(Ledger).Select(l => JsonDocument.Parse(l).RootElement).Where(l => l.TryGetProperty("results", out _)).Select(l => l.GetProperty("results").GetString()).ToList();
        Assert.Equal(["PFPP", "PFPP"], results);
    }

    [Fact]
    public void The_order_reaches_legs_told_apart_by_several_inputs()
    {
        // Two folders given to record, as a job that ran two target frameworks gives them: the path comes first, as it always has.
        foreach (var run in new[] { 1, 2 })
        {
            Write("net8/Reports", Fragment([new Cell("Orders", "X", 'F', Error: "boom")], host: Hosts[1], runId: $"gh:{run}:1", second: run * 60));
            Write("net9/Reports", Fragment([new Cell("Orders", "X")], host: Hosts[0], runId: $"gh:{run}:1", second: run * 60));
            var (output, error) = (new StringWriter(), new StringWriter());
            var inputs = new[] { Path.Combine(_dir, "in", "net9"), Path.Combine(_dir, "in", "net8") };
            Assert.True(HistoryCommand.Run(["record", .. run == 1 ? inputs : inputs.Reverse(), "--history", Ledger], output, error, _ => null) == 0, error.ToString() + output);
        }

        Assert.Equal(["FP", "FP"], HistoryLedgerReader.Read(Ledger, 50).Ledger!.Runs("Suite").Select(r => r.Results));
    }

    [Fact]
    public void Runs_recorded_together_keep_their_order_among_each_other()
    {
        // Two attempts of one workflow run in one folder: attempt 2 is the newest line however its fragments sort.
        Write("a/Reports", Fragment([new Cell("Orders", "Z")], host: Hosts[1], runId: "gh:7:1", second: 1));
        Write("b/Reports", Fragment([new Cell("Orders", "A")], host: Hosts[0], runId: "gh:7:2", second: 2));
        Record();

        Assert.Equal(["gh:7:1", "gh:7:2"], HistoryLedgerReader.Read(Ledger, 50).Ledger!.Runs("Suite").Select(r => r.Id));

        // Only the fragments of one run are ordered by where they were found.
        var folded = HistoryFold.Fold([Fragment([new Cell("Orders", "Z")], place: "b", runId: "gh:8:1"), Fragment([new Cell("Orders", "A")], place: "a", runId: "gh:8:2")]);
        Assert.Equal(["gh:8:1", "gh:8:2"], folded.Select(f => f.Run.Id));
    }

    // ─── Where each position went ───────────────────────────────

    [Fact]
    public void The_fold_says_where_each_position_went()
    {
        // Three shards sharing scenarios, one of them holding a scenario twice, and one made of two attempts.
        var suite = Suite();
        var retried = HistoryFold.Attempts(
        [
            Fragment(suite.Take(30).Select(c => c with { Result = 'F', Ms = 9000, Error = "first" }).ToArray(), second: 1),
            Fragment(suite.Take(10).ToArray(), second: 2)
        ]);
        var shards = new[]
        {
            Fragment(suite.Skip(20).Take(60).ToArray(), host: Hosts[1]),
            retried,
            Fragment([.. suite.Skip(70).Take(40), suite[70] with { Ms = 7 }], host: Hosts[0])
        };

        var folded = Assert.Single(HistoryFold.Fold(shards));

        Assert.Equal(shards, folded.Positions.Select(p => p.Fragment));
        foreach (var (fragment, positions) in folded.Positions)
        {
            Assert.Equal(fragment.Roster.Count, positions.Count);
            for (var i = 0; i < positions.Count; i++)
            {
                var at = positions[i];
                Assert.Equal(fragment.Roster.Ids[i], folded.Roster.Ids[at]);
                Assert.Equal((fragment.Run.ResultAt(i), fragment.Run.DurationAt(i), fragment.Run.AttemptAt(i), fragment.Run.ShapeSetAt(i), fragment.Run.ErrorAt(i)),
                    (folded.Run.ResultAt(at), folded.Run.DurationAt(at), folded.Run.AttemptAt(at), folded.Run.ShapeSetAt(at), folded.Run.ErrorAt(at)));
            }
        }
        Assert.Equal(Enumerable.Range(0, folded.Roster.Count), folded.Positions.SelectMany(p => p.Positions).Order());
    }

    [Fact]
    public void A_run_of_one_fragment_says_so_too()
    {
        var only = Fragment([new Cell("Orders", "b"), new Cell("Orders", "a")]);

        var (fragment, positions) = Assert.Single(Assert.Single(HistoryFold.Fold([only])).Positions);

        Assert.Same(only, fragment);
        Assert.Equal([0, 1], positions);
    }

    [Fact]
    public void What_a_folded_line_takes_from_one_shard_does_not_depend_on_which_came_first()
    {
        // Where two shards set two thresholds, or carry two pipeline links, the line takes the same one whatever their order.
        var parts = new[]
        {
            Fragment([new Cell("Orders", "a")], second: 2, url: "https://ci/2"),
            Fragment([new Cell("Orders", "b")], second: 1, url: "https://ci/1")
        };
        parts[0] = parts[0] with { Run = parts[0].Run with { PartialThreshold = 0.5 } };
        parts[1] = parts[1] with { Run = parts[1].Run with { PartialThreshold = 0.2 } };

        var one = Assert.Single(HistoryFold.Fold(parts)).Run;
        var two = Assert.Single(HistoryFold.Fold(parts.Reverse())).Run;

        Assert.Equal((one.Url, one.PartialThreshold), (two.Url, two.PartialThreshold));
    }
}
