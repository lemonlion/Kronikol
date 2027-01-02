using System.Text.Json;
using Kronikol.Ingestion;
using Kronikol.PlantUml;
using Kronikol.Query;
using Kronikol.Reports;
using Kronikol.Tool;
using Kronikol.Tracking;

namespace Kronikol.Tests.Tool;

/// <summary>
/// #206: <c>query assertions</c> counted the assertion rows of the step list, and an assertion is a row only when a step is
/// open as it runs. A run of plain tests read "this report tracks no assertions" with every one drawn, a run with one
/// assertion under a step listed that one, and <c>--failed</c> said none had failed over five red notes. The verb reads the
/// ones no step holds from the diagrams, which hold them whole, and lists each assertion once.
/// </summary>
[Collection("DiagramsFetcher")]
public class DrawnAssertionsTests : IDisposable
{
    private static readonly DateTime Start = new(2026, 1, 1, 10, 0, 0, DateTimeKind.Utc);
    private readonly string _directory = Directory.CreateTempSubdirectory("kronikol-drawn-assertions").FullName;

    public void Dispose()
    {
        try { Directory.Delete(_directory, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    /// <summary>Runs <paramref name="test"/> as one test, through the calls a woven test makes, and writes its data file.</summary>
    private string Record(Action<string> test, ExecutionResult result = ExecutionResult.Passed, int maxEncodedLength = int.MaxValue, string? error = null, bool mergeable = false)
    {
        var testId = "drawn-" + Guid.NewGuid().ToString("N");
        RequestResponseLog[] logs;
        ScenarioStep[] steps;
        using (RequestResponseLogger.IsolateForTests())
        using (TestIdentityScope.Begin("Places an order", testId))
        {
            test(testId);
            logs = RequestResponseLogger.RequestAndResponseLogs;
            steps = StepCollector.GetSteps(testId);
            StepCollector.ClearSteps(testId);
        }

        var diagrams = PlantUmlCreator.GetPlantUmlImageTagsPerTestId(logs, maxEncodedDiagramLength: maxEncodedLength, clientSideSplitting: maxEncodedLength == int.MaxValue)
            .SelectMany(t => t.PlantUmls.Select(p => new DefaultDiagramsFetcher.DiagramAsCode(t.TestId, "", p.PlainText))).ToArray();
        Feature[] features =
        [
            new Feature
            {
                DisplayName = "Orders",
                Scenarios = [new Scenario { Id = testId, DisplayName = "Places an order", Result = result, ErrorMessage = error, Duration = TimeSpan.FromSeconds(1), Steps = steps.Length > 0 ? steps : null }]
            }
        ];
        var path = Path.Combine(_directory, Guid.NewGuid().ToString("N") + ".json");
        if (mergeable)
            File.WriteAllText(path, ReportGenerator.GenerateMergeableReportJson(features, Start, Start.AddMinutes(5), diagrams.ToLookup(d => d.TestRuntimeId, d => d.CodeBehind),
                null, null, null, WholeTestFlowVisualization.None, null, trackedLogs: logs));
        else
            File.Move(ReportGenerator.GenerateTestRunReportData(features, Start, Start.AddMinutes(5),
                "Drawn_" + Guid.NewGuid().ToString("N")[..8] + ".json", DataFormat.Json, diagrams, logs), path);
        return path;
    }

    private static (string Output, string Error) Run(params string[] args)
    {
        var (output, error, exit) = RunFull(args);
        Assert.True(exit == 0, $"exit {exit}: {error}");
        return (output, error);
    }

    private static (string Output, string Error, int Exit) RunFull(params string[] args)
    {
        var output = new StringWriter();
        var error = new StringWriter();
        var exit = QueryCommand.Run(args, output, error);
        return (output.ToString(), error.ToString(), exit);
    }

    private static JsonElement[] Items(string report, params string[] args)
    {
        using var json = JsonDocument.Parse(Run(["assertions", report, .. args, "--json", "--max-bytes", "0"]).Output);
        return json.RootElement.GetProperty("items").EnumerateArray().Select(i => i.Clone()).ToArray();
    }

    private static void Call(string testId, string path = "/orders") =>
        RequestResponseLogger.LogPair("Places an order", testId, HttpMethod.Get, new Uri("http://orders" + path), "Orders Api", "Test",
            statusCode: System.Net.HttpStatusCode.OK, responseContent: "{\"id\":1}");

    [Fact]
    public void A_test_with_no_steps_lists_every_assertion_it_made()
    {
        var report = Record(id =>
        {
            Call(id);
            Track.AssertionPassed("response.Should().NotBeNull()", "/src/OrderTests.cs", 12);
            Track.AssertionFailed("total.Should().Be(5)", "Expected total to be 5, but found 4.\nWith a second line.", "/src/OrderTests.cs", 13);
        }, ExecutionResult.Failed);

        var items = Items(report);

        Assert.Equal(["Response should not be null", "Total should be 5"], items.Select(i => i.GetProperty("text").GetString()));
        Assert.Equal([true, false], items.Select(i => i.GetProperty("passed").GetBoolean()));
        Assert.Equal([12, 13], items.Select(i => i.GetProperty("sourceLine").GetInt32()));
        Assert.All(items, i => Assert.Equal("OrderTests.cs", i.GetProperty("sourceFile").GetString()));
        Assert.All(items, i => Assert.Equal(JsonValueKind.Null, i.GetProperty("path").ValueKind));
        Assert.Equal(JsonValueKind.Null, items[0].GetProperty("message").ValueKind);
        Assert.Equal("Expected total to be 5, but found 4.\nWith a second line.", items[1].GetProperty("message").GetString());
        Assert.Equal("2", Run("assertions", report, "--count").Output.Trim());
    }

    [Fact]
    public void The_address_it_prints_is_the_note_that_draws_the_assertion()
    {
        var report = Record(id =>
        {
            Call(id);
            Track.AssertionPassed("response.Should().NotBeNull()", "/src/OrderTests.cs", 12);
        });

        var address = Assert.Single(Items(report)).GetProperty("address").GetString()!;

        Assert.Contains("Response should not be null", Run("note", report, address).Output, StringComparison.Ordinal);
    }

    [Fact]
    public void Failed_lists_a_failed_assertion_no_step_holds_and_never_says_none_failed()
    {
        // One assertion under a step is enough to hide the rest: the verb said "no assertion failed — 1 tracked, all passed".
        var report = Record(id =>
        {
            StepCollector.StartStep(id, "When", "the order is placed", null, null);
            Track.AssertionPassed("response.Should().NotBeNull()", "/src/OrderTests.cs", 12);
            StepCollector.CompleteStep(id, true);
            Track.AssertionFailed("total.Should().Be(5)", "Expected total to be 5, but found 4.", "/src/OrderTests.cs", 20);
        }, ExecutionResult.Failed);

        var output = Run("assertions", report, "--failed").Output;

        Assert.Contains("✗", output, StringComparison.Ordinal);
        Assert.Contains("Total should be 5", output, StringComparison.Ordinal);
        Assert.Contains("OrderTests.cs:20", output, StringComparison.Ordinal);
        Assert.DoesNotContain("no assertion failed", output, StringComparison.Ordinal);
    }

    [Fact]
    public void An_assertion_under_a_step_is_listed_once_at_its_step()
    {
        var report = Record(id =>
        {
            Track.AssertionPassed("before.Should().Be(1)", "/src/OrderTests.cs", 10);
            StepCollector.StartStep(id, "When", "the order is placed", null, null);
            Track.AssertionPassed("during.Should().Be(2)", "/src/OrderTests.cs", 12);
            StepCollector.CompleteStep(id, true);
            Track.AssertionPassed("after.Should().Be(3)", "/src/OrderTests.cs", 14);
        });

        var items = Items(report);

        Assert.Equal(["During should be 2", "Before should be 1", "After should be 3"], items.Select(i => i.GetProperty("text").GetString()));
        Assert.Equal(["0.0", null, null], items.Select(i => i.GetProperty("path").GetString()));
    }

    [Fact]
    public void One_line_asserting_in_a_step_and_out_of_it_is_two_assertions()
    {
        // A helper both call: the same source line, told apart by its text, and by count where the text is the same.
        void Helper(string text) => Track.AssertionPassed(text, "/src/Helper.cs", 7);
        var report = Record(id =>
        {
            Helper("first.Should().Be(1)");
            StepCollector.StartStep(id, "When", "the order is placed", null, null);
            Helper("second.Should().Be(2)");
            Helper("same.Should().Be(3)");
            StepCollector.CompleteStep(id, true);
            Helper("same.Should().Be(3)");
        });

        Assert.Equal(["Second should be 2", "Same should be 3", "First should be 1", "Same should be 3"], Items(report).Select(i => i.GetProperty("text").GetString()));
    }

    [Fact]
    public void With_the_step_list_option_off_every_assertion_is_still_listed()
    {
        var before = StepCollector.Options;
        string report;
        try
        {
            StepCollector.Options = before with { IncludeTrackedAssertionsInStepList = false };
            report = Record(id =>
            {
                StepCollector.StartStep(id, "When", "the order is placed", null, null);
                Track.AssertionPassed("response.Should().NotBeNull()", "/src/OrderTests.cs", 12);
                StepCollector.CompleteStep(id, true);
            });
        }
        finally
        {
            StepCollector.Options = before;
        }

        Assert.Equal("Response should not be null", Assert.Single(Items(report)).GetProperty("text").GetString());
    }

    [Theory]
    [InlineData("text.Should().Contain(\"**bold** //path// <b>tag</b> ~~struck~~\")")]
    [InlineData("query.Should().Be(\"SELECT * FROM Orders WHERE Id = 1 -- by id, a line far past the width a note is wrapped at, so that it is cut into marked pieces\")")]
    [InlineData("token.Should().Be(\"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa\")")]
    public void Text_the_note_escapes_or_wraps_is_listed_as_the_step_list_has_it(string expression)
    {
        // Under a step the row holds the text and the note draws it: were the two told apart, it would be listed twice.
        var inStep = Record(id =>
        {
            StepCollector.StartStep(id, "When", "the order is placed", null, null);
            Track.AssertionPassed(expression, "/src/OrderTests.cs", 12);
            StepCollector.CompleteStep(id, true);
        });
        var outside = Record(_ => Track.AssertionPassed(expression, "/src/OrderTests.cs", 12));

        var row = Assert.Single(Items(inStep)).GetProperty("text").GetString();

        Assert.Equal(row, Assert.Single(Items(outside)).GetProperty("text").GetString());
    }

    [Fact]
    public void An_assertion_with_no_source_line_is_matched_by_its_text()
    {
        var report = Record(id =>
        {
            StepCollector.StartStep(id, "When", "the order is placed", null, null);
            Track.AssertionPassed("the order is in the outbox");
            StepCollector.CompleteStep(id, true);
            Track.AssertionPassed("the outbox is empty again");
        });

        // The step row keeps the words as they were given here, where a run capitalises both.
        Assert.Equal(["the order is in the outbox", "the outbox is empty again"], Items(report).Select(i => i.GetProperty("text").GetString()!.ToLowerInvariant()));
    }

    [Fact]
    public void A_diagram_split_in_parts_lists_each_assertion_once()
    {
        var report = Record(id =>
        {
            for (var i = 0; i < 30; i++)
            {
                Call(id, $"/orders/{i}?{Guid.NewGuid():N}{Guid.NewGuid():N}");
                Track.AssertionPassed($"order{i}.Should().Be({i})", "/src/OrderTests.cs", 100 + i);
            }
        }, maxEncodedLength: 1500);

        var items = Items(report);

        Assert.True(items.Select(i => i.GetProperty("address").GetString()!.Split('/')[1]).Distinct().Count() > 1, "the diagram was not split, so this proves nothing");
        Assert.Equal(Enumerable.Range(100, 30), items.Select(i => i.GetProperty("sourceLine").GetInt32()));
    }

    [Fact]
    public void Grep_finds_the_text_and_the_message_of_an_assertion_no_step_holds()
    {
        var report = Record(id =>
        {
            Call(id);
            Track.AssertionFailed("total.Should().Be(5)", "Expected total to be 5, but found 4173.", "/src/OrderTests.cs", 13);
        });

        // The row, not the word: a miss says "is not in … assertions" too.
        var hit = $"{Assert.Single(Items(report)).GetProperty("address").GetString(),-9} assertion";
        Assert.Contains(hit, Run("grep", report, "total should be").Output, StringComparison.Ordinal);
        Assert.Contains(hit, Run("grep", report, "but found 4173").Output, StringComparison.Ordinal);
        Assert.Contains(hit, Run("grep", report, "4,173.00", "--number").Output, StringComparison.Ordinal);
        Assert.DoesNotContain(hit, Run("grep", report, "total should be", "--in", "steps").Output, StringComparison.Ordinal);
    }

    [Fact]
    public void A_report_with_no_assertion_says_how_to_get_them_and_names_no_option()
    {
        var output = Run("assertions", Record(id => Call(id))).Output;

        Assert.Contains("no tracked assertions", output, StringComparison.Ordinal);
        Assert.Contains("Kronikol.AssertionTracking", output, StringComparison.Ordinal);
        // On by default, and no reason for a run to hold none: an assertion it keeps out of the steps is still drawn.
        Assert.DoesNotContain("IncludeTrackedAssertionsInStepList", output, StringComparison.Ordinal);
    }

    [Fact]
    public void A_step_address_still_answers_for_that_step_alone()
    {
        var report = Record(id =>
        {
            StepCollector.StartStep(id, "When", "the order is placed", null, null);
            Track.AssertionPassed("during.Should().Be(2)", "/src/OrderTests.cs", 12);
            StepCollector.CompleteStep(id, true);
            Track.AssertionPassed("after.Should().Be(3)", "/src/OrderTests.cs", 14);
        });

        Assert.Equal("During should be 2", Assert.Single(Items(report, "s0/0")).GetProperty("text").GetString());
    }

    [Fact]
    public void Of_two_failures_that_read_alike_the_one_no_step_has_is_the_one_outside()
    {
        // One line, one wording, two messages: paired by the wording alone, the row took the other's note and its own was listed again.
        var report = Record(id =>
        {
            Track.AssertionFailed("total.Should().Be(5)", "Expected total to be 5, but found 1.", "/src/Helper.cs", 7);
            StepCollector.StartStep(id, "When", "the order is placed", null, null);
            Track.AssertionFailed("total.Should().Be(5)", "Expected total to be 5, but found 2.", "/src/Helper.cs", 7);
            StepCollector.CompleteStep(id, false);
        }, ExecutionResult.Failed);

        var items = Items(report);

        Assert.Equal(["Expected total to be 5, but found 2.", "Expected total to be 5, but found 1."], items.Select(i => i.GetProperty("message").GetString()));
        Assert.Equal(["0.0", null], items.Select(i => i.GetProperty("path").GetString()));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_value_of_several_lines_stays_in_the_text_and_out_of_the_message(bool errorIsSaid)
    {
        // The note is the label and then the message, and the label quotes a value with breaks of its own. Where the scenario says what it
        // failed with, that is where the message begins; where nothing does, it begins where the label's quotes end.
        const string message = "Expected body to be the same string,\nbut they differ on line 2.";
        var report = Record(id => Track.AssertionFailed("body.Should().Be(\"\"\"\n{\n  \"id\": 1\n}\n\"\"\")", message, "/src/OrderTests.cs", 12),
            ExecutionResult.Failed, error: errorIsSaid ? "Xunit.Sdk.XunitException : " + message.Replace("\n", "\r\n    ") : null);

        var item = Assert.Single(Items(report));
        var text = item.GetProperty("text").GetString()!;

        Assert.Equal(message, item.GetProperty("message").GetString());
        Assert.StartsWith("Body should be", text, StringComparison.Ordinal);
        Assert.Contains("\"id\": 1", text, StringComparison.Ordinal);
    }

    [Fact]
    public void An_expression_the_formatter_leaves_nothing_of_is_worded_alike_in_the_step_and_in_the_note()
    {
        // The note fell back to the expression and the step row to nothing, so the row had no text and the two did not read alike.
        var report = Record(id =>
        {
            StepCollector.StartStep(id, "When", "the order is placed", null, null);
            Track.AssertionPassed("// the order is there", "/src/OrderTests.cs", 12);
            Track.AssertionPassed("");
            StepCollector.CompleteStep(id, true);
        });

        // The row keeps the words as they were given here, where a run capitalises both.
        Assert.Equal(["// the order is there", "assertion"], Items(report).Select(i => i.GetProperty("text").GetString()));
    }

    [Fact]
    public void Assertions_takes_every_address_it_prints()
    {
        var report = Record(id =>
        {
            Call(id);
            Track.AssertionPassed("before.Should().Be(1)", "/src/OrderTests.cs", 10);
            StepCollector.StartStep(id, "When", "the order is placed", null, null);
            Track.AssertionPassed("during.Should().Be(2)", "/src/OrderTests.cs", 12);
            StepCollector.CompleteStep(id, true);
        });

        var items = Items(report);

        Assert.Equal(2, items.Length);
        Assert.All(items, item => Assert.Equal(item.GetProperty("text").GetString(),
            Assert.Single(Items(report, item.GetProperty("address").GetString()!)).GetProperty("text").GetString()));
        // The call's own note, and the note of the assertion the step holds, which has the step's address here.
        var outside = items[1].GetProperty("address").GetString()!;
        foreach (var (missing, said) in new[] { ("s0/d0/n99", "No note n99 — that diagram has "), ("s0/d5/n0", "No diagram d5 in s0 — it has 1.") })
        {
            var (_, error, exit) = RunFull("assertions", report, missing);
            Assert.Equal(2, exit);
            Assert.Contains(said, error, StringComparison.Ordinal);
        }
        foreach (var note in new[] { "s0/d0/n0", "s0/d0/n" + (int.Parse(outside.Split('n')[1]) + 1) })
        {
            var (_, error, exit) = RunFull("assertions", report, note);
            Assert.Equal(2, exit);
            Assert.Contains($"No assertion is listed at {note}", error, StringComparison.Ordinal);
            Assert.Contains("assertions s0", error, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Steps_says_how_many_assertions_its_tree_does_not_hold()
    {
        var report = Record(id =>
        {
            Track.AssertionPassed("before.Should().Be(1)", "/src/OrderTests.cs", 10);
            StepCollector.StartStep(id, "When", "the order is placed", null, null);
            Track.AssertionPassed("during.Should().Be(2)", "/src/OrderTests.cs", 12);
            StepCollector.CompleteStep(id, true);
            Track.AssertionFailed("after.Should().Be(3)", "Expected after to be 3, but found 4.", "/src/OrderTests.cs", 14);
        }, ExecutionResult.Failed);
        var held = Record(id =>
        {
            StepCollector.StartStep(id, "When", "the order is placed", null, null);
            Track.AssertionPassed("during.Should().Be(2)", "/src/OrderTests.cs", 12);
            StepCollector.CompleteStep(id, true);
        });

        Assert.Contains("2 assertions in its diagram alone, 1 of them failed · assertions s0", Run("steps", report, "s0").Output, StringComparison.Ordinal);
        Assert.DoesNotContain("in its diagram alone", Run("steps", report, "s0/0").Output, StringComparison.Ordinal);
        Assert.DoesNotContain("in its diagram alone", Run("steps", held, "s0").Output, StringComparison.Ordinal);
    }

    // ─── Reports this build did not write ───────────────────────

    /// <summary>A report with one scenario, as another version or another producer wrote it.</summary>
    private string Written(string diagram, string steps = "[]", string version = "5.45.4", string second = "", string result = "Passed")
    {
        var path = Path.Combine(_directory, Guid.NewGuid().ToString("N") + ".json");
        File.WriteAllText(path, $$"""
            {
              "kronikolVersion": "{{version}}", "formatVersion": 3,
              "startTime": "2026-01-01T10:00:00Z", "endTime": "2026-01-01T10:05:00Z",
              "features": [ { "name": "Orders", "labels": [], "scenarios": [
                { "id": "t0", "stableId": "1111222233334444", "name": "Places an order", "result": "{{result}}", "durationSeconds": 1.0, "labels": [], "categories": [],
                  "steps": {{steps}}, "httpInteractions": [], "annotations": [], "diagrams": [ {{JsonSerializer.Serialize(diagram)}} ] }{{second}} ] } ]
            }
            """);
        return path;
    }

    [Fact]
    public void An_assertion_Kronikol4J_drew_is_listed()
    {
        // Its note has the colour and no stereotype, and no source line under it.
        var report = Written("@startuml\nhnote across #d4edda\n✓ value is one\nend note\nhnote across #f8d7da\n✗ value is two\nexpected 2 but was 1\nend note\n"
                             + "hnote across #lightyellow : Row 1\nnote across #d4edda\n✓ somebody's own\nend note\nhnote across #lightblue\n✓ another of theirs\nend note\n@enduml");

        var items = Items(report);

        Assert.Equal(["value is one", "value is two"], items.Select(i => i.GetProperty("text").GetString()));
        Assert.Equal(["s0/d0/n0", "s0/d0/n1"], items.Select(i => i.GetProperty("address").GetString()));
        Assert.Equal("expected 2 but was 1", items[1].GetProperty("message").GetString());
    }

    [Theory]
    // 3.0.46 and before: the row has no source line and the note has one.
    [InlineData("3.0.46", """{ "text": "the basket is not empty", "status": "Passed", "subSteps": [], "attachments": [] }""", "\n'__^*__:OrderTests.cs:L12")]
    // A failed one, whose message only the note has.
    [InlineData("3.0.46", """{ "text": "the basket is not empty", "status": "Failed", "subSteps": [], "attachments": [] }""", "\nExpected 1, but found 0.\nend note\n'__^*__:OrderTests.cs:L12")]
    [InlineData("4.13.0", """{ "text": "✗ The basket is not empty", "status": "Failed", "subSteps": [], "attachments": [] }""", "\nExpected 1, but found 0.\nend note")]
    // An ingest before 4.14.0: the row has one and the note has none. The row wears the note's mark.
    [InlineData("4.13.0", """{ "text": "✓ The basket is not empty", "status": "Passed", "sourceFile": "OrderTests.cs", "sourceLine": 12, "subSteps": [], "attachments": [] }""", "")]
    public void A_row_or_a_note_that_says_no_source_line_is_matched_by_its_text(string version, string row, string comment)
    {
        var failed = row.Contains("Failed", StringComparison.Ordinal);
        var report = Written($"@startuml\nhnote across <<assertionNote>> {(failed ? "#f8d7da\n✗" : "#d4edda\n✓")} The basket is not empty{(failed ? "" : "\nend note")}{comment}\n@enduml",
            $$"""[ { "keyword": "When", "text": "the order is placed", "status": "Passed", "subSteps": [ {{row}} ], "attachments": [] } ]""", version);

        Assert.Equal("0.0", Assert.Single(Items(report)).GetProperty("path").GetString());
    }

    [Fact]
    public void An_assertion_no_row_is_like_is_listed_though_it_is_on_a_rows_line()
    {
        // The row's own note is not in the diagram, as parallel flows lost some before this release. The other one is not hidden for it.
        var report = Written("@startuml\nhnote across <<assertionNote>> #d4edda\n✓ Status should be 404\nend note\n'__^*__:Helper.cs:L7\n@enduml",
            """[ { "keyword": "When", "text": "the order is placed", "status": "Passed", "subSteps": [ { "text": "Status should be 200", "status": "Passed", "assertion": true, "sourceFile": "Helper.cs", "sourceLine": 7 } ] } ]""");

        Assert.Equal(["Status should be 200", "Status should be 404"], Items(report).Select(i => i.GetProperty("text").GetString()));
    }

    [Theory]
    // One text, and the row's own note is not in the diagram: the other's result, or its line, says that it is another assertion.
    [InlineData("#f8d7da\n✗ Status should be 200\nExpected 200, but found 404.", "Helper.cs:L7")]
    [InlineData("#d4edda\n✓ Status should be 200", "Helper.cs:L9")]
    [InlineData("#d4edda\n✓ Status should be 200", "Another.cs:L7")]
    public void A_note_of_another_result_or_of_another_line_is_another_assertion(string note, string source)
    {
        var report = Written($"@startuml\nhnote across <<assertionNote>> {note}\nend note\n'__^*__:{source}\n@enduml",
            """[ { "keyword": "When", "text": "the order is placed", "status": "Passed", "subSteps": [ { "text": "Status should be 200", "status": "Passed", "assertion": true, "sourceFile": "Helper.cs", "sourceLine": 7 } ] } ]""");

        Assert.Equal(["0.0", null], Items(report).Select(i => i.GetProperty("path").GetString()));
    }

    [Fact]
    public void A_file_without_a_line_is_printed_alone_wherever_an_assertions_source_is()
    {
        // `failures`, `steps` and the digest wrote "OrderTests.cs:" for it.
        var report = Record(id =>
        {
            StepCollector.StartStep(id, "When", "the order is placed", null, null);
            Track.AssertionFailed("total.Should().Be(5)", "Expected total to be 5, but found 4.", "/src/OrderTests.cs");
            StepCollector.CompleteStep(id, false);
        }, ExecutionResult.Failed, error: "Expected total to be 5, but found 4.");

        foreach (var output in new[] { Run("failures", report).Output, Run("steps", report, "s0").Output, Run("assertions", report).Output })
        {
            Assert.Contains("at OrderTests.cs\n", output.ReplaceLineEndings("\n"), StringComparison.Ordinal);
            Assert.DoesNotContain("OrderTests.cs:", output, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void A_message_cut_in_the_list_names_the_view_that_prints_it_whole()
    {
        var message = "Expected the list to hold " + string.Join(", ", Enumerable.Range(0, 80)) + " and nothing else, but found 81.";
        var report = Record(_ => Track.AssertionFailed("list.Should().Equal(expected)", message, "/src/OrderTests.cs", 12), ExecutionResult.Failed);

        var output = Run("assertions", report).Output;

        Assert.DoesNotContain(message, output, StringComparison.Ordinal);
        Assert.Contains("note s0/d0/n0 prints the message whole", output, StringComparison.Ordinal);
        Assert.Contains(message, Run("note", report, "s0/d0/n0").Output, StringComparison.Ordinal);
    }

    [Fact]
    public void A_text_without_a_letter_is_matched_too()
    {
        // An ingest's row wears the mark its note opens with, and a control character is drawn as its picture: with no letter to go by, both count.
        var ingested = Written("@startuml\nhnote across <<assertionNote>> #d4edda\n✓ 💥 == 💥\nend note\n@enduml",
            """[ { "keyword": "When", "text": "the order is placed", "status": "Passed", "subSteps": [ { "text": "✓ 💥 == 💥", "status": "Passed", "assertion": true } ] } ]""");
        var inProcess = Record(id =>
        {
            StepCollector.StartStep(id, "When", "the order is placed", null, null);
            Track.AssertionPassed("\u0001 != 💥", "/src/OrderTests.cs", 12);
            StepCollector.CompleteStep(id, true);
        });

        Assert.Equal("0.0", Assert.Single(Items(ingested)).GetProperty("path").GetString());
        Assert.Equal("0.0", Assert.Single(Items(inProcess)).GetProperty("path").GetString());
    }

    [Fact]
    public void A_value_of_several_lines_under_a_step_is_listed_once_where_no_error_says_how_its_note_divides()
    {
        // The test caught it, so the scenario has no error: the note's first line is taken for its label, and the row's label has five.
        var report = Record(id =>
        {
            StepCollector.StartStep(id, "When", "the order is placed", null, null);
            Track.AssertionFailed("body.Should().Be(\"\"\"\n{\n  \"id\": 1\n}\n\"\"\")", "Expected body to be the same string, but they differ on line 2.", "/src/OrderTests.cs", 12);
            StepCollector.CompleteStep(id, true);
        });

        Assert.Equal("0.0", Assert.Single(Items(report)).GetProperty("path").GetString());
    }

    [Fact]
    public void An_empty_answer_says_what_was_looked_at_and_claims_nothing_of_the_rest()
    {
        const string other = """
            , { "id": "t1", "stableId": "5555666677778888", "name": "Cancels an order", "result": "Failed", "durationSeconds": 1.0, "errorMessage": "Expected 1, but found 2.", "labels": [], "categories": [],
                "steps": [], "httpInteractions": [], "annotations": [], "diagrams": [ "@startuml\nhnote across <<assertionNote>> #f8d7da\n✗ One should be two\nExpected 1, but found 2.\nend note\n@enduml" ] }
            """;
        var steps = """[ { "keyword": "When", "text": "the order is placed", "status": "Passed", "subSteps": [], "attachments": [] } ]""";
        var bare = Written("@startuml\n@enduml", steps, second: other);
        var passing = Written("@startuml\nhnote across <<assertionNote>> #d4edda\n✓ One should be one\nend note\n@enduml", steps, second: other);

        var none = Run("assertions", bare, "s0").Output;
        Assert.Contains("no tracked assertions: no step of s0 holds one, and none of its diagrams draws one", none, StringComparison.Ordinal);
        Assert.Contains("other scenarios have some", none, StringComparison.Ordinal);
        Assert.DoesNotContain("Kronikol.AssertionTracking", none, StringComparison.Ordinal);

        // No step of a BDDfy run holds an assertion and each is drawn under its step's bar, so "none under s0/0" was not so.
        var step = Run("assertions", passing, "s0/0").Output;
        Assert.Contains("no tracked assertion is a row of s0/0", step, StringComparison.Ordinal);
        Assert.Contains("`assertions s0` lists the scenario's 1", step, StringComparison.Ordinal);
        Assert.Contains("s0 has none at all", Run("assertions", bare, "s0/0").Output, StringComparison.Ordinal);

        // s1 failed at an assertion, and s0 is what was asked about: it read "1 scenario failed without reaching a tracked assertion".
        var failed = Run("assertions", passing, "s0", "--failed").Output;
        Assert.Contains("no assertion failed — 1 tracked in s0, all passed", failed, StringComparison.Ordinal);
        Assert.Contains("1 scenario of the run failed — `failures`", failed, StringComparison.Ordinal);
        Assert.DoesNotContain("without", failed, StringComparison.Ordinal);
    }

    [Fact]
    public void An_empty_answer_about_one_note_or_one_suite_does_not_speak_for_the_rest()
    {
        var two = Written("@startuml\nhnote across <<assertionNote>> #d4edda\n✓ One should be one\nend note\nhnote across <<assertionNote>> #f8d7da\n✗ Two should be two\nExpected 2, but found 3.\nend note\n@enduml", result: "Failed");

        var note = Run("assertions", two, "s0/d0/n0", "--failed").Output;
        Assert.Contains("no assertion failed — 1 tracked in s0/d0/n0, all passed", note, StringComparison.Ordinal);
        Assert.Contains("`assertions s0 --failed` looks at all of it", note, StringComparison.Ordinal);
        Assert.DoesNotContain("without a failed tracked assertion", note, StringComparison.Ordinal);

        var suites = Path.Combine(_directory, "suites.json");
        File.WriteAllText(suites, """
            { "kronikolVersion": "5.45.4", "formatVersion": 3, "startTime": "2026-01-01T10:00:00Z", "endTime": "2026-01-01T10:05:00Z", "suites": [ { "suite": "A.Tests" }, { "suite": "B.Tests" } ],
              "features": [ { "name": "Orders", "suite": "A.Tests", "labels": [], "scenarios": [
                { "id": "a", "stableId": "1111222233334444", "name": "Places an order", "result": "Passed", "durationSeconds": 1.0, "labels": [], "categories": [], "steps": [], "httpInteractions": [], "annotations": [],
                  "diagrams": [ "@startuml\nhnote across <<assertionNote>> #d4edda\n✓ One should be one\nend note\n@enduml" ] } ] },
                { "name": "Carts", "suite": "B.Tests", "labels": [], "scenarios": [ { "id": "b", "stableId": "5555666677778888", "name": "Cancels an order", "result": "Failed", "errorMessage": "boom", "durationSeconds": 1.0, "labels": [], "categories": [], "steps": [], "httpInteractions": [], "annotations": [], "diagrams": [] } ] } ] }
            """);
        var suite = Run("assertions", suites, "--suite", "A.Tests", "--failed").Output;
        Assert.Contains("no assertion failed — 1 tracked, all passed", suite, StringComparison.Ordinal);
        Assert.Contains("nothing of A.Tests failed, and 1 scenario of the other suites did — `failures`", suite, StringComparison.Ordinal);
        Assert.Contains("no tracked assertions: no step of B.Tests holds one, and none of its diagrams draws one", Run("assertions", suites, "--suite", "B.Tests").Output, StringComparison.Ordinal);

        // Asked of a scenario that passed, the other one's failure is the suite's and not the run's.
        File.WriteAllText(suites, File.ReadAllText(suites).Replace("""{ "id": "b",""", """{ "id": "b0", "stableId": "9999666677778888", "name": "Lists carts", "result": "Passed", "durationSeconds": 1.0, "labels": [], "categories": [], "steps": [], "httpInteractions": [], "annotations": [], "diagrams": [ "@startuml\nhnote across <<assertionNote>> #d4edda\n✓ One should be one\nend note\n@enduml" ] }, { "id": "b",""", StringComparison.Ordinal));
        Assert.Contains("1 scenario of B.Tests failed — `failures --suite B.Tests`", Run("assertions", suites, "s1", "--suite", "B.Tests", "--failed").Output, StringComparison.Ordinal);
    }

    [Fact]
    public void A_scenario_that_failed_at_an_assertion_nothing_recorded_is_not_said_to_have_failed_without_one()
    {
        // Made inside a block its test opened, with no step open, it is drawn nowhere: what is known is that the report has none.
        var report = Record(id =>
        {
            Track.AssertionPassed("one.Should().Be(1)", "/src/OrderTests.cs", 3);
            DefaultTrackingDiagramOverride.StartOverride(id, "note over orders : arranging");
            Track.AssertionFailed("total.Should().Be(5)", "Expected total to be 5, but found 4.", "/src/OrderTests.cs", 7);
            DefaultTrackingDiagramOverride.EndOverride(id);
        }, ExecutionResult.Failed, error: "Expected total to be 5, but found 4.");

        var output = Run("assertions", report, "--failed").Output;

        Assert.Contains("1 scenario failed, and no failed tracked assertion of it is in the report — `failures` has the message", output, StringComparison.Ordinal);
    }

    [Fact]
    public void A_row_whose_note_is_not_drawn_does_not_take_the_note_of_another_failure()
    {
        // The row's own note is inside a block its test opened, so the one drawn is the other failure's, with the row's words and the row's line: paired
        // by the words, what the scenario failed with was listed nowhere.
        var report = Record(id =>
        {
            StepCollector.StartStep(id, "When", "the order is placed", null, null);
            DefaultTrackingDiagramOverride.StartOverride(id, "note over orders : arranging");
            Track.AssertionFailed("total.Should().Be(5)", "Expected total to be 5, but found 1.", "/src/Helper.cs", 7);
            DefaultTrackingDiagramOverride.EndOverride(id);
            StepCollector.CompleteStep(id, false);
            Track.AssertionFailed("total.Should().Be(5)", "Expected total to be 5, but found 9.", "/src/Helper.cs", 7);
        }, ExecutionResult.Failed, error: "Expected total to be 5, but found 9.");

        var items = Items(report, "--failed");

        Assert.Equal(["Expected total to be 5, but found 1.", "Expected total to be 5, but found 9."], items.Select(i => i.GetProperty("message").GetString()));
        Assert.Equal(["0.0", null], items.Select(i => i.GetProperty("path").GetString()));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Of_two_assertions_alike_in_everything_the_one_outside_has_its_own_note(bool isBefore)
    {
        // The row took the first note that reads like it, and the other one was listed at the address of the row's own.
        void Same() => Track.AssertionPassed("status.Should().Be(200)", "/src/Helper.cs", 7);
        var report = Record(id =>
        {
            StepCollector.StartStep(id, "Given", "an order", null, null);
            StepCollector.CompleteStep(id, true);
            if (isBefore) Same();
            StepCollector.StartStep(id, "When", "it is placed", null, null);
            Same();
            StepCollector.CompleteStep(id, true);
            if (!isBefore) Same();
        });

        Assert.Equal(["s0/1.0", isBefore ? "s0/d0/n0" : "s0/d0/n1"], Items(report).Select(i => i.GetProperty("address").GetString()));
    }

    [Fact]
    public void The_note_on_what_was_cut_names_a_view_that_has_it()
    {
        var message = "Expected body to be " + string.Join(" ", Enumerable.Range(0, 80).Select(i => "word" + i));
        var report = Record(id =>
        {
            StepCollector.StartStep(id, "When", "the order is placed", null, null);
            Track.AssertionFailed("a.Should().Be(b)", message, "/src/OrderTests.cs", 3);
            StepCollector.CompleteStep(id, false);
            Track.AssertionFailed("c.Should().Be(d)", message + " and more", "/src/OrderTests.cs", 4);
        }, ExecutionResult.Failed);

        Assert.Contains("… marks cut text — steps s0 and note s0/d0/n1 print the messages whole", Run("assertions", report).Output, StringComparison.Ordinal);
        Assert.Contains("… marks cut text — steps s0 prints the message whole", Run("assertions", report, "--limit", "1").Output, StringComparison.Ordinal);
    }

    [Fact]
    public void Two_failures_that_differ_in_a_sign_are_two()
    {
        // The row's own note is not drawn in the first report, and in the second it is the later of the two.
        static void Failed(int by, string than) => Track.AssertionFailed($"change.Should().Be({than}5)", $"Expected change to be {than}5, but found {by}.", "/src/Helper.cs", 7);
        var hidden = Record(id =>
        {
            StepCollector.StartStep(id, "When", "the order is placed", null, null);
            DefaultTrackingDiagramOverride.StartOverride(id, "note over orders : arranging");
            Failed(-1, "");
            DefaultTrackingDiagramOverride.EndOverride(id);
            StepCollector.CompleteStep(id, false);
            Failed(1, "");
        }, ExecutionResult.Failed);
        var later = Record(id =>
        {
            Failed(1, "");
            Failed(1, "-");
            StepCollector.StartStep(id, "When", "the order is placed", null, null);
            Failed(-1, "");
            StepCollector.CompleteStep(id, false);
        }, ExecutionResult.Failed);

        Assert.Equal(["Expected change to be 5, but found -1.", "Expected change to be 5, but found 1."], Items(hidden).Select(i => i.GetProperty("message").GetString()));
        Assert.Equal(["Expected change to be 5, but found -1.", "Expected change to be 5, but found 1.", "Expected change to be -5, but found 1."], Items(later).Select(i => i.GetProperty("message").GetString()));
    }

    [Fact]
    public void Of_two_failures_that_differ_in_a_tilde_the_steps_is_its_own()
    {
        // An older release's note loses the tilde, so the two are alike where everything a note can lose is taken off. Here both have all they say.
        static void Failed(string found) => Track.AssertionFailed("path.Should().Be(expected)", $"Expected path to be x, but found {found}.", "/src/Helper.cs", 7);
        var report = Record(id =>
        {
            StepCollector.StartStep(id, "When", "the order is placed", null, null);
            Failed("/orders");
            Failed("~/orders");
            StepCollector.CompleteStep(id, false);
            Failed("~/orders");
        }, ExecutionResult.Failed);
        var before = Record(id =>
        {
            Failed("/orders");
            StepCollector.StartStep(id, "When", "the order is placed", null, null);
            Failed("~/orders");
            StepCollector.CompleteStep(id, false);
        }, ExecutionResult.Failed);

        Assert.Equal("Expected path to be x, but found ~/orders.", Items(report)[^1].GetProperty("message").GetString());
        Assert.Equal(["s0/0.0", "s0/d0/n0"], Items(before).Select(i => i.GetProperty("address").GetString()));
        // And where the steps draw no bars, which say which note is in which step.
        var options = StepCollector.Options;
        try
        {
            StepCollector.Options = options with { ShowStepDelimiters = false };
            before = Record(id =>
            {
                Failed("/orders");
                StepCollector.StartStep(id, "When", "the order is placed", null, null);
                Failed("~/orders");
                StepCollector.CompleteStep(id, false);
            }, ExecutionResult.Failed);
        }
        finally
        {
            StepCollector.Options = options;
        }
        Assert.Equal(["s0/0.0", "s0/d0/n0"], Items(before).Select(i => i.GetProperty("address").GetString()));
    }

    /// <summary>A release before 5.17.0 wrote an assertion's text into its note as it was, where the page took its markup for markup.</summary>
    [Theory]
    [InlineData("path should be ~/orders", "Path should be ~/orders")]
    [InlineData("<b>total</b>", "<b>total</b>")]
    [InlineData("<font color=red>total</font> is <i>5</i>", "<font color=red>total</font> is <i>5</i>")]
    [InlineData("letter should be <U+0041>", "Letter should be <U+0041>")]
    public void A_text_an_older_release_lost_some_of_in_its_note_is_its_rows(string text, string note)
    {
        var report = Written($"@startuml\nhnote across <<assertionNote>> #d4edda\n✓ {note}\nend note\n'__^*__:OrderTests.cs:L12\n@enduml",
            $$"""[ { "keyword": "When", "text": "the order is placed", "status": "Passed", "subSteps": [ { "text": {{JsonSerializer.Serialize(text)}}, "status": "Passed", "assertion": true, "sourceFile": "OrderTests.cs", "sourceLine": 12 } ] } ]""", "5.10.0");

        Assert.Equal("0.0", Assert.Single(Items(report)).GetProperty("path").GetString());
    }

    /// <summary>Under a step, what the row holds and the note draws are one assertion, whatever its text has in it.</summary>
    [Theory]
    [InlineData("a file and no line")]
    [InlineData("a reference to a control character")]
    [InlineData("a code point of a control character")]
    [InlineData("a control character")]
    [InlineData("a font tag")]
    [InlineData("a pair across the width")]
    [InlineData("a code point across the width")]
    [InlineData("a tag across the width")]
    public void Whatever_an_assertion_under_a_step_says_it_is_listed_once(string what)
    {
        for (var room = 0; room < (what.EndsWith("across the width", StringComparison.Ordinal) ? 24 : 1); room++)
        {
            // A word longer than a line, so that the cut falls at every place of what follows it.
            var word = new string('a', DiagramWidth.MaxNoteTextLineChars - room);
            var said = what switch
            {
                "a reference to a control character" => "text.ShouldBe(\"&#0; and &#1;\")",
                "a code point of a control character" => "text.ShouldBe(\"<U+0001>\")",
                "a control character" => "text.ShouldBe(\"\u0001\")",
                "a font tag" => "html.ShouldBe(\"<font color=red>x</font>\")",
                "a pair across the width" => $"url.ShouldBe(\"{word}__b//c__d//e\")",
                "a code point across the width" => $"url.ShouldBe(\"{word}<U+0041>b&#39;c\")",
                "a tag across the width" => $"url.ShouldBe(\"{word}<font color=red>b</font>\")",
                _ => "x.ShouldBe(1)"
            };
            var message = "url\n    should be\n" + said + "\n    but was\nnull";
            var report = Record(id =>
            {
                StepCollector.StartStep(id, "When", "the order is placed", null, null);
                Track.AssertionPassed(said, "/src/OrderTests.cs", what == "a file and no line" ? 0 : 12);
                Track.AssertionFailed(said, message, "/src/OrderTests.cs", what == "a file and no line" ? 0 : 13);
                StepCollector.CompleteStep(id, false);
            }, ExecutionResult.Failed, error: message);

            Assert.Equal(["0.0", "0.1"], Items(report).Select(i => i.GetProperty("path").GetString()));

            // And with no step open, the note alone says as much.
            var outside = Record(_ => Track.AssertionFailed(said, message, "/src/OrderTests.cs", 0), ExecutionResult.Failed, error: message);
            var item = Assert.Single(Items(outside));
            if (what != "a control character")
                Assert.Equal(message, item.GetProperty("message").GetString());
            Assert.Equal(JsonValueKind.Null, item.GetProperty("sourceLine").ValueKind);
            var listed = Run("assertions", outside).Output;
            Assert.Contains("at OrderTests.cs\n", listed.ReplaceLineEndings("\n"), StringComparison.Ordinal);
        }
    }

    [Fact]
    public void A_note_a_release_before_this_cut_in_the_middle_of_an_escape_is_its_rows()
    {
        // Until this release a long token was cut between an escape's tilde and its character, so the break reads back as text.
        var word = new string('a', 90);
        var report = Written($"@startuml\nhnote across <<assertionNote>> #d4edda\n✓ Url should be \"{word}~_~<U+200B>\n_b~_~_c\"\nend note\n'__^*__:OrderTests.cs:L12\n@enduml",
            "[ { \"keyword\": \"When\", \"text\": \"the order is placed\", \"status\": \"Passed\", \"subSteps\": [ { \"text\": \"Url should be \\\"" + word
            + "__b__c\\\"\", \"status\": \"Passed\", \"assertion\": true, \"sourceFile\": \"OrderTests.cs\", \"sourceLine\": 12 } ] } ]");

        Assert.Equal("0.0", Assert.Single(Items(report)).GetProperty("path").GetString());
    }

    /// <summary>Where a failing note's text ends and its message begins, which the note itself does not say.</summary>
    [Theory]
    // Two attempts of a poll: the scenario's error is the last one's, which begins as the first one's message does and ends as it does.
    [InlineData("Count is equal to 5", "Expected count to be equal to 5\nbut found 1\n\nat Assert.That(count).IsEqualTo(5)", "Expected count to be equal to 5\nbut found 3\n\nat Assert.That(count).IsEqualTo(5)")]
    [InlineData("Count should be 10", "count\n    should be\n10\n    but was\n1", "count\n    should be\n10\n    but was\n3")]
    [InlineData("Total should be 5", "Expected 1 to be 5\nat OrderTests.cs:12", "Expected 9 to be 5\nat OrderTests.cs:12")]
    // What the message opens with is not what the error does: a control character is drawn as its picture.
    [InlineData("Text should be expected", "Expected text to be \"\u001B[31mred\" with a length of 12,\nbut found \"red\" with a length of 3.", "Expected text to be \"\u001B[31mred\" with a length of 12,\nbut found \"red\" with a length of 3.")]
    // A value of several lines, in the text and in the message alike, and a line of it in the error too.
    [InlineData("Text should be \"first\nsecond\"", "text\n    should be\n\"first\nsecond\"\n    but was\n\"x\"", "text\n    should be\n\"first\nsecond\"\n    but was\n\"x\"")]
    // The same, and the error is another failure's, or none is known.
    [InlineData("Text should be \"first\nsecond\"", "Expected text to be the same, but it differs at 3.", "Expected another to be the same, but it differs at 4.")]
    [InlineData("Body should be \"\"\"\n{\n  \"id\": 1\n}\n\"\"\"", "Expected body to be the same, but it differs at 3.", null)]
    // The framework says the exception's type, or the step, before its message, and a value with breaks need not be in quotes.
    [InlineData("Order should be Order { Note = a\nb }", "order\n    should be\nOrder { Note = a\nb }\n    but was\nnull", "Shouldly.ShouldAssertException : order\n    should be\nOrder { Note = a\nb }\n    but was\nnull")]
    [InlineData("Order should be Order { Note = a\nb }", "Expected order to be Order { Note = a\nb }, but found <null>.", "Step 2: Expected order to be Order { Note = a\nb }, but found <null>.")]
    // Quotes that close nothing, or are no end: an empty string, an escaped quote, a doubled one in a verbatim string, one in a raw string.
    [InlineData("Name should be \"\"", "Expected name to be null\nbut found \"\"\nat OrderTests.cs:12", "Expected another to be null\nbut found \"x\"\nat OrderTests.cs:12")]
    [InlineData("Size should be \"5\\\" pipe\"", "Expected 1\" to be 5\nat OrderTests.cs:12", "Expected 9\" to be 5\nat OrderTests.cs:12")]
    [InlineData("Size should be @\"5\"\" pipe\"", "Expected 1\" to be 5\nat OrderTests.cs:12", "Expected 9\" to be 5\nat OrderTests.cs:12")]
    // A later line opens as the error does, and goes on in another way.
    [InlineData("Total should be 5", "1 is not 5\nExpected it at OrderTests.cs:12", "Expected 9 to be 5\nat OrderTests.cs:12")]
    [InlineData("Size should be \"\"\"\n5\" pipe\nand more\n\"\"\"", "Expected 1 to be 5\nat OrderTests.cs:12", "Expected 9 to be 5\nat OrderTests.cs:12")]
    // Kronikol's own quotes round a compared value: one of several lines, one cut in the middle of a string, one with an apostrophe, and a word that has one.
    [InlineData("Body should be '{\n  \"orderId\": 7,\n  \"status\": \"Ready...'", "**WARNING** failure message 'Expected body to be 1\nat index 3' went wrong", "**WARNING** failure message 'Expected body to be 2\nat index 3' went wrong")]
    [InlineData("Body should be '[\"47626b75\",\"customer ...'", "Expected body to be \"a match\", but it differs at 1\n  (actual)\n\"Cr", "Expected body to be \"a match\", but it differs at 2\n  (actual)\n\"Cr")]
    [InlineData("Name should be 'O'Brien\nand sons'", "Expected 1 to be 5\nat OrderTests.cs:12", "Expected 9 to be 5\nat OrderTests.cs:12")]
    [InlineData("The customers' basket isn't empty", "Expected 1 to be 5\nat OrderTests.cs:12", "Expected 9 to be 5\nat OrderTests.cs:12")]
    [InlineData("Quote should be '\"'", "Expected 1 to be 5\nat OrderTests.cs:12", "Expected 9 to be 5\nat OrderTests.cs:12")]
    // The label's own second line is what the error opens with, and the message after it reads like the error for longer.
    [InlineData("Lines should be a\ncount\nb", "count\n    should be\n5", "count\n    should be\n5\n    but was\n4")]
    // Only the error says where the message begins, and it opens with a control character, which the note draws as its picture.
    [InlineData("Order should be Order { Note = a\nb }", "\u001B[31morder\u001B[0m\n    should be\nnull", "\u001B[31morder\u001B[0m\n    should be\nnull")]
    // Both open with a line of one character.
    [InlineData("Node should be \"\"\"\n{\n  \"id\": 1\n}\n\"\"\"", "{\n  \"id\": 3\n}\n    should be\n{\n  \"id\": 1\n}", "{\n  \"id\": 2\n}\n    should be\n{\n  \"id\": 1\n}")]
    public void A_failing_note_is_divided_where_its_message_begins(string text, string message, string? error)
    {
        string note;
        using (RequestResponseLogger.IsolateForTests())
        using (TestIdentityScope.Begin("Places an order", TestId))
        {
            Track.AssertionFailed("x", message, "/src/OrderTests.cs", 12);
            note = Draw(RequestResponseLogger.RequestAndResponseLogs);
        }

        // The label as it is given here, in place of the one the expression makes.
        var drawn = Assert.Single(DrawnAssertions.Read(note.Replace("✗ X", "✗ " + PlantUmlCreator.EscapeCreoleMarkup(text)), "s0/d0", error));

        Assert.Equal(PlantUmlCreator.ReplaceXmlInvalidCharacters(message), drawn.Message);
        Assert.Equal(text, drawn.Text);
    }

    [Fact]
    public void A_long_error_is_not_read_again_for_every_line_of_every_note()
    {
        // 200 failures of a hundred lines and an error of 4 MB, none of whose text is theirs: a minute, where the diagram alone takes no time.
        var error = string.Concat(Enumerable.Range(0, 400_000).Select(i => $"line {i % 977}\n"));
        var notes = string.Concat(Enumerable.Range(0, 200).Select(n => $"hnote across <<assertionNote>> #f8d7da\n✗ Item {n} should be \"there\"\n"
            + string.Concat(Enumerable.Range(0, 100).Select(l => $"no such text {n} {l}\n")) + "end note\n"));
        var clock = System.Diagnostics.Stopwatch.StartNew();

        var read = DrawnAssertions.Read("@startuml\n" + notes + "@enduml", "s0/d0", error).Count();

        Assert.Equal(200, read);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(5), $"{clock.Elapsed.TotalSeconds:0.0} s");

        // Nor is what follows a break read again for each blank line before it: 80,000 of them took 54 seconds.
        clock.Restart();
        var blank = Assert.Single(DrawnAssertions.Read("@startuml\nhnote across <<assertionNote>> #f8d7da\n✗ Text should be there\nExpected it" + new string('\n', 200_000) + "but found nothing\nend note\n@enduml", "s0/d0", "Expected it to be there"));
        Assert.Equal("Text should be there", blank.Text);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(5), $"{clock.Elapsed.TotalSeconds:0.0} s");
    }

    /// <summary>An ingest's row wears the mark its note does, and its text keeps the markup the note's reader takes away.</summary>
    [Theory]
    [InlineData("expect(locator('[class~=\"active\"]')).toBeVisible()", null)]
    [InlineData("expect(config.home).toBe('~/orders')", "it is **not**, and <b>never</b> was")]
    [InlineData("the basket holds\nthree things", "expected 3, got 2")]
    [InlineData("<color:red>late</color> orders are <U+0041>", "they are <U+0042>")]
    [InlineData("<font size=2>", null)]
    [InlineData("\n ✓ <b>✗</b> is the mark", null)]
    public void An_ingested_assertion_is_listed_once_whatever_it_says(string text, string? message)
    {
        // The scenario's own error is another assertion's, so it does not say where this one's text ends.
        var reports = Ingested(
            new TestRunRecord { Event = "assertion", TestId = "t", Text = text, Status = message is null ? "passed" : "failed", Error = message, SourceFile = "src/orders.spec.ts", SourceLine = 3, Timestamp = new DateTimeOffset(Start).AddMilliseconds(50) },
            new TestRunRecord { Event = "assertion", TestId = "t", Text = "the last one", Status = "failed", Error = "expected 42, got 41\nand no more", SourceFile = "src/orders.spec.ts", SourceLine = 9, Timestamp = new DateTimeOffset(Start).AddMilliseconds(400) });

        Assert.Equal(["0", "1"], Items(reports).Select(i => i.GetProperty("path").GetString()));
    }

    private string Ingested(params TestRunRecord[] assertions)
    {
        var at = new DateTimeOffset(Start);
        var captures = Directory.CreateDirectory(Path.Combine(_directory, Guid.NewGuid().ToString("N"))).FullName;
        File.WriteAllLines(Path.Combine(captures, "web.ndjson"), InteractionRecord.Pair("t", "places an order", "GET", "http://localhost:8081/orders", "api", "web",
            statusCode: "200", requestTimestamp: at.AddMilliseconds(210), responseTimestamp: at.AddMilliseconds(220)) is var pair ? [pair.Request.ToJson(), pair.Response.ToJson()] : []);
        File.WriteAllLines(Path.Combine(captures, "tests.ndjson"),
        [
            new TestRunRecord { Event = "start", TestId = "t", TestName = "places an order", Feature = "orders.spec.ts", Timestamp = at }.ToJson(),
            .. assertions.Select(a => a.ToJson()),
            new TestRunRecord { Event = "end", TestId = "t", Status = "failed", DurationMs = 500, Error = assertions[^1].Error, Timestamp = at.AddMilliseconds(500) }.ToJson(),
        ]);
        var reports = Path.Combine(captures, "ingested");
        Assert.Equal(0, IngestCommand.Run([captures, "--tests", Path.Combine(captures, "tests.ndjson"), "-o", reports], new StringWriter(), new StringWriter()));
        return reports;
    }

    [Fact]
    public void An_ingested_assertion_is_listed_once_whether_or_not_a_step_was_open()
    {
        var at = new DateTimeOffset(Start);
        var captures = Directory.CreateDirectory(Path.Combine(_directory, "captures")).FullName;
        TestRunRecord Assertion(string text, int ms, bool passed) => new()
        {
            Event = "assertion", TestId = "t", Text = text, Status = passed ? "passed" : "failed", Error = passed ? null : "expected 42, got 41",
            SourceFile = "src/orders.spec.ts", SourceLine = ms, Timestamp = at.AddMilliseconds(ms)
        };
        File.WriteAllLines(Path.Combine(captures, "web.ndjson"), InteractionRecord.Pair("t", "places an order", "GET", "http://localhost:8081/orders", "api", "web",
            statusCode: "200", requestTimestamp: at.AddMilliseconds(210), responseTimestamp: at.AddMilliseconds(220)) is var pair ? [pair.Request.ToJson(), pair.Response.ToJson()] : []);
        File.WriteAllLines(Path.Combine(captures, "tests.ndjson"),
        [
            new TestRunRecord { Event = "start", TestId = "t", TestName = "places an order", Feature = "orders.spec.ts", Timestamp = at }.ToJson(),
            Assertion("the basket is **empty**", 50, true).ToJson(),
            new TestRunRecord { Event = "step", TestId = "t", Text = "open the page", Timestamp = at.AddMilliseconds(100), DurationMs = 200 }.ToJson(),
            Assertion("the banner is visible", 150, true).ToJson(),
            Assertion("the figure equals 42", 400, false).ToJson(),
            new TestRunRecord { Event = "end", TestId = "t", Status = "failed", DurationMs = 500, Timestamp = at.AddMilliseconds(500) }.ToJson(),
        ]);
        var reports = Path.Combine(_directory, "ingested");
        Assert.Equal(0, IngestCommand.Run([captures, "--tests", Path.Combine(captures, "tests.ndjson"), "-o", reports], new StringWriter(), new StringWriter()));

        var items = Items(reports);

        Assert.Equal(3, items.Length);
        Assert.Equal([50, 150, 400], items.Select(i => i.GetProperty("sourceLine").GetInt32()).Order());
        Assert.All(items, i => Assert.Equal(JsonValueKind.String, i.GetProperty("path").ValueKind));
    }

    [Fact]
    public void A_merged_report_lists_what_its_shards_list()
    {
        var first = Record(id =>
        {
            Call(id);
            Track.AssertionPassed("first.Should().Be(1)", "/src/OrderTests.cs", 10);
        }, mergeable: true);
        var second = Record(id =>
        {
            StepCollector.StartStep(id, "When", "the order is placed", null, null);
            Track.AssertionPassed("second.Should().Be(2)", "/src/OrderTests.cs", 12);
            StepCollector.CompleteStep(id, true);
            Track.AssertionFailed("third.Should().Be(3)", "Expected third to be 3, but found 4.", "/src/OrderTests.cs", 14);
        }, ExecutionResult.Failed, mergeable: true);
        var merged = Path.Combine(_directory, "merged");
        var error = new StringWriter();
        Assert.True(MergeCommand.Run([first, second, "-o", Path.Combine(merged, "TestRunReport.html")], new StringWriter(), error, _ => null) == 0, error.ToString());

        static string?[] Texts(IEnumerable<JsonElement> items) => [.. items.Select(i => i.GetProperty("text").GetString()).Order(StringComparer.OrdinalIgnoreCase)];
        Assert.Equal(3, Items(merged).Length);
        Assert.Equal(Texts([.. Items(first), .. Items(second)]), Texts(Items(merged)), StringComparer.OrdinalIgnoreCase);
        Assert.Equal("Third should be 3", Assert.Single(Items(merged, "--failed")).GetProperty("text").GetString());
    }

    [Fact]
    public void A_run_kept_under_runs_is_read_the_same_way()
    {
        var reports = Directory.CreateDirectory(Path.Combine(_directory, "Reports")).FullName;
        File.Copy(Record(id => Call(id)), Path.Combine(reports, "TestRunReport.json"));
        var kept = Directory.CreateDirectory(Path.Combine(reports, "runs", "gh_7_1")).FullName;
        File.Copy(Record(_ => Track.AssertionFailed("total.Should().Be(5)", "Expected total to be 5, but found 4.", "/src/OrderTests.cs", 13), ExecutionResult.Failed), Path.Combine(kept, "TestRunReport.json"));
        new RunManifest { Run = "gh:7:1", At = new DateTimeOffset(Start), Scenarios = 1, Failed = 1, KronikolVersion = "5.45.4", Files = ["TestRunReport.json"], Attachments = [] }.Write(kept);

        Assert.Equal("0", Run("assertions", reports, "--count").Output.Trim());
        Assert.Equal("Total should be 5", Assert.Single(Items(reports, "--run", "gh:7:1", "--failed")).GetProperty("text").GetString());
    }

    [Theory]
    [InlineData("Expected path to be \"~/orders\", but found \"~/baskets\".")]
    [InlineData("Expected url to be \"http://a/b\", but \"http://a/c\" differs near \"c\".")]
    [InlineData("Expected name to be \"**Ann**\" with __one__ tag <b>, <U+0041> and ~~none~~, but found \"\".")]
    [InlineData("* one\n# two\n= three\n| four |\n' five\n!six\nend note")]
    public void A_failure_message_is_text_and_not_markup(string message)
    {
        // The label's creole has been escaped since #210 and the message after it was not: a ~ vanished from the page, two URLs on a
        // line were drawn in italics without their slashes, and the text read back from the note was not the message.
        var report = Record(_ => Track.AssertionFailed("path.Should().Be(expected)", message, "/src/OrderTests.cs", 12), ExecutionResult.Failed);
        var ingested = InteractionRecord.AssertionNotePlantUml("the path is right", passed: false, message);

        Assert.Equal(message, Assert.Single(Items(report)).GetProperty("message").GetString());
        Assert.Equal(message, Assert.Single(DrawnAssertions.Read(ingested, "s0/d0", message)).Message);
    }

    // ─── What the diagram draws (the source the verb reads) ────

    /// <summary>
    /// A marker is two records, and two flows of one test log theirs interleaved. The builder took the first half for the
    /// start of a block that stands in for what is inside it, so the second flow's note was ignored: 400 assertions made by
    /// eight flows at once drew 345 to 365.
    /// </summary>
    [Fact]
    public void Two_assertions_logged_at_once_are_both_drawn()
    {
        var a = Halves("a.Should().Be(1)");
        var b = Halves("b.Should().Be(2)");

        var drawn = Draw([a.Start, b.Start, a.End, b.End]);

        Assert.Contains("A should be 1", drawn, StringComparison.Ordinal);
        Assert.Contains("B should be 2", drawn, StringComparison.Ordinal);
    }

    [Fact]
    public void A_call_logged_between_the_halves_of_an_assertion_is_drawn()
    {
        var a = Halves("a.Should().Be(1)");
        RequestResponseLog[] call;
        using (RequestResponseLogger.IsolateForTests())
        {
            Call(TestId, "/between");
            call = RequestResponseLogger.RequestAndResponseLogs;
        }

        var drawn = Draw([a.Start, .. call, a.End]);

        Assert.Contains("/between", drawn, StringComparison.Ordinal);
    }

    [Fact]
    public void A_block_a_test_overrides_still_stands_in_for_the_calls_inside_it()
    {
        RequestResponseLog[] logs;
        using (RequestResponseLogger.IsolateForTests())
        {
            Call(TestId, "/before");
            DefaultTrackingDiagramOverride.StartOverride(TestId, "note over orders : a retry loop");
            Call(TestId, "/inside");
            DefaultTrackingDiagramOverride.EndOverride(TestId);
            Call(TestId, "/after");
            logs = RequestResponseLogger.RequestAndResponseLogs;
        }

        var drawn = Draw(logs);

        Assert.Contains("a retry loop", drawn, StringComparison.Ordinal);
        Assert.Contains("/before", drawn, StringComparison.Ordinal);
        Assert.Contains("/after", drawn, StringComparison.Ordinal);
        Assert.DoesNotContain("/inside", drawn, StringComparison.Ordinal);
    }

    /// <summary>
    /// The second half of a marker ended whatever block was open, so a block lasted until the first assertion, step or row in it, and the
    /// calls after that were drawn though the block was there to hide them.
    /// </summary>
    [Theory]
    [InlineData("an assertion")]
    [InlineData("a step")]
    [InlineData("a row")]
    [InlineData("a fragment")]
    public void A_block_a_test_opens_lasts_until_the_test_ends_it(string whatIsInIt)
    {
        RequestResponseLog[] logs;
        using (RequestResponseLogger.IsolateForTests())
        using (TestIdentityScope.Begin("Places an order", TestId))
        {
            DefaultTrackingDiagramOverride.StartOverride(TestId, "note over orders : a retry loop");
            switch (whatIsInIt)
            {
                case "an assertion": Track.AssertionPassed("a.Should().Be(1)"); break;
                case "a step": DefaultTrackingDiagramOverride.InsertPlantUml(TestId, "hnote across <<stepDelimiter>> #black:<color:white>When", DiagramMarkerKind.Step); break;
                case "a row": DefaultTrackingDiagramOverride.InsertPlantUml(TestId, "hnote across #lightyellow : Row 1", DiagramMarkerKind.Row); break;
                default: DefaultTrackingDiagramOverride.InsertPlantUml(TestId, "== half way =="); break;
            }
            Call(TestId, "/inside");
            DefaultTrackingDiagramOverride.EndOverride(TestId, "note over orders : done");
            Call(TestId, "/after");
            logs = RequestResponseLogger.RequestAndResponseLogs;
        }

        var drawn = Draw(logs);

        Assert.Contains("a retry loop", drawn, StringComparison.Ordinal);
        Assert.DoesNotContain("/inside", drawn, StringComparison.Ordinal);
        Assert.Contains("note over orders : done", drawn, StringComparison.Ordinal);
        Assert.Contains("/after", drawn, StringComparison.Ordinal);
    }

    [Fact]
    public void Fragments_inserted_at_once_are_both_drawn_and_so_is_a_call_between_their_halves()
    {
        RequestResponseLog[] first, second, call;
        using (RequestResponseLogger.IsolateForTests())
        {
            DefaultTrackingDiagramOverride.InsertPlantUml(TestId, "== the first ==");
            first = RequestResponseLogger.RequestAndResponseLogs;
        }
        using (RequestResponseLogger.IsolateForTests())
        {
            DefaultTrackingDiagramOverride.InsertTestDelimiter(TestId, "the second");
            second = RequestResponseLogger.RequestAndResponseLogs;
        }
        using (RequestResponseLogger.IsolateForTests())
        {
            Call(TestId, "/between");
            call = RequestResponseLogger.RequestAndResponseLogs;
        }

        var drawn = Draw([first[0], second[0], .. call, first[1], second[1]]);

        Assert.Contains("== the first ==", drawn, StringComparison.Ordinal);
        Assert.Contains("Test the second", drawn, StringComparison.Ordinal);
        Assert.Contains("/between", drawn, StringComparison.Ordinal);
    }

    /// <summary>A block is one whatever kind its author gives it: the kind says what the fragment is, and how it was put in says whether it stands in for calls.</summary>
    [Theory]
    [InlineData(DiagramMarkerKind.Row, DiagramMarkerKind.Row)]
    [InlineData(DiagramMarkerKind.Step, DiagramMarkerKind.Step)]
    [InlineData(DiagramMarkerKind.Assertion, DiagramMarkerKind.Assertion)]
    [InlineData(DiagramMarkerKind.Custom, DiagramMarkerKind.Row)]
    [InlineData(DiagramMarkerKind.Row, DiagramMarkerKind.Custom)]
    public void A_block_stands_in_for_its_calls_whatever_kind_it_is_given(DiagramMarkerKind start, DiagramMarkerKind end)
    {
        RequestResponseLog[] logs;
        using (RequestResponseLogger.IsolateForTests())
        {
            DefaultTrackingDiagramOverride.StartOverride(TestId, "note over orders : a retry loop", start);
            Call(TestId, "/inside");
            DefaultTrackingDiagramOverride.EndOverride(TestId, "note over orders : done", end);
            Call(TestId, "/after");
            logs = RequestResponseLogger.RequestAndResponseLogs;
        }

        var drawn = Draw(logs);

        Assert.Contains("a retry loop", drawn, StringComparison.Ordinal);
        Assert.DoesNotContain("/inside", drawn, StringComparison.Ordinal);
        Assert.Contains("note over orders : done", drawn, StringComparison.Ordinal);
        Assert.Contains("/after", drawn, StringComparison.Ordinal);
    }

    /// <summary>A capture has the two halves and not how they were put in: a step's, an assertion's and a row's are markers there, and any other pair a block.</summary>
    [Theory]
    [InlineData(DiagramMarkerKind.Step, true)]
    [InlineData(DiagramMarkerKind.Assertion, true)]
    [InlineData(DiagramMarkerKind.Row, true)]
    [InlineData(DiagramMarkerKind.Custom, false)]
    public void A_marker_read_back_from_a_capture_hides_no_call(DiagramMarkerKind kind, bool isDrawn)
    {
        RequestResponseLog[] marker, call;
        using (RequestResponseLogger.IsolateForTests())
        {
            DefaultTrackingDiagramOverride.InsertPlantUml(TestId, "note over orders : a marker", kind);
            marker = RequestResponseLogger.RequestAndResponseLogs;
        }
        using (RequestResponseLogger.IsolateForTests())
        {
            Call(TestId, "/between");
            call = RequestResponseLogger.RequestAndResponseLogs;
        }
        RequestResponseLog[] logs = [marker[0], .. call, marker[1]];

        var drawn = Draw([.. logs.SelectMany(log => InteractionRecord.FromJson(InteractionRecord.FromLog(log).ToJson()).ToLogs())]);

        Assert.Contains("a marker", drawn, StringComparison.Ordinal);
        Assert.Equal(isDrawn, drawn.Contains("/between", StringComparison.Ordinal));
    }

    [Fact]
    public void A_block_in_a_capture_lasts_through_an_ingested_assertion()
    {
        RequestResponseLog[] logs;
        using (RequestResponseLogger.IsolateForTests())
        {
            DefaultTrackingDiagramOverride.StartOverride(TestId, "note over orders : a retry loop");
            Call(TestId, "/inside");
            DefaultTrackingDiagramOverride.EndOverride(TestId);
            logs = RequestResponseLogger.RequestAndResponseLogs;
        }
        var records = logs.Select(InteractionRecord.FromLog).ToList();
        records.Insert(1, InteractionRecord.AssertionMarker(TestId, "it is retried", passed: true, new DateTimeOffset(Start)));

        var drawn = Draw([.. records.SelectMany(record => record.ToLogs())]);

        Assert.Contains("a retry loop", drawn, StringComparison.Ordinal);
        Assert.DoesNotContain("/inside", drawn, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("!isOpen", "✓ <U+0021>isOpen")]
    [InlineData("*pointer == 1", "✓ ~*Pointer == 1")]
    [InlineData("x == \"\u0085\"", "✓ X == \"<U+0085>\"")]
    public void A_label_is_escaped_as_it_was_before_it_was_broken_first(string expression, string drawn)
    {
        // The bytes of an assertion that fits on its line are 5.45's: only one that is wrapped is written another way.
        RequestResponseLog[] logs;
        using (RequestResponseLogger.IsolateForTests())
        using (TestIdentityScope.Begin("Places an order", TestId))
        {
            Track.AssertionPassed(expression);
            logs = RequestResponseLogger.RequestAndResponseLogs;
        }

        Assert.Contains("#d4edda\n" + drawn + "\nend note", logs[0].PlantUml!.ReplaceLineEndings("\n"), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_fragment_on_the_second_half_of_a_marker_is_drawn_still(bool isReadFromACapture)
    {
        RequestResponseLog[] logs;
        using (RequestResponseLogger.IsolateForTests())
        {
            DefaultTrackingDiagramOverride.StartOverride(TestId, "note over orders : opened", DiagramMarkerKind.Row);
            DefaultTrackingDiagramOverride.EndOverride(TestId, "note over orders : closed", DiagramMarkerKind.Row);
            logs = RequestResponseLogger.RequestAndResponseLogs;
        }
        if (isReadFromACapture)
            logs = [.. logs.SelectMany(log => InteractionRecord.FromJson(InteractionRecord.FromLog(log).ToJson()).ToLogs())];

        var drawn = Draw(logs);

        Assert.Contains("note over orders : opened", drawn, StringComparison.Ordinal);
        Assert.Contains("note over orders : closed", drawn, StringComparison.Ordinal);
    }

    private const string TestId = "two-flows-of-one-test";

    private static (RequestResponseLog Start, RequestResponseLog End) Halves(string expression)
    {
        using (RequestResponseLogger.IsolateForTests())
        using (TestIdentityScope.Begin("Places an order", TestId))
        {
            Track.AssertionPassed(expression);
            var halves = RequestResponseLogger.RequestAndResponseLogs;
            Assert.Equal(2, halves.Length);
            return (halves[0], halves[1]);
        }
    }

    private static string Draw(RequestResponseLog[] logs) =>
        string.Join("\n", PlantUmlCreator.GetPlantUmlImageTagsPerTestId(logs, clientSideSplitting: true).SelectMany(t => t.PlantUmls.Select(p => p.PlainText)));
}
