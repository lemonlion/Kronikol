#:project ../../../../src/Kronikol/Kronikol.csproj
#:project ../../../../src/Kronikol.Extensions.BigQuery/Kronikol.Extensions.BigQuery.csproj
#:project ../../../../src/Kronikol.Extensions.CloudStorage/Kronikol.Extensions.CloudStorage.csproj
#:project ../../../../src/Kronikol.Extensions.BlobStorage/Kronikol.Extensions.BlobStorage.csproj
#:project ../../../../src/Kronikol.Extensions.StorageQueues/Kronikol.Extensions.StorageQueues.csproj
#:package Google.Cloud.BigQuery.V2@3.12.0
#:package Google.Cloud.Storage.V1@4.16.0
#:package Azure.Storage.Blobs@12.30.1
#:package Azure.Storage.Queues@12.28.1
#:package AWSSDK.S3@4.0.23
#:package JustEat.HttpClientInterception@5.1.4
#:property TargetFramework=net10.0
#:property PublishAot=false
// Real SDK clients, each holding a credential of its own, through the shipped 5.35.2 handlers into a stub, with
// CaptureRedaction.Secrets() on. One scenario per row. Then the run writes every report file there is into <out>.
// scan.py looks for each credential in each file. Usage: dotnet run --file p1-where-it-lands.cs -- <out> [none]
using System.Net;
using System.Text;
using Amazon.S3;
using Amazon.S3.Model;
using Azure.Storage.Blobs;
using Azure.Storage.Queues;
using Google.Apis.Http;
using JustEat.HttpClientInterception;
using Google.Cloud.BigQuery.V2;
using Google.Cloud.Storage.V1;
using Kronikol;
using Kronikol.Extensions.BigQuery;
using Kronikol.Extensions.BlobStorage;
using Kronikol.Extensions.CloudStorage;
using Kronikol.Extensions.StorageQueues;
using Kronikol.Reports;
using Kronikol.Tracking;

var outDir = Path.GetFullPath(args[0]);
Directory.CreateDirectory(outDir);
Environment.SetEnvironmentVariable("KRONIKOL_HISTORY", Path.Combine(outDir, "ledger", "history.jsonl"));
if (args.Length < 2) RequestResponseLogger.Redaction = CaptureRedaction.Secrets();

var rows = new List<(string Id, string Name, string Secret)>();
var n = 0;
async Task Row(string name, Func<string, string, Task> act)
{
    var id = "row-" + (++n).ToString("00");
    var secret = $"SECRET{n:00}x{Guid.NewGuid():N}"[..28];
    rows.Add((id, name, secret));
    try { await act(id, secret); } catch (Exception e) { Console.Error.WriteLine($"   ({name}: {e.GetType().Name} after its request)"); }
}
string Sas(string s) => $"sv=2025-01-05&ss=bq&srt=sco&sp=rwl&se=2030-01-01T00%3A00%3A00Z&sig={s}";

HttpClient Tracked(string id) => new(new TestTrackingMessageHandler(new TestTrackingMessageHandlerOptions
{ CallerName = "App", CurrentTestInfoFetcher = () => (id, id) }) { InnerHandler = new Stub() });

