using Kronikol.Reports;
using Kronikol.Tracking;

namespace Kronikol.Ingestion;

/// <summary>
/// Builds the <see cref="Feature"/>[] model the report generator needs from tests-file records
/// (<see cref="TestRunRecord"/>) and/or the ingested interaction logs. A scenario is created for every
/// distinct test id seen in either source; outcome, duration, structure (steps, background, doc-strings,
/// tables), classification (tags, rule, outline and example values) and artefacts (attachments) come
/// from the tests file when present.
/// </summary>
public static class FeatureSynthesizer
{
    /// <summary>Result of <see cref="Build(IEnumerable{TestRunRecord}, IEnumerable{RequestResponseLog}, string, ExecutionResult, string)"/>.</summary>
    /// <param name="Features">Features grouped by <see cref="TestRunRecord.Feature"/> (or the default feature name).</param>
    /// <param name="Start">Earliest timestamp observed (UTC) — the run start.</param>
    /// <param name="End">Latest timestamp observed (UTC) — the run end.</param>
    /// <param name="TestNames">Display name per test id, for normalising log <c>TestName</c>s.</param>
    public sealed record Result(Feature[] Features, DateTime Start, DateTime End, IReadOnlyDictionary<string, string> TestNames)
    {
        /// <summary>
        /// How many scenarios started but never reported an end, and so were given
        /// <c>resultWhenUnknown</c> rather than a recorded verdict. Zero is the happy path; anything else
        /// means that many scenarios' results are a default, not an observation — which with the
        /// compatibility default of <see cref="ExecutionResult.Passed"/> is the difference between a green
        /// report and a crashed worker.
        /// </summary>
        public int DefaultedResultCount { get; init; }

        /// <summary>
        /// How many tests-file attachments of scenarios the Cucumber messages own are listed beside a messages copy of the
        /// same name, because the reporter's file and the copy have different bytes
        /// (<see cref="Cucumber.CucumberFeatureMerger.Merge"/>). The pipeline reports the count as a diagnostic.
        /// </summary>
        internal int AttachmentsKeptTwice { get; init; }

        /// <summary>Attachment records whose path was blank, which no report can hold: said in the run's attachment entry (#148 F16).</summary>
        internal int BlankAttachmentPaths { get; init; }

        /// <summary>Whether any attachment path was relative, so the entry names the base it was read against (#148).</summary>
        internal bool RelativeAttachmentPaths { get; init; }
    }

    /// <summary>
    /// Synthesises features. <paramref name="defaultFeatureName"/> groups scenarios that carry no feature.
    /// <paramref name="resultWhenUnknown"/> is the verdict for tests that have interactions but no <c>end</c> record.
    /// <paramref name="attachmentsBase"/> resolves relative <c>attachment</c> paths (default: the current directory).
    /// </summary>
    /// <remarks>
    /// Pass <paramref name="testRecords"/> in the order their file has them: what shares an instant is told apart by it, and a step with
    /// no timestamp keeps its place in it (<see cref="BuildStepTree"/>). A test with several <c>start</c> records is one test retried
    /// (<see cref="TestRunRecord.Attempt"/>): its scenario is its last attempt, with <see cref="Scenario.Attempt"/> set, which the
    /// report draws its retry badge from.
    /// </remarks>
    public static Result Build(
        IEnumerable<TestRunRecord>? testRecords,
        IEnumerable<RequestResponseLog>? logs,
        string defaultFeatureName = "Ingested",
        ExecutionResult resultWhenUnknown = ExecutionResult.Passed,
        string? attachmentsBase = null)
    {
        var records = (testRecords ?? []).ToList();
        return Build(records, logs, defaultFeatureName, resultWhenUnknown, attachmentsBase, TestAttempts.Of(records));
    }

