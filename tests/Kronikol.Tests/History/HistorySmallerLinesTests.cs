using System.Text;
using System.Text.Json;
using Kronikol.History;
using Kronikol.Reports;
using Kronikol.Tool;
using Kronikol.Tracking;
using static Kronikol.Tests.History.LedgerRuns;

namespace Kronikol.Tests.History;

/// <summary>
/// A ledger line says only what its run adds (plans/HISTORY_SIZE_PLAN.md 5.2, #246). Every roster repeated each scenario's
/// name and every run line its calls, so the ledger of a suite of 4,987 scenarios grew half a megabyte a run, over nine tenths
/// of it in the file already. A scenario, a call and a set of calls are now each written once, under the keys they have
/// always had. The format's version stays 1: a released reader takes what a line leaves out as absent and reads past the two
/// new kinds of line, so a suite whose own Kronikol is older is the one thing that still gets the lines it names things from.
/// </summary>
public class HistorySmallerLinesTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("kronikol-smaller").FullName;
    private string Ledger => Path.Combine(_dir, "history.jsonl");

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    /// <summary>Appends the run and returns the lines it added.</summary>
    private JsonElement[] Append(HistoryFragment run, string? to = null) => AppendTo(to ?? Ledger, run);

    private static string[] Texts(JsonElement array) => array.EnumerateArray().Select(v => v.GetString()!).ToArray();

    private HistoryLedger Read(string? from = null, int window = 50) => HistoryLedgerReader.Read(from ?? Ledger, window).Ledger!;

    // ─── What a run writes ──────────────────────────────────────

    [Fact]
    public void A_run_writes_only_the_scenarios_and_calls_the_ledger_did_not_have()
    {
        var first = Append(Run(1, Now, A, B, C));
        Assert.Equal("header scenarios roster sets run", Kinds(first));
        Assert.Equal(["a", "b", "c"], Texts(first[1].GetProperty("ids")));
        Assert.Equal(["Take an order", "Cancel an order", "List orders"], Texts(first[1].GetProperty("names")));
        Assert.Equal(["t", "hash", "suite", "ids"], first[2].EnumerateObject().Select(p => p.Name));
        // Three calls, and two sets of them: two scenarios make the same calls.
        Assert.Equal(3, first[3].GetProperty("calls").EnumerateObject().Count());
        Assert.Equal(2, first[3].GetProperty("sets").EnumerateObject().Count());
        Assert.DoesNotContain(first[4].EnumerateObject().Select(p => p.Name), n => n is "callSets" or "shapes" or "shapeOrdered" or "errors" or "errorText" or "attempts");

        // The same run again a day later says nothing twice.
        Assert.Equal("run", Kinds(Append(Run(2, Now, A, B, C))));

        // One scenario renamed and one call changed: that name with the ids it is among, that call, the set that holds it.
        var changed = Append(Run(3, Now, A with { Name = "Take a large order" }, B with { Calls = "three four" }, C));
        Assert.Equal("scenarios roster sets run", Kinds(changed));
        Assert.Equal(["a"], Texts(changed[0].GetProperty("ids")));
        Assert.Equal([Call("four")], changed[2].GetProperty("calls").EnumerateObject().Select(c => c.Value.GetString()));
        Assert.Equal(["2"], changed[2].GetProperty("sets").EnumerateObject().Select(s => s.Value.GetArrayLength().ToString()));

        // A scenario more: a roster of its own, and that scenario's name alone.
        var grown = Append(Run(4, Now, A with { Name = "Take a large order" }, B with { Calls = "three four" }, C, new S("d", "Refund an order", "one")));
        Assert.Equal("scenarios roster sets run", Kinds(grown));
        Assert.Equal(["d"], Texts(grown[0].GetProperty("ids")));
        Assert.Empty(HistoryLedgerReader.Verify(Ledger));
    }

    [Fact]
    public void What_only_a_line_of_the_larger_form_says_is_said_again()
    {
        Append(Run(1, Before, A, B, C));
        Append(Run(2, Before, A, B, C));

        var added = Append(Run(3, Now, A, B, C));

        // The roster line names its scenarios, and stays for as long as a run has that roster. The calls are written once more,
        // for good: the line that has them goes when its run leaves the file.
        Assert.Equal("sets run", Kinds(added));
        Assert.Equal(3, added[0].GetProperty("calls").EnumerateObject().Count());
        Assert.Equal("run", Kinds(Append(Run(4, Now, A, B, C))));

        // Another roster has no such line, and a name that only the first one's gives is written for it.
        var grown = Append(Run(5, Now, A, B, C, new S("d", "Refund an order", "one")));
        Assert.Equal("scenarios roster sets run", Kinds(grown));
        Assert.Equal(["a", "b", "c", "d"], Texts(grown[0].GetProperty("ids")));
        Assert.Equal(["Take an order, Cancel an order, List orders", "Take an order, Cancel an order, List orders, Refund an order"],
            new[] { 1, 5 }.Select(n => string.Join(", ", Read().Roster(Read().Runs("Suite").Single(r => r.Id == $"gh:{n}:1").RosterHash)!.Names)));
    }

    [Fact]
    public void What_a_line_of_the_larger_form_brought_in_is_described_too()
    {
        // Between two runs in the smaller form one came from an older Kronikol, with a scenario the ledger had not described.
        Append(Run(1, Now, A));
        Append(Run(2, Before, A, B));

        // Its roster names both, for the runs that have that roster.
        var added = Append(Run(3, Now, A, B));
        Assert.Equal("sets run", Kinds(added));
        Assert.Equal([Call("three")], added[0].GetProperty("calls").EnumerateObject().Select(c => c.Value.GetString()));

        // In a roster of its own it is described, and the one described before is not.
        var alone = Append(Run(4, Now, B, A));
        Assert.Equal("scenarios roster run", Kinds(alone));
        Assert.Equal(["b"], Texts(alone[0].GetProperty("ids")));
        Assert.Equal([B.Name, A.Name], Read().Roster(Read().LatestRun("Suite")!.RosterHash)!.Names);
    }

    [Fact]
    public void A_scenario_moved_to_another_feature_is_described_again()
    {
        Append(Run(1, Now, A, B));

        var added = Append(Run(2, Now, A with { Feature = "Baskets" }, B));

        Assert.Equal("scenarios roster run", Kinds(added));
        Assert.Equal(["Baskets"], Texts(added[0].GetProperty("features")));
        Assert.Equal(["Baskets", "Orders"], Read().Roster(Read().LatestRun("Suite")!.RosterHash)!.Features);
    }

    [Fact]
    public void A_run_line_keeps_what_there_is_to_say_and_only_that()
    {
        var plain = Append(Run(1, Now, A, B))[^1];
        Assert.False(plain.TryGetProperty("errors", out _) || plain.TryGetProperty("attempts", out _));

        // A failure and its text; an attempt counted, with the error a pass on retry recovered from.
        var told = Append(Run(2, Now, A with { Result = 'F', Error = "boom" }, B with { Attempt = '2', Error = "slow" }))[^1];
        Assert.Equal(["e1", "e2"], Texts(told.GetProperty("errors")));
        Assert.Equal("-2", told.GetProperty("attempts").GetString());

        var ledger = Read();
        var run = ledger.LatestRun("Suite")!;
        Assert.Equal(("boom", "slow", 2, (int?)null), (run.ErrorAt(0), run.ErrorAt(1), run.AttemptAt(1), run.AttemptAt(0)));
        Assert.Equal((null, (int?)null), (ledger.Runs("Suite")[0].ErrorAt(0), ledger.Runs("Suite")[0].AttemptAt(0)));
    }

    [Fact]
    public void The_calls_behind_a_fingerprint_are_the_ledgers_to_name()
    {
        Append(Run(1, Now, A, B with { Calls = "" }));
        var ledger = Read();
        var run = ledger.LatestRun("Suite")!;

        Assert.Equal([Call("one"), Call("two")], ledger.CallsOf(run.ShapeSetAt(0)!));
        // A scenario that made no calls made none; a fingerprint no line names is not that.
        Assert.Empty(ledger.CallsOf(run.ShapeSetAt(1)!)!);
        Assert.Null(ledger.CallsOf("ffffffff"));
        Assert.Null(run.CallSets);
    }

    // ─── Who gets them ──────────────────────────────────────────

    public static TheoryData<string?> OlderOrUnnamed => new() { "5.37.99", "3.9.0", null, "", "a build of mine", "5.38" };

    [Theory]
    [MemberData(nameof(OlderOrUnnamed))]
    public void A_suite_on_an_older_Kronikol_gets_the_lines_it_names_things_from(string? generator)
    {
        // Its own library reads these lines at the end of each run, and before 5.38.0 no other line named them. "5.38" names no
        // build of Kronikol; read as a version it is older than 5.38.0.
        var lines = Append(Run(1, generator, A, B, C));

        Assert.Equal("header roster shapes run", Kinds(lines));
        Assert.Equal(["Take an order", "Cancel an order", "List orders"], Texts(lines[1].GetProperty("names")));
        foreach (var member in new[] { "callSets", "shapes", "shapeOrdered", "attempts", "errors" })
            Assert.True(lines[3].TryGetProperty(member, out _), member);
    }

    [Theory]
    [InlineData(Now, Before)]
    [InlineData(Before, Now)]
    [InlineData(Now, null)]
    [InlineData("6.0.0", Before)]
    public void One_shard_on_an_older_Kronikol_decides_for_the_whole_run(string? first, string? second)
    {
        // Whichever shard is the newest: the line names the newest Kronikol, and the older one has to read it.
        foreach (var newestFirst in new[] { true, false })
        {
            var path = Path.Combine(_dir, $"{newestFirst}.jsonl");
            var one = Run(1, first, A) is var a && newestFirst ? a with { Run = a.Run with { At = At.AddHours(9) } } : Run(1, first, A);
            var folded = Assert.Single(HistoryFold.Fold([one, Run(1, second, B)]));

            var lines = Append(new HistoryFragment(1, folded.Roster, folded.Run, folded.Shapes), path);

            Assert.Equal("header roster shapes run", Kinds(lines));
        }
        var alike = Assert.Single(HistoryFold.Fold([Run(1, Now, A), Run(1, "5.40.1", B)]));
        Assert.Equal("header scenarios roster sets run", Kinds(Append(new HistoryFragment(1, alike.Roster, alike.Run, alike.Shapes))));
    }

    [Fact]
    public void A_scenario_that_made_no_calls_says_so_by_itself()
    {
        // The fingerprint of no calls is all there is to say of them, so no line has to, and none can be lost.
        var quiet = A with { Calls = "" };
        Assert.Equal("header scenarios roster run", Kinds(Append(Run(1, Now, quiet))));
        Assert.Empty(HistoryLedgerReader.Verify(Ledger));
        Assert.Empty(Read().CallsOf(Read().LatestRun("Suite")!.ShapeSetAt(0)!)!);

        // What it made next is new and what it made before is gone, either way round.
        Assert.Equal("sets run", Kinds(Append(Run(2, Now, A))));
        Assert.Equal([Call("one"), Call("two")], Latest().NewCalls);
        Assert.Equal("run", Kinds(Append(Run(3, Now, quiet))));
        Assert.Equal([Call("one"), Call("two")], Latest().GoneCalls);

        ScenarioHistory Latest() => Read() is var ledger && ledger.LatestRun("Suite") is { } run
            ? HistoryAnalyzer.Analyse(ledger, ledger.Roster(run.RosterHash)!, run, new HistoryAnalysisOptions { MinRuns = 1 }).Scenarios.Single() : throw new InvalidOperationException();
    }

    [Fact]
    public void A_shard_that_does_not_name_its_calls_leaves_them_unnamed()
    {
        // Fingerprints and no list of calls, as a fragment from before 3.17.0 has them. That is not a scenario that made none.
        var silent = Run(1, Now, B);
        silent = silent with { Shapes = null, Run = silent.Run with { ShapesHash = null, CallSets = null } };
        var folded = Assert.Single(HistoryFold.Fold([Run(1, Now, A), silent]));

        Assert.Equal("header scenarios roster sets run", Kinds(Append(new HistoryFragment(1, folded.Roster, folded.Run, folded.Shapes))));

        var ledger = Read();
        var (run, names) = (ledger.LatestRun("Suite")!, ledger.Rosters.Single().Names);
        Assert.Null(ledger.CallsOf(run.ShapeSetAt(names.ToList().IndexOf(B.Name))!));
        Assert.Equal([Call("one"), Call("two")], ledger.CallsOf(run.ShapeSetAt(names.ToList().IndexOf(A.Name))!));
    }

    [Fact]
    public void Two_suites_of_one_ledger_each_get_their_own_form()
    {
        Append(Run(1, Now, "New", "main", A));
        var older = Append(Run(1, Before, "Old", "main", B));
        var newer = Append(Run(2, Now, "New", "main", A));

        Assert.Equal("roster shapes run", Kinds(older));
        Assert.Equal("run", Kinds(newer));
        Assert.Empty(HistoryLedgerReader.Verify(Ledger));
    }

    // ─── Reading ────────────────────────────────────────────────

    /// <summary>Ten runs in which every verdict that reads names or calls comes up: a failure, a fix, a flip, a changed call and back, a count, a rename, one gone, one new.</summary>
    private static IEnumerable<S[]> Story()
    {
        var calm = new[] { A, B, C, new S("d", "Refund an order", "five"), new S("e", "Print an order", "one two") };
        yield return calm;
        yield return calm;
        yield return [A, B with { Result = 'F', Error = "boom" }, C, calm[3], calm[4]];
        yield return [A, B, C, calm[3], calm[4] with { Calls = "one six" }];
        yield return [A, B with { Result = 'F', Error = "boom" }, C, calm[3], calm[4]];
        yield return [A with { Name = "Take any order" }, B, C with { Calls = "one seven" }, calm[3], calm[4]];
        yield return [A with { Name = "Take any order" }, B, C with { Calls = "one seven" }, calm[3] with { Calls = "five five" }, calm[4] with { Calls = "one six" }];
        yield return [A with { Name = "Take any order", Attempt = '2', Error = "slow" }, B, C with { Calls = "one seven" }, calm[3] with { Calls = "five five" }];
        yield return [A with { Name = "Take any order" }, B, C with { Calls = "one eight" }, calm[3] with { Calls = "five five" }, new S("f", "Weigh an order", "nine")];
        yield return [A with { Name = "Take any order" }, B, C with { Calls = "" }, calm[3] with { Calls = "five" }, new S("f", "Weigh an order", "nine")];
    }

    private static string Reading(HistoryVerdicts verdicts) => JsonSerializer.Serialize(new
    {
        Scenarios = verdicts.Scenarios.Select(s => new { s.StableId, s.Name, s.Feature, Primary = s.Primary.ToString(), All = s.Verdicts.Select(v => v.ToString()).Order(), s.Evidence, s.Series, s.NewCalls, s.GoneCalls, s.PreviousCalls, s.Calls, s.DurationP95 }),
        verdicts.Absent, verdicts.FailingOutside, verdicts.RunsRecorded, verdicts.NewDependencies
    });

    /// <summary>What every run of a ledger read when it was the newest, named and spelled out as `query history --run` reads it.</summary>
    private static List<string> Readings(string path)
    {
        var ledger = HistoryLedgerReader.Read(path, 0).Ledger!;
        return ledger.Runs("Suite").Select(run => $"{run.Id} " + Reading(HistoryAnalyzer.Analyse(ledger, ledger.Roster(run.RosterHash)!, run,
            new HistoryAnalysisOptions { MinRuns = 2 }, shapes: run.ShapesHash is { } hash ? ledger.Shapes(hash) : null))).ToList();
    }

    [Theory]
    [InlineData("smaller")]
    [InlineData("larger then smaller")]
    [InlineData("in turn")]
    public void Both_forms_give_the_same_readings(string how)
    {
        var whole = Path.Combine(_dir, "whole.jsonl");
        var n = 0;
        foreach (var scenarios in Story())
        {
            n++;
            Append(Run(n, Before, scenarios), whole);
            Append(Run(n, how == "smaller" || (how == "in turn" ? n % 2 == 0 : n > 5) ? Now : Before, scenarios));
        }

        var expected = Readings(whole);
        // The story tells what it was written to: names of what is gone, and calls that changed.
        Assert.Contains(expected, r => r.Contains("\"NewCalls\":[\"Caller", StringComparison.Ordinal) && r.Contains("\"GoneCalls\":[\"Caller", StringComparison.Ordinal));
        Assert.Contains(expected, r => r.Contains("Print an order", StringComparison.Ordinal) && r.Contains("\"Absent\":[{", StringComparison.Ordinal));
        Assert.Equal(expected, Readings(Ledger));
        Assert.Empty(HistoryLedgerReader.Verify(Ledger));
        if (how == "smaller")
            Assert.True(new FileInfo(Ledger).Length * 3 < new FileInfo(whole).Length * 2, $"{new FileInfo(Ledger).Length} of {new FileInfo(whole).Length}");
    }

    [Fact]
    public void A_title_changed_on_a_ledger_of_whole_lines_reads_as_today_s()
    {
        string NameOfA() => Read().Roster(Read().LatestRun("Suite")!.RosterHash)!.Names[0];

        Append(Run(1, Before, A, B));
        Append(Run(2, Before, A with { Name = "Take any order" }, B));
        Assert.Equal("Take any order", NameOfA());

        // The first run in the smaller form has them from that line.
        Append(Run(3, Now, A with { Name = "Take any order" }, B));
        Assert.Equal("Take any order", NameOfA());

        // A branch still on the older Kronikol calls it as it did, and is the last to; then main says its own again, described
        // this time, and from then on only ever names the list it means.
        Append(Run(4, Before, A, B));
        Assert.Equal("Take an order", NameOfA());
        Assert.Equal("scenarios roster run", Kinds(Append(Run(5, Now, A with { Name = "Take any order" }, B))));
        Assert.Equal("Take any order", NameOfA());
        Append(Run(6, Before, A, B));
        Assert.Equal("roster run", Kinds(Append(Run(7, Now, A with { Name = "Take any order" }, B))));
        Assert.Equal("Take any order", NameOfA());
        Assert.Empty(HistoryLedgerReader.Verify(Ledger));
    }

    [Fact]
    public void What_an_older_reader_requires_is_on_every_line()
    {
        foreach (var (scenarios, i) in Story().Select((s, i) => (s, i)))
            Append(Run(i + 1, Now, scenarios));

        var rosters = new Dictionary<string, int>();
        foreach (var line in File.ReadLines(Ledger).Select(l => JsonDocument.Parse(l).RootElement))
        {
            // As 5.35.2 reads them (HistoryJson at 16559d9f): what it throws without, and arrays it takes by position.
            switch (line.GetProperty("t").GetString())
            {
                case "header":
                    Assert.Equal(1, line.GetProperty("historyFormatVersion").GetInt32());
                    break;
                case "roster":
                    rosters[line.GetProperty("hash").GetString()!] = line.GetProperty("ids").GetArrayLength();
                    Assert.DoesNotContain(line.EnumerateObject().Select(p => p.Name), n => n is "names" or "features" or "sources");
                    break;
                case "run":
                    var count = rosters[line.GetProperty("roster").GetString()!];
                    Assert.NotEmpty(line.GetProperty("id").GetString()!);
                    Assert.True(DateTimeOffset.TryParse(line.GetProperty("at").GetString(), out _));
                    Assert.Equal(count, line.GetProperty("results").GetString()!.Length);
                    foreach (var member in line.EnumerateObject().Where(p => p.Name is "durations" or "calls" or "shapeSet" or "errors"))
                        Assert.Equal(count, member.Value.GetArrayLength());
                    if (line.TryGetProperty("attempts", out var attempts))
                        Assert.Equal(count, attempts.GetString()!.Length);
                    // Nothing that points at a line that is not there, which its `verify` would report.
                    Assert.DoesNotContain(line.EnumerateObject().Select(p => p.Name), n => n is "shapes" or "callSets");
                    break;
                case var other:
                    Assert.True(other is "scenarios" or "sets", other);
                    break;
            }
        }
    }

    // ─── What the smaller form cannot say ───────────────────────

    [Fact]
    public void One_id_with_two_names_is_a_roster_that_names_them_itself()
    {
        // Two legs that call one scenario differently. The next run agrees on a name, and its roster has the same hash.
        var linux = A with { Name = "Take an order on Linux" };
        var windows = A with { Name = "Take an order on Windows" };
        var two = Append(Run(1, Now, linux, windows, B));
        Assert.Equal("header roster sets run", Kinds(two));
        Assert.Equal([linux.Name, windows.Name, B.Name], Read().Rosters.Single().Names);

        // Another of the same: nothing to say again. And a roster of B alone describes B, which the first said for its own run only.
        Assert.Equal("run", Kinds(Append(Run(2, Now, linux, windows, B))));
        Assert.Equal("scenarios roster run", Kinds(Append(Run(3, Now, B))));

        Assert.Equal("scenarios roster run", Kinds(Append(Run(4, Now, A, A, B))));
        Assert.Equal([A.Name, A.Name, B.Name], Read().Roster(Read().LatestRun("Suite")!.RosterHash)!.Names);
        Assert.Equal([0, 1, 0], Read().Roster(Read().LatestRun("Suite")!.RosterHash)!.Slots);
        Assert.Empty(HistoryLedgerReader.Verify(Ledger));

        // Two names again, with the one name described: the run that has two keeps its own.
        Append(Run(5, Now, linux, windows, B));
        Assert.Equal([linux.Name, windows.Name, B.Name], Read().Roster(Read().LatestRun("Suite")!.RosterHash)!.Names);
    }

    /// <summary>Two paths of which <paramref name="text"/> makes one hash: eight digits are 32 bits, so some hundred thousand tries find a pair.</summary>
    private static (string, string) Collision(Func<string, string> text)
    {
        var seen = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var i = 0; ; i++)
        {
            var path = "p" + i.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var hash = InteractionShape.Hash8(text(path));
            if (seen.TryGetValue(hash, out var other))
                return (other, path);
            seen[hash] = path;
        }
    }

    [Fact]
    public void One_hash_for_two_calls_is_a_run_that_names_its_calls_itself()
    {
        var (one, other) = Collision(Call);
        Append(Run(1, Now, A with { Calls = one + " x" }));

        var added = Append(Run(2, Now, A with { Calls = other + " y" }));

        // Written as an older Kronikol writes it, so the ledger never says the first call where the second was made.
        Assert.Equal("shapes run", Kinds(added));
        var ledger = Read();
        var run = ledger.LatestRun("Suite")!;
        var read = HistoryAnalyzer.Analyse(ledger, ledger.Roster(run.RosterHash)!, run, new HistoryAnalysisOptions { MinRuns = 1 }, shapes: ledger.Shapes(run.ShapesHash!)).Scenarios.Single();
        Assert.Equal(new[] { Call(other), Call("y") }.Order(StringComparer.Ordinal), read.NewCalls);
        Assert.Equal(new[] { Call(one), Call("x") }.Order(StringComparer.Ordinal), read.GoneCalls);
        Assert.Empty(HistoryLedgerReader.Verify(Ledger));

        // Copied to a ledger that has no other call under that hash it is said smaller, and without the order of its calls: a line of the
        // larger form has that whoever asked.
        var copied = Path.Combine(_dir, "copied.jsonl");
        Assert.Equal(HistoryAppendOutcome.Appended, HistoryLedgerWriter.Append(copied, ledger.Roster(run.RosterHash)!, run, Now, shapes: ledger.Shapes(run.ShapesHash!)).Outcome);
        Assert.Contains("\"t\":\"sets\"", File.ReadAllText(copied), StringComparison.Ordinal);
        Assert.DoesNotContain("shapeOrdered", File.ReadAllText(copied), StringComparison.Ordinal);

        // Within one run too.
        var alone = Path.Combine(_dir, "alone.jsonl");
        Assert.Equal("header scenarios roster shapes run", Kinds(Append(Run(1, Now, A with { Calls = one + " x" }, B with { Calls = other + " y" }), alone)));
    }

    [Fact]
    public void One_fingerprint_for_two_sets_is_a_run_that_names_its_calls_itself()
    {
        // Two sets of two calls, whose calls have hashes of their own.
        var (one, other) = Collision(path => string.Join("\n", new[] { Call(path), Call("zz") }.Order(StringComparer.Ordinal)));
        Append(Run(1, Now, A with { Calls = one + " zz" }));

        var added = Append(Run(2, Now, A with { Calls = other + " zz" }));

        Assert.Equal("shapes run", Kinds(added));
        Assert.Equal(new[] { Call(one), Call("zz") }.Order(StringComparer.Ordinal), Read().CallsOf(Read().LatestRun("Suite")!.ShapeSetAt(0)!));
        Assert.Empty(HistoryLedgerReader.Verify(Ledger));

        // Its line's own list speaks for it, and not what the ledger says of the fingerprint: what goes next is the call it made.
        Append(Run(3, Now, A with { Calls = "zz" }));
        var ledger = Read();
        var run = ledger.LatestRun("Suite")!;
        Assert.Equal([Call(other)], HistoryAnalyzer.Analyse(ledger, ledger.Roster(run.RosterHash)!, run, new HistoryAnalysisOptions { MinRuns = 1 }).Scenarios.Single().GoneCalls);

        var alone = Path.Combine(_dir, "alone.jsonl");
        Assert.Equal("header scenarios roster shapes run", Kinds(Append(Run(1, Now, A with { Calls = one + " zz" }, B with { Calls = other + " zz" }), alone)));
    }

    [Fact]
    public void A_set_that_is_not_what_its_fingerprint_hashes_is_left_to_the_line_that_says_it()
    {
        // No writer of ours makes one. Written under the fingerprint, it would name these calls for every run that has it.
        var run = Run(1, Now, A);
        run = run with { Run = run.Run with { ShapeSet = ["0badf00d"] } };

        Assert.Equal("header scenarios roster shapes run", Kinds(Append(run)));
    }

    [Fact]
    public void Calls_with_no_fingerprint_are_left_to_the_line_that_says_them()
    {
        // Nor does one of ours write calls beside a blank fingerprint: the ledger has no key to name them by.
        var run = Run(1, Now, A, B);
        Assert.Equal("header scenarios roster shapes run", Kinds(Append(run with { Run = run.Run with { ShapeSet = ["", run.Run.ShapeSet![1]] } })));
        Assert.Equal([Call("one"), Call("two")], Read().LatestRun("Suite")!.CallSetAt(0)!.Select(call => Read().Shapes(run.Run.ShapesHash!)!.At(call)));

        // A blank fingerprint with no calls named beside it leaves nothing out.
        Assert.Equal("sets run", Kinds(Append(run with { Run = run.Run with { Id = "gh:2:1", ShapeSet = ["", run.Run.ShapeSet![1]], CallSets = [null, run.Run.CallSets![1]] } })));
    }

    // ─── Reorders ───────────────────────────────────────────────

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_reordered_reading_keeps_what_it_needs(bool asked)
    {
        // The ordered fingerprints have one reader, a run with HistoryReordered on. Through a fragment too, which says it was asked.
        var first = Run(1, Now, A with { Calls = "one two" });
        var second = Run(2, Now, A with { Calls = "two one" });
        foreach (var run in new[] { first, second })
        {
            var written = HistoryFragment.Parse(HistoryFragment.Write(run.Roster, run.Run with { KeepsOrder = asked }, Now, run.Shapes));
            Assert.Equal(asked, written.Run.KeepsOrder);
            Append(Assert.Single(HistoryFold.Fold([written])) is var folded ? new HistoryFragment(1, folded.Roster, folded.Run, folded.Shapes) : written);
        }

        var ledger = Read();
        Assert.All(ledger.Runs("Suite"), r => Assert.Equal(asked, r.ShapeOrdered is not null));
        var current = ledger.LatestRun("Suite")!;
        var read = HistoryAnalyzer.Analyse(ledger, ledger.Roster(current.RosterHash)!, current, new HistoryAnalysisOptions { ReportReordered = true }).Scenarios.Single();
        Assert.Equal(asked, read.Has(HistoryVerdictKind.Reordered));
        Assert.False(read.Has(HistoryVerdictKind.BehaviourChanged));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_order_is_kept_when_one_shard_or_attempt_asked_for_it(bool attempts)
    {
        var first = Run(1, Now, A with { Calls = "two one" });
        var second = Run(1, Now, B) with { Run = Run(1, Now, B).Run with { KeepsOrder = true, At = At.AddHours(2) } };

        var line = attempts ? HistoryFold.Attempts([first, second]) : HistoryFold.Fold([first, second]).Single() is var folded ? new HistoryFragment(1, folded.Roster, folded.Run, folded.Shapes) : first;

        Assert.True(Append(line)[^1].TryGetProperty("shapeOrdered", out var ordered));
        Assert.Equal(2, ordered.GetArrayLength());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void HistoryReordered_is_what_asks_for_the_order(bool asked)
    {
        var pair = Guid.NewGuid();
        RequestResponseLog Log(RequestResponseType type) => new("t", "t1", HttpMethod.Get, null, new Uri("http://api/orders"), [], "Api", "Caller", type, Guid.NewGuid(), pair, TrackingIgnore: false,
            StatusCode: type == RequestResponseType.Response ? System.Net.HttpStatusCode.OK : null);
        var context = HistoryRunContext.Create([new Feature { DisplayName = "Orders", Scenarios = [new Scenario { Id = "t1", DisplayName = "Read them", Result = ExecutionResult.Passed }] }],
            [Log(RequestResponseType.Request), Log(RequestResponseType.Response)], "Suite", new CiMetadata(CiEnvironment.GitHubActions, "1", "main", "abc1234", null, "o/r", "1", "1"), At,
            new ReportConfigurationOptions { HistoryFilePath = Ledger, HistoryReordered = asked }, _dir, Now, _ => null, _dir)!;

        // The run's own line, and its fragment for whoever records it.
        Assert.Equal(HistoryAppendOutcome.Appended, context.Append()!.Outcome);
        Assert.Equal(asked, Read().LatestRun("Suite")!.ShapeOrdered is not null);
        Assert.Equal(asked, HistoryFragment.Parse(context.Fragment()).Run.KeepsOrder);
        Assert.NotNull(HistoryFragment.Parse(context.Fragment()).Run.ShapeOrdered);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Compact_keeps_the_order_for_a_suite_that_reads_it(bool asked)
    {
        for (var n = 1; n <= 3; n++)
            Append(Run(n, Before, A with { Calls = "one two" }));
        var newest = Run(4, Now, A with { Calls = "two one" });
        Append(newest with { Run = newest.Run with { KeepsOrder = asked } });

        Assert.Equal(3, HistoryLedgerWriter.Compact(Ledger, 50, Now).RunsWrittenSmaller);

        // Until the suite's own newest run says otherwise nobody knows whether it reads reorders, and dropping the fingerprints
        // would cost it a verdict.
        var ledger = Read();
        Assert.All(ledger.Runs("Suite"), r => Assert.Equal(asked, r.ShapeOrdered is not null));
        Assert.All(ledger.Runs("Suite"), r => Assert.Null(r.CallSets));
        var current = ledger.LatestRun("Suite")!;
        Assert.Equal(asked, HistoryAnalyzer.Analyse(ledger, ledger.Roster(current.RosterHash)!, current, new HistoryAnalysisOptions { ReportReordered = true }).Scenarios.Single().Has(HistoryVerdictKind.Reordered));
    }

    // ─── Under an older rule ────────────────────────────────────

    /// <summary><paramref name="run"/> with a bridge to rule 11, under which its scenarios made the calls of <paramref name="under"/>.</summary>
    private static HistoryFragment Bridged(HistoryFragment run, HistoryFragment under) => run with
    {
        Run = run.Run with
        {
            Bridge = new Dictionary<string, HistoryBridge>
            {
                ["11"] = new() { ShapeSet = under.Run.ShapeSet, ShapeOrdered = under.Run.ShapeOrdered, ShapesHash = under.Shapes!.Hash, CallSets = under.Run.CallSets, Shapes = under.Shapes }
            }
        }
    };

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_bridge_says_its_calls_once_too(bool reorders)
    {
        // Run 1 was made under rule 11. Run 2 calls its calls otherwise, and is read against it through its bridge.
        var first = Run(1, Now, A with { Calls = "one two" });
        Append(first with { Run = first.Run with { ShapeVersion = 11 } });
        var second = Bridged(Run(2, Now, A with { Calls = "uno dos" }), Run(2, Now, A with { Calls = "one three" }));

        var added = Append(second with { Run = second.Run with { KeepsOrder = reorders } });

        Assert.Equal("sets run", Kinds(added));
        var bridge = added[1].GetProperty("bridge").GetProperty("11");
        Assert.Equal(reorders ? ["set", "ordered"] : ["set"], bridge.EnumerateObject().Select(p => p.Name));
        void Reads(HistoryLedger ledger)
        {
            var run = ledger.LatestRun("Suite")!;
            Assert.Equal([Call("one"), Call("three")], ledger.CallsOf(run.Bridge!["11"].ShapeSet![0]));
            Assert.Empty(HistoryLedgerReader.Verify(Ledger));
        }
        Reads(Read());
        var read = HistoryAnalyzer.Analyse(Read(), Read().Roster(second.Roster.Hash)!, Read().LatestRun("Suite")!, new HistoryAnalysisOptions { MinRuns = 1 }).Scenarios.Single();
        Assert.True(read.Has(HistoryVerdictKind.BehaviourChanged));
        Assert.Equal([Call("three")], read.NewCalls);
        Assert.Equal([Call("two")], read.GoneCalls);

        // What only a bridge names stays while a run it is read against is there, and leaves with the last (SentTextTests).
        HistoryLedgerWriter.Prune(Ledger, 2, Now);
        Reads(Read());
        HistoryLedgerWriter.Prune(Ledger, 1, Now);
        Assert.Null(Read().CallsOf(Read().LatestRun("Suite")!.Bridge!["11"].ShapeSet![0]));
        Assert.Equal([Call("dos"), Call("uno")], Read().CallsOf(Read().LatestRun("Suite")!.ShapeSet![0]));
        Assert.Empty(HistoryLedgerReader.Verify(Ledger));
    }

    [Fact]
    public void A_bridge_whose_calls_nobody_names_does_not_take_the_runs()
    {
        var run = Run(1, Now, A).Run;
        IReadOnlyList<string> own = [Call("one"), Call("two")];

        Assert.Null(HistoryBridges.CellAt(run, new HistoryBridge { ShapeSet = ["0badf00d"] }, 0, own).Lines);
        // With no fingerprints of its own it holds the run's, and so do its calls.
        Assert.Equal(own, HistoryBridges.CellAt(run, new HistoryBridge(), 0, own).Lines);
    }

    // ─── An older tool's rewrite, and verify ────────────────────

    [Fact]
    public void A_ledger_an_older_tool_pruned_still_names_its_scenarios()
    {
        foreach (var (scenarios, i) in Story().Select((s, i) => (s, i)))
            Append(Run(i + 1, Now, scenarios));
        var before = Readings(Ledger);

        File.WriteAllText(Ledger, string.Join("\n", RewrittenBy5352(File.ReadAllLines(Ledger))) + "\n");

        Assert.Contains("\"names\":[\"\",", File.ReadAllText(Ledger), StringComparison.Ordinal);
        Assert.Equal(before, Readings(Ledger));
        Assert.Empty(HistoryLedgerReader.Verify(Ledger));
        // And the next run is written against them as they are: nothing is new to say.
        Assert.Equal("run", Kinds(Append(Run(11, Now, Story().Last()))));
    }

    [Fact]
    public void A_blank_name_gives_none_wherever_its_line_stands()
    {
        // An older tool's rewrite on one branch, merged: its roster with the names it read, blank, comes after the names.
        Append(Run(1, Now, A, B));
        File.WriteAllLines(Ledger, File.ReadAllLines(Ledger).Select(l => l.StartsWith("{\"t\":\"roster\"", StringComparison.Ordinal) ? HistoryJson.RosterLine(HistoryJson.Parse(l).Roster!) : l));
        Assert.Contains("\"names\":[\"\",\"\"]", File.ReadAllText(Ledger), StringComparison.Ordinal);

        Assert.Equal([A.Name, B.Name], Read().Rosters.Single().Names);
        Assert.Equal("run", Kinds(Append(Run(2, Now, A, B))));
    }

    [Fact]
    public void Verify_names_what_took_the_names_out_and_the_next_run_writes_them_back()
    {
        Append(Run(1, Now, A, B, C));
        Append(Run(2, Now, A, B, C));
        // `prune` and `compact` before 5.17.0 do not know these kinds, and leave them out.
        File.WriteAllLines(Ledger, File.ReadAllLines(Ledger).Where(l => !l.Contains("\"t\":\"scenarios\"", StringComparison.Ordinal) && !l.Contains("\"t\":\"sets\"", StringComparison.Ordinal)));

        var (output, error) = (new StringWriter(), new StringWriter());
        Assert.Equal(1, HistoryCommand.Run(["verify", "--history", Ledger], output, error, _ => null));
        Assert.Contains("holds 3 scenario(s) no line describes", output.ToString(), StringComparison.Ordinal);
        Assert.Contains("older than 5.17.0", output.ToString(), StringComparison.Ordinal);
        // One finding for the roster and one for each run, however many scenarios they have.
        Assert.StartsWith("3 finding(s)", output.ToString(), StringComparison.Ordinal);

        Assert.Equal("scenarios roster sets run", Kinds(Append(Run(3, Now, A, B, C))));
        Assert.Empty(HistoryLedgerReader.Verify(Ledger));
    }

    [Fact]
    public void Verify_finds_a_missing_scenario_a_missing_set_and_an_entry_that_is_not_its_hash()
    {
        Append(Run(1, Now, A, B));
        var lines = File.ReadAllLines(Ledger);
        var scenarios = Array.FindIndex(lines, l => l.Contains("\"t\":\"scenarios\"", StringComparison.Ordinal));
        var sets = Array.FindIndex(lines, l => l.Contains("\"t\":\"sets\"", StringComparison.Ordinal));
        var line = HistoryJson.Parse(lines[sets]).Sets!;

        string Only(int at, string with)
        {
            File.WriteAllLines(Ledger, lines.Select((l, i) => i == at ? with : l));
            return Assert.Single(HistoryLedgerReader.Verify(Ledger));
        }

        var described = HistoryJson.Parse(lines[scenarios]).Scenarios!;
        Assert.Contains("holds 1 scenario(s) no line describes, b the first", Only(scenarios, HistoryJson.ScenariosLine(new HistoryScenarios(described.Entries.Take(1).ToArray()))), StringComparison.Ordinal);
        Assert.Contains($"1 fingerprint(s) whose calls no line names, {line.Sets[0].Key} the first", Only(sets, HistoryJson.SetsLine(line with { Sets = line.Sets.Skip(1).ToArray() })), StringComparison.Ordinal);
        Assert.Contains($"names call {line.Calls[0].Key}, which no line holds", Only(sets, HistoryJson.SetsLine(line with { Calls = line.Calls.Skip(1).ToArray() })), StringComparison.Ordinal);
        // Read with a call missing it would say that call went.
        Assert.Null(Read().CallsOf(line.Sets.First(s => s.Value.Contains(line.Calls[0].Key)).Key));
        Assert.Contains("is not the hash of its calls", Only(sets, HistoryJson.SetsLine(line with { Sets = [new(line.Sets[0].Key, line.Sets[1].Value), line.Sets[1]] })), StringComparison.Ordinal);
        // A call under a key that is not its hash is named once, for itself; the set that holds it hashes to something else for it.
        File.WriteAllLines(Ledger, lines.Select((l, i) => i == sets ? HistoryJson.SetsLine(line with { Calls = [new(line.Calls[0].Key, "Caller>Api GET /tampered 200"), .. line.Calls.Skip(1)] }) : l));
        Assert.Contains(HistoryLedgerReader.Verify(Ledger), f => f.Contains($"call {line.Calls[0].Key} is not the hash of what it says", StringComparison.Ordinal));
    }

    [Fact]
    public void Verify_asks_no_calls_of_a_line_from_before_they_were_recorded()
    {
        // 3.9.0 to 3.16.0 recorded fingerprints alone. Written smaller by a compact, such a line still cannot name them.
        var old = Run(1, "3.16.0", A, B);
        Assert.Equal(HistoryAppendOutcome.Appended, HistoryLedgerWriter.Append(Ledger, old.Roster, old.Run with { ShapesHash = null, CallSets = null }, "3.16.0").Outcome);
        Append(Run(2, Now, A, B with { Calls = "other" }));

        HistoryLedgerWriter.Compact(Ledger, 50, Now);

        Assert.Empty(HistoryLedgerReader.Verify(Ledger));
        // One of its two fingerprints a later run shares, so its calls have a name after all.
        var ledger = Read();
        Assert.Equal([Call("one"), Call("two")], ledger.CallsOf(ledger.Runs("Suite")[0].ShapeSetAt(0)!));
        Assert.Null(ledger.CallsOf(ledger.Runs("Suite")[0].ShapeSetAt(1)!));
    }

    // ─── Prune and compact ──────────────────────────────────────

    [Fact]
    public void Prune_drops_what_only_dropped_runs_used()
    {
        Append(Run(1, Now, A, B, new S("gone", "An old scenario", "one old")));
        Append(Run(2, Now, A, B));
        Append(Run(3, Now, A, B with { Calls = "three four" }));
        var kept = File.ReadAllLines(Ledger);

        var result = HistoryLedgerWriter.Prune(Ledger, 2, Now);

        Assert.Equal((2, 1, 1), (result.RunsKept, result.RunsDropped, result.RostersDropped));
        var text = File.ReadAllText(Ledger);
        foreach (var gone in new[] { "\"gone\"", "An old scenario", "/old " })
            Assert.DoesNotContain(gone, text, StringComparison.Ordinal);
        // Of the run itself its id stays, so it is not recorded again as the newest.
        Assert.EndsWith("{\"t\":\"dropped\",\"ids\":[\"gh:1:1\"]}\n", text, StringComparison.Ordinal);
        // What another run uses stays, "one" of the set that went among it, and every line that stays keeps its bytes and place.
        Assert.Empty(HistoryLedgerReader.Verify(Ledger));
        var left = File.ReadAllLines(Ledger);
        Assert.Equal(kept.Where(l => l.Contains("gh:2:1", StringComparison.Ordinal) || l.Contains("gh:3:1", StringComparison.Ordinal)), left.Where(l => l.Contains("\"t\":\"run\"", StringComparison.Ordinal)));
        Assert.Equal("header scenarios sets roster run sets run dropped", Kinds(left.Select(l => JsonDocument.Parse(l).RootElement)));
        Assert.Equal([Call("three"), Call("four")], Read().CallsOf(Read().LatestRun("Suite")!.ShapeSetAt(1)!)!.OrderDescending());
    }

    [Fact]
    public void A_line_none_of_whose_entries_is_used_goes_whole()
    {
        Append(Run(1, Now, new S("gone", "An old scenario", "old")));
        Append(Run(2, Now, A));

        HistoryLedgerWriter.Prune(Ledger, 1, Now);

        Assert.Equal("header scenarios roster sets run dropped", Kinds(File.ReadLines(Ledger).Select(l => JsonDocument.Parse(l).RootElement)));
        Assert.Empty(HistoryLedgerReader.Verify(Ledger));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_rewrite_writes_a_line_that_stands_twice_once(bool compact)
    {
        // A union merge of two branches that recorded one run leaves its line twice, and a reader counts it twice.
        Append(Run(1, Now, A));
        Append(Run(2, Now, A));
        var lines = File.ReadAllLines(Ledger);
        File.WriteAllLines(Ledger, [.. lines, lines[^2], lines[^1]]);

        var result = compact ? HistoryLedgerWriter.Compact(Ledger, 50, Now) : HistoryLedgerWriter.Prune(Ledger, 50, Now);

        Assert.Equal(2, result.RunsKept);
        Assert.Equal(lines, File.ReadAllLines(Ledger));
    }

    [Fact]
    public void Prune_keeps_the_bytes_of_an_entry_it_keeps()
    {
        // Entries go from the front, the middle and the end of a line, and the rest of it is not written again.
        Append(Run(1, Now, new S("a", "é \"quoted\" <b>", "one"), new S("b", "second", "two"), new S("c", "third", "three"), new S("d", "fourth", "four")));
        Append(Run(2, Now, new S("b", "second", "two"), new S("d", "fourth", "four")));
        var before = File.ReadAllLines(Ledger);

        HistoryLedgerWriter.Prune(Ledger, 1, Now);

        var after = File.ReadAllLines(Ledger);
        Assert.Equal("{\"t\":\"scenarios\",\"ids\":[\"b\",\"d\"],\"names\":[\"second\",\"fourth\"],\"features\":[\"Orders\",\"Orders\"]}", after[1]);
        Assert.Empty(HistoryLedgerReader.Verify(Ledger));
        Assert.Contains(before[^1], after);

        // Nothing to take out of the last run's file: not a byte moves.
        var bytes = File.ReadAllBytes(Ledger);
        HistoryLedgerWriter.Prune(Ledger, 1, Now);
        Assert.Equal(bytes, File.ReadAllBytes(Ledger));
    }

    [Fact]
    public void Compact_writes_the_smaller_form_and_loses_no_reading()
    {
        var n = 0;
        foreach (var scenarios in Story())
            Append(Run(++n, n < 10 ? Before : Now, scenarios));
        var (before, size) = (Readings(Ledger), new FileInfo(Ledger).Length);

        var result = HistoryLedgerWriter.Compact(Ledger, 50, Now);

        Assert.Equal((10, 0, 9), (result.RunsKept, result.RunsDropped, result.RunsWrittenSmaller));
        Assert.Equal(before, Readings(Ledger));
        Assert.Empty(HistoryLedgerReader.Verify(Ledger));
        // A suite of five and ten runs has little to say twice; what a real ledger saves is the plan's acceptance, not this.
        Assert.InRange(new FileInfo(Ledger).Length, 1, size * 2 / 3);
        var kinds = File.ReadLines(Ledger).Select(l => JsonDocument.Parse(l).RootElement).ToList();
        Assert.DoesNotContain("shapes", Kinds(kinds).Split(' '));
        Assert.All(kinds.Where(l => l.GetProperty("t").GetString() is "roster" or "run"), l => Assert.DoesNotContain(l.EnumerateObject().Select(p => p.Name), p => p is "names" or "callSets" or "shapeOrdered"));

        // Done once, there is nothing left to do, and the next run says only what it adds.
        var bytes = File.ReadAllBytes(Ledger);
        Assert.Equal(0, HistoryLedgerWriter.Compact(Ledger, 50, Now).RunsWrittenSmaller);
        Assert.Equal(bytes, File.ReadAllBytes(Ledger));
        Assert.Equal("run", Kinds(Append(Run(11, Now, Story().Last()))));
    }

    [Fact]
    public void Compact_leaves_a_suite_whose_newest_run_is_not_in_the_smaller_form()
    {
        // Older, and folded from a shard that is: the line names the newest shard's Kronikol, and its form says the rest.
        Append(Run(1, Before, "Older", "main", A));
        var mixed = Assert.Single(HistoryFold.Fold([Run(1, Now, "Mixed", "main", A) is var a ? a with { Run = a.Run with { At = At.AddHours(9) } } : a, Run(1, Before, "Mixed", "main", B)]));
        Append(new HistoryFragment(1, mixed.Roster, mixed.Run, mixed.Shapes));
        Append(Run(1, Before, "Moved", "main", C));
        Append(Run(2, Now, "Moved", "main", C));

        Assert.Equal(1, HistoryLedgerWriter.Compact(Ledger, 50, Now).RunsWrittenSmaller);

        var ledger = Read();
        Assert.NotNull(ledger.LatestRun("Older")!.CallSets);
        Assert.Equal(Now, ledger.LatestRun("Mixed")!.Generator);
        Assert.NotNull(ledger.LatestRun("Mixed")!.CallSets);
        Assert.All(ledger.Runs("Moved"), r => Assert.Null(r.CallSets));
        Assert.Contains("\"names\":[\"Take an order\"]", File.ReadAllText(Ledger), StringComparison.Ordinal);
        Assert.Empty(HistoryLedgerReader.Verify(Ledger));
    }

    [Theory]
    [InlineData("in the smaller form", 2)]
    [InlineData("an older Kronikol's", 0)]
    [InlineData("naming its calls", 0)]
    [InlineData("writing attempts nobody counted", 0)]
    [InlineData("writing errors there were none of", 0)]
    public void Each_sign_of_the_larger_form_on_the_newest_line_keeps_a_suite_in_it(string newest, int smaller)
    {
        // A suite with no fingerprints has no calls to tell the forms apart by, and a run folded from two versions names the
        // newer. So the newest line is asked everything the smaller form would have left out.
        Append(Run(1, Before, A, B));
        Append(Run(2, Before, A, B));
        var run = Run(3, Now, A with { Attempt = '2', Error = "slow" }, B);
        var line = run.Run with { ShapesHash = null, CallSets = null };
        line = newest switch
        {
            "an older Kronikol's" => line with { Generator = Before },
            "naming its calls" => run.Run,
            "writing attempts nobody counted" => line with { Attempts = "--" },
            "writing errors there were none of" => line with { Errors = [null, null] },
            _ => line
        };
        File.AppendAllLines(Ledger, [HistoryJson.ShapesLine(run.Shapes!), HistoryJson.RunLine(line)]);

        Assert.Equal(smaller, HistoryLedgerWriter.Compact(Ledger, 50, Now).RunsWrittenSmaller);
        Assert.Empty(HistoryLedgerReader.Verify(Ledger).Where(f => !f.Contains("whose calls no line names", StringComparison.Ordinal)));
    }

    [Fact]
    public void Compact_keeps_the_last_name_a_scenario_was_given()
    {
        // The last to name A is an older Kronikol's roster, which names it itself. Written as ids alone it leaves the name to
        // the line that described A first, so that one is written with the last name.
        Append(Run(1, Now, A, B));
        Append(Run(2, Before, A with { Name = "Take any order" }, B));
        Append(Run(3, Now, B));
        var before = Readings(Ledger);

        HistoryLedgerWriter.Compact(Ledger, 50, Now);

        Assert.All(Read().Rosters.Where(r => r.Ids.Contains("a")), r => Assert.Equal("Take any order", r.Names[0]));
        Assert.DoesNotContain("Take an order", File.ReadAllText(Ledger), StringComparison.Ordinal);
        Assert.Equal(before, Readings(Ledger));
        Assert.Empty(HistoryLedgerReader.Verify(Ledger));
    }

    [Fact]
    public void Compact_drops_old_error_text_from_either_form()
    {
        Append(Run(1, Now, A with { Result = 'F', Error = "first" }));
        Append(Run(2, Now, A with { Result = 'F', Error = "second" }));
        Append(Run(1, Before, "Older", "main", A with { Result = 'F', Error = "third" }));
        Append(Run(2, Before, "Older", "main", A with { Result = 'F', Error = "fourth" }));

        HistoryLedgerWriter.Compact(Ledger, 1, Now);

        var text = File.ReadAllText(Ledger);
        Assert.DoesNotContain("first", text, StringComparison.Ordinal);
        Assert.Contains("second", text, StringComparison.Ordinal);
        Assert.DoesNotContain("third", text, StringComparison.Ordinal);
        Assert.Contains("fourth", text, StringComparison.Ordinal);
        Assert.Equal(["F", "F"], Read().Runs("Suite").Select(r => r.Results));
    }

    [Fact]
    public void Doctor_says_when_a_compact_would_shrink_the_file()
    {
        for (var n = 1; n <= 3; n++)
            Append(Run(n, Before, A, B));
        string Doctor()
        {
            var output = new StringWriter();
            HistoryCommand.Run(["doctor", "--history", Ledger], output, new StringWriter(), _ => null);
            return output.ToString();
        }

        // Not while the suite's own Kronikol still needs the larger lines.
        Assert.DoesNotContain("larger form", Doctor(), StringComparison.Ordinal);
        Append(Run(4, Now, A, B));
        Assert.Contains("3 runs still in the larger form of an earlier Kronikol", Doctor(), StringComparison.Ordinal);

        var (output, error) = (new StringWriter(), new StringWriter());
        Assert.True(HistoryCommand.Run(["compact", "--history", Ledger], output, error, _ => null) == 0, error.ToString());
        Assert.Contains("3 run line(s) written smaller", output.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("larger form", Doctor(), StringComparison.Ordinal);
    }

    // ─── A retry, and two branches ──────────────────────────────

    [Theory]
    [InlineData(Now, Now, "sets run")]
    [InlineData(Now, Before, "roster shapes run")]
    [InlineData(Before, Now, "shapes run")]
    public void A_retry_amends_a_line_of_either_form(string firstOn, string retriedOn, string form)
    {
        Append(Run(1, Now, A, B));
        Append(Run(2, firstOn, A with { Result = 'F', Error = "boom" }, B, C with { Calls = "" }));
        Append(Run(3, Now, A, B));
        var before = File.ReadAllLines(Ledger);
        var retry = Run(2, retriedOn, A with { Calls = "one again" });

        var result = HistoryLedgerWriter.Amend(Ledger, retry.Roster, retry.Run with { At = At.AddHours(2).AddMinutes(1) }, retriedOn, shapes: retry.Shapes);

        Assert.Equal(HistoryAppendOutcome.Amended, result.Outcome);
        var after = File.ReadAllLines(Ledger);
        // Its line is replaced where it stood, what it needs goes in front of it, and every other line keeps its bytes.
        var at = Array.FindIndex(before, l => l.Contains("\"gh:2:1\"", StringComparison.Ordinal));
        Assert.Equal(before[..at], after[..at]);
        Assert.Equal(before[(at + 1)..], after[^(before.Length - at - 1)..]);
        Assert.Equal(form, Kinds(after[at..^(before.Length - at - 1)].Select(l => JsonDocument.Parse(l).RootElement)));

        var ledger = Read();
        var run = ledger.Runs("Suite")[1];
        Assert.Equal(("PPP", (int?)2, "boom"), (run.Results, run.AttemptAt(0), run.ErrorAt(0)));
        // An attempt on an older Kronikol reads the line again, so the line names every call itself, the first attempt's too.
        Assert.All(new[] { 0, 1, 2 }, i => Assert.Equal(form != "sets run", run.CallSetAt(i) is not null));
        IReadOnlyList<string>? CallsAt(int i) => run.CallSetAt(i) is { } set ? set.Select(n => ledger.Shapes(run.ShapesHash!)!.At(n)!).ToArray() : ledger.CallsOf(run.ShapeSetAt(i)!);
        Assert.Equal([Call("again"), Call("one")], CallsAt(0));
        // Not run again: the calls the first attempt made, the one that made none included.
        Assert.Equal([Call("three")], CallsAt(1));
        Assert.Empty(CallsAt(2)!);
        Assert.Equal(["Take an order", "Cancel an order", "List orders"], ledger.Roster(run.RosterHash)!.Names);
        Assert.Empty(HistoryLedgerReader.Verify(Ledger));
    }

    [Fact]
    public void A_retry_that_makes_its_line_shorter_leaves_nothing_behind_the_last()
    {
        S[] Suite(int ms) => Enumerable.Range(0, 20).Select(i => new S("s" + i, "Scenario " + i, "one", Ms: ms)).ToArray();
        Append(Run(1, Now, Suite(1234567)));
        Append(Run(2, Now, Suite(1)));
        var before = File.ReadAllLines(Ledger);
        var retry = Run(1, Now, Suite(1));

        Assert.Equal(HistoryAppendOutcome.Amended, HistoryLedgerWriter.Amend(Ledger, retry.Roster, retry.Run with { At = At.AddHours(1).AddMinutes(1) }, Now, shapes: retry.Shapes).Outcome);

        var after = File.ReadAllLines(Ledger);
        Assert.Equal(before.Length, after.Length);
        Assert.True(after[^2].Length < before[^2].Length);
        Assert.Equal(before[^1], after[^1]);
        Assert.Equal(0, Read().Stats.DamagedLines);
    }

    [Fact]
    public void Two_branches_that_both_added_a_set_merge()
    {
        Append(Run(1, Now, A));
        var common = File.ReadAllText(Ledger);
        Append(Run(2, Now, "Suite", "main", A, B));
        var ours = File.ReadAllText(Ledger)[common.Length..];
        File.WriteAllText(Ledger, common);
        Append(Run(3, Now, "Suite", "feature", A, B));
        var theirs = File.ReadAllText(Ledger)[common.Length..];

        // Git's union driver keeps both sides' lines, one after the other.
        File.WriteAllText(Ledger, common + ours + theirs);

        Assert.Empty(HistoryLedgerReader.Verify(Ledger));
        Assert.Equal(["gh:1:1", "gh:2:1", "gh:3:1"], Read().Runs("Suite").Select(r => r.Id));
        Assert.Equal([Call("three")], Read().CallsOf(Read().LatestRun("Suite")!.ShapeSetAt(1)!));
        // A rewrite writes what both said once.
        HistoryLedgerWriter.Prune(Ledger, 0, Now);
        Assert.Single(File.ReadLines(Ledger), l => l.Contains("Cancel an order", StringComparison.Ordinal));
        Assert.Empty(HistoryLedgerReader.Verify(Ledger));
        Assert.Equal(["Take an order", "Cancel an order"], Read().Roster(Read().LatestRun("Suite")!.RosterHash)!.Names);
    }

    // ─── The file as it may be found ────────────────────────────

    [Fact]
    public void A_ledger_with_a_mark_carriage_returns_and_a_torn_tail_is_added_to_and_rewritten()
    {
        Append(Run(1, Now, A, B));
        var text = File.ReadAllText(Ledger);
        File.WriteAllText(Ledger, "\uFEFF" + text.Replace("\n", "\r\n", StringComparison.Ordinal) + "{\"t\":\"run\",\"id\":\"gh:2:1\",\"sui", new UTF8Encoding(false));

        Assert.Equal("run", Kinds(File.ReadAllLines(Ledger).Length is var count && Again() ? File.ReadAllLines(Ledger)[count..].Select(l => JsonDocument.Parse(l).RootElement) : []));
        bool Again()
        {
            var run = Run(3, Now, A, B);
            Assert.Equal(HistoryAppendOutcome.Duplicate, HistoryLedgerWriter.Append(Ledger, run.Roster, run.Run with { Id = "gh:1:1" }, Now, shapes: run.Shapes).Outcome);
            return HistoryLedgerWriter.Append(Ledger, run.Roster, run.Run, Now, shapes: run.Shapes).Outcome == HistoryAppendOutcome.Appended;
        }

        Assert.Equal(["gh:1:1", "gh:3:1"], Read().Runs("Suite").Select(r => r.Id));
        Assert.Equal(1, Read().Stats.DamagedLines);
        var pruned = HistoryLedgerWriter.Prune(Ledger, 50, "9.9.9");
        Assert.Equal((2, 0), (pruned.RunsKept, pruned.RunsDropped));
        // The header behind the mark is read: it names the Kronikol that made the ledger, which a rewrite keeps.
        Assert.Equal(Now, Read().Generator);
        Assert.Equal(0, Read().Stats.DamagedLines);
        Assert.Equal(["Take an order", "Cancel an order"], Read().Rosters.Single().Names);
        Assert.Empty(HistoryLedgerReader.Verify(Ledger));
    }
}
