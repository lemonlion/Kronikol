using Kronikol.Extensions.Otlp;
using Kronikol.Ingestion;
using Kronikol.Reports;
using Kronikol.Tracking;

namespace Kronikol.Tool;

/// <summary>
/// Implements <c>kronikol ingest</c>: replay NDJSON interaction captures (and an optional tests file)
/// into a full Kronikol report. The cross-language on-ramp — any capturer that writes
/// <see cref="InteractionRecord"/> lines can produce <c>TestRunReport.html</c>. Returns a process exit
/// code (0 = success, 1 = runtime failure, 2 = usage error).
/// </summary>
internal static class IngestCommand
{
    private static readonly string[] InteractionPatterns = ["*.ndjson", "*.jsonl"];

    /// <summary>What a <c>--spans</c> directory is searched for: the names OTLP/JSON lines files are given.</summary>
    private static readonly string[] SpanPatterns = ["*.jsonl", "*.json", "*.ndjson"];

    public static int Run(IReadOnlyList<string> args, TextWriter @out, TextWriter error)
    {
        var inputs = new List<string>();
        string? tests = null;
        string output = Path.Combine(Directory.GetCurrentDirectory(), "Reports");
        string? title = null;
        var render = PlantUmlRendering.BrowserJs;
        var collapse = true;
        var collapseThreshold = 2;
        int? maxArrows = null;
        int? browserRenderWorkers = null;
        // The library's default until the flag says otherwise (JSON in 3.x, YAML from 4.0.0).
        Kronikol.Reports.NotePayloadFormat? notePayloadFormat = null;
        // The library's default until the flag says otherwise (#85: off in 3.x, on from 4.0.0).
        bool? compressPayloads = null;
        bool? compressReport = null;
        var schema = false;
        // The library's default until the flag says otherwise (shown in 3.x, hidden from 4.0.0).
        bool? headersShown = null;
        var componentDiagram = true;
        bool? diagnosticsSection = null;
        // What --report-options says the report looks like; a flag of its own beats it.
        var told = new SortedDictionary<string, string>(StringComparer.Ordinal);
        var redact = true;
        var redactHeaders = new List<string>();
        var featureName = "Ingested";
        var allowEmpty = false;
        var pairResponses = true;
        var mergeDuplicates = false;
        string? foldUnknown = null;
        var cucumberMessages = new List<string>();
        var includeHooks = false;
        var strictParsing = false;
        var capitalise = true;
        var attributeByWindow = false;
        string? windowFallbackId = null;
        var runWindow = false;
        DateTimeOffset? runStart = null;
        DateTimeOffset? runEnd = null;
        (DateTimeOffset Start, DateTimeOffset End)? setupWindow = null;
        string? setupName = null;
        var otherRuns = new List<OtherRunWindow>();
        var phaseFromSteps = false;
        var separateSetup = false;
        string? attachmentsBase = null;
        // Null: the directory the command runs in, which in CI is the checkout.
        string? sourceRoot = null;
        var cleanAttachments = false;
        var hostDiagnostics = new List<DiagnosticEntry>();
        var spanInputs = new List<string>();
        // Who each party is (#190): the run's options, as an in-process run's ReportConfigurationOptions say it.
        string? serviceId = null;
        string? partiesFile = null;
        string? suite = null;
        // The run's HistoryShapeTemplates (#192 R2, Q7), from a file: a regular expression on a command line is a quoting hazard.
        string? shapeTemplatesFile = null;
        IReadOnlyList<Kronikol.History.HistoryShapeTemplate>? shapeTemplates = null;

        for (var i = 0; i < args.Count; i++)
        {
            var arg = args[i];
            switch (arg)
            {
                case "--tests":
                    if (++i >= args.Count) { error.WriteLine("Missing value for " + arg); return 2; }
                    tests = args[i];
                    break;
                case "-o" or "--output":
                    if (++i >= args.Count) { error.WriteLine("Missing value for " + arg); return 2; }
                    output = args[i];
                    break;
                case "-t" or "--title":
                    if (++i >= args.Count) { error.WriteLine("Missing value for " + arg); return 2; }
                    title = args[i];
                    break;
                case "--render":
                    if (++i >= args.Count) { error.WriteLine("Missing value for " + arg); return 2; }
                    if (!TryParseRender(args[i], out render))
                    {
                        error.WriteLine($"Unknown render mode: {args[i]} (expected browserjs|nodejs|server; local is library-only)");
                        return 2;
                    }
                    if (render == PlantUmlRendering.Local)
                    {
                        // Local rendering runs a delegate the caller sets on ReportConfigurationOptions,
                        // which a command line cannot do. Accepted by the parser (removing an accepted
                        // value is v5's) and refused here, before anything is read or written: through
                        // the pipeline it was an unhandled InvalidOperationException from the diagram
                        // fetcher, printed after the "Ingesting …" lines with a crash exit status and a
                        // message telling the user to set a delegate.
                        error.WriteLine("--render local needs a LocalDiagramRenderer delegate, which only the library API can supply.");
                        error.WriteLine("Use nodejs for offline SVG (needs node on PATH) or browserjs (the default).");
                        return 2;
                    }
                    break;
                case "--feature":
                    if (++i >= args.Count) { error.WriteLine("Missing value for " + arg); return 2; }
                    featureName = args[i];
                    break;
                case "--collapse":
                    collapse = true;
                    break;
                case "--no-collapse":
                    collapse = false;
                    break;
                case "--collapse-threshold":
                    if (++i >= args.Count || !int.TryParse(args[i], out collapseThreshold) || collapseThreshold < 2)
                    {
                        error.WriteLine("--collapse-threshold needs an integer >= 2");
                        return 2;
                    }
                    break;
                case "--max-arrows":
                    if (++i >= args.Count || !int.TryParse(args[i], out var cap) || cap < 1)
                    {
                        error.WriteLine("--max-arrows needs a positive integer");
                        return 2;
                    }
                    maxArrows = cap;
                    break;
                case "--browser-render-workers":
                    if (++i >= args.Count || !int.TryParse(args[i], out var workerCount) || workerCount < 0)
                    {
                        error.WriteLine("--browser-render-workers needs an integer >= 0 (0 renders on the main thread)");
                        return 2;
                    }
                    browserRenderWorkers = workerCount;
                    break;
                case "--report-options":
                    if (++i >= args.Count) { error.WriteLine("Missing value for " + arg); return 2; }
                    if (ReportOptionsFile.Read(args[i], error) is not { } read)
                        return 2;
                    told = read;
                    break;
                case "--note-format":
                    if (++i >= args.Count ||
                        (args[i] != "json" && args[i] != "yaml"))
                    {
                        error.WriteLine("--note-format needs json or yaml");
                        return 2;
                    }
                    notePayloadFormat = args[i] == "yaml"
                        ? Kronikol.Reports.NotePayloadFormat.Yaml
                        : Kronikol.Reports.NotePayloadFormat.Json;
                    break;
                case "--payloads":
                    if (++i >= args.Count ||
                        (args[i] != "plain" && args[i] != "compressed"))
                    {
                        error.WriteLine("--payloads needs plain or compressed");
                        return 2;
                    }
                    compressPayloads = args[i] == "compressed";
                    break;
                case "--data-file":
                    if (++i >= args.Count ||
                        (args[i] != "json" && args[i] != "krkl"))
                    {
                        error.WriteLine("--data-file needs json or krkl");
                        return 2;
                    }
                    compressReport = args[i] == "krkl";
                    break;
                case "--schema":
                    schema = true;
                    break;
                case "--headers":
                    if (++i >= args.Count ||
                        (args[i] != "shown" && args[i] != "hidden"))
                    {
                        error.WriteLine("--headers needs shown or hidden");
                        return 2;
                    }
                    headersShown = args[i] == "shown";
                    break;
                case "--no-component-diagram":
                    componentDiagram = false;
                    break;
                case "--diagnostics-section":
                    // the default since 5.0.0, still taken so a command line written for 4.x runs unchanged
                    diagnosticsSection = true;
                    break;
                case "--no-diagnostics-section":
                    diagnosticsSection = false;
                    break;
                case "--no-redact":
                    redact = false;
                    break;
                case "--redact-header":
                    if (++i >= args.Count) { error.WriteLine("Missing value for " + arg); return 2; }
                    redactHeaders.Add(args[i]);
                    break;
                case "--allow-empty":
                    allowEmpty = true;
                    break;
                case "--chronological":
                    pairResponses = false;
                    break;
                case "--merge-duplicates":
                    mergeDuplicates = true;
                    break;
                case "--cucumber-messages":
                    if (++i >= args.Count) { error.WriteLine("Missing value for " + arg); return 2; }
                    cucumberMessages.Add(args[i]);
                    break;
                case "--include-hooks":
                    includeHooks = true;
                    break;
                case "--fold-unknown":
                    if (++i >= args.Count) { error.WriteLine("Missing value for " + arg); return 2; }
                    foldUnknown = args[i];
                    break;
                case "--strict":
                    strictParsing = true;
                    break;
                case "--no-capitalise" or "--no-capitalize":
                    capitalise = false;
                    break;
                case "--run-window":
                    runWindow = true;
                    break;
                case "--run-start" or "--run-end":
                    if (++i >= args.Count) { error.WriteLine("Missing value for " + arg); return 2; }
                    if (!DateTimeOffset.TryParse(args[i], System.Globalization.CultureInfo.InvariantCulture,
                            System.Globalization.DateTimeStyles.AssumeUniversal | System.Globalization.DateTimeStyles.AdjustToUniversal, out var instant))
                    {
                        error.WriteLine($"{arg} expects an ISO-8601 instant, got '{args[i]}'");
                        return 2;
                    }
                    if (arg == "--run-start") runStart = instant; else runEnd = instant;
                    runWindow = true;
                    break;
                case "--setup-window":
                    if (++i >= args.Count) { error.WriteLine("Missing value for " + arg); return 2; }
                    if (!TryInterval(args[i], openEnd: false, out var setupStart, out var setupEnd))
                    {
                        error.WriteLine($"--setup-window expects <start>/<end>, two ISO-8601 instants, got '{args[i]}'");
                        return 2;
                    }
                    if (setupEnd < setupStart)
                    {
                        error.WriteLine($"--setup-window ends before it starts ({setupStart:o} → {setupEnd:o})");
                        return 2;
                    }
                    setupWindow = (setupStart, setupEnd!.Value);
                    runWindow = true;
                    break;
                case "--setup-name":
                    if (++i >= args.Count) { error.WriteLine("Missing value for " + arg); return 2; }
                    if (string.IsNullOrWhiteSpace(args[i])) { error.WriteLine("--setup-name must not be blank"); return 2; }
                    setupName = args[i];
                    break;
                case "--other-run":
                {
                    if (++i >= args.Count) { error.WriteLine("Missing value for " + arg); return 2; }
                    var equals = args[i].IndexOf('=');
                    if (equals < 0 || !TryInterval(args[i][(equals + 1)..], openEnd: true, out var otherStart, out var otherEnd))
                    {
                        error.WriteLine($"--other-run expects <name>=<start>/[<end>], got '{args[i]}'");
                        return 2;
                    }
                    var otherName = args[i][..equals];
                    if (string.IsNullOrWhiteSpace(otherName))
                    {
                        error.WriteLine($"--other-run needs a name before '=', got '{args[i]}'");
                        return 2;
                    }
                    if (otherEnd < otherStart)
                    {
                        error.WriteLine($"--other-run {otherName} ends before it starts ({otherStart:o} → {otherEnd:o})");
                        return 2;
                    }
                    otherRuns.Add(new OtherRunWindow(otherName, otherStart, otherEnd));
                    runWindow = true;
                    break;
                }
                case "--attribute-by-window":
                    attributeByWindow = true;
                    // The optional value is the capturer's fallback test id ("session"); a following
                    // option or an input path is not one, so only a bare word is consumed.
                    if (i + 1 < args.Count && !args[i + 1].StartsWith('-') && !LooksLikeInput(args[i + 1]))
                        windowFallbackId = args[++i];
                    break;
                case "--phase-from-steps":
                    phaseFromSteps = true;
                    break;
                case "--separate-setup":
                    separateSetup = true;
                    break;
                case "--attachments-base":
                    if (++i >= args.Count) { error.WriteLine("Missing value for " + arg); return 2; }
                    attachmentsBase = args[i];
                    break;
                case "--clean-attachments":
                    cleanAttachments = true;
                    break;
                case "--source-root":
                    if (++i >= args.Count) { error.WriteLine("Missing value for " + arg); return 2; }
                    sourceRoot = args[i];
                    break;
                case "--spans":
                    if (++i >= args.Count) { error.WriteLine("Missing value for " + arg); return 2; }
                    spanInputs.Add(args[i]);
                    break;
                // Each takes its value whatever it looks like: none is optional, as --attribute-by-window's is, which would
                // read a following input path as the value.
                case "--service-id":
                    if (++i >= args.Count) { error.WriteLine("Missing value for " + arg); return 2; }
                    if (string.IsNullOrWhiteSpace(args[i])) { error.WriteLine("--service-id must not be blank"); return 2; }
                    serviceId = args[i].Trim();
                    break;
                case "--parties":
                    if (++i >= args.Count) { error.WriteLine("Missing value for " + arg); return 2; }
                    partiesFile = args[i];
                    break;
                case "--shape-templates":
                    if (++i >= args.Count) { error.WriteLine("Missing value for " + arg); return 2; }
                    shapeTemplatesFile = args[i];
                    break;
                case "--suite":
                    if (++i >= args.Count) { error.WriteLine("Missing value for " + arg); return 2; }
                    if (string.IsNullOrWhiteSpace(args[i])) { error.WriteLine("--suite must not be blank"); return 2; }
                    suite = args[i].Trim();
                    break;
                case "--diagnostic":
                    if (++i >= args.Count) { error.WriteLine("Missing value for " + arg); return 2; }
                    if (!TryParseDiagnostic(args[i], out var diagnostic))
                    {
                        error.WriteLine("--diagnostic needs \"<kind>:<message>\" with a non-empty message (kind = a DiagnosticKind name; anything else counts as Other)");
                        return 2;
                    }
                    hostDiagnostics.Add(diagnostic);
                    break;
                case "-h" or "--help":
                    PrintUsage(@out);
                    return 0;
                default:
                    if (arg.StartsWith('-'))
                    {
                        error.WriteLine($"Unknown option: {arg}");
                        return 2;
                    }
                    inputs.Add(arg);
                    break;
            }
        }

        if (inputs.Count == 0 && cucumberMessages.Count == 0)
        {
            error.WriteLine("No inputs given. Specify one or more NDJSON files, directories, or glob patterns of interaction records.");
            PrintUsage(error);
            return 2;
        }

        // Both given the wrong way round is no window: refused here, where the pipeline can only say so (F10).
        if (runStart is { } givenStart && runEnd is { } givenEnd && givenEnd < givenStart)
        {
            error.WriteLine($"--run-end ({givenEnd:o}) is before --run-start ({givenStart:o})");
            return 2;
        }

        if (setupName is not null && setupWindow is null)
        {
            error.WriteLine("--setup-name needs --setup-window");
            return 2;
        }

        var setup = setupWindow is not { } window ? null
            : setupName is null ? new SetupWindow(window.Start, window.End) : new SetupWindow(window.Start, window.End, setupName);

        if (partiesFile is not null)
        {
            var partiesFull = Path.GetFullPath(partiesFile);
            if (!File.Exists(partiesFull))
            {
                error.WriteLine($"Parties file not found: {partiesFile}");
                return 1;
            }
            partiesFile = partiesFull;
        }

        if (shapeTemplatesFile is not null)
        {
            var templatesFull = Path.GetFullPath(shapeTemplatesFile);
            if (!File.Exists(templatesFull))
            {
                error.WriteLine($"Shape templates file not found: {shapeTemplatesFile}");
                return 1;
            }
            if (ReadShapeTemplates(templatesFull) is not { } read)
            {
                error.WriteLine($"{shapeTemplatesFile} is not a list of rules. A shape templates file holds them as a report's shapeTemplates block does: "
                                + "[{ \"pattern\": ..., \"placeholder\": ... }], each pattern a .NET regular expression and each placeholder what replaces its matches.");
                return 2;
            }
            shapeTemplatesFile = templatesFull;
            shapeTemplates = read;
        }

        if (CliInputs.Resolve(inputs, InteractionPatterns, error) is not { } files)
            return 1;
        if (tests is not null)
        {
            var testsFull = Path.GetFullPath(tests);
            files.Remove(testsFull); // a tests file inside an input directory is not an interaction file
            if (!File.Exists(testsFull))
            {
                error.WriteLine($"Tests file not found: {tests}");
                return 1;
            }
            tests = testsFull;
        }

        for (var i = 0; i < cucumberMessages.Count; i++)
        {
            var full = Path.GetFullPath(cucumberMessages[i]);
            files.Remove(full); // a messages file inside an input directory is not an interaction capture
            if (!File.Exists(full))
            {
                error.WriteLine($"Cucumber messages file not found: {cucumberMessages[i]}");
                return 1;
            }

            cucumberMessages[i] = full;
        }

        var spanFiles = new List<string>();
        if (spanInputs.Count > 0)
        {
            // A file named is a span file; a directory or a glob gives the files in it that hold spans, so one folder can
            // hold everything a harness writes.
            foreach (var spanInput in spanInputs)
            {
                var named = File.Exists(spanInput);
                if (CliInputs.Resolve([spanInput], SpanPatterns, error) is not { } found)
                    return 1;
                foreach (var spanFile in found)
                {
                    if ((named || HoldsSpans(spanFile)) && !spanFiles.Contains(spanFile, StringComparer.OrdinalIgnoreCase))
                        spanFiles.Add(spanFile);
                }
            }

            if (spanFiles.Count == 0)
            {
                error.WriteLine($"No span files found (*.jsonl / *.json / *.ndjson): {string.Join(", ", spanInputs)}");
                return 1;
            }

            foreach (var spanFile in spanFiles)
                files.Remove(spanFile); // a span file inside an input directory is not an interaction capture
        }

        // OpenTelemetry's JSON among the captures, not passed with --spans: one line saying what it is, where reading it
        // as interaction records skipped every one of its lines as malformed.
        foreach (var file in files.Where(HoldsSpans).ToArray())
        {
            files.Remove(file);
            @out.WriteLine($"Skipped {file}: it holds OpenTelemetry spans (resourceSpans), not interaction records; pass it with --spans to draw them as internal flow.");
        }

        if (files.Count == 0 && cucumberMessages.Count == 0)
        {
            error.WriteLine("No matching capture files found (*.ndjson / *.jsonl).");
            return 1;
        }

        @out.WriteLine($"Ingesting {files.Count} capture file(s):");
        foreach (var f in files)
            @out.WriteLine("  " + f);
        if (tests is not null)
            @out.WriteLine($"Tests file: {tests}");
        foreach (var messages in cucumberMessages)
            @out.WriteLine($"Cucumber messages: {messages}");

        List<Kronikol.InternalFlow.FlowSpan>? spans = null;
        if (spanFiles.Count > 0)
        {
            // Read here, where the OTLP reader is: torn lines are counted into the report's diagnostics as a capture's are,
            // and --strict fails on the first.
            var spanMalformed = strictParsing ? null : new List<MalformedLine>();
            spans = [];
            try
            {
                foreach (var spanFile in spanFiles)
                    spans.AddRange(OtlpTraceReader.ReadJsonLines(spanFile, spanMalformed).Select(span => span.ToFlowSpan()));
            }
            catch (FormatException ex)
            {
                error.WriteLine("Failed to read a span file: " + ex.Message);
                return 1;
            }

            foreach (var line in spanMalformed ?? [])
                hostDiagnostics.Add(new DiagnosticEntry(DiagnosticKind.MalformedLine, line.ToString()));
            @out.WriteLine($"Spans: {spans.Count} span(s) from {spanFiles.Count} file(s):");
            foreach (var spanFile in spanFiles)
                @out.WriteLine("  " + spanFile);
        }

        var options = ReportOptionsData.Apply(told, IngestPipeline.DefaultOptions());
        options.ReportsFolderPath = Path.GetFullPath(output);
        // The command speaks with one voice: the library's own run-end pointer goes to Console directly,
        // and this command already reports counts, diagnostics and paths through its own writer. The
        // pointer's substance — the failures and the command that explains them — is printed below instead.
        options.WriteRunSummaryToConsole = false;
        options.PlantUmlRendering = render;
        options.CollapseConsecutiveIdenticalCalls = collapse;
        options.CollapseThreshold = collapseThreshold;
        options.MaxArrowsPerDiagram = maxArrows;
        if (browserRenderWorkers is not null)
            options.BrowserRenderWorkers = browserRenderWorkers.Value;
        if (notePayloadFormat is { } format)
            options.NotePayloadFormat = format;
#pragma warning disable CS0618 // --payloads sets an option obsolete from 5.0.0; it reaches the JSON file until v6 removes both
        if (compressPayloads is { } compress)
            options.CompressTestRunReportPayloads = compress;
#pragma warning restore CS0618
        if (compressReport is { } compressFile)
            options.CompressTestRunReport = compressFile;
        if (schema)
            options.GenerateTestRunReportSchema = true;
        if (headersShown is { } shown)
            options.TestRunReportToggleDefaults.HeadersShown = shown;
        if (!componentDiagram)
            options.GenerateComponentDiagram = false;
        if (diagnosticsSection is { } showDiagnostics)
            options.ShowReportDiagnosticsSection = showDiagnostics;
        options.SeparateSetup = separateSetup;
        options.CapitaliseStepText = capitalise;
        options.CapitaliseTitles = capitalise;
        if (title is not null)
            options.TestRunReportTitle = title;
        // A suite scopes every stable id, so an ingest given one starts a stream of its own in history (#190).
        if (suite is not null)
            options.SuiteName = suite;
        options.ServiceId = serviceId;
        if (partiesFile is not null)
            files.Remove(partiesFile); // a parties file inside an input directory is not an interaction capture
        options.PartiesFilePath = partiesFile;
        if (shapeTemplatesFile is not null)
            files.Remove(shapeTemplatesFile); // nor is a rules file named among the inputs
        if (shapeTemplates is not null)
            options.HistoryShapeTemplates = [.. shapeTemplates];

        if (attachmentsBase is not null && !Directory.Exists(attachmentsBase))
        {
            error.WriteLine($"Attachments base directory not found: {attachmentsBase}");
            return 1;
        }

        var previousRedaction = RequestResponseLogger.Redaction;
        RequestResponseLogger.Redaction = redact
            ? new CaptureRedaction(CaptureRedaction.DefaultSecretHeaders.Concat(redactHeaders))
            : null;

        try
        {
            var result = IngestPipeline.Run(new IngestRequest
            {
                InteractionFiles = files,
                TestsFile = tests,
                Options = options,
                DefaultFeatureName = featureName,
                AllowEmpty = allowEmpty,
                CallTreeOrdering = pairResponses,
                MergeDuplicateInteractions = mergeDuplicates,
                FoldUnknownTestsInto = foldUnknown is null ? null : new UnknownTestFold(foldUnknown),
                CucumberMessagesFiles = cucumberMessages,
                IncludeHooks = includeHooks,
                StrictParsing = strictParsing,
                AttributeByTestWindow = attributeByWindow,
                WindowAttributionFallbackId = windowFallbackId,
                DropOutsideRunWindow = runWindow,
                RunStartedAt = runStart,
                RunEndedAt = runEnd,
                SetupWindow = setup,
                OtherRunWindows = otherRuns,
                PhaseFromSteps = phaseFromSteps,
                AttachmentsBase = attachmentsBase is null ? null : Path.GetFullPath(attachmentsBase),
                SourceRoot = sourceRoot,
                CleanAttachments = cleanAttachments,
                HostDiagnostics = hostDiagnostics,
                // Given, they turn internal flow on: the pipeline draws them in place of this process's span store.
                Spans = spans,
            });

            if (!result.Generated)
            {
                error.WriteLine("Nothing to report: no interaction or test records were found in the inputs.");
                return 1;
            }

            // The pointer below counts tests, so the scenarios that are not tests (the fold) are named here (plans/RUN_WINDOW_PLAN.md R1).
            var notATest = result.Features.Sum(f => f.Scenarios.Count(s => s.NotATest));
            @out.WriteLine($"Replayed {result.InteractionCount} interaction record(s) into {result.ScenarioCount} scenario(s)"
                           + (notATest > 0 ? $", {notATest} of them not a test." : "."));
            // One line per pass, in the order the passes run, not a diagnostic: the diagnostics list means "silence is a
            // clean run", and this is the option doing what it was asked. Zero is printed too, since it is the value worth a
            // look (a capture whose calls already name their tests, steps with no durationMs).
            if (setup is not null)
                @out.WriteLine($"--setup-window: {result.SetupRecords} interaction record(s) outside the run window kept in \"{setup.ScenarioName}\".");
            if (otherRuns.Count > 0)
                @out.WriteLine($"--other-run: {result.OtherRunRecords.Values.Sum()} interaction record(s) outside the run window left to other runs"
                               + (result.OtherRunRecords.Count == 0 ? "." : ": " + string.Join(", ", result.OtherRunRecords.Select(r => $"{r.Key} {r.Value}")) + "."));
            if (attributeByWindow)
                @out.WriteLine($"--attribute-by-window: {result.WindowAttributedRecords} interaction record(s) attributed to a test by time window.");
            if (phaseFromSteps)
                @out.WriteLine($"--phase-from-steps: {result.PhasedRecords} interaction record(s) took the phase of the step their call started in.");
            PrintDiagnostics(result.Diagnostics, @out);
            ExplainBlankSpecifications(result.Features, options, @out);
            ExplainStepsAtOnce(result, @out);
            // What THIS ingest wrote, from the Run.json it ends with: a run names what its outputs wrote,
            // never what exists, since a file an earlier ingest left behind exists and naming it hands the
            // reader that run's bytes under this one's heading.
            var written = RunManifest.TryRead(result.ReportsDirectory)?.Files ?? [];
            var summary = RunSummaryConsoleWriter.Summarise(
                result.Features,
                result.ReportsDirectory,
                new[] { "TestRunReport.html", "TestRunReport.json", "TestRunReport.krkl", "Failures.md", LabsReportGenerator.FileName("TestRunReport") }.Where(written.Contains),
                agentInstructionsWritten: File.Exists(Path.Combine(result.ReportsDirectory, AgentInstructionsGenerator.ClaudeFileName)),
                // The same suite the pipeline wrote the report under. Without it this pointer prints ids
                // computed with no suite at all, addressing a report whose own ids were computed with one
                // — and since `WriteRunSummaryToConsole` is off just above, this is the ONLY pointer an
                // ingest user sees, so there is no correctly-scoped second voice to catch the drift. The
                // shipped CLI agrees by luck (RunSuite rejects the name `Kronikol.Tool`); it stops
                // agreeing the moment an ingest is given a suite or runs inside a host that resolves one.
                suite: RunSuite.Resolve(options));
            // The whole pointer, through the writer that also emits the `::notice`. It used to print two
            // lines of its own naming the directory and the HTML, and then Skip(1) the pointer's first
            // line as a duplicate — but that line is the one carrying the FILE SIZES, and the size is the
            // whole warning. A reader never told `TestRunReport.json 48.2 MB` has no reason not to open
            // it, which is the single behaviour the rest of this design exists to prevent (a .krkl is named with its own
            // reason, that it is compressed and read by kronikol query, F26). This is also
            // the only pointer an ingest user sees (`WriteRunSummaryToConsole` is off above) and the one
            // channel where a workflow annotation is guaranteed to survive: `ingest` runs as a CI step and
            // owns its stdout, which the library pointer under VSTest does not.
            var said = RunEndOutput.To(@out.WriteLine);
            RunSummaryConsoleWriter.Write(summary, CiEnvironmentDetector.Detect(), said.Say, said.Command);

            return 0;
        }
        catch (FormatException ex)
        {
            error.WriteLine("Failed to read a capture file: " + ex.Message);
            return 1;
        }
        catch (FileNotFoundException ex)
        {
            error.WriteLine(ex.Message + (ex.FileName is not null ? $" ({ex.FileName})" : ""));
            return 1;
        }
        finally
        {
            RequestResponseLogger.Redaction = previousRedaction;
        }
    }

