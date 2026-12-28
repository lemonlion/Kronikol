// A framework Kronikol has no adapter for: the suite tells the HTTP handler its step type through CurrentStepTypeFetcher.
// Prints, per shape, whether the test got a Setup/Action boundary and what stands before it.
using System.Net;
using Kronikol.Tracking;

string testId = "", step = "";
HttpClient Client(string service) => new(new TestTrackingMessageHandler(new TestTrackingMessageHandlerOptions
{
    CallerName = "Test",
    FixedNameForReceivingService = service,
    CurrentTestInfoFetcher = () => (testId, testId),
    CurrentStepTypeFetcher = () => step.Length == 0 ? null : step,
}) { InnerHandler = new Answers() });
var messages = new MessageTracker(new MessageTrackerOptions { ServiceName = "Seeds", CallerName = "Test", CurrentTestInfoFetcher = () => (testId, testId) });

async Task Call(HttpClient client, string type, string path) { step = type; await client.GetAsync($"http://svc.test/{path}"); }
void Seed(string type) { step = type; messages.TrackSendEvent("Seed", "Seeds", new Uri("bus://seeds/seed"), new { }); }

async Task Shape(string name, Func<Task> body)
{
    testId = name; TestPhaseContext.Reset();
    await body();
    var logs = RequestResponseLogger.RequestAndResponseLogs.Where(l => l.TestId == name).ToArray();
    var at = Array.FindIndex(logs, l => l.IsActionStart);
    static string Path(RequestResponseLog l) => l.Uri.AbsolutePath.Trim('/');
    var before = logs.Take(Math.Max(at, 0)).Where(l => l.Type == RequestResponseType.Request && !l.IsDiagramMarker).Select(Path);
    Console.WriteLine($"{name,-66} {(at < 0 ? "no boundary" : "boundary, before it: " + string.Join(", ", before))}");
}

using var one = Client("Service");
using var arrange = Client("Setup API");
using var act = Client("Service");
await Shape("F1 one client: Given calls, When calls", async () => { await Call(one, "GIVEN", "given"); await Call(one, "WHEN", "when"); });
await Shape("F2 the same client, the next test", async () => { await Call(one, "GIVEN", "given"); await Call(one, "WHEN", "when"); });
await Shape("F3 two clients: one arranges, the other acts", async () => { await Call(arrange, "GIVEN", "given"); await Call(act, "WHEN", "when"); });
await Shape("F4 the Given seeds without the client, When calls", async () => { Seed("GIVEN"); await Call(one, "WHEN", "when"); });
await Shape("F5 a hook seeds before any step, When calls", async () => { Seed(""); await Call(one, "WHEN", "when"); });
await Shape("F6 When, Then, Given, When", async () => { await Call(one, "WHEN", "when1"); await Call(one, "THEN", "then"); await Call(one, "GIVEN", "given"); await Call(one, "WHEN", "when2"); });
await Shape("F7 no Given: When seeds without the client, Then, When", async () => { Seed("WHEN"); await Call(one, "THEN", "then"); await Call(one, "WHEN", "when2"); });
await Shape("F8 Given on one client, When without either, Then on the other", async () => { await Call(arrange, "GIVEN", "given"); Seed("WHEN"); await Call(act, "THEN", "then"); });
await Shape("F9 a hook calls while the fetcher still says THEN, Given, When", async () => { await Call(one, "THEN", "hook"); await Call(one, "GIVEN", "given"); await Call(one, "WHEN", "when"); });
await Shape("F10 Given on one client, When on the other, Then on the first", async () => { await Call(arrange, "GIVEN", "given"); await Call(act, "WHEN", "when"); await Call(arrange, "THEN", "then"); });

// What the wiki offers such a framework: it starts its steps itself through the public StepCollector, and its clients ask nobody.
using var plain = new HttpClient(new TestTrackingMessageHandler(new TestTrackingMessageHandlerOptions
{
    CallerName = "Test", FixedNameForReceivingService = "Service", CurrentTestInfoFetcher = () => (testId, testId),
}) { InnerHandler = new Answers() });
async Task Step(string keyword, Func<Task> body) { StepCollector.StartStep(testId, keyword, "a step", null, null); await body(); StepCollector.CompleteStep(testId, passed: true); }
Task Seeds() { Seed(""); return Task.CompletedTask; }
await Shape("F11 its own steps: a hook and the Given seed without the client", async () => { Seed(""); await Step("Given", Seeds); await Step("When", () => Call(plain, "", "when")); });
await Shape("F12 its own steps: one client arranges, the other acts", async () => { await Step("Given", () => Call(arrange, "", "given")); await Step("When", () => Call(plain, "", "when")); });
await Shape("F13 its own steps: When, Then, Given, When", async () => { foreach (var word in new[] { "When", "Then", "Given", "When" }) await Step(word, () => Call(plain, "", word)); });

sealed class Answers : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
        Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{}") });
}
