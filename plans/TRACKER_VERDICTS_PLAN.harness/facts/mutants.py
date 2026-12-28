"""Puts a switch at each place the change decides something, for one build, and names the facts that must catch each.
   usage: mutants.py apply <tree>       (a scratch tree: the switches are written into its source)
          mutants.py names [runner]     mutants.py runners"""
import pathlib, sys

M = 'Kronikol.Mutant.On("%s")'
T, R, X = 'src/Kronikol/Tracking/', 'src/Kronikol/Reports/', 'src/Kronikol.Extensions.'
E = X + 'EfCore.Relational/'
CORE, EF = 'core', 'EfCore.Relational'
SKIPPED = 'if (!{m} || PhaseConfiguration.ShouldTrack(_options.TrackDuringSetup, _options.TrackDuringAction)) Interlocked.Increment(ref _invocationCount);'
COUNT = 'Interlocked.Increment(ref _invocationCount);'

# (name, file, what is there, what the switch makes of it, whose facts catch it); {m} is the switch
SWITCHES = [
 # what enters a client
 ('entrance-uncounted', T+'ClientEntrance.cs', 'Interlocked.Increment(ref entrance._sent);\n            // One', 'if (!{m}) Interlocked.Increment(ref entrance._sent);\n            // One', CORE),
 ('sync-does-not-enter', T+'ClientEntrance.cs', 'Interlocked.Increment(ref entrance._sent);\n            Interlocked', 'if (!{m}) Interlocked.Increment(ref entrance._sent);\n            Interlocked', CORE),
 ('sync-entrance-untold', T+'ClientEntrance.cs', 'Interlocked.Increment(ref entrance._synchronous);', 'if (!{m}) Interlocked.Increment(ref entrance._synchronous);', CORE),
 ('failed-is-answered', T+'ClientEntrance.cs', 'if (!answered)', 'if (!answered && !{m})', CORE),
 ('nobodys-is-missing', T+'ClientEntrance.cs', 'if (Tracker.WouldShow(request) is { } scenario &&', 'if ((Tracker.WouldShow(request) ?? ({m} ? new TestIdentity("anyone", "anyone", AttributionSource.Scope) : null)) is { } scenario &&', CORE),
 ('all-are-kept', T+'ClientEntrance.cs', 'static (_, calls) => calls + 1) <= MostKept)', 'static (_, calls) => calls + 1) <= ({m} ? int.MaxValue : MostKept))', CORE),
 ('kept-by-the-client-and-not-by-scenario', T+'ClientEntrance.cs', '_answeredFor.AddOrUpdate(scenario.Id, 1,', '_answeredFor.AddOrUpdate({m} ? "all" : scenario.Id, 1,', CORE),
 ('its-count-fails-the-client', T+'ClientEntrance.cs', 'builder.Services?.GetService<IHostEnvironment>()?.ApplicationName', '{m} ? throw new InvalidOperationException() : builder.Services?.GetService<IHostEnvironment>()?.ApplicationName', CORE),
 ('more-than-kept-untold', T+'ClientEntrance.cs', 'out var calls) && calls > MostKept;', 'out var calls) && !{m} && calls > MostKept;', CORE),
 ('entrance-inner', T+'ClientEntrance.cs', 'builder.AdditionalHandlers.Insert(0, new Handler', 'builder.AdditionalHandlers.Insert({m} ? inFront.Count : 0, new Handler', CORE),
 ('front-names-logging', T+'ClientEntrance.cs', '&& handler.GetType().Namespace != "Microsoft.Extensions.Http.Logging")', '&& ({m} || handler.GetType().Namespace != "Microsoft.Extensions.Http.Logging"))', CORE),
 ('front-names-what-is-behind', T+'ClientEntrance.cs', 'else if (entrance is null &&', 'else if (({m} || entrance is null) &&', CORE),
 ('the-applications-own-is-a-stub', T+'ClientEntrance.cs', 'inFront.Count > 0 && inFront.All(', '!{m} && inFront.Count > 0 && inFront.All(', CORE),
 ('one-of-the-applications-is-enough', T+'ClientEntrance.cs', 'inFront.All(h => HostedApplication.Brought(h, application))', '({m} ? inFront.Any(h => HostedApplication.Brought(h, application)) : inFront.All(h => HostedApplication.Brought(h, application)))', CORE),
 ('the-suites-own-host-is-an-application', T+'HostedApplication.cs', '|| own().Any(', '|| !{m} && own().Any(', CORE),
 ('only-the-applications-assembly', T+'HostedApplication.cs', 'references().Where(seen.Add)', 'references().Where(r => !{m} && seen.Add(r))', CORE),
 ('a-full-name-is-no-name', T+'HostedApplication.cs', 'application = new AssemblyName(application).Name ?? application;', 'if (!{m}) application = new AssemblyName(application).Name ?? application;', CORE),
 ('any-assembly-is-the-applications', T+'HostedApplication.cs', 'if (name == sought)', 'if ({m} || name == sought)', CORE),
 ('second-tracker-is-by-hand', T+'ClientEntrance.cs', 'if (handler is TestTrackingMessageHandler tracker)\n', 'if (handler is TestTrackingMessageHandler && entrance is not null && {m}) continue;\n                if (handler is TestTrackingMessageHandler tracker)\n', CORE),
 ('client-named-by-its-tracker', T+'ClientEntrance.cs', 'new ClientEntrance(builder.Name ?? "",', 'new ClientEntrance(({m} ? tracker.ClientName : builder.Name) ?? "",', CORE),
 ('filter-twice', T+'ClientEntrance.cs', 'if (filter.ImplementationType == typeof(Filter))', 'if (!{m} && filter.ImplementationType == typeof(Filter))', CORE),
 ('filter-ahead-of-the-factorys', T+'ClientEntrance.cs', 'if (filter.ImplementationType?.Assembly !=', 'if ({m} || filter.ImplementationType?.Assembly !=', CORE),
 ('filter-last', T+'ClientEntrance.cs', 'services.Insert(at, ServiceDescriptor', 'services.Insert({m} ? services.Count : at, ServiceDescriptor', CORE),
 ('filter-by-a-key', T+'ClientEntrance.cs', 'services[i] is not { IsKeyedService: false } filter ||', 'services[i] is not { } filter || !{m} && filter.IsKeyedService ||', CORE),
 # the HTTP handler
 ('nobodys-request-is-missing', T+'TestTrackingMessageHandler.cs', 'identity is { IsAttributed: true, Id: not TestIdentityScope.UnknownTestId } ?', 'identity is { IsAttributed: true } && ({m} || identity.Value.Id != TestIdentityScope.UnknownTestId) ?', CORE),
 ('sync-uncounted', T+'TestTrackingMessageHandler.cs', 'Interlocked.Increment(ref _synchronousCount);', 'if (!{m}) Interlocked.Increment(ref _synchronousCount);', CORE),
 ('sync-is-not-seen', T+'TestTrackingMessageHandler.cs', '+ Volatile.Read(ref _synchronousCount) > 0', '+ ({m} ? 0 : Volatile.Read(ref _synchronousCount)) > 0', CORE),
 ('excluded-is-missing', T+'TestTrackingMessageHandler.cs', '{ IsAbsoluteUri: false } || IsExcluded(request.RequestUri) ||', '{ IsAbsoluteUri: false } || !{m} && IsExcluded(request.RequestUri) ||', CORE),
 ('ignored-is-missing', T+'TestTrackingMessageHandler.cs', 'IsIgnored(request.Headers))\n            return null;', '!{m} && IsIgnored(request.Headers))\n            return null;', CORE),
 ('ignored-is-left-out', T+'TestTrackingMessageHandler.cs', 'if (!IsIgnored(request.Headers) &&', 'if (({m} || !IsIgnored(request.Headers)) &&', CORE),
 ('recorded-further-out-is-left-out', T+'TestTrackingMessageHandler.cs', '&& !request.Headers.Contains(TestTrackingHttpHeaders.CurrentTestIdHeader))\n                UnreadRequests', '&& ({m} || !request.Headers.Contains(TestTrackingHttpHeaders.CurrentTestIdHeader)))\n                UnreadRequests', CORE),
 ('ignore-header-unread', T+'TestTrackingMessageHandler.cs', 'headers.Contains(TestTrackingHttpHeaders.Ignore) ||', '!{m} && headers.Contains(TestTrackingHttpHeaders.Ignore) ||', CORE),
 ('port-named-unmatched', T+'TestTrackingMessageHandler.cs', '        if (_portsToServiceNames.TryGetValue(uri.Port, out var byPort))\n', '        if ({m} && _clientName is not null && _clientNamesToServiceNames.Count > 0) UnmatchedClientNameRegistry.Record(_clientName);\n        if (_portsToServiceNames.TryGetValue(uri.Port, out var byPort))\n', CORE),
 ('nothing-is-unmatched', T+'TestTrackingMessageHandler.cs', '        if (_clientName is not null && _clientNamesToServiceNames.Count > 0)\n            Unmatched', '        if (!{m} && _clientName is not null && _clientNamesToServiceNames.Count > 0)\n            Unmatched', CORE),
 # the lost call
 ('nobodys-request-names-a-scenario', T+'UnreadRequests.cs', '&& scenario.Id != TestIdentityScope.UnknownTestId ?', '&& ({m} || scenario.Id != TestIdentityScope.UnknownTestId) ?', CORE),
 ('left-out-unnoted', T+'UnreadRequests.cs', 'resolved is not { IsAttributed: true } && !Test', '!{m} && resolved is not { IsAttributed: true } && !Test', CORE),
 ('noted-though-nobodys-background', T+'UnreadRequests.cs', 'resolved is not { IsAttributed: true } && !Test', '(!{m} || resolved is null) && resolved is not { IsAttributed: true } && !Test', CORE),
 ('noted-though-found', T+'UnreadRequests.cs', 'resolved is not { IsAttributed: true } && !Test', '({m} || resolved is not { IsAttributed: true }) && !Test', CORE),
 ('detached-is-left-out', T+'UnreadRequests.cs', '&& !TestIdentityScope.IsDetached && ServedRequest', '&& ({m} || !TestIdentityScope.IsDetached) && ServedRequest', CORE),
 ('a-request-read-is-unread', T+'UnreadRequests.cs', '&& ServedRequest.Of(given) is null &&', '&& ({m} || ServedRequest.Of(given) is null) &&', CORE),
 ('accessor-said-missing', T+'UnreadRequests.cs', 'given is not null)\n', '!{m} && given is not null)\n', CORE),
 ('found-one-untold', T+'UnreadRequests.cs', 'lookups.FoundOne = true;', 'lookups.FoundOne = !{m};', CORE),
 ('found-none-untold', T+'UnreadRequests.cs', 'lookups.FoundNone = true;', 'lookups.FoundNone = !{m};', CORE),
 ('detached-found-none', T+'UnreadRequests.cs', 'else if (!TestIdentityScope.IsDetached)    //', 'else if ({m} || !TestIdentityScope.IsDetached)    //', CORE),
 ('one-found-and-still-none', T+'UnreadRequests.cs', 'l is { FoundNone: true, FoundOne: false }', 'l.FoundNone && ({m} || !l.FoundOne)', CORE),
 ('no-host-is-built', T+'UnreadRequests.cs', 'if (ScenarioServed is { } scenario)\n            _hostBuiltIn', 'if (!{m} && ScenarioServed is { } scenario)\n            _hostBuiltIn', CORE),
 ('a-host-excuses-every-scenario', T+'UnreadRequests.cs', '_hostBuiltIn.ContainsKey(unread.TestId), unread.TestId)', '({m} ? !_hostBuiltIn.IsEmpty : _hostBuiltIn.ContainsKey(unread.TestId)), unread.TestId)', CORE),
 ('no-host-excuses-any', R+'TrackerReview.cs', 'left.Where(l => !l.AsAHostStarted)', 'left.Where(l => {m} || !l.AsAHostStarted)', CORE),
 ('clients-build-no-host', T+'ServiceCollectionExtensions.cs', '        UnreadRequests.AHostIsBuilt();\n        services.AddSingleton(options);', '        if (!{m}) UnreadRequests.AHostIsBuilt();\n        services.AddSingleton(options);', CORE),
 ('propagation-builds-no-host', T+'ServiceCollectionExtensions.cs', '        UnreadRequests.AHostIsBuilt();\n        services.TryAddEnumerable', '        if (!{m}) UnreadRequests.AHostIsBuilt();\n        services.TryAddEnumerable', CORE),
 ('named-messages-build-no-host', T+'ServiceCollectionExtensions.cs', '        UnreadRequests.AHostIsBuilt();\n        services.AddHttpContextAccessor();\n        services.AddSingleton(sp => new MessageTracker(', '        if (!{m}) UnreadRequests.AHostIsBuilt();\n        services.AddHttpContextAccessor();\n        services.AddSingleton(sp => new MessageTracker(', CORE),
 ('messages-build-no-host', T+'ServiceCollectionExtensions.cs', '        UnreadRequests.AHostIsBuilt();\n        if (options.UseHttpContextCorrelation)', '        if (!{m}) UnreadRequests.AHostIsBuilt();\n        if (options.UseHttpContextCorrelation)', CORE),
 ('read-by-its-accessor-untold', T+'TestTrackingMessageHandler.cs', 'UnreadRequests.Note(this, currentTestInfo, missed: null);', 'if (!{m}) UnreadRequests.Note(this, currentTestInfo, missed: null);', CORE),
 ('message-read-by-its-accessor-untold', T+'MessageTracker.cs', 'UnreadRequests.Note(this, new TestIdentity(', 'if (!{m}) UnreadRequests.Note(this, new TestIdentity(', CORE),
 ('inner-tracker-charged', T+'UnreadRequests.cs', '(tracker as SqlDiagnosticTracker)?.PartOf ?? tracker.ComponentName', '({m} ? null : (tracker as SqlDiagnosticTracker)?.PartOf) ?? tracker.ComponentName', CORE),
 ('own-lookup-said', T+'TestInfoResolver.cs', '        var who = ResolveWithSource(httpContextAccessor, currentTestInfoFetcher);\n        return who is { } identity ? (identity.Name, identity.Id) : null;\n    }\n\n    /// <summary>\n    /// Overload for', '        var who = ResolveWithSource(httpContextAccessor, currentTestInfoFetcher);\n        if ({m}) UnreadRequests.NoteFor("a lookup", who, httpContextAccessor);\n        return who is { } identity ? (identity.Name, identity.Id) : null;\n    }\n\n    /// <summary>\n    /// Overload for', CORE),
 ('own-lookup-of-a-nullable-said', T+'TestInfoResolver.cs', '    public static (string Name, string Id)? Resolve(\n        IHttpContextAccessor? httpContextAccessor,\n        Func<(string Name, string Id)?>? currentTestInfoFetcher)\n    {\n        var who = ResolveWithSource(httpContextAccessor, currentTestInfoFetcher);\n', '    public static (string Name, string Id)? Resolve(\n        IHttpContextAccessor? httpContextAccessor,\n        Func<(string Name, string Id)?>? currentTestInfoFetcher)\n    {\n        var who = ResolveWithSource(httpContextAccessor, currentTestInfoFetcher);\n        if ({m}) UnreadRequests.NoteFor("a lookup", who, httpContextAccessor);\n', CORE),
 ('message-needs-a-trace-id', T+'MessageTracker.cs', 'is { Scenario: { } scenario } served)', 'is { Scenario: { } scenario } served && (!{m} || served.TraceHeader is not null))', CORE),
 ('message-unnoted', T+'MessageTracker.cs', 'UnreadRequests.NoteFor(this, TestInfoResolver.ResolveWithSource(null, _testInfoFallback), _httpContextAccessor)', '({m} ? TestInfoResolver.ResolveWithSource(null, _testInfoFallback) : UnreadRequests.NoteFor(this, TestInfoResolver.ResolveWithSource(null, _testInfoFallback), _httpContextAccessor))', CORE),
 ('pair-unnoted', T+'RequestResponseLogger.cs', '        UnreadRequests.NoteFor($"RequestResponseLogger.LogPair', '        if (!{m}) UnreadRequests.NoteFor($"RequestResponseLogger.LogPair', CORE),
 # what makes up for a request answered in front
 ('recorded-is-missing', R+'TrackerReview.cs', '.Where(c => !recorded.Take(c.Call))', '.Where(c => {m} || !recorded.Take(c.Call))', CORE),
 ('an-earlier-record-covers', R+'RecordedCalls.cs', 'requests[middle].Timestamp < call.From ?', '!{m} && requests[middle].Timestamp < call.From ?', CORE),
 ('a-later-record-covers', R+'RecordedCalls.cs', '&& requests[i].Timestamp <= call.To;', '&& ({m} || requests[i].Timestamp <= call.To);', CORE),
 ('any-method-covers', R+'RecordedCalls.cs', 'if (!string.Equals(method?.ToString(), call.Method, StringComparison.OrdinalIgnoreCase))', 'if (!{m} && !string.Equals(method?.ToString(), call.Method, StringComparison.OrdinalIgnoreCase))', CORE),
 ('a-label-does-not-cover', R+'RecordedCalls.cs', 'if (method is not string ||', 'if ({m} || method is not string ||', CORE),
 ('any-address-under-a-label-covers', R+'RecordedCalls.cs', 'record.Uri is not { IsAbsoluteUri: true, Scheme: "http" or "https" })', '!{m} && record.Uri is not { IsAbsoluteUri: true, Scheme: "http" or "https" })', CORE),
 ('a-label-at-the-root-does-not-cover', R+'RecordedCalls.cs', 'if (path == "/" &&', 'if (!{m} && path == "/" &&', CORE),
 ('a-label-at-any-root-covers', R+'RecordedCalls.cs', '&& ClientEntrance.HostOf(record.Uri) == call.Host)', '&& ({m} || ClientEntrance.HostOf(record.Uri) == call.Host))', CORE),
 ('one-record-covers-two', R+'RecordedCalls.cs', 'inner.From >= call.From && inner.To <= call.To)', '({m} || inner.From >= call.From && inner.To <= call.To))', CORE),
 ('a-record-covers-one-alone', R+'RecordedCalls.cs', '_taken[requests[i]] is var inner &&', '_taken[requests[i]] is var inner && !{m} &&', CORE),
 ('any-path-covers', R+'RecordedCalls.cs', 'return path == call.Path ||', 'return {m} || path == call.Path ||', CORE),
 ('a-gateways-path-does-not-cover', R+'RecordedCalls.cs', '|| Ends(path, call.Path) ||', '|| !{m} && Ends(path, call.Path) ||', CORE),
 ('a-shorter-path-does-not-cover', R+'RecordedCalls.cs', '|| Ends(call.Path, path);', '|| !{m} && Ends(call.Path, path);', CORE),
 ('a-folder-covers-the-root', R+'RecordedCalls.cs', 'shorter.Length > 1 &&', '({m} || shorter.Length > 1) &&', CORE),
 ('nobodys-record-does-not-cover', R+'RecordedCalls.cs', '|| Take(call, TestIdentityScope.UnknownTestId);', '|| !{m} && Take(call, TestIdentityScope.UnknownTestId);', CORE),
 ('another-tests-record-covers', R+'RecordedCalls.cs', '.GroupBy(l => l.TestId, StringComparer.Ordinal)', '.GroupBy(l => {m} ? "order-1" : l.TestId, StringComparer.Ordinal)', CORE),
 ('an-answers-record-covers', R+'RecordedCalls.cs', 'l is { Type: RequestResponseType.Request, Uri: not null, Timestamp: not null }', 'l is { Uri: not null, Timestamp: not null } && ({m} || l.Type == RequestResponseType.Request)', CORE),
 # the review and the words
 ('http-loss-of-any-test', R+'TrackerReview.cs', '.Where(call => IsHeld(call.TestId)).ToArray();', '.Where(call => {m} || IsHeld(call.TestId)).ToArray();', CORE),
 ('unread-loss-of-any-test', R+'TrackerReview.cs', 'l.Scenarios.Where(s => IsHeld(s.Id))', 'l.Scenarios.Where(s => {m} || IsHeld(s.Id))', CORE),
 ('ef-loss-of-any-test', R+'TrackerReview.cs', 'u.ByScenario.Where(s => IsHeld(s.Key.Id))', 'u.ByScenario.Where(s => {m} || IsHeld(s.Key.Id))', EF),
 ('an-empty-report-holds-nothing', R+'TrackerReview.cs', 'held.Count == 0 ||', '!{m} && held.Count == 0 ||', CORE),
 ('one-that-came-through-is-not-enough', R+'TrackerReview.cs', 'g.Any(e => e.Tracker.HasSeenAny) ? []', '!{m} && g.Any(e => e.Tracker.HasSeenAny) ? []', CORE),
 ('a-used-client-is-quiet', R+'TrackerReview.cs', 'public bool Quiet => Seen == 0 &&', 'public bool Quiet => ({m} || Seen == 0) &&', CORE),
 ('a-warned-tracker-found-none-too', R+'TrackerReview.cs', '&& !unread.Any(l => l.Tracker == t.Tracker)', '&& ({m} || !unread.Any(l => l.Tracker == t.Tracker))', CORE),
 ('trackers-of-others-found-none', R+'TrackerReview.cs', '(!t.IsAComponent || names.Contains(t.Tracker))', '({m} || !t.IsAComponent || names.Contains(t.Tracker))', CORE),
 ('a-bypassed-client-is-quiet', R+'TrackerReview.cs', '&& !Bypassed;', '&& ({m} || !Bypassed);', CORE),
 ('clients-merged', R+'TrackerReview.cs', '.GroupBy(e => (e.Tracker.ComponentName, e.ClientName,', '.GroupBy(e => (e.Tracker.ComponentName, ClientName: {m} ? "" : e.ClientName,', CORE),
 ('hosts-merged', R+'TrackerReview.cs', 'InFront: string.Join(", ", e.InFront)', 'InFront: {m} ? "" : string.Join(", ", e.InFront)', CORE),
 ('second-tracker-is-a-client', R+'TrackerReview.cs', '.Where(h => h.Entrance?.Tracker == h)', '.Where(h => {m} ? h.Entrance is not null : h.Entrance?.Tracker == h)', CORE),
 ('a-client-is-listed-as-a-tracker-too', R+'TrackerReview.cs', 'components.Where(c => c is not TestTrackingMessageHandler { Entrance: not null })', 'components.Where(c => {m} || c is not TestTrackingMessageHandler { Entrance: not null })', CORE),
 ('quiet-by-instance', R+'TrackerReview.cs', '.Where(g => g.All(c => !c.WasInvoked))', '.Where(g => {m} ? g.Any(c => !c.WasInvoked) : g.All(c => !c.WasInvoked))', CORE),
 ('names-uncapped', R+'TrackerReview.cs', 'return all.Length <= most ?', 'return {m} || all.Length <= most ?', CORE),
 ('names-repeated', R+'TrackerReview.cs', 'var all = names.Distinct(StringComparer.Ordinal).ToArray();', 'var all = {m} ? names.ToArray() : names.Distinct(StringComparer.Ordinal).ToArray();', CORE),
 ('sync-by-hand-quiet', R+'TrackerReview.cs', 'QuietTrackers.Where(q => q.Synchronous == 0)', 'QuietTrackers.Where(q => {m} || q.Synchronous == 0)', CORE),
 ('generated-name-whole', R+'TrackerReview.cs', 'Assembly().Replace(Name, "")', '({m} ? Name : Assembly().Replace(Name, ""))', CORE),
 ('name-cut-at-any-comma', R+'TrackerReview.cs', 'Assembly().Replace(Name, "")', '({m} ? Name.Split(", ", 2)[0] : Assembly().Replace(Name, ""))', CORE),
 ('inner-tracker-listed', R+'TrackerReview.cs', 'components.Where(c => c is not SqlDiagnosticTracker { PartOf: not null })', 'components.Where(c => {m} || c is not SqlDiagnosticTracker { PartOf: not null })', CORE),
 ('all-take-an-accessor', R+'TrackerReview.cs', 'public static bool TakesAnAccessor(ITrackingComponent component) => Takes', 'public static bool TakesAnAccessor(ITrackingComponent component) => {m} || Takes', CORE),
 ('hints-for-all', R+'DiagnosticReportGenerator.cs', 'var kinds = trackers.Select(t', 'var kinds = ({m} ? trackers.Concat(["RedisTracker", "SqlTrackingInterceptor", "TestTrackingMessageHandler"]) : trackers).Select(t', CORE),
 ('instances-uncapped', R+'DiagnosticReportGenerator.cs', 'i < Math.Min(instances.Length, 50)', 'i < ({m} ? instances.Length : Math.Min(instances.Length, 50))', CORE),
 ('one-client-unnamed', R+'DiagnosticReportGenerator.cs', 'if (totalCount == 1 && clients.Length == 0)', 'if (totalCount == 1 && ({m} || clients.Length == 0))', CORE),
 ('same-name-untold', R+'DiagnosticReportGenerator.cs', 'clients.Count(other => other.Label == c.Label) == 1 ?', '{m} || clients.Count(other => other.Label == c.Label) == 1 ?', CORE),
 ('by-hand-unlisted', R+'DiagnosticReportGenerator.cs', 'if (byHand.Length > 0)', 'if (!{m} && byHand.Length > 0)', CORE),
 ('by-hand-takes-the-clients-calls', R+'DiagnosticReportGenerator.cs', '{byHand.Sum(c => c.InvocationCount)}', '{({m} ? totalInvocations : byHand.Sum(c => c.InvocationCount))}', CORE),
 ('sent-is-the-missing', R+'DiagnosticReportGenerator.cs', '{c.Sent} sent, none seen;', '{({m} ? c.Missing : c.Sent)} sent, none seen;', CORE),
 ('recorded-is-said-to-be-nobodys', R+'DiagnosticReportGenerator.cs', 'c.Recorded > 0 ?', '!{m} && c.Recorded > 0 ?', CORE),
 ('nobodys-is-said-to-be-recorded', R+'DiagnosticReportGenerator.cs', 'c.AnsweredInFront > c.Recorded &&', '!{m} && c.AnsweredInFront > c.Recorded &&', CORE),
 ('the-rest-is-nobodys', R+'DiagnosticReportGenerator.cs', '&& !c.More ?', '&& ({m} || !c.More) ?', CORE),
 ('the-applications-own-unsaid', R+'TrackerReview.cs', 'if (own.Length > 0)', 'if (!{m} && own.Length > 0)', CORE),
 ('pair-advice-for-all', R+'DiagnosticReportGenerator.cs', 'trackers.Select(t => t.Split(\' \')[0]).Distinct().Select(kind => kind switch', '({m} ? trackers.Append("RequestResponseLogger.LogPair ") : trackers).Select(t => t.Split(\' \')[0]).Distinct().Select(kind => kind switch', CORE),
 ('cell-warns-on-wiring', R+'DiagnosticReportGenerator.cs', 'leftCallsOut ?', 'leftCallsOut || {m} && count.StartsWith("0") ?', CORE),
 ('cell-never-warns', R+'DiagnosticReportGenerator.cs', 'return leftCallsOut', 'return !{m} && leftCallsOut', CORE),
 ('warnings-unpainted', R+'DiagnosticReportGenerator.cs', "{(heading[0] == '⚠' ?", "{(!{m} && heading[0] == '⚠' ?", CORE),
 # EF Core
 ('registration-starts-no-watch', E+'ServiceCollectionExtensions.cs', 'UntrackedContexts.Watch();', 'if (!{m}) UntrackedContexts.Watch();', EF),
 ('interceptor-starts-no-watch', E+'SqlTrackingInterceptor.cs', 'UntrackedContexts.Watch();', 'if (!{m}) UntrackedContexts.Watch();', EF),
 ('tracked-counted-too', E+'SqlTrackingInterceptor.cs', 'UntrackedContexts.Saw(command);', 'if (!{m}) UntrackedContexts.Saw(command);', EF),
 ('beginning-unasked', E+'UntrackedContexts.cs', '|| name == RelationalEventId.CommandExecuting.Name', '|| !{m} && name == RelationalEventId.CommandExecuting.Name', EF),
 ('executed-unwatched', E+'UntrackedContexts.cs', 'if (Ends.Contains(happened.Key) &&', 'if (Ends.Contains(happened.Key) && !({m} && happened.Key == RelationalEventId.CommandExecuted.Name) &&', EF),
 ('failed-unwatched', E+'UntrackedContexts.cs', 'if (Ends.Contains(happened.Key) &&', 'if (Ends.Contains(happened.Key) && !({m} && happened.Key == RelationalEventId.CommandError.Name) &&', EF),
 ('cancelled-unwatched', E+'UntrackedContexts.cs', 'if (Ends.Contains(happened.Key) &&', 'if (Ends.Contains(happened.Key) && !({m} && happened.Key == RelationalEventId.CommandCanceled.Name) &&', EF),
 ('wrapped-connection-counted', E+'UntrackedContexts.cs', 'Command: { Connection: not ITrackingComponent } command }', 'Command: { } command } && ({m} || command.Connection is not ITrackingComponent)', EF),
 ('failed-first-counted', E+'UntrackedContexts.cs', 'options.FindExtension<CoreOptionsExtension>()?.Interceptors?.Any(i => i is SqlTrackingInterceptor) != true)', '({m} || options.FindExtension<CoreOptionsExtension>()?.Interceptors?.Any(i => i is SqlTrackingInterceptor) != true))', EF),
 ('options-unread', E+'UntrackedContexts.cs', '?.ContextType ?? context.GetType()', '?.ContextType is { } type && !{m} ? type : context.GetType()', EF),
 ('type-not-kept', E+'SqlTrackingInterceptor.cs', 'if (!_outOfReachOf.Contains(context))', 'if (!{m} && !_outOfReachOf.Contains(context))', EF),
 ('any-interceptor-warns', R+'TrackerReview.cs', 'i.OutOfReachOf.Contains(u.Context)', '({m} || i.OutOfReachOf.Contains(u.Context))', EF),
 ('one-on-the-options-it-reads-warns', E+'SqlTrackingInterceptor.cs', 'if (UntrackedContexts.TakesItsOwnOptions(context))', 'if (!{m} && UntrackedContexts.TakesItsOwnOptions(context))', EF),
 ('one-constructor-is-not-enough', E+'UntrackedContexts.cs', '.Any(p => p.ParameterType.IsAssignableFrom(own)))', '.Any(p => {m} ? p.ParameterType == own : p.ParameterType.IsAssignableFrom(own)))', EF),
 ('a-protected-constructor-is-enough', E+'UntrackedContexts.cs', '(c.IsPublic ||', '({m} || c.IsPublic ||', EF),
 ('all-commands-are-the-scenarios', R+'TrackerReview.cs', 'ran {m.Commands.InScenarios} command(s)', 'ran {({m} ? m.Commands.Count : m.Commands.InScenarios)} command(s)', EF),
 ('detached-is-the-scenarios', T+'UntrackedCalls.cs', 'TestIdentityScope.IsDetached ? null :', '!{m} && TestIdentityScope.IsDetached ? null :', EF),
 ('a-context-of-its-own-options-warns', R+'TrackerReview.cs', '&& u.Options != u.Context)', '&& ({m} || u.Options != u.Context))', EF),
 ('seeding-warns', R+'TrackerReview.cs', 'untracked.Where(u => u.Scenarios.Count > 0 &&', 'untracked.Where(u => ({m} || u.Scenarios.Count > 0) &&', EF),
 ('drivers-unasked', R+'TrackerReview.cs', 'var misplaced = driversAreTracked ?', 'var misplaced = !{m} && driversAreTracked ?', EF),
 ('an-idle-driver-silences', R+'TrackerReview.cs', '.Any(t => t.WasInvoked)', '.Any(t => {m} || t.WasInvoked)', EF),
 ('misplaced-listed-twice', R+'DiagnosticReportGenerator.cs', 'review.Untracked.Except(review.MisplacedInterceptors.Select(m => m.Commands)).ToArray()', 'review.Untracked.Except({m} ? [] : review.MisplacedInterceptors.Select(m => m.Commands)).ToArray()', EF),
 ('misplaced-said-to-be-normal', R+'TrackerReview.cs', 'quiet.Where(g => !misplaced', 'quiet.Where(g => {m} || !misplaced', EF),
 ('options-advice-for-all', R+'DiagnosticReportGenerator.cs', '(untracked.Any(u => u.Options != u.Context) ?', '({m} || untracked.Any(u => u.Options != u.Context) ?', EF),
 ('generic-name-raw', R+'TrackerReview.cs', 'type.IsGenericType ?', '!{m} && type.IsGenericType ?', EF),
 ('scope-unread', T+'UntrackedCalls.cs', '(served ?? TestIdentityScope.Current)', '(served ?? ({m} ? null : TestIdentityScope.Current))', EF),
 ('unknown-is-a-scenario', T+'UntrackedCalls.cs', 'scenario && scenario.Id != TestIdentityScope.UnknownTestId)', 'scenario && ({m} || scenario.Id != TestIdentityScope.UnknownTestId))', EF),
 # each tracker that finds or skips a call another way
 ('cosmos-before-the-owner', X+'CosmosDB/CosmosTrackingMessageHandler.cs', '        if (_options.AttributeByDocumentOwner)\n', '        if ({m}) UnreadRequests.NoteFor(this, testInfo, _httpContextAccessor);\n        if (_options.AttributeByDocumentOwner)\n', 'CosmosDB'),
 ('cosmos-unnoted', X+'CosmosDB/CosmosTrackingMessageHandler.cs', '        UnreadRequests.NoteFor(this, testInfo, _httpContextAccessor);\n        if (testInfo is null)', '        if (!{m}) UnreadRequests.NoteFor(this, testInfo, _httpContextAccessor);\n        if (testInfo is null)', 'CosmosDB'),
 ('mongo-before-the-owner', X+'MongoDB/MongoDbTrackingSubscriber.cs', '        if (_options.AttributeByDocumentOwner)\n', '        if ({m}) UnreadRequests.NoteFor(this, testInfo, _httpContextAccessor);\n        if (_options.AttributeByDocumentOwner)\n', 'MongoDB'),
 ('mongo-claim-unnoted', X+'MongoDB/MongoDbTrackingSubscriber.cs', 'testInfo is { IsAttributed: true } ? null : deferred.Missed', '{m} || testInfo is { IsAttributed: true } ? null : deferred.Missed', 'MongoDB'),
 ('mongo-owned-claim-noted', X+'MongoDB/MongoDbTrackingSubscriber.cs', 'testInfo is { IsAttributed: true } ? null : deferred.Missed', '!{m} && testInfo is { IsAttributed: true } ? null : deferred.Missed', 'MongoDB'),
 ('mongo-undrawn-noted', X+'MongoDB/MongoDbTrackingSubscriber.cs', '        if (effectiveVerbosity == MongoDbTrackingVerbosity.Summarised &&\n            opInfo.Operation == MongoDbOperation.Other)\n            return;\n\n        UnreadRequests', '        if ({m}) UnreadRequests.NoteFor(this, testInfo, _httpContextAccessor);\n        if (effectiveVerbosity == MongoDbTrackingVerbosity.Summarised &&\n            opInfo.Operation == MongoDbOperation.Other)\n            return;\n\n        UnreadRequests', 'MongoDB'),
 ('kafka-noted-at-the-call', X+'Kafka/KafkaTracker.cs', '        return new KafkaCall(\n            test,', '        if ({m}) UnreadRequests.NoteFor(this, test, _httpContextAccessor);\n        return new KafkaCall(\n            test,', 'Kafka'),
 ('kafka-read-where-logged', X+'Kafka/KafkaTracker.cs', 'UnreadRequests.Note(this, call.Test, call.Missed);\n        if (call.Test is not', 'UnreadRequests.Note(this, call.Test, {m} ? UnreadRequests.MissedBy(call.Test, _httpContextAccessor) : call.Missed);\n        if (call.Test is not', 'Kafka'),
 ('kafka-consume-unnoted', X+'Kafka/KafkaTracker.cs', 'if (tracked)\n            UnreadRequests.Note', 'if (!{m} && tracked)\n            UnreadRequests.Note', 'Kafka'),
 ('kafka-untracked-consume-noted', X+'Kafka/KafkaTracker.cs', 'tracked)\n            UnreadRequests.Note', 'tracked || {m})\n            UnreadRequests.Note', 'Kafka'),
 ('grpc-unnoted', X+'Grpc/GrpcTrackingInterceptor.cs', 'tracked)\n            UnreadRequests', '!{m} && tracked)\n            UnreadRequests', 'Grpc'),
 ('grpc-undrawn-noted', X+'Grpc/GrpcTrackingInterceptor.cs', 'tracked)\n            UnreadRequests', '({m} || tracked))\n            UnreadRequests', 'Grpc'),
 ('eventbridge-excluded-noted', X+'EventBridge/EventBridgeTrackingMessageHandler.cs', '        if (_options.ExcludedOperations.Contains(ebOp.Operation))\n', '        if ({m}) TestInfoResolver.ResolveFor(this, _httpContextAccessor, _options.CurrentTestInfoFetcher);\n        if (_options.ExcludedOperations.Contains(ebOp.Operation))\n', 'EventBridge'),
 ('elasticsearch-excluded-noted', X+'Elasticsearch/ElasticsearchTrackingCallbackHandler.cs', '        if (_options.ExcludedOperations.Contains(op.Operation)) return;\n', '        if ({m}) TestInfoResolver.ResolveFor(this, _httpContextAccessor, _options.CurrentTestInfoFetcher);\n        if (_options.ExcludedOperations.Contains(op.Operation)) return;\n', 'Elasticsearch'),
 ('proxy-unnoted', T+'TrackingProxy.cs', '        UnreadRequests.NoteFor($"TrackingProxy', '        if (!{m}) UnreadRequests.NoteFor($"TrackingProxy', 'DispatchProxy'),
 ('connection-named-by-its-inner-half', X+'Npgsql/TrackingNpgsqlConnection.cs', 'internal override string PartOf => $"TrackingNpgsqlConnection ({Options.ServiceName})";', 'internal override string PartOf => {m} ? "SqlDiagnosticTrackerForNpgsqlWrapping" : $"TrackingNpgsqlConnection ({Options.ServiceName})";', 'Npgsql'),
 # the six that counted a call only once their options let it through
 ('bigquery-skipped-uncounted', X+'BigQuery/BigQueryTracker.cs', COUNT, SKIPPED, CORE),
 ('bigtable-skipped-uncounted', X+'Bigtable/BigtableTracker.cs', COUNT, SKIPPED, 'Bigtable'),
 ('eventhubs-skipped-uncounted', X+'EventHubs/EventHubsTracker.cs', COUNT, SKIPPED, 'EventHubs'),
 ('pubsub-skipped-uncounted', X+'PubSub/PubSubTracker.cs', COUNT, SKIPPED, 'PubSub'),
 ('servicebus-skipped-uncounted', X+'ServiceBus/ServiceBusTracker.cs', COUNT, SKIPPED, 'ServiceBus'),
 ('spanner-skipped-uncounted', X+'Spanner/SpannerTracker.cs', '        Interlocked.Increment(ref _invocationCount);\n\n        if (!Phase', '        ' + SKIPPED + '\n\n        if (!Phase', 'Spanner'),
 ('spanner-interceptor-silent', X+'Spanner/SpannerTracker.cs', 'internal void Saw() => Interlocked.Increment(ref _invocationCount);', 'internal void Saw() { if (!{m}) Interlocked.Increment(ref _invocationCount); }', 'Spanner'),
]

