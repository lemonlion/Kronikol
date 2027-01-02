#:project ../../../../src/Kronikol.Extensions.ProxyTap/Kronikol.Extensions.ProxyTap.csproj
#:property TargetFramework=net10.0
#:property PublishAot=false
#:property FrameworkReference=Microsoft.AspNetCore.App
// The shipped ProxyTap (5.35.2) in front of a loopback upstream, recording to an NDJSON file, which the process-wide
// RequestResponseLogger.Redaction never sees. The same credential once as a header, once in the query.
using System.Net;
using System.Net.Sockets;
using System.Text;
using Kronikol.Extensions.ProxyTap;
using Kronikol.Ingestion;
using Kronikol.Constants;
using Kronikol.Tracking;

var file = Path.GetFullPath(args[0]);
File.Delete(file);
RequestResponseLogger.Redaction = CaptureRedaction.Secrets();   // set, to show that it does not reach this sink

static int Free() { var l = new TcpListener(IPAddress.Loopback, 0); l.Start(); var p = ((IPEndPoint)l.LocalEndpoint).Port; l.Stop(); return p; }
var up = Free(); var tapPort = Free();
var upstream = new HttpListener(); upstream.Prefixes.Add($"http://127.0.0.1:{up}/"); upstream.Start();
_ = Task.Run(async () => { while (upstream.IsListening) { try { var c = await upstream.GetContextAsync(); c.Response.StatusCode = 200; var b = Encoding.UTF8.GetBytes("{}"); await c.Response.OutputStream.WriteAsync(b); c.Response.Close(); } catch { return; } } });

using (var sink = new NdjsonInteractionWriter(file))
{
    var options = new ProxyTapOptions { ServiceName = "Maps", CallerName = "App", ListenPort = tapPort, ForwardBaseUri = new Uri($"http://127.0.0.1:{up}"), Sink = sink };
    await using var tap = new ProxyTap(options);
    await tap.StartAsync(default);
    using var http = new HttpClient();
    var m = new HttpRequestMessage(HttpMethod.Get, $"http://localhost:{tapPort}/v1/places?key=QUERYSECRET&page=2");
    m.Headers.Add("x-goog-api-key", "HEADERSECRET");
    m.Headers.Add(TestTrackingHttpHeaders.CurrentTestNameHeader, "t"); m.Headers.Add(TestTrackingHttpHeaders.CurrentTestIdHeader, "t1");
    Console.WriteLine((int)(await http.SendAsync(m)).StatusCode);
}
upstream.Stop();
var text = File.ReadAllText(file);
Console.WriteLine($"header secret in the file: {text.Contains("HEADERSECRET")}   query secret in the file: {text.Contains("QUERYSECRET")}");
Console.WriteLine(text.Split('\n')[0]);
