using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using Kronikol;
using Kronikol.History;
using Kronikol.Reports;
using Kronikol.Tracking;
using DependencyCategories = Kronikol.Constants.DependencyCategories;

// The size probe of plans/HISTORY_SIZE_PLAN.md: every figure comes from the library's own writers and readers.
//
//   fragment <dir>   a shard of the issue's shape: what its fragment is made of, and what leaving pieces out does to it
//   write <dir> <from> <scenarios> <calls> <run id>   one shard's fragment, as a run that read no ledger writes it
//   bridge <dir>     whether a run that read its ledger, or one that did not, needs the raw calls to survive an edit of its patterns
//   templates        what bridging earlier sets of templates weighs in a fragment without raw calls: at every kept rule, or only as found
//   shards           how many rosters one unchanged suite writes as its shards' artifacts sort differently
//   order            the same under the plan's order (feature, name, id; a scenario held twice by its content): the prototype and its checks
//   legs             two legs that run one suite (two target frameworks): what each way of ordering a scenario's two holders reads
//   verdicts <file> <out> [runs]   every reading this version of Kronikol makes of the last runs of each suite, one line a scenario
//   bound <file> <out> <MB> [window] [branch kept]   the plan's size limit over a ledger, in one pass over its bytes
//   recordonce <file> <fragments> <out>   history record with the ledger read once, whatever the number of suites
//   older <file>     a report older than the runs a ledger keeps, read against it before and after they were dropped
//   smaller <file> <out>   a ledger's lines written again as R2 writes them, by the product's own writer
//   build [rounds]   what fingerprinting a run costs at its end, under the current rule alone and with every kept one
//   cut              what a statement cut inside a string does to the call line
//   rule13           the plan's rule 13 over the same statements, and over a shard's: which lines it changes and which it leaves
//   replace <dir>    whether a ledger can be replaced whole while its writer holds it, and what a waiting writer then finds
//   ledger <file>    writes a ledger grown the way the issue's grew
//   read <file>      reads a ledger as a test run does: time, memory, and what was parsed
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
switch (args)
{
    case ["fragment", var dir]: Fragments.Measure(dir); break;
    case ["write", var dir, var from, var scenarios, var calls, var runId]: Fragments.WriteOne(dir, int.Parse(from), int.Parse(scenarios), int.Parse(calls), runId); break;
    case ["bridge", var dir]: Bridging.Check(dir); break;
    case ["templates"]: Templates.Weigh(); break;
    case ["shards"]: Shards.Count(); break;
    case ["order"]: Order.Check(); break;
    case ["legs"]: Legs.Check(); break;
    case ["verdicts", var file, var outFile, .. var rest]: Readings.Dump(file, outFile, rest.Length > 0 ? int.Parse(rest[0]) : 3); break;
    case ["bound", var file, var outFile, var megabytes, .. var rest]: Bound.Run(file, outFile, double.Parse(megabytes), rest.Length > 0 ? int.Parse(rest[0]) : 51, rest.Length > 1 ? rest[1] : null); break;
    case ["build", .. var rest]: Building.Time(rounds: rest.Length > 0 ? int.Parse(rest[0]) : 3); break;
    case ["recordonce", var file, var fragments, var outFile]: RecordOnce.Run(file, fragments, outFile); break;
    case ["older", var file]: Older.Check(file); break;
    case ["smaller", var file, var outFile]: Smaller.Convert(file, outFile); break;
    case ["cut"]: Cut.Show(); break;
    case ["rule13"]: Rule13.Check(); break;
    case ["replace", var dir]: Replacing.Check(dir); break;
    case ["ledger", var file]: Ledgers.Grow(file); break;
    case ["read", var file, .. var rest]: Ledgers.Read(file, rest.Length > 0 ? int.Parse(rest[0]) : 50); break;
    default: Console.Error.WriteLine("fragment DIR | bridge DIR | templates | shards | order | legs | verdicts FILE OUT | bound FILE OUT MB [WINDOW] [BRANCH] | recordonce FILE FRAGMENTS OUT | older FILE | smaller FILE OUT | build | cut | rule13 | replace DIR | ledger FILE | read FILE [WINDOW]"); return 2;
}
return 0;

/// <summary>A suite whose services write files and talk to a git server, recorded as a database, as the issue's does.</summary>
static class Suite
{
    public const string Name = "Stand-in.Tests.Integration";
    private static readonly string[] Verbs = ["Write", "Read", "Delete", "List"];
    public static readonly CiMetadata Ci = new(CiEnvironment.GitHubActions, "1", "main", "0123456789abcdef0123456789abcdef01234567",
        "https://github.com/example/example/actions/runs/1", "example/example", "1", "1");

    /// <summary>One shard: its features and its calls. The heads' lengths follow the issue's: 65% under 200 characters, 12% cut at 2,000.</summary>
    public static (Feature[] Features, RequestResponseLog[] Logs) Shard(int scenarios, int calls, int seed, int from = 0)
    {
        var random = new Random(seed);
        var features = new List<Feature>();
        var logs = new List<RequestResponseLog>(calls * 2);
        var made = 0;
        for (var s = 0; s < scenarios; s++)
        {
            var i = from + s;
            if (s % 9 == 0)
                features.Add(new Feature { DisplayName = $"Area {i / 9:0000} keeps its documents in step", Scenarios = [] });
            var id = $"test-{seed}-{i}";
            var feature = features[^1];
            feature.Scenarios = [.. feature.Scenarios, new Scenario
            {
                Id = id, DisplayName = $"A document moved between folders keeps its history, case {i}", Result = ExecutionResult.Passed,
                Duration = TimeSpan.FromMilliseconds(random.Next(20, 4000)),
                SourceFile = $"Features/Documents/Area{i / 9:0000}/KeepsItsDocumentsInStep.feature", SourceLine = 12 + i % 9 * 14
            }];
            var due = (int)((long)calls * (s + 1) / scenarios) - made;
            for (var c = 0; c < due; c++, made++)
                Call(logs, random, id, i, c);
        }
        return ([.. features], [.. logs]);
    }

    private static void Call(List<RequestResponseLog> logs, Random random, string test, int scenario, int n)
    {
        var roll = random.Next(100);
        var service = random.Next(3) == 0 ? "Git Server" : "Disk";
        // About one call in five repeats another's bytes, so 78% of the calls are distinct, as in the issue.
        var file = roll < 22 ? $"shared/{random.Next(40)}.txt" : $"w/{scenario}/{n}-{random.Next(1 << 30):x}.txt";
        var length = roll < 72 ? random.Next(20, 150) : roll < 90 ? random.Next(200, 1100) : random.Next(2100, 5000);
        var text = roll < 22 ? "shared" : Text(random, length);
        var body = "{\"path\":\"" + file + "\",\"text\":\"" + text + "\",\"mode\":" + (n % 7) + "}";
        var pair = Guid.NewGuid();
        var trace = Guid.NewGuid();
        var uri = new Uri($"disk://{service.Replace(" ", "").ToLowerInvariant()}/kind{(scenario / 9 + n) % 41}/op{n % 12}");
        logs.Add(new RequestResponseLog("t", test, Verbs[n % Verbs.Length], body, uri, [], service, "Document Service", RequestResponseType.Request, trace, pair, false,
            DependencyCategory: DependencyCategories.Database));
        logs.Add(new RequestResponseLog("t", test, Verbs[n % Verbs.Length], "ok", uri, [], service, "Document Service", RequestResponseType.Response, trace, pair, false,
            HttpStatusCode.OK, DependencyCategory: DependencyCategories.Database));
    }

    private static string Text(Random random, int length)
    {
        const string words = "the document folder history moved keeps step area review owner draft final ";
        // Alike in its first 150 characters, as generated files are: a value the 2,000 character cut leaves open is written into
        // the call line as it is (see cut), and 492 call lines from 46,073 calls say the issue's are alike there.
        var builder = new StringBuilder("namespace Example.Documents, a file the suite wrote for one of its cases, which opens as every other file it writes does, with the same header and licence; ");
        while (builder.Length < length)
            builder.Append(words, random.Next(words.Length / 2), 12).Append(random.Next(1 << 20));
        return builder.ToString(0, length);
    }

    public static ReportConfigurationOptions Options(string ledger, params HistoryShapeTemplate[] templates)
    {
        var options = new ReportConfigurationOptions { SuiteName = Name, HistoryFilePath = ledger, WriteHistoryLedger = false };
        foreach (var template in templates)
            options.HistoryShapeTemplates.Add(template);
        return options;
    }

    public static HistoryRunContext Context(Feature[] features, RequestResponseLog[] logs, ReportConfigurationOptions options, string dir, string runId, bool hasLedger = true)
    {
        options.HistoryRunId = runId;
        if (!hasLedger) options.HistoryFilePath = null;
        // No environment and a base directory with no repository above it: a run that finds no ledger.
        return HistoryRunContext.Create(features, logs, Name, Ci, DateTimeOffset.UtcNow, options, dir, "5.35.2", _ => null, hasLedger ? null : Path.GetPathRoot(dir)!)!;
    }
}

static class Fragments
{
    private static int Bytes(string text) => Encoding.UTF8.GetByteCount(text);

    private static int Zstd(string text)
    {
        using var output = new MemoryStream();
        using (var stream = new Kronikol.Compression.Zstd.CompressionStream(output, 3))
            stream.Write(Encoding.UTF8.GetBytes(text));
        return (int)output.Length;
    }