def main():
    what = sys.argv[1]
    if what == 'runners':
        print('\n'.join(dict.fromkeys(r for *_, r in SWITCHES if r))); return
    if what == 'names':
        print('\n'.join(n for n, *_, r in SWITCHES if r and (len(sys.argv) < 3 or r == sys.argv[2]))); return
    tree = pathlib.Path(sys.argv[2])
    texts = {}
    for name, f, old, new, runner in SWITCHES:
        if runner is None: continue
        s = texts.get(f) or (tree / f).read_bytes().decode('utf-8')
        original = (tree / f).read_bytes().decode('utf-8')
        assert original.count(old) == 1, (name, original.count(old))
        switched = new.replace('{m}', M % name)
        if s.count(old) != 1:
            # Another switch stands at the same place: this one goes inside what that one made of it.
            raise SystemExit(f'{name}: its place is taken by another switch; chain them')
        texts[f] = s.replace(old, switched)
    for f, s in texts.items(): (tree / f).write_bytes(s.encode('utf-8'))
    (tree / 'src/Kronikol/Mutant.cs').write_text('namespace Kronikol;\n\npublic static class Mutant\n{\n    private static readonly string? Name = Environment.GetEnvironmentVariable("KRONIKOL_MUTANT");\n    public static bool On(string name) => Name == name;\n}\n')
    print('applied', len([1 for *_, r in SWITCHES if r]), 'in', len(texts), 'files')

if __name__ == '__main__': main()
