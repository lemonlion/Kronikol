#:property PublishAot=false
#:property Nullable=enable
#:property InvariantGlobalization=false
using System.Runtime.InteropServices;
using System.Text;

// Is escaping the end spaces again a complete inverse of what a report's file loses? roundtrip.cs varied one escape in an ASCII
// address. The runtime trims in more places than the end of the text, and takes another path through an address that holds a
// non-ASCII character (UriExt/Uri.cs: "We need to be sure that there isn't a '?' separated from the path by spaces"), so this one
// adds the end of a path before ? and #, the end of a query before #, each with a non-ASCII character elsewhere, and a random sweep.
// "plain" reads the stored text as 5.35.2 does, "read" as the prototype's RecordedUri.Read does.
Console.WriteLine($"{RuntimeInformation.FrameworkDescription}, {RuntimeInformation.RuntimeIdentifier}");

static Uri? Plain(string text) => Uri.TryCreate(text, UriKind.RelativeOrAbsolute, out var uri) ? uri : null;
static Uri? Read(string text)
{
    if (!Uri.TryCreate(text, UriKind.RelativeOrAbsolute, out var uri)) return null;
    if (!uri.IsAbsoluteUri || !text.EndsWith(' ')) return uri;
    var kept = text.TrimEnd(' ');
    var escaped = kept + string.Concat(Enumerable.Repeat("%20", text.Length - kept.Length));
    return Uri.TryCreate(escaped, UriKind.Absolute, out var whole) ? whole : uri;
}
static string Esc(string s) => string.Concat(Encoding.UTF8.GetBytes(s).Select(b => $"%{b:X2}"));

var escapes = Enumerable.Range(0, 256).Select(b => $"%{b:X2}")
    .Concat(new[] { 0xE9, 0xA0, 0x85, 0x200B, 0x200E, 0x202E, 0x2028, 0x3000, 0xFEFF, 0xFFFD, 0x1F600 }.Select(c => Esc(char.ConvertFromUtf32(c))))
    .Concat(["%20%20", "%20%09", "%2520", "%5C%20", "%20%C3%A9", "%C3%A9%20", Esc("e\u0301"), " ", "  ", "\u00E9", "\u00E9 "]).ToArray();

(string Name, Func<string, string> Build)[] shapes =
[
    ("path end", c => "http://h/foo" + c),
    ("whole path", c => "http://h/" + c),
    ("path end before ?", c => "http://h/foo" + c + "?a=1"),
    ("path end before #", c => "http://h/foo" + c + "#x"),
    ("query end", c => "http://h/q?a=foo" + c),
    ("query end before #", c => "http://h/q?a=foo" + c + "#x"),
    ("empty query before #", c => "http://h/q" + c + "?#x"),
    ("fragment end", c => "http://h/q#foo" + c),
    ("path middle", c => "http://h/foo" + c + "/bar"),
    ("own scheme path end", c => "redis:///0/foo" + c),
    ("no authority", c => "urn:orders:foo" + c),
];
(string Name, Func<string, string> Change)[] company =
[
    ("alone", a => a),
    ("a non-ASCII path before it", a => a.Replace("/foo", "/caf%C3%A9/foo").Replace("/q", "/caf%C3%A9/q")),
    ("a non-ASCII query or fragment after it", a => a.Replace("a=1", "a=%C3%A9").Replace("#x", "#%C3%A9")),
];

int cases = 0, plainLost = 0, readLost = 0;
foreach (var (shape, build) in shapes)
    foreach (var (with, change) in company)
    {
        var lost = new List<string>(); var still = new List<string>(); var n = 0;
        foreach (var e in escapes)
        {
            var sent = change(build(e));
            if (!Uri.TryCreate(sent, UriKind.Absolute, out var captured)) continue;
            n++;
            var stored = captured.ToString();
            if (Plain(stored)?.AbsoluteUriOrText() != captured.AbsoluteUri) lost.Add(e);
            if (Read(stored)?.AbsoluteUriOrText() != captured.AbsoluteUri) still.Add($"{captured.AbsoluteUri} stored {Show(stored)} read {Read(stored)?.AbsoluteUriOrText()}");
        }
        cases += n; plainLost += lost.Count; readLost += still.Count;
        if (lost.Count + still.Count > 0)
            Console.WriteLine($"{shape}, {with}: {n} addresses, plain parse loses {lost.Count} ({string.Join(' ', lost.Select(Show))}), read loses {still.Count}");
        foreach (var line in still.Take(5)) Console.WriteLine("     " + line);
    }
Console.WriteLine($"table: {cases} addresses, plain parse loses {plainLost}, read loses {readLost}");

// Random addresses from the pieces that could matter, so that a combination nobody listed is tried too.
var random = new Random(233);
string[] pieces = ["a", "7", "%20", "%20", " ", "%C3%A9", "\u00E9", "%25", "%2F", "%5C", "%3F", "%23", "%0A", "%09", "%E2%80%8E", "%E3%80%80", ".", "..", "+", "&", "=", ":", "@", "~", "%7E", "%41", "%F0%9F%98%80", "%FF"];
string[] heads = ["http://h/", "https://h:8443/", "http://u@h/", "http://[::1]:80/", "spanner://p/", "redis://db0/", "redis:///0/", "servicebus://orders/", "sqlite:///", "urn:x:"];
string Some(int max) => string.Concat(Enumerable.Range(0, random.Next(max + 1)).Select(_ => pieces[random.Next(pieces.Length)] + (random.Next(6) == 0 ? "/" : "")));
int tried = 0, endsInSpace = 0, plainWrong = 0, readWrong = 0; var shown = new List<string>(); var plainElsewhere = 0;
var clock = System.Diagnostics.Stopwatch.StartNew();
for (var i = 0; i < 1_000_000 && clock.Elapsed < TimeSpan.FromSeconds(40); i++)
{
    var sent = heads[random.Next(heads.Length)] + Some(5) + (random.Next(3) == 0 ? "?" + Some(4) : "") + (random.Next(4) == 0 ? "#" + Some(3) : "");
    if (!Uri.TryCreate(sent, UriKind.Absolute, out var captured)) continue;
    tried++;
    var stored = captured.ToString(); var want = captured.AbsoluteUri;
    var ends = stored.EndsWith(' ');
    if (ends) endsInSpace++;
    if (Plain(stored)?.AbsoluteUriOrText() != want) { plainWrong++; if (!ends) plainElsewhere++; }
    if (Read(stored)?.AbsoluteUriOrText() != want) { readWrong++; if (shown.Count < 12) shown.Add($"{want}  stored {Show(stored)}  read {Read(stored)?.AbsoluteUriOrText()}"); }
}
Console.WriteLine($"random: {tried} addresses, {endsInSpace} stored with an end space; plain parse wrong for {plainWrong} ({plainElsewhere} of them without one); read wrong for {readWrong}");
foreach (var line in shown) Console.WriteLine("     " + line);

static string Show(string s) => "\"" + string.Concat(s.Select(c => c is < ' ' or > '~' ? $"\\u{(int)c:X4}" : c.ToString())) + "\"";

static class Ext { public static string AbsoluteUriOrText(this Uri uri) => uri.IsAbsoluteUri ? uri.AbsoluteUri : uri.OriginalString; }
