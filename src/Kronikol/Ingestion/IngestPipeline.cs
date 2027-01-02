using Kronikol.Ingestion.Cucumber;
using Kronikol.Reports;
using Kronikol.Tracking;

namespace Kronikol.Ingestion;

/// <summary>What to ingest and how to render it. See <see cref="IngestPipeline.Run"/>.</summary>
public sealed class IngestRequest
{
    /// <summary>NDJSON files of <see cref="InteractionRecord"/> lines (in addition to <see cref="Interactions"/>).</summary>
    public IReadOnlyList<string> InteractionFiles { get; init; } = [];

    /// <summary>In-memory interaction records (in addition to <see cref="InteractionFiles"/>).</summary>
    public IEnumerable<InteractionRecord>? Interactions { get; init; }

    /// <summary>Optional tests NDJSON file (<see cref="TestRunRecord"/> lines) supplying outcomes, durations and steps.</summary>
    public string? TestsFile { get; init; }

    /// <summary>
    /// Cucumber Messages NDJSON files (playwright-bdd's <c>cucumberReporter('message')</c>, cucumber-js
    /// <c>--format message</c>, Cucumber-JVM <c>--plugin message:…</c>). When given, the Gherkin structure
    /// they carry — feature description, rules, background, keywords, tables, doc strings, example values —
    /// <em>wins</em> for every scenario they own; <see cref="TestsFile"/> still contributes assertions, UI
    /// actions, attachments (each joined with the messages' copy of the same artefact, so it is listed once, where
    /// the messages put it), a <c>bypassed</c> step's status and reason (matched to its Gherkin step by text)
    /// and the identity captured interactions join on. See <see cref="Cucumber.CucumberFeatureMerger"/>.
    /// </summary>
    public IReadOnlyList<string> CucumberMessagesFiles { get; init; } = [];

    /// <summary>
    /// Keep Cucumber hook steps (<c>BeforeEach hook</c>, …) in the step list, in the order they ran. Default <c>false</c>.
    /// </summary>
    public bool IncludeHooks { get; init; }

    /// <summary>In-memory test-run records (in addition to <see cref="TestsFile"/>).</summary>
    public IEnumerable<TestRunRecord>? TestRecords { get; init; }

    /// <summary>Report options. <c>ReportsFolderPath</c> decides the output directory. Defaults to <see cref="IngestPipeline.DefaultOptions"/>.</summary>
    public ReportConfigurationOptions? Options { get; init; }

    /// <summary>Clear the in-process store (<see cref="RequestResponseLogger.Clear"/>) before replaying. Default <c>true</c> — ingest is a whole-run replay.</summary>
    public bool ClearExistingLogs { get; init; } = true;

    /// <summary>Feature name for scenarios that carry none.</summary>
    public string DefaultFeatureName { get; init; } = "Ingested";

    /// <summary>
    /// Verdict for tests that started but never reported an <c>end</c> record — a worker that crashed, a
    /// run that was killed, a capturer that only ever writes <c>start</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The default is <see cref="ExecutionResult.Passed"/>, and that is a compatibility decision, not a
    /// judgement.</b> Ingest predates the tests file: a capture that is nothing but interactions has no
    /// verdicts at all, and marking every such scenario red would make the common case — replaying a
    /// proxy-tap capture to see the diagrams — look like a catastrophic failure. So an absent verdict
    /// reads as "nothing said otherwise".
    /// </para>
    /// <para>
    /// The consequence is worth stating plainly: <b>a test whose process died mid-run renders as
    /// passed</b>. If your producer always writes an <c>end</c> record (Kronikol's Playwright reporter
    /// does, on failure and on timeout), set this to <see cref="ExecutionResult.Failed"/> and a missing
    /// verdict becomes the alarm it should be. CI pipelines that gate on the report should.
    /// </para>
    /// </remarks>
    public ExecutionResult ResultWhenUnknown { get; init; } = ExecutionResult.Passed;

    /// <summary>When true, the report is generated even if no scenario could be synthesised (it will be empty). Default <c>false</c>.</summary>
    public bool AllowEmpty { get; init; }

    /// <summary>
    /// Order each test's interactions as a call tree instead of strictly by timestamp: every response sits
    /// directly after its request, calls a service made while handling a request (their interval lies inside
    /// the parent's and their caller is the parent's service) sit between that request and its response,
    /// and siblings keep request-time order. Default <c>true</c>: externally captured traffic is usually
    /// concurrent, and a chronologically interleaved diagram makes it impossible to tell which reply answers
    /// which call (and defeats <c>CollapseConsecutiveIdenticalCalls</c>, which works on adjacent pairs).
    /// Set <c>false</c> for a strict timeline.
    /// </summary>
    public bool CallTreeOrdering { get; init; } = true;

    /// <summary>
    /// When set, interactions whose <c>testId</c> is not a test in the tests records — or every
    /// interaction, when there are no tests records — are re-attributed to this one scenario (typically
    /// "Traffic outside any test": warm-ups, health probes, manual browsing, background jobs). Leave
    /// null to render each unknown test id as its own scenario.
    /// <para>The scenario is not a test (<see cref="Scenario.NotATest"/>): it is drawn like any scenario, and the report's
    /// counts and times, the CI summary, <c>Failures.md</c>, the CTRF report and the specifications leave it out.</para>
    /// <para>A fold whose <see cref="UnknownTestFold.ScenarioId"/> is a test's in the tests records is not applied, and a
    /// diagnostic says so: the traffic would join that test, and the test would be taken for the fold.</para>
    /// </summary>
    public UnknownTestFold? FoldUnknownTestsInto { get; init; }

    /// <summary>
    /// Fold the wire and span views of the same call into one arrow before rendering (see
    /// <see cref="InteractionMerger"/>): the span-sourced record's test/trace ids win, the wire-sourced
    /// record's body, status and label win, and the merged request carries an
    /// <c>x-kronikol-captured-by: wire + span</c> pseudo-header. Only useful when a stack is captured from
    /// both sides. Default <c>false</c>.
    /// </summary>
    public bool MergeDuplicateInteractions { get; init; }

    /// <summary>Fraction (0–1] of the shorter interval two calls must share to be treated as the same call by <see cref="MergeDuplicateInteractions"/>. Default 0.8.</summary>
    public double MergeOverlapThreshold { get; init; } = InteractionMerger.DefaultOverlapThreshold;

    /// <summary>
    /// Fail the whole ingest with a <see cref="FormatException"/> on the first capture line that cannot
    /// be parsed. Default <c>false</c>: malformed lines are skipped and counted in
    /// <see cref="IngestResult.Diagnostics"/> instead, because a process killed mid-write leaves a
    /// truncated last line and losing an entire run's report to it helps nobody. Set it for CI, where a
    /// producer emitting garbage should be loud.
    /// </summary>
    public bool StrictParsing { get; init; }

    /// <summary>
    /// Attribute interactions that carry no test identity to the test that was running when they
    /// happened — see <see cref="IngestAttribution.AttributeByWindow(IReadOnlyList{InteractionRecord}, IReadOnlyList{IngestAttribution.TestWindow}, string?)"/> for the exact rule. Default
    /// <c>false</c>; turn it on for capturers that cannot see a test header (a database tee, a shared
    /// sidecar, an OTLP exporter).
    /// </summary>
    public bool AttributeByTestWindow { get; init; }

    /// <summary>
    /// How <see cref="AttributeByTestWindow"/> resolves a call made inside more than one test window.
    /// <see cref="WindowAttributionMode.InnermostWins"/> (the default, and the historical behaviour) suits
    /// nested tests; <see cref="WindowAttributionMode.ExclusiveOnly"/> suits parallel workers: an ambiguous
    /// call stays unattributed instead of being filed under whichever test started last.
    /// <see cref="IngestResult.Diagnostics"/> says how many records stayed so: both halves of a call, as they stand
    /// after the last step that can name one (<see cref="MergeDuplicateInteractions"/>) and before
    /// <see cref="DropUnattributed"/> drops any. With one worker, where every test writes its <c>end</c>, the two modes
    /// agree but for a call made in the very instant one test ends and the next begins, which both their windows hold.
    /// </summary>
    public WindowAttributionMode WindowAttribution { get; init; } = WindowAttributionMode.InnermostWins;

    /// <summary>
    /// Before window attribution, attribute records by <em>content</em>: a record goes to the test
    /// whose window contains its timestamp and whose declared <see cref="TestRunRecord.Claims"/>
    /// appear literally in the record's URI or body — when exactly one such test exists (see
    /// <see cref="IngestAttribution.AttributeByClaims"/>). Exact even under fully overlapping
    /// windows, provided concurrent tests touch disjoint data. Records no claim matches fall
    /// through to <see cref="AttributeByTestWindow"/> untouched, and so does a call that two such tests
    /// claim, its response with it: under <see cref="WindowAttributionMode.ExclusiveOnly"/> it then ends with no
    /// test, <see cref="UnattributedReason.Contested"/>, unless a span twin names one. Default <c>false</c>.
    /// </summary>
    public bool AttributeByClaims { get; init; }

    /// <summary>
    /// The placeholder test id a capturer stamps on traffic it could not attribute (a tap's
    /// <c>FallbackTestId</c>, e.g. <c>"session"</c>). Records carrying it are treated as unattributed by
    /// <see cref="AttributeByTestWindow"/> and by <see cref="DropUnattributed"/>.
    /// </summary>
    public string? WindowAttributionFallbackId { get; init; }

    /// <summary>
    /// Decides, per record, whether an interaction that is <em>still</em> unattributed — after
    /// <see cref="AttributeByTestWindow"/> has run, and by the same definition it uses (no test id, or the
    /// <see cref="WindowAttributionFallbackId"/> marker; also an id that matches no test when
    /// <see cref="FoldUnknownTestsInto"/> is set) — should be dropped rather than folded and rendered.
    /// Returning <c>true</c> discards the record <em>and</em> its paired response.
    /// </summary>
    /// <remarks>
    /// The use case is a capturer that runs for the whole session and cannot be switched off per test —
    /// a database tee that also sees the seeder's traffic, a sidecar that sees health probes. Dropping
    /// them at ingest keeps "Traffic outside any test" about the traffic a reader actually cares about.
    /// With tests that run side by side it is asked about their own calls too, where two of them claimed a call
    /// (<see cref="AttributeByClaims"/>) or several were running and nothing said whose it was, and the record does not
    /// say so: use <see cref="DropUnattributedWhen"/> there, which is told.
    /// Drops are counted in <see cref="IngestResult.Diagnostics"/> as
    /// <see cref="DiagnosticKind.DroppedUnattributed"/>, which says how many of them were made during tests.
    /// Default null — nothing is dropped.
    /// </remarks>
    public Func<InteractionRecord, bool>? DropUnattributed { get; init; }

    /// <summary>
    /// As <see cref="DropUnattributed"/>, and told why no test was given the interaction, so that a rule about a
    /// capturer's noise can leave the tests' own calls alone: start-up traffic is
    /// <see cref="UnattributedReason.OutsideAnyTest"/>, and a call two running tests claimed is
    /// <see cref="UnattributedReason.Contested"/>. Default null.
    /// </summary>
    /// <remarks>
    /// <para>It is asked about the same records, and its answer does the same. When a call was made is its request's time,
    /// so one answered after its test ended is not taken for traffic outside any test. With both options set a record
    /// goes when either says so, and <see cref="DropUnattributed"/> is asked first.</para>
    /// <para>What it keeps stays unattributed, and is drawn where such traffic is: with
    /// <see cref="FoldUnknownTestsInto"/>, in that one scenario, which then holds calls the tests made as well, so give
    /// it a name that is true of them ("Traffic no test was given").</para>
    /// <code>
    /// DropUnattributedWhen = (record, reason) => record.ServiceName == "redis" &amp;&amp; reason == UnattributedReason.OutsideAnyTest,
    /// </code>
    /// </remarks>
    public Func<InteractionRecord, UnattributedReason, bool>? DropUnattributedWhen { get; init; }