    /// <summary>
    /// <see cref="Build(IEnumerable{TestRunRecord}?, IEnumerable{RequestResponseLog}?, string, ExecutionResult, string?)"/>
    /// with the attempts the caller split <paramref name="records"/> into: the pipeline's, which count only the Cucumber
    /// lane's starts for a scenario the messages own.
    /// </summary>
    internal static Result Build(
        List<TestRunRecord> records,
        IEnumerable<RequestResponseLog>? logs,
        string defaultFeatureName,
        ExecutionResult resultWhenUnknown,
        string? attachmentsBase,
        TestAttempts attempts,
        SetupWindow? setup = null,
        IReadOnlySet<string>? barsInCapture = null,
        IReadOnlyDictionary<string, IngestStepTree.Tree>? trees = null)
    {
        var logList = (logs ?? []).ToList();

        var byTest = new Dictionary<string, TestAccumulator>(StringComparer.Ordinal);
        var attachmentPaths = new AttachmentPathNotes();
        var order = new List<string>();

        // #240: a caller that built no trees (the public overload) gets them here, from each test's records in the file's
        // order, which the sort below loses.
        var inFile = new Dictionary<string, List<TestRunRecord>>(StringComparer.Ordinal);
        if (trees is null)
        {
            foreach (var record in records)
            {
                if (string.IsNullOrWhiteSpace(record.TestId) || !TestRunRecord.IsKnownEvent(record.Event) || attempts.IsEarlier(record))
                    continue;
                if (!inFile.TryGetValue(record.TestId, out var list))
                    inFile[record.TestId] = list = [];
                list.Add(record);
            }
        }

        IngestStepTree.OldestFirst(inFile.Values);
        var fileOrder = IngestStepTree.OrderOf(inFile.Values);

        TestAccumulator Get(string testId)
        {
            if (!byTest.TryGetValue(testId, out var acc))
            {
                acc = new TestAccumulator(testId);
                byTest[testId] = acc;
                order.Add(testId);
            }

            return acc;
        }

        foreach (var record in records.OrderBy(r => r.Timestamp ?? DateTimeOffset.MinValue))
        {
            if (string.IsNullOrWhiteSpace(record.TestId))
                continue;
            // Only the events this synthesiser understands create a scenario: a producer may add
            // run-level or future events (a Playwright reporter's `testrun`), and an unknown event
            // must not become a phantom scenario (one that, never ending, renders as Failed and
            // blanks the living documentation of an otherwise green run).
            if (!TestRunRecord.IsKnownEvent(record.Event))
                continue;
            // A retried test is its last attempt; the earlier ones leave its attempt number, and the time the test began.
            if (attempts.IsEarlier(record))
                continue;
            var acc = Get(record.TestId);
            if (!string.IsNullOrWhiteSpace(record.TestName)) acc.Name = record.TestName;
            if (!string.IsNullOrWhiteSpace(record.Feature)) acc.Feature = record.Feature;

            switch (record.Event?.ToLowerInvariant())
            {
                case TestRunRecord.Events.Start:
                    acc.Start ??= record.Timestamp;
                    acc.SourceFile ??= SourcePaths.Normalise(record.SourceFile);
                    acc.SourceLine ??= record.SourceLine;
                    acc.Description ??= record.Description;
                    acc.FeatureDescription ??= record.FeatureDescription;
                    acc.Rule ??= record.Rule;
                    acc.OutlineId ??= record.OutlineId;
                    acc.ExamplesBlockName ??= record.ExamplesBlockName;
                    acc.ExamplesBlockDescription ??= record.ExamplesBlockDescription;
                    acc.ExamplesBlockIndex ??= record.ExamplesBlockIndex;
                    if (record.Tags is { Length: > 0 })
                        acc.Tags.AddRange(record.Tags);
                    if (record.ExampleValues is { Count: > 0 })
                        acc.ExampleValues ??= new Dictionary<string, string>(record.ExampleValues, StringComparer.Ordinal);
                    break;
                case TestRunRecord.Events.Step:
                    if (record.Background == true)
                        acc.BackgroundSteps.Add(record);
                    else
                        acc.Steps.Add(record);
                    break;
                case TestRunRecord.Events.Assertion:
                    acc.Steps.Add(record);
                    break;
                case TestRunRecord.Events.Attachment:
                    acc.Attachments.Add(record);
                    break;
                case TestRunRecord.Events.End:
                    acc.End = record.Timestamp ?? acc.End;
                    acc.Status = record.Status ?? acc.Status;
                    acc.DurationMs = record.DurationMs ?? acc.DurationMs;
                    acc.Error = record.Error ?? acc.Error;
                    acc.StackTrace = record.StackTrace ?? acc.StackTrace;
                    acc.HasEnd = true;
                    break;
            }
        }

        foreach (var log in logList)
        {
            // A test's boundary is no sign of a scenario: with no step bars, a test with no calls logs that alone.
            if (string.IsNullOrWhiteSpace(log.TestId) || log.IsActionStart)
                continue;
            var acc = Get(log.TestId);
            var logged = string.IsNullOrWhiteSpace(log.TestName) || log.TestName == TestIdentityScope.UnknownTestName ? null : log.TestName;
            // The store gives a marker its test's id for a name, and a test's first record is usually a step's bar (#137).
            if (log.IsDiagramMarker)
                acc.MarkerName ??= logged;
            else
                acc.Name ??= logged;
            acc.HasLogs = true;
            if (log.Timestamp is { } ts)
            {
                acc.FirstLog = acc.FirstLog is null || ts < acc.FirstLog ? ts : acc.FirstLog;
                acc.LastLog = acc.LastLog is null || ts > acc.LastLog ? ts : acc.LastLog;
            }
        }

        var featureGroups = new Dictionary<string, List<Scenario>>(StringComparer.Ordinal);
        var featureDescriptions = new Dictionary<string, string>(StringComparer.Ordinal);
        var featureSources = new Dictionary<string, string>(StringComparer.Ordinal);
        var featureEndpoints = new Dictionary<string, string>(StringComparer.Ordinal);
        var featureTags = new Dictionary<string, List<string[]>>(StringComparer.Ordinal);
        var featureOrder = new List<string>();
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        DateTimeOffset? runStart = null, runEnd = null, setupStart = null, setupEnd = null;

        var defaultedResults = 0;

        foreach (var testId in order)
        {
            var acc = byTest[testId];
            if (!acc.HasEnd)
                defaultedResults++;
            var name = acc.Name ?? acc.MarkerName ?? testId;
            names[testId] = name;

            // An earlier attempt makes no tag (plans/TAGS_PLAN.md §4.6): the attempt number carries it.
            var tags = ScenarioTags.Classify(acc.Tags);
            ScenarioStep[]? steps, backgroundSteps;
            List<int> barlessSteps;
            // #240: the tree the pipeline built and stamped the calls against; the Cucumber lane's scenarios, which it skips,
            // as published.
            var tree = trees is null
                ? IngestStepTree.BuildOne(testId, inFile.GetValueOrDefault(testId) ?? [], testsFileRegime: true, splitBackground: true, mintIds: false, fileOrder)
                : trees.GetValueOrDefault(testId);
            if (tree is not null)
            {
                steps = tree.Steps;
                backgroundSteps = tree.BackgroundSteps;
                barlessSteps = tree.Barless;
            }
            else
            {
                steps = BuildStepTreeAsPublished(acc.Steps, out barlessSteps);
                backgroundSteps = BuildStepTreeAsPublished(acc.BackgroundSteps, out _);
            }

            var backgroundCount = backgroundSteps?.Length ?? 0;

            var scenario = new Scenario
            {
                Id = testId,
                DisplayName = name,
                Description = acc.Description,
                Result = acc.HasEnd ? RollUpBypass(MapStatus(acc.Status), steps, backgroundSteps) : resultWhenUnknown,
                ResultDefaulted = !acc.HasEnd,
                ErrorMessage = acc.Error,
                ErrorStackTrace = acc.StackTrace,
                Duration = IngestTime.Duration(acc.DurationMs)
                    ?? (acc.Start is { } s && acc.End is { } e && e >= s ? e - s
                        : acc.FirstLog is { } f && acc.LastLog is { } l && l >= f ? l - f
                        : null),
                Steps = steps,
                BackgroundSteps = backgroundSteps,
                // A null set is a caller that drew no bars, and one holding this test is a capture whose bars are its rows'.
                BarlessRows = barsInCapture is null || barsInCapture.Contains(testId)
                    ? null
                    : [.. Enumerable.Range(0, backgroundCount), .. barlessSteps.Select(row => backgroundCount + row)],
                Rule = acc.Rule,
                OutlineId = acc.OutlineId,
                OutlineTitle = acc.OutlineId,
                ExamplesBlockName = acc.ExamplesBlockName,
                ExamplesBlockDescription = acc.ExamplesBlockDescription,
                ExamplesBlockIndex = acc.ExamplesBlockIndex,
                ExampleValues = acc.ExampleValues,
                ExampleFlatValues = acc.ExampleValues is null ? null : new Dictionary<string, string>(acc.ExampleValues, StringComparer.Ordinal),
                ExampleRawValues = acc.ExampleValues?.ToDictionary(kvp => kvp.Key, kvp => (object?)kvp.Value, StringComparer.Ordinal),
                IsHappyPath = tags.IsHappyPath,
                Tags = tags.Tags.Length > 0 ? tags.Tags : null,
                Attempt = attempts.Number(testId),
                SourceFile = acc.SourceFile,
                SourceLine = acc.SourceLine,
            };

            ApplyAttachments(scenario, acc.Attachments, attachmentsBase, attachmentPaths);

            // The stack's start-up (IngestRequest.SetupWindow) has a feature of its own, named after it; the pipeline draws it first.
            var isSetup = setup is not null && testId == setup.ScenarioId;
            var feature = isSetup ? setup!.ScenarioName : acc.Feature ?? defaultFeatureName;
            if (!featureGroups.TryGetValue(feature, out var list))
            {
                list = [];
                featureGroups[feature] = list;
                featureTags[feature] = [];
                featureOrder.Add(feature);
            }

            list.Add(scenario);
            featureTags[feature].Add(tags.Tags);
            if (acc.FeatureDescription is { Length: > 0 } description)
                featureDescriptions.TryAdd(feature, description);
            // The first path seen wins, as on the ReqNRoll lane.
            if (acc.SourceFile is { Length: > 0 } source)
                featureSources.TryAdd(feature, source);
            if (tags.Endpoint is { Length: > 0 } endpoint)
                featureEndpoints.TryAdd(feature, endpoint);

            // The stack's start-up is not the run's time, unless nothing else gives one.
            if (isSetup)
            {
                foreach (var candidate in new[] { acc.Start, acc.End, acc.FirstLog, acc.LastLog })
                {
                    if (candidate is not { } c) continue;
                    setupStart = setupStart is null || c < setupStart ? c : setupStart;
                    setupEnd = setupEnd is null || c > setupEnd ? c : setupEnd;
                }
                continue;
            }

            // The run began with a retried test's first attempt, not the one the report shows.
            foreach (var candidate in new[] { attempts.FirstAttemptStart(testId), acc.Start, acc.End, acc.FirstLog, acc.LastLog })
            {
                if (candidate is not { } c) continue;
                runStart = runStart is null || c < runStart ? c : runStart;
                runEnd = runEnd is null || c > runEnd ? c : runEnd;
            }
        }

        var features = featureOrder
            .Select(f =>
            {
                var scenarios = featureGroups[f].ToArray();
                DetectBackgroundSteps(scenarios);
                return new Feature
                {
                    DisplayName = f,
                    Scenarios = scenarios,
                    Description = featureDescriptions.GetValueOrDefault(f),
                    Endpoint = featureEndpoints.GetValueOrDefault(f),
                    // the tags every scenario carries, as Gherkin's feature tags are; they stay on the scenarios (F22)
                    Tags = ScenarioTags.Shared(featureTags[f]) is { Length: > 0 } shared ? shared : null,
                    SourceFile = featureSources.GetValueOrDefault(f),
                };
            })
            .ToArray();

        var now = DateTimeOffset.UtcNow;
        return new Result(
            features,
            (runStart ?? setupStart ?? now).UtcDateTime,
            (runEnd ?? runStart ?? setupEnd ?? now).UtcDateTime,
            names)
        {
            DefaultedResultCount = defaultedResults,
            BlankAttachmentPaths = attachmentPaths.Blank,
            RelativeAttachmentPaths = attachmentPaths.Relative,
        };
    }

