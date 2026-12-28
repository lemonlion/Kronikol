using System.Text.Json;
using System.Text.RegularExpressions;
using Json.Schema;
using Kronikol.Reports;
using Kronikol.Reports.Merge;
using Kronikol.Tests.History;
using static Kronikol.Tests.History.SuitesWorld;

namespace Kronikol.Tests.Reports.Merge;

/// <summary>
/// A merge of several test projects' reports says whose each feature is (#152, plans/MERGED_SUITES_PLAN.md). A report was taken to be
/// one run of one suite, so the suite was one key at the top of the file, and a merge of different ones wrote null there: two
/// projects' features of one name became one, two of their tests shared an id that neither project's own report has, and every reader of
/// the merged file lost what it knows a scenario by.
/// </summary>
public class MergedSuitesTests : IDisposable
{
    private readonly SuitesWorld _world = new();

    public void Dispose()
    {
        _world.Dispose();
        GC.SuppressFinalize(this);
    }

    private static readonly DateTime Start = new(2026, 12, 1, 9, 0, 0, DateTimeKind.Utc);

    /// <summary>A scenario; one of no time is one that was skipped.</summary>
    private static Scenario S(string name, bool failed = false, double ms = 100, string? error = null) => new()
    {
        Id = Guid.NewGuid().ToString("N"), DisplayName = name, Duration = ms > 0 ? TimeSpan.FromMilliseconds(ms) : null,
        Result = failed ? ExecutionResult.Failed : ms > 0 ? ExecutionResult.Passed : ExecutionResult.Skipped, ErrorMessage = failed ? error ?? "Expected 201 but found 500" : null
    };

    private static Feature F(string name, params Scenario[] scenarios) => new() { DisplayName = name, Scenarios = scenarios };

    /// <summary>A project's report, as its run writes it.</summary>
    private string Shard(string folder, string? suite, params Feature[] features)
    {
        var path = Path.Combine(Directory.CreateDirectory(_world.In("shards", folder)).FullName, "TestRunReport.json");
        File.WriteAllText(path, ReportGenerator.GenerateMergeableReportJson(features, Start, Start.AddMinutes(1), null, null, null, null, WholeTestFlowVisualization.None, null, suite: suite));
        return path;
    }

    private Merged Merge(params string[] inputs) => _world.Merge(_ => null, "out", inputs);

    private string Shards => _world.In("shards");

    /// <summary>A data file's features, one line each: whose, its name, and its scenarios with their results.</summary>
    private static string[] Shape(Merged merged) => Shape(merged.Features);

    private static string[] Shape(IEnumerable<FileFeature> features) =>
        [.. features.Select(f => $"{f.Suite ?? "-"} | {f.Name} | {string.Join(", ", f.Scenarios.Select(s => s.Name + " " + s.Result))}")];

    private static string[] Ids(IEnumerable<FileFeature> features) => [.. features.SelectMany(f => f.Scenarios).Select(s => s.StableId)];

    // ─── Whose a feature is (T1, T4, T6) ───────────────────────

    [Fact]
    public void Two_projects_features_of_one_name_stay_two_and_each_says_whose_it_is()
    {
        Shard("orders", Orders, F("Messages", S("Handles the message", failed: true), S("Rejects a bad message")));
        Shard("payments", Payments, F("Messages", S("Handles the message"), S("Retries twice")));

        var merged = Merge(Shards);

        Assert.Equal(
            ["Orders.Tests | Messages | Handles the message Failed, Rejects a bad message Passed", "Payments.Tests | Messages | Handles the message Passed, Retries twice Passed"],
            Shape(merged));
        Assert.Null(SuiteOf(merged.Data));
        // Beside the name it goes with, where a reader of the file looks.
        Assert.All(merged.Features, f => Assert.Equal(["name", "suite"], f.Json.EnumerateObject().Take(2).Select(p => p.Name)));
    }

