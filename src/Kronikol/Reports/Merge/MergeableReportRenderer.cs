using System.Text.RegularExpressions;
using Kronikol.ComponentDiagram;
using Kronikol.InternalFlow;
using Kronikol.Naming;

namespace Kronikol.Reports.Merge;

/// <summary>
/// Renders a (typically merged) <see cref="MergeableReport"/> into a single combined
/// <c>TestRunReport.html</c>, reproducing the same report a single combined test run would have
/// produced: per-scenario sequence/activity diagrams, the merged component diagram, internal-flow
/// popups and flame charts, and the CI metadata banner. Like a run, it writes the labs page beside the report
/// when there is history or a diagnostic for it, and draws those views in the report only where the options ask.
/// </summary>
public static partial class MergeableReportRenderer
{
    /// <summary>
    /// Renders <paramref name="report"/> to <paramref name="outputPath"/> and returns the written path.
    /// </summary>
    /// <param name="report">The report to render (usually the output of <see cref="MergeableReportMerger.Merge"/>).</param>
    /// <param name="outputPath">Absolute or relative path of the HTML file to write.</param>
    /// <param name="title">Report title. Left out, the options name the report as they name a run's
    /// (<see cref="ReportConfigurationOptions.TestRunReportTitle"/>, else the component diagram's title or
    /// <see cref="ReportConfigurationOptions.FixedNameForReceivingService"/>, else "Test Run Report").</param>
    /// <param name="options">Optional configuration, which draws the report as a run's draws its own. Left out, the report is drawn
    /// as its runs' were, with what they agree on (<see cref="MergeableReport.RunOptions"/>); to change some of that, pass those with your
    /// changes. Every option that says what the run report looks like is obeyed, and so are <see cref="ReportConfigurationOptions.GenerateComponentDiagram"/>
    /// and the <see cref="ComponentDiagramOptions.ParticipantFilter"/>. What was decided when the shards were written stays as
    /// they have it: how the diagrams were drawn (their notes, colours, headers and splits), what internal flow was collected and
    /// shown, step and title text, and the suite. The page is always drawn in the browser
    /// (<see cref="PlantUmlRendering.BrowserJs"/>), whatever <see cref="ReportConfigurationOptions.PlantUmlRendering"/> says, as a
    /// shard holds its diagrams' sources and not their pictures. The labs page, <c>{name}.labs.html</c> beside the report, is
    /// written unless <see cref="ReportConfigurationOptions.GenerateLabsReport"/> is off.</param>
    /// <param name="history">The merged run read against a cross-run ledger, when <c>merge --history</c> named one: drawn on the
    /// labs page, and in the report where its options ask (<see cref="ReportConfigurationOptions.EmbedHistoryInReport"/> keeps
    /// it out of both).</param>
    /// <remarks>The labs page is written when the merge read history or its shards recorded diagnostics
    /// (<see cref="MergeableReport.Diagnostics"/>), which since 4.6.0 also reach the report's diagnostics section when it is
    /// asked for. Each attachment with an absolute path to a file is copied into <c>attachments/</c> beside the report and
    /// linked there, as a run's are; <see cref="MergeFiles"/> gives a shard's attachments that path. Every attachment the
    /// report cannot hold is said in one <see cref="DiagnosticKind.AttachmentFailure"/> entry, first in the diagnostics the
    /// report and the labs page draw.</remarks>
    public static string Render(MergeableReport report, string outputPath, string? title = null, ReportConfigurationOptions? options = null, History.HistoryVerdicts? history = null)
    {
        // The shards' files go beside the merged report, as a run's go beside its own: MergeFiles pointed each at its
        // shard's folder, and a shard's own relative names would be dead links here.
        if (DestinationDirectory(outputPath) is { Length: > 0 } destinationDirectory)
            report = CarryAttachments(report, destinationDirectory);
        return RenderCarried(report, outputPath, title, options, history);
    }

    /// <summary>The folder <see cref="Render"/> writes <paramref name="outputPath"/> into, where the attachments go.</summary>
    internal static string? DestinationDirectory(string outputPath) => Path.GetDirectoryName(Path.GetFullPath(outputPath));