    /// <summary>
    /// Keep only the traffic of <em>this</em> run: every interaction whose request happened before the run
    /// began, or after it ended, is dropped before attribution (with its paired response), and counted as
    /// <see cref="DiagnosticKind.DroppedOutsideRunWindow"/>, unless a window the host declared explains it:
    /// <see cref="SetupWindow"/> keeps the stack's start-up, <see cref="OtherRunWindows"/> leaves another run's traffic to
    /// that run's report, and the entry counts only what no window explains. Default <c>false</c>.
    /// </summary>
    /// <remarks>
    /// <para>The use case is a capturer whose files outlive a run — taps that append for as long as the
    /// stack is up — read against a tests file that is per run: without a window, the previous run's
    /// traffic (its test ids are no longer in the tests file) and the stack's start-up traffic are all
    /// folded into "Traffic outside any test", which then dwarfs the run it is supposed to describe.</para>
    /// <para>The window is <see cref="RunStartedAt"/> → <see cref="RunEndedAt"/> when given; otherwise it
    /// is derived from the tests records: start = the earliest record of any kind (a host that writes a
    /// <c>testrun</c>/<c>started</c> marker before the runner starts — see
    /// <see cref="TestRunRecord.Events.TestRun"/> — therefore keeps the runner's own set-up traffic, such as
    /// a global login, inside the run), end = the latest <c>testrun</c> marker that is not
    /// <see cref="TestRunRecord.RunStartedStatus"/>, or open when there is none (a run that died never
    /// wrote one, and its late traffic must not vanish), unless <see cref="OtherRunWindows"/> closes it where the next run
    /// begins. With no tests records and no explicit start nothing
    /// is dropped, and a diagnostic says so; so it is with a window that ends before it starts (explicit bounds the
    /// wrong way round, or a <see cref="RunStartedAt"/> after the end the tests records give). A window of one instant is
    /// a window: both bounds are inclusive.</para>
    /// <para>Traffic inside the window that belongs to no test — a runner's global set-up, a health probe —
    /// is untouched: it still reaches <see cref="FoldUnknownTestsInto"/> / <see cref="DropUnattributed"/>.</para>
    /// </remarks>
    public bool DropOutsideRunWindow { get; init; }

    /// <summary>Explicit start of the run window (UTC); implies <see cref="DropOutsideRunWindow"/>. Default null — derived from the tests records.</summary>
    public DateTimeOffset? RunStartedAt { get; init; }

    /// <summary>Explicit end of the run window (UTC); implies <see cref="DropOutsideRunWindow"/>. Default null — derived from a <c>testrun</c> end marker, else closed where the next of <see cref="OtherRunWindows"/> begins, else open.</summary>
    public DateTimeOffset? RunEndedAt { get; init; }

    /// <summary>
    /// The stack's start-up: what the services did before this run began. An interaction outside the run window whose
    /// call began inside this window is kept, in one scenario of its own, instead of dropped: the scenario is
    /// <see cref="Kronikol.Ingestion.SetupWindow.ScenarioName"/>, in a feature of the same name drawn first, every call in it has
    /// the phase <see cref="TestPhase.Setup"/>, and it is not a test (<see cref="Scenario.NotATest"/>). Implies
    /// <see cref="DropOutsideRunWindow"/>. Default null.
    /// </summary>
    /// <remarks>
    /// <para>The run window wins: a call that began inside it is this run's, whatever this window says, so a runner's own
    /// set-up (a global login after the <c>testrun</c> start marker) stays in the run. Another run wins too
    /// (<see cref="OtherRunWindows"/>): a call inside both is left to that run's report. A capture's step bars,
    /// assertion notes and phase boundaries (<see cref="InteractionRecord.IsMarker"/>) belong to a test and are never
    /// kept here. The scenario's time is not the run's (<see cref="IngestResult.Start"/>, <see cref="IngestResult.End"/>),
    /// its calls are not folded (<see cref="FoldUnknownTestsInto"/>) and never reach <see cref="DropUnattributed"/>, and
    /// with <see cref="ReportConfigurationOptions.SeparateSetup"/> its diagram is drawn inside the Setup partition.</para>
    /// <para>Take the window from the clock the capturers use, and end it where the start-up ends: whatever falls in it
    /// that no run claims is kept in the scenario, another run's late calls among them unless that run is declared as
    /// running up to its last call. Write the <c>testrun</c> start marker when the runner starts, not before the stack
    /// starts: a run window that begins before the start-up leaves this window nothing to take. Give the scenario an id no
    /// capturer writes: a record of the run that carries it is the start-up's. Under the capturer's own word for a call it
    /// cannot name, where the host declares that (<see cref="WindowAttributionFallbackId"/>), the start-up is kept whole all the
    /// same, and with no fold the run's own unattributed calls are drawn beside it, as both have one id. A window that ends before it
    /// starts, or has a blank name or id, or whose id is the fold's or a test's in the tests records (whose scenario it
    /// would join), is not applied, and a diagnostic says so. <see cref="IngestResult.SetupRecords"/> counts what it
    /// kept.</para>
    /// </remarks>
    public SetupWindow? SetupWindow { get; init; }

    /// <summary>
    /// Other runs that share the capture, such as a second suite run against the same stack: an interaction outside this
    /// run's window whose call began inside one of these is left to that run's report, and is not counted as dropped.
    /// Implies <see cref="DropOutsideRunWindow"/>. Default empty.
    /// </summary>
    /// <remarks>
    /// <para>Bounds are inclusive, and a run with no end holds everything after its start. Two that overlap: the first
    /// declared takes the call. When this run's window has no end (no <c>testrun</c> end marker and no
    /// <see cref="RunEndedAt"/>), it is closed at the start of the first of these that begins after it began,
    /// exclusively: a call that began at that instant is the other run's (<see cref="IngestPipeline.ResolveRunWindow"/>
    /// returns the last instant before it). A window that ends before it starts, or has a blank name, is not applied, and a
    /// diagnostic says so. <see cref="IngestResult.OtherRunRecords"/> counts what each was left; the same name given
    /// twice is one run. Take the windows from the clock the capturers use: a skew moves calls across a bound.</para>
    /// </remarks>
    public IReadOnlyList<OtherRunWindow> OtherRunWindows { get; init; } = [];

    /// <summary>
    /// Give interactions the phase of the top-level step their call started in: <c>Given</c>/<c>Context</c>
    /// becomes <see cref="TestPhase.Setup"/>, <c>When</c>/<c>Then</c> becomes <see cref="TestPhase.Action"/>,
    /// <c>And</c>/<c>But</c> inherit. A request and its response take one phase, so a response answered after its step
    /// ended takes its request's, and a phase a capturer wrote on either half wins
    /// (<see cref="IngestAttribution.ApplyPhaseFromSteps"/> states the rule). The phase is each call's <c>phase</c> in the
    /// data files and for <c>kronikol query</c>. <c>kronikol ingest</c> prints how many records took a phase; the count is
    /// not a diagnostic. Default <c>false</c>.
    /// </summary>
    /// <remarks>
    /// A phase draws nothing on its own. The Setup partition is <see cref="ReportConfigurationOptions.SeparateSetup"/>'s:
    /// with it on, each test gets a Setup/Action boundary, at the start of its first <c>When</c>/<c>Then</c> step where a
    /// <c>Given</c> step came before it whether or not this is set, else just before its first call phased Action where one
    /// phased Setup came before it, the phases this sets among them. Until 4.1.0 this option was documented as
    /// partitioning the diagram, and never did.
    /// </remarks>
    public bool PhaseFromSteps { get; init; }

    /// <summary>
    /// Directory that relative <c>attachment</c> paths in the tests file are resolved against. Default:
    /// the current directory.
    /// </summary>
    public string? AttachmentsBase { get; init; }

    /// <summary>
    /// The directory a tests record's absolute <see cref="TestRunRecord.SourceFile"/> is made relative to, so a
    /// build machine's paths stay out of the report. Default: the current directory, which in CI is the checkout. An
    /// absolute path outside it is kept as written, and a diagnostic counts them. Relative paths are taken as relative
    /// to the repository already; backslashes become <c>/</c> either way.
    /// </summary>
    public string? SourceRoot { get; init; }

    /// <summary>
    /// The spans the services under test recorded, for internal flow: each call's popup, flame chart and whole-test flow
    /// are drawn from these as an in-process run draws them from its activities. A call joins its spans by its
    /// <see cref="InteractionRecord.ActivityTraceId"/> (the trace of the span it was made under) and
    /// <see cref="InteractionRecord.ActivitySpanId"/> (that span), and a span must start inside the call's time, from
    /// 50 ms before its request to its response. <c>kronikol ingest --spans</c> reads them from OTLP/JSON lines with
    /// <c>Kronikol.Extensions.Otlp</c> (<c>OtlpTraceReader.ReadJsonLines</c>, then <c>OtlpSpan.ToFlowSpan()</c>).
    /// </summary>
    /// <remarks>
    /// <para>Given (even empty), the report draws internal flow from these alone, with
    /// <see cref="ReportConfigurationOptions.InternalFlowTracking"/> on for the run whatever the options say (an ingest
    /// turns it off only because a capture holds no spans), and this process's span store
    /// (<see cref="Kronikol.InternalFlow.InternalFlowSpanStore"/>) is neither read nor written. Ids are lowercased, a span
    /// given twice (the same trace id and span id) is drawn once, and the spans are all drawn unless
    /// <see cref="ReportConfigurationOptions.InternalFlowSpanGranularity"/> is
    /// <see cref="Kronikol.InternalFlowSpanGranularity.Manual"/> with
    /// <see cref="ReportConfigurationOptions.InternalFlowActivitySources"/> naming sources: the default's list is .NET's
    /// instrumentation, and the capturer chose what to export. <see cref="IngestResult.Diagnostics"/> counts the calls
    /// whose trace no span has and the spans no call's internal flow holds.</para>
    /// <para>Null, the default, draws no internal flow unless the options turn it on, as before 4.4.0.</para>
    /// </remarks>
    public IReadOnlyList<Kronikol.InternalFlow.FlowSpan>? Spans { get; init; }

    /// <summary>
    /// Empty the report's <c>attachments/</c> folder before generating, so it holds exactly this run's
    /// artefacts. Default <c>false</c> — nothing has ever removed stale copies, and a host that renders
    /// several runs into one folder relies on that.
    /// </summary>
    public bool CleanAttachments { get; init; }

    /// <summary>
    /// Diagnostics the host already knows before the ingest starts — typically the capture health of its
    /// taps (<see cref="DiagnosticKind.CaptureDegraded"/>: a decoder that gave up on a connection, oversize
    /// payloads skipped, export payloads dropped), but any <see cref="DiagnosticEntry"/> is accepted. They
    /// are carried verbatim into <see cref="IngestResult.Diagnostics"/> (first, ahead of what the ingest
    /// itself records), into the top-level <c>diagnostics</c> array of the data file (<c>TestRunReport.krkl</c>, or
    /// <c>TestRunReport.json</c>), onto the labs page beside the report (<c>TestRunReport.labs.html</c>, unless
    /// <see cref="ReportConfigurationOptions.GenerateLabsReport"/> is off), and into the Diagnostics tab of
    /// <c>TestRunReport.html</c> unless <see cref="ReportConfigurationOptions.ShowReportDiagnosticsSection"/> is off.
    /// Default empty: nothing changes when a host hands in nothing.
    /// <c>kronikol ingest --diagnostic "&lt;kind&gt;:&lt;message&gt;"</c> is the CLI form.
    /// </summary>
    public IReadOnlyList<DiagnosticEntry> HostDiagnostics { get; init; } = [];

    /// <summary>
    /// The folder under which an ingest decodes the Cucumber messages' attachment bodies, one folder of its own per
    /// ingest. Default: <c>kronikol-cucumber-attachments</c> under the temp directory. A seam, so that a test sees its own
    /// ingest's folder and no other.
    /// </summary>
    internal string? DecodedAttachmentsRoot { get; init; }
}

/// <summary>The single scenario that collects interactions of unknown tests (<see cref="IngestRequest.FoldUnknownTestsInto"/>).</summary>
/// <param name="ScenarioName">Display name, e.g. "Traffic outside any test".</param>
/// <param name="ScenarioId">Scenario id (also the <c>testId</c> the folded interactions take).</param>
public sealed record UnknownTestFold(string ScenarioName, string ScenarioId = "outside-any-test");

/// <summary>
/// The stack's start-up, kept as one scenario that is not a test (<see cref="IngestRequest.SetupWindow"/>). Bounds are
/// inclusive, as the run window's are.
/// </summary>
/// <param name="Start">The window's first instant.</param>
/// <param name="End">The window's last instant.</param>
/// <param name="ScenarioName">Display name of the scenario, and of the feature it is drawn in. Default "Stack start-up".</param>
/// <param name="ScenarioId">Scenario id (also the <c>testId</c> its interactions take), one that no capturer writes. Default "stack-start-up".</param>
public sealed record SetupWindow(
    DateTimeOffset Start, DateTimeOffset End, string ScenarioName = "Stack start-up", string ScenarioId = "stack-start-up");

