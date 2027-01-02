#:project ../../../src/Kronikol/Kronikol.csproj
#:property TargetFramework=net10.0
#:property PublishAot=false
// The prototype's policy: exact cases, 200,000 generated addresses, and what a call costs.
using System.Diagnostics;
using Kronikol.Tracking;

var p = CaptureRedaction.Secrets();
var bad = 0;
void Is(string raw, string want, Uri? uri = null)
{
    var got = p.RedactUri(uri ?? new Uri(raw, UriKind.RelativeOrAbsolute)).ToString();
    if (got != want) { bad++; Console.WriteLine($"  WRONG {raw}\n     got {got}\n    want {want}"); }
}
Is("https://h/p?key=a&page=2", "https://h/p?key=[REDACTED]&page=2");
Is("https://h/p?page=2", "https://h/p?page=2");
Is("https://h/p?API_KEY=a", "https://h/p?API_KEY=[REDACTED]");
Is("https://h/p?apiKey=a&api-key=b&apikey=c", "https://h/p?apiKey=[REDACTED]&api-key=[REDACTED]&apikey=[REDACTED]");
Is("https://h/p?%6Bey=a", "https://h/p?key=[REDACTED]");
Is("https://h/p?key", "https://h/p?key");
Is("https://h/p?key=", "https://h/p?key=");
Is("https://h/p?key=a==&x=1", "https://h/p?key=[REDACTED]&x=1");
Is("https://h/p?key=a?b&x=1", "https://h/p?key=[REDACTED]&x=1");
Is("https://h/p?q=what?&key=a", "https://h/p?q=what?&key=[REDACTED]");
Is("https://h/p??key=a", "https://h/p??key=[REDACTED]");
Is("https://h/p?key=a&key=b", "https://h/p?key=[REDACTED]&key=[REDACTED]");
Is("https://h/p?monkey=a&keyword=b&pageToken=c&continuation-token=d", "https://h/p?monkey=a&keyword=b&pageToken=c&continuation-token=d");
Is("https://h/cb#access_token=a&state=1", "https://h/cb#access_token=[REDACTED]&state=1");
Is("https://h/app#/route?access_token=a", "https://h/app#/route?access_token=[REDACTED]");
Is("https://u:p%40ss@h/p?x=1", "https://[REDACTED]@h/p?x=1");
Is("https://h/p?email=a@b.example", "https://h/p?email=a@b.example");
Is("/orders?key=a&page=2", "/orders?key=[REDACTED]&page=2");
Is("https://h/a%2Fb/c%20d?key=a", "https://h/a%2Fb/c d?key=[REDACTED]");
Is("https://h/a/../b//c?key=K&b=1", "https://h/a/../b//c?key=[REDACTED]&b=1", new Uri("https://h/a/../b//c?key=K&b=1", new UriCreationOptions { DangerousDisablePathAndQueryCanonicalization = true }));
Is("servicebus://orders/sub", "servicebus://orders/sub");
Is("https://h/p?a=1?sig=S", "https://h/p?a=1?sig=[REDACTED]");
Is("https://h/copy?from=https%3A%2F%2Fa%2Fc%3Fsv%3D1%26sig%3DS%252F%2526x%26sp%3Dr&page=2", "https://h/copy?from=https%3A%2F%2Fa%2Fc%3Fsv%3D1%26sig%3D[REDACTED]%26sp%3Dr&page=2");
Is("https://h/copy?from=https%3a%2f%2fa%2fc%3fsig%3dS", "https://h/copy?from=https%3a%2f%2fa%2fc%3fsig%3d[REDACTED]");
Is("https://u:p'w@h/p?key=a'b", "https://[REDACTED]@h/p?key=[REDACTED]");
Is("https://h/p?r=app://h&sig=a@b", "https://h/p?r=app://h&sig=[REDACTED]");
Is("https://h/get/https%3A%2F%2Fa%3Fsig%3DS?page=2", "https://h/get/https%3A%2F%2Fa%3Fsig%3DS?page=2");   // the path is left alone
Is("https://h/p?repo=https%3A%2F%2Fu%3Ap%40g%2Fr", "https://h/p?repo=https%3A%2F%2F[REDACTED]%40g%2Fr");
Is("redis://db0/user:1?key", "redis://db0/user:1?key");
var untouched = new Uri("https://h/p?page=2"); if (!ReferenceEquals(p.RedactUri(untouched), untouched)) { bad++; Console.WriteLine("  WRONG an untouched address was rebuilt"); }
foreach (var (raw, want) in new[] {
    ("<https://h/p?page=2&token=T>; rel=\"next\"", "<https://h/p?page=2&token=[REDACTED]>; rel=\"next\""),
    ("5; url=https://h/p?sig=T", "5; url=https://h/p?sig=[REDACTED]"),
    ("https://u:p@h/p?a=1", "https://[REDACTED]@h/p?a=1"),
    ("text/html;q=0.9,*/*;q=0.8", "text/html;q=0.9,*/*;q=0.8"),
    ("/p?a=1&amp;sig=T&amp;b=2", "/p?a=1&amp;sig=[REDACTED]&amp;b=2"), ("flags&key=1", "flags&key=1") })
{
    var got = p.RedactHeaders([("Link", raw)])[0].Value;
    if (got != want) { bad++; Console.WriteLine($"  WRONG header {raw}\n     got {got}"); }
}
foreach (var r in new[] { "***", "a&b#c", "<gone>", "50%", "" })
{
    var q = CaptureRedaction.Secrets(); q.Replacement = r;
    var u = q.RedactUri(new Uri("https://h/p?key=SECRET&page=2"));
    if (u.Query.Contains("SECRET") || !u.Query.EndsWith("&page=2") || u.Fragment != "") { bad++; Console.WriteLine($"  WRONG replacement '{r}' gives {u}"); }
}
Console.WriteLine($"exact cases: {bad} wrong");

