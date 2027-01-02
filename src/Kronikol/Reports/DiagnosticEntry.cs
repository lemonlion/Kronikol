using System.Diagnostics.CodeAnalysis;

namespace Kronikol.Reports;

/// <summary>
/// What a <see cref="DiagnosticEntry"/> is about. New kinds are appended, never renumbered: hosts
/// surface them by name (the sidekick dashboard, <c>kronikol ingest</c>'s output, CI summaries).
/// </summary>
public enum DiagnosticKind
{
    /// <summary>A diagram could not be produced or rendered; the scenario shows a placeholder note instead.</summary>
    RenderFailure,

    /// <summary>One report output (an HTML file, a data file, the component diagram) failed; the others were still written.</summary>
    OutputFailure,

    /// <summary>A capture line could not be parsed and was skipped (<see cref="Kronikol.Ingestion.IngestRequest.StrictParsing"/> turns this back into a throw).</summary>
    MalformedLine,

    /// <summary>Step or assertion labels that still do not start with a capital letter after <see cref="StepText"/> ran.</summary>
    StepsNotStartingWithCapital,

    /// <summary>
    /// Interactions that could not be attributed to a scenario, or that were made for a scenario and are missing from it. An
    /// ingest's entry says how many of its records were made during tests, and how many of those more than one test claimed.
    /// </summary>
    UnattributedInteractions,

    /// <summary>
    /// Unattributed interactions that <see cref="Kronikol.Ingestion.IngestRequest.DropUnattributed"/> or
    /// <see cref="Kronikol.Ingestion.IngestRequest.DropUnattributedWhen"/> discarded, and how many of them were made during
    /// tests, so may be the tests' own.
    /// </summary>
    DroppedUnattributed,

    /// <summary>
    /// A capture referenced an attachment that could not be found or copied, or whose path is not usable on this machine,
    /// or whose file changed after it was attached; or <c>kronikol ingest --clean-attachments</c> could not delete a file,
    /// or deleted files on a pass that wrote no report. The attachments a report does not hold are said in one entry per
    /// report, which leads with the count and names the first few paths (#148).
    /// </summary>
    AttachmentFailure,

    /// <summary>Anything a host wants to surface that has no dedicated kind yet.</summary>
    Other,

    /// <summary>Feature, rule or scenario titles that still start with a lower-case letter after <see cref="StepText.ApplyToTitles"/> ran (or with <see cref="ReportConfigurationOptions.CapitaliseTitles"/> off).</summary>
    TitlesNotStartingWithCapital,

    /// <summary>
    /// Interactions whose request happened before the run began or after it ended and that
    /// <see cref="Kronikol.Ingestion.IngestRequest.DropOutsideRunWindow"/> discarded, which no window the host declared
    /// explains: what <see cref="Kronikol.Ingestion.IngestRequest.SetupWindow"/> kept and what
    /// <see cref="Kronikol.Ingestion.IngestRequest.OtherRunWindows"/> left to other runs are not in it. The entry gives
    /// the figures first, then how many name a test of this run's tests file, then the window.
    /// </summary>
    DroppedOutsideRunWindow,

    /// <summary>
    /// A capture component — a tap, a sink — lost or skipped data (an oversize payload streamed past, a decoder reset or
    /// give-up, dropped segments), or a tap could not carry what it was given (a forward or a connect to the real server
    /// that failed, an accept that failed), or closed a connection whose caller or peer stalled past a time limit.
    /// Hosts hand these in through <see cref="Kronikol.Ingestion.IngestRequest.HostDiagnostics"/> so a dead tap is a
    /// line in the report, not only in a log.
    /// </summary>
    CaptureDegraded,

    /// <summary>
    /// A step delimiter in the log stream did not match the step it should have opened, as with a bar a hook
    /// drew, so the interactions up to the next delimiter that does match carry no <c>stepPath</c>. Work on a
    /// background thread does not cause this: a record that enqueues late changes no delimiter. Only a scenario
    /// read against its bars can record it: an ingest's, one built by hand, or one an adapter could only pair by
    /// position, as a step paired by the frame it opened names its own calls.
    /// </summary>
    StepAttributionMismatch,

    /// <summary>
    /// Scenarios that started but never reported an end were given
    /// <see cref="Kronikol.Ingestion.IngestRequest.ResultWhenUnknown"/> instead of a real verdict — by
    /// default <see cref="ExecutionResult.Passed"/>, so <b>a test whose process died mid-run renders as
    /// passed</b>. Nothing else in the report distinguishes that from a genuine pass, which is why it is
    /// recorded here: a reader can see the default was applied, and to how many.
    /// </summary>
    ResultDefaulted,

    /// <summary>
    /// Cross-run history was not read or not written for this run: no ledger could be found, the file
    /// declares a newer format, it stayed locked past the retry budget, or a companion file beside it
    /// could not be read. The message names what to do. The run's <c>History.run.json</c> fragment is
    /// still written wherever it can be, so nothing is lost for a later <c>kronikol history record</c>.
    /// </summary>
    HistoryUnavailable,

