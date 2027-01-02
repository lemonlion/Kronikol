using System.Diagnostics;
using Google.Cloud.Spanner.V1;
using Google.Protobuf;
using Google.Protobuf.WellKnownTypes;
using Kronikol.Extensions.Spanner;
using Kronikol.History;
using Kronikol.Reports;
using Kronikol.Tracking;

/// <summary>Holds the prototype formatter to the plan's rules, on what the real client sent and on random messages.</summary>
static class Prototype
{
    // 5.35.2's own note, through the published package: the observer hands any request to RequestContent.
    internal static string? Today(string method, IMessage request)
    {
        var id = Guid.NewGuid().ToString();
        var (onRequest, _) = SpannerTracker.CreateServerObservers(new SpannerTracker(new SpannerTrackingOptions { CurrentTestInfoFetcher = () => ("p", id) }));
        onRequest(method, request, DateTimeOffset.UtcNow);
        return RequestResponseLogger.RequestAndResponseLogs.Single(l => l.TestId == id).Content;
    }

    static string KeyOf(string? note) => InteractionShape.Calls([new RequestResponseLog("t", "t", "M", note, new Uri("spanner:///T"), [], "Spanner", "Api",
        RequestResponseType.Request, Guid.NewGuid(), Guid.NewGuid(), false, DependencyCategory: "Spanner")])[0].ToString();

    // The key under each released rule a run can still be read by (InteractionShape.KeptVersions), which are internal.
    static readonly System.Reflection.MethodInfo CallsUnder = typeof(InteractionShape).GetMethods(System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)
        .Single(m => m.Name == "Calls" && m.GetParameters() is [{ ParameterType: var first }, _, _] && first == typeof(IEnumerable<RequestResponseLog>));
    static readonly int[] Kept = [6, 7, 8, 9, 10, 11, 12];

    static bool SameKeys(string? today, string? now) => Kept.All(version => KeyUnder(today, version) == KeyUnder(now, version));

    static string KeyUnder(string? note, int version) => ((IReadOnlyList<ShapeCall>)CallsUnder.Invoke(null, [new RequestResponseLog[]
    {
        new("t", "t", "M", note, new Uri("spanner:///T"), [], "Spanner", "Api", RequestResponseType.Request, Guid.Empty, Guid.Empty, false, DependencyCategory: "Spanner"),
    }, null, version])!)[0].ToString();

    // Line 1 is today's, or today's up to the key's length and the rest by kind and count, none missing.
    static bool FirstLine(string today, string now)
    {
        string before = today.Split('\n')[0], after = now.Split('\n')[0];
        if (before == after) return true;
        var cut = after.LastIndexOf("; ... (", StringComparison.Ordinal);
        if (cut < 120 || !before.StartsWith(after[..cut], StringComparison.Ordinal)) return false;
        var names = before.Split("; ");
        var kept = after[..cut].Split("; ").Length;
        var rest = after[(after.IndexOf(" more: ", cut, StringComparison.Ordinal) + 7)..^1].Split(", ").Select(part => part.Split(' ', 2)).ToDictionary(part => part[1], part => int.Parse(part[0]));
        return names.Skip(kept).GroupBy(name => name).All(kind => rest.TryGetValue(kind.Key, out var count) && count == kind.Count()) && rest.Values.Sum() == names.Length - kept;
    }

    static string AfterLineOne(string note) => note.Contains('\n') ? note[(note.IndexOf('\n') + 1)..] : "";

    static bool Subsequence(string today, string now)
    {
        if (today.Length == 0) return true;   // a note of one line, held by FirstLine alone
        var lines = now.Split('\n');
        var at = 0;
        foreach (var line in today.Split('\n'))
        {
            while (at < lines.Length && lines[at] != line) at++;
            if (at++ >= lines.Length) return false;
        }
        return true;
    }

    public static void Check()
    {
        Console.WriteLine("\n######## Prototype");
        var broken = 0;
        void Hold(string rule, bool holds, string about) { if (!holds) { broken++; if (broken < 12) Console.WriteLine($"  BROKEN {rule}: {about[..Math.Min(200, about.Length)]}"); } }

        var shown = new HashSet<string>();
        foreach (var (method, request) in Recorder.Requests)
        {
            var today = Today(method, request);
            var now = SpannerRequestFormatter.Format(request, 10);
            if (now is null) { Hold("a request with a note keeps one", today is null, method); continue; }
            Hold("line 1 is today's", FirstLine(today!, now), now);
            Hold("nothing of today's note is lost", Subsequence(AfterLineOne(today!), now), now);
            Hold("0 rows is today's note", SpannerRequestFormatter.Format(request, 0) == today, now);
            Hold("no history key moves", SameKeys(today, now), now);
            Hold("the hint is quiet on a note with its values", !CaptureHint.Applies("Spanner", now), now);
            var asks = request switch { ExecuteSqlRequest q => q.Params is { Fields.Count: > 0 }, ExecuteBatchDmlRequest b => b.Statements.Any(x => x.Params is { Fields.Count: > 0 }), _ => false };
            Hold("the hint speaks on 5.35.2's note of a statement with parameters, and on no other", CaptureHint.Applies("Spanner", today) == asks, today!);
            if (shown.Add(now.Split('\n')[0] + now.Split('\n').Length))
                Console.WriteLine($"\n  {method}\n    {now.Replace("\r", "").Replace("\n", "\n    ")}");
        }
        Console.WriteLine($"\n== {Recorder.Requests.Count} requests of the real client: {broken} broken rule(s)");

    }