    public static void Measure(string dir)
    {
        Directory.CreateDirectory(dir);
        var ledger = Path.Combine(dir, "empty.jsonl");
        File.WriteAllText(ledger, HistoryJson.HeaderLine("5.35.2") + "\n");
        var (features, logs) = Suite.Shard(2436, 59078, 2);

        var watch = Stopwatch.StartNew();
        var context = Suite.Context(features, logs, Suite.Options(ledger), dir, "gh:1:1");
        Console.WriteLine($"a shard of {features.Sum(f => f.Scenarios.Length):N0} scenarios and {logs.Length / 2:N0} calls; its context was built in {watch.ElapsedMilliseconds:N0} ms");

        var before = GC.GetTotalAllocatedBytes(precise: true);
        watch.Restart();
        var fragment = context.Fragment();
        var path = Path.Combine(dir, HistoryFormat.FragmentFileName);
        File.WriteAllText(path, fragment);
        Console.WriteLine($"as written today: {Bytes(fragment):N0} bytes, written in {watch.ElapsedMilliseconds:N0} ms with {(GC.GetTotalAllocatedBytes(true) - before) / 1e6:N0} MB allocated; zstd -3 {Zstd(fragment):N0}");

        before = GC.GetTotalAllocatedBytes(true);
        watch.Restart();
        var parsed = HistoryFragment.Parse(File.ReadAllText(path));
        Console.WriteLine($"read back in {watch.ElapsedMilliseconds:N0} ms with {(GC.GetTotalAllocatedBytes(true) - before) / 1e6:N0} MB allocated");

        var raw = parsed.RawCalls!;
        var heads = raw.Calls.Where(c => c.Head is not null).Select(c => c.Head!).ToArray();
        Console.WriteLine($"raw calls: {raw.Calls.Count:N0} distinct; {heads.Length:N0} heads, {heads.Count(h => h.Length < 200):N0} under 200 characters, {heads.Count(h => h.Length > 2000):N0} cut at 2,000; {parsed.Shapes!.Count} call lines, {Bytes(HistoryJson.ShapesLine(parsed.Shapes)):N0} bytes");

        using var document = JsonDocument.Parse(fragment);
        foreach (var member in document.RootElement.EnumerateObject())
            Console.WriteLine($"  {member.Name,-22} {Bytes(member.Value.GetRawText()),12:N0} as written {Bytes(Compact(member.Value)),12:N0} compact");

        before = GC.GetTotalAllocatedBytes(true);
        watch.Restart();
        var without = HistoryFragment.Write(context.Roster, parsed.Run, "5.35.2", parsed.Shapes);
        Console.WriteLine($"without the raw calls it is written in {watch.ElapsedMilliseconds:N0} ms with {(GC.GetTotalAllocatedBytes(true) - before) / 1e6:N0} MB allocated");
        Console.WriteLine($"without the raw calls: {Bytes(without):N0} bytes; zstd -3 {Zstd(without):N0}");
        using var trimmed = JsonDocument.Parse(without);
        var compact = "{\n" + string.Join(",\n", trimmed.RootElement.EnumerateObject().Select(m => $"\"{m.Name}\": {Compact(m.Value)}")) + "\n}\n";
        Console.WriteLine($"without the raw calls, a line per member: {Bytes(compact):N0} bytes; zstd -3 {Zstd(compact):N0}");
        var again = HistoryFragment.Parse(compact);
        Console.WriteLine($"  read back the same run line: {HistoryJson.RunLine(again.Run) == HistoryJson.RunLine(parsed.Run)}, the same roster line: {HistoryJson.RosterLine(again.Roster) == HistoryJson.RosterLine(parsed.Roster)}");
    }

    public static void WriteOne(string dir, int from, int scenarios, int calls, string runId)
    {
        Directory.CreateDirectory(dir);
        var (features, logs) = Suite.Shard(scenarios, calls, from + 3, from);
        var context = Suite.Context(features, logs, Suite.Options("unused"), dir, runId, hasLedger: false);
        File.WriteAllText(Path.Combine(dir, HistoryFormat.FragmentFileName), context.Fragment());
        Console.WriteLine($"{dir}: {new FileInfo(Path.Combine(dir, HistoryFormat.FragmentFileName)).Length:N0} bytes");
    }

    private static string Compact(JsonElement element)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
            element.WriteTo(writer);
        return Encoding.UTF8.GetString(stream.ToArray());
    }
}

static class Bridging
{
    // A run made before an edit of the consumer's patterns, then one after it, read four ways.
    public static void Check(string dir)
    {
        Directory.CreateDirectory(dir);
        HistoryShapeTemplate narrow = new(@"kind\d+", "{kind}"), wide = new(@"kind\d+/op\d+", "{operation}");
        foreach (var (name, first, second) in new (string, HistoryShapeTemplate[], HistoryShapeTemplate[])[]
                 {
                     ("no patterns, then none", [], []),
                     ("no patterns, then some (adopted)", [], [narrow]),
                     ("some, then others (edited)", [narrow], [wide]),
                     ("some, then none (removed)", [narrow], [])
                 })
        {
            foreach (var readLedger in new[] { true, false })
            {
                var results = new List<string>();
                foreach (var keepRaw in new[] { true, false })
                {
                    var ledger = Path.Combine(dir, "ledger.jsonl");
                    File.Delete(ledger);
                    var (features, logs) = Suite.Shard(60, 900, 5);
                    var one = Suite.Context(features, logs, Suite.Options(ledger, first), dir, "gh:1:1", hasLedger: false);
                    HistoryLedgerWriter.Append(ledger, one.Roster, HistoryBridges.ForWindow(one.Run with { Partial = false }, []), "5.35.2", shapes: one.Shapes);

                    // The run after the edit makes the same calls. What the fold then has is its fragment.
                    var two = Suite.Context(features, logs, Suite.Options(ledger, second), dir, "gh:2:1", hasLedger: readLedger);
                    var fragment = HistoryFragment.Parse(two.Fragment());
                    var held = HistoryLedgerReader.Read(ledger, 50).Ledger!;
                    var line = HistoryBridges.WithWindowRules(fragment.Run, keepRaw ? fragment.RawCalls : null,
                        HistoryBridges.WindowRules(held, fragment.Run, [null], 50));
                    var verdicts = HistoryAnalyzer.Analyse(held, fragment.Roster, line with { Partial = false }, new HistoryAnalysisOptions { MinRuns = 1 }, shapes: fragment.Shapes);
                    var quiet = verdicts.Scenarios.Count(s => s.Evidence.Contains("fingerprinted by an earlier rule", StringComparison.Ordinal));
                    var changed = verdicts.Count(HistoryVerdictKind.BehaviourChanged);
                    results.Add($"{(keepRaw ? "with" : "without")} raw calls: {(quiet == 0 ? "compared" : $"{quiet} scenarios not compared")}, {changed} changed");
                }
                Console.WriteLine($"{name,-34} {(readLedger ? "read its ledger" : "read no ledger"),-16} {string.Join(" | ", results)}");
            }
        }
    }
}

static class Shards
{
    // One unchanged suite of 240 scenarios, run 60 times. Each run's artifacts carry random names, as save.sh gives them, and
    // record folds them in the ordinal order of their paths.
    public static void Count()
    {
        foreach (var shards in new[] { 1, 2, 3, 4, 8, 16 })
        {
            var random = new Random(7);
            var parts = Enumerable.Range(0, shards).Select(s => Suite.Shard(240 / shards, 480 / shards, 100 + s, from: s * 9000)).ToArray();
            var ids = parts.SelectMany(p => HistoryRunBuilder.Build(p.Features, p.Logs, Suite.Name, null, DateTimeOffset.UnixEpoch, new HistoryBuildOptions()).Roster.Ids).ToArray();
            if (ids.Distinct().Count() != 240) throw new InvalidOperationException("the shards must hold 240 scenarios of their own");
            var hashes = new List<string>();
            for (var run = 0; run < 60; run++)
            {
                var named = parts.Select(p => (Path: random.NextInt64().ToString("x8"), Part: p)).OrderBy(p => p.Path, StringComparer.Ordinal);
                var fragments = named.Select(p =>
                {
                    var built = HistoryRunBuilder.Build(p.Part.Features, p.Part.Logs, Suite.Name, Suite.Ci, DateTimeOffset.UnixEpoch, new HistoryBuildOptions(), $"gh:{run}:1");
                    return new HistoryFragment(1, built.Roster, built.Run, built.Shapes);
                }).ToArray();
                hashes.Add(HistoryFold.Fold(fragments).Single().Roster.Hash);
            }
            Console.WriteLine($"{shards,2} shards: {hashes.Distinct().Count(),2} rosters written in 60 runs of one unchanged suite");
        }
    }
}

static class Building
{
    // What the end of a run pays: the run's calls read once, then a line for each under the current rule and under every kept
    // one, as HistoryRunBuilder makes them; and the same with each statement's head templated once for all of them.
    public static void Time(int rounds)
    {
        var (features, logs) = Suite.Shard(2436, 59078, 2);
        long Build(bool bridges)
        {
            var one = Stopwatch.StartNew();
            HistoryRunBuilder.Build(features, logs, Suite.Name, Suite.Ci, DateTimeOffset.UnixEpoch, new HistoryBuildOptions { Bridges = bridges });
            return one.ElapsedMilliseconds;
        }
        if (rounds > 0)
        {
            // The first build of a process, which is the one a test run makes, and then the two in turn once the code is compiled.
            Console.WriteLine($"{logs.Length / 2:N0} calls, the first build of the process, bridged to the {InteractionShape.KeptVersions.Count - 1} earlier rules: {Build(true):N0} ms");
            var timed = Enumerable.Range(0, rounds).Select(_ => (Alone: Build(false), Bridged: Build(true))).ToArray();
            Console.WriteLine($"then, in rounds: under the current rule alone {string.Join(", ", timed.Select(r => r.Alone.ToString("N0")))} ms; bridged {string.Join(", ", timed.Select(r => r.Bridged.ToString("N0")))} ms");
        }
        var watch = Stopwatch.StartNew();

        watch.Restart();
        var raw = logs.GroupBy(l => l.TestId).Select(g => InteractionShape.RawCalls(g)).ToArray();
        var read = watch.ElapsedMilliseconds;
        watch.Restart();
        var now = InteractionShape.KeptVersions.Select(v => raw.SelectMany(r => InteractionShape.Calls(r, null, v)).Select(c => c.ToString()).ToArray()).ToArray();
        var each = watch.ElapsedMilliseconds;
        watch.Restart();
        var heads = new Dictionary<string, string>(StringComparer.Ordinal);
        var once = InteractionShape.KeptVersions.Select(v => raw.SelectMany(r => r).Select(c => Line(c, v, heads)).ToArray()).ToArray();
        var shared = watch.ElapsedMilliseconds;
        var same = now.Zip(once).All(p => p.First.SequenceEqual(p.Second));
        // Rules 8 to 11 differ from 12 only at a call that carries a mark for them (InteractionShape.Calls): with none in the run
        // their bridge is empty and nothing need be templated to know it.
        var marked = raw.SelectMany(r => r).Any(c => c.Absent8 || c.Absent9 || c.Absent10 || c.Absent11 || c.Unanswered8 || c.Unanswered9 || c.Unanswered10 || c.Unanswered11
            || c.Status11 is not null || (c.Method8 ?? c.Method9 ?? c.Method10 ?? c.Path8 ?? c.Path9 ?? c.Path10) is not null);
        watch.Restart();
        heads.Clear();
        foreach (var v in new[] { 6, 7, 12 }) _ = raw.SelectMany(r => r).Select(c => Line(c, v, heads)).ToArray();
        Console.WriteLine($"a call of this run marked for rules 8 to 11: {marked}; the lines of the 3 rules left, heads once: {watch.ElapsedMilliseconds:N0} ms");
        Console.WriteLine($"of which reading the calls {read:N0} ms; the {now.Length} rules' lines {each:N0} ms as made today, {shared:N0} ms with each head templated once, the same lines: {same}");
    }

