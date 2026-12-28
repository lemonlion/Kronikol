// What the diagnostic page and the run's console lines say about a tracker that counted nothing, and about one with no
// HttpContextAccessor, beside what really happened. One case a process: the registry, the call log, the span store and
// the span listener are all the process's.   usage: zeros <case> <output folder>
using System.Diagnostics;
using System.Net;
using System.Text.RegularExpressions;
using Kronikol;
using Kronikol.Extensions.BigQuery;
using Kronikol.Extensions.EfCore.Relational;
using Kronikol.InternalFlow;
using Kronikol.Reports;
using Kronikol.Tracking;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;

var which = args[0];
Console.OutputEncoding = new System.Text.UTF8Encoding(false);
using var ef = new EfWatch();
var folder = Path.GetFullPath(Path.Combine(args.Length > 1 ? args[1] : "out", which));
var said = new StringWriter();
var realOut = Console.Out;
var truth = "";

const string Service = "Invites API";
var tracked = new TestTrackingMessageHandlerOptions { CallerName = Service, CurrentTestInfoFetcher = Who.Fetch };

await using var stub = await Stub.Start();

switch (which)
{
    // The issue: classes that take a typed client are built, and nothing sends through them.
    case "issue":
        truth = "nothing is wrong: two typed clients were built with the classes that hold them, and no scenario needs them";
        await Run(s => { s.AddHttpClient<ProjectorClient>(); s.AddHttpClient<TokenClient>(); },
            (sp, _) => { sp.GetRequiredService<ProjectorClient>(); sp.GetRequiredService<TokenClient>(); return Task.CompletedTask; });
        break;

    // A handler in front of the tracker answers (#157, and what an interception library does): the client is used.
    case "bypassed":
        truth = "WRONG: the app sent 1 request through the client, a handler in front of the tracker answered it, no diagram shows it";
        await Run(s => s.AddHttpClient<ProjectorClient>().AddHttpMessageHandler(() => new Answering()),
            async (sp, _) => await sp.GetRequiredService<ProjectorClient>().Http.GetAsync("http://projector.test/project"));
        break;

    // The app talks to its dependency through a client of its own; the factory's client is built and unused.
    case "own-client":
        truth = "WRONG: the app sent 1 request through `new HttpClient()`, which no handler tracks";
        await Run(s => s.AddHttpClient<ProjectorClient>(),
            async (sp, _) => { sp.GetRequiredService<ProjectorClient>(); using var own = new HttpClient(); await own.GetAsync(stub.Url + "/project"); });
        break;

    // The same, in a host whose other client is used.
    case "own-client-beside-a-used-one":
        truth = "WRONG: as own-client, and another client of the host is tracked";
        await Run(s => { s.AddHttpClient<ProjectorClient>(); s.AddHttpClient<TokenClient>(); },
            async (sp, _) =>
            {
                sp.GetRequiredService<ProjectorClient>();
                await sp.GetRequiredService<TokenClient>().Http.GetAsync(stub.Url + "/token");
                using var own = new HttpClient();
                await own.GetAsync(stub.Url + "/project");
            });
        break;

    // The same, called by a test whose own client is not tracked either: nothing in the process is tracked.
    case "own-client-nothing-tracked":
        truth = "WRONG: neither the test's client nor the app's is tracked, so nothing is";
        await Run(s => s.AddHttpClient<ProjectorClient>(),
            async (sp, _) => { sp.GetRequiredService<ProjectorClient>(); using var own = new HttpClient(); await own.GetAsync(stub.Url + "/project"); },
            testClientTracked: false);
        break;

    // The app's own client has a stub in memory: no transport, so no span.
    case "own-client-in-memory":
        truth = "WRONG: as own-client, and the untracked client ends in an in-memory stub";
        await Run(s => s.AddHttpClient<ProjectorClient>(),
            async (sp, _) => { sp.GetRequiredService<ProjectorClient>(); using var own = new HttpClient(new Answering()); await own.GetAsync("http://projector.test/project"); });
        break;

    // The issue's harmless case in a host that also makes an untracked call of another kind (telemetry, a token, an SDK).
    case "issue-beside-other-traffic":
        truth = "nothing is wrong with the clients; the app also makes a call nobody asked to track (telemetry, an SDK's HTTP)";
        await Run(s => { s.AddHttpClient<ProjectorClient>(); s.AddHttpClient<TokenClient>(); },
            async (sp, _) =>
            {
                sp.GetRequiredService<ProjectorClient>();
                sp.GetRequiredService<TokenClient>();
                using var sdk = new HttpClient();
                await sdk.PostAsync(stub.Url + "/telemetry", new StringContent("{}"));
            });
        break;

    // A synchronous send goes through the handler, which forwards it without recording or counting it.
    case "sync-send":
        truth = "the client WAS used: 1 synchronous request went through the tracker, which does not record those (#69)";
        await Run(s => s.AddHttpClient<ProjectorClient>(),
            (sp, _) => { sp.GetRequiredService<ProjectorClient>().Http.Send(new HttpRequestMessage(HttpMethod.Get, stub.Url + "/project")); return Task.CompletedTask; });
        break;

    // A tracker told not to track the setup, and used only there.
    case "phase-skip":
        truth = "the tracker WAS called: 3 times, in a phase it was told not to track";
        await Run(_ => { }, (_, _) => Task.CompletedTask, beforeRequest: () =>
        {
            var tracker = new BigQueryTracker(new BigQueryTrackingMessageHandlerOptions { ServiceName = "Warehouse", CallerName = "Tests", CurrentTestInfoFetcher = Who.Fetch, TrackDuringSetup = false });
            TestPhaseContext.Current = TestPhase.Setup;
            for (var i = 0; i < 3; i++)
                tracker.LogRequest(new BigQueryOperationInfo(BigQueryOperation.Insert, "tabledata", "orders", "p", "d"), "{}");
            TestPhaseContext.Current = TestPhase.Action;
        });
        break;

    // What the warning was written for: a derived context takes its base's options, and the interceptor sits on the derived type's.
    case "ef-wrong-options":
        truth = "WRONG: the app ran 1 query on DerivedDb, which takes IdentityDb's options; the interceptor is on options built for DerivedDb";
        await Run(s =>
            {
                s.AddDbContext<IdentityDb>(o => o.UseSqlite("Data Source=:memory:"));
                s.AddDbContext<DerivedDb>(o => o.UseSqlite("Data Source=:memory:").WithSqlTestTracking(Sql("Identity Database")));
            },
            async (sp, _) =>
            {
                sp.GetRequiredService<DbContextOptions<DerivedDb>>();
                await sp.GetRequiredService<DerivedDb>().Database.ExecuteSqlRawAsync("select 1");
            });
        break;

    // The same as the wiki writes it. Nothing ever builds the derived type's options, so there is no interceptor to find quiet.
    case "ef-wiki-pitfall":
        truth = "WRONG: as ef-wrong-options, and nothing builds the options the interceptor would be on, so none was ever made";
        await Run(s =>
            {
                s.AddDbContext<IdentityDb>(o => o.UseSqlite("Data Source=:memory:"));
                s.AddSqlTestTracking(Sql("Identity Database"));
                s.AddDbContext<DerivedDb>((sp, o) => o.UseSqlite("Data Source=:memory:").WithSqlTestTracking(sp));
            },
            async (sp, _) => await sp.GetRequiredService<DerivedDb>().Database.ExecuteSqlRawAsync("select 1"));
        break;

    // A stub in front of the tracker that writes what it answered into the log itself, as its suite has to.
    case "hand-recorded":
        truth = "nothing is wrong: a stub in front of the tracker answered 1 request and recorded it, so its diagram shows it";
        await Run(s => s.AddHttpClient<ProjectorClient>().AddHttpMessageHandler(() => new RecordingByHand()),
            async (sp, _) => await sp.GetRequiredService<ProjectorClient>().Http.GetAsync("http://projector.test/project"));
        break;

    // The harmless twin: a context the request resolves and does not query.
    case "ef-unused":
        truth = "nothing is wrong: the request resolves AuditDb with its repository and runs no command on it";
        await Run(s => s.AddDbContext<AuditDb>(o => o.UseSqlite("Data Source=:memory:").WithSqlTestTracking(Sql("Audit Database"))),
            (sp, _) => sp.GetRequiredService<AuditDb>().Model is null ? throw new InvalidOperationException() : Task.CompletedTask);
        break;

    // No accessor, in a host that carries the identity in a scope.
    case "no-accessor-scope":
        truth = "nothing is wrong: the interceptor has no accessor and its call is in the scenario, found by the host's scope";
        await Run(s => { s.AddTestTrackingContextPropagation(); s.AddDbContext<AuditDb>(o => o.UseSqlite("Data Source=:memory:").WithSqlTestTracking(Sql("Audit Database"))); },
            async (sp, _) => await sp.GetRequiredService<AuditDb>().Database.ExecuteSqlRawAsync("select 1"));
        break;

    // No accessor and no scope: the call is lost. What would Kronikol have read by itself?
    case "no-accessor-lost":
        truth = "WRONG: the interceptor has no accessor, nothing else names the scenario, its call is dropped";
        await Run(s => s.AddDbContext<AuditDb>(o => o.UseSqlite("Data Source=:memory:").WithSqlTestTracking(Sql("Audit Database"))),
            async (sp, _) =>
            {
                var own = new HttpContextAccessor().HttpContext?.Request.Headers["test-tracking-current-test-id"].ToString();
                said.WriteLine($"[probe] an accessor made on the spot reads the test id: {own ?? "<nothing>"}");
                await sp.GetRequiredService<AuditDb>().Database.ExecuteSqlRawAsync("select 1");
            });
        break;

    // An accessor, and a call from a thread that inherits nothing: the call is lost.
    case "accessor-lost":
        truth = "WRONG: the interceptor holds an accessor, and its call, made where no request is current, is dropped";
        await Run(s =>
            {
                s.AddSqlTestTracking(Sql("Audit Database"));
                s.AddDbContext<AuditDb>((sp, o) => o.UseSqlite("Data Source=:memory:").WithSqlTestTracking(sp));
            },
            (sp, _) =>
            {
                var done = new TaskCompletionSource();
                var db = sp.GetRequiredService<AuditDb>();
                ThreadPool.UnsafeQueueUserWorkItem(_ => { db.Database.ExecuteSqlRaw("select 1"); done.SetResult(); }, null);
                return done.Task;
            });
        break;

    // A component of the suite's own that says nothing about an accessor (the issue's second half).
    case "own-component":
        truth = "nothing is wrong: the suite's own component takes its scenario from the event, and never mentions an accessor";
        await Run(_ => { }, (_, _) => Task.CompletedTask, beforeRequest: () => TrackingComponentRegistry.Register(new ProjectionConsumer()));
        break;

    // Two maps, one client named by each: the page warns of the one its port named.
    case "port-mapped":
        truth = "nothing is wrong: TokenClient is named by its client name and ProjectorClient by its port";
        tracked.ClientNamesToServiceNames["TokenClient"] = "Token Service";
        tracked.PortsToServiceNames[new Uri(stub.Url).Port] = "Projector";
        await Run(s => { s.AddHttpClient<ProjectorClient>(); s.AddHttpClient<TokenClient>(); },
            async (sp, _) =>
            {
                await sp.GetRequiredService<ProjectorClient>().Http.GetAsync(stub.Url + "/project");
                await sp.GetRequiredService<TokenClient>().Http.GetAsync(stub.Url + "/token");
            });
        break;

    // A user action is one record by design; the console's rule knows that.
    case "user-action":
        truth = "nothing is wrong: a click is one record by design, with no response";
        await Run(_ => { }, (_, _) => Task.CompletedTask, beforeRequest: () => RequestResponseLogger.Log(new RequestResponseLog(
            "An invite is read", "t1", "Click \"Accept\"", null, new Uri("ui://page/accept"), [], Service, "User", RequestResponseType.Request, Guid.NewGuid(), Guid.NewGuid(), false) { IsUserAction = true }));
        break;

    // Start-up work kept as background: the unknown id is nobody's by definition; the console's rule knows that.
    case "background-kept":
        truth = "nothing is wrong: start-up work is kept as background, as asked (CaptureBackground)";
        RequestResponseLogger.CaptureBackground = true;
        await Run(_ => { }, (_, _) => Task.CompletedTask, beforeHost: () =>
            new BigQueryTracker(new BigQueryTrackingMessageHandlerOptions { ServiceName = "Warehouse", CallerName = Service })
                .LogRequest(new BigQueryOperationInfo(BigQueryOperation.Create, "table", "orders", "p", "d"), "{}"));
        break;

    // A host per test class, five clients each, none used: what the console prints.
    case "many-hosts":
        truth = "nothing is wrong: 40 hosts each built 5 clients nothing uses";
        await Run(_ => { }, (_, _) => Task.CompletedTask, beforeRequest: () =>
        {
            for (var host = 0; host < 40; host++)
            {
                var services = new ServiceCollection();
                for (var c = 0; c < 5; c++) services.AddHttpClient("Client" + c);
                services.TrackDependenciesForDiagrams(tracked);
                var factory = services.BuildServiceProvider().GetRequiredService<IHttpClientFactory>();
                for (var c = 0; c < 5; c++) factory.CreateClient("Client" + c);
            }
        });
        break;

    // An interceptor made in AddDbContext's options: one a scope, so one a request. "many-scopes" was written as a healthy
    // case; the prototype's warning showed that it loses every call, as "no-accessor-lost" does.
    case "many-scopes" or "many-scopes-healthy":
        truth = which == "many-scopes"
            ? "WRONG: 3,000 scopes each ran a query on their own context, and every call is dropped for want of an accessor"
            : "nothing is wrong: 3,000 scopes each ran a query on their own context, all recorded";
        await Run(s => s.AddDbContext<AuditDb>(o => o.UseSqlite("Data Source=:memory:").WithSqlTestTracking(
                which == "many-scopes" ? Sql("Audit Database") : Sql("Audit Database") with { HttpContextAccessor = new HttpContextAccessor() })),
            async (sp, _) =>
            {
                for (var i = 0; i < 3000; i++)
                {
                    await using var scope = sp.CreateAsyncScope();
                    await scope.ServiceProvider.GetRequiredService<AuditDb>().Database.ExecuteSqlRawAsync("select 1");
                }
            });
        break;

    default: throw new ArgumentException(which);
}

