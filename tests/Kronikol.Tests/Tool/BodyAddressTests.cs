using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kronikol.Query;
using Kronikol.Reports;
using Kronikol.Tests.Compression;

namespace Kronikol.Tests.Tool;

/// <summary>
/// Two bodies whose hashes share their first eight digits are two bodies to every verb (#239, plans/BODY_ADDRESS_PLAN.md).
/// The pairs are real collisions between ordinary bodies, found by hashing numbered ones until two matched.
/// </summary>
public class BodyAddressTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("kronikol-body-address").FullName;

    public void Dispose()
    {
        try { Directory.Delete(_directory, recursive: true); } catch (IOException) { }
        GC.SuppressFinalize(this);
    }

    // Two lengths, as in the issue; one length, so comparing lengths tells nothing; two statements; two past 8,192 characters,
    // of one length too, so that nothing in their wrappers but the end of $z tells them apart.
    private const string Order = """{"orderId":"ord-0358859","quantity":3}""";
    private const string Payment = """{"paymentId":"pay-0005045","status":"DECLINED","reason":"insufficient funds","amount":12.5}""";
    private const string Approved = """{"id":"00276302","status":"APPROVED"}""";
    private const string Declined = """{"id":"00011820","status":"DECLINED"}""";
    private const string Select = "SELECT * FROM orders WHERE id = 194596";
    private const string Delete = "DELETE FROM carts WHERE id = 14346";
    private static readonly string BigOrder = """{"fill":"FILL","kind":"orders","n":"0110029"}""".Replace("FILL", new string('x', 9000));
    private static readonly string BigRefund = """{"fill":"FILL","kind":"refund","n":"0017975"}""".Replace("FILL", new string('x', 9000));

    public static TheoryData<string> Pairs => ["lengths", "one length", "statements", "large"];

    private static (string One, string Other) Pair(string name) => name switch
    {
        "lengths" => (Order, Payment),
        "one length" => (Approved, Declined),
        "statements" => (Select, Delete),
        _ => (BigOrder, BigRefund)
    };

    private static string Whole(string text) => Convert.ToHexStringLower(SHA1.HashData(Encoding.UTF8.GetBytes(text)));
    private static string Address(string text, int digits) => "b:" + Whole(text)[..digits];

    // ─── T1: the premise ───────────────────────────────────────

    [Theory, MemberData(nameof(Pairs))]
    public void T01_each_pair_is_two_texts_with_one_short_address(string pair)
    {
        var (one, other) = Pair(pair);
        Assert.NotEqual(one, other);
        Assert.Equal(Address(one, 8), Address(other, 8));
        Assert.NotEqual(Address(one, 16), Address(other, 16));
    }

    // ─── T2, T3, T13, T22: diff ────────────────────────────────

    [Theory, MemberData(nameof(Pairs))]
    public void T02_diff_compares_the_bodies_and_not_their_addresses(string pair)
    {
        var (one, other) = Pair(pair);
        var report = Write("one.json", Scenario(0, "One", Call(1, "a", one)), Scenario(1, "Other", Call(2, "a", other)));

        var text = Answer("diff", report, "s0/i1", "s1/i1");
        Assert.DoesNotContain("byte-identical", text);
        Assert.Contains($"- s0/i1  {Address(one, 16)}  ", text);
        Assert.Contains($"+ s1/i1  {Address(other, 16)}  ", text);

        Assert.True(int.Parse(Answer("diff", report, "s0/i1", "s1/i1", "--count")) > 0);
        var json = JsonNode.Parse(Answer("diff", report, "s0/i1", "s1/i1", "--json"))!;
        Assert.Null(json["byteIdentical"]);
        Assert.NotEmpty(json["items"]!.AsArray());
    }

    [Theory, MemberData(nameof(Pairs))]
    public void T03_two_runs_print_two_bodies_under_two_addresses(string pair)
    {
        var (one, other) = Pair(pair);
        var old = Write("old.json", Scenario(0, "Same", Call(1, "a", one)));
        var @new = Write("new.json", Scenario(0, "Same", Call(1, "a", other)));

        var text = Answer("diff", old, @new, "--body", "s0/i1");
        Assert.DoesNotContain("byte-identical", text);
        Assert.Contains($"- old.json s0/i1  {Address(one, 16)}  ", text);
        Assert.Contains($"+ new.json s0/i1  {Address(other, 16)}  ", text);

        var json = JsonNode.Parse(Answer("diff", old, @new, "--body", "s0/i1", "--json"))!;
        Assert.Null(json["byteIdentical"]);
        Assert.Equal(Address(one, 16), (string?)json["left"]!["bodyHash"]);
        Assert.Equal(Address(other, 16), (string?)json["right"]!["bodyHash"]);
    }

    [Fact]
    public void T03b_two_runs_print_one_body_under_one_address_whatever_length_each_needs()
    {
        // Alone in the old run, so eight digits there; beside the other in the new one, so sixteen.
        var old = Write("old.json", Scenario(0, "Same", Call(1, "a", Approved)));
        var @new = Write("new.json", Scenario(0, "Same", Call(1, "a", Approved)), Scenario(1, "More", Call(2, "a", Declined)));

        var text = Answer("diff", old, @new, "--body", "s0/i1");
        Assert.Contains("byte-identical", text);
        Assert.Contains($"- old.json s0/i1  {Address(Approved, 16)}", text);
        Assert.Contains($"+ new.json s0/i1  {Address(Approved, 16)}", text);

        var json = JsonNode.Parse(Answer("diff", old, @new, "--body", "s0/i1", "--json"))!;
        Assert.True((bool)json["byteIdentical"]!);
        Assert.Equal((string?)json["left"]!["bodyHash"], (string?)json["right"]!["bodyHash"]);
    }

    [Fact]
    public void T03c_two_runs_never_print_one_address_as_the_start_of_another_bodys()
    {
        var old = Write("old.json", Scenario(0, "Same", Call(1, "a", Approved)));
        var @new = Write("new.json", Scenario(0, "Same", Call(1, "a", Declined)), Scenario(1, "More", Call(2, "a", Approved)));

        var text = Answer("diff", old, @new, "--body", "s0/i1");
        Assert.Contains($"- old.json s0/i1  {Address(Approved, 16)}  ", text);
        Assert.Contains($"+ new.json s0/i1  {Address(Declined, 16)}  ", text);
    }

    [Fact]
    public void T03d_a_damaged_side_keeps_the_address_its_report_knows_it_by()
    {
        // What can be read of it hashes to something else, which no command of its report would find.
        var old = Write("old.json", Scenario(0, "Same", Call(1, "a", Wrap(BigOrder))));
        var @new = Write("new.json", Scenario(0, "Same", Call(1, "a", Damaged(BigOrder, Address(BigOrder, 8)))));

        var json = JsonNode.Parse(Answer("diff", old, @new, "--body", "s0/i1", "--json"))!;
        var (left, right) = ((string)json["left"]!["bodyHash"]!, (string)json["right"]!["bodyHash"]!);
        Assert.NotEqual(left, right);
        Assert.StartsWith(Address(BigOrder, 8) + "  ", Answer("body", old, left, "--keys"));
        Assert.StartsWith(Address(BigOrder, 8) + "  ", Answer("body", @new, right, "--keys"));
    }

    [Fact]
    public void T13_diff_pairs_each_statement_with_itself()
    {
        var old = Write("old.json", Scenario(0, "Same", Statement(1, Select, """["first"]"""), Statement(2, Delete, """["second"]""")));
        var @new = Write("new.json", Scenario(0, "Same", Statement(1, Delete, """["third"]"""), Statement(2, Select, """["fourth"]""")));

        Assert.Contains("""$[0]: "first" → "fourth" """.TrimEnd(), Answer("diff", old, @new, "--body", "s0/i1"));
        Assert.Contains("""$[0]: "second" → "third" """.TrimEnd(), Answer("diff", old, @new, "--body", "s0/i3"));
    }

    [Theory]
    [InlineData("""{"a":1,"b":2}""", """{ "a": 1, "b": 2 }""")]
    [InlineData("""{"a":1,"b":2}""", """{"b":2,"a":1}""")]
    [InlineData("""{"a":1}""", """{"a":1.0}""")]
    [InlineData("one\ntwo", "one\r\ntwo")]
    public void T22_diff_says_when_only_the_writing_differs(string one, string other)
    {
        var report = Write("one.json", Scenario(0, "One", Call(1, "a", one)), Scenario(1, "Other", Call(2, "a", other)));

        var text = Answer("diff", report, "s0/i1", "s1/i1");
        Assert.Contains("the bytes differ, but no value does: the two are only written differently", text);
        // Not even with a "not" before it: whoever looks for the verdict finds it in the answer for two equal bodies alone.
        Assert.DoesNotContain("byte-identical", text);
        Assert.DoesNotContain("0 paths differ", text);
        // --out writes both pretty-printed, so it cannot show the difference and is not offered.
        Assert.DoesNotContain("--out", text);
        Assert.Equal("0", Answer("diff", report, "s0/i1", "s1/i1", "--count").Trim());
        var json = JsonNode.Parse(Answer("diff", report, "s0/i1", "s1/i1", "--json"))!;
        Assert.False((bool)json["byteIdentical"]!);
        Assert.Equal(0, (int)json["total"]!);
        Assert.Empty(json["items"]!.AsArray());
    }

    [Theory]
    [InlineData("""{"id":7,"status":"FAILED"}""", """{"id":7,"status":"OK","status":"FAILED"}""", "$.status: \"FAILED\" → \"OK\", \"FAILED\"")]
    [InlineData("""{"id":7,"status":"OK","status":"FAILED"}""", """{"id":7,"status":"FAILED"}""", "$.status: \"OK\", \"FAILED\" → \"FAILED\"")]
    [InlineData("""{"a":1,"a":2}""", """{"a":2,"a":1}""", "$.a: 1, 2 → 2, 1")]
    public void T22c_a_key_one_body_repeats_is_a_difference(string one, string other, string row)
    {
        // JSON allows it, and reading a key by its name sees the last of them alone.
        var report = Write("twice.json", Scenario(0, "One", Call(1, "a", one)), Scenario(1, "Other", Call(2, "a", other)));

        var text = Answer("diff", report, "s0/i1", "s1/i1");
        Assert.Contains(row, text);
        Assert.Contains("1 paths differ", text);
        Assert.Equal("1", Answer("diff", report, "s0/i1", "s1/i1", "--count").Trim());
    }

    [Fact]
    public void T22d_a_key_both_bodies_repeat_alike_is_none()
    {
        var report = Write("alike.json", Scenario(0, "One", Call(1, "a", """{"a":1,"a":2,"b":3}""")), Scenario(1, "Other", Call(2, "a", """{"a":1.0,"a":2,"b":4}""")));
        Assert.Equal("1", Answer("diff", report, "s0/i1", "s1/i1", "--count").Trim());
        Assert.Contains("$.b: 3 → 4", Answer("diff", report, "s0/i1", "s1/i1"));
    }

    // ─── T4, T5, T6, T22: body, http and the address ───────────

    [Fact]
    public void T04_body_prints_the_payload_the_call_carried()
    {
        var report = Both();
        Assert.Equal("APPROVED", LastLine(Answer("body", report, "s0/i1", "--path", "$.status")));
        Assert.Equal("DECLINED", LastLine(Answer("body", report, "s1/i1", "--path", "$.status")));
        Assert.Contains("at 1 address(es)", Answer("body", report, "s1/i1"));
        Assert.DoesNotContain("in this report", Answer("http", report, "s1/i1"));
    }

    [Theory]
    [InlineData("body")]
    [InlineData("http")]
    [InlineData("diff")]
    public void T05_an_address_two_bodies_share_is_refused_and_each_is_named(string verb)
    {
        var report = Both();
        string[] args = verb == "diff" ? [verb, report, Address(Approved, 8), "s0/i1"] : [verb, report, Address(Approved, 8)];

        var (output, error, exit) = Query(args);
        Assert.Equal(2, exit);
        Assert.Equal("", output);
        Assert.Contains($"{Address(Approved, 8)} is 2 different bodies in this report", error);
        Assert.Contains($"  {Address(Approved, 16)}  37 B  s0/i1  (the response to s0/i0)", error);
        Assert.Contains($"  {Address(Declined, 16)}  37 B  s1/i1  (the response to s1/i0)", error);

        foreach (var (longer, status) in new[] { (Address(Approved, 16), "APPROVED"), (Address(Declined, 16), "DECLINED") })
        {
            if (verb == "diff")
                Assert.Equal(status == "APPROVED", Answer("diff", report, longer, "s0/i1").Contains("byte-identical"));
            else
                Assert.Equal(status, LastLine(Answer(verb, report, longer, "--path", "$.status")));
        }
    }

    [Fact]
    public void T05b_the_refusal_is_of_the_kind_ambiguous()
    {
        var (output, _, exit) = Query("diff", Both(), Address(Approved, 8), "s0/i1", "--json");
        Assert.Equal(2, exit);
        Assert.Equal("ambiguous", (string?)JsonNode.Parse(output)!["error"]!["kind"]);
    }

    [Fact]
    public void T06_any_longer_form_finds_the_body_and_nothing_else_does()
    {
        var alone = Write("alone.json", Scenario(0, "Alone", Call(1, "a", Declined)));
        foreach (var digits in new[] { 8, 9, 16, 39, 40 })
            Assert.StartsWith(Address(Declined, 8) + "  ", Answer("body", alone, Address(Declined, digits)));
        Assert.StartsWith(Address(Declined, 8) + "  ", Answer("body", alone, Address(Declined, 16).ToUpperInvariant()));

        // Where two bodies share the eight, the report prints sixteen, and any form that tells them apart is enough.
        var both = Both();
        foreach (var digits in new[] { 9, 15, 16, 17, 40 })
            Assert.StartsWith(Address(Declined, 16) + "  ", Answer("body", both, Address(Declined, digits)));

        foreach (var wrong in new[] { Address(Declined, 7), Address(Declined, 40) + "0", Address(Approved, 16), "b:e57c72zz", "b:" })
        {
            var (output, error, exit) = Query("body", alone, wrong);
            Assert.Equal((2, ""), (exit, output));
            Assert.Contains($"No body {wrong} in this report.", error);
        }
    }

    [Fact]
    public void T22b_no_footer_of_body_names_a_flag_body_refuses()
    {
        var report = Both();
        Assert.DoesNotContain("--body", Answer("body", report, "s0/i1", "--keys"));
        Assert.Contains("--body for all", Answer("http", report, "s0/i1", "--keys"));
    }

    [Theory]
    [InlineData("body")]
    [InlineData("http")]
    public void T22e_the_footer_of_keys_names_a_way_to_the_whole_body_that_works(string verb)
    {
        // Past the budget the whole body is refused, and a file is the way to it.
        var report = Write("big.json", Scenario(0, "Big", Call(1, "a", BigOrder)));
        var footer = LastLine(Answer(verb, report, "s0/i1", "--keys"));
        Assert.Contains("--out F for all 8.8 KB", footer);
        Assert.DoesNotContain("--body", footer);
        Assert.DoesNotContain("without --keys", footer);
        Assert.DoesNotContain("--out F for all", LastLine(Answer(verb, report, "s0/i1", "--keys", "--max-bytes", "0")));
    }

    // ─── T7 to T12, T14: the verbs that read bodies in bulk ────

    [Fact]
    public void T07_grep_searches_both_bodies()
    {
        var report = Both(Order, Payment);
        Assert.Contains($"{Address(Approved, 16)} 37 B", Answer("grep", report, "APPROVED"));
        Assert.Contains($"{Address(Declined, 16)} 37 B", Answer("grep", report, "\"DECLINED\"}"));
        Assert.Contains("2 hits", Answer("grep", report, "\"id\""));
        Assert.Contains("$.quantity = 3", Answer("grep", report, "3", "--number"));
        Assert.Contains("$.amount = 12.5", Answer("grep", report, "12.5", "--number"));
    }

    [Fact]
    public void T08_values_reads_each_calls_own_body()
    {
        var text = Answer("values", Both(), "--path", "$.status");
        Assert.Contains("2 response bodies (2 distinct bodies)", text);
        Assert.Matches("\"APPROVED\" +×1 +s0/i1", text);
        Assert.Matches("\"DECLINED\" +×1 +s1/i1", text);
    }

    [Theory]
    [InlineData("APPROVED", "s0/i0")]
    [InlineData("DECLINED", "s1/i0")]
    public void T09_where_keeps_the_calls_whose_own_body_matches(string status, string call)
    {
        var json = JsonNode.Parse(Answer("interactions", Both(), "--where", $"$.status = {status}", "--json"))!;
        Assert.Equal([call], json["items"]!.AsArray().Select(i => (string?)i!["address"]));
    }

    [Fact]
    public void T10_group_by_tells_two_statements_and_two_bodies_apart()
    {
        var report = Write("sql.json", Scenario(0, "Same", Statement(1, Select, Approved), Statement(2, Delete, Declined)));
        var routes = JsonNode.Parse(Answer("interactions", report, "--group-by", "route", "--json"))!["items"]!.AsArray();
        Assert.Equal(2, routes.Count);
        Assert.All(routes, r => Assert.Equal(1, (int)r!["calls"]!));

        var service = Assert.Single(JsonNode.Parse(Answer("interactions", report, "--group-by", "service", "--json"))!["items"]!.AsArray());
        Assert.Equal(2, (int)service!["bodies"]!);
    }

    [Fact]
    public void T11_group_folds_only_requests_with_one_body()
    {
        var report = Write("twice.json", Scenario(0, "Twice", [Entry(1, "Request", "a", Approved)], [Entry(2, "Request", "a", Declined)]));
        Assert.Contains("2 groups", Answer("interactions", report, "--group"));
    }

    [Fact]
    public void T12_compare_counts_and_names_the_body_that_differs()
    {
        var text = Answer("compare", Both(), "s0", "s1");
        Assert.Contains("bodies: 1 vs 1, 0 byte-identical", text);
        Assert.Contains("first differing body: diff s0/i1 s1/i1", text);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void T14_the_counts_of_distinct_bodies_count_the_texts(bool compressed)
    {
        var report = Write("large.json", Scenario(0, "One", Call(1, "a", Body(BigOrder, compressed))), Scenario(1, "Other", Call(2, "a", Body(BigRefund, compressed))),
            Scenario(2, "Again", Call(3, "a", Body(BigOrder, compressed))));

        Assert.Equal(2, (int)JsonNode.Parse(Answer("summary", report, "--json"))!["run"]!["distinctBodies"]!);
        var bodies = JsonNode.Parse(Answer("sizes", report, "--json"))!["items"]!.AsArray().Single(i => (string?)i!["part"] == "bodies")!;
        Assert.Equal((3, 2), ((int)bodies["count"]!, (int)bodies["distinct"]!));
    }

    // ─── T15 to T18: bodies stored compressed ──────────────────

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void T15_two_compressed_bodies_on_one_address_are_two(bool krkl)
    {
        var report = Write("wrapped.json", Scenario(0, "One", Call(1, "a", Wrap(BigOrder))), Scenario(1, "Other", Call(2, "a", Wrap(BigRefund))));
        // Read back from the copy the scan decoded and not from the file. Kronikol writes no such file, and reads one.
        if (krkl)
            report = KrklReports.WriteKrkl(report, Path.Combine(_directory, "krkl"));

        var diff = Answer("diff", report, "s0/i1", "s1/i1");
        Assert.Contains("""$.kind: "orders" → "refund" """.TrimEnd(), diff);
        Assert.Equal("orders", LastLine(Answer("body", report, "s0/i1", "--path", "$.kind")));
        Assert.Equal("refund", LastLine(Answer("body", report, "s1/i1", "--path", "$.kind")));
        Assert.Contains("is 2 different bodies in this report", Query("body", report, Address(BigOrder, 8)).Error);
        Assert.Equal("refund", LastLine(Answer("body", report, Address(BigRefund, 16), "--path", "$.kind")));
    }

    [Fact]
    public void T16_one_text_stored_in_two_forms_is_one_body_at_every_address_in_file_order()
    {
        // The plain one lies between the others: the two compressed ones are one before the plain one joins them.
        var report = Write("forms.json", Scenario(0, "Level 9", Call(1, "a", Wrap(BigOrder, CompressionLevel.SmallestSize))), Scenario(1, "Plain", Call(2, "a", BigOrder)),
            Scenario(2, "Level 1", Call(3, "a", Wrap(BigOrder, CompressionLevel.Fastest))));

        using var index = ReportScanner.Scan(report);
        var body = Assert.Single(index.Bodies);
        Assert.Equal(Address(BigOrder, 8), body.Key);
        Assert.Equal(["s0/i1", "s1/i1", "s2/i1"], body.Value.Occurrences);
        Assert.All(index.Scenarios, s => Assert.Equal(body.Key, s.Interactions[1].BodyHash));
        // Whichever of the calls is asked for, its body is the one all three carried.
        Assert.All(["s0/i1", "s1/i1", "s2/i1"], call => Assert.Contains("at 3 address(es)", Answer("body", report, call)));
    }

    [Fact]
    public void T17_a_scan_inflates_nothing_where_no_address_is_shared()
    {
        var large = """{"fill":"FILL"}""".Replace("FILL", new string('y', 4_000_000));
        // Text that hardly compresses, so a long payload, whose plus signs this file has escaped: its end is read and no more.
        var noise = new string(new Random(1).GetItems<char>("0123456789abcdef", 600_000));
        var report = Write("quiet.json", Scenario(0, "One", Call(1, "a", Wrap(large)), Call(2, "a", Wrap(noise))), Scenario(1, "Again", Call(3, "a", Wrap(large))));
        ReportScanner.Scan(report).Dispose();

        var before = GC.GetAllocatedBytesForCurrentThread();
        using var index = ReportScanner.Scan(report);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal(2, index.Bodies.Count);
        Assert.Equal(0, index.PayloadOpens);
        Assert.True(allocated < 1_000_000, $"the scan allocated {allocated:N0} bytes over bodies that decode to 8 MB");
    }

    [Fact]
    public void T18_a_damaged_payload_is_no_other_body_and_keeps_the_digits_its_wrapper_gives()
    {
        // Two of them, so both read as the same nothing, each beside the body whose address it carries.
        var report = Write("damaged.json", Scenario(0, "Order", Call(1, "a", Wrap(BigOrder))), Scenario(1, "Refund", Call(2, "a", Damaged(BigRefund, Address(BigRefund, 8)))),
            Scenario(2, "Declined", Call(3, "a", Declined)), Scenario(3, "Damaged", Call(4, "a", Damaged(BigRefund, Address(Declined, 8)))));

        using var index = ReportScanner.Scan(report);
        Assert.Equal(4, index.Bodies.Count);
        Assert.StartsWith(Address(BigRefund, 8), index.Scenarios[1].Interactions[1].BodyHash);
        Assert.StartsWith(Address(Declined, 8), index.Scenarios[3].Interactions[1].BodyHash);

        Assert.Equal("orders", LastLine(Answer("body", report, "s0/i1", "--path", "$.kind")));
        Assert.DoesNotContain("orders", Answer("body", report, "s1/i1", "--path", "$.kind"));
        Assert.Equal("DECLINED", LastLine(Answer("body", report, "s2/i1", "--path", "$.status")));
        Assert.Contains("is 2 different bodies in this report", Query("body", report, Address(BigOrder, 8)).Error);
        Answer("body", report, index.Scenarios[1].Interactions[1].BodyHash!);
    }

    [Fact]
    public void T18b_a_wrapper_without_an_address_or_a_length_is_the_body_its_text_is()
    {
        JsonObject Changed(Action<JsonObject> change)
        {
            var wrapper = (JsonObject)Wrap(BigOrder);
            change(wrapper);
            return wrapper;
        }

        var report = Write("odd.json", Scenario(0, "Plain", Call(1, "a", BigOrder)), Scenario(1, "No $h", Call(2, "a", Changed(w => w.Remove("$h")))),
            Scenario(2, "No address", Call(3, "a", Changed(w => w["$h"] = "c118"))), Scenario(3, "No $n", Call(4, "a", Changed(w => w.Remove("$n")))));

        using var index = ReportScanner.Scan(report);
        Assert.Equal(["s0/i1", "s1/i1", "s2/i1", "s3/i1"], Assert.Single(index.Bodies).Value.Occurrences);
    }

    [Theory]
    [InlineData("space after it", false)]
    [InlineData("much space after it", false)]
    [InlineData("lines", false)]
    [InlineData("escaped", false)]
    [InlineData("escaped slashes", false)]
    [InlineData("space after it", true)]
    [InlineData("lines", true)]
    [InlineData("escaped", true)]
    public void T18c_however_a_payload_is_spelled_the_scan_knows_its_text_without_inflating_it(string spelling, bool shared)
    {
        // JSON may escape any character of the base64, as System.Text.Json does with a plus sign unless told not to, and base64
        // may hold white space. Kronikol writes neither. Two spellings of one text are one body before anything is inflated.
        var z = (string)((JsonObject)Wrap(BigOrder))["$z"]!;
        var spelled = spelling switch
        {
            "space after it" => z + "    ",
            "much space after it" => z + new string(' ', 40),
            "lines" => string.Join("\\r\\n", z.Chunk(10).Select(line => new string(line))),
            "escaped" => string.Concat(z.Select(c => $"\\u{(int)c:X4}")),
            _ => z.Replace("/", "\\/")
        };
        var scenarios = new List<JsonObject> { Scenario(0, "Spelled", Call(1, "a", Wrap(BigOrder))), Scenario(1, "Plain", Call(2, "a", Wrap(BigOrder))) };
        if (shared)
            scenarios.Add(Scenario(2, "Other", Call(3, "a", Wrap(BigRefund))));
        var report = Write("spelled.json", [.. scenarios]);
        var text = File.ReadAllText(report);
        var at = text.IndexOf(JsonValue.Create(z).ToJsonString(), StringComparison.Ordinal);
        File.WriteAllText(report, text[..at] + "\"" + spelled + "\"" + text[(at + JsonValue.Create(z).ToJsonString().Length)..]);

        using var index = ReportScanner.Scan(report);
        Assert.Equal(shared ? 2 : 1, index.Bodies.Count);
        Assert.Equal(["s0/i1", "s1/i1"], index.Bodies[Address(BigOrder, shared ? 16 : 8)].Occurrences);
        Assert.Equal(shared ? 1 : 0, index.PayloadOpens);
        Assert.Equal("orders", LastLine(Answer("body", report, "s0/i1", "--path", "$.kind")));
    }

    [Fact]
    public void T18d_two_payloads_under_one_wrong_address_have_an_address_each()
    {
        // Each keeps the eight digits its wrapper gives, and the two texts share the first eight of their own hashes as well.
        JsonObject Wrong(string text)
        {
            var wrapper = (JsonObject)Wrap(text);
            wrapper["$h"] = "b:00000000";
            return wrapper;
        }
        var report = Write("wrong.json", Scenario(0, "Order", Call(1, "a", Wrong(BigOrder))), Scenario(1, "Refund", Call(2, "a", Wrong(BigRefund))));

        Assert.Contains("2 distinct bodies", Answer("summary", report));
        Assert.Equal("orders", LastLine(Answer("body", report, "s0/i1", "--path", "$.kind")));
        Assert.Equal("refund", LastLine(Answer("body", report, "s1/i1", "--path", "$.kind")));
        var refused = Query("body", report, "b:00000000");
        Assert.Equal(2, refused.Exit);
        foreach (var address in refused.Error.Split('\n').Where(l => l.StartsWith("  b:", StringComparison.Ordinal)).Select(l => l.Trim().Split(' ')[0]))
            Assert.StartsWith(address + "  ", Answer("body", report, address));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void T23_a_body_of_the_background_block_is_filed_for_no_call(bool backgroundFirst)
    {
        // Kronikol writes the block after the features; a report that has it first must not hand its last body to the next call.
        var features = new JsonArray(new JsonObject { ["name"] = "F", ["scenarios"] = new JsonArray(Scenario(0, "One", Call(1, "a", Approved))) });
        var background = new JsonObject { ["interactions"] = new JsonArray([.. Call(2, "b", Declined)]) };
        var root = new JsonObject { ["formatVersion"] = 1, ["kronikolVersion"] = "5.35.2" };
        foreach (var (key, value) in backgroundFirst ? new[] { ("background", (JsonNode)background), ("features", features) } : [("features", features), ("background", background)])
            root[key] = value;
        var report = Path.Combine(_directory, "background.json");
        File.WriteAllText(report, root.ToJsonString());

        using var index = ReportScanner.Scan(report);
        var body = Assert.Single(index.Bodies);
        Assert.Equal(Address(Approved, 8), body.Key);
        Assert.Equal(["s0/i1"], body.Value.Occurrences);
        Assert.Null(index.Scenarios[0].Interactions[0].BodyHash);
        Assert.Equal(2, index.BackgroundInteractions.Count);
    }

    [Fact]
    public void T23b_a_body_of_a_call_outside_every_scenario_is_filed_for_no_other()
    {
        // No Kronikol writes one. Its body must not reach the first call that carries none of its own.
        var root = new JsonObject
        {
            ["formatVersion"] = 1, ["kronikolVersion"] = "5.35.2", ["httpInteractions"] = new JsonArray([.. Call(2, "b", Declined)]),
            ["features"] = new JsonArray(new JsonObject { ["name"] = "F", ["scenarios"] = new JsonArray(Scenario(0, "One", Call(1, "a", Approved))) })
        };
        var report = Path.Combine(_directory, "outside.json");
        File.WriteAllText(report, root.ToJsonString());

        using var index = ReportScanner.Scan(report);
        Assert.Equal(["s0/i1"], Assert.Single(index.Bodies).Value.Occurrences);
        Assert.Null(index.Scenarios[0].Interactions[0].BodyHash);
    }

    // ─── T19, T20: how many digits ─────────────────────────────

    [Fact]
    public void T19_an_address_is_as_long_as_the_bodies_that_share_its_start_need()
    {
        var one = new BodyDigest(0x1111_1111_2222_2222, 0x3333_3333_3333_3333, 0x4444_4444);
        var sharesEight = one with { High = 0x1111_1111_5555_5555 };
        var sharesSixteen = one with { Low = 0x6666_6666 };

        Assert.Equal(8, BodyDigest.DigitsFor([one]));
        Assert.Equal(16, BodyDigest.DigitsFor([one, sharesEight]));
        Assert.Equal(40, BodyDigest.DigitsFor([one, sharesSixteen]));
        Assert.Equal(40, BodyDigest.DigitsFor([one, sharesEight, sharesSixteen]));
        Assert.Equal("b:11111111", one.Address());
        Assert.Equal("b:1111111122222222", one.Address(16));
        Assert.Equal("b:1111111122222222333333333333333344444444", one.Address(40));
    }

    [Fact]
    public void T20_the_checked_in_reports_keep_their_eight_digit_addresses()
    {
        var reports = Directory.EnumerateFiles(Path.Combine(AppContext.BaseDirectory, "TestData"), "*", SearchOption.AllDirectories)
            .Where(f => f.EndsWith(".krkl", StringComparison.Ordinal) || f.EndsWith(".mergeable.json", StringComparison.Ordinal) || f.EndsWith("TestRunReport.pin.json", StringComparison.Ordinal))
            .ToList();

        var addresses = 0;
        foreach (var report in reports)
        {
            using var index = ReportScanner.Scan(report);
            Assert.All(index.Bodies.Keys, address => Assert.Equal(10, address.Length));
            addresses += index.Bodies.Count;
        }
        Assert.True(addresses > 40, $"{reports.Count} reports with {addresses} bodies prove nothing");
    }

    // ─── T21: the script ───────────────────────────────────────

    [Fact]
    public void T21_the_fallback_script_finds_both_bodies_under_the_addresses_the_tool_prints()
    {
        Assert.SkipWhen(!PythonProbe.IsAvailable, "no python on PATH");
        var script = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "templates", "skills", "kronikol-test-debugging", "scripts", "query.py"));

        var both = PythonProbe.Run(script, "grep", Both(), "\"id\"");
        Assert.Contains($"{Address(Approved, 16)} 37 B", both);
        Assert.Contains($"{Address(Declined, 16)} 37 B", both);

        var alone = PythonProbe.Run(script, "grep", Write("alone.json", Scenario(0, "Alone", Call(1, "a", Declined))), "\"id\"");
        Assert.Contains($"{Address(Declined, 8)} 37 B", alone);
    }

    [Fact]
    public void T21b_the_fallback_script_searches_past_a_body_that_is_no_utf8()
    {
        Assert.SkipWhen(!PythonProbe.IsAvailable, "no python on PATH");
        var script = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "templates", "skills", "kronikol-test-debugging", "scripts", "query.py"));

        // Half a surrogate pair, which JSON can spell and UTF-8 cannot: every body is hashed to know which share an address.
        var report = Write("half.json", Scenario(0, "Half", Call(1, "a", "HALF")), Scenario(1, "Other", Call(2, "a", Declined)));
        File.WriteAllText(report, File.ReadAllText(report).Replace("HALF", @"\ud800"));

        Assert.Contains($"{Address(Declined, 8)} 37 B", PythonProbe.Run(script, "grep", report, "DECLINED"));
    }

    // ─── Reports ───────────────────────────────────────────────

    /// <summary>One call in each of two scenarios, answered with the two bodies of one length; <paramref name="more"/> follow.</summary>
    private string Both(params string[] more) =>
        Write("both.json", [Scenario(0, "One", Call(1, "a", Approved)), Scenario(1, "Other", Call(2, "a", Declined)),
            .. more.Select((body, i) => Scenario(2 + i, "More", Call(3 + i, "a", body)))]);

    private static JsonNode Body(string text, bool compressed) => compressed ? Wrap(text) : JsonValue.Create(text);

    private static JsonNode Wrap(string text, CompressionLevel level = CompressionLevel.Optimal)
    {
        using var output = new MemoryStream();
        using (var gzip = new GZipStream(output, level, leaveOpen: true))
            gzip.Write(Encoding.UTF8.GetBytes(text));
        return new JsonObject { ["$h"] = Address(text, 8), ["$n"] = text.Length, ["$z"] = Convert.ToBase64String(output.ToArray()) };
    }

    /// <summary><paramref name="text"/> under <paramref name="address"/>, cut so short that nothing of it can be read.</summary>
    private static JsonObject Damaged(string text, string address)
    {
        var wrapper = (JsonObject)Wrap(text);
        wrapper["$h"] = address;
        wrapper["$z"] = ((string)wrapper["$z"]!)[..40];
        return wrapper;
    }

    private static JsonObject Entry(int call, string type, string service, JsonNode? body, string method = "GET", string? category = null)
    {
        var entry = new JsonObject
        {
            ["type"] = type, ["method"] = method, ["uri"] = $"http://{service}/x", ["serviceName"] = service, ["callerName"] = "test",
            ["requestResponseId"] = $"00000000-0000-0000-0000-{call:D12}", ["stepPath"] = null, ["content"] = body
        };
        if (category is not null)
            entry["dependencyCategory"] = category;
        if (type == "Response")
            entry["statusCode"] = 200;
        return entry;
    }

    private static JsonObject[] Call(int call, string service, JsonNode response) => [Entry(call, "Request", service, null), Entry(call, "Response", service, response)];

    private static JsonObject[] Statement(int call, string sql, string rows) =>
        [Entry(call, "Request", "db", sql, "QUERY", "Sql"), Entry(call, "Response", "db", rows, "QUERY", "Sql")];

    private static JsonObject Scenario(int number, string name, params JsonObject[][] calls) => new()
    {
        ["id"] = $"t{number}", ["stableId"] = $"{number:x16}", ["name"] = name, ["result"] = "Passed", ["durationSeconds"] = 1, ["steps"] = new JsonArray(),
        ["httpInteractions"] = new JsonArray([.. calls.SelectMany(c => c)])
    };

    private string Write(string file, params JsonObject[] scenarios)
    {
        var path = Path.Combine(_directory, file);
        File.WriteAllText(path, new JsonObject
        {
            ["formatVersion"] = 2, ["kronikolVersion"] = "5.35.2", ["suite"] = "s", ["startTime"] = "2026-12-27T10:00:00Z", ["endTime"] = "2026-12-27T10:01:00Z",
            ["features"] = new JsonArray(new JsonObject { ["name"] = "F", ["scenarios"] = new JsonArray([.. scenarios]) })
        }.ToJsonString());
        return path;
    }

    private static string LastLine(string output) => output.TrimEnd().Split('\n')[^1].TrimEnd('\r');

    private static string Answer(params string[] args)
    {
        var (output, error, exit) = Query(args);
        Assert.True(exit == 0, $"{string.Join(' ', args)} exited {exit}: {error}");
        return output;
    }

    private static (string Output, string Error, int Exit) Query(params string[] args)
    {
        var output = new StringWriter();
        var error = new StringWriter();
        var exit = QueryCommand.Run(args, output, error);
        return (output.ToString(), error.ToString(), exit);
    }
}