// Generated: random addresses with a marked secret under a listed name; none may keep it, none may throw, the rest must not move.
var rnd = new Random(221); string[] secret = CaptureRedaction.DefaultSecretQueryParameters, plain = ["page", "q", "filter[a]", "x", "monkey", "é", "a%20b"];
const string chars = "abcXYZ019-._~%2F%3D+/:@!$'()*,;=[]|^` é漢"; string Junk() => string.Concat(Enumerable.Range(0, rnd.Next(0, 9)).Select(_ => chars[rnd.Next(chars.Length)]));
int leaks = 0, threw = 0, moved = 0, made = 0;
static string Shown(Uri u) { var s = u.ToString(); var cut = s.AsSpan().IndexOfAny('?', '#'); s = cut < 0 ? s : s[..cut]; return s[(s.IndexOf("://") is var i && i < 0 ? 0 : s.IndexOf('/', i + 3) is var j && j < 0 ? s.Length : j)..]; }   // the path, as ToString writes it
for (var i = 0; i < 200_000; i++)
{
    var parts = Enumerable.Range(0, rnd.Next(1, 5)).Select(_ => plain[rnd.Next(plain.Length)] + "=" + Junk()).ToList();
    var name = secret[rnd.Next(secret.Length)]; if (rnd.Next(2) == 0) name = name.ToUpperInvariant();
    var one = name + "=MARK" + Junk() + "MARK";
    // One in four carries it in an address escaped as another parameter's value.
    parts.Insert(rnd.Next(parts.Count + 1), rnd.Next(4) == 0 ? "from=" + Uri.EscapeDataString("https://h/p?page=2&" + name + "=MARK" + Junk().Replace("&", "").Replace("#", "") + "MARK&z=1") : one);
    var text = (rnd.Next(4) switch { 0 => "/", 1 => "http://127.0.0.1:10000/", 2 => "bigquery:///", _ => "https://u:MARK@h.example/" }) + Junk().Replace("?", "").Replace("#", "") + (rnd.Next(5) == 0 ? "#" : "?") + string.Join('&', parts);
    if (!Uri.TryCreate(text, UriKind.RelativeOrAbsolute, out var uri)) continue; made++;
    try
    {
        var r = p.RedactUri(uri); if (r.ToString().Contains("MARK") || r.OriginalString.Contains("MARK")) { leaks++; if (leaks < 4) Console.WriteLine("  LEAK " + text + "  ->  " + r); }
        if (r.OriginalString.Count(c => c == (char)38) != text.Count(c => c == (char)38) || uri.IsAbsoluteUri != r.IsAbsoluteUri || uri.IsAbsoluteUri && (uri.AbsolutePath != r.AbsolutePath || Shown(uri) != Shown(r))) { moved++; if (moved < 4) Console.WriteLine("  MOVED " + text + "  ->  " + r.OriginalString); }
    }
    catch (Exception e) { threw++; if (threw < 4) Console.WriteLine("  THREW " + text + " " + e.Message); }
}
Console.WriteLine($"generated: {made} addresses, {leaks} leaks, {threw} threw, {moved} with a parameter gained or lost");

static double Ns(Action a, int n) { for (var i = 0; i < n / 5; i++) a(); var t = Stopwatch.GetTimestamp(); for (var i = 0; i < n; i++) a(); return Stopwatch.GetElapsedTime(t).TotalNanoseconds / n; }
RequestResponseLog Log(string u) => new("t", "id", HttpMethod.Get, "{}", new Uri(u), [("Accept", "application/json"), ("Host", "h"), ("traceparent", "00-0af7651916cd43dd8448eb211c80319c-b7ad6b7169203331-01"), ("User-Agent", "x/1.0 (a; b)")], "Svc", "App", RequestResponseType.Request, Guid.Empty, Guid.Empty, false);
var a = Log("https://h.example/orders/12"); var b = Log("https://h.example/orders?page=2&size=50&sort=name"); var c = Log("https://acct.blob.core.windows.net/c/b?sv=2025-01-05&ss=b&srt=sco&sp=rl&se=2030-01-01T00%3A00%3A00Z&sig=Ab%2BC%2Fd%3D");
Console.WriteLine($"Apply, ns a record: no query {Ns(() => p.Apply(a), 200_000):F0}, an ordinary query {Ns(() => p.Apply(b), 200_000):F0}, a SAS URL {Ns(() => p.Apply(c), 100_000):F0}");