SqlTrackingInterceptorOptions Sql(string name) => new() { ServiceName = name, CallerName = Service, CurrentTestInfoFetcher = Who.Fetch };

async Task Run(Action<IServiceCollection> services, Func<IServiceProvider, HttpContext, Task> endpoint, bool testClientTracked = true, Action? beforeRequest = null, Action? beforeHost = null)
{
    beforeHost?.Invoke();
    var builder = WebApplication.CreateBuilder();
    builder.Logging.ClearProviders();
    builder.WebHost.UseTestServer();
    services(builder.Services);
    builder.Services.TrackDependenciesForDiagrams(tracked);
    await using var app = builder.Build();
    app.MapGet("/invites/1", async ctx => { await endpoint(ctx.RequestServices, ctx); await ctx.Response.WriteAsync("{\"id\":1}"); });
    await app.StartAsync();

    var started = DateTime.UtcNow;
    Who.Is(("An invite is read", "t1"));
    beforeRequest?.Invoke();
    HttpMessageHandler chain = app.GetTestServer().CreateHandler();
    if (testClientTracked)
        chain = new TestTrackingMessageHandler(new TestTrackingMessageHandlerOptions { CallerName = "Tests", FixedNameForReceivingService = Service, CurrentTestInfoFetcher = Who.Fetch }) { InnerHandler = chain };
    using (var client = new HttpClient(chain) { BaseAddress = new Uri("http://localhost") })
        (await client.GetAsync("/invites/1")).EnsureSuccessStatusCode();

    var features = new[] { new Feature { DisplayName = "Invites", Scenarios = [new Scenario { Id = "t1", DisplayName = "An invite is read", Result = ExecutionResult.Passed }] } };
    Console.SetOut(said);
    ReportGenerator.CreateStandardReportsWithDiagrams(features, started, DateTime.UtcNow, new ReportConfigurationOptions
    {
        ReportsFolderPath = folder, DiagnosticMode = true, GenerateComponentDiagram = false, GenerateSpecificationsReport = false,
        GenerateSpecificationsData = false, GenerateServiceCard = false, WriteAgentInstructions = false, WriteQueryScript = false,
        GenerateLabsReport = false, GenerateHistoryFragment = false, WriteHistoryLedger = false, WriteRunSummaryToConsole = false
    });
    Console.SetOut(realOut);
}

