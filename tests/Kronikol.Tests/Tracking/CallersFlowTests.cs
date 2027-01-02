using System.Net;
using System.Reflection;
using System.Text.RegularExpressions;
using Kronikol.Tests.Tool;
using Kronikol.Tracking;

namespace Kronikol.Tests.Tracking;

/// <summary>
/// Work a library does on a flow of its own, without its caller's execution context (#214): what that flow is given of its
/// caller's, and where a suite's own lookups are asked for it. These cut the flow themselves, as Microsoft's default HybridCache
/// does, and need no cache; <c>Kronikol.Tests.HybridCache</c> holds the cache to the same.
/// </summary>
[Collection("DiagramsFetcher")]
public class CallersFlowTests
{
    private static readonly string Id = "callers-flow-" + Guid.NewGuid().ToString("N");

    private sealed record Ambient(Action Set, Func<object?> Read, Func<object?> Wanted);

    /// <summary>Every value of Kronikol's own that follows a flow: how one gets there, how it is read, and what is read then.</summary>
    private static readonly Dictionary<string, Ambient> Values = new()
    {
        ["TestIdentityScope.CurrentIdentity"] = Same(() => TestIdentityScope.Begin("A test", Id), () => TestIdentityScope.Current),
        ["TestIdentityScope.CurrentMark"] = Same(() => TestIdentityScope.Begin("A test", Id), () => TestIdentityScope.Mark),
        ["TestIdentityScope.CurrentInboundTrace"] = Same(() => TestIdentityScope.Begin("A test", Id, Guid.NewGuid()), () => TestIdentityScope.InboundTrace),
        ["TestIdentityScope.Flow"] = Same(() => TestIdentityScope.Detach(), () => TestIdentityScope.CurrentFlow),
        // Seen by what a consumer's clean-up does: it takes away a message's identity and leaves a scope's.
        ["TestIdentityScope.FromMessage"] = new(() => TestIdentityScope.SetFromMessage("A test", Id), () =>
        {
            var before = TestIdentityScope.Current?.Id;
            TestIdentityScope.ClearMessageIdentity();
            return (before, TestIdentityScope.Current?.Id);
        }, () => (Id, (string?)null)),
        ["TestPhaseContext.CurrentPhase"] = Same(() => TestPhaseContext.Current = TestPhase.Action, () => TestPhaseContext.Current),
        ["StepCollector.FlowStep"] = Same(() => StepCollector.StartStep(Id, "When", "asked", null, null), () => (StepCollector.OpenStepOf(Id, out var isItsFlows), isItsFlows)),
        ["TrackingTraceContext.Current"] = Same(() => TrackingTraceContext.BeginTrace(), () => TrackingTraceContext.CurrentTraceId),
        ["RequestResponseLogger.IsolatedStore"] = Same(() =>
        {
            RequestResponseLogger.IsolateForTests();
            RequestResponseLogger.LogPair("A test", Id, "Select", new Uri("sql://db/isolated"), "DB", "API");
        }, () => RequestResponseLogger.RequestAndResponseLogs.Count(l => l.Uri.AbsolutePath == "/isolated")),
        // Read once: the next call takes it.
        ["DiagramFocus.PendingRequestFocus"] = new(() => DiagramFocus.Request("Name"), () => DiagramFocus.ConsumePendingRequestFocus()?.Single(), () => "Name"),
        ["DiagramFocus.PendingResponseFocus"] = new(() => DiagramFocus.Response("Price"), () => DiagramFocus.ConsumePendingResponseFocus()?.Single(), () => "Price")
    };

    private static Ambient Same(Action set, Func<object?> read) => new(set, read, read);

    public static TheoryData<string> ValueNames => new(Values.Keys);

    [Theory]
    [MemberData(nameof(ValueNames))]
    public Task A_flow_given_its_callers_has_every_ambient_value(string name) => OnAFlowOfItsOwn(async () =>
    {
        var value = Values[name];
        value.Set();
        var wanted = value.Wanted();
        var flow = CallersFlow.Capture(null);

        Assert.NotEqual(wanted, await Cut(value.Read)); // it is not there by itself
        Assert.Equal(wanted, await Cut(() =>
        {
            flow.Resume();
            return value.Read();
        }));
    });

