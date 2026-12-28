using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using System.Xml.Schema;
using Kronikol.History;
using Kronikol.Query;
using Kronikol.Reports;
using Kronikol.Reports.Merge;
using Kronikol.Tests.Reports;
using Kronikol.Tool;
using YamlDotNet.RepresentationModel;
using static Kronikol.Tests.History.RunIdentityWorld;

namespace Kronikol.Tests.History;

/// <summary>
/// The data file says which run it is (#230, plans/RUN_IDENTITY_PLAN.md 5.1 and 5.2): <c>runIds</c>, a list, since a merged report can
/// be several recorded runs. A run worked its id out before it wrote anything, and put it in every file but the one that travels.
/// </summary>
[Collection("DiagramsFetcher")]
public class RunIdentityFileTests : IDisposable
{
    private readonly RunIdentityWorld _world = new();

    public void Dispose()
    {
        _world.Dispose();
        GC.SuppressFinalize(this);
    }

    public static TheoryData<string> EveryKind => RunIdentityWorld.EveryKind;

    private static readonly Ran Place = RunIdentityReadings.Place;

    // ─── What a run writes ─────────────────────────────────────

    [Theory]
    [MemberData(nameof(EveryKind))]
    public void A_data_file_says_the_id_its_run_is_recorded_under(string kind)
    {
        var reports = _world.Run(kind, 7, "run7", [Place], appends: true);

        var id = IdOf(kind, 7);
        Assert.Equal([id], RunIdsIn(DataFileOf(reports)));
        Assert.Equal(id, RunManifest.TryRead(reports)!.Run);
        Assert.Equal(id, HistoryFragment.Parse(File.ReadAllText(Path.Combine(reports, HistoryFormat.FragmentFileName))).Run.Id);
        Assert.Equal([id], _world.Ids());
    }

    public static TheoryData<DataFormat, bool, bool, bool> Formats
    {
        get
        {
            var data = new TheoryData<DataFormat, bool, bool, bool>();
            foreach (var mergeable in new[] { true, false })
                foreach (var compressed in new[] { true, false })
                    data.Add(DataFormat.Json, mergeable, compressed, compressed != mergeable);
            data.Add(DataFormat.Json, true, true, true);
            data.Add(DataFormat.Xml, false, false, true);
            data.Add(DataFormat.Yaml, false, false, false);
            return data;
        }
    }

    /// <summary>The id is the one its <c>Run.json</c> has, whatever writes the data file and whether history is on or off.</summary>
    [Theory]
    [MemberData(nameof(Formats))]
    public void Every_data_file_says_it_in_its_own_format(DataFormat format, bool mergeable, bool compressed, bool history)
    {
        var reports = _world.Run("gitlab", 7, "run7", [Place], configure: o =>
        {
            o.TestRunReportDataFormat = format;
            o.GenerateMergeableData = mergeable;
            o.CompressTestRunReport = compressed;
            o.GenerateTestRunReportSchema = true;
            if (!history) o.HistoryFilePath = null;
        }, more: history ? null : name => name == HistoryFormat.EnvironmentVariable ? HistoryFormat.EnvironmentOff : null);

        string[] said;
        switch (format)
        {
            case DataFormat.Xml:
                var xml = XDocument.Load(Path.Combine(reports, "TestRunReport.xml"));
                said = [.. xml.Root!.Element("RunIds")!.Elements("RunId").Select(e => e.Value)];
                Assert.Empty(XmlViolations(xml, Path.Combine(reports, "TestRunReport.schema.xsd")));
                break;
            case DataFormat.Yaml:
                var yaml = new YamlStream();
                using (var reader = new StreamReader(Path.Combine(reports, "TestRunReport.yml"))) yaml.Load(reader);
                said = [.. ((YamlSequenceNode)((YamlMappingNode)yaml.Documents[0].RootNode).Children[new YamlScalarNode("RunIds")]).Children.Select(n => ((YamlScalarNode)n).Value!)];
                break;
            default:
                said = RunIdsIn(DataFileOf(reports));
                Assert.Empty(SchemaValidationTests.Validate(Path.Combine(reports, "TestRunReport.schema.json"), DataFileOf(reports)));
                break;
        }

        Assert.Equal([RunManifest.TryRead(reports)!.Run], said);
        Assert.Equal(history, File.Exists(Path.Combine(reports, HistoryFormat.FragmentFileName)));
    }

