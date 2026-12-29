using System.Collections.Concurrent;
using System.Net;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;
using Kronikol.Reports;
using Kronikol.Reports.Merge;
using Kronikol.Tracking;

namespace Kronikol.Tests.Reports;

/// <summary>
/// A row of a parameterised test says that it made no calls where a plain scenario would (#299). A plain scenario was asked whether it made a call, and a row whether
/// it had a diagram, and only in a table where some row had one: a theory of a validator, whose rows call nothing, said nothing at all, and a reader could not tell
/// rows whose calls were lost from rows that made none.
/// </summary>
public class RowsThatCalledNothingTests
{
    private const string Notes = "@startuml\nhnote across <<assertionNote>> #lightgreen\na is refused\nend note\n@enduml";
    private const string Arrow = "@startuml\ncaller -> orders: GET: /orders\norders --> caller: 200 OK\n@enduml";

    /// <summary>What a row did and what is drawn of it: a call and its arrow, a call that is not drawn at all or beside notes alone, notes and no call, nothing.</summary>
    public static readonly Dictionary<string, (bool Called, string? Diagram)> Kinds = new()
    {
        ["called"] = (true, Arrow), ["called, not drawn"] = (true, null), ["called, notes drawn"] = (true, Notes), ["notes"] = (false, Notes), ["nothing"] = (false, null)
    };

    public static TheoryData<string, string> Pairs => new(Kinds.Keys.SelectMany(one => Kinds.Keys.Select(other => (one, other))));

    /// <summary>Whatever the other row did, a row says what a scenario of its own, with the same calls and the same diagram, says.</summary>
    [Theory, MemberData(nameof(Pairs))]
    public void A_row_says_what_a_plain_scenario_says(string one, string other)
    {
        var page = Page([one, other], rows: true);

        Assert.Equal([PlainSays(one), PlainSays(other)], [Said(page, 0), Said(page, 1)]);
        // The first row is the chosen one as the page opens, before any row is clicked.
        Assert.Equal(PlainSays(one), page.QuerySelectorAll("[data-no-interactions]").Count(line => !line.Ancestors<IElement>().Any(e => e.GetAttribute("style") == "display:none")));
    }

    /// <summary>The oracle of the fact above, so that it is not the page's word alone.</summary>
    [Fact]
    public void A_plain_scenario_says_it_once_where_it_made_no_call()
    {
        Assert.Equal(["called: 0", "called, not drawn: 0", "called, notes drawn: 0", "notes: 1", "nothing: 1"], Kinds.Keys.Select(kind => $"{kind}: {PlainSays(kind)}"));
    }

    /// <summary>A row that called nothing in its test's own process may still have a flow of spans, which shows what it did, as for a plain scenario.</summary>
    [Fact]
    public void A_table_of_flows_alone_says_nothing_of_the_rows_that_have_one()
    {
        var page = Page(["nothing", "nothing"], rows: true, flows: [true, false]);

        Assert.Equal([0, 1], [Said(page, 0), Said(page, 1)]);
        Assert.Equal(0, Page(["nothing"], rows: false, flows: [true]).QuerySelectorAll("[data-no-interactions]").Length);
    }

    /// <summary>With the option off nothing says it, and the page has no more elements than it had.</summary>
    [Fact]
    public void Nothing_is_said_where_the_option_is_off()
    {
        var page = Page(["nothing", "notes", "called"], rows: true, marker: false);

        Assert.Empty(page.QuerySelectorAll("[data-no-interactions]"));
        Assert.Empty(Page(["nothing", "nothing"], rows: true, marker: false).QuerySelectorAll("[id*='-diagram-']"));
    }

