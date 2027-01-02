using Kronikol.ComponentDiagram;
using Kronikol.Reports;
using Kronikol.Reports.Merge;

namespace Kronikol.Tests.History;

/// <summary>
/// A merged report's scenarios keep the stable ids their reports hold (#231, plans/HISTORY_READING_PLAN.md 5.3), which <c>kronikol query</c>, the
/// ledger and a link to a scenario know them by. The merge computed each again from the feature, the name and the example values, and got another where
/// the file cannot hold all of those, so a merge read <c>1 new</c> of a scenario the ledger had held all along.
/// </summary>
[Collection("DiagramsFetcher")]
public class MergeCarriesStableIdsTests : IDisposable
{
    private readonly ProcessWorld _w = new();

    public void Dispose()
    {
        _w.Dispose();
        GC.SuppressFinalize(this);
    }

    private static Dictionary<string, string> IdsIn(string dataFile) => ProcessWorld.Json(dataFile)["features"]!.AsArray()
        .SelectMany(f => f!["scenarios"]!.AsArray().Select(s => (Name: s!["name"]!.GetValue<string>(), Id: s["stableId"]!.GetValue<string>()))).ToDictionary(s => s.Name, s => s.Id);

    /// <summary>A row with a null among its values, which a compressed file leaves out, and two features one name is shown for, which come back as one.</summary>
    private static readonly Did[] HardToHold =
    [
        new("a row", 'F') { With = s => (s.OutlineId, s.ExampleValues) = ("rows", new Dictionary<string, string> { ["customer"] = null!, ["amount"] = "5" }) },
        new("in the first", Feature: "Orders of a customer"),
        new("in the second", Feature: "Orders of a supplier")
    ];

    private static Feature[] AsOneName(Feature[] features) =>
        [.. features.Select(f => f.DisplayName.StartsWith("Orders of", StringComparison.Ordinal) ? f with { StableIdName = f.DisplayName, DisplayName = "Orders of" } : f)];

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void What_a_file_cannot_hold_keeps_its_id(bool compressed)
    {
        for (var run = 1; run <= 4; run++)
            _w.Record(run, _w.Run("run" + run, [.. HardToHold.Select(d => d with { Result = 'P' })], run, model: AsOneName));
        var reports = _w.Run("shards/one", HardToHold, set: o => o.CompressTestRunReport = compressed, model: AsOneName);
        _w.Run("shards/two", [new("another")]);

        var merged = _w.Merge("out", _w.In("shards"));

        var ids = IdsIn(ProcessWorld.DataFileOf(reports));
        Assert.Equal(3, ids.Count);
        var kept = IdsIn(merged.Data);
        Assert.All(ids, id => Assert.Equal(id.Value, kept[id.Key]));
        Assert.All(ids.Values, id => Assert.Contains($"data-stable-id=\"{id}\"", merged.Html, StringComparison.Ordinal));
        Assert.Contains($"stableId `{ids["a row"]}`", merged.Digest, StringComparison.Ordinal);
        // The one the ledger never held is new; the others are who they were.
        Assert.Equal("1 broke, 1 new", merged.Said.Verdicts);
    }

    /// <summary>A row whose values the page reads out of its name: a link to it is made of the id that the data file, the ledger and a query have. Until 5.39.1 the page gave it another.</summary>
    [Fact]
    public void A_rows_id_on_its_runs_page_is_the_one_in_the_data_file()
    {
        var job = _w.Run("job", [new("Adds a line (sku: a)"), new("Adds a line (sku: b)"), new("Adds a line (sku: c)")], set: options => options.GenerateTestRunReport = true);

        var ids = ProcessWorld.Json(ProcessWorld.DataFileOf(job))["features"]!.AsArray().SelectMany(f => f!["scenarios"]!.AsArray()).Select(s => s!["stableId"]!.GetValue<string>()).ToList();
        var page = ReportHtml.Read(Path.Combine(job, "TestRunReport.html"));
        Assert.Equal(3, ids.Count);
        Assert.All(ids, id => Assert.Contains($"data-stable-id=\"{id}\"", page, StringComparison.Ordinal));
    }