    /// <summary>
    /// <see cref="Render"/> for a report whose attachments <see cref="CarryAttachments"/> already placed: <c>kronikol
    /// merge</c> carries them first, so the entry about the files it could not carry is on the report it then writes as data,
    /// digest and labs page as well as on this HTML.
    /// </summary>
    internal static string RenderCarried(MergeableReport report, string outputPath, string? title = null, ReportConfigurationOptions? options = null, History.HistoryVerdicts? history = null)
    {
        // What the runs' own reports were drawn with, where the caller says nothing.
        options ??= report.RunOptions();
        title ??= ReportGenerator.GetTestRunReportTitle(options);

        EmbeddedComponentDiagram? componentDiagram = null;
        var relationships = DrawnRelationships(report, options);
        if (options.GenerateComponentDiagram && relationships.Length > 0)
        {
            var componentOptions = options.ComponentDiagramOptions is { } given ? given with { } : new ComponentDiagramOptions();
            // The report's colours when the component options name none, as the run report and ComponentDiagram.html
            // take them: a merged report drew the default palette for the same options.
            componentOptions.DependencyColors ??= options.DependencyColors;
            // Browser-rendered reports use the non-C4 PlantUML dialect, drawn as a run's Components tab draws it (5.0.0,
            // plans/OPTION_C_PLAN.md S11, D28): its Show control only where the shards carried the calls that say which
            // scenarios made each connection's.
            componentDiagram = ComponentDiagramGenerator.GenerateEmbedded(relationships, componentOptions, useC4: false,
                logs: report.Interactions.Length > 0 ? report.Interactions : null);
        }

        var internalFlowDataScript = BuildInternalFlowDataScript(report, options,
            ReportGenerator.ShouldEmbedComponentDiagram(options) ? componentDiagram?.PlantUml : null);

        var fileName = Path.GetFileName(outputPath);
        if (string.IsNullOrEmpty(fileName))
            fileName = "TestRunReport.html";

        // Write where the caller asked, rather than writing under <BaseDirectory>/Reports and copying.
        //
        // The copy left the merged report in the tool's own directory on every run — so `kronikol merge`
        // littered wherever it happened to be installed, and two merges of different shards into
        // different destinations raced each other over one intermediate name. That race was invisible for
        // as long as a failed write silently salvaged to `<name>2.html`; it surfaced the moment an
        // unwritable output started being reported, which is the point of reporting it.
        var destinationDirectory = DestinationDirectory(outputPath);
        using var scope = string.IsNullOrEmpty(destinationDirectory)
            ? null
            : ReportGenerator.ScopeReportsDirectory(destinationDirectory);

        var written = ReportGenerator.WritePage(Page(report, options, internalFlowDataScript, componentDiagram, history), options, specifications: false, fileName, title);

        // Normally a no-op now that the write is scoped to the destination. Kept for the one case the
        // scope cannot cover — an outputPath with no directory part at all — where the write lands under
        // the default reports directory and still has to reach the name the caller asked for.
        var destination = Path.GetFullPath(outputPath);
        if (!string.Equals(Path.GetFullPath(written), destination, StringComparison.OrdinalIgnoreCase))
        {
            var destDir = Path.GetDirectoryName(destination);
            if (!string.IsNullOrEmpty(destDir))
                Directory.CreateDirectory(destDir);
            File.Copy(written, destination, overwrite: true);
        }

        // The labs page beside the report, linked to it by the name it was written under.
        if (LabsPageWritten(report, options, history))
        {
            var labsHistory = options.EmbedHistoryInReport ? history : null;
            File.WriteAllText(LabsPagePath(destination), LabsReportGenerator.Build(new LabsPage(title, report.Features, report.Suite ?? "", labsHistory,
                report.Diagnostics, Path.GetFileName(destination), RunId: report.RunIds.Count > 0 ? report.RunIds[^1] : null, EndedAt: new DateTimeOffset(report.EndTime.ToUniversalTime()),
                CustomCss: options.CustomCss, CustomFaviconBase64: options.CustomFaviconBase64, CustomLogoHtml: options.CustomLogoHtml)));
        }

        return destination;
    }

    /// <summary>
    /// Writes the merged Specifications page into <paramref name="directory"/>, as a run writes its own: blank where the merge cannot say that the system
    /// does what it describes.
    /// </summary>
    internal static void WriteSpecifications(MergeableReport report, ReportConfigurationOptions options, string directory)
    {
        using var scope = ReportGenerator.ScopeReportsDirectory(directory);
        ReportGenerator.WritePage(Page(report, options, BuildInternalFlowDataScript(report, options, componentDiagramPlantUml: null, specifications: true), componentDiagram: null, history: null),
            options, specifications: true, $"{options.HtmlSpecificationsFileName}.html", options.SpecificationsTitle);
    }

