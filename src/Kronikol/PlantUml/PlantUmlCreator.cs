using System.Buffers;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Text.Encodings.Web;
using System.Text.Json;
using Kronikol.Extensions;
using Kronikol.Tracking;

namespace Kronikol.PlantUml;

/// <summary>
/// Generates PlantUML sequence diagram source from <see cref="RequestResponseLog"/> entries.
/// Groups log entries by test ID and produces one or more PlantUML diagram fragments per test.
/// </summary>
public static partial class PlantUmlCreator
{
    /// <summary>
    /// The built-in note wrap width — how wide a note body is drawn before PlantUML breaks it at a
    /// space. <c>ReportConfigurationOptions.DiagramNoteWrapWidth</c> overrides it per report; this is
    /// the value every report shipped with, and the one that keeps existing output byte-identical.
    /// </summary>
    internal const int DefaultNoteWrapWidth = DiagramWidth.DefaultWrapWidthPx;
    /// <summary>
    /// Slice size for a genuinely form-url-encoded body, which has no whitespace for the engine to
    /// wrap at. It must stay under the note wrap width at ~9px/char: a chunk the engine has to break
    /// itself is broken mid-line, which can cut one of Kronikol's own inline colour tags in half.
    /// <c>DiagramNoteWrapWidth</c> is floored at <see cref="DiagramWidth.MinNoteWrapWidthPx"/> so that
    /// relationship holds at every configurable width, which is what lets this stay a constant.
    /// </summary>
    private const int MaxNoteChunkChars = 80;

    /// <summary>Exposes <see cref="MaxNoteChunkChars"/> to the test that pins it against the width floor.</summary>
    internal static int MaxNoteChunkCharsForTests => MaxNoteChunkChars;
    private const string EventNoteClass = "eventNote";
    public const int DefaultMaxEncodedDiagramLength = 2000;
    private const int MaxResponseNoteChunkLength = 15_000;
    private const int MaxEstimatedDiagramHeight = 12_000;
    private const int EstimatedArrowHeight = 45;
    private const int EstimatedNoteLineHeight = 18;

    /// <summary>
    /// How wide the participant row may grow before a diagram is split for width. Measured on real
    /// PlantUML, a sequence diagram of short-named participants grows about 78px each - 50 services
    /// drew 4035px and 60 drew 4817px, in ONE diagram, because encoded length and estimated height
    /// were the only split guards and neither is reached by a test that is merely wide. The budget
    /// sits below <see cref="DiagramWidth.PlantUmlLimitSize"/> to leave room for the arrow labels and
    /// notes drawn between the lifelines.
    /// </summary>
    private const int MaxParticipantRowWidthPx = 3400;

    /// <summary>Per-character contribution of a participant's drawn name to the row width.</summary>
    private const int ParticipantPxPerChar = 7;

    /// <summary>Fixed per-participant cost: the box padding and the gap to the next lifeline.</summary>
    private const int ParticipantBoxPaddingPx = 20;

    /// <summary>No participant box is narrower than this however short its name is.</summary>
    private const int MinParticipantWidthPx = 80;

    public static string[] DefaultExcludedHeaders => ["Cache-Control", "Pragma"];

    /// <summary>
    /// The entry header a message's key travels in (plans/KAFKA_INTERCEPTION_AND_TRACE_PLAN.md 4.4, #167). A note draws
    /// it above the body as a line of its own, <see cref="NoteKeyLabel"/> and the key, which the page's header toggle
    /// leaves in place: the key was part of a Kafka note's content before the value became its body.
    /// </summary>
    internal const string MessageKeyHeader = "kafka-key";

    /// <summary>The start of a note's key line: markup a payload cannot carry, since its <c>&lt;</c> is escaped.</summary>
    internal const string NoteKeyLabel = "<b>Key</b> ";

    private static readonly ConcurrentDictionary<string, string> AliasCache = new();

    // The defaults of GetPlantUmlImageTagsPerTestId that the diagram fetcher, which calls the internal overload, keeps.
    internal const string DefaultServerRendererUrl = "https://www.plantuml.com/plantuml/png";
    internal const int DefaultMaxUrlLength = 100;

    public static IEnumerable<PlantUmlForTest> GetPlantUmlImageTagsPerTestId(
        IEnumerable<RequestResponseLog>? requestResponses,
        string plantUmlServerRendererUrl = DefaultServerRendererUrl,
        Func<string, string>? requestPreFormattingProcessor = null,
        Func<string, string>? requestPostFormattingProcessor = null,
        Func<string, string>? responsePreFormattingProcessor = null,
        Func<string, string>? responsePostFormattingProcessor = null,
        Func<string, string>? requestMidFormattingProcessor = null,
        Func<string, string>? responseMidFormattingProcessor = null,
        string[]? excludedHeaders = null,
        int maxUrlLength = DefaultMaxUrlLength,
        bool separateSetup = false,
        bool highlightSetup = true,
        string? setupHighlightColor = null,
        bool lazyLoadImages = true,
        FocusEmphasis focusEmphasis = FocusEmphasis.Bold,
        FocusDeEmphasis focusDeEmphasis = FocusDeEmphasis.LightGray,
        string? plantUmlTheme = null,
        bool internalFlowTracking = false,
        int maxEncodedDiagramLength = DefaultMaxEncodedDiagramLength,
        int truncateNotesAfterLines = 0,
        bool excludeAllHeaders = false,
        bool sequenceDiagramArrowColors = true,
        bool sequenceDiagramParticipantColors = false,
        Dictionary<string, string>? dependencyColors = null,
        Dictionary<string, string>? serviceTypeOverrides = null,
        GraphQlBodyFormat graphQlBodyFormat = GraphQlBodyFormat.FormattedWithMetadata,
        bool clientSideSplitting = false,
        bool collapseConsecutiveIdenticalCalls = false,
        int collapseThreshold = 2,
        int? maxArrowsPerDiagram = null,
        int diagramNoteWrapWidth = DefaultNoteWrapWidth,
        bool systemUiFont = false) =>
        GetPlantUmlImageTagsPerTestIdCore(requestResponses, plantUmlServerRendererUrl, requestPreFormattingProcessor,
            requestPostFormattingProcessor, responsePreFormattingProcessor, responsePostFormattingProcessor,
            requestMidFormattingProcessor, responseMidFormattingProcessor, excludedHeaders, maxUrlLength, separateSetup,
            highlightSetup, setupHighlightColor, lazyLoadImages, focusEmphasis, focusDeEmphasis, plantUmlTheme,
            internalFlowTracking, maxEncodedDiagramLength, truncateNotesAfterLines, excludeAllHeaders,
            sequenceDiagramArrowColors, sequenceDiagramParticipantColors, dependencyColors, serviceTypeOverrides,
            graphQlBodyFormat, clientSideSplitting, collapseConsecutiveIdenticalCalls, collapseThreshold,
            maxArrowsPerDiagram, diagramNoteWrapWidth, systemUiFont, roles: null);

    // The public method above with the run's roles (#228): an optional parameter added to a public method is a binary
    // break, and the roles are the report generator's to give, so they come in here.
    internal static IEnumerable<PlantUmlForTest> GetPlantUmlImageTagsPerTestIdCore(
        IEnumerable<RequestResponseLog>? requestResponses,
        string plantUmlServerRendererUrl,
        Func<string, string>? requestPreFormattingProcessor,
        Func<string, string>? requestPostFormattingProcessor,
        Func<string, string>? responsePreFormattingProcessor,
        Func<string, string>? responsePostFormattingProcessor,
        Func<string, string>? requestMidFormattingProcessor,
        Func<string, string>? responseMidFormattingProcessor,
        string[]? excludedHeaders,
        int maxUrlLength,
        bool separateSetup,
        bool highlightSetup,
        string? setupHighlightColor,
        bool lazyLoadImages,
        FocusEmphasis focusEmphasis,
        FocusDeEmphasis focusDeEmphasis,
        string? plantUmlTheme,
        bool internalFlowTracking,
        int maxEncodedDiagramLength,
        int truncateNotesAfterLines,
        bool excludeAllHeaders,
        bool sequenceDiagramArrowColors,
        bool sequenceDiagramParticipantColors,
        Dictionary<string, string>? dependencyColors,
        Dictionary<string, string>? serviceTypeOverrides,
        GraphQlBodyFormat graphQlBodyFormat,
        bool clientSideSplitting,
        bool collapseConsecutiveIdenticalCalls,
        int collapseThreshold,
        int? maxArrowsPerDiagram,
        int diagramNoteWrapWidth,
        bool systemUiFont,
        DiagramRoles? roles)
    {
        excludedHeaders ??= DefaultExcludedHeaders;
        DiagramWidth.ValidateNoteWrapWidth(diagramNoteWrapWidth);

        var requestsResponseByTraceIdAndTest = requestResponses?.GroupBy(x => x.TestId);

        var plantUmlPerTestName = requestsResponseByTraceIdAndTest?
            .AsParallel()
            .AsOrdered()
            .Select(testTraces =>
        {
            var traces = testTraces.ToList();

            // A marker drawn before a test's first call carries the test's id as its name.
            var testName = (testTraces.FirstOrDefault(t => !t.IsDiagramMarker) ?? testTraces.First()).TestName;
            var results = CreatePlantUml(
                traces, 
                requestPreFormattingProcessor,
                requestPostFormattingProcessor,
                responsePreFormattingProcessor,
                responsePostFormattingProcessor,
                requestMidFormattingProcessor,
                responseMidFormattingProcessor,
                excludedHeaders, 
                maxUrlLength,
                separateSetup,
                highlightSetup,
                setupHighlightColor,
                focusEmphasis,
                focusDeEmphasis,
                plantUmlTheme,
                internalFlowTracking,
                maxEncodedDiagramLength,
                truncateNotesAfterLines,
                excludeAllHeaders,
                sequenceDiagramArrowColors,
                sequenceDiagramParticipantColors,
                dependencyColors,
                serviceTypeOverrides,
                graphQlBodyFormat,
                clientSideSplitting,
                collapseConsecutiveIdenticalCalls,
                collapseThreshold,
                maxArrowsPerDiagram,
                diagramNoteWrapWidth,
                systemUiFont,
                roles);
            var imageTags = results.Select(x => x.GetPlantUmlImageTag(plantUmlServerRendererUrl, lazyLoadImages)).ToArray();
            return new PlantUmlForTest(testTraces.Key, testName, results.Select(result => (result.PlantUml, result.PlantUmlEncoded)), testTraces.ToList(), imageTags);
        });

        return plantUmlPerTestName?.AsEnumerable() ?? [];
    }

    // The test's boundary among its markers: the last that says it replaces an earlier one (at most one a step or a client drew, and the first explicit
    // StartAction() after it), else the first, which is how a capture from before they said so reads, with a marker for each client and each explicit call.
    private static int BoundaryIndex(List<RequestResponseLog> traces)
    {
        var replacing = traces.FindLastIndex(t => t.IsActionStart && t.PlantUml == DefaultTrackingDiagramOverride.ReplacesBoundary);
        return replacing >= 0 ? replacing : traces.FindIndex(t => t.IsActionStart);
    }

    /// <summary>
    /// The places of the records that the verbosity of the phase they were made in leaves out (<see cref="PhaseVariant.Skip"/>). A call and its answer go
    /// together, as its request says: the answer can come after the boundary, and the tracker the SQL client packages share says so on the request alone.
    /// </summary>
    private static HashSet<int> LeftOut(List<RequestResponseLog> traces, int actionStartIndex)
    {
        var leftOut = new HashSet<int>();
        var calls = new Dictionary<Guid, bool>();
        for (var i = 0; i < traces.Count; i++)
        {
            var trace = traces[i];
            if (trace.IsDiagramMarker)
                continue;

            var skip = (i > actionStartIndex ? trace.ActionVariant : trace.SetupVariant) is { Skip: true };
            if (trace.Type == RequestResponseType.Request)
                calls[trace.RequestResponseId] = skip;
            else if (calls.TryGetValue(trace.RequestResponseId, out var callSkipped))
                skip = callSkipped;

            if (skip)
                leftOut.Add(i);
        }

        return leftOut;
    }

