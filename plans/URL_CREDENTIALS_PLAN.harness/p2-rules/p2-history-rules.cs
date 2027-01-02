#:package Kronikol@5.35.2
#:property TargetFramework=net10.0
#:property PublishAot=false
// Does replacing a query VALUE (its name kept) move a call's line under any kept history rule? And what does the
// fragment's raw call hold? The published 5.35.2 package, its internals read by reflection.
using System.Collections;
using System.Reflection;
using Kronikol.Tracking;

var asm = typeof(RequestResponseLogger).Assembly;
var shape = asm.GetType("Kronikol.History.InteractionShape")!;
const BindingFlags Any = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
var kept = ((IEnumerable)shape.GetProperty("KeptVersions", Any)!.GetValue(null)!).Cast<int>().ToArray();
var calls = shape.GetMethods(Any).Single(m => m.Name == "Calls" && m.GetParameters() is { Length: 3 } p && p[0].ParameterType == typeof(IEnumerable<RequestResponseLog>));
var raw = shape.GetMethods(Any).Single(m => m.Name == "RawCalls");
var before = asm.GetType("Kronikol.Tracking.RecordedBefore")!;

RequestResponseLog Log(string uri, string? category = null, HttpMethod? m = null) => new("t", "id", m ?? HttpMethod.Get, null,
    new Uri(uri, UriKind.RelativeOrAbsolute), [], "Svc", "App", RequestResponseType.Request, Guid.Empty, Guid.Empty, false, DependencyCategory: category);

string[] Lines(RequestResponseLog log) => kept.Select(v => ((IEnumerable)calls.Invoke(null, [new[] { log }, null, v])!).Cast<object>().Single().ToString()!).ToArray();

var cases = new (string Name, string Raw, string Redacted, string? Category)[]
{
    ("BigQuery Raw", "https://bigquery.googleapis.com/bigquery/v2/projects/p/datasets?key=AIzaSECRET&prettyPrint=false", "https://bigquery.googleapis.com/bigquery/v2/projects/p/datasets?key=[REDACTED]&prettyPrint=false", "BigQuery"),
    ("Blob account, SAS", "https://acct.blob.core.windows.net/?sv=2025-01-05&ss=b&srt=sco&sp=rl&se=2026-12-28T00%3A00%3A00Z&sig=Ab%2BC%2Fd%3D&comp=list", "https://acct.blob.core.windows.net/?sv=2025-01-05&ss=b&srt=sco&sp=rl&se=2026-12-28T00%3A00%3A00Z&sig=[REDACTED]&comp=list", "BlobStorage"),
    ("HTTP, control bytes in value", "https://svc/x?key=%0C%EF%BF%BDzz&page=2", "https://svc/x?key=[REDACTED]&page=2", null),
    ("HTTP, value holds '='", "https://svc/x?key=a==&page=2", "https://svc/x?key=[REDACTED]&page=2", null),
    ("HTTP, value holds a space", "https://svc/x?key=a%20b&page=2", "https://svc/x?key=[REDACTED]&page=2", null),
    ("user info", "https://user:pw@svc/x?page=2", "https://REDACTED:REDACTED@svc/x?page=2", null),
    ("user info, service bus", "servicebus://user:pw@orders/x", "servicebus://REDACTED:REDACTED@orders/x", "ServiceBus"),
    ("relative", "/x?key=abc&page=2", "/x?key=[REDACTED]&page=2", null),
};
Console.WriteLine("kept rules: " + string.Join(", ", kept));
foreach (var c in cases)
{
    var a = Lines(Log(c.Raw, c.Category)); var b = Lines(Log(c.Redacted, c.Category));
    Console.WriteLine($"{c.Name,-32} same under every rule: {a.SequenceEqual(b)}   rule 6: {a[0]}   rule 12: {a[^1]}");
}
Console.WriteLine();
Console.WriteLine("dropping the parameter instead of its value:");
{
    var a = Lines(Log(cases[0].Raw, "BigQuery")); var b = Lines(Log(cases[0].Raw.Replace("key=AIzaSECRET&", ""), "BigQuery"));
    for (var i = 0; i < kept.Length; i++) Console.WriteLine($"  rule {kept[i],-2} same={a[i] == b[i]}  {a[i]}  ->  {b[i]}");
}
Console.WriteLine();
Console.WriteLine("what the fragment's raw call holds (HistoryRawCall), and the values it holds that no rule reads:");
foreach (var c in cases.Take(3))
{
    var call = ((IEnumerable)raw.Invoke(null, [new[] { Log(c.Raw, c.Category) }])!).Cast<object>().Single();
    foreach (var name in new[] { "Path", "Path7", "Path8", "Path9", "Path10" })
        if (call.GetType().GetProperty(name)!.GetValue(call) is string s) Console.WriteLine($"  {c.Name,-30} {name,-6} {s}");
}
// The mark an older classifier leaves: a call now recorded clean whose old address kept the query.
var mark = Activator.CreateInstance(before, [(OneOf<HttpMethod, string>)HttpMethod.Post, new Uri("http://127.0.0.1:9050/projects/p/queries?key=AIzaSECRET"), false])!;
var marked = Log("http://127.0.0.1:9050/projects/p/queries", "BigQuery", HttpMethod.Post);
typeof(RequestResponseLog).GetProperty("RecordedBefore9", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(marked, mark);
var policy = CaptureRedaction.Secrets();
policy.Custom = l => l with { Uri = new Uri(l.Uri.GetLeftPart(UriPartial.Path)) };   // what a consumer can write today
var after = policy.Apply(marked)!;
var rc = ((IEnumerable)raw.Invoke(null, [new[] { after }])!).Cast<object>().Single();
Console.WriteLine();
Console.WriteLine("a marked call, after Secrets() and a Custom hook that strips every query (all a consumer can do today):");
foreach (var name in new[] { "Path", "Path7", "Path8", "Path9", "Path10" })
    if (rc.GetType().GetProperty(name)!.GetValue(rc) is string s) Console.WriteLine($"  {name,-6} {s}");
