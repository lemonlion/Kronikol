using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kronikol.Reports;
using Kronikol.Reports.Merge;
using Kronikol.Tool;
using Kronikol.Tracking;

namespace Kronikol.Tests.Reports.Merge;

/// <summary>
/// Where a merged CI summary gets its pictures (plans/MERGE_AS_ONE_RUN_PLAN.md 2.7 and Q7). A job summary cannot draw a
/// diagram, so <c>CiSummary.md</c> names each as a picture on a PlantUML server, at an address that holds the diagram's
/// source, captured bodies and all. A run asks the server <see cref="ReportConfigurationOptions.PlantUmlServerBaseUrl"/>
/// names. A merge had no way to know it and asked the default's: a mergeable file says it now, and a merge asks that server
/// or, where its reports do not name one, none.
/// </summary>
[Collection("DiagramsFetcher")]
public class MergeAsksTheRunsServerTests : IDisposable
{
    private const string Own = "https://plantuml.corp.example/plantuml";
    private const string Other = "https://diagrams.other.example";
    private const string Default = "https://plantuml.com/plantuml";
    private static readonly DateTime Start = new(2026, 12, 28, 9, 0, 0, DateTimeKind.Utc);

    private readonly string _dir = Directory.CreateTempSubdirectory("kronikol-merge-server").FullName;

    public void Dispose()
    {
        DefaultDiagramsFetcher.Reset();
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        GC.SuppressFinalize(this);
    }

    [Theory]
    [InlineData(ExecutionResult.Passed)]
    [InlineData(ExecutionResult.Failed)]
    public void The_summary_asks_the_server_the_runs_used(ExecutionResult result)
    {
        var shards = new[] { Shard("a", Own, result), Shard("b", Own, result) };

        var (summary, _, error) = Merge(shards);

        // Two pictures, each the shard's own diagram, on the runs' server and nowhere else.
        Assert.Equal(2, Pictures(summary).Count);
        Assert.All(Pictures(summary), picture => Assert.StartsWith(Own + "/svg/", picture, StringComparison.Ordinal));
        Assert.DoesNotContain("plantuml.com", summary, StringComparison.Ordinal);
        Assert.DoesNotContain("PlantUML server", error, StringComparison.Ordinal);
    }

