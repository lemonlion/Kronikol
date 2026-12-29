using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using System.Xml.Schema;
using Kronikol.History;
using Kronikol.Reports;
using Kronikol.Reports.Merge;
using Kronikol.Tool;

namespace Kronikol.Tests.Reports;

/// <summary>
/// A result that is a default and no verdict (<see cref="Scenario.ResultDefaulted"/>: a test that started and never ended, every test of an xUnit v2
/// suite without Kronikol's framework) is marked in the data files (#153, plans/MERGE_AS_ONE_RUN_PLAN.md 7). They wrote it as the pass it was given, so
/// a merge could not leave the specifications blank for it, as its run did, and history read a pass where the run's own line of the ledger has none.
/// </summary>
[Collection("DiagramsFetcher")]
public class ResultDefaultedDataTests : IDisposable
{
    private static readonly DateTime Start = new(2026, 12, 28, 10, 0, 0, DateTimeKind.Utc);
    private readonly string _dir = Directory.CreateTempSubdirectory("kronikol-defaulted").FullName;

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        GC.SuppressFinalize(this);
    }

    private static Feature[] Features() =>
    [
        new Feature
        {
            DisplayName = "Orders", Scenarios =
            [
                new Scenario { Id = "ended", DisplayName = "Places an order", Result = ExecutionResult.Passed, Duration = TimeSpan.FromSeconds(1) },
                new Scenario { Id = "crashed", DisplayName = "Cancels an order", Result = ExecutionResult.Passed, ResultDefaulted = true }
            ]
        }
    ];

    /// <summary>On that scenario, right after the result it is about, and on no other, so that every other file has the bytes it had.</summary>
    [Fact]
    public void The_data_files_mark_it_on_that_scenario_alone()
    {
        using var json = JsonDocument.Parse(File.ReadAllText(Data("json", DataFormat.Json)));
        var scenarios = json.RootElement.GetProperty("features")[0].GetProperty("scenarios").EnumerateArray().ToDictionary(s => s.GetProperty("name").GetString()!);
        Assert.False(scenarios["Places an order"].TryGetProperty("resultDefaulted", out _));
        Assert.True(scenarios["Cancels an order"].GetProperty("resultDefaulted").GetBoolean());
        var keys = scenarios["Cancels an order"].EnumerateObject().Select(p => p.Name).ToList();
        Assert.Equal("resultDefaulted", keys[keys.IndexOf("result") + 1]);

        var mark = Assert.Single(XDocument.Load(Data("xml", DataFormat.Xml)).Descendants("ResultDefaulted"));
        Assert.Equal(("true", "Cancels an order"), (mark.Value, mark.Parent!.Element("Name")!.Value));

        var yaml = File.ReadAllText(Data("yml", DataFormat.Yaml));
        Assert.Single(Regex.Matches(yaml, "^        Result: Passed\n        ResultDefaulted: true$", RegexOptions.Multiline));
        Assert.Single(Regex.Matches(yaml, "ResultDefaulted"));
    }

    [Fact]
    public void The_marked_files_pass_their_schemas()
    {
        Assert.Empty(SchemaValidationTests.Validate(ReportGenerator.GenerateTestRunReportSchema(Path.Combine(_dir, "json.schema.json"), DataFormat.Json), Data("json", DataFormat.Json)));
        Assert.Empty(YamlSchemaValidationTests.ValidateYaml(ReportGenerator.GenerateTestRunReportSchema(Path.Combine(_dir, "yml.schema.json"), DataFormat.Yaml), Data("yml", DataFormat.Yaml)));

        var schemas = new XmlSchemaSet();
        schemas.Add("", System.Xml.XmlReader.Create(new StringReader(File.ReadAllText(ReportGenerator.GenerateTestRunReportSchema(Path.Combine(_dir, "data.xsd"), DataFormat.Xml)))));
        var errors = new List<string>();
        XDocument.Load(Data("xml", DataFormat.Xml)).Validate(schemas, (_, e) => errors.Add(e.Message));
        Assert.Empty(errors);
    }

    /// <summary>A merge reads the mark back, and a scenario without one has the verdict it says.</summary>
    [Fact]
    public void A_mergeable_file_hands_it_back()
    {
        var json = ReportGenerator.GenerateMergeableReportJson(Features(), Start, Start.AddSeconds(9), diagramLookup: null,
            componentRelationships: null, internalFlowSegmentData: null, wholeTestFlow: null, WholeTestFlowVisualization.None, ciMetadata: null);

        Assert.Equal([false, true], MergeableReportReader.Parse(json).Features[0].Scenarios.Select(s => s.ResultDefaulted));
    }

    /// <summary>
    /// History read from the file alone, as <c>history import</c> and <c>query history</c> read a report whose <c>History.run.json</c> is not there, has what the run's
    /// own line has: no verdict. It had a pass.
    /// </summary>
    [Fact]
    public void History_read_from_the_file_has_no_verdict_for_it()
    {
        Data("json", DataFormat.Json);
        var ledger = Path.Combine(_dir, ".kronikol", "history.jsonl");
        var error = new StringWriter();

        var exit = HistoryCommand.Run(["import", Path.Combine(_dir, "data.json"), "--history", ledger], new StringWriter(), error, _ => null);

        Assert.True(exit == 0, error.ToString());
        var read = HistoryLedgerReader.Read(ledger, 50).Ledger!;
        var recorded = Assert.Single(read.Runs(Assert.Single(read.Suites))).Results;
        // As the run's own line would have it: the features by name, the scenarios in their order there.
        Assert.Equal(HistoryRunBuilder.Build(Features(), [], null, null, new DateTimeOffset(Start), new HistoryBuildOptions()).Run.Results, recorded);
        Assert.Contains(HistoryFormat.Unknown, recorded);
    }

    /// <summary>The query's list of scenarios says of which one it is, for a reader and for a program, and of no other.</summary>
    [Fact]
    public void The_querys_rows_say_it()
    {
        var output = new StringWriter();
        Assert.Equal(0, Kronikol.Query.QueryCommand.Run(["scenarios", Data("json", DataFormat.Json)], output, new StringWriter()));

        var lines = output.ToString().Split('\n');
        Assert.Contains("no verdict, a default", Assert.Single(lines, line => line.Contains("Cancels an order", StringComparison.Ordinal)), StringComparison.Ordinal);
        Assert.DoesNotContain("no verdict", Assert.Single(lines, line => line.Contains("Places an order", StringComparison.Ordinal)), StringComparison.Ordinal);
    }

    private string Data(string extension, DataFormat format) =>
        ReportGenerator.GenerateTestRunReportData(Features(), Start, Start.AddSeconds(9), Path.Combine(_dir, "data." + extension), format);
}