    /// <summary>What a page of the merged report holds, for the writer a run's pages go through (<see cref="ReportGenerator.WritePage"/>).</summary>
    private static ReportGenerator.PageContent Page(MergeableReport report, ReportConfigurationOptions options, string internalFlowDataScript,
        EmbeddedComponentDiagram? componentDiagram, History.HistoryVerdicts? history)
    {
        // The calls of no scenario the shards wrote: the merged data file carried them, and until 4.7.3 its HTML drew no Background calls
        // section. Named by the rules the shards recorded, as their own pages name them.
        var background = BackgroundAttribution.Summarise(report.Interactions, report.Features);
        return new ReportGenerator.PageContent(report.Diagrams, report.Features, report.StartTime, report.EndTime,
            // The shards' suite, so the HTML's data-stable-id attributes agree with the merged data file.
            //
            // `?? ""` rather than `?? null`, and the distinction is the whole point: GenerateHtmlReport
            // reads a null suite as "the caller did not say" and resolves one from the running assembly,
            // while the merged JSON beside it takes the same null and writes unscoped ids. A merge
            // produces a null suite deliberately — MergeableReportMerger keeps the suite only when every
            // shard agrees — so on that path the HTML would scope its ids to whatever process happened to
            // run the merge and every `#sid-` link out of the data file would miss. The empty string says
            // "deliberately no suite", which both writers agree means the pre-3.1.0 id.
            report.Suite ?? "")
        {
            DrawnInThePage = true,
            InternalFlow = report.InternalFlowSegments.Count > 0 || report.WholeTestFlow.Count > 0,
            InternalFlowDataScript = internalFlowDataScript,
            WholeTestSegments = null,
            PrecomputedWholeTestContent = report.WholeTestFlow.Count > 0 ? report.WholeTestFlow : null,
            WholeTestVisualization = report.WholeTestVisualization,
            // Never null, even with none: a page given none reads the log of the process that writes it, and a merge's is somebody else's.
            TrackedLogs = report.Interactions,
            TestsWithCalls = TestsWithCalls(report),
            CiMetadata = report.CiMetadata,
            ComponentDiagram = componentDiagram,
            ComponentDiagramDrawn = null,
            // The shards' own diagnostics: until 4.6.0 the merged report's section listed none of them (F3).
            Diagnostics = report.Diagnostics,
            Background = background,
            BackgroundPaths = ReportGenerator.BackgroundCallPaths(background, History.HistoryShapeRules.Create(report.ShapeTemplates)),
            History = history,
            // The shards' own marks, carried as the data file carries them.
            WarmUp = report.WarmUp,
            TitleWords = new TitleWords(options.TitleWords),
            SearchIndexCache = null
        };
    }

    /// <summary>
    /// The merged relationships the options' participant filter keeps. A relationship is a caller, a service and a protocol, and the filter
    /// reads the first two of a call, so filtering relationships gives what filtering the calls they were counted from gave (#153).
    /// </summary>
    internal static ComponentRelationship[] DrawnRelationships(MergeableReport report, ReportConfigurationOptions options) =>
        // The whole's: the suites' rows of one connection as one.
        ComponentRelationship.Summed(Kept(report, options).Select(rel => rel with { Suite = null }));

    /// <summary>
    /// Of a report of several suites, what each one's own diagram draws, under its name and in its order, those of reports that named none last. A suite that called
    /// nothing, or nothing the filter keeps, has none.
    /// </summary>
    internal static IReadOnlyList<ComponentDiagramReportGenerator.SuiteDiagram> DrawnSuites(MergeableReport report, ReportConfigurationOptions options)
    {
        var kept = Kept(report, options).ToLookup(rel => rel.Suite ?? "", StringComparer.Ordinal);
        return [.. report.Suites.OrderBy(part => part.Suite is null).ThenBy(part => part.Suite, StringComparer.Ordinal)
            .Select(part => new ComponentDiagramReportGenerator.SuiteDiagram(part.Suite ?? FeatureSuites.Unnamed, [.. kept[part.Suite ?? ""]]))
            .Where(suite => suite.Relationships.Length > 0)];
    }