/// <summary>
/// Another run on the same stack, whose traffic is left to its own report (<see cref="IngestRequest.OtherRunWindows"/>).
/// Bounds are inclusive.
/// </summary>
/// <param name="Name">The run's name, as <see cref="IngestResult.OtherRunRecords"/> and <c>kronikol ingest</c> give it.</param>
/// <param name="Start">The run's first instant.</param>
/// <param name="End">The run's last instant; null for a run still going, which holds everything after its start.</param>
public sealed record OtherRunWindow(string Name, DateTimeOffset Start, DateTimeOffset? End = null);

/// <summary>Outcome of <see cref="IngestPipeline.Run"/>.</summary>
/// <param name="InteractionCount">
/// Interaction lines replayed into the store: the capture's own, the diagram markers a .NET suite's capture holds among them. What the
/// ingest draws from the steps and assertions of the tests file is none of them.
/// </param>
/// <param name="ScenarioCount">Scenarios in the synthesised model.</param>
/// <param name="Features">The synthesised model.</param>
/// <param name="ReportsDirectory">Where the report files were written.</param>
/// <param name="Start">Run start (UTC).</param>
/// <param name="End">Run end (UTC).</param>
/// <param name="Generated">False when nothing was ingested and the report was skipped.</param>
public sealed record IngestResult(
    int InteractionCount,
    int ScenarioCount,
    Feature[] Features,
    string ReportsDirectory,
    DateTime Start,
    DateTime End,
    bool Generated)
{
    /// <summary>Path of the main HTML report (may not exist when <see cref="Generated"/> is false).</summary>
    public string TestRunReportHtml => Path.Combine(ReportsDirectory, "TestRunReport.html");

    /// <summary>
    /// Everything that went wrong, or is worth knowing, about this ingest and the report generation it
    /// drove: skipped malformed lines, diagrams that could not be produced, outputs that failed, step
    /// labels that still do not read as sentences. Empty is the happy path.
    /// </summary>
    /// <remarks>
    /// This is the contract a host renders: <c>kronikol ingest</c> prints it, and a dashboard can show
    /// per-scenario counts instead of leaving an empty diagram unexplained. Report generation is
    /// diagnostics, never a reason for a run to fail, so nothing here throws.
    /// </remarks>
    public IReadOnlyList<DiagnosticEntry> Diagnostics { get; init; } = [];

    /// <summary>
    /// How many interaction records <see cref="IngestRequest.PhaseFromSteps"/> gave a phase; 0 when it is off. Printed by
    /// <c>kronikol ingest</c>, and not a diagnostic: it is the run doing what it was asked.
    /// </summary>
    internal int PhasedRecords { get; init; }

    /// <summary>
    /// How many interaction records <see cref="IngestRequest.AttributeByTestWindow"/> attributed to a test; 0 when it is
    /// off. Printed by <c>kronikol ingest</c>, and not a diagnostic: it is the run doing what it was asked.
    /// </summary>
    internal int WindowAttributedRecords { get; init; }

    /// <summary>
    /// The tests two of whose sibling steps ran at once by their times, their windows sharing more than an instant (#240,
    /// plans/INGEST_STEP_TREE_PLAN.md Q12): a call made while both ran reads the step they ran under, or none at the top level.
    /// Printed by <c>kronikol ingest</c>, and not a diagnostic: it is the rule doing what it says, and the line says why.
    /// </summary>
    internal IReadOnlyList<string> TestsWithStepsAtOnce { get; init; } = [];

    /// <summary>
    /// How many interaction records outside the run window <see cref="IngestRequest.SetupWindow"/> kept in its scenario; 0
    /// without one. Printed by <c>kronikol ingest</c>, and not a diagnostic: it is the run doing what it was asked.
    /// </summary>
    public int SetupRecords { get; init; }

    /// <summary>
    /// How many interaction records outside the run window were left to each run of
    /// <see cref="IngestRequest.OtherRunWindows"/>, by name, in the order declared, a run left none included; empty
    /// without them, and for a run not applied. Printed by <c>kronikol ingest</c>, and not a diagnostic.
    /// </summary>
    public IReadOnlyDictionary<string, int> OtherRunRecords { get; init; } = new Dictionary<string, int>();
}

/// <summary>
/// Replays NDJSON captures into the in-process store and generates the standard Kronikol reports from
/// them — the programmatic form of <c>kronikol ingest</c>. Use it when a capturer (an out-of-process
/// proxy tap, a Java/Node service, any tool that can write <see cref="InteractionRecord"/> lines) runs
/// outside the test process, or when a host wants to regenerate a report from files after the fact.
/// </summary>
/// <remarks>
/// Order of operations: read everything → attribute and phase-tag records that need it → (optionally)
/// clear the store → replay records in timestamp order (the sequence diagram follows enqueue order, not
/// timestamps) → normalise each log's <c>TestName</c> from the tests file → reset the diagram cache →
/// synthesise <see cref="Feature"/>s → <see cref="ReportGenerator.CreateStandardReportsWithDiagrams"/>.
/// Capture-time redaction (<see cref="RequestResponseLogger.Redaction"/>) applies during replay, so
/// secrets present in a raw capture file can still be kept out of the report data files.
/// </remarks>
public static class IngestPipeline
{
    /// <summary>
    /// Defaults suited to externally captured traffic: browser-side PlantUML rendering, no internal-flow
    /// tracking (a capture holds no spans; <see cref="IngestRequest.Spans"/> turns it on for the run), component
    /// diagram on, consecutive identical calls collapsed.
    /// </summary>
    public static ReportConfigurationOptions DefaultOptions() => new()
    {
        PlantUmlRendering = PlantUmlRendering.BrowserJs,
        InternalFlowTracking = false,
        GenerateComponentDiagram = true,
        CollapseConsecutiveIdenticalCalls = true,
        ShowNoInteractionsMarker = true,
    };

    /// <summary>
    /// Runs the pipeline. Throws <see cref="FileNotFoundException"/> for missing files, and
    /// <see cref="FormatException"/> for malformed input lines only when
    /// <see cref="IngestRequest.StrictParsing"/> is set (otherwise they are skipped and reported in
    /// <see cref="IngestResult.Diagnostics"/>).
    /// </summary>
    public static IngestResult Run(IngestRequest request) => Run(request, Environment.GetEnvironmentVariable);

    /// <summary>The same, with the environment the run reads its CI and its history from handed in, as <see cref="ReportGenerator"/> takes it.</summary>
    internal static IngestResult Run(IngestRequest request, Func<string, string?> getEnv)
    {
        ArgumentNullException.ThrowIfNull(request);
        var options = request.Options ?? DefaultOptions();
        // An ingest turns internal flow off only for want of spans; given some, the run draws them, and the caller's
        // options are left as they were.
        if (request.Spans is not null && !options.InternalFlowTracking)
            options = options with { InternalFlowTracking = true };

        // Step delimiter bars and ✓/✗ assertion notes are baked into PlantUML as the records are replayed,
        // by static emitters that know nothing about report options — so the diagram-side switch has to
        // agree with this run's options for as long as the replay lasts, and be handed back afterwards.
        var previousCapitalisation = StepText.CapitaliseEnabled;
        StepText.CapitaliseEnabled = options.CapitaliseStepText;
        // The Cucumber messages' attachment bodies are decoded into a folder this ingest owns, and the folder goes once the
        // report has copied what it links to (#175): left behind, every ingest added the run's artefacts to the temp
        // directory again.
        var decodedAttachments = request.CucumberMessagesFiles.Count == 0 ? null
            : Path.Combine(request.DecodedAttachmentsRoot ?? Path.Combine(Path.GetTempPath(), "kronikol-cucumber-attachments"),
                Guid.NewGuid().ToString("N"));
        IngestResult? result = null;
        try
        {
            return result = RunCore(request, options, decodedAttachments, getEnv);
        }
        finally
        {
            StepText.CapitaliseEnabled = previousCapitalisation;
            DeleteDecodedAttachments(decodedAttachments, result);
        }
    }