    /// <summary>
    /// The specification outputs are written blank when any scenario failed, or has a default in place of a
    /// verdict (a test that started and never ended), so a run cannot publish half-truths as documentation (the
    /// rule Generated-Reports documents for in-process runs). On
    /// this path nothing said so, and a user whose first ingest was of a red run found two empty files.
    /// One line, not a diagnostic: the diagnostics list means "silence is a clean run", and this is the
    /// run behaving as designed.
    /// </summary>
    private static void ExplainBlankSpecifications(Feature[] features, ReportConfigurationOptions options, TextWriter @out)
    {
        var blank = new List<string>();
        if (options.GenerateSpecificationsReport)
            blank.Add($"{options.HtmlSpecificationsFileName}.html");
        if (options.GenerateSpecificationsData)
        {
            // The generator's own mapping of format to extension, which is not reachable from here.
            var extension = options.SpecificationsDataFormat switch
            {
                DataFormat.Json => "json",
                DataFormat.Xml => "xml",
                _ => "yml",
            };
            blank.Add($"{options.YamlSpecificationsFileName}.{extension}");
        }
        if (blank.Count == 0)
            return;

        // The scenarios the specifications describe (a scenario that is not a test is not one of them), and the
        // generator's predicate: a failure, or a result that is a default rather than a verdict, blanks the files.
        var scenarios = ReportGenerator.SpecifiedFeatures(features).SelectMany(f => f.Scenarios ?? []).ToArray();
        var failed = scenarios.Count(s => s.Result == ExecutionResult.Failed);
        var defaulted = scenarios.Count(s => s.Result != ExecutionResult.Failed && s.ResultDefaulted);
        if (failed == 0 && defaulted == 0)
            return;

        var why = (failed, defaulted) switch
        {
            (_, 0) => $"{failed} of {scenarios.Length} scenario(s) failed",
            (0, _) => $"{defaulted} of {scenarios.Length} scenario(s) have no verdict, only a default",
            _ => $"{failed} of {scenarios.Length} scenario(s) failed, and {defaulted} of {scenarios.Length} have no verdict, only a default",
        };
        var names = blank.Count == 1 ? blank[0] + " is" : string.Join(" and ", blank) + " are";
        @out.WriteLine($"{names} blank: {why}, and the specification is only published from a green run.");
    }

