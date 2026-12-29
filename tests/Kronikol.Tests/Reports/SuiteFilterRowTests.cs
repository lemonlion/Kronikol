using System.Net;
using System.Text.RegularExpressions;
using Kronikol.Reports;

namespace Kronikol.Tests.Reports;

/// <summary>
/// A merged report of several test projects can be filtered by project (#152, plans/MERGED_SUITES_PLAN.md 6): its filter box has a row of
/// chips, one a project, its Sort puts each project's features together, and its words on how to write a query name <c>suite:</c>. A
/// report of one project has none of it. What a click does is held by <c>SuiteFilterTests</c> among the end-to-end tests.
/// </summary>
public class SuiteFilterRowTests
{
    private static readonly DateTime Start = new(2026, 12, 1, 9, 0, 0, DateTimeKind.Utc);

    private static Feature Of(string? suite, string name, int scenarios) => new()
    {
        DisplayName = name, Suite = suite,
        Scenarios = [.. Enumerable.Range(1, scenarios).Select(i => new Scenario { Id = $"{suite}-{name}-{i}", DisplayName = $"Test {i}", Result = ExecutionResult.Passed, Duration = TimeSpan.FromMilliseconds(10), IsHappyPath = i == 1 })]
    };

    private static string Page(string fileName, params Feature[] features) => ReportHtml.Read(ReportGenerator.GenerateHtmlReport([], features, Start, Start.AddMinutes(1), null, fileName, "Test", true,
        diagramFormat: DiagramFormat.PlantUml, plantUmlRendering: PlantUmlRendering.BrowserJs));

    private static string Several() => Page("SuiteFilterRowSeveral.html", Of(null, "Messages", 1), Of("Payments <b> & Co", "Messages", 2), Of("Orders.Tests", "Messages", 3), Of("Orders.Tests", "Receipts", 1));

    private static string One() => Page("SuiteFilterRowOne.html", Of(null, "Messages", 1), Of(null, "Receipts", 2));

    [Fact]
    public void The_filter_box_has_a_chip_a_project_with_its_number_of_tests()
    {
        var html = Several();
        var row = Regex.Match(html, "<div class=\"suite-filters\">.*?</div>", RegexOptions.Singleline).Value;
        // An assembly's name is one long word, and two that begin alike differ at their ends: it may go on after a dot.
        Assert.Contains(">Orders.<wbr>Tests</button>", row, StringComparison.Ordinal);
        row = row.Replace("<wbr>", "", StringComparison.Ordinal);

        Assert.Equal(["Orders.Tests|Orders.Tests|4", "Payments <b> & Co|Payments <b> & Co|2", "__none__ for none|No suite|1"],
            Regex.Matches(row, "<button type=\"button\" class=\"suite-toggle(?: suite-none)?\" data-suite=\"([^\"]*\"(?: data-none=\"1\")?) data-scenarios=\"(\\d+)\" aria-pressed=\"false\" title=\"[^\"]*\">([^<]*)</button>")
                .Select(m => $"{WebUtility.HtmlDecode(m.Groups[1].Value.Replace("\" data-none=\"1\"", " for none", StringComparison.Ordinal).TrimEnd('"'))}|{WebUtility.HtmlDecode(m.Groups[3].Value)}|{m.Groups[2].Value}"));
        Assert.Contains("title=\"4 scenarios. Click: only these, with those of any other suite that is on. Click again: off.\"", row, StringComparison.Ordinal);
        Assert.Contains("title=\"Clear the suite filters\"", row, StringComparison.Ordinal);
        // A test is of one project: no ANY / ALL, and no third state.
        Assert.DoesNotContain("mode-toggle", row, StringComparison.Ordinal);
        Assert.DoesNotContain("ways-toggle", row, StringComparison.Ordinal);
        // After Happy paths and before Tags, the order Clear All says them in.
        Assert.True(html.IndexOf("class=\"happy-filters\"", StringComparison.Ordinal) < html.IndexOf("class=\"suite-filters\"", StringComparison.Ordinal));
        Assert.True(html.IndexOf("class=\"suite-filters\"", StringComparison.Ordinal) < html.IndexOf("class=\"tag-filters\"", StringComparison.Ordinal));
        Assert.Contains("title=\"Clear every filter: the filter text with its tag:, status:, feature:, suite:, dep:, duration: and is: terms, and the statuses, duration, happy paths, suites and tags", html, StringComparison.Ordinal);
    }

    [Fact]
    public void The_page_says_how_to_ask_for_a_project()
    {
        var html = Several();

        Assert.Contains("<option value=\"suite\">Suite A–Z</option>", html, StringComparison.Ordinal);
        // The search's tips and the filter's.
        Assert.Equal(2, Regex.Matches(html, "<tr><td><code>suite:name</code></td>").Count);
        Assert.Equal(2, Regex.Matches(html, "<code>feature:</code>, <code>suite:</code>, <code>dep:</code>, <code>duration:</code> and <code>is:</code> always narrow").Count);
        Assert.Contains("tag:, status:, feature:, suite:, dep:, duration: or is:happy to narrow them", html, StringComparison.Ordinal);
        Assert.Contains("tag:, status:, feature:, suite:, dep:, duration: and is:happy narrow by tag, status, feature, suite, dependency, time and happy path", html, StringComparison.Ordinal);
    }

    [Fact]
    public void A_report_of_one_project_has_none_of_it()
    {
        var html = One();

        Assert.DoesNotContain("class=\"suite-filters\"", html, StringComparison.Ordinal);
        Assert.DoesNotContain("class=\"suite-toggle", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<option value=\"suite\">", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<code>suite:", html, StringComparison.Ordinal);
        Assert.DoesNotContain("feature:, suite:", html, StringComparison.Ordinal);
        Assert.Contains("and the statuses, duration, happy paths and tags", html, StringComparison.Ordinal);
    }
}
