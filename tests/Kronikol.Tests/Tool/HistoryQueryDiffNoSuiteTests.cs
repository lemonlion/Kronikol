using Kronikol.Query;
using Kronikol.Reports;

namespace Kronikol.Tests.Tool;

/// <summary>
/// <c>query diff</c> of a report that names no suite and one that does (#194, plans/SUITE_OF_A_RUN_PLAN.md 5.4): written before and after the
/// release that finds the project's suite. It refused the pair, exit 2, so a baseline kept from the release before was no baseline.
/// </summary>
public class HistoryQueryDiffNoSuiteTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("kronikol-diff-no-suite").FullName;

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private const string Suite = "Orders.Tests";

    private static string Scenario(string? suite, string name, string result, string extra = "", string? outline = null, Dictionary<string, string>? values = null, string? keyName = null,
        string feature = "Orders", string calls = "") =>
        $$"""{"id":"{{name}}","name":"{{name}}","result":"{{result}}","durationSeconds":0.1,"stableId":"{{ScenarioStableId.Compute(suite, feature, keyName ?? name, outline, values)}}"{{extra}},"steps":[],"httpInteractions":[{{calls}}]}""";

    private static string Call(string body) =>
        $$"""{"index":0,"type":"Request","method":"POST","uri":"http://orders/orders","serviceName":"Orders","callerName":"Tests","content":"{{body}}","headers":[]}""";

    /// <summary>One scenario of every kind an id is computed from: a plain one, an outline row keyed by its outline, one whose id keys on another name, with another outline and values, and one of a feature whose ids do.</summary>
    private string Report(string file, string? suite, string first = "Passed", string more = "", string body = "one", string? says = null)
    {
        var rows = new Dictionary<string, string> { ["size"] = "2" };
        var were = new Dictionary<string, string> { ["n"] = "1" };
        var path = Path.Combine(_dir, file);
        File.WriteAllText(path, $$"""
            {"kronikolVersion":"5.38.0","formatVersion":1,"suite":{{(suite is null ? "null" : $"\"{says ?? suite}\"")}},"startTime":"2026-12-27T10:00:00Z","endTime":"2026-12-27T10:01:00Z","features":[
            {"name":"Orders","scenarios":[
            {{Scenario(suite, "Pays by card", first, calls: Call(body))}},
            {{Scenario(suite, "Packs 2", "Passed", ""","outlineId":"Packs <size>","keyedByOutline":true,"exampleValues":{"size":"2"}""", "Packs <size>", rows, "Packs <size>")}},
            {{Scenario(suite, "Ships 2", "Passed", ""","outlineId":"Ships","exampleValues":{"size":"2"}""", "Ships", rows)}},
            {{Scenario(suite, "PDFs are kept", "Passed", ""","stableIdName":"Pdfs are kept","outlineId":"PDFs","exampleValues":{"size":"2"}""", null, null, "Pdfs are kept")}},
            {{Scenario(suite, "Sends 1 SMS", "Passed", ""","stableIdName":"Sends 1 sms","outlineId":"Sends SMS","stableIdOutlineId":"Sends sms","exampleValues":{"count":"1"},"stableIdExampleValues":{"n":"1"}""", "Sends sms", were, "Sends 1 sms")}}{{more}}
            ]},
            {"name":"Orders API","stableIdName":"Orders Api","scenarios":[
            {{Scenario(suite, "Answers", "Passed", feature: "Orders Api")}}
            ]}]}
            """);
        return path;
    }

    private static (int Exit, string Out, string Error) Diff(params string[] args)
    {
        var (@out, error) = (new StringWriter(), new StringWriter());
        return (QueryCommand.Run(["diff", .. args], @out, error), @out.ToString(), error.ToString());
    }

    [Theory]
    [InlineData(null, Suite, "old")]
    [InlineData(Suite, null, "new")]
    public void A_report_without_a_suite_is_compared_with_one_that_has_it(string? old, string? now, string side)
    {
        var (exit, text, error) = Diff(Report("old.json", old), Report("new.json", now, "Failed"));

        Assert.Equal((0, ""), (exit, error));
        Assert.Contains($"! the {side} report names no suite, so the scenarios of {Suite} are matched by the ids they would have without it", text, StringComparison.Ordinal);
        Assert.Contains("Pays by card", text, StringComparison.Ordinal);
        Assert.Contains("Broken (1)", text, StringComparison.Ordinal);
        // Whatever an id is computed from, it is found again: nothing else is new, gone or changed.
        foreach (var same in new[] { "Packs 2", "Ships 2", "PDFs are kept", "Sends 1 SMS", "Answers" })
            Assert.DoesNotContain(same, text, StringComparison.Ordinal);
    }

    /// <summary>A merge of several projects, each feature with its suite where it has one.</summary>
    private string Merged(string file, params (string? Suite, string Feature, (string Name, string Result)[] Tests)[] projects)
    {
        var path = Path.Combine(_dir, file);
        File.WriteAllText(path, $$"""
            {"kronikolVersion":"5.40.1","formatVersion":1,"suite":null,"startTime":"2026-12-27T10:00:00Z","endTime":"2026-12-27T10:01:00Z","features":[
            {{string.Join(",", projects.Select(project => $$"""{"name":"{{project.Feature}}"{{(project.Suite is null ? "" : $",\"suite\":\"{project.Suite}\"")}},"scenarios":[{{string.Join(",", project.Tests.Select(test => Scenario(project.Suite, test.Name, test.Result, feature: project.Feature)))}}]}"""))}}
            ]}
            """);
        return path;
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void A_merge_from_before_is_compared_with_one_that_names_its_projects(bool orders, bool payments)
    {
        // Neither has a suite of its own to go by, so the ids without one were never tried: exit 2, or every test of the upgraded project gone and new.
        (string, string)[] passed = [("Pays", "Passed"), ("Packs", "Passed"), ("Ships", "Passed")], broke = [("Pays", "Failed"), ("Packs", "Passed"), ("Ships", "Passed")];
        (string, string)[] refunds = [("Refunds", "Passed"), ("Charges", "Passed")], refundsBroke = [("Refunds", "Failed"), ("Charges", "Passed")];
        var before = Merged("old.json", (null, "Orders", passed), (null, "Payments", refunds));
        var after = Merged("new.json", (orders ? Suite : null, "Orders", broke), (payments ? "Payments.Tests" : null, "Payments", refundsBroke), ("Billing.Tests", "Billing", [("Bills", "Passed")]));

        var (exit, text, error) = Diff(before, after);

        Assert.Equal((0, ""), (exit, error));
        Assert.Contains("Broken (2)", text, StringComparison.Ordinal);
        Assert.Contains("New (1)", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Gone", text, StringComparison.Ordinal);
        Assert.Contains($"the scenarios of {string.Join(" and ", new[] { orders ? Suite : null, payments ? "Payments.Tests" : null }.OfType<string>())} are matched by the ids they would have without it", text, StringComparison.Ordinal);
        Assert.Contains("1 suite of the new report is not in the old one, so its scenarios read as new: Billing.Tests (1)", text, StringComparison.Ordinal);
        // And the other way round.
        Assert.Contains("Fixed (2)", Diff(after, before).Out, StringComparison.Ordinal);
    }

    [Fact]
    public void Two_reports_that_both_name_the_suite_or_both_do_not_say_nothing_of_it()
    {
        Assert.DoesNotContain("names no suite", Diff(Report("old.json", Suite), Report("new.json", Suite, "Failed")).Out, StringComparison.Ordinal);
        Assert.DoesNotContain("names no suite", Diff(Report("old.json", null), Report("new.json", null, "Failed")).Out, StringComparison.Ordinal);
        Assert.Equal(2, Diff(Report("old.json", "Another.Tests"), Report("new.json", Suite)).Exit);
    }

    [Theory]
    [InlineData(null, Suite)]
    [InlineData(Suite, null)]
    public void One_calls_body_is_compared_across_the_two_as_the_runs_are(string? old, string? now)
    {
        var (exit, text, error) = Diff(Report("old.json", old), Report("new.json", now, body: "two"), "--body", "s0/i0");

        Assert.Equal((0, ""), (exit, error));
        Assert.Contains("names no suite", text, StringComparison.Ordinal);
        Assert.Contains("- one", text, StringComparison.Ordinal);
        Assert.Contains("+ two", text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_scenario_that_only_one_of_them_has_is_refused_by_its_own_id()
    {
        var extra = "," + Scenario(null, "Pays by post", "Passed", calls: Call("one"));

        var (exit, _, error) = Diff(Report("old.json", null, more: extra), Report("new.json", Suite), "--body", "s5/i0");

        Assert.Equal(2, exit);
        Assert.Contains($"with stableId sid:{ScenarioStableId.Compute(null, "Orders", "Pays by post")} (Pays by post)", error, StringComparison.Ordinal);
    }

    [Fact]
    public void A_scenario_whose_id_cannot_be_computed_again_is_the_only_one_that_is_paired_with_none()
    {
        // The old report has a test of its name. Whether that is the same test is what its id would have said.
        const string Unknown = """,{"id":"x","name":"Pays by post","result":"Passed","durationSeconds":0.1,"stableId":"0123456789abcdef","steps":[],"httpInteractions":[]}""";
        var known = "," + Scenario(null, "Pays by post", "Passed");

        var (exit, text, error) = Diff(Report("old.json", null, more: known), Report("new.json", Suite, "Failed", more: Unknown));

        Assert.Equal((0, ""), (exit, error));
        Assert.Contains("Broken (1)", text, StringComparison.Ordinal);
        Assert.Contains("New (1)", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Another_projects_report_with_a_test_of_the_same_name_is_refused_as_before()
    {
        // One of its six scenarios is the other's by name and feature: that is two projects, not one before and after.
        var path = Path.Combine(_dir, "other.json");
        File.WriteAllText(path, $$"""
            {"kronikolVersion":"5.35.2","formatVersion":1,"suite":null,"startTime":"2026-12-27T10:00:00Z","endTime":"2026-12-27T10:01:00Z","features":[{"name":"Orders","scenarios":[
            {{string.Join(",", new[] { "Pays by card", "A", "B", "C", "D", "E" }.Select(name => Scenario(null, name, "Passed")))}}
            ]}]}
            """);

        var (exit, _, error) = Diff(path, Report("new.json", Suite));

        Assert.Equal(2, exit);
        Assert.Contains("The ids were computed under different suites", error, StringComparison.Ordinal);
    }
}
