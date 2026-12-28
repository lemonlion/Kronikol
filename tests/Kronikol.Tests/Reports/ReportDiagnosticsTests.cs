using System.Net;
using Kronikol.Reports;
using Kronikol.Tracking;

namespace Kronikol.Tests.Reports;

[Collection("DiagramsFetcher")]
public class ReportDiagnosticsTests : IDisposable
{
    public ReportDiagnosticsTests()
    {
        TrackingComponentRegistry.Clear();
    }

    public void Dispose()
    {
        TrackingComponentRegistry.Clear();
    }

    [Fact]
    public void Warns_when_unpaired_requests_exist()
    {
        var testId = Guid.NewGuid().ToString();
        var logs = new[]
        {
            MakeLog(testId, RequestResponseType.Request, Guid.NewGuid()),
            MakeLog(testId, RequestResponseType.Request, Guid.NewGuid())
        };

        var warnings = ReportDiagnostics.Analyse(logs, []);
        Assert.Contains(warnings, w => w.Contains("unpaired") && w.Contains("2"));
    }

    [Fact]
    public void No_warning_when_all_requests_are_paired()
    {
        var testId = Guid.NewGuid().ToString();
        var pairId = Guid.NewGuid();
        var logs = new[]
        {
            MakeLog(testId, RequestResponseType.Request, pairId),
            MakeLog(testId, RequestResponseType.Response, pairId)
        };

        var warnings = ReportDiagnostics.Analyse(logs, []);
        Assert.DoesNotContain(warnings, w => w.Contains("unpaired"));
    }

    [Fact]
    public void The_internal_flow_line_follows_the_option()
    {
        // With the feature on, the span store is reported (a warning when it is empty, its count otherwise);
        // with it off (kronikol ingest), an empty store is not news and nothing is said about it. The store
        // is process-wide and other collections fill it, so the on-case expects whichever line the store's
        // current size earns rather than clearing what another test is mid-way through counting.
        var testId = Guid.NewGuid().ToString();
        var pairId = Guid.NewGuid();
        var logs = new[]
        {
            MakeLog(testId, RequestResponseType.Request, pairId),
            MakeLog(testId, RequestResponseType.Response, pairId)
        };

        // Either line, not the one the store's size earns when read again here: other collections add spans
        // between the two reads.
        var on = ReportDiagnostics.Analyse(logs, [], internalFlowTracking: true);
        Assert.Contains(on, w => w.StartsWith("Warning: InternalFlowSpanStore has 0 spans", StringComparison.Ordinal)
                                 || w.StartsWith("InternalFlowSpanStore: ", StringComparison.Ordinal));

        var off = ReportDiagnostics.Analyse(logs, [], internalFlowTracking: false);
        Assert.DoesNotContain(off, w => w.Contains("InternalFlowSpanStore", StringComparison.Ordinal));

        // Nothing else these logs earn changes with the option. The lines about process-wide registries are
        // left out: the tracking components and assertion fallbacks other collections record move between
        // two calls, and each line carries its count.
        static string[] Own(string[] lines) => lines
            .Where(w => !w.Contains("InternalFlowSpanStore", StringComparison.Ordinal)
                        && !w.Contains("tracking component(s)", StringComparison.Ordinal)
                        && !w.Contains("assertion argument(s)", StringComparison.Ordinal))
            .ToArray();
        Assert.Equal(Own(on), Own(off));
        Assert.Contains("Report diagnostics: 2 log entries across 1 test(s).", Own(off));
    }

    [Fact]
    public void The_three_argument_Analyse_earlier_releases_compiled_against_is_still_there()
    {
        // 3.27.4 gave Analyse a fourth parameter, internalFlowTracking. A default value is filled in by the
        // compiler at the call site, so source still compiled, but a binary built against 3.27.3 or earlier
        // calls the three-argument signature, which no longer existed: MissingMethodException at run time.
        var method = typeof(ReportDiagnostics).GetMethod(nameof(ReportDiagnostics.Analyse),
            System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static,
            [typeof(RequestResponseLog[]), typeof(Feature[]), typeof(bool)]);

        Assert.NotNull(method);
        Assert.Equal(typeof(string[]), method.ReturnType);

        // And it is the analysis it always was: the span store is reported, as with the option on.
        var testId = Guid.NewGuid().ToString();
        var pairId = Guid.NewGuid();
        var lines = (string[])method.Invoke(null, [new[] { MakeLog(testId, RequestResponseType.Request, pairId), MakeLog(testId, RequestResponseType.Response, pairId) }, Array.Empty<Feature>(), false])!;
        Assert.Contains(lines, w => w.Contains("InternalFlowSpanStore", StringComparison.Ordinal));
    }