    /// <summary>What a link, a quarantine, an alias, the ledger and a diff know a scenario by, in everything the merge writes that has it.</summary>
    [Fact]
    public void Every_file_of_the_merge_knows_a_scenario_by_the_id_its_own_report_has()
    {
        var orders = Shard("orders", Orders, F("Messages", S("Handles the message", failed: true, error: "Orders said no"), S("Rejects a bad message")));
        var payments = Shard("payments", Payments, F("Messages", S("Handles the message", failed: true, error: "Payments said no"), S("Retries twice")));
        // A ledger with a run of some other suite in it, so that the merge writes the labs page.
        _world.Record(_world.Run("Other.Tests", 1, "other", [new Ran("Something else")]).Folder);

        var merged = Merge(Shards);

        string[] own = [.. FeaturesOf(orders).Concat(FeaturesOf(payments)).SelectMany(f => f.Scenarios).Select(s => s.StableId).Order(StringComparer.Ordinal)];
        Assert.Equal(4, own.Distinct().Count());
        Assert.Equal(own, Ids(merged.Features).Order(StringComparer.Ordinal));

        static string[] In(string text, string pattern) => [.. Regex.Matches(text, pattern).Select(m => m.Groups[1].Value).Distinct().Order(StringComparer.Ordinal)];
        Assert.Equal(own, In(merged.Html, "data-stable-id=\"([0-9a-f]{16})\""));
        Assert.Equal(own, In(merged.Html, "class=\"timeline-row[^\"]*\" data-sid=\"([0-9a-f]{16})\""));
        Assert.Equal(own, In(merged.LabsPage, "#sid-([0-9a-f]{16})"));

        string[] failed = [.. new[] { IdIn(orders, "Handles the message"), IdIn(payments, "Handles the message") }.Order(StringComparer.Ordinal)];
        Assert.Equal(failed, In(merged.Digest, "stableId `([0-9a-f]{16})`"));
        Assert.Equal(failed, In(string.Join("\n", merged.Records), "\"stableId\":\\s*\"([0-9a-f]{16})\""));
        Assert.Equal(failed, In(merged.Said.Out, "(?m)^    ([0-9a-f]{16})  "));
    }

    [Fact]
    public void A_feature_split_over_a_projects_shards_is_one_and_no_other_projects()
    {
        Shard("orders-1", Orders, F("Messages", S("Handles kind 1")));
        Shard("orders-2", Orders, F("Messages", S("Handles kind 2", failed: true)));
        Shard("payments-1", Payments, F("Messages", S("Handles kind 1")));
        Shard("payments-2", Payments, F("Messages", S("Handles kind 2")));

        Assert.Equal(
            ["Orders.Tests | Messages | Handles kind 1 Passed, Handles kind 2 Failed", "Payments.Tests | Messages | Handles kind 1 Passed, Handles kind 2 Passed"],
            Shape(Merge(Shards)));
    }

    [Fact]
    public void What_a_feature_says_of_itself_stays_with_it()
    {
        static Feature Full(string what, params Scenario[] scenarios) => F("Messages", scenarios) with
        {
            Description = $"What {what} does", Endpoint = $"/{what}", SourceFile = $"tests/{what}/Messages.feature", Tags = [$"team-{what}", "messages"]
        };
        Shard("orders", Orders, Full("orders", S("Handled")));
        Shard("payments", Payments, Full("payments", S("Handled twice")));

        var merged = Merge(Shards);

        Assert.Equal(2, merged.Features.Length);
        foreach (var (feature, what) in merged.Features.Zip(["orders", "payments"]))
        {
            Assert.Equal($"What {what} does", feature.Text("description"));
            Assert.Equal($"/{what}", feature.Text("endpoint"));
            Assert.Equal($"tests/{what}/Messages.feature", feature.Text("sourceFile"));
            Assert.Equal([$"team-{what}", "messages"], feature.List("tags"));
            Assert.Empty(ReportFile.Items(feature.Json.GetProperty("scenarios")[0], "tags"));
        }
    }