    private static PlantUmlResult[] CreatePlantUml(
        List<RequestResponseLog> tracesForTest,
        Func<string, string>? requestPreFormattingProcessor,
        Func<string, string>? requestPostFormattingProcessor,
        Func<string, string>? responsePreFormattingProcessor,
        Func<string, string>? responsePostFormattingProcessor,
        Func<string, string>? requestMidFormattingProcessor,
        Func<string, string>? responseMidFormattingProcessor,
        string[] excludedHeaders,
        int maxUrlLength,
        bool separateSetup,
        bool highlightSetup,
        string? setupHighlightColor,
        FocusEmphasis focusEmphasis,
        FocusDeEmphasis focusDeEmphasis,
        string? plantUmlTheme,
        bool internalFlowTracking,
        int maxEncodedDiagramLength,
        int truncateNotesAfterLines = 0,
        bool excludeAllHeaders = false,
        bool sequenceDiagramArrowColors = true,
        bool sequenceDiagramParticipantColors = false,
        Dictionary<string, string>? dependencyColors = null,
        Dictionary<string, string>? serviceTypeOverrides = null,
        GraphQlBodyFormat graphQlBodyFormat = GraphQlBodyFormat.FormattedWithMetadata,
        bool clientSideSplitting = false,
        bool collapseConsecutiveIdenticalCalls = false,
        int collapseThreshold = 2,
        int? maxArrowsPerDiagram = null,
        int diagramNoteWrapWidth = DefaultNoteWrapWidth,
        bool systemUiFont = false,
        DiagramRoles? roles = null)
    {
        // A boundary that another replaced is not on the page, so nothing below sees it: it would end a run of identical calls.
        var boundary = BoundaryIndex(tracesForTest);
        tracesForTest = tracesForTest.Where((t, i) => !t.IsActionStart || i == boundary).ToList();

        // With no partition to draw, the boundary is not on the page, so it must not end a run of identical calls.
        // Nor with a call that takes its phase variant from its place: there it is on the page after all.
        var heldBoundary = !separateSetup && collapseConsecutiveIdenticalCalls && !tracesForTest.Any(t => t.SetupVariant is not null || t.ActionVariant is not null)
            ? BoundaryIndex(tracesForTest) : -1;
        var afterBoundary = heldBoundary >= 0 ? tracesForTest.Skip(heldBoundary + 1).Where(t => !t.IsActionStart).ToList() : [];
        var boundaryMarker = heldBoundary >= 0 ? tracesForTest[heldBoundary] : null;
        if (boundaryMarker is not null)
            tracesForTest = tracesForTest.Where(t => !t.IsActionStart).ToList();

        // Collapse poll/retry bursts and apply the arrow cap before rendering (no-op when both are off).
        var collapsed = SequenceCollapser.Apply(tracesForTest, collapseConsecutiveIdenticalCalls, collapseThreshold, maxArrowsPerDiagram);
        tracesForTest = collapsed.Traces;
        var omittedPairs = collapsed.OmittedPairs;
        if (tracesForTest.Count == 0 || tracesForTest.All(t => t.IsActionStart))
            return [];

        if (boundaryMarker is not null)
        {
            var kept = tracesForTest.ToHashSet();
            var next = afterBoundary.FirstOrDefault(kept.Contains);
            tracesForTest = [.. tracesForTest];
            tracesForTest.Insert(next is null ? tracesForTest.Count : tracesForTest.IndexOf(next), boundaryMarker);
        }

        var builder = new DiagramBuilder(tracesForTest, plantUmlTheme, clientSideSplitting ? int.MaxValue : maxEncodedDiagramLength,
            sequenceDiagramArrowColors, sequenceDiagramParticipantColors, dependencyColors, serviceTypeOverrides,
            diagramNoteWrapWidth, systemUiFont, roles);

        // The boundary draws nothing: a diagram split at the last call before it would leave one more, empty.
        var lastTrace = tracesForTest.Last(t => !t.IsActionStart);

        var currentlyOverriding = false;
        var hasActionStart = separateSetup && tracesForTest.Any(t => t.IsActionStart);

        var actionStartIndex = BoundaryIndex(tracesForTest);
        // What the suite's SetupVerbosity leaves out draws nothing, so a partition for that alone would be an empty box.
        var leftOut = LeftOut(tracesForTest, actionStartIndex);
        var hasSetupTraces = hasActionStart && tracesForTest
            .Take(actionStartIndex)
            .Where((t, i) => !t.IsDiagramMarker && !leftOut.Contains(i))
            .Any();
        var setupPartitionClosed = false;
        var effectiveColor = setupHighlightColor ?? DiagramLook.SetupFill;
        var partitionLine = highlightSetup ? $"partition {effectiveColor} Setup" : "partition Setup";
        var isInActionPhase = actionStartIndex < 0; // no IsActionStart marker → everything is action

        // The last real (non-marker) trace before the StartAction marker. A narration marker
        // (step bar, assertion note, row band) past this point belongs to the action that is
        // about to begin and closes the setup partition; one at or before it is setup content
        // and renders inside the partition.
        var lastSetupTraceIndex = -1;
        for (var i = actionStartIndex - 1; i >= 0; i--)
        {
            var t = tracesForTest[i];
            if (!t.IsDiagramMarker)
            {
                lastSetupTraceIndex = i;
                break;
            }
        }

        var traceIndex = -1;
        foreach (var trace in tracesForTest)
        {
            traceIndex++;
            if (trace.IsActionStart)
            {
                if (traceIndex == actionStartIndex)
                {
                    builder.ClosePartition();
                    setupPartitionClosed = true;
                    isInActionPhase = true;
                }
                continue;
            }

            if (trace.IsOverrideStart && currentlyOverriding)
            {
                Debug.Write("Ignoring an override as you're already overriding");
                continue;
            }

            // A step bar, an assertion note, a row band and a fragment somebody inserts are whole in their first half and stand in
            // for nothing between the two, so they open no block and their second half closes none. Two flows of one test log theirs
            // interleaved: taken for blocks, the second one's was ignored, a call logged between the halves was not drawn, and one
            // logged inside a block a test had opened itself ended that block (#206). A test can give its own block any kind.
            if (trace.IsOverrideEnd && trace.IsWhole)
            {
                if (!currentlyOverriding)
                    builder.Append(trace.PlantUml ?? "");
                continue;
            }

            if (trace.IsOverrideEnd)
            {
                currentlyOverriding = false;
                builder.Append(trace.PlantUml ?? "");
                continue;
            }

            if (trace.IsOverrideStart)
            {
                if (hasActionStart && !setupPartitionClosed)
                {
                    // A Custom override marks the setup/action boundary and always closes the
                    // partition. A narration marker is scenario content: with real setup traces
                    // still to come it renders inside the partition (opening it if needed —
                    // BDD adapters emit the GIVEN step bar before the first setup call); past
                    // the last real setup trace it belongs to the imminent action and closes
                    // the partition like the boundary override does.
                    var isNarrationMarker = trace.MarkerKind
                        is DiagramMarkerKind.Step or DiagramMarkerKind.Assertion or DiagramMarkerKind.Row;
                    if (!isNarrationMarker || traceIndex > lastSetupTraceIndex)
                    {
                        builder.ClosePartition();
                        setupPartitionClosed = true;
                    }
                    else if (hasSetupTraces && !builder.HasOpenPartition)
                    {
                        builder.OpenPartition(partitionLine);
                    }
                }
                currentlyOverriding = !trace.IsWhole;
                builder.Append(trace.PlantUml ?? "");
                continue;
            }

            if (currentlyOverriding)
                continue;

            if (leftOut.Contains(traceIndex))
                continue;

            if (hasSetupTraces && !builder.HasOpenPartition && !setupPartitionClosed)
                builder.OpenPartition(partitionLine);

            // Resolve phase variant: pick Setup or Action variant based on position relative to IsActionStart
            var activeVariant = isInActionPhase ? trace.ActionVariant : trace.SetupVariant;
            var effectiveMethod = activeVariant?.Method ?? trace.Method;
            var effectiveUri = activeVariant?.Uri ?? trace.Uri;
            var effectiveContent = activeVariant is not null ? activeVariant.Content : trace.Content;
            var effectiveHeaders = activeVariant?.Headers ?? trace.Headers;

            var serviceShortName = SanitizePlantUmlAlias(trace.ServiceName);
            var callerShortName = SanitizePlantUmlAlias(trace.CallerName);
            builder.UseParticipants(callerShortName, trace.CallerName, serviceShortName, trace.ServiceName);
            var content = effectiveContent ?? string.Empty;

            switch (trace.Type)
            {
                case RequestResponseType.Request when trace.IsUserAction:
                {
                    // A user action: one arrow from the actor to the service, labelled with the action,
                    // no response arrow. Its detail (full title / locator) is the note.
                    // The label is the tracker's own words for the step, which can quote a locator or the text
                    // typed into a field: loader markup in it is escaped (EscapeLoaderMarkup), the rest is not.
                    // Its own backslashes are escaped before its line breaks become `\n` (EscapeOneLineMarkup).
                    var actionLabel = EscapeOneLineMarkup((effectiveMethod.Value?.ToString() ?? "action").Replace("\r", string.Empty)).Replace("\n", "\\n");
                    var actionCategory = trace.CallerDependencyCategory ?? Constants.DependencyCategories.User;
                    var actionColor = builder.GetArrowColor(trace.CallerName, actionCategory, trace.CallerName, actionCategory);
                    var actionPrefix = $"{callerShortName} -{actionColor}> {serviceShortName}: ";
                    // A long Playwright locator or action description is one message statement, and the
                    // engine abandons the whole diagram past 2000 characters. Wrapped before it is
                    // capped, not after: the `\n` escapes are two characters each and count against the
                    // cap. This is the one message label in the codebase that is neither chunked nor
                    // constant, and real Java PlantUML does not wrap arrow labels at any width, so the
                    // breaks have to be in the source (DiagramWidth).
                    actionLabel = DiagramWidth.Wrap(actionLabel, DiagramWidth.MaxLabelLineChars);
                    actionLabel = PlantUmlStatementLimits.TruncateLabel(
                        actionLabel, PlantUmlStatementLimits.MaxMessageStatementChars - actionPrefix.Length);
                    builder.AppendLine($"{actionPrefix}{actionLabel}");
                    builder.AddArrowHeight();

                    if (!string.IsNullOrWhiteSpace(content))
                    {
                        // The UI detail is a note body, but it never passed through FormatNoteContent,
                        // so it got neither the creole neutralisation every request/response note has
                        // nor the unbreakable-run bound — a locator with no whitespace in it drew the
                        // diagram thousands of pixels wide, and a `**` in a detail string styled the
                        // text instead of showing.
                        var actionNote = WrapUnbreakableRuns(EscapeCreoleMarkup(
                            TruncateNoteContent(content, truncateNotesAfterLines)));
                        builder.AppendLine($"note left");
                        builder.AppendLine(actionNote);
                        builder.AppendLine("end note");
                        builder.AddNoteHeight(actionNote);
                    }

                    break;
                }
                case RequestResponseType.Request:
                {
                    if (requestPreFormattingProcessor is not null)
                        content = requestPreFormattingProcessor(content);

                    var noteContent = FormatNoteContent(excludeAllHeaders ? KeyHeaderOnly(effectiveHeaders) : effectiveHeaders, content, excludedHeaders, RequestResponseType.Request, requestMidFormattingProcessor, trace.FocusFields, focusEmphasis, focusDeEmphasis, graphQlBodyFormat, keepNulls: Constants.DependencyCategories.IsStatementShaped(trace.DependencyCategory));

                    if (requestPostFormattingProcessor is not null)
                        noteContent = requestPostFormattingProcessor(noteContent);

                    var fullPathAndQuery = RecordedUri.PathAndQuery(effectiveUri);
                    var pathAndQuery = fullPathAndQuery;
                    if (pathAndQuery.Length > maxUrlLength)
                        pathAndQuery = string.Join("\\n        ", pathAndQuery.ChunksUpTo(maxUrlLength));

                    var requestLabel = $"{effectiveMethod.Value}: {pathAndQuery}";

                    // An anonymous operation is named by its root fields (Q13), and a GET by its query string.
                    var graphQlLabel = (GraphQlOperationReader.FromBody(effectiveContent)
                        ?? (string.IsNullOrEmpty(effectiveContent) ? GraphQlOperationReader.FromQueryString(effectiveUri.OriginalString) : null))?.Label;
                    if (graphQlLabel is not null)
                        requestLabel = $"{requestLabel}\\n({graphQlLabel})";

                    // The method and path are captured text; escaped whole, after the display breaks and before the
                    // cap, so the cap measures what is written and the link markup added below stays live.
                    requestLabel = EscapeCapturedLabel(requestLabel);

                    var arrowColor = builder.GetArrowColor(trace.ServiceName, trace.DependencyCategory, trace.CallerName, trace.CallerDependencyCategory);
                    var requestPrefix = $"{callerShortName} -{arrowColor}> {serviceShortName}: ";

                    // `maxUrlLength` decides where the label *wraps for display*, not how long it may get:
                    // a 5,300-character Redis DELETE path became 53 display chunks joined by a literal
                    // `\n        ` and one 5,410-character statement, which the engine refuses outright.
                    // Cap against the real statement, counting the prefix and the internal-flow link that
                    // wraps the label — cutting inside `[[…]]` would leave the link unclosed. Inside the link the
                    // cap is lower: the Chromium worker BrowserJs renders in overflows its stack parsing a long
                    // link and loses the whole diagram (MaxLinkedLabelChars). The link, and its id, always stay.
                    var linkWrapperLength = internalFlowTracking ? $"[[#iflow-{trace.RequestResponseId} ]]".Length : 0;
                    var labelBudget = PlantUmlStatementLimits.MaxMessageStatementChars - requestPrefix.Length - linkWrapperLength;
                    if (internalFlowTracking)
                        labelBudget = Math.Min(labelBudget, PlantUmlStatementLimits.MaxLinkedLabelChars);
                    var cappedLabel = PlantUmlStatementLimits.TruncateLabel(requestLabel, labelBudget);
                    var labelWasTruncated = cappedLabel.Length != requestLabel.Length;
                    requestLabel = cappedLabel;

                    if (internalFlowTracking)
                        requestLabel = $"[[#iflow-{trace.RequestResponseId} {requestLabel}]]";

                    if (trace.CollapsedCount > 1)
                    {
                        var loopLabel = trace.CollapsedSummary is { Length: > 0 } summary
                            ? $"loop ×{trace.CollapsedCount} · {summary}"
                            : $"loop ×{trace.CollapsedCount}";
                        builder.OpenLoop(PlantUmlStatementLimits.TruncateStatement(loopLabel, PlantUmlStatementLimits.MaxBlockLabelChars),
                            trace.RequestResponseId);
                    }

                    builder.AppendLine($"{requestPrefix}{requestLabel}");
                    builder.AddArrowHeight();

                    // For a DELETE with no body the path *is* the payload, so a truncated label must not be
                    // the only record of what was called. Note bodies are uncapped and already chunked for
                    // wrapWidth, so the whole path stays visible, searchable and copyable there.
                    if (labelWasTruncated)
                        noteContent = AppendFullPathToNote(noteContent, fullPathAndQuery);

                    if (!string.IsNullOrEmpty(noteContent))
                    {
                        var truncatedContent = TruncateNoteContent(noteContent, truncateNotesAfterLines);
                        var noteSide = trace.NoteOnRight ? "right" : "left";
                        builder.AppendLine($"note{GetNoteClass(trace.MetaType)} {noteSide}");
                        builder.AppendLine(truncatedContent);
                        builder.AppendLine("end note");
                        builder.AddNoteHeight(truncatedContent);
                    }

                    break;
                }
                case RequestResponseType.Response:
                {
                    if (responsePreFormattingProcessor is not null)
                        content = responsePreFormattingProcessor(content);

                    // A failed answer's reason opens its note. A body in the reason's own words, which the SQL family and
                    // the OTLP tap answer a failure with, is not drawn again under it.
                    var reason = string.IsNullOrWhiteSpace(trace.Error) ? null : trace.Error;
                    if (reason is not null && SaysTheReason(content, reason))
                        content = string.Empty;

                    var noteContent = FormatNoteContent(excludeAllHeaders ? KeyHeaderOnly(effectiveHeaders) : effectiveHeaders, content, excludedHeaders, RequestResponseType.Response, responseMidFormattingProcessor, trace.FocusFields, focusEmphasis, focusDeEmphasis, keepNulls: Constants.DependencyCategories.IsStatementShaped(trace.DependencyCategory), reason: reason);

                    if (responsePostFormattingProcessor is not null)
                        noteContent = responsePostFormattingProcessor(noteContent);

                    AppendResponseNoteContent(builder, noteContent, trace, serviceShortName, callerShortName, internalFlowTracking, truncateNotesAfterLines, clientSideSplitting);
                    if (builder.OpenLoopRequestResponseId == trace.RequestResponseId)
                        builder.CloseLoop();
                    break;
                }
            }

            builder.IncrementStep();

            // The participant guard is deliberately NOT gated on clientSideSplitting, unlike the other
            // two. Encoded length and estimated height both change with note state, which is why
            // BrowserJs leaves them to the browser to re-derive after every toggle; the number of
            // participants a diagram draws does not, so splitting on it server-side is stable and is
            // the only thing that bounds the default renderer's width. Measured before it existed: a
            // test touching 60 services drew one 4 817px diagram, and 120 drew 6 382px — with names as
            // short as "Service37" and no split guard reached, because the diagram was neither long
            // nor tall, only wide.
            var splitForWidth = builder.ParticipantRowExceedsMaxWidth;
            var splitForSize = !clientSideSplitting
                && (builder.EncodedDiagramExceedsMaxLength || builder.EstimatedHeightExceedsMax);
            if ((splitForWidth || splitForSize) && !builder.HasOpenLoop && trace != lastTrace)
                builder.FinishAndStartNewDiagram(reopenSetupLater: true);
        }

        builder.CloseLoop();
        if (omittedPairs > 0)
        {
            builder.AppendLine($"...+{omittedPairs} more call{(omittedPairs == 1 ? "" : "s")} omitted (MaxArrowsPerDiagram)...");
            builder.AddArrowHeight();
        }

        builder.FinishAndStartNewDiagram();
        return builder.GetResults();
    }

