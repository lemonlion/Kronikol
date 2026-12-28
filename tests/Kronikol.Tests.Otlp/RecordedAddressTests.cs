using System.Net;
using Kronikol.Extensions.Otlp;
using Kronikol.Tracking;

namespace Kronikol.Tests.Otlp;

/// <summary>
/// The address a span names is read as every recorded address is, by the live tap and by an ingest of the same span, on every operating
/// system (#233, plans/RECORDED_ADDRESS_PLAN.md). One Kronikol exports leaves as OpenTelemetry defines <c>url.full</c>, an absolute URL
/// according to RFC 3986, and comes back as the address the run recorded.
/// </summary>
public class RecordedAddressTests
{
    private static MappedSpan Map(string url) => SpanToInteractionMapper.Map(new OtlpSpan
    {
        TraceId = "0af7651916cd43dd8448eb211c80319c", SpanId = "b7ad6b7169203331", Name = "GET", Kind = OtlpSpanKind.Client, StartTimeUnixNano = 1, EndTimeUnixNano = 2,
        Attributes = new Dictionary<string, string> { ["http.request.method"] = "GET", ["url.full"] = url, ["http.response.status_code"] = "200" },
        ResourceAttributes = new Dictionary<string, string> { ["service.name"] = "web" },
    }, new OtlpTapOptions())!;

    /// <summary>
    /// A .NET service that writes <c>Uri.ToString()</c> sends the space a <c>%20</c> stands for, and a parse trims one at the end. An old
    /// instrumentation's <c>http.url</c> can be a path: the tap logged <c>http://unknown/</c> for it, where an ingest kept the path, and on Linux
    /// both read it as a file, which left the call's service without a name.
    /// </summary>
    [Theory]
    [InlineData("http://shop/products/7", "http://shop/products/7", "shop")]
    [InlineData("http://shop/products/7%20", "http://shop/products/7%20", "shop")]
    [InlineData("http://shop/products/7 ", "http://shop/products/7%20", "shop")]
    [InlineData("/orders?page=1", "http://unknown/orders?page=1", "http")]
    [InlineData("/redirect?to=http://shop/orders", "http://unknown/redirect?to=http://shop/orders", "http")]
    [InlineData("orders/7", "http://unknown/orders/7", "http")]
    [InlineData("//shop/orders?page=1", "http://shop/orders?page=1", "shop")]
    public void A_span_names_one_address_and_one_service_whoever_reads_it(string url, string address, string service)
    {
        var span = Map(url);

        Assert.Equal(service, span.ServiceName);
        Assert.Equal(address, span.ToLogs().Request.Uri.AbsoluteUri);
        Assert.Equal(address, span.ToLogs().Response.Uri.AbsoluteUri);
        Assert.Equal(address, span.ToRecords().Request.ToLog().Uri.AbsoluteUri);
    }

    /// <summary>The attribute held the unescaped text, which is no URL, and a reader of it trimmed the space it ended in.</summary>
    [Theory]
    [InlineData("http://shop/products/7")]
    [InlineData("http://shop/products/a%20b")]
    [InlineData("http://shop/products/caf%C3%A9")]
    [InlineData("http://shop/products/7%20")]
    [InlineData("http://shop/search?q=foo%20")]
    [InlineData("http://shop/a%2Fb?q=%26")]
    [InlineData("redis://db0/user:7%20")]
    [InlineData("orders/a b")]
    public void An_exported_address_is_the_escaped_one_and_reads_back_as_recorded(string address)
    {
        var (pair, uri) = (Guid.NewGuid(), new Uri(address, UriKind.RelativeOrAbsolute));
        var ask = new RequestResponseLog("t", "t1", HttpMethod.Get, null, uri, [], "shop", "web", RequestResponseType.Request, pair, pair, false) { Timestamp = DateTimeOffset.UnixEpoch };
        var answer = ask with { Type = RequestResponseType.Response, StatusCode = HttpStatusCode.OK, Timestamp = DateTimeOffset.UnixEpoch.AddMilliseconds(5) };

        var full = OtlpSpanMapper.Map(ask, answer, new OtlpExportOptions(), DateTimeOffset.UnixEpoch).Attribute("url.full")!;

        Assert.Equal(address, full);
        if (uri.IsAbsoluteUri)
            Assert.Equal(address, Map(full).ToLogs().Request.Uri.AbsoluteUri);
    }
}