    /// <summary>
    /// Runs the <see cref="BackgroundStepsDetector"/> heuristic, but only when it has something to add:
    /// no scenario supplied an explicit background (<c>background: true</c> step records), and the steps
    /// carry Gherkin keywords — a common prefix of keyword-less UI actions is a coincidence, not a Background.
    /// </summary>
    private static void DetectBackgroundSteps(Scenario[] scenarios)
    {
        if (scenarios.Any(s => s.BackgroundSteps is { Length: > 0 }))
            return;
        if (!scenarios.Any(s => (s.Steps ?? []).Any(step => !string.IsNullOrWhiteSpace(step.Keyword))))
            return;

        BackgroundStepsDetector.DetectAndExtract(scenarios);
    }

    /// <summary>
    /// Attaches <c>attachment</c> records to the scenario or, when they name a <c>step</c> index, to that
    /// 0-based top-level step. An index that no longer resolves (fewer steps than the producer thought)
    /// falls back to the scenario, so an artefact is never silently lost.
    /// </summary>
    /// <summary>What the attachment records' paths were, for the run's attachment entry.</summary>
    private sealed class AttachmentPathNotes
    {
        public int Blank;
        public bool Relative;
    }

    private static void ApplyAttachments(Scenario scenario, List<TestRunRecord> attachments, string? attachmentsBase, AttachmentPathNotes notes)
    {
        if (attachments.Count == 0)
            return;

        var scenarioLevel = new List<FileAttachment>();
        var perStep = new Dictionary<int, List<FileAttachment>>();

        foreach (var record in attachments)
        {
            var path = ResolveAttachmentPath(record.Path, attachmentsBase);
            if (path is null)
            {
                notes.Blank++;
                continue;
            }

            if (!FileAttachment.IsUrlPath(record.Path) && !System.IO.Path.IsPathRooted(record.Path))
                notes.Relative = true;

            var attachment = new FileAttachment(AttachmentName(record, path), path, record.MediaType);

            var index = record.Step;
            if (index is { } i && i >= 0 && scenario.Steps is { Length: > 0 } steps && i < steps.Length)
            {
                if (!perStep.TryGetValue(i, out var list))
                    perStep[i] = list = [];
                list.Add(attachment);
            }
            else
            {
                scenarioLevel.Add(attachment);
            }
        }

        if (scenarioLevel.Count > 0)
            scenario.Attachments = [.. scenario.Attachments ?? [], .. scenarioLevel];

        foreach (var (index, list) in perStep)
        {
            var step = scenario.Steps![index];
            step.Attachments = [.. step.Attachments ?? [], .. list];
        }
    }