    /// <summary>How many scenarios a line about several names, before it counts the rest.</summary>
    private const int MaxScenariosNamed = 10;

    /// <summary>
    /// Names the scenarios two of whose sibling steps ran at once by their times (#240, plans/INGEST_STEP_TREE_PLAN.md Q12): a
    /// call made while both ran reads the step they ran under, or none at the top level, as time cannot say which of the two
    /// made it. Durations that run past the next step's start read the same way, so a tests file with such durations says why
    /// its calls read no step here. One line, not a diagnostic, for the reason the lines above give; a suite that runs steps
    /// together does so in most of its tests, so it names the first ten and counts the rest.
    /// </summary>
    private static void ExplainStepsAtOnce(IngestResult result, TextWriter @out)
    {
        var tests = result.TestsWithStepsAtOnce.ToHashSet(StringComparer.Ordinal);
        var scenarios = result.Features.SelectMany(f => f.Scenarios).Where(s => tests.Contains(s.Id)).ToArray();
        if (scenarios.Length == 0)
            return;

        // One title can be several scenarios, as one test in three browsers is.
        var names = scenarios.Select(s => $"\"{s.DisplayName}\"").Distinct().ToArray();

        var more = names.Length > MaxScenariosNamed ? $" … and {names.Length - MaxScenariosNamed} more" : "";
        @out.WriteLine($"Steps ran at once in {scenarios.Length} scenario(s), so a call made while two of them ran reads the step they ran "
                       + $"under, or none at the top level: {string.Join(", ", names.Take(MaxScenariosNamed))}{more}.");
    }