    /// <summary>A failure that is known by its name alone has the id its run gave it, which its example values are part of: the ledger has it under that.</summary>
    [Fact]
    public void A_failure_put_back_without_its_report_has_the_id_its_run_gave_it()
    {
        for (var run = 1; run <= 4; run++)
            _w.Record(run, _w.Run("run" + run, [HardToHold[0] with { Result = 'P' }, new("another")], run));
        var job = _w.Run("job", [HardToHold[0]]);
        var id = IdsIn(ProcessWorld.DataFileOf(job))["a row"];
        _w.Run("job", [new("another")], minute: 1);

        var merged = _w.Merge("out", _w.Alone(job, "artifact"));

        Assert.Equal(id, IdsIn(merged.Data)["a row"]);
        Assert.Equal("1 broke", merged.Said.Verdicts);
    }

    /// <summary>One that is known by its id alone is the test that another shard has under that id, with the values it is made of: the two hold one test of the suite's between them, and not two.</summary>
    [Fact]
    public void A_failure_put_back_by_its_id_is_the_test_another_shard_has()
    {
        static void Three(ReportConfigurationOptions options)
        {
            options.GenerateSpecificationsReport = options.GenerateSpecificationsData = true;
            options.ExpectedTestCount = () => 3;
        }
        _w.Run("job", [HardToHold[0]], set: Three);
        _w.Alone(_w.Run("job", [new("another")], minute: 1, set: Three), "in/first");
        _w.Run("in/second", [HardToHold[0] with { Result = 'P', Ms = 1100 }], minute: 2, set: Three);

        Assert.Contains("2 of 3 tests", _w.Merge("out", _w.In("in")).Said.Out, StringComparison.Ordinal);
    }

    [Fact]
    public void Two_suites_with_a_scenario_of_one_name_keep_two_ids()
    {
        var alpha = _w.Run("shards/alpha", [new("Place order")], suite: "Alpha.Tests");
        var beta = _w.Run("shards/beta", [new("Place order", Ms: 1100)], suite: "Beta.Tests");

        var merged = _w.Merge("out", _w.In("shards"));

        Assert.Equal(new[] { alpha, beta }.Select(shard => IdsIn(ProcessWorld.DataFileOf(shard))["Place order"]).Order(),
            merged.Report.Features.SelectMany(f => f.Scenarios).Select(s => s.WrittenStableId).Order());
        // Each feature says whose it is (#152), so there is nothing to say of the ids.
        Assert.Equal(["Alpha.Tests", "Beta.Tests"], merged.Report.Features.Select(f => f.Suite).Order());
        Assert.DoesNotContain(merged.Diagnostics, d => d.Contains("stableId", StringComparison.Ordinal) || d.Contains("records none", StringComparison.Ordinal));
    }

    /// <summary>
    /// What a scenario's id was while no Kronikol found its suite (#194) is worked out from what the file says of the scenario. Where the id it has does not come out of that, the other
    /// would be a guess, and another test's history could be read as its own.
    /// </summary>
    [Fact]
    public void The_id_a_scenario_had_without_a_suite_is_given_where_the_file_says_enough()
    {
        var data = ProcessWorld.DataFileOf(_w.Run("shard", [.. HardToHold, new("another")], model: AsOneName));
        var root = ProcessWorld.Json(data);
        root["suiteFoundSince"] = "5.43.1";
        File.Delete(data);
        File.WriteAllText(Path.ChangeExtension(data, ".json"), root.ToJsonString());

        var merged = _w.Merge("out", _w.In("shard"));

        // Of the two features one name is shown for, a merge has the first one's own name alone.
        var run = Assert.Single(Kronikol.Tool.MergeCommand.HistoryRunsOf(merged.Report)).Run;
        Assert.Equal(new()
        {
            [ScenarioStableId.Compute(null, "Orders", "another")] = IdsIn(merged.Data)["another"],
            [ScenarioStableId.Compute(null, "Orders of a customer", "in the first")] = IdsIn(merged.Data)["in the first"]
        }, run.Aliases!.ToDictionary());
    }