    /// <summary>
    /// The run lacks more than <see cref="ReportConfigurationOptions.HistoryPartialThreshold"/> of the
    /// previous run's scenarios — a filtered run, a crashed half — and was recorded as partial: nothing
    /// is reported absent, and its durations and calls are not what the next full run is compared
    /// against. Its passes and failures are read like any other run's.
    /// </summary>
    HistoryPartialRun,

    /// <summary>Lines of the history ledger could not be parsed and were skipped; <c>kronikol history verify</c> says which.</summary>
    HistoryLedgerDamaged,

    /// <summary>
    /// Interactions captured under a scenario's identity after that scenario had ended: the test host's
    /// background work (a hosted service, a timer, a message consumer) still running with the identity
    /// the test's execution context handed it. Re-attributed to no scenario by
    /// <see cref="BackgroundAttribution"/> and listed in the report's background section; one entry per
    /// scenario, saying how many.
    /// </summary>
    BackgroundCalls,

    /// <summary>
    /// A consumer templating rule (<see cref="ReportConfigurationOptions.HistoryShapeTemplates"/>) did not
    /// compile, or timed out on some text, and was skipped. The run and its history are unaffected
    /// otherwise; calls the rule was meant to template keep their variable part, so the scenarios making
    /// them may read <c>behaviour-changed</c> until the rule is fixed.
    /// </summary>
    HistoryShapeTemplate,

    /// <summary>
    /// The previous run's files could not be moved to <c>runs/&lt;run&gt;/</c> before this run wrote — a
    /// report a reader holds open, a read-only file, a <c>runs</c> that is not a directory — or a retained
    /// run past <see cref="ReportConfigurationOptions.KeepRuns"/> could not be removed. The message names
    /// the file. The run itself is unaffected: it overwrites the previous run's files exactly as it did
    /// before retained runs existed, and anything already staged was moved back.
    /// </summary>
    ReportRotationFailed,

    /// <summary>
    /// An option was set that the run's configuration or its CI cannot follow, and the message names the option, its value
    /// and why. Today that is a PlantUML theme (<see cref="ReportConfigurationOptions.PlantUmlTheme"/>, or
    /// <see cref="ComponentDiagram.ComponentDiagramOptions.PlantUmlTheme"/> when the component diagram is
    /// generated) under <see cref="PlantUmlRendering.BrowserJs"/> or <see cref="PlantUmlRendering.NodeJs"/>:
    /// both load the engine without its theme bundle, so every diagram is drawn unthemed. And
    /// <see cref="ReportConfigurationOptions.WriteQueryScript"/> where the reports directory is inside a C#
    /// project's folder, outside its <c>bin</c>, its <c>obj</c> and any folder whose name starts with a dot: that
    /// project would compile a <c>query.cs</c> written there, so none is. And on Azure DevOps a summary
    /// (<see cref="ReportConfigurationOptions.WriteCiSummary"/>, <see cref="ReportConfigurationOptions.WriteCiDebugSection"/>) or
    /// an upload (<see cref="ReportConfigurationOptions.PublishCiArtifacts"/>) that could only have failed the step: the
    /// agent's temp folder is not here or cannot be written, or, for the upload, the pipeline is a classic release or did not
    /// say what it is. The run is otherwise unaffected.
    /// </summary>
    OptionNotApplied,

    /// <summary>
    /// Two declarations of one party disagree at one level (<see cref="ReportConfigurationOptions.Parties"/>, or the
    /// parties file, where a name listed twice is one), and the later is used; or
    /// <see cref="ReportConfigurationOptions.ServiceId"/> differs from the id declared for the subject's row, and
    /// <c>ServiceId</c> is used (#190). Written only by a run that declares something.
    /// </summary>
    PartyDeclarationConflict,

    /// <summary>
    /// A declared party's name matches no call, but matches one when case or surrounding white space is ignored. Names
    /// match exactly, so the declaration was not applied; the message names both (#190).
    /// </summary>
    PartyNameNearMiss,

    /// <summary>
    /// <see cref="ReportConfigurationOptions.Parties"/> names parties no call of the run carries. A run of only some of the
    /// tests can cause it. The parties file's unseen names are not listed: a shared file names parties most suites never call (#190).
    /// </summary>
    DeclaredPartyNotSeen,

    /// <summary>
    /// Calls a service made while serving a request the test sent carry the test's own name as their caller: the
    /// service's trackers were left at the test's name (each tracker's <c>CallerName</c>, <c>"Caller"</c> by default),
    /// and one name cannot be two parties (#190).
    /// </summary>
    TestPartyNameInsideHost,

    /// <summary>Shards a merge joined disagree about a party's id, kind or note; the field is left out and the kind is <c>unknown</c> (#190).</summary>
    PartyDisagreement,

    /// <summary>
    /// The parties file could not be used: it does not parse, cannot be read, or declares a <c>partiesFormatVersion</c>
    /// newer than this build reads. Nothing in it was applied, and the run is otherwise unaffected (#190).
    /// </summary>
    PartiesFileUnusable,

