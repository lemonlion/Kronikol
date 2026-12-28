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
/// the engine the product pins. Playwright's Firefox and WebKit, which CI does not install, still ask the CDN.
/// </para>
/// </summary>
internal sealed class EngineMirror
{
    private static readonly Lazy<EngineMirror> Started = new(() => new EngineMirror());

    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly X509Certificate2 _certificate;
    private readonly string _route;
    private int _served;

    /// <summary>The process's mirror, which lives as long as the process does.</summary>
    public static EngineMirror Shared => Started.Value;

    /// <summary>The host the mirror stands in for.</summary>
    public string Host { get; }

    /// <summary>The rule for Chromium's <c>--host-resolver-rules</c>.</summary>
    public string ResolverRule => $"MAP {Host} 127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}";

    /// <summary>The certificate's key as Chromium's <c>--ignore-certificate-errors-spki-list</c> takes it: only this one is let through.</summary>
    public string CertificatePin { get; }

    /// <summary>How many files it has answered with a 200.</summary>
    public int Served => Volatile.Read(ref _served);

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
        // A thread of its own: the suite's tests can hold every pool thread for seconds.
        new Thread(Accept) { IsBackground = true, Name = "engine mirror" }.Start();
    }

    private void Accept()
    {
        while (true)
        {
            var client = _listener.AcceptTcpClient();
            _ = Task.Run(() => Answer(client));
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
                while (!string.IsNullOrEmpty(await reader.ReadLineAsync())) { /* headers */ }

                var (status, body) = Respond(request);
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
            Interlocked.Increment(ref _served);
            return ("200 OK", body);
        }
        catch (InvalidOperationException e)
        {
            return ("502 Bad Gateway", Encoding.UTF8.GetBytes(e.Message));
        }
    }
}
