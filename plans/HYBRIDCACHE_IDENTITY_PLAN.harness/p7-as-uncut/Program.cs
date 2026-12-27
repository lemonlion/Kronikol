// P7 (#214): how a fetch's calls are recorded, field by field, against the same fetch when its token cannot be cancelled (the cache then runs it on
// the caller's own flow, so that recording is the one to match). Five trackers, eight kinds of caller. usage: dotnet formatter-probe.dll
using System.Diagnostics;
using Confluent.Kafka;
using Grpc.Core;
using Grpc.Core.Interceptors;
using Kronikol;
using Kronikol.Constants;
using Kronikol.Extensions.Grpc;
using Kronikol.Extensions.Kafka;
using Kronikol.Tracking;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Moq;
using Metadata = Grpc.Core.Metadata;

Console.WriteLine($"Hybrid {FileVersionInfo.GetVersionInfo(typeof(HybridCacheOptions).Assembly.Location).ProductVersion?.Split('+')[0]}, Kronikol build {typeof(RequestResponseLogger).Module.ModuleVersionId.ToString()[..8]}");
RequestResponseLogger.CaptureBackground = true;
using var never = new CancellationTokenSource();
var bare = await Host(false); var carried = await Host(true);
var cases = new (string Name, Func<Setup, CancellationToken, string, Task> Run)[]
{
    ("a request in each of two steps at once", async (s, token, id) =>
    {
        Suite.Test.Value = id; Barrier2 started = new(2), done = new(2); s.Work.Meet = started.Meet; s.Work.Part = done.Meet;
        var opened = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task Step(string name)
        {
            StepCollector.StartStep(id, "When", name, null, null); Lines.Steps[StepCollector.OpenStepOf(id) ?? -1] = name; opened.TrySetResult();
            await s.Client.GetStringAsync($"/run/{(token.CanBeCanceled ? "cancellable" : "none")}/{id}-{name}"); StepCollector.CompleteStep(id, true);
        }
        // both under one step, so each request's calls are its own sub-step's only by the trace they carry
        StepCollector.StartStep(id, "When", "both at once", null, null); Lines.Steps[StepCollector.OpenStepOf(id) ?? -1] = "both at once";
        var first = Task.Run(() => Step("one")); await opened.Task; await Task.WhenAll(first, Task.Run(() => Step("two"))); StepCollector.CompleteStep(id, true);
    }),
    ("the test itself, in a step, a focus pending", async (s, token, id) =>
    {
        Suite.Test.Value = id; TestPhaseContext.Current = TestPhase.Action; StepCollector.StartStep(id, "When", "asked", null, null); Lines.Steps[StepCollector.OpenStepOf(id) ?? -1] = "asked";
        using var ownStore = RequestResponseLogger.IsolateForTests(); DiagramFocus.Request("Name"); DiagramFocus.Response("Price"); using var trace = TrackingTraceContext.BeginTrace(out var ambient); Lines.Ambient = ambient;
        await s.Work.Run(id + "-key", token); Lines.Extra.Add($"focus left pending for the test's next call: {(DiagramFocus.ConsumePendingRequestFocus() is null ? "none" : "the request's")}"); StepCollector.CompleteStep(id, true); Lines.Of(id, keep: true);
    }),
    ("the test itself, its steps told by a fetcher", async (s, token, id) =>
    {
        Suite.Test.Value = id; Suite.StepType.Value = "GIVEN"; await s.Work.Http.GetStringAsync("/http/before"); Suite.StepType.Value = "WHEN"; await s.Work.Run(id + "-key", token);
    }),
    ("a scope begun by hand", async (s, token, id) => { using (TestIdentityScope.Begin("Test " + id, id)) await s.Work.Run(id + "-key", token); }),
    ("a message a consumer took", async (s, token, id) => { TestIdentityScope.SetFromMessage("Test " + id, id); await s.Work.Run(id + "-key", token); }),
    ("a detached hosted service", async (s, token, id) => { Suite.Test.Value = id; using (TestIdentityScope.Detach()) await s.Work.Run(id + "-key", token); }),
    ("a detached flow on a scenario's document", async (s, token, id) => { using (TestIdentityScope.Detach()) { TestIdentityScope.CurrentFlow!.Open("Test " + id, id); await s.Work.Run(id + "-key", token); TestIdentityScope.CurrentFlow!.Confirm(); } }),
    ("a fetch inside a fetch, for the test itself", async (s, token, id) => { Suite.Test.Value = id; s.Work.Nested = true; await s.Work.Run(id + "-key", token); s.Work.Nested = false; }),
    ("a fetch inside a fetch, for a request", async (s, token, id) => { Suite.Test.Value = id; s.Work.Nested = true; await s.Client.GetStringAsync($"/run/{(token.CanBeCanceled ? "cancellable" : "none")}/{id}-key"); s.Work.Nested = false; }),
};
var totals = new int[3]; var compared = 0;
foreach (var (name, run) in cases)
{
    async Task<string[]> Record(Setup s, CancellationToken token, string how)
    {
        RequestResponseLogger.Clear(); Lines.Reset(); s.Work.Meet = s.Work.Part = null;
        var id = $"{Array.FindIndex(cases, c => c.Name == name)}{how}";
        await Task.Run(() => run(s, token, id));   // a flow of its own for each
        return Lines.Of(id);
    }
    var reference = await Record(bare, default, "a"); compared += reference.Length;
    var runs = new[] { ("not carried, cancellable", await Record(bare, never.Token, "b")), ("carried, not cancellable", await Record(carried, default, "c")), ("carried, cancellable", await Record(carried, never.Token, "d")) };
    Console.WriteLine($"\n{name}: {reference.Length} lines");
    for (var i = 0; i < runs.Length; i++)
    {
        var (how, lines) = runs[i]; var missing = reference.Except(lines).Concat(lines.Except(reference)).Count(); var differ = Math.Max(reference.Except(lines).Count(), lines.Except(reference).Count()) + Math.Abs(reference.Length - lines.Length) * (missing == 0 ? 1 : 0); totals[i] += differ;
        Console.WriteLine($"  {how}: {differ} differ");
        if (differ > 0) { foreach (var l in reference.Except(lines).Take(i == 0 ? 1 : 9)) Console.WriteLine($"    wanted {l}"); foreach (var l in lines.Except(reference).Take(i == 0 ? 1 : 9)) Console.WriteLine($"    got    {l}"); }
    }
    if (args.Contains("-v")) foreach (var l in reference) Console.WriteLine("    " + l);
}
Console.WriteLine($"\nof {compared} lines: not carried, cancellable {totals[0]} differ; carried, not cancellable {totals[1]}; carried, cancellable {totals[2]}");

async Task<Setup> Host(bool carry)
{
    var b = WebApplication.CreateSlimBuilder(); b.Logging.ClearProviders(); b.WebHost.UseTestServer(); b.Services.AddHybridCache(); b.Services.AddHttpContextAccessor(); b.Services.AddSingleton<Work>();
    if (carry) b.Services.AddTestTrackingContextPropagation(); else b.Services.TryAddEnumerable(ServiceDescriptor.Singleton<IStartupFilter, TestTrackingContextStartupFilter>());
    var app = b.Build(); app.MapGet("/run/{token}/{key}", (string token, string key, Work w, HttpContext c) => w.Run(key, token == "cancellable" ? c.RequestAborted : default)); await app.StartAsync();
    var client = new HttpClient(new TestTrackingMessageHandler(new TestTrackingMessageHandlerOptions { CallerName = "Test", FixedNameForReceivingService = "Orders API", CurrentTestInfoFetcher = Suite.Fetcher }) { InnerHandler = app.GetTestServer().CreateHandler() }) { BaseAddress = new Uri("http://localhost") };
    return new(app.Services.GetRequiredService<Work>(), client);
}
record Setup(Work Work, HttpClient Client);
static class Suite
{
    public static readonly AsyncLocal<string?> Test = new(), StepType = new();
    public static (string, string) Fetcher() => Test.Value is { } id ? ("Test " + id, id) : throw new InvalidOperationException("no test on this flow");
}
class Barrier2(int n) { int _in; readonly TaskCompletionSource _all = new(); public Task Meet() { if (Interlocked.Increment(ref _in) == n) _all.SetResult(); return _all.Task.WaitAsync(TimeSpan.FromSeconds(5)); } }
class Work
{
    readonly HybridCache _cache; readonly IHttpContextAccessor _accessor; readonly CallInvoker _grpc; readonly IProducer<string, string> _kafka; readonly MessageTracker _messages;
    public HttpClient Http { get; } public Func<Task>? Meet, Part; public bool Nested;
    public Work(HybridCache cache, IHttpContextAccessor accessor)
    {
        _cache = cache; _accessor = accessor;
        Http = new HttpClient(new TestTrackingMessageHandler(new TestTrackingMessageHandlerOptions { CallerName = "Orders API", FixedNameForReceivingService = "Stock API", CurrentTestInfoFetcher = Suite.Fetcher, CurrentStepTypeFetcher = () => Suite.StepType.Value }, accessor) { InnerHandler = new Answers() }) { BaseAddress = new Uri("http://stock") };
        _grpc = new AnsweringInvoker().Intercept(new GrpcTrackingInterceptor(new GrpcTrackingOptions { CallerName = "Orders API", ServiceName = "Price API", CurrentTestInfoFetcher = Suite.Fetcher }, accessor));
        var producer = new Mock<IProducer<string, string>>(); producer.Setup(p => p.ProduceAsync(It.IsAny<string>(), It.IsAny<Message<string, string>>(), It.IsAny<CancellationToken>())).ReturnsAsync((string t, Message<string, string> m, CancellationToken _) => new DeliveryResult<string, string> { Topic = t, Message = m });
        var kafka = new KafkaTrackingOptions { CallerName = "Orders API", CurrentTestInfoFetcher = Suite.Fetcher }; _kafka = new TrackingKafkaProducer<string, string>(producer.Object, new KafkaTracker(kafka, accessor), kafka);
        _messages = new MessageTracker(new MessageTrackerOptions { CallerName = "Orders API", ServiceName = "Bus", CurrentTestInfoFetcher = Suite.Fetcher, UseHttpContextCorrelation = true }, accessor);
    }
    public async Task<string> Run(string key, CancellationToken token) => await _cache.GetOrCreateAsync(key, async ct =>
    {
        if (Nested) return await _cache.GetOrCreateAsync(key + "-inner", async inner => { await Calls(key); return "v"; }, cancellationToken: ct);
        await Calls(key); return "v";
    }, cancellationToken: token);
    async Task Calls(string key)
    {
        if (Meet is not null) await Meet(); else await Task.Yield();
        await Http.GetStringAsync("/http/" + key);
        await _grpc.AsyncUnaryCall(AnsweringInvoker.Ask, null, new CallOptions(), key);
        await _kafka.ProduceAsync("topic-" + key, new Message<string, string> { Key = "k", Value = "v" });
        _messages.TrackSendEvent("Publish", "Bus", new Uri("bus://topic/" + key), new { key });
        if (TestInfoResolver.ResolveWithSource(_accessor, Suite.Fetcher) is { } who) RequestResponseLogger.LogPair(who.Name, who.Id, "Select", new Uri("sql://db/" + key), "DB", "Orders API", source: who.Source);
        // a step started inside the fetch, the ambient trace, and what a consumer's clean-up finds: each reads state of the caller's
        if (TestInfoResolver.ResolveWithSource(_accessor, Suite.Fetcher) is { IsAttributed: true } running) { StepCollector.StartStep(running.Id, null, "inside " + key, null, null); StepCollector.CompleteStep(running.Id, true); }
        lock (Lines.Extra) Lines.Extra.Add($"ambient trace {(TrackingTraceContext.CurrentTraceId is { } t ? t == Lines.Ambient ? "the test's" : "another" : "none")}, scope's mark {(TestIdentityScope.Mark is null ? "none" : "set")}");
        TestIdentityScope.ClearMessageIdentity(); lock (Lines.Extra) Lines.Extra.Add($"when the message is done with, the scope is {TestIdentityScope.Current?.Id ?? "none"}");
        if (Part is not null) await Part();
    }
}
class Answers : HttpMessageHandler { protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct) { Lines.Sent(r.RequestUri!.AbsolutePath, n => r.Headers.TryGetValues(n, out var v) ? v.First() : null); return Task.FromResult(new HttpResponseMessage { Content = new StringContent("{\"Name\":\"a\",\"Price\":5}") }); } }
class AnsweringInvoker : CallInvoker
{
    static readonly Marshaller<string> Text = Marshallers.StringMarshaller; public static readonly Method<string, string> Ask = new(MethodType.Unary, "prices.Prices", "Get", Text, Text);
    public override AsyncUnaryCall<TResponse> AsyncUnaryCall<TRequest, TResponse>(Method<TRequest, TResponse> m, string? host, CallOptions o, TRequest r) { Lines.Sent("grpc/" + r, n => o.Headers?.FirstOrDefault(h => h.Key == n.ToLowerInvariant())?.Value); return new(Task.FromResult((TResponse)(object)"5"), Task.FromResult(new Metadata()), () => Status.DefaultSuccess, () => [], () => { }); }
    public override TResponse BlockingUnaryCall<TRequest, TResponse>(Method<TRequest, TResponse> m, string? h, CallOptions o, TRequest r) => throw new NotSupportedException();
    public override AsyncServerStreamingCall<TResponse> AsyncServerStreamingCall<TRequest, TResponse>(Method<TRequest, TResponse> m, string? h, CallOptions o, TRequest r) => throw new NotSupportedException();
    public override AsyncClientStreamingCall<TRequest, TResponse> AsyncClientStreamingCall<TRequest, TResponse>(Method<TRequest, TResponse> m, string? h, CallOptions o) => throw new NotSupportedException();
    public override AsyncDuplexStreamingCall<TRequest, TResponse> AsyncDuplexStreamingCall<TRequest, TResponse>(Method<TRequest, TResponse> m, string? h, CallOptions o) => throw new NotSupportedException();
}
static class Lines
{
    public static readonly Dictionary<int, string> Steps = []; public static Guid? Ambient; public static readonly List<string> Extra = []; static readonly List<(string What, string? Name, string? Id, string? Trace, string? Caller)> Outgoing = [];
    static string[]? _kept;
    public static void Reset() { lock (Outgoing) { _kept = null; Steps.Clear(); Extra.Clear(); Outgoing.Clear(); Ambient = null; } }
    public static void Sent(string what, Func<string, string?> header) { lock (Outgoing) Outgoing.Add((what, header(TestTrackingHttpHeaders.CurrentTestNameHeader), header(TestTrackingHttpHeaders.CurrentTestIdHeader), header(TestTrackingHttpHeaders.TraceIdHeader), header(TestTrackingHttpHeaders.CallerNameHeader))); }
    public static string[] Of(string id, bool keep = false)
    {
        if (_kept is { } already) return already;
        var logs = RequestResponseLogger.RequestAndResponseLogs; var requests = logs.Where(l => l is { CallerName: "Test", Type: RequestResponseType.Request }).ToDictionary(l => l.Uri.Segments[^1], l => l.TraceId);
        string Trace(Guid? t) => requests.FirstOrDefault(r => r.Value == t) is { Key: not null } r ? $"of the request {r.Key}" : t == Ambient && t is not null ? "the ambient one" : "its own";
        // where the report puts each call: the step path its data file gives it
        var paths = Kronikol.Reports.ReportGenerator.AttributeInteractionsToStepPaths(logs, [new Kronikol.Reports.Feature { DisplayName = "F", Scenarios = [new Kronikol.Reports.Scenario { Id = id, DisplayName = "S", Steps = StepCollector.GetSteps(id) }] }]).GetValueOrDefault(id);
        var ofTheTest = logs.Where(l => l.TestId == id && !l.IsDiagramMarker).ToList(); string Path(RequestResponseLog l) => ofTheTest.IndexOf(l) is >= 0 and var at && paths is not null && at < paths.Count ? paths[at] ?? "none" : "none";
        string Clean(string s) => s.Replace(id, "ID");
        var lines = logs.Where(l => l.CallerName != "Test").Select(l => l.IsDiagramMarker ? $"marker {l.MarkerKind} test {l.TestId}" :
            $"{l.Type} {l.CallerName} -> {l.ServiceName} {l.Method.Value} {l.Uri.AbsolutePath} | test {l.TestId} by {l.AttributionSource} | phase {l.Phase} | step {(l.OpenStep is { } s ? Steps.GetValueOrDefault(s, s == 0 ? "none of several" : "?") : "none")}{(l.OpenStepIsItsFlows ? " (its flow's)" : "")} | step path {Path(l)} | trace {Trace(l.TraceId)} | focus {string.Join("+", l.FocusFields ?? [])}");
        // the tree the steps make, each with what it stands under
        IEnumerable<string> Tree(Kronikol.Reports.ScenarioStep[]? steps, string under) => (steps ?? []).SelectMany(s => Tree(s.SubSteps, s.Text ?? "?").Prepend($"step {s.Text} under {under}")); lines = lines.Concat(Tree(StepCollector.GetSteps(id), "the scenario"));
        lock (Outgoing) { string[] all = [.. lines.Concat(Outgoing.Select(o => $"sent on {o.What}: {o.Name}/{o.Id}, caller {o.Caller}, trace {(o.Trace is null ? "none" : Trace(Guid.Parse(o.Trace)))}")).Concat(Extra).Select(Clean).Order(StringComparer.Ordinal)]; if (keep) _kept = all; return all; }
    }
}