    /// <summary>A row's attachments and what its scenario is about are shown whether or not any row has steps: on a theory of rows that all passed they were left out.</summary>
    [Theory]
    [InlineData("a-screenshot.txt")]
    [InlineData("What the row is about")]
    public void A_rows_attachments_and_description_need_no_steps(string shown)
    {
        var page = Page(["called", "called"], rows: true, change: rows =>
        {
            if (shown.EndsWith(".txt", StringComparison.Ordinal))
                rows[1].Attachments = [new FileAttachment(shown, "attachments/" + shown)];
            else
                rows[1].Description = shown;
        });

        Assert.DoesNotContain(shown, Shown(page, 0), StringComparison.Ordinal);
        Assert.Contains(shown, Shown(page, 1), StringComparison.Ordinal);
    }

    // ─── Helpers ───────────────────────────────────────────────

    private static readonly ConcurrentDictionary<string, int> Plain = new();

    private static int PlainSays(string kind) => Plain.GetOrAdd(kind, _ => Page([kind], rows: false).QuerySelectorAll("[data-no-interactions]").Length);

    /// <summary>How often the page says it while that row is the chosen one.</summary>
    private static int Said(IDocument page, int row) => page.QuerySelectorAll("[data-no-interactions]").Count(line => IsShown(line, row));

    private static string Shown(IDocument page, int row) =>
        string.Join("\n", page.QuerySelectorAll("details.scenario-parameterized *").Where(e => e.ChildElementCount == 0 && IsShown(e, row)).Select(e => e.TextContent));

    /// <summary>What selectRow leaves of the elements that belong to a row, <c>prefix-detail-1</c>, <c>prefix-diagram-1</c> and so on: the chosen row's.</summary>
    private static bool IsShown(IElement element, int row)
    {
        for (var e = element; e is not null; e = e.ParentElement)
            if (e.Id is { } id && System.Text.RegularExpressions.Regex.Match(id, @"^pgrp\d+-(?:detail|diagram|activity|flame)-(\d+)$") is { Success: true } own && int.Parse(own.Groups[1].Value) != row)
                return false;
        return true;
    }

    private static IDocument Page(string[] kinds, bool rows, bool marker = true, bool[]? flows = null, Action<Scenario[]>? change = null)
    {
        var at = new DateTimeOffset(2026, 12, 29, 10, 0, 0, TimeSpan.Zero);
        var scenarios = kinds.Select((_, i) => new Scenario
        {
            Id = "row-" + i, DisplayName = rows ? $"Validates(input: {i})" : "Validates", OutlineId = rows ? "Validates" : null, ExampleValues = rows ? new() { ["input"] = i.ToString() } : null, Result = ExecutionResult.Passed
        }).ToArray();
        change?.Invoke(scenarios);
        var logs = kinds.SelectMany((kind, i) =>
        {
            if (!Kinds[kind].Called)
                return Array.Empty<RequestResponseLog>();
            var request = new RequestResponseLog("Validates", "row-" + i, HttpMethod.Get, null, new Uri("http://orders/orders"), [], "Orders", "Caller", RequestResponseType.Request, Guid.NewGuid(), Guid.NewGuid(), false) { Timestamp = at };
            return [request, request with { Type = RequestResponseType.Response, StatusCode = HttpStatusCode.OK, Timestamp = at.AddMilliseconds(5) }];
        }).ToArray();
        var diagrams = kinds.Select((kind, i) => (Kinds[kind].Diagram, Id: "row-" + i)).Where(d => d.Diagram is not null).Select(d => new DefaultDiagramsFetcher.DiagramAsCode(d.Id, "", d.Diagram!)).ToArray();
        var path = ReportGenerator.GenerateHtmlReport(diagrams, [new Feature { DisplayName = "Orders", Scenarios = scenarios }], at.UtcDateTime, at.UtcDateTime.AddSeconds(1), null, $"RowsThatCalledNothing_{Guid.NewGuid():N}.html", "Test", true,
            trackedLogs: logs, showNoInteractionsMarker: marker,
            precomputedWholeTestContent: flows is null ? null : flows.Select((flow, i) => (flow, i)).Where(f => f.flow).ToDictionary(f => "row-" + f.i, f => new WholeTestFlowFragment("<div class=\"iflow\">a flow</div>", "", 1)));
        return new HtmlParser().ParseDocument(HtmlReportFile.ReadPlain(path));
    }
}