    private static List<string> XmlViolations(XDocument document, string schemaPath)
    {
        var schemas = new XmlSchemaSet();
        using (var reader = System.Xml.XmlReader.Create(schemaPath)) schemas.Add("", reader);
        var errors = new List<string>();
        document.Validate(schemas, (_, e) => errors.Add(e.Message));
        return errors;
    }

    /// <summary>A file written before the key is as valid as it was, in both schemas.</summary>
    [Fact]
    public void Both_schemas_declare_the_key_and_take_a_file_without_it()
    {
        var json = _world.Run("gitlab", 7, "json", [Place], configure: o => o.GenerateTestRunReportSchema = true);
        var schema = JsonNode.Parse(File.ReadAllText(Path.Combine(json, "TestRunReport.schema.json")))!;
        Assert.Equal("array", schema["properties"]!["runIds"]!["type"]!.GetValue<string>());
        Assert.DoesNotContain("runIds", (schema["required"]?.AsArray() ?? []).Select(r => r!.GetValue<string>()));
        AsAnOlderLibraryWroteIt(json);
        Assert.Empty(SchemaValidationTests.Validate(Path.Combine(json, "TestRunReport.schema.json"), DataFileOf(json)));

        var xml = _world.Run("gitlab", 7, "xml", [Place], configure: o => { o.GenerateTestRunReportSchema = true; o.TestRunReportDataFormat = DataFormat.Xml; });
        var document = XDocument.Load(Path.Combine(xml, "TestRunReport.xml"));
        document.Root!.Element("RunIds")!.Remove();
        Assert.Empty(XmlViolations(document, Path.Combine(xml, "TestRunReport.schema.xsd")));
    }

    /// <summary>The public writer has no run behind it: what it writes keeps its bytes.</summary>
    [Theory]
    [InlineData(DataFormat.Json, "json")]
    [InlineData(DataFormat.Xml, "xml")]
    [InlineData(DataFormat.Yaml, "yml")]
    public void A_data_file_written_with_no_run_behind_it_says_none(DataFormat format, string extension)
    {
        var path = ReportGenerator.GenerateTestRunReportData([new Feature { DisplayName = "Orders", Scenarios = [new Scenario { Id = "a", DisplayName = "Place" }] }],
            At(1), At(1), $"NoRun_{Guid.NewGuid():N}.{extension}", format);
        try { Assert.DoesNotContain("runIds", File.ReadAllText(path), StringComparison.OrdinalIgnoreCase); }
        finally { File.Delete(path); }
    }

    // ─── What a merge writes ───────────────────────────────────

    [Fact]
    public void A_merge_of_one_runs_shards_says_its_id_once()
    {
        var one = _world.Run("gitlab", 7, "one", [Place], second: 1);
        var two = _world.Run("gitlab", 7, "two", Steady(count: 2), second: 9);

        Assert.Equal([IdOf("gitlab", 7)], RunIdsIn(_world.Merge(_ => null, "merged", one, two).Data));
    }

    /// <summary>The newest is last, whatever order the files are given in, since a merged run's history ends at the newest.</summary>
    [Fact]
    public void A_merge_says_every_runs_id_the_newest_last()
    {
        // By when they ended, which the names say the other way round.
        string[] expected = ["host:zulu", "host:mike", "host:alpha"];
        var newer = _world.Run("local", 7, "a", [Place], second: 9, configure: o => o.HistoryRunId = expected[2]);
        var older = _world.Run("local", 7, "b", Steady("Two", 2), second: 1, configure: o => o.HistoryRunId = expected[1]);
        var oldest = _world.Run("local", 6, "c", Steady("Three", 2), configure: o => o.HistoryRunId = expected[0]);

        Assert.Equal(expected, RunIdsIn(_world.Merge(_ => null, "merged", oldest, older, newer).Data));

        // A merged file is a shard like any other, and keeps what it says.
        var pair = _world.Merge(_ => null, "pair", newer, older).Data;
        Assert.Equal(expected[1..], RunIdsIn(pair));
        Assert.Equal(expected, RunIdsIn(_world.Merge(_ => null, "merged", pair, oldest).Data));
    }