    /// <summary>
    /// Two shards of one project that spell a class's name otherwise, one with <c>TitleWords</c>, are one feature (5.18.0). Another
    /// project's class of that key is another feature.
    /// </summary>
    [Fact]
    public void A_name_a_lane_made_pairs_the_shards_of_one_project_and_never_two_projects()
    {
        static Feature Spelt(string name, string scenario) => F(name, S(scenario)) with { NameGenerated = true, StableIdName = "Pdf Export Tests" };
        Shard("orders-1", Orders, Spelt("PDF Export Tests", "Writes a page"));
        Shard("orders-2", Orders, Spelt("Pdf Export Tests", "Writes a cover"));
        Shard("payments", Payments, Spelt("Pdf Export Tests", "Writes a receipt"));

        var merged = Merge(Shards);

        Assert.Equal(["Orders.Tests | PDF Export Tests | Writes a page Passed, Writes a cover Passed", "Payments.Tests | Pdf Export Tests | Writes a receipt Passed"], Shape(merged).Order(StringComparer.Ordinal));
        Assert.Equal(FeaturesOf(Path.Combine(Shards, "payments", "TestRunReport.json"))[0].Scenarios[0].StableId, merged.Features.Single(f => f.Suite == Payments).Scenarios[0].StableId);
    }

    // ─── One suite: nothing is said that was not (T2) ──────────

    [Theory]
    [InlineData(Orders)]
    [InlineData(null)]
    public void A_merge_of_one_projects_shards_names_no_suite_on_a_feature(string? suite)
    {
        Shard("a", suite, F("Messages", S("Handles the message")));
        Shard("b", suite, F("Messages", S("Rejects a bad message", failed: true)), F("Receipts", S("Prints one")));

        var merged = Merge(Shards);

        Assert.Equal(["- | Messages | Handles the message Passed, Rejects a bad message Failed", "- | Receipts | Prints one Passed"], Shape(merged));
        Assert.Equal(suite, SuiteOf(merged.Data));
        Assert.DoesNotContain("suites:", merged.Said.Out, StringComparison.Ordinal);
        Assert.DoesNotContain("<span class=\"feature-suite\"", merged.Html, StringComparison.Ordinal);
        Assert.DoesNotContain("\"suite\"", Assert.Single(merged.Records, r => r.Contains("\"kind\":\"failure\"", StringComparison.Ordinal)), StringComparison.Ordinal);
        Assert.DoesNotContain(Orders, merged.Digest, StringComparison.Ordinal);
        Assert.Empty(merged.Diagnostics);
    }

    /// <summary>A project whose every test was filtered out has no feature to name it, so what is left is a report of one suite.</summary>
    [Fact]
    public void A_project_with_no_scenario_does_not_make_it_a_report_of_several()
    {
        Shard("orders", Orders, F("Messages", S("Handles the message")));
        Shard("payments", Payments);

        var merged = Merge(Shards);

        Assert.Equal(["- | Messages | Handles the message Passed"], Shape(merged));
        Assert.Equal(Orders, SuiteOf(merged.Data));
        Assert.Empty(merged.Diagnostics);
    }

    // ─── A merge given to a merge (T3, T5) ─────────────────────

