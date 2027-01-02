using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Kronikol.PlantUml;
using Kronikol.Query;
using Kronikol.Reports;
using Kronikol.Tracking;
namespace Kronikol.Tests.Lab;

// Random assertions, in a step and out of it, through Track, the diagram, the data file and the verb: each is listed once, and a note reads as its row does.
[Collection("DiagramsFetcher")]
public class FuzzDrawnTests
{
    static readonly string[] Bits = ["**bold**", "//path//", "__u__", "--", "~~s~~", "~", "<b>t</b>", "<color:red>", "</color>", "<&icon>", "<$s>", "<U+0041>", "&#39;", "&amp;", "[[link]]", "\\n", "\\t", "\\", "'", "!include x", "%date()", "{{", "}}",
        "end note", "@enduml", "@startuml", "<<x>>", "|", "=", "==", "..", "#", "*", "\"", "\"\"", "💥", "é", "中文", "\u200B", "\t", "  ", "a b c", "orderId", "HttpStatusCode.OK", "x => x.Id == 1", "==>", "✓", "✗", "-", "\u2028", "\u0001", "\uD800", "https://a/b//c", "'__^*__:F.cs:L3",
        new string('q', 130), "{\"id\":1,\"a\":[1,2,3]}", "SELECT * FROM T WHERE a = 1", "$", "@p", "/'", "'/", "note over a : b", "hnote across <<assertionNote>> #d4edda", "true", "null", "1,234.50",
        "&#0;", "&#1;", "&#9999999;", "<U+0001>", "<U+200B>", "<U+200B><U+200B>", "<font color=red>", "</font>", "<font color=\"lightgray\">&", "<", "<<<<<<<<", "~~~~~~~", "<U+", "0041>", "font>", "\"\"\"", "\\\"", "C:\\temp\\new", "\u0085", "\uFFFE", "Step 2: ", "X.YException : ", "<color:gray>", "<b>Key</b> ", "a,b, c", ", "];
    [Fact]
    public void Each_is_listed_once_and_reads_as_its_row()
    {
        var seed = int.Parse(Environment.GetEnvironmentVariable("FUZZ_SEED") ?? "1");
        var rounds = int.Parse(Environment.GetEnvironmentVariable("FUZZ_ROUNDS") ?? "150");
        var random = new Random(seed);
        string Text(int max, bool lines) { var sb = new StringBuilder(); for (var i = random.Next(1, max); i > 0; i--) { if (random.Next(7) == 0) sb.Append('w', random.Next(90, 125)); sb.Append(Bits[random.Next(Bits.Length)]); if (random.Next(2) == 0) sb.Append(' '); if (lines && random.Next(6) == 0) sb.Append('\n'); } return sb.ToString(); }
        var tiers = new int[5]; var problems = new List<string>(); var made = 0; var textDiffers = 0; var messageDiffers = 0;
        var wide = 0; var read = 0;
        for (var r = 0; r < rounds; r++)
        {
            string? lastError = null;
            var testId = "fuzz-" + Guid.NewGuid().ToString("N");
            var all = new List<(bool InStep, bool Passed, string? File, int Line)>();
            RequestResponseLog[] logs; ScenarioStep[] steps;
            using (RequestResponseLogger.IsolateForTests())
            using (TestIdentityScope.Begin("t", testId))
            {
                for (var a = random.Next(1, 14); a > 0; a--)
                {
                    var inStep = random.Next(2) == 0; var passed = random.Next(3) != 0; var line = random.Next(0, 5); var file = random.Next(5) == 0 ? null : "/src/F" + random.Next(2) + ".cs";
                    if (inStep) StepCollector.StartStep(testId, "When", "s" + a, null, null);
                    var expression = random.Next(3) == 0 ? $"x{a}.Should().Be(\"{Text(4, true)}\")" : Text(6, random.Next(3) == 0);
                    if (passed) Track.AssertionPassed(expression, file, line); else { var said = Text(10, true); if (random.Next(2) == 0) lastError = (random.Next(4) == 0 ? "Xunit.Sdk.XunitException : " : "") + said; Track.AssertionFailed(expression, said, file, line); }
                    if (inStep) StepCollector.CompleteStep(testId, true);
                    all.Add((inStep, passed, file, line)); made++;
                }
                logs = RequestResponseLogger.RequestAndResponseLogs; steps = StepCollector.GetSteps(testId); StepCollector.ClearSteps(testId);
            }
            var diagrams = PlantUmlCreator.GetPlantUmlImageTagsPerTestId(logs, clientSideSplitting: true).SelectMany(t => t.PlantUmls.Select(p => new DefaultDiagramsFetcher.DiagramAsCode(t.TestId, "", p.PlainText))).ToArray();
            var path = ReportGenerator.GenerateTestRunReportData([new Feature { DisplayName = "F", Scenarios = [new Scenario { Id = testId, DisplayName = "t", Result = lastError is null ? ExecutionResult.Passed : ExecutionResult.Failed, ErrorMessage = lastError, Steps = steps.Length > 0 ? steps : null }] }], DateTime.UtcNow, DateTime.UtcNow, "Fuzz_" + testId[5..13] + ".json", DataFormat.Json, diagrams, logs);
            var output = new StringWriter(); var error = new StringWriter();
            var exit = QueryCommand.Run(["assertions", path, "--json", "--max-bytes", "0", "--limit", "500"], output, error);
            var items = JsonDocument.Parse(output.ToString()).RootElement.GetProperty("items").EnumerateArray().ToArray();
            File.Delete(path);
            var expectOut = all.Count(a => !a.InStep); var gotOut = items.Count(i => i.GetProperty("path").ValueKind == JsonValueKind.Null);
            if (gotOut > expectOut) { var made2 = all.Where(a => !a.InStep).Count(); foreach (var extra in items.Where(i => i.GetProperty("path").ValueKind == JsonValueKind.Null)) { var same = items.Where(i => i.GetProperty("path").ValueKind != JsonValueKind.Null && (i.GetProperty("sourceLine").ToString() == extra.GetProperty("sourceLine").ToString() || i.GetProperty("sourceLine").ValueKind == JsonValueKind.Null)).ToList(); static string Key(string? s) => string.Concat((s ?? "").Where(c => !char.IsWhiteSpace(c)).Take(6)).ToUpperInvariant(); foreach (var s in same) if (Key(s.GetProperty("text").GetString()) == Key(extra.GetProperty("text").GetString())) problems.Add($"  PAIR note {JsonSerializer.Serialize(extra.GetProperty("text").GetString())} | {JsonSerializer.Serialize(extra.GetProperty("message").GetString())} @{extra.GetProperty("sourceFile")}:{extra.GetProperty("sourceLine")}\n       row  {JsonSerializer.Serialize(s.GetProperty("text").GetString())} | {JsonSerializer.Serialize(s.GetProperty("message").GetString())} @{s.GetProperty("sourceFile")}:{s.GetProperty("sourceLine")}"); } }
            if (exit != 0 || items.Length != all.Count || gotOut != expectOut) problems.Add($"round {r}: made {all.Count} ({expectOut} out), listed {items.Length} ({gotOut} out) {error}");
            // how each row's note reads beside it
            var drawn = DrawnAssertions.Read(diagrams.Length == 0 ? "" : diagrams[0].CodeBehind, "s0/d0", lastError).ToList();
            // no line of a note is wider than its budget, as it is drawn
            var inNote = false;
            foreach (var l in diagrams.Length == 0 ? [] : diagrams[0].CodeBehind.Split('\n'))
            {
                if (l.StartsWith("hnote across <<assertionNote>>")) { inNote = true; continue; }
                if (l == "end note") inNote = false;
                if (inNote && NoteSourceText.Decode(l).Length > DiagramWidth.MaxNoteTextLineChars) { wide++; if (wide < 4) problems.Add("  WIDE: " + l); }
            }
            if (drawn.Count != all.Count) { problems.Add($"round {r}: drawn {drawn.Count} of {all.Count}"); continue; }
            var rows = steps.SelectMany(s => s.SubSteps ?? []).ToList(); var at = 0;
            for (var i = 0; i < all.Count; i++)
                if (all[i].InStep)
                {
                    var row = rows[at++]; var d = drawn[i];
                    static string W(string? t) => Regex.Replace((t ?? "").Trim(), @"\s+", " ").ToUpperInvariant();
                    static string L(string? t) => string.Concat((t ?? "").Where(char.IsLetterOrDigit)).ToUpperInvariant();
                    var tier = W(d.Text) == W(row.Text) ? W(d.Message) == W(row.FailureMessage) ? 0 : 1 : L(d.Text + d.Message) == L(row.Text + row.FailureMessage) ? 2 : 3;
                    tiers[tier]++;
                    // the note says, letter for letter, what the row holds, whichever way it is divided; only its first letter may be a capital, and a control character is its picture
                    static string Same(string? t) => PlantUmlCreator.ReplaceXmlInvalidCharacters((t ?? "").Replace("\r\n", "\n").Replace('\r', '\n'));
                    static string Flat(string? t) => string.Concat(Same(t).Where(c => !char.IsWhiteSpace(c))).ToUpperInvariant();
                    if (Flat(d.Text + "\n" + d.Message) != Flat(row.Text + "\n" + row.FailureMessage)) { read++; if (read < 4) problems.Add($"  READ BACK: note [{d.Text}|{d.Message}] row [{row.Text}|{row.FailureMessage}]"); }
                    if (tier is 1 && seed < 0) { if (messageDiffers++ < 3) problems.Add($"  message differs: note [{d.Message}] row [{row.FailureMessage}]"); }
                    if (tier is 2 && seed < 0) { if (textDiffers++ < 3) problems.Add($"  words differ: note [{d.Text}] row [{row.Text}]"); }
                    if (tier is 3) problems.Add($"  LETTERS DIFFER: note [{d.Text}|{d.Message}] row [{row.Text}|{row.FailureMessage}]");
                }
        }
        TestContext.Current.TestOutputHelper!.WriteLine($"made {made}; tiers exact {tiers[0]}, message {tiers[1]}, letters {tiers[2]}, place only {tiers[3]}");
        Assert.True(problems.Count == 0, $"made {made}; tiers exact {tiers[0]}, message {tiers[1]}, letters {tiers[2]}, place only {tiers[3]}\n" + string.Join("\n", problems.Take(40)).Replace("\0", "␀"));
    }
}
