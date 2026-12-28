// A span whose URL is a path (an old instrumentation's http.url), as the live OTLP tap logs it and as ingest reads its record, on this operating system.
#:package Kronikol.Extensions.Otlp@5.35.2
#:package Kronikol@5.35.2
#:property PublishAot=false
using System.Runtime.InteropServices;
using Kronikol.Extensions.Otlp;
using Kronikol.Ingestion;
Console.WriteLine($"{RuntimeInformation.FrameworkDescription}, {RuntimeInformation.RuntimeIdentifier}");
foreach (var url in new[] { "http://shop/orders?page=1", "/orders?page=1", "/orders/7", "orders?page=1", "http://shop/orders/7 " })
{
    var span = SpanToInteractionMapper.Map(new OtlpSpan
    {
        TraceId = "0af7651916cd43dd8448eb211c80319c", SpanId = "b7ad6b7169203331", Name = "GET", Kind = OtlpSpanKind.Client, StartTimeUnixNano = 1, EndTimeUnixNano = 2,
        Attributes = new Dictionary<string, string> { ["http.request.method"] = "GET", ["http.url"] = url, ["http.response.status_code"] = "200" },
        ResourceAttributes = new Dictionary<string, string> { ["service.name"] = "web" },
    }, new OtlpTapOptions())!;
    var (ask, _) = span.ToRecords();
    Console.WriteLine($"{"\"" + url + "\"",-30} service \"{span.ServiceName}\"  tap {span.ToLogs().Request.Uri.AbsoluteUri,-40} ingest {ask.ToLog().Uri.AbsoluteUri}");
}
