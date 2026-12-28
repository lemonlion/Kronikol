using System.Collections.Concurrent;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace Kronikol.Tests.EndToEnd;

/// <summary>
/// The CDN's copy of the engine, on this machine. A report names its engine on cdn.jsdelivr.net, every test opens its page in a
/// browser context whose cache is empty, and the suite's browsers were fetching 7.5 MB a page from there until it refused them:
/// 403 for minutes at a time, and with it every test that draws (CI, 2026-12-27 and 28). The suite's Chromium resolves that one
/// host to this server (<see cref="SuiteChromium"/>), which answers with the bytes of <see cref="PinnedEngine"/>.
/// <para>
/// Nothing a page does is mocked: it asks for the address it was written with, over TLS, and its own integrity check passes only
/// the engine the product pins. Firefox and WebKit have no switch that maps a host, so they are given <see cref="Proxy"/>.
/// </para>
/// </summary>
internal sealed class EngineMirror
{
    private static readonly Lazy<EngineMirror> Started = new(() => new EngineMirror());

    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly TcpListener _proxy = new(IPAddress.Loopback, 0);
    private readonly X509Certificate2 _certificate;
    private readonly string _route;
    private readonly ConcurrentDictionary<string, int> _served = new();

    /// <summary>The process's mirror, which lives as long as the process does.</summary>
    public static EngineMirror Shared => Started.Value;

    /// <summary>The host the mirror stands in for.</summary>
    public string Host { get; }

    /// <summary>The rule for Chromium's <c>--host-resolver-rules</c>.</summary>
    public string ResolverRule => $"MAP {Host} 127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}";

    /// <summary>
    /// A proxy that takes a connection to the CDN's host here and any other where it asked to go; a page on this machine is
    /// opened without it. For a browser that takes no <see cref="ResolverRule"/>.
    /// </summary>
    public Proxy Proxy => new() { Server = $"http://127.0.0.1:{((IPEndPoint)_proxy.LocalEndpoint).Port}", Bypass = "127.0.0.1,localhost" };

    /// <summary>The certificate's key as Chromium's <c>--ignore-certificate-errors-spki-list</c> takes it: only this one is let through.</summary>
    public string CertificatePin { get; }

    /// <summary>How many files it has given pages in <paramref name="engine"/>: chromium, firefox or webkit.</summary>
    public int ServedTo(string engine) => _served.GetValueOrDefault(engine);

    private EngineMirror()
    {
        var cdn = new Uri(PinnedEngine.Cdn);
        Host = cdn.Host;
        _route = cdn.AbsolutePath.TrimEnd('/') + "/";

        using var key = RSA.Create(2048);
        var request = new CertificateRequest($"CN={Host}", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var names = new SubjectAlternativeNameBuilder();
        names.AddDnsName(Host);
        request.CertificateExtensions.Add(names.Build());
        using var made = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30));
        // Through a PFX: Windows' TLS does not take a key that was never stored.
        _certificate = X509CertificateLoader.LoadPkcs12(made.Export(X509ContentType.Pfx), null);
        CertificatePin = Convert.ToBase64String(SHA256.HashData(made.PublicKey.ExportSubjectPublicKeyInfo()));