    // InteractionShape.Calls for a call none of whose earlier forms differs, as this suite's are, with the head from the cache.
    private static string Line(HistoryRawCall call, int version, Dictionary<string, string> heads)
    {
        var path = InteractionShape.Template(version >= 8 ? call.Path : call.Path7 ?? call.Path, null, rawBytes: version >= 8);
        if (call.Head is { } head)
        {
            if (!heads.TryGetValue(head, out var templated)) heads[head] = templated = InteractionShape.StatementHead(head, null);
            path += " " + templated;
        }
        return $"{call.Caller}>{call.Service} {call.Method} {path} {call.Status ?? "-"}";
    }
}

static class Cut
{
    public static void Show()
    {
        string Line(string body)
        {
            var log = new RequestResponseLog("t", "a", "Write", body, new Uri("disk://disk/w"), [], "Disk", "Api", RequestResponseType.Request, Guid.NewGuid(), Guid.NewGuid(), false,
                DependencyCategory: DependencyCategories.Database);
            return InteractionShape.Calls([log]).Single().ToString();
        }
        string Body(string text) => "{\"path\":\"a.txt\",\"text\":\"" + text + "\"}";
        var shortOne = Line(Body(string.Concat(Enumerable.Repeat("alpha ", 20))));
        var shortTwo = Line(Body(string.Concat(Enumerable.Repeat("bravo ", 25))));
        var longOne = Line(Body(string.Concat(Enumerable.Repeat("alpha ", 500))));
        var longTwo = Line(Body(string.Concat(Enumerable.Repeat("bravo ", 500))));
        Console.WriteLine("a value under the 2,000 character cut: " + shortOne);
        Console.WriteLine($"  another value there gives the same line: {shortOne == shortTwo}");
        Console.WriteLine("a value past it:                       " + longOne);
        Console.WriteLine($"  another value there gives the same line: {longOne == longTwo}");
        string Sql(string text) => Line($"INSERT INTO notes (id, body) VALUES (7, '{text}')");
        Console.WriteLine("an SQL literal on one line:            " + Sql("alpha one, alpha two"));
        Console.WriteLine("an SQL literal over two lines:         " + Sql("alpha one,\n alpha two"));
        Console.WriteLine($"  another value there gives the same line: {Sql("alpha one,\n alpha two") == Sql("bravo one,\n bravo two")}");
    }
}

static class Ledgers
{
    /// <summary>
    /// 181 runs over 37 days, from 900 scenarios to 4,987, 107 rosters, as the issue's ledger: names, features and sources of
    /// its roster line's size, 1,061 distinct call sets in 4,987, and a shapes line on most runs.
    /// </summary>
    public static void Grow(string file)
    {
        const int runs = 181, last = 4987, first = 900, rosters = 107;
        var random = new Random(11);
        // The scenarios, each of a feature. A feature's scenarios stay together, so new ones land in the middle of the roster.
        var entries = new List<(int Feature, int N)>();
        var perFeature = new Dictionary<int, int>();
        void Add()
        {
            var feature = random.Next(560);
            var n = perFeature[feature] = perFeature.GetValueOrDefault(feature) + 1;
            entries.Add((feature, n));
        }
        while (entries.Count < first) Add();

        // Call sets: distinct ones drawn from the 492 call lines, shared by the scenarios of a feature about four to one.
        var lines = Enumerable.Range(0, 492).Select(i => $"Document Service>Disk Write /kind{(char)('a' + i % 26)}{(char)('a' + i / 26)}/op {{\"path\":\"{{v}}\",\"t\":\"{{v}}\"}} 200").ToArray();
        int[] SetOf((int Feature, int N) s)
        {
            var own = new Random(s.Feature * 7919 + s.N / 4);
            return Enumerable.Range(0, 7 + own.Next(17)).Select(_ => own.Next(lines.Length)).Distinct().Order().ToArray();
        }

        using var writer = new StreamWriter(file, false, new UTF8Encoding(false)) { NewLine = "\n" };
        writer.WriteLine(HistoryJson.HeaderLine("5.28.2"));
        var written = new HashSet<string>(StringComparer.Ordinal);
        var changesAt = Enumerable.Range(1, runs - 1).OrderBy(_ => random.Next()).Take(rosters - 1).ToHashSet();
        var start = new DateTimeOffset(2026, 11, 2, 8, 0, 0, TimeSpan.Zero);
        var counts = new Dictionary<string, (int Lines, long Bytes)>();
        void Write(string kind, string line)
        {
            writer.WriteLine(line);
            var c = counts.GetValueOrDefault(kind);
            counts[kind] = (c.Lines + 1, c.Bytes + Encoding.UTF8.GetByteCount(line) + 1);
        }

        int lastRoster = 0, lastRun = 0, lastSets = 0;
        for (var r = 0; r < runs; r++)
        {
            if (changesAt.Contains(r))
            {
                var target = first + (int)((last - first) * Math.Pow((double)changesAt.Count(c => c <= r) / changesAt.Count, 2.1));
                while (entries.Count < target) Add();
            }
            var ordered = entries.OrderBy(e => e.Feature).ThenBy(e => e.N).ToArray();
            var roster = HistoryRoster.Create(Suite.Name, ordered.Select(e => new HistoryRosterEntry(
                InteractionShape.Hash8($"{e.Feature}/{e.N}") + InteractionShape.Hash8($"{e.N}/{e.Feature}"),
                $"A document moved between two folders keeps its history, case {e.N}",
                $"Area {e.Feature:000} keeps its documents in step",
                $"Features/Documents/Area{e.Feature:000}/KeepsInStep.feature:{12 + e.N * 14}")).ToArray());
            // One scenario in a hundred makes one call more or fewer than it did, so most runs have a shapes list of their own.
            var sets = ordered.Select(e => random.Next(100) == 0 ? SetOf(e).Skip(1).ToArray() : SetOf(e)).ToArray();
            var used = sets.SelectMany(s => s).Append(r % 7 == 0 ? 0 : r % lines.Length).Distinct().Order().ToArray();
            var shapes = HistoryShapes.Create(used.Select(i => lines[i]).Append($"Document Service>Disk Write /only/run{(char)('a' + r % 26)}{(char)('a' + r / 26)} 200"));
            var index = shapes.Calls.Select((line, i) => (line, i)).ToDictionary(p => p.line, p => p.i);
            var callSets = sets.Select(s => (IReadOnlyList<int>)s.Select(i => index[lines[i]]).Order().ToArray()).ToArray();
            var run = new HistoryRun
            {
                Id = $"gh:{18000000000 + r}:1", Suite = Suite.Name, Partial = false, At = start.AddHours(r * 37 * 24.0 / runs), Branch = "main",
                Commit = Convert.ToHexString(Guid.NewGuid().ToByteArray()).ToLowerInvariant() + "00000000", Provider = "GitHubActions", Url = "https://github.com/example/example/actions/runs/1",
                Shards = 1, RosterHash = roster.Hash, Results = new string('P', roster.Count), Attempts = new string('-', roster.Count),
                Durations = ordered.Select(_ => (int?)random.Next(20, 4000)).ToArray(), Calls = callSets.Select(s => s.Count + 5).ToArray(),
                ShapeSet = callSets.Select(s => InteractionShape.Hash8(string.Join("\n", s.Select(i => shapes.Calls[i])))).ToArray(),
                ShapeOrdered = callSets.Select((s, i) => InteractionShape.Hash8(i % 5 == 0 ? $"{r}/{i}" : string.Join(",", s))).ToArray(),
                ShapeVersion = 12, ShapesHash = shapes.Hash, CallSets = callSets, Errors = new string?[roster.Count],
                Deps = ["Document Service>Disk", "Document Service>Git Server"], Generator = "5.35.2"
            };
            if (written.Add(roster.Hash)) Write("roster", HistoryJson.RosterLine(roster));
            if (written.Add(shapes.Hash)) Write("shapes", HistoryJson.ShapesLine(shapes));
            var runLine = HistoryJson.RunLine(run);
            Write("run", runLine);
            (lastRoster, lastRun, lastSets) = (Encoding.UTF8.GetByteCount(HistoryJson.RosterLine(roster)), runLine.Length, callSets.Select(s => string.Join(",", s)).Distinct().Count());
        }
        writer.Flush();
        Console.WriteLine($"the last roster line {lastRoster:N0} bytes and run line {lastRun:N0} bytes at {entries.Count:N0} scenarios; its call sets {lastSets:N0} distinct");
        foreach (var (kind, (n, bytes)) in counts.OrderByDescending(p => p.Value.Bytes))
            Console.WriteLine($"{kind,-7} {n,4} lines {bytes,12:N0} bytes, mean {bytes / n:N0}");
        Console.WriteLine($"{file}: {new FileInfo(file).Length:N0} bytes");
    }

    public static void Read(string file, int window)
    {
        var before = GC.GetTotalAllocatedBytes(true);
        var watch = Stopwatch.StartNew();
        var read = HistoryLedgerReader.Read(file, window);
        watch.Stop();
        var allocated = (GC.GetTotalAllocatedBytes(true) - before) / 1e6;
        var held = GC.GetTotalMemory(forceFullCollection: true) / 1e6;
        var ledger = read.Ledger!;
        Console.WriteLine($"{Path.GetFileName(file)}: {new FileInfo(file).Length:N0} bytes, window {window}: {watch.ElapsedMilliseconds:N0} ms, {allocated:N0} MB allocated, {held:N0} MB held after, "
            + $"peak {Process.GetCurrentProcess().PeakWorkingSet64 / 1e6:N0} MB; {ledger.Stats.LinesParsed} lines parsed, {ledger.Stats.RunsKept} runs and {ledger.Stats.RostersKept} rosters kept, "
            + $"{ledger.Suites.SelectMany(s => ledger.Runs(s)).Select(r => r.RosterHash).Distinct().Count()} of them named by a run in the window");
    }
}

/// <summary>
/// The plan's order for a run folded from two fragments or more, over what HistoryFold.Fold gives today: positions sorted by
/// feature, name and id (ordinal), an id's feature and name being its holders' least; the holders of one id, when more than
/// one fragment holds it, by what they recorded (a pass, a failure, then no verdict), and by themselves their names.
/// </summary>
static class FoldOrder
{
    private static int Rank(char result) => result switch { HistoryFormat.Passed => 0, HistoryFormat.Failed => 1, _ => 2 };