    /// <summary>
    /// Deletes the folder the synthesis decoded attachment bodies into, unless an entry of the result still links into it:
    /// the generator could not copy that file (an <see cref="DiagnosticKind.AttachmentFailure"/>) and the report links where
    /// it is, so deleting it would turn a recorded failure into a dead link.
    /// </summary>
    private static void DeleteDecodedAttachments(string? directory, IngestResult? result)
    {
        if (directory is null || !Directory.Exists(directory))
            return;
        var inside = directory + Path.DirectorySeparatorChar;
        if ((result?.Features ?? []).SelectMany(f => f.Scenarios).SelectMany(Cucumber.CucumberFeatureMerger.AllAttachments)
            .Any(a => a.RelativePath.StartsWith(inside, StringComparison.OrdinalIgnoreCase)))
            return;
        try
        {
            Directory.Delete(directory, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A file still held open by something else: the temp directory is the system's to clean.
        }
    }

    private static IngestResult RunCore(IngestRequest request, ReportConfigurationOptions options, string? decodedAttachments, Func<string, string?> getEnv)
    {
        var diagnostics = new ReportDiagnosticsCollector();
        // The host's entries go in first, so they reach the report's diagnostics section (the collector is
        // the scope the generator renders from) and lead IngestResult.Diagnostics.
        diagnostics.AddRange(request.HostDiagnostics);

        var records = ReadInteractions(request, diagnostics);
        var testRecords = NormaliseSources(ReadTestRecords(request, diagnostics), request.SourceRoot, diagnostics);
        var attachmentsBase = AbsoluteBase(request.AttachmentsBase);

        // The contract puts a failed call's error on its response half, beside the error's type as the status; one on a
        // request is kept where it was written, and the producer told.
        var errorsOnRequests = records.Count(r => !string.Equals(r.Type, "Response", StringComparison.OrdinalIgnoreCase)
                                                  && !r.IsMarker && !string.IsNullOrWhiteSpace(r.Error));
        if (errorsOnRequests > 0)
            diagnostics.Add(DiagnosticKind.Other,
                $"{errorsOnRequests} request record(s) carried an error, kept on the request. Write a failed call's error on its "
                + "response half, with the error's type behind a bang as the statusCode (!TypeError), so the call reads as failed.");

        // Cucumber Messages (playwright-bdd's cucumberReporter('message') and friends): synthesised into the
        // same start/step/end records the tests file uses, so the Gherkin steps travel the existing marker,
        // attribution and naming paths untouched; the reporter's own step events for the scenarios the
        // messages own are dropped so a diagram never grows two sets of delimiter bars. What a dropped step
        // record said about a bypass is read first and applied to the Gherkin step it reports on.
        var cucumber = request.CucumberMessagesFiles.Count == 0 ? null
            : CucumberFeatureSynthesizer.BuildFromFiles(request.CucumberMessagesFiles,
                new CucumberSynthesisOptions
                {
                    IncludeHooks = request.IncludeHooks,
                    DefaultFeatureName = request.DefaultFeatureName,
                    AttachmentsDirectory = decodedAttachments,
                    AttachmentsBase = attachmentsBase,
                },
                CucumberTestsFileBypass.Collect(testRecords));
        var earlierAttemptRecords = 0;
        if (cucumber is not null)
        {
            // The synthesis's own account: malformed lines, scenarios captured traffic cannot join, attachments that
            // could not be written.
            // A body that could not be written is an attachment the report does not hold: said in the run's one attachment
            // entry, not as an Other (#148 F17).
            var unwritten = cucumber.UnwrittenAttachments.Select(u => u.Warning).ToHashSet(StringComparer.Ordinal);
            foreach (var warning in cucumber.Warnings.Where(w => !unwritten.Contains(w)))
                diagnostics.Add(DiagnosticKind.Other, warning);
            if (cucumber.UnmatchedTestsFileBypasses > 0)
                diagnostics.Add(DiagnosticKind.Other,
                    $"{cucumber.UnmatchedTestsFileBypasses} bypassed step record(s) of scenarios the Cucumber messages own matched no "
                    + "Gherkin step by text; their bypass was not applied. A record finds its step by its text, at level 0.");

            testRecords.RemoveAll(r => CucumberFeatureMerger.IsReplacedStep(r, cucumber));
            testRecords.AddRange(cucumber.Markers);
            // An attempt that minted a test id of its own is not the scenario the messages built: its reporter records
            // and its calls would make a scenario of their own, failed, of a test that passed on its retry.
            if (cucumber.EarlierAttemptTestIds.Count > 0)
            {
                testRecords.RemoveAll(r => cucumber.EarlierAttemptTestIds.Contains(r.TestId));
                earlierAttemptRecords += records.RemoveAll(r => cucumber.EarlierAttemptTestIds.Contains(r.TestId));
            }
        }

        // Every start of a test opens an attempt, and the report shows the last. For a scenario the messages own, only
        // the messages' starts count, one per attempt: the reporter writes its own for the same attempts.
        var cucumberStarts = cucumber is null ? null : new HashSet<TestRunRecord>(cucumber.Markers, ReferenceEqualityComparer.Instance);
        var attempts = TestAttempts.Of(testRecords, cucumberStarts is null ? null
            : start => !cucumber!.TestNames.ContainsKey(start.TestId) || cucumberStarts.Contains(start));
        if (attempts.InferredRetries > 0)
            diagnostics.Add(DiagnosticKind.Other,
                $"{attempts.InferredRetries} test(s) had more than one start without an attempt number; each start after a test's first "
                + "was read as a retry, and the report shows the test's last attempt, its retry badge counting the earlier ones. "
                + "Write attempt on start records to say which run each is.");
        var current = attempts.Current(testRecords);

        var fold = AppliedFold(request, testRecords, diagnostics);
        records = DropOutsideRunWindow(records, testRecords, request, fold, diagnostics, out var setup, out var setupRecords, out var otherRunRecords);
        records = Attribute(records, testRecords, current, request, fold, setup?.ScenarioId, diagnostics, out var windowAttributedRecords, out var phasedRecords);
        records = DropEarlierAttempts(records, attempts, ref earlierAttemptRecords);
        if (earlierAttemptRecords > 0)
            diagnostics.Add(DiagnosticKind.Other,
                $"{earlierAttemptRecords} interaction record(s) of earlier attempts of retried tests left out: a retried test's "
                + "scenario shows its last attempt, its retry badge counting the earlier ones.");
        // #240: each test's tree, with an id on every row, built once, before any bar is drawn or any time moved. A test whose
        // capture draws its own bars keeps the top-level rows it had, and the Cucumber lane's scenarios are left as published.
        var barsInCapture = BarsInCapture(records);
        var trees = IngestStepTree.Build(current, barsInCapture, cucumber is null ? null : cucumber.TestNames.ContainsKey);
        // The capture's lines, before the tests file's steps and assertions are drawn among them: those were counted too (#137).
        var interactionCount = records.Count;
        AddDiagramMarkers(records, current, barsInCapture, trees);
        if (options.SeparateSetup)
        {
            AddSetupBoundaries(records, current);
            // The start-up is all setup: its boundary goes after its last call, so every call is drawn inside the Setup
            // partition and the page's Setup filter hides it as it hides a test's setup.
            if (setup is not null && setupRecords > 0)
                records.Add(SetupBoundary(setup.ScenarioId, records.Where(r => r.TestId == setup.ScenarioId).Max(r => r.Timestamp)));
        }

        var reportsDirectory = ReportGenerator.ResolveReportsDirectory(options);

        // #240: each call's step, decided from its test's windows before the replay moves an untimed record's time.
        IngestStepTree.StampCalls(records, trees);

        if (request.ClearExistingLogs)
            RequestResponseLogger.Clear();

        var ordered = Order(records, current, request, fold, setup?.ScenarioId);
        // The start-up takes back the id its host gave it (DropOutsideRunWindow).
        if (setup is not null && setup.ScenarioId != request.SetupWindow!.ScenarioId)
            ordered = ordered.ConvertAll(r => r.TestId == setup.ScenarioId ? r with { TestId = request.SetupWindow.ScenarioId } : r);
        var logs = Replay(ordered, current);

        var setupKept = setupRecords > 0 ? request.SetupWindow : null;
        var synthesised = FeatureSynthesizer.Build(
            testRecords, logs, request.DefaultFeatureName, request.ResultWhenUnknown, attachmentsBase, attempts, setupKept, barsInCapture, trees);
        // What the copier cannot see of the capture's attachments, for its one entry: read before the messages are merged in,
        // since the merge makes a result of its own.
        var attachmentContext = new AttachmentContext
        {
            RelativeBase = synthesised.RelativeAttachmentPaths || cucumber?.RelativeAttachmentUrls == true
                ? attachmentsBase ?? Directory.GetCurrentDirectory()
                : null,
            BaseGiven = attachmentsBase is not null,
            CleanedAttachments = request.CleanAttachments,
            BlankPaths = synthesised.BlankAttachmentPaths,
            Unwritten = cucumber?.UnwrittenAttachments.Select(u => (u.Name, u.Error)).ToArray() ?? [],
        };
        if (cucumber is not null)
        {
            // Messages win for structure (feature/rule/background/outline/tags/tables/doc strings);
            // the tests file still contributes assertions, attachments and the identity join.
            synthesised = CucumberFeatureMerger.Merge(cucumber, synthesised, current);
            // A name the reporter's file and the messages' copy share while their bytes differ: neither can be known to be
            // the stale one, so both are listed, and this says why one name is there twice.
            if (synthesised.AttachmentsKeptTwice > 0)
                diagnostics.Add(DiagnosticKind.Other,
                    $"{synthesised.AttachmentsKeptTwice} attachment(s) the tests file and the Cucumber messages both name were kept "
                    + "twice: the reporter's file and the messages' copy have different bytes, so neither was taken for the other.");
        }

        var defaultedResultCount = synthesised.DefaultedResultCount;
        if (setupKept is not null)
            synthesised = SetupFirst(synthesised, setupKept, ref defaultedResultCount);
        if (fold is { } foldedInto)
        {
            // The fold scenario is not a test: nothing ran and nothing ended, so ResultWhenUnknown (meant
            // for tests that started but never reported an end) must not mark it failed.
            foreach (var scenario in synthesised.Features.SelectMany(f => f.Scenarios))
            {
                if (scenario.Id == foldedInto.ScenarioId)
                {
                    scenario.Result = ExecutionResult.Passed;
                    // Nor is its result a default standing in for a verdict, which would blank the specifications
                    // of a run whose every test passed and count it in the diagnostic below.
                    if (scenario.ResultDefaulted)
                    {
                        scenario.ResultDefaulted = false;
                        defaultedResultCount--;
                    }
                    // And history must not read it as one: it comes and goes with whether unattributed
                    // traffic survived, which made it "absent" in one run and "new" in the next.
                    scenario.NotATest = true;
                }
            }
        }

        // A scenario that started and never ended took ResultWhenUnknown rather than a verdict. With the
        // compatibility default of Passed that is invisible in the report — a crashed worker looks green —
        // so it is recorded as a diagnostic, which every reader of the file (and `kronikol query`) surfaces.
        if (defaultedResultCount > 0)
            diagnostics.Add(DiagnosticKind.ResultDefaulted,
                $"{defaultedResultCount} scenario(s) recorded no result and were reported as "
                + $"{request.ResultWhenUnknown}. Set IngestRequest.ResultWhenUnknown = ExecutionResult.Failed if your "
                + "producer always writes an end record.");

        var scenarioCount = synthesised.Features.Sum(f => f.Scenarios.Length);

        if (scenarioCount == 0 && !request.AllowEmpty)
            return new IngestResult(interactionCount, 0, synthesised.Features, reportsDirectory, synthesised.Start, synthesised.End, Generated: false)
            {
                Diagnostics = diagnostics.Entries,
                WindowAttributedRecords = windowAttributedRecords,
                PhasedRecords = phasedRecords,
                SetupRecords = setupRecords,
                OtherRunRecords = otherRunRecords,
                TestsWithStepsAtOnce = IngestStepTree.TestsWithStepsAtOnce(trees),
            };

        // Cleaned by the generator's beforeFirstWrite hook below, not here: a run with scenarios first
        // moves the previous run to runs/<run>/, attachments included, and emptying the folder before that
        // deleted the screenshots of the very run that was about to be kept. A pass with no scenarios
        // rotates nothing and never reaches the hook, so it is cleaned as it always was.
        if (request.CleanAttachments && scenarioCount == 0)
        {
            // Said, since nothing else will: this pass writes no report, and a report already in the folder links what it
            // deleted (#148 F15).
            var deleted = CleanAttachmentsFolder(reportsDirectory, diagnostics);
            if (deleted > 0)
                diagnostics.Add(DiagnosticKind.AttachmentFailure,
                    $"{deleted} attachment file(s) deleted from {Path.Combine(reportsDirectory, "attachments")} by --clean-attachments, and this "
                    + "pass wrote no report (it had no scenarios): a report already in that folder may link them.");
        }

        DefaultDiagramsFetcher.Reset();
        using (ReportDiagnosticsScope.Begin(diagnostics))
        {
            // What the SOURCE said the run ran on, never this process's. `kronikol ingest` is a net10.0
            // tool reading files a suite in another language may have produced - the Cucumber fixture in
            // this repo is playwright-bdd on node.js - so writing RunEnvironment.Current here named the
            // machine doing the reading and called it the machine that ran the tests.
            // Nor does a capture say which test project it is of, so a suite nobody named is none to look for (#194).
            ReportGenerator.CreateStandardReportsWithDiagramsInEnvironment(synthesised.Features, synthesised.Start, synthesised.End, options with { SuiteMayBeMissing = true }, cucumber?.Environment ?? RunEnvironment.Unrecorded,
                getEnv,
                beforeFirstWrite: request.CleanAttachments ? directory => CleanAttachmentsFolder(directory, diagnostics) : null,
                attachments: attachmentContext,
                spans: DistinctSpans(request.Spans, diagnostics),
                // The ledger of the project the ingest is run in, never that of whatever checkout holds the tool's build.
                historyBaseDirectory: Directory.GetCurrentDirectory(),
                // Nor is this process the one that ran the tests.
                ciTitle: [string.IsNullOrWhiteSpace(options.SuiteName) ? "ingested report" : options.SuiteName.Trim()]);
        }

        DefaultDiagramsFetcher.Reset();

        return new IngestResult(interactionCount, scenarioCount, synthesised.Features, reportsDirectory, synthesised.Start, synthesised.End, Generated: true)
        {
            Diagnostics = diagnostics.Entries,
            WindowAttributedRecords = windowAttributedRecords,
            PhasedRecords = phasedRecords,
            SetupRecords = setupRecords,
            OtherRunRecords = otherRunRecords,
            TestsWithStepsAtOnce = IngestStepTree.TestsWithStepsAtOnce(trees),
        };
    }

    /// <summary>
    /// The stack's start-up (<see cref="IngestRequest.SetupWindow"/>) as the report draws it: its own feature first, placed
    /// after the Cucumber merge, which puts every feature the messages do not own after theirs; and, as the fold's, a
    /// scenario that is not a test, passed, whose result is no default standing in for a verdict.
    /// </summary>
    private static FeatureSynthesizer.Result SetupFirst(FeatureSynthesizer.Result synthesised, SetupWindow setup, ref int defaultedResultCount)
    {
        var features = synthesised.Features;
        var index = Array.FindIndex(features, f => f.Scenarios.Any(s => s.Id == setup.ScenarioId));
        if (index < 0)
            return synthesised;

        foreach (var scenario in features[index].Scenarios.Where(s => s.Id == setup.ScenarioId))
        {
            scenario.Result = ExecutionResult.Passed;
            if (scenario.ResultDefaulted)
            {
                scenario.ResultDefaulted = false;
                defaultedResultCount--;
            }
            scenario.NotATest = true;
        }

        return index == 0 ? synthesised : synthesised with { Features = [features[index], .. features[..index], .. features[(index + 1)..]] };
    }

    /// <summary>
    /// The spans the report draws (<see cref="IngestRequest.Spans"/>): their ids lowercased, as a call's are, an empty
    /// parent read as none, and each trace id and span id once, the first kept. A span with no trace id or span id is
    /// left out, since no call can join it. Each is said in a diagnostic.
    /// </summary>
    private static Kronikol.InternalFlow.FlowSpan[]? DistinctSpans(IReadOnlyList<Kronikol.InternalFlow.FlowSpan>? spans, ReportDiagnosticsCollector diagnostics)
    {
        if (spans is null)
            return null;

        var seen = new HashSet<(string Trace, string Span)>();
        var distinct = new List<Kronikol.InternalFlow.FlowSpan>(spans.Count);
        var repeated = 0;
        var withoutIds = 0;
        foreach (var span in spans)
        {
            if (LowerHex(span.TraceId) is not { } trace || LowerHex(span.SpanId) is not { } id)
            {
                withoutIds++;
                continue;
            }

            if (!seen.Add((trace, id)))
            {
                repeated++;
                continue;
            }

            var parent = LowerHex(span.ParentSpanId);
            distinct.Add(trace == span.TraceId && id == span.SpanId && parent == span.ParentSpanId
                ? span
                : span with { TraceId = trace, SpanId = id, ParentSpanId = parent });
        }

        if (repeated > 0)
            diagnostics.Add(DiagnosticKind.Other,
                $"{repeated} span(s) were supplied more than once (the same trace id and span id) and are drawn once.");
        if (withoutIds > 0)
            diagnostics.Add(DiagnosticKind.Other,
                $"{withoutIds} supplied span(s) had no trace id or span id and were left out: no call can join them.");
        return distinct.ToArray();
    }

    private static string? LowerHex(string? id) => string.IsNullOrWhiteSpace(id) ? null : id.Trim().ToLowerInvariant();

    /// <summary>Reads the interaction captures, tolerating (and counting) torn lines unless strict parsing was asked for.</summary>
    private static List<InteractionRecord> ReadInteractions(IngestRequest request, ReportDiagnosticsCollector diagnostics)
    {
        var malformed = request.StrictParsing ? null : new List<MalformedLine>();
        var records = new List<InteractionRecord>();

        foreach (var file in request.InteractionFiles)
        {
            if (!File.Exists(file))
                throw new FileNotFoundException("Interaction file not found.", file);
            records.AddRange(NdjsonInteractionReader.ReadFile(file, malformed));
        }

        if (request.Interactions is not null)
            records.AddRange(request.Interactions);

        ReportMalformed(malformed, diagnostics);
        return records;
    }

    /// <summary>Reads the tests file, tolerating (and counting) torn lines unless strict parsing was asked for.</summary>
    private static List<TestRunRecord> ReadTestRecords(IngestRequest request, ReportDiagnosticsCollector diagnostics)
    {
        var malformed = request.StrictParsing ? null : new List<MalformedLine>();
        var testRecords = new List<TestRunRecord>();

        if (!string.IsNullOrWhiteSpace(request.TestsFile))
        {
            if (!File.Exists(request.TestsFile))
                throw new FileNotFoundException("Tests file not found.", request.TestsFile);
            testRecords.AddRange(NdjsonTestRunReader.ReadFile(request.TestsFile, malformed));
        }

        if (request.TestRecords is not null)
            testRecords.AddRange(request.TestRecords);

        ReportMalformed(malformed, diagnostics);
        return testRecords;
    }

    private static void ReportMalformed(List<MalformedLine>? malformed, ReportDiagnosticsCollector diagnostics)
    {
        foreach (var line in malformed ?? [])
            diagnostics.Add(DiagnosticKind.MalformedLine, line.ToString());
    }

    /// <summary>
    /// The run window (<see cref="IngestRequest.DropOutsideRunWindow"/>): explicit bounds win, else the tests
    /// records supply them. Returns null when no window can be established. Both bounds are inclusive. An open end (no
    /// <c>testrun</c> end marker and no <see cref="IngestRequest.RunEndedAt"/>) is closed by the first of
    /// <see cref="IngestRequest.OtherRunWindows"/> that begins after this run began, at the last instant before that run's
    /// start, one tick earlier, since a call that began at that instant is the other run's; with no other runs the end
    /// stays open.
    /// </summary>
    public static (DateTimeOffset Start, DateTimeOffset? End)? ResolveRunWindow(IngestRequest request, IReadOnlyList<TestRunRecord> testRecords) =>
        RunWindowOf(request, testRecords) is { } window ? (window.Start, window.End) : null;

    /// <summary><see cref="ResolveRunWindow"/>, with the other run that closed an open end, which the entry names.</summary>
    private static (DateTimeOffset Start, DateTimeOffset? End, OtherRunWindow? ClosedBy)? RunWindowOf(IngestRequest request, IReadOnlyList<TestRunRecord> testRecords)
    {
        var start = request.RunStartedAt;
        if (start is null)
        {
            var earliest = testRecords.Where(r => r.Timestamp is not null).Select(r => r.Timestamp!.Value).DefaultIfEmpty().Min();
            if (earliest == default)
                return null;
            start = earliest;
        }

        var end = request.RunEndedAt;
        if (end is null)
        {
            var endMarkers = testRecords
                .Where(r => r.IsRunMarker && r.Timestamp is not null
                            && !string.Equals(r.Status, TestRunRecord.RunStartedStatus, StringComparison.OrdinalIgnoreCase))
                .Select(r => r.Timestamp!.Value)
                .ToArray();
            if (endMarkers.Length > 0)
                end = endMarkers.Max();
        }

        if (end is null)
        {
            // The host has said where the next run begins (plans/RUN_WINDOW_PLAN.md §3.4): left open, this run kept that run's
            // traffic. The first declared wins a tie.
            var next = (request.OtherRunWindows ?? []).Where(o => o is not null && Applies(o) && o.Start > start.Value)
                .OrderBy(o => o.Start).FirstOrDefault();
            if (next is not null)
                return (start.Value, next.Start.AddTicks(-1), next);
        }

        return (start.Value, end, null);
    }

    /// <summary>Whether another run's window can be applied: a name, and an end, when it has one, no earlier than its start.</summary>
    private static bool Applies(OtherRunWindow run) => !string.IsNullOrWhiteSpace(run.Name) && (run.End is not { } end || end >= run.Start);

    /// <summary>
    /// <see cref="IngestRequest.FoldUnknownTestsInto"/> when it can be applied; null, and an <see cref="DiagnosticKind.Other"/>
    /// entry, when its id is a test's in the tests records: the traffic it folds would join that test, and the test would
    /// then be made the fold, passed and not a test, its failure gone from every count. Not applied, each unknown test id is
    /// drawn as a scenario of its own, as with no fold.
    /// </summary>
    private static UnknownTestFold? AppliedFold(IngestRequest request, IReadOnlyList<TestRunRecord> testRecords, ReportDiagnosticsCollector diagnostics)
    {
        if (request.FoldUnknownTestsInto is not { } fold)
            return null;
        if (testRecords.Any(t => !t.IsRunMarker && string.Equals(t.TestId, fold.ScenarioId, StringComparison.Ordinal)))
        {
            diagnostics.Add(DiagnosticKind.Other,
                $"FoldUnknownTestsInto: its scenario id \"{fold.ScenarioId}\" is a test's in the tests records; it was not applied.");
            return null;
        }
        return fold;
    }

    /// <summary>
    /// <see cref="IngestRequest.SetupWindow"/> when it can be applied; otherwise null, and an <see cref="DiagnosticKind.Other"/>
    /// entry says why: a blank name or id, an end before its start, the fold's id, whose scenario it would join, or a test's
    /// id, whose scenario it would join and then make the start-up, passed and not a test.
    /// </summary>
    private static SetupWindow? AppliedSetupWindow(IngestRequest request, UnknownTestFold? fold, IReadOnlyList<TestRunRecord> testRecords,
        ReportDiagnosticsCollector diagnostics)
    {
        if (request.SetupWindow is not { } setup)
            return null;
        if (string.IsNullOrWhiteSpace(setup.ScenarioName) || string.IsNullOrWhiteSpace(setup.ScenarioId))
        {
            diagnostics.Add(DiagnosticKind.Other, "SetupWindow: its scenario name and id must not be blank; it was not applied.");
            return null;
        }
        if (setup.End < setup.Start)
        {
            diagnostics.Add(DiagnosticKind.Other,
                $"SetupWindow: the setup window ends before it starts ({setup.Start:o} → {setup.End:o}); it was not applied.");
            return null;
        }
        if (fold is not null && fold.ScenarioId == setup.ScenarioId)
        {
            diagnostics.Add(DiagnosticKind.Other,
                $"SetupWindow: its scenario id \"{setup.ScenarioId}\" is the fold's (FoldUnknownTestsInto); it was not applied.");
            return null;
        }
        if (testRecords.Any(t => !t.IsRunMarker && string.Equals(t.TestId, setup.ScenarioId, StringComparison.Ordinal)))
        {
            diagnostics.Add(DiagnosticKind.Other,
                $"SetupWindow: its scenario id \"{setup.ScenarioId}\" is a test's in the tests records; it was not applied.");
            return null;
        }
        return setup;
    }

    /// <summary>
    /// The runs of <see cref="IngestRequest.OtherRunWindows"/> that can be applied, in the order declared; an
    /// <see cref="DiagnosticKind.Other"/> entry names each that cannot.
    /// </summary>
    private static List<OtherRunWindow> AppliedOtherRuns(IReadOnlyList<OtherRunWindow> declared, ReportDiagnosticsCollector diagnostics)
    {
        var applied = new List<OtherRunWindow>(declared.Count);
        foreach (var run in declared)
        {
            if (run is null)
                continue;
            if (string.IsNullOrWhiteSpace(run.Name))
                diagnostics.Add(DiagnosticKind.Other,
                    $"OtherRunWindows: a run with a blank name ({run.Start:o} → {(run.End is { } end ? end.ToString("o") : "open")}) was not applied.");
            else if (!Applies(run))
                diagnostics.Add(DiagnosticKind.Other,
                    $"OtherRunWindows: the run \"{run.Name}\" ends before it starts ({run.Start:o} → {run.End:o}); it was not applied.");
            else
                applied.Add(run);
        }
        return applied;
    }

    /// <summary>What a run window that cannot be applied leaves undone besides, for its entry: the windows the host declared.</summary>
    private static string NotApplied(SetupWindow? setup, IReadOnlyList<OtherRunWindow> others) => (setup is not null, others.Count) switch
    {
        (false, 0) => "",
        (true, 0) => ", and the setup window was not applied",
        (false, 1) => ", and the other run was not applied",
        (false, _) => ", and the other runs were not applied",
        (true, 1) => ", and the setup window and the other run were not applied",
        (true, _) => ", and the setup window and the other runs were not applied",
    };

    /// <summary>
    /// Drops every interaction pair whose request lies outside the run window — the previous run's
    /// traffic, the stack's start-up, anything after the run ended — before attribution gets a chance to
    /// fold it, unless a window the host declared explains it (plans/RUN_WINDOW_PLAN.md §3.3): a call that began inside
    /// another run's window is left to that run, the first declared taking an overlap, and one that began inside the setup
    /// window is kept, its records given the setup scenario's id and name and the phase Setup (never a marker, which
    /// belongs to a test). The run window wins over both. A pair is judged on its earliest record, so a late response to an
    /// in-run request stays. The entry counts what no window explains; <paramref name="setup"/> is the setup window applied.
    /// </summary>
    private static List<InteractionRecord> DropOutsideRunWindow(
        List<InteractionRecord> records, List<TestRunRecord> testRecords, IngestRequest request, UnknownTestFold? fold,
        ReportDiagnosticsCollector diagnostics, out SetupWindow? setup, out int setupRecords, out IReadOnlyDictionary<string, int> otherRunRecords)
    {
        setup = null;
        setupRecords = 0;
        otherRunRecords = new Dictionary<string, int>();
        var declaredRuns = request.OtherRunWindows ?? [];
        if (!request.DropOutsideRunWindow && request.RunStartedAt is null && request.RunEndedAt is null
            && request.SetupWindow is null && declaredRuns.Count == 0)
            return records;

        var setupWindow = AppliedSetupWindow(request, fold, testRecords, diagnostics);
        // Under the id a capturer writes on a call it cannot name, every step after this one would read the start-up as such calls: the
        // claims pass gave its late answer to a test, a host's rule was asked about it, it was counted, and a fold left the run's own
        // calls in it. So it goes by an id of its own until the replay (#181).
        if (setupWindow is not null && setupWindow.ScenarioId == request.WindowAttributionFallbackId)
            setupWindow = setupWindow with { ScenarioId = setupWindow.ScenarioId + "\0start-up" };
        var others = AppliedOtherRuns(declaredRuns, diagnostics);
        var notApplied = NotApplied(setupWindow, others);

        var window = RunWindowOf(request, testRecords);
        if (window is null)
        {
            diagnostics.Add(DiagnosticKind.Other, $"DropOutsideRunWindow: no run window could be derived (no tests records and no explicit start); nothing was dropped{notApplied}.");
            return records;
        }

        var (start, end, closedBy) = window.Value;

        // A window that ends before it starts is none: an explicit start after the end the tests file gives, or explicit
        // bounds the wrong way round. Applied, it dropped every record, the tests' own calls with them, and printed the
        // inverted window as if it were one (plans/RUN_WINDOW_PLAN.md F10). Bounds are inclusive, so one instant is a window.
        if (end is { } closes && closes < start)
        {
            diagnostics.Add(DiagnosticKind.Other,
                $"DropOutsideRunWindow: the run window ends before it starts ({start:o} → {closes:o}); nothing was dropped{notApplied}.");
            return records;
        }

        // Pairs are judged by their earliest timestamp (the request); a record with no pair id stands alone.
        var pairStart = new Dictionary<string, DateTimeOffset>(StringComparer.Ordinal);
        foreach (var record in records)
        {
            if (record.RequestResponseId is { Length: > 0 } id && record.Timestamp is { } ts
                && (!pairStart.TryGetValue(id, out var known) || ts < known))
                pairStart[id] = ts;
        }

        // A record outside the window that names a test of this run's tests file is counted, never kept: an earlier or a
        // later run of the same tests carries the same ids (plans/RUN_WINDOW_PLAN.md §3.6, Q6).
        var ownTests = new HashSet<string>(
            testRecords.Where(t => !t.IsRunMarker && !string.IsNullOrWhiteSpace(t.TestId)).Select(t => t.TestId!), StringComparer.Ordinal);
        var left = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var run in others)
            left.TryAdd(run.Name, 0);

        var kept = new List<InteractionRecord>(records.Count);
        int before = 0, after = 0, own = 0;
        foreach (var record in records)
        {
            DateTimeOffset? at = record.RequestResponseId is { Length: > 0 } id && pairStart.TryGetValue(id, out var ps) ? ps : record.Timestamp;
            if (at is not { } when || (when >= start && (end is not { } e || when <= e)))
            {
                kept.Add(record);
                continue;
            }

            // Another run's traffic is that run's report's, whatever else holds it.
            if (others.FirstOrDefault(o => when >= o.Start && (o.End is not { } oe || when <= oe)) is { } other)
            {
                left[other.Name]++;
                continue;
            }

            if (setupWindow is not null && !record.IsMarker && when >= setupWindow.Start && when <= setupWindow.End)
            {
                setupRecords++;
                kept.Add(record with { TestId = setupWindow.ScenarioId, TestName = setupWindow.ScenarioName, Phase = nameof(TestPhase.Setup) });
                continue;
            }

            if (when < start)
                before++;
            else
                after++;
            if (record.TestId is { } testId && ownTests.Contains(testId))
                own++;
        }

        setup = setupWindow;
        otherRunRecords = left;
        if (before + after > 0)
        {
            // The figures first: a query answer keeps 160 characters of an entry, and the window's two instants take 70.
            var endText = closedBy is not null ? $"{closedBy.Start:o}, where {closedBy.Name} began" : end is { } e2 ? e2.ToString("o") : "open";
            var explains = setupWindow is not null || others.Count > 0 ? " that no other window explains" : "";
            var named = own > 0 ? $" ({own} name a test in this run's tests file)" : "";
            diagnostics.Add(DiagnosticKind.DroppedOutsideRunWindow,
                $"{before + after} interaction record(s) outside the run window dropped{explains}: {before} before the run began, {after} after it ended{named}. "
                + $"The run window: {start:o} → {endText}.");
        }

        return kept;
    }