    /// <summary>The display name of an attachment: the record's <c>name</c>, else the file name, else the raw path.</summary>
    private static string AttachmentName(TestRunRecord record, string path)
    {
        if (!string.IsNullOrWhiteSpace(record.Name))
            return record.Name!;
        var fileName = FileAttachment.IsUrlPath(path) ? null : System.IO.Path.GetFileName(path);
        return string.IsNullOrEmpty(fileName) ? path : fileName;
    }

    /// <summary>
    /// Resolves an attachment path: URLs pass through untouched, absolute paths are kept, relative paths
    /// are resolved against <paramref name="attachmentsBase"/> (default: the current directory). A path that cannot be
    /// read as one on this machine (a NUL character in it) is handed on as given, for the report's copier to say it is not
    /// usable: it ended the ingest with an unhandled exception and no report (#148 F8).
    /// </summary>
    private static string? ResolveAttachmentPath(string? path, string? attachmentsBase)
    {
        if (string.IsNullOrWhiteSpace(path))
            return null;
        if (FileAttachment.IsUrlPath(path) || System.IO.Path.IsPathRooted(path))
            return path;
        try
        {
            return System.IO.Path.GetFullPath(path, attachmentsBase ?? Directory.GetCurrentDirectory());
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return path;
        }
    }