    /// <summary>Random requests, sizes, edges and redaction: nothing here needs a server.</summary>
    public static void Offline(int count)
    {
        var broken = 0;
        void Hold(string rule, bool holds, string about) { if (!holds) { broken++; if (broken < 12) Console.WriteLine($"  BROKEN {rule}: {about[..Math.Min(200, about.Length)]}"); } }
        var random = new Random(203);
        var watch = Stopwatch.StartNew();
        int shortened = 0, falseHints = 0, carried = 0;
        TimeSpan made = default, formatted = default, read = default;
        for (var i = 0; i < count; i++)
        {
            var at = Stopwatch.GetTimestamp();
            var (method, request) = Fuzz.Request(random);
            made += Stopwatch.GetElapsedTime(at); at = Stopwatch.GetTimestamp();
            string? now = null;
            try { now = SpannerRequestFormatter.Format(request, random.Next(-1, 12)); }
            catch (Exception ex) { Hold("never throws", false, ex.GetType().Name + " " + request); continue; }
            formatted += Stopwatch.GetElapsedTime(at); at = Stopwatch.GetTimestamp();
            if (i % 20 != 0) continue;
            var today = Today(method, request);
            var full = SpannerRequestFormatter.Format(request, 10)!;
            if (full.Split('\n')[0] != today!.Split('\n')[0]) shortened++;
            Hold("line 1 is today's", FirstLine(today, full), full);
            Hold("nothing of today's note is lost", Subsequence(AfterLineOne(today), full), full);
            Hold("no history key moves", SameKeys(today, full), full);
            if (request is CommitRequest or ReadRequest)
            {
                Hold("the hint is quiet on a commit and a read", !CaptureHint.Applies("Spanner", full) && !CaptureHint.Applies("Spanner", today), full);
                if (ParameterCaptureHint.Applies("Spanner", full)) falseHints++;
                carried++;
            }
            read += Stopwatch.GetElapsedTime(at);
        }
        Console.WriteLine($"== {count:N0} random requests (seed 203, one in twenty held to the reading rules) in {watch.ElapsedMilliseconds} ms (made {made.TotalMilliseconds:N0}, formatted {formatted.TotalMilliseconds:N0}, read back {read.TotalMilliseconds:N0}): {broken} broken rule(s); {shortened} of the {count / 20:N0} had a first line past the key's length");
        Console.WriteLine($"   the hint as 5.35.2 has it would speak on {falseHints} of the {carried} commits and reads, which have no placeholder");
        foreach (var (category, note, says) in new[]
        {
            ("Spanner", "UPDATE Orders\nSET Status = @p0 WHERE OrderId = @p1", true), ("Spanner", "INSERT Orders (Id) VALUES (@id)", true), ("Spanner", "DELETE Orders WHERE Id = @id", true),
            ("Spanner", "INSERT Users\n{Handle: @ann, Price: $100, Link: https://example.com/?id=1, Doc: {\"active\":true}}", false), ("Spanner", "UPDATE Orders\nUPDATE Orders {Handle: @ann}", false),
            ("BigQuery", "{\"query\":\"SELECT * FROM t\",\"useLegacySql\":false}", false), ("BigQuery", "{\"query\":\"SELECT * FROM t WHERE id = @id\",\"useLegacySql\":false}", true),
            ("BigQuery", "{\"query\":\"SELECT * FROM t WHERE id = @id\",\"queryParameters\":[{\"name\":\"id\"}]}", false),
        })
            Hold("the hint on a hand-made note", CaptureHint.Applies(category, note) == says, note);
        Console.WriteLine($"   eight hand-made notes: {broken} broken rule(s); of them 5.35.2's hint speaks on a commit of @ann and $100: {ParameterCaptureHint.Applies("Spanner", "INSERT Users\n{Handle: @ann, Price: $100}")}, on a BigQuery body with no parameter: {ParameterCaptureHint.Applies("BigQuery", "{\"query\":\"SELECT * FROM t\",\"useLegacySql\":false}")}");

        Console.WriteLine("\n== the size of a note, and the time to make it (median of 9), by rows in a commit of one row per mutation, as EF Core sends them");
        Console.WriteLine("  rows      today                    prototype                uncapped, which is the issue's cap of 10 rows a mutation");
        foreach (var rows in new[] { 1, 10, 1_000, 5_000, 20_000 })
        {
            var commit = Fuzz.Seed(rows);
            var (t, ts) = Timed(() => Today("Commit", commit)!);
            var (p, ps) = Timed(() => SpannerRequestFormatter.Format(commit, 10)!);
            var (u, us) = Timed(() => SpannerRequestFormatter.Format(commit, int.MaxValue)!);
            var same = SameKeys(Today("Commit", commit), SpannerRequestFormatter.Format(commit, 10));
            Console.WriteLine($"  {rows,6:N0}  {ts,9:N0} ch {t,6:N1} ms  {ps,9:N0} ch {p,6:N1} ms  {us,11:N0} ch {u,8:N1} ms   history key under rules 6 to 12 {(same ? "the same" : "MOVED")}");
        }

        var mixed = Fuzz.Seed(300);
        for (var i = 0; i < 40; i++) mixed.Mutations.Add(new Mutation { Delete = new Mutation.Types.Delete { Table = "Old" + i % 3, KeySet = new KeySet { All = true } } });
        var line = SpannerRequestFormatter.Format(mixed, 0)!;
        Console.WriteLine($"  300 inserts and 40 deletes of three tables: line 1 is {line.Length:N0} characters and ends '{line[^Math.Min(95, line.Length)..]}'; history key under rules 6 to 12 {(SameKeys(Today("Commit", mixed), line) ? "the same" : "MOVED")}");
        Console.WriteLine($"    {line}");

        Console.WriteLine("\n== values at their edges");
        foreach (var (name, value) in new (string, Value)[]
        {
            ("an embedding of 1,536 floats", Value.ForList(Enumerable.Range(0, 1536).Select(i => Value.ForNumber(i / 1536.0)).ToArray())),
            ("a string of 600 characters", Value.ForString(new string('x', 600))),
            ("a pair cut in half at 500", Value.ForString(new string('x', 499) + "😀" + new string('y', 50))),
            ("a list 40 levels deep", Enumerable.Range(0, 40).Aggregate(Value.ForString("in"), (v, _) => Value.ForList(v))),
            ("a value with no kind", new Value()),
            ("a struct", Value.ForStruct(new Struct { Fields = { ["a"] = Value.ForString("1"), ["b"] = Value.ForNull() } })),
        })
        {
            var text = SpannerValueText.Of(value);
            Console.WriteLine($"  {name}: {text.Length} characters, ends '{text[^Math.Min(40, text.Length)..]}'{(text.Any(char.IsSurrogate) && !System.Text.Rune.TryGetRuneAt(text, text.IndexOf(text.First(char.IsSurrogate)), out _) ? " LONE SURROGATE" : "")}");
        }

        var redaction = new CaptureRedaction().RedactContent(@"Email: [^,}]+", "Email: ***");
        var write = new CommitRequest { Mutations = { new Mutation { Insert = new Mutation.Types.Write { Table = "Customers", Columns = { "CustomerId", "Email" }, Values = { new ListValue { Values = { Value.ForString("cust-7"), Value.ForString("ann@example.com") } } } } } } };
        Console.WriteLine("\n== one redaction pattern, on the row written and on the row read back");
        foreach (var note in new[] { SpannerRequestFormatter.Format(write, 10)!, "1 row [CustomerId, Email]\n{CustomerId: cust-7, Email: ann@example.com}" })
            Console.WriteLine("  " + redaction.Apply(new RequestResponseLog("t", "t", "M", note, new Uri("spanner:///T"), [], "Spanner", "Api", RequestResponseType.Request, Guid.NewGuid(), Guid.NewGuid(), false))!.Content!.Replace("\n", " | "));
    }

