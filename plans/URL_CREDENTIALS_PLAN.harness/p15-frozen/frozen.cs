#:property PublishAot=false
using System.Reflection;
using System.Runtime.Loader;
// One DLL's history lines for an address, as recorded with Secrets() on. args: <Kronikol.dll>
var asm = Assembly.LoadFrom(Path.GetFullPath(args[0]));
Type T(string n) => asm.GetType(n, true)!;
var policy = T("Kronikol.Tracking.CaptureRedaction").GetMethod("Secrets")!.Invoke(null, null)!;
var apply = policy.GetType().GetMethod("Apply")!;
var logType = T("Kronikol.Tracking.RequestResponseLog");
var oneOf = logType.GetProperty("Method")!.PropertyType;
var shape = T("Kronikol.History.InteractionShape");
var kept = ((System.Collections.IEnumerable)shape.GetField("KeptVersions", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(null)! ?? (System.Collections.IEnumerable)shape.GetProperty("KeptVersions", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!.GetValue(null)!).Cast<int>().ToArray();
var calls = shape.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic).First(m => m.Name == "Calls" && m.GetParameters() is { Length: 3 } p && p[0].ParameterType.IsGenericType && p[0].ParameterType.GetGenericArguments()[0].Name.StartsWith("RequestResponseLog"));
object Log(Uri uri, string method = "GET")
{
    var ctor = logType.GetConstructors().OrderByDescending(c => c.GetParameters().Length).First();
    var ps = ctor.GetParameters();
    var values = ps.Select(p => p.Name switch { "TestName" or "TestId" => "t", "Method" => oneOf.GetMethods(BindingFlags.Public | BindingFlags.Static).First(m => m.Name == "op_Implicit" && m.GetParameters()[0].ParameterType == typeof(HttpMethod)).Invoke(null, [new HttpMethod(method)]),
        "Uri" => uri, "Headers" => Array.CreateInstance(p.ParameterType.GetElementType()!, 0), "ServiceName" => "S", "CallerName" => "C", "TraceId" or "RequestResponseId" => Guid.NewGuid(), "TrackingIgnore" => false,
        "Type" => Enum.Parse(p.ParameterType, "Request"), _ => p.HasDefaultValue ? p.DefaultValue is null || p.DefaultValue is DBNull ? (p.ParameterType.IsValueType ? Activator.CreateInstance(p.ParameterType) : null) : p.DefaultValue : null }).ToArray();
    return ctor.Invoke(values);
}
string Lines(object log) { var arr = Array.CreateInstance(logType, 1); arr.SetValue(log, 0); return string.Join(" | ", kept.Select(v => v + ": " + string.Join(";", ((System.Collections.IEnumerable)calls.Invoke(null, [arr, null, v])!).Cast<object>().Select(o => o.ToString())))); }

(string Text, bool AsWritten)[] sent =
[
    ("https://maps.example/v1/x?key=S3CRET&page=2", false),
    ("https://u:S3CRET@search.example/orders/4711/_search?q=a", false),
    ("https://acct.blob.core.windows.net/c?sv=2025-01-05&sig=S3CRET%2Fx%3D&comp=list", false),
    ("https://b.s3.example/reports/my%20file%20%C3%A9.json?partNumber=1&uploadId=S3CRET", true),
    ("https://b.s3.example/a/../b//c.json?X-Amz-Signature=S3CRET&X-Amz-Expires=60", true),
    ("https://h.example/caf%C3%A9/a%2Fb?token=S3CRET", false),
    ("https://h.example/copy?from=https%3A%2F%2Facct.example%2Fc%3Fsv%3D1%26sig%3DS3CRET&page=2", false),
    ("https://h.example/p?a=1?sig=S3CRET", false),
    ("https://h.example/cb?state=1#access_token=S3CRET", false),
    ("https://h.example/a%3cb?password=S3%CRET", false),
    ("https://h.example/fetch/https%3A%2F%2Facct.example%2Fc%3Fsv%3D1%26sig%3DkeptINpath", false),
    ("redis://db0/page%3A%2Fsettings%3Fkey%3Dtheme", false),
    ("http://127.0.0.1:9050/bigquery/v2/projects/p/datasets/0af76519-16cd-43dd-8448-eb211c80319c?key=S3CRET&prettyPrint=false", false),
];
foreach (var (text, asWritten) in sent)
{
    var uri = new Uri(text, new UriCreationOptions { DangerousDisablePathAndQueryCanonicalization = asWritten });
    var by = Lines(Log(uri)).Split(" | ").Select(x => (Rule: int.Parse(x[..x.IndexOf(':')]), Line: x[(x.IndexOf(": ") + 2)..])).ToArray();
    var early = by.Where(x => x.Rule < 8).Select(x => x.Line).Distinct().Single(); var late = by.Where(x => x.Rule >= 8).Select(x => x.Line).Distinct().Single();
    string Short(string l) => l["C>S GET ".Length..^2];
    Console.WriteLine($"    [InlineData(\"{text}\", {(asWritten ? "true" : "false")}, \"{Short(early)}\", \"{Short(late)}\")]");
}
