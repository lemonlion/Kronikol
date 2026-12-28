#:property PublishAot=false
#:property InvariantGlobalization=false
using System.Text;
// The text a run writes for each address, one per line, so that two runtimes' texts can be compared.
//   dotnet run --file stored-text.cs -- <out file>
static string Esc(string s) => string.Concat(Encoding.UTF8.GetBytes(s).Select(b => $"%{b:X2}"));
var escapes = Enumerable.Range(0, 256).Select(b => $"%{b:X2}")
    .Concat(new[] { 0xE9, 0xA0, 0x85, 0x200B, 0x200E, 0x202E, 0x2028, 0x3000, 0xFEFF, 0xFFFD, 0x1F600 }.Select(c => Esc(char.ConvertFromUtf32(c))))
    .Concat(["%20%20", "%20%09", "%2520", "%5C%20", "%20%C3%A9", "%C3%A9%20", Esc("e\u0301"), " ", "  ", "\u00E9", "\u00E9 "]).ToArray();
Func<string, string>[] shapes = [c => "http://h/foo" + c, c => "http://h/" + c, c => "http://h/foo" + c + "?a=1", c => "http://h/foo" + c + "#x", c => "http://h/q?a=foo" + c, c => "http://h/q?a=foo" + c + "#x",
    c => "http://h/q#foo" + c, c => "http://h/foo" + c + "/bar", c => "redis:///0/foo" + c, c => "urn:orders:foo" + c, c => "sql:///C:/Users/foo" + c + "/app.db"];
Func<string, string>[] company = [a => a, a => a.Replace("/foo", "/caf%C3%A9/foo").Replace("/q", "/caf%C3%A9/q"), a => a.Replace("a=1", "a=%C3%A9").Replace("#x", "#%C3%A9")];
static string Show(string s) => string.Concat(s.Select(c => c is < ' ' or > '~' ? $"\\u{(int)c:X4}" : c.ToString()));
var lines = new List<string> { $"# {System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription}" };
foreach (var shape in shapes) foreach (var change in company) foreach (var e in escapes)
{
    var sent = change(shape(e));
    lines.Add($"{Show(sent)}\t{(Uri.TryCreate(sent, UriKind.Absolute, out var u) ? $"{u.AbsoluteUri}\t{Show(u.ToString())}|" : "no address\t|")}");
}
File.WriteAllLines(args[0], lines);
Console.WriteLine(lines.Count - 1);