    /// <summary>
    /// An interval as two ISO-8601 instants joined by <c>/</c>, each read as <c>--run-start</c> reads one; with
    /// <paramref name="openEnd"/>, an empty end is a window still open.
    /// </summary>
    private static bool TryInterval(string value, bool openEnd, out DateTimeOffset start, out DateTimeOffset? end)
    {
        end = null;
        var slash = value.IndexOf('/');
        if (slash < 0)
        {
            start = default;
            return false;
        }
        if (!TryInstant(value[..slash], out start))
            return false;
        if (slash == value.Length - 1)
            return openEnd;
        if (!TryInstant(value[(slash + 1)..], out var closes))
            return false;
        end = closes;
        return true;
    }

    private static bool TryInstant(string value, out DateTimeOffset instant) =>
        DateTimeOffset.TryParse(value, System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.AssumeUniversal | System.Globalization.DateTimeStyles.AdjustToUniversal, out instant);

    /// <summary>
    /// Prints what the ingest wants the operator to know: skipped torn lines, diagrams that could not be
    /// produced, outputs that failed, labels that still do not read as sentences. Silence means a clean run.
    /// </summary>
    private static void PrintDiagnostics(IReadOnlyList<DiagnosticEntry> diagnostics, TextWriter @out)
    {
        if (diagnostics.Count == 0)
            return;

        var malformed = diagnostics.Where(d => d.Kind == DiagnosticKind.MalformedLine).ToArray();
        if (malformed.Length > 0)
        {
            @out.WriteLine($"{malformed.Length} malformed line(s) skipped:");
            foreach (var entry in malformed.Take(5))
                @out.WriteLine("  " + entry.Message);
            if (malformed.Length > 5)
                @out.WriteLine($"  … and {malformed.Length - 5} more");
        }

        foreach (var entry in diagnostics.Where(d => d.Kind != DiagnosticKind.MalformedLine))
            @out.WriteLine("  " + entry);
    }