    [Fact]
    public void A_merge_of_a_merge_and_a_shard_is_the_merge_of_them_all()
    {
        var orders = Shard("orders", Orders, F("Messages", S("Handles the message", failed: true), S("Rejects a bad message", ms: 143)));
        var payments = Shard("payments", Payments, F("Messages", S("Handles the message", ms: 287), S("Retries twice", ms: 0)));
        var stock = Shard("stock", "Stock.Tests", F("Messages", S("Handles the message", ms: 507)));
        var two = _world.Merge(_ => null, "two", orders, payments);

        var again = _world.Merge(_ => null, "again", two.Data, stock);
        var atOnce = _world.Merge(_ => null, "at-once", orders, payments, stock);

        Assert.Equal(3, atOnce.Features.Length);
        Assert.Equal(atOnce.Root.GetProperty("features").GetRawText(), again.Root.GetProperty("features").GetRawText());
        Assert.Equal(atOnce.Diagnostics, again.Diagnostics);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_merges_own_output_left_among_its_shards_changes_nothing(bool first)
    {
        var orders = Shard("orders", Orders, F("Messages", S("Handles the message", failed: true), S("Rejects a bad message", ms: 143)));
        var payments = Shard("payments", Payments, F("Messages", S("Handles the message", ms: 143), S("Retries twice", ms: 0)));
        var before = _world.Merge(_ => null, "before", orders, payments);

        var after = first ? _world.Merge(_ => null, "after", before.Data, orders, payments) : _world.Merge(_ => null, "after", orders, payments, before.Data);

        Assert.Equal(before.Root.GetProperty("features").GetRawText(), after.Root.GetProperty("features").GetRawText());
    }

    /// <summary>
    /// The files in <c>TestData/MergedSuites</c> were written and merged by 5.35.2: two projects with a suite and one without, each with a
    /// skipped test of the same name. That merge kept no suite, and cut a tick off a duration.
    /// </summary>
    private string Old(string name) => Path.Combine(AppContext.BaseDirectory, "TestData", "MergedSuites", name + ".json");

    private static readonly string[] OldShape =
    [
        "- | Messages | Handles the message Passed, Retries twice Skipped",
        "Orders.Tests | Messages | Handles the message Passed, Rejects a bad message Failed, Retries twice Skipped",
        "Payments.Tests | Messages | Handles the message Passed, Retries twice Skipped"
    ];

    [Theory]
    [InlineData("merged", "orders", "payments", "unnamed")]
    [InlineData("orders", "payments", "unnamed", "merged")]
    [InlineData("orders", "merged", "unnamed", "payments")]
    [InlineData("merged", "merged-again", "orders", "payments", "unnamed")]
    public void A_file_an_older_version_merged_is_counted_once_beside_its_shards(params string[] order)
    {
        // The same merge under two names, as an artifact kept in two folders is.
        File.Copy(Old("merged"), Path.Combine(Directory.CreateDirectory(_world.In("copy")).FullName, "merged-again.json"));

        var merged = Merge([.. order.Select(name => name == "merged-again" ? _world.In("copy", "merged-again.json") : Old(name))]);

        Assert.Equal(OldShape, Shape(merged).Order(StringComparer.Ordinal));
        Assert.DoesNotContain(merged.Diagnostics, d => d.Contains("records none", StringComparison.Ordinal));
        Assert.DoesNotContain(merged.Diagnostics, d => d.Contains("ran in more than one shard", StringComparison.Ordinal));
    }

    /// <summary>A shard of it that is not there is not lost with it: what the older merge alone holds is kept, under no suite.</summary>
    [Fact]
    public void What_only_an_older_merge_holds_is_kept()
    {
        var merged = Merge(Old("merged"), Old("orders"));

        Assert.Equal(
            ["- | Messages | Handles the message Passed, Retries twice Skipped, Handles the message Passed, Retries twice Skipped", "Orders.Tests | Messages | Handles the message Passed, Rejects a bad message Failed, Retries twice Skipped"],
            Shape(merged).Order(StringComparer.Ordinal));
        // And a merge of that one knows the older merge's scenarios again.
        var again = _world.Merge(_ => null, "again", merged.Data, Old("orders"), Old("payments"), Old("unnamed"));
        Assert.Equal(OldShape, Shape(again).Order(StringComparer.Ordinal));
    }

    public static TheoryData<string, bool> SomeOfItsShards
    {
        get
        {
            var data = new TheoryData<string, bool>();
            foreach (var shards in new[] { "", "orders", "payments", "unnamed", "orders payments", "orders unnamed", "payments unnamed", "orders payments unnamed", "unnamed payments orders" })
                foreach (var mergedFirst in new[] { true, false })
                    data.Add(shards, mergedFirst);
            return data;
        }
    }

    /// <summary>
    /// Whichever of its shards it is given with, each test it held is there once. Two of them, one of a project that names no suite, have one name
    /// and were both skipped, so nothing but their number tells them apart.
    /// </summary>
    [Theory]
    [MemberData(nameof(SomeOfItsShards))]
    public void An_older_merge_given_with_some_of_its_shards_holds_each_test_once(string shards, bool mergedFirst)
    {
        static string[] Tests(IEnumerable<FileFeature> features) => [.. features.SelectMany(f => f.Scenarios.Select(s => $"{f.Name} | {s.Name} {s.Result}")).Order(StringComparer.Ordinal)];
        string[] given = [.. shards.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(Old)];

        var merged = Merge(mergedFirst ? [Old("merged"), .. given] : [.. given, Old("merged")]);

        Assert.Equal(Tests(FeaturesOf(Old("merged"))), Tests(merged.Features));
    }

    /// <summary>Another run of the same tests is no copy: yesterday's merge left beside today's shards keeps what it says, and that is said.</summary>
    [Fact]
    public void An_older_merge_whose_results_differ_from_its_shards_is_kept_beside_them()
    {
        var orders = Shard("orders", Orders, F("Messages", S("Handles the message", ms: 611), S("Rejects a bad message", ms: 99)));

        var merged = Merge(Old("merged"), orders);

        Assert.Equal(9, merged.Features.Sum(f => f.Scenarios.Length));
        Assert.Contains(merged.Diagnostics, d => d.Contains("2 scenario(s) ran in more than one shard with different results or timings", StringComparison.Ordinal));
    }

    /// <summary>A project that names no suite is no older merge: a test of it that ran exactly as another project's did is still its own.</summary>
    [Theory]
    [InlineData(143)]
    [InlineData(0)]
    public void A_project_without_a_suite_is_never_taken_for_a_copy_of_one_that_has_one(double ms)
    {
        var orders = Shard("orders", Orders, F("Health", S("Returns 200", ms: ms)));
        var unnamed = Shard("unnamed", null, F("Health", S("Returns 200", ms: ms)));

        Assert.Equal(2, Merge(orders, unnamed).Features.Sum(f => f.Scenarios.Length));
        Assert.Equal(2, Merge(unnamed, orders).Features.Sum(f => f.Scenarios.Length));
    }

    // ─── Drawn as two (T7) ─────────────────────────────────────

    private static string[] Cards(string html) =>
        [.. Regex.Matches(html, "<details class=\"scenario([^\"]*)\"[^>]*>").Select(m => m.Groups[1].Value.Contains("parameterized", StringComparison.Ordinal) ? "table" : "card")];

    [Fact]
    public void Two_projects_tests_of_one_name_are_two_cards()
    {
        Shard("orders", Orders, F("Messages", S("Handles the message", failed: true)));
        Shard("payments", Payments, F("Messages", S("Handles the message")));

        Assert.Equal(["card", "card"], Cards(Merge(Shards).Html));
    }

    [Fact]
    public void An_outline_each_project_has_is_a_table_each()
    {
        static Feature Outline(params string[] values) => F("Validation", [.. values.Select(v => S($"Rejects invalid input [field: {v}]") with { OutlineId = "Rejects invalid input", ExampleValues = new Dictionary<string, string> { ["field"] = v } })]);
        Shard("orders", Orders, Outline("sku", "qty"));
        Shard("payments", Payments, Outline("iban", "amount"));

        var merged = Merge(Shards);

        Assert.Equal(["table", "table"], Cards(merged.Html));
        // Each row of a table is addressed by the id its project gives it: a link from that project's own report opens the row.
        IEnumerable<string> OwnIds(string project) => Ids(FeaturesOf(Path.Combine(Shards, project, "TestRunReport.json"))).Order(StringComparer.Ordinal);
        string[] rows = [.. Regex.Matches(merged.Html, "<tr [^>]*data-row-idx=\"\\d+\"[^>]* data-stable-id=\"([0-9a-f]{16})\"").Select(m => m.Groups[1].Value)];
        Assert.Equal(4, rows.Length);
        Assert.Equal(OwnIds("orders"), rows[..2].Order(StringComparer.Ordinal));
        Assert.Equal(OwnIds("payments"), rows[2..].Order(StringComparer.Ordinal));
    }

    // ─── One order (T8) ────────────────────────────────────────

    /// <summary>An <c>sN</c> address, a digest's entry and the page's cards are places in one order, whichever project's report was given first.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Every_writer_puts_the_features_in_one_order(bool ordersFirst)
    {
        // Each failure of its own, since the digest gives those that share a message one entry.
        var orders = Shard("orders", Orders, F("Refunds", S("Refunds one", failed: true, error: "No refund")), F("Messages", S("Handles the message", failed: true, error: "Orders said no")));
        var payments = Shard("payments", Payments, F("Messages", S("Handles the message", failed: true, error: "Payments said no")), F("Audit", S("Writes a line", failed: true, error: "No line")));

        var merged = ordersFirst ? Merge(orders, payments) : Merge(payments, orders);

        string[] expected = ["Payments.Tests | Audit", "Orders.Tests | Messages", "Payments.Tests | Messages", "Orders.Tests | Refunds"];
        Assert.Equal(expected, merged.Features.Select(f => $"{f.Suite} | {f.Name}"));
        var ids = Ids(merged.Features);
        Assert.Equal(ids, Regex.Matches(merged.Html, "data-stable-id=\"([0-9a-f]{16})\"").Select(m => m.Groups[1].Value).Distinct());
        // The digest works failures through by what they have in common, so what it says of each is its address and its id.
        var inDigest = Regex.Matches(merged.Digest, "`s(\\d+)` · stableId `([0-9a-f]{16})`").Select(m => (Address: int.Parse(m.Groups[1].Value), Id: m.Groups[2].Value)).OrderBy(e => e.Address);
        Assert.Equal(ids.Select((id, i) => (i, id)), inDigest);
        var listed = _world.Query(_ => null, "scenarios", merged.Data, "--json");
        Assert.Equal(ids, JsonDocument.Parse(listed.Out).RootElement.GetProperty("items").EnumerateArray().Select(s => s.GetProperty("stableId").GetString()));
    }

    // ─── What the merge says (§5.2, T16) ───────────────────────

    [Fact]
    public void The_merge_says_which_suites_it_found()
    {
        Shard("orders", Orders, F("Messages", S("Handles the message"), S("Rejects a bad message")));
        Shard("payments", Payments, F("Messages", S("Handles the message")));

        var merged = Merge(Shards);

        Assert.Contains("2 suites: Orders.Tests (2 scenarios), Payments.Tests (1 scenario)", merged.Said.Out, StringComparison.Ordinal);
        Assert.Empty(merged.Diagnostics);
    }

    /// <summary>By its place among those given, also where a report before it was a copy and was dropped: that is the list the merge has just printed.</summary>
    [Fact]
    public void A_report_that_names_no_suite_among_some_that_do_is_named()
    {
        var orders = Shard("orders", Orders, F("Messages", S("Handles the message", ms: 143)));
        var copy = Path.Combine(Directory.CreateDirectory(_world.In("shards", "orders-again")).FullName, "TestRunReport.json");
        File.Copy(orders, copy);
        var unnamed = Shard("unnamed", null, F("Messages", S("Handles the message", ms: 287)));

        var merged = Merge(orders, copy, unnamed);

        Assert.Equal(["- | Messages | Handles the message Passed", "Orders.Tests | Messages | Handles the message Passed"], Shape(merged).Order(StringComparer.Ordinal));
        var said = Assert.Single(merged.Diagnostics, d => d.Contains("no suite", StringComparison.Ordinal));
        Assert.StartsWith("Report 3 names no suite", said, StringComparison.Ordinal);
        Assert.Contains("SuiteName", said, StringComparison.Ordinal);
        Assert.Contains("2 suites: (no suite) (1 scenario), Orders.Tests (1 scenario)", merged.Said.Out, StringComparison.Ordinal);
    }

    /// <summary>Nothing tells two projects that name no suite from two shards of one, so where they meet the merge gives both readings.</summary>
    [Fact]
    public void Two_reports_without_a_suite_that_hold_one_scenario_may_be_two_projects()
    {
        Shard("a", null, F("Messages", S("Handles the message", ms: 143)));
        Shard("b", null, F("Messages", S("Handles the message", ms: 287)));

        var said = Assert.Single(Merge(Shards).Diagnostics, d => d.Contains("ran in more than one shard", StringComparison.Ordinal));

        Assert.Contains("different projects", said, StringComparison.Ordinal);
        Assert.Contains("SuiteName", said, StringComparison.Ordinal);
    }

    /// <summary>Two skipped tests of one name differ in nothing, so the second goes as a copy, and only a suite could say it is not one.</summary>
    [Fact]
    public void A_skipped_test_dropped_as_a_copy_may_be_another_projects()
    {
        Shard("a", null, F("Messages", S("Handles the message", ms: 143), S("Retries twice", ms: 0)));
        Shard("b", null, F("Messages", S("Rejects a bad message", ms: 287), S("Retries twice", ms: 0)));

        var said = Assert.Single(Merge(Shards).Diagnostics, d => d.Contains("supplied twice", StringComparison.Ordinal));

        Assert.Contains("different projects", said, StringComparison.Ordinal);
        Assert.Contains("SuiteName", said, StringComparison.Ordinal);
    }

    /// <summary>What must not be said of a merge there is nothing wrong with, and of projects that do name their suite.</summary>
    [Fact]
    public void Shards_that_partition_a_run_are_told_nothing_of_suites()
    {
        Shard("a", null, F("Messages", S("Handles the message")));
        Shard("b", null, F("Messages", S("Rejects a bad message")));
        Assert.Empty(Merge(Shards).Diagnostics);

        var twice = Shard("c", Orders, F("Messages", S("Handles the message", ms: 143)));
        var again = Shard("d", Orders, F("Messages", S("Handles the message", ms: 287)));
        var said = Assert.Single(Merge(twice, again).Diagnostics);
        Assert.Contains("ran in more than one shard", said, StringComparison.Ordinal);
        Assert.DoesNotContain("project", said, StringComparison.Ordinal);
    }

    // ─── The file's contract (T22) ─────────────────────────────

    /// <summary>
    /// The root says of all the runs together what is true of none of the projects: which runs they are, on which CI run, from when to when. So
    /// each suite's part says it for itself, and a merge of the merge carries it on.
    /// </summary>
    [Fact]
    public void The_file_says_of_each_project_which_runs_its_part_is_from()
    {
        var orders = _world.Run(Orders, 1, "r1/orders", [new Ran("Handles the message")]);
        var payments = new[] { _world.Run(Payments, 2, "r2/payments-1", [new Ran("Handles the message")], second: 40, branch: "feature"), _world.Run(Payments, 2, "r2/payments-2", [new Ran("Retries twice")], attempt: 2, second: 90, branch: "feature") };

        static string[] Parts(Merged merged) => [.. merged.Root.GetProperty("suites").EnumerateArray().Select(part =>
            $"{part.GetProperty("suite").GetString()} | {string.Join(", ", ReportFile.Items(part, "runIds").Select(id => id.GetString()))} | {part.GetProperty("ciMetadata").GetProperty("branch").GetString()} | {part.GetProperty("startTime").GetString()} | {part.GetProperty("endTime").GetString()}")];
        string[] expected =
        [
            "Orders.Tests | gh:9001:1 | main | 2026-12-01T09:59:30Z | 2026-12-01T10:00:00Z",
            "Payments.Tests | gh:9002:1, gh:9002:2 | feature | 2026-12-02T10:00:10Z | 2026-12-02T10:01:30Z"
        ];

        var both = _world.Merge(_ => null, "both", payments[1].Data, orders.Data, payments[0].Data);
        Assert.Equal(expected, Parts(both));
        // The merge of one project and a shard, merged with the other shard.
        var two = _world.Merge(_ => null, "two", orders.Data, payments[1].Data);
        Assert.Equal(expected, Parts(_world.Merge(_ => null, "again", two.Data, payments[0].Data)));
        // A report that names no suite is a part too, and one that does not say which run it is says so.
        var unnamed = _world.Run(null, 1, "r1/unnamed", [new Ran("Handles the message")], "local", saysItsRun: false);
        Assert.StartsWith(" |  |  | 2026-12-01", Parts(_world.Merge(_ => null, "three", unnamed.Data, orders.Data))[0], StringComparison.Ordinal);

        // A project whose filter left it no test has nothing in the file for a part to be of.
        var none = _world.Run("Billing.Tests", 3, "r3/billing", [], []);
        Assert.Equal(expected, Parts(_world.Merge(_ => null, "four", none.Data, orders.Data, payments[0].Data, payments[1].Data)));

        // A report of one project says it once, at the root, as before.
        Assert.False(_world.Merge(_ => null, "one", payments[0].Data, payments[1].Data).Root.TryGetProperty("suites", out _));
    }

    /// <summary>A file whose keys somebody sorted holds what it held.</summary>
    [Fact]
    public void A_merged_file_with_its_keys_sorted_reads_the_same()
    {
        Shard("orders", Orders, F("Messages", S("Handles the message", failed: true)));
        Shard("payments", Payments, F("Messages", S("Handles the message")));
        var merged = Merge(Shards);
        static System.Text.Json.Nodes.JsonNode? Sorted(System.Text.Json.Nodes.JsonNode? node) => node switch
        {
            System.Text.Json.Nodes.JsonObject o => new System.Text.Json.Nodes.JsonObject(o.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => KeyValuePair.Create(p.Key, Sorted(p.Value)))),
            System.Text.Json.Nodes.JsonArray a => new System.Text.Json.Nodes.JsonArray([.. a.Select(Sorted)]),
            _ => node?.DeepClone()
        };
        var sorted = Path.Combine(Directory.CreateDirectory(_world.In("sorted")).FullName, "Combined.json");
        File.WriteAllText(sorted, Sorted(System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(merged.Data)))!.ToJsonString());
        File.Copy(Path.Combine(merged.Folder, "Combined.html"), Path.Combine(_world.In("sorted"), "Combined.html"));