    [Fact]
    public void A_file_without_ids_gets_the_ones_it_always_got()
    {
        var reports = _w.Run("shards/one", [new("a one")], set: o => o.CompressTestRunReport = false);
        var data = ProcessWorld.DataFileOf(reports);
        var root = ProcessWorld.Json(data);
        var id = root["features"]![0]!["scenarios"]![0]!["stableId"]!.GetValue<string>();
        root["features"]![0]!["scenarios"]![0]!.AsObject().Remove("stableId");
        File.WriteAllText(data, root.ToJsonString());

        Assert.Equal(id, IdsIn(_w.Merge("out", reports).Data)["a one"]);
    }

    /// <summary>
    /// The merge an older Kronikol made, left beside the reports it was made of. It worked every id out again, so a row with an empty value has another there, and it knew of no process before the
    /// ones on top, so it has no tries of theirs. It is a copy of them all the same, and what is known of a test's tries stays, whichever of the two comes first.
    /// </summary>
    [Theory]
    [InlineData("before")]
    [InlineData("zafter")]
    public void An_older_merge_beside_its_own_reports_is_a_copy_of_them(string place)
    {
        _w.Run("in/shard", [HardToHold[0], new("another", 'F')]);
        var data = ProcessWorld.DataFileOf(_w.Run("in/shard", [HardToHold[0] with { Ms = 1100 }, new("another", Ms: 1200)], minute: 1));
        var (root, report) = (ProcessWorld.Json(data), MergeableReportReader.ReadFile(data));
        root.Remove("earlierProcesses");
        foreach (var (feature, f) in report.Features.Select((feature, f) => (feature, f)))
            foreach (var (scenario, s) in feature.Scenarios.Select((scenario, s) => (scenario, s)))
                root["features"]![f]!["scenarios"]![s]!["stableId"] = ScenarioStableId.Under(report.Suite, feature, scenario);
        Assert.NotEqual(IdsIn(data)["a row"], root["features"]![0]!["scenarios"]!.AsArray().Single(s => s!["name"]!.GetValue<string>() == "a row")!["stableId"]!.GetValue<string>());
        Directory.CreateDirectory(_w.In("in", place));
        File.WriteAllText(_w.In("in", place, "Combined.json"), root.ToJsonString());

        var merged = _w.Merge("out", _w.In("in"));

        Assert.Equal("a row=F@2, another=P@2", merged.Rows);
        Assert.Contains(merged.Diagnostics, d => d.StartsWith("2 scenario(s) were supplied twice", StringComparison.Ordinal));
        Assert.Equal(IdsIn(data)["a row"], place == "zafter" ? IdsIn(merged.Data)["a row"] : IdsIn(data)["a row"]);
    }

    // ─── What leaves with a scenario ───────────────────────────

    /// <summary>
    /// The diagram's counts are the run's own, and until 5.39.1 a scenario the merge dropped left its calls in them: "6 calls across 6 tests" over a file
    /// that held 4 calls of 4 scenarios.
    /// </summary>
    [Fact]
    public void A_scenario_that_was_supplied_already_leaves_the_component_diagrams_counts()
    {
        var one = _w.Run("shards/one", [new("a one", Calls: ["GET /a Svc"]), new("b one", Calls: ["GET /b Svc", "POST /b Svc"])]);
        _w.Run("shards/two", [new("c one", Calls: ["GET /c Svc"])]);
        _w.Merge("first", _w.In("shards"));
        // Yesterday's merged file in the folder, with one of its scenarios changed today.
        _w.Copied(_w.In("first"), "shards/yesterday");
        var again = _w.Run("shards/one", [new("a one", Calls: ["GET /a Svc"]), new("b one", Ms: 1100, Calls: ["GET /b Svc", "POST /b Svc"])]);
        Assert.Equal(one, again);

        var merged = _w.Merge("second", _w.In("shards")).Report;

        var edge = Assert.Single(merged.ComponentRelationships);
        var calls = merged.Interactions.Where(i => i.Type == Kronikol.Tracking.RequestResponseType.Request).ToList();
        Assert.Equal((calls.Count, merged.Features.Sum(f => f.Scenarios.Length)), (edge.CallCount, edge.TestCount));
    }