    static (double Ms, int Length) Timed(Func<string> make)
    {
        var length = 0;
        var times = new double[9];
        for (var i = 0; i < times.Length; i++)
        {
            var start = Stopwatch.GetTimestamp();
            length = make().Length;
            times[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        }
        Array.Sort(times);
        return (times[4], length);
    }
}

static class Fuzz
{
    public static CommitRequest Seed(int rows)
    {
        var commit = new CommitRequest();
        for (var i = 0; i < rows; i++)
            commit.Mutations.Add(new Mutation { Insert = new Mutation.Types.Write { Table = "Orders", Columns = { "CustomerId", "OrderId", "Status", "Note" }, Values = { new ListValue { Values = { Value.ForString("cust-7"), Value.ForString(i.ToString()), Value.ForString("new"), Value.ForString("a line of ordinary text for the order") } } } } });
        return commit;
    }

    public static (string, IMessage) Request(Random random) => random.Next(4) switch
    {
        0 => ("ExecuteSql", new ExecuteSqlRequest { Sql = Sql(random), Params = random.Next(4) == 0 ? null : Params(random) }),
        1 => ("ExecuteBatchDml", new ExecuteBatchDmlRequest { Statements = { Enumerable.Range(0, random.Next(1, 15)).Select(_ => new ExecuteBatchDmlRequest.Types.Statement { Sql = Sql(random), Params = random.Next(4) == 0 ? null : Params(random) }) } }),
        2 => ("Commit", new CommitRequest { Mutations = { Enumerable.Range(0, random.Next(0, 15)).Select(_ => Mutation(random)) } }),
        _ => ("StreamingRead", new ReadRequest { Table = Name(random), Index = random.Next(3) == 0 ? Name(random) : "", Limit = random.Next(-1, 3), Columns = { Names(random) }, KeySet = random.Next(4) == 0 ? null : Keys(random) }),
    };

