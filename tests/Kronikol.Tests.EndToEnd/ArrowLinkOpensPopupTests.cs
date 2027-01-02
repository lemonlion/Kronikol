using Kronikol.Reports;

namespace Kronikol.Tests.EndToEnd;

/// <summary>
/// The report's main internal-flow interaction on a report the whole pipeline wrote: an arrow of a drawn sequence
/// diagram, clicked, opens its segment (INTERNAL_FLOW_BLOB_PLAN S0, F6: until now every popup test pressed a button
/// that called <c>_iflowShowPopup</c>), and the render script binds exactly the arrows that have a segment, in the same
/// tick as it draws, from the segment element's id list (§3.3), whichever list the page carries.
/// </summary>
[Collection(PlaywrightCollections.Diagrams)]
public class ArrowLinkOpensPopupTests : PlaywrightTestBase
{
    public ArrowLinkOpensPopupTests(PlaywrightFixture fixture) : base(fixture) { }

    protected override int ViewportWidth => 1280;
    protected override int ViewportHeight => 900;

    // How long every diagram of the page may take to draw, as BrowserRenderWorkerTests allows. A wait for readiness, not a
    // budget: on 2026-10-08 one of the merged report's two internal-flow diagrams, four activities long, drew 12.3 s after
    // the render began on a quiet machine, against 2 s for the rest (the page's further worker starts after the first
    // render), and the 60 s this wait had ran out in four runs of the suite or of this class under load.
    private const int AllDrawnTimeout = 300000;

    private async Task OpenAndDraw(string uri)
    {
        await Page.GotoReportAsync(uri);
        await ExpandFirstScenarioWithDiagram();
        await Page.EvaluateAsync("() => window._renderDiagramsInContainer(document.body)");
        await Page.WaitForFunctionAsync(BrowserRenderWorkerTests.AllRenderedJs, null, new() { Timeout = AllDrawnTimeout, PollingInterval = 200 });
    }

    /// <summary>
    /// For each text of the drawn sequence diagram naming <paramref name="pathPart"/>: whether it takes pointer events,
    /// and its fill. The whole-test flow's activity diagram names the same paths in its spans, so it is left out.
    /// </summary>
    private Task<string[]> Binding(string pathPart) => Page.EvaluateAsync<string[]>("""
        part => Array.from(document.querySelectorAll('.plantuml-browser:not(.iflow-diagram) svg text'))
            .filter(t => t.textContent.includes(part))
            .map(t => (t.style.pointerEvents || 'none') + '|' + (t.getAttribute('fill') || '').toUpperCase())
        """, pathPart);

    /// <summary>
    /// The report as written, its segment element rewritten to carry <paramref name="list"/>, from the page's own diagram
    /// sources and map keys. Which list the generator picks is <c>InternalFlowSegmentBlobTests</c>' and
    /// <c>InternalFlowSegmentMapReportTests</c>'; this theory is about binding under each form, so it writes the form
    /// rather than relying on that choice (3.31.9's CI read <c>has</c> where a lone run read <c>hidden</c>, until 3.31.10
    /// counted the list over the scenarios the page shows). Both lists are exact.
    /// </summary>
    private static string WithList(string uri, string list)
    {
        var path = new Uri(uri).LocalPath;
        var html = ReportFileText.Read(path);
        const string head = "<script id=\"iflow-segments\" type=\"application/json\">";
        var start = html.IndexOf(head, StringComparison.Ordinal) + head.Length;
        var end = html.IndexOf("</script>", start, StringComparison.Ordinal);
        using var element = System.Text.Json.JsonDocument.Parse(html[start..end]);
        var z = element.RootElement.GetProperty("z").GetString()!;
        using var map = System.Text.Json.JsonDocument.Parse(Gunzip(z));
        var keys = map.RootElement.EnumerateObject().Select(p => p.Name).ToHashSet();

        // The data element, not the head's scripts that name it: its text starts with '{'.
        const string dataHead = "<script id=\"puml-data\" type=\"application/json\">{";
        var dataStart = html.IndexOf(dataHead, StringComparison.Ordinal) + dataHead.Length - 1;
        var dataEnd = html.IndexOf("</script>", dataStart, StringComparison.Ordinal);
        using var data = System.Text.Json.JsonDocument.Parse(html[dataStart..dataEnd]);
        var linked = data.RootElement.EnumerateObject()
            .SelectMany(p => System.Text.RegularExpressions.Regex.Matches(Gunzip(p.Value.GetString()!), @"\[\[#(iflow-[^\s\]]+)").Select(m => m.Groups[1].Value))
            .Distinct()
            .ToList();
        var ids = list == "has" ? linked.Where(keys.Contains).ToList() : linked.Where(id => !keys.Contains(id)).ToList();
        Assert.NotEmpty(ids);

        var copy = Path.Combine(Path.GetDirectoryName(path)!, $"TestRunReport.{list}.html");
        ReportFileText.EditInto(path, copy, _ => html[..start] + "{\"" + list + "\":" + System.Text.Json.JsonSerializer.Serialize(ids) + ",\"z\":\"" + z + "\"}" + html[end..]);
        return new Uri(copy).AbsoluteUri;
    }