Console.WriteLine($"##### {which}");
Console.WriteLine($"truth    {truth}");
foreach (var line in said.ToString().Split('\n').Select(l => l.Trim()).Where(l => l.Contains("tracking component") || l.Contains("tracker") || l.Contains("never reached") || l.Contains(" lost the calls ") || l.Contains("none reached") || l.Contains("without Kronikol's interceptor") || l.Contains("left calls out") || l.Contains("unpaired") || l.Contains("orphaned") || l.StartsWith("[probe]")))
    Console.WriteLine($"console  {(line.Length > 420 ? $"{line[..420]}… ({line.Length:N0} characters)" : line)}");
var html = File.ReadAllText(Path.Combine(folder, "DiagnosticReport.html"));
foreach (Match warned in Regex.Matches(html, "<h[23] class=.warn.>(⚠ (?:\\d+ (?:Unpaired|Orphaned)|Unmatched)[^<]*)</h[23]>.*?(?=<h[23]|</body>)", RegexOptions.Singleline))
    Console.WriteLine($"page     {warned.Groups[1].Value} :: {string.Join(" / ", Regex.Matches(warned.Value, "<(?:tr><td|li)>(.*?)</(?:tr|li)>", RegexOptions.Singleline).Take(3).Select(m => WebUtility.HtmlDecode(Regex.Replace(m.Groups[1].Value.Replace("</td><td>", " | "), "<[^>]+>", ""))))}");