    /// <summary>The folded run in the plan's order, and where each fragment's positions went.</summary>
    public static (HistoryFoldedRun Folded, int[][] Positions) Apply(IReadOnlyList<HistoryFragment> fragments)
    {
        var folded = HistoryFold.Fold(fragments).Single();
        var starts = new int[fragments.Count];
        for (var f = 1; f < fragments.Count; f++) starts[f] = starts[f - 1] + fragments[f - 1].Roster.Count;
        if (fragments.Count == 1)
            return (folded, [Enumerable.Range(0, folded.Roster.Count).ToArray()]);

        var (roster, run, shapes) = folded;
        var holderOf = fragments.SelectMany((fragment, f) => Enumerable.Repeat(f, fragment.Roster.Count)).ToArray();
        var groups = Enumerable.Range(0, roster.Count).GroupBy(i => roster.Ids[i], StringComparer.Ordinal)
            .Select(g => (Id: g.Key, At: g.ToArray(),
                Label: g.Select(i => (roster.Features[i], roster.Names[i])).Order(Comparer<(string, string)>.Create(Compare)).First()))
            .OrderBy(g => g.Label, Comparer<(string, string)>.Create(Compare)).ThenBy(g => g.Id, StringComparer.Ordinal).ToArray();

        var cells = new List<int>();
        var entries = new List<HistoryRosterEntry>();
        foreach (var (id, at, _) in groups)
        {
            var shared = at.Select(i => holderOf[i]).Distinct().Count() > 1;
            cells.AddRange(!shared ? at : at
                .OrderBy(i => Rank(run.Results[i])).ThenBy(i => run.Results[i])
                .ThenBy(i => run.ShapeSetAt(i), StringComparer.Ordinal).ThenBy(i => run.ShapeOrderedAt(i), StringComparer.Ordinal)
                .ThenBy(i => run.CallsAt(i)).ThenBy(i => run.DurationAt(i)).ThenBy(i => run.AttemptAt(i)).ThenBy(i => run.ErrorAt(i), StringComparer.Ordinal));
            var own = at.Select(i => new HistoryRosterEntry(id, roster.Names[i], roster.Features[i], roster.Sources[i]));
            entries.AddRange(!shared ? own : own.OrderBy(e => e.Name, StringComparer.Ordinal).ThenBy(e => e.Feature, StringComparer.Ordinal).ThenBy(e => e.Source, StringComparer.Ordinal));
        }

        var ordered = HistoryRoster.Create(roster.Suite, entries);
        // The error keys are numbered as they are met, so they are numbered again in the new order.
        var keys = new Dictionary<string, string>(StringComparer.Ordinal);
        string? KeyOf(string? text) => text is null ? null : keys.TryGetValue(text, out var key) ? key : keys[text] = "e" + (keys.Count + 1);
        var errors = run.Errors is null ? null : cells.Select(i => KeyOf(run.ErrorAt(i))).ToArray();
        IReadOnlyList<T>? Moved<T>(IReadOnlyList<T>? list) => list is null ? null : cells.Select(i => list[i]).ToArray();
        var line = run with
        {
            RosterHash = ordered.Hash, Results = new string(cells.Select(i => run.Results[i]).ToArray()), Attempts = new string(cells.Select(i => run.Attempts[i]).ToArray()),
            Durations = Moved(run.Durations), Calls = Moved(run.Calls), ShapeSet = Moved(run.ShapeSet), ShapeOrdered = Moved(run.ShapeOrdered), CallSets = Moved(run.CallSets),
            Errors = errors, ErrorText = keys.ToDictionary(p => p.Value, p => p.Key),
            Bridge = run.Bridge?.ToDictionary(p => p.Key, p => p.Value with { ShapeSet = Moved(p.Value.ShapeSet), ShapeOrdered = Moved(p.Value.ShapeOrdered), CallSets = Moved(p.Value.CallSets), Calls = Moved(p.Value.Calls) })
        };
        var went = new int[roster.Count];
        for (var to = 0; to < cells.Count; to++) went[cells[to]] = to;
        return (new HistoryFoldedRun(ordered, line, shapes), fragments.Select((fragment, f) => went[starts[f]..(starts[f] + fragment.Roster.Count)]).ToArray());
    }

    private static int Compare((string Feature, string Name) a, (string Feature, string Name) b) =>
        string.CompareOrdinal(a.Feature, b.Feature) is var byFeature and not 0 ? byFeature : string.CompareOrdinal(a.Name, b.Name);
}

static class Order
{
    private static HistoryFragment Fragment(Feature[] features, RequestResponseLog[] logs, string runId)
    {
        var built = HistoryRunBuilder.Build(features, logs, Suite.Name, Suite.Ci, DateTimeOffset.UnixEpoch, new HistoryBuildOptions { Bridges = true }, runId);
        return new HistoryFragment(1, built.Roster, built.Run, built.Shapes);
    }

    private static string Lines(HistoryFoldedRun folded) =>
        HistoryJson.RosterLine(folded.Roster) + "\n" + (folded.Shapes is null ? "" : HistoryJson.ShapesLine(folded.Shapes)) + "\n" + HistoryJson.RunLine(folded.Run);

    public static void Check()
    {
        // 1. One unchanged suite, sixty runs whose artifacts sort at random: rosters, and whole lines.
        foreach (var shards in new[] { 2, 3, 4, 8, 16 })
        {
            var random = new Random(7);
            var parts = Enumerable.Range(0, shards).Select(s => Suite.Shard(240 / shards, 480 / shards, 100 + s, from: s * 9000)).Select(p => Fragment(p.Features, p.Logs, "gh:1:1")).ToArray();
            var rosters = new HashSet<string>();
            var lines = new HashSet<string>();
            for (var run = 0; run < 60; run++)
            {
                var (folded, positions) = FoldOrder.Apply([.. parts.OrderBy(_ => random.Next())]);
                rosters.Add(folded.Roster.Hash);
                lines.Add(Lines(folded));
            }
            Console.WriteLine($"{shards,2} shards in 60 random orders: {rosters.Count} roster(s), {lines.Count} distinct set(s) of lines");
        }

        // 2. One suite split another way each time: the same scenarios give the same roster whatever the split.
        var (features, logs) = Suite.Shard(240, 960, 5);
        var all = features.SelectMany(f => f.Scenarios.Select(s => (Feature: f, Scenario: s))).ToArray();
        var hashes = new HashSet<string>();
        var splits = new Random(3);
        for (var split = 0; split < 40; split++)
        {
            var into = 2 + splits.Next(6);
            var pieces = all.Select(p => (p, Shard: splits.Next(into))).GroupBy(p => p.Shard).Select(g =>
            {
                var own = g.GroupBy(p => p.p.Feature).Select(f => new Feature { DisplayName = f.Key.DisplayName, Scenarios = [.. f.Select(p => p.p.Scenario)] }).ToArray();
                var ids = own.SelectMany(f => f.Scenarios).Select(s => s.Id).ToHashSet();
                return Fragment(own, [.. logs.Where(l => ids.Contains(l.TestId))], "gh:1:1");
            }).ToArray();
            hashes.Add(FoldOrder.Apply(pieces).Folded.Roster.Hash);
        }
        Console.WriteLine($"one suite of 240 scenarios split 40 ways into 2 to 7 shards: {hashes.Count} roster(s)");

        // 3. Where each position went: every cell of every fragment is found at the position the fold names.
        var shardsOf = Enumerable.Range(0, 3).Select(s => Suite.Shard(60, 240, 40 + s, from: s * 30)).Select(p => Fragment(p.Features, p.Logs, "gh:1:1")).ToArray();
        var (merged, went) = FoldOrder.Apply(shardsOf);
        var wrong = 0;
        for (var f = 0; f < shardsOf.Length; f++)
            for (var i = 0; i < shardsOf[f].Roster.Count; i++)
                if (merged.Roster.Ids[went[f][i]] != shardsOf[f].Roster.Ids[i] || merged.Run.ShapeSetAt(went[f][i]) != shardsOf[f].Run.ShapeSetAt(i)
                    || merged.Run.DurationAt(went[f][i]) != shardsOf[f].Run.DurationAt(i) || merged.Run.ResultAt(went[f][i]) != shardsOf[f].Run.ResultAt(i))
                    wrong++;
        Console.WriteLine($"three shards sharing scenarios, {merged.Roster.Count} positions, {merged.Roster.Slots.Count(s => s > 0)} of them a second holder: {wrong} cell(s) not where the fold says; "
            + $"every position used once: {went.SelectMany(w => w).Order().SequenceEqual(Enumerable.Range(0, merged.Roster.Count))}");

        // 4. The matrix of #231's message: L and W hold X and Y. Run 1 is FP and PF; in run 2 X fails on W as well.
        foreach (var (name, fold) in new (string, Func<HistoryFragment[], HistoryFoldedRun>)[]
                 {
                     ("today, W's artifact sorting first in run 2", f => HistoryFold.Fold(f).Single()),
                     ("the plan's order", f => FoldOrder.Apply(f).Folded)
                 })
        {
            var one = fold([Leg("FP", "gh:1:1", 100), Leg("PF", "gh:1:1", 300)]);
            var two = fold([Leg("FF", "gh:2:1", 300), Leg("FP", "gh:2:1", 100)]);
            var ledger = HistoryLedgerReader.Parse(string.Join('\n', HistoryJson.HeaderLine("5.35.2"), HistoryJson.RosterLine(one.Roster), HistoryJson.RunLine(one.Run with { Partial = false, CallSets = null, ShapesHash = null })) + "\n", 50).Ledger!;
            var verdicts = HistoryAnalyzer.Analyse(ledger, two.Roster, two.Run with { Partial = false }, new HistoryAnalysisOptions());
            Console.WriteLine($"a matrix of two legs, {name}: " + string.Join("; ", verdicts.Scenarios.Select(s => $"{s.Name} slot {s.Slot} {HistoryVerdictNames.Name(s.Primary)}")));
        }
    }

    private static HistoryFragment Leg(string results, string runId, int ms)
    {
        var features = new[] { new Feature { DisplayName = "Orders", Scenarios = [.. "XY".Select((name, i) => new Scenario
        {
            Id = $"{runId}{name}{ms}", DisplayName = name.ToString(), Result = results[i] == 'P' ? ExecutionResult.Passed : ExecutionResult.Failed, Duration = TimeSpan.FromMilliseconds(ms),
            ErrorMessage = results[i] == 'P' ? null : "expected 1"
        })] } };
        return Fragment(features, [], runId);
    }
}

static class Readings
{
    /// <summary>
    /// The last runs (three unless told) of every stream of every suite, each read against the runs before it as query history reads a
    /// ledger line: every scenario's verdicts, evidence and series, the absent ones and the run's own counts.
    /// </summary>
    public static void Dump(string file, string outFile, int last)
    {
        var ledger = HistoryLedgerReader.Read(file, 0).Ledger!;
        var lines = new List<string>();
        foreach (var suite in ledger.Suites)
            foreach (var stream in ledger.Runs(suite).Select(r => r.Stream).Distinct())
                foreach (var run in ledger.Runs(suite, stream).TakeLast(last))
                {
                    var roster = ledger.Roster(run.RosterHash)!;
                    var v = HistoryAnalyzer.Analyse(ledger, roster, run, new HistoryAnalysisOptions { Branch = stream }, shapes: run.ShapesHash is { } hash ? ledger.Shapes(hash) : null);
                    lines.Add($"{suite}|{run.Id}|{HistorySummary.Line(v)}|partial {v.Partial}|new deps {string.Join(",", v.NewDependencies)}|full {v.PreviousFullCount}");
                    foreach (var s in v.Scenarios)
                        lines.Add($"{suite}|{run.Id}|{s.StableId}/{s.Slot}|{s.Feature}|{s.Name}|{HistoryVerdictNames.Name(s.Primary)}|{string.Join(",", s.Verdicts.Order())}|{s.Series}|{s.RunsSeen},{s.Failures},{s.Flips},{s.FlipRate:0.000},{s.FailingEpisodes},{s.DurationP95},{s.PreviousCalls},{s.Calls}|{s.Evidence}");
                    foreach (var a in v.Absent)
                        lines.Add($"{suite}|{run.Id}|absent {a.StableId}|{a.Feature}|{a.Name}");
                }
        File.WriteAllLines(outFile, lines);
        Console.WriteLine($"{Path.GetFileName(file)}: {lines.Count:N0} lines of readings");
    }
}