    private static string Gunzip(string base64)
    {
        using var gzip = new System.IO.Compression.GZipStream(new MemoryStream(Convert.FromBase64String(base64)), System.IO.Compression.CompressionMode.Decompress);
        using var reader = new StreamReader(gzip);
        return reader.ReadToEnd();
    }

    private Task<string> ListInPage() => Page.EvaluateAsync<string>(
        "() => Object.keys(JSON.parse(document.getElementById('iflow-segments').textContent))[0]");

    [Fact]
    public async Task Clicking_an_arrow_that_has_a_segment_opens_its_popup()
    {
        var (uri, _) = ReportTestHelper.GenerateRunReportWithFlowArrows(TempDir, OutputDir, "ArrowLink_Click.html", withFlow: 2, withoutFlow: 1);
        await OpenAndDraw(uri);

        // SVG rule: a dispatched click, on the arrow's own text, which reaches the <a> 5.0.0's engine draws round it.
        await Page.EvaluateAsync("""
            () => Array.from(document.querySelectorAll('.plantuml-browser:not(.iflow-diagram) svg text'))
                .find(t => t.textContent.includes('with-flow-0') && !t.textContent.includes('without'))
                .dispatchEvent(new MouseEvent('click', { bubbles: true }))
            """);

        var popup = Page.Locator(".iflow-popup");
        await Expect(popup).ToBeVisibleAsync();
        await Expect(popup.Locator("h3")).ToHaveTextAsync("Internal Flow (2 spans)");
        await popup.Locator(".iflow-diagram svg").First.WaitForAsync(new() { Timeout = PopupFirstDrawTimeout });
        Assert.Contains("GET /with-flow-0", await popup.Locator(".iflow-diagram svg").First.TextContentAsync());
    }

    [Fact]
    public async Task An_arrow_opens_its_popup_when_the_map_is_carried_in_the_diagram_pieces()
    {
        // plans/LARGE_SHARDS_MERGE_PLAN.md R2 (T15): a map larger than a piece of the diagram sources leaves the page, and
        // its z is a token the popup reads through the loader. A piece of 256 bytes puts this small map there.
        string uri;
        using (CompressedPage.WithPieceBytes(256))
            (uri, _) = ReportTestHelper.GenerateRunReportWithFlowArrows(TempDir, OutputDir, "ArrowLink_MapInPieces.html", withFlow: 2, withoutFlow: 1);
        await OpenAndDraw(uri);
        Assert.Equal(1, await Page.EvaluateAsync<int>("() => JSON.parse(document.getElementById('iflow-segments').textContent).z.charCodeAt(0)"));

        await Page.EvaluateAsync("""
            () => Array.from(document.querySelectorAll('.plantuml-browser:not(.iflow-diagram) svg text'))
                .find(t => t.textContent.includes('with-flow-0') && !t.textContent.includes('without'))
                .dispatchEvent(new MouseEvent('click', { bubbles: true }))
            """);

        var popup = Page.Locator(".iflow-popup");
        await Expect(popup.Locator("h3")).ToHaveTextAsync("Internal Flow (2 spans)");
        await popup.Locator(".iflow-diagram svg").First.WaitForAsync(new() { Timeout = PopupFirstDrawTimeout });
        Assert.Contains("GET /with-flow-0", await popup.Locator(".iflow-diagram svg").First.TextContentAsync());
    }