    /// <summary>
    /// Adds the untruncated request path to the note beside the arrow, chunked the way every other note
    /// value is so <c>skinparam wrapWidth</c> can break it. Kronikol's own header label
    /// (<see cref="NotePalette.HeaderTag"/>) is added after escaping, like the header tags, so it stays live
    /// markup rather than printed text.
    /// </summary>
    internal static string AppendFullPathToNote(string noteContent, string pathAndQuery)
    {
        // Marked after escaping, so the marker stays unescaped and is provably Kronikol's own. One
        // URL chopped into 80-character display lines rejoins to the URL.
        var chunks = pathAndQuery.ChunksUpTo(MaxNoteChunkChars).Select(EscapeCreoleMarkup).ToArray();
        for (var i = 0; i < chunks.Length - 1; i++) chunks[i] += DiagramWidth.JoinMarker;
        var block = NotePalette.HeaderTag + "[Full path]" + Environment.NewLine + string.Join(Environment.NewLine, chunks);
        return string.IsNullOrEmpty(noteContent)
            ? block
            : noteContent + Environment.NewLine + Environment.NewLine + block;
    }

    private static string GetNoteClass(RequestResponseMetaType metaType) =>
        metaType == RequestResponseMetaType.Event ? $"<<{EventNoteClass}>>" : "";

    // Note bodies carry the payload's backslash bytes verbatim. PlantUML block
    // notes render backslash sequences literally (probed against plantuml.js
    // 1.2026.6 and the IKVM jar, with and without teoz): the ONLY consumed
    // sequence is \t, rendered as a real tab, and the final \t pair of any
    // backslash run is consumed. The pre-3.0.62 blanket backslash doubling
    // therefore displayed \\n for a wire \n while still losing tabs, and was
    // removed. A zero-width space between the backslash and the t keeps both,
    // and every reader drops it (DIAGRAM_COLOURS_PLAN §12.5).

    /// <summary>
    /// Neutralises PlantUML creole markup a captured payload happens to contain, so a note shows the bytes
    /// that went over the wire rather than PlantUML's reading of them. Creole consumes its own markers:
    /// a line carrying two <c>--</c> (SQL comments in a one-line BigQuery job body), two <c>//</c> (two URLs),
    /// two <c>**</c>, <c>__</c> or <c>""</c> loses both markers and gets the span between them restyled, and a
    /// tag PlantUML knows — <c>&lt;b&gt;</c>, <c>&lt;color:red&gt;</c> — is swallowed wherever it appears.
    /// A <c>~</c> in front of a marker character makes PlantUML print it instead.
    /// <para>
    /// Only what PlantUML would actually consume is escaped: a marker needs a partner on the same line to
    /// style anything, so a lone <c>https://</c> is left exactly as captured. Kronikol's own markup — the
    /// gray header tags, the binary placeholder, focus emphasis — is added after this runs and is never escaped.
    /// </para>
    /// <para>
    /// A <c>&lt;</c> opening an OpenIconic icon (<c>&lt;&amp;name&gt;</c>), an emoji (<c>&lt;:name:&gt;</c>)
    /// or a sprite (<c>&lt;$name&gt;</c>) is escaped too, see <see cref="EscapeLoaderMarkup"/>: the first two
    /// make the engine load a bundle the report's renderers cannot, and a sprite drops the text.
    /// </para>
    /// <para>
    /// PlantUML's preprocessor reads the text before creole does (3.30.1). A line opening with <c>'</c> is a
    /// comment and vanishes; <c>/'</c> opens a block comment; a line opening with <c>!</c> is a directive, and
    /// under the Java renderer <c>!include</c> draws a local file into the report; <c>%name(</c> is a builtin
    /// call anywhere in a line (<c>%date()</c> paints the date); a line reading <c>end note</c> can close the
    /// note; <c>{{</c> alone opens an embedded diagram. Under the Java renderer a line opening with
    /// <c>@end</c> or <c>@start</c> ends the diagram, and a line ending in an odd run of <c>\</c> is joined to
    /// the next. Creole takes a literal <c>~</c> as its escape, a line opening with <c>=</c>, <c>|</c> or
    /// <c>..</c> as a heading, a table or a separator, <c>&lt;&lt;x&gt;&gt;</c> as guillemets and
    /// <c>&amp;#39;</c> as a character reference. Each such character is written as its code point,
    /// <c>&lt;U+hhhh&gt;</c>, which both engines paint as the one character and act on no further (measured:
    /// <c>plans/DIAGRAM_COLOURS_PLAN.harness/preproc-probe.js</c>). The reference is the exception: under the
    /// note wrap width the engine decodes code points before references, so a zero-width space after its
    /// <c>&amp;</c> breaks it instead. <c>~=</c> and <c>~|</c> are no escapes: the engine paints their tilde.
    /// Every reader that turns note source back into text decodes the code points and drops the zero-width
    /// space: copy, the YAML view, search.
    /// </para>
    /// </summary>
    internal static string EscapeCreoleMarkup(string text)
    {
        if (string.IsNullOrEmpty(text)) return text;

        var sb = new StringBuilder(text.Length + text.Length / 16);
        var lineStart = 0;
        while (lineStart <= text.Length)
        {
            var newline = text.IndexOf('\n', lineStart);
            var lineEnd = newline < 0 ? text.Length : newline;
            EscapeCreoleLine(text.AsSpan(lineStart, lineEnd - lineStart), sb);
            if (newline < 0) break;
            sb.Append('\n');
            lineStart = newline + 1;
        }
        return sb.ToString();
    }

    /// <summary>Doubled characters creole reads as a span delimiter, plus <c>[[</c> for a link.</summary>
    private const string CreolePairChars = "/*_-\"[";

    private static void EscapeCreoleLine(ReadOnlySpan<char> line, StringBuilder sb)
    {
        // A marker only styles anything when the line gives it a partner, so decide per line which of them
        // are live. Escaping the rest would only add invisible `~` noise to the .puml a reader may open.
        Span<bool> live = stackalloc bool[CreolePairChars.Length];
        for (var k = 0; k < CreolePairChars.Length; k++)
        {
            // `[[…]]` needs its closing half; every other marker pairs with a second copy of itself.
            live[k] = CreolePairChars[k] == '['
                ? Occurrences(line, '[') >= 1 && line.IndexOf("]]".AsSpan()) >= 0
                : Occurrences(line, CreolePairChars[k]) >= 2;
        }

        var contentStart = ContentStart(line);
        var trailingBackslash = OddTrailingBackslash(line);
        var commentEnd = ClosingCommentQuote(line);
        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];
            var pairIndex = CreolePairChars.IndexOf(c);
            var isPair = pairIndex >= 0 && live[pairIndex] && i + 1 < line.Length && line[i + 1] == c;

            if (i == contentStart && !isPair)
            {
                // What the preprocessor, the block reader and creole's line markup act on. Escaped where the
                // content starts, not only at column 0, so a reader that trims the line exposes nothing.
                if (LineStartEscape(line, i, creole: true) is { } escaped)
                {
                    sb.Append(escaped);
                    continue;
                }

                // A bullet or a numbered item: creole eats the marker and restyles the line. `~` escapes both.
                if (c is '*' or '#') AppendTilde(sb);
            }

            if (isPair)
            {
                AppendTilde(sb);
                sb.Append(c);
                AppendTilde(sb);
                sb.Append(c);
                i++;
                continue;
            }

            if (c == '\r' && i < line.Length - 1)
            {
                // A carriage return that ends no line here ends one for the Java engine's preprocessor, so the text
                // after it met none of the line-start escapes: `x<CR>!include <path>` drew the file (§12.5).
                sb.Append(CodePoint(c));
                continue;
            }

            if (c == '<' && OpensCodePoint(line, i))
            {
                // A captured `<U+hhhh>`: both engines decode it after `~<` and after `<U+003C>` alike, and paint the
                // character. A zero-width space after the `<` leaves it text; every reader drops the space (§12.5).
                sb.Append(CodePoint(c)).Append(ZeroWidthSpace);
                continue;
            }

            if (c == 't' && sb.Length > 0 && sb[^1] == '\\')
            {
                // Both engines draw `\t` in a note as a tab, the last pair of a run of backslashes included.
                sb.Append(ZeroWidthSpace);
            }

            if (i == trailingBackslash
                || i == commentEnd
                || c == '~'
                || (c == '%' && IsBuiltinCall(line, i))
                || (c == '<' && OpensGuillemets(line, i)))
            {
                // A payload's own tilde is text: as its code point it paints and escapes nothing.
                sb.Append(CodePoint(c));
                continue;
            }

            if (c == '&' && IsDecimalCharacterReference(line, i))
            {
                // Under the note wrap width the engine decodes code points before references, so `<U+0026>#39;`
                // still paints `'`. A zero-width space breaks the reference instead; every reader drops it.
                sb.Append('&').Append(ZeroWidthSpace);
                continue;
            }

            if (c == '<' && i + 1 < line.Length && (IsCreoleTagStart(line[i + 1]) || IsLoaderMarkupStart(line[i + 1])))
                AppendTilde(sb);