/// <summary>
/// The plan's limit on a ledger's size, as record would hold it: one read that takes from each line what says who it belongs
/// to and what it names, a choice of the runs to drop, and a copy of the lines that stay, byte for byte and in their order.
/// Dropped, only as many as the limit asks: runs past the window of their branch, oldest first; then branches longest without a
/// run; then the oldest runs of whichever branch holds the most.
/// </summary>
static class Bound
{
    /// <summary>A line, or an entry of a scenarios or sets line: what it weighs, what it names, and how many that stay name it.</summary>
    private sealed class Node
    {
        public long At;
        public int Weight;
        public string Kind = "", Suite = "", Stream = "";
        public readonly List<string> Names = [];
        public readonly List<(string Name, Node Entry)> Entries = [];
        public Node? Line;
        public int Uses, Living;
        public bool Dropped;
    }

    public static void Run(string file, string outFile, double megabytes, int window, string? keep)
    {
        var before = GC.GetTotalAllocatedBytes(true);
        var watch = Stopwatch.StartNew();
        var limit = (long)(megabytes * 1048576);
        var lines = new List<Node>();
        // The last line of a hash, and the last entry of a key, is the one a reader takes.
        var named = new Dictionary<string, Node>(StringComparer.Ordinal);
        ForEachLine(file, (at, bytes) => lines.Add(Read(at, bytes, named)));
        var indexed = watch.ElapsedMilliseconds;

        var runs = lines.Where(l => l.Kind == "run").ToList();
        void Hold(Node node)
        {
            foreach (var name in node.Names)
                if (named.TryGetValue(name, out var other) && other.Uses++ == 0) Hold(other);
        }
        foreach (var run in runs) { run.Uses = 1; Hold(run); }
        long size = 0;
        foreach (var line in lines)
        {
            line.Living = line.Entries.Count(e => e.Entry.Uses > 0);
            line.Dropped = line.Entries.Count > 0 ? line.Living == 0 : line.Kind is "roster" or "shapes" && line.Uses == 0;
            if (!line.Dropped) size += line.Weight - line.Entries.Where(e => e.Entry.Uses == 0).Sum(e => e.Entry.Weight);
        }
        var whole = size;
        void Drop(Node node)
        {
            if (node.Line is { } line)
            {
                // An entry goes on its own; what is left of its line goes with the last of them.
                size -= node.Weight;
                if (--line.Living == 0) { line.Dropped = true; size -= line.Weight - line.Entries.Sum(e => e.Entry.Weight); }
            }
            else
            {
                node.Dropped = true;
                size -= node.Weight;
            }
            foreach (var name in node.Names)
                if (named.TryGetValue(name, out var other) && --other.Uses == 0) Drop(other);
        }

        var place = lines.Select((l, i) => (l, i)).ToDictionary(p => p.l, p => p.i);
        var streams = runs.GroupBy(r => (r.Suite, r.Stream)).ToDictionary(g => g.Key, g => g.ToList());
        var past = streams.Values.SelectMany(s => s.SkipLast(window)).OrderBy(r => place[r]).ToList();
        int pastDropped = 0, idleDropped = 0, windowDropped = 0;
        foreach (var run in past)
        {
            if (size <= limit) break;
            Drop(run);
            pastDropped++;
        }
        // A branch goes whole, in every suite: the longest since any suite of it was recorded first. Never the one just recorded,
        // nor the branch named, nor the one any suite has most runs of (of two with as many, the one that ran last): a finished
        // release branch and a live trunk both stand at the window once it has been cut to.
        var trunks = runs.GroupBy(r => r.Suite).Select(s => s.GroupBy(r => r.Stream).OrderByDescending(b => Math.Min(b.Count(), window)).ThenByDescending(b => b.Max(r => place[r])).First().Key).ToHashSet();
        if (keep is not null) trunks.Add(keep);
        if (runs.Count > 0) trunks.Add(runs[^1].Stream);
        foreach (var branch in runs.GroupBy(r => r.Stream).Where(b => !trunks.Contains(b.Key)).OrderBy(b => b.Max(r => place[r])))
        {
            if (size <= limit) break;
            foreach (var run in branch.Where(r => !r.Dropped)) { Drop(run); idleDropped++; }
        }
        // Then the oldest run of the suite and branch whose runs weigh the most: a small suite's runs free next to nothing.
        var left = streams.Select(s => (s.Key, Runs: new Queue<Node>(s.Value.Where(r => !r.Dropped)))).Where(q => q.Runs.Count > 1).ToList();
        var weights = left.ToDictionary(q => q.Key, q => q.Runs.Sum(r => (long)r.Weight));
        while (size > limit && left.Where(q => q.Runs.Count > 1).MaxBy(q => weights[q.Key]) is { Runs: not null } most)
        {
            var run = most.Runs.Dequeue();
            weights[most.Key] -= run.Weight;
            Drop(run);
            windowDropped++;
        }
        var chosen = watch.ElapsedMilliseconds;

        var temporary = outFile + ".tmp";
        using (var source = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1 << 20))
        using (var target = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20))
        {
            foreach (var line in lines.Where(l => !l.Dropped))
            {
                var bytes = new byte[line.Weight];
                source.Seek(line.At, SeekOrigin.Begin);
                source.ReadExactly(bytes, 0, line.Weight - 1);
                bytes[^1] = (byte)'\n';
                target.Write(line.Living == line.Entries.Count ? bytes : Without(bytes, line));
            }
            target.Flush(true);
        }
        File.Move(temporary, outFile, overwrite: true);
        Console.WriteLine($"{Path.GetFileName(file)}: {new FileInfo(file).Length:N0} bytes, {runs.Count:N0} runs in {streams.Count} streams, held to {megabytes} MB at a window of {window}: "
            + $"{new FileInfo(outFile).Length:N0} bytes (counted {size:N0}), {runs.Count(r => !r.Dropped):N0} runs left (dropped {pastDropped:N0} past the window, {idleDropped:N0} of idle branches, {windowDropped:N0} inside the window; {whole - size:N0} bytes)"
            + (windowDropped > 0 ? "; shortest windows now " + string.Join(", ", streams.Values.Select(s => s.Count(r => !r.Dropped)).Where(n => n > 0).GroupBy(n => n).OrderBy(g => g.Key).Take(4).Select(g => $"{g.Key} in {g.Count()}")) : "")
            + $" in {watch.ElapsedMilliseconds:N0} ms (read {indexed:N0}, chosen {chosen - indexed:N0}), {(GC.GetTotalAllocatedBytes(true) - before) / 1e6:N0} MB allocated, peak {Process.GetCurrentProcess().PeakWorkingSet64 / 1e6:N0} MB");
    }

    /// <summary>A scenarios or sets line without the entries nothing uses, the rest as it was.</summary>
    private static byte[] Without(byte[] bytes, Node line)
    {
        using var document = JsonDocument.Parse(bytes);
        var dead = line.Entries.Where(e => e.Entry.Uses == 0).Select(e => e.Name).ToHashSet(StringComparer.Ordinal);
        var buffer = new System.Buffers.ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            foreach (var member in document.RootElement.EnumerateObject())
            {
                if (member.Value.ValueKind == JsonValueKind.Object)
                {
                    var entries = member.Value.EnumerateObject().Where(e => !dead.Contains(member.Name + e.Name)).ToArray();
                    if (entries.Length == 0) continue;
                    writer.WriteStartObject(member.Name);
                    foreach (var entry in entries) entry.WriteTo(writer);
                    writer.WriteEndObject();
                }
                else if (member.Value.ValueKind == JsonValueKind.Array)
                {
                    var ids = document.RootElement.GetProperty("ids").EnumerateArray().Select(i => "ids" + i.GetString()).ToArray();
                    writer.WriteStartArray(member.Name);
                    foreach (var (value, i) in member.Value.EnumerateArray().Select((v, i) => (v, i)))
                        if (!dead.Contains(ids[i])) value.WriteTo(writer);
                    writer.WriteEndArray();
                }
                else member.WriteTo(writer);
            }
            writer.WriteEndObject();
        }
        return [.. buffer.WrittenSpan, (byte)'\n'];
    }

    public delegate void OnLine(long at, ReadOnlySpan<byte> bytes);

    public static void ForEachLine(string file, OnLine on)
    {
        using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1);
        var buffer = new byte[1 << 20];
        int start = 0, end = 0;
        long at = 0;
        while (true)
        {
            var newline = buffer.AsSpan(start, end - start).IndexOf((byte)'\n');
            if (newline >= 0)
            {
                if (newline > 0) on(at, buffer.AsSpan(start, newline));
                start += newline + 1;
                at += newline + 1;
                continue;
            }
            if (start > 0) { buffer.AsSpan(start, end - start).CopyTo(buffer); end -= start; start = 0; }
            if (end == buffer.Length) Array.Resize(ref buffer, buffer.Length * 2);
            var read = stream.Read(buffer, end, buffer.Length - end);
            if (read == 0) { if (end > 0) on(at, buffer.AsSpan(0, end)); return; }
            end += read;
        }
    }

    private static Node Read(long at, ReadOnlySpan<byte> bytes, Dictionary<string, Node> named)
    {
        var line = new Node { At = at, Weight = bytes.Length + 1 };
        var reader = new Utf8JsonReader(bytes);
        reader.Read();
        List<Node>? scenarios = null;
        void Prints(ref Utf8JsonReader r, Node into)
        {
            // Each distinct fingerprint once: a scenario's calls are one entry however many scenarios made them.
            var seen = new HashSet<string>(StringComparer.Ordinal);
            while (r.Read() && r.TokenType == JsonTokenType.String)
                if (r.GetString() is { Length: > 0 } print && seen.Add(print)) into.Names.Add("sets" + print);
        }
        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
        {
            var name = reader.GetString()!;
            reader.Read();
            switch (name)
            {
                case "t": line.Kind = reader.GetString()!; break;
                case "hash": named[reader.GetString()!] = line; break;
                case "suite": line.Suite = reader.GetString() ?? ""; break;
                case "branch": line.Stream = reader.GetString() is { Length: > 0 } branch ? branch : "local"; break;
                case "roster" or "shapes": line.Names.Add(reader.GetString()!); break;
                case "shapeSet": Prints(ref reader, line); break;
                case "ids" when line.Kind == "roster":
                    while (reader.Read() && reader.TokenType == JsonTokenType.String) line.Names.Add("ids" + reader.GetString());
                    break;
                case "bridge":
                    // {rule: {"set": [...], "shapes": hash, ...}}
                    var depth = reader.CurrentDepth;
                    while (reader.Read() && reader.CurrentDepth > depth)
                        if (reader.TokenType == JsonTokenType.PropertyName && reader.CurrentDepth == depth + 2)
                        {
                            var (shapes, set) = (reader.ValueTextEquals("shapes"u8), reader.ValueTextEquals("set"u8));
                            reader.Read();
                            if (shapes) line.Names.Add(reader.GetString()!);
                            else if (set) Prints(ref reader, line);
                            else reader.Skip();
                        }
                    break;
                case "calls" or "sets" when line.Kind == "sets":
                    while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
                    {
                        var from = (int)reader.TokenStartIndex;
                        var entry = new Node { Kind = "entry", Line = line };
                        var key = reader.GetString()!;
                        reader.Read();
                        if (name == "sets")
                            while (reader.Read() && reader.TokenType == JsonTokenType.String) entry.Names.Add("calls" + reader.GetString());
                        entry.Weight = (int)reader.BytesConsumed - from + 1;
                        line.Entries.Add((name + key, entry));
                        named[name + key] = entry;
                    }
                    break;
                case "ids" or "names" or "features" or "sources" when line.Kind == "scenarios":
                    scenarios ??= [];
                    for (var i = 0; reader.Read() && reader.TokenType != JsonTokenType.EndArray; i++)
                    {
                        if (name == "ids")
                        {
                            var entry = new Node { Kind = "entry", Line = line };
                            scenarios.Add(entry);
                            line.Entries.Add(("ids" + reader.GetString(), entry));
                            named["ids" + reader.GetString()] = entry;
                        }
                        scenarios[i].Weight += (int)(reader.BytesConsumed - reader.TokenStartIndex) + 1;
                    }
                    break;
                default: reader.Skip(); break;
            }
        }
        return line;
    }

}