    [Fact]
    public async Task Arrows_with_one_label_each_open_their_own_popup()
    {
        // BreakfastProvider's health check calls /health on the API and on each service the API checks, so every arrow of
        // its diagram reads "GET: /health". The render script found an arrow's segment by its label, and each arrow with
        // that label opened the last one's popup.
        var (uri, _) = ReportTestHelper.GenerateRunReportWithFlowArrows(TempDir, OutputDir, "ArrowLink_OneLabel.html",
            withFlow: 3, withoutFlow: 0, paths: ["/health", "/health", "/health"]);
        await OpenAndDraw(uri);

        for (var i = 0; i < 3; i++)
        {
            // SVG rule: a dispatched click, on the i-th arrow's own text.
            await Page.EvaluateAsync("""
                i => Array.from(document.querySelectorAll('.plantuml-browser:not(.iflow-diagram) svg text'))
                    .filter(t => t.textContent.includes('/health'))[i]
                    .dispatchEvent(new MouseEvent('click', { bubbles: true }))
                """, i);

            var popup = Page.Locator(".iflow-popup");
            await popup.Locator(".iflow-diagram svg").First.WaitForAsync(new() { Timeout = PopupFirstDrawTimeout });
            var drawn = await popup.Locator(".iflow-diagram svg").First.TextContentAsync();
            Assert.Contains($"SELECT orders {i}", drawn);
            await Page.Locator(".iflow-popup-close").ClickAsync();
        }
    }

    [Fact]
    public async Task Each_call_a_host_makes_at_once_opens_its_own_flow_and_not_the_scenarios()
    {
        // The owner's report, BreakfastProvider's health check, drawn and clicked as a reader does: every arrow reads
        // "GET: /health". The test's call opens the API's whole request; each call the API made opens that call's spans.
        // Every arrow opened the one flow: the arrows shared a label, and the API's calls one request span.
        var uri = ReportTestHelper.GenerateRunReportWithHealthCheck(TempDir, OutputDir, "ArrowLink_HealthCheck.html");
        await OpenAndDraw(uri);

        static string[] Services(string drawn) =>
            Enumerable.Range(0, 3).Select(i => $"service-{i} GET /health").Where(drawn.Contains).ToArray();
        for (var arrow = 0; arrow < 4; arrow++)
        {
            // SVG rule: a dispatched click, on the arrow's own text, in the order the diagram draws them.
            await Page.EvaluateAsync("""
                i => Array.from(document.querySelectorAll('.plantuml-browser:not(.iflow-diagram) svg text'))
                    .filter(t => t.textContent.includes('/health'))[i]
                    .dispatchEvent(new MouseEvent('click', { bubbles: true }))
                """, arrow);

            var popup = Page.Locator(".iflow-popup");
            await popup.Locator(".iflow-diagram svg").First.WaitForAsync(new() { Timeout = PopupFirstDrawTimeout });
            var drawn = await popup.Locator(".iflow-diagram svg").First.TextContentAsync() ?? "";
            if (arrow == 0)
            {
                await Expect(popup.Locator("h3")).ToHaveTextAsync("Internal Flow (7 spans)");
                Assert.Equal(3, Services(drawn).Length);
            }
            else
            {
                await Expect(popup.Locator("h3")).ToHaveTextAsync("Internal Flow (2 spans)");
                Assert.Equal([$"service-{arrow - 1} GET /health"], Services(drawn));
                Assert.DoesNotContain("api GET /health", drawn);
            }
            await Page.Locator(".iflow-popup-close").ClickAsync();
        }
    }