    [Fact]
    public void Every_value_that_follows_a_flow_is_in_the_theory_above() =>
        Assert.Equal(StaticFieldsOf(typeof(FlowValue<>)), Values.Keys.Order(StringComparer.Ordinal));

    /// <summary>
    /// An ambient value left an <see cref="AsyncLocal{T}"/> is one no work done elsewhere is given. Each has a reason here; a new
    /// one is either a <see cref="FlowValue{T}"/> or named with its own.
    /// </summary>
    [Fact]
    public void Every_AsyncLocal_of_the_core_is_carried_or_named_with_its_reason()
    {
        const string writing = "belongs to writing a report, which no fetch does";
        const string forTests = "is set by Kronikol's own tests of a report's readers and writers";
        var left = new Dictionary<string, string>
        {
            ["CallersFlow.Given"] = "is what the others are given by",
            ["CompressedPage.PieceBytesOverride"] = forTests,
            ["HistoryHost.ForTests"] = forTests,
            ["HistoryLedger.ReadCounter"] = forTests,
            ["HistoryLedger.ReloadCounter"] = forTests,
            ["HistoryLedgerWriter.BeforeWritingOver"] = forTests,
            ["HistoryLock.InPlaceOfWaiting"] = forTests,
            ["InteractionShape.HeadCounter"] = forTests,
            ["JsonWindow.CapForTests"] = forTests,
            ["ReportDiagnosticsScope.ActiveCollector"] = writing,
            ["ReportGenerator.ActiveReportsDirectory"] = writing,
            ["ReportGenerator.AfterOutputsForTests"] = forTests,
            ["ReportScanner.WindowCapForTests"] = forTests,
            ["ReportSnapshot.MemoryLimitForTests"] = forTests,
            ["RunEndOutput.Active"] = writing,
            ["RunFileCollector.Active"] = writing,
            ["RunRotation.RefusedForTests"] = forTests,
            ["RunSuite.AnswerForTests"] = forTests
        };

        Assert.Equal(left.Keys.Order(StringComparer.Ordinal), StaticFieldsOf(typeof(AsyncLocal<>)));
    }

    /// <summary>What each asks a suite's lookup in, given one to ask.</summary>
    private static readonly Dictionary<string, Func<Func<string>, Task>> AskedBy = new()
    {
        ["every tracker, for the test"] = lookup =>
        {
            TestInfoResolver.ResolveWithSource(null, () => ("A test", lookup()));
            return Task.CompletedTask;
        },
        ["CreateHttpFallbackFetcher, for the test"] = lookup =>
        {
            TestInfoResolver.CreateHttpFallbackFetcher(null, () => ("A test", lookup()))();
            return Task.CompletedTask;
        },
        ["the HTTP handler, for the type of the step"] = lookup => Send(new TestTrackingMessageHandler(new TestTrackingMessageHandlerOptions
        {
            CallerName = "Test",
            CurrentTestInfoFetcher = () => ("A test", Id),
            CurrentStepTypeFetcher = lookup
        }) { InnerHandler = new Answers() }),
        ["DeferredLogFlushHandler, for the test"] = async lookup =>
        {
            PendingRequestResponseLogs.Enqueue(new PendingLogEntry("Svc", "Caller", "Op", null, null, new Uri("mock://svc/op")));
            await Send(new DeferredLogFlushHandler(() => ("A test", lookup())) { InnerHandler = new Answers() });
        },
        ["an assertion, for the test's id"] = lookup => WithTestIdResolver(lookup, () => Track.That(() => Assert.True(true))),
        ["a woven step, for the test's id"] = lookup => WithTestIdResolver(lookup, () =>
        {
            StepCollector.StartStep(null, "woven", null, null);
            StepCollector.CompleteStep(true);
        }),
        ["a step's phase, for whether this flow is the test's"] = lookup => WithTestIdResolver(lookup, () => StepCollector.StartStep(Id, "Given", "by id", null, null))
    };