    private static IEnumerable<ComponentRelationship> Kept(MergeableReport report, ReportConfigurationOptions options) =>
        options.ComponentDiagramOptions?.ParticipantFilter is { } keep ? report.ComponentRelationships.Where(r => keep(r.Caller) && keep(r.Service)) : report.ComponentRelationships;

    /// <summary>
    /// The scenarios that made a call, for the line a scenario without one has. The file's calls say it, and where it holds none for a
    /// scenario, a diagram that draws one does: a shard written before 3.1.0, or before 3.29.0 with internal-flow tracking off, has the
    /// diagram and not the calls, and its merged report must not say that nothing was called. Nor must it of a failure put back without its
    /// report (<see cref="Scenario.CallsUnknown"/>), whose own words say where its calls are.
    /// </summary>
    private static HashSet<string> TestsWithCalls(MergeableReport report)
    {
        var tests = report.Interactions.Where(i => i is { TrackingIgnore: false, IsDiagramMarker: false }).Select(i => i.TestId).ToHashSet(StringComparer.Ordinal);
        tests.UnionWith(report.Features.SelectMany(f => f.Scenarios).Where(s => s.CallsUnknown).Select(s => s.Id));
        foreach (var diagram in report.Diagrams)
            if (!tests.Contains(diagram.TestRuntimeId) && DrawsACall(diagram.CodeBehind))
                tests.Add(diagram.TestRuntimeId);
        return tests;
    }

    /// <summary>Whether a sequence diagram has an arrow, outside its notes, whose text is whatever was captured.</summary>
    internal static bool DrawsACall(string plantUml)
    {
        var inNote = false;
        foreach (var raw in plantUml.AsSpan().EnumerateLines())
        {
            var line = raw.Trim();
            if (inNote)
                inNote = !NoteEnd().IsMatch(line);
            else if (NoteStart().IsMatch(line))
                inNote = !line.Contains(':');
            else if (Arrow().IsMatch(line))
                return true;
        }
        return false;
    }