Console.WriteLine($"page     ({html.Length:N0} characters, {Regex.Matches(html, "<tr>").Count:N0} rows)");
var from = html.IndexOf("<h2>Tracking Components</h2>", StringComparison.Ordinal);
var text = from < 0 ? "(no Tracking Components section)" : html[from..];
text = Regex.Replace(text, "</(tr|p|li|h2|h3|table)>", "\n");
text = Regex.Replace(text, "</t[dh]><t[dh]>", " | ");
text = WebUtility.HtmlDecode(Regex.Replace(text, "<[^>]+>", ""));
foreach (var line in text.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0 && !Regex.IsMatch(l, "^([6-9]|\\d{2,}) \\| \\d+ \\| .$")).Take(24))
    Console.WriteLine($"page     {(line.Length > 210 ? line[..210] + "…" : line)}");
var logs = RequestResponseLogger.RequestAndResponseLogs;
foreach (var g in logs.Where(l => l.Type == RequestResponseType.Request && !string.IsNullOrEmpty(l.ServiceName)).GroupBy(l => $"{l.CallerName} -> {l.ServiceName}"))
    Console.WriteLine($"recorded {g.Key}: {g.Count()}");
// The issue's rule: an HTTP client span with no tracked call around it.
var spans = InternalFlowSpanStore.GetSpans();
var byId = spans.GroupBy(s => s.SpanId.ToString()).ToDictionary(g => g.Key, g => g.First());
var calls = logs.Select(l => l.ActivitySpanId).Where(i => i is not null).ToHashSet();
var http = spans.Where(s => s.Source.Name == "System.Net.Http" || s.OperationName == "System.Net.Http.HttpRequestOut").ToArray();
var loose = http.Where(s => !calls.Contains(s.SpanId.ToString())).ToArray();
Console.WriteLine($"spans    {spans.Length} kept, {http.Length} of HttpClient, {loose.Length} with no tracked call of its own{string.Concat(loose.Select(s => " " + s.GetTagItem("url.full")))}");
Console.WriteLine($"rule     the issue's: {(loose.Length > 0 ? "\"likely a misconfiguration\"" : "says only what is known")}");

