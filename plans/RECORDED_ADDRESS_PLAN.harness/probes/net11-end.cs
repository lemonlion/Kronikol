#:property PublishAot=false
#:property InvariantGlobalization=false
Console.WriteLine(System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription);
foreach (var a in new[] { "http://h/foo%20", "http://h/caf%C3%A9/foo%20", "http://h/caf\u00E9/foo%20", "http://h/caf%C3%A9%20", "http://h/caf%C3%A9/foo%20?a=1", "http://h/caf%C3%A9/foo%20#x", "http://h/caf%C3%A9?q=foo%20", "http://h/foo?q=caf%C3%A9%20",
    "http://h/foo%20?q=%C3%A9", "http://h/caf%C3%A9/foo%09", "http://h/caf%C3%A9/foo%0A", "http://h/caf%C3%A9/foo%20/", "http://h/caf%C3%A9/foo%2520", "http://h/caf%C3%A9/foo%20%09", "http://h/%E2%82%AC/foo%20", "http://h/%FF/foo%20", "redis://db0/caf%C3%A9%20" })
{
    var u = new Uri(a);
    Console.WriteLine($"{(u.AbsoluteUri == a.Replace("\u00E9", "%C3%A9") ? "kept   " : "CHANGED")} {a.Replace("\u00E9", "\\u00E9"),-34} AbsoluteUri {u.AbsoluteUri,-34} PathAndQuery {u.PathAndQuery}");
}
using var client = new HttpClient(new Show());
await client.GetAsync("http://h/caf%C3%A9/foo%20");
sealed class Show : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        Console.WriteLine($"HttpClient asked for {request.RequestUri!.PathAndQuery} when given /caf%C3%A9/foo%20");
        return Task.FromResult(new HttpResponseMessage());
    }
}