        foreach (var verb in new[] { "scenarios", "failures", "steps s0" }.Select(v => v.Split(' ')))
            Assert.Equal(_world.Query(_ => null, [verb[0], merged.Data, .. verb[1..]]).Out.Replace(merged.Data, sorted), _world.Query(_ => null, [verb[0], sorted, .. verb[1..]]).Out);
        Assert.Contains("[Orders.Tests]", _world.Query(_ => null, "scenarios", sorted).Out, StringComparison.Ordinal);
    }

    [Fact]
    public void The_schema_describes_a_features_suite()
    {
        var orders = Shard("orders", Orders, F("Messages", S("Handles the message")));
        var payments = Shard("payments", Payments, F("Messages", S("Handles the message")));
        var folder = _world.In("schema");
        var (output, error) = (new StringWriter(), new StringWriter());
        Assert.True(Kronikol.Tool.MergeCommand.Run([orders, payments, "-o", Path.Combine(folder, "Combined.html"), "--schema"], output, error, _ => null) == 0, error.ToString());

        using var schema = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, "Combined.schema.json")));
        var feature = schema.RootElement.GetProperty("properties").GetProperty("features").GetProperty("items").GetProperty("properties");
        Assert.Contains("merged report", feature.GetProperty("suite").GetProperty("description").GetString(), StringComparison.Ordinal);
        Assert.Contains("merged report", schema.RootElement.GetProperty("properties").GetProperty("suites").GetProperty("description").GetString(), StringComparison.Ordinal);
        var evaluated = JsonSchema.FromText(schema.RootElement.GetRawText()).Evaluate(JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, "Combined.json"))).RootElement);
        Assert.True(evaluated.IsValid);
    }
}