    public static TheoryData<string> WhoAsks => new(AskedBy.Keys);

    /// <summary>
    /// A framework knows its running test by the context it runs it in, so in any other flow its lookup throws or answers nothing.
    /// </summary>
    [Theory]
    [MemberData(nameof(WhoAsks))]
    public Task A_suites_lookup_is_asked_where_the_caller_was(string who) => OnAFlowOfItsOwn(async () =>
    {
        Framework.Value = "the caller's test";
        var flow = CallersFlow.Capture(null);

        Assert.Equal(["the caller's test"], (await Cut(() => Seen(who, flow))).Distinct());
    });

    [Fact]
    public Task Work_inside_work_asks_where_the_first_caller_was() => OnAFlowOfItsOwn(async () =>
    {
        const string who = "every tracker, for the test";
        Framework.Value = "the caller's test";
        var outer = CallersFlow.Capture(null);

        var (cut, inherited) = await Cut(async () =>
        {
            outer.Resume();
            var inner = CallersFlow.Capture(null);
            return (await Cut(() => Seen(who, inner)), await Seen(who, inner));
        });

        Assert.Equal(["the caller's test"], cut);
        Assert.Equal(["the caller's test"], inherited);
    });

    /// <summary>
    /// Work that did run on its caller's flow is a test's own code, which can move on, into a step of its own for one. It asks as
    /// it always did, where it is.
    /// </summary>
    [Theory]
    [MemberData(nameof(WhoAsks))]
    public Task Work_that_inherited_its_callers_flow_asks_in_its_own(string who) => OnAFlowOfItsOwn(async () =>
    {
        Framework.Value = "the caller's test";
        var flow = CallersFlow.Capture(null);

        Assert.Equal(["what the work moved on to"], (await Seen(who, flow, then: () => Framework.Value = "what the work moved on to")).Distinct());
    });

    [Fact]
    public Task A_caller_that_stopped_its_context_from_flowing_gives_nothing() => OnAFlowOfItsOwn(async () =>
    {
        TestPhaseContext.Current = TestPhase.Action;
        CallersFlow flow;
        using (ExecutionContext.SuppressFlow())
            flow = CallersFlow.Capture(null);

        Assert.Equal((null, TestPhase.Unknown), await Cut(() =>
        {
            flow.Resume();
            return (CallersFlow.Current, TestPhaseContext.Current);
        }));
    });

    /// <summary>
    /// A library can run the work on its caller's flow after all, there and then. That flow is then given back what it had, and
    /// keeps what the work itself changed in it.
    /// </summary>
    [Fact]
    public Task A_callers_own_flow_is_given_back() => OnAFlowOfItsOwn(async () =>
    {
        await Cut(() =>
        {
            CallersFlow.Capture(null).Resume();
            var outer = CallersFlow.Current;
            Assert.NotNull(outer);

            var flow = CallersFlow.Capture(null);
            flow.Resume();
            Assert.Same(flow, CallersFlow.Current);
            TestPhaseContext.Current = TestPhase.Setup;
            flow.Leave();

            Assert.Same(outer, CallersFlow.Current);
            Assert.Equal(TestPhase.Setup, TestPhaseContext.Current);
            flow.Leave(); // a flow it was not given to is not touched
            Assert.Same(outer, CallersFlow.Current);
            return 0;
        });
    });

    /// <summary>
    /// Asking is the only thing done in the caller's context, and nothing of it is left behind: the application's code must not
    /// find there what it does not find in production.
    /// </summary>
    [Fact]
    public Task Nothing_of_the_callers_own_is_left_behind_by_asking() => OnAFlowOfItsOwn(async () =>
    {
        Framework.Value = "the caller's test";
        var flow = CallersFlow.Capture(null);

        Assert.Null(await Cut(() =>
        {
            flow.Resume();
            CallersFlow.Ask(() => Framework.Value);
            Assert.Throws<InvalidOperationException>(() => CallersFlow.Ask<string>(() => throw new InvalidOperationException()));
            return Framework.Value;
        }));
    });