        _listener.Start();
        _proxy.Start();
        // A thread each: the suite's tests can hold every pool thread for seconds.
        new Thread(() => Accept(_listener, Answer)) { IsBackground = true, Name = "engine mirror" }.Start();
        new Thread(() => Accept(_proxy, Tunnel)) { IsBackground = true, Name = "engine mirror's proxy" }.Start();
    }

    private static void Accept(TcpListener listener, Func<TcpClient, Task> handle)
    {
        while (true)
        {
            var client = listener.AcceptTcpClient();
            _ = Task.Run(() => handle(client));
        }
    }

    // CONNECT host:port, which is all a browser asks a proxy for an https address.
    private async Task Tunnel(TcpClient client)
    {
        using (client)
        {
            try
            {
                var near = client.GetStream();
                var head = new StringBuilder();
                var one = new byte[1];
                // A byte at a time, so nothing of the tunnel's own is read with the head.
                while (!head.ToString().EndsWith("\r\n\r\n", StringComparison.Ordinal))
                {
                    if (head.Length > 16384 || await near.ReadAsync(one) == 0)
                        return;
                    head.Append((char)one[0]);
                }

                var request = head.ToString().Split(' ', 3);
                if (request[0] != "CONNECT" || !Uri.TryCreate("tcp://" + request[1], UriKind.Absolute, out var target))
                {
                    await near.WriteAsync("HTTP/1.1 501 Not Implemented\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"u8.ToArray());
                    return;
                }

                using var onward = new TcpClient();
                if (target.Host == Host)
                    await onward.ConnectAsync((IPEndPoint)_listener.LocalEndpoint);
                else
                    await onward.ConnectAsync(target.Host, target.Port);
                await near.WriteAsync("HTTP/1.1 200 Connection Established\r\n\r\n"u8.ToArray());
                var far = onward.GetStream();
                await Task.WhenAny(near.CopyToAsync(far), far.CopyToAsync(near));
            }
            catch (Exception e) when (e is IOException or SocketException) { /* either end closed the connection */ }
        }
    }

    private async Task Answer(TcpClient client)
    {
        using (client)
        {
            try
            {
                await using var stream = new SslStream(client.GetStream());
                await stream.AuthenticateAsServerAsync(_certificate);
                using var reader = new StreamReader(stream, Encoding.ASCII, false, 1024, leaveOpen: true);
                var request = (await reader.ReadLineAsync())?.Split(' ') ?? [];
                var agent = "";
                while (await reader.ReadLineAsync() is { Length: > 0 } header)
                    if (header.StartsWith("User-Agent:", StringComparison.OrdinalIgnoreCase))
                        agent = header;

                var (status, body) = Respond(request);
                if (status == "200 OK")
                    _served.AddOrUpdate(agent.Contains("Firefox/") ? "firefox" : agent.Contains("Chrome/") ? "chromium" : "webkit", 1, (_, n) => n + 1);
                // jsDelivr's own headers, as far as a page can tell them apart.
                await stream.WriteAsync(Encoding.ASCII.GetBytes(
                    $"HTTP/1.1 {status}\r\nAccess-Control-Allow-Origin: *\r\nAccess-Control-Expose-Headers: *\r\nTiming-Allow-Origin: *\r\n" +
                    "Cross-Origin-Resource-Policy: cross-origin\r\nX-Content-Type-Options: nosniff\r\n" +
                    $"Cache-Control: {(status == "200 OK" ? "public, max-age=31536000, s-maxage=31536000, immutable" : "no-store")}\r\n" +
                    $"Content-Type: {(status == "200 OK" ? "application/javascript" : "text/plain")}; charset=utf-8\r\n" +
                    $"Content-Length: {body.Length}\r\nConnection: close\r\n\r\n"));
                await stream.WriteAsync(body);
                await stream.ShutdownAsync();
            }
            catch (Exception e) when (e is IOException or SocketException or AuthenticationException) { /* the browser closed the connection */ }
        }
    }

    private (string Status, byte[] Body) Respond(string[] request)
    {
        try
        {
            var path = request.Length >= 2 && request[0] == "GET" ? Uri.UnescapeDataString(request[1].Split('?')[0]) : "";
            if (!path.StartsWith(_route, StringComparison.Ordinal) || PinnedEngine.Shared.Get(path[_route.Length..]) is not { } body)
                return ("404 Not Found", "no such file"u8.ToArray());
            return ("200 OK", body);
        }
        catch (InvalidOperationException e)
        {
            return ("502 Bad Gateway", Encoding.UTF8.GetBytes(e.Message));
        }
    }
}