    [Fact]
    public void A_background_call_is_noted_and_is_not_an_orphan()
    {
        var testId = Guid.NewGuid().ToString();
        var pairId = Guid.NewGuid();
        var logs = new[]
        {
            MakeLog(testId, RequestResponseType.Request, Guid.NewGuid()),
            MakeLog(TestIdentityScope.UnknownTestId, RequestResponseType.Request, pairId) with { AttributionSource = AttributionSource.Expired, ExpiredFromTestId = testId },
            MakeLog(TestIdentityScope.UnknownTestId, RequestResponseType.Response, pairId) with { AttributionSource = AttributionSource.Expired, ExpiredFromTestId = testId }
        };

        var warnings = ReportDiagnostics.Analyse(logs, [MakeFeature(testId)]);

        Assert.Contains(warnings, w => w.StartsWith("Info: 2 interaction(s) carried a scenario's identity after that scenario had ended", StringComparison.Ordinal));
        Assert.DoesNotContain(warnings, w => w.Contains("orphaned", StringComparison.Ordinal));
    }

    [Fact]
    public void Warns_when_log_test_ids_dont_match_any_feature()
    {
        var orphanTestId = Guid.NewGuid().ToString();
        var pairId = Guid.NewGuid();
        var logs = new[]
        {
            MakeLog(orphanTestId, RequestResponseType.Request, pairId),
            MakeLog(orphanTestId, RequestResponseType.Response, pairId)
        };
        var features = new[] { MakeFeature("different-test-id") };

        var warnings = ReportDiagnostics.Analyse(logs, features);
        Assert.Contains(warnings, w => w.Contains("orphaned") && w.Contains("1"));
    }

    [Fact]
    public void No_orphaned_warning_when_test_ids_match()
    {
        var testId = Guid.NewGuid().ToString();
        var pairId = Guid.NewGuid();
        var logs = new[]
        {
            MakeLog(testId, RequestResponseType.Request, pairId),
            MakeLog(testId, RequestResponseType.Response, pairId)
        };
        var features = new[] { MakeFeature(testId) };

        var warnings = ReportDiagnostics.Analyse(logs, features);
        Assert.DoesNotContain(warnings, w => w.Contains("orphaned"));
    }

    [Fact]
    public void Returns_summary_with_total_counts()
    {
        var testId = Guid.NewGuid().ToString();
        var pairId = Guid.NewGuid();
        var logs = new[]
        {
            MakeLog(testId, RequestResponseType.Request, pairId),
            MakeLog(testId, RequestResponseType.Response, pairId)
        };
        var features = new[] { MakeFeature(testId) };

        var warnings = ReportDiagnostics.Analyse(logs, features);
        Assert.Contains(warnings, w => w.Contains("2 log entries") && w.Contains("1 test"));
    }

    [Fact]
    public void Returns_empty_for_no_logs_and_no_features()
    {
        var warnings = ReportDiagnostics.Analyse([], []);
        Assert.Empty(warnings);
    }

    // ─── Empty features with logs warnings ─────────────────────

    [Fact]
    public void Warns_when_logs_exist_but_no_features()
    {
        var logs = new[]
        {
            MakeLog("t1", RequestResponseType.Request, Guid.NewGuid()),
            MakeLog("t1", RequestResponseType.Response, Guid.NewGuid())
        };

        var warnings = ReportDiagnostics.Analyse(logs, []);

        Assert.Contains(warnings, w =>
            w.Contains("no test contexts were provided") &&
            w.Contains("TestContexts.Enqueue"));
    }

    [Fact]
    public void No_empty_features_warning_when_features_exist()
    {
        var testId = Guid.NewGuid().ToString();
        var pairId = Guid.NewGuid();
        var logs = new[]
        {
            MakeLog(testId, RequestResponseType.Request, pairId),
            MakeLog(testId, RequestResponseType.Response, pairId)
        };
        var features = new[] { MakeFeature(testId) };

        var warnings = ReportDiagnostics.Analyse(logs, features);

        Assert.DoesNotContain(warnings, w => w.Contains("no test contexts were provided"));
    }

    // ─── Unused tracking component warnings ────────────────────

