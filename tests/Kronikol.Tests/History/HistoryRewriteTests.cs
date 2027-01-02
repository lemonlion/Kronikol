using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Unicode;
using Kronikol.History;
using Kronikol.Tool;
using static Kronikol.Tests.History.LedgerRuns;

namespace Kronikol.Tests.History;

/// <summary>
/// A writer takes from a ledger what a reader reads from it, no less and nothing else (plans/HISTORY_SIZE_PLAN.md 5.2, #246).
/// A writer looks at the bytes of a line and a reader at its text, and wherever the two had rules of their own a rewrite lost
/// something: every run of a ledger a shell had saved as UTF-16, a name only an older tool's roster still needed, one of two
/// lines a run had, a newer Kronikol's line.
/// </summary>
public class HistoryRewriteTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("kronikol-rewrite").FullName;
    private string Ledger => Path.Combine(_dir, "history.jsonl");

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private JsonElement[] Append(HistoryFragment run) => AppendTo(Ledger, run);

    private HistoryLedger Read() => HistoryLedgerReader.Read(Ledger, 0).Ledger!;

    private string[] NamesOf(string? suite = "Suite") => Read().Runs(suite).Select(r => string.Join(", ", Read().Roster(r.RosterHash)?.Names ?? ["no roster"])).ToArray();

    private (int Exit, string Text) Tool(params string[] args)
    {
        var (output, error) = (new StringWriter(), new StringWriter());
        var exit = HistoryCommand.Run([.. args, "--history", Ledger], output, error, _ => null);
        return (exit, output.ToString() + error);
    }

    private void Rewrite(bool compact, int window = 50)
    {
        if (compact) HistoryLedgerWriter.Compact(Ledger, window, Now);
        else HistoryLedgerWriter.Prune(Ledger, window, Now);
    }

    /// <summary>One position of a run as a reader has it, whichever form its lines have; no calls where none are named.</summary>
    private sealed record Position(string? Id, string? Name, string? Feature, string Told, string? Set, string? Calls)
    {
        /// <summary>Whether this is what <paramref name="was"/> read, its calls named by now or not.</summary>
        public bool Tells(Position was) => (Id, Told, Set) == (was.Id, was.Told, was.Set)
            && (Calls == was.Calls || (was.Calls is null && HistorySets.Fingerprint(Calls!.Split(',', StringSplitOptions.RemoveEmptyEntries)) == Set));
    }

    /// <summary>Every run of a ledger as a reader has it, in the order of the file.</summary>
    private static List<(string Run, Position[] Positions)> Says(HistoryLedger ledger) => ledger.Suites.SelectMany(ledger.Runs).Select(run =>
    {
        var roster = ledger.Roster(run.RosterHash);
        var shapes = run.ShapesHash is { } hash ? ledger.Shapes(hash) : null;
        IEnumerable<string?>? Calls(int i) => run.CallSetAt(i) is { } set && shapes is not null ? set.Select(shapes.At) : ledger.CallsOf(run.ShapeSetAt(i) ?? "");
        return ($"{run.Suite ?? "no suite"} {run.Id} {run.Stream} {run.At:s} {run.Commit} {run.Results}", Enumerable.Range(0, run.Results.Length).Select(i => new Position(
            roster?.Ids.ElementAtOrDefault(i), roster?.Names.ElementAtOrDefault(i), roster?.Features.ElementAtOrDefault(i),
            $"{run.AttemptAt(i)} {run.DurationAt(i)} {run.ErrorAt(i)} {run.CallsAt(i)}", run.ShapeSetAt(i), Calls(i) is { } calls ? string.Join(",", calls) : null)).ToArray());
    }).ToList();

    private static string Text(List<(string Run, Position[] Positions)> said) => string.Join("\n", said.Select(r => r.Run + " " + string.Join(" | ", r.Positions.Select(p => p.ToString()))));

    private string Said => Text(Says(Read()));

    private static HistoryAppendResult Retry(string ledger, HistoryFragment run, int minutes) =>
        HistoryLedgerWriter.Amend(ledger, run.Roster, run.Run with { At = run.Run.At.AddMinutes(minutes) }, Now, shapes: run.Shapes);

    // ─── The file's bytes are its text ──────────────────────────

    [Theory]
    [InlineData("utf-16")]
    [InlineData("utf-16BE")]
    [InlineData("utf-32")]
    [InlineData("utf-32BE")]
    public void A_ledger_a_shell_saved_in_another_encoding_loses_nothing(string encoding)
    {
        foreach (var verb in new[] { "prune", "compact", "append", "amend" })
        {
            File.Delete(Ledger);
            var a = A with { Name = "Take an order for 5 \u20ac" };
            Append(Run(1, Before, a, B));
            Append(Run(2, Now, a, B));
            var (utf8, before) = (File.ReadAllText(Ledger), Said);
            // Windows PowerShell 5.1 does this for `git show FETCH_HEAD:history.jsonl > history.jsonl`, and every reader reads it.
            File.WriteAllText(Ledger, utf8.Replace("\n", "\r\n", StringComparison.Ordinal), Encoding.GetEncoding(encoding));
            Assert.Equal(before, Said);

            if (verb == "append") Append(Run(3, Now, a, B));
            else if (verb == "amend") Assert.Equal(HistoryAppendOutcome.Amended, Retry(Ledger, Run(2, Now, B with { Result = 'F', Error = "boom" }), 5).Outcome);
            else Assert.Contains(verb == "prune" ? "2 kept" : "2 run(s) kept", Tool(verb).Text, StringComparison.Ordinal);

            // Whoever wrote it left it as every other Kronikol, git's union merge and the action's scripts read it.
            Assert.True(File.ReadAllBytes(Ledger) is var bytes && Utf8.IsValid(bytes) && !bytes.Contains((byte)0) && bytes[0] == '{', verb);
            Assert.Equal(verb == "append" ? 3 : 2, Read().Runs("Suite").Count);
            Assert.Equal(verb == "amend" ? "PF" : "PP", Read().Runs("Suite")[1].Results);
            if (verb != "amend")
                Assert.StartsWith(before, Said, StringComparison.Ordinal);
            Assert.Empty(HistoryLedgerReader.Verify(Ledger));
        }
    }

    [Fact]
    public void A_ledger_in_another_encoding_that_nothing_is_written_to_is_left_as_it_is()
    {
        Append(Run(1, Now, A));
        var text = File.ReadAllText(Ledger);
        File.WriteAllText(Ledger, text, Encoding.Unicode);
        var bytes = File.ReadAllBytes(Ledger);
        var again = Run(1, Now, A);

        Assert.Equal(HistoryAppendOutcome.Duplicate, HistoryLedgerWriter.Append(Ledger, again.Roster, again.Run, Now, shapes: again.Shapes).Outcome);
        Assert.Equal(bytes, File.ReadAllBytes(Ledger));

        File.WriteAllText(Ledger, text.Replace("\"historyFormatVersion\":1", "\"historyFormatVersion\":2", StringComparison.Ordinal), Encoding.Unicode);
        bytes = File.ReadAllBytes(Ledger);
        var next = Run(2, Now, A);
        Assert.Equal(HistoryAppendOutcome.UnsupportedVersion, HistoryLedgerWriter.Append(Ledger, next.Roster, next.Run, Now, shapes: next.Shapes).Outcome);
        Assert.Throws<InvalidOperationException>(() => HistoryLedgerWriter.Prune(Ledger, 1, Now));
        Assert.Equal(bytes, File.ReadAllBytes(Ledger));
    }

    [Theory]
    [InlineData("a name", "Take an order", "Caf\u00e9 orders")]
    [InlineData("an error", "boom", "bo\u00e9m")]
    [InlineData("a call", "GET /three", "GET /thr\u00e9")]
    [InlineData("the suite", "\"suite\":\"Suite\"", "\"suite\":\"Su\u00eete\"")]
    [InlineData("a branch", "\"branch\":\"main\"", "\"branch\":\"ma\u00een\"")]
    [InlineData("a run's id", "gh:1:1", "gh:\u00e9:1")]
    [InlineData("a scenario's id", "\"a\"", "\"\u00e9\"")]
    public void A_byte_that_is_no_utf8_costs_a_character_and_nothing_else(string where, string what, string with)
    {
        foreach (var verb in new[] { "prune", "compact", "append", "amend" })
        {
            File.Delete(Ledger);
            Append(Run(1, Before, A with { Result = 'F', Error = "boom" }, B));
            Append(Run(2, Now, A, B, C));
            Append(Run(3, Now, A, B, C));
            var text = File.ReadAllText(Ledger);
            Assert.Contains(what, text, StringComparison.Ordinal);
            // As an editor of another age saves it: one byte for the character.
            File.WriteAllBytes(Ledger, Encoding.Latin1.GetBytes(text.Replace(what, with, StringComparison.Ordinal)));
            var (before, runs) = (Said, Read().Suites.Sum(s => Read().Runs(s).Count));
            Assert.Equal(3, runs);

            if (verb == "append") Append(Run(4, Now, "Another", "main", B));
            else if (verb == "amend") Assert.Equal(where == "the suite" ? HistoryAppendOutcome.Appended : HistoryAppendOutcome.Amended, Retry(Ledger, Run(3, Now, B with { Result = 'F', Error = "bang" }), 5).Outcome);
            else Assert.Equal(0, Tool(verb).Exit);

            Assert.Equal(verb == "append" || (verb, where) == ("amend", "the suite") ? 4 : 3, Read().Suites.Sum(s => Read().Runs(s).Count));
            if (verb != "amend")
                Assert.StartsWith(before, Said, StringComparison.Ordinal);
            Assert.Equal(0, Read().Stats.DamagedLines);
        }
    }

    [Theory]
    [InlineData("\r")]
    [InlineData("\r\n")]
    [InlineData("\n\n\r")]
    public void A_line_ends_where_a_reader_ends_it(string lineBreak)
    {
        foreach (var verb in new[] { "prune", "compact", "append", "amend" })
        {
            File.Delete(Ledger);
            Append(Run(1, Before, A, B));
            Append(Run(2, Now, A, B));
            var before = Said;
            File.WriteAllText(Ledger, File.ReadAllText(Ledger).Replace("\n", lineBreak, StringComparison.Ordinal));

            if (verb == "append") Append(Run(3, Now, A, B));
            else if (verb == "amend") Assert.Equal(HistoryAppendOutcome.Amended, Retry(Ledger, Run(2, Now, B with { Result = 'F', Error = "boom" }), 5).Outcome);
            else Rewrite(verb == "compact");

            Assert.Equal(verb == "append" ? 3 : 2, Read().Runs("Suite").Count);
            if (verb is "prune" or "append")
                Assert.StartsWith(before, Said, StringComparison.Ordinal);
            Assert.Equal(0, Read().Stats.DamagedLines);
        }
    }

    [Fact]
    public void Whichever_byte_is_wrong_a_rewrite_keeps_every_run_a_reader_reads()
    {
        // Both forms of every line, in few bytes; then each byte in turn with its high bit set, made a digit, or gone. A line
        // broken in two is the same wherever it is broken, so that is tried at every sixteenth.
        var ledger = Path.Combine(_dir, "small.jsonl");
        AppendTo(ledger, Run(1, Before, "S", "m", new S("a", "Aa", "x"), new S("b", "Bb", "y")));
        AppendTo(ledger, Run(2, Before, "S", "m", new S("a", "Aa", "y", 'F', Error: "no"), new S("b", "Bb", "y")));
        AppendTo(ledger, Run(3, Now, "S", "m", new S("a", "Aa", "x"), new S("c", "Cc", "z", 'F', '2', "no")));
        AppendTo(ledger, Run(4, Now, "S", "m", new S("a", "Aa", "x"), new S("c", "Cc", "z")));
        var whole = File.ReadAllBytes(ledger);
        var runs = new[] { 1, 2, 3, 4 }.Select(n => Run(n, Now, "S", "m", A).Run).ToArray();

        var wrong = new ConcurrentBag<string>();
        Parallel.For(0, whole.Length, at =>
        {
            foreach (var damage in at % 16 == 0 ? new[] { "high bit", "digit", "gone", "line feed", "carriage return" } : ["high bit", "digit", "gone"])
            {
                var bytes = damage switch
                {
                    "gone" => [.. whole[..at], .. whole[(at + 1)..]],
                    _ => (byte[])[.. whole[..at], damage switch { "high bit" => (byte)(whole[at] | 0x80), "line feed" => (byte)'\n', "carriage return" => (byte)'\r', _ => (byte)'0' }, .. whole[(at + 1)..]]
                };
                var what = $"byte {at} ('{(char)whole[at]}'), {damage}";
                try
                {
                    var read = Parsed(bytes);
                    var before = Says(read);
                    if (Text(Says(Parsed(Rewritten(bytes, compact: false)))) is var pruned && pruned != Text(before))
                        wrong.Add($"{what}, prune:\n{Text(before)}\n{pruned}");

                    // Written smaller, a scenario has the one title its newest run gives it, and a set that a line of the larger
                    // form names is named for every run that made it.
                    var compacted = Says(Parsed(Rewritten(bytes, compact: true)));
                    var titles = before.SelectMany(r => r.Positions).Where(p => p.Name is { Length: > 0 }).GroupBy(p => p.Id).ToDictionary(g => g.Key!, g => (g.Last().Name, g.Last().Feature));
                    if (compacted.Count != before.Count || compacted.Zip(before).Any(p => p.First.Run != p.Second.Run || p.First.Positions.Length != p.Second.Positions.Length
                            || p.First.Positions.Zip(p.Second.Positions).Any(q => q.First != q.Second && (!q.First.Tells(q.Second) || ((q.First.Name, q.First.Feature) != (q.Second.Name, q.Second.Feature) && (q.First.Name, q.First.Feature) != titles.GetValueOrDefault(q.First.Id ?? ""))))))
                        wrong.Add($"{what}, compact:\n{Text(before)}\n{Text(compacted)}");

                    var index = HistoryLedgerIndex.Read(new MemoryStream(bytes));
                    foreach (var run in runs)
                        if (index.Holds(run) != read.Runs(run.Suite).Any(r => r.Id == run.Id))
                            wrong.Add($"{what}: a writer says {index.Holds(run)} of {run.Id}");
                }
                catch (Exception exception)
                {
                    wrong.Add($"{what}: {exception}");
                }
            }
        });

        Assert.True(wrong.IsEmpty, $"{wrong.Count} wrong of {whole.Length} bytes:\n" + string.Join("\n\n", wrong.Take(4)));
    }

    /// <summary>What a reader reads of a file of these bytes.</summary>
    private static HistoryLedger Parsed(byte[] file)
    {
        using var reader = new StreamReader(new MemoryStream(file), Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return HistoryLedgerReader.Parse(reader.ReadToEnd(), 0).Ledger!;
    }

    /// <summary>What <c>prune</c> or <c>compact</c> makes of a file of these bytes, every run kept.</summary>
    private static byte[] Rewritten(byte[] file, bool compact)
    {
        Stream source = new MemoryStream(file);
        if (compact)
        {
            var smaller = new MemoryStream();
            HistoryLedgerConversion.Convert(source, smaller);
            source = smaller;
        }
        var target = new MemoryStream();
        HistoryLedgerCut.Read(source, Now).Write(target);
        return target.ToArray();
    }

    [Theory]
    [InlineData("prune")]
    [InlineData("compact")]
    public void A_file_no_line_of_which_is_a_ledgers_is_left_as_it_is(string verb)
    {
        File.WriteAllText(Ledger, "# Notes\n\nNot a ledger.\n");

        var (exit, text) = Tool(verb);

        Assert.Equal(1, exit);
        Assert.Contains("holds no line of a ledger", text, StringComparison.Ordinal);
        Assert.Equal("# Notes\n\nNot a ledger.\n", File.ReadAllText(Ledger));

        // An empty one becomes an empty ledger, as before.
        File.WriteAllText(Ledger, "");
        Assert.Equal(0, Tool(verb).Exit);
        Assert.Equal(HistoryLineKind.Header, HistoryJson.Parse(Assert.Single(File.ReadAllLines(Ledger))).Kind);
    }

    [Theory]
    [InlineData(new byte[] { 0xEF, 0xBB, 0xBF })]
    [InlineData(new byte[] { 0xFF, 0xFE })]
    [InlineData(new byte[] { (byte)'\r', (byte)'\n', (byte)'\n' })]
    public void A_file_with_no_line_in_it_is_an_empty_ledger(byte[] nothing)
    {
        File.WriteAllBytes(Ledger, nothing);

        Append(Run(1, Now, A));

        Assert.Empty(HistoryLedgerReader.Verify(Ledger));
        Assert.StartsWith("{\"t\":\"header\"", File.ReadAllText(Ledger), StringComparison.Ordinal);
    }

    // ─── What a scenario is called ──────────────────────────────

    [Fact]
    public void A_roster_that_names_its_scenarios_is_read_by_its_own_names()
    {
        // One roster on main, and one with a scenario more on a branch that renamed another; then main runs again.
        Append(Run(1, Before, "Suite", "main", A, B));
        Append(Run(2, Before, "Suite", "feature", A with { Name = "Take any order" }, B, C));
        Append(Run(3, Before, "Suite", "main", A, B));

        Assert.Equal(["Take an order, Cancel an order", "Take any order, Cancel an order, List orders", "Take an order, Cancel an order"], NamesOf());

        // A later run in the smaller form that calls it a third way speaks for its own roster and not for these.
        Append(Run(4, Now, A with { Name = "Take one order" }, C));
        Assert.Equal(["Take an order, Cancel an order", "Take any order, Cancel an order, List orders", "Take an order, Cancel an order", "Take one order, List orders"], NamesOf());
        Assert.Empty(HistoryLedgerReader.Verify(Ledger));
    }

    [Fact]
    public void An_upgraded_suite_writes_no_name_its_roster_line_has()
    {
        Append(Run(1, Before, A, B, C));
        Assert.Equal("sets run", Kinds(Append(Run(2, Now, A, B, C))));

        // Nor does a prune cost it any, however often it runs.
        for (var n = 3; n < 6; n++)
        {
            Assert.Equal("run", Kinds(Append(Run(n, Now, A, B, C))));
            HistoryLedgerWriter.Prune(Ledger, 50, Now);
        }
        Assert.All(NamesOf(), names => Assert.Equal("Take an order, Cancel an order, List orders", names));
        Assert.Empty(HistoryLedgerReader.Verify(Ledger));

        // A scenario less is a roster of its own, which has no names of its own to read.
        Assert.Equal("scenarios roster run", Kinds(Append(Run(6, Now, A, B))));
        Assert.Equal("Take an order, Cancel an order", NamesOf()[^1]);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_title_changed_at_the_upgrade_stays_changed(bool compact)
    {
        Append(Run(1, Before, A, B));
        var added = Append(Run(2, Now, A with { Name = "Take any order" }, B));
        Assert.Equal("scenarios roster sets run", Kinds(added));
        Append(Run(3, Now, A with { Name = "Take any order" }, B));
        Assert.All(NamesOf(), names => Assert.Equal("Take any order, Cancel an order", names));

        Rewrite(compact);

        Assert.All(NamesOf(), names => Assert.Equal("Take any order, Cancel an order", names));
        Assert.Equal("run", Kinds(Append(Run(4, Now, A with { Name = "Take any order" }, B))));
        Assert.DoesNotContain("Take an order", File.ReadAllText(Ledger), StringComparison.Ordinal);
    }

    [Fact]
    public void A_scenario_that_left_is_called_what_its_last_run_called_it()
    {
        // 5.16.4 wrote a title one way and this version writes it another, its id kept.
        Append(Run(1, "5.16.4", A, B, C with { Name = "List_orders" }));
        Append(Run(2, Now, A, B, C));
        HistoryLedgerWriter.Prune(Ledger, 50, Now);
        Append(Run(3, Now, A, B));

        var ledger = Read();
        var run = ledger.LatestRun("Suite")!;
        Assert.Equal("List orders", Assert.Single(HistoryAnalyzer.Analyse(ledger, ledger.Roster(run.RosterHash)!, run, new HistoryAnalysisOptions()).Absent).Name);
    }

    [Theory]
    [InlineData("prune")]
    [InlineData("compact")]
    [InlineData("compact, the suite back on an older Kronikol")]
    public void The_names_an_older_tool_left_blank_stay_with_their_lines(string rewrite)
    {
        Append(Run(1, Now, A, B, C));
        Append(Run(2, Now, A, B));
        Append(Run(3, Now, A, B));
        // 5.17.0 to 5.36.4 write a roster of the smaller form back with the blank names they read.
        File.WriteAllLines(Ledger, RewrittenBy5352(File.ReadAllLines(Ledger)));
        if (rewrite.Contains("older", StringComparison.Ordinal))
            Append(Run(4, Before, "Suite", "old", B));
        var before = NamesOf();
        Assert.Equal("Take an order, Cancel an order, List orders", before[0]);

        Rewrite(rewrite != "prune");
        Rewrite(rewrite != "prune");

        Assert.Equal(before, NamesOf());
        Assert.Empty(HistoryLedgerReader.Verify(Ledger));
    }

    [Fact]
    public void Compact_calls_a_scenario_what_its_newest_run_calls_it()
    {
        // A roster in the larger form gives A its first title, a later one another, and the newest run the first again.
        Append(Run(1, Before, A, B));
        Append(Run(2, Now, A with { Name = "Take any order" }, B, C));
        Assert.Equal("sets run", Kinds(Append(Run(3, Now, A, B with { Calls = "four" }))));
        Assert.Equal(["Take an order, Cancel an order", "Take any order, Cancel an order, List orders", "Take an order, Cancel an order"], NamesOf());

        HistoryLedgerWriter.Compact(Ledger, 50, Now);

        // Written smaller a scenario has one title for every run, and the newest run's is the one that reads right.
        Assert.Equal(["Take an order, Cancel an order", "Take an order, Cancel an order, List orders", "Take an order, Cancel an order"], NamesOf());
        Assert.Equal("run", Kinds(Append(Run(4, Now, A, B with { Calls = "four" }))));
        Assert.Empty(HistoryLedgerReader.Verify(Ledger));
    }

    [Fact]
    public void Compact_leaves_the_title_of_a_suite_that_gets_the_larger_form_to_its_own_roster()
    {
        // The same scenarios under two suites, the older of which calls one another way and ran last.
        Append(Run(1, Now, "New", "main", A, B));
        Append(Run(2, Before, "Old", "main", A with { Name = "Take_an_order" }, B));

        HistoryLedgerWriter.Compact(Ledger, 50, Now);

        Assert.Equal(["Take an order, Cancel an order"], NamesOf("New"));
        Assert.Equal(["Take_an_order, Cancel an order"], NamesOf("Old"));
    }

    [Fact]
    public void Verify_finds_the_blank_names_nothing_fills()
    {
        Append(Run(1, Now, A, B, C));
        // An older tool's rewrite, and then a prune by one so old that it does not know the lines that name them.
        File.WriteAllLines(Ledger, RewrittenBy5352(File.ReadAllLines(Ledger)).Where(l => !l.StartsWith("{\"t\":\"scenarios\"", StringComparison.Ordinal)));

        Assert.Contains("holds 3 scenario(s) no line describes, a the first", Assert.Single(HistoryLedgerReader.Verify(Ledger)), StringComparison.Ordinal);
        Assert.Equal("scenarios roster run", Kinds(Append(Run(2, Now, A, B, C))));
        Assert.Empty(HistoryLedgerReader.Verify(Ledger));
    }

    [Fact]
    public void Compact_does_not_describe_a_scenario_nobody_names()
    {
        // The line that named them is gone. Written again as scenarios that have no name, they would be sound to `verify`.
        Append(Run(1, Now, A, B));
        File.WriteAllLines(Ledger, File.ReadAllLines(Ledger).Where(l => !l.Contains("\"t\":\"scenarios\"", StringComparison.Ordinal)));

        HistoryLedgerWriter.Compact(Ledger, 50, Now);

        Assert.Contains("holds 2 scenario(s) no line describes", Assert.Single(HistoryLedgerReader.Verify(Ledger)), StringComparison.Ordinal);
        Assert.Equal("scenarios roster run", Kinds(Append(Run(2, Now, A, B))));
        Assert.Empty(HistoryLedgerReader.Verify(Ledger));
    }

    [Fact]
    public void Verify_asks_the_roster_line_a_reader_takes()
    {
        Append(Run(1, Now, A, B));
        var blank = Assert.Single(File.ReadAllLines(Ledger), l => l.Contains("\"t\":\"roster\"", StringComparison.Ordinal));
        File.WriteAllLines(Ledger, File.ReadAllLines(Ledger).Where(l => !l.Contains("\"t\":\"scenarios\"", StringComparison.Ordinal)));
        Assert.Contains("no line describes", Assert.Single(HistoryLedgerReader.Verify(Ledger)), StringComparison.Ordinal);

        // The last of its hash: once that names the scenarios nobody reads what an earlier one left to a line that is gone.
        Append(Run(2, Before, A, B));
        Assert.Equal(["Take an order, Cancel an order", "Take an order, Cancel an order"], NamesOf());
        Assert.Empty(HistoryLedgerReader.Verify(Ledger));

        // And the other way round, as a union merge can leave them.
        File.AppendAllText(Ledger, blank + "\n");
        Assert.Equal([", ", ", "], NamesOf());
        Assert.Contains("no line describes", Assert.Single(HistoryLedgerReader.Verify(Ledger)), StringComparison.Ordinal);
    }

    [Fact]
    public void A_scenario_with_no_name_is_described_once()
    {
        Assert.Equal("header scenarios roster sets run", Kinds(Append(Run(1, Now, A with { Name = "" }, B))));
        Assert.Equal("run", Kinds(Append(Run(2, Now, A with { Name = "" }, B))));
        Assert.Empty(HistoryLedgerReader.Verify(Ledger));

        // Named after all, and then not again.
        Assert.Equal("scenarios roster run", Kinds(Append(Run(3, Now, A, B))));
        Assert.Equal("scenarios roster run", Kinds(Append(Run(4, Now, A with { Name = "" }, B))));
        Assert.Equal(", Cancel an order", NamesOf()[^1]);
        HistoryLedgerWriter.Prune(Ledger, 50, Now);
        Assert.Equal(", Cancel an order", NamesOf()[^1]);
        Assert.Empty(HistoryLedgerReader.Verify(Ledger));
    }

    [Fact]
    public void A_scenario_with_no_name_in_a_line_of_the_larger_form_is_not_one_nobody_describes()
    {
        // An import from another tool can have a test with no name. Its line names itself all the same: it says the feature.
        Append(Run(1, null, A with { Name = "" }, B with { Name = "" }));
        Assert.Empty(HistoryLedgerReader.Verify(Ledger));

        // Nor is it another line's to name, which calls the scenario something in another suite.
        Append(Run(1, Now, "Other", "main", A, B));
        Assert.Equal([", "], NamesOf());
        HistoryLedgerWriter.Compact(Ledger, 50, Now);
        Assert.Equal([", "], NamesOf());
        Assert.Empty(HistoryLedgerReader.Verify(Ledger));
    }

    // ─── Two lines of one run ───────────────────────────────────

    /// <summary>A run of Azure DevOps, which gives a build run again the id it had.</summary>
    private static HistoryFragment Build(HistoryFragment run, int minutes) => run with { Run = run.Run with { Id = "ado:7:1", At = run.Run.At.AddMinutes(minutes) } };

    /// <summary>The first go of build 7 and its second, each recorded on a copy of the ledger as it was before, and the two merged by git's union driver.</summary>
    private void TwoGoesMerged(HistoryFragment ours, HistoryFragment theirs)
    {
        var common = File.ReadAllText(Ledger);
        Append(ours);
        var first = File.ReadAllText(Ledger)[common.Length..];
        File.WriteAllText(Ledger, common);
        Append(theirs);
        File.WriteAllText(Ledger, common + first + File.ReadAllText(Ledger)[common.Length..]);
    }

    [Theory]
    [InlineData(true, Now)]
    [InlineData(false, Now)]
    [InlineData(true, Before)]
    [InlineData(false, Before)]
    public void Of_two_lines_of_one_run_a_rewrite_keeps_the_one_a_reader_takes(bool compact, string generator)
    {
        ScenarioHistory Next()
        {
            Append(Run(8, generator, A));
            var ledger = Read();
            var run = ledger.LatestRun("Suite")!;
            return HistoryAnalyzer.Analyse(ledger, ledger.Roster(run.RosterHash)!, run, new HistoryAnalysisOptions()).Scenarios.Single();
        }

        for (var n = 1; n < 6; n++) Append(Run(n, generator, A));
        TwoGoesMerged(Build(Run(7, generator, A with { Result = 'F', Error = "boom" }), 0), Build(Run(7, generator, A), 30));
        var merged = File.ReadAllText(Ledger);
        var (said, before) = (Said, Next());
        Assert.Equal(["P", "P", "P", "P", "P", "F", "P"], Read().Runs("Suite").Select(r => r.Results));

        // A window of three holds three runs, whatever lines stand twice.
        File.WriteAllText(Ledger, merged);
        Assert.Equal(3, HistoryLedgerWriter.Prune(Ledger, 3, Now).RunsKept);
        Assert.Equal(["P", "P", "F"], Read().Runs("Suite").Select(r => r.Results));

        File.WriteAllText(Ledger, merged);
        Rewrite(compact);
        Assert.Equal(said, Said);
        Assert.Single(File.ReadAllLines(Ledger), l => l.Contains("ado:7:1", StringComparison.Ordinal));
        var after = Next();
        Assert.Equal((before.Primary, before.Series, before.Evidence), (after.Primary, after.Series, after.Evidence));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_later_attempt_is_laid_over_the_line_a_reader_takes(bool newestLast)
    {
        Append(Run(1, Now, A, B));
        var (failed, passed) = (Build(Run(7, Now, A with { Result = 'F', Error = "boom" }, B), 0), Build(Run(7, Now, A, B with { Result = 'F', Error = "bang" }), 30));
        TwoGoesMerged(newestLast ? failed : passed, newestLast ? passed : failed);
        // And in front of both what a killed writer left of a third.
        var lines = File.ReadAllLines(Ledger);
        var first = Array.FindIndex(lines, l => l.Contains("ado:7:1", StringComparison.Ordinal));
        lines = [.. lines[..first], lines[first][..^30], .. lines[first..]];
        File.WriteAllLines(Ledger, lines);
        var stands = Assert.Single(Read().Runs("Suite"), r => r.Id == "ado:7:1");
        Assert.Equal(newestLast ? "FP" : "PF", stands.Results);

        // It is the first line, and no older go of the run is laid over it.
        Assert.Equal(HistoryAppendOutcome.Duplicate, HistoryLedgerWriter.Amend(Ledger, failed.Roster, failed.Run, Now, shapes: failed.Shapes).Outcome);
        Assert.Equal(lines, File.ReadAllLines(Ledger));

        var third = Build(Run(7, Now, B), 45);
        Assert.Equal(HistoryAppendOutcome.Amended, HistoryLedgerWriter.Amend(Ledger, third.Roster, third.Run, Now, shapes: third.Shapes).Outcome);

        var run = Assert.Single(Read().Runs("Suite"), r => r.Id == "ado:7:1");
        // A pass that ran again is a pass, and no second try (#231).
        Assert.Equal(newestLast ? ("FP", null, null) : ("PP", 2, "bang"), (run.Results, run.AttemptAt(1), run.ErrorAt(1)));
    }

    [Fact]
    public void Compact_counts_a_run_that_stands_twice_as_one()
    {
        // The error text of the last two runs stays, and the suite's newest run is its newest, whatever a merge left behind it.
        for (var n = 1; n < 4; n++) Append(Run(n, Now, A with { Result = 'F', Error = "boom " + n }));
        var lines = File.ReadAllLines(Ledger);
        var older = Run(1, Before, A with { Result = 'F', Error = "boom 1" });
        File.WriteAllLines(Ledger, [.. lines, lines[^1], HistoryJson.RosterLine(older.Roster), HistoryJson.ShapesLine(older.Shapes!), HistoryJson.RunLine(older.Run)]);
        Assert.Equal(3, Read().Runs("Suite").Count);

        Assert.Equal(0, HistoryLedgerWriter.Compact(Ledger, 2, Now).RunsWrittenSmaller);

        Assert.Equal([null, "boom 2", "boom 3"], Read().Runs("Suite").Select(r => r.ErrorAt(0)));
        Assert.DoesNotContain("\"callSets\"", File.ReadAllText(Ledger), StringComparison.Ordinal);
        Assert.DoesNotContain("\"t\":\"shapes\"", File.ReadAllText(Ledger), StringComparison.Ordinal);
    }

    // ─── A line no reader reads ─────────────────────────────────

    [Theory]
    [InlineData("\"durations\":[100]", "\"durations\":[100.5]")]
    [InlineData("T12:00:00Z", "T12:00:0;Z")]
    [InlineData("\"results\":\"P\"", "\"results\":7")]
    [InlineData("\"shards\":1", "\"shards\":1.5")]
    public void A_run_no_reader_reads_takes_no_other_runs_place(string what, string with)
    {
        foreach (var compact in new[] { false, true })
        {
            File.Delete(Ledger);
            for (var n = 1; n <= 3; n++) Append(Run(n, Now, A));
            var lines = File.ReadAllLines(Ledger);
            Assert.Contains(what, lines[^1], StringComparison.Ordinal);
            lines[^1] = lines[^1].Replace(what, with, StringComparison.Ordinal);
            File.WriteAllLines(Ledger, lines);
            Assert.Equal((2, 1), (Read().Runs("Suite").Count, Read().Stats.DamagedLines));

            if (compact) HistoryLedgerWriter.Compact(Ledger, 1, Now);
            else Assert.Equal((1, 1), HistoryLedgerWriter.Prune(Ledger, 1, Now) is var result ? (result.RunsKept, result.RunsDropped) : default);

            Assert.Equal("gh:2:1", Read().LatestRun("Suite")!.Id);
            Assert.Equal(0, Read().Stats.DamagedLines);
        }
    }

    [Theory]
    [InlineData("roster", "{\"t\":\"roster\",\"hash\":\"HASH\",\"suite\":\"Suite\",\"ids\":[\"a\",\"b\"],\"names\":[\"one name\"]}")]
    [InlineData("shapes", "{\"t\":\"shapes\",\"hash\":\"HASH\",\"calls\":\"none\"")]
    [InlineData("scenarios", "{\"t\":\"scenarios\",\"ids\":[\"a\",\"b\",\"c\"],\"names\":[\"one name\"]}")]
    [InlineData("sets", "{\"t\":\"sets\",\"sets\":{\"HASH\":[7]}}")]
    public void A_damaged_line_does_not_stand_for_the_good_one_before_it(string kind, string damaged)
    {
        Append(Run(1, Before, "Older", "main", A, B));
        Append(Run(1, Now, A, B, C));
        var ledger = Read();
        var hash = kind switch { "roster" => ledger.LatestRun("Older")!.RosterHash, "shapes" => ledger.LatestRun("Older")!.ShapesHash!, _ => ledger.LatestRun("Suite")!.ShapeSetAt(0)! };
        var before = Said;
        File.AppendAllText(Ledger, damaged.Replace("HASH", hash, StringComparison.Ordinal) + "\n");
        var marred = File.ReadAllText(Ledger);
        Assert.Equal(before, Said);

        foreach (var compact in new[] { false, true })
        {
            File.WriteAllText(Ledger, marred);
            Rewrite(compact);
            Assert.Equal(before, Said);
            Assert.Empty(HistoryLedgerReader.Verify(Ledger));
        }

        // A run that needs what the damaged line hides writes against the line a reader takes.
        File.WriteAllText(Ledger, marred);
        Assert.Equal("run", Kinds(Append(Run(2, Now, A, B, C))));
        Assert.Equal("run", Kinds(Append(Run(2, Before, "Older", "main", A, B))));
    }

    [Fact]
    public void A_retry_beside_a_torn_roster_line_is_laid_over_its_run()
    {
        Append(Run(1, Before, A with { Result = 'F', Error = "boom" }, B));
        // A writer killed while it wrote the roster again, under other names.
        var roster = File.ReadAllLines(Ledger)[1];
        File.AppendAllText(Ledger, roster[..(roster.Length / 2)]);

        Assert.Equal(HistoryAppendOutcome.Amended, Retry(Ledger, Run(1, Before, A), 5).Outcome);

        Assert.Equal(("PP", 2), Read().LatestRun("Suite") is { } run ? (run.Results, run.AttemptAt(0)) : default);
    }

    [Fact]
    public void A_retry_beside_a_damaged_list_of_calls_says_of_no_scenario_that_it_made_none()
    {
        // Two scenarios nobody ran again: what one called went with the list, and that the other called nothing is in its fingerprint. The
        // suite's own Kronikol takes a scenario with no list for one that made no calls, so the line has no list of any (#246 R4).
        Append(Run(1, Before, A, B with { Calls = "" }, C with { Result = 'F', Error = "boom" }));
        File.WriteAllText(Ledger, File.ReadAllText(Ledger).Replace("\"t\":\"shapes\",\"hash\"", "\"t\":\"shapes\",\"hush\"", StringComparison.Ordinal));
        Assert.Equal(1, Read().Stats.DamagedLines);

        Assert.Equal(HistoryAppendOutcome.Amended, Retry(Ledger, Run(1, Before, C), 5).Outcome);

        var run = Read().LatestRun("Suite")!;
        Assert.Equal((null, null), (run.CallSets, run.ShapesHash));
        Assert.Equal(new[] { HistorySets.Fingerprint([Call("one"), Call("two")]), HistorySets.Fingerprint([]), HistorySets.Fingerprint([Call("one"), Call("two")]) }, run.ShapeSet!);
        Assert.Single(HistoryLedgerReader.Verify(Ledger));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_run_whose_line_a_killed_writer_tore_is_recorded_when_it_comes_again(bool amend)
    {
        Append(Run(1, Now, A));
        Append(Run(2, Now, A));
        File.WriteAllText(Ledger, File.ReadAllText(Ledger)[..^40]);
        Assert.Equal(["gh:1:1"], Read().Runs("Suite").Select(r => r.Id));
        var again = Run(2, Now, A);

        var result = amend ? HistoryLedgerWriter.Amend(Ledger, again.Roster, again.Run, Now, shapes: again.Shapes) : HistoryLedgerWriter.Append(Ledger, again.Roster, again.Run, Now, shapes: again.Shapes);

        Assert.Equal(HistoryAppendOutcome.Appended, result.Outcome);
        Assert.Equal(["gh:1:1", "gh:2:1"], Read().Runs("Suite").Select(r => r.Id));
    }

    [Fact]
    public void A_line_whose_text_is_no_text_is_damage_to_the_reader_too()
    {
        // Half of an emoji: one byte changed of the escapes this writer writes it in.
        Append(Run(1, Now, "Suite \U0001F600", "main", A));
        Append(Run(2, Now, A));
        File.WriteAllText(Ledger, File.ReadAllText(Ledger).Replace("\\uD83D\\uDE00", "\\uD83D\\u5E00", StringComparison.Ordinal));

        Assert.Equal(["gh:2:1"], Read().Suites.SelectMany(Read().Runs).Select(r => r.Id));
        Assert.Equal(2, Read().Stats.DamagedLines);
        Append(Run(3, Now, A));
        Rewrite(compact: true);
        Assert.Equal(["gh:2:1", "gh:3:1"], Read().Suites.SelectMany(Read().Runs).Select(r => r.Id));
    }

    // ─── A newer Kronikol's lines ───────────────────────────────

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_newer_Kronikols_line_stays_whatever_it_holds(bool compact)
    {
        Append(Run(1, Now, A, B));
        string[] newer =
        [
            "{\"t\":\"weights\",\"id\":7,\"of\":\"x\"}", "{\"t\":\"weights\",\"suite\":[\"Suite\",\"Other\"],\"max\":3}", "{\"t\":\"weights\",\"hash\":{\"sha\":\"abc\"}}",
            "{\"t\":\"weights\",\"branch\":[\"main\"],\"ids\":7,\"results\":[],\"at\":null}", "{\"t\":\"weights\",\"suite\":\"Suite\",\"max\":3}"
        ];
        File.AppendAllLines(Ledger, newer);

        Rewrite(compact, window: 1);

        Assert.Equal(newer, File.ReadAllLines(Ledger).Where(l => l.Contains("weights", StringComparison.Ordinal)));
    }

    [Fact]
    public void A_line_that_says_more_than_this_Kronikol_knows_is_kept_whole_or_not_at_all()
    {
        // A later release may say more of a scenario, in one more array by position. Cut like the others or left uncut beside
        // them, it would say it of the wrong scenario.
        string Newer(string line, string member) => line[..^1] + "," + member + "}";
        Append(Run(1, Now, new S("gone", "An old scenario", "old"), A));
        Append(Run(2, Now, A));
        var lines = File.ReadAllLines(Ledger);
        lines[1] = Newer(lines[1], "\"tags\":[[\"x\"],[\"y\"]]");
        lines[3] = Newer(lines[3], "\"weights\":{\"deadbeef\":3}");
        File.WriteAllLines(Ledger, lines);

        HistoryLedgerWriter.Prune(Ledger, 1, Now);

        var left = File.ReadAllLines(Ledger);
        Assert.Contains(lines[1], left);
        Assert.Contains(lines[3], left);
        Assert.Empty(HistoryLedgerReader.Verify(Ledger));

        // Nothing it says is used any more: it goes.
        Append(Run(3, Now, B));
        HistoryLedgerWriter.Prune(Ledger, 1, Now);
        Assert.DoesNotContain(File.ReadAllLines(Ledger), l => l.Contains("tags", StringComparison.Ordinal) || l.Contains("weights", StringComparison.Ordinal));
        Assert.Empty(HistoryLedgerReader.Verify(Ledger));
    }

    [Fact]
    public void What_a_newer_line_names_stays_with_it()
    {
        // A set kept in a line that is not cut names a call another line holds.
        Append(Run(1, Now, A with { Calls = "one" }));
        Append(Run(2, Now, A with { Calls = "one two" }, B));
        Append(Run(3, Now, B));
        var lines = File.ReadAllLines(Ledger);
        var sets = Array.FindLastIndex(lines, l => l.StartsWith("{\"t\":\"sets\"", StringComparison.Ordinal));
        lines[sets] = lines[sets][..^1] + ",\"more\":1}";
        File.WriteAllLines(Ledger, lines);

        HistoryLedgerWriter.Prune(Ledger, 1, Now);

        Assert.Contains(lines[sets], File.ReadAllLines(Ledger));
        Assert.Contains("/one ", File.ReadAllText(Ledger), StringComparison.Ordinal);
        Assert.Empty(HistoryLedgerReader.Verify(Ledger));
    }

    [Fact]
    public void Compact_does_not_write_a_line_again_that_says_more_than_it_knows()
    {
        Append(Run(1, Before, A, B, C));
        var under = Run(2, Before, A, B with { Calls = "five" });
        var bridged = Run(2, Before, A with { Calls = "one four" }, B);
        Append(bridged with
        {
            Run = bridged.Run with { Bridge = new Dictionary<string, HistoryBridge> { ["11"] = new() { ShapeSet = under.Run.ShapeSet, ShapesHash = under.Shapes!.Hash, CallSets = under.Run.CallSets, Shapes = under.Shapes } } }
        });
        Append(Run(3, Now, A with { Name = "Take any order" }, B));
        var lines = File.ReadAllLines(Ledger);
        int At(string text) => Array.FindIndex(lines, l => l.Contains(text, StringComparison.Ordinal));
        // One more member on a roster, in a run's bridge, and on the line that describes A as run 3 calls it.
        var (roster, run, scenarios) = (At("\"t\":\"roster\""), At("gh:2:1"), At("\"t\":\"scenarios\""));
        lines[roster] = lines[roster][..^1] + ",\"tags\":[1,2,3]}";
        lines[run] = lines[run].Replace("\"bridge\":{\"11\":{", "\"bridge\":{\"11\":{\"weights\":[3,4],", StringComparison.Ordinal);
        lines[scenarios] = lines[scenarios][..^1] + ",\"tags\":[1,2]}";
        // The newest run calls it otherwise again, and an older tool recorded it: in a roster that names it itself.
        var newest = Run(4, Now, A with { Name = "Take one order", Result = 'F', Error = "boom" }, B);
        File.WriteAllLines(Ledger, [.. lines, HistoryJson.RosterLine(newest.Roster), HistoryJson.RunLine(newest.Run with { ShapesHash = null, CallSets = null, Attempts = "" })]);

        HistoryLedgerWriter.Compact(Ledger, 50, Now);

        var left = File.ReadAllLines(Ledger);
        Assert.Contains(lines[roster], left);
        Assert.Contains(lines[run], left);
        Assert.Contains(lines[scenarios], left);
        Assert.Equal(["Take an order, Cancel an order, List orders", "Take one order, Cancel an order", "Take one order, Cancel an order", "Take one order, Cancel an order"], NamesOf());
        Assert.Empty(HistoryLedgerReader.Verify(Ledger));
    }

    // ─── One judge of a line ────────────────────────────────────

    /// <summary>A line with its members in another order: sorted, as `jq -S` and a script that sorts keys write them, or as chance has it.</summary>
    private static string Reordered(string line, Random? chance)
    {
        var members = JsonNode.Parse(line)!.AsObject().Select(m => (m.Key, Value: m.Value?.DeepClone())).OrderBy(m => m.Key, StringComparer.Ordinal).ToArray();
        chance?.Shuffle(members);
        return new JsonObject(members.Select(m => KeyValuePair.Create(m.Key, m.Value))).ToJsonString();
    }

    [Theory]
    [InlineData(null)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void A_line_says_the_same_in_whatever_order_its_members_stand(int? seed)
    {
        // The reader looked at the suite before it knew the kind and took the line for damage, which `prune` did not: it kept
        // those lines as the last runs of the suite, and dropped every run a reader read for them.
        for (var n = 1; n <= 4; n++)
            Append(Run(n, n == 1 ? Before : Now, A, B with { Calls = "three" + n }));
        Append(Run(5, Now, null, "", A, B));
        Append(Run(6, Now, "Suite", "feature", A, B with { Result = 'F', Error = "boom" }));
        var before = Said;
        var chance = seed is { } given ? new Random(given) : null;
        File.WriteAllLines(Ledger, File.ReadAllLines(Ledger).Select(l => Reordered(l, chance)));

        Assert.Equal(before, Said);
        Assert.Equal(0, Read().Stats.DamagedLines);
        Assert.Empty(HistoryLedgerReader.Verify(Ledger));
        // Its place among its branch's runs is peeked at too: how the runs of a stream lie in time.
        Assert.Equal(["gh:1:1", "gh:2:1", "gh:3:1", "gh:4:1"], Read().PriorRuns(Run(7, Now, A).Run, "main", 50).Select(r => r.Id));

        // A writer finds the run, and lays its retry over it.
        var again = Run(4, Now, A, B);
        Assert.Equal(HistoryAppendOutcome.Duplicate, HistoryLedgerWriter.Append(Ledger, again.Roster, again.Run, Now, shapes: again.Shapes).Outcome);
        Assert.Equal(HistoryAppendOutcome.Amended, Retry(Ledger, again, 5).Outcome);

        var pruned = HistoryLedgerWriter.Prune(Ledger, 3, Now);
        Assert.Equal((5, 1), (pruned.RunsKept, pruned.RunsDropped));
        Assert.Equal(["gh:2:1", "gh:3:1", "gh:4:1", "gh:6:1"], Read().Runs("Suite").Select(r => r.Id));
        Assert.Empty(HistoryLedgerReader.Verify(Ledger));
    }

    [Theory]
    [InlineData("{\"t\":\"scenarios\",\"ids\":[\"a\"],\"names\":[\"x\"],\"t\":\"zzz\"}")]
    [InlineData("{\"t\":\"zzz\",\"ids\":[\"a\"],\"names\":[\"x\"],\"t\":\"scenarios\"}")]
    [InlineData("{\"t\":\"sets\",\"calls\":{},\"sets\":{},\"t\":\"roster\"}")]
    [InlineData("{\"t\":\"header\",\"historyFormatVersion\":1,\"t\":\"run\"}")]
    public void A_line_that_says_two_kinds_is_one_to_everybody(string twice)
    {
        Append(Run(1, Now, A, B));
        File.AppendAllText(Ledger, twice + "\n");

        // The first is what a reader goes by, and the parse took the last: a writer then counted on what the line did not hold.
        Append(Run(2, Now, A, B));
        foreach (var compact in new[] { false, true })
        {
            Rewrite(compact);
            Assert.Equal(["gh:1:1", "gh:2:1"], Read().Runs("Suite").Select(r => r.Id));
            Assert.All(NamesOf(), names => Assert.Equal("Take an order, Cancel an order", names));
            Assert.Empty(HistoryLedgerReader.Verify(Ledger));
        }
    }

    [Fact]
    public void A_mark_behind_the_first_line_is_damage_to_a_writer_as_it_is_to_a_reader()
    {
        // Two files put behind each other, the second with a mark: only the first of a file is one.
        Append(Run(1, Now, A, B));
        var lines = File.ReadAllLines(Ledger);
        var roster = Array.FindIndex(lines, l => l.Contains("\"t\":\"roster\"", StringComparison.Ordinal));
        lines[roster] = "\uFEFF" + lines[roster];
        File.WriteAllLines(Ledger, lines);
        Assert.Equal(["no roster"], NamesOf());

        Assert.Equal("roster run", Kinds(Append(Run(2, Now, A, B))));
        Assert.Equal(2, NamesOf().Count(names => names == "Take an order, Cancel an order"));
    }

    // ─── What takes the names out ───────────────────────────────

    [Theory]
    [InlineData("\"t\":\"sets\"")]
    [InlineData("\"t\":\"scenarios\"")]
    public void Verify_blames_the_line_it_cannot_read_and_no_older_tool(string named)
    {
        Append(Run(1, Now, A, B));
        var lines = File.ReadAllLines(Ledger);
        File.WriteAllLines(Ledger, lines.Select(l => l.Contains(named, StringComparison.Ordinal) ? l[..^3] : l));

        var said = Tool("verify").Text;
        Assert.Contains("unreadable", said, StringComparison.Ordinal);
        Assert.Contains(named.Contains("sets", StringComparison.Ordinal) ? "whose calls no line names" : "no line describes", said, StringComparison.Ordinal);
        Assert.DoesNotContain("older than 5.17.0", said, StringComparison.Ordinal);

        // A run's own line that is torn names nothing for another run, so what else is missing somebody took out.
        Append(Run(2, Now, A, B, C with { Calls = "six" }));
        lines = [.. File.ReadAllLines(Ledger).Where(l => !l.Contains("\"t\":\"scenarios\"", StringComparison.Ordinal) && !l.Contains("\"t\":\"sets\"", StringComparison.Ordinal))];
        File.WriteAllLines(Ledger, lines.Select(l => l.Contains("gh:1:1", StringComparison.Ordinal) ? l[..^3] : l));
        Assert.Contains("older than 5.17.0", Tool("verify").Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Verify_says_what_an_older_tool_does_and_not_that_one_did_it()
    {
        // The line that named the calls was damaged, and is gone with the compact `verify` advises for that. No older tool was here.
        Append(Run(1, Now, A, B));
        File.WriteAllLines(Ledger, File.ReadAllLines(Ledger).Select(l => l.Contains("\"t\":\"sets\"", StringComparison.Ordinal) ? l[..^3] : l));
        Assert.Contains("`kronikol history compact` rewrites the file without it", Tool("verify").Text, StringComparison.Ordinal);
        Assert.Equal(0, Tool("compact").Exit);

        var said = Tool("verify").Text;
        Assert.Contains("whose calls no line names", said, StringComparison.Ordinal);
        Assert.Contains("A Kronikol.Tool older than 5.17.0 takes such lines out when it runs prune or compact: if one does, upgrade it", said, StringComparison.Ordinal);
        Assert.DoesNotContain("are taken out by", said, StringComparison.Ordinal);
    }

    [Fact]
    public void Verify_asks_who_names_a_runs_own_calls_and_not_those_an_earlier_rule_made_of_them()
    {
        // What an earlier rule wrote of a call can hold what a later one keeps out of a ledger, so a bridge may say its fingerprints alone.
        var run = Run(1, Now, A, B);
        var bridge = new HistoryBridge { ShapeSet = [HistorySets.Fingerprint([Call("one?name=Alice")]), HistorySets.Fingerprint([Call("three")])] };
        Append(run with { Run = run.Run with { Bridge = new Dictionary<string, HistoryBridge> { ["11"] = bridge } } });
        Assert.Equal(bridge.ShapeSet, Read().Runs("Suite")[0].Bridge!["11"].ShapeSet);
        Assert.DoesNotContain("Alice", File.ReadAllText(Ledger), StringComparison.Ordinal);

        // And so may a shard on a later Kronikol, which the run is recorded with under the rule both know.
        var later = Run(2, "5.99.0", new S("d", "Refund an order", "five?name=Alice"));
        var folded = Assert.Single(HistoryFold.Fold([Run(2, Now, A), later with { Shapes = null, Run = later.Run with { ShapesHash = null, CallSets = null } }]));
        Append(new HistoryFragment(HistoryFormat.Version, folded.Roster, folded.Run, folded.Shapes));
        Assert.Equal((Now, "5.99.0"), (Read().LatestRun("Suite")!.OldestGenerator, Read().LatestRun("Suite")!.Generator));

        Assert.Empty(HistoryLedgerReader.Verify(Ledger));
        Assert.Equal(0, Tool("verify").Exit);

        File.WriteAllLines(Ledger, File.ReadAllLines(Ledger).Where(l => !l.StartsWith("{\"t\":\"sets\"", StringComparison.Ordinal)));
        Assert.Contains("has 2 fingerprint(s) whose calls no line names", Assert.Single(HistoryLedgerReader.Verify(Ledger)), StringComparison.Ordinal);
    }

    [Fact]
    public void An_import_whose_tests_have_neither_name_nor_feature_is_sound()
    {
        // Another tool's results may give a test neither. A line of the larger form says so by itself, and no line could say more.
        var run = Run(1, null, A with { Name = "", Feature = "" }, B with { Name = "", Feature = "" });
        Append(run);
        Assert.Empty(HistoryLedgerReader.Verify(Ledger));

        // Of a run a Kronikol recorded they are names that were lost.
        File.WriteAllLines(Ledger, File.ReadAllLines(Ledger).Select(l => l.Replace("\"shards\":1", "\"generator\":\"5.38.0\",\"shards\":1", StringComparison.Ordinal)));
        Assert.Contains("holds 2 scenario(s) no line describes", string.Join("\n", HistoryLedgerReader.Verify(Ledger)), StringComparison.Ordinal);
    }

    [Fact]
    public void A_run_copied_to_another_ledger_takes_its_calls_along()
    {
        // With what is public: a run, its roster and the list of calls its line names, which a smaller line names none of.
        Append(Run(1, Before, A, B));
        Append(Run(2, Now, A, B with { Calls = "three four" }));
        Append(Bridged(Run(3, Now, A), Run(3, Now, A with { Calls = "five" })));
        var other = Path.Combine(_dir, "copy.jsonl");

        var from = Read();
        foreach (var run in from.Runs("Suite"))
            Assert.Equal(HistoryAppendOutcome.Appended, HistoryLedgerWriter.Append(other, from.Roster(run.RosterHash)!, run, Now, shapes: run.ShapesHash is { } hash ? from.Shapes(hash) : null).Outcome);

        Assert.Empty(HistoryLedgerReader.Verify(other));
        var copy = HistoryLedgerReader.Read(other, 0).Ledger!;
        Assert.Equal(Said, Text(Says(copy)));
        Assert.Equal([Call("five")], copy.CallsOf(copy.LatestRun("Suite")!.Bridge!["11"].ShapeSet![0]));

        // The order of its calls where it asked for reorders, and none where it did not.
        Append(Asking(Run(4, Now, A)));
        var asked = Read().LatestRun("Suite")!;
        Assert.Equal(HistoryAppendOutcome.Appended, HistoryLedgerWriter.Append(other, Read().Roster(asked.RosterHash)!, asked, Now).Outcome);
        Assert.Equal(Read().Runs("Suite").Select(r => r.ShapeOrdered is not null), HistoryLedgerReader.Read(other, 0).Ledger!.Runs("Suite").Select(r => r.ShapeOrdered is not null));
        Assert.Equal([true, false, false, true], Read().Runs("Suite").Select(r => r.ShapeOrdered is not null));

        // And laid over a line of an earlier attempt.
        var earlier = Path.Combine(_dir, "earlier.jsonl");
        var second = from.Runs("Suite")[1];
        AppendTo(earlier, Run(2, Now, A) with { Run = Run(2, Now, A).Run with { At = At } });
        Assert.Equal(HistoryAppendOutcome.Amended, HistoryLedgerWriter.Amend(earlier, from.Roster(second.RosterHash)!, second, Now).Outcome);
        Assert.Empty(HistoryLedgerReader.Verify(earlier));
        Assert.Equal([Call("four"), Call("three")], HistoryLedgerReader.Read(earlier, 0).Ledger!.CallsOf(second.ShapeSet![1]));
    }

    /// <summary><paramref name="run"/> with a bridge to rule 11, under which its scenarios made the calls of <paramref name="under"/>.</summary>
    private static HistoryFragment Bridged(HistoryFragment run, HistoryFragment under) => run with
    {
        Run = run.Run with
        {
            Bridge = new Dictionary<string, HistoryBridge> { ["11"] = new() { ShapeSet = under.Run.ShapeSet, ShapesHash = under.Shapes!.Hash, CallSets = under.Run.CallSets, Shapes = under.Shapes } }
        }
    };

    // ─── Shards of two versions ─────────────────────────────────

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_run_with_a_shard_on_an_older_Kronikol_says_so_when_nothing_else_of_it_does(bool retried)
    {
        // With HistoryShapes off no line names calls, and one with an attempt counted and an error has nothing to leave out: both
        // forms of it are the same, and only the names on its roster are what the older shard reads.
        static HistoryFragment Bare(HistoryFragment run) => run with
        {
            Shapes = null, Run = run.Run with { ShapeSet = null, ShapeOrdered = null, ShapesHash = null, CallSets = null, Calls = null, ShapeVersion = null, Deps = null }
        };
        var folded = Assert.Single(HistoryFold.Fold([Bare(Run(1, Before, A)), Bare(Run(1, Now, B with { Result = 'F', Error = "boom", Attempt = '2' }))]));
        Append(new HistoryFragment(HistoryFormat.Version, folded.Roster, folded.Run, folded.Shapes));
        if (retried)
            Assert.Equal(HistoryAppendOutcome.Amended, Retry(Ledger, Bare(Run(1, Now, B with { Result = 'F', Error = "boom again" })), 5).Outcome);
        var before = File.ReadAllText(Ledger);
        Assert.Equal((Now, Before), (Read().LatestRun("Suite")!.Generator, Read().LatestRun("Suite")!.OldestGenerator));

        HistoryLedgerWriter.Compact(Ledger, 50, Now);

        Assert.Equal(before, File.ReadAllText(Ledger));
        Assert.Contains("\"names\":[\"Cancel an order\",\"Take an order\"]", before, StringComparison.Ordinal);
        // One whose shards are of one version has nothing to say of it.
        var alike = Assert.Single(HistoryFold.Fold([Bare(Run(2, Now, A)), Bare(Run(2, Now, B))]));
        Append(new HistoryFragment(HistoryFormat.Version, alike.Roster, alike.Run, alike.Shapes));
        Assert.Null(Read().LatestRun("Suite")!.OldestGenerator);
        Assert.Equal(1, before.Split("oldestGenerator").Length - 1);
        Assert.Equal(1, File.ReadAllText(Ledger).Split("oldestGenerator").Length - 1);
    }


    [Theory]
    [InlineData(true, true)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void A_retry_keeps_the_form_an_older_shard_reads(bool olderFirst, bool said)
    {
        // One shard's package is from before the smaller lines, so the run is recorded in the larger form, in a line that names the
        // newer one. The retry ran on the newer alone; the older shard still reads this ledger at the end of its next run.
        var (older, newer) = (Run(1, Before, A, B), Run(1, Now, C with { Result = 'F', Error = "boom" }));
        var folded = Assert.Single(HistoryFold.Fold(olderFirst ? [older, newer] : [newer, older]));
        AppendTo(Ledger, new HistoryFragment(HistoryFormat.Version, folded.Roster, folded.Run, folded.Shapes));
        // A tool from before the smaller lines folds such a run too, and its line says nothing of the older one but by its form.
        if (!said)
            File.WriteAllText(Ledger, File.ReadAllText(Ledger).Replace($"\"oldestGenerator\":\"{Before}\",", "", StringComparison.Ordinal));
        Assert.Equal((Now, said ? Before : null), (Read().LatestRun("Suite")!.Generator, Read().LatestRun("Suite")!.OldestGenerator));
        Assert.Contains("\"callSets\"", File.ReadAllText(Ledger), StringComparison.Ordinal);

        Assert.Equal(HistoryAppendOutcome.Amended, Retry(Ledger, Run(1, Now, C with { Calls = "four" }), 5).Outcome);
        Assert.Equal(HistoryAppendOutcome.Amended, Retry(Ledger, Run(1, Now, C with { Calls = "four five" }), 9).Outcome);

        var text = File.ReadAllText(Ledger);
        Assert.DoesNotContain("\"t\":\"sets\"", text, StringComparison.Ordinal);
        Assert.DoesNotContain("\"t\":\"scenarios\"", text, StringComparison.Ordinal);
        var ledger = Read();
        var run = ledger.LatestRun("Suite")!;
        var names = ledger.Roster(run.RosterHash)!.Names;
        // It failed and passed, and the pass that ran again is no third try (#231).
        Assert.Equal(("PPP", '2'), (string.Concat(names.Zip(run.Results).OrderBy(p => p.First).Select(p => p.Second)), run.Attempts[names.ToList().IndexOf("List orders")]));
        Assert.All(Enumerable.Range(0, 3), i => Assert.NotNull(run.CallSetAt(i)));
        Assert.Empty(HistoryLedgerReader.Verify(Ledger));

        // Nor does a compact write it smaller, until a run of the suite is in the smaller form itself.
        Assert.Equal(0, HistoryLedgerWriter.Compact(Ledger, 50, Now).RunsWrittenSmaller);
        Append(Run(2, Now, A, B, C));
        Assert.Equal(1, HistoryLedgerWriter.Compact(Ledger, 50, Now).RunsWrittenSmaller);
    }

    // ─── What a rewrite leaves behind ───────────────────────────

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_rewrite_puts_the_header_first(bool compact)
    {
        Append(Run(1, Now, A, B));
        var lines = File.ReadAllLines(Ledger);
        File.WriteAllLines(Ledger, [.. lines[1..], lines[0]]);
        Assert.Contains("a header that is not the first line", Assert.Single(HistoryLedgerReader.Verify(Ledger)), StringComparison.Ordinal);

        Rewrite(compact);

        Assert.Equal(lines, File.ReadAllLines(Ledger));
        Assert.Empty(HistoryLedgerReader.Verify(Ledger));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Of_two_headers_a_rewrite_keeps_the_first(bool compact)
    {
        // Two branches that each began the ledger, merged: what made the file stands first.
        Append(Run(1, Now, A, B));
        var made = Read().Generator;
        File.AppendAllText(Ledger, HistoryJson.HeaderLine("another") + "\n");

        Rewrite(compact);

        Assert.Equal(made, Read().Generator);
        Assert.Single(File.ReadAllLines(Ledger), l => l.Contains("\"t\":\"header\"", StringComparison.Ordinal));
        Assert.Empty(HistoryLedgerReader.Verify(Ledger));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_newer_version_that_any_header_declares_is_the_files(bool first)
    {
        // A reader refuses the file at the first header that declares one, wherever another stands.
        Append(Run(1, Now, A, B));
        var newer = "{\"t\":\"header\",\"historyFormatVersion\":99,\"generator\":\"9.0.0\"}";
        var lines = File.ReadAllLines(Ledger);
        File.WriteAllLines(Ledger, first ? [newer, .. lines] : [.. lines, newer]);
        var before = File.ReadAllText(Ledger);
        Assert.Equal(HistoryReadOutcome.UnsupportedVersion, HistoryLedgerReader.Read(Ledger, 0).Outcome);

        var run = Run(2, Now, A, B);
        Assert.Equal(HistoryAppendOutcome.UnsupportedVersion, HistoryLedgerWriter.Append(Ledger, run.Roster, run.Run, Now, shapes: run.Shapes).Outcome);
        Assert.Equal(HistoryAppendOutcome.UnsupportedVersion, Retry(Ledger, Run(1, Now, A), 5).Outcome);
        Assert.Throws<InvalidOperationException>(() => Rewrite(compact: true));
        Assert.Equal(before, File.ReadAllText(Ledger));
    }

    [Fact]
    public void Prune_drops_the_description_of_a_scenario_whose_rosters_all_name_it()
    {
        // Run 1 described A and B; the run that stays is an older Kronikol's, whose roster names A itself.
        Append(Run(1, Now, A, B));
        Append(Run(2, Before, A, C));

        Rewrite(compact: false, window: 1);

        Assert.DoesNotContain("\"t\":\"scenarios\"", File.ReadAllText(Ledger), StringComparison.Ordinal);
        Assert.Equal(["Take an order, List orders"], NamesOf());
        Assert.Empty(HistoryLedgerReader.Verify(Ledger));
    }

    [Theory]
    [InlineData("Orders")]
    [InlineData("")]
    public void Compact_calls_a_scenario_nothing_where_its_newest_run_does(string feature)
    {
        // A test whose name is gone, in a run that names the others: its blank name is its title, and not one nobody knows.
        Append(Run(1, Before, A, B));
        Append(Run(2, Before, A with { Name = "", Feature = feature }, B, C));
        Append(Run(3, Now, B));

        Assert.Equal(2, HistoryLedgerWriter.Compact(Ledger, 50, Now).RunsWrittenSmaller);

        Assert.Equal([", Cancel an order", ", Cancel an order, List orders", "Cancel an order"], NamesOf());
        Assert.Empty(HistoryLedgerReader.Verify(Ledger));
    }

    [Fact]
    public void Compact_keeps_where_a_scenario_is_written_when_its_newest_run_did_not_say()
    {
        var run = Run(1, Now, A, B);
        Append(run with { Roster = run.Roster with { Sources = ["Orders.cs:10", null] } });
        Append(Run(2, Before, A, C));
        Append(Run(3, Now, C));

        HistoryLedgerWriter.Compact(Ledger, 50, Now);

        var ledger = Read();
        Assert.Equal(["Orders.cs:10", null], ledger.Roster(ledger.Runs("Suite")[0].RosterHash)!.Sources);
        Assert.Empty(HistoryLedgerReader.Verify(Ledger));
    }

    [Fact]
    public void Compact_takes_no_title_from_a_run_that_gives_a_scenario_two()
    {
        // The newest run's two legs each call A something. The older run keeps the one name it had: neither is more its title.
        Append(Run(1, Before, A, B));
        Append(Run(2, Now, A with { Name = "Take an order on Linux" }, A with { Name = "Take an order on Windows" }, B));

        Assert.Equal(1, HistoryLedgerWriter.Compact(Ledger, 50, Now).RunsWrittenSmaller);

        Assert.Equal(["Take an order, Cancel an order", "Take an order on Linux, Take an order on Windows, Cancel an order"], NamesOf());
        Assert.Empty(HistoryLedgerReader.Verify(Ledger));
    }

    [Fact]
    public void Calls_a_line_says_were_none_where_its_fingerprint_says_otherwise_are_not_named()
    {
        // 3.17.0 to 5.36.4 folded a shard that named no calls into an empty list, beside a fingerprint of some.
        var run = Run(1, Before, A, B with { Calls = "three" }, C with { Calls = "" });
        Append(run with { Run = run.Run with { CallSets = [run.Run.CallSets![0], [], []] } });
        Append(Run(2, Now, A, B with { Calls = "four" }, C with { Calls = "" }));

        // Not a set that is no set of its fingerprint, which kept the line in the larger form for good, and doctor asking.
        Assert.Contains("1 run still in the larger form", Tool("doctor").Text, StringComparison.Ordinal);
        Assert.Equal(1, HistoryLedgerWriter.Compact(Ledger, 50, Now).RunsWrittenSmaller);
        Assert.DoesNotContain("larger form", Tool("doctor").Text, StringComparison.Ordinal);

        var ledger = Read();
        var first = ledger.Runs("Suite")[0];
        Assert.Null(ledger.CallsOf(first.ShapeSetAt(1)!));
        Assert.Empty(ledger.CallsOf(first.ShapeSetAt(2)!)!);
    }

    [Fact]
    public void Doctor_does_not_advise_a_compact_that_changes_nothing()
    {
        // A set that is not what its fingerprint hashes: nothing but the line itself can say it.
        var run = Run(1, Before, A, B);
        Append(run with { Run = run.Run with { ShapeSet = ["0badf00d", run.Run.ShapeSet![1]] } });
        Append(Run(2, Now, A, B));

        Assert.DoesNotContain("larger form", Tool("doctor").Text, StringComparison.Ordinal);
        Assert.Equal(0, HistoryLedgerWriter.Compact(Ledger, 50, Now).RunsWrittenSmaller);
    }

    [Fact]
    public void Compact_asks_the_newest_run_with_fingerprints_whether_the_suite_reads_reorders()
    {
        for (var n = 1; n <= 3; n++)
        {
            var run = Run(n, Now, A);
            Append(run with { Run = run.Run with { KeepsOrder = true } });
        }
        // Shards under different patterns record no fingerprints, so this one has no order to say it by.
        var bare = Run(4, Now, A);
        Append(bare with { Shapes = null, Run = bare.Run with { KeepsOrder = true, ShapeSet = null, ShapeOrdered = null, ShapesHash = null, CallSets = null, Calls = null, ShapeVersion = null } });

        HistoryLedgerWriter.Compact(Ledger, 50, Now);

        Assert.Equal([true, true, true, false], Read().Runs("Suite").Select(r => r.ShapeOrdered is not null));
    }

    /// <summary>A run that asked for reorders keeps the order of its calls on its line.</summary>
    private static HistoryFragment Asking(HistoryFragment run) => run with { Run = run.Run with { KeepsOrder = true } };

    [Theory]
    [InlineData(Now)]
    [InlineData(Before)]
    public void Compact_keeps_the_order_on_every_branch_while_a_run_of_one_asked_for_it(string older)
    {
        // HistoryReordered came on on main, and the newest run is of a pull request that was opened before.
        for (var n = 1; n <= 5; n++)
            Append(Asking(Run(n, older, A)));
        if (older == Before)
            Append(Asking(Run(6, Now, C)));
        Append(Run(7, Now, "Suite", "feature", A));
        var next = Asking(Run(8, Now, A with { Calls = "two one" }));
        ScenarioHistory Next() => HistoryAnalyzer.Analyse(Read(), next.Roster, next.Run, new HistoryAnalysisOptions { ReportReordered = true, Branch = "main" }, shapes: next.Shapes)
            .Scenarios.Single(s => s.StableId == "a");
        var before = Next();
        Assert.True(before.Has(HistoryVerdictKind.Reordered));

        var smaller = HistoryLedgerWriter.Compact(Ledger, 50, Now).RunsWrittenSmaller;

        Assert.Equal(older == Before ? 5 : 0, smaller);
        Assert.Equal(before.Evidence, Next().Evidence);
        Assert.Equal(before.Verdicts, Next().Verdicts);
    }

    [Fact]
    public void Compact_keeps_the_order_while_no_run_says_whether_it_is_read()
    {
        for (var n = 1; n <= 3; n++)
            Append(Run(n, Before, A));
        // In the smaller form, and with no fingerprints: that it has none in order says nothing.
        var bare = Run(4, Now, A);
        Append(bare with { Shapes = null, Run = bare.Run with { ShapeSet = null, ShapeOrdered = null, ShapesHash = null, CallSets = null, Calls = null, ShapeVersion = null } });

        Assert.Equal(3, HistoryLedgerWriter.Compact(Ledger, 50, Now).RunsWrittenSmaller);
        Assert.Equal([true, true, true, false], Read().Runs("Suite").Select(r => r.ShapeOrdered is not null));

        // The next has fingerprints and none in order, so nobody asked.
        Append(Run(5, Now, A));
        HistoryLedgerWriter.Compact(Ledger, 50, Now);
        Assert.All(Read().Runs("Suite"), r => Assert.Null(r.ShapeOrdered));
    }

    // ─── Whatever a ledger went through ─────────────────────────

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_rewrite_changes_no_reading_of_a_ledger_whatever_it_went_through(bool merges)
    {
        var wrong = new ConcurrentBag<string>();
        Parallel.For(0, 60, seed =>
        {
            if (Story(seed, merges) is { } what)
                wrong.Add($"seed {seed}: {what}");
        });
        Assert.True(wrong.IsEmpty, $"{wrong.Count} of 60:\n" + string.Join("\n\n", wrong.OrderBy(w => w.Length).Take(3)));
    }

    /// <summary>
    /// Fifteen steps of a ledger two suites write to, on two branches and from Kronikols of both forms: runs, titles and calls
    /// that change, retries, prunes, compacts, a size it is held to, an older tool's rewrite, a union merge. What each run reads is
    /// compared with the run as it was made, after every step. Null, or the first reading that is not what it was.
    /// </summary>
    private string? Story(int seed, bool merges)
    {
        var random = new Random(seed);
        var path = Path.Combine(_dir, $"{merges}-{seed}.jsonl");
        var log = new StringBuilder();
        var (n, retries) = (0, 0);
        // What a merge or a killed writer left, which verify finds until a rewrite takes it out.
        var (twice, stub) = (false, false);
        var titles = new Dictionary<string, int>();
        var made = new Dictionary<string, string[]>();
        string?[] suites = ["P", null];

        HistoryFragment Next(string? suite, int n, string generator)
        {
            var scenarios = new[] { "a", "b", "c", "d" }.Where(_ => random.Next(5) > 0).DefaultIfEmpty("a").Select(id =>
            {
                if (random.Next(10) == 0) titles[id] = titles.GetValueOrDefault(id) + 1;
                var fails = random.Next(4) == 0;
                return new S(suite + id, $"Title {id} {titles.GetValueOrDefault(id)}", random.Next(6) switch { 0 => "", 1 => "one three", 2 => "two", _ => "one two" }, fails ? 'F' : 'P', random.Next(8) == 0 ? '2' : '-', fails ? "error " + random.Next(3) : null, "F" + id, random.Next(1, 500));
            }).ToArray();
            return Run(n, generator, suite, random.Next(3) == 0 ? "feature" : "main", scenarios);
        }

        HistoryFragment Add()
        {
            n++;
            var run = Next(suites[random.Next(4) / 3], n, random.Next(3) == 0 ? Before : Now);
            log.AppendLine($"run {n} of {run.Run.Suite ?? "no suite"} on {run.Run.Branch} by {run.Run.Generator}: {string.Join(", ", run.Roster.Names.Zip(run.Run.Results))}");
            AppendTo(path, run);
            made[run.Run.Suite + run.Run.Id] = Told(run);
            return run;
        }

        // What a run says as it was made, but for what its scenarios are called, which a later run may change.
        static string[] Told(HistoryFragment run)
        {
            string[] lines = [HistoryJson.HeaderLine(Before), HistoryJson.RosterLine(run.Roster), HistoryJson.ShapesLine(run.Shapes!), HistoryJson.RunLine(run.Run)];
            var (said, positions) = Says(HistoryLedgerReader.Parse(string.Join("\n", lines), 0).Ledger!).Single();
            return [said, .. positions.Select(p => $"{p.Id} {p.Told} {p.Set} {p.Calls}")];
        }

        for (var step = 0; step < 15; step++)
        {
            var window = 0;
            HistoryFragment? added = null;
            var before = File.Exists(path) ? Says(HistoryLedgerReader.Read(path, 0).Ledger!) : [];
            var compacted = false;
            long? limit = null;
            switch (n < 2 ? 0 : random.Next(merges ? 13 : 11))
            {
                case < 5:
                    added = Add();
                    break;
                case 5:
                {
                    var ledger = HistoryLedgerReader.Read(path, 0).Ledger!;
                    var run = ledger.Suites.SelectMany(ledger.Runs).OrderBy(_ => random.Next()).First();
                    var again = Next(run.Suite, 0, random.Next(3) == 0 ? Before : Now);
                    log.AppendLine($"retry {++retries} of {run.Id}: {string.Join(", ", again.Roster.Ids.Zip(again.Run.Results))}");
                    var result = HistoryLedgerWriter.Amend(path, again.Roster, again.Run with { Id = run.Id, At = run.At.AddMinutes(1), Branch = run.Branch, Commit = run.Commit }, again.Run.Generator!, shapes: again.Shapes);
                    if (result.Outcome != HistoryAppendOutcome.Amended) return $"a retry was {result.Outcome}\n{log}";
                    made.Remove(run.Suite + run.Id);
                    before = [];
                    break;
                }
                case 6:
                    window = random.Next(1, 6);
                    log.AppendLine($"prune {window}");
                    HistoryLedgerWriter.Prune(path, window, Now);
                    (twice, stub) = (false, false);
                    break;
                case 7:
                    log.AppendLine("compact");
                    HistoryLedgerWriter.Compact(path, 50, Now);
                    (twice, stub) = (false, false);
                    compacted = true;
                    break;
                case 8:
                    log.AppendLine("an older tool's rewrite");
                    File.WriteAllLines(path, RewrittenBy5352(File.ReadAllLines(path)));
                    break;
                case 10:
                {
                    // Smaller lines first, and then as many runs less as it takes.
                    limit = new FileInfo(path).Length * random.Next(30, 100) / 100;
                    log.AppendLine($"held to {limit} bytes");
                    compacted = HistoryLedgerWriter.HoldTo(path, new HistoryLimit(limit.Value, random.Next(1, 6), []), Now)?.WrittenSmaller > 0;
                    (twice, stub) = (false, false);
                    break;
                }
                case 9:
                    log.AppendLine("another encoding");
                    File.WriteAllText(path, File.ReadAllText(path), Encoding.Unicode);
                    break;
                default:
                {
                    log.AppendLine("merge: ours, then theirs");
                    var common = File.ReadAllText(path);
                    File.WriteAllText(path, common);
                    var mine = Add();
                    var ours = File.ReadAllText(path)[common.Length..];
                    File.WriteAllText(path, common);
                    if (random.Next(2) == 0)
                    {
                        added = Add();
                    }
                    else
                    {
                        // The same run on both sides: the first line of it that can be read is the one that counts.
                        var theirs = random.Next(2) == 0 ? mine : Next(mine.Run.Suite, n, random.Next(3) == 0 ? Before : Now);
                        var torn = random.Next(3) == 0;
                        log.AppendLine($"theirs is run {n} again, by {theirs.Run.Generator}: {string.Join(", ", theirs.Roster.Names.Zip(theirs.Run.Results))}{(torn ? "; ours was torn" : "")}");
                        AppendTo(path, theirs);
                        if (torn)
                        {
                            ours = ours[..^20] + "\n";
                            made[theirs.Run.Suite + theirs.Run.Id] = Told(theirs);
                            stub = true;
                        }
                        else
                        {
                            twice = true;
                        }
                    }
                    File.WriteAllText(path, common + ours + File.ReadAllText(path)[common.Length..]);
                    before = [];
                    break;
                }
            }

            var read = HistoryLedgerReader.Read(path, 0).Ledger!;
            var after = Says(read);
            string Where() => $"after step {step}:\n{log}--- was\n{Text(before)}\n--- is\n{Text(after)}\n--- ledger\n{File.ReadAllText(path)}";
            foreach (var (run, positions) in after)
            {
                var key = run.Split(' ') is var parts && run.StartsWith("no suite", StringComparison.Ordinal) ? parts[2] : run.Split(' ')[0] + run.Split(' ')[1];
                if (made.TryGetValue(key, out var told) && !told.SequenceEqual([run, .. positions.Select(p => $"{p.Id} {p.Told} {p.Set} {p.Calls}")]))
                    return $"{run} reads otherwise than it was made\n{Where()}";
                if (positions.Any(p => p.Name is not { Length: > 0 }))
                    return $"{run} has a scenario without a name\n{Where()}";
            }
            static bool Is(string run, string? suite, string? stream = null) => run.StartsWith((suite ?? "no suite") + " ", StringComparison.Ordinal)
                                                                                && (stream is null || run.Split(' ')[suite is null ? 3 : 2] == stream);
            // A run that was added may change what others are called, and a compact what older ones are; nothing else may.
            foreach (var suite in read.Suites)
                // The newest run can have gone with its branch, where the ledger was held to a size.
                if (compacted && (after.Last(r => Is(r.Run, suite)), before.Last(r => Is(r.Run, suite))) is var (now, was) && now.Run == was.Run && now.Positions.Zip(was.Positions).Any(p => p.First != p.Second))
                    return $"a compact changed what the newest run of {suite ?? "no suite"} reads\n{Where()}";
            foreach (var (suite, stream) in read.Suites.SelectMany(s => read.Runs(s).Select(r => (s, r.Stream))).Distinct())
            {
                var (left, were) = (after.Where(r => Is(r.Run, suite, stream)).ToList(), before.Where(r => Is(r.Run, suite, stream)).ToList());
                if (window > 0 && left.Count != Math.Min(window, were.Count))
                    return $"{left.Count} runs of {suite ?? "no suite"} on {stream} were left of {were.Count}\n{Where()}";
                if ((window > 0 || (limit is not null && !compacted)) && Text(left) != Text(were[^left.Count..]))
                    return $"a prune changed what a run reads\n{Where()}";
            }
            // As far as it goes: the newest run of every suite's trunk stays, whatever it weighs.
            if (limit is { } bytes && new FileInfo(path).Length > bytes && read.Suites.Any(s => read.Runs(s).GroupBy(r => r.Stream).Any(b => b.Count() > 1)))
                return $"{new FileInfo(path).Length} bytes were left of a ledger held to {bytes}\n{Where()}";
            if (added is not null && read.Roster(added.Run.RosterHash)?.Names.SequenceEqual(added.Roster.Names) != true)
                return $"the run just added does not read by its own titles\n{Where()}";
            if (HistoryLedgerReader.Verify(path).Where(f => !(twice && f.Contains("appears more than once", StringComparison.Ordinal)) && !(stub && f.Contains(": unreadable", StringComparison.Ordinal))).ToList() is { Count: > 0 } findings)
                return $"verify: {string.Join("; ", findings)}\n{Where()}";
        }
        return null;
    }
}