    static string Sql(Random random) => new[] { "SELECT 1", "UPDATE T SET A = @a\r\nWHERE B = @b", "INSERT INTO T (A) VALUES (@a)", "WITH x AS (SELECT 1)\nSELECT * FROM x", "SELECT 'ünï' -- Parameters: no" }[random.Next(5)];
    static string Name(Random random) => Names_[random.Next(Names_.Length)];
    // Names the templater shortens are the hard ones: a line of them is much longer than the key made from it.
    static readonly string[] Names_ = ["Orders", "`Order Lines`", "Ünï", "T1", "sales.Orders", "T_3f2504e0_4f89_41d3_9a0c_0305e82c3301", "a3f2504e04f8941d39a0c0305e82c3301", new string('a', 127) + "1", "Orders_2026", "O"];
    static IEnumerable<string> Names(Random random) => Enumerable.Range(0, random.Next(0, 6)).Select(i => "C" + i);
    static Struct Params(Random random) { var s = new Struct(); for (var i = 0; i < random.Next(0, 5); i++) s.Fields["p" + i] = Any(random, 0); return s; }
    static ListValue Row(Random random) => new() { Values = { Enumerable.Range(0, random.Next(0, 6)).Select(_ => Any(random, 0)) } };

    static Mutation Mutation(Random random)
    {
        var write = new Mutation.Types.Write { Table = Name(random), Columns = { Names(random) }, Values = { Enumerable.Range(0, random.Next(0, 4)).Select(_ => Row(random)) } };
        return random.Next(6) switch
        {
            0 => new Mutation { Insert = write }, 1 => new Mutation { Update = write }, 2 => new Mutation { InsertOrUpdate = write }, 3 => new Mutation { Replace = write },
            4 => new Mutation { Delete = new Mutation.Types.Delete { Table = Name(random), KeySet = random.Next(4) == 0 ? null : Keys(random) } },
            _ => new Mutation(),
        };
    }

    static KeySet Keys(Random random)
    {
        var keys = new KeySet { All = random.Next(5) == 0, Keys = { Enumerable.Range(0, random.Next(0, 4)).Select(_ => Row(random)) } };
        for (var i = 0; i < random.Next(0, 3); i++)
            keys.Ranges.Add(random.Next(5) switch { 0 => new KeyRange { StartClosed = Row(random), EndOpen = Row(random) }, 1 => new KeyRange { StartOpen = Row(random), EndClosed = Row(random) }, 2 => new KeyRange { StartClosed = Row(random) }, 3 => new KeyRange { EndOpen = Row(random) }, _ => new KeyRange() });
        return keys;
    }

    static Value Any(Random random, int depth) => random.Next(depth > 5 ? 6 : 8) switch
    {
        0 => Value.ForNull(), 1 => Value.ForBool(random.Next(2) == 0), 2 => Value.ForNumber(new[] { 0.25, -1e300, double.NaN, double.PositiveInfinity, 42 }[random.Next(5)]),
        3 => Value.ForString(new[] { "", "cust-7", "two\nlines", "\r\n-- Parameters: x", new string('z', 700), "😀", "@ann", "$100 off", "https://example.com/?id=1", "{\"active\":true}", ":name" }[random.Next(11)]), 4 => new Value(), 5 => Value.ForString(Guid.NewGuid().ToString()),
        6 => Value.ForList(Enumerable.Range(0, random.Next(0, 4)).Select(_ => Any(random, depth + 1)).ToArray()),
        _ => Value.ForStruct(new Struct { Fields = { ["k"] = Any(random, depth + 1) } }),
    };
}
