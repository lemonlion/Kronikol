using Kronikol.History;
using Kronikol.Tracking;

namespace Kronikol.Tests.Tracking;

/// <summary>A credential in a URL reaches no more of a record than one in a header does (#221, plans/URL_CREDENTIALS_PLAN.md).</summary>
[Collection("DiagramsFetcher")]
public class UrlCredentialTests
{
    private const string Secret = "S3CRETvalue";

    private static RequestResponseLog Call(string uri) => new("Test", "t", HttpMethod.Get, null, new Uri(uri, uri[0] == '/' ? UriKind.Relative : UriKind.Absolute), [],
        "Api", "App", RequestResponseType.Request, Guid.NewGuid(), Guid.NewGuid(), false);

    /// <summary>
    /// The lines are the ones 5.35.2 and 5.45.4 wrote for these addresses with no redaction, under rules 6 and 7 and under 8 to 13, so
    /// this fails if what the fragment leaves out moves a call against a ledger already written. A run compared with its own fragment
    /// could not show that: both sides leave it out.
    /// </summary>
    [Theory]
    [InlineData("https://maps.example/v1/x?key=S3CRET&page=2", false, "/v1/x?key&page", "/v1/x?key&page")]
    [InlineData("https://u:S3CRET@search.example/orders/4711/_search?q=a", false, "/orders/{n}/_search?q", "/orders/{n}/_search?q")]
    [InlineData("https://acct.blob.core.windows.net/c?sv=2025-01-05&sig=S3CRET%2Fx%3D&comp=list", false, "/c?comp&sig&sv", "/c?comp&sig&sv")]
    [InlineData("https://b.s3.example/reports/my%20file%20%C3%A9.json?partNumber=1&uploadId=S3CRET", true, "/reports/my%20file%{n}%C3%A9.json?partNumber&uploadId", "/reports/my%20file%{n}%C3%A9.json?partNumber&uploadId")]
    [InlineData("https://b.s3.example/a/../b//c.json?X-Amz-Signature=S3CRET&X-Amz-Expires=60", true, "/a/../b//c.json?X-Amz-Expires&X-Amz-Signature", "/a/../b//c.json?X-Amz-Expires&X-Amz-Signature")]
    [InlineData("https://h.example/caf%C3%A9/a%2Fb?token=S3CRET", false, "/caf%C3%A9/a%2Fb?token", "/café/a%2Fb?token")]
    [InlineData("https://h.example/copy?from=https%3A%2F%2Facct.example%2Fc%3Fsv%3D1%26sig%3DS3CRET&page=2", false, "/copy?from&page", "/copy?from&page")]
    [InlineData("https://h.example/p?a=1?sig=S3CRET", false, "/p?a", "/p?a")]
    [InlineData("https://h.example/cb?state=1#access_token=S3CRET", false, "/cb?state", "/cb?state")]
    // The "%" that opens no escape is what makes .NET write the path's escape its own way.
    [InlineData("https://h.example/a%3cb?password=S3%CRET", false, "/a%3Cb?password", "/a<b?password")]
    [InlineData("https://h.example/fetch/https%3A%2F%2Facct.example%2Fc%3Fsv%3D1%26sig%3DkeptINpath", false, "/fetch/https%3A%2F%2Facct.example%2Fc%3Fsv%3D1%26sig%3DkeptINpath", "/fetch/https%3A%2F%2Facct.example%2Fc%3Fsv%3D1%26sig%3DkeptINpath")]
    [InlineData("redis://db0/page%3A%2Fsettings%3Fkey%3Dtheme", false, "/page%3A%2Fsettings%3Fkey%3Dtheme", "/db0/page%3A%2Fsettings%3Fkey%3Dtheme")]
    [InlineData("http://127.0.0.1:9050/bigquery/v2/projects/p/datasets/0af76519-16cd-43dd-8448-eb211c80319c?key=S3CRET&prettyPrint=false", false, "/bigquery/v2/projects/p/datasets/{id}?key&prettyPrint", "/bigquery/v2/projects/p/datasets/{id}?key&prettyPrint")]
    public void An_address_has_the_history_line_it_had(string sent, bool asWritten, string early, string late)
    {
        var call = Call("https://h.example/") with { Uri = new Uri(sent, new UriCreationOptions { DangerousDisablePathAndQueryCanonicalization = asWritten }) };

        Assert.NotEmpty(InteractionShape.KeptVersions);
        foreach (var version in InteractionShape.KeptVersions)
            Assert.Equal($"App>Api GET {(version < 8 ? early : late)} -", Assert.Single(InteractionShape.Calls([call], null, version)).ToString());
    }

    /// <summary>With no redaction at all: no rule reads a query's values, so the calls a fragment carries, a file CI hands on, hold none.</summary>
    [Fact]
    public void A_fragments_raw_call_holds_a_querys_keys_and_no_values()
    {
        var call = Call("https://h.example/p?b=S3CRETvalue&a=S3CRETvalue") with
        {
            RecordedBefore9 = new RecordedBefore(HttpMethod.Get, new Uri("https://h.example/old%2Fp?key=S3CRETvalue")),
            RecordedBefore11 = new RecordedBefore(HttpMethod.Get, new Uri("https://h.example/older?key=S3CRETvalue"))
        };
        var raw = Assert.Single(InteractionShape.RawCalls([call]));
        Assert.Equal("/p?a&b", raw.Path);
        Assert.All(new[] { raw.Path7, raw.Path8, raw.Path9, raw.Path10 }, p => Assert.DoesNotContain(Secret, p ?? ""));
        Assert.Equal("/old%2Fp?key", raw.Path8);
        Assert.Equal("/older?key", raw.Path10);
    }

    /// <summary>A mark that differs from the call in a query's values alone is read by every rule as the call is, so the run needs no bridge for it.</summary>
    [Fact]
    public void A_mark_whose_query_differs_in_its_values_alone_is_none()
    {
        var call = Call("https://h.example/p?page=1") with { RecordedBefore9 = new RecordedBefore(HttpMethod.Get, new Uri("https://h.example/p?page=2")) };
        Assert.Null(Assert.Single(InteractionShape.RawCalls([call])).Path8);
        Assert.True(InteractionShape.ReadsAsTheCurrentRule(8, [InteractionShape.RawCalls([call])]));
    }

    /// <summary>What is read from a query is read before its values go: a GraphQL request sent as a GET names its operation there.</summary>
    [Fact]
    public void A_raw_call_keeps_the_operation_its_query_named()
    {
        var raw = Assert.Single(InteractionShape.RawCalls([Call("https://h.example/graphql?query=query%20GetUser%7Buser%7Bid%7D%7D&token=S3CRETvalue")]));
        Assert.Equal("query GetUser", raw.Operation);
        Assert.Equal("/graphql?query&token", raw.Path);
    }

    /// <summary>A mark's address is keyed as the call's own is: a queue that stands where a host would is the first segment of its path.</summary>
    [Fact]
    public void A_mark_keeps_the_entity_its_address_names()
    {
        var call = Call("servicebus://orders-v2/") with
        {
            DependencyCategory = Kronikol.Constants.DependencyCategories.ServiceBus, RecordedBefore9 = new RecordedBefore("Send", new Uri("servicebus://orders/?timeout=60"))
        };
        Assert.Equal("/orders/?timeout", Assert.Single(InteractionShape.RawCalls([call])).Path8);
    }
}
