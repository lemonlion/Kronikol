using System.Net;
using Kronikol.Extensions.Otlp;
using Kronikol.Tracking;

namespace Kronikol.Tests.Otlp;

/// <summary>
/// An address leaves as OpenTelemetry defines <c>url.full</c>, an absolute URL according to RFC 3986, and comes back through the
/// tap as the address the run recorded (#233, plans/RECORDED_ADDRESS_PLAN.md).
/// </summary>
public class RecordedAddressExportTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 27, 12, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData("http://shop/products/7")]
    [InlineData("http://shop/products/a%20b")]
    [InlineData("http://shop/products/caf%C3%A9")]
    [InlineData("http://shop/products/7%20")]
    [InlineData("http://shop/search?q=foo%20")]
    [InlineData("redis://db0/user:7%20")]
    public void An_exported_address_is_the_escaped_one_and_reads_back_as_recorded(string address)
    {
        var pair = Guid.NewGuid();
        var ask = new RequestResponseLog("t", "t1", HttpMethod.Get, null, new Uri(address), [], "shop", "web", RequestResponseType.Request, pair, pair, false) { Timestamp = T0 };
        var answer = ask with { Type = RequestResponseType.Response, StatusCode = HttpStatusCode.OK, Timestamp = T0.AddMilliseconds(5) };

        var full = OtlpSpanMapper.Map(ask, answer, new OtlpExportOptions(), T0).Attribute("url.full")!;

        Assert.Equal(address, full);
        Assert.Equal(address, Read(full));
    }

    /// <summary>A span exported before the fix, or by a .NET service that writes <c>Uri.ToString()</c>, holds the space itself.</summary>
    [Fact]
    public void A_span_whose_address_ends_in_a_space_keeps_it() =>
        Assert.Equal("http://shop/products/7%20", Read("http://shop/products/7 "));

    /// <summary>An old instrumentation's <c>http.url</c> can be a path: the tap logged <c>http://unknown/</c>, where ingest of the same span keeps it.</summary>
    [Theory]
    [InlineData("/orders?page=1", "http://unknown/orders?page=1")]
    [InlineData("orders/7", "http://unknown/orders/7")]
    public void A_span_whose_address_is_a_path_keeps_it(string written, string expected) =>
        Assert.Equal(expected, Read(written));

    private static string Read(string full) => SpanToInteractionMapper.Map(new OtlpSpan
    {
        TraceId = "0af7651916cd43dd8448eb211c80319c", SpanId = "b7ad6b7169203331", Name = "GET", Kind = OtlpSpanKind.Client, StartTimeUnixNano = 1, EndTimeUnixNano = 2,
        Attributes = new Dictionary<string, string> { ["http.request.method"] = "GET", ["url.full"] = full, ["http.response.status_code"] = "200" },
        ResourceAttributes = new Dictionary<string, string> { ["service.name"] = "web" },
    }, new OtlpTapOptions())!.ToLogs().Request.Uri.AbsoluteUri;
}