    /// <summary>
    /// Applies the ingest-time attribution passes — content claims, window attribution and
    /// phase-from-steps — then folds wire and span duplicates (<see cref="IngestRequest.MergeDuplicateInteractions"/>),
    /// and only then the <see cref="IngestRequest.DropUnattributed"/> filter: a record only reaches the
    /// filter once every chance to identify it has been taken, and a span twin is such a chance.
    /// </summary>
    /// <remarks>
    /// The merge sits between the passes and the filter deliberately. After the filter, a wire record
    /// whose claim was contested is gone before its twin could name its test. Before the passes, a
    /// record the filter would have removed competes for a span it has no right to: the passes are what
    /// say which twin is whose, and the merger pairs records that agree on their test first.
    /// </remarks>
    private static List<InteractionRecord> Attribute(
        List<InteractionRecord> records, List<TestRunRecord> testRecords, List<TestRunRecord> currentAttempts,
        IngestRequest request, UnknownTestFold? fold, string? setupScenarioId, ReportDiagnosticsCollector diagnostics, out int windowAttributedRecords,
        out int phasedRecords)
    {
        // What a pass did is the run working as asked, never a diagnostic: the list is "what went wrong", every kronikol
        // query answer carries it, and UnattributedInteractions means "could not be attributed" (#130). The counts
        // reach kronikol ingest's console through IngestResult; what a pass could not do is recorded below.
        windowAttributedRecords = 0;
        phasedRecords = 0;

        // Read whichever passes are on: when a call was made is what is said of one that no test was given (#181).
        var windows = IngestAttribution.BuildWindows(testRecords);
        var inFlight = new TestsInFlight(records, windows);
        var contested = new ContestedCalls();
        if (request.AttributeByClaims)
        {
            var claimWindows = IngestAttribution.BuildClaimWindows(testRecords);
            (records, _, contested) = IngestAttribution.AttributeByClaimsKeepingContests(records, claimWindows, request.WindowAttributionFallbackId);
            // Not a call made before any test began, whose answer came while two that claim it ran: it is no test's (ReasonOf).
            var contests = contested.Among(records.Where(r => IngestAttribution.NeedsAttribution(r, request.WindowAttributionFallbackId) && inFlight.WhenMade(r) != InFlight.None));
            var contestedRecords = contests.Sum(c => c.Records);
            if (contestedRecords > 0)
            {
                // Named, because the cause is nearly always one test: a sweep that claims every seeded
                // customer contests every record of every other test for as long as it runs.
                const int shown = 3;
                var most = string.Join(", ", contests.Take(shown).Select(c => $"{c.Contest} ({c.Records})"));
                var more = contests.Count > shown ? $" and {contests.Count - shown} more" : "";
                diagnostics.Add(DiagnosticKind.Other, $"{contestedRecords} interaction record(s) matched the claims of more than one in-flight test and were left for window attribution; most contested: {most}{more}.");
            }
        }

        if (request.AttributeByTestWindow)
        {
            (records, windowAttributedRecords, _) = IngestAttribution.AttributeByWindow(
                records, windows, inFlight, request.WindowAttribution, request.WindowAttributionFallbackId);
        }

        if (request.PhaseFromSteps)
        {
            // A retried test's phases come from the attempt the report shows: an earlier attempt's last step would carry
            // its phase into the next attempt's first And.
            var stepWindows = IngestAttribution.BuildStepWindows(currentAttempts, BarsInCapture(records).Contains);
            (records, phasedRecords) = IngestAttribution.ApplyPhaseFromSteps(records, stepWindows);
        }

        if (request.MergeDuplicateInteractions)
            records = InteractionMerger.Merge(ByTimestamp(records), request.MergeOverlapThreshold, request.WindowAttributionFallbackId, contested.Fold);

        // Counted from the list as it now is, as the unattributed line below is: the merge is the last step that names a
        // call, so a number taken before it said "stayed unattributed" of calls a span twin then named. Before the drop, so
        // the line accounts for the records dropped too. Only when there are any: zero is the mode working as asked (its
        // caller chose it, so needs no proof that it ran), and a record two windows held is a real loss.
        if (request.AttributeByTestWindow && request.WindowAttribution == WindowAttributionMode.ExclusiveOnly)
        {
            var ambiguous = records.Count(r =>
                IngestAttribution.NeedsAttribution(r, request.WindowAttributionFallbackId) && inFlight.WhenMade(r) == InFlight.Several);
            if (ambiguous > 0)
                diagnostics.Add(DiagnosticKind.Other,
                    $"WindowAttribution ExclusiveOnly: {ambiguous} interaction record(s) fell inside more than one test window and stayed unattributed.");
        }

        records = DropUnattributed(records, testRecords, request, fold, setupScenarioId, ReasonOf, diagnostics);

        var stillUnattributed = new List<UnattributedReason>();
        for (var i = 0; i < records.Count; i++)
        {
            if (!IngestAttribution.NeedsAttribution(records[i], request.WindowAttributionFallbackId))
                continue;
            // Before the copy below: a contested record with no pair id is known by itself alone.
            stillUnattributed.Add(ReasonOf(records[i]));
            // The report's own check counts the calls under an id no scenario has, and would count these again under an id of
            // white space. Not before here: a host's rule is asked about the id as its capturer wrote it.
            if (records[i].TestId is { Length: > 0 } id && string.IsNullOrWhiteSpace(id))
                records[i] = records[i] with { TestId = "" };
        }

        if (stillUnattributed.Count > 0)
            diagnostics.Add(DiagnosticKind.UnattributedInteractions, $"{stillUnattributed.Count} interaction record(s) could not be attributed to a test{MadeDuringTests(stillUnattributed)}.");

        return records;

        // Asked only about a record with no test, or one naming a test the tests records do not hold. When the call was made comes
        // first. A span tap gives a span its trace id for a test id, so start-up traffic it saw names a test nobody knows; and two tests can
        // claim the answer to a call that was made before either began, as the claims pass reads an answer by itself where nobody claimed
        // its request.
        UnattributedReason ReasonOf(InteractionRecord record) => inFlight.WhenMade(record) switch
        {
            InFlight.None => UnattributedReason.OutsideAnyTest,
            _ when !IngestAttribution.NeedsAttribution(record, request.WindowAttributionFallbackId) => UnattributedReason.UnknownTest,
            _ when contested.Of(record) is not null => UnattributedReason.Contested,
            InFlight.Untimed => UnattributedReason.NoTimestamp,
            _ => UnattributedReason.DuringTests,
        };
    }

