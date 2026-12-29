using System.Text;
using Kronikol.InternalFlow;
using Kronikol.PlantUml;
using Kronikol.Reports;
using Kronikol.Tracking;

namespace Kronikol.ComponentDiagram;

/// <summary>
/// Generates a standalone HTML page containing the component/architecture diagram
/// derived from captured test interactions.
/// </summary>
public static class ComponentDiagramReportGenerator
{
    public record ComponentDiagramResult(string HtmlFilePath, string PlantUml);

    public static ComponentDiagramResult GenerateComponentDiagramReport(
        IEnumerable<RequestResponseLog> logs,
        ReportConfigurationOptions reportOptions,
        Dictionary<string, InternalFlowSegment>? perBoundarySegments = null,
        Dictionary<string, InternalFlowSegment>? wholeTestSegments = null)
    {
        var logsArray = logs as RequestResponseLog[] ?? logs.ToArray();
        return WriteComponentDiagramReport(ComponentDiagramGenerator.ExtractRelationships(logsArray, reportOptions.ComponentDiagramOptions?.ParticipantFilter), reportOptions);
    }

    /// <summary>
    /// Writes the page of <paramref name="relationships"/> already counted: a run's, from its calls, and a merge's, the sum of what each run counted
    /// under its own filter, which its calls no longer show. After the whole come the diagrams of <paramref name="suites"/>, where a merge holds several.
    /// </summary>
    internal static ComponentDiagramResult WriteComponentDiagramReport(ComponentRelationship[] relationships, ReportConfigurationOptions reportOptions, IReadOnlyList<SuiteDiagram>? suites = null)
    {
        var options = reportOptions.ComponentDiagramOptions ?? new ComponentDiagramOptions();
        options.DependencyColors ??= reportOptions.DependencyColors;
        var plantUmlServerBaseUrl = reportOptions.PlantUmlServerBaseUrl;
        var imageFormat = reportOptions.PlantUmlImageFormat;
        if (reportOptions.PlantUmlRendering == PlantUmlRendering.NodeJs)
        {
            // The Node renderer emits SVG only — the per-scenario diagrams already render as SVG under
            // NodeJs regardless of PlantUmlImageFormat; the component diagram must do the same instead
            // of asking the renderer for PNG and throwing.
            imageFormat = imageFormat is PlantUmlImageFormat.Base64Png or PlantUmlImageFormat.Base64Svg
                ? PlantUmlImageFormat.Base64Svg
                : PlantUmlImageFormat.Svg;
        }

        var localDiagramRenderer = reportOptions.PlantUmlRendering switch
        {
            PlantUmlRendering.Local => reportOptions.LocalDiagramRenderer,
            PlantUmlRendering.NodeJs => PlantUml.NodeJsPlantUmlRenderer.Render,
            _ => null
        };
        var useBrowserJs = reportOptions.PlantUmlRendering == PlantUmlRendering.BrowserJs;

        var plantUml = ComponentDiagramGenerator.GeneratePlantUml(relationships, options, useC4: UsesC4(reportOptions.PlantUmlRendering));

        var directory = Reports.ReportGenerator.ReportsDirectoryFor(reportOptions);
        Directory.CreateDirectory(directory);

        var imgSrc = useBrowserJs
            ? null
            : GetImageSource(plantUml, plantUmlServerBaseUrl, imageFormat, localDiagramRenderer, directory, options.FileName);

        // Each titled by its suite, as it may be read or saved by itself. A name is one line in the source, whatever the report calls the suite.
        var each = (suites ?? []).Select((suite, i) =>
        {
            var source = ComponentDiagramGenerator.GeneratePlantUml(suite.Relationships, options with { Title = string.Join(' ', suite.Heading.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)) }, useC4: UsesC4(reportOptions.PlantUmlRendering));
            return (suite.Heading, PlantUml: source, ImgSrc: useBrowserJs ? null : GetImageSource(source, plantUmlServerBaseUrl, imageFormat, localDiagramRenderer, directory, $"{options.FileName}-{i + 1}"));
        }).ToList();