Console.WriteLine($"ef       {(ef.Ran.IsEmpty ? "EF Core ran no command" : "EF Core ran: " + string.Join(", ", ef.Ran.Select(r => $"{r.Value} on {r.Key}")))}; the trackers saw {TrackingComponentRegistry.GetRegisteredComponents().OfType<SqlTrackingInterceptor>().Sum(i => i.InvocationCount)}");

// What EF Core says it ran, by context, whoever is listening: its own diagnostic event, for this event alone.
sealed class EfWatch : IObserver<DiagnosticListener>, IObserver<KeyValuePair<string, object?>>, IDisposable
{
    private const string Executing = "Microsoft.EntityFrameworkCore.Database.Command.CommandExecuting";
    private readonly IDisposable _all;
    public System.Collections.Concurrent.ConcurrentDictionary<string, int> Ran { get; } = new();
    public EfWatch() => _all = DiagnosticListener.AllListeners.Subscribe(this);
    public void OnNext(DiagnosticListener listener) { if (listener.Name == "Microsoft.EntityFrameworkCore") listener.Subscribe(this, name => name == Executing); }
    public void OnNext(KeyValuePair<string, object?> e)
    {
        if (e.Key == Executing && e.Value is Microsoft.EntityFrameworkCore.Diagnostics.CommandEventData { Context: { } context })
            Ran.AddOrUpdate(context.GetType().Name, 1, (_, n) => n + 1);
    }
    public void OnError(Exception error) { }
    public void OnCompleted() { }
    public void Dispose() => _all.Dispose();
}
static class Who
{
    private static readonly AsyncLocal<(string, string)?> Now = new();
    public static void Is((string, string) test) => Now.Value = test;
    public static readonly Func<(string Name, string Id)> Fetch = () => Now.Value ?? throw new InvalidOperationException("no test is running here");
}
class ProjectorClient(HttpClient http) { public HttpClient Http => http; }
class TokenClient(HttpClient http) { public HttpClient Http => http; }
class IdentityDb : DbContext { public IdentityDb(DbContextOptions<IdentityDb> options) : base(options) { } }    // the framework's
class DerivedDb(DbContextOptions<IdentityDb> options) : IdentityDb(options);                                     // the application's
class AuditDb(DbContextOptions<AuditDb> options) : DbContext(options);
class ProjectionConsumer : ITrackingComponent
{
    public string ComponentName => "ProjectionConsumer (Invites)";
    public bool WasInvoked => true;
    public int InvocationCount => 4;
}
class RecordingByHand : DelegatingHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var (name, id) = TestInfoResolver.Resolve(new HttpContextAccessor(), Who.Fetch)!.Value;
        RequestResponseLogger.LogPair(name, id, request.Method, request.RequestUri!, "Projector", "Invites API", statusCode: HttpStatusCode.OK);
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{}") });
    }
}
class Answering : DelegatingHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
        Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{}") });
}
sealed class Stub(WebApplication app, string url) : IAsyncDisposable
{
    public string Url => url;
    public static async Task<Stub> Start()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseKestrel(k => k.Listen(IPAddress.Loopback, 0));
        var app = builder.Build();
        app.MapFallback(() => "{}");
        await app.StartAsync();
        return new Stub(app, app.Urls.First());
    }
    public async ValueTask DisposeAsync() => await app.DisposeAsync();
}