    /// <summary>
    /// Builds the step list from <c>step</c> and <c>assertion</c> records, given in the file's order. The rows are in start order:
    /// the timestamp, then the level, then the place in the file, and a step with no timestamp right after the step before it. A
    /// step at <c>level</c> L goes under the step above that level that was running when it began: of several the nearest before it in
    /// the file, or after it in a file that writes steps as they end. With none running it goes under the one its place in the file
    /// says, and with none there it is a row. A negative level is 0, and one above 25 is 25. An assertion goes under the step it was
    /// made in, by its time, or under the last top-level step where none or several were running; one before any step is a row. Assertions honour
    /// <see cref="StepTrackingOptions.IncludeTrackedAssertionsInStepList"/>, like Kronikol's own assertion tracking.
    /// </summary>
    public static ScenarioStep[]? BuildStepTree(IEnumerable<TestRunRecord> records)
    {
        List<TestRunRecord> inFile = [.. records];
        IngestStepTree.OldestFirst([inFile]);
        return IngestStepTree.BuildOne("", inFile, testsFileRegime: true, splitBackground: false, mintIds: false, IngestStepTree.OrderOf([inFile])).Steps;
    }

    /// <summary>
    /// The step list as 5.31.2 built it (timestamp order, untimed first, every level above 0 and every assertion under the last
    /// top-level step), kept for the scenarios the Cucumber lane owns, which #240's pass leaves as published.
    /// </summary>
    /// <param name="records">The records.</param>
    /// <param name="barless">The rows that draw no bar where the tests file draws them: an assertion's, one with no time, and a nested step that had no parent to go under.</param>
    private static ScenarioStep[]? BuildStepTreeAsPublished(IEnumerable<TestRunRecord> records, out List<int> barless)
    {
        barless = [];
        var includeAssertions = StepCollector.Options.IncludeTrackedAssertionsInStepList;
        var roots = new List<ScenarioStep>();
        // By reference: two rows that read alike are still two rows, each with its own children.
        var children = new Dictionary<ScenarioStep, List<ScenarioStep>>(ReferenceEqualityComparer.Instance);
        ScenarioStep? currentTop = null;

        foreach (var record in records.OrderBy(r => r.Timestamp ?? DateTimeOffset.MinValue))
        {
            var isAssertion = string.Equals(record.Event, TestRunRecord.Events.Assertion, StringComparison.OrdinalIgnoreCase);
            if (isAssertion && !includeAssertions)
                continue;

            var step = isAssertion ? BuildAssertionStep(record) : BuildStep(record);

            var nested = isAssertion || (record.Level ?? 0) > 0;
            if (nested && currentTop is not null)
            {
                if (!children.TryGetValue(currentTop, out var list))
                    children[currentTop] = list = [];
                list.Add(step);
            }
            else
            {
                if (isAssertion || !record.IsDiagramMarkerAsPublished)
                    barless.Add(roots.Count);
                roots.Add(step);
                if (!isAssertion)
                    currentTop = step;
            }
        }

        if (roots.Count == 0)
            return null;

        foreach (var (parent, list) in children)
            parent.SubSteps = list.ToArray();
        return roots.ToArray();
    }

