#:project ../../../../src/Kronikol.Extensions.Otlp/Kronikol.Extensions.Otlp.csproj
#:property TargetFramework=net10.0
#:property PublishAot=false
#:property JsonSerializerIsReflectionEnabledByDefault=true
// The prototype of the OTLP receiver mapping an exported HTTP client span into an NDJSON file, which the process-wide
// RequestResponseLogger.Redaction never sees. The span is one an SDK that does not redact url.full sends.
// Usage: dotnet run --file p10-otlptap.cs -- <file.ndjson>
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using Kronikol.Extensions.Otlp;
using Kronikol.Ingestion;
using Kronikol.Tracking;

var file = Path.GetFullPath(args[0]);
File.Delete(file);
RequestResponseLogger.Redaction = CaptureRedaction.Secrets();   // set, to show that it does not reach this sink

static int Free() { var l = new TcpListener(IPAddress.Loopback, 0); l.Start(); var p = ((IPEndPoint)l.LocalEndpoint).Port; l.Stop(); return p; }
const string span = """
{"resourceSpans":[{"resource":{"attributes":[{"key":"service.name","value":{"stringValue":"App"}}]},"scopeSpans":[{"spans":[{
"traceId":"4bf92f3577b34da6a3ce929d0e0e4736","spanId":"00f067aa0ba902b7","name":"GET","kind":3,
"startTimeUnixNano":"1766860800000000000","endTimeUnixNano":"1766860800100000000",
"attributes":[{"key":"http.request.method","value":{"stringValue":"GET"}},{"key":"http.response.status_code","value":{"intValue":"200"}},
{"key":"server.address","value":{"stringValue":"maps.example"}},
{"key":"url.full","value":{"stringValue":"https://user:USERINFOSECRET@maps.example/v1/x?key=QUERYSECRET&page=2"}}]}]}]}]}
""";

async Task Export(IRequestResponseSink sink, Func<string> read, string where)
{
    var port = Free();
    var options = new OtlpTapOptions { ListenPort = port, ListenHost = "127.0.0.1", Sink = sink };
    await using var tap = new OtlpTap(options);
    await tap.StartAsync();
    using var http = new HttpClient();
    var body = new StringContent(span, Encoding.UTF8, new MediaTypeHeaderValue("application/json"));
    var answer = await http.PostAsync($"http://127.0.0.1:{port}/v1/traces", body);
    for (var i = 0; i < 50 && tap.SpansMapped == 0; i++) await Task.Delay(100);
    var text = read();
    Console.WriteLine($"{where}: export answered {(int)answer.StatusCode}, spans mapped {tap.SpansMapped}, query secret kept: {text.Contains("QUERYSECRET")}, user info kept: {text.Contains("USERINFOSECRET")}");
    Console.WriteLine("  " + text.Split('\n')[0]);
}

using (var sink = new NdjsonInteractionWriter(file))
    await Export(sink, () => { using var s = new StreamReader(new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)); return s.ReadToEnd(); }, "into an NDJSON file");
RequestResponseLogger.Clear();
await Export(RequestResponseLoggerSink.Instance, () => string.Join("\n", RequestResponseLogger.RequestAndResponseLogs.Select(l => l.Uri.OriginalString)), "into the process's own store, Secrets() on");