    /// <summary>
    /// A lookup asked directly answers nothing in work done elsewhere, and nothing says so. So that a new reader cannot be one,
    /// every lookup a suite hands Kronikol is asked by <see cref="CallersFlow.Ask{T}"/>.
    /// </summary>
    [Fact]
    public void No_code_asks_a_suites_lookup_itself()
    {
        var src = Path.Combine(BuiltTool.RepoRoot, "src");
        var asked = new Regex(@"\b\w*(?:TestInfoFetcher|TestInfoFallback|StepTypeFetcher|TestIdResolver)\b\s*[!?]?\s*(?:\.\s*Invoke\s*)?\(", RegexOptions.IgnoreCase);
        var files = Directory.EnumerateFiles(src, "*.cs", SearchOption.AllDirectories)
            .Where(f => !Regex.IsMatch(f, @"[\\/](bin|obj)[\\/]"))
            .Select(f => (Path: Path.GetRelativePath(src, f).Replace('\\', '/'), Lines: File.ReadAllLines(f))).ToArray();
        Assert.Contains(files, f => f.Lines.Any(l => l.Contains("CallersFlow.Ask(", StringComparison.Ordinal))); // it looks at the right thing

        var offenders = files.SelectMany(f => f.Lines.Select((line, i) => (Where: $"{f.Path}:{i + 1}", Line: line.Trim())))
            .Where(l => !l.Line.StartsWith("//", StringComparison.Ordinal) && asked.IsMatch(l.Line))
            .Select(l => $"{l.Where}: {l.Line}").ToArray();

        Assert.True(offenders.Length == 0, "ask by CallersFlow.Ask, so that work done on a flow of its own finds its caller's test:\n" + string.Join("\n", offenders));
    }

    // ─── What stands in for a framework, and for a library that cuts its caller's flow ──────────

    private static readonly AsyncLocal<string?> Framework = new();

    /// <summary>What the lookup found, each time <paramref name="who"/> asked it in work that was given this flow.</summary>
    private static async Task<string?[]> Seen(string who, CallersFlow flow, Action? then = null)
    {
        flow.Resume();
        then?.Invoke();
        var seen = new List<string?>();
        await AskedBy[who](() =>
        {
            seen.Add(Framework.Value);
            return Framework.Value ?? throw new InvalidOperationException("No test runs in this flow.");
        });
        return [.. seen];
    }

    private static async Task Send(DelegatingHandler handler)
    {
        using var client = new HttpClient(handler);
        await client.GetAsync("http://stock/", TestContext.Current.CancellationToken);
    }

    private static Task WithTestIdResolver(Func<string> lookup, Action work)
    {
        var before = Track.TestIdResolver;
        Track.TestIdResolver = lookup;
        try
        {
            work();
        }
        finally
        {
            Track.TestIdResolver = before;
        }

        return Task.CompletedTask;
    }

    private static Task OnAFlowOfItsOwn(Func<Task> fact) => Task.Run(fact);

    private static Task<T> Cut<T>(Func<T> work) => Cut(() => Task.FromResult(work()));

    private static Task<T> Cut<T>(Func<Task<T>> work)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        ThreadPool.UnsafeQueueUserWorkItem(_ => Run(), null);
        return done.Task;

        async void Run()
        {
            try
            {
                done.SetResult(await work());
            }
            catch (Exception e)
            {
                done.SetException(e);
            }
        }
    }

    private static IEnumerable<string> StaticFieldsOf(Type slot) => typeof(CallersFlow).Assembly.GetTypes()
        .SelectMany(t => t.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
        .Where(f => f.FieldType.IsGenericType && f.FieldType.GetGenericTypeDefinition() == slot)
        .Select(f => $"{f.DeclaringType!.Name}.{f.Name}").Order(StringComparer.Ordinal);

    private sealed class Answers : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
    }
}