static class Replacing
{
    /// <summary>
    /// Today a rewrite empties the ledger and writes it again, so a process killed between the two leaves nothing. A new file
    /// moved over the old one has no such moment, if the writer can still keep others out while it does it.
    /// </summary>
    public static void Check(string dir)
    {
        Directory.CreateDirectory(dir);
        Console.WriteLine(System.Runtime.InteropServices.RuntimeInformation.OSDescription);
        foreach (var share in new[] { FileShare.None, FileShare.Delete })
        {
            var path = Path.Combine(dir, "history.jsonl");
            File.WriteAllText(path, "old\n");
            File.WriteAllText(path + ".new", "new\n");
            string others, moved;
            Task<string> waiting;
            using (var held = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, share))
            {
                others = Try(() => { using var other = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None); return "let in"; });
                // Another writer, retrying as HistoryLock does, which appends once it is let in.
                var started = new ManualResetEventSlim();
                waiting = Task.Run(() => HistoryLock.Retry(new HistoryLockBudget(400, 5), () =>
                {
                    started.Set();
                    using var writer = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
                    writer.Seek(0, SeekOrigin.End);
                    writer.Write("appended\n"u8);
                    return "appended";
                }));
                started.Wait();
                Thread.Sleep(30);
                moved = Try(() => { File.Move(path + ".new", path, overwrite: true); return "moved over it"; });
            }
            var then = Try(() => waiting.GetAwaiter().GetResult());
            Console.WriteLine($"  held with FileShare.{share}: another writer is {others}; the new file is {moved}; the waiting writer then {then}; the file holds {string.Join(" + ", File.ReadAllLines(path))}");
            File.Delete(path + ".new");
        }
    }

    private static string Try(Func<string> act)
    {
        try { return act(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return $"refused ({e.GetType().Name})"; }
    }
}

static class Legs
{
    /// <summary>
    /// 300 scenarios on two legs for 60 runs: a third fail now and then on one leg or both, a tenth break on one leg and stay
    /// broken, the rest pass. Each run is read against the ones before it under three orders of a scenario's two holders, and
    /// compared with what each leg's own history says.
    /// </summary>
    public static void Check()
    {
        const int scenarios = 300, runs = 60;
        var random = new Random(17);
        var flaky = Enumerable.Range(0, scenarios).Select(s => s % 3 == 0 ? new[] { random.NextDouble() * 0.25, random.Next(2) * random.NextDouble() * 0.25 } : [0.0, 0.0]).ToArray();
        var breaks = Enumerable.Range(0, scenarios).Select(s => s % 10 == 1 ? (Leg: random.Next(2), From: random.Next(5, runs)) : (Leg: -1, From: runs)).ToArray();
        var results = Enumerable.Range(0, runs).Select(r => Enumerable.Range(0, scenarios).Select(s => new string([.. Enumerable.Range(0, 2).Select(l =>
            breaks[s].Leg == l && r >= breaks[s].From || random.NextDouble() < flaky[s][l] ? 'F' : 'P')])).ToArray()).ToArray();
        var truth = Read(results);
        foreach (var (name, order) in new (string, Func<string, string>)[]
                 {
                     ("by leg", cells => cells),
                     ("by content, a pass first", cells => string.Concat(cells.OrderBy(c => c == 'P' ? 0 : 1))),
                     ("by where the artifacts sorted, at random", cells => random.Next(2) == 0 ? cells : new string([cells[1], cells[0]]))
                 })
        {
            // A run's shards sort one way for the whole run; the random order is drawn once a run.
            var folded = results.Select(run => name.Contains("random") ? (random.Next(2) == 0 ? run : run.Select(c => new string([c[1], c[0]])).ToArray()) : run.Select(order).ToArray()).ToArray();
            var read = Read(folded);
            int broke = 0, trueBroke = 0, said = 0, flakyTrue = 0, flakySaid = 0;
            for (var i = 0; i < truth.Count; i++)
            {
                // What the pair of holders reads, whichever slot says it.
                int Count(List<HistoryVerdictKind[]> of, HistoryVerdictKind kind) => of[i].Count(k => k == kind);
                trueBroke += Count(truth, HistoryVerdictKind.Broke);
                broke += Count(read, HistoryVerdictKind.Broke);
                said += Math.Min(Count(truth, HistoryVerdictKind.Broke), Count(read, HistoryVerdictKind.Broke));
                flakyTrue += Count(truth, HistoryVerdictKind.Flaky) > 0 ? 1 : 0;
                flakySaid += Count(truth, HistoryVerdictKind.Flaky) > 0 && Count(read, HistoryVerdictKind.Flaky) > 0 ? 1 : 0;
            }
            Console.WriteLine($"{name,-42} {broke,5} broke said, {said,5} of the {trueBroke} true ones among them, {broke - said,5} false; flaky seen for {flakySaid,5} of {flakyTrue} flaky scenario readings");
            Console.WriteLine($"{"",-42} each leg's own report against the folded runs: " + string.Join("; ", Enumerable.Range(0, 2).Select(leg => OwnReport(results, folded, leg))));
        }
    }

    // What a leg's own report reads, its scenarios each at their first position, against the ledger's folded runs; and against
    // that leg's own runs, which is the truth.
    private static string OwnReport(string[][] results, string[][] folded, int leg)
    {
        static string Id(int s) => InteractionShape.Hash8($"{s}") + InteractionShape.Hash8($"{s}.");
        var one = HistoryRoster.Create("s", Enumerable.Range(0, results[0].Length).Select(s => new HistoryRosterEntry(Id(s), $"{s}", "f", null)).ToArray());
        var two = HistoryRoster.Create("s", Enumerable.Range(0, results[0].Length).SelectMany(s => Enumerable.Range(0, 2).Select(_ => new HistoryRosterEntry(Id(s), $"{s}", "f", null))).ToArray());
        HistoryRun Line(int r, HistoryRoster roster, string cells) => new()
        {
            Id = $"gh:{r}:1", Suite = "s", Partial = false, At = DateTimeOffset.UnixEpoch.AddHours(r), Branch = "main", Commit = null, Provider = null, Url = null, Shards = 1, RosterHash = roster.Hash, Results = cells, Attempts = ""
        };
        HistoryLedger Ledger(HistoryRoster roster, Func<int, string> cells) => HistoryLedgerReader.Parse(string.Join('\n',
            new[] { HistoryJson.HeaderLine("5.35.2"), HistoryJson.RosterLine(roster) }.Concat(Enumerable.Range(0, results.Length).Select(r => HistoryJson.RunLine(Line(r, roster, cells(r)))))) + "\n", 0).Ledger!;
        string Own(int r) => new([.. results[r].Select(c => c[leg])]);
        var truth = Ledger(one, Own);
        var held = Ledger(two, r => string.Concat(folded[r]));
        int said = 0, right = 0, real = 0, absent = 0;
        for (var r = 20; r < results.Length; r++)
        {
            var run = Line(r, one, Own(r));
            var a = HistoryAnalyzer.Analyse(truth, one, run, new HistoryAnalysisOptions()).Scenarios;
            var read = HistoryAnalyzer.Analyse(held, one, run, new HistoryAnalysisOptions());
            var b = read.Scenarios;
            absent = read.Absent.Count;
            for (var s = 0; s < a.Count; s++)
            {
                var (was, now) = (a[s].Has(HistoryVerdictKind.Broke), b[s].Has(HistoryVerdictKind.Broke));
                real += was ? 1 : 0;
                said += now ? 1 : 0;
                right += was && now ? 1 : 0;
            }
        }
        return $"leg {leg + 1} says broke {said}, {right} of the {real} true ones, {said - right} false, and {absent} scenarios absent";
    }

    private static List<HistoryVerdictKind[]> Read(string[][] runs)
    {
        var roster = HistoryRoster.Create("s", Enumerable.Range(0, runs[0].Length).SelectMany(s => Enumerable.Range(0, 2).Select(_ => new HistoryRosterEntry(InteractionShape.Hash8($"{s}") + InteractionShape.Hash8($"{s}."), $"{s}", "f", null))).ToArray());
        var lines = runs.Select((run, r) => new HistoryRun
        {
            Id = $"gh:{r}:1", Suite = "s", Partial = false, At = DateTimeOffset.UnixEpoch.AddHours(r), Branch = "main", Commit = null, Provider = null, Url = null, Shards = 2, RosterHash = roster.Hash,
            Results = string.Concat(run), Attempts = ""
        }).ToArray();
        var ledger = HistoryLedgerReader.Parse(string.Join('\n', new[] { HistoryJson.HeaderLine("5.35.2"), HistoryJson.RosterLine(roster) }.Concat(lines.Select(HistoryJson.RunLine))) + "\n", 0).Ledger!;
        return lines.Skip(20).SelectMany(line => HistoryAnalyzer.Analyse(ledger, roster, line, new HistoryAnalysisOptions()).Scenarios.Chunk(2).Select(pair => pair.Select(s => s.Primary).ToArray())).ToList();
    }
}