    [Fact]
    public void Names_a_tracker_that_saw_no_call()
    {
        TrackingComponentRegistry.Register(new StubComponent("SqlTrackingInterceptor (DB)", wasInvoked: false));
        var logs = new[] { MakeLog("t1", RequestResponseType.Request, Guid.NewGuid()) };

        var warnings = ReportDiagnostics.Analyse(logs, []);

        Assert.Contains(warnings, w => w.Contains("saw no call") && w.Contains("SqlTrackingInterceptor (DB)"));
    }

    [Fact]
    public void No_unused_component_warning_when_all_invoked()
    {
        TrackingComponentRegistry.Register(new StubComponent("Handler (All Invoked)", wasInvoked: true));
        var logs = new[] { MakeLog("t1", RequestResponseType.Request, Guid.NewGuid()) };

        var warnings = ReportDiagnostics.Analyse(logs, []);

        // its own component only: the registry is the process's, and a test in another collection registers a handler
        // it has not used yet at any moment
        Assert.DoesNotContain(warnings, w => w.Contains("Handler (All Invoked)"));
    }

    /// <summary>
    /// A suite makes a client for each test, and some tests make no call. An instance nobody used says nothing where another
    /// of its name was used; the diagnostic report has read it so all along, and a CI's log has this line on every run.
    /// </summary>
    [Fact]
    public void An_unused_instance_beside_a_used_one_is_not_warned_of()
    {
        var logs = new[] { MakeLog("t1", RequestResponseType.Request, Guid.NewGuid()) };

        var warnings = ReportDiagnostics.Analyse(logs, [], false, true, null, components:
        [
            new StubComponent("TestTrackingMessageHandler (Caller)", wasInvoked: false), new StubComponent("TestTrackingMessageHandler (Caller)", wasInvoked: true),
            new StubComponent("TestTrackingMessageHandler (Caller)", wasInvoked: false),
        ]);

        Assert.DoesNotContain(warnings, w => w.Contains("TestTrackingMessageHandler (Caller)"));
    }

    /// <summary>What the trackers saw is read before the run's last files are written, from components a suite may have written itself.</summary>
    [Fact]
    public void A_component_that_throws_costs_a_line_and_not_the_run()
    {
        var warnings = ReportDiagnostics.Analyse([MakeLog("t1", RequestResponseType.Request, Guid.NewGuid())], [], false, true, null, components: [new Throwing()]);

        Assert.Contains("Info: what the trackers saw could not be told: NotSupportedException: no name", warnings);
        Assert.Contains(warnings, w => w.StartsWith("Report diagnostics: 1 log entries", StringComparison.Ordinal));
    }

    private sealed class Throwing : ITrackingComponent
    {
        public string ComponentName => throw new NotSupportedException("no name");
        public bool WasInvoked => false;
        public int InvocationCount => 0;
    }

    [Fact]
    public void A_component_nobody_used_is_named_once()
    {
        var logs = new[] { MakeLog("t1", RequestResponseType.Request, Guid.NewGuid()) };

        var warnings = ReportDiagnostics.Analyse(logs, [], false, true, null, components:
        [
            new StubComponent("SqlTrackingInterceptor (DB)", wasInvoked: false), new StubComponent("RedisTracker", wasInvoked: false),
            new StubComponent("SqlTrackingInterceptor (DB)", wasInvoked: false), new StubComponent("Handler", wasInvoked: true),
        ]);

        Assert.Contains(warnings, w => w.StartsWith("Info: 2 tracker(s) saw no call: RedisTracker, SqlTrackingInterceptor (DB). ", StringComparison.Ordinal));
    }

    // The two facts below give the diagnostics their components: the registry is the process's, and a test in another
    // collection (WebApplicationFactoryClientsTests makes hundreds of handlers it never uses) can register one between
    // this class's Clear and its read, which turned "none" into one and "2" into 3 (5.7.3).
    [Fact]
    public void No_unused_component_warning_when_no_components_registered()
    {
        var logs = new[] { MakeLog("t1", RequestResponseType.Request, Guid.NewGuid()) };

        var warnings = ReportDiagnostics.Analyse(logs, [], false, true, null, components: []);

        Assert.DoesNotContain(warnings, w => w.Contains("saw no call"));
    }

    [Fact]
    public void Unused_component_warning_lists_count()
    {
        var components = new ITrackingComponent[]
        {
            new StubComponent("A", wasInvoked: false), new StubComponent("B", wasInvoked: false), new StubComponent("C", wasInvoked: true)
        };
        var logs = new[] { MakeLog("t1", RequestResponseType.Request, Guid.NewGuid()) };

        var warnings = ReportDiagnostics.Analyse(logs, [], false, true, null, components);

        Assert.Contains(warnings, w => w.Contains("2 tracker(s) saw no call") && w.Contains("A") && w.Contains("B"));
    }