    /// <summary>A shard supplied twice is dropped, so the merged report holds none of its scenarios, and is not that run.</summary>
    [Fact]
    public void A_shard_dropped_as_a_copy_adds_no_id()
    {
        var one = _world.Run("gitlab", 7, "one", [Place], configure: o => o.CompressTestRunReport = false);
        var copy = _world.Copy(one, "copy");
        var root = JsonNode.Parse(File.ReadAllText(DataFileOf(copy)))!.AsObject();
        root["runIds"] = new JsonArray("gitlab:another:1");
        File.WriteAllText(DataFileOf(copy), root.ToJsonString());

        Assert.Equal([IdOf("gitlab", 7)], RunIdsIn(_world.Merge(_ => null, "merged", one, copy).Data));
    }

    /// <summary>
    /// An older library's shard does not say its id, and counts under the one its CI variables give, which is what tells the two
    /// attempts of a re-run apart. Where they all give one, the merged file's own variables say as much, and a host that set its
    /// own id recorded another, which a reader can still look for: so nothing is written.
    /// </summary>
    [Fact]
    public void An_older_librarys_shards_count_under_the_ids_their_ci_gives()
    {
        var steady = _world.Run("gh", 7, "steady", Steady(count: 2), second: 9);
        var again = _world.Run("gh", 7, "again", [Place], attempt: 2, second: 40);
        var other = _world.Run("gh", 7, "other", Steady("Other", 2), second: 12);
        var local = _world.Run("local", 7, "local", Steady("Local", 2), second: 3);
        foreach (var reports in new[] { steady, again, other, local })
            AsAnOlderLibraryWroteIt(reports);

        Assert.Equal(["gh:9007:1", "gh:9007:2"], RunIdsIn(_world.Merge(Env("gh", 7), "merged", again, steady).Data));
        Assert.Empty(RunIdsIn(_world.Merge(Env("gh", 7), "merged", steady, other).Data));
        Assert.Empty(RunIdsIn(_world.Merge(_ => null, "merged", local).Data));
        // One that says and one that does not are two runs' worth of saying.
        var says = _world.Run("gitlab", 7, "says", Steady("Says", 2), second: 20);
        Assert.Equal(["gh:9007:1", IdOf("gitlab", 7)], RunIdsIn(_world.Merge(_ => null, "merged", says, steady).Data));
    }

    // ─── What reads it ─────────────────────────────────────────

    [Fact]
    public void Both_readers_take_the_key_wherever_it_sits()
    {
        foreach (var last in new[] { false, true })
        {
            var path = Rewritten(root =>
            {
                var ids = new JsonArray("local:a", "local:b");
                root.Remove("runIds");
                if (last) root["runIds"] = ids;
                else root.Insert(0, "runIds", ids);
            });

            using var index = ReportScanner.Scan(path);
            Assert.Equal(["local:a", "local:b"], index.RunIds);
            Assert.Equal(["local:a", "local:b"], MergeableReportReader.ReadFile(path).RunIds);
        }
    }

    /// <summary>What is not a list of ids says nothing, to both readers alike, and is no reason to refuse the file.</summary>
    [Fact]
    public void What_is_not_a_list_of_ids_says_nothing()
    {
        foreach (var value in new[] { "null", "\"local:a\"", "7", "{\"id\":\"local:a\"}", "[]", "[\"\"]", "[7,true,null]", "[{\"id\":\"local:a\"}]", "[[\"local:a\"]]" })
        {
            var path = Rewritten(root => root["runIds"] = JsonNode.Parse(value));

            using var index = ReportScanner.Scan(path);
            Assert.True(index.RunIds.Count == 0, value);
            Assert.Single(index.Scenarios);
            Assert.True(MergeableReportReader.ReadFile(path).RunIds.Count == 0, value);
        }
    }

    private string? _written;

    /// <summary>A run's data file with its root changed, the run made once.</summary>
    private string Rewritten(Action<JsonObject> change)
    {
        _written ??= File.ReadAllText(DataFileOf(_world.Run("gitlab", 7, "run7", [Place], configure: o => o.CompressTestRunReport = false)));
        var root = JsonNode.Parse(_written)!.AsObject();
        change(root);
        var path = _world.In("run7", "TestRunReport.json");
        File.WriteAllText(path, root.ToJsonString());
        return path;
    }