/// <summary>The plan's rule 13: where a statement goes on past its head, a quoted value the head leaves open is a value like any other.</summary>
static class Rule13
{
    /// <summary>The head as rule 12 reads it, with the value it leaves open closed first where the statement goes on past it.</summary>
    private static string Head(string content)
    {
        var head = InteractionShape.StatementLine(content);
        // A head that is the whole statement leaves nothing open: a quote without its fellow there is an escape, a comment or a name
        // of a dialect this does not know, and what follows it tells statements apart.
        var goesOn = head.EndsWith('\u2026') || content.AsSpan().TrimEnd().IndexOfAny('\r', '\n') >= 0;
        if (goesOn && OpenAt(head) is var (at, marker) and not (-1, _))
            head = head[..at] + marker;
        return InteractionShape.StatementHead(head, null);
    }

    // Where the quoted value the text ends inside begins, and what stands for it; -1 when it ends outside one. A document's
    // strings are double-quoted with backslash escapes. A query's literals are single-quoted, a quote inside doubled; a
    // double-quoted one is a value only where something is compared with it, and a name anywhere else. A quote in a query's
    // comment opens nothing.
    private static (int At, string Marker) OpenAt(string text)
    {
        var document = text.AsSpan().TrimStart() is ['{' or '[', ..];
        for (var i = 0; i < text.Length; i++)
        {
            if (!document && text.AsSpan(i).StartsWith("--")) return (-1, "");
            if (!document && text.AsSpan(i).StartsWith("/*"))
            {
                var end = text.IndexOf("*/", i + 2, StringComparison.Ordinal);
                if (end < 0) return (-1, "");
                i = end + 1;
                continue;
            }
            if (text[i] != '"' && (document || text[i] != '\'')) continue;
            var (quote, start) = (text[i], i);
            for (i++; i < text.Length; i++)
            {
                if (text[i] == '\\' && quote == '"') { i++; continue; }
                if (text[i] != quote) continue;
                if (quote == '\'' && i + 1 < text.Length && text[i + 1] == '\'') { i++; continue; }
                break;
            }
            if (i < text.Length) continue;
            if (document) return (start, "\"{v}\"");
            if (quote == '\'') return (start, "'{s}'");
            return Compared().IsMatch(text[..start]) ? (start, "\"{v}\"") : (-1, "");
        }
        return (-1, "");
    }

    // InteractionShape.ComparisonBeforePattern, which is private there.
    private static System.Text.RegularExpressions.Regex Compared() => new(@"(?:=|<>|!=|<|>|\bLIKE|\bIN\s*\()\s*\z", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    public static void Check()
    {
        string Long(string word) => string.Concat(Enumerable.Repeat(word + " ", 500));
        foreach (var (name, one, two) in new[]
                 {
                     ("a value past the cut", "{\"path\":\"a.txt\",\"text\":\"" + Long("alpha") + "\"}", "{\"path\":\"a.txt\",\"text\":\"" + Long("bravo") + "\"}"),
                     ("a literal over two lines", "INSERT INTO notes (id, body) VALUES (7, 'alpha one,\n alpha two')", "INSERT INTO notes (id, body) VALUES (7, 'bravo one,\n bravo two')"),
                     ("a doubled quote, then the line ends", "UPDATE t SET a = 'it''s alpha,\n more'", "UPDATE t SET a = 'it''s bravo,\n more'"),
                     ("a double-quoted value compared, over lines", "SELECT * FROM c WHERE c.name = \"alpha one,\n two\"", "SELECT * FROM c WHERE c.name = \"bravo one,\n two\""),
                     ("a quote escaped by a backslash, on one line", "SELECT * FROM t WHERE Name = 'O\\'Brien' AND Deleted = 0", "SELECT * FROM t WHERE Name = 'O\\'Brien' OR Parent = Id"),
                     ("a name with an apostrophe, on one line", "SELECT [Owner's Name], Alpha FROM t", "SELECT [Owner's Name], Bravo FROM t"),
                     ("an apostrophe in a one-line comment", "SELECT 1 -- the owner's alpha", "SELECT 1 -- the owner's bravo"),
                     ("an apostrophe in a tag before the query", "-- the owner's alpha\n\nSELECT 1", "-- the owner's bravo\n\nSELECT 1"),
                     ("a statement over lines, nothing open", "SELECT a, 'x'\nFROM alpha", "SELECT a, 'x'\nFROM bravo"),
                     ("a quoted name the cut leaves open", "SELECT " + string.Concat(Enumerable.Repeat("a, ", 662)) + "\"Alpha" + new string('x', 40) + "\" FROM t", "SELECT 1")
                 })
        {
            var (now, then) = (Head(one), InteractionShape.StatementHead(one, null));
            Console.WriteLine($"{name}: {(now == then ? "as rule 12 reads it" : "rule 12 wrote " + then)}");
            Console.WriteLine($"    {now[..Math.Min(now.Length, 100)]}   another value there gives the same line: {Head(one) == Head(two)} (rule 12: {InteractionShape.StatementHead(one, null) == InteractionShape.StatementHead(two, null)})");
        }

        var (_, logs) = Suite.Shard(2436, 59078, 2);
        var bodies = logs.Where(l => l.Type == RequestResponseType.Request).Select(l => l.Content!).Distinct().ToArray();
        var cut = bodies.Count(b => InteractionShape.StatementLine(b).EndsWith('\u2026'));
        var changed = bodies.Where(b => Head(b) != InteractionShape.StatementHead(b, null)).ToArray();
        Console.WriteLine($"{bodies.Length:N0} statements of the stand-in shard, {cut:N0} of them cut: rule 13 reads {changed.Length:N0} otherwise, {changed.Count(b => !InteractionShape.StatementLine(b).EndsWith('\u2026')):N0} of those not cut; "
            + $"{bodies.Select(b => InteractionShape.StatementHead(b, null)).Distinct().Count():N0} distinct heads under rule 12, {bodies.Select(Head).Distinct().Count():N0} under rule 13");
    }
}

/// <summary>
/// What history record does for the fragments under a folder, from one read of the ledger: whose each line is and what rule made
/// it, the last full run's roster of each suite, and the hashes there are. Aliases and raw calls are left out, as the
/// fragments it is run on have none.
/// </summary>
static class RecordOnce
{
    private sealed record RunLine(string Id, string Suite, string Stream, string Roster, bool Partial, string? Rule, long At, int Length);

