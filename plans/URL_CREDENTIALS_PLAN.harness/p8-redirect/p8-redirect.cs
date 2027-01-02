#:package Kronikol@5.35.2
#:property PublishAot=false
#:property JsonSerializerIsReflectionEnabledByDefault=true
// #221: whose address does a call's response record after a redirect? A loopback server answers GET /download with a 302 to
// a signed address, as a blob or release download does, and the client's own handler follows it.
using System.Net;
using System.Net.Sockets;
using System.Text;
using Kronikol.Tracking;

var listener = new TcpListener(IPAddress.Loopback, 0);
listener.Start();
var port = ((IPEndPoint)listener.LocalEndpoint).Port;
_ = Task.Run(async () =>
{
    while (true)
    {
        var client = await listener.AcceptTcpClientAsync();
        _ = Task.Run(async () =>
        {
            using (client)
            {
                var stream = client.GetStream();
                var reader = new StreamReader(stream, Encoding.ASCII);
                while (true)
                {
                    var first = await reader.ReadLineAsync();
                    if (first is null) return;
                    while (await reader.ReadLineAsync() is { Length: > 0 }) { }
                    var answer = first.Contains("/download")
                        ? $"HTTP/1.1 302 Found\r\nLocation: http://127.0.0.1:{port}/store/file.bin?sv=2025-01-05&sig=S3CRETredirect\r\nContent-Length: 0\r\n\r\n"
                        : "HTTP/1.1 200 OK\r\nContent-Length: 2\r\n\r\nok";
                    await stream.WriteAsync(Encoding.ASCII.GetBytes(answer));
                }
            }
        });
    }
});

RequestResponseLogger.Redaction = CaptureRedaction.Secrets();
foreach (var follow in new[] { true, false })
{
    RequestResponseLogger.Clear();
    using var http = new HttpClient(new TestTrackingMessageHandler(new TestTrackingMessageHandlerOptions
    {
        CallerName = "Test", FixedNameForReceivingService = "Files", CurrentTestInfoFetcher = () => ("t", "t")
    }) { InnerHandler = new SocketsHttpHandler { AllowAutoRedirect = follow } });
    var answer = await http.GetAsync($"http://127.0.0.1:{port}/download?id=7");
    Console.WriteLine($"redirects followed: {follow}, status {(int)answer.StatusCode}");
    foreach (var log in RequestResponseLogger.RequestAndResponseLogs)
        Console.WriteLine($"  {log.Type,-8} uri      {log.Uri.PathAndQuery}\n           Location {log.Headers.FirstOrDefault(h => h.Key == "Location").Value ?? "(none)"}");
}
