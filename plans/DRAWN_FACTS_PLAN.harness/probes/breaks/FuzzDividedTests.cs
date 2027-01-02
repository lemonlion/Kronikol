using System.Text;
using System.Text.Json;
using Kronikol.Ingestion;
using Kronikol.PlantUml;
using Kronikol.Query;
using Kronikol.Tool;
using Kronikol.Tracking;
namespace Kronikol.Tests.Lab;

[Collection("DiagramsFetcher")]
public class FuzzDividedTests
{
    static readonly string[] Bits = ["~/orders", "[class~=\"active\"]", "'quoted'", "O'Brien", "customers'", "**bold**", "<b>t</b>", "<color:red>x</color>", "<U+0041>", "<font size=2>", "\n", "\n", "\"", "\"\"", "{", "}", "\"id\": 1,", "==", "&#39;", "a b c", "HttpStatusCode.OK", "💥", "\\", "\\\"", "it isn't", "1,234", "…", "...", "✓", "✗", "-", "--", "//a//b", "\t", "  ", "expected", "[", "]", "|", "#", "* "];
    static string Text(Random random, int max) { var sb = new StringBuilder(); for (var i = random.Next(1, max); i > 0; i--) { sb.Append(Bits[random.Next(Bits.Length)]); if (random.Next(2) == 0) sb.Append(' '); } return sb.ToString(); }

    [Fact]
    public void Every_ingested_assertion_is_listed_once()
    {
        var seed = int.Parse(Environment.GetEnvironmentVariable("FUZZ_SEED") ?? "1"); var random = new Random(seed); var wrong = new List<string>(); var made = 0;
        for (var run = 0; run < 12; run++)
        {
            var folder = Directory.CreateTempSubdirectory("fuzz-ingest").FullName; var at = new DateTimeOffset(2026, 1, 1, 10, 0, 0, TimeSpan.Zero); var n = random.Next(5, 90);
            var records = new List<TestRunRecord> { new() { Event = "start", TestId = "t", TestName = "places", Feature = "f", Timestamp = at } };
            for (var i = 0; i < n; i++)
            {
                if (random.Next(4) == 0) records.Add(new TestRunRecord { Event = "step", TestId = "t", Text = "step " + i, Timestamp = at.AddMilliseconds(10 * i), DurationMs = random.Next(1, 25) });
                var failed = random.Next(3) == 0;
                records.Add(new TestRunRecord { Event = "assertion", TestId = "t", Text = Text(random, 7), Status = failed ? "failed" : "passed", Error = failed ? Text(random, 9) : null, SourceFile = random.Next(3) == 0 ? null : "a.ts", SourceLine = random.Next(3) == 0 ? null : random.Next(1, 4), Timestamp = at.AddMilliseconds(10 * i + 5) });
            }
            records.Add(new TestRunRecord { Event = "end", TestId = "t", Status = "failed", Error = random.Next(2) == 0 ? null : Text(random, 6), DurationMs = 9999, Timestamp = at.AddMilliseconds(10 * n + 50) });
            File.WriteAllLines(Path.Combine(folder, "tests.ndjson"), records.Select(r => r.ToJson()));
            var pair = InteractionRecord.Pair("t", "places", "GET", "http://localhost:8081/orders", "api", "web", statusCode: "200", requestTimestamp: at.AddMilliseconds(3), responseTimestamp: at.AddMilliseconds(4));
            File.WriteAllLines(Path.Combine(folder, "web.ndjson"), [pair.Request.ToJson(), pair.Response.ToJson()]);
            var o = new StringWriter(); var e = new StringWriter();
            if (IngestCommand.Run([folder, "--tests", Path.Combine(folder, "tests.ndjson"), "-o", Path.Combine(folder, "out")], o, e) != 0) { wrong.Add("ingest: " + e); continue; }
            var output = new StringWriter(); QueryCommand.Run(["assertions", Path.Combine(folder, "out"), "--json", "--max-bytes", "0", "--limit", "500"], output, e);
            var items = JsonDocument.Parse(output.ToString()).RootElement.GetProperty("items").EnumerateArray().ToArray(); made += n;
            if (items.Length != n || items.Any(i => i.GetProperty("path").ValueKind == JsonValueKind.Null))
                wrong.Add($"made {n}, listed {items.Length}: " + string.Join(" || ", items.Where(i => i.GetProperty("path").ValueKind == JsonValueKind.Null).Take(3).Select(i => i.GetProperty("address") + " " + JsonSerializer.Serialize(i.GetProperty("text").ToString()) + " ## " + JsonSerializer.Serialize(i.GetProperty("message").ToString()))) + " >>> " + string.Join(" || ", items.Where(i => i.GetProperty("path").ValueKind != JsonValueKind.Null && i.GetProperty("text").ToString().Length < 30).Take(6).Select(i => JsonSerializer.Serialize(i.GetProperty("text").ToString()))));
            Directory.Delete(folder, true);
        }
        TestContext.Current.TestOutputHelper!.WriteLine($"ingested {made}, wrong runs {wrong.Count}");
        Assert.True(wrong.Count == 0, string.Join("\n", wrong.Take(8)));
    }

    [Fact]
    public void A_label_and_its_message_are_told_apart()
    {
        var seed = int.Parse(Environment.GetEnvironmentVariable("FUZZ_SEED") ?? "1"); var random = new Random(seed); var right = new int[3]; var all = new int[3]; var shown = new List<string>();
        string[] values() => [Text(random, 6), Text(random, 6)];
        for (var r = 0; r < 3000; r++)
        {
            var v = values(); var expected = v[0].Length > 50 ? v[0][..50] + "..." : v[0];
            var label = random.Next(3) switch
            {
                0 => AssertionExpressionFormatter.Format("body.Should().Be(expected)", new Dictionary<string, string> { ["expected"] = expected }),
                1 => AssertionExpressionFormatter.Format("body.Should().Contain(part, \"it is wanted\")", new Dictionary<string, string> { ["part"] = expected }),
                _ => AssertionExpressionFormatter.Format("body.ShouldBe(\"" + v[0].Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n") + "\")"),
            };
            string Message(string found) => random.Next(3) switch { 0 => $"Expected body to be \"{v[0]}\", but found \"{found}\".", 1 => $"body\n    should be\n\"{v[0]}\"\n    but was\n\"{found}\"", _ => $"Expected body to be a match, but it differs at index {found.Length}:\n  (actual)\n\"…{found}\"\n\"…{v[0]}\"\n  (expected)." };
            var state = random.Next(); Random Same() => new(state); random = Same(); var message = Message(v[1]); random = Same(); var others = Message(v[1] + "!");
            for (var kind = 0; kind < 3; kind++)
            {
                var error = kind == 0 ? message : kind == 1 ? others : null;
                var note = "@startuml\nhnote across <<assertionNote>> #f8d7da\n" + DiagramWidth.WrapCapturedNoteText("✗ ", label + "\n" + message) + "\nend note\n@enduml";
                var read = DrawnAssertions.Read(note, "s0/d0", error).Single();
                static string W(string? t) => string.Concat((t ?? "").Where(c => !char.IsWhiteSpace(c)));
                all[kind]++; if (W(read.Text) == W(label)) right[kind]++; else if (shown.Count < 9 && kind > 0) shown.Add($"[{kind}] label <{label}> read <{read.Text}>");
            }
        }
        Assert.Fail($"exact: own error {right[0]}/{all[0]}, another's {right[1]}/{all[1]}, none {right[2]}/{all[2]}\n" + string.Join("\n", shown));
    }
}