        var html = GenerateHtml(plantUml, options.Title, imgSrc, useBrowserJs, reportOptions, each);
        var htmlPath = Path.Combine(directory, $"{options.FileName}.html");
        File.WriteAllText(htmlPath, html);
        // This writer resolves its own directory and never passes through ReportGenerator.WriteFile, so
        // it tells the run's manifest what it wrote itself (a no-op outside a run).
        RunFileCollector.Record(htmlPath);

        return new ComponentDiagramResult(htmlPath, plantUml);
    }

    /// <summary>
    /// Whether the component diagram is written with the C4 library for <paramref name="rendering"/>: only where the Java
    /// engine draws it (Server, Local). The engines that run in a browser or in node (the page's, plantuml.js or from
    /// 5.0.0 its Wasm build, and the Node renderer's plantuml.js) cannot load the C4 stdlib: until 3.29.6 the include hung
    /// the render until its timeout, and since then it draws the engine's error picture, so they are given the plain
    /// component syntax.
    /// </summary>
    internal static bool UsesC4(PlantUmlRendering rendering) => rendering is PlantUmlRendering.Server or PlantUmlRendering.Local;

    /// <summary>The run report's embedded component diagram as the report's renderer drew it: inline SVG, an image source, or why neither.</summary>
    internal sealed record DrawnDiagram(string? InlineSvg, string? ImageSource, string? Failure);

    /// <summary>
    /// Draws the run report's embedded component diagram as the report draws its sequence diagrams, for a report whose
    /// diagrams are drawn when it is written: the Node renderer's SVG under <c>NodeJs</c>, the delegate's image under
    /// <c>Local</c>, the server's under <c>Server</c>. Null under <c>BrowserJs</c>, where the page draws it. Inline SVG
    /// when <see cref="ReportConfigurationOptions.InlineSvgRendering"/> is on (internal-flow tracking turns it on), the
    /// server's fetched now as each sequence diagram's is; else an image source (under <c>Server</c> the server's address,
    /// as <c>ComponentDiagram.html</c> shows it), never a file of its own. A render that fails costs the panel its picture
    /// and not the report: it comes back as the reason, and the run records a <see cref="DiagnosticKind.RenderFailure"/>.
    /// </summary>
    /// <remarks>
    /// Until 3.31.8 the run report embedded the diagram for the browser to draw under every renderer, and only a
    /// <c>BrowserJs</c> page carries the engine, so the panel opened blank; under <c>NodeJs</c> it was also written with
    /// the C4 library, which neither JavaScript engine can load (DIAGRAM_COLOURS_PLAN §12.6). From 3.31.8 until 3.32.3 an
    /// inline report under <c>Server</c> still gave the panel the server's address, so it drew only where the reader could
    /// reach that server (§12.7).
    /// </remarks>
    internal static DrawnDiagram? DrawEmbedded(string plantUml, ReportConfigurationOptions options)
    {
        if (options.PlantUmlRendering == PlantUmlRendering.BrowserJs)
            return null;

        try
        {
            var inline = options.InlineSvgRendering;
            switch (options.PlantUmlRendering)
            {
                case PlantUmlRendering.NodeJs:
                {
                    var svg = Encoding.UTF8.GetString(PlantUml.NodeJsPlantUmlRenderer.Render(plantUml, PlantUmlImageFormat.Svg));
                    return inline
                        ? new DrawnDiagram(DefaultDiagramsFetcher.StripXmlDeclaration(svg), null, null)
                        : new DrawnDiagram(null, $"data:image/svg+xml;base64,{Convert.ToBase64String(Encoding.UTF8.GetBytes(svg))}", null);
                }
                case PlantUmlRendering.Local:
                {
                    var render = options.LocalDiagramRenderer ?? throw new InvalidOperationException(
                        "PlantUmlRendering.Local requires a LocalDiagramRenderer to be configured.");
                    var png = !inline && options.PlantUmlImageFormat is PlantUmlImageFormat.Png or PlantUmlImageFormat.Base64Png;
                    var bytes = render(plantUml, png ? PlantUmlImageFormat.Png : PlantUmlImageFormat.Svg);
                    if (inline)
                        return new DrawnDiagram(DefaultDiagramsFetcher.StripXmlDeclaration(Encoding.UTF8.GetString(bytes)), null, null);
                    return new DrawnDiagram(null, $"data:{(png ? "image/png" : "image/svg+xml")};base64,{Convert.ToBase64String(bytes)}", null);
                }
                default:
                {
                    if (inline)
                    {
                        using var httpClient = new HttpClient();
                        return new DrawnDiagram(DefaultDiagramsFetcher.FetchServerSvg(httpClient, options.PlantUmlServerBaseUrl, plantUml), null, null);
                    }
                    var format = options.PlantUmlImageFormat is PlantUmlImageFormat.Svg or PlantUmlImageFormat.Base64Svg ? "svg" : "png";
                    return new DrawnDiagram(null, $"{options.PlantUmlServerBaseUrl}/{format}/{PlantUmlTextEncoder.Encode(plantUml)}", null);
                }
            }
        }
        catch (Exception ex)
        {
            var cause = DefaultDiagramsFetcher.Unwrap(ex);
            ReportDiagnosticsScope.Record(DiagnosticKind.RenderFailure, "Drawing the embedded component diagram failed", cause);
            return new DrawnDiagram(null, null, $"The component diagram could not be drawn: {cause.GetType().Name}: {cause.Message}");
        }
    }

    private static string GetImageSource(
        string plantUml,
        string plantUmlServerBaseUrl,
        PlantUmlImageFormat imageFormat,
        Func<string, PlantUmlImageFormat, byte[]>? localDiagramRenderer,
        string directory,
        string fileName)
    {
        if (localDiagramRenderer is not null)
        {
            var renderFormat = imageFormat switch
            {
                PlantUmlImageFormat.Base64Png => PlantUmlImageFormat.Png,
                PlantUmlImageFormat.Base64Svg => PlantUmlImageFormat.Svg,
                _ => imageFormat
            };
            var imageBytes = localDiagramRenderer(plantUml, renderFormat);
            var isBase64 = imageFormat is PlantUmlImageFormat.Base64Png or PlantUmlImageFormat.Base64Svg;

            if (isBase64)
            {
                var mimeType = renderFormat == PlantUmlImageFormat.Png ? "image/png" : "image/svg+xml";
                return $"data:{mimeType};base64,{Convert.ToBase64String(imageBytes)}";
            }

            var extension = renderFormat == PlantUmlImageFormat.Png ? ".png" : ".svg";
            var imageFileName = $"{fileName}{extension}";
            File.WriteAllBytes(Path.Combine(directory, imageFileName), imageBytes);
            // The HTML above links to this file by name: it is the run's, and moves with it.
            RunFileCollector.Record(Path.Combine(directory, imageFileName));
            return imageFileName;
        }

        var encoded = PlantUmlTextEncoder.Encode(plantUml);
        var formatPath = imageFormat switch
        {
            PlantUmlImageFormat.Svg or PlantUmlImageFormat.Base64Svg => "svg",
            _ => "png"
        };
        return $"{plantUmlServerBaseUrl}/{formatPath}/{encoded}";
    }

    /// <summary>One suite's diagram on the page of a merge of several: the heading it stands under, and its connections with its own counts.</summary>
    internal sealed record SuiteDiagram(string Heading, ComponentRelationship[] Relationships);

    private static string GenerateHtml(
        string plantUml,
        string title,
        string? imgSrc,
        bool useBrowserJs,
        ReportConfigurationOptions? reportOptions,
        IReadOnlyList<(string Heading, string PlantUml, string? ImgSrc)> suites)
    {
        // The title is text: written as it was, a "<" in it drew a tag and a quote ended the alt attribute.
        var encodedTitle = System.Net.WebUtility.HtmlEncode(title);

        // Diagram rendering: browser SVG or server <img>
        string DiagramHtml(string source, string id, string? picture, string alt) => useBrowserJs
            ? $"<div class=\"plantuml-browser\" id=\"{id}\" data-plantuml-z=\"{InternalFlow.InternalFlowHtmlGenerator.CompressToBase64(source)}\" data-diagram-type=\"plantuml\"></div>"
            : $"""<img src="{picture}" alt="{alt}" style="max-width: 100%;" />""";
        var diagramHtml = DiagramHtml(plantUml, "comp-diagram", imgSrc, encodedTitle);

        // A merge of several suites: a line that leads to each one's diagram, and the diagrams under their names. Nothing is added for one.
        var (suiteStyles, suiteLinks, suiteDiagrams) = ("", "", "");
        if (suites.Count > 0)
        {
            suiteStyles = "\n            h2 { color: #333; margin-top: 3rem; overflow-wrap: anywhere; }\n            .suites { color: #333; line-height: 1.6; }\n            .suites a { overflow-wrap: anywhere; }";
            var taken = new HashSet<string>(StringComparer.Ordinal);
            var named = suites.Select((suite, i) => (Name: System.Net.WebUtility.HtmlEncode(suite.Heading), Id: SuiteAddress(suite.Heading, taken), Diagram: DiagramHtml(suite.PlantUml, $"comp-diagram-{i + 1}", suite.ImgSrc, System.Net.WebUtility.HtmlEncode(suite.Heading)))).ToList();
            suiteLinks = "\n        <p class=\"suites\">Each suite by itself: " + string.Join(", ", named.Select(suite => $"<a href=\"#{suite.Id}\">{suite.Name}</a>")) + "</p>";
            suiteDiagrams = string.Concat(named.Select(suite => $"\n        <h2 id=\"{suite.Id}\">{suite.Name}</h2>\n        <div class=\"diagram-image\">\n            {suite.Diagram}\n        </div>"))
                + $"\n        <script>\n{ReportGenerator.LoadResource("suite-links-script.js")}</script>";
        }

        var contextMenuStyles = "";
        var contextMenuScripts = "";

        if (useBrowserJs)
        {
            contextMenuStyles = DiagramContextMenu.GetStyles()
                              + DiagramContextMenu.GetInlineSvgStyles();
            var renderOptions = reportOptions ?? new ReportConfigurationOptions();
            contextMenuScripts = DiagramContextMenu.GetPlantUmlBrowserRenderScript(renderOptions.BrowserRenderWorkers, renderOptions.BrowserRenderCacheMegabytes, renderOptions.BrowserFragmentMaxHeight)
                               + DiagramContextMenu.GetContextMenuScript();
        }

        // A DOCTYPE, so the page is drawn in standards mode as the report is (until 4.5.1 it was drawn in
        // quirks mode), and a title for its tab.
        return $$"""
                <!DOCTYPE html>
                <html>
                    <head>
                        <meta charset="utf-8">
                        <title>{{encodedTitle}}</title>
                        <link rel="icon" href="{{Constants.DefaultFavicon.DataUri}}">
                        <style>
                            body { font-family: -apple-system, BlinkMacSystemFont, 'Segoe UI', Roboto, sans-serif; margin: 2rem; }
                            h1 { color: #333; }
                            .diagram-image { margin: 1rem 0; text-align: center; }
                            .diagram-image img { max-width: 100%; height: auto; }
                            {{contextMenuStyles}}{{suiteStyles}}
                        </style>
                        {{contextMenuScripts}}
                    </head>
                    <body>
                        <h1>{{encodedTitle}}</h1>{{suiteLinks}}
                        <div class="diagram-image">
                            {{diagramHtml}}
                        </div>{{suiteDiagrams}}
                    </body>
                </html>
                """;
    }

    /// <summary>
    /// The address of a suite's diagram on the page: its name, with a dash for what an address does not hold as it is written. Not its place among the others,
    /// as a link that somebody keeps is to lead to the same suite once another project is merged. Of names that would give one address, each has its own.
    /// </summary>
    private static string SuiteAddress(string name, HashSet<string> taken)
    {
        var address = "suite-" + System.Text.RegularExpressions.Regex.Replace(name, @"[^\p{L}\p{Nd}._-]+", "-").Trim('-');
        while (!taken.Add(address))
            address += "-2";
        return address;
    }

    private static string SanitizeKey(string name) =>
        name.Replace(" ", "_").Replace("/", "_").Replace("\\", "_");
}