await Row("HTTP, x-goog-api-key header (control)", async (id, s) => { var r = new HttpRequestMessage(HttpMethod.Get, "https://maps.example/v1/x"); r.Headers.Add("x-goog-api-key", s); await Tracked(id).SendAsync(r); });
await Row("HTTP, ?key=", (id, s) => Tracked(id).GetAsync($"https://maps.example/v1/x?key={s}&page=2"));
await Row("HTTP, ?access_token= (SignalR)", (id, s) => Tracked(id).GetAsync($"https://hub.example/chat?id=1&access_token={s}"));
await Row("HTTP, user info", (id, s) => Tracked(id).GetAsync($"https://elastic:{s}@search.example/_cat"));
await Row("HTTP, S3 presigned URL (AWSSDK.S3)", async (id, s) =>
{
    var s3 = new AmazonS3Client(new Amazon.Runtime.SessionAWSCredentials("AKIDEXAMPLE", "wJalr", s), Amazon.RegionEndpoint.EUWest1);
    await Tracked(id).GetAsync(s3.GetPreSignedURL(new GetPreSignedUrlRequest { BucketName = "orders", Key = "a.json", Expires = DateTime.UtcNow.AddHours(1) }));
});
await Row("HTTP, Location header answers a SAS URL", async (id, s) =>
{
    var c = new HttpClient(new TestTrackingMessageHandler(new TestTrackingMessageHandlerOptions { CallerName = "App", CurrentTestInfoFetcher = () => (id, id) })
        { InnerHandler = new Stub { Location = $"https://acct.blob.core.windows.net/c/b?{Sas(s)}" } });
    await c.GetAsync("https://files.example/download/1");
});
await Row("HTTP, an interceptor's exception names the URL", async (id, s) =>
{
    var inner = new HttpClientInterceptorOptions().ThrowsOnMissingRegistration().CreateHttpMessageHandler();
    var c = new HttpClient(new TestTrackingMessageHandler(new TestTrackingMessageHandlerOptions { CallerName = "App", CurrentTestInfoFetcher = () => (id, id) }) { InnerHandler = inner });
    await c.GetAsync($"https://maps.example/v1/y?sig={s}");
});
await Row("Blob, copy from a SAS URL (x-ms-copy-source), Raw", (id, s) => new BlobServiceClient(
    "DefaultEndpointsProtocol=https;AccountName=acct;AccountKey=a2V5a2V5a2V5a2V5a2V5a2V5a2V5a2V5a2V5a2V5;EndpointSuffix=core.windows.net",
    Once(new BlobClientOptions().WithTestTracking(new BlobTrackingMessageHandlerOptions { Verbosity = BlobTrackingVerbosity.Raw, CurrentTestInfoFetcher = () => (id, id) }, new Stub())))
    .GetBlobContainerClient("c").GetBlobClient("copy.json").StartCopyFromUriAsync(new Uri("https://src.blob.core.windows.net/c/a.json?" + Sas(s))));
await Row("Cloud Storage, a resumable upload's session, Raw", async (id, s) =>
{
    var o = new CloudStorageTrackingMessageHandlerOptions { Verbosity = CloudStorageTrackingVerbosity.Raw, CurrentTestInfoFetcher = () => (id, id) };
    var c = new StorageClientBuilder { UnauthenticatedAccess = true, HttpClientFactory = new Factory(new CloudStorageTrackingMessageHandler(o,
        new Stub { Location = $"https://storage.googleapis.com/upload/storage/v1/b/orders/o?uploadType=resumable&upload_id={s}", Status = HttpStatusCode.OK })) }.Build();
    await c.UploadObjectAsync("orders", "a.json", "application/json", new MemoryStream(Encoding.UTF8.GetBytes("{}")));
});
foreach (var v in Enum.GetValues<BigQueryTrackingVerbosity>())
foreach (var (label, uri) in new (string, string?)[] { ("cloud", null), ("emulator", "http://127.0.0.1:9050/") })
    await Row($"BigQuery ApiKey, {label}, {v}", async (id, s) =>
    {
        var o = new BigQueryTrackingMessageHandlerOptions { Verbosity = v, CurrentTestInfoFetcher = () => (id, id) };
        var c = new BigQueryClientBuilder { ProjectId = "p", ApiKey = s, BaseUri = uri, HttpClientFactory = new Factory(new BigQueryTrackingMessageHandler(o, new Stub())) }.Build();
        await c.GetDatasetAsync("d");
    });
foreach (var v in Enum.GetValues<CloudStorageTrackingVerbosity>())
    await Row($"Cloud Storage ApiKey, {v}", async (id, s) =>
    {
        var o = new CloudStorageTrackingMessageHandlerOptions { Verbosity = v, CurrentTestInfoFetcher = () => (id, id) };
        var c = new StorageClientBuilder { ApiKey = s, HttpClientFactory = new Factory(new CloudStorageTrackingMessageHandler(o, new Stub())) }.Build();
        await c.GetBucketAsync("orders");
    });