    internal static ScenarioStep BuildAssertionStep(TestRunRecord record)
    {
        var passed = !string.Equals(record.Status, "failed", StringComparison.OrdinalIgnoreCase)
                     && !string.Equals(record.Status, "fail", StringComparison.OrdinalIgnoreCase);
        return new ScenarioStep
        {
            IsAssertion = true,
            Text = $"{(passed ? Track.PassSymbol : Track.FailSymbol)} {record.Text ?? "assertion"}",
            Status = passed ? ExecutionResult.Passed : ExecutionResult.Failed,
            Comments = BuildComments(passed ? null : record.Error, record.StackTrace),
            Duration = IngestTime.Duration(record.DurationMs),
            // What Failures.md prints under a failing step; the comments are what the HTML renders.
            FailureMessage = passed ? null : NullIfBlank(record.Error),
            SourceFile = SourcePaths.FileName(record.SourceFile),
            SourceLine = record.SourceLine,
        };
    }

    internal static ScenarioStep BuildStep(TestRunRecord record)
    {
        var text = record.Text ?? ScenarioStep.NoText;
        var parameters = BuildTableParameter(record.Table);
        return new ScenarioStep
        {
            Text = text,
            Keyword = record.Keyword,
            Status = record.Status is null ? null : MapStatus(record.Status),
            Duration = IngestTime.Duration(record.DurationMs),
            Comments = BuildComments(record.Error, record.StackTrace),
            // What Failures.md prints under a failing step; the comments are what the HTML renders.
            FailureMessage = NullIfBlank(record.Error),
            SourceFile = SourcePaths.FileName(record.SourceFile),
            SourceLine = record.SourceLine,
            BypassReason = record.BypassReason,
            DocString = record.DocString,
            DocStringMediaType = record.DocStringMediaType,
            Parameters = parameters,
            // A data table renders below the step; the reference segment gives the reader a toggle for it
            // in the step line itself, exactly like the in-process tabular-parameter rendering.
            TextSegments = parameters is null
                ? null
                : [StepTextSegment.Literal(text + " "), StepTextSegment.TableRef(TableParameterName)],
        };
    }

    private static string? NullIfBlank(string? text) => string.IsNullOrWhiteSpace(text) ? null : text;

    private static string[]? BuildComments(string? error, string? stackTrace)
    {
        if (string.IsNullOrWhiteSpace(error) && string.IsNullOrWhiteSpace(stackTrace))
            return null;
        var comments = new List<string>(2);
        if (!string.IsNullOrWhiteSpace(error)) comments.Add(error!);
        if (!string.IsNullOrWhiteSpace(stackTrace)) comments.Add(stackTrace!);
        return comments.ToArray();
    }

