using System.Globalization;
using System.Text;
using Kronikol.InternalFlow;
using Kronikol.Tracking;

namespace Kronikol.Reports;

/// <summary>
/// Generates a standalone HTML diagnostic report containing tracking health information,
/// warnings, and statistics from the test run.
/// </summary>
public static class DiagnosticReportGenerator
{
    /// <summary>The page's file name, beside the run's other reports.</summary>
    internal const string FileName = "DiagnosticReport.html";

    public static void Generate(
        RequestResponseLog[] logs,
        Feature[] features,
        ReportConfigurationOptions options) =>
        Generate(logs, features, options, suppliedSpans: null);

    /// <summary>
    /// <see cref="Generate(RequestResponseLog[], Feature[], ReportConfigurationOptions)"/> for a report whose spans an
    /// ingest was handed: <paramref name="suppliedSpans"/> is how many, said in place of this process's span store.
    /// </summary>
    internal static void Generate(
        RequestResponseLog[] logs,
        Feature[] features,
        ReportConfigurationOptions options,
        int? suppliedSpans)
    {
        var html = BuildHtml(logs, features, options, suppliedSpans);
        // The run's own directory while a run is writing, else the one the options name. Until 4.5.1 this was
        // BaseDirectory joined with ReportsFolderPath, which put the page one folder above a run's other files
        // when the folder was blank, and threw when it was null.
        var directory = ReportGenerator.ReportsDirectoryFor(options);
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, FileName);
        File.WriteAllText(path, html);
        RunFileCollector.Record(path);
    }

    internal static string BuildHtml(
        RequestResponseLog[] logs,
        Feature[] features,
        ReportConfigurationOptions options,
        int? suppliedSpans = null,
        IReadOnlyList<ITrackingComponent>? components = null)
    {
        var sb = new StringBuilder();
        sb.AppendLine("<!DOCTYPE html><html><head><meta charset=\"utf-8\"/>");
        sb.AppendLine("<title>Kronikol Diagnostic Report</title>");
        sb.AppendLine("<style>body{font-family:system-ui,sans-serif;margin:2em;color:#333}table{border-collapse:collapse;margin:1em 0}th,td{border:1px solid #ddd;padding:6px 12px;text-align:left}th{background:#f5f5f5}h2{margin-top:1.5em;border-bottom:1px solid #ddd;padding-bottom:4px}.warn{color:#b45309}.info{color:#1d4ed8}</style>");
        sb.AppendLine("</head><body>");
        sb.AppendLine("<h1>Kronikol — Diagnostic Report</h1>");

        // Configuration dump
        sb.AppendLine("<h2>Configuration</h2><table>");
        AppendRow(sb, "InternalFlowTracking", options.InternalFlowTracking);
        AppendRow(sb, "InternalFlowSpanGranularity", options.InternalFlowSpanGranularity);
        AppendRow(sb, "InternalFlowActivitySources", options.InternalFlowActivitySources is { Length: > 0 } ? string.Join(", ", options.InternalFlowActivitySources) : "<not configured>");
        AppendRow(sb, "InternalFlowDiagramStyle", options.InternalFlowDiagramStyle);
        AppendRow(sb, "InternalFlowNoDataBehavior", options.InternalFlowNoDataBehavior);
        AppendRow(sb, "DiagramFormat", options.DiagramFormat);
        AppendRow(sb, "PlantUmlRendering", options.PlantUmlRendering);
        AppendRow(sb, "GenerateComponentDiagram", options.GenerateComponentDiagram);
        sb.AppendLine("</table>");

        // Log summary
        var summary = LogSummary.Of(logs, features);
        var entries = summary.Entries;
        sb.AppendLine("<h2>Request/Response Log Summary</h2>");
        sb.AppendLine($"<p>{entries.Length} total log entries across {summary.TestIds} distinct test ID(s).</p>");
        if (summary.MarkerCount > 0)
            sb.AppendLine($"<p>{Escape(NotCounted(summary))}</p>");

        // Entries per service
        var byService = entries.GroupBy(l => l.ServiceName).OrderByDescending(g => g.Count()).ToArray();
        if (byService.Length > 0)
        {
            sb.AppendLine("<h3>Entries per Service</h3><table><tr><th>Service</th><th>Count</th></tr>");
            foreach (var g in byService)
                sb.AppendLine($"<tr><td>{Escape(g.Key)}</td><td>{g.Count()}</td></tr>");
            sb.AppendLine("</table>");
        }

        // Entries per test
        var byTest = entries.GroupBy(l => l.TestId).OrderByDescending(g => g.Count()).ToArray();
        if (byTest.Length > 0)
        {
            sb.AppendLine("<h3>Entries per Test (top 50)</h3><table><tr><th>Test Name</th><th>Test ID</th><th>Count</th></tr>");
            foreach (var g in byTest.Take(50))
                sb.AppendLine($"<tr><td>{Escape(g.First().TestName)}</td><td>{Escape(IdOrNone(g.Key))}</td><td>{g.Count()}</td></tr>");
            sb.AppendLine("</table>");
        }

        // Unknown entries breakdown
        var unknownLogs = entries.Where(l => l.TestId == TestIdentityScope.UnknownTestId).ToArray();
        if (unknownLogs.Length > 0)
        {
            var byServiceMethod = unknownLogs
                .GroupBy(l => (l.ServiceName, Method: l.Method.Value?.ToString() ?? "?"))
                .OrderByDescending(g => g.Count())
                .ToArray();
            sb.AppendLine($"<h3 class=\"warn\">⚠ Unknown Entries Breakdown ({unknownLogs.Length} entries)</h3>");
            sb.AppendLine("<p>These log entries have test ID \"unknown\" — typically from background threads without test correlation.</p>");
            sb.AppendLine("<table><tr><th>Service</th><th>Method</th><th>Count</th><th>First Seen (UTC)</th><th>Last Seen (UTC)</th></tr>");
            foreach (var g in byServiceMethod.Take(50))
            {
                var timestamps = g.Where(l => l.Timestamp.HasValue).Select(l => l.Timestamp!.Value).ToArray();
                // UTC, and said so in the column heading: these are compared against instants from other
                // machines, and an unconverted local reading with no label cannot be compared with anything.
                var first = timestamps.Length > 0 ? timestamps.Min().ToUniversalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) : "?";
                var last = timestamps.Length > 0 ? timestamps.Max().ToUniversalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) : "?";
                sb.AppendLine($"<tr><td>{Escape(g.Key.ServiceName)}</td><td>{Escape(g.Key.Method)}</td><td>{g.Count()}</td><td>{first}</td><td>{last}</td></tr>");
            }
            sb.AppendLine("</table>");
        }

        // Unpaired requests
        var unpaired = summary.Unpaired;
        if (unpaired.Length > 0)
        {
            sb.AppendLine($"<h3 class=\"warn\">⚠ {unpaired.Length} Unpaired Request(s)</h3><table><tr><th>Test</th><th>Service</th><th>Method</th><th>URI</th></tr>");
            foreach (var r in unpaired.Take(50))
                sb.AppendLine($"<tr><td>{Escape(r.TestName)}</td><td>{Escape(r.ServiceName)}</td><td>{r.Method.Value}</td><td>{Escape(RecordedUri.Visible(r.Uri.ToString()))}</td></tr>");
            sb.AppendLine("</table>");
        }

        // Orphaned test IDs
        if (features.Length > 0)
        {
            var orphaned = summary.Orphans;
            if (orphaned.Length > 0)
            {
                sb.AppendLine($"<h3 class=\"warn\">⚠ {orphaned.Length} Orphaned Test ID(s)</h3>");
                sb.AppendLine("<p>These test IDs appear in logs but don't match any feature scenario:</p><ul>");
                foreach (var (id, name) in orphaned.Take(50))
                    sb.AppendLine($"<li>{Escape(name is null ? $"{IdOrNone(id)} (diagram markers only)" : $"{(string.IsNullOrWhiteSpace(name) ? "?" : name)} ({IdOrNone(id)})")}</li>");
                sb.AppendLine("</ul>");
            }

            var testsWithNoDiagrams = summary.WithoutEntries;
            if (testsWithNoDiagrams.Length > 0)
            {
                sb.AppendLine($"<h3 class=\"warn\">⚠ {testsWithNoDiagrams.Length} Scenario(s) with No Log Entries</h3><ul>");
                foreach (var s in testsWithNoDiagrams.Take(50))
                    sb.AppendLine($"<li>{Escape(s.DisplayName)}</li>");
                sb.AppendLine("</ul>");
            }
        }

        // Activity span summary
        if (suppliedSpans is { } supplied)
            sb.AppendLine($"<h2>Activity Spans</h2><p>{supplied} span(s) supplied to the ingest.</p>");
        else
            sb.AppendLine($"<h2>Activity Spans</h2><p>{InternalFlowSpanStore.GetSpans().Length} total span(s) in InternalFlowSpanStore.</p>");

        var sources = ActivitySourceDiscovery.GetDiscoveredSources();
        if (sources.Count > 0)
        {
            var tracked = options.InternalFlowActivitySources?.ToHashSet(StringComparer.OrdinalIgnoreCase) ?? [];
            sb.AppendLine("<h3>Discovered Activity Sources</h3><table><tr><th>Source</th><th>Spans</th><th>Status</th></tr>");
            foreach (var (name, count) in sources.OrderByDescending(s => s.Value))
            {
                var isTracked = tracked.Count == 0 || tracked.Contains(name);
                var wellKnown = InternalFlowSpanCollector.IsWellKnown(name);
                var status = isTracked ? "<span class=\"info\">✓ tracked</span>" : wellKnown ? "well-known (auto)" : "not tracked";
                sb.AppendLine($"<tr><td>{Escape(name)}</td><td>{count}</td><td>{status}</td></tr>");
            }
            sb.AppendLine("</table>");
        }

        // Tracking components — grouped by ComponentName; the registry's unless a caller gives its own (the tests: the
        // registry is the process's, and a test elsewhere registers into it at any moment)
        var allComponents = TrackerReview.Made(components ?? TrackingComponentRegistry.GetRegisteredComponents());
        var review = TrackerReview.Of(allComponents, features, logs);
        if (allComponents.Length > 0 || review.FoundAnything)
            sb.AppendLine("<h2>Tracking Components</h2>");
        if (allComponents.Length > 0)
        {
            var groups = allComponents
                .GroupBy(c => c.ComponentName)
                .OrderByDescending(g => g.Sum(c => c.InvocationCount))
                .ToArray();

            sb.AppendLine("<table><tr><th>Component</th><th>Instances</th><th>Total Invocations</th><th>Active</th><th>HttpContextAccessor</th></tr>");
            foreach (var g in groups)
            {
                var instances = g.ToArray();
                var totalInvocations = instances.Sum(c => c.InvocationCount);
                var activeCount = instances.Count(c => c.WasInvoked);
                var totalCount = instances.Length;
                var activeLabel = activeCount == totalCount
                    ? $"<span class=\"info\">{activeCount} of {totalCount}</span>"
                    : $"{activeCount} of {totalCount}";

                var accessorStatus = AccessorCell(instances, leftCallsOut: review.Unread.Any(l => l.Tracker == g.Key));

                // A caller's clients are named, however few: two counts that differ are the only sign of a request answered in front.
                var clients = review.Clients.Where(c => c.Tracker == g.Key).ToArray();
                if (totalCount == 1 && clients.Length == 0)
                {
                    sb.AppendLine($"<tr><td>{Escape(g.Key)}</td><td>1</td><td>{totalInvocations}</td><td>{activeLabel}</td><td>{accessorStatus}</td></tr>");
                    continue;
                }

                sb.AppendLine($"<tr><td><details><summary>{Escape(g.Key)} ({totalCount} {(totalCount == 1 ? "instance" : "instances")})</summary><table>");
                if (clients.Length > 0)
                {
                    sb.AppendLine("<tr><th>HTTP client</th><th>Built</th><th>Requests sent</th><th>Seen by Kronikol</th></tr>");
                    foreach (var c in clients)
                    {
                        // One name twice is one client in two hosts, with other handlers in front of Kronikol's.
                        var told = clients.Count(other => other.Label == c.Label) == 1 ? c.Label : $"{c.Label}, {(c.InFront.Count == 0 ? "nothing in front" : "behind " + TrackerReview.Names(c.InFront))}";
                        sb.AppendLine($"<tr><td>{Escape(told)}</td><td>{c.Built}</td><td>{c.Sent}</td><td>{c.Seen}</td></tr>");
                    }
                    var byHand = instances.Where(c => c is TestTrackingMessageHandler { Entrance: null }).ToArray();
                    if (byHand.Length > 0)
                        sb.AppendLine($"<tr><td>made by hand</td><td>{byHand.Length}</td><td>—</td><td>{byHand.Sum(c => c.InvocationCount)}</td></tr>");
                }
                else
                {
                    sb.AppendLine("<tr><th>#</th><th>Invocations</th><th>HttpContextAccessor</th></tr>");
                    for (var i = 0; i < Math.Min(instances.Length, 50); i++)
                        sb.AppendLine($"<tr><td>{i + 1}</td><td>{instances[i].InvocationCount}</td><td>{(instances[i].HasHttpContextAccessor ? "✓" : "—")}</td></tr>");
                    if (instances.Length > 50)
                        sb.AppendLine($"<tr><td colspan=\"3\">and {instances.Length - 50} more</td></tr>");
                }
                sb.AppendLine("</table></details></td>");
                sb.AppendLine($"<td>{totalCount}</td><td>{totalInvocations}</td><td>{activeLabel}</td><td>{accessorStatus}</td></tr>");
            }
            sb.AppendLine("</table>");
        }
        AppendReview(sb, review);

        // Unmatched HTTP client names
        var unmatchedNames = UnmatchedClientNameRegistry.GetRecordedNames();
        if (unmatchedNames.Count > 0)
        {
            sb.AppendLine("<h2 class=\"warn\">⚠ Unmatched HTTP Client Names</h2>");
            sb.AppendLine("<p>These <code>clientName</code> values were passed to <code>TestTrackingMessageHandler</code> but did not match any key in <code>ClientNamesToServiceNames</code>, and <code>PortsToServiceNames</code> does not name their port either, so their calls are drawn under a host and port (<code>localhost:{port}</code> for this machine).</p>");
            sb.AppendLine("<table><tr><th>Client Name</th><th>Requests</th></tr>");
            foreach (var (clientName, requestCount) in unmatchedNames)
                sb.AppendLine($"<tr><td>{Escape(clientName)}</td><td>{requestCount}</td></tr>");
            sb.AppendLine("</table>");
            sb.AppendLine("<p><b>Fix:</b> Add the exact client name to <code>ClientNamesToServiceNames</code>. For typed HttpClients registered via <code>services.AddHttpClient&lt;TClient&gt;()</code>, the client name is the <b>full type name</b> (e.g. <code>\"TenantHierarchyHttpClient\"</code>).</p>");
        }

        // Assertion value resolution diagnostics
        var diagLog = Track.DiagnosticLog;
        if (diagLog.Count > 0)
        {
            sb.AppendLine("<h2>Assertion Value Resolution</h2>");
            sb.AppendLine($"<p>{diagLog.Count} fallback(s) recorded during closure value resolution.</p>");
            sb.AppendLine("<table><tr><th>#</th><th>Details</th></tr>");
            var i = 0;
            foreach (var entry in diagLog)
            {
                i++;
                sb.AppendLine($"<tr><td>{i}</td><td>{Escape(entry)}</td></tr>");
            }
            sb.AppendLine("</table>");
        }

        sb.AppendLine("</body></html>");
        return sb.ToString();
    }

    /// <summary>
    /// What the page's counts leave out, and how many. Said, as a suite whose steps are tracked and whose clients are not has these and
    /// nothing else, and as the counts held them until #137.
    /// </summary>
    private static string NotCounted(LogSummary summary) =>
        $"Not counted: {summary.MarkerCount} diagram marker{(summary.MarkerCount == 1 ? "" : "s")} "
        + $"({string.Join(", ", summary.Markers.Select(m => LogSummary.Describe(m.Kind, m.Count)))}). They are logged to draw the diagrams and are not calls.";

    /// <summary>The id, or words for an empty one: a suite's own test-info fetcher can answer with one, and a capture's record can have none.</summary>
    private static string IdOrNone(string? testId) => string.IsNullOrEmpty(testId) ? "no test id" : testId;

    private static void AppendRow(StringBuilder sb, string key, object? value)
    {
        sb.AppendLine($"<tr><td><code>{Escape(key)}</code></td><td>{Escape(value?.ToString() ?? "<null>")}</td></tr>");
    }

    /// <summary>
    /// The HttpContextAccessor cell of a component group: how many of its instances hold one, <c>N of M</c>. It is a plain count,
    /// since a tracker without one is normal in a test's own client and wherever the host's scope names the scenario. It warns
    /// only when <paramref name="leftCallsOut"/>: the group left calls out of a scenario because it could not read the request
    /// being served. <c>—</c> is for a component whose type says nothing of an accessor.
    /// </summary>
    internal static string AccessorCell(IReadOnlyCollection<ITrackingComponent> instances, bool leftCallsOut = false)
    {
        if (!instances.Any(TrackerReview.TakesAnAccessor))
            return "—";
        var count = $"{instances.Count(c => c.HasHttpContextAccessor)} of {instances.Count}";
        return leftCallsOut ? $"<span class=\"warn\">⚠ {count}</span>" : count;
    }

    /// <summary>What scenarios lost, each a warning, then what is only a fact: the contexts and the trackers nothing Kronikol records went through.</summary>
    private static void AppendReview(StringBuilder sb, TrackerReview review)
    {
        AppendList(sb, "⚠ HTTP Clients Whose Requests Never Reached Kronikol's Handler",
            "Scenarios sent requests through these, a handler in front of Kronikol's answered them, and no record of the run holds them, so no diagram shows them. " +
            "If that handler is a stub, make it the client's primary handler (<code>ConfigurePrimaryHttpMessageHandler</code>), which stands behind Kronikol's, " +
            "or, where a filter adds it, register that filter before <code>TrackDependenciesForDiagrams</code>. " +
            "If it is the application's own, such as a cache, a fallback or a check that refuses a request, nothing was sent and no diagram lacks it. " +
            "<code>ExcludedHosts</code> silences this for the hosts it names, whose calls are then never recorded.",
            review.BypassedClients.Select(c => $"{c.Label}, in {c.Tracker}: {c.Sent} sent, none seen; {c.AtLeast(c.Missing)} missing from {ScenariosOf(c.Scenarios)}. In front of Kronikol's handler: {TrackerReview.InFrontOf([c])}"));

        AppendList(sb, "⚠ EF Core Interceptors on Options Their Context Does Not Read",
            "Scenarios ran commands on these contexts without Kronikol's interceptor. It was added to the options of the context's own type, which none of its constructors takes: it is built with another type's. " +
            "Add <code>WithSqlTestTracking</code> where those are made.",
            review.MisplacedInterceptors.Select(m => $"{Commands(m.Commands)}. On options it does not read: {TrackerReview.Names(m.Interceptors)}"));

        AppendList(sb, "⚠ Calls Left Out by a Tracker That Could Not Read the Request",
            "The request being served names the scenario, and these trackers could not read it, so their calls are in none. " +
            "Set <code>HttpContextAccessor = new HttpContextAccessor()</code> on the tracker's options (any instance reads the request being served, " +
            "where the host registers one), or call <code>AddTestTrackingContextPropagation()</code> in the host." + WhatElseTheyTake(review.Unread.Select(l => l.Tracker)),
            review.Unread.Select(l => $"{l.Tracker}, {(l.HeldAnAccessor ? "whose accessor sees no request there" : "which holds no accessor")}, in {ScenariosOf(l.Scenarios)}"));

        AppendList(sb, "Calls Left Out While a Host Was Starting",
            "A host was built while these scenarios' requests were served, as one that is reached through another is at the first call. What it does as it starts is made in the middle of that request and is no scenario's, " +
            "and nothing here tells that from a call the scenario made. If its diagram lacks one, set <code>HttpContextAccessor = new HttpContextAccessor()</code> on the tracker's options.",
            review.UnreadAsAHostStarted.Select(l => $"{l.Tracker}, in {ScenariosOf(l.Scenarios)}").Distinct());

        AppendList(sb, "Trackers That Found No Scenario for Any Call",
            "Calls went through these, and nothing named the scenario of any, so no diagram shows them. That is right for start-up work, and for data a fixture seeds. " +
            "If scenarios made them, the tracker has to read the request being served: set <code>HttpContextAccessor = new HttpContextAccessor()</code> on its options, " +
            "and see that the host registers an accessor (<code>services.AddHttpContextAccessor()</code>), as <code>TrackDependenciesForDiagrams</code> does." + WhatElseTheyTake(review.FoundNoScenario),
            review.FoundNoScenario);

        var untracked = review.Untracked.Except(review.MisplacedInterceptors.Select(m => m.Commands)).ToArray();
        AppendList(sb, "EF Core Commands Without Kronikol's Interceptor",
            "The application ran these on a context whose options hold no Kronikol interceptor. That is right for a context the suite leaves out, or tracks beneath EF Core, as the SqlClient and Npgsql trackers do." +
            (untracked.Any(u => u.Options != u.Context) ? " A context built with another type's options reads nothing added to its own: add <code>WithSqlTestTracking</code> where those are built." : ""),
            untracked.Select(Commands));

        AppendTrackersThatSawNoCall(sb, review);
    }

    /// <summary>Most trackers take an accessor on their options. What the two that do not take, where one of them is among <paramref name="trackers"/>.</summary>
    private static string WhatElseTheyTake(IEnumerable<string> trackers) => string.Concat(trackers.Select(t => t.Split(' ')[0]).Distinct().Select(kind => kind switch
    {
        "MessageTracker" => " A <code>MessageTracker</code> takes it as its second argument, <code>new MessageTracker(options, new HttpContextAccessor())</code>, and reads it only with <code>UseHttpContextCorrelation = true</code> on its options.",
        "RequestResponseLogger.LogPair" => " <code>RequestResponseLogger.LogPair</code> takes no accessor: pass it <code>testInfoFetcher: TestInfoResolver.CreateHttpFallbackFetcher(new HttpContextAccessor(), CurrentTestInfo.Fetcher)</code>.",
        _ => ""
    }));

    private static void AppendTrackersThatSawNoCall(StringBuilder sb, TrackerReview review)
    {
        var clients = review.QuietClients.ToArray();
        string Of(TrackerReview.Client c, int requests, string what) => $"{c.Tracker}: the HTTP client {c.Label} was sent {requests} {what}";
        var unused = clients.Where(c => c.Sent == 0).GroupBy(c => c.Tracker)
            .Select(g => $"{g.Key}: HTTP clients built and sent no request: {TrackerReview.Names(g.Select(c => c.Label), 50)}");
        var synchronous = clients.Where(c => c.Synchronous > 0)
            .Select(c => Of(c, c.Synchronous, "synchronous request(s), which Kronikol does not record"));
        var answered = clients.Where(c => c.AnsweredInFront > 0)
            .Select(c => Of(c, c.AnsweredInFront, c.ByTheApplication
                ? $"request(s) that a handler of the application's, or of a library it uses, answered ({TrackerReview.InFrontOf([c])}): a cache, a fallback, a check, or a fake one of them ships"
                : $"request(s) that a handler in front of Kronikol's answered ({TrackerReview.InFrontOf([c])}): " + string.Join(", ",
                ((string?[])[c.Recorded > 0 ? $"{c.AtLeast(c.Recorded)} recorded meanwhile under its path" : null, c.AnsweredInFront > c.Recorded && !c.More ? $"{c.AnsweredInFront - c.Recorded} no scenario would show" : null]).OfType<string>())));
        var failed = clients.Where(c => c.FailedInFront > 0)
            .Select(c => Of(c, c.FailedInFront, $"request(s) that failed in front of Kronikol's handler ({TrackerReview.InFrontOf([c])}), and so went nowhere"));
        var others = review.QuietTrackers
            .Select(q => q.Tracker + (q.Synchronous > 0 ? $": {q.Synchronous} synchronous request(s), which Kronikol does not record" : ""));

        if (AppendList(sb, "Trackers That Saw No Call",
                "Nothing Kronikol records went through these. That is what a client, a database or a publisher looks like when no scenario uses it, and then nothing is wrong.",
                unused.Concat(synchronous).Concat(answered).Concat(failed).Concat(others)))
            AppendHints(sb, review.QuietTrackers.Select(q => q.Tracker).Concat(clients.Select(c => c.Tracker)));
    }

    /// <summary>A heading, a sentence of HTML and a list of plain texts. A heading that begins with ⚠ is painted as a warning. Nothing for an empty list.</summary>
    private static bool AppendList(StringBuilder sb, string heading, string html, IEnumerable<string> items)
    {
        var all = items.ToArray();
        if (all.Length == 0)
            return false;

        sb.AppendLine($"<h3{(heading[0] == '⚠' ? " class=\"warn\"" : "")}>{Escape(heading)}</h3>");
        sb.AppendLine($"<p>{html}</p><ul>");
        foreach (var item in all)
            sb.AppendLine($"<li>{Escape(item)}</li>");
        sb.AppendLine("</ul>");
        return true;
    }

    private static string ScenariosOf(IReadOnlyList<(string Id, string Name)> scenarios) =>
        $"{scenarios.Count} scenario(s): {TrackerReview.Names(scenarios.Select(s => s.Name), 20)}";

    private static string Commands(UntrackedCalls.Entry commands) =>
        $"{TrackerReview.ContextOf(commands)}: {commands.Count} command(s), " + (commands.InScenarios == 0 ? "none in a scenario"
            : $"{(commands.InScenarios == commands.Count ? "" : $"{commands.InScenarios} of them ")}in {ScenariosOf(commands.Scenarios)}");

    // Where to look when a diagram lacks what one of these trackers should have recorded: for the kinds listed, and no other.
    private static void AppendHints(StringBuilder sb, IEnumerable<string> trackers)
    {
        sb.AppendLine("<p>If a diagram lacks calls that one of these should have recorded, they went another way:</p><ul>");
        var kinds = trackers.Select(t => t.Split(' ')[0]).Distinct().ToArray();
        var others = string.Join(", ", kinds.Except(["SqlTrackingInterceptor", "TestTrackingMessageHandler", "RedisTracker"]));
        foreach (var hint in kinds.Select(kind => kind switch
                 {
                     "SqlTrackingInterceptor" => "<b>EF Core:</b> The interceptor was added to <code>DbContextOptions&lt;TDerived&gt;</code> but the DbContext constructor accepts <code>DbContextOptions&lt;TBase&gt;</code> (e.g. Duende IdentityServer's ConfigurationDbContext). Fix: add <code>WithSqlTestTracking(sp)</code> inside the <code>ResolveDbContextOptions</code> implementation that runs at resolution time. <b>Note:</b> <code>PostConfigure</code> does not work with Duende IdentityServer because it registers store options as a direct singleton, not via <code>IOptions&lt;T&gt;</code>.",
                     "TestTrackingMessageHandler" => "<b>HTTP:</b> The service sends through a client Kronikol's handler is not on, such as one made with <code>new HttpClient()</code>.",
                     "RedisTracker" => "<b>Redis:</b> An untracked IDatabase instance is being used instead of the tracked one.",
                     _ => $"<b>{Escape(others)}:</b> The application uses another instance than the one the tracker is on."
                 }).Distinct())
            sb.AppendLine($"<li>{hint}</li>");
        sb.AppendLine("</ul>");
    }

    private static string Escape(string s) => System.Net.WebUtility.HtmlEncode(s);
}