foreach (var v in Enum.GetValues<BlobTrackingVerbosity>())
{
    BlobServiceClient Blob(string id, string s) => new(new Uri("https://acct.blob.core.windows.net/?" + Sas(s)), Once(new BlobClientOptions().WithTestTracking(
        new BlobTrackingMessageHandlerOptions { Verbosity = v, CurrentTestInfoFetcher = () => (id, id) }, new Stub())));
    await Row($"Blob SAS, on a blob, {v}", (id, s) => Blob(id, s).GetBlobContainerClient("c").GetBlobClient("b.json").DownloadContentAsync());
    await Row($"Blob SAS, on the account, {v}", (id, s) => Blob(id, s).GetPropertiesAsync());
}
foreach (var v in Enum.GetValues<StorageQueueTrackingVerbosity>())
    await Row($"Queue SAS, on a queue, {v}", async (id, s) =>
    {
        var o = new QueueClientOptions().WithTestTracking(new StorageQueueTrackingMessageHandlerOptions { Verbosity = v, CurrentTestInfoFetcher = () => (id, id) }, new Stub());
        o.Retry.MaxRetries = 0;
        await new QueueServiceClient(new Uri("https://acct.queue.core.windows.net/?" + Sas(s)), o).GetQueueClient("orders").SendMessageAsync("hi");
    });

var logged = RequestResponseLogger.RequestAndResponseLogs;
Console.WriteLine($"{"row",-7} {"what",-44} stored url (the credential shown as <SECRET>)");
foreach (var (id, name, secret) in rows)
{
    var log = logged.FirstOrDefault(l => l.TestId == id && l.Type == RequestResponseType.Request);
    Console.WriteLine($"{id,-7} {name,-44} {(log is null ? "(not recorded)" : log.Uri.ToString().Replace(secret, "<SECRET>"))}");
}
File.WriteAllLines(Path.Combine(outDir, "secrets.tsv"), rows.Select(r => $"{r.Id}\t{r.Name}\t{r.Secret}"));

Feature[] features = [new Feature { DisplayName = "Credentials", Scenarios = rows.Select(r => new Scenario
{ Id = r.Id, DisplayName = r.Id + " " + r.Name, Result = ExecutionResult.Failed, ErrorMessage = "expected 200" }).ToArray() }];
foreach (var format in new[] { DataFormat.Json, DataFormat.Yaml, DataFormat.Xml })
    ReportGenerator.CreateStandardReportsWithDiagrams(features, DateTime.UtcNow.AddMinutes(-1), DateTime.UtcNow, new ReportConfigurationOptions
    {
        ReportsFolderPath = Path.Combine(outDir, format.ToString()), TestRunReportDataFormat = format, GenerateMergeableData = true, GenerateCtrfReport = true,
        GenerateSpecificationsMarkdown = true, CompressTestRunReport = false, WriteHistoryLedger = format == DataFormat.Json, ShowScenarioHistory = true
    });
Console.WriteLine("reports written");

static BlobClientOptions Once(BlobClientOptions o) { o.Retry.MaxRetries = 0; return o; }

sealed class Factory(HttpMessageHandler handler) : HttpClientFactory
{ protected override HttpMessageHandler CreateHandler(CreateHttpClientArgs args) => handler; }

sealed class Stub : HttpMessageHandler
{
    public string? Location { get; init; }
    public HttpStatusCode Status { get; init; } = HttpStatusCode.Redirect;
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var r = new HttpResponseMessage(Location is null ? HttpStatusCode.OK : Status) { RequestMessage = request, Content = new StringContent("{}", Encoding.UTF8, "application/json") };
        if (Location is not null) r.Headers.TryAddWithoutValidation("Location", Location);
        return Task.FromResult(r);
    }
}