    /// <summary>
    /// Parses a <c>--diagnostic</c> value: <c>&lt;kind&gt;:&lt;message&gt;</c>, where the kind is a
    /// <see cref="DiagnosticKind"/> name (case-insensitive; anything else — or no colon at all — is
    /// <see cref="DiagnosticKind.Other"/>) and the message is free text. False when the message is empty.
    /// </summary>
    internal static bool TryParseDiagnostic(string value, out DiagnosticEntry entry)
    {
        entry = null!;
        if (string.IsNullOrWhiteSpace(value))
            return false;

        var colon = value.IndexOf(':');
        var kind = DiagnosticKind.Other;
        var message = value.Trim();
        if (colon > 0 && Enum.TryParse<DiagnosticKind>(value[..colon].Trim(), ignoreCase: true, out var parsed))
        {
            kind = parsed;
            message = value[(colon + 1)..].Trim();
        }

        if (message.Length == 0)
            return false;

        entry = new DiagnosticEntry(kind, message);
        return true;
    }

    /// <summary>
    /// Whether <paramref name="path"/> is OTLP/JSON (<c>{"resourceSpans":…}</c>) rather than interaction records: its first
    /// member, within the file's first few kilobytes, is <c>resourceSpans</c>.
    /// </summary>
    private static bool HoldsSpans(string path)
    {
        try
        {
            using var reader = new StreamReader(path);
            var head = new char[4096];
            var read = reader.ReadBlock(head, 0, head.Length);
            return IsALineOfSpans(new string(head, 0, read));
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    internal static bool IsALineOfSpans(string line) => SpansHead.IsMatch(line);

    private static readonly System.Text.RegularExpressions.Regex SpansHead =
        new(@"^\uFEFF?\s*\{\s*""resource_?[sS]pans""\s*:", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>Whether an argument looks like a capture input (a path) rather than an option's value.</summary>
    private static bool LooksLikeInput(string value) =>
        value.Contains('/') || value.Contains('\\') || File.Exists(value) || Directory.Exists(value);

    internal static bool TryParseRender(string value, out PlantUmlRendering rendering)
    {
        switch (value.Trim().ToLowerInvariant())
        {
            case "browserjs" or "browser" or "js": rendering = PlantUmlRendering.BrowserJs; return true;
            case "nodejs" or "node": rendering = PlantUmlRendering.NodeJs; return true;
            case "local": rendering = PlantUmlRendering.Local; return true;
            case "server": rendering = PlantUmlRendering.Server; return true;
            default: rendering = PlantUmlRendering.BrowserJs; return false;
        }
    }

    /// <summary>
    /// The rules of a <c>--shape-templates</c> file (#192 R2), or null when it is not a list of them: an array of objects,
    /// each with a string <c>pattern</c> and, as a report's block may leave out, a string <c>placeholder</c>.
    /// </summary>
    internal static IReadOnlyList<Kronikol.History.HistoryShapeTemplate>? ReadShapeTemplates(string path)
    {
        try
        {
            using var document = System.Text.Json.JsonDocument.Parse(File.ReadAllText(path));
            if (document.RootElement.ValueKind != System.Text.Json.JsonValueKind.Array)
                return null;
            var rules = new List<Kronikol.History.HistoryShapeTemplate>();
            foreach (var rule in document.RootElement.EnumerateArray())
            {
                if (rule.ValueKind != System.Text.Json.JsonValueKind.Object
                    || !rule.TryGetProperty("pattern", out var pattern) || pattern.ValueKind != System.Text.Json.JsonValueKind.String)
                    return null;
                var placeholder = "";
                if (rule.TryGetProperty("placeholder", out var written))
                {
                    if (written.ValueKind != System.Text.Json.JsonValueKind.String)
                        return null;
                    placeholder = written.GetString()!;
                }
                rules.Add(new Kronikol.History.HistoryShapeTemplate(pattern.GetString()!, placeholder));
            }
            return rules;
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }
    }

    public static void PrintUsage(TextWriter w)
    {
        w.WriteLine("Usage: kronikol ingest <inputs...> [--tests <file>] [-o <dir>] [--render <mode>] [-t <title>] [options]");
        w.WriteLine();
        w.WriteLine("  Replays NDJSON interaction captures (one JSON object per line, the httpInteraction shape");
        w.WriteLine("  plus testId/testName) into a full Kronikol report: TestRunReport.html, the data files and");
        w.WriteLine("  the component diagram. Any capturer in any language can produce the input.");
        w.WriteLine();
        w.WriteLine("Arguments:");
        w.WriteLine("  <inputs...>              Files, directories (searched recursively for *.ndjson / *.jsonl), or globs.");
        w.WriteLine("Options:");
        w.WriteLine("  --tests <file>           Tests NDJSON (start/step/end records) supplying outcome, duration and steps.");
        w.WriteLine("  -o, --output <dir>       Output directory (default: ./Reports).");
        w.WriteLine("  --render <mode>          browserjs (default, needs internet at view time) | nodejs | server; local is library-only.");
        w.WriteLine("  -t, --title <text>       Report title.");
        w.WriteLine("  --suite <name>           The suite the run belongs to. It scopes every scenario's stableId, so an ingest");
        w.WriteLine("                           given one starts a history stream of its own (default: none).");
        w.WriteLine("  --service-id <id>        The service the run is about: the report's serviceId (5.15.0).");
        w.WriteLine("  --parties <file>         A parties file (partiesFormatVersion 1) saying who each party is; without it,");
        w.WriteLine("                           .kronikol/parties.json above the directory the ingest runs in, or $KRONIKOL_PARTIES.");
        w.WriteLine("  --shape-templates <file> The run's HistoryShapeTemplates, as JSON in the shape of a report's shapeTemplates");
        w.WriteLine("                           block: [{ \"pattern\": ..., \"placeholder\": ... }]. History's fingerprints and the");
        w.WriteLine("                           query's route read a call's path through them.");
        w.WriteLine("  --feature <name>         Feature name for tests without one (default: Ingested).");
        w.WriteLine("  --collapse | --no-collapse   Collapse consecutive identical calls into a loop fragment (default: on).");
        w.WriteLine("  --collapse-threshold <n> Minimum run length to collapse (default: 2).");
        w.WriteLine("  --max-arrows <n>         Cap request/response pairs per diagram; the rest is summarised.");
        w.WriteLine("  --browser-render-workers <n>  Web Workers the browserjs report renders diagrams on (default: 4, capped by");
        w.WriteLine("                           the viewer's CPU count); 0 renders on the main thread as before 3.0.45.");
        w.WriteLine("  --report-options <file>  What the report looks like, as a JSON object of report options, for the ones without a");
        w.WriteLine("                           flag: { \"testRunReportToggleDefaults\": { \"featuresExpanded\": true } }. A flag beats");
        w.WriteLine("                           it, and a name or a value it does not know is refused with exit 2.");
        w.WriteLine("  --note-format <json|yaml>  Initial display format for JSON note payloads in the browserjs report");
        w.WriteLine("                           (default: yaml); readers can still switch either way in the report.");
        w.WriteLine("  --payloads <plain|compressed>  How TestRunReport.json (--data-file json) holds a body or diagram of");
        w.WriteLine("                           8,192 characters or more: as text, or compressed in place (formatVersion 2,");
        w.WriteLine("                           read by kronikol 3.35.0 and later). Default: compressed. Obsolete from 5.0.0,");
        w.WriteLine("                           as a .krkl holds every payload as text, and removed in v6.");
        w.WriteLine("  --data-file <json|krkl>  The data file the ingest writes: TestRunReport.json, or TestRunReport.krkl, the");
        w.WriteLine("                           same report compressed whole (a twentieth of the size on a report of small");
        w.WriteLine("                           payloads), read by kronikol 4.30.0 and later (kronikol decode writes its JSON).");
        w.WriteLine("                           Default: krkl from 5.0.0; json in 4.x.");
        w.WriteLine("  --schema                 Also write the data file's schema beside it, TestRunReport.schema.json; 5.0.0");
        w.WriteLine("                           writes none unless asked.");
        w.WriteLine("  --headers <shown|hidden>  Whether the browserjs report's diagrams start with request and response");
        w.WriteLine("                           headers in their notes (default: hidden); readers can still switch either way.");
        w.WriteLine("  --no-component-diagram   Skip ComponentDiagram.html.");
        w.WriteLine("  --no-redact              Do not redact credential headers at ingest (default: redact).");
        w.WriteLine("  --redact-header <name>   Additional header to redact (repeatable).");
        w.WriteLine("  --allow-empty            Generate even when nothing was ingested.");
        w.WriteLine("  --chronological          Strict timestamp order (default: call-tree order — each response follows its");
        w.WriteLine("                           request, calls made while handling a request nest inside it).");
        w.WriteLine("  --merge-duplicates       Fold the wire and span views of the same call into one arrow (a proxy/TCP tap");
        w.WriteLine("                           and an OTLP span tap both saw it): span trace id, wire body and status.");
        w.WriteLine("  --cucumber-messages <f>  Cucumber Messages NDJSON (repeatable) — playwright-bdd's cucumberReporter('message'),");
        w.WriteLine("                           cucumber-js --format message, Cucumber-JVM --plugin message. Its Gherkin structure");
        w.WriteLine("                           wins over --tests for the scenarios it owns.");
        w.WriteLine("  --include-hooks          Keep Cucumber hook steps (BeforeEach hook and friends) in the step list.");
        w.WriteLine("  --fold-unknown <name>    Collect interactions of test ids absent from --tests into one scenario");
        w.WriteLine("                           with this name (e.g. \"Traffic outside any test\").");
        w.WriteLine("  --strict                 Fail on the first malformed capture line (default: skip and report them).");
        w.WriteLine("  --no-capitalise          Leave step/assertion labels and feature/rule/scenario titles exactly as");
        w.WriteLine("                           the producer wrote them (default: upper-case the first letter of");
        w.WriteLine("                           keyword-less labels and of every title).");
        w.WriteLine("  --attribute-by-window [id]  Attribute interactions that carry no testId to the test that was");
        w.WriteLine("                           running when their call was made, and print how many it attributed; the");
        w.WriteLine("                           optional id is the capturer's fallback marker (e.g. \"session\") which");
        w.WriteLine("                           counts as \"no testId\".");
        w.WriteLine("  --run-window             Keep only this run's traffic: drop interactions whose request lies before");
        w.WriteLine("                           the earliest tests record (a testrun/started marker, if the host writes one)");
        w.WriteLine("                           or after the testrun end marker — the previous run's and the stack's start-up");
        w.WriteLine("                           traffic otherwise lands in --fold-unknown.");
        w.WriteLine("  --run-start <iso>        Explicit run window bounds (UTC); each implies --run-window.");
        w.WriteLine("  --run-end <iso>");
        w.WriteLine("  --setup-window <start>/<end>  Keep the stack's start-up: interactions outside the run window whose");
        w.WriteLine("                           call began in this window (two instants, UTC) are kept in one scenario, drawn");
        w.WriteLine("                           first, in the Setup phase, that is not a test; implies --run-window.");
        w.WriteLine("  --setup-name <name>      The setup scenario's name (default \"Stack start-up\"); needs --setup-window.");
        w.WriteLine("  --other-run <name>=<start>/[<end>]  Another run on the same stack: interactions outside the run window");
        w.WriteLine("                           whose call began in its window are left to its report and not counted as");
        w.WriteLine("                           dropped; an empty end is a run still going. Repeatable; implies --run-window.");
        w.WriteLine("  --phase-from-steps       Give each interaction the phase (Setup or Action) of the Given/When/Then step");
        w.WriteLine("                           its call started in (a response takes its request's phase), in the data");
        w.WriteLine("                           files and for kronikol query, and print how many records took one. The");
        w.WriteLine("                           diagram's Setup partition is --separate-setup's.");
        w.WriteLine("  --separate-setup         Draw each test's setup calls inside a Setup partition: the calls before its");
        w.WriteLine("                           first When/Then step, where a Given step came before it, else before its first");
        w.WriteLine("                           call phased Action, where one phased Setup did. It ends at the test's first");
        w.WriteLine("                           act, whatever Given comes later. A capture's own boundary wins.");
        w.WriteLine("  --attachments-base <dir> Resolve relative attachment paths in --tests, and relative attachment URLs in");
        w.WriteLine("                           --cucumber-messages, against this directory (default: the working directory).");
        w.WriteLine("  --source-root <dir>      Write a tests record's absolute sourceFile relative to this directory (default: the");
        w.WriteLine("                           current directory, which in CI is the checkout); one outside it is kept and counted.");
        w.WriteLine("  --spans <file|dir|glob>  OTLP/JSON lines (one {\"resourceSpans\":…} object per line, as OpenTelemetry JS's");
        w.WriteLine("                           JsonTraceSerializer and the Collector's file exporter write them; repeatable): the");
        w.WriteLine("                           services' spans, drawn as each call's internal flow. A call joins its spans by its");
        w.WriteLine("                           activityTraceId and activitySpanId. Turns internal flow on; all spans are drawn. A");
        w.WriteLine("                           directory or glob gives only its files that hold spans, so one folder can hold all.");
        w.WriteLine("  --clean-attachments      Empty the report's attachments/ folder first, so it holds this run only.");
        w.WriteLine("  --diagnostic <kind>:<msg> Carry a host diagnostic into the report (repeatable) — e.g. a tap's capture");
        w.WriteLine("                           health: \"CaptureDegraded:tap-di-redis: decoding disabled on 1 connection\".");
        w.WriteLine("                           kind = a DiagnosticKind name (unknown → Other); it lands in IngestResult.Diagnostics");
        w.WriteLine("                           and the data file's diagnostics array, on the labs page beside the report");
        w.WriteLine("                           (TestRunReport.labs.html), and in the HTML report's Diagnostics tab.");
        w.WriteLine("  --no-diagnostics-section Leave the Diagnostics tab out of the HTML report: every diagnostic is still on the");
        w.WriteLine("                           labs page, in the data file and printed here. --diagnostics-section, the");
        w.WriteLine("                           default since 5.0.0, is still taken.");
        w.WriteLine("  -h, --help               Show this help.");
        w.WriteLine();
        w.WriteLine("Example:");
        w.WriteLine("  kronikol ingest ./captures --tests ./captures/tests.ndjson -o ./Reports -t \"E2E run\"");
    }
}

/// <summary>Shared file/dir/glob expansion for CLI verbs, and how they say what they left.</summary>
internal static class CliInputs
{
    /// <summary>
    /// Expands the inputs into a deduplicated, ordered list of files. A directory is searched recursively
    /// for each of <paramref name="patterns"/>; an existing file is taken as-is; anything else is treated
    /// as a glob (top directory only). Unmatched inputs are reported to <paramref name="error"/> and skipped. Null, with
    /// the reason written, when a folder below one cannot be listed: it may hold a capture, and what is made of the rest
    /// would read as all of them.
    /// </summary>
    /// <remarks>
    /// What Kronikol itself writes as JSON lines is no capture, and an ingest writes one under its own output. Found there again,
    /// each line of it was a malformed record in the next report's diagnostics, and failed <c>--strict</c>. It is left when it has
    /// the name and holds no capture, and only when found: one that is given is read.
    /// </remarks>
    public static List<string>? Resolve(IEnumerable<string> inputs, string[] patterns, TextWriter error)
    {
        var result = new List<string>();
        var written = new SortedSet<string>(StringComparer.FromComparison(FolderSweep.PathComparison));
        var seen = new HashSet<string>(StringComparer.FromComparison(FolderSweep.PathComparison));

        void Add(string path)
        {
            var full = Path.GetFullPath(path);
            if (seen.Add(full))
                result.Add(full);
        }

        void AddFound(IEnumerable<string> found)
        {
            foreach (var f in found.OrderBy(x => x, StringComparer.Ordinal))
            {
                if (ReportFolders.IsJsonLinesKronikolWrites(Path.GetFileName(f)) && !HoldsACapture(f))
                    written.Add(Path.GetFullPath(f));
                else
                    Add(f);
            }
        }

        foreach (var input in inputs)
        {
            if (Directory.Exists(input))
            {
                try
                {
                    foreach (var pattern in patterns)
                        AddFound(FolderSweep.Files(input, pattern));
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    error.WriteLine($"Could not look for captures: {exception.Message}");
                    return null;
                }
            }
            else if (File.Exists(input))
            {
                Add(input);
            }
            else
            {
                var dir = Path.GetDirectoryName(input);
                var pattern = Path.GetFileName(input);
                var baseDir = string.IsNullOrEmpty(dir) ? Directory.GetCurrentDirectory() : dir;
                if (string.IsNullOrEmpty(pattern) || !Directory.Exists(baseDir))
                {
                    error.WriteLine($"Input not found: {input}");
                    continue;
                }

                var matches = Directory.EnumerateFiles(baseDir, pattern, SearchOption.TopDirectoryOnly).ToArray();
                if (matches.Length == 0)
                    error.WriteLine($"No files matched: {input}");
                AddFound(matches);
            }
        }

        written.ExceptWith(result);
        if (written.Count > 0)
            error.WriteLine($"skipped {Files(written.Count)} Kronikol writes, which {(written.Count == 1 ? "holds" : "hold")} no captures ({NamesOf(written)})");
        return result;
    }

    /// <summary>Whether any line of the file is a call, or a list of spans, which <c>--spans</c> looks for: no line that Kronikol writes of its own is either.</summary>
    private static bool HoldsACapture(string path)
    {
        try
        {
            using var reader = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite));
            while (reader.ReadLine() is { } line)
            {
                if (IngestCommand.IsALineOfSpans(line) || IsACall(line))
                    return true;
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // The ledger, most likely, which a run that is ending holds.
        }
        return false;

        static bool IsACall(string line)
        {
            try { return !string.IsNullOrWhiteSpace(line) && InteractionRecord.FromJson(line) is not null; }
            catch (System.Text.Json.JsonException) { return false; }
        }
    }

    /// <summary>A number of files, in words.</summary>
    internal static string Files(int count) => $"{count} file{(count == 1 ? "" : "s")}";

    /// <summary>The first five of the files, and how many more there are.</summary>
    internal static string FirstOf(IReadOnlyCollection<string> files) =>
        string.Join(", ", files.Take(5)) + (files.Count > 5 ? $" and {files.Count - 5} more" : "");

    /// <summary>What the files are called, each name once.</summary>
    internal static string NamesOf(IEnumerable<string> files) =>
        string.Join(", ", files.Select(Path.GetFileName).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal));
}