    /// <summary>
    /// What a count of records with no test leaves out: how many of them were made while a test was running, so may be a
    /// test's own, and how many of those more than one test claimed. Nothing when none was, so a line about start-up traffic
    /// alone reads as it always has. Short, and the figures first: a query answer keeps 160 characters of an entry, and
    /// <c>summary</c> 90.
    /// </summary>
    private static string MadeDuringTests(IReadOnlyCollection<UnattributedReason> records)
    {
        var contested = records.Count(r => r == UnattributedReason.Contested);
        var during = contested + records.Count(r => r == UnattributedReason.DuringTests);
        return during == 0 ? "" : $", {during} made during tests{(contested > 0 ? $" ({contested} claimed by more than one test)" : "")}";
    }

    /// <summary>
    /// Leaves out the calls of a retried test's earlier attempts: every record of the test whose call began before the
    /// test's last attempt started. A pair is judged on its earliest timestamp, as the run window judges it, so a late
    /// response to an earlier attempt's request goes with it. Records without a timestamp stay.
    /// </summary>
    private static List<InteractionRecord> DropEarlierAttempts(List<InteractionRecord> records, TestAttempts attempts, ref int dropped)
    {
        var pairStart = new Dictionary<string, DateTimeOffset>(StringComparer.Ordinal);
        foreach (var record in records)
        {
            if (record.RequestResponseId is { Length: > 0 } id && record.Timestamp is { } ts
                && (!pairStart.TryGetValue(id, out var known) || ts < known))
                pairStart[id] = ts;
        }

        var kept = new List<InteractionRecord>(records.Count);
        foreach (var record in records)
        {
            var at = record.RequestResponseId is { Length: > 0 } id && pairStart.TryGetValue(id, out var ps) ? ps : record.Timestamp;
            if (at is { } when && !string.IsNullOrWhiteSpace(record.TestId)
                && attempts.LastAttemptStart(record.TestId) is { } lastStarted && when < lastStarted)
            {
                dropped++;
                continue;
            }

            kept.Add(record);
        }

        return kept;
    }

    /// <summary>
    /// The tests records' source paths as the report holds them (<see cref="IngestRequest.SourceRoot"/>): normalised, and
    /// relative to the source root when under it. Absolute paths outside it are kept, and one diagnostic counts them.
    /// </summary>
    private static List<TestRunRecord> NormaliseSources(List<TestRunRecord> testRecords, string? sourceRoot, ReportDiagnosticsCollector diagnostics)
    {
        if (!testRecords.Any(r => r.SourceFile is not null))
            return testRecords;

        var root = SourcePaths.ResolveRoot(sourceRoot);
        var outside = new HashSet<string>(StringComparer.Ordinal);
        var result = new List<TestRunRecord>(testRecords.Count);
        foreach (var record in testRecords)
        {
            if (record.SourceFile is null)
            {
                result.Add(record);
                continue;
            }

            var path = SourcePaths.UnderRoot(SourcePaths.Normalise(record.SourceFile), root, out var isOutside);
            if (isOutside)
                outside.Add(path!);
            result.Add(record with { SourceFile = path });
        }

        if (outside.Count > 0)
            diagnostics.Add(DiagnosticKind.Other,
                $"{outside.Count} source path(s) are absolute and outside the source root ({root}), and were kept as written, "
                + $"so the report carries a build machine's paths (e.g. {outside.First()}). Pass --source-root (IngestRequest.SourceRoot) "
                + "or write sourceFile relative to the repository.");
        return result;
    }

