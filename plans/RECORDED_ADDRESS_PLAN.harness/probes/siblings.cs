// The other places an address goes through text, on the published 5.35.2 packages: the two views of one call that
// --merge-duplicates folds, the OpenTelemetry export and its way back through the tap, and what each tracker records for a
// name that ends in a space. Nothing listens and nothing is sent: every client answers from a stub.
#:package Kronikol@5.35.2
#:package Kronikol.Extensions.Otlp@5.35.2
#:package Kronikol.Extensions.Redis@5.35.2
#:package Kronikol.Extensions.S3@5.35.2
#:package Kronikol.Extensions.CloudStorage@5.35.2
#:package Kronikol.Extensions.BlobStorage@5.35.2
#:property PublishAot=false

using System.Net;
using Kronikol.Extensions.BlobStorage;
using Kronikol.Extensions.CloudStorage;
using Kronikol.Extensions.Otlp;
using Kronikol.Extensions.Redis;
using Kronikol.Extensions.S3;
using Kronikol.Ingestion;
using Kronikol.Tracking;

static string Q(string? s) => s is null ? "null" : "\"" + s + "\"";
var t0 = new DateTimeOffset(2026, 12, 27, 12, 0, 0, TimeSpan.Zero);

Console.WriteLine("== 1. InteractionMerger: a wire view (NdjsonInteractionWriter's record) and a span view (url.full as sent) of one call");
Console.WriteLine("      2 records out = folded; 4 = both views kept, so the call is drawn twice");
foreach (var address in new[] { "http://shop/products/7", "http://shop/products/7?q=a%20b", "http://shop/products/a%20b", "http://shop/products/caf%C3%A9", "http://shop/products/7%20", "http://shop/a%20b/7" })
{
    var id = Guid.NewGuid();
    var ask = new RequestResponseLog("t", "t1", HttpMethod.Get, null, new Uri(address), [], "shop", "web", RequestResponseType.Request, id, id, false) { Timestamp = t0, CapturedBy = "wire" };
    var answer = ask with { Type = RequestResponseType.Response, StatusCode = HttpStatusCode.OK, Content = "{}", Timestamp = t0.AddMilliseconds(20) };
    var span = Span(address);
    var (spanAsk, spanAnswer) = SpanToInteractionMapper.Map(span, new OtlpTapOptions { AttributeByTraceId = true })!.ToRecords();
    var merged = InteractionMerger.Merge([InteractionRecord.FromLog(ask), InteractionRecord.FromLog(answer), spanAsk with { ServiceName = "shop", CallerName = "web" }, spanAnswer with { ServiceName = "shop", CallerName = "web" }]);
    Console.WriteLine($"   {address,-36} wire uri {Q(InteractionRecord.FromLog(ask).Uri),-34} span uri {Q(spanAsk.Uri),-38} -> {merged.Count} records");
}

Console.WriteLine();
Console.WriteLine("== 2. OtlpSpanMapper: url.full as exported, whether it is an RFC 3986 URI, and the address the tap reads back from it");
foreach (var address in new[] { "http://shop/products/7", "http://shop/products/a%20b", "http://shop/products/caf%C3%A9", "http://shop/products/7%20", "http://shop/search?q=foo%20" })
{
    var id = Guid.NewGuid();
    var ask = new RequestResponseLog("t", "t1", HttpMethod.Get, null, new Uri(address), [], "shop", "web", RequestResponseType.Request, id, id, false) { Timestamp = t0 };
    var exported = OtlpSpanMapper.Map(ask, ask with { Type = RequestResponseType.Response, StatusCode = HttpStatusCode.OK, Timestamp = t0.AddMilliseconds(5) }, new OtlpExportOptions(), t0);
    var full = exported.Attribute("url.full")!;
    var back = SpanToInteractionMapper.Map(Span(full), new OtlpTapOptions())!.ToLogs().Request.Uri;
    Console.WriteLine($"   {address,-36} url.full {Q(full),-36} well formed: {Uri.IsWellFormedUriString(full, UriKind.Absolute),-5} read back {back.AbsoluteUri}{(back.AbsoluteUri == ask.Uri.AbsoluteUri ? "" : "   <- another address")}");
}

Console.WriteLine();
Console.WriteLine("== 3. What each tracker records of a name with an end space");
var who = ("t", "names");
void Show(string what)
{
    foreach (var log in RequestResponseLogger.RequestAndResponseLogs.Where(l => l.TestId == "names" && l.Type == RequestResponseType.Request))
        Console.WriteLine($"   {what,-58} label {Q(log.Method.Value?.ToString()),-34} uri {Q(log.Uri.AbsoluteUri)}");
    RequestResponseLogger.Clear();
}
foreach (var verbosity in new[] { RedisTrackingVerbosity.Raw, RedisTrackingVerbosity.Detailed })
{
    var redis = new RedisTracker(new RedisTrackingDatabaseOptions { ServiceName = "Redis", CallerName = "web", Verbosity = verbosity, CurrentTestInfoFetcher = () => who }, "cache:6379");
    foreach (var key in new[] { "user:7", "user:7 ", "user#7", "user?7", "50%20" })
    {
        redis.LogRedisRequest("GET", key, 0, null);
        Show($"Redis {verbosity} GET {Q(key)}");
    }
}
async Task Send(HttpMessageHandler handler, HttpMethod method, string uri, string what)
{
    using var invoker = new HttpMessageInvoker(handler);
    using var request = new HttpRequestMessage(method, uri);
    using var answer = await invoker.SendAsync(request, CancellationToken.None);
    Show(what);
}
foreach (var key in new[] { "report%20", "report%23a" })
{
    await Send(new S3TrackingMessageHandler(new S3TrackingMessageHandlerOptions { ServiceName = "S3", CallerName = "web", CurrentTestInfoFetcher = () => who }, new Stub()), HttpMethod.Get, $"https://bucket.s3.amazonaws.com/{key}", $"S3 GET /{key}");
    await Send(new CloudStorageTrackingMessageHandler(new CloudStorageTrackingMessageHandlerOptions { ServiceName = "GCS", CallerName = "web", CurrentTestInfoFetcher = () => who }, new Stub()), HttpMethod.Get, $"https://storage.googleapis.com/storage/v1/b/bucket/o/{key}?alt=media", $"Cloud Storage GET o/{key}");
    await Send(new BlobTrackingMessageHandler(new BlobTrackingMessageHandlerOptions { ServiceName = "Blob", CallerName = "web", CurrentTestInfoFetcher = () => who }, new Stub()), HttpMethod.Get, $"https://acct.blob.core.windows.net/box/{key}", $"Blob GET /box/{key}");
}

OtlpSpan Span(string url) => new()
{
    TraceId = "0af7651916cd43dd8448eb211c80319c", SpanId = "b7ad6b7169203331", Name = "GET", Kind = OtlpSpanKind.Client,
    StartTimeUnixNano = (ulong)(t0.AddMilliseconds(1) - DateTimeOffset.UnixEpoch).Ticks * 100, EndTimeUnixNano = (ulong)(t0.AddMilliseconds(19) - DateTimeOffset.UnixEpoch).Ticks * 100,
    Attributes = new Dictionary<string, string> { ["http.request.method"] = "GET", ["url.full"] = url, ["http.response.status_code"] = "200" },
    ResourceAttributes = new Dictionary<string, string> { ["service.name"] = "web" },
};

sealed class Stub : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
        Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{}"), RequestMessage = request });
}