    // ─── The service card and the labs page ────────────────────

    private static JsonElement CardRun(string report)
    {
        var (output, error) = (new StringWriter(), new StringWriter());
        Assert.True(CardCommand.Run([report], output, error) == 0, error.ToString());
        return JsonDocument.Parse(output.ToString()).RootElement;
    }

    private static (string? Id, string? At) IdentityOf(JsonElement card) =>
        (card.GetProperty("run").GetProperty("id").GetString(), card.GetProperty("run").GetProperty("at").GetString());

    [Theory]
    [MemberData(nameof(EveryKind))]
    public void A_card_names_the_run_of_a_data_file_alone_and_of_a_merge_of_one_run(string kind)
    {
        var (own, dataFile, merge) = RunIdentityReadings.Of(kind, olderLibrary: false).Card;

        // The card its run wrote, to the byte, with nothing beside the report to say which run it is.
        Assert.Equal(own, dataFile);
        Assert.Equal((IdOf(kind, 7), "2026-12-07T10:00:00Z"), IdentityOf(JsonDocument.Parse(own).RootElement));
        Assert.Equal((IdOf(kind, 7), "2026-12-07T10:00:00Z"), IdentityOf(JsonDocument.Parse(merge).RootElement));

        // An older Kronikol's says no more than it did.
        Assert.Equal((null, null), IdentityOf(JsonDocument.Parse(RunIdentityReadings.Of(kind, olderLibrary: true).Card.DataFile).RootElement));
    }

    [Fact]
    public void A_card_of_several_runs_names_none_and_of_an_older_report_the_one_its_manifest_does()
    {
        var one = _world.Run("local", 7, "one", [Place], second: 1);
        var two = _world.Run("local", 7, "two", Steady(count: 2), second: 9);
        var several = JsonDocument.Parse(File.ReadAllText(Path.Combine(_world.Merge(_ => null, "merged", one, two).Folder, "service.json"))).RootElement;
        Assert.Equal((null, null), IdentityOf(several));

        // With its manifest beside it, an older report's card has its run, as it had.
        AsAnOlderLibraryWroteIt(one);
        Assert.Equal((IdOf("local", 7, second: 1), "2026-12-07T10:00:01Z"), IdentityOf(CardRun(DataFileOf(one))));
    }

    /// <summary>A manifest beside a report that says another id is another run's: a later run that wrote no data file leaves one.</summary>
    [Fact]
    public void A_card_goes_by_what_the_report_says_and_not_by_another_runs_manifest()
    {
        var one = _world.Run("gitlab", 7, "one", [Place]);
        var later = RunManifest.TryRead(one)! with { Run = "gitlab:9008:1", At = new DateTimeOffset(At(8)) };
        later.Write(one);

        Assert.Equal((IdOf("gitlab", 7), "2026-12-07T10:00:00Z"), IdentityOf(CardRun(DataFileOf(one))));
    }

    /// <summary>At the head of the page: its history section names a run as well, the one the ledger was read for.</summary>
    [Fact]
    public void The_labs_page_of_a_merge_names_the_newest_of_its_runs()
    {
        for (var run = 1; run <= 3; run++)
            _world.Recorded("local", run, [Place]);
        var one = _world.Run("local", 7, "one", [Place], second: 1);
        var two = _world.Run("local", 7, "two", Steady(count: 2), second: 9);
        static string Head(string page)
        {
            var start = page.IndexOf("<p class=\"labs-meta\">", StringComparison.Ordinal);
            return page[start..page.IndexOf("</p>", start, StringComparison.Ordinal)];
        }

        Assert.Contains($"run <code>{IdOf("local", 7, second: 9)}</code>", Head(_world.Merge(_ => null, "merged", two, one).LabsPage), StringComparison.Ordinal);
        Assert.Contains($"run <code>{IdOf("local", 7, second: 1)}</code>", Head(_world.Merge(_ => null, "merged", one).LabsPage), StringComparison.Ordinal);
    }
}