    [Fact]
    public void Runs_at_the_default_have_the_pictures_they_had()
    {
        var (summary, _, error) = Merge([Shard("a", null), Shard("b", null)]);

        Assert.Equal(2, Pictures(summary).Count);
        Assert.All(Pictures(summary), picture => Assert.StartsWith(Default + "/svg/", picture, StringComparison.Ordinal));
        Assert.DoesNotContain("PlantUML server", error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(ExecutionResult.Passed)]
    [InlineData(ExecutionResult.Failed)]
    public void Runs_of_two_servers_get_no_picture_their_sources_and_the_reason(ExecutionResult result)
    {
        var (summary, _, error) = Merge([Shard("a", Own, result), Shard("b", null, result), Shard("c", Other, result)]);

        Assert.Empty(Pictures(summary));
        // No diagram's source is in an address, and each is still there to read.
        Assert.DoesNotContain("/svg/", summary, StringComparison.Ordinal);
        Assert.Equal(3, summary.Split("```plantuml").Length - 1);
        Assert.Contains("without pictures", summary, StringComparison.Ordinal);
        // The servers are named where the person who can settle it reads.
        Assert.Contains("CiSummary.md", error, StringComparison.Ordinal);
        foreach (var server in new[] { Own, Default, Other })
            Assert.Contains(server, error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void A_report_that_does_not_say_gets_no_picture(int silent)
    {
        // As an older Kronikol wrote it: nothing tells whether its run used a server of its own.
        var shards = new[] { Shard("a", Own), Shard("b", Own) };
        foreach (var shard in shards.Take(silent))
            Edit(shard, root => root.Remove("reportOptions"));

        var (summary, _, error) = Merge(shards);

        Assert.Empty(Pictures(summary));
        Assert.Contains("without pictures", summary, StringComparison.Ordinal);
        Assert.Contains($"{silent} of 2 reports", error, StringComparison.Ordinal);
    }

    [Fact]
    public void A_merge_with_no_diagram_to_draw_says_nothing_of_servers()
    {
        var shards = new[] { Shard("a", Own, calls: false), Shard("b", Other, calls: false) };

        var (summary, _, error) = Merge(shards);

        Assert.DoesNotContain("without pictures", summary, StringComparison.Ordinal);
        Assert.DoesNotContain("PlantUML server", error, StringComparison.Ordinal);
    }

    [Fact]
    public void Without_a_summary_nothing_is_said_of_servers()
    {
        var output = new StringWriter();
        var error = new StringWriter();

        var exit = MergeCommand.Run([Shard("a", Own), Shard("b", Other), "-o", Path.Combine(_dir, "Combined.html")], output, error, _ => null);

        Assert.True(exit == 0, error.ToString());
        Assert.DoesNotContain("PlantUML server", output + error.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void A_merge_of_merges_asks_the_same_server()
    {
        var first = MergeInto("first", [Shard("a", Own), Shard("b", Own)]);

        var (summary, _, _) = Merge([first, Shard("c", Own)]);

        Assert.Equal(3, Pictures(summary).Count);
        Assert.All(Pictures(summary), picture => Assert.StartsWith(Own + "/svg/", picture, StringComparison.Ordinal));
    }

    [Fact]
    public void A_merge_of_reports_that_differ_does_not_say_and_the_next_merge_asks_none()
    {
        var first = MergeInto("first", [Shard("a", Own), Shard("b", Other)]);

        // It says that it was asked, and names no server.
        Assert.Equal(["recordedBy"], Root(first)["reportOptions"]!.AsObject().Select(member => member.Key));
        var (summary, _, _) = Merge([first, Shard("c", Own)]);
        Assert.Empty(Pictures(summary));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_mergeable_file_says_the_server_its_run_uses(bool compressed)
    {
        Assert.Equal(Own, Root(Shard("a", Own, compressed: compressed))["reportOptions"]!["plantUmlServerBaseUrl"]!.GetValue<string>());
        // At the default too: a file without it is one that cannot say.
        Assert.Equal(Default, Root(Shard("b", null, compressed: compressed))["reportOptions"]!["plantUmlServerBaseUrl"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("https://ann:s3cret@plantuml.corp.example/plantuml", "https://plantuml.corp.example/plantuml")]
    [InlineData("https://token@plantuml.corp.example", "https://plantuml.corp.example")]
    [InlineData("https://plantuml.corp.example/render/@latest", "https://plantuml.corp.example/render/@latest")]
    public void A_password_before_the_servers_host_is_not_recorded(string server, string recorded)
    {
        Assert.Equal(recorded, Root(Shard("a", server))["reportOptions"]!["plantUmlServerBaseUrl"]!.GetValue<string>());
    }

    [Fact]
    public void A_compressed_shard_is_read_the_same()
    {
        var (summary, _, _) = Merge([Shard("a", Own, compressed: true), Shard("b", Own)]);

        Assert.Equal(2, Pictures(summary).Count);
        Assert.All(Pictures(summary), picture => Assert.StartsWith(Own + "/svg/", picture, StringComparison.Ordinal));
    }

    [Fact]
    public void The_standard_data_file_does_not_gain_the_key()
    {
        Assert.False(Root(Shard("a", Own, mergeable: false)).ContainsKey("reportOptions"));
    }

    [Fact]
    public void The_library_asks_the_runs_server_unless_it_is_given_another()
    {
        var merged = MergeableReportRenderer.MergeFiles([Shard("a", Own), Shard("b", Own)]);

        // Options of the caller's own, which say nothing of a server: the runs' own is asked, not the default.
        Assert.All(Written(new ReportConfigurationOptions { WriteCiSummary = true }), p => Assert.StartsWith(Own + "/svg/", p, StringComparison.Ordinal));
        Assert.All(Written(new ReportConfigurationOptions { WriteCiSummary = true, PlantUmlServerBaseUrl = Other }), p => Assert.StartsWith(Other + "/svg/", p, StringComparison.Ordinal));

        List<string> Written(ReportConfigurationOptions options)
        {
            var html = MergeableReportRenderer.Render(merged, Path.Combine(_dir, "Library.html"));
            MergedRunOutputs.Write(merged, html, null, options, TextWriter.Null, TextWriter.Null, _ => null);
            var pictures = Pictures(File.ReadAllText(Path.Combine(_dir, "CiSummary.md")));
            Assert.Equal(2, pictures.Count);
            return pictures;
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    public void The_library_given_no_server_names_no_picture_and_blames_no_report(string? none)
    {
        var merged = MergeableReportRenderer.MergeFiles([Shard("a", Own), Shard("b", Own)]);
        var error = new StringWriter();

        var html = MergeableReportRenderer.Render(merged, Path.Combine(_dir, "Library.html"));
        MergedRunOutputs.Write(merged, html, null, new ReportConfigurationOptions { WriteCiSummary = true, PlantUmlServerBaseUrl = none! }, TextWriter.Null, error, _ => null);

        // The caller's own choice, as a run's is.
        var summary = File.ReadAllText(Path.Combine(_dir, "CiSummary.md"));
        Assert.Empty(Pictures(summary));
        Assert.Contains("```plantuml", summary, StringComparison.Ordinal);
        Assert.DoesNotContain("without pictures", summary, StringComparison.Ordinal);
        Assert.DoesNotContain("PlantUML server", error.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void A_run_told_an_empty_server_names_no_picture_and_neither_does_its_merge(string empty)
    {
        // It wrote ![diagram](/svg/...): a broken picture, with the diagram's source in the address of whoever shows the page.
        var shard = Shard("a", empty);

        Assert.Empty(Pictures(File.ReadAllText(Path.Combine(Path.GetDirectoryName(shard)!, "CiSummary.md"))));
        Assert.Contains("```plantuml", File.ReadAllText(Path.Combine(Path.GetDirectoryName(shard)!, "CiSummary.md")), StringComparison.Ordinal);
        var (summary, _, error) = Merge([shard]);
        Assert.Empty(Pictures(summary));
        Assert.DoesNotContain("PlantUML server", error, StringComparison.Ordinal);
    }

    [Fact]
    public void A_truncated_diagram_without_a_server_has_its_source_and_no_empty_section()
    {
        Feature[] features = [new() { DisplayName = "Orders", Scenarios = [new Scenario { Id = "t", DisplayName = "Place order", Result = ExecutionResult.Passed }] }];

        var markdown = CiSummaryGenerator.GenerateMarkdown(features, [new("t", "", "@startuml\nA -> B : cut\n@enduml")], [new("t", "", "@startuml\nA -> B : the whole of it\n@enduml")],
            Start, Start.AddMinutes(1), plantUmlServerBaseUrl: "");

        Assert.DoesNotContain("![diagram]", markdown, StringComparison.Ordinal);
        Assert.DoesNotContain("Truncated Sequence Diagram", markdown, StringComparison.Ordinal);
        Assert.Contains("the whole of it", markdown, StringComparison.Ordinal);
        Assert.Equal(1, markdown.Split("<summary>Full Sequence Diagram").Length - 1);
    }

    [Fact]
    public void The_schema_takes_the_key_and_what_a_later_version_adds_to_it()
    {
        var shard = Shard("a", Own);
        var schema = Path.Combine(_dir, "Report.schema.json");
        File.Move(ReportGenerator.GenerateTestRunReportSchema($"Server_{Guid.NewGuid():N}.schema.json", DataFormat.Json), schema);

        Assert.Empty(SchemaValidationTests.Validate(schema, shard));
        Edit(shard, root => root["reportOptions"]!["anOptionOfALaterVersion"] = true);
        Assert.Empty(SchemaValidationTests.Validate(schema, shard));
        Edit(shard, root => root["reportOptions"]!["plantUmlServerBaseUrl"] = 7);
        Assert.NotEmpty(SchemaValidationTests.Validate(schema, shard));
    }

    [Theory]
    [InlineData("7")]
    [InlineData("\"https://plantuml.com/plantuml\"")]
    [InlineData("{ \"plantUmlServerBaseUrl\": 7 }")]
    [InlineData("{ \"plantUmlServerBaseUrl\": null }")]
    [InlineData("{}")]
    public void A_key_of_another_shape_is_a_report_that_does_not_say(string written)
    {
        var shard = Shard("a", Own);
        Edit(shard, root => root["reportOptions"] = JsonNode.Parse(written));

        var (summary, _, _) = Merge([shard]);

        Assert.Empty(Pictures(summary));
        Assert.Contains("without pictures", summary, StringComparison.Ordinal);
    }

    // ─── Helpers ───────────────────────────────────────────────

    /// <summary>The addresses of a summary's pictures.</summary>
    private static List<string> Pictures(string summary) =>
        summary.Split("![diagram](").Skip(1).Select(rest => rest[..rest.IndexOf(')')]).ToList();

    private static JsonObject Root(string file) => JsonNode.Parse(ReportFile.ReadAny(file))!.AsObject();

    private static void Edit(string file, Action<JsonObject> edit)
    {
        var root = Root(file);
        edit(root);
        File.WriteAllText(file, root.ToJsonString());
    }

    private (string Summary, string Output, string Error) Merge(string[] shards)
    {
        var folder = Directory.CreateDirectory(Path.Combine(_dir, "out-" + Guid.NewGuid().ToString("N")[..8])).FullName;
        var output = new StringWriter();
        var error = new StringWriter();
        var exit = MergeCommand.Run([.. shards, "-o", Path.Combine(folder, "Combined.html"), "--ci-summary"], output, error, _ => null);
        Assert.True(exit == 0, error.ToString());
        return (File.ReadAllText(Path.Combine(folder, "CiSummary.md")), output.ToString(), error.ToString());
    }

    private string MergeInto(string name, string[] shards)
    {
        var folder = Directory.CreateDirectory(Path.Combine(_dir, name)).FullName;
        var error = new StringWriter();
        Assert.True(MergeCommand.Run([.. shards, "-o", Path.Combine(folder, "Combined.html")], TextWriter.Null, error, _ => null) == 0, error.ToString());
        return Path.Combine(folder, "Combined.json");
    }

    /// <summary>One scenario with one call, written by a run whose options name <paramref name="server"/>, or none where it is null.</summary>
    private string Shard(string name, string? server, ExecutionResult result = ExecutionResult.Passed, bool compressed = false, bool mergeable = true, bool calls = true)
    {
        var testId = $"server-{name}-{Guid.NewGuid():N}";
        if (calls)
        {
            var pair = Guid.NewGuid();
            RequestResponseLogger.Log(new RequestResponseLog("Place order " + name, testId, HttpMethod.Post, $"{{\"card\":\"{name}\"}}", new Uri("http://orders/api/orders"), [], "Orders", "Tests",
                RequestResponseType.Request, pair, pair, false) { Timestamp = Start.AddSeconds(1) });
            RequestResponseLogger.Log(new RequestResponseLog("Place order " + name, testId, HttpMethod.Post, "{}", new Uri("http://orders/api/orders"), [], "Orders", "Tests",
                RequestResponseType.Response, pair, pair, false, HttpStatusCode.Created) { Timestamp = Start.AddSeconds(2) });
        }
        Feature[] features =
        [
            new Feature
            {
                DisplayName = "Orders " + name,
                Scenarios = [new Scenario { Id = testId, DisplayName = "Place order " + name, Result = result, ErrorMessage = result == ExecutionResult.Failed ? "boom" : null, Duration = TimeSpan.FromSeconds(1) }]
            }
        ];
        var options = new ReportConfigurationOptions
        {
            ReportsFolderPath = Path.Combine(_dir, name + (compressed ? "-krkl" : "")),
            GenerateMergeableData = mergeable,
            CompressTestRunReport = compressed,
            WriteCiSummary = true,
            SuiteName = "Server.Tests",
            // The data file and the summary are all these facts read of a run: no pages, and none of what stands beside them.
            GenerateTestRunReport = false,
            GenerateSpecificationsReport = false,
            GenerateSpecificationsData = false,
            GenerateComponentDiagram = false,
            GenerateFailuresDigest = false,
            GenerateServiceCard = false,
            GenerateHistoryFragment = false,
            WriteAgentInstructions = false,
            WriteQueryScript = false,
            WriteRunSummaryToConsole = false
        };
        if (server is not null)
            options.PlantUmlServerBaseUrl = server;

        DefaultDiagramsFetcher.Reset();
        ReportGenerator.CreateStandardReportsWithDiagramsInEnvironment(features, Start, Start.AddMinutes(1), options, RunEnvironment.Unrecorded, _ => null);
        DefaultDiagramsFetcher.Reset();
        return Path.Combine(options.ReportsFolderPath, compressed ? "TestRunReport.krkl" : "TestRunReport.json");
    }
}