    /// <summary>
    /// Drops the records the host does not want in the report at all — evaluated only on records that are
    /// still unattributed, and dropping a request takes its paired response with it.
    /// </summary>
    private static List<InteractionRecord> DropUnattributed(
        List<InteractionRecord> records, List<TestRunRecord> testRecords, IngestRequest request, UnknownTestFold? fold, string? setupScenarioId,
        Func<InteractionRecord, UnattributedReason> reasonOf, ReportDiagnosticsCollector diagnostics)
    {
        if (request.DropUnattributed is null && request.DropUnattributedWhen is null)
            return records;

        var knownTestIds = fold is null
            ? null
            : new HashSet<string>(
                testRecords.Where(t => !string.IsNullOrWhiteSpace(t.TestId)).Select(t => t.TestId),
                StringComparer.Ordinal);

        bool IsUnattributed(InteractionRecord record) =>
            IngestAttribution.NeedsAttribution(record, request.WindowAttributionFallbackId)
            || (knownTestIds is not null && !knownTestIds.Contains(record.TestId)
                && record.TestId != fold!.ScenarioId
                // the stack's start-up is no unknown test: the host kept it (IngestRequest.SetupWindow)
                && record.TestId != setupScenarioId);

        // First pass decides on the records that carry the identity; the second removes their partners,
        // so a dropped request never leaves an orphaned response arrow behind.
        var droppedPairs = new Dictionary<string, UnattributedReason>(StringComparer.Ordinal);
        var kept = new List<InteractionRecord>(records.Count);
        var dropped = new List<UnattributedReason>();

        foreach (var record in records)
        {
            UnattributedReason? reason = IsUnattributed(record) ? reasonOf(record) : null;
            if (reason is { } why && SaysDrop(request, record, why, diagnostics))
            {
                dropped.Add(why);
                if (record.RequestResponseId is { Length: > 0 } id)
                    droppedPairs.TryAdd(id, why);
                continue;
            }

            kept.Add(record);
        }

        if (droppedPairs.Count > 0)
        {
            var survivors = new List<InteractionRecord>(kept.Count);
            foreach (var record in kept)
            {
                // Counted with its call, whatever its own time or id would say of it.
                if (record.RequestResponseId is { Length: > 0 } id && droppedPairs.TryGetValue(id, out var why))
                {
                    dropped.Add(why);
                    continue;
                }

                survivors.Add(record);
            }

            kept = survivors;
        }

        if (dropped.Count > 0)
        {
            var options = request.DropUnattributedWhen is null ? nameof(IngestRequest.DropUnattributed)
                : request.DropUnattributed is null ? nameof(IngestRequest.DropUnattributedWhen)
                : $"{nameof(IngestRequest.DropUnattributed)} and {nameof(IngestRequest.DropUnattributedWhen)}";
            diagnostics.Add(DiagnosticKind.DroppedUnattributed, $"{dropped.Count} unattributed interaction record(s) dropped by {options}{MadeDuringTests(dropped)}.");
        }

        return kept;
    }

    /// <summary>
    /// Whether either of the host's rules drops <paramref name="record"/>. A host predicate must never break an ingest: one that
    /// throws keeps the record and is reported, and leaves the other its say.
    /// </summary>
    private static bool SaysDrop(IngestRequest request, InteractionRecord record, UnattributedReason reason, ReportDiagnosticsCollector diagnostics)
    {
        return Says(nameof(IngestRequest.DropUnattributed), () => request.DropUnattributed?.Invoke(record))
            || Says(nameof(IngestRequest.DropUnattributedWhen), () => request.DropUnattributedWhen?.Invoke(record, reason));

        bool Says(string option, Func<bool?> rule)
        {
            try
            {
                return rule() == true;
            }
            catch (Exception ex)
            {
                // The service and not the address, which can hold a credential: this is said of the record as it was captured, before any redaction.
                var call = string.IsNullOrEmpty(record.ServiceName) ? "a call" : $"a call to {record.ServiceName}";
                diagnostics.Add(DiagnosticKind.Other, $"{option} threw for {call}: {ex.GetType().Name}: {ex.Message}");
                return false;
            }
        }
    }

    /// <summary>
    /// Turns the tests file's step and assertion events into diagram markers — top-level step delimiter
    /// bars and ✓/✗ assertion notes — placed by timestamp among the interactions (and nested inside
    /// whatever call was in flight). Background steps draw nothing: they belong to the step list only.
    /// Nor do the events of a scenario whose capture already carries its step bars as raw
    /// <c>marker</c> records (a store projected from an in-process run): those draw, the tests file fills
    /// the step list, or the diagram grows two sets of bars. The same rule the Cucumber path applies to the
    /// reporter's own step events for the scenarios the messages own.
    /// </summary>
    /// <param name="barsInCapture">The tests whose capture holds step bars (<see cref="BarsInCapture"/>).</param>
    /// <param name="trees">#240: each test's tree, whose row ids the bars it draws carry.</param>
    private static void AddDiagramMarkers(List<InteractionRecord> records, List<TestRunRecord> testRecords, IReadOnlySet<string> barsInCapture,
        IReadOnlyDictionary<string, IngestStepTree.Tree> trees)
    {
        var drawnByCapture = DrawnByCapture(records);

        foreach (var record in testRecords)
        {
            // A capture that draws bars of its own keeps the reading of a negative level it had: no bar (#240, Q3).
            var draws = barsInCapture.Contains(record.TestId) ? record.IsDiagramMarkerAsPublished : record.IsDiagramMarker;
            if (!draws || string.IsNullOrWhiteSpace(record.TestId) || drawnByCapture.Contains(record.TestId))
                continue;
            records.Add(IngestStepTree.Placed(record.Is(TestRunRecord.Events.Assertion)
                ? InteractionRecord.AssertionMarker(record.TestId, record.Text ?? "assertion",
                    passed: !string.Equals(record.Status, "failed", StringComparison.OrdinalIgnoreCase)
                            && !string.Equals(record.Status, "fail", StringComparison.OrdinalIgnoreCase),
                    record.Timestamp!.Value, record.Error)
                : InteractionRecord.StepMarker(record.TestId, record.Text ?? ScenarioStep.NoTextOnABar, record.Timestamp!.Value, record.Keyword,
                    table: record.Table, docString: record.DocString), record, trees));
        }
    }

    /// <summary>The tests whose capture draws step bars as raw markers, read as the replay will read the kind.</summary>
    private static HashSet<string> DrawnByCapture(List<InteractionRecord> records) =>
        // The kind as the replay will read it: a comparison of its own would miss a kind the replay draws
        // as a Step bar (one written by number), and the scenario would get both sets of bars.
        new(records.Where(r => r.IsRawMarker && r.ResolvedMarkerKind == DiagramMarkerKind.Step).Select(r => r.TestId), StringComparer.Ordinal);

    /// <summary>
    /// The tests whose capture holds step bars, so whose rows are not read as the tests file's bars: raw Step markers, or a
    /// capture's kind: step record, which draws a bar as well, though not in place of the tests file's.
    /// </summary>
    private static HashSet<string> BarsInCapture(List<InteractionRecord> records) =>
        new(DrawnByCapture(records).Concat(records.Where(r => string.Equals(r.Kind, InteractionRecord.Kinds.Step, StringComparison.OrdinalIgnoreCase)).Select(r => r.TestId)),
            StringComparer.Ordinal);