    [GeneratedRegex(@"^[hr]?note\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex NoteStart();

    [GeneratedRegex(@"^end\s*[hr]?note$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex NoteEnd();

    [GeneratedRegex(@"^\S+\s+<?-+(\[[^\]]*\])?-*>\s*\S")]
    private static partial Regex Arrow();

    /// <summary>Whether <see cref="Render"/> writes the labs page for these inputs: the switch is on and there is history it may
    /// show or a diagnostic to list.</summary>
    internal static bool LabsPageWritten(MergeableReport report, ReportConfigurationOptions options, History.HistoryVerdicts? history) =>
        options.GenerateLabsReport && LabsReportGenerator.HasContent(options.EmbedHistoryInReport ? history : null, report.Diagnostics);

    /// <summary>The labs page beside the merged report at <paramref name="htmlPath"/>: <c>Combined.labs.html</c> for <c>Combined.html</c>.</summary>
    internal static string LabsPagePath(string htmlPath) =>
        Path.Combine(Path.GetDirectoryName(Path.GetFullPath(htmlPath)) ?? "", LabsReportGenerator.FileName(Path.GetFileNameWithoutExtension(htmlPath)));

    /// <summary>
    /// The popup data a merged report carries: the merged segment map, through the same wrapper as a live run's, with
    /// its id list computed over the merged diagrams and the component diagram the page embeds. A merge never re-keys
    /// a segment, so the ids in the shards' diagrams still name their segments. Empty when no shard had one.
    /// </summary>
    internal static string BuildInternalFlowDataScript(MergeableReport report, ReportConfigurationOptions options, string? componentDiagramPlantUml, bool specifications = false)
    {
        // As a run that tracked flows and drew no link to one: its page has the settings and no segments.
        if (report.InternalFlowSegments.Count == 0 && report.WholeTestFlow.Count == 0)
            return "";

        // The serializer emits the JsonElement values as raw JSON, reconstituting the map: the shards' own, started on this page's tab.
        var startTab = ReportToggleDefaultsResolver.Resolve(options, specifications).InternalFlowTab;
        var map = report.InternalFlowSegments.ToDictionary(kvp => kvp.Key, kvp => InternalFlowHtmlGenerator.StartedOn(kvp.Value, startTab));
        var linkSources = report.Diagrams.Select(d => (string?)d.CodeBehind).Append(componentDiagramPlantUml).ToArray();
        return DiagramContextMenu.GetInternalFlowConfigScript(options.InternalFlowHasDataBehavior)
               + InternalFlowHtmlGenerator.WrapSegmentData(map, linkSources);
    }

    /// <summary>
    /// Serializes <paramref name="report"/> back to the mergeable JSON format it was read from, so a
    /// combined run is itself a queryable report and a valid input to a later merge.
    /// </summary>
    /// <remarks>
    /// The format version does not move: the merged file carries the same keys a shard does, and
    /// <c>httpInteractions</c> is the key the standard report has always used - an older
    /// <c>kronikol query</c> reads it without knowing anything changed.
    /// <para>It returns the file as one string, so it suits a report that fits one: <c>kronikol merge</c> writes its data
    /// file as a stream since 5.35.1 (plans/LARGE_SHARDS_MERGE_PLAN.md 5.6), the same bytes without holding them.</para>
    /// </remarks>
    public static string Serialize(MergeableReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        // Compressed when any shard was (MergeableReport.PayloadsCompressed).
        return ReportGenerator.SerializeReportJson(Model(report, report.PayloadsCompressed));
    }

    /// <summary>
    /// Writes the merged data file as plain JSON into <paramref name="destination"/>: what <see cref="Serialize"/> returns, byte
    /// for byte, written as it is made, so a merged report larger than one string can hold is written too.
    /// </summary>
    internal static void WritePlain(MergeableReport report, Stream destination)
    {
        ArgumentNullException.ThrowIfNull(report);
        ReportGenerator.SerializeReportJson(Model(report, report.PayloadsCompressed), destination);
    }

    /// <summary>
    /// Writes the merged data file compressed into <paramref name="destination"/> (plans/REPORT_FORMAT_PLAN.md 4.3): every
    /// payload as text, whatever the shards held (F28), in one zstd frame behind Kronikol's marker.
    /// </summary>
    internal static void WriteCompressed(MergeableReport report, Stream destination)
    {
        ArgumentNullException.ThrowIfNull(report);
        ReportGenerator.WriteCompressedReport(Model(report, compressPayloads: false), destination);
    }

    private static Dictionary<string, object?> Model(MergeableReport report, bool compressPayloads)
    {
        return ReportGenerator.BuildMergeableReportModel(
            report.Features,
            report.StartTime,
            report.EndTime,
            report.Diagrams.ToLookup(d => d.TestRuntimeId, d => d.CodeBehind),
            report.ComponentRelationships,
            // The serializer writes a JsonElement verbatim, which reconstitutes the map unchanged.
            report.InternalFlowSegments.ToDictionary(kvp => kvp.Key, kvp => (object)kvp.Value),
            report.WholeTestFlow.ToDictionary(kvp => kvp.Key, kvp => kvp.Value),
            report.WholeTestVisualization,
            report.CiMetadata,
            report.Diagnostics,
            report.Interactions.Length > 0 ? report.Interactions : null,
            // The version that ran the tests, not the one merging them.
            report.KronikolVersion,
            report.StepPaths,
            report.Annotations,
            // The shards' suite, not this machine's: the merge recomputes every stableId, so without it
            // a merged report's ids match neither its own shards nor a baseline promoted from it.
            suite: report.Suite,
            // And the shards' environment, for the same reason. Null here means "the shards did not
            // agree, or did not say", and the key is left out rather than filled in with the
            // environment of whatever machine happens to be collecting the artifacts.
            environment: report.Environment ?? RunEnvironment.Unrecorded,
            compressPayloads: compressPayloads,
            // The shards' own marks, never recomputed over the merged calls.
            warmUp: report.WarmUp,
            // The shards' parties, merged (#190); none when no shard declared anything.
            parties: report.Parties is { } rows ? new Kronikol.Parties.PartyTable(rows, report.ServiceId, Declared: true, []) : null,
            // The shards' rules, when they agree (#192): a query of the merged file templates routes as their runs did.
            shapeTemplates: report.ShapeTemplates,
            // Every run the report was merged from, so that whoever reads the file alone knows its own lines of the ledger (#230).
            runIds: report.RunIds,
            // And which of them are whose, where it holds several suites (#152).
            suites: report.Suites,
            // What the ids of its one suite's scenarios were before it was found (#194).
            suiteFoundSince: report.SuiteFoundSince,
            // What the shards agree on, so that a merge of this merge draws the same and asks the same server.
            reportOptions: ReportOptionsData.ToData(report.OptionsSet, report.PlantUmlServer, ReportGenerator.RecordingVersion),
            // And whose scenarios the merge knows of and has not (#231): the gate and the next merge of the file read none of theirs as gone.
            lacksTestsOf: report.LacksTestsOf);
    }

    /// <summary>
    /// Reads several mergeable report JSON files and merges them into one in-memory report, ready to
    /// <see cref="Render"/> and to <see cref="Serialize"/>. A shard names its attachment files relative to its own folder;
    /// each that is there is read as the absolute path of that file, which <see cref="Render"/> copies beside the report.
    /// A report whose run ran in several processes (a retry extension, a second step of a job) is merged with what the
    /// earlier ones ran: from their reports under <c>runs/</c> beside it, else with what the report says they failed.
    /// </summary>
    public static MergeableReport MergeFiles(IEnumerable<string> inputJsonPaths) => MergeFiles(inputJsonPaths, starting: null);

    /// <summary>
    /// <see cref="MergeFiles(IEnumerable{string})"/>, calling <paramref name="starting"/> with each file's index before it is
    /// read and with the count of files before they are merged, and <paramref name="alsoReading"/> with each report kept beneath one of
    /// them, so <c>kronikol merge</c> can say which phase ran out of memory and over which shard
    /// (plans/LARGE_SHARDS_MERGE_PLAN.md 5.7).
    /// </summary>
    internal static MergeableReport MergeFiles(IEnumerable<string> inputJsonPaths, Action<int>? starting, Action<string>? alsoReading = null)
    {
        var (given, readFrom) = (new List<GivenReport>(), new List<string>());
        foreach (var path in inputJsonPaths)
        {
            starting?.Invoke(given.Count);
            // Per file, so a failure names the file. A merge is handed N shards and the read threw from
            // whichever one was malformed, several frames away: `Failed to read a report: The format of
            // the HTTP method is invalid.` out of fifteen artifacts is not a diagnosis, it is a hunt.
            try
            {
                given.Add(new GivenReport(path, ReadShard(path)));
            }
            // InvalidOperationException too: a value of the wrong kind where an object belongs (a scenario that is a number)
            // reaches the element readers as one, and until 5.35.1 it left the merge unhandled.
            catch (Exception exception) when (exception is FormatException or System.Text.Json.JsonException or ArgumentException
                                                 or InvalidOperationException or Kronikol.Compression.ReportDecodeException)
            {
                throw new FormatException($"{path}: {exception.Message}", exception);
            }
        }

        if (given.Count == 0)
            throw new ArgumentException("No input report files were supplied.", nameof(inputJsonPaths));
        var reports = RunsOwnProcesses.PutTogether(given, file =>
        {
            alsoReading?.Invoke(file);
            return ReadShard(file);
        });
        starting?.Invoke(given.Count);
        // Every file it read, whatever came of it: a copy, or a report of whose scenarios each ran again.
        return MergeableReportMerger.Merge(reports) with { ReadFrom = [.. readFrom.Distinct(StringComparer.Ordinal)] };

        MergeableReport ReadShard(string path)
        {
            var report = MergeableReportReader.ReadFile(path);
            readFrom.AddRange(report.ReadFrom);
            PointAttachmentsAtTheirShard(report, Path.GetDirectoryName(Path.GetFullPath(path)) ?? "");
            return report;
        }
    }

    /// <summary>
    /// Convenience helper: reads several mergeable report JSON files, merges them, and renders the
    /// combined HTML report to <paramref name="outputPath"/>.
    /// </summary>
    public static string MergeFilesToHtml(IEnumerable<string> inputJsonPaths, string outputPath, string? title = null, ReportConfigurationOptions? options = null) =>
        Render(MergeFiles(inputJsonPaths), outputPath, title, options);

    /// <summary>
    /// Points a shard's attachments at its own folder. A shard names its files relative to the folder it was written to
    /// (<c>attachments/shot.png</c>), and the merged report is written elsewhere, where <see cref="Render"/> copies them. A
    /// link or an absolute path is left as it is. A file that is not there is pointed at too: left relative, it named
    /// whatever the merged report's own folder held under that name, which can be another shard's file of the same name
    /// (#148 F5).
    /// </summary>
    private static void PointAttachmentsAtTheirShard(MergeableReport report, string shardDirectory) =>
        ForEachAttachmentList(report, attachments => attachments.Select(attachment =>
        {
            if (attachment.IsUrl || Path.IsPathRooted(attachment.RelativePath))
                return attachment;
            try
            {
                return attachment with { RelativePath = Path.GetFullPath(Path.Combine(shardDirectory, attachment.RelativePath)) };
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                return attachment;
            }
        }).ToArray());

    /// <summary>
    /// Copies each file the merged report links into <c>attachments/</c> beside it and links the copy, as a run's generator
    /// does for its own (<see cref="ReportGenerator.CopyAttachmentsToReportsFolder"/>), the path read by the same rule
    /// (<see cref="AttachmentPlacement"/>). A file already in that folder (a merge written beside one of its shards) is
    /// linked where it is. A name another file holds there takes a number, so two shards' <c>shot.png</c> are both kept and
    /// nothing is written over; a file with the same bytes is reused. A file that is not there, or cannot be copied, keeps
    /// its path, and every such file is said in one <see cref="DiagnosticKind.AttachmentFailure"/> entry, put first on the
    /// report returned (#148): <c>kronikol query</c>'s <c>!</c> line shows the first entry of a kind, and a shard's own
    /// entry, about its own report, would otherwise stand for the merged report's.
    /// </summary>
    internal static MergeableReport CarryAttachments(MergeableReport report, string destinationDirectory)
    {
        var folder = Path.Combine(destinationDirectory, AttachmentPlacement.FolderName);
        var placed = new Dictionary<string, (string? Link, Exception? Error)>(StringComparer.FromComparison(AttachmentPlacement.PathComparison));
        var account = new AttachmentAccount(destinationDirectory);
        string[] bases = [destinationDirectory];
        ForEachAttachmentList(report, attachments => attachments.Select(attachment =>
        {
            var source = AttachmentPlacement.Classify(attachment, destinationDirectory, bases);
            switch (source.Kind)
            {
                case AttachmentPlacement.SourceKind.Link:
                    return attachment;
                case AttachmentPlacement.SourceKind.InReport:
                    return attachment with { RelativePath = source.Link, Problem = null };
                case AttachmentPlacement.SourceKind.Missing:
                    account.NotFound(source.Shown, source.Path, wasThere: false);
                    return attachment with { Problem = AttachmentProblem.NotFound };
                case AttachmentPlacement.SourceKind.Unusable:
                    account.NotUsable(source.Shown);
                    return attachment with { Problem = AttachmentProblem.NotUsable };
            }

            if (!placed.TryGetValue(source.Path, out var place))
                placed[source.Path] = place = Place(source.Path);
            if (place.Link is null)
            {
                account.NotCopied(source.Shown, place.Error!);
                return attachment with { Problem = AttachmentProblem.NotCopied };
            }

            return attachment with { RelativePath = place.Link, Problem = null };
        }).ToArray());

        return account.Describe() is { } message
            ? report with { Diagnostics = [new DiagnosticEntry(DiagnosticKind.AttachmentFailure, message), .. report.Diagnostics] }
            : report;

        (string? Link, Exception? Error) Place(string source)
        {
            try
            {
                Directory.CreateDirectory(folder);
                var stem = Path.GetFileNameWithoutExtension(source);
                var extension = Path.GetExtension(source);
                for (var n = 0; ; n++)
                {
                    var name = n == 0 ? stem + extension : $"{stem}-{n}{extension}";
                    var destination = Path.Combine(folder, name);
                    if (!File.Exists(destination))
                    {
                        File.Copy(source, destination);
                        return (AttachmentPlacement.FolderName + "/" + name, null);
                    }

                    if (SameBytes(source, destination))
                        return (AttachmentPlacement.FolderName + "/" + name, null);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return (null, ex);
            }
        }

        static bool SameBytes(string a, string b)
        {
            using var first = File.OpenRead(a);
            using var second = File.OpenRead(b);
            return first.Length == second.Length
                   && System.Security.Cryptography.SHA256.HashData(first).AsSpan().SequenceEqual(System.Security.Cryptography.SHA256.HashData(second));
        }
    }

    /// <summary>Replaces each attachment list of <paramref name="report"/>: the scenarios', the background steps' and the steps', sub-steps included.</summary>
    private static void ForEachAttachmentList(MergeableReport report, Func<FileAttachment[], FileAttachment[]> replace) =>
        AttachmentPlacement.ForEachList(report.Features.SelectMany(f => f.Scenarios), replace);
}