    /// <summary>A declared party's field could not be read, such as a kind that is not one of the five, or a row with no name; that field or row was left out (#190).</summary>
    PartyDeclarationInvalid,

    /// <summary>
    /// The history ledger the run appends to weighs 50 MB or more. Every run reads it whole, and GitHub refuses a push that
    /// holds a file over 100 MiB. A run never drops a line of it by itself; the message has the command that holds it to a
    /// size (#246).
    /// </summary>
    HistoryLedgerLarge,
}

/// <summary>
/// One machine-readable diagnostic from a report generation or an ingest — the structured counterpart
/// to the human-readable strings <see cref="ReportDiagnostics.Analyse(Kronikol.Tracking.RequestResponseLog[], Feature[], bool, bool)"/> returns.
/// </summary>
/// <param name="Kind">What the entry is about.</param>
/// <param name="Message">A one-line description, safe to print.</param>
/// <param name="ScenarioId">The scenario the entry belongs to, when it is scenario-specific.</param>
public sealed record DiagnosticEntry(DiagnosticKind Kind, string Message, string? ScenarioId = null)
{
    /// <inheritdoc />
    public override string ToString() =>
        ScenarioId is null ? $"{Kind}: {Message}" : $"{Kind} [{ScenarioId}]: {Message}";
}

/// <summary>
/// Thread-safe bag of <see cref="DiagnosticEntry"/> for one report generation. Report generation runs
/// its outputs through <see cref="System.Threading.Tasks.Parallel"/> and its diagram production may be
/// parallel too, so every add is locked and <see cref="Entries"/> hands back a snapshot.
/// </summary>
public sealed class ReportDiagnosticsCollector
{
    private readonly List<DiagnosticEntry> _entries = [];

    /// <summary>Records an entry.</summary>
    public void Add(DiagnosticEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        lock (_entries)
            _entries.Add(entry);
    }

    /// <summary>Records an entry.</summary>
    public void Add(DiagnosticKind kind, string message, string? scenarioId = null) =>
        Add(new DiagnosticEntry(kind, message, scenarioId));

    /// <summary>A snapshot of everything recorded so far, in the order it was recorded.</summary>
    public IReadOnlyList<DiagnosticEntry> Entries
    {
        get
        {
            lock (_entries)
                return _entries.ToArray();
        }
    }

    /// <summary>How many entries of <paramref name="kind"/> were recorded.</summary>
    public int CountOf(DiagnosticKind kind)
    {
        lock (_entries)
            return _entries.Count(e => e.Kind == kind);
    }

    /// <summary>Copies everything from <paramref name="other"/> into this collector.</summary>
    public void AddRange(IEnumerable<DiagnosticEntry>? other)
    {
        if (other is null)
            return;
        foreach (var entry in other)
            Add(entry);
    }
}

/// <summary>
/// The ambient <see cref="ReportDiagnosticsCollector"/> for the report generation currently in flight.
/// </summary>
/// <remarks>
/// An <see cref="AsyncLocal{T}"/>, for the same reason <c>ReportGenerator</c>'s active reports directory
/// is one: it flows through <see cref="System.Threading.Tasks.Parallel.Invoke(System.Action[])"/> into the
/// output workers, so a failure recorded deep inside one of them belongs to the generation that started
/// it — even when two generations run concurrently in one process (a dashboard regenerating while a suite
/// finishes). Recording when nothing is scoped is a silent no-op, so the low-level emitters
/// (<c>DefaultDiagramsFetcher</c>, the NDJSON readers) can always call it.
/// </remarks>
public static class ReportDiagnosticsScope
{
    private static readonly AsyncLocal<ReportDiagnosticsCollector?> ActiveCollector = new();

    /// <summary>The collector for the generation in flight, or null when none was scoped.</summary>
    public static ReportDiagnosticsCollector? Current => ActiveCollector.Value;

    /// <summary>Scopes <paramref name="collector"/> until the returned handle is disposed.</summary>
    public static IDisposable Begin(ReportDiagnosticsCollector collector)
    {
        ArgumentNullException.ThrowIfNull(collector);
        var previous = ActiveCollector.Value;
        ActiveCollector.Value = collector;
        return new Scope(previous);
    }

    /// <summary>Records an entry on the current collector, if any.</summary>
    public static void Record(DiagnosticKind kind, string message, string? scenarioId = null) =>
        ActiveCollector.Value?.Add(kind, message, scenarioId);

    /// <summary>Records an exception as a <paramref name="kind"/> entry, if a collector is scoped.</summary>
    public static void Record(DiagnosticKind kind, string context, Exception exception, string? scenarioId = null) =>
        ActiveCollector.Value?.Add(kind, $"{context}: {exception.GetType().Name}: {exception.Message}", scenarioId);

    [SuppressMessage("Design", "CA1063", Justification = "Trivial scope handle.")]
    private sealed class Scope(ReportDiagnosticsCollector? previous) : IDisposable
    {
        public void Dispose() => ActiveCollector.Value = previous;
    }
}