    public static void Run(string file, string folder, string outFile)
    {
        var watch = Stopwatch.StartNew();
        var runs = new List<RunLine>();
        var rosters = new Dictionary<string, (long At, int Length)>(StringComparer.Ordinal);
        var shapes = new HashSet<string>(StringComparer.Ordinal);
        Bound.ForEachLine(file, (at, bytes) =>
        {
            var reader = new Utf8JsonReader(bytes);
            reader.Read();
            string? kind = null, id = null, hash = null, suite = null, branch = null, roster = null, rules = null;
            var (partial, version, shaped) = (false, (int?)null, false);
            while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
            {
                var name = reader.GetString();
                reader.Read();
                switch (name)
                {
                    case "t": kind = reader.GetString(); break;
                    case "id": id = reader.GetString(); break;
                    case "hash": hash = reader.GetString(); break;
                    case "suite": suite = reader.GetString(); break;
                    case "branch": branch = reader.GetString(); break;
                    case "roster": roster = reader.GetString(); break;
                    case "partial": partial = reader.TokenType == JsonTokenType.True; break;
                    case "shapeVersion": version = reader.GetInt32(); break;
                    case "shapeRules": rules = reader.GetString(); break;
                    case "shapeSet": shaped = true; reader.Skip(); break;
                    default: reader.Skip(); break;
                }
            }
            if (kind == "roster") rosters[hash!] = (at, bytes.Length);
            else if (kind == "shapes") shapes.Add(hash!);
            else if (kind == "run")
                runs.Add(new RunLine(id!, suite ?? "", branch is { Length: > 0 } ? branch : HistoryRun.LocalStream, roster!, partial, shaped ? HistoryBridge.RuleKey(version, rules) : null, at, bytes.Length));
        });
        var scanned = watch.ElapsedMilliseconds;

        using var source = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        HistoryLine Parse(long at, int length)
        {
            var bytes = new byte[length];
            source.Seek(at, SeekOrigin.Begin);
            source.ReadExactly(bytes);
            return HistoryJson.Parse(Encoding.UTF8.GetString(bytes));
        }

        var fragments = Directory.EnumerateFiles(folder, HistoryFormat.FragmentFileName, SearchOption.AllDirectories).Order(StringComparer.Ordinal)
            .Select(path => HistoryFragment.Parse(File.ReadAllText(path)))
            .Select(f => f.Run.Generator is null && f.Generator is { Length: > 0 } wrote ? f with { Run = f.Run with { Generator = wrote } } : f).ToArray();
        var added = new StringBuilder();
        var parsed = 0;
        foreach (var (roster, run, own) in HistoryFold.Fold(fragments).Select(f => (f.Roster, f.Run, f.Shapes)))
        {
            var stream = runs.Where(r => r.Suite == HistoryLedger.SuiteKey(run.Suite) && r.Stream == run.Stream).ToList();
            var end = stream.FindIndex(r => r.Id == run.Id);
            var window = (end < 0 ? stream : stream[..end]).TakeLast(50).ToList();
            HistoryRoster? previous = null;
            if (window.LastOrDefault(r => !r.Partial) is { } full)
            {
                previous = HistoryAnalyzer.TestsOf(Parse(rosters[full.Roster].At, rosters[full.Roster].Length).Roster, Parse(full.At, full.Length).Run);
                parsed += 2;
            }
            var line = run.Partial is null ? run with { Partial = HistoryAnalyzer.IsPartial(roster, previous, run.PartialThreshold ?? 0.10) } : run;
            if (line.Bridge is { Count: > 0 } bridge)
            {
                var rules = window.Select(r => r.Rule).OfType<string>().ToHashSet(StringComparer.Ordinal);
                var kept = bridge.Where(p => rules.Contains(p.Key)).ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
                line = line with { Bridge = kept.Count > 0 ? kept : null };
            }
            if (!rosters.TryGetValue(roster.Hash, out var held) || !Parse(held.At, held.Length).Roster!.SameNamesAs(roster))
                added.Append(HistoryJson.RosterLine(roster)).Append('\n');
            else
                parsed++;
            foreach (var list in new[] { own }.OfType<HistoryShapes>().Concat(HistoryJson.BridgeShapes(line)))
                if (shapes.Add(list.Hash)) added.Append(HistoryJson.ShapesLine(list)).Append('\n');
            added.Append(HistoryJson.RunLine(HistoryBridges.WithoutMissingShapes(line, shapes))).Append('\n');
        }
        source.Dispose();
        File.Copy(file, outFile, overwrite: true);
        File.AppendAllText(outFile, added.ToString(), new UTF8Encoding(false));
        Console.WriteLine($"{fragments.Length} fragments onto {new FileInfo(file).Length:N0} bytes from one read: {watch.ElapsedMilliseconds:N0} ms (the read {scanned:N0}), {parsed} of its {runs.Count + rosters.Count + shapes.Count:N0} lines parsed whole, peak {Process.GetCurrentProcess().PeakWorkingSet64 / 1e6:N0} MB");
    }
}

static class Older
{
    /// <summary>The stand-in's 60th run, read as query history reads a report of it: with its own line in the ledger, and once the lines up to it are gone.</summary>
    public static void Check(string file)
    {
        var whole = HistoryLedgerReader.Read(file, 0).Ledger!;
        var suite = whole.Suites[0];
        var run = whole.Runs(suite)[59];
        var roster = whole.Roster(run.RosterHash)!;
        var kept = File.ReadLines(file).Where(line => HistoryJson.Peek(line) is not (HistoryLineKind.Run, _, _, _) || whole.Runs(suite).Skip(120).Any(r => line.Contains($"\"id\":\"{r.Id}\"", StringComparison.Ordinal)));
        var cut = HistoryLedgerReader.Parse(string.Join('\n', kept) + "\n", 50).Ledger!;
        foreach (var (name, ledger) in new[] { ("its line and those before it kept", whole), ("only the last 61 runs kept", cut) })
        {
            var read = HistoryAnalyzer.Analyse(ledger, roster, run, new HistoryAnalysisOptions());
            var first = read.Runs[0];
            Console.WriteLine($"a run of {run.At:yyyy-MM-dd}, {name}: {HistorySummary.Line(read)}; the oldest run it is read against is of {first.At:yyyy-MM-dd}, {(first.At < run.At ? "before" : "after")} it");
        }
    }
}

/// <summary>
/// R2's lines, written by the product's own JSON writer: its escapes make a quote or an angle bracket six bytes, which a
/// converter in another language would not. One line held at a time, as step 1 of the limit would do it.
/// </summary>
static class Smaller
{
    public static void Convert(string file, string outFile)
    {
        var before = GC.GetTotalAllocatedBytes(true);
        var watch = Stopwatch.StartNew();
        var shapes = new Dictionary<string, HistoryShapes>(StringComparer.Ordinal);
        Bound.ForEachLine(file, (_, bytes) =>
        {
            if (bytes.StartsWith("{\"t\":\"shapes\""u8) && HistoryJson.Parse(Encoding.UTF8.GetString(bytes)).Shapes is { } line) shapes[line.Hash] = line;
        });
        var described = new Dictionary<string, (string Name, string Feature)>(StringComparer.Ordinal);
        var sets = new HashSet<string>(StringComparer.Ordinal);
        var calls = new Dictionary<string, string>(StringComparer.Ordinal);
        var weights = new SortedDictionary<string, (int Lines, long Bytes)>(StringComparer.Ordinal);
        var (lastRun, lastRoster) = (0, 0);
        using (var writer = new FileStream(outFile, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20))
        {
            void Write(string kind, string line)
            {
                var bytes = Encoding.UTF8.GetBytes(line + "\n");
                writer.Write(bytes);
                var w = weights.GetValueOrDefault(kind);
                weights[kind] = (w.Lines + 1, w.Bytes + bytes.Length);
                if (kind == "run") lastRun = bytes.Length - 1;
                if (kind == "roster") lastRoster = bytes.Length - 1;
            }
            Bound.ForEachLine(file, (_, bytes) =>
            {
                var text = Encoding.UTF8.GetString(bytes);
                var line = HistoryJson.Parse(text);
                switch (line.Kind)
                {
                    case HistoryLineKind.Shapes: return;
                    case HistoryLineKind.Roster:
                        var roster = line.Roster!;
                        var fresh = roster.Entries().Where(e => !described.TryGetValue(e.StableId, out var known) || known != (e.Name, e.Feature)).DistinctBy(e => e.StableId).ToArray();
                        foreach (var e in fresh) described[e.StableId] = (e.Name, e.Feature);
                        if (fresh.Length > 0)
                            Write("scenarios", Json(w =>
                            {
                                w.WriteString("t", "scenarios");
                                Strings(w, "ids", fresh.Select(e => e.StableId)); Strings(w, "names", fresh.Select(e => e.Name));
                                Strings(w, "features", fresh.Select(e => e.Feature)); Strings(w, "sources", fresh.Select(e => e.Source));
                            }));
                        Write("roster", Json(w =>
                        {
                            w.WriteString("t", "roster"); w.WriteString("hash", roster.Hash); w.WriteString("suite", roster.Suite); Strings(w, "ids", roster.Ids);
                            if (roster.Slots.Any(s => s > 0)) { w.WriteStartArray("slots"); foreach (var s in roster.Slots) w.WriteNumberValue(s); w.WriteEndArray(); }
                        }));
                        return;
                    case HistoryLineKind.Run:
                        var run = line.Run!;
                        var newCalls = new List<(string Key, string Text)>();
                        var newSets = new List<(string Key, string[] Calls)>();
                        void Take(IReadOnlyList<string>? prints, IReadOnlyList<IReadOnlyList<int>>? callSets, string? hash)
                        {
                            if (prints is null || callSets is null || hash is null) return;
                            for (var i = 0; i < prints.Count; i++)
                            {
                                if (prints[i].Length == 0 || !sets.Add(prints[i])) continue;
                                var own = callSets[i].Select(n => shapes[hash].Calls[n]).ToArray();
                                foreach (var text in own)
                                    if (calls.TryAdd(InteractionShape.Hash8(text), text)) newCalls.Add((InteractionShape.Hash8(text), text));
                                    else if (calls[InteractionShape.Hash8(text)] != text) throw new InvalidOperationException("two calls of one hash: this run would be written whole");
                                newSets.Add((prints[i], own.Select(InteractionShape.Hash8).ToArray()));
                            }
                        }
                        Take(run.ShapeSet, run.CallSets, run.ShapesHash);
                        foreach (var bridge in run.Bridge?.Values ?? []) Take(bridge.ShapeSet, bridge.CallSets, bridge.ShapesHash);
                        if (newSets.Count > 0)
                            Write("sets", Json(w =>
                            {
                                w.WriteString("t", "sets");
                                if (newCalls.Count > 0) { w.WriteStartObject("calls"); foreach (var (key, text) in newCalls) w.WriteString(key, text); w.WriteEndObject(); }
                                w.WriteStartObject("sets");
                                foreach (var (key, own) in newSets) Strings(w, key, own);
                                w.WriteEndObject();
                            }));
                        var errors = run.Errors?.Any(e => e is not null) == true;
                        var small = run with
                        {
                            CallSets = null, ShapesHash = null, ShapeOrdered = null, Errors = errors ? run.Errors : null, Attempts = run.Attempts.Any(c => c != HistoryFormat.AttemptUnknown) ? run.Attempts : "",
                            Bridge = run.Bridge?.ToDictionary(p => p.Key, p => p.Value with { CallSets = null, ShapesHash = null, ShapeOrdered = null })
                        };
                        // The product writes the attempts whatever they are; R2 would leave them out.
                        Write("run", HistoryJson.RunLine(small).Replace("\"attempts\":\"\",", "", StringComparison.Ordinal));
                        return;
                    default: Write("other", text); return;
                }
            });
        }
        Console.WriteLine($"{Path.GetFileName(file)}: {new FileInfo(file).Length:N0} bytes as written, {new FileInfo(outFile).Length:N0} smaller ({(double)new FileInfo(file).Length / new FileInfo(outFile).Length:0.0} times) in {watch.ElapsedMilliseconds:N0} ms, "
            + $"{(GC.GetTotalAllocatedBytes(true) - before) / 1e6:N0} MB allocated, peak {Process.GetCurrentProcess().PeakWorkingSet64 / 1e6:N0} MB");
        Console.WriteLine("  " + string.Join(", ", weights.OrderByDescending(w => w.Value.Bytes).Select(w => $"{w.Key} {w.Value.Bytes:N0} in {w.Value.Lines:N0}")) + $"; the last run line {lastRun:N0}, the last roster {lastRoster:N0}");
    }

    private static string Json(Action<Utf8JsonWriter> write)
    {
        var buffer = new System.Buffers.ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            write(writer);
            writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    private static void Strings(Utf8JsonWriter writer, string name, IEnumerable<string?> values)
    {
        writer.WriteStartArray(name);
        foreach (var value in values) writer.WriteStringValue(value);
        writer.WriteEndArray();
    }
}

static class Templates
{
    /// <summary>The stand-in shard's fragment, no raw calls in it, once its ledger's lines were made under one or three other sets of templates.</summary>
    public static void Weigh()
    {
        var (features, logs) = Suite.Shard(2436, 59078, 2);
        var built = HistoryRunBuilder.Build(features, logs, Suite.Name, Suite.Ci, DateTimeOffset.UnixEpoch, new HistoryBuildOptions { Bridges = true });
        var positions = Enumerable.Range(0, built.RawCalls!.Order.Count).Select(built.RawCalls.At).ToArray();
        var sets = new[] { @"kind\d+", @"op\d+", @"kind\d+/op\d+" }.Select(p => HistoryShapeRules.Create([new HistoryShapeTemplate(p, "{x}")])!).ToArray();
        int Weight(HistoryRun run) => HistoryFragment.Write(built.Roster, run, "5.35.2", built.Shapes).Length;
        Console.WriteLine($"no other set: {Weight(built.Run):N0} bytes");
        foreach (var count in new[] { 1, 3 })
        {
            var watch = Stopwatch.StartNew();
            var all = Weight(HistoryBridges.WithWindowRules(built.Run, built.RawCalls, sets[..count]));
            var (allTime, bridge) = (watch.ElapsedMilliseconds, new Dictionary<string, HistoryBridge>(built.Run.Bridge!));
            watch.Restart();
            foreach (var set in sets[..count])
                bridge[HistoryBridge.RuleKey(InteractionShape.Version, set.Hash)] = HistoryBridges.Under(InteractionShape.Version, set, positions, null, built.Run.ShapeSet!, built.Run.ShapeOrdered!, built.Run.Calls);
            Console.WriteLine($"{count} other set(s): {all:N0} bytes at every kept rule, as WithWindowRules bridges them ({allTime:N0} ms); {Weight(built.Run with { Bridge = bridge }):N0} at the one rule their lines were made under ({watch.ElapsedMilliseconds:N0} ms)");
        }
    }
}
