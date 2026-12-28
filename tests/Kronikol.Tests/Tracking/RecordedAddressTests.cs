using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Json.Schema;
using Kronikol.History;
using Kronikol.Ingestion;
using Kronikol.Query;
using Kronikol.Reports;
using Kronikol.Reports.Merge;
using Kronikol.Tool;
using Kronikol.Tracking;

namespace Kronikol.Tests.Tracking;

/// <summary>
/// An address a file holds reads back as the address the run recorded, whoever reads it (#233,
/// plans/RECORDED_ADDRESS_PLAN.md). A file holds <see cref="Uri.ToString"/>'s text, unescaped, and parsing that text gives the
/// address back but for one thing: <see cref="Uri"/> trims a space at the end, which <c>ToString</c> writes for a <c>%20</c>
/// there. The facts here drive each reader with such an address beside the same one without the space.
/// </summary>
public class RecordedAddressTests : IDisposable
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 27, 12, 0, 0, TimeSpan.Zero);
    private readonly string _dir = Directory.CreateTempSubdirectory("kronikol-address-text").FullName;

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
        GC.SuppressFinalize(this);
    }

    // ─── The codec ─────────────────────────────────────────────

    /// <summary>Every escaped byte and the characters <see cref="Uri"/> treats apart, at the end of a path, a query, a fragment and inside each.</summary>
    public static IEnumerable<string> Addresses()
    {
        static string Esc(string s) => string.Concat(Encoding.UTF8.GetBytes(s).Select(b => $"%{b:X2}"));
        var escapes = Enumerable.Range(0, 256).Select(b => $"%{b:X2}")
            .Concat(new[] { 0xE9, 0xA0, 0x200B, 0x200E, 0x202E, 0x2028, 0x3000, 0xFEFF, 0xFFFD, 0x1F600 }.Select(c => Esc(char.ConvertFromUtf32(c))))
            .Concat(["%20%20", "%20%09", "%2520", "%5C%20", Esc("e\u0301")]);
        foreach (var e in escapes)
        {
            yield return "http://h/search/foo" + e;
            yield return "http://h/caf%C3%A9/foo" + e;
            yield return "http://h/" + e;
            yield return "http://h/foo" + e + "/bar";
            yield return "http://h/q?a=foo" + e;
            yield return "http://h/q?a=foo" + e + "&b=1";
            yield return "http://h/q#foo" + e;
            yield return "spanner://p/foo" + e;
            yield return "redis:///0/foo" + e;
        }
    }

    [Fact]
    public void Every_address_a_file_holds_reads_back_as_the_one_recorded()
    {
        var lost = Addresses().Select(a => new Uri(a))
            .Where(uri => !RecordedUri.TryAbsolute(uri.ToString(), out var read) || read.AbsoluteUri != uri.AbsoluteUri)
            .Select(uri => uri.AbsoluteUri).ToArray();

        Assert.True(lost.Length == 0, $"{lost.Length} read back as another address:\n" + string.Join('\n', lost));
    }

    // ─── kronikol query ────────────────────────────────────────

    [Fact]
    public void A_listing_prints_the_end_space_of_a_path()
    {
        var output = Query("interactions", Issue());

        Assert.Contains("GET /search/foo%20 ", output);
        Assert.Contains("GET /foo%20 ", output);
        Assert.Contains("GET /foo%20/bar ", output);
        Assert.Contains("GET /q?a=foo%20 ", output);
    }

    [Fact]
    public void A_path_that_is_only_a_space_is_not_the_root()
    {
        var output = Query("interactions", Report("Root", [("http://h/%20", "{}")]));

        Assert.Contains("GET /%20 ", output);
        Assert.DoesNotContain("GET h ", output);
    }

    [Fact]
    public void Two_paths_that_differ_in_an_end_space_are_two_rows()
    {
        var output = Query("interactions", Report("Rows", [("http://h/orders/foo", "{}"), ("http://h/orders/foo%20", "{}")]), "--group-by", "path", "--json");

        var paths = JsonDocument.Parse(output).RootElement.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("key").GetProperty("path").GetString()).Order().ToArray();
        Assert.Equal(["/orders/foo", "/orders/foo%20"], paths);
    }

    [Fact]
    public void Compare_names_the_call_whose_only_difference_is_the_end_space()
    {
        var output = Query("compare", Report("Neighbours", [("http://h/items/9%20", "{}")], [("http://h/items/9", "{}")]), "s0", "s1");

        Assert.Contains("- Svc GET /items/9%20", output);
        Assert.Contains("+ Svc GET /items/9", output);
        Assert.DoesNotContain("calls: 1 vs 1\n  identical", output.ReplaceLineEndings("\n"));
    }

    [Fact]
    public void Diff_pairs_a_call_with_the_same_address_and_not_with_its_neighbour()
    {
        var old = Report("Old", [("http://h/orders/foo", """{"which":"plain"}"""), ("http://h/orders/foo%20", """{"which":"spaced"}""")]);
        var @new = Report("New", [("http://h/orders/foo%20", """{"which":"spaced"}"""), ("http://h/orders/foo", """{"which":"plain"}""")]);

        var output = Query("diff", old, @new, "--body", "s0/i1", "--json");

        var right = JsonDocument.Parse(output).RootElement.GetProperty("right").GetProperty("address").GetString();
        Assert.Equal("s0/i3", right);
    }

    [Fact]
    public void Diff_refuses_a_call_the_new_run_makes_only_with_an_end_space_and_prints_it()
    {
        var old = Report("Old", [("http://h/stock/7", """{"found":true}""")]);
        var @new = Report("New", [("http://h/stock/7%20", """{"found":false}""")]);

        var error = new StringWriter();
        var exit = QueryCommand.Run(["diff", old, @new, "--body", "s0/i1"], new StringWriter(), error);

        Assert.Equal(2, exit);
        Assert.Contains("/stock/7%20", error.ToString());
    }

    /// <summary>A file written before the fix, or by another port, holds the space or its escape: one address either way.</summary>
    [Fact]
    public void Diff_pairs_an_address_written_with_the_space_with_one_written_with_its_escape()
    {
        var old = Report("Old", [("http://h/orders/foo%20", """{"v":1}""")]);
        var @new = Report("New", [("http://h/orders/foo%20", """{"v":2}""")]);
        File.WriteAllText(@new, File.ReadAllText(@new).Replace("\"http://h/orders/foo \"", "\"http://h/orders/foo%20\"", StringComparison.Ordinal));
        Assert.Contains("\"http://h/orders/foo \"", File.ReadAllText(old));
        Assert.DoesNotContain("\"http://h/orders/foo \"", File.ReadAllText(@new));

        Assert.Contains("$.v: 1 → 2", Query("diff", old, @new, "--body", "s0/i1"));
    }

    [Theory]
    [InlineData("http", "s0/i0")]
    [InlineData("grep", "/search/foo")]
    public void A_verb_that_prints_the_address_whole_prints_its_end_space(string verb, string argument) =>
        Assert.Contains("http://h/search/foo%20", Query(verb, Issue(), argument));

    [Fact]
    public void A_route_that_ends_in_a_space_is_printed_so() =>
        Assert.Contains("/search/foo%20 ", Query("interactions", Issue(), "--group-by", "route"));

    /// <summary>The other characters a line cannot show, which <c>QueryWriter.OneLine</c> trims at an end or a terminal leaves out.</summary>
    [Theory]
    [InlineData("/foo%C2%A0")]
    [InlineData("/foo%E3%80%80")]
    [InlineData("/foo%E2%80%8B")]
    [InlineData("/foo%E2%80%AE")]
    [InlineData("/a%20%20b", "/a%20 b")]
    [InlineData("/a%20b", "/a b")]
    [InlineData("/caf%C3%A9", "/caf\u00E9")]
    public void A_view_of_the_stored_text_shows_what_a_line_cannot(string path, string? shown = null)
    {
        var report = Report("Unseen", [("http://h" + path, "{}")]);

        Assert.Contains($"GET http://h{shown ?? path}\n", Query("http", report, "s0/i0").ReplaceLineEndings("\n"));
        Assert.Contains($"http://h{shown ?? path}\n", Query("grep", report, "http://h", "--in", "uris").ReplaceLineEndings("\n"));
        Assert.Contains($"\n{shown ?? path} ", Query("interactions", report, "--group-by", "route").ReplaceLineEndings("\n"));
    }

    /// <summary>
    /// What a view prints can be asked for: a listing prints a path escaped, <c>http</c> the stored text with what a line cannot show
    /// escaped, and the filter read the stored text alone, so an address copied from either matched nothing.
    /// </summary>
    [Theory]
    [MemberData(nameof(Searches))]
    public void An_address_is_found_as_any_view_prints_it(string text, int calls)
    {
        Assert.Equal(calls.ToString(), Query("interactions", Issue(), "--grep", text, "--count").Trim());
        Assert.Equal((calls * 2).ToString(), Query("grep", Issue(), text, "--in", "uris", "--count").Trim());
    }

    /// <summary>
    /// A search and how many of <see cref="Issue"/>'s calls hold it. An escape that stands for no character of an address finds nothing, and neither
    /// does what is part of an escape alone: <c>100%</c> is not in <c>/100 off</c>, whose escaped form is <c>/100%20off</c>.
    /// </summary>
    public static TheoryData<string, int> Searches() => new()
    {
        { "/search/foo%20", 1 }, { "/foo%20/bar", 1 }, { "/caf%c3%a9", 1 }, { "/a%20b/menu%20", 1 }, { "/a b/menu%20", 1 }, { "/foo /bar", 1 },
        { "/a%7Cb", 1 }, { "orders/9%20", 1 }, { "%20", 8 }, { "100%20off", 1 }, { "/nothing%20", 0 }, { "%2F", 0 }, { "C3", 0 }, { "100%", 0 }, { "100%2", 0 },
        { "orders/a%20b", 0 },
    };

    // ─── Every verb ────────────────────────────────────────────

    /// <summary>Every verb of the table, with arguments that make it print the calls of <see cref="Swept"/> where it prints any.</summary>
    private static readonly string[] Sweep =
    [
        "summary {report}", "scenarios {report}", "services {report}", "parties {report}", "sizes {report}", "failures {report}", "repro {report}", "steps {report} s0",
        "attachments {report} s0", "assertions {report}", "flow {report} s0", "annotations {report} s0", "values {report} --path $.v",
        "interactions {report}", "interactions {report} --group", "interactions {report} --group-by path", "interactions {report} --group-by route",
        "http {report} s0/i0", "http {report} s0/i2", "http {report} b:05386f28", "body {report} s0/i1", "note {report} s0/d0", "diagram {report} s0",
        "grep {report} orders --in uris", "grep {report} 7 --number --in uris", "trace {report} s0/i0", "compare {report} s0 s1",
        "diff {report} s0/i1 s1/i1", "diff {report} {other}", "diff {report} {other} --body s0/i1", "diff {report} {other} --body s0/i3", "diff {report} {other} --body s0/i5",
        "history {report} s0 --calls --history {ledger}",
    ];

    /// <summary>
    /// The next verb, or the next line of one, that prints an address as the file holds it: every address here ends in a space after
    /// <c>zed-end</c>, and no line may end it there. In <c>--json</c> the space may stand as it is, before a quote or a status.
    /// </summary>
    [Fact]
    public void Every_verb_shows_the_end_of_the_addresses_it_prints()
    {
        var (report, other, ledger) = Swept();
        var printing = new SortedSet<string>(StringComparer.Ordinal);
        var lost = new List<string>();
        foreach (var (command, json) in Sweep.SelectMany(c => VerbTable.Find(c[..c.IndexOf(' ')])!.Json ? new[] { (c, false), (c, true) } : [(c, false)]))
        {
            string[] args = [.. command.Split(' ').Select(a => a.Replace("{report}", report).Replace("{other}", other).Replace("{ledger}", ledger)), .. json ? new[] { "--json" } : []];
            var output = new StringWriter();
            QueryCommand.Run(args, output, output, _ => null, workingDirectory: _dir);
            foreach (var line in output.ToString().Split('\n').Where(l => l.Contains("zed-end", StringComparison.Ordinal)))
            {
                printing.Add(command[..command.IndexOf(' ')]);
                if (Regex.IsMatch(line, json ? "zed-end(?!%20| \"|  )" : "zed-end(?!%20)"))
                    lost.Add($"{command}{(json ? " --json" : "")}: {line.Trim()}");
            }
        }

        Assert.True(lost.Count == 0, "An address printed without the space it ends in:\n" + string.Join('\n', lost));
        Assert.Equal(["compare", "diff", "failures", "flow", "grep", "history", "http", "interactions", "trace"], printing);
        Assert.Equal(VerbTable.Names.Order(StringComparer.Ordinal), Sweep.Select(c => c[..c.IndexOf(' ')]).Distinct().Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// A report whose first scenario fails in a step that called an address of each shape, absolute, relative and a tracker's own, a second one
    /// like it, and a ledger holding an earlier run. Two of the other report's calls differ in an id, so they pair on their shapes.
    /// </summary>
    private (string Report, string Other, string Ledger) Swept()
    {
        var ledger = Path.Combine(_dir, "swept.jsonl");
        var error = new StringWriter();
        Assert.True(HistoryCommand.Run(["record", Run(1, "http://h/orders/7/before"), "--history", ledger], new StringWriter(), error, _ => null) == 0, error.ToString());

        string Report(int hour, int id)
        {
            var at = T0.AddHours(hour);
            var failing = new Scenario
            {
                Id = "t0", DisplayName = "S0", Result = ExecutionResult.Failed, ErrorMessage = "boom", Duration = TimeSpan.FromSeconds(1),
                Steps = [new ScenarioStep { Keyword = "When", Text = "it asks", Status = ExecutionResult.Failed }]
            };
            Feature[] features = [new Feature { DisplayName = "Orders", Scenarios = [failing, new Scenario { Id = "t1", DisplayName = "S1", Result = ExecutionResult.Passed, Duration = TimeSpan.FromSeconds(1) }] }];
            var logs = Calls("t0", [($"http://h/orders/{id}/zed-end%20", """{"v":1}"""), ($"orders/{id}/zed-end ", """{"v":2}"""), ("spanner://p/orders/7/zed-end%20", """{"v":3}""")], at)
                .Concat(Calls("t1", [("http://h/orders/8/zed-end%20", """{"v":4}""")], at.AddSeconds(1)))
                .Select(l => l with { ActivityTraceId = "0af7651916cd43dd8448eb211c80319c" }).ToArray();
            var folder = Folder(hour, features, logs, [new DefaultDiagramsFetcher.DiagramAsCode("t0", "", "@startuml\nCaller -> Svc: GET: /orders/7\nnote left\n{\"v\":1}\nend note\n@enduml")]);
            var path = Path.Combine(folder, "TestRunReport.json");
            var root = JsonNode.Parse(File.ReadAllText(path))!;
            foreach (var call in root["features"]![0]!["scenarios"]![0]!["httpInteractions"]!.AsArray())
                call!["stepPath"] = "0";
            File.WriteAllText(path, root.ToJsonString());
            return path;
        }

        return (Report(2, 7), Report(3, 9), ledger);
    }

    // ─── Failures.md ───────────────────────────────────────────

    [Fact]
    public void The_digest_prints_the_end_space_of_a_failing_call()
    {
        var logs = Calls("t0", [("http://h/search/foo%20", "{}"), ("spanner://p/foo%20", "{}")], T0).ToArray();
        var features = new[] { new Feature { DisplayName = "F", Scenarios = [new Scenario { Id = "t0", DisplayName = "S", Result = ExecutionResult.Failed, ErrorMessage = "boom" }] } };

        var digest = FailuresDigestGenerator.Generate(features, logs, "TestRunReport", "5.35.3").Markdown;

        Assert.Contains("`GET /search/foo%20`", digest);
        Assert.Contains("`GET /foo%20`", digest);
    }

    // ─── kronikol ingest ───────────────────────────────────────

    [Fact]
    public void The_feed_this_package_writes_reads_back_as_the_addresses_logged()
    {
        var path = Path.Combine(_dir, "feed.ndjson");
        var addresses = Addresses().Select(a => new Uri(a)).ToArray();
        using (var writer = new NdjsonInteractionWriter(path))
            foreach (var uri in addresses)
                writer.Log(Call("t0", uri, RequestResponseType.Request, null, Guid.NewGuid(), T0));

        var read = File.ReadLines(path).Select(line => InteractionRecord.FromJson(line).ToLog().Uri.AbsoluteUri).ToArray();

        var lost = addresses.Zip(read).Where(p => p.First.AbsoluteUri != p.Second).Select(p => $"{p.First.AbsoluteUri} came back as {p.Second}").ToArray();
        Assert.True(lost.Length == 0, $"{lost.Length} of {addresses.Length}:\n" + string.Join('\n', lost));
    }

    /// <summary>
    /// A path is the path of <c>http://unknown/</c>, on Windows and on Unix, which read it as a file and escaped its query into it. An address that
    /// leaves its scheme out, <c>//svc/orders</c>, was a file on both and is an <c>http</c> one. A bare drive path is a file, and a <c>%</c> in one is
    /// itself, so its end is read as it was; so is what follows a host.
    /// </summary>
    [Theory]
    [InlineData("/orders?page=1", "http://unknown/orders?page=1")]
    [InlineData("/orders/7%20", "http://unknown/orders/7%20")]
    [InlineData("/orders/7 ", "http://unknown/orders/7%20")]
    [InlineData("orders?page=1", "http://unknown/orders?page=1")]
    [InlineData("aws_sqs://broker/orders ", "aws-sqs://broker/orders%20")]
    [InlineData("//svc/orders?page=1", "http://svc/orders?page=1")]
    [InlineData("//svc/orders ", "http://svc/orders%20")]
    [InlineData("///orders", "http://unknown///orders")]
    [InlineData("//", "http://unknown//")]
    [InlineData("HTTP://h/orders ", "http://h/orders%20")]
    [InlineData("http://h ", "http://h/")]
    [InlineData("http://h:80 ", "http://h/")]
    [InlineData("http://[::1] ", "http://[::1]/")]
    [InlineData("http://[::1]/a ", "http://[::1]/a%20")]
    [InlineData("mailto:a@b ", "mailto:a@b")]
    [InlineData("urn:orders:7 ", "urn:orders:7%20")]
    [InlineData("C:/data/orders.db ", "file:///C:/data/orders.db")]
    [InlineData("", "http://unknown/")]
    public void An_ingested_address_reads_alike_on_every_system(string written, string expected) =>
        Assert.Equal(expected, new InteractionRecord { Type = "Request", Uri = written, ServiceName = "S", CallerName = "C", TestId = "t" }.ToLog().Uri.AbsoluteUri);

    /// <summary>What history's rules 6 and 7 read stays as the releases that wrote them read it, the end space trimmed.</summary>
    [Fact]
    public void The_older_rules_read_a_mended_address_as_they_did() =>
        Assert.Equal("http://unknown/aws_sqs://broker/orders",
            new InteractionRecord { Type = "Request", Uri = "aws_sqs://broker/orders ", ServiceName = "S", CallerName = "C", TestId = "t" }.ToLog().RecordedBefore8!.Uri.AbsoluteUri);

    /// <summary>The wire's text is unescaped and a span's is as it was sent: one call, whichever characters its last segment holds.</summary>
    [Theory]
    [InlineData("http://shop/products/7")]
    [InlineData("http://shop/products/a%20b")]
    [InlineData("http://shop/products/caf%C3%A9")]
    [InlineData("http://shop/products/7%20")]
    [InlineData("/products/a%20b")]
    public void A_wire_view_and_a_span_view_of_one_call_are_folded(string address)
    {
        var wire = Calls("t0", [(address, "{}")], T0).Select(l => InteractionRecord.FromLog(l) with { CapturedBy = "wire" });

        Assert.Equal(2, InteractionMerger.Merge([.. wire, .. Span(address)]).Count);
    }

    /// <summary>A capturer may name a call by its path alone, in either form: ingest records one as the path of <c>http://unknown/</c>, and that is what is compared.</summary>
    [Theory]
    [InlineData("http://shop/products/a b", "/products/a%20b")]
    [InlineData("/products/a b", "http://shop/products/a%20b")]
    [InlineData("/products/café", "/products/caf%C3%A9")]
    [InlineData("products/7 ", "products/7%20")]
    [InlineData("http://shop/a//b", "/a//b")]
    public void A_view_that_names_the_path_alone_is_folded(string wire, string span)
    {
        var records = Calls("t0", [(wire, "{}")], T0).Select(l => InteractionRecord.FromLog(l) with { CapturedBy = "wire" }).ToArray();

        Assert.Equal(2, InteractionMerger.Merge([.. records, .. Span(span)]).Count);
    }

    /// <summary>Two calls whose last segments differ stay two, in whichever form each is written.</summary>
    [Theory]
    [InlineData("http://shop/products/7", "http://shop/products/7%20")]
    [InlineData("http://shop/products/a b", "http://shop/products/a%2520b")]
    [InlineData("http://shop/products/a%2Fb", "http://shop/products/a/b")]
    [InlineData("/products/7", "/products/7%20")]
    [InlineData("/a//b", "/c//d")]
    public void A_wire_view_and_a_span_view_of_two_calls_are_not_folded(string wire, string span)
    {
        var records = Calls("t0", [(wire, "{}")], T0).Select(l => InteractionRecord.FromLog(l) with { CapturedBy = "wire" }).ToArray();

        Assert.Equal(4, InteractionMerger.Merge([.. records, .. Span(span)]).Count);
    }

    private static InteractionRecord[] Span(string address)
    {
        var (ask, answer) = InteractionRecord.Pair("t0", null, "GET", address, "Svc", "Caller", statusCode: "200", requestTimestamp: T0.AddMilliseconds(11),
            responseTimestamp: T0.AddMilliseconds(14), requestResponseId: "b7ad6b7169203331", activitySpanId: "b7ad6b7169203331");
        return [ask with { CapturedBy = "span" }, answer with { CapturedBy = "span" }];
    }

    // ─── kronikol merge ────────────────────────────────────────

    [Fact]
    public void A_merge_reads_every_address_as_recorded()
    {
        var addresses = Addresses().Where(a => a.EndsWith("%20", StringComparison.Ordinal)).ToArray();
        var report = Report("Merge", addresses.Select(a => (a, "{}")).ToArray());

        var read = MergeableReportReader.ReadFile(Mergeable(report)).Interactions.Where(l => l.Type == RequestResponseType.Request).Select(l => l.Uri.AbsoluteUri);

        Assert.Equal(addresses.Select(a => new Uri(a).AbsoluteUri), read);
    }

    /// <summary>A relative address is read as the run logged it, its end space too, on every system: <see cref="UriKind.Absolute"/> refuses it on Windows and makes it a file on Unix.</summary>
    [Theory]
    [InlineData("/orders?page=1")]
    [InlineData("orders/7 ")]
    public void A_merge_reads_a_relative_address_as_logged(string address)
    {
        var pair = Guid.NewGuid();
        var uri = new Uri(address, UriKind.Relative);
        var report = Written("Relative", 1, [Call("t0", uri, RequestResponseType.Request, null, pair, T0),
            Call("t0", uri, RequestResponseType.Response, "{}", pair, T0.AddMilliseconds(5)) with { StatusCode = HttpStatusCode.OK }]);

        var read = MergeableReportReader.ReadFile(Mergeable(report)).Interactions.Select(l => (l.Uri.IsAbsoluteUri, l.Uri.OriginalString)).Distinct();

        Assert.Equal([(false, address)], read);
    }

    // ─── Everywhere else an address, or a key made from one, is printed ────────

    /// <summary>A browser shows no space at the end of a cell, so two rows of the table read alike.</summary>
    [Fact]
    public void The_background_calls_table_shows_the_end_space()
    {
        var logs = Calls("t0", [("http://h/poll/foo", "{}"), ("http://h/poll/foo%20", "{}")], T0).ToArray();

        var html = ReportGenerator.RenderBackgroundCalls(new BackgroundCalls(2, [], logs));

        Assert.Contains("<td>/poll/foo</td>", html, StringComparison.Ordinal);
        Assert.Contains("<td>/poll/foo%20</td>", html, StringComparison.Ordinal);
    }

    [Fact]
    public void The_warm_up_tooltip_shows_the_end_space() =>
        Assert.Contains("GET /search/foo%20 600 ms", ReportGenerator.WarmUpTooltip(TimeSpan.FromSeconds(1), 600,
            [new WarmUpMark(WarmUpMark.FirstKind, "GET /search/foo ", 5, 2, Guid.NewGuid(), 600)]), StringComparison.Ordinal);

    [Fact]
    public void Flow_shows_the_end_space_in_the_shape_of_a_first_call()
    {
        var logs = new List<RequestResponseLog>();
        foreach (var (start, ms) in new[] { (0.0, 600.0), (700.0, 5.0), (800.0, 5.0) })
        {
            var pair = Guid.NewGuid();
            logs.Add(Call("t0", new Uri("http://h/search/foo%20"), RequestResponseType.Request, null, pair, T0.AddMilliseconds(start)));
            logs.Add(Call("t0", new Uri("http://h/search/foo%20"), RequestResponseType.Response, "{}", pair, T0.AddMilliseconds(start + ms)) with { StatusCode = HttpStatusCode.OK });
        }

        Assert.Contains("first GET /search/foo%20 of the run", Query("flow", Written("Warm", 1, logs), "s0"));
    }

    [Fact]
    public void Diff_shows_the_end_space_of_the_shape_two_calls_share()
    {
        var old = Report("Old", [($"http://h/orders/{Guid.NewGuid()}/notes%20", """{"v":1}""")]);
        var @new = Report("New", [($"http://h/orders/{Guid.NewGuid()}/notes%20", """{"v":2}""")]);

        Assert.Contains("matched on its shape /orders/{id}/notes%20 (", Query("diff", old, @new, "--body", "s0/i1"));
    }

    [Fact]
    public void Diff_shows_the_end_space_of_a_shape_the_new_run_makes_fewer_times()
    {
        static string Note() => $"http://h/orders/{Guid.NewGuid()}/notes%20";
        var old = Report("Old", [(Note(), """{"v":1}"""), (Note(), """{"v":2}""")]);
        var @new = Report("New", [(Note(), """{"v":3}""")]);

        var error = new StringWriter();

        Assert.Equal(2, QueryCommand.Run(["diff", old, @new, "--body", "s0/i3"], new StringWriter(), error));
        Assert.Contains("calls shaped /orders/{id}/notes%20 once", error.ToString());
    }

    /// <summary>A refusal goes to stderr and lists the calls there are, a relative address among them as it was logged.</summary>
    [Fact]
    public void A_refusal_shows_the_end_space_of_the_calls_it_lists()
    {
        var error = new StringWriter();

        Assert.Equal(2, QueryCommand.Run(["diff", Report("Old", [("orders/foo ", "{}")]), Report("New", [("orders/bar ", "{}"), ("http://h/orders/baz%20", "{}")]), "--body", "s0/i1"], new StringWriter(), error));

        Assert.Contains("Svc GET orders/foo%20: ", error.ToString());
        Assert.Contains("s0/i0 orders/bar%20, s0/i2 /orders/baz%20", error.ToString());
    }

    [Theory]
    [InlineData("/colours/red", "/colours/red%20")]
    [InlineData("/colours/red%20", "/colours/red")]
    public void Query_history_tells_two_paths_apart_that_differ_in_an_end_space(string before, string now)
    {
        var ledger = Path.Combine(_dir, "history.jsonl");
        var (output, error) = (new StringWriter(), new StringWriter());
        Assert.True(HistoryCommand.Run(["record", Run(1, "http://h" + before), "--history", ledger], new StringWriter(), error, _ => null) == 0, error.ToString());

        Assert.True(QueryCommand.Run(["history", Run(2, "http://h" + now), "s0", "--calls", "--history", ledger], output, error, _ => null, workingDirectory: _dir) == 0, error.ToString());

        var text = output.ToString().ReplaceLineEndings("\n");
        Assert.Contains($"\n  new:  Caller>Svc GET {now} 200\n", text);
        Assert.Contains($"\n  gone: Caller>Svc GET {before} 200\n", text);
        Assert.Contains($"as templated (1):\n  Caller>Svc GET {now} 200\n", text);
    }

    [Fact]
    public void A_number_found_in_an_address_shows_its_end_space() =>
        Assert.Contains("http://h/stock/7%20", Query("grep", Report("Number", [("http://h/stock/7%20", "{}")]), "7", "--number", "--in", "uris"));

    [Fact]
    public void The_diagnostics_page_shows_the_end_space_of_an_unanswered_call()
    {
        var folder = Path.Combine(_dir, "diagnostics");
        DiagnosticReportGenerator.Generate([Call("t0", new Uri("http://h/search/foo%20"), RequestResponseType.Request, null, Guid.NewGuid(), T0)], [],
            new ReportConfigurationOptions { ReportsFolderPath = folder });

        Assert.Contains("<td>http://h/search/foo%20</td>", File.ReadAllText(Path.Combine(folder, "DiagnosticReport.html")), StringComparison.Ordinal);
    }

    /// <summary>A relative address is kept as the run logged it, its end space too, in the digest and in a row.</summary>
    [Fact]
    public void A_relative_address_shows_its_end_space()
    {
        var pair = Guid.NewGuid();
        var uri = new Uri("orders/foo ", UriKind.Relative);
        var logs = new[] { Call("t0", uri, RequestResponseType.Request, null, pair, T0), Call("t0", uri, RequestResponseType.Response, "{}", pair, T0.AddMilliseconds(5)) with { StatusCode = HttpStatusCode.NotFound } };
        var features = new[] { new Feature { DisplayName = "F", Scenarios = [new Scenario { Id = "t0", DisplayName = "S", Result = ExecutionResult.Failed, ErrorMessage = "boom" }] } };

        Assert.Contains("`GET orders/foo%20`", FailuresDigestGenerator.Generate(features, logs, "TestRunReport", "5.35.3").Markdown);
        Assert.Contains("GET orders/foo%20 ", Query("interactions", Written("Relative", 1, logs)));
        Assert.Contains("\norders/foo%20 ", Query("interactions", Written("Relative", 1, logs), "--group-by", "path").ReplaceLineEndings("\n"));
    }

    // ─── The skill's fallback script ───────────────────────────

    [Theory]
    [MemberData(nameof(Searches))]
    public void The_fallback_script_finds_an_address_as_the_tool_does(string text, int calls)
    {
        Assert.SkipWhen(!PythonProbe.IsAvailable, "no python on PATH");

        Assert.Equal(calls * 2, Regex.Matches(PythonProbe.Run(Script, "grep", Issue(), text), @"^s0/i\d+\s+uri ", RegexOptions.Multiline).Count);
    }

    [Fact]
    public void The_fallback_script_prints_the_end_space()
    {
        Assert.SkipWhen(!PythonProbe.IsAvailable, "no python on PATH");
        var report = Issue();

        Assert.Contains("GET http://h/search/foo%20", PythonProbe.Run(Script, "http", report, "s0/i0"), StringComparison.Ordinal);
        Assert.Contains("http://h/search/foo%20", PythonProbe.Run(Script, "grep", report, "/search/foo"), StringComparison.Ordinal);
    }

    // ─── The schema ────────────────────────────────────────────

    /// <summary>
    /// A validator told to assert formats finds nothing wrong with a report either. The schema called the address a <c>uri</c>, an
    /// RFC 3986 one, and the file holds a space, an é and a relative address as they are.
    /// </summary>
    [Fact]
    public void A_report_validates_with_formats_asserted()
    {
        var pair = Guid.NewGuid();
        var logs = Calls("t0", [("http://h/search/foo%20", "{}"), ("http://h/a%20b", "{}"), ("http://h/caf%C3%A9", "{}")], T0)
            .Append(Call("t0", new Uri("orders?page=1", UriKind.Relative), RequestResponseType.Request, null, pair, T0.AddSeconds(1))).ToList();
        var schema = JsonSchema.FromText(File.ReadAllText(ReportGenerator.GenerateTestRunReportSchema($"Formats_{Guid.NewGuid():N}.schema.json", DataFormat.Json)));
        using var report = JsonDocument.Parse(File.ReadAllText(Written("Formats", 1, logs)));

        var result = schema.Evaluate(report.RootElement, new EvaluationOptions { OutputFormat = OutputFormat.Hierarchical, RequireFormatValidation = true });

        var errors = new List<string>();
        Reports.SchemaValidationTests.Collect(result, errors);
        Assert.True(errors.Count == 0, $"{errors.Count} violations:\n" + string.Join('\n', errors.Take(10)));
    }

    // ─── The guard ─────────────────────────────────────────────

    /// <summary>What else is parsed where stored addresses are read, by the file that does and what it writes: none of it is a stored address.</summary>
    private static readonly (string File, string Parse)[] OtherParses =
    [
        ("CucumberFeatureSynthesizer.cs", "Uri.TryCreate(url, UriKind.Absolute, out var uri)"),       // an attachment's address, in a Cucumber message
        ("InteractionRecord.cs", "new Uri(\"http://override.com\")"),                                 // a diagram marker's
        ("TrackingDiagramOverride.cs", "new Uri(\"http://override.com\")"),
        ("InteractionRecord.cs", "new Uri(AtUnknown(Uri))"),                                          // what history's rules 6 and 7 read
        ("MergeableReportReader.cs", "new Uri(\"about:blank\")"),                                     // what stands for an address a file does not hold
        ("MappedSpan.cs", "!System.Uri.TryCreate(before, UriKind.Absolute, out _)"),                  // what those rules read of a span's
        ("MappedSpan.cs", "System.Uri.TryCreate(before, UriKind.Absolute, out var then) ? then : new Uri(\"http://unknown/\")"),
        ("HistoryShapeRules.cs", "new Uri(\"http://localhost/\" + match.Value)"),                     // an escape in a consumer's rule
        ("CiReader.cs", "Uri.TryCreate(url, UriKind.Absolute, out var uri)"),                         // the CI server's
        ("ReportLinks.cs", "Uri.TryCreate(src, UriKind.Absolute, out var uri)"),                      // an image's, on BDDfy's page
        ("ReportLinks.cs", "new Uri(Path.GetFullPath(target))"),
        ("ExportCommand.cs", "Uri.TryCreate(args[i], UriKind.Absolute, out endpoint)"),               // an option's
    ];

    /// <summary>
    /// What stops the next reader: <see cref="RecordedUri"/> is what parses a stored address. It reads the tool, what the OTLP tap makes a call from,
    /// and all of <c>src/Kronikol</c> but the folders that make addresses (the SQL tracker, the trackers' own and the public helper on an ASP.NET request).
    /// </summary>
    [Fact]
    public void Nothing_else_parses_a_stored_address()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "Kronikol.sln")))
            root = root.Parent;
        var src = Path.Combine(root!.FullName, "src");
        var core = Path.Combine(src, "Kronikol");
        var files = Directory.EnumerateDirectories(core).Where(d => Path.GetFileName(d) is not ("Sql" or "Tracking" or "Extensions" or "bin" or "obj"))
            .SelectMany(d => Directory.EnumerateFiles(d, "*.cs", SearchOption.AllDirectories))
            .Concat(Directory.EnumerateFiles(core, "*.cs"))
            .Concat(Directory.EnumerateFiles(Path.Combine(src, "Kronikol.Tool"), "*.cs"))
            .Append(Path.Combine(src, "Kronikol.Extensions.Otlp", "MappedSpan.cs"))
            .Append(Path.Combine(src, "Kronikol.Extensions.Otlp", "SpanToInteractionMapper.cs")).ToArray();

        var lines = files.SelectMany(file => File.ReadLines(file).Select((line, i) => (File: Path.GetFileName(file), Number: i + 1, Line: line))).ToArray();
        var findings = lines.Where(l => ParsesAnAddress(l.File, l.Line)).Select(l => $"{l.File}:{l.Number}: {l.Line.Trim()}").ToArray();

        Assert.True(files.Length > 200, $"read {files.Length} files");
        Assert.True(findings.Length == 0, "Read a stored address with RecordedUri.Read or TryAbsolute:\n" + string.Join('\n', findings));
        Assert.All(OtherParses, o => Assert.True(lines.Any(l => l.File == o.File && l.Line.Contains(o.Parse, StringComparison.Ordinal)), $"{o.File} no longer holds {o.Parse}"));
    }

    /// <summary>Whether a line parses an address in what is left of it once its comment and its file's other parses are taken out.</summary>
    private static bool ParsesAnAddress(string file, string line)
    {
        line = Comment.Replace(line, "");
        foreach (var other in OtherParses.Where(o => o.File == file))
            line = line.Replace(other.Parse, "", StringComparison.Ordinal);
        return Parses.IsMatch(line);
    }

    // A Uri made with no type written shows by what it is made into, or by a scheme.
    private static readonly Regex Parses = new(@"\bUri\.(?:TryCreate|IsWellFormedUriString)\(|\bnew (?:System\.)?Uri(?:Builder)?\(|\bUri\??\s+\w+(?:\([^)]*\))?\s*=>?\s*new\(|\bnew\([$@]*""[A-Za-z][\w+.{}-]*://");
    private static readonly Regex Comment = new(@"(^|\s)//.*$");

    /// <summary>The guard's own test: each reader as 5.35.2 wrote it, in its own file, and what the guard must let by.</summary>
    [Theory]
    [InlineData("CallPairing.cs", "entry.Uri.Contains(\"://\", StringComparison.Ordinal) && Uri.TryCreate(entry.Uri, UriKind.Absolute, out var uri)", true)]
    [InlineData("InteractionRecord.cs", "var mended = System.Uri.TryCreate(Uri, UriKind.Absolute, out var absolute) ? null : SchemeMended(Uri);", true)]
    [InlineData("InteractionRecord.cs", "private static Uri Unknown(string uri) => new(\"http://unknown\" + (uri.StartsWith('/') ? uri : \"/\" + uri));", true)]
    [InlineData("MergeableReportReader.cs", "Uri: Uri.TryCreate(EndSpacesEscaped(GetString(element, \"uri\")), UriKind.RelativeOrAbsolute, out var uri) ? uri : new Uri(\"about:blank\"),", true)]
    [InlineData("MappedSpan.cs", "var uri = System.Uri.TryCreate(Uri, UriKind.Absolute, out var absolute) ? absolute : new Uri(\"http://unknown/\");", true)]
    [InlineData("SpanToInteractionMapper.cs", "if (host is null && Uri.TryCreate(url, UriKind.Absolute, out var parsed))", true)]
    [InlineData("Next.cs", "Uri address = new(entry.Uri);", true)]
    [InlineData("Next.cs", "return new($\"http://{host}{entry.Uri}\");", true)]
    [InlineData("MergeableReportReader.cs", "Uri: RecordedUri.Read(GetString(element, \"uri\")) ?? new Uri(\"about:blank\"),", false)]
    [InlineData("Next.cs", "/// (<c>new Uri(\"orders\", UriKind.Relative)</c> through a tracker)", false)]
    [InlineData("Next.cs", "var read = RecordedUri.Read(entry.Uri);", false)]
    public void The_guard_sees_a_parse(string file, string line, bool sees) => Assert.Equal(sees, ParsesAnAddress(file, line));

    // ─── Fixtures ──────────────────────────────────────────────

    private string Issue() => Report("Issue",
        [("http://h/search/foo%20", "{}"), ("spanner://p/foo%20", "{}"), ("http://h/foo%20/bar", "{}"), ("http://h/q?a=foo%20", "{}"), ("http://h/caf%C3%A9", "{}"), ("http://h/a%20b", "{}"),
            ("http://h/a%20b/menu%20", "{}"), ("orders/9 ", "{}"), ("http://h/a%7Cb", "{}"), ("http://h/100%20off", "{}"), ("orders/a b", "{}")]);

    private string Report(string name, params (string Uri, string Body)[][] scenarios) =>
        Written(name, scenarios.Length, scenarios.SelectMany((calls, s) => Calls("t" + s, calls, T0.AddSeconds(s))).ToArray());

    /// <summary>A data file of scenarios <c>t0</c> on, holding <paramref name="logs"/>.</summary>
    private string Written(string name, int scenarios, IReadOnlyList<RequestResponseLog> logs) => Written(name, Features(scenarios), logs, T0);

    private string Written(string name, Feature[] features, IReadOnlyList<RequestResponseLog> logs, DateTimeOffset start, DefaultDiagramsFetcher.DiagramAsCode[]? diagrams = null)
    {
        var written = ReportGenerator.GenerateTestRunReportData(features, start.UtcDateTime, start.UtcDateTime.AddMinutes(1), $"{name}_{Guid.NewGuid():N}.json", DataFormat.Json, diagrams, logs.ToArray(), suite: "Suite");
        var path = Path.Combine(_dir, $"{name}-{Guid.NewGuid():N}.json");
        File.Move(written, path);
        return path;
    }

    private static Feature[] Features(int scenarios) =>
    [
        new Feature
        {
            DisplayName = "Orders",
            Scenarios = Enumerable.Range(0, scenarios).Select(s => new Scenario { Id = "t" + s, DisplayName = "S" + s, Result = ExecutionResult.Passed, Duration = TimeSpan.FromSeconds(1) }).ToArray()
        }
    ];

    /// <summary>The folder of a run that made one call.</summary>
    private string Run(int hour, string address) => Folder(hour, Features(1), Calls("t0", [(address, "{}")], T0.AddHours(hour)).ToArray());

    /// <summary>The folder of a run, its fragment beside its report, which is what history compares.</summary>
    private string Folder(int hour, Feature[] features, RequestResponseLog[] logs, DefaultDiagramsFetcher.DiagramAsCode[]? diagrams = null)
    {
        var at = T0.AddHours(hour);
        var folder = Directory.CreateDirectory(Path.Combine(_dir, "run" + hour)).FullName;
        File.Move(Written("Run", features, logs, at, diagrams), Path.Combine(folder, "TestRunReport.json"));
        var built = HistoryRunBuilder.Build(features, logs, "Suite", null, at.AddMinutes(1), new HistoryBuildOptions { Durations = true, Shapes = true, ErrorKeys = true, Bridges = true });
        File.WriteAllText(Path.Combine(folder, HistoryFormat.FragmentFileName), HistoryFragment.Write(built.Roster, built.Run with { Generator = "5.35.3" }, "5.35.3", built.Shapes, built.RawCalls));
        return folder;
    }

    private static string Script => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "templates", "skills", "kronikol-test-debugging", "scripts", "query.py"));

    /// <summary>The same file under the version a merge asks for.</summary>
    private string Mergeable(string report)
    {
        var path = Path.ChangeExtension(report, ".mergeable.json");
        var text = File.ReadAllText(report);
        File.WriteAllText(path, "{\"mergeableFormatVersion\":1," + text[(text.IndexOf('{') + 1)..]);
        return path;
    }

    private static IEnumerable<RequestResponseLog> Calls(string testId, (string Uri, string Body)[] calls, DateTimeOffset at)
    {
        foreach (var (uri, body) in calls)
        {
            var pair = Guid.NewGuid();
            at = at.AddMilliseconds(10);
            var address = new Uri(uri, UriKind.RelativeOrAbsolute);
            yield return Call(testId, address, RequestResponseType.Request, null, pair, at);
            yield return Call(testId, address, RequestResponseType.Response, body, pair, at.AddMilliseconds(5)) with { StatusCode = HttpStatusCode.OK };
        }
    }

    private static RequestResponseLog Call(string testId, Uri uri, RequestResponseType type, string? body, Guid pair, DateTimeOffset at) =>
        new(testId, testId, HttpMethod.Get, body, uri, [], "Svc", "Caller", type, pair, pair, false) { Timestamp = at };

    private static string Query(params string[] args)
    {
        var output = new StringWriter();
        var error = new StringWriter();
        var exit = QueryCommand.Run(args, output, error);
        Assert.True(exit == 0, $"exit {exit}: {error}{output}");
        return output.ToString();
    }
}
