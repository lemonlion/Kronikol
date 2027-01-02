#:project ../../../src/Kronikol/Kronikol.csproj
#:property PublishAot=false
// #221: addresses made the ways client code makes them, through the prototype's policy: relative to a base address, by UriBuilder,
// with escapes, with a non-ASCII host and path. What is stored has to hold no credential and read the same everywhere else.
using Kronikol.Tracking;

var policy = CaptureRedaction.Secrets();
var based = new Uri("https://h.example/api/v1/");
(string Way, Uri Sent)[] sent =
[
    ("base + relative", new Uri(based, "items?key=S3CRET&page=2")),
    ("base + rooted", new Uri(based, "/items?key=S3CRET&page=2")),
    ("base + dot segments", new Uri(based, "../items?key=S3CRET&page=2")),
    ("base + query alone", new Uri(based, "?key=S3CRET&page=2")),
    ("UriBuilder", new UriBuilder("https", "h.example", 8443, "/items") { Query = "key=S3CRET&q=a b" }.Uri),
    ("UriBuilder, user info", new UriBuilder("https", "h.example", 443, "/items") { UserName = "u", Password = "S3CRET" }.Uri),
    ("escapes kept", new Uri("https://h.example/a%2Fb%20c?q=%C3%A9%26x&sig=S3CRET%2Fx%3D")),
    ("non-ASCII", new Uri("https://münchen.example/café?q=naïve&token=S3CRET")),
    ("default port written", new Uri("https://h.example:443/items?key=S3CRET")),
    ("upper-case scheme and host", new Uri("HTTPS://H.EXAMPLE/Items?KEY=S3CRET")),
    ("IPv6", new Uri("http://u:S3CRET@[::1]:9200/_cat?pretty")),
];
var wrong = 0;
foreach (var (way, uri) in sent)
{
    var stored = policy.RedactUri(uri);
    string Without(string s) => s.Replace("S3CRET%2Fx%3D", "#").Replace("S3CRET/x=", "#").Replace("S3CRET", "#").Replace("[REDACTED]", "#").Replace("%5BREDACTED%5D", "#").Replace("u:#@", "#@");
    var same = Without(uri.AbsoluteUri) == Without(stored.AbsoluteUri) && Without(uri.ToString()) == Without(stored.ToString()) && uri.Host == stored.Host && uri.Port == stored.Port && uri.AbsolutePath == stored.AbsolutePath;
    var clean = !(stored.OriginalString + stored + stored.AbsoluteUri).Contains("S3CRET");
    if (!same || !clean) wrong++;
    Console.WriteLine($"{(clean ? "clean" : "LEAKS")} {(same ? "same" : "MOVED")}  {way,-28} {stored}");
}
Console.WriteLine($"{wrong} wrong of {sent.Length}");