    [Fact]
    public void A_scenario_another_process_ran_again_leaves_its_calls_and_its_methods()
    {
        var job = _w.Run("job", [new("a one", 'F', Id: "a", Calls: ["DELETE /a Svc", "POST /a Svc", "GET /a Gone"]), new("b one", Id: "b", Calls: ["POST /b Svc"])]);
        _w.Run("job", [new("a one", Id: "a", Calls: ["GET /a Svc", "PUT /a Other"])], minute: 1);

        var merged = _w.Merge("out", job).Report;

        ComponentRelationship To(string service) => Assert.Single(merged.ComponentRelationships, r => r.Service == service);
        // The method the other scenario used as well stays, and a service nobody called again is in the diagram no more.
        Assert.Equal((2, 2, "GET,POST"), (To("Svc").CallCount, To("Svc").TestCount, string.Join(",", To("Svc").Methods.Order(StringComparer.Ordinal))));
        Assert.Equal((1, 1), (To("Other").CallCount, To("Other").TestCount));
        Assert.DoesNotContain(merged.ComponentRelationships, r => r.Service == "Gone");
    }

    /// <summary>
    /// Everything kept beside a scenario leaves with it but its internal-flow segments: one can name another that holds its flow, and a popup would open on nothing
    /// (InternalFlowHtmlGenerator.StoreFlowsOnce).
    /// </summary>
    [Fact]
    public void All_that_is_kept_beside_a_scenario_leaves_with_it_but_its_flows()
    {
        MergeableReport Shard(string id, ExecutionResult result, string segment) => new()
        {
            Suite = "s", RunIds = ["gh:1:1"], EndTime = new DateTime(2026, 12, 1, 9, 0, 0, DateTimeKind.Utc),
            Features = [new Feature { DisplayName = "F", Scenarios = [new Scenario { Id = id, DisplayName = id, Result = result }] }],
            InternalFlowSegments = new Dictionary<string, System.Text.Json.JsonElement> { [segment] = System.Text.Json.JsonDocument.Parse("{}").RootElement.Clone() },
            Interactions = [Call(id), Call(id) with { TestId = Kronikol.Tracking.TestIdentityScope.UnknownTestId, ExpiredFromTestId = id }],
            Diagrams = [new DefaultDiagramsFetcher.DiagramAsCode(id, "", "source")],
            StepPaths = new Dictionary<string, List<string?>> { [id] = ["0"] }, Annotations = new Dictionary<string, List<ReportGenerator.ScenarioAnnotation>> { [id] = [] },
            WholeTestFlow = new Dictionary<string, WholeTestFlowFragment> { [id] = new("", "", 1) }
        };
        static Kronikol.Tracking.RequestResponseLog Call(string id) => new("a", id, HttpMethod.Get, "", new Uri("http://svc/a"), [], "Svc", "Caller", Kronikol.Tracking.RequestResponseType.Request, Guid.NewGuid(), Guid.NewGuid(), false);

        var dropped = MergeableReportMerger.Without(Shard("a", ExecutionResult.Failed, "first"), [], ["a"]);

        Assert.Empty(dropped.Interactions);
        Assert.Empty(dropped.Diagrams);
        Assert.Empty(dropped.StepPaths);
        Assert.Empty(dropped.Annotations);
        Assert.Empty(dropped.WholeTestFlow);
        Assert.Equal(["first"], dropped.InternalFlowSegments.Keys);
    }
}