    [Fact]
    public async Task Each_call_a_host_makes_at_once_through_a_forwarder_opens_its_own_flow()
    {
        // #219: the host's calls go through the real handler and a forwarder that holds the rest of the chain behind an
        // invoker, to a server on a socket. Each arrow opens its own call's spans, as a direct call's does (4.26.5);
        // before the handler followed the forwarder, every popup held all three services' work.
        var uri = ReportTestHelper.GenerateRunReportWithHealthCheckThroughForwarder(TempDir, OutputDir, "ArrowLink_HealthCheckThroughForwarder.html");
        await OpenAndDraw(uri);

        var opened = new List<string>();
        for (var arrow = 0; arrow < 3; arrow++)
        {
            // SVG rule: a dispatched click, on the arrow's own text, in the order the diagram draws them.
            await Page.EvaluateAsync("""
                i => Array.from(document.querySelectorAll('.plantuml-browser:not(.iflow-diagram) svg text'))
                    .filter(t => t.textContent.includes('/health'))[i]
                    .dispatchEvent(new MouseEvent('click', { bubbles: true }))
                """, arrow);

            var popup = Page.Locator(".iflow-popup");
            await popup.Locator(".iflow-diagram svg").First.WaitForAsync(new() { Timeout = PopupFirstDrawTimeout });
            var drawn = await popup.Locator(".iflow-diagram svg").First.TextContentAsync() ?? "";
            // Its transport's span, the connection it waited for when it opened one, and its service's work: no count is
            // pinned, as a call that reuses a connection waits for none.
            Assert.Contains("System.Net.Http", drawn);
            opened.Add(Assert.Single(Enumerable.Range(0, 3).Select(i => $"service-{i} GET /health"), drawn.Contains));
            Assert.DoesNotContain("api GET /health", drawn);
            await Page.Locator(".iflow-popup-close").ClickAsync();
        }
        Assert.Equal(3, opened.Distinct().Count());
    }

    [Fact]
    public async Task Arrows_with_one_label_in_a_diagram_drawn_in_fragments_each_open_their_own_popup()
    {
        // A diagram past the fragment height is drawn in parts, and each part's links were bound from the whole
        // diagram's source: counted from there, a later part's arrows would open an earlier part's popups.
        var (uri, _) = ReportTestHelper.GenerateRunReportWithFlowArrows(TempDir, OutputDir, "ArrowLink_OneLabelFragments.html",
            withFlow: 6, withoutFlow: 0, paths: Enumerable.Repeat("/health", 6).ToArray(), browserFragmentMaxHeight: 250);
        await OpenAndDraw(uri);
        Assert.True(await Page.Locator(".plantuml-browser:not(.iflow-diagram) .puml-fragment").CountAsync() > 1, "the diagram is drawn in fragments");

        for (var i = 0; i < 6; i++)
        {
            // SVG rule: a dispatched click, on the i-th arrow's own text, in the order the page shows them.
            await Page.EvaluateAsync("""
                i => Array.from(document.querySelectorAll('.plantuml-browser:not(.iflow-diagram) svg text'))
                    .filter(t => t.textContent.includes('/health'))[i]
                    .dispatchEvent(new MouseEvent('click', { bubbles: true }))
                """, i);

            var popup = Page.Locator(".iflow-popup");
            await popup.Locator(".iflow-diagram svg").First.WaitForAsync(new() { Timeout = PopupFirstDrawTimeout });
            Assert.Contains($"SELECT orders {i}", await popup.Locator(".iflow-diagram svg").First.TextContentAsync());
            await Page.Locator(".iflow-popup-close").ClickAsync();
        }
    }

