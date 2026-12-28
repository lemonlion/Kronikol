// How a feed's odder texts are read, on this system: as 5.35.2 read them (UriKind.Absolute, else the path of http://unknown/) and by the shared reader.
#:property PublishAot=false
using System.Runtime.InteropServices;
Console.OutputEncoding = System.Text.Encoding.UTF8;
Console.WriteLine($"{RuntimeInformation.FrameworkDescription}, {RuntimeInformation.RuntimeIdentifier}");
string[] texts = ["http://h/a ", "/orders?page=1", "//h/orders?page=1", "//h/orders ", "///orders", "\\\\h\\orders", "\\orders", "C:\\data\\x.db", "C:/data/x.db ", "/C:/data", "", " ", " /orders", "\t/orders", "?a=1", "#x", "http:", "http://", "http:///x",
    "localhost:5000/orders ", "h:80", "http//h/x", "http://h:port/x", "http://[::1/x", "http://h/\ud800x ", "http://h /x", "urn:orders:7 ", "file:///orders ", "file://h/x ", "mailto:a@b ", "redirect?to=http://h/x ", "http://h ", "http://h? ", "http://h# ", "aws_sqs://b/q ", "a b://h/x ", "http://h/a\n", "http://h/a \n"];
foreach (var t in texts)
{
    string Show(Func<Uri> read) { try { var u = read(); return u.IsAbsoluteUri ? u.AbsoluteUri : "relative <" + u.OriginalString + ">"; } catch (Exception e) { return e.GetType().Name; } }
    var before = Show(() => Uri.TryCreate(t, UriKind.Absolute, out var a) ? a : new Uri("http://unknown" + (t.StartsWith('/') ? t : "/" + t)));
    var after = Show(() => Read(t) is { IsAbsoluteUri: true } r ? r : Read("http://unknown" + (t.StartsWith('/') ? t : "/" + t))!);
    Console.WriteLine($"{System.Text.Json.JsonSerializer.Serialize(t),-34} before {before,-44} after {after}");
}
static Uri? Read(string? text)
{
    if (!Uri.TryCreate(text, UriKind.RelativeOrAbsolute, out var uri)) return null;
    if (!uri.IsAbsoluteUri || !text.EndsWith(' ')) return uri;
    var kept = text.TrimEnd(' ');
    var escaped = kept + string.Concat(Enumerable.Repeat("%20", text.Length - kept.Length));
    return Uri.TryCreate(escaped, UriKind.Absolute, out var whole) ? whole : uri;
}
