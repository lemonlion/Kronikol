#:property PublishAot=false
#:property InvariantGlobalization=false
using System.Runtime.InteropServices;
using System.Text;
// Is the text itself stable? A merge and an ingest read a stored text and write Uri.ToString() of what they read, and history keys that
// text, so a text that comes back as another one is a changed call even where the address is the same.
Console.WriteLine($"{RuntimeInformation.FrameworkDescription}, {RuntimeInformation.RuntimeIdentifier}");
static Uri? Read(string text)
{
    if (!Uri.TryCreate(text, UriKind.RelativeOrAbsolute, out var uri)) return null;
    if (!uri.IsAbsoluteUri || !text.EndsWith(' ')) return uri;
    var kept = text.TrimEnd(' ');
    var escaped = kept + string.Concat(Enumerable.Repeat("%20", text.Length - kept.Length));
    return Uri.TryCreate(escaped, UriKind.Absolute, out var whole) ? whole : uri;
}
var random = new Random(2330);
string[] pieces = ["a", "7", "%20", " ", "%C3%A9", "\u00E9", "%25", "%2F", "%5C", "%3F", "%23", "%0A", "%09", "%E2%80%8E", "%E3%80%80", ".", "..", "+", "&", "=", ":", "@", "~", "%7E", "%41", "%F0%9F%98%80", "%FF", "%2B", "%26", "%3D"];
string[] heads = ["http://h/", "https://h:8443/", "http://u@h/", "http://[::1]:80/", "spanner://p/", "redis://db0/", "redis:///0/", "servicebus://orders/", "sqlite:///", "urn:x:", "sql:///C:/Users/", "sql:///C:\\Users\\", "file:///C:/", "file:///home/"];
string Some(int max) => string.Concat(Enumerable.Range(0, random.Next(max + 1)).Select(_ => pieces[random.Next(pieces.Length)] + (random.Next(6) == 0 ? "/" : "")));
var byHead = heads.ToDictionary(h => h, _ => new int[5]); var shown = new Dictionary<string, List<string>>();
var clock = System.Diagnostics.Stopwatch.StartNew();
for (var i = 0; i < 700_000 && clock.Elapsed < TimeSpan.FromSeconds(30); i++)
{
    var head = heads[random.Next(heads.Length)];
    var sent = head + Some(5) + (random.Next(3) == 0 ? "?" + Some(4) : "") + (random.Next(4) == 0 ? "#" + Some(3) : "");
    if (!Uri.TryCreate(sent, UriKind.Absolute, out var captured)) continue;
    var stored = captured.ToString();
    var c = byHead[head]; c[0]++;
    var read = Read(stored); var again = read?.ToString();
    void Show(string kind, string line) { if (!shown.TryGetValue(head + kind, out var l)) shown[head + kind] = l = []; if (l.Count < 2) l.Add($"     {kind}: {line}"); }
    if (stored.Length > 2 * sent.Length - 8 && captured.AbsoluteUri.Length < stored.Length) { c[1]++; Show("written twice by the run", $"{sent}  ->  {stored}"); }
    if (read?.AbsoluteUri != captured.AbsoluteUri) { c[2]++; Show("address differs", $"{captured.AbsoluteUri}  stored {stored}  read {read?.AbsoluteUri}"); }
    if (again != stored) { c[3]++; Show("text differs", $"stored {stored}  written again {again}"); }
    if (again is not null && Read(again)?.ToString() != again) { c[4]++; }
}
Console.WriteLine($"{"head",-22}{"addresses",10}{"twice",8}{"address",9}{"text",8}{"text, 2nd",11}");
foreach (var (head, c) in byHead) Console.WriteLine($"{head,-22}{c[0],10}{c[1],8}{c[2],9}{c[3],8}{c[4],11}");
foreach (var (_, lines) in shown) foreach (var line in lines) Console.WriteLine(line);