    [Fact]
    public async Task A_merged_report_binds_and_opens_the_arrows_of_every_shard()
    {
        // §4: the merge renderer builds the element from the merged map, its id list from the merged diagrams.
        var (_, shardA) = ReportTestHelper.GenerateRunReportWithFlowArrows(TempDir, OutputDir, "ArrowLink_ShardA.html", 1, 1, name: "Shard A", mergeableData: true);
        var (_, shardB) = ReportTestHelper.GenerateRunReportWithFlowArrows(TempDir, OutputDir, "ArrowLink_ShardB.html", 2, 0, name: "Shard B", mergeableData: true);
        var merged = Kronikol.Reports.Merge.MergeableReportMerger.Merge([
            Kronikol.Reports.Merge.MergeableReportReader.ReadFile(DataFile.In(shardA)),
            Kronikol.Reports.Merge.MergeableReportReader.ReadFile(DataFile.In(shardB))]);
        var written = Kronikol.Reports.Merge.MergeableReportRenderer.Render(merged, Path.Combine(TempDir, "merged-" + Guid.NewGuid().ToString("N"), "TestRunReport.html"));
        File.Copy(written, Path.Combine(OutputDir, "ArrowLink_Merged.html"), true);

        await Page.GotoReportAsync(new Uri(written).AbsoluteUri);
        await Page.EvaluateAsync("() => document.querySelectorAll('details').forEach(d => d.open = true)");
        await Page.EvaluateAsync("() => window._renderDiagramsInContainer(document.body)");
        await Page.WaitForFunctionAsync(BrowserRenderWorkerTests.AllRenderedJs, null, new() { Timeout = AllDrawnTimeout, PollingInterval = 200 });

        // Each shard's diagram: its arrow with spans bound, its arrow without none, and a click opens the segment.
        foreach (var (shard, path) in new[] { ("Shard A", "/with-flow-0"), ("Shard B", "/with-flow-1") })
        {
            var scenario = Page.Locator("details.scenario", new() { Has = Page.Locator("summary", new() { HasTextString = shard }) });
            var texts = scenario.Locator(".plantuml-browser:not(.iflow-diagram) svg text", new() { HasTextString = path });
            await Expect(texts.First).ToBeVisibleAsync();
            Assert.Equal("all", await texts.First.EvaluateAsync<string>("t => t.style.pointerEvents"));
            await texts.First.EvaluateAsync("t => t.dispatchEvent(new MouseEvent('click', { bubbles: true }))");
            await Expect(Page.Locator(".iflow-popup h3")).ToHaveTextAsync("Internal Flow (2 spans)");
            await Page.Locator(".iflow-popup .iflow-diagram svg").First.WaitForAsync(new() { Timeout = PopupFirstDrawTimeout });
            Assert.Contains("GET " + path, await Page.Locator(".iflow-popup .iflow-diagram svg").First.TextContentAsync());
            await Page.Locator(".iflow-popup-close").ClickAsync();
        }
        var without = Page.Locator("details.scenario", new() { Has = Page.Locator("summary", new() { HasTextString = "Shard A" }) })
            .Locator(".plantuml-browser:not(.iflow-diagram) svg text", new() { HasTextString = "/without-flow-0" });
        Assert.Equal("", await without.First.EvaluateAsync<string>("t => t.style.pointerEvents"));
    }

    /// <summary>
    /// A run of two processes, the second a retry of what the first failed, merged as one run (#231). The map stores every diagram of the first process
    /// under the key of its first segment, which is the failed scenario's; the merge draws that scenario from the retry, and its segments of the first
    /// process have to stay for the popups of the others.
    /// </summary>
    [Fact]
    public async Task A_popup_opens_though_the_scenario_its_flow_is_stored_with_ran_again_in_another_process()
    {
        var reports = Path.Combine(TempDir, "retried-" + Guid.NewGuid().ToString("N"));
        var began = DateTimeOffset.UtcNow.AddMinutes(-3);
        ReportTestHelper.GenerateProcessWithAFlowEach(reports, "build:231", began, ("failed-first", ExecutionResult.Failed), ("ran-once", ExecutionResult.Passed));
        ReportTestHelper.GenerateProcessWithAFlowEach(reports, "build:231", began.AddMinutes(1), ("failed-first", ExecutionResult.Passed));
        Assert.True(Directory.Exists(Path.Combine(reports, "runs", "build_231")), "the first process's report was kept");
        var merged = Kronikol.Reports.Merge.MergeableReportRenderer.MergeFiles([DataFile.In(reports)]);
        Assert.Equal(["failed-first", "ran-once"], merged.Features.SelectMany(f => f.Scenarios).Select(s => s.DisplayName));
        var written = Kronikol.Reports.Merge.MergeableReportRenderer.Render(merged, Path.Combine(TempDir, "merged-" + Guid.NewGuid().ToString("N"), "TestRunReport.html"));
        File.Copy(written, Path.Combine(OutputDir, "ArrowLink_Retried.html"), true);

        await Page.GotoReportAsync(new Uri(written).AbsoluteUri);
        await Page.EvaluateAsync("() => document.querySelectorAll('details').forEach(d => d.open = true)");
        await Page.EvaluateAsync("() => window._renderDiagramsInContainer(document.body)");
        await Page.WaitForFunctionAsync(BrowserRenderWorkerTests.AllRenderedJs, null, new() { Timeout = AllDrawnTimeout, PollingInterval = 200 });

        foreach (var name in new[] { "ran-once", "failed-first" })
        {
            var scenario = Page.Locator("details.scenario", new() { Has = Page.Locator("summary", new() { HasTextString = name }) });
            var arrow = scenario.Locator(".plantuml-browser:not(.iflow-diagram) svg text", new() { HasTextString = "/" + name }).First;
            await Expect(arrow).ToBeVisibleAsync();
            // SVG rule: a dispatched click, on the arrow's own text.
            await arrow.EvaluateAsync("t => t.dispatchEvent(new MouseEvent('click', { bubbles: true }))");
            await Expect(Page.Locator(".iflow-popup h3")).ToHaveTextAsync("Internal Flow (2 spans)");
            await Page.Locator(".iflow-popup .iflow-diagram svg").First.WaitForAsync(new() { Timeout = PopupFirstDrawTimeout });
            Assert.Contains("SELECT " + name, await Page.Locator(".iflow-popup .iflow-diagram svg").First.TextContentAsync());
            await Page.Locator(".iflow-popup-close").ClickAsync();
        }
    }