    /// <summary>
    /// Gives each test its Setup/Action boundary, so
    /// <see cref="ReportConfigurationOptions.SeparateSetup"/> partitions an ingested diagram (the drawing needs the
    /// boundary, a <see cref="DiagramMarkerKind.Phase"/> marker; a call's phase alone draws nothing). Called only when
    /// that option is on: a marker also ends a run of identical calls the collapser would fold, so every ingest without
    /// it stays as it was.
    /// </summary>
    /// <remarks>
    /// <para>The boundary is the record <see cref="InteractionRecord.FromLog"/> writes for <c>StartAction()</c>. It goes
    /// at the start of the test's first Action step where a Setup step came before it (<see cref="IngestAttribution.BuildStepWindows"/>),
    /// placed ahead of every record at that instant; when the steps place none, just before the test's first request
    /// phased Action where one phased Setup came before it (phases the capturer wrote, or <see cref="IngestRequest.PhaseFromSteps"/>
    /// set). One with no phase counts as Action from the start of the first Action step, and where no call of that act was captured
    /// the boundary is the start of the first Setup step after it. From the steps, a boundary with no call of the test before it is
    /// not added.</para>
    /// <para>It goes at the first act or nowhere (#196): the Setup partition would hold that act, and the page's Setup filter would
    /// hide it. So the steps of a test that goes When, Then, Given, When place none. Nor do those of one that starts with a When,
    /// where in-process a framework's first When draws one: here only two programs' clocks say what came before it, and a call
    /// stamped a moment early, or not at all, can be the When's own.</para>
    /// <para>A test whose capture carries its own boundary keeps it, and so does one whose capture draws its own step
    /// bars: that is a store projected from an in-process run, which drew whatever boundary it had.</para>
    /// </remarks>
    private static void AddSetupBoundaries(List<InteractionRecord> records, List<TestRunRecord> testRecords)
    {
        // The kind as the replay reads it, as AddDiagramMarkers reads it.
        var captureOwns = new HashSet<string>(
            records
                .Where(r => r.IsRawMarker && r.ResolvedMarkerKind is DiagramMarkerKind.Phase or DiagramMarkerKind.Step)
                .Select(r => r.TestId),
            StringComparer.Ordinal);

        // Per test, the start of its first Action step, whether a Setup step came before it, and the start of the first one after it.
        var firstAct = new Dictionary<string, DateTimeOffset>(StringComparer.Ordinal);
        var afterSetup = new HashSet<string>(StringComparer.Ordinal);
        var setupAfterAct = new Dictionary<string, DateTimeOffset>(StringComparer.Ordinal);
        foreach (var window in IngestAttribution.BuildStepWindows(testRecords))
        {
            if (window.Phase == TestPhase.Action)
                firstAct.TryAdd(window.TestId, window.Start);
            else if (window.Phase == TestPhase.Setup && firstAct.ContainsKey(window.TestId))
                setupAfterAct.TryAdd(window.TestId, window.Start);
            else if (window.Phase == TestPhase.Setup)
                afterSetup.Add(window.TestId);
        }

        // Where each boundary goes in the list: the sort that follows is stable, so a record sorts ahead of any other
        // at its instant that comes after it in the list.
        var boundaries = new List<(int Index, InteractionRecord Boundary)>();
        var calls = records
            .Select((record, index) => (Record: record, Index: index))
            .Where(x => !x.Record.IsMarker && !string.IsNullOrWhiteSpace(x.Record.TestId))
            .GroupBy(x => x.Record.TestId, StringComparer.Ordinal);
        foreach (var test in calls)
        {
            if (captureOwns.Contains(test.Key))
                continue;

            DateTimeOffset? act = firstAct.TryGetValue(test.Key, out var began) ? began : null;
            if (act is { } at && afterSetup.Contains(test.Key))
            {
                if (test.Any(x => (x.Record.Timestamp ?? DateTimeOffset.MinValue) < at))
                    boundaries.Add((0, SetupBoundary(test.Key, at)));
                continue;
            }

            DateTimeOffset? late = setupAfterAct.TryGetValue(test.Key, out var later) ? later : null;
            var setupSeen = false;
            foreach (var (record, index) in test.OrderBy(x => x.Record.Timestamp ?? DateTimeOffset.MinValue).ThenBy(x => x.Index))
            {
                if (string.Equals(record.Type, "Response", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (MadeSince(record, late))
                    break;
                var phase = record.ResolvedPhase;
                if (phase == TestPhase.Setup)
                {
                    setupSeen = true;
                }
                // At the first act or nowhere, as from the steps, which say so of a call its capturer did not phase.
                else if (phase == TestPhase.Action || MadeSince(record, act))
                {
                    if (setupSeen)
                        boundaries.Add((index, SetupBoundary(test.Key, record.Timestamp)));
                    setupSeen = false;
                    break;
                }
            }

            // No call of the first act was captured, so what was setup before it ends at the Setup step after it.
            if (setupSeen && late is { } end)
                boundaries.Add((0, SetupBoundary(test.Key, end)));
        }

        // Latest place first, so each insertion leaves the places still to come where they were.
        foreach (var (index, boundary) in boundaries.OrderByDescending(b => b.Index))
            records.Insert(index, boundary);
    }

    /// <summary>Whether a record was made once a step had begun, as finely as its time was written; false where either has none.</summary>
    private static bool MadeSince(InteractionRecord record, DateTimeOffset? began) =>
        record.Timestamp is { } made && began is { } start && IngestTime.AsFineAs(made.UtcTicks, start.UtcTicks) <= made.UtcTicks;

    /// <summary>The Setup/Action boundary as <see cref="InteractionRecord.FromLog"/> writes the one <c>StartAction()</c> logs.</summary>
    private static InteractionRecord SetupBoundary(string testId, DateTimeOffset? at) => new()
    {
        Kind = InteractionRecord.Kinds.Marker,
        MarkerKind = nameof(DiagramMarkerKind.Phase),
        Type = "Request",
        Uri = "http://override.com/",
        ServiceName = "",
        CallerName = "",
        TestId = testId,
        Timestamp = at,
    };

    /// <summary>
    /// Stable sort by timestamp: entries without a timestamp keep their file order relative to each
    /// other and sort first. The merger breaks ties by index, so what it is given is sorted this way too.
    /// </summary>
    private static List<InteractionRecord> ByTimestamp(List<InteractionRecord> records) =>
        records
            .Select((record, index) => (record, index))
            .OrderBy(x => x.record.Timestamp ?? DateTimeOffset.MinValue)
            .ThenBy(x => x.index)
            .Select(x => x.record)
            .ToList();

    /// <summary>Sorts by timestamp, folds unknown tests, then (optionally) rewrites the order as a call tree.</summary>
    private static List<InteractionRecord> Order(List<InteractionRecord> records, List<TestRunRecord> testRecords, IngestRequest request,
        UnknownTestFold? fold, string? setupScenarioId)
    {
        // #240: at one instant, what belongs to an earlier step comes before what belongs to a later one (Place), its reply that lands
        // as the next step begins and the note of an assertion it made as it ended included; and a step's bar before the rest of it, as
        // in-process the bar is logged before the calls the step makes and before the Setup boundary it closes (StepCollector.OpenStep).
        // The rest keep their order, so a boundary placed from the calls' phases stays before the first Action call. A call its
        // capture wrote before its own step's bar takes the bar's time (BelowBar). Here alone, not in ByTimestamp, which the duplicate
        // merger shares. A capture's own bars carry no stamp, so their scenarios are still read by the walk over the bars.
        var ordered = records
            .Select((record, index) => (record, index))
            .OrderBy(x => x.record.BelowBar ?? x.record.Timestamp ?? DateTimeOffset.MinValue)
            .ThenBy(x => x.record.Place ?? 0)
            .ThenBy(x => x.record.IsMarker && x.record.IngestStep is not null ? 0 : 1)
            .ThenBy(x => x.index)
            .Select(x => x.record)
            .ToList();

        if (fold is not null)
        {
            var known = new HashSet<string>(
                testRecords.Where(t => !string.IsNullOrWhiteSpace(t.TestId)).Select(t => t.TestId!),
                StringComparer.Ordinal);
            // Every record of the fold takes its name, those that already carry its id too: a capture that names what it
            // could not attribute by the fold's own id (its fallback id, "session") otherwise drew the fold scenario under
            // the id, since only the records renamed here carried the name.
            ordered = ordered
                .Select(r => known.Contains(r.TestId) || r.TestId == setupScenarioId || (r.TestId == fold.ScenarioId && r.TestName == fold.ScenarioName)
                    ? r
                    : r with { TestId = fold.ScenarioId, TestName = fold.ScenarioName })
                .ToList();
        }

        return request.CallTreeOrdering ? OrderAsCallTree(ordered) : ordered;
    }

    /// <summary>Replays the ordered records into the store, applying the tests file's names to every hop of one test.</summary>
    private static List<RequestResponseLog> Replay(List<InteractionRecord> ordered, List<TestRunRecord> testRecords)
    {
        // Names from the tests file win over whatever each hop knew.
        var namesFromTests = testRecords
            .Where(t => !string.IsNullOrWhiteSpace(t.TestId) && !string.IsNullOrWhiteSpace(t.TestName))
            .GroupBy(t => t.TestId, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Last().TestName!, StringComparer.Ordinal);

        // First non-empty name per test id among the records themselves, so every hop of one test
        // carries the same label even without a tests file. Any other record's name before a raw marker's:
        // the store names its markers by the test id (DefaultTrackingDiagramOverride), and a run's first
        // record is usually one, so a projected store came back with every scenario named after its id.
        var namesFromRecords = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var record in ordered.Where(r => !r.IsRawMarker).Concat(ordered.Where(r => r.IsRawMarker)))
        {
            if (!string.IsNullOrWhiteSpace(record.TestName) && record.TestName != TestIdentityScope.UnknownTestName
                && !namesFromRecords.ContainsKey(record.TestId))
                namesFromRecords[record.TestId] = record.TestName;
        }

        var logs = new List<RequestResponseLog>(ordered.Count);
        // #240: one instant for every record with no time, so an untimed pair measures nothing (F18).
        var replayedAt = DateTimeOffset.UtcNow;
        foreach (var record in ordered)
        {
            var name = namesFromTests.TryGetValue(record.TestId, out var fromTests) ? fromTests
                : namesFromRecords.TryGetValue(record.TestId, out var fromRecords) ? fromRecords
                : null;
            foreach (var replayed in record.ToLogs(name))
            {
                // The step ingest decided, its window the whole evidence: marked as the flow's own so the trace join leaves it
                // alone (#240, 6.3). Never the live StepCollector's (F14).
                var log = record.IngestStep is { } step ? replayed with { OpenStep = step, OpenStepIsItsFlows = true } : replayed;
                RequestResponseLogger.LogReplayed(log, replayedAt);
                logs.Add(log);
            }
        }

        // A call is marked when either half says a test double answered it, so both carry it (#190): a mock library says
        // so when it answers, which the Jest recipe writes on the response.
        foreach (var call in logs.Where(l => !l.IsDiagramMarker).GroupBy(l => l.RequestResponseId))
        {
            if (call.Select(l => l.TestDouble).FirstOrDefault(d => d is not null) is { } testDouble)
                foreach (var half in call)
                    half.TestDouble ??= testDouble;
        }

        return logs;
    }

    /// <summary>
    /// Empties the report's <c>attachments/</c> folder so it holds exactly this run's artefacts.
    /// A file another process still holds open is skipped and reported, never thrown.
    /// </summary>
    private static int CleanAttachmentsFolder(string reportsDirectory, ReportDiagnosticsCollector diagnostics)
    {
        var attachmentsDir = Path.Combine(reportsDirectory, "attachments");
        if (!Directory.Exists(attachmentsDir))
            return 0;

        var deleted = 0;
        foreach (var file in Directory.EnumerateFiles(attachmentsDir))
        {
            try
            {
                File.Delete(file);
                deleted++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                diagnostics.Add(DiagnosticKind.AttachmentFailure, $"Could not delete stale attachment {file}: {ex.Message}");
            }
        }

        return deleted;
    }

    /// <summary>
    /// <see cref="IngestRequest.AttachmentsBase"/> made absolute against the working directory, as <c>kronikol ingest</c>
    /// makes <c>--attachments-base</c>: a library caller's relative base made every relative attachment path throw (#148
    /// F8). One this machine cannot read as a path is kept as given, and each path read against it is then handed on as
    /// it was, for the copier to say.
    /// </summary>
    private static string? AbsoluteBase(string? attachmentsBase)
    {
        if (string.IsNullOrWhiteSpace(attachmentsBase))
            return null;
        try
        {
            return Path.GetFullPath(attachmentsBase);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return attachmentsBase;
        }
    }

    /// <summary>Above this many units in one test, nesting is skipped (pairs only) to keep ingest linear.</summary>
    private const int NestingLimit = 5000;

    /// <summary>
    /// Orders a timestamp-sorted list as a call tree. A unit is a request with its response (matched by
    /// <c>requestResponseId</c>) or a lone record. Each response sits directly after its request; a call a
    /// service made while handling a request — its interval lies inside the parent's and its caller is the
    /// parent's service — sits between that request and its response; siblings keep request-time order.
    /// Responses with no earlier request and records without an id keep their place. Records are grouped
    /// by <c>testId</c> first, so nesting never crosses tests.
    /// </summary>
    internal static List<InteractionRecord> OrderAsCallTree(IReadOnlyList<InteractionRecord> ordered)
    {
        var open = new Dictionary<string, CallUnit>(StringComparer.Ordinal);
        var groups = new Dictionary<string, List<CallUnit>>(StringComparer.Ordinal);
        var groupOrder = new List<string>();
        foreach (var record in ordered)
        {
            var isResponse = string.Equals(record.Type, "Response", StringComparison.OrdinalIgnoreCase);
            if (isResponse && record.RequestResponseId is { Length: > 0 } id && open.Remove(id, out var unit))
            {
                unit.Response = record;
                continue;
            }

            var fresh = new CallUnit(record, isRequest: !isResponse);
            if (!isResponse && record.RequestResponseId is { Length: > 0 } requestId)
                open[requestId] = fresh;
            if (!groups.TryGetValue(record.TestId, out var group))
            {
                group = [];
                groups[record.TestId] = group;
                groupOrder.Add(record.TestId);
            }

            group.Add(fresh);
        }

        var result = new List<InteractionRecord>(ordered.Count);
        foreach (var testId in groupOrder)
        {
            var group = groups[testId]; // in start order: the input is timestamp-sorted
            if (group.Count <= NestingLimit)
            {
                for (var i = 0; i < group.Count; i++)
                {
                    var unit = group[i];
                    if (unit.Start is null)
                        continue;
                    // Parent: the latest-started earlier request whose interval contains this one and
                    // whose service is this unit's caller — the innermost call that can have caused it.
                    // Markers (step bars, assertion notes) are test-level: they nest under the user
                    // action in flight at their timestamp (never inside a backend call, which would
                    // bury a "Then …" bar in the middle of a query), else they stay top level, placed by
                    // time among the roots. An action that ends as the marker's instant comes, up to the millisecond
                    // rounding can write it past that (#240, F29), is over: it was the next step's bar, drawn as a part of it,
                    // that a call made beside the action came after. Markers themselves never parent anything.
                    for (var j = i - 1; j >= 0; j--)
                    {
                        var candidate = group[j];
                        if (!candidate.IsRequest || candidate.IsMarker || candidate.Start is null || candidate.End is null)
                            continue;
                        if (unit.IsMarker && (!candidate.Request.IsUserAction || candidate.End <= unit.Start.Value.AddTicks(TimeSpan.TicksPerMillisecond)))
                            continue;
                        if (candidate.Start <= unit.Start && candidate.End >= unit.End
                            && (unit.IsMarker || string.Equals(candidate.Request.ServiceName, unit.Request.CallerName, StringComparison.Ordinal)))
                        {
                            unit.Parent = candidate;
                            candidate.Children.Add(unit);
                            break;
                        }
                    }
                }
            }

            foreach (var root in group)
            {
                if (root.Parent is null)
                    Emit(root, result);
            }
        }

        return result;

        static void Emit(CallUnit unit, List<InteractionRecord> into)
        {
            into.Add(unit.Request);
            foreach (var child in unit.Children)
                Emit(child, into);
            if (unit.Response is not null)
                into.Add(unit.Response);
        }
    }

    private sealed class CallUnit(InteractionRecord request, bool isRequest)
    {
        public InteractionRecord Request { get; } = request;
        public bool IsRequest { get; } = isRequest;
        public InteractionRecord? Response { get; set; }
        public bool IsMarker => Request.IsMarker;
        public DateTimeOffset? Start => Request.Timestamp;
        // A lone record with a duration (a user action) owns that interval; a paired call ends at its
        // response; anything else is instantaneous.
        public DateTimeOffset? End => Response?.Timestamp
            ?? (Request.DurationMs is { } ms && Request.Timestamp is { } start ? IngestTime.EndOf(start, ms) : Request.Timestamp);
        public CallUnit? Parent { get; set; }
        public List<CallUnit> Children { get; } = [];
    }
}