    /// <summary>The parameter name a Gherkin data table is filed under — the same one the ReqNRoll adapter uses.</summary>
    internal const string TableParameterName = "table";

    /// <summary>Maps a <c>table</c> (first row = header) to the step's tabular parameter.</summary>
    internal static StepParameter[]? BuildTableParameter(string[][]? table)
    {
        if (table is null || table.Length < 2)
            return null;

        var header = table[0];
        if (header.Length == 0)
            return null;

        var columns = header.Select(h => new TabularColumn(h ?? string.Empty, false)).ToArray();
        var rows = new List<TabularRow>(table.Length - 1);
        for (var i = 1; i < table.Length; i++)
        {
            var source = table[i] ?? [];
            var cells = new TabularCell[columns.Length];
            for (var c = 0; c < columns.Length; c++)
                cells[c] = new TabularCell(c < source.Length ? source[c] ?? string.Empty : string.Empty, null, VerificationStatus.NotApplicable);
            rows.Add(new TabularRow(TableRowType.Matching, cells));
        }

        return rows.Count == 0
            ? null
            : [new StepParameter
            {
                Name = TableParameterName,
                Kind = StepParameterKind.Tabular,
                TabularValue = new TabularParameterValue(columns, rows.ToArray()),
            }];
    }

    /// <summary>
    /// A passed scenario with a bypassed step, at any depth, is <see cref="ExecutionResult.Bypassed"/>, as LightBDD's own
    /// status is (#105). Every other <c>end</c> stands: the contract makes it the verdict, and a reporter that wrote
    /// <c>failed</c> or <c>skipped</c> knows more than its steps do.
    /// </summary>
    private static ExecutionResult RollUpBypass(ExecutionResult result, ScenarioStep[]? steps, ScenarioStep[]? backgroundSteps) =>
        result == ExecutionResult.Passed && (AnyBypassed(steps) || AnyBypassed(backgroundSteps)) ? ExecutionResult.Bypassed : result;

    private static bool AnyBypassed(ScenarioStep[]? steps) =>
        steps is not null && steps.Any(s => s.Status == ExecutionResult.Bypassed || AnyBypassed(s.SubSteps));

    /// <summary>Maps a test-runner status word to <see cref="ExecutionResult"/> (Playwright, Jest, JUnit and xUnit vocabularies).</summary>
    public static ExecutionResult MapStatus(string? status) => status?.Trim().ToLowerInvariant() switch
    {
        "passed" or "pass" or "ok" or "success" or "succeeded" => ExecutionResult.Passed,
        "failed" or "fail" or "error" or "timedout" or "timed-out" or "timeout" or "interrupted" or "broken" => ExecutionResult.Failed,
        "skipped" or "skip" or "pending" or "todo" or "ignored" => ExecutionResult.Skipped,
        "bypassed" => ExecutionResult.Bypassed,
        "skippedafterfailure" => ExecutionResult.SkippedAfterFailure,
        _ => ExecutionResult.Failed,
    };

    private sealed class TestAccumulator(string testId)
    {
        public string TestId { get; } = testId;
        public string? Name { get; set; }

        /// <summary>What the test's markers are named, for a test that nothing else names.</summary>
        public string? MarkerName { get; set; }
        public string? Feature { get; set; }
        public string? FeatureDescription { get; set; }
        public string? Description { get; set; }
        public string? Rule { get; set; }
        public string? OutlineId { get; set; }
        public string? ExamplesBlockName { get; set; }
        public string? ExamplesBlockDescription { get; set; }
        public int? ExamplesBlockIndex { get; set; }
        public List<string> Tags { get; } = [];
        public Dictionary<string, string>? ExampleValues { get; set; }
        public DateTimeOffset? Start { get; set; }
        public string? SourceFile { get; set; }
        public int? SourceLine { get; set; }
        public DateTimeOffset? End { get; set; }
        public string? Status { get; set; }
        public double? DurationMs { get; set; }
        public string? Error { get; set; }
        public string? StackTrace { get; set; }
        public bool HasEnd { get; set; }
        public bool HasLogs { get; set; }
        public DateTimeOffset? FirstLog { get; set; }
        public DateTimeOffset? LastLog { get; set; }
        public List<TestRunRecord> Steps { get; } = [];
        public List<TestRunRecord> BackgroundSteps { get; } = [];
        public List<TestRunRecord> Attachments { get; } = [];
    }
}