            sb.Append(c);
        }
    }

    /// <summary>
    /// Writes creole's escape. A backslash right before it takes the <c>~</c> with it on both engines (<c>\&lt;b&gt;</c>
    /// written <c>\~&lt;b&gt;</c> painted <c>~&lt;b&gt;</c>), so a zero-width space parts the two (§12.5).
    /// </summary>
    private static void AppendTilde(StringBuilder sb)
    {
        if (sb.Length > 0 && sb[^1] == '\\') sb.Append(ZeroWidthSpace);
        sb.Append('~');
    }

    /// <summary>
    /// Whether the <c>&lt;</c> at <paramref name="at"/> opens a code point, <c>&lt;U+hhhh&gt;</c> with four to six hex digits
    /// in either case: the engines decode four or five of them and every reader four to six, so each such run is kept text.
    /// </summary>
    internal static bool OpensCodePoint(ReadOnlySpan<char> text, int at)
    {
        if (at + 2 >= text.Length || text[at] != '<' || text[at + 1] != 'U' || text[at + 2] != '+') return false;
        var j = at + 3;
        while (j < text.Length && j - at - 3 < 7 && char.IsAsciiHexDigit(text[j])) j++;
        var digits = j - at - 3;
        return digits is >= 4 and <= 6 && j < text.Length && text[j] == '>';
    }

    /// <summary>
    /// Whether <paramref name="c"/> ends a statement on both engines although no reader of the text sees a line break there:
    /// NEL, LINE SEPARATOR and PARAGRAPH SEPARATOR. In a one-line statement (a bar, a label, a test name) the diagram then
    /// fails with a syntax error, so they are written as code points there (§12.5).
    /// </summary>
    internal static bool IsStatementBreak(char c) => c is '\u0085' or '\u2028' or '\u2029';

    /// <summary>A character as PlantUML's code point escape, <c>&lt;U+hhhh&gt;</c>.</summary>
    internal static string CodePoint(char c) => $"<U+{(int)c:X4}>";

    /// <summary>A zero-width space, which draws as nothing and which every reader of note text drops.</summary>
    private const string ZeroWidthSpace = "<U+200B>";

    /// <summary>The index of the first character that is not a space or a tab, or -1 for a blank line.</summary>
    private static int ContentStart(ReadOnlySpan<char> line)
    {
        for (var i = 0; i < line.Length; i++)
            if (line[i] != ' ' && line[i] != '\t') return i;
        return -1;
    }

    /// <summary>
    /// The index of the backslash the Java engine would read as a line continuation: the last of an odd
    /// run ending the line (a CR aside). -1 when the line does not end that way.
    /// </summary>
    private static int OddTrailingBackslash(ReadOnlySpan<char> line)
    {
        var end = line.Length > 0 && line[^1] == '\r' ? line.Length - 1 : line.Length;
        var run = 0;
        while (end - run - 1 >= 0 && line[end - run - 1] == '\\') run++;
        return run % 2 == 1 ? end - 1 : -1;
    }

    /// <summary>
    /// The index of the <c>'</c> of a <c>'/</c> that ends the line after a <c>/'</c>: the preprocessor takes what is between for a comment wherever
    /// the <c>/'</c> stands, and <c>a /' b '/</c> was drawn <c>a</c> (measured, #206; with text after the <c>'/</c> it is drawn whole). -1 when the
    /// line does not end that way.
    /// </summary>
    private static int ClosingCommentQuote(ReadOnlySpan<char> line)
    {
        var end = line.TrimEnd().Length;
        return end >= 4 && line[end - 1] == '/' && line[end - 2] == '\'' && line[..(end - 2)].IndexOf("/'") >= 0 ? end - 2 : -1;
    }

    /// <summary>
    /// The escape for the character at <paramref name="at"/>, where a line's content starts, when the
    /// preprocessor or the block reader would act on it; with <paramref name="creole"/>, also when creole
    /// would read it as a heading, a table or a separator. Null when nothing there needs escaping.
    /// </summary>
    private static string? LineStartEscape(ReadOnlySpan<char> line, int at, bool creole)
    {
        var c = line[at];
        var rest = line[(at + 1)..];
        var trimmed = line.Trim();

        if (NoteTerminator().IsMatch(trimmed)) return CodePoint(c);

        switch (c)
        {
            case '\'':
            case '!':
            case '/' when rest.StartsWith("'"):
            case '@' when rest.StartsWith("start", StringComparison.OrdinalIgnoreCase) || rest.StartsWith("end", StringComparison.OrdinalIgnoreCase):
            case '{' when EmbeddedDiagramOpener().IsMatch(trimmed):
                return CodePoint(c);
        }

        // `|_` opens a creole tree item, drawn without its marker (§12.5).
        return creole && (c == '=' || (c == '|' && rest.StartsWith("_")) || CreoleLineMarkup().IsMatch(trimmed))
            ? CodePoint(c)
            : null;
    }

    /// <summary>
    /// A line creole restyles from its start (measured, 3.30.1): a table row (<c>| a |</c>), a separator
    /// (<c>..x..</c>, <c>....</c>), or a rule made of dashes or underscores alone (<c>---</c>, <c>__</c>), which
    /// all draw without their characters. A heading (<c>=</c>) is any line that opens with one. The pairs
    /// escape covers most rules already; <c>--</c>, <c>---</c> and <c>___</c> have no partner and did not.
    /// </summary>
    [GeneratedRegex(@"^(?:\|.*\||\.\.(?:.*\.\.)?|-{2,}|_{2,})$", RegexOptions.CultureInvariant)]
    private static partial Regex CreoleLineMarkup();

    /// <summary>A line the engine takes for the end of a note, in any spelling it accepts.</summary>
    [GeneratedRegex(@"^end\s*[rh]?note$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex NoteTerminator();

    /// <summary>A line the engine takes for the start of an embedded diagram: <c>{{</c>, or <c>{{json</c> and the like.</summary>
    [GeneratedRegex(@"^\{\{\w*$", RegexOptions.CultureInvariant)]
    private static partial Regex EmbeddedDiagramOpener();

    /// <summary>
    /// Whether the <c>%</c> at <paramref name="at"/> opens a builtin call, <c>%name(</c>, which the
    /// preprocessor evaluates wherever it sits in a line. An unknown name is left as written by the engine,
    /// so escaping every one costs nothing and does not depend on which builtins an engine version has.
    /// </summary>
    internal static bool IsBuiltinCall(ReadOnlySpan<char> text, int at)
    {
        var j = at + 1;
        if (j >= text.Length || !(char.IsAsciiLetter(text[j]) || text[j] == '_')) return false;
        while (j < text.Length && (char.IsAsciiLetterOrDigit(text[j]) || text[j] == '_')) j++;
        return j < text.Length && text[j] == '(';
    }

    /// <summary>Whether the <c>&amp;</c> at <paramref name="at"/> opens a decimal character reference, which creole decodes.</summary>
    internal static bool IsDecimalCharacterReference(ReadOnlySpan<char> text, int at)
    {
        var j = at + 1;
        if (j >= text.Length || text[j] != '#') return false;
        var digits = ++j;
        while (j < text.Length && char.IsAsciiDigit(text[j])) j++;
        return j > digits && j < text.Length && text[j] == ';';
    }

    /// <summary>
    /// Whether the <c>&lt;</c> at <paramref name="at"/> opens a <c>&lt;&lt;…&gt;&gt;</c> pair, which creole
    /// paints as guillemets: <c>a &lt;&lt; b &gt;&gt; c</c> is drawn <c>a «b» c</c>. When the second
    /// <c>&lt;</c> is escaped as a tag already, the pair is broken and nothing more is needed.
    /// </summary>
    private static bool OpensGuillemets(ReadOnlySpan<char> line, int at)
    {
        if (at + 1 >= line.Length || line[at + 1] != '<') return false;
        if (at + 2 < line.Length && (IsCreoleTagStart(line[at + 2]) || IsLoaderMarkupStart(line[at + 2]))) return false;
        return line[(at + 2)..].IndexOf(">>".AsSpan()) >= 0;
    }

    /// <summary>
    /// A line Kronikol broke off a longer one, with its start escaped the way <see cref="EscapeCreoleMarkup"/>
    /// escapes a line's start. The text is escaped already, so only its first character can need it: a cut
    /// never strands a <c>~</c> from what it protects, nor splits a <c>&lt;…&gt;</c>.
    /// </summary>
    internal static string EscapeContinuationStart(string line)
    {
        var at = ContentStart(line);
        if (at < 0) return line;
        if (LineStartEscape(line, at, creole: true) is { } escaped) return line[..at] + escaped + line[(at + 1)..];
        return line[at] is '*' or '#' ? line[..at] + "~" + line[at..] : line;
    }

    /// <summary>
    /// <see cref="EscapeContinuationStart"/> for text that keeps its author's markup: bold that opens the line is theirs. Creole takes a <c>**</c> for
    /// bold where another closes it and for a bullet where none does (measured: <c>**x** y</c> draws x bold, <c>**x y</c> and <c>** x**</c> an item).
    /// </summary>
    internal static string EscapeAuthoredContinuationStart(string line) =>
        OpensBold().IsMatch(line) ? line : EscapeContinuationStart(line);

    [GeneratedRegex(@"^[ \t]*\*\*(?=\S).*?\*\*", RegexOptions.CultureInvariant)]
    private static partial Regex OpensBold();

    /// <summary>
    /// A note body in pieces of at most <paramref name="maxLength"/> characters, for diagrams of their own,
    /// cut between lines the way the browser's splitter cuts one (<c>chunkString</c> in
    /// <c>plantuml-browser-render-script.js</c>). Until 3.30.1 the cut fell at exactly
    /// <paramref name="maxLength"/>, which could leave an escape in two pieces and start a line with whatever
    /// character fell there. A line longer than the whole budget is cut after its last space before the
    /// limit, else at a point no escape spans, and the line each cut starts is escaped like any other.
    /// </summary>
    internal static List<string> ChunkNoteAtLineBreaks(string text, int maxLength)
    {
        var chunks = new List<string>();
        var current = new StringBuilder();
        var started = false;
        foreach (var line in text.Split('\n').SelectMany(l => SplitOverlongLine(l, maxLength)))
        {
            if (started && current.Length + 1 + line.Length > maxLength)
            {
                chunks.Add(current.ToString());
                current.Clear();
                started = false;
            }

            if (started) current.Append('\n');
            current.Append(line);
            started = true;
        }

        if (started) chunks.Add(current.ToString());
        return chunks;
    }

    private static IEnumerable<string> SplitOverlongLine(string line, int maxLength)
    {
        var pos = 0;
        while (line.Length - pos > maxLength)
        {
            var cut = pos + maxLength;
            var space = line.LastIndexOf(' ', cut - 1, maxLength);
            if (space > pos)
                cut = space + 1;
            else
            {
                var open = line.AsSpan(pos, cut - pos).LastIndexOf('<');
                if (open > 0 && line.AsSpan(pos + open, cut - pos - open).IndexOf('>') < 0) cut = pos + open;
                while (cut > pos + 1 && line[cut - 1] == '~') cut--;
            }

            yield return pos == 0 ? line[..cut] : EscapeContinuationStart(line[pos..cut]);
            pos = cut;
        }

        yield return pos == 0 ? line : EscapeContinuationStart(line[pos..]);
    }

    /// <summary>
    /// One line of text that keeps its markup (an assertion note's body), with what the preprocessor or the
    /// block reader would act on escaped: its start, as <see cref="EscapeCreoleMarkup"/> escapes it without
    /// the creole markers, and a trailing backslash.
    /// </summary>
    internal static string EscapePreprocessorLine(string line)
    {
        var contentStart = ContentStart(line);
        var head = contentStart >= 0 ? LineStartEscape(line, contentStart, creole: false) : null;
        var trailingBackslash = OddTrailingBackslash(line);
        // A carriage return that ends no line here ends one for the Java engine's preprocessor (§12.5).
        var loneReturn = line.Length > 1 && line.AsSpan(0, line.Length - 1).IndexOf('\r') >= 0;
        // A block note draws a backslash as written except before `t` (a tab) and before a `~` it then takes with it; a
        // zero-width space parts them, as it does in a payload note (§12.5, §12.6: `C:\temp` drew `C:` and a tab).
        var backslashPair = line.Contains("\\t", StringComparison.Ordinal) || line.Contains("\\~", StringComparison.Ordinal);
        var commentEnd = ClosingCommentQuote(line);
        if (head is null && trailingBackslash < 0 && commentEnd < 0 && !loneReturn && !backslashPair) return line;

        var sb = new StringBuilder(line.Length + 16);
        for (var i = 0; i < line.Length; i++)
        {
            if (i == contentStart && head is not null) sb.Append(head);
            else if (i == trailingBackslash) sb.Append(CodePoint('\\'));
            else if (i == commentEnd) sb.Append(CodePoint('\''));
            else if (line[i] == '\r' && i < line.Length - 1) sb.Append(CodePoint('\r'));
            else if (line[i] == '\\' && i + 1 < line.Length && line[i + 1] is 't' or '~') sb.Append('\\').Append("<U+200B>");
            else sb.Append(line[i]);
        }
        return sb.ToString();
    }

    /// <summary>What sends a text through <see cref="EscapeLoaderMarkup"/>'s loop: a markup opener, a builtin call's
    /// <c>%</c>, or a character that ends a one-line statement.</summary>
    private static readonly string LoaderMarkupTriggers = new(['<', '%', (char)0x85, (char)0x2028, (char)0x2029]);

    /// <summary>
    /// Puts a <c>~</c> before every <c>&lt;</c> that opens an OpenIconic icon (<c>&lt;&amp;name&gt;</c>), an
    /// emoji (<c>&lt;:name:&gt;</c>) or a sprite (<c>&lt;$name&gt;</c>), and before nothing else.
    /// <para>
    /// The engine loads OpenIconic and emoji by adding a script element to its page, which neither the
    /// report's render worker nor the Node renderer can answer: before 3.29.6 such a diagram was never
    /// drawn, and neither was anything rendered after it by the same engine. A sprite reference loads
    /// nothing but is dropped from the text. For text Kronikol copies in from a test (step names, test
    /// names, assertion messages, UI action descriptions, span names), which otherwise reaches PlantUML as
    /// written: its other markup keeps styling it, as it always has. Payloads are escaped in full by
    /// <see cref="EscapeCreoleMarkup"/>, which applies the same rule.
    /// </para>
    /// <para>
    /// A <c>&lt;</c> that the text already escapes itself is left alone. PlantUML reads a run of tildes in
    /// pairs, and a pair paints as two tildes and escapes nothing, so one more <c>~</c> in front of
    /// <c>~&lt;&amp;</c> would make the markup live again.
    /// </para>
    /// <para>
    /// A builtin call, <c>%name(</c>, is escaped as its code point too (3.30.1): the preprocessor evaluates
    /// it wherever it sits in a line, before any markup is read, so <c>%date()</c> in a step name painted the
    /// date. The line-level escapes a note body needs are <see cref="EscapePreprocessorLine"/>'s, applied by
    /// the callers that write lines.
    /// </para>
    /// <para>
    /// NEL, LINE SEPARATOR and PARAGRAPH SEPARATOR are written as code points as well (§12.5): each ends the
    /// one-line statement a step name or a test name is written into, on both engines, and the diagram is lost.
    /// </para>
    /// </summary>
    internal static string EscapeLoaderMarkup(string text)
    {
        if (string.IsNullOrEmpty(text) || text.AsSpan().IndexOfAny(LoaderMarkupTriggers) < 0) return text;

        StringBuilder? sb = null;
        for (var i = 0; i < text.Length; i++)
        {
            if (IsStatementBreak(text[i]))
            {
                // It ends the one statement a step name, a test name or a span label is written into (§12.5).
                sb ??= new StringBuilder(text.Length + 16).Append(text, 0, i);
                sb.Append(CodePoint(text[i]));
                continue;
            }

            if (text[i] == '%' && IsBuiltinCall(text, i))
            {
                sb ??= new StringBuilder(text.Length + 16).Append(text, 0, i);
                sb.Append(CodePoint('%'));
                continue;
            }

            if (text[i] == '<' && i + 1 < text.Length && IsLoaderMarkupStart(text[i + 1]) && !IsTildeEscaped(text, i))
            {
                sb ??= new StringBuilder(text.Length + 8).Append(text, 0, i);
                sb.Append('~');
            }
            sb?.Append(text[i]);
        }
        return sb?.ToString() ?? text;
    }

    /// <summary>
    /// <see cref="EscapeLoaderMarkup"/> for text written into one statement (a step's name, a test's name, a UI action's
    /// label, a span's name), which also writes each backslash as <c>&lt;U+005C&gt;&lt;U+200B&gt;</c>. In one statement both
    /// engines read <c>\n</c>, <c>\r</c> and <c>\l</c> as line breaks, <c>\t</c> as a tab and <c>\\</c> as one backslash,
    /// so a step naming <c>C:\temp\new</c> drew <c>C:</c>, a tab, <c>emp</c> and <c>ew</c> on a line of its own. The zero-width
    /// space keeps the decoded backslash from reading the next character (a step bar's doc string and cells use the same
    /// form, §12.5; measured in all four statement kinds on both engines, §12.6). Its other markup still styles it.
    /// </summary>
    /// <param name="text">The text, which ends the statement it is written into.</param>
    /// <param name="asBefore">As a release before the one that escapes a comment's end wrote it, which a bar read back from a capture is compared with.</param>
    internal static string EscapeOneLineMarkup(string text, bool asBefore = false)
    {
        var escaped = EscapeLoaderMarkup(text);
        if (string.IsNullOrEmpty(escaped))
            return escaped;
        if (!asBefore && ClosingCommentQuote(escaped) is >= 0 and var end)
            escaped = escaped[..end] + CodePoint('\'') + escaped[(end + 1)..];
        return escaped.Contains('\\') ? escaped.Replace("\\", "<U+005C><U+200B>") : escaped;
    }

    /// <summary>The characters XML 1.0 cannot hold: the C0 controls but a tab, a line feed and a carriage return, U+FFFE and U+FFFF.</summary>
    private static bool IsXmlInvalid(int c) => c is < 0x20 and not (0x09 or 0x0A or 0x0D) or 0xFFFE or 0xFFFF or (>= 0xD800 and <= 0xDFFF);

    /// <summary>What an XML-invalid character is drawn as: a C0 control as its Control Pictures glyph (ESC as U+241B), anything else as U+FFFD.</summary>
    private static char XmlSafeStandIn(int c) => c < 0x20 ? (char)(0x2400 + c) : '\uFFFD';

    private static readonly SearchValues<char> XmlInvalidOrDecodable = SearchValues.Create(
        "\u0000\u0001\u0002\u0003\u0004\u0005\u0006\u0007\u0008\u000B\u000C\u000E\u000F\u0010\u0011\u0012\u0013\u0014\u0015\u0016\u0017\u0018\u0019\u001A\u001B\u001C\u001D\u001E\u001F\uFFFE\uFFFF<&");

    /// <summary>
    /// Writes what XML cannot hold as something it can, over a whole line of a diagram's source. The engines copy a
    /// note's, a label's or a bar's text into the SVG as it is (the Java engine as a reference to the same character),
    /// and an SVG holding a C0 control, U+FFFE or U+FFFF is not XML: as an image (NodeJs, Local and Server with
    /// internal-flow tracking off) it did not load, and the page's PNG and SVG copies of it failed. So such a character
    /// is written as its stand-in (<see cref="XmlSafeStandIn"/>), and so is a code point (<c>&lt;U+001B&gt;</c>) or a
    /// decimal reference (<c>&amp;#27;</c>) naming one or a surrogate, which the engines decode in text that keeps its
    /// markup. A decimal reference past U+10FFFF made both engines throw, and the diagram was lost: it gets a zero-width
    /// space after its <c>&amp;</c>, as a payload's references do, and draws as written (DIAGRAM_COLOURS_PLAN §12.6).
    /// Text Kronikol writes holds none of these, so this runs over everything a diagram is built from.
    /// </summary>
    internal static string ReplaceXmlInvalidCharacters(string text)
    {
        if (string.IsNullOrEmpty(text) || text.AsSpan().IndexOfAny(XmlInvalidOrDecodable) < 0) return text;

        StringBuilder? sb = null;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c < 0x20 || c >= 0xFFFE)
            {
                if (IsXmlInvalid(c))
                {
                    sb ??= new StringBuilder(text.Length).Append(text, 0, i);
                    sb.Append(XmlSafeStandIn(c));
                    continue;
                }
            }
            else if (c == '<' && XmlInvalidCodePoint().Match(text, i) is { Success: true } cp)
            {
                var value = Convert.ToInt32(cp.Groups[1].Value, 16);
                if (IsXmlInvalid(value))
                {
                    sb ??= new StringBuilder(text.Length).Append(text, 0, i);
                    sb.Append(XmlSafeStandIn(value));
                    i += cp.Length - 1;
                    continue;
                }
            }
            else if (c == '&' && DecimalReference().Match(text, i) is { Success: true } re)
            {
                var digits = re.Groups[1].Value.TrimStart('0');
                var value = digits.Length == 0 ? 0 : digits.Length > 7 ? int.MaxValue : int.Parse(digits, System.Globalization.CultureInfo.InvariantCulture);
                if (value > 0x10FFFF)
                {
                    sb ??= new StringBuilder(text.Length + 8).Append(text, 0, i);
                    sb.Append("&<U+200B>");
                    continue;
                }
                if (IsXmlInvalid(value))
                {
                    sb ??= new StringBuilder(text.Length).Append(text, 0, i);
                    sb.Append(XmlSafeStandIn(value));
                    i += re.Length - 1;
                    continue;
                }
            }
            sb?.Append(c);
        }
        return sb?.ToString() ?? text;
    }

    /// <summary>A code point the engines decode, at the position matching starts from: four or five hex digits in either case, after an upper-case <c>U+</c>.</summary>
    [GeneratedRegex("\\G<U\\+([0-9A-Fa-f]{4,5})>")]
    private static partial Regex XmlInvalidCodePoint();

    /// <summary>A decimal character reference, at the position matching starts from.</summary>
    [GeneratedRegex("\\G&#([0-9]+);")]
    private static partial Regex DecimalReference();

    /// <summary>
    /// Captured text on a message arrow: a request's method and path, which reach the label as captured (3.30.2), a
    /// GraphQL operation name read from the body, and a status recorded as thrown (§12.5). A line break in them is
    /// written as a space, since it would end the statement and run the rest as a line of its own. The label sits
    /// mid-line, so the preprocessor's line-start rules cannot reach it, but the rest of what
    /// <see cref="EscapeCreoleMarkup"/> handles can: creole takes a literal <c>~</c> as its escape (inside the
    /// internal-flow link too, so <c>/~/x</c> was drawn <c>//x</c>), the preprocessor evaluates a builtin call such
    /// as <c>%date()</c>, a <c>&lt;</c> can open a tag or a bundle load, a decimal reference is decoded, and a doubled
    /// <c>__</c>, <c>--</c>, <c>//</c>, <c>**</c>, <c>""</c> or <c>[[…]]</c> styles or links the text between when no
    /// internal-flow link wraps the label. Each is written as its code point, which paints the character. So is every
    /// <c>]</c>: the page reads a link's text up to its first <c>]</c>, so a path such as <c>?page[size]=10</c> drew a
    /// link that never opened. A label ending in a backslash would be joined to the next line by the Java engine.
    /// </summary>
    internal static string EscapeCapturedLabel(string label)
    {
        if (string.IsNullOrEmpty(label)) return label;

        var line = label.AsSpan();
        Span<bool> live = stackalloc bool[CreolePairChars.Length];
        for (var k = 0; k < CreolePairChars.Length; k++)
        {
            live[k] = CreolePairChars[k] == '['
                ? Occurrences(line, '[') >= 1 && line.IndexOf("]]".AsSpan()) >= 0
                : Occurrences(line, CreolePairChars[k]) >= 2;
        }

        var trailingBackslash = OddTrailingBackslash(line);
        var sb = new StringBuilder(label.Length + 16);
        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (c is '\r' or '\n')
            {
                // A line break ends the arrow's statement and the rest runs as a line of its own (§12.5): a GraphQL
                // operation name read from a body's raw JSON can hold one, and so can a status recorded as thrown.
                if (c == '\r' || i == 0 || line[i - 1] != '\r') sb.Append(' ');
                continue;
            }

            var pairIndex = CreolePairChars.IndexOf(c);
            if (c != '[' && pairIndex >= 0 && live[pairIndex] && i + 1 < line.Length && line[i + 1] == c)
            {
                sb.Append(CodePoint(c)).Append(c);
                i++;
                continue;
            }

            if (c == '<' && OpensCodePoint(line, i))
            {
                // `<U+003C>` alone is decoded again with what follows it: a captured `<U+0041>` painted A (§12.5).
                sb.Append(CodePoint(c)).Append(ZeroWidthSpace);
                continue;
            }

            // Both brackets, always: one left raw beside an escaped partner unbalances the link markup, and the
            // engine then draws the whole `[[#iflow-… …]]` as black text (measured). A statement break ends the label.
            if (c is '~' or '<' or '[' or ']' || i == trailingBackslash || (c == '%' && IsBuiltinCall(line, i)) || IsStatementBreak(c))
                sb.Append(CodePoint(c));
            else if (c == '&' && IsDecimalCharacterReference(line, i))
                sb.Append('&').Append(ZeroWidthSpace);
            else
                sb.Append(c);
        }
        return sb.ToString();
    }

    /// <summary><c>&lt;&amp;</c> is an OpenIconic icon, <c>&lt;:</c> an emoji, <c>&lt;$</c> a sprite.</summary>
    private static bool IsLoaderMarkupStart(char c) => c is '&' or ':' or '$';

    /// <summary>Whether an odd run of tildes stands right before position <paramref name="at"/>, which escapes it.</summary>
    private static bool IsTildeEscaped(ReadOnlySpan<char> text, int at)
    {
        var tildes = 0;
        while (at - tildes - 1 >= 0 && text[at - tildes - 1] == '~')
            tildes++;
        return tildes % 2 == 1;
    }

    private static int Occurrences(ReadOnlySpan<char> line, char c)
    {
        var count = 0;
        for (var i = 0; i + 1 < line.Length; i++)
        {
            if (line[i] != c || line[i + 1] != c) continue;
            count++;
            i++;
        }
        return count;
    }

    private static bool IsCreoleTagStart(char c) => c == '/' || c == '#' || char.IsAsciiLetter(c);

    private static string TruncateNoteContent(string noteContent, int maxLines)
    {
        if (maxLines <= 0) return noteContent;
        var lines = noteContent.Split('\n');
        if (lines.Length <= maxLines) return noteContent;
        return string.Join("\n", lines.Take(maxLines)) + "\n...";
    }

    private static void AppendResponseNoteContent(
        DiagramBuilder builder,
        string noteContent,
        RequestResponseLog trace,
        string serviceShortName,
        string callerShortName,
        bool internalFlowTracking = false,
        int truncateNotesAfterLines = 0,
        bool clientSideSplitting = false)
    {
        var prefix = "..Continued From Previous Diagram.." + Environment.NewLine;
        var suffix = Environment.NewLine + "..Continued On Next Diagram..";
        var maxResponseLength = MaxResponseNoteChunkLength + suffix.Length + prefix.Length;

        if (!clientSideSplitting && noteContent.Length > maxResponseLength)
        {
            var chunks = ChunkNoteAtLineBreaks(noteContent, MaxResponseNoteChunkLength);
            for (var i = 0; i < chunks.Count; i++)
            {
                var chunk = chunks[i];
                var isFirst = i == 0;
                var isLast = i == chunks.Count - 1;

                if (!isFirst) chunk = prefix + chunk;
                if (!isLast) chunk += suffix;

                AppendResponseNoteContent(builder, chunk, trace, serviceShortName, callerShortName, internalFlowTracking, truncateNotesAfterLines);

                if (!isLast)
                    builder.FinishAndStartNewDiagram();
            }
        }
        else
        {
            // A thrown status ("!HttpRequestException", a failed send) is drawn as recorded: title-casing would
            // split the type name into words. See FailedSend.
            var rawStatus = trace.StatusCode?.Value?.ToString();
            var status = rawStatus is { Length: > 1 } && rawStatus[0] == '!' ? rawStatus : rawStatus?.Titleize();
            if (trace?.StatusCode?.Value as HttpStatusCode? == (HttpStatusCode)302)
                status += " (Redirect)"; // The name of 302 'Found' is a bit ambiguous, so we make it clearer for the reader

            // A thrown status is drawn as recorded, so it is captured text; a title-cased one is only its words (§12.5).
            var responseLabel = EscapeCapturedLabel(status ?? "");

            var arrowColor = builder.GetArrowColor(trace!.ServiceName, trace.DependencyCategory, trace.CallerName, trace.CallerDependencyCategory);
            var responsePrefix = $"{serviceShortName} -{arrowColor}-> {callerShortName}: ";
            responseLabel = PlantUmlStatementLimits.TruncateLabel(
                responseLabel, PlantUmlStatementLimits.MaxMessageStatementChars - responsePrefix.Length);
            builder.AppendLine($"{responsePrefix}{responseLabel}");
            builder.AddArrowHeight();

            if (!string.IsNullOrEmpty(noteContent))
            {
                var truncatedContent = TruncateNoteContent(noteContent, truncateNotesAfterLines);
                builder.AppendLine($"note{GetNoteClass(trace!.MetaType)} right");
                builder.AppendLine(truncatedContent);
                builder.AppendLine("end note");
                builder.AddNoteHeight(truncatedContent);
            }
        }
    }

    private static string CreatePlantUmlPrefix(
        List<RequestResponseLog> tracesForTest,
        int stepNumber,
        string? plantUmlTheme = null,
        bool sequenceDiagramArrowColors = true,
        bool sequenceDiagramParticipantColors = false,
        Dictionary<string, string>? dependencyColors = null,
        Dictionary<string, string>? serviceTypeOverrides = null,
        int noteWrapWidth = DefaultNoteWrapWidth,
        bool systemUiFont = false,
        DiagramRoles? roles = null)
    {
        var entitiesPlantUml = CreateEntitiesPlantUml(tracesForTest, sequenceDiagramParticipantColors, dependencyColors, serviceTypeOverrides, roles);
        var themeDirective = !string.IsNullOrWhiteSpace(plantUmlTheme) ? $"!theme {plantUmlTheme}\n" : "";
        // Participant names come from the captured calls (an ingested run's names from its files).
        return ReplaceXmlInvalidCharacters($"""

                @startuml
                {themeDirective}!pragma teoz true
                {DiagramLook.ForSequence(plantUmlTheme, systemUiFont)}{AddEventStyling(tracesForTest)}
                {AddMarkerNoteStyling(tracesForTest)}
                skinparam wrapWidth {noteWrapWidth}
                autonumber {stepNumber}

                {entitiesPlantUml}

                """.TrimStart());
    }

    private const string AssertionNoteClass = "assertionNote";

    /// <summary>
    /// The single participant declared for a diagram that consists only of injected markers (step bars /
    /// assertion notes) so that <c>hnote across</c> has a lifeline to span. The browser render script
    /// recognises this exact line and does not count it as a drawable body.
    /// </summary>
    internal const string MarkerOnlyParticipantName = "(no interactions)";
    internal const string MarkerOnlyParticipant = "participant \"" + MarkerOnlyParticipantName + "\" as noInteractions";

    /// <summary>
    /// The styles for the injected marker notes, emitted only when a diagram carries one: the
    /// assertion note's shape, and the styled step-bar body (<c>&lt;&lt;stepBody&gt;&gt;</c>) whose
    /// black-bar/white-text colours live here rather than in inline tags — <c>&lt;color:white&gt;</c>
    /// styles only the first display line of a note, and inline colour tags put the statement under
    /// the coloured-bar cap (<see cref="PlantUmlStatementLimits.MaxColouredNoteBarChars"/>, the render worker's stack edge).
    /// </summary>
    private static string AddMarkerNoteStyling(List<RequestResponseLog> tracesForTest)
    {
        var parts = new List<string>(2);

        if (tracesForTest.Any(x => x.PlantUml is not null && x.PlantUml.Contains($"<<{AssertionNoteClass}>>")))
            parts.Add($$"""

                <style>
                 .{{AssertionNoteClass}} {
                     FontSize 11
                     RoundCorner 5
                 }
                </style>
                """.TrimStart());

        if (tracesForTest.Any(x => x.PlantUml is not null && x.PlantUml.Contains($"<<{StepBarPlantUml.BodyNoteClass}>>")))
            parts.Add(StepBarPlantUml.BodyStyle);

        return string.Join("\n", parts);
    }

    private static string AddEventStyling(List<RequestResponseLog> tracesForTest) =>
        tracesForTest.Any(x => x.MetaType == RequestResponseMetaType.Event)
            ? $$"""

                <style>
                 .{{EventNoteClass}} {
                     BackgroundColor #cfecf7
                     FontSize 11
                     RoundCorner 10
                 }
                </style>
                """.TrimStart()
            : "";

    private static string CreateEntitiesPlantUml(
        List<RequestResponseLog> tracesForTest,
        bool sequenceDiagramParticipantColors = false,
        Dictionary<string, string>? dependencyColors = null,
        Dictionary<string, string>? serviceTypeOverrides = null,
        DiagramRoles? roles = null)
    {
        var sb = new StringBuilder();
        var actorDefined = false;
        var currentPlayers = new HashSet<string>();
        // Each participant's declaration line, where it sits in sb, so the roles can reorder the lines as written (#228).
        var declared = new List<(string Alias, int Start, int End)>();

        var relevantTraces = tracesForTest
            .Where(x => !x.IsDiagramMarker)
            .ToList();

        // A diagram made only of injected markers (step bars / assertion notes — a test that asserted
        // but never touched a tracked dependency) has no participant at all, and `hnote across` with
        // nothing to span is a PlantUML syntax error in every real engine (server, IKVM, plantuml.js).
        // Give the notes one lifeline to hang on; the browser guard treats this line as non-drawable so
        // the "Nothing to draw with the current filters…" affordance still applies while they are hidden.
        if (relevantTraces.Count == 0)
        {
            if (tracesForTest.Any(t => (t.IsOverrideStart || t.IsOverrideEnd) && !string.IsNullOrWhiteSpace(t.PlantUml)))
                sb.AppendLine(MarkerOnlyParticipant);
            return sb.ToString();
        }

        // Find the pure caller (appears as CallerName but never as ServiceName) and declare it first
        var allServiceNames = new HashSet<string>(relevantTraces.Select(t => t.ServiceName));
        var pureCaller = relevantTraces
            .Select(t => t.CallerName)
            .FirstOrDefault(c => !allServiceNames.Contains(c));

        // A participant is an alias, and any raw name with it gives it its role (#228, 5.4). The actor is the test's
        // shape: in a run with roles, a party held as under test is never drawn as one (R2).
        var rawNames = roles is null ? null : relevantTraces.SelectMany(t => new[] { t.CallerName, t.ServiceName })
            .Distinct(StringComparer.Ordinal)
            .ToLookup(SanitizePlantUmlAlias, StringComparer.Ordinal);
        bool MayBeActor(string alias) => roles is null || roles.GroupOf(rawNames![alias]) != 2;

        // Build a lookup: callerName → CallerDependencyCategory (for caller participant shapes)
        var callerCategories = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (var trace in relevantTraces)
        {
            if (callerCategories.ContainsKey(trace.CallerName)) continue;
            if (serviceTypeOverrides?.TryGetValue(trace.CallerName, out var callerOv) == true)
            {
                callerCategories[trace.CallerName] = callerOv;
                continue;
            }
            callerCategories[trace.CallerName] = relevantTraces
                .Where(t => t.CallerName == trace.CallerName && t.CallerDependencyCategory is not null)
                .Select(t => t.CallerDependencyCategory)
                .FirstOrDefault();
        }

        if (pureCaller != null)
        {
            var pureCallerAlias = SanitizePlantUmlAlias(pureCaller);
            currentPlayers.Add(pureCallerAlias);
            var pureCallerStart = sb.Length;
            var pureCallerCategory = callerCategories.TryGetValue(pureCaller, out var pcc) ? pcc : null;
            if (pureCallerCategory is not null)
            {
                var pureCallerType = DependencyPalette.Resolve(pureCallerCategory);
                var pureCallerShape = DependencyPalette.GetSequenceShape(pureCallerType);
                var pureCallerColor = "";
                if (sequenceDiagramParticipantColors)
                    pureCallerColor = " " + DependencyPalette.GetColor(pureCallerCategory, dependencyColors);

                sb.Append(pureCallerShape)
                    .Append(" \"")
                    .Append(WrapParticipantName(pureCaller))
                    .Append("\" as ")
                    .Append(pureCallerAlias)
                    .AppendLine(pureCallerColor);
            }
            else if (!MayBeActor(pureCallerAlias))
            {
                // A pure caller the run holds as under test, the service in a scenario whose test made no tracked
                // call (#228 F2): a box, as a service is.
                sb.Append("participant \"")
                    .Append(WrapParticipantName(pureCaller))
                    .Append("\" as ")
                    .AppendLine(pureCallerAlias);
            }
            else
            {
                sb.Append("actor \"")
                    .Append(WrapParticipantName(pureCaller))
                    .Append("\" as ")
                    .AppendLine(pureCallerAlias);
            }
            declared.Add((pureCallerAlias, pureCallerStart, sb.Length));
            actorDefined = true;
        }

        // Build a lookup: serviceName → category (user overrides then auto-detect)
        var serviceCategories = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (var trace in relevantTraces)
        {
            if (serviceCategories.ContainsKey(trace.ServiceName)) continue;
            if (serviceTypeOverrides?.TryGetValue(trace.ServiceName, out var ov) == true)
            {
                serviceCategories[trace.ServiceName] = ov;
                continue;
            }
            serviceCategories[trace.ServiceName] = relevantTraces
                .Where(t => t.ServiceName == trace.ServiceName && t.DependencyCategory is not null)
                .Select(t => t.DependencyCategory)
                .FirstOrDefault();
        }

        foreach (var trace in relevantTraces)
        {
            var serviceShortName = SanitizePlantUmlAlias(trace.ServiceName);
            var callerShortName = SanitizePlantUmlAlias(trace.CallerName);

            if (currentPlayers.Add(callerShortName))
            {
                var callerStart = sb.Length;
                var callerCategory = callerCategories.TryGetValue(trace.CallerName, out var cc) ? cc : null;
                if (callerCategory is not null)
                {
                    // Caller has an explicit category — use DependencyPalette for shape
                    var callerType = DependencyPalette.Resolve(callerCategory);
                    var callerShape = DependencyPalette.GetSequenceShape(callerType);
                    var callerColorSuffix = "";
                    if (sequenceDiagramParticipantColors)
                        callerColorSuffix = " " + DependencyPalette.GetColor(callerCategory, dependencyColors);

                    sb.Append(callerShape)
                        .Append(" \"")
                        .Append(WrapParticipantName(trace.CallerName))
                        .Append("\" as ")
                        .Append(callerShortName)
                        .AppendLine(callerColorSuffix);
                }
                else
                {
                    // Callers without a category: an actor (the first, and the only one: #228 F7) or a box, as a
                    // service is (5.0.0, P20). In a run with roles, never a party held as under test (R2).
                    var actor = !actorDefined && MayBeActor(callerShortName);
                    actorDefined |= actor;
                    sb.Append(actor ? "actor" : "participant")
                        .Append(" \"")
                        .Append(WrapParticipantName(trace.CallerName))
                        .Append("\" as ")
                        .AppendLine(callerShortName);
                }
                declared.Add((callerShortName, callerStart, sb.Length));
            }

            if (currentPlayers.Add(serviceShortName))
            {
                var serviceStart = sb.Length;
                var category = serviceCategories.TryGetValue(trace.ServiceName, out var cat) ? cat : null;
                var depType = DependencyPalette.Resolve(category);
                var shape = DependencyPalette.GetSequenceShape(depType);
                var colorSuffix = "";
                if (sequenceDiagramParticipantColors && category is not null)
                    colorSuffix = " " + DependencyPalette.GetColor(category, dependencyColors);

                sb.Append(shape)
                    .Append(" \"")
                    .Append(WrapParticipantName(trace.ServiceName))
                    .Append("\" as ")
                    .Append(serviceShortName)
                    .AppendLine(colorSuffix);
                declared.Add((serviceShortName, serviceStart, sb.Length));
            }
        }

        if (roles is null)
            return sb.ToString();

        // The run's roles (#228, plans/PARTICIPANT_ORDER_PLAN.md 5.1): the pure caller, then the test's other parties,
        // then the parties under test, then the rest, each group in the order above. Only the lines move, each as the
        // loop wrote it. A participant is an alias, and any raw name with it gives it its role (5.4).
        var firstAlias = pureCaller is null ? null : SanitizePlantUmlAlias(pureCaller);
        var text = sb.ToString();
        return string.Concat(declared
            .OrderBy(d => d.Alias == firstAlias ? 0 : roles.GroupOf(rawNames![d.Alias]))
            .Select(d => text[d.Start..d.End]));
    }

    /// <summary>
    /// A participant's display name, broken onto lines of at most
    /// <see cref="DiagramWidth.MaxNameLineChars"/> characters. Sequence participant boxes never wrap —
    /// not at whitespace, not at <c>skinparam wrapWidth</c> — so a long <c>ServiceName</c> or
    /// <c>CallerName</c> (a host, a fully-qualified type name, a connection descriptor) is drawn on one
    /// line however wide that makes the diagram: measured, an 800-character name drew 5 650 px, and the
    /// same name broken every 80 drew 610. Unchanged, byte for byte, for every name short enough to
    /// fit, which is all of them in practice.
    /// </summary>
    private static string WrapParticipantName(string name) =>
        EscapeNameLines(DiagramWidth.Wrap(PlantUmlStatementLimits.CapName(name), DiagramWidth.MaxNameLineChars));

    /// <summary>
    /// A participant's drawn lines, each escaped as a note's line is (<see cref="EscapeCreoleMarkup"/>). Creole reads a
    /// doubled marker that has a partner on its line as a style, so a name holding two of them (a punycode host's
    /// <c>--</c>, a <c>__</c>) lost both and drew the text between them struck through or restyled (#190). Escaped after
    /// the wrap, so no break falls inside an escape; a name with nothing creole acts on is unchanged.
    /// </summary>
    internal static string EscapeNameLines(string wrapped) =>
        string.IsNullOrEmpty(wrapped) ? wrapped
            : string.Join(DiagramWidth.EscapedBreak, wrapped.Split(DiagramWidth.EscapedBreak).Select(EscapeNameLine));

    /// <summary>
    /// One drawn line of a name. A name is drawn between quotes, where a quote of its own ends it, and the whole diagram
    /// was a Syntax Error picture for a name holding one. So a quote is written as its code point, which both engines
    /// paint as the character; the escaper's own <c>~"</c> (it stops a doubled quote reading as monospace) needs no
    /// tilde then, and every literal <c>~</c> leaves the escaper as a code point, so no other <c>~"</c> exists.
    /// </summary>
    private static string EscapeNameLine(string line) =>
        EscapeCreoleMarkup(line)
            .Replace("~\"", CodePoint('"'), StringComparison.Ordinal)
            .Replace("\"", CodePoint('"'), StringComparison.Ordinal);

    [GeneratedRegex(@"[^a-zA-Z0-9_]")]
    private static partial Regex SanitizeAliasRegex();

    private static string SanitizePlantUmlAlias(string name)
    {
        // A name past the participant cap is shown cut, and its alias comes from the cut name and a hash of the whole
        // one (PlantUmlStatementLimits.AliasSource): the engine walks an alias once per character on its stack too. A
        // name written in another script takes the hash as well, since its letters become underscores here.
        return AliasCache.GetOrAdd(name, n => SanitizeAliasRegex().Replace(PlantUmlStatementLimits.AliasSource(n).Camelize(), "_"));
    }

    internal static bool IsBinaryContent(string? content)
    {
        if (content is null || content.Length == 0) return false;
        var checkLength = Math.Min(content.Length, 512);
        var controlCount = 0;
        for (var i = 0; i < checkLength; i++)
        {
            var c = content[i];
            if (c != '\t' && c != '\n' && c != '\r' && c < ' ')
                controlCount++;
        }
        return controlCount > checkLength * 0.1;
    }

    private static string FormatNoteContent(
        IEnumerable<(string Key, string? Value)> headers,
        string? content,
        string[] excludedHeaders,
        RequestResponseType type,
        Func<string, string>? midFormattingProcessor = null,
        string[]? focusFields = null,
        FocusEmphasis focusEmphasis = FocusEmphasis.Bold,
        FocusDeEmphasis focusDeEmphasis = FocusDeEmphasis.LightGray,
        GraphQlBodyFormat graphQlBodyFormat = GraphQlBodyFormat.FormattedWithMetadata,
        bool keepNulls = false,
        string? reason = null)
    {
        // Detect binary/compressed content and replace with placeholder. The placeholder is Kronikol's own
        // markup rather than captured bytes, so it is the one body that must not be creole-escaped.
        var escapePayload = !IsBinaryContent(content);
        if (!escapePayload)
            content = "<i>[binary content]</i>";

        // For requests, try GraphQL formatting first (unless FocusFields are in use, which need JSON)
        string? parsedContent = null;
        var suppressHeaders = false;

        if (type is RequestResponseType.Request && graphQlBodyFormat != GraphQlBodyFormat.Json && focusFields is not { Length: > 0 })
        {
            parsedContent = GraphQlBodyFormatter.TryFormat(content, graphQlBodyFormat);
            if (parsedContent is not null && graphQlBodyFormat == GraphQlBodyFormat.FormattedQueryOnly)
                suppressHeaders = true;
        }

        parsedContent ??= TryFormatAsJson(content, keepNulls);
        parsedContent ??= TryFormatTruncatedJson(content, keepNulls);

        var isFormBody = false;
        if (parsedContent is null)
        {
            // Only a body that really is form-url-encoded gets the `&` dividers and the chunking
            // that go with them (see LooksLikeFormUrlEncoded). Everything else — SQL, XML, CSV,
            // plain text — reaches the note as captured, on the SAME path a response body takes,
            // so the two agree for identical bytes. Width is still bounded downstream:
            // WrapUnbreakableRuns breaks runs over MaxUnbrokenRunChars, and `skinparam wrapWidth`
            // wraps the rest at spaces when the note is drawn.
            if (type is RequestResponseType.Response || !LooksLikeFormUrlEncoded(content))
                parsedContent = content ?? string.Empty;
            else
            {
                // One field per line, whole; the chunks, the escapes and the `&` dividers come after the processor.
                parsedContent = FormFieldLines(content);
                isFormBody = true;
            }
        }

        var formattedContent = parsedContent!;

        // The processor sees the payload as captured, so a redaction regex matches a whole value, and what it
        // returns is escaped like the payload (3.30.2). It ran after the escaper until then: 3.30.1 writes a tilde
        // as <U+007E>, and the documented Bearer recipe stopped at a token's first tilde, leaving the rest drawn.
        if (midFormattingProcessor is not null)
            formattedContent = midFormattingProcessor(formattedContent);

        if (isFormBody)
            // Escapes each piece itself: the `&` divider it weaves in is Kronikol markup.
            formattedContent = FormatFormFieldLines(formattedContent, escapePayload);
        else if (escapePayload)
            formattedContent = EscapeCreoleMarkup(formattedContent);

        // Whatever the formatter produced, no line may carry a whitespace-free run PlantUML cannot wrap:
        // `skinparam wrapWidth` breaks at spaces only, so a 65 KB minified payload on one line is a
        // 400,000 px wide note and plantuml.js refuses the diagram ("Diagram too large for browser
        // rendering"). Seen live with capture-capped Redis/BigQuery bodies (tap-resilience plan).
        formattedContent = WrapUnbreakableRuns(formattedContent);

        if (focusFields is { Length: > 0 })
        {
            formattedContent = JsonFocusFormatter.FormatWithFocus(formattedContent, focusFields, focusEmphasis, focusDeEmphasis);
        }

        // A failed answer's reason opens the payload, under the headers: the page's scripts read a note's key line and
        // headers as its first lines, so it goes after them.
        if (ReasonLines(reason) is { } reasonLines)
        {
            var body = formattedContent.Trim();
            formattedContent = body.Length == 0 ? reasonLines : reasonLines + Environment.NewLine + Environment.NewLine + body;
        }

        var headersOnTop = suppressHeaders ? "" : string.Join(Environment.NewLine, headers
            .Where(y => y.Key != MessageKeyHeader && !excludedHeaders.Contains(y.Key))
            .OrderBy(y => y.Key)
            .SelectMany(y => BatchGray($"[{y.Key}={y.Value}]")));
        var keyLine = KeyLine(headers);
        if (keyLine is not null)
            headersOnTop = headersOnTop.Length == 0 ? keyLine : keyLine + Environment.NewLine + headersOnTop;

        return ((headersOnTop + Environment.NewLine + Environment.NewLine).TrimStart() + formattedContent.Trim()).TrimEnd();
    }

    // A failed answer's reason (plans/FAILED_CALLS_PLAN.md R3) is the call's Error. It is not a body, so LogResponseContent =
    // false, which keeps bodies out of notes, leaves it drawn. A body says the reason when it is the reason (the OTLP tap's
    // status message) or the message that starts its chain (the SQL family's body, FailedSend.Describe's first message).
    private static bool SaysTheReason(string? body, string reason)
    {
        var words = body?.Trim().ReplaceLineEndings("\n");
        if (string.IsNullOrEmpty(words)) return false;
        var chain = reason.Trim().ReplaceLineEndings("\n");
        return chain == words || chain.StartsWith(words + FailedSend.CausedBy, StringComparison.Ordinal);
    }

    /// <summary>
    /// A reason as note lines: escaped as a payload is and its unbroken runs broken as a body's are, then each line in the
    /// reason ink (<see cref="NotePalette.ReasonTag"/>), added after the escaping so it stays Kronikol's markup. Each line is
    /// wrapped whole, as FocusFields' emphasis is, so the page's copies and the query read the reason without the ink.
    /// </summary>
    internal static string? ReasonLines(string? reason)
    {
        if (string.IsNullOrWhiteSpace(reason)) return null;
        var lines = WrapUnbreakableRuns(EscapeCreoleMarkup(reason.Trim().ReplaceLineEndings("\n"))).Split('\n');
        return string.Join(Environment.NewLine, lines.Select(line =>
            line.Length == 0 ? line : NotePalette.ReasonTag + line + NotePalette.ReasonClose));
    }

    // The longest key a key line shows: the whole key stays in the entry's headers (kronikol query http --headers).
    private const int MaxNoteKeyChars = 120;

    // A message's key, on a line of its own above the headers: the label is Kronikol's markup, the key is escaped like a
    // payload, kept to one line and cut where a long one would make the note too wide to draw.
    private static string? KeyLine(IEnumerable<(string Key, string? Value)> headers)
    {
        foreach (var (key, value) in headers)
        {
            if (key == MessageKeyHeader && value is not null)
                return NoteKeyLabel + EscapeCreoleMarkup(PlantUmlStatementLimits.TruncateLabel(value.ReplaceLineEndings(" "), MaxNoteKeyChars));
        }
        return null;
    }

    // With every header left out, a message's key is still drawn: it is the message's content, not transport metadata.
    private static (string Key, string? Value)[] KeyHeaderOnly(IEnumerable<(string Key, string? Value)> headers) =>
        headers.Where(h => h.Key == MessageKeyHeader).ToArray();

    private static readonly JsonWriterOptions IndentedWriterOptions = new() { Indented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>
    /// The body re-indented, when it is JSON. A null property is dropped, as noise, unless <paramref name="keepNulls"/>:
    /// in a statement's note a null is part of what the statement means (<c>{ "deletedAt" : null }</c> matches the
    /// documents with no <c>deletedAt</c>; <c>{ }</c> matches every one).
    /// </summary>
    private static string? TryFormatAsJson(string? content, bool keepNulls = false)
    {
        if (content is null || (!content.StartsWith('{') && !content.StartsWith('[')))
            return null;

        try
        {
            using var doc = JsonDocument.Parse(content);
            using var stream = new MemoryStream();
            using (var writer = new Utf8JsonWriter(stream, IndentedWriterOptions))
            {
                WriteElement(writer, doc.RootElement, keepNulls);
            }
            return Encoding.UTF8.GetString(stream.ToArray());
        }
        catch (JsonException) { return null; }
        // A string holding a lone surrogate (an escape the JSON grammar allows) parses but cannot be read back as text, and
        // text that holds the surrogate itself, as a body cut inside an emoji does, does not begin to parse: the note is
        // drawn as it was captured rather than failing the whole diagram.
        catch (Exception unread) when (unread is InvalidOperationException or ArgumentException) { return null; }
    }

    /// <summary>
    /// A JSON body carrying a capture-cap footnote is not parseable as a whole, so
    /// <see cref="TryFormatAsJson"/> gives up and the note used to get the raw one-line payload.
    /// Two classes of footnote reach here:
    /// <list type="bullet">
    /// <item>a <em>cut</em> body — TcpTap/ProxyTap/<see cref="Tracking.RequestResponseLogger"/> append
    /// <c>…truncated (N chars total)</c>, the RESP decoder <c>…[bulk string truncated: …]</c>. What is
    /// left is only a prefix, so it is re-indented with a string-aware brace walker (no null stripping
    /// — there is no document to walk).</item>
    /// <item>a <em>row/document cap</em> — the SQL, Spanner and MongoDB readers append
    /// <c>... (N more rows not shown)</c> and friends after a COMPLETE document. That document is
    /// re-serialized through <see cref="TryFormatAsJson"/>, so a capped payload indents, and keeps or
    /// drops its nulls, exactly like the uncapped one above it.</item>
    /// </list>
    /// Either way the marker keeps its own line; anything that is not a valid JSON <em>prefix</em>
    /// (a real non-JSON body that happens to start with a brace) is left to the plain-text path.
    /// </summary>
    internal static string? TryFormatTruncatedJson(string? content, bool keepNulls = false)
    {
        if (content is null || content.Length < 2 || (content[0] != '{' && content[0] != '['))
            return null;

        var (body, marker) = SplitTruncationMarker(content);
        if (body.Length < 2 || !IsJsonPrefix(body))
            return null;

        var indented = TryFormatAsJson(body, keepNulls) ?? ReindentJsonPrefix(body);
        return marker is null ? indented : indented + "\n" + marker;
    }

    [GeneratedRegex(@"(?:\r?\n\r?\n…truncated \(\d+ chars total\)|\s…\[bulk string truncated: [^\]]*\]|" + Tracking.CaptureFootnote.Pattern + @")\s*$")]
    private static partial Regex TruncationMarkerRegex();

    internal static (string Body, string? Marker) SplitTruncationMarker(string content)
    {
        var match = TruncationMarkerRegex().Match(content);
        return match.Success
            ? (content[..match.Index], match.Value.Trim())
            : (content, null);
    }

    /// <summary>True when <paramref name="text"/> is a valid JSON document or a valid prefix of one (cut anywhere).</summary>
    internal static bool IsJsonPrefix(string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        var reader = new Utf8JsonReader(bytes, isFinalBlock: false, state: default);
        try
        {
            while (reader.Read()) { }
            return reader.BytesConsumed > 0;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>Pretty-prints a (possibly truncated) JSON text by structure alone: two-space indent, one property per line.</summary>
    internal static string ReindentJsonPrefix(string json)
    {
        var sb = new StringBuilder(json.Length + json.Length / 4);
        var depth = 0;
        var inString = false;
        var escape = false;
        for (var i = 0; i < json.Length; i++)
        {
            var c = json[i];
            if (inString)
            {
                sb.Append(c);
                if (escape) escape = false;
                else if (c == '\\') escape = true;
                else if (c == '"') inString = false;
                continue;
            }

            switch (c)
            {
                case '"':
                    inString = true;
                    sb.Append(c);
                    break;
                case '{':
                case '[':
                {
                    var closer = c == '{' ? '}' : ']';
                    var j = i + 1;
                    while (j < json.Length && char.IsWhiteSpace(json[j])) j++;
                    if (j < json.Length && json[j] == closer)
                    {
                        sb.Append(c).Append(closer);
                        i = j;
                        break;
                    }
                    sb.Append(c);
                    depth++;
                    sb.Append('\n').Append(' ', depth * 2);
                    break;
                }
                case '}':
                case ']':
                    depth = Math.Max(0, depth - 1);
                    sb.Append('\n').Append(' ', depth * 2).Append(c);
                    break;
                case ',':
                    sb.Append(c).Append('\n').Append(' ', depth * 2);
                    break;
                case ':':
                    sb.Append(": ");
                    break;
                case ' ':
                case '\t':
                case '\r':
                case '\n':
                    break;
                default:
                    sb.Append(c);
                    break;
            }
        }
        return sb.ToString();
    }

    /// <summary>
    /// Longest whitespace-free run a note line may carry. PlantUML wraps at spaces only, so this bounds
    /// the width of a note holding a minified payload, a base64 blob or a long URL to roughly
    /// the note wrap width; longer runs are broken, preferring a punctuation boundary and never
    /// inside a <c>&lt;tag&gt;</c>.
    /// </summary>
    internal const int MaxUnbrokenRunChars = 120;

    internal static string WrapUnbreakableRuns(string text)
    {
        if (text.Length <= MaxUnbrokenRunChars || !HasUnbreakableRun(text))
            return text;

        var lines = text.Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            if (!HasUnbreakableRun(lines[i])) continue;

            // Each cut starts a line whose first character was mid-line when it was escaped: a quote there
            // would make the rest of the run a comment, which the engine drops.
            var pieces = WrapLine(lines[i]).Split('\n');
            for (var p = 1; p < pieces.Length; p++)
                pieces[p] = EscapeContinuationStart(pieces[p]);
            lines[i] = string.Join('\n', pieces);
        }
        return string.Join('\n', lines);
    }

    private static bool HasUnbreakableRun(string text)
    {
        var run = 0;
        foreach (var c in text)
        {
            if (char.IsWhiteSpace(c)) run = 0;
            else if (++run > MaxUnbrokenRunChars) return true;
        }
        return false;
    }

    private static string WrapLine(string line)
    {
        var sb = new StringBuilder(line.Length + line.Length / MaxUnbrokenRunChars * 2);
        var runStart = 0;
        for (var i = 0; i <= line.Length; i++)
        {
            if (i < line.Length && !char.IsWhiteSpace(line[i]))
                continue;
            var run = line.AsSpan(runStart, i - runStart);
            if (run.Length <= MaxUnbrokenRunChars)
            {
                sb.Append(run);
            }
            else
            {
                var pos = 0;
                while (run.Length - pos > MaxUnbrokenRunChars)
                {
                    var cut = ChooseCut(run, pos);
                    // Every cut here is mid-token, so the marker is the no-space kind: a reader
                    // copying this note back out gets the run in one piece again.
                    sb.Append(run[pos..cut]).Append(DiagramWidth.JoinMarker).Append('\n');
                    pos = cut;
                }
                sb.Append(run[pos..]);
            }
            if (i < line.Length) sb.Append(line[i]);
            runStart = i + 1;
        }
        return sb.ToString();
    }

    private static int ChooseCut(ReadOnlySpan<char> run, int pos)
    {
        var hard = pos + MaxUnbrokenRunChars;
        var cut = hard;
        // Prefer a punctuation boundary in the tail of the chunk so JSON/URL pieces stay readable.
        for (var k = hard; k > hard - 24 && k > pos + 1; k--)
        {
            if (",;:}]\"&=)/".Contains(run[k - 1]))
            {
                cut = k;
                break;
            }
        }
        // Never cut inside a <tag>: back up to before an unclosed '<'.
        var open = run[pos..cut].LastIndexOf('<');
        if (open > 0 && run[(pos + open)..cut].IndexOf('>') < 0)
            cut = pos + open;
        // Never between the two halves of a character written as two code units (an emoji, say): each half alone
        // draws as U+FFFD.
        if (cut > pos + 1 && char.IsHighSurrogate(run[cut - 1]))
            cut--;
        // Never strand a creole escape from the character it protects.
        while (cut > pos + 1 && run[cut - 1] == '~') cut--;
        // Never end a line in an escape's zero-width space: with the join marker after it the line would end in two,
        // which every reader takes for a break that had a space in it (§12.5). The space starts the next line instead.
        while (cut - pos > ZeroWidthSpace.Length && run[pos..cut].EndsWith(ZeroWidthSpace, StringComparison.Ordinal))
            cut -= ZeroWidthSpace.Length;
        return cut;
    }

    private static void WriteElement(Utf8JsonWriter writer, JsonElement element, bool keepNulls)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                writer.WriteStartObject();
                foreach (var property in element.EnumerateObject())
                {
                    if (!keepNulls && property.Value.ValueKind == JsonValueKind.Null)
                        continue;
                    writer.WritePropertyName(property.Name);
                    WriteElement(writer, property.Value, keepNulls);
                }
                writer.WriteEndObject();
                break;
            case JsonValueKind.Array:
                writer.WriteStartArray();
                foreach (var item in element.EnumerateArray())
                    WriteElement(writer, item, keepNulls);
                writer.WriteEndArray();
                break;
            default:
                element.WriteTo(writer);
                break;
        }
    }

    private static readonly SearchValues<char> FormUrlEncodedDisqualifiers = SearchValues.Create(" \t\r\n");

    /// <summary>
    /// Whether a request body is form-url-encoded — one physical line of percent-encoded
    /// <c>k=v</c> pairs. A space in such a body is always encoded (<c>+</c> or <c>%20</c>), so any
    /// raw newline, space or tab means the body is text — SQL, XML, CSV, a GraphQL document — and
    /// must reach the note as captured. Getting this wrong in the permissive direction is what
    /// sliced multi-line SQL into 80-character pieces mid-identifier and wove grey <c>&amp;</c>
    /// dividers through bitwise operators and XML entities; getting it wrong in the other
    /// direction only costs a real form body its dividers.
    /// </summary>
    internal static bool LooksLikeFormUrlEncoded(string? content) =>
        !string.IsNullOrEmpty(content)
        && content.Contains('=')
        && content.AsSpan().IndexOfAny(FormUrlEncodedDisqualifiers) < 0;

    internal static string FormatFormUrlEncodedContent(string? content, bool escape = true) =>
        content is null ? string.Empty : FormatFormFieldLines(FormFieldLines(content), escape);

    /// <summary>A form body's fields, one per line, as captured: what a mid-formatting processor is given.</summary>
    private static string FormFieldLines(string content) => content.Replace('&', '\n');

    /// <summary>
    /// A form body's fields, one per line, as the note draws them: each cut into chunks a note can wrap, escaped
    /// chunk by chunk, and followed by the faint <c>&amp;</c> divider.
    /// </summary>
    private static string FormatFormFieldLines(string fields, bool escape)
    {
        const string divider = "<font color=\"lightgray\">&";
        return fields
            .Split('\n')
            .SelectMany(x =>
            {
                // Escape per chunk, after the split: a `~` and the character it protects must not land
                // either side of a chunk boundary.
                var chunks = x.TrimEnd('\r').ChunksUpTo(MaxNoteChunkChars).Select(c => escape ? EscapeCreoleMarkup(c) : c).ToArray();
                if (chunks.Length == 0)
                    return chunks;
                // Only the chunking INSIDE one field is marked. The `&` divider is a deliberate,
                // visible decomposition of the captured body into its fields — a reader is meant to
                // see those as separate lines — while an 80-character cut through a value is the
                // arbitrary break that corrupts what they copy.
                for (var i = 0; i < chunks.Length - 1; i++) chunks[i] += DiagramWidth.JoinMarker;
                chunks[^1] += divider;
                return chunks;
            })
            .StringJoin(Environment.NewLine)
            .TrimEnd(divider) ?? string.Empty;
    }

    internal static IEnumerable<string> BatchGray(string value)
    {
        // Escape after chunking so a `~` never ends up split from the character it protects, and prefix the
        // header tag after escaping so Kronikol's own markup stays live. The ink is computed to clear AA on
        // every note fill a header lands on (NotePalette); before 3.30.0 it was `gray`, which did not.
        var chunks = value.ChunksUpTo(MaxNoteChunkChars).Select(x => NotePalette.HeaderTag + EscapeCreoleMarkup(x)).ToArray();
        // Each continuation carries the header tag again so it still draws in the header ink; a consumer strips
        // those per line BEFORE rejoining, which is why the rejoin itself needs no knowledge of them.
        for (var i = 0; i < chunks.Length - 1; i++) chunks[i] += DiagramWidth.JoinMarker;
        return chunks;
    }

    /// <summary>
    /// A participant declaration line of a diagram prefix: the shape keyword, the quoted display name
    /// (which may now carry <c>\n</c> breaks), and the alias the body refers to it by.
    /// </summary>
    [GeneratedRegex("""^(?:actor|entity|participant|database|collections|queue|control|boundary) "(?:[^"]*)" as (?<alias>\w+)""",
        RegexOptions.Multiline)]
    private static partial Regex ParticipantDeclarationRegex();

    /// <summary>
    /// The prefix with the participant declarations this fragment does not draw removed.
    /// <para>
    /// Splitting a diagram is no width bound while every fragment re-declares every participant the
    /// whole test touched, because <see cref="CreatePlantUmlPrefix"/> builds from the full trace list —
    /// each fragment comes out as wide as the unsplit diagram was. <paramref name="used"/> is what the
    /// generator actually drew arrows for; anything else is kept only if the body names it as a whole
    /// word, which covers the constructs the trace loop does not register — an explicit
    /// <c>note left of X</c>, an <c>activate</c>, and user-authored override PlantUML.
    /// </para>
    /// <para>
    /// Returns the prefix unchanged whenever nothing would be removed, which is the single-fragment
    /// case — that is, every ordinary diagram, byte for byte.
    /// </para>
    /// </summary>
    internal static string DeclareOnlyUsedParticipants(string prefix, string body, IReadOnlySet<string> used)
    {
        var declarations = ParticipantDeclarationRegex().Matches(prefix);
        if (declarations.Count == 0 || used.Count == 0)
            return prefix;

        var unusedCandidates = declarations
            .Where(m => !used.Contains(m.Groups["alias"].Value))
            .ToArray();
        if (unusedCandidates.Length == 0)
            return prefix;

        var bodyWords = new HashSet<string>(StringComparer.Ordinal);
        foreach (var word in IdentifierRegex().EnumerateMatches(body))
            bodyWords.Add(body.Substring(word.Index, word.Length));

        var drop = unusedCandidates
            .Where(m => !bodyWords.Contains(m.Groups["alias"].Value))
            .Select(m => m.Value)
            .ToHashSet(StringComparer.Ordinal);
        if (drop.Count == 0)
            return prefix;

        var kept = new StringBuilder(prefix.Length);
        foreach (var line in prefix.Split('\n'))
        {
            if (drop.Contains(line.TrimEnd('\r'))) continue;
            if (kept.Length > 0) kept.Append('\n');
            kept.Append(line);
        }

        return kept.ToString();
    }

    [GeneratedRegex(@"\w+")]
    private static partial Regex IdentifierRegex();

    private sealed class DiagramBuilder(
        List<RequestResponseLog> tracesForTest,
        string? plantUmlTheme = null,
        int maxEncodedDiagramLength = DefaultMaxEncodedDiagramLength,
        bool sequenceDiagramArrowColors = true,
        bool sequenceDiagramParticipantColors = false,
        Dictionary<string, string>? dependencyColors = null,
        Dictionary<string, string>? serviceTypeOverrides = null,
        int noteWrapWidth = DefaultNoteWrapWidth,
        bool systemUiFont = false,
        DiagramRoles? roles = null)
    {
        private readonly List<PlantUmlResult> _results = [];
        // The prefix is kept alongside the buffer it opens so that FinishAndStartNewDiagram can tell
        // prefix from body and re-issue the participant declarations for just this fragment. An
        // instance field initialiser cannot read another field, so the (pure, deterministic) prefix
        // builder is simply called twice for the first diagram; every later one reuses the string.
        private string _currentPrefix = CreatePlantUmlPrefix(tracesForTest, 1, plantUmlTheme,
            sequenceDiagramArrowColors, sequenceDiagramParticipantColors, dependencyColors, serviceTypeOverrides, noteWrapWidth, systemUiFont, roles);
        private StringBuilder _currentDiagram = new(CreatePlantUmlPrefix(tracesForTest, 1, plantUmlTheme,
            sequenceDiagramArrowColors, sequenceDiagramParticipantColors, dependencyColors, serviceTypeOverrides, noteWrapWidth, systemUiFont, roles));
        private int _stepNumber = 1;
        private string? _openPartitionLine;
        private string? _cachedEncoded;
        private int _lengthAtLastEncode;
        private int _estimatedHeight;

        /// <summary>The participants the diagram currently being built actually draws an arrow for.</summary>
        private readonly HashSet<string> _currentParticipants = new(StringComparer.Ordinal);

        private int _estimatedParticipantRowWidth;

        /// <summary>
        /// Records that this diagram draws a participant — for the width guard, and so that the
        /// finished fragment declares only the participants it uses. Each new one widens the
        /// participant row by roughly its own box: measured, short names ("Service37") cost about
        /// 78 pixels each, and the estimate is deliberately a little pessimistic so the guard fires
        /// before the diagram reaches the limit rather than after.
        /// </summary>
        public void UseParticipant(string alias, string displayName)
        {
            if (string.IsNullOrEmpty(alias) || !_currentParticipants.Add(alias)) return;
            var drawnChars = Math.Min(displayName?.Length ?? 0, DiagramWidth.MaxNameLineChars);
            _estimatedParticipantRowWidth += Math.Max(MinParticipantWidthPx, drawnChars * ParticipantPxPerChar + ParticipantBoxPaddingPx);
        }

        public void UseParticipants(string callerAlias, string callerName, string serviceAlias, string serviceName)
        {
            UseParticipant(callerAlias, callerName);
            UseParticipant(serviceAlias, serviceName);
        }

        /// <summary>
        /// Whether this diagram has taken on more participants than it can draw inside
        /// <see cref="DiagramWidth.PlantUmlLimitSize"/>. Sequence-diagram width accumulates per
        /// participant and nothing else in the generator bounds it: a test that touches every service
        /// in a large system is neither long nor tall, only wide, so no existing guard ever fires.
        /// </summary>
        public bool ParticipantRowExceedsMaxWidth => _estimatedParticipantRowWidth > MaxParticipantRowWidthPx;

        // Build a lookup from ServiceName → resolved DependencyCategory
        private readonly Dictionary<string, string?> _serviceCategoryCache = BuildServiceCategoryCache(tracesForTest, serviceTypeOverrides);

        private static Dictionary<string, string?> BuildServiceCategoryCache(
            List<RequestResponseLog> traces,
            Dictionary<string, string>? overrides)
        {
            var cache = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
            foreach (var trace in traces)
            {
                if (!cache.ContainsKey(trace.ServiceName))
                {
                    // User override takes priority
                    if (overrides?.TryGetValue(trace.ServiceName, out var overrideCategory) == true)
                    {
                        cache[trace.ServiceName] = overrideCategory;
                    }
                    else
                    {
                        // Auto-detect from DependencyCategory on first request targeting this service
                        cache[trace.ServiceName] = traces
                            .Where(t => t.ServiceName == trace.ServiceName && t.DependencyCategory is not null)
                            .Select(t => t.DependencyCategory)
                            .FirstOrDefault();
                    }
                }

                // Also add CallerDependencyCategory entries for caller participants
                if (!cache.ContainsKey(trace.CallerName))
                {
                    if (overrides?.TryGetValue(trace.CallerName, out var callerOverride) == true)
                    {
                        cache[trace.CallerName] = callerOverride;
                    }
                    else
                    {
                        var callerCat = traces
                            .Where(t => t.CallerName == trace.CallerName && t.CallerDependencyCategory is not null)
                            .Select(t => t.CallerDependencyCategory)
                            .FirstOrDefault();
                        if (callerCat is not null)
                            cache[trace.CallerName] = callerCat;
                    }
                }
            }
            return cache;
        }

        /// <summary>Returns the arrow color syntax (e.g. <c>[#E74C3C]</c>) for a given service, or empty if coloring is off.</summary>
        public string GetArrowColor(string serviceName, string? dependencyCategory, string? callerName = null, string? callerDependencyCategory = null)
        {
            if (!sequenceDiagramArrowColors) return "";

            // Use cached category for the service (accounts for overrides and auto-detection)
            var category = _serviceCategoryCache.TryGetValue(serviceName, out var cached) ? cached : dependencyCategory;

            // Fall back to caller's category when the service has no category (e.g. consume events)
            if (string.IsNullOrEmpty(category) && callerName is not null)
                category = _serviceCategoryCache.TryGetValue(callerName, out var callerCached) ? callerCached : callerDependencyCategory;

            var color = DependencyPalette.GetColor(category, dependencyColors);
            return $"[{color}]";
        }

        private readonly PlantUmlStatementGuard _statementGuard = new();

        // Every line of the body passes here, Kronikol's own and a user's markup alike, so nothing XML cannot hold reaches the engine.
        public void Append(string text) => _currentDiagram.Append(_statementGuard.Apply(ReplaceXmlInvalidCharacters(text), terminated: false));
        public void AppendLine(string text) => _currentDiagram.AppendLine(_statementGuard.Apply(ReplaceXmlInvalidCharacters(text), terminated: true));
        public void IncrementStep() => _stepNumber++;
        public bool HasOpenPartition => _openPartitionLine != null;

        public void AddArrowHeight() => _estimatedHeight += EstimatedArrowHeight;

        public void AddNoteHeight(string noteContent)
        {
            if (string.IsNullOrEmpty(noteContent)) return;
            var lineCount = noteContent.Split('\n').Length;
            _estimatedHeight += (lineCount * EstimatedNoteLineHeight) + EstimatedArrowHeight;
        }

        public bool EstimatedHeightExceedsMax => _estimatedHeight > MaxEstimatedDiagramHeight;

        public void OpenPartition(string partitionLine)
        {
            AppendLine(partitionLine);
            _openPartitionLine = partitionLine;
        }

        public void ClosePartition()
        {
            if (_openPartitionLine != null)
            {
                AppendLine("end");
                _openPartitionLine = null;
            }
        }

        private string? _openLoopLine;
        private Guid? _openLoopRequestResponseId;

        /// <summary>A <c>loop</c> fragment is open (collapsed run in progress) — see <see cref="SequenceCollapser"/>.</summary>
        public bool HasOpenLoop => _openLoopLine != null;

        /// <summary>The request/response id whose response closes the open loop, if any.</summary>
        public Guid? OpenLoopRequestResponseId => _openLoopRequestResponseId;

        public void OpenLoop(string loopLine, Guid requestResponseId)
        {
            CloseLoop();
            AppendLine(loopLine);
            AddArrowHeight();
            _openLoopLine = loopLine;
            _openLoopRequestResponseId = requestResponseId;
        }

        public void CloseLoop()
        {
            if (_openLoopLine != null)
            {
                AppendLine("end");
                _openLoopLine = null;
                _openLoopRequestResponseId = null;
            }
        }

        public bool EncodedDiagramExceedsMaxLength
        {
            get
            {
                if (_currentDiagram.Length <= maxEncodedDiagramLength)
                    return false;

                // Only re-encode when the diagram has grown meaningfully since the last check
                if (_cachedEncoded is not null && _currentDiagram.Length - _lengthAtLastEncode < 200)
                    return _cachedEncoded.Length > maxEncodedDiagramLength;

                _cachedEncoded = PlantUmlTextEncoder.Encode(_currentDiagram.ToString());
                _lengthAtLastEncode = _currentDiagram.Length;
                return _cachedEncoded.Length > maxEncodedDiagramLength;
            }
        }

        /// <summary>
        /// Closes the diagram being built and starts the next with the blocks that were open. With
        /// <paramref name="reopenSetupLater"/>, the split falls between two traces and the Setup box is left to be
        /// re-opened by the next setup content, as it is first opened: re-opened at once, it was closed on nothing when
        /// the next trace started the action, and the next diagram drew an empty Setup box (5.9.1, E6). A split inside a
        /// trace (a long note cut across diagrams) re-opens it at once, as the rest of the trace follows.
        /// </summary>
        public void FinishAndStartNewDiagram(bool reopenSetupLater = false)
        {
            var partitionToReopen = reopenSetupLater && _openLoopLine == null ? null : _openPartitionLine;
            var loopToReopen = _openLoopLine;
            if (_openLoopLine != null)
                AppendLine("end");
            if (_openPartitionLine != null)
                AppendLine("end");
            // both closed here, and set again below only when re-opened at once
            _openLoopLine = null;
            _openPartitionLine = null;

            AppendLine("@enduml");
            // Splitting is no width bound on its own: the prefix is built from the whole test's traces,
            // so without this every fragment re-declares every participant the test ever touched and
            // each one is as wide as the unsplit diagram was. The body is left exactly as it was built
            // (so the encoded-length guard above measured the same bytes it always did) and only the
            // participant declarations in the prefix are narrowed to what this fragment draws.
            var body = _currentDiagram.ToString(_currentPrefix.Length, _currentDiagram.Length - _currentPrefix.Length);
            var plainText = DeclareOnlyUsedParticipants(_currentPrefix, body, _currentParticipants) + body;
            var encodedPlantUml = PlantUmlTextEncoder.Encode(plainText);
            _cachedEncoded = null;
            _lengthAtLastEncode = 0;
            _estimatedHeight = 0;
            // the participant row starts again with the participants (5.9.1, E7): kept, it was over the limit after the
            // first width split, and every later trace was split off into a diagram of its own
            _currentParticipants.Clear();
            _estimatedParticipantRowWidth = 0;
            _statementGuard.Reset();
            _results.Add(new PlantUmlResult(plainText, encodedPlantUml));
            _currentPrefix = CreatePlantUmlPrefix(tracesForTest, _stepNumber, plantUmlTheme,
                sequenceDiagramArrowColors, sequenceDiagramParticipantColors, dependencyColors, serviceTypeOverrides, noteWrapWidth, systemUiFont, roles);
            _currentDiagram = new StringBuilder(_currentPrefix);

            if (partitionToReopen != null)
            {
                AppendLine(partitionToReopen);
                _openPartitionLine = partitionToReopen;
            }

            if (loopToReopen != null)
            {
                AppendLine(loopToReopen);
                _openLoopLine = loopToReopen;
            }
        }

        public PlantUmlResult[] GetResults() => [.. _results];
    }

    private record PlantUmlResult(string PlantUml, string PlantUmlEncoded)
    {
        public string GetPlantUmlImageTag(string plantUmlServerRendererUrl, bool lazyLoad = true) =>
            $"<img{(lazyLoad ? " loading=\"lazy\"" : "")} src=\"{plantUmlServerRendererUrl.TrimEnd('/')}/{PlantUmlEncoded}\">";
    }

    /// <summary>
    /// Contains the generated PlantUML source text for a specific test execution.
    /// </summary>
    public record PlantUmlForTest(
        string TestId,
        string TestName,
        IEnumerable<(string PlainText, string PlantUmlEncoded)> PlantUmls,
        IEnumerable<RequestResponseLog> Traces,
        string[] ImageTags);
}