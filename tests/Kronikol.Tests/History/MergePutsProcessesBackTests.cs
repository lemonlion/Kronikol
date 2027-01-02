using Kronikol.History;
using Kronikol.Reports;
using Kronikol.Reports.Merge;
using Kronikol.Tracking;

namespace Kronikol.Tests.History;

/// <summary>
/// A run whose tests ran in several processes merges as one run (#231, plans/HISTORY_READING_PLAN.md R1). A retry extension, or a second
/// step of one CI job, writes into the same reports folder under the same run id, and the report on top then holds what the last process
/// ran and nothing else: until 5.47.1 <c>kronikol merge</c> read that report alone, so a job whose first step had a failing test merged
/// green, and said nothing.
/// </summary>
[Collection("DiagramsFetcher")]
public class MergePutsProcessesBackTests : IDisposable
{
    private readonly ProcessWorld _w = new();

    public void Dispose()
    {
        _w.Dispose();
        GC.SuppressFinalize(this);
    }

    // ─── T1, T2: two steps ─────────────────────────────────────

    [Fact]
    public void A_job_of_two_steps_merges_with_both_steps_scenarios()
    {
        _w.Baseline([new("a one"), new("b one"), new("c one"), new("d one")]);
        var job = _w.Run("job/Reports", [new("a one"), new("b one", 'F')]);
        _w.Run("job/Reports", [new("c one")], minute: 1);
        var other = _w.Run("other/Reports", [new("d one")]);

        var merged = _w.Merge("out", job, other);

        Assert.Equal("a one=P, b one=F, c one=P, d one=P", merged.Rows);
        Assert.Equal("1 broke", merged.Said.Verdicts);
        Assert.StartsWith("# Failures — 1 of 4 scenarios", merged.Digest, StringComparison.Ordinal);
        // Everything is there, so there is nothing to warn of.
        Assert.Empty(merged.Said.Warnings);
        // From the first step's start to the last one's end.
        Assert.Equal((ProcessWorld.EndOf(7).AddSeconds(-30), ProcessWorld.EndOf(7).AddMinutes(1)), (merged.Report.StartTime.ToUniversalTime(), merged.Report.EndTime.ToUniversalTime()));
    }

    [Fact]
    public void Steps_of_different_features_stand_in_the_order_a_report_puts_them()
    {
        var job = _w.Run("job/Reports", [new("late", 'F', Feature: "Zebra"), new("early", Feature: "Mango")]);
        _w.Run("job/Reports", [new("first", Feature: "Apple"), new("later", Feature: "Zebra")], minute: 1);

        var merged = _w.Merge("out", job);

        Assert.Equal(["Apple", "Mango", "Zebra"], merged.Report.Features.Select(f => f.DisplayName));
        Assert.Equal("first=P, early=P, late=F, later=P", merged.Rows);
    }

    [Fact]
    public void Rows_stand_in_the_order_the_run_first_ran_them()
    {
        var job = _w.Run("job/Reports", [new("z"), new("m", 'F'), new("a")]);
        _w.Run("job/Reports", [new("m"), new("b")], minute: 1);

        var merged = _w.Merge("out", job);
        Assert.Equal("z=P, m=P@2, a=P, b=P", merged.Rows);
        // And the run began when its first process did.
        Assert.Equal(ProcessWorld.EndOf(7).AddSeconds(-30), merged.Report.StartTime.ToUniversalTime());
    }

    // ─── T11: the report alone ─────────────────────────────────

    [Fact]
    public void A_report_given_alone_still_shows_what_an_earlier_process_failed()
    {
        _w.Baseline([new("a one"), new("b one"), new("c one")]);
        var job = _w.Run("job/Reports", [new("a one"), new("b one", 'F', Error: "boom")]);
        _w.Run("job/Reports", [new("c one")], minute: 1);

        var merged = _w.Merge("out", _w.Alone(job, "artifact"));

        Assert.Equal("b one=F, c one=P", merged.Rows);
        var row = merged.Row("b one");
        Assert.Equal("boom", row.ErrorMessage);
        Assert.Null(row.Steps);
        Assert.Equal("1 broke", merged.Said.Verdicts);
        Assert.Contains("boom", merged.Html, StringComparison.Ordinal);
        Assert.Contains("runs/gh_1007_1", merged.Digest, StringComparison.Ordinal);
        var warning = Assert.Single(merged.Said.Warnings);
        Assert.Contains("runs/gh_1007_1", warning, StringComparison.Ordinal);
        Assert.Contains("1 scenario", warning, StringComparison.Ordinal);
        Assert.Contains(merged.Diagnostics, d => warning.EndsWith(d, StringComparison.Ordinal));
        Assert.Equal(1, _w.Gate(merged.Folder).Exit);
    }

    /// <summary>What a merge knows that it was not given was not taken out of the suite, however little of the suite that is: one in twelve is no partial run by its size.</summary>
    [Fact]
    public void What_the_report_alone_does_not_have_is_not_absent()
    {
        Did[] all = [.. Enumerable.Range(1, 12).Select(i => new Did($"test {i:00}"))];
        _w.Baseline(all);
        var job = _w.Run("job/Reports", [all[0], all[1] with { Result = 'F' }]);
        _w.Run("job/Reports", all[2..], minute: 1);

        var merged = _w.Merge("out", _w.Alone(job, "artifact"));

        Assert.Equal(11, merged.Report.Features.Sum(f => f.Scenarios.Length));
        Assert.Equal("1 broke", merged.Said.Verdicts);
    }

    /// <summary>The merged file says it as well, to a gate, a query and a merge that are given it later. Of a whole run it says nothing.</summary>
    [Fact]
    public void What_a_merged_file_is_known_to_lack_is_absent_to_no_later_reader()
    {
        Did[] all = [.. Enumerable.Range(1, 12).Select(i => new Did($"test {i:00}"))];
        _w.Baseline(all);
        var job = _w.Run("job/Reports", [all[0]]);
        _w.Run("job/Reports", all[1..], minute: 1);

        var first = _w.Merge("first", _w.Alone(job, "artifact"));

        Assert.Equal(11, first.Report.Features.Sum(f => f.Scenarios.Length));
        Assert.True(ProcessWorld.Json(first.Data)["partial"]!.GetValue<bool>());
        foreach (var said in new[] { first.Said, _w.Merge("second", first.Folder).Said, _w.Gate(first.Folder), _w.Query("history", first.Folder) })
            Assert.DoesNotContain("absent", said.Out, StringComparison.Ordinal);
        Assert.Contains("partial", _w.Query("history", first.Folder).Out, StringComparison.Ordinal);
        Assert.False(ProcessWorld.Json(_w.Merge("whole", job).Data).ContainsKey("partial"));
    }

    /// <summary>The suites a merged file says it has too little of, in its order, and behind a bar whether its root says so.</summary>
    private static string Lacks(ProcessWorld.Merged merged)
    {
        var root = ProcessWorld.Json(merged.Data);
        return string.Join(", ", (root["suites"]?.AsArray() ?? []).Where(suite => suite!["partial"]?.GetValue<bool>() == true).Select(suite => suite!["suite"]!.GetValue<string>())) + (root["partial"]?.GetValue<bool>() == true ? " | partial" : "");
    }

    /// <summary>
    /// A merge of several projects has too little of the one whose first step's report it was not given, and the others are as whole as their own reports are: a test that one of those lost
    /// is absent for the merge, for whoever reads its file, and for a ledger that the file is imported into.
    /// </summary>
    [Fact]
    public void What_a_merge_lacks_of_one_project_is_said_of_no_other()
    {
        Did[] alpha = [.. Enumerable.Range(1, 20).Select(i => new Did($"alpha {i:00}"))];
        _w.Baseline([.. alpha, new("gone")], suite: "Alpha.Tests");
        _w.Alone(_w.Run("alpha/Reports", alpha, suite: "Alpha.Tests"), "art/alpha");
        var shop = _w.Run("shop/Reports", [new("a one"), new("b one")]);
        _w.Run("shop/Reports", [new("c one")], minute: 1);
        _w.Alone(shop, "art/shop");

        var first = _w.Merge("first", _w.In("art"));
        foreach (var merged in new[] { first, _w.Merge("second", first.Folder) })
        {
            Assert.Equal("1 absent", merged.Said.Verdicts);
            Assert.Contains("Alpha.Tests: 1 absent", _w.Query("history", merged.Folder).Out, StringComparison.Ordinal);
            Assert.Equal("Shop.Tests | partial", Lacks(merged));
        }

        Assert.Equal(0, _w.Import(first.Data).Exit);
        Assert.Equal((false, true), (_w.RunOf("gh:1007:1", "Alpha.Tests").Partial, _w.RunOf("gh:1007:1").Partial));
    }

    /// <summary>Steps of two projects that wrote one folder's report in turn: the one on top is whole, and the merge has too little of the other, though it is the first that says so.</summary>
    [Fact]
    public void What_is_missing_is_the_project_s_whose_process_it_was()
    {
        Did[] alpha = [.. Enumerable.Range(1, 21).Select(i => new Did($"alpha {i:00}"))], shop = [.. Enumerable.Range(1, 20).Select(i => new Did($"shop {i:00}"))];
        _w.Baseline(alpha, suite: "Alpha.Tests");
        _w.Baseline([.. shop, new("gone")]);
        _w.Alone(_w.Run("one/Reports", alpha[1..], suite: "Alpha.Tests"), "art/one");
        var two = _w.Run("two/Reports", [alpha[0]], suite: "Alpha.Tests");
        _w.Run("two/Reports", shop, minute: 1);
        _w.Alone(two, "art/two");

        var merged = _w.Merge("out", _w.In("art"));
        Assert.Equal("1 absent", merged.Said.Verdicts);
        Assert.Contains("Shop.Tests: 1 absent", _w.Query("history", merged.Folder).Out, StringComparison.Ordinal);
        Assert.Equal("Alpha.Tests | partial", Lacks(merged));

        // And where nothing of the other is there, the file is of a project that is whole.
        var alone = _w.Merge("alone", _w.In("art/two"));
        Assert.Equal("1 absent", alone.Said.Verdicts);
        Assert.Equal("", Lacks(alone));
        Assert.Contains("1 scenario that it alone passed is missing", Assert.Single(alone.Said.Warnings), StringComparison.Ordinal);
    }

    /// <summary>A process that died left nothing of its own project's tests, and took nothing from another's: the last one of a report's name, and one of a name that no later process had.</summary>
    [Theory]
    [InlineData(false), InlineData(true)]
    public void A_process_that_left_no_report_is_its_own_projects_lack(bool ofAnotherName)
    {
        Did[] alpha = [.. Enumerable.Range(1, 20).Select(i => new Did($"alpha {i:00}"))], shop = [.. Enumerable.Range(1, 20).Select(i => new Did($"shop {i:00}"))];
        _w.Baseline([.. alpha, new("gone")], suite: "Alpha.Tests");
        _w.Baseline([.. shop, new("late one")]);
        _w.Run("in/alpha/Reports", alpha, suite: "Alpha.Tests", report: ofAnotherName ? "Alpha" : null);
        if (ofAnotherName)
        {
            // In the folder of the other project, and before it: what its list says of the one that died is all there is of that.
            _w.Run("in/other/Reports", shop);
            _w.Run("in/job/Reports", [new("late one")], report: "Late", wrote: "fragment");
            _w.Run("in/job/Reports", alpha, minute: 1, suite: "Alpha.Tests", report: "Alpha");
        }
        else
        {
            _w.Run("in/other/Reports", shop);
            _w.Run("in/other/Reports", [new("late one")], minute: 1, finishes: false);
        }

        var merged = _w.Merge("out", _w.In("in"));

        Assert.Equal("1 absent", merged.Said.Verdicts);
        Assert.Contains("Alpha.Tests: 1 absent", _w.Query("history", merged.Folder).Out, StringComparison.Ordinal);
        Assert.Equal("Shop.Tests | partial", Lacks(merged));
    }

    /// <summary>One report name in one folder for two projects. The second one's process died, and it is that one's tests that are missing, where the first one's report is read in the place of its own.</summary>
    [Fact]
    public void A_process_that_died_over_another_projects_report_is_its_own_projects_lack()
    {
        Did[] alpha = [.. Enumerable.Range(1, 20).Select(i => new Did($"alpha {i:00}"))];
        _w.Baseline([.. alpha, new("gone")], suite: "Alpha.Tests");
        _w.Run("in/shop/Reports", [new("a one")]);
        _w.Run("in/job/Reports", alpha, suite: "Alpha.Tests");
        _w.Run("in/job/Reports", [new("late one")], minute: 1, wrote: "fragment");

        var merged = _w.Merge("out", _w.In("in"));

        Assert.Equal("1 absent", merged.Said.Verdicts);
        Assert.Equal("Shop.Tests | partial", Lacks(merged));
        Assert.Contains("it ran 1 scenario, of which none failed", Assert.Single(merged.Said.Warnings), StringComparison.Ordinal);
    }

    /// <summary>A failure of another project that is put back from the list stands in that project's feature of the name, which has none of what this one's report says of its own.</summary>
    [Fact]
    public void A_failure_of_another_project_takes_nothing_of_this_ones_feature()
    {
        static Feature[] Described(Feature[] features) => [.. features.Select(feature => feature with { Description = "What the shop says of its orders" })];
        _w.Run("job", [new("a one", 'F')], suite: "Alpha.Tests");
        _w.Run("job", [new("b one", 'F')], minute: 1);
        var job = _w.Run("job", [new("c one")], minute: 2, model: Described);

        var merged = _w.Merge("out", _w.Alone(job, "alone"));

        Assert.Equal([("Alpha.Tests", "a one", null), ("Shop.Tests", "b one, c one", "What the shop says of its orders")], merged.Report.Features.OrderBy(feature => feature.Suite, StringComparer.Ordinal)
            .Select(feature => (feature.Suite, string.Join(", ", feature.Scenarios.Select(scenario => scenario.DisplayName)), feature.Description)));
    }

    /// <summary>One report over the legs of its run is one report to what the merge says, and a leg ran where those of its processes that say so did, whichever of them is not there.</summary>
    [Theory]
    [InlineData("gh_1007_1")]
    [InlineData("gh_1007_1-2")]
    public void The_legs_of_one_reports_run_are_not_called_reports(string gone)
    {
        _w.Run("job", [new("a one", 'F')], host: "net8.0 linux x64");
        _w.Run("job", [new("b one", 'F')], minute: 1, host: "net8.0 linux x64");
        var job = _w.Run("job", [new("c one")], minute: 2);
        Directory.Delete(Path.Combine(job, "runs", gone), recursive: true);

        var merged = _w.Merge("out", job);

        Assert.Equal("c one=P, a one=F, b one=F", merged.Rows);
        Assert.Equal("The legs of the run do not agree on the environment, so the merged report records none. Seen: Ubuntu 24.04.1 LTS / .NET 10.0.4; Ubuntu 24.04.1 LTS / .NET 8.0.4.",
            Assert.Single(merged.Diagnostics, d => d.Contains("agree on the environment", StringComparison.Ordinal)));
    }

    /// <summary>What a row made of calls nobody here knows, which is not that it made none.</summary>
    [Fact]
    public void A_row_put_back_from_the_list_is_said_to_have_calls_that_are_not_here()
    {
        var job = _w.Run("job/Reports", [new("a one"), new("b one", 'F', Calls: ["GET /b Svc"])]);
        _w.Run("job/Reports", [new("c one")], minute: 1);
        var merged = _w.Merge("out", _w.Alone(job, "artifact"));

        foreach (var verb in new[] { "scenarios", "failures", "steps", "interactions", "diagram" })
        {
            var said = verb is "steps" or "interactions" or "diagram" ? _w.Query(verb, merged.Folder, "sid:" + merged.Row("b one").WrittenStableId) : _w.Query(verb, merged.Folder);
            Assert.True(said.Exit == 0, said.ToString());
            var its = string.Join('\n', said.Out.Split('\n').Where(line => verb is not "scenarios" || line.Contains("b one", StringComparison.Ordinal)));
            Assert.DoesNotContain("0 calls", its, StringComparison.Ordinal);
            Assert.DoesNotContain("no tracked calls", its, StringComparison.Ordinal);
            Assert.DoesNotContain("made no calls", its, StringComparison.Ordinal);
        }
        Assert.Contains("its calls are not in this report", _w.Query("interactions", merged.Folder, "sid:" + merged.Row("b one").WrittenStableId).Out, StringComparison.Ordinal);
        Assert.Contains("no services were called, as far as this report says: the calls of 1 of its scenarios are not in it", _w.Query("services", merged.Folder).Out, StringComparison.Ordinal);
        Assert.DoesNotContain("as far as this report says", _w.Query("services", merged.Folder, "sid:" + merged.Row("c one").WrittenStableId).Out, StringComparison.Ordinal);
        Assert.Contains("0 calls", _w.Query("scenarios", merged.Folder).Out.Split('\n').Single(line => line.Contains("c one", StringComparison.Ordinal)), StringComparison.Ordinal);
        // The page has its line for the one that made none, and for that one alone.
        Assert.Equal(2, merged.Html.Split("No interactions captured for this scenario.").Length);
    }

    [Fact]
    public void A_failure_a_later_process_passed_counts_as_a_try_of_the_report_given_alone()
    {
        _w.Baseline([new("a one"), new("b one")]);
        var job = _w.Run("job/Reports", [new("a one"), new("b one", 'F')]);
        _w.Run("job/Reports", [new("b one", Ms: 1100)], minute: 1);

        var merged = _w.Merge("out", _w.Alone(job, "artifact"));

        Assert.Equal("b one=P@2", merged.Rows);
        Assert.Equal("1 flaky", merged.Said.Verdicts);
        Assert.Contains("1 scenario that it alone passed is missing", Assert.Single(merged.Said.Warnings), StringComparison.Ordinal);
    }

    [Fact]
    public void A_row_put_back_from_the_list_reads_no_behaviour_verdict_in_this_merge_or_the_next()
    {
        _w.Baseline([new("a one", Calls: ["GET /one Svc", "GET /two Svc"]), new("b one"), new("c one"), new("d one")], last: 6);
        var job = _w.Run("job/Reports", [new("a one", 'F', Calls: ["GET /one Svc", "GET /two Svc"]), new("b one")]);
        _w.Run("job/Reports", [new("c one")], minute: 1);

        var first = _w.Merge("first", _w.Alone(job, "artifact"));
        var second = _w.Merge("second", first.Folder, _w.Run("other/Reports", [new("d one")]));

        Assert.Equal("1 broke", first.Said.Verdicts);
        Assert.Equal("a one=F, c one=P, d one=P", second.Rows);
        Assert.Equal("1 broke", second.Said.Verdicts);
        Assert.Contains("runs/gh_1007_1", second.Digest, StringComparison.Ordinal);
        // How many calls it made nobody knows here, which is not the same as none.
        var asked = _w.Query("history", first.Folder, "sid:" + first.Row("a one").WrittenStableId);
        Assert.Contains("verdict: broke", asked.Out, StringComparison.Ordinal);
        Assert.DoesNotContain("calls:", asked.Out, StringComparison.Ordinal);
    }

    /// <summary>
    /// A test that has failed all along with the calls it always made, put back without them: calls that nobody knows have not changed. Nor have they where the
    /// ledger was recorded under patterns the run does not have, and the merge makes the run's fingerprints again under those.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_failure_put_back_without_its_calls_has_not_changed_what_it_does(bool otherPatterns)
    {
        Did[] all = [new("a one", 'F', Calls: ["GET /one/7 Svc", "GET /two Svc"]), new("b one", Calls: ["GET /b/7 Svc"]), new("c one", Calls: ["GET /c/7 Svc"])];
        _w.Baseline(all, last: 6, set: o => { if (otherPatterns) o.HistoryShapeTemplates = [new("(?<=/)[0-9]+", "{order}")]; });
        var job = _w.Run("job/Reports", all[..2]);
        _w.Run("job/Reports", all[2..], minute: 1);

        var merged = _w.Merge("out", _w.Alone(job, "artifact"));

        Assert.Equal("a one=F, c one=P", merged.Rows);
        Assert.Equal("1 always failing", merged.Said.Verdicts);
        Assert.Equal("1 always failing", _w.Merge("again", merged.Folder).Said.Verdicts);
    }

    // ─── T3: two reports in one folder ─────────────────────────

    [Fact]
    public void Two_steps_that_name_their_reports_differently_are_two_reports()
    {
        var job = _w.Run("job/Reports", [new("a one", 'F'), new("b one")], report: "Unit");
        _w.Run("job/Reports", [new("c one")], minute: 1, report: "Contract");

        var merged = _w.Merge("out", job);

        Assert.Equal("a one=F, b one=P, c one=P", Sorted(merged.Rows));
        Assert.Empty(merged.Said.Warnings);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_retry_of_one_of_two_reports_goes_beneath_that_one_alone(bool beforeTheOther)
    {
        var job = _w.Run("job/Reports", [new("a one", 'F', Id: "a"), new("b one", Id: "b")], report: "Unit");
        if (!beforeTheOther)
            _w.Run("job/Reports", [new("c one", Id: "c")], minute: 1, report: "Contract");
        _w.Run("job/Reports", [new("a one", Id: "a", Ms: 1100)], minute: 2, report: "Unit");
        if (beforeTheOther)
            _w.Run("job/Reports", [new("c one", Id: "c")], minute: 3, report: "Contract");

        var merged = _w.Merge("out", job);

        // The first try's report is kept where this one's rotation moved it. With another report's Run.json on top it stayed where it was, and
        // was written over: what it failed is still known.
        Assert.Equal(beforeTheOther ? "a one=P@2, b one=P, c one=P" : "a one=P@2, c one=P", Sorted(merged.Rows));
        Assert.Equal(beforeTheOther ? 0 : 1, merged.Said.Warnings.Length);
    }

    /// <summary>The unit tests' report and the contract tests', which have a test in common: one's pass is no second try of the other's failure.</summary>
    [Fact]
    public void A_test_another_report_ran_as_well_did_not_run_again()
    {
        var job = _w.Run("job/Reports", [new("a one", 'F', Id: "a"), new("b one", Id: "b")], report: "Unit");
        _w.Run("job/Reports", [new("a one", Id: "a")], minute: 1, report: "Contract");
        _w.Run("job/Reports", [new("c one", Id: "c")], minute: 2, report: "Unit");

        Assert.Equal("a one=F, c one=P", _w.Merge("out", _w.Alone(job, "artifact", report: "Unit")).Rows);
    }

    // ─── T4: legs ──────────────────────────────────────────────

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Another_target_framework_in_the_same_folder_is_a_leg_and_no_retry(bool alone)
    {
        var job = _w.Run("job/Reports", [new("a one", 'F'), new("b one")], host: "net8.0 linux x64");
        _w.Run("job/Reports", [new("a one", Ms: 1100), new("b one", Ms: 1100)], minute: 1);

        var merged = _w.Merge("out", alone ? _w.Alone(job, "artifact") : job);

        Assert.Equal(alone ? "a one=F, a one=P, b one=P" : "a one=F, a one=P, b one=P, b one=P", Sorted(merged.Rows));
        Assert.Contains(merged.Diagnostics, d => d.Contains("net8.0 linux x64", StringComparison.Ordinal) && d.Contains("another leg", StringComparison.Ordinal));
        Assert.Equal(alone ? 1 : 0, merged.Said.Warnings.Length);
    }

    [Fact]
    public void Another_target_framework_is_a_leg_where_an_older_Kronikol_named_no_process()
    {
        var job = _w.Run("job/Reports", [new("a one", 'F'), new("b one")], host: "net8.0 linux x64");
        _w.Run("job/Reports", [new("a one", Ms: 1100), new("b one", Ms: 1100)], minute: 1);
        ProcessWorld.AsAnOlderLibraryWroteIt(job);

        Assert.Equal("a one=F, a one=P, b one=P, b one=P", Sorted(_w.Merge("out", job).Rows));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Another_suite_in_the_same_folder_is_a_run_of_its_own(bool alone)
    {
        var job = _w.Run("job/Reports", [new("a one", 'F'), new("b one")], suite: "Alpha.Tests");
        _w.Run("job/Reports", [new("a one", Ms: 1100), new("b one", Ms: 1100)], minute: 1, suite: "Beta.Tests");

        var merged = _w.Merge("out", alone ? _w.Alone(job, "artifact") : job);

        var rows = merged.Report.Features.SelectMany(f => f.Scenarios).ToList();
        Assert.Equal(alone ? 3 : 4, rows.Count);
        Assert.Equal(rows.Count, rows.Select(r => r.WrittenStableId).Distinct().Count());
        Assert.Contains("a one=F", merged.Rows, StringComparison.Ordinal);
        Assert.DoesNotContain("@", merged.Rows, StringComparison.Ordinal);
        Assert.Null(merged.Report.Suite);
        Assert.Contains(merged.Diagnostics, d => d.Contains("another suite (Alpha.Tests)", StringComparison.Ordinal));
    }

    // ─── T9: what goes with a row ──────────────────────────────

    [Fact]
    public void A_row_takes_its_steps_calls_and_attachments_from_the_process_that_gave_its_verdict()
    {
        var shot = Path.Combine(_w.In("shots"), "shot.png");
        Directory.CreateDirectory(Path.GetDirectoryName(shot)!);
        File.WriteAllText(shot, "the first try's");
        Did Attached(Did did) => did with { With = s => s.Attachments = [new FileAttachment("shot", shot)] };

        var job = _w.Run("job/Reports", [Attached(new("a one", 'F', Calls: ["GET /first Svc"])), Attached(new("b one", Calls: ["GET /only Svc"]))]);
        File.WriteAllText(shot, "the second try's");
        _w.Run("job/Reports", [Attached(new("a one", Ms: 1100, Calls: ["GET /second Svc"]))], minute: 1);

        var merged = _w.Merge("out", job).Report;

        var rows = merged.Features.SelectMany(f => f.Scenarios).ToDictionary(s => s.DisplayName);
        string[] CallsOf(string name) => [.. merged.Interactions.Where(i => i.TestId == rows[name].Id && i.Type == RequestResponseType.Request).Select(i => i.Uri.AbsolutePath)];
        string AttachedTo(string name) => File.ReadAllText(Path.Combine(_w.In("out"), Assert.Single(rows[name].Attachments!).RelativePath));
        Assert.Equal(["/second"], CallsOf("a one"));
        Assert.Equal(["/only"], CallsOf("b one"));
        Assert.Contains("09:01", Assert.Single(rows["a one"].Steps!).Text, StringComparison.Ordinal);
        Assert.Contains("09:00", Assert.Single(rows["b one"].Steps!).Text, StringComparison.Ordinal);
        Assert.Contains("/second", Assert.Single(merged.Diagrams, d => d.TestRuntimeId == rows["a one"].Id).CodeBehind, StringComparison.Ordinal);
        Assert.Equal("the second try's", AttachedTo("a one"));
        Assert.Equal("the first try's", AttachedTo("b one"));
        Assert.DoesNotContain(merged.Interactions, i => i.Uri.AbsolutePath == "/first");
    }

    /// <summary>A job that ran its whole suite again and again to find a flaky test left a report each time, and the merge has no use for more of them than one at a time.</summary>
    [Fact]
    public void The_reports_of_a_job_that_ran_its_suite_many_times_are_not_held_together()
    {
        // The last process ran one of the two alone, so of the one before it the other stands.
        for (var minute = 0; minute < 7; minute++)
            _w.Run("job/Reports", new Did[] { new("a one", minute == 0 ? 'F' : 'P', Id: "a", Ms: 1000 + minute, Calls: ["GET /a Svc"]), new("b one", Id: "b", Ms: 1000 + minute, Calls: ["GET /b Svc"]) }[..(minute == 6 ? 1 : 2)], minute: minute);
        var data = ProcessWorld.DataFileOf(_w.In("job/Reports"));
        var (read, held) = (new List<WeakReference>(), 0);

        var together = Assert.Single(RunsOwnProcesses.PutTogether([new GivenReport(data, MergeableReportReader.ReadFile(data))], file =>
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            held = Math.Max(held, read.Count(report => report.IsAlive));
            var report = MergeableReportReader.ReadFile(file);
            read.Add(new WeakReference(report.Features.SelectMany(f => f.Scenarios).Single(s => s.DisplayName == "b one").Steps));
            return report;
        }));

        Assert.Equal(6, read.Count);
        // Those that stand, and no more than the last that was read besides.
        Assert.InRange(held, 1, 2);
        Assert.Equal("a one=P@2, b one=P", string.Join(", ", together.Features.SelectMany(f => f.Scenarios).Select(ProcessWorld.RowOf)));
        Assert.Equal(4, together.Interactions.Length);
    }

    /// <summary>Among tests that share an id and whose framework gives them another in each process, one can stand that a later process seemed to have run again.</summary>
    [Fact]
    public void A_scenario_that_stands_after_all_has_its_steps_and_its_calls()
    {
        _w.Run("job/Reports", [new("same", Calls: ["GET /first Svc"]), new("same", 'F', Calls: ["GET /second Svc"])]);
        _w.Run("job/Reports", [new("same", 'F', Calls: ["GET /third Svc"])], minute: 1);
        var job = _w.Run("job/Reports", [new("same", Calls: ["GET /fourth Svc"])], minute: 2);

        var merged = _w.Merge("out", job);

        Assert.Equal("same=P, same=F@2", merged.Rows);
        var stands = merged.Report.Features.SelectMany(f => f.Scenarios).Single(s => s.Result == ExecutionResult.Failed);
        Assert.Contains("09:01", Assert.Single(stands.Steps!).Text, StringComparison.Ordinal);
        Assert.Equal(["/third"], merged.Report.Interactions.Where(i => i.TestId == stands.Id).Select(i => i.Uri.AbsolutePath).Distinct());
    }

    [Fact]
    public void Ids_two_processes_both_minted_stay_apart()
    {
        // NUnit counts its tests from the same number in every process.
        var job = _w.Run("job/Reports", [new("a one", Id: "0-1001", Calls: ["GET /a Svc"])]);
        _w.Run("job/Reports", [new("b one", Id: "0-1001", Calls: ["GET /b Svc"])], minute: 1);

        var merged = _w.Merge("out", job).Report;

        var rows = merged.Features.SelectMany(f => f.Scenarios).ToDictionary(s => s.DisplayName);
        Assert.NotEqual(rows["a one"].Id, rows["b one"].Id);
        Assert.Equal(["/a"], merged.Interactions.Where(i => i.TestId == rows["a one"].Id).Select(i => i.Uri.AbsolutePath).Distinct());
        Assert.Equal(["/b"], merged.Interactions.Where(i => i.TestId == rows["b one"].Id).Select(i => i.Uri.AbsolutePath).Distinct());
    }

    [Fact]
    public void Two_rows_that_look_alike_are_both_kept_and_ran_in_no_two_shards()
    {
        var job = _w.Run("job/Reports", [new("a one", Id: "a"), new("same", Id: "first", Ms: 5), new("same", Id: "second", Ms: 5)]);
        _w.Run("job/Reports", [new("b one", Id: "b")], minute: 1);

        var merged = _w.Merge("out", job);

        Assert.Equal("a one=P, same=P, same=P, b one=P", merged.Rows);
        Assert.DoesNotContain(merged.Diagnostics, d => d.Contains("more than one shard", StringComparison.Ordinal) || d.Contains("supplied twice", StringComparison.Ordinal));
    }

    [Fact]
    public void What_is_not_a_test_is_each_processs_own()
    {
        var job = _w.Run("job/Reports", [new("a one", 'F'), new("Traffic outside any test", 'N', Id: "fold", Calls: ["GET /first Svc"])]);
        _w.Run("job/Reports", [new("a one", Ms: 1100), new("Traffic outside any test", 'N', Id: "fold", Calls: ["GET /second Svc"])], minute: 1);

        var merged = _w.Merge("out", job);

        Assert.Equal("a one=P@2, Traffic outside any test=N, Traffic outside any test=N", merged.Rows);
        var folds = merged.Report.Features.SelectMany(f => f.Scenarios).Where(s => s.NotATest).ToList();
        Assert.Equal(["/first", "/second"], folds.Select(f => merged.Report.Interactions.First(i => i.TestId == f.Id).Uri.AbsolutePath));
    }

    // ─── What a merge writes of such a run beside its report ───

    private static void Specified(ReportConfigurationOptions options) => options.GenerateSpecificationsData = true;

    private static string? SpecificationsOf(ProcessWorld.Merged merged) =>
        Path.Combine(merged.Folder, "Specifications.yml") is var file && File.Exists(file) ? File.ReadAllText(file) : null;

    /// <summary>Two rows that look alike are two tests, whichever process gave each its verdict. Taken for two runs of one, as in two shards, the second was left out of the specifications.</summary>
    [Fact]
    public void Rows_that_look_alike_from_two_processes_are_two_tests()
    {
        var job = _w.Run("job/Reports", [new("same", Id: "1"), new("same", 'F', Id: "2"), new("a one", Id: "a")], set: Specified);
        _w.Run("job/Reports", [new("same", Id: "2", Ms: 1100)], minute: 1, set: Specified);

        var merged = _w.Merge("out", job);

        Assert.Equal("same=P, same=P@2, a one=P", merged.Rows);
        Assert.DoesNotContain("ranAgain", ProcessWorld.Json(merged.Data).ToJsonString(), StringComparison.Ordinal);
        // Each of the two with the step its own process wrote.
        Assert.Equal(["same at 09:00", "same at 09:01"], SpecificationsOf(merged)!.Split('\n').Where(line => line.Contains("same at", StringComparison.Ordinal)).Select(line => line[line.IndexOf("same at", StringComparison.Ordinal)..].TrimEnd('"', '\'', '\r')));
    }

    /// <summary>A suite has as many tests as any process of the run says, and not as many as they say between them, whether or not it has a name.</summary>
    [Theory]
    [InlineData(ProcessWorld.Suite)]
    [InlineData(null)]
    public void The_processes_of_a_run_are_held_against_its_suites_size_together(string? suite)
    {
        static Action<ReportConfigurationOptions> Of(int? tests) => options =>
        {
            Specified(options);
            options.ExpectedTestCount = tests is { } count ? () => count : null;
        };
        var job = _w.Run("job/Reports", [new("a one"), new("b one", 'F')], suite: suite, set: Of(3));
        _w.Run("job/Reports", [new("b one", Ms: 1100), new("c one")], minute: 1, suite: suite, set: Of(2));
        _w.Run("job/Reports", [new("c one", Ms: 1200)], minute: 2, suite: suite, set: Of(null));

        var whole = _w.Merge("whole", job);
        Assert.Equal("a one=P, b one=P@2, c one=P", whole.Rows);
        Assert.Contains("a one", SpecificationsOf(whole), StringComparison.Ordinal);

        // A number that only a retry gave is no number of the suite's, where a test of the first process is known to be missing.
        Directory.Delete(Path.Combine(job, "runs", "gh_1007_1"), recursive: true);
        Assert.Null(SpecificationsOf(_w.Merge("part", job)));

        // Nor are two processes the suite's, where between them they ran a part of it.
        var half = _w.Run("half/Reports", [new("a one")], suite: suite, set: Of(3));
        _w.Run("half/Reports", [new("b one")], minute: 1, suite: suite, set: Of(3));
        var said = _w.Merge("half-of-it", half);
        Assert.Null(SpecificationsOf(said));
        Assert.Contains("2 of 3 tests. A shard's report is missing, or its run held a part of the suite.", said.Said.Out, StringComparison.Ordinal);
    }

    /// <summary>A run that stopped at its first failure had said how many tests its suite has. The retry of that one says how many it was to run, and nothing is left of the first but that number.</summary>
    [Fact]
    public void A_process_of_which_nothing_is_left_has_said_how_many_tests_its_suite_has()
    {
        static Action<ReportConfigurationOptions> Of(int tests) => options =>
        {
            Specified(options);
            options.ExpectedTestCount = () => tests;
        };
        var job = _w.Run("job/Reports", [new("a one", 'F')], set: Of(10));
        _w.Run("job/Reports", [new("a one", Ms: 1100)], minute: 1, set: Of(1));

        var merged = _w.Merge("out", job);

        Assert.Equal("a one=P@2", merged.Rows);
        Assert.Null(SpecificationsOf(merged));
        Assert.Contains("1 of 10 tests. A shard's report is missing, or its run held a part of the suite.", merged.Said.Out, StringComparison.Ordinal);
    }

    /// <summary>What two steps of a job were told differently is at its default in their merge, as it is of two folders, and the merge says so; once, where another folder's run differs on it too.</summary>
    [Fact]
    public void An_option_that_two_processes_of_a_run_differ_on_is_said()
    {
        static Action<ReportConfigurationOptions> Called(string title) => options => options.TestRunReportTitle = title;
        var job = _w.Run("job/Reports", [new("a one")], set: Called("Unit tests"));
        _w.Run("job/Reports", [new("b one")], minute: 1, set: Called("Integration tests"));
        var other = _w.Run("other/Reports", [new("c one")], set: Called("Unit tests"));

        foreach (var merged in new[] { _w.Merge("out", job), _w.Merge("both", job, other) })
            Assert.Contains("The reports differ on 1 report option, left at its default: testRunReportTitle.", merged.Said.Out, StringComparison.Ordinal);
    }

    /// <summary>A report's number in what a merge says is its place in the list the command has printed, however many legs of a run it makes of one of them.</summary>
    [Fact]
    public void A_report_is_named_by_its_place_among_those_given()
    {
        _w.Run("one", [new("a one")], host: "net8.0 linux x64");
        _w.Run("one", [new("a one", Ms: 1100)], minute: 1, set: options => options.HistoryShapeTemplates = [new("[0-9]+", "{id}")]);
        _w.Run("two", [new("b one")], suite: "Alpha.Tests");
        // A process in which no suite is found, as an ingest's is.
        RunSuite.AnswerForTests.Value = new RunSuite.Answer(null, null, [], null);
        try { _w.Run("three", [new("c one")], suite: null); }
        finally { RunSuite.AnswerForTests.Value = null; }

        var merged = _w.Merge("out", _w.In("one"), _w.In("two"), _w.In("three"));

        Assert.Equal(4, merged.Report.Features.Sum(f => f.Scenarios.Length));
        Assert.Contains(merged.Diagnostics, d => d.StartsWith("Report 3 names no suite", StringComparison.Ordinal));
        Assert.Contains(merged.Diagnostics, d => d.StartsWith("Merged 3 reports that do not agree on the environment", StringComparison.Ordinal));
        Assert.Contains(merged.Diagnostics, d => d.StartsWith("Merged 3 reports that do not record the same HistoryShapeTemplates", StringComparison.Ordinal)
            && d.Contains("reports 1, 2 and 3 record none", StringComparison.Ordinal) && d.Contains("report 1 records 1 rule", StringComparison.Ordinal));
    }

    /// <summary>The specifications are of the whole suite. Where no run says how large that is, a merge can know all the same that it lacks some of it, and so can one that is given its file.</summary>
    [Fact]
    public void A_merge_that_knows_it_lacks_scenarios_describes_no_system()
    {
        var job = _w.Run("job/Reports", [new("a one"), new("b one")], set: Specified);
        _w.Run("job/Reports", [new("c one")], minute: 1, set: Specified);

        Assert.Contains("a one", SpecificationsOf(_w.Merge("whole", job)), StringComparison.Ordinal);
        var part = _w.Merge("part", _w.Alone(job, "artifact"));
        foreach (var merged in new[] { part, _w.Merge("again", part.Folder) })
        {
            Assert.Null(SpecificationsOf(merged));
            Assert.Contains("Specifications not written: ", merged.Said.Out, StringComparison.Ordinal);
        }
    }

    /// <summary>A merge writes beside its report, and over nothing it read: what it read of a run beneath the report on top, and a copy it had no use for, are among that.</summary>
    [Fact]
    public void A_merge_knows_every_file_it_read()
    {
        var job = _w.Run("in/job", [new("a one", 'F'), new("b one")]);
        _w.Run("in/job", [new("a one", Ms: 1100)], minute: 1);
        string[] given = [ProcessWorld.DataFileOf(job), ProcessWorld.DataFileOf(_w.Copied(job, "in/copy"))];

        var read = MergeableReportRenderer.MergeFiles(given).ReadFrom;

        Assert.Equal([.. given.Append(ProcessWorld.DataFileOf(Path.Combine(job, "runs", "gh_1007_1"))).Order(StringComparer.Ordinal)], read.Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// A merge of two projects' reports left beside them, one of which has run again since. What of it the reports have as well leaves it, and comes off its own project's connections
    /// and no other's.
    /// </summary>
    [Fact]
    public void What_leaves_a_report_of_two_suites_leaves_its_own_suites_connections()
    {
        static Did Calling(string name, int ms = 1000) => new(name, Ms: ms, Calls: ["GET /x Svc"]);
        var alpha = _w.Run("in/alpha", [Calling("a one"), Calling("a two")], suite: "Alpha.Tests");
        var beta = _w.Run("in/beta", [Calling("b one"), Calling("b two")], suite: "Beta.Tests");
        _w.Merge("in/merged", alpha, beta);
        Directory.Delete(beta, recursive: true);
        _w.Run("in/beta", [Calling("b one", 1100), Calling("b two")], suite: "Beta.Tests");

        var merged = _w.Merge("out", _w.In("in")).Report;

        Assert.Equal(5, merged.Features.Sum(f => f.Scenarios.Length));
        Assert.Equal([("Alpha.Tests", 2, 2), ("Beta.Tests", 3, 3)], merged.ComponentRelationships.Select(edge => (edge.Suite, edge.CallCount, edge.TestCount)).Order());
    }

    /// <summary>A failure put back without its report is no report that cannot say how its run's page looks, or which server draws its pictures: the one that wrote it down says both.</summary>
    [Fact]
    public void A_failure_put_back_keeps_what_the_reports_agree_on()
    {
        static void Told(ReportConfigurationOptions options) => (options.PlantUmlServerBaseUrl, options.SpecificationsTitle) = ("https://diagrams.example", "What the shop does");
        var job = _w.Run("job/Reports", [new("a one", 'F', Calls: ["GET /a Svc"])], set: Told);
        _w.Run("job/Reports", [new("c one", Calls: ["GET /c Svc"])], minute: 1, set: Told);

        var merged = _w.Merge("out", _w.Alone(job, "artifact")).Report;

        Assert.Equal("a one=F, c one=P", string.Join(", ", merged.Features.SelectMany(f => f.Scenarios).Select(ProcessWorld.RowOf)));
        Assert.Equal(("https://diagrams.example", "What the shop does"), (merged.PlantUmlServer, merged.RunOptions().SpecificationsTitle));
    }

    // ─── T16: what a merge says ────────────────────────────────

    [Fact]
    public void Nothing_is_said_after_a_retry_of_everything()
    {
        var job = _w.Run("job/Reports", [new("a one", 'F'), new("b one"), new("k one", 'S')]);
        _w.Run("job/Reports", [new("a one", Ms: 1100), new("b one", Ms: 1100), new("k one", 'S')], minute: 1);

        Assert.Empty(_w.Merge("alone", _w.Alone(job, "artifact")).Said.Warnings);
        var whole = _w.Merge("whole", job);
        Assert.Empty(whole.Said.Warnings);
        Assert.Contains("is the last of 2 processes", whole.Said.Out, StringComparison.Ordinal);
    }

    [Fact]
    public void A_kept_report_that_cannot_be_read_is_said_and_what_it_failed_is_put_back()
    {
        var job = _w.Run("job/Reports", [new("a one", 'F'), new("b one")]);
        _w.Run("job/Reports", [new("c one")], minute: 1);
        File.WriteAllText(ProcessWorld.DataFileOf(Path.Combine(job, "runs", "gh_1007_1")), "not a report");

        var merged = _w.Merge("out", job);

        Assert.Equal("a one=F, c one=P", merged.Rows);
        Assert.Equal(2, merged.Said.Warnings.Length);
        Assert.Contains("could not be read", merged.Said.Warnings[0], StringComparison.Ordinal);
        Assert.Contains("(runs/gh_1007_1) could not be read: 1 scenario it failed is in the merged report without its steps, and 1 scenario that it alone passed is missing.", merged.Said.Warnings[1], StringComparison.Ordinal);
        // It was given, so there is nothing to give.
        Assert.All(merged.Said.Warnings, warning => Assert.DoesNotContain("Give the merge", warning, StringComparison.Ordinal));
    }

    /// <summary>
    /// The same where the folder was uploaded once more after another step, its data file alone, which names the damaged report's process too and knows more of it. Whichever of the two is read first,
    /// what the process failed is in the merge.
    /// </summary>
    [Theory]
    [InlineData("a", "b")]
    [InlineData("b", "a")]
    public void What_a_damaged_report_failed_is_put_back_by_the_one_that_knows_most_of_it(string early, string late)
    {
        _w.Run("job", [new("a one", 'F'), new("z one")]);
        var before = _w.Copied(_w.Run("job", [new("b one")], minute: 1), "in/" + early);
        File.WriteAllText(ProcessWorld.DataFileOf(Path.Combine(before, "runs", "gh_1007_1")), "{ torn");
        _w.Alone(_w.Run("job", [new("c one"), new("z one", Ms: 1100)], minute: 2), "in/" + late);

        Assert.Equal("a one=F, b one=P, c one=P, z one=P", string.Join(", ", _w.Merge("out", _w.In("in")).Rows.Split(", ").Order(StringComparer.Ordinal)));
    }

    /// <summary>
    /// What a process that is not here passed can have passed in one before it that is: how many of them have nobody knows, so none is said to be missing that may be there. What
    /// recovered a failure is nowhere else, and neither is anything where none before it is here.
    /// </summary>
    [Theory]
    [InlineData("a=F, z=P | z=P | c=P", "1 scenario that it passed is missing, unless a process before it passed it as well")]
    [InlineData("a=F, z=P | a=P, z=P | c=P", "2 scenarios that it passed are missing, unless a process before it passed them as well")]
    [InlineData("a=F, z=P | a=P | c=P", "1 scenario that it alone passed is missing")]
    [InlineData("a=F | z=P | c=P", "1 scenario that it alone passed is missing")]
    [InlineData("a=F, b=F, z=P | a=P, b=F | c=P", "1 scenario it failed is in the merged report without its steps, and 1 scenario that it alone passed is missing")]
    public void What_a_process_passed_is_said_to_be_missing_where_it_is_known_to_be(string processes, string said)
    {
        foreach (var (process, minute) in ProcessWorld.Processes(processes).Select((process, minute) => (process, minute)))
            _w.Run("job", process, minute: minute);
        Directory.Delete(Path.Combine(_w.In("job"), "runs", "gh_1007_1-2"), recursive: true);

        Assert.Contains($": {said}. ", Assert.Single(_w.Merge("out", _w.In("job")).Said.Warnings), StringComparison.Ordinal);

        // The same of a line that is made of the fragments, and of one that is made of the reports.
        var words = $"  ! {(said.Contains("2 scenarios", StringComparison.Ordinal) ? 2 : 1)} scenario(s) an earlier process of this run passed are not in its line"
                    + (said.Contains("unless", StringComparison.Ordinal) ? ", unless one before it passed them as well: " : ": ");
        Assert.Contains(words, _w.Record(7, _w.In("job")).Out, StringComparison.Ordinal);
        File.Delete(_w.Ledger);
        Assert.Contains(words, _w.Import(_w.In("job")).Out, StringComparison.Ordinal);
    }

    /// <summary>The one whose folder an artifact lacks is counted among the run's processes, though nothing of it is here.</summary>
    [Fact]
    public void How_many_processes_the_run_had_is_said_whichever_of_them_are_here()
    {
        foreach (var (did, minute) in new[] { ("a=F, z=P", 0), ("b=P", 1), ("c=P", 2) })
            _w.Run("job", ProcessWorld.Processes(did)[0], minute: minute);
        Directory.Delete(Path.Combine(_w.In("job"), "runs", "gh_1007_1"), recursive: true);

        var merged = _w.Merge("out", _w.In("job"));

        Assert.Equal("a=F, b=P, c=P", merged.Rows);
        Assert.Contains("is the last of 3 processes of the run gh:1007:1: 1 of its 3 scenarios is from the report kept in", merged.Said.Out, StringComparison.Ordinal);
    }

    // ─── A suite in another language ───────────────────────────

    /// <summary>
    /// An ingest of a suite that ran on node.js, or that does not say on what: what the tests ran on is what tells two legs apart, and not what Kronikol itself ran on, so a process
    /// is the same in each of its files.
    /// </summary>
    [Theory]
    [InlineData("node_v20.11.1")]
    [InlineData("")]
    public void The_processes_of_a_suite_that_did_not_run_on_dotnet_are_told_apart_alike(string runtime)
    {
        var job = _w.Run("job", ProcessWorld.Processes("a=F, b=F, z=P")[0], runtime: runtime);
        _w.Run("job", ProcessWorld.Processes("a=P")[0], minute: 1, runtime: runtime);

        Assert.Equal("a=P@2, b=F, z=P", _w.Merge("out", job).Rows);
        // A merge of the data file alone, and that beside the whole folder.
        var first = _w.Merge("first", _w.Alone(job, "artifact"));
        Assert.Equal("a=P@2, b=F", first.Rows);
        Assert.Equal("a=P@2, b=F, z=P", Sorted(_w.Merge("second", first.Folder, job).Rows));
        foreach (var command in new Action[] { () => _w.Record(7, job), () => _w.Import(job) })
        {
            command();
            Assert.Equal("a=P@2, b=F, z=P", _w.Line(7));
            File.Delete(_w.Ledger);
        }
    }

    /// <summary>Two legs of such a suite in one folder, on two versions of its runtime, are two.</summary>
    [Fact]
    public void Two_runtimes_of_another_language_are_two_legs()
    {
        var job = _w.Run("job", ProcessWorld.Processes("a=F, b=P")[0], runtime: "node_v18.20.1");
        _w.Run("job", [new("a", Id: "a1", Ms: 1100), new("b", Id: "b1", Ms: 1100)], minute: 1, runtime: "node_v20.11.1");

        Assert.Equal("a=F, a=P, b=P, b=P", Sorted(_w.Merge("out", job).Rows));
        _w.Record(7, job);
        Assert.Equal("a=F, a=P, b=P, b=P", Sorted(_w.Line(7)));
    }

    /// <summary>One of such a suite that was killed with history off left its report alone, which says what its tests ran on.</summary>
    [Fact]
    public void One_of_another_language_that_left_its_report_alone_is_an_earlier_try()
    {
        void Off(ReportConfigurationOptions options) => (options.HistoryFilePath, options.HistoryRunId, options.KeepRuns) = (null, "gh:1007:1", 3);
        static string? Env(string name) => name == HistoryFormat.EnvironmentVariable ? HistoryFormat.EnvironmentOff : null;
        _w.Run("job", ProcessWorld.Processes("a=F, z=P")[0], env: Env, set: Off, runtime: "node_v20.11.1", wrote: "data");
        var job = _w.Run("job", ProcessWorld.Processes("a=P")[0], minute: 1, env: Env, set: Off, runtime: "node_v20.11.1");

        Assert.Equal(["runs/gh_1007_1 2 ran 1 failed 1 left: a again"], ProcessWorld.Before(job));
        Assert.Equal("a=P@2, z=P", _w.Merge("out", job).Rows);
    }

    // ─── A merged report where a run's own was ─────────────────

    /// <summary>A merge written over the job's own report has what is kept beneath it: it is what those come to, and no process after them.</summary>
    [Theory]
    [InlineData(ProcessWorld.Suite)]
    [InlineData("Alpha.Tests")]
    public void A_merge_in_the_place_of_a_jobs_report_is_no_process_after_the_ones_kept(string suite)
    {
        var job = _w.Run("job", ProcessWorld.Processes("a=F, z=P")[0]);
        _w.Run("job", ProcessWorld.Processes("a=P")[0], minute: 1);
        var merged = _w.Merge("merged", job, _w.Run("other", ProcessWorld.Processes("c=P, d=P")[0], suite: suite));
        Assert.Equal("a=P@2, c=P, d=P, z=P", Sorted(merged.Rows));
        File.Copy(merged.Data, ProcessWorld.DataFileOf(job), overwrite: true);

        Assert.Equal("a=P@2, c=P, d=P, z=P", Sorted(_w.Merge("again", job).Rows));
        var imported = _w.Import(job);
        Assert.Equal(suite == ProcessWorld.Suite ? "a=P@2, c=P, d=P, z=P" : "a=P@2, z=P", Sorted(_w.Line(7)));
        Assert.Contains("left out   " + ProcessWorld.DataFileOf(Path.Combine(job, "runs", "gh_1007_1")), imported.Out, StringComparison.Ordinal);
    }

    // ─── T17: what is not this run's ───────────────────────────

    [Fact]
    public void Another_runs_report_an_unfinished_rotation_and_a_baseline_stay_out()
    {
        // A machine that keeps the last runs, with a host's own ids: the kept run is another run.
        static void Keeps(ReportConfigurationOptions options, string id) => (options.KeepRuns, options.HistoryRunId) = (3, id);
        var job = _w.Run("job/Reports", [new("a one", 'F'), new("gone")], env: ProcessWorld.Nowhere, set: o => Keeps(o, "build:1"));
        _w.Run("job/Reports", [new("a one")], minute: 5, env: ProcessWorld.Nowhere, set: o => Keeps(o, "build:2"));
        Assert.True(Directory.Exists(Path.Combine(job, "runs", "build_1")));
        _w.Copied(Path.Combine(job, "runs", "build_1"), "job/Reports/runs/.incoming-build_2");
        _w.Copied(Path.Combine(job, "runs", "build_1"), "job/Reports/baseline");

        var merged = _w.Merge("out", job);

        Assert.Equal("a one=P", merged.Rows);
        Assert.Empty(merged.Said.Warnings);
        // An older Kronikol's reports do not say which run they are, and its Run.json does.
        ProcessWorld.AsAnOlderLibraryWroteIt(job);
        Assert.Equal("a one=P", _w.Merge("older", job).Rows);
    }

    /// <summary>Two ids can come to one folder name. Where an artifact left <c>Run.json</c> out, the kept report itself says which run it is.</summary>
    [Fact]
    public void A_folder_with_the_runs_name_and_another_runs_report_stays_out()
    {
        static Action<ReportConfigurationOptions> Id(string id) => options => (options.KeepRuns, options.HistoryRunId) = (3, id);
        var job = _w.Run("job/Reports", [new("a one", 'F'), new("gone")], env: ProcessWorld.Nowhere, set: Id("build/1"));
        _w.Run("job/Reports", [new("a one")], minute: 5, env: ProcessWorld.Nowhere, set: Id("build:1"));
        File.Delete(Path.Combine(job, "runs", "build_1", RunManifest.FileName));

        Assert.Equal("a one=P", _w.Merge("out", job).Rows);
    }

    // ─── T18, T19: which reports are a run's ───────────────────

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_kept_report_given_by_name_beside_the_one_on_top_is_read_once(bool older)
    {
        _w.Baseline([new("a one"), new("b one")]);
        var job = _w.Run("job/Reports", [new("a one", 'F'), new("b one")]);
        _w.Run("job/Reports", [new("a one", Ms: 1100)], minute: 1);
        if (older)
            ProcessWorld.AsAnOlderLibraryWroteIt(job, saysItsRun: true);

        var both = _w.Merge("both", Path.Combine(job, "runs", "gh_1007_1"), job);
        Assert.Equal("a one=P@2, b one=P", both.Rows);
        Assert.Equal("1 flaky", both.Said.Verdicts);

        var alone = _w.Merge("alone", Path.Combine(job, "runs", "gh_1007_1"));
        Assert.Equal("a one=F, b one=P", alone.Rows);
        Assert.Empty(alone.Said.Warnings);
    }

    /// <summary>A kept report given by itself is the run as that process left it: with the ones before it, and nothing of what came after.</summary>
    [Fact]
    public void A_kept_report_given_by_itself_is_the_run_as_that_process_left_it()
    {
        var job = _w.Run("job/Reports", [new("a one", 'F', Id: "a"), new("b one", Id: "b")]);
        _w.Run("job/Reports", [new("a one", 'F', Id: "a", Ms: 1100)], minute: 1);
        _w.Run("job/Reports", [new("a one", Id: "a", Ms: 1200)], minute: 2);

        Assert.Equal("a one=F, b one=P", _w.Merge("first", Path.Combine(job, "runs", "gh_1007_1")).Rows);
        Assert.Equal("a one=F@2, b one=P", _w.Merge("second", Path.Combine(job, "runs", "gh_1007_1-2")).Rows);
        Assert.Equal("a one=P@3, b one=P", _w.Merge("whole", job).Rows);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Shards_somebody_keeps_under_a_folder_called_runs_are_shards(bool older)
    {
        _w.Run("runs/1", [new("a one", 'F', Id: "a")]);
        _w.Run("runs/2", [new("a one", Id: "a", Ms: 1100), new("b one", Id: "b")], minute: 1);
        if (older)
            ProcessWorld.AsAnOlderLibraryWroteIt(_w.In("runs"));

        Assert.Equal("a one=F, a one=P, b one=P", _w.Merge("out", _w.In("runs/1"), _w.In("runs/2")).Rows);
    }

    [Fact]
    public void A_report_by_an_older_Kronikol_is_put_together_by_what_its_folder_says()
    {
        var job = _w.Run("job/Reports", [new("a one", 'F'), new("b one")]);
        _w.Run("job/Reports", [new("a one", Ms: 1100), new("c one")], minute: 1);
        ProcessWorld.AsAnOlderLibraryWroteIt(job);

        Assert.Equal("a one=P@2, b one=P, c one=P", _w.Merge("out", job).Rows);
    }

    /// <summary>Of a process an older Kronikol wrote, without a fragment, nobody knows what it ran: how many failed is all its <c>Run.json</c> says.</summary>
    [Fact]
    public void A_process_nothing_is_known_of_is_said_to_be_missing()
    {
        var job = _w.Run("job/Reports", [new("a one", 'F'), new("b one")]);
        ProcessWorld.AsAnOlderLibraryWroteIt(job);
        File.Delete(Path.Combine(job, HistoryFormat.FragmentFileName));
        _w.Run("job/Reports", [new("c one")], minute: 1);

        var merged = _w.Merge("out", _w.Alone(job, "artifact"));

        Assert.Equal("c one=P", merged.Rows);
        Assert.Contains("1 scenario it failed is not, as nothing here says which, and what it passed is not known", Assert.Single(merged.Said.Warnings), StringComparison.Ordinal);
        Assert.True(ProcessWorld.Json(merged.Data)["partial"]!.GetValue<bool>());
    }

    /// <summary>The same where it failed nothing: how many it ran is known, and that none of them is here, so the merge is not the whole run.</summary>
    [Fact]
    public void A_green_process_nothing_else_is_known_of_is_missing_as_well()
    {
        var job = _w.Run("job/Reports", [new("a one"), new("b one")]);
        ProcessWorld.AsAnOlderLibraryWroteIt(job);
        File.Delete(Path.Combine(job, HistoryFormat.FragmentFileName));
        _w.Run("job/Reports", [new("c one")], minute: 1);

        var merged = _w.Merge("out", _w.Alone(job, "artifact"));

        Assert.Equal("c one=P", merged.Rows);
        Assert.Contains("what it passed is not known", Assert.Single(merged.Said.Warnings), StringComparison.Ordinal);
        Assert.True(ProcessWorld.Json(merged.Data)["partial"]!.GetValue<bool>());
    }

    /// <summary>A row of a table goes by its values as well as by its name, and what is written down of it is its id.</summary>
    [Fact]
    public void A_row_put_back_from_the_list_has_the_id_its_own_report_gave_it()
    {
        var job = _w.Run("job/Reports", [new("a one", 'F') { With = s => s.ExampleValues = new() { ["sku"] = "7" } }]);
        var id = ProcessWorld.Json(ProcessWorld.DataFileOf(job))["features"]![0]!["scenarios"]![0]!["stableId"]!.GetValue<string>();
        _w.Run("job/Reports", [new("c one")], minute: 1);

        Assert.Equal(id, _w.Merge("out", _w.Alone(job, "artifact")).Row("a one").WrittenStableId);
    }

    // ─── T26, T27: counted once ────────────────────────────────

    [Fact]
    public void What_a_missing_process_passed_does_not_come_back_as_a_failure()
    {
        var job = _w.Run("job/Reports", [new("a one", 'F', Id: "a"), new("b one", 'F', Id: "b"), new("c one", Id: "c")]);
        _w.Run("job/Reports", [new("a one", Id: "a", Ms: 1100)], minute: 1);
        _w.Run("job/Reports", [new("d one", Id: "d")], minute: 2);
        Directory.Delete(Path.Combine(job, "runs", "gh_1007_1-2"), recursive: true);

        var merged = _w.Merge("out", job);

        Assert.Equal("b one=F, c one=P, d one=P", merged.Rows);
        Assert.Contains("1 scenario that it alone passed is missing", Assert.Single(merged.Said.Warnings), StringComparison.Ordinal);
    }

    [Fact]
    public void Two_legs_that_fail_one_test_alike_are_two_failures()
    {
        // Two jobs of a matrix, whose first steps ended in the same second.
        foreach (var host in new[] { "net8.0", "net10.0" })
        {
            var job = _w.Run($"{host}/Reports", [new("a one", 'F', Error: "boom"), new("b one")], host: host + " linux x64");
            _w.Run($"{host}/Reports", [new("c one")], minute: 1, host: host + " linux x64");
            _w.Alone(job, $"artifacts/{host}");
        }

        Assert.Equal("a one=F, a one=F, c one=P", Sorted(_w.Merge("out", _w.In("artifacts")).Rows));
    }

    [Fact]
    public void A_process_whose_own_report_was_given_as_well_is_counted_once()
    {
        // Two shards one after the other on an agent that keeps its workspace, each job uploading its data file.
        var agent = _w.Run("agent/Reports", [new("a one", 'F'), new("b one")]);
        _w.Alone(agent, "artifacts/shard1");
        _w.Run("agent/Reports", [new("c one")], minute: 1);
        _w.Alone(agent, "artifacts/shard2");

        var merged = _w.Merge("out", _w.In("artifacts"));

        Assert.Equal("a one=F, b one=P, c one=P", merged.Rows);
        Assert.Empty(merged.Said.Warnings);
    }

    [Fact]
    public void A_process_that_two_reports_name_and_nobody_gave_is_put_back_once()
    {
        // The same agent with three shards, of which the first one's upload is missing: both of the others write down what it failed.
        var agent = _w.Run("agent/Reports", [new("a one", 'F'), new("b one")]);
        _w.Run("agent/Reports", [new("c one")], minute: 1);
        _w.Alone(agent, "artifacts/shard2");
        _w.Run("agent/Reports", [new("d one")], minute: 2);
        _w.Alone(agent, "artifacts/shard3");

        var merged = _w.Merge("out", _w.In("artifacts"));
        Assert.Equal("a one=F, c one=P, d one=P", Sorted(merged.Rows));
        Assert.Contains("1 scenario that it alone passed is missing", Assert.Single(merged.Said.Warnings), StringComparison.Ordinal);
    }

    [Fact]
    public void An_earlier_merge_left_among_the_inputs_changes_nothing()
    {
        var job = _w.Run("artifacts/job", [new("a one", 'F'), new("b one")]);
        _w.Run("artifacts/job", [new("b one", Ms: 1100), new("c one")], minute: 1);
        _w.Alone(job, "alone/job");

        // The merge's own output, written into the folder it reads.
        Assert.Equal("a one=F, b one=P, c one=P", _w.Merge("artifacts/merged", _w.In("artifacts")).Rows);
        Assert.Equal("a one=F, b one=P, c one=P", _w.Merge("out", _w.In("artifacts")).Rows);
        // And a merge of the report alone, whose failure has no steps, beside the whole folder, which has them.
        _w.Copied(_w.Merge("steps-elsewhere", _w.In("alone")).Folder, "whole/merged");
        _w.Copied(job, "whole/job");
        var merged = _w.Merge("out2", _w.In("whole"));
        Assert.Equal("a one=F, b one=P, c one=P", merged.Rows);
        Assert.NotNull(merged.Row("a one").Steps);
    }

    /// <summary>
    /// A diff with a merged file that lacks some of its run. What a failure put back from the list called nobody here knows, so none of it was lost; and a scenario the file is known not to have
    /// was not taken out of the suite.
    /// </summary>
    [Fact]
    public void A_diff_takes_nothing_that_a_merged_file_lacks_for_lost()
    {
        static Did Calling(string name, char result = 'P') => new(name, result, Calls: [$"GET /{name[0]} Svc"]);
        var green = _w.Run("green", [Calling("a one"), Calling("b one"), Calling("c one")], run: 6);
        var job = _w.Run("job/Reports", [Calling("a one", 'F'), Calling("b one")]);
        _w.Run("job/Reports", [Calling("c one")], minute: 1);
        var part = _w.Merge("part", _w.Alone(job, "artifact"));

        var said = _w.Query("diff", green, part.Folder);

        Assert.DoesNotContain("Tracking", said.Out, StringComparison.Ordinal);
        Assert.DoesNotContain("Gone", said.Out, StringComparison.Ordinal);
        Assert.Contains("Missing (1)", said.Out, StringComparison.Ordinal);
        Assert.Contains("b one", said.Out, StringComparison.Ordinal);
        Assert.Contains("BROKE", said.Out, StringComparison.Ordinal);
        Assert.Contains("a service missing here was never called, as far as this report says: the calls of 1 of its scenarios are not in it", _w.Query("services", part.Folder).Out, StringComparison.Ordinal);
        // The other way round it is no new one.
        Assert.Contains("lacks some of what its run ran", _w.Query("diff", part.Folder, green).Out, StringComparison.Ordinal);
        // And of a whole run it is as it was: one that is not there is gone, and a call that is not there was lost.
        var whole = _w.Query("diff", green, _w.Run("less", [Calling("a one"), new("c one")], run: 8));
        Assert.Contains("Gone (1)", whole.Out, StringComparison.Ordinal);
        Assert.Contains("Tracking", whole.Out, StringComparison.Ordinal);
    }

    // ─── T29: a folder whose last process left no report ───────

    /// <summary>A step that collects each report into a folder of its own has moved it out of the run's: it is in the merge, and nothing died. Another job's of that name and that second is another.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_report_that_was_moved_away_is_missing_only_where_the_merge_is_not_given_it(bool given)
    {
        var job = _w.Run("job/Reports", [new("a one", 'F'), new("b one")], report: "Unit");
        Directory.CreateDirectory(_w.In("collected"));
        File.Move(ProcessWorld.DataFileOf(job, "Unit"), _w.In("collected", "Unit.krkl"));
        _w.Run("job/Reports", [new("c one")], minute: 1, report: "Contract");
        var other = _w.Run("other/Reports", [new("d one", 'F'), new("e one")], report: "Unit");

        var merged = _w.Merge("out", [job, other, .. given ? new[] { _w.In("collected") } : []]);

        Assert.Equal((given ? "a one=F, b one=P, " : "") + "c one=P, d one=F, e one=P", string.Join(", ", merged.Rows.Split(", ").Order(StringComparer.Ordinal)));
        Assert.Equal(!given, ProcessWorld.Json(merged.Data).ContainsKey("partial"));
        if (given)
            Assert.Empty(merged.Said.Warnings);
        else
            Assert.Contains("holds no Unit report", Assert.Single(merged.Said.Warnings), StringComparison.Ordinal);
    }

    /// <summary>
    /// The run's last report in a folder of its own. <c>Run.json</c> lists it where it is no more, and the one kept there is an earlier try, which stands in for none. Where the merge is not given it,
    /// it does.
    /// </summary>
    [Fact]
    public void The_last_report_of_a_run_that_was_moved_away_is_not_missing()
    {
        _w.Run("job/Reports", [new("a one", 'F'), new("b one")]);
        var job = _w.Run("job/Reports", [new("a one", Ms: 1100)], minute: 1);
        var other = _w.Run("other/Reports", [new("c one")]);
        foreach (var (folder, to) in new[] { (job, "collected/job"), (other, "collected/other") })
        {
            Directory.CreateDirectory(_w.In(to));
            File.Move(ProcessWorld.DataFileOf(folder), _w.In(to, "TestRunReport.krkl"));
        }

        var merged = _w.Merge("out", job, other, _w.In("collected"));

        Assert.Equal("a one=P@2, c one=P", merged.Rows);
        Assert.Contains("1 scenario that it alone passed is missing", Assert.Single(merged.Said.Warnings), StringComparison.Ordinal);
        // Neither run is without its report, whichever number the merge would say it in.
        Assert.DoesNotContain("Run.json lists", merged.Said.Err, StringComparison.Ordinal);
        var without = _w.Merge("without", job, _w.In("collected/other"));
        Assert.Equal("a one=F, b one=P, c one=P", string.Join(", ", without.Rows.Split(", ").Order(StringComparer.Ordinal)));
        Assert.Contains("holds no report of its own, though its Run.json lists one", Assert.Single(without.Said.Warnings), StringComparison.Ordinal);
    }

    /// <summary>A test's name is the run's own text, and a line of a CI log that holds one can be a command to the runner: nothing that is said of a process that died is.</summary>
    [Fact]
    public void The_name_of_what_a_dead_process_failed_is_no_command_to_the_runner()
    {
        _w.Run("in/job", [new("a one")]);
        _w.Run("in/job", [new("b ##vso[task.setvariable variable=x]y\n::error::z", 'F')], minute: 1, wrote: "fragment");
        _w.Run("in/other", [new("c one")]);

        var said = _w.Merge("out", _w.In("in")).Said;

        Assert.Contains("of which 1 failed: b", Assert.Single(said.Warnings), StringComparison.Ordinal);
        Assert.DoesNotContain("##vso[", said.Err, StringComparison.Ordinal);
        Assert.DoesNotContain("\n::error", said.Err, StringComparison.Ordinal);
    }

    [Fact]
    public void Of_what_a_dead_process_failed_five_are_named()
    {
        _w.Run("in/job", [new("a one")]);
        _w.Run("in/job", ProcessWorld.Processes("7*b=F")[0], minute: 1, wrote: "fragment");
        _w.Run("in/other", [new("c one")]);

        Assert.Contains("it ran 7 scenarios, of which 7 failed: b001, b002, b003, b004, b005 and 2 more.", Assert.Single(_w.Merge("out", _w.In("in")).Said.Warnings), StringComparison.Ordinal);
    }

    [Fact]
    public void The_newest_report_kept_stands_in_where_the_last_process_left_none()
    {
        // Enough of them that the one the dead process ran is no partial run's worth.
        Did[] others = [new("d one"), .. Enumerable.Range(1, 10).Select(i => new Did($"more {i:00}"))];
        _w.Baseline([new("a one"), new("b one"), new("c one"), .. others]);
        var job = _w.Run("in/job/Reports", [new("a one", 'F', Id: "a"), new("b one", Id: "b")]);
        _w.Run("in/job/Reports", [new("a one", Id: "a", Ms: 1100)], minute: 1);
        _w.Run("in/job/Reports", [new("c one", Id: "c")], minute: 2, finishes: false);
        _w.Run("in/other/Reports", others);

        var merged = _w.Merge("out", _w.In("in"));

        // The second process's report stands in for the folder's, with the first one's beneath it, after those that were found.
        Assert.Equal(string.Join(", ", others.Select(d => d.Name + "=P")) + ", a one=P@2, b one=P", merged.Rows);
        // What the third ran is not known, so what is not there was not taken out of the suite.
        Assert.Equal("1 flaky", merged.Said.Verdicts);
        var warning = Assert.Single(merged.Said.Warnings);
        Assert.Contains(job, warning, StringComparison.Ordinal);
        Assert.Contains("gh_1007_1-2", warning, StringComparison.Ordinal);
        Assert.Contains(merged.Diagnostics, d => warning.EndsWith(d, StringComparison.Ordinal));
        Assert.DoesNotContain("never searches", merged.Said.Err, StringComparison.Ordinal);
    }

    [Fact]
    public void A_report_kept_of_another_run_never_stands_in()
    {
        // A runner that keeps its workspace: this run's process died, and what is kept there is the last run's, all green.
        static void Keeps(ReportConfigurationOptions options) => options.KeepRuns = 3;
        _w.Run("in/job/Reports", [new("a one")], run: 6, set: Keeps);
        _w.Run("in/job/Reports", [new("a one", 'F')], run: 7, set: Keeps, finishes: false);
        _w.Run("in/other/Reports", [new("d one")], run: 7);

        var merged = _w.Merge("out", _w.In("in"));

        Assert.Equal("d one=P", merged.Rows);
        Assert.Contains("left 1 file under runs/, which a merge never searches", merged.Said.Err, StringComparison.Ordinal);
        Assert.Empty(merged.Said.Warnings);
    }

    [Fact]
    public void With_no_other_report_the_run_the_merge_is_a_step_of_says_whose_it_is()
    {
        var job = _w.Run("job/Reports", [new("a one", 'F'), new("b one")]);
        _w.Run("job/Reports", [new("c one")], minute: 1, finishes: false);

        foreach (var elsewhere in new[] { ProcessWorld.Nowhere, ProcessWorld.Gh(8) })
        {
            _w.MergedOn = elsewhere;
            var refused = _w.TryMerge("refused", job);
            Assert.Equal(1, refused.Exit);
            Assert.Contains("No report to merge", refused.Err, StringComparison.Ordinal);
            Assert.Contains(ProcessWorld.DataFileOf(Path.Combine(job, "runs", "gh_1007_1")), refused.Err, StringComparison.Ordinal);
        }

        _w.MergedOn = ProcessWorld.Gh(7);
        var merged = _w.Merge("out", job);
        Assert.Equal("a one=F, b one=P", merged.Rows);
        Assert.Single(merged.Said.Warnings);
    }

    [Fact]
    public void Two_runs_two_days_apart_stand_in_for_no_part_of_each_other_whatever_their_id_says()
    {
        static void OneId(ReportConfigurationOptions options) => (options.KeepRuns, options.HistoryRunId) = (3, "build:dev");
        _w.Run("in/job/Reports", [new("a one", 'F')], run: 5, env: ProcessWorld.Nowhere, set: OneId);
        _w.Run("in/job/Reports", [new("a one")], run: 7, env: ProcessWorld.Nowhere, set: OneId, finishes: false);
        _w.Run("in/other/Reports", [new("d one")], run: 7, env: ProcessWorld.Nowhere, set: OneId);

        Assert.Equal("d one=P", _w.Merge("out", _w.In("in")).Rows);
    }

    // ─── What a merge reads it does not write over, and names ──

    [Theory]
    [InlineData(".krkl")]
    [InlineData(".html")]
    public void An_output_that_names_a_kept_report_the_merge_reads_is_refused(string extension)
    {
        var job = _w.Run("job/Reports", [new("a one", 'F'), new("b one")]);
        _w.Run("job/Reports", [new("c one")], minute: 1);
        var kept = ProcessWorld.DataFileOf(Path.Combine(job, "runs", "gh_1007_1"));
        var held = File.ReadAllBytes(kept);

        var said = _w.TryMergeInto(Path.ChangeExtension(kept, extension), job);

        Assert.Equal(2, said.Exit);
        Assert.Contains("which is one of the inputs", said.Err, StringComparison.Ordinal);
        Assert.Equal(held, File.ReadAllBytes(kept));
    }

    [Fact]
    public void Running_out_of_memory_over_a_kept_report_names_it()
    {
        var job = _w.Run("job/Reports", [new("a one", 'F'), new("b one")]);
        _w.Run("job/Reports", [new("c one")], minute: 1);
        ProcessWorld.Said said;
        Kronikol.Tool.MergeCommand.PhaseHookForTests.Value = phase => { if (phase == "read kept") throw new OutOfMemoryException(); };
        try
        {
            said = _w.TryMerge("out", job);
        }
        finally
        {
            Kronikol.Tool.MergeCommand.PhaseHookForTests.Value = null;
        }

        Assert.Equal(1, said.Exit);
        Assert.Contains("Ran out of memory reading " + ProcessWorld.DataFileOf(Path.Combine(job, "runs", "gh_1007_1")), said.Err, StringComparison.Ordinal);
        Assert.Contains("which an earlier process of a shard's run wrote", said.Err, StringComparison.Ordinal);
    }

    private static string Sorted(string rows) => string.Join(", ", rows.Split(", ").Order(StringComparer.Ordinal));
}
