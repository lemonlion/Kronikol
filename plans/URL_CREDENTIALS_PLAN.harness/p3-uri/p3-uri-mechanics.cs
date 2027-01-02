#:property TargetFramework=net10.0
#:property PublishAot=false
// What System.Uri makes of a URL whose query value was replaced: which replacements survive, what a reparse changes
// in the rest of the address, and which address forms need care. No Kronikol code.
using System.Text;

static void Show(string label, Uri u)
{
    Console.WriteLine($"  {label,-34} ToString={u}");
    if (u.IsAbsoluteUri) Console.WriteLine($"  {"",-34} Absolute={u.AbsoluteUri}  PathAndQuery={u.PathAndQuery}");
}

Console.WriteLine("== 1. replacement text put in as it is");
foreach (var r in new[] { "[REDACTED]", "***", "REDACTED", "<redacted>", "a b", "x&y", "x#y", "%", "50%", "é", "" })
{
    var text = $"https://h.example/p/a%2Fb/c%20d?alt=json&key={r}&page=2";
    var ok = Uri.TryCreate(text, UriKind.Absolute, out var u);
    Console.WriteLine($"  replacement '{r}' parsed={ok}");
    if (ok) { Show("raw", u!); }
    var esc = $"https://h.example/p/a%2Fb/c%20d?alt=json&key={Uri.EscapeDataString(r)}&page=2";
    Show("escaped", new Uri(esc));
}

Console.WriteLine("== 2. a reparse of OriginalString against the uri it came from");
var samples = new (string Name, Uri Uri)[]
{
    ("plain", new Uri("https://h.example/a?b=1")),
    ("escaped slash", new Uri("https://h.example/a%2Fb?b=1")),
    ("base + relative", new Uri(new Uri("https://h.example/base/"), "x/../y%20z?q=a%26b")),
    ("default port", new Uri("https://h.example:443/a?b=1")),
    ("other port", new Uri("http://127.0.0.1:10000/devstoreaccount1/c?sig=a%2Bb%3D")),
    ("custom scheme", new Uri("bigquery:///p/d?x=1")),
    ("userinfo", new Uri("https://user:p%40ss@h.example/a?b=1")),
    ("idn", new Uri("https://bücher.example/ä?b=ü")),
    ("ipv6", new Uri("http://[::1]:8080/a?b=1")),
    ("fragment", new Uri("https://h.example/cb#access_token=abc&x=1")),
    ("relative", new Uri("/orders?key=1", UriKind.Relative)),
    ("no canonicalization", new Uri("https://h.example/a/../b//c?b=1", new UriCreationOptions { DangerousDisablePathAndQueryCanonicalization = true })),
};
foreach (var (name, u) in samples)
{
    var kind = u.IsAbsoluteUri ? UriKind.Absolute : UriKind.Relative;
    var again = new Uri(u.OriginalString, kind);
    var same = again.ToString() == u.ToString() && (!u.IsAbsoluteUri || again.AbsoluteUri == u.AbsoluteUri);
    Console.WriteLine($"  {name,-22} same={same,-5} original={u.OriginalString}  was={u}  now={again}");
}
var flagged = new Uri("https://h.example/a/../b//c?key=K&b=1", new UriCreationOptions { DangerousDisablePathAndQueryCanonicalization = true });
var re = new Uri(flagged.OriginalString.Replace("key=K", "key=[REDACTED]"), new UriCreationOptions { DangerousDisablePathAndQueryCanonicalization = true });
Console.WriteLine($"  flagged, reparsed with the flag: {re}   (plain reparse: {new Uri(flagged.OriginalString)})");

Console.WriteLine("== 3. userinfo replacements");
foreach (var r in new[] { "[REDACTED]", "REDACTED", "REDACTED:REDACTED", "***", "%5BREDACTED%5D", "%5BREDACTED%5D:%5BREDACTED%5D" })
{
    var ok = Uri.TryCreate($"https://{r}@h.example/a?b=1", UriKind.Absolute, out var u);
    Console.WriteLine($"  '{r}' parsed={ok} {(ok ? $"ToString={u} UserInfo={u!.UserInfo} Host={u.Host}" : "")}");
}

Console.WriteLine("== 4. names as sent: case, escapes, repeats, no value, separators");
foreach (var t in new[] { "https://h/p?KEY=1", "https://h/p?%6Bey=1", "https://h/p?api%5Fkey=1", "https://h/p?key", "https://h/p?key=", "https://h/p?key=a=b", "https://h/p?key=1&key=2", "https://h/p?a=1;key=2", "https://h/p??key=1", "https://h/p?a=1&&key=2", "https://h/p?x[key]=1" })
{
    var u = new Uri(t);
    Console.WriteLine($"  {t,-28} ToString={u,-28} Query={u.Query}");
}