    [Fact]
    public void Given_its_components_the_diagnostics_read_those_and_not_the_registry()
    {
        TrackingComponentRegistry.Register(new StubComponent("Registered Elsewhere", wasInvoked: false));
        var logs = new[] { MakeLog("t1", RequestResponseType.Request, Guid.NewGuid()) };

        var warnings = ReportDiagnostics.Analyse(logs, [], false, true, null, [new StubComponent("Given", wasInvoked: false)]);

        Assert.Contains(warnings, w => w.Contains("1 tracker(s) saw no call") && w.Contains("Given"));
        Assert.DoesNotContain(warnings, w => w.Contains("Registered Elsewhere"));
    }

    [Fact]
    public void Unused_component_warning_does_not_throw()
    {
        TrackingComponentRegistry.Register(new StubComponent("DB", wasInvoked: false));
        var logs = new[] { MakeLog("t1", RequestResponseType.Request, Guid.NewGuid()) };

        // This should return warnings, NOT throw
        var warnings = ReportDiagnostics.Analyse(logs, []);

        Assert.NotEmpty(warnings);
    }

    // ─── Helpers ───────────────────────────────────────────────

    private class StubComponent(string name, bool wasInvoked) : ITrackingComponent
    {
        public string ComponentName => name;
        public bool WasInvoked => wasInvoked;
        public int InvocationCount => wasInvoked ? 1 : 0;
    }

    private static RequestResponseLog MakeLog(string testId, RequestResponseType type, Guid requestResponseId) =>
        new("Test", testId, HttpMethod.Get, null, new Uri("http://svc/api"),
            [], "Svc", "Caller", type, Guid.NewGuid(), requestResponseId, false)
        {
            Timestamp = DateTimeOffset.UtcNow
        };

    private static Feature MakeFeature(string testId) =>
        new()
        {
            DisplayName = "Feature",
            Scenarios =
            [
                new Scenario { Id = testId, DisplayName = "Scenario" }
            ]
        };
    [Fact]
    public void Markers_and_user_actions_are_not_unpaired_requests()
    {
        static RequestResponseLog Log(RequestResponseType type, Guid id) =>
            new("t", "id", HttpMethod.Get, null, new Uri("http://svc/x"), [], "svc", "caller", type, Guid.NewGuid(), id, false);

        var paired = Guid.NewGuid();
        var logs = new[]
        {
            Log(RequestResponseType.Request, paired),
            Log(RequestResponseType.Response, paired),
            Log(RequestResponseType.Request, Guid.NewGuid()), // genuinely unpaired
            new RequestResponseLog("t", "id", "", "", new Uri("http://override.com"), [], "", "", RequestResponseType.Request, Guid.NewGuid(), Guid.NewGuid(), false) { IsOverrideStart = true },
            new RequestResponseLog("t", "id", "", "", new Uri("http://override.com"), [], "", "", RequestResponseType.Request, Guid.NewGuid(), Guid.NewGuid(), false) { IsOverrideEnd = true },
            new RequestResponseLog("t", "id", "Click", null, new Uri("http://web/"), [], "web", "User", RequestResponseType.Request, Guid.NewGuid(), Guid.NewGuid(), false) { IsUserAction = true },
        };

        var warnings = ReportDiagnostics.Analyse(logs, []);

        var unpaired = Assert.Single(warnings, w => w.Contains("unpaired request", StringComparison.Ordinal));
        Assert.Contains("1 unpaired", unpaired, StringComparison.Ordinal);
    }

    [Fact]
    public void Setup_action_boundary_marker_is_not_an_unpaired_request()
    {
        // StartAction() logs one marker per test with a fresh RequestResponseId and no response;
        // counting it warned about "unpaired requests" on every phase-separated run.
        var logs = new[]
        {
            new RequestResponseLog("t", "id", "", "", new Uri("http://override.com"), [], "", "", RequestResponseType.Request, Guid.NewGuid(), Guid.NewGuid(), false) { IsActionStart = true }
        };

        var warnings = ReportDiagnostics.Analyse(logs, []);

        Assert.DoesNotContain(warnings, w => w.Contains("unpaired request", StringComparison.Ordinal));
    }
}