    [Theory]
    [InlineData(2, 1, "hidden")]
    [InlineData(1, 2, "has")]
    public async Task An_arrow_is_bound_when_drawn_exactly_when_it_has_a_segment(int withFlow, int withoutFlow, string list)
    {
        var (uri, _) = ReportTestHelper.GenerateRunReportWithFlowArrows(TempDir, OutputDir, $"ArrowLink_Bind_{list}.html", withFlow, withoutFlow);
        await OpenAndDraw(WithList(uri, list));

        Assert.Equal(list, await ListInPage());
        // Read at once after the render, with no popup opened and no wait on the map: binding needs only the list.
        for (var i = 0; i < withFlow; i++)
            Assert.All(await Binding($"with-flow-{i}"), b => Assert.StartsWith("all|", b));
        for (var i = 0; i < withoutFlow; i++)
        {
            var texts = await Binding($"without-flow-{i}");
            Assert.NotEmpty(texts);
            // At rest in the ink around it, and deaf to the pointer: nothing to open.
            Assert.All(texts, b => Assert.Equal("none|#000000", b));
        }
    }

    // plans/KAFKA_INTERCEPTION_AND_TRACE_PLAN.md T42: a message consumed under TrackConsume's scope opens a popup that
    // lists the scope's span and the handler's spans, at the default granularity (Kronikol.Kafka is a well-known
    // source), and not the producer's span, which ended before the consume began.
    [Fact]
    public async Task A_consume_handled_under_its_scope_opens_a_popup_of_the_handlers_spans()
    {
        var (uri, _) = ReportTestHelper.GenerateRunReportWithKafkaConsumeScope(TempDir, OutputDir, "ArrowLink_KafkaScope.html");
        await OpenAndDraw(uri);

        // SVG rule: a dispatched click, on the arrow's own text.
        await Page.EvaluateAsync("""
            () => Array.from(document.querySelectorAll('.plantuml-browser:not(.iflow-diagram) svg text'))
                .find(t => t.textContent.includes('Consume'))
                .dispatchEvent(new MouseEvent('click', { bubbles: true }))
            """);

        var popup = Page.Locator(".iflow-popup");
        await Expect(popup).ToBeVisibleAsync();
        await Expect(popup.Locator("h3")).ToHaveTextAsync("Internal Flow (3 spans)");
        await popup.Locator(".iflow-diagram svg").First.WaitForAsync(new() { Timeout = PopupFirstDrawTimeout });
        var drawn = await popup.Locator(".iflow-diagram svg").First.TextContentAsync();
        Assert.Contains("orders process", drawn);
        Assert.Contains("handle order", drawn);
        Assert.Contains("SELECT orders", drawn);
        Assert.DoesNotContain("orders publish", drawn);
    }
}
