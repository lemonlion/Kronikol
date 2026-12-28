using System.Buffers;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Threading.Channels;
using Kronikol.Extensions.TcpTap.Protocols;
using Kronikol.Reports;
using Kronikol.Tracking;

namespace Kronikol.Extensions.TcpTap;

/// <summary>
/// A transparent, byte-for-byte TCP tee. It listens on a port, opens one upstream connection per accepted
/// connection, and copies bytes both ways <em>unmodified and first</em>; a copy of each segment is handed to a
/// protocol <see cref="IProtocolDecoder"/> on a separate task, which turns commands and replies into Kronikol
/// request/response pairs. Point a service at the tap instead of its database and its calls appear in the
/// sequence diagrams with no change inside the service.
/// </summary>
/// <remarks>
/// <para><b>Forwarding never waits on capture (D3).</b> Each pump tries to enqueue the copy before it writes the
/// bytes downstream, without waiting: the queue is bounded, and a full queue drops the copy and increments
/// <see cref="SegmentsDropped"/>. A decoder that throws is caught and counted; when the error is recoverable
/// (<see cref="TapProtocolException.Recoverable"/>) and <see cref="TcpTapOptions.ResyncAfterOverflow"/> is on
/// the decoder is reset and resumes at the next command boundary (<see cref="DecoderResets"/>), otherwise it is
/// switched off for that one connection (<see cref="DecodingDisabledConnections"/>) — the connection keeps
/// forwarding either way. A <see cref="TcpTapOptions.DecoderFactory"/> that throws costs the connection its decoding
/// the same way, never its forwarding.</para>
/// <para><b>Capture loss is never silent.</b> Every skip, reset, give-up and drop, every connection the tap closed because
/// it could not connect to the real server (<see cref="UpstreamConnectFailures"/>), and every accept that failed
/// (<see cref="AcceptFailures"/>) is a counter, a <see cref="TcpTapOptions.Log"/> line, a
/// <see cref="TcpTapOptions.OnCaptureDegraded"/> event and an entry in <see cref="Diagnostics"/> — the list a host hands
/// to the ingest so it lands in the report.</para>
/// <para>The tap never learns a connection string or a password: it sees only the bytes on an already-open
/// socket, and the decoders drop authentication and handshake commands before anything reaches a sink.</para>
/// <para>Use <see cref="RedisTap"/> or <see cref="MongoTap"/> for the two decoders that ship with the package.</para>
/// </remarks>
public class TcpTap : IAsyncDisposable
{
    /// <summary>The <see cref="System.Diagnostics.ActivitySource"/> name taps emit spans on (see <see cref="TcpTapOptions.EmitActivities"/>).</summary>
    public const string ActivitySourceName = "Kronikol.TcpTap";

    /// <summary>The source the client spans are started on. Attach an OpenTelemetry listener to export them.</summary>
    public static readonly ActivitySource ActivitySource = new(ActivitySourceName);

    private static readonly TimeSpan DropReportInterval = TimeSpan.FromMinutes(1);

    private readonly TcpTapOptions _options;
    private readonly List<TcpListener> _listeners = [];
    private readonly object _lifecycle = new();
    private CancellationTokenSource? _cts;
    private Task? _loop;
    private int _disposed;
    private bool _started;
    private string? _alsoListenTaken;
    private int _live;
    private long _connections;
    private long _interactions;
    private long _decodeErrors;
    private long _droppedClientToServer;
    private long _droppedServerToClient;
    private long _bytesClientToServer;
    private long _bytesServerToClient;
    private long _nextConnectionId;

    private long _oversizePayloadsSkipped;
    private long _bytesSkipped;
    private long _largestOversizePayload;
    private long _decoderResets;
    private long _decodingDisabledConnections;
    private long _connectionsClosedMidMessage;
    private long _stuckConnectionsReaped;
    private long _halfClosedPairsClosed;
    private long _stalledWritesClosed;
    private StallWatch? _watch;
    private long _connectsFailed;
    private long _connectsTimedOut;
    private long _firstConnectFailureAtTicks;
    private string? _lastConnectFailure;
    private long _firstDisabledAtTicks;
    private string? _lastDisabledReason;
    private long _lastInteractionAtTicks;
    private long _bytesSinceLastInteraction;

    /// <summary>Creates a tap for the given options (validated on <see cref="StartAsync"/>).</summary>
    public TcpTap(TcpTapOptions options)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        Accepting = new TapAcceptLoop(
            line => TryLog($"[{_options.DisplayName}] tcp-tap {line}"),
            line => Degrade(0, CaptureDegradationKind.AcceptFailed, line));
    }

    /// <summary>The options this tap runs with.</summary>
    public TcpTapOptions Options => _options;

    /// <summary>The accept loop; a fact makes an accept fail through its seams.</summary>
    internal TapAcceptLoop Accepting { get; }

    /// <summary>The port actually bound — the configured <see cref="TcpTapOptions.ListenPort"/>, or the ephemeral port chosen when it was 0. Zero until started.</summary>
    public int BoundPort { get; private set; }

    /// <summary>Whether the listener is accepting connections.</summary>
    public bool IsListening => _listeners.Count > 0 && _disposed == 0;

    /// <summary>Connections accepted so far.</summary>
    public long ConnectionsAccepted => Interlocked.Read(ref _connections);

    /// <summary>Connections currently open through the tap.</summary>
    public int LiveConnections => Volatile.Read(ref _live);

    /// <summary>Command/reply exchanges recorded so far.</summary>
    public long InteractionsCaptured => Interlocked.Read(ref _interactions);

    /// <summary>
    /// Decode problems of any kind — a decoder reset, a give-up, a pending-queue overflow, a key that could not form a
    /// URI. The specific counters (<see cref="DecoderResets"/>, <see cref="DecodingDisabledConnections"/>, …) say which.
    /// </summary>
    public long DecodeErrors => Interlocked.Read(ref _decodeErrors);

    /// <summary>Byte segments dropped because a connection's decode queue was full. Non-zero means capture (never forwarding) lost data.</summary>
    public long SegmentsDropped => Interlocked.Read(ref _droppedClientToServer) + Interlocked.Read(ref _droppedServerToClient);

    /// <summary>Segments dropped on the service→server direction.</summary>
    public long SegmentsDroppedClientToServer => Interlocked.Read(ref _droppedClientToServer);

    /// <summary>Segments dropped on the server→service direction.</summary>
    public long SegmentsDroppedServerToClient => Interlocked.Read(ref _droppedServerToClient);

    /// <summary>Bytes forwarded from the service to the server.</summary>
    public long BytesClientToServer => Interlocked.Read(ref _bytesClientToServer);

    /// <summary>Bytes forwarded from the server to the service.</summary>
    public long BytesServerToClient => Interlocked.Read(ref _bytesServerToClient);

    /// <summary>Payloads longer than the capture cap that were streamed past instead of buffered. Their interactions were still recorded, as previews.</summary>
    public long OversizePayloadsSkipped => Interlocked.Read(ref _oversizePayloadsSkipped);

    /// <summary>Bytes of oversize payloads that were not kept (the previews are not counted).</summary>
    public long BytesSkipped => Interlocked.Read(ref _bytesSkipped);

    /// <summary>The declared length of the largest payload streamed past so far.</summary>
    public long LargestOversizePayload => Interlocked.Read(ref _largestOversizePayload);

    /// <summary>Times a decoder lost its place and was reset to resume at the next command boundary (see <see cref="TcpTapOptions.ResyncAfterOverflow"/>).</summary>
    public long DecoderResets => Interlocked.Read(ref _decoderResets);

    /// <summary>Connections whose decoding was abandoned for good — the number that must be zero for the diagrams to be complete.</summary>
    public long DecodingDisabledConnections => Interlocked.Read(ref _decodingDisabledConnections);

    /// <summary>Connections that closed with a command unanswered or a message only partly received; their last interaction(s) were not recorded.</summary>
    public long ConnectionsClosedMidMessage => Interlocked.Read(ref _connectionsClosedMidMessage);

    /// <summary>Connections the tap closed because a decoded command sat unanswered for <see cref="TcpTapOptions.ReapStuckConnectionsAfter"/> — see that option for why.</summary>
    public long StuckConnectionsReaped => Interlocked.Read(ref _stuckConnectionsReaped);

    /// <summary>
    /// Pairs the tap closed because one side had finished sending and the other then moved no bytes for
    /// <see cref="TcpTapOptions.HalfClosedTimeout"/>.
    /// </summary>
    public long HalfClosedPairsClosed => Interlocked.Read(ref _halfClosedPairsClosed);

    /// <summary>
    /// Pairs the tap closed because its write to one side did not complete for <see cref="TcpTapOptions.StalledWriteTimeout"/>:
    /// that side had stopped reading.
    /// </summary>
    public long StalledWritesClosed => Interlocked.Read(ref _stalledWritesClosed);

    // The tap's clock (Kronikol.Tests.TcpTap): one for the time limits, the reaper, a segment's time and the accept loop's
    // pause. Set before StartAsync.
    internal TimeProvider Clock
    {
        get => Accepting.Clock;
        set => Accepting.Clock = value;
    }

    // Whether a debugger is attached (Kronikol.Tests.TcpTap): every fact says no, so the suite passes under one too.
    internal Func<bool> DebuggerAttached { get; set; } = static () => System.Diagnostics.Debugger.IsAttached;

    // The watch over the pairs' limits and the reaper, or null when none is on (Kronikol.Tests.TcpTap).
    internal StallWatch? Watch => _watch;

    // What the watch's entries wait on, as it names them.
    internal const string HalfClosedPhase = "half-closed pair";
    internal const string WritePhase = "write";
    internal const string ReaperPhase = "unanswered command";

    /// <summary>
    /// Connections the tap closed without forwarding anything, because it could not connect to
    /// <see cref="TcpTapOptions.ForwardHost"/>:<see cref="TcpTapOptions.ForwardPort"/> within
    /// <see cref="TcpTapOptions.ConnectTimeout"/>, or at all. A connect cut short by the tap's own disposal is not counted.
    /// Each is also logged, raised as <see cref="CaptureDegradationKind.UpstreamConnectFailed"/> and reported by
    /// <see cref="Diagnostics"/>.
    /// </summary>
    public long UpstreamConnectFailures => Interlocked.Read(ref _connectsFailed) + Interlocked.Read(ref _connectsTimedOut);

    /// <summary>
    /// Accepts that failed while the tap was running; on Linux, a process out of file descriptors is one cause. The tap
    /// keeps listening and tries again, pausing up to a second between tries, so callers that arrive meanwhile wait in the
    /// listen queue. Raised as <see cref="CaptureDegradationKind.AcceptFailed"/> and reported by <see cref="Diagnostics"/>.
    /// </summary>
    public long AcceptFailures => Accepting.Failures;

    /// <summary>When the last interaction was recorded, or null when none has been.</summary>
    public DateTimeOffset? LastInteractionAt
    {
        get
        {
            var ticks = Interlocked.Read(ref _lastInteractionAtTicks);
            return ticks == 0 ? null : new DateTimeOffset(ticks, TimeSpan.Zero);
        }
    }

    /// <summary>Bytes forwarded (both directions) since the last recorded interaction — the stall detector's input.</summary>
    public long BytesSinceLastInteraction => Interlocked.Read(ref _bytesSinceLastInteraction);

    /// <summary>
    /// Starts listening. Throws if the options are invalid or the port cannot be bound, and a start that throws can be tried
    /// again. A tap starts once: a second start throws <see cref="InvalidOperationException"/>, and a start after
    /// <see cref="DisposeAsync"/> throws <see cref="ObjectDisposedException"/>.
    /// </summary>
    /// <param name="cancellationToken">
    /// Aborts a start that has not begun. Once the tap has started it has no effect: <see cref="DisposeAsync"/> stops the tap.
    /// </param>
    public Task StartAsync(CancellationToken cancellationToken = default)
    {
        // One lock over the start and the stop's first step, so a stop that arrives mid-start waits for it and then stops
        // what it bound, and a start after the stop binds nothing.
        lock (_lifecycle)
        {
            ObjectDisposedException.ThrowIf(_disposed == 1, this);
            if (_started)
                throw new InvalidOperationException("This tap has already been started; a tap starts once and stops when it is disposed.");
            cancellationToken.ThrowIfCancellationRequested();
            _options.Validate();
            // Only the first listener's bind can throw, before anything is bound, so a start that throws can be tried again.
            Listen();

            // Once the port is bound: a start that throws leaves no heartbeat behind to hold the tap.
            if (_options.HalfClosedLimit is not null || _options.StalledWriteLimit is not null || _options.ReapStuckConnectionsAfter is not null)
                _watch = new StallWatch(Clock, DebuggerAttached, line => TryLog($"[{_options.DisplayName}] tcp-tap {line}"));

            // The tap's own lifetime. The token given to StartAsync governs the start alone, as IHostedService's does: linked
            // to it, a token cancelled after the start ended the accept loops and left the listeners open, so callers
            // connected and were never served.
            _cts = new CancellationTokenSource();
            var token = _cts.Token;
            _loop = Task.WhenAll(_listeners.Select(l => Task.Run(() => AcceptLoopAsync(l, token), CancellationToken.None)));
            _started = true;
        }

        TryLog($"[{_options.DisplayName}] tcp-tap listening on {HostAndPort(_options.ListenHost, BoundPort)} → {ForwardTarget}");
        return Task.CompletedTask;
    }

    /// <summary>Binds the listening sockets for <see cref="TcpTapOptions.ListenHost"/>.</summary>
    private void Listen()
    {
        var host = _options.ListenHost;

        // Every interface: one dual-mode IPv6 socket serves IPv4 callers too, as OtlpTap's does. On IPv4 alone, a client
        // that dialled "localhost" on Windows tried ::1 first and waited about 2 s for its refusal on every connect.
        if (host is "*" or "+" && Socket.OSSupportsIPv6)
        {
            TcpListener? dual = null;
            try
            {
                dual = CreateListener(IPAddress.IPv6Any, _options.ListenPort);
                dual.Server.DualMode = true;
                dual.Start(_options.AcceptBacklog);
                Listening(dual);
                return;
            }
            catch (Exception ex) when (ex is SocketException { SocketErrorCode: not SocketError.AddressAlreadyInUse } or NotSupportedException)
            {
                dual?.Stop(); // no IPv6 here after all: every IPv4 interface, as before
            }
        }

        var listener = CreateListener(ResolveBindAddress(host), _options.ListenPort);
        listener.Start(_options.AcceptBacklog);
        Listening(listener);

        // "localhost" is two addresses, and Windows tries ::1 first and takes about 2 s to give up on one that refuses: a
        // client that dialled the tap by name paid that on every connect while the tap listened on 127.0.0.1 alone.
        if (IsLocalhost(host) && Socket.OSSupportsIPv6)
            AlsoListen(IPAddress.IPv6Loopback);
    }

    private void Listening(TcpListener listener)
    {
        _listeners.Add(listener);
        if (BoundPort == 0)
            BoundPort = ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    /// <summary>Listens on <paramref name="address"/> too, on the same port; a failure is logged and skipped, never fatal.</summary>
    private void AlsoListen(IPAddress address)
    {
        var endpoint = new IPEndPoint(address, BoundPort);
        TcpListener? listener = null;
        try
        {
            listener = CreateListener(address, BoundPort);
            listener.Start(_options.AcceptBacklog);
            Listening(listener);
        }
        catch (Exception ex) when (ex is SocketException or NotSupportedException)
        {
            listener?.Stop();
            if (ex is SocketException { SocketErrorCode: SocketError.AddressAlreadyInUse })
            {
                // Something else holds the port there, and a client that tries that address first reaches it, not the tap.
                Volatile.Write(ref _alsoListenTaken, endpoint.ToString());
                TryLog($"[{_options.DisplayName}] tcp-tap could not also listen on {endpoint}, which something else holds ({ex.Message}); a client that dials {_options.ListenHost} and tries {address} first may reach it instead of the tap, and its calls are then missing");
            }
            else
            {
                TryLog($"[{_options.DisplayName}] tcp-tap could not also listen on {endpoint} ({ex.Message}); a client that dials {_options.ListenHost} reaches the tap over {IPAddress.Loopback} alone");
            }
        }
    }

    private static bool IsLocalhost(string host) =>
        host.Equals("localhost", StringComparison.OrdinalIgnoreCase) || host.Equals("localhost.", StringComparison.OrdinalIgnoreCase);

    private static IPAddress ResolveBindAddress(string host)
    {
        if (IPAddress.TryParse(host, out var parsed))
            return parsed;
        if (IsLocalhost(host))
            return IPAddress.Loopback;
        if (host is "*" or "+")
            return IPAddress.Any;
        var addresses = Dns.GetHostAddresses(host);
        return addresses.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork)
               ?? addresses.FirstOrDefault()
               ?? IPAddress.Loopback;
    }

    // Makes a listening socket (Kronikol.Tests.TcpTap): a fact makes the second one fail as a process out of descriptors does.
    internal Func<IPAddress, int, TcpListener> CreateListener { get; set; } = static (address, port) => new TcpListener(address, port);

    private Task AcceptLoopAsync(TcpListener listener, CancellationToken ct) =>
        Accepting.RunAsync(listener, client =>
        {
            Interlocked.Increment(ref _connections);
            _ = Task.Run(() => HandleConnectionAsync(client, ct), CancellationToken.None);
        }, ct);

    private async Task HandleConnectionAsync(TcpClient client, CancellationToken ct)
    {
        Interlocked.Increment(ref _live);
        var id = Interlocked.Increment(ref _nextConnectionId);
        TcpClient? upstream = null;
        IProtocolDecoder? decoder = null;
        try
        {
            client.NoDelay = true;
            var caller = client.Client.RemoteEndPoint as IPEndPoint;

            upstream = await ConnectUpstreamAsync(id, caller, ct).ConfigureAwait(false);
            if (upstream is null)
                return;

            var context = new TcpTapConnectionContext(this, id, caller);
            decoder = CreateDecoder(context);

            var channel = Channel.CreateBounded<TapSegment>(new BoundedChannelOptions(_options.ChannelCapacity)
            {
                FullMode = BoundedChannelFullMode.Wait,
                SingleReader = true,
                SingleWriter = false,
                AllowSynchronousContinuations = false,
            });

            var pumpState = new ConnectionPumpState(id);
            if (decoder is null)
                Volatile.Write(ref pumpState.DecodingBroken, 1);
            var decodeTask = Task.Run(() => DecodeLoopAsync(channel.Reader, decoder, context, pumpState), CancellationToken.None);

            // The pair's own token, linked to the tap's: a time limit cancels it and disposes both sockets, and each pump
            // takes the cancelled read or write for its end (plans/TAP_CALLER_TIME_LIMITS_PLAN.md §4.5 item 4).
            using var pair = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var limits = new PairLimits(this, id, pair, client, upstream);
            StallWatch.Entry? reaper = null;
            try
            {
                var clientStream = client.GetStream();
                var upstreamStream = upstream.GetStream();
                var toServer = PumpAsync(clientStream, upstreamStream, upstream.Client, TapDirection.ClientToServer, channel.Writer, pumpState, pair.Token, limits);
                var toClient = PumpAsync(upstreamStream, clientStream, client.Client, TapDirection.ServerToClient, channel.Writer, pumpState, pair.Token, limits);

                // The reaper reads the decoder; a connection without one has nothing for it to read.
                reaper = _options.ReapStuckConnectionsAfter is { } threshold && decoder is not null
                    ? WatchForStuck(client, upstream, decoder, pumpState, threshold, limits)
                    : null;

                await Task.WhenAll(toServer, toClient).ConfigureAwait(false);
            }
            finally
            {
                // However the pumps ended, nothing of the pair is watched past them: its write entry lives as long as it does.
                Volatile.Write(ref pumpState.Closed, 1);
                reaper?.TryEnd();
                limits.End();
            }

            channel.Writer.TryComplete();
            await decodeTask.ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            // Unexpected, whether or not the tap is stopping: the connect sorts its own failures, and the pumps, the decode
            // loop and the reaper end quietly. A catch kept here for "shutting down" used to take a connect timeout for one.
            TryLog($"[{_options.DisplayName}] tcp-tap connection {id} error: {ex.GetType().Name}: {ex.Message}");
        }
        finally
        {
            try { decoder?.Dispose(); } catch (Exception ex) { TryLog($"[{_options.DisplayName}] tcp-tap decoder dispose failed: {ex.Message}"); }
            upstream?.Dispose();
            client.Dispose();
            Interlocked.Decrement(ref _live);
        }
    }

    /// <summary>
    /// Connects the upstream half of a connection and sorts a failure by the tap's own tokens, never by the exception's
    /// type: a connect that ran past <see cref="TcpTapOptions.ConnectTimeout"/> and one cut short because the tap is
    /// stopping throw the same <see cref="OperationCanceledException"/> (plans/TCPTAP_FAILED_CONNECT_PLAN.md §2.3). The
    /// tap stopping is nobody's failure; a timeout and any other failure are counted, logged, raised and reported.
    /// Returns the connected upstream, or null when the connect did not succeed.
    /// </summary>
    private async Task<TcpClient?> ConnectUpstreamAsync(long id, IPEndPoint? caller, CancellationToken ct)
    {
        using var connectCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        if (_options.ConnectLimit is { } deadline)
            connectCts.CancelAfter(deadline);
        TcpClient? upstream = null;
        try
        {
            // Inside the counted path: with the process out of file descriptors the accept can take the last one, and
            // the upstream's socket then cannot be made.
            upstream = CreateUpstream();
            // IPv4 first: "localhost" is ::1 first on Windows, which takes about 2 s to give up on an address that refuses,
            // so a server on 127.0.0.1 alone cost every connection 2 s. A server on ::1 alone pays that instead. An address
            // is connected to as it is, with no lookup, which would refuse 0.0.0.0 and ::.
            var addresses = IPAddress.TryParse(_options.ForwardHost, out var literal)
                ? [literal]
                : await ResolveForward(_options.ForwardHost, connectCts.Token).ConfigureAwait(false);
            await upstream.ConnectAsync(IPv4First(addresses), _options.ForwardPort, connectCts.Token).ConfigureAwait(false);
            return upstream;
        }
        catch (Exception) when (ct.IsCancellationRequested)
        {
            upstream?.Dispose();
            return null; // the tap is stopping: not the upstream's doing
        }
        catch (OperationCanceledException) when (connectCts.IsCancellationRequested)
        {
            upstream?.Dispose();
            CountConnectFailure(id, caller, exception: null);
            return null;
        }
        catch (Exception ex)
        {
            upstream?.Dispose();
            CountConnectFailure(id, caller, ex);
            return null;
        }
    }

    // Makes the upstream's client (Kronikol.Tests.TcpTap): a fact makes it fail as a process out of descriptors does.
    internal Func<TcpClient> CreateUpstream { get; set; } = static () => new TcpClient { NoDelay = true };

    // Resolves ForwardHost's name (Kronikol.Tests.TcpTap): a fact puts ::1 first on every platform, as Windows does.
    internal Func<string, CancellationToken, Task<IPAddress[]>> ResolveForward { get; set; } =
        static (host, ct) => Dns.GetHostAddressesAsync(host, ct);

    /// <summary>A connect to the real server that failed (<paramref name="exception"/>) or ran out of time (null).</summary>
    private void CountConnectFailure(long id, IPEndPoint? caller, Exception? exception)
    {
        // Counted before anything is logged or raised: a callback that throws can lose neither the count nor the pair.
        Interlocked.CompareExchange(ref _firstConnectFailureAtTicks, Clock.GetUtcNow().UtcTicks, 0);
        if (exception is null)
        {
            Interlocked.Increment(ref _connectsTimedOut);
        }
        else
        {
            Volatile.Write(ref _lastConnectFailure, TapAcceptLoop.Describe(exception));
            Interlocked.Increment(ref _connectsFailed);
        }

        var detail = exception is null
            ? string.Create(CultureInfo.InvariantCulture, $"could not connect to {ForwardTarget} within ConnectTimeout ({_options.ConnectTimeout}); closed it without forwarding anything")
            : $"could not connect to {ForwardTarget} ({TapAcceptLoop.Describe(exception)}); closed it without forwarding anything";
        TryLog($"[{_options.DisplayName}] tcp-tap connection {id} from {caller?.ToString() ?? "an unknown address"}: {detail}");
        Degrade(id, CaptureDegradationKind.UpstreamConnectFailed, detail);
    }

    /// <summary>The addresses a name resolved to, IPv4 first, each family in the resolver's order.</summary>
    internal static IPAddress[] IPv4First(IPAddress[] addresses) =>
    [
        .. addresses.Where(a => a.AddressFamily == AddressFamily.InterNetwork),
        .. addresses.Where(a => a.AddressFamily != AddressFamily.InterNetwork),
    ];

    private string ForwardTarget => HostAndPort(_options.ForwardHost, _options.ForwardPort);

    /// <summary>A host and port as the tap's lines name them: an address as its endpoint prints (IPv6 in brackets, once).</summary>
    internal static string HostAndPort(string host, int port) =>
        IPAddress.TryParse(host, out var address)
            ? new IPEndPoint(address, port).ToString()
            : string.Create(CultureInfo.InvariantCulture, $"{host}:{port}");

    /// <summary>
    /// The <see cref="Diagnostics"/> line for connections the tap could not forward. A cause whose count is zero is left
    /// out, and the words hold on Windows, where a refusal can arrive as a timeout: "no connection within ConnectTimeout",
    /// never "the server did not answer".
    /// </summary>
    internal static string ConnectFailureLine(
        string name, string target, string caller, string service, long failed, long timedOut, string? lastFailure,
        TimeSpan connectTimeout, DateTimeOffset first)
    {
        var causes = new List<string>(2);
        if (failed > 0)
            causes.Add(string.Create(CultureInfo.InvariantCulture, $"{failed:N0} failed, the last with {lastFailure}"));
        if (timedOut > 0)
            causes.Add(string.Create(CultureInfo.InvariantCulture, $"{timedOut:N0} got no connection within ConnectTimeout {connectTimeout}"));
        return string.Create(CultureInfo.InvariantCulture,
            $"{name}: {failed + timedOut:N0} connection(s) could not be forwarded, because the tap could not connect to {target} ({string.Join("; ", causes)}), the first at {first:HH:mm:ss}Z; the tap closed each one, so {caller}'s commands on them never reached {service}");
    }

    /// <summary>
    /// Builds the connection's decoder. A factory is user code whenever a host tees its own protocol, and one that throws
    /// or returns no decoder costs the connection its decoding, never its forwarding: counted and reported as decoding
    /// disabled, and null.
    /// </summary>
    private IProtocolDecoder? CreateDecoder(TcpTapConnectionContext context)
    {
        IProtocolDecoder? decoder;
        try
        {
            decoder = _options.DecoderFactory!(context);
        }
        catch (Exception ex)
        {
            Interlocked.Increment(ref _decodeErrors);
            DisableDecoding(context.ConnectionId, $"{ex.GetType().Name}: {ex.Message}", "the decoder factory threw");
            return null;
        }

        if (decoder is null)
        {
            Interlocked.Increment(ref _decodeErrors);
            DisableDecoding(context.ConnectionId, "DecoderFactory returned null", "the decoder factory returned no decoder");
        }

        return decoder;
    }

    /// <summary>
    /// Copies one direction. Each read is queued for decoding <em>before</em> it is written downstream: both
    /// directions share one queue, and the far side cannot answer bytes it has not been sent, so a reply is always
    /// queued after the command it answers. Written downstream first, a fast reply could be queued ahead of its
    /// command, and the decoder paired it with nothing and left the command unanswered until the reaper closed a
    /// healthy connection. The queue write is non-blocking, so the pump is never slowed by capture.
    /// </summary>
    internal async Task PumpAsync(
        Stream source, Stream destination, Socket destinationSocket, TapDirection direction,
        ChannelWriter<TapSegment> writer, ConnectionPumpState state, CancellationToken ct, PairLimits? limits = null)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(_options.ReadBufferBytes);
        try
        {
            while (true)
            {
                int read;
                try
                {
                    read = await source.ReadAsync(buffer.AsMemory(0, _options.ReadBufferBytes), ct).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is IOException or ObjectDisposedException or SocketException or OperationCanceledException)
                {
                    break;
                }

                if (read == 0)
                    break;

                limits?.Progress();
                var copy = buffer.AsSpan(0, read).ToArray();
                if (!writer.TryWrite(new TapSegment(direction, copy, Clock.GetUtcNow())))
                    CountDrop(direction, state);

                // A write marked while it is pending: one that does not complete within StalledWriteTimeout means the
                // destination has stopped reading. Its end and its limit settle by one move on the mark.
                var mark = limits?.BeginWrite(direction) ?? 0;
                bool settled;
                try
                {
                    await destination.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is IOException or ObjectDisposedException or SocketException or OperationCanceledException)
                {
                    break;
                }
                finally
                {
                    settled = limits?.EndWrite(direction, mark) ?? true;
                }

                if (!settled)
                    break; // the limit fired first: the pair is being closed
                limits?.Progress();

                if (direction == TapDirection.ClientToServer)
                    Interlocked.Add(ref _bytesClientToServer, read);
                else
                    Interlocked.Add(ref _bytesServerToClient, read);
                Interlocked.Add(ref _bytesSinceLastInteraction, read);
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
            // Half-close: tell the far side this direction is done, but keep the other one pumping, for as long as it moves
            // bytes within HalfClosedTimeout.
            try { destinationSocket.Shutdown(SocketShutdown.Send); }
            catch (Exception ex) when (ex is SocketException or ObjectDisposedException) { /* already gone */ }
            limits?.PumpEnded(direction);
        }
    }

    /// <summary>
    /// The stuck-connection reaper (<see cref="TcpTapOptions.ReapStuckConnectionsAfter"/>): closes both
    /// sockets of a connection on which a DECODED COMMAND has sat unanswered for the configured span —
    /// the signature of a client whose pipeline has wedged, never of a healthy one (Redis and Mongo
    /// answer in milliseconds; even a streamed oversize payload completes orders of magnitude sooner).
    /// A genuinely idle connection — a pool member between checkouts — has nothing unanswered and is
    /// never touched; a first version that reaped on SILENCE killed exactly those and made things
    /// worse. When decoding has been disabled for the connection the tap is blind and never guesses.
    /// Observed live 2026-08-24: a machine-wide stall wedged StackExchange.Redis 2.6.x inside
    /// data-insights — 18 sent commands unanswered forever, no timeout, no reconnect, every request in
    /// the service hung — and a closed socket is the one signal such a client reliably recovers from.
    /// <para>The heartbeat checks it on the tap's monotonic clock: a command's wall-clock age is taken once, when the
    /// reaper first sees it as the oldest unanswered, and monotonic time is added from then on, so a jump of the wall
    /// clock cannot age it. It acts under a debugger too, as it did before any time limit existed.</para>
    /// </summary>
    private StallWatch.Entry? WatchForStuck(
        TcpClient client, TcpClient upstream, IProtocolDecoder decoder, ConnectionPumpState state, TimeSpan threshold, PairLimits limits)
    {
        var gate = new object();
        DateTimeOffset? sighted = null;
        long sightedAt = 0;
        var ageAtSighting = TimeSpan.Zero;
        StallWatch.Entry? entry = null;
        entry = _watch?.WatchWhen(ReaperPhase, threshold, due: () =>
        {
            // The clock is read before the lock is taken (plans/TAP_CALLER_TIME_LIMITS_PLAN.md §4.2 item 3): a fake clock runs
            // due timers on whichever thread reads it.
            var nowStamp = Clock.GetTimestamp();
            var now = Clock.GetUtcNow();
            lock (gate)
            {
                // Two ways the decoder's pending state stops meaning what the reaper reads it to mean:
                // decoding was disabled outright, or a segment was dropped. After a drop the decoder is
                // missing bytes it will never be given - and if the dropped segment was a REPLY, the
                // command it answered stays unanswered for ever and a working connection looks wedged.
                if (Volatile.Read(ref state.Closed) != 0
                    || Volatile.Read(ref state.DecodingBroken) != 0
                    || Volatile.Read(ref state.DecodeViewIncomplete) != 0)
                {
                    entry?.TryEnd();
                    return false;
                }

                DateTimeOffset? since;
                try
                {
                    since = decoder.OldestUnansweredSince;
                }
                catch (Exception)
                {
                    entry?.TryEnd(); // a decoder that throws here is a decoder the reaper must not act on
                    return false;
                }

                if (since is not { } oldest)
                {
                    sighted = null;
                    return false;
                }

                if (sighted != oldest)
                {
                    sighted = oldest;
                    sightedAt = nowStamp;
                    ageAtSighting = now - oldest;
                }

                return ageAtSighting + Clock.GetElapsedTime(sightedAt, nowStamp) >= threshold;
            }
        }, fired: () =>
        {
            // The pair closes once: a time limit that came due in the same beat may have closed it already.
            if (!limits.TryCloseForReaper())
                return;
            var now = Clock.GetUtcNow();
            DateTimeOffset oldest;
            lock (gate)
                oldest = sighted ?? now;
            Interlocked.Increment(ref _stuckConnectionsReaped);
            var detail = string.Create(CultureInfo.InvariantCulture, $"a command sent at {oldest:HH:mm:ss}Z is still unanswered after {threshold} — closed so a wedged client can reconnect");
            TryLog($"[{_options.DisplayName}] tcp-tap connection {state.ConnectionId} reaped: {detail}");
            Degrade(state.ConnectionId, CaptureDegradationKind.StuckConnectionReaped, detail);
            try { client.Dispose(); } catch { /* already closing */ }
            try { upstream.Dispose(); } catch { /* already closing */ }
        }, evenUnderDebugger: true);
        return entry;
    }

    private void CountDrop(TapDirection direction, ConnectionPumpState state)
    {
        // Forwarding is unaffected by a drop, but the decoder's view of this connection now has a hole
        // in it, so the stuck-connection reaper must not act on it again.
        Volatile.Write(ref state.DecodeViewIncomplete, 1);

        var total = direction == TapDirection.ClientToServer
            ? Interlocked.Increment(ref _droppedClientToServer)
            : Interlocked.Increment(ref _droppedServerToClient);
        if (total == 1)
            TryLog($"[{_options.DisplayName}] tcp-tap decode queue full ({direction}) — capture is dropping segments; forwarding is unaffected.");

        // The hot path: tell the host at most once per connection per minute.
        var now = Environment.TickCount64;
        var last = Volatile.Read(ref state.LastDropReportTicks);
        if (last != 0 && now - last < DropReportInterval.TotalMilliseconds)
            return;
        if (Interlocked.CompareExchange(ref state.LastDropReportTicks, now, last) == last)
            Degrade(state.ConnectionId, CaptureDegradationKind.SegmentsDropped,
                $"decode queue full ({direction}) — segments dropped; interactions on this connection may be missing or mis-paired");
    }

    private async Task DecodeLoopAsync(ChannelReader<TapSegment> reader, IProtocolDecoder? decoder, TcpTapConnectionContext context, ConnectionPumpState state)
    {
        // A connection whose decoder factory threw has none: its segments are drained undecoded.
        var decoding = decoder is not null;
        try
        {
            await foreach (var segment in reader.ReadAllAsync(CancellationToken.None).ConfigureAwait(false))
            {
                if (!decoding || decoder is null)
                    continue; // keep draining so the pumps never see a full queue

                try
                {
                    if (segment.Direction == TapDirection.ClientToServer)
                        decoder.OnClientToServer(segment.Data, segment.Timestamp);
                    else
                        decoder.OnServerToClient(segment.Data, segment.Timestamp);
                }
                catch (Exception ex)
                {
                    decoding = HandleDecodeError(decoder, context, ex);
                    if (!decoding)
                    {
                        // The reaper reads the decoder's pending state; with decoding gone that
                        // state is frozen mid-flight and must never read as a wedged client.
                        Volatile.Write(ref state.DecodingBroken, 1);
                    }
                }
            }

            if (decoding && decoder is not null)
                decoder.OnConnectionClosed();
        }
        catch (Exception ex)
        {
            Volatile.Write(ref state.DecodingBroken, 1);
            Interlocked.Increment(ref _decodeErrors);
            DisableDecoding(context.ConnectionId, ex, "decode loop error");
        }
    }

    /// <summary>
    /// The policy for a decoder exception: a recoverable protocol error with <see cref="TcpTapOptions.ResyncAfterOverflow"/>
    /// on resets the decoder and decoding continues (true); anything else disables decoding for the connection (false).
    /// Every outcome is counted, logged and reported through <see cref="TcpTapOptions.OnCaptureDegraded"/>.
    /// </summary>
    internal bool HandleDecodeError(IProtocolDecoder decoder, TcpTapConnectionContext context, Exception ex)
    {
        Interlocked.Increment(ref _decodeErrors);
        if (ex is TapProtocolException { Recoverable: true } && _options.ResyncAfterOverflow && TryReset(decoder, context))
        {
            Interlocked.Increment(ref _decoderResets);
            var detail = $"{ex.GetType().Name}: {ex.Message}";
            TryLog(
                $"[{_options.DisplayName}] tcp-tap decoder reset on connection {context.ConnectionId} ({detail}); " +
                "resuming at the next command boundary — the first interaction after it is stamped \"pairing uncertain\". Forwarding continues untouched.");
            Degrade(context.ConnectionId, CaptureDegradationKind.DecoderReset, detail);
            return true;
        }

        DisableDecoding(context.ConnectionId, ex, "decoder gave up");
        return false;
    }

    private bool TryReset(IProtocolDecoder decoder, TcpTapConnectionContext context)
    {
        try
        {
            return decoder.TryReset();
        }
        catch (Exception ex)
        {
            TryLog($"[{_options.DisplayName}] tcp-tap decoder reset threw on connection {context.ConnectionId} ({ex.GetType().Name}: {ex.Message}).");
            return false;
        }
    }

    private void DisableDecoding(long connectionId, Exception ex, string what) =>
        DisableDecoding(connectionId, $"{ex.GetType().Name}: {ex.Message}", what);

    private void DisableDecoding(long connectionId, string detail, string what)
    {
        Interlocked.Increment(ref _decodingDisabledConnections);
        var now = DateTimeOffset.UtcNow;
        Interlocked.CompareExchange(ref _firstDisabledAtTicks, now.UtcTicks, 0);
        Volatile.Write(ref _lastDisabledReason, detail);
        TryLog(
            $"[{_options.DisplayName}] tcp-tap {what} on connection {connectionId} ({detail}); " +
            "nothing on this connection is decoded from now on — forwarding continues untouched.");
        Degrade(connectionId, CaptureDegradationKind.DecodingDisabled, string.Create(CultureInfo.InvariantCulture, $"{detail} — arrows on this connection after {now:HH:mm:ss}Z are missing"));
    }

    internal void Degrade(long connectionId, CaptureDegradationKind kind, string detail)
    {
        var callback = _options.OnCaptureDegraded;
        if (callback is null)
            return;
        try
        {
            callback(new CaptureDegradation(_options.DisplayName, connectionId, kind, detail));
        }
        catch (Exception ex)
        {
            TryLog($"[{_options.DisplayName}] OnCaptureDegraded threw ({ex.GetType().Name}: {ex.Message}); ignored.");
        }
    }

    internal void CountOversizePayload(long connectionId, long declaredLength, int keptBytes)
    {
        Interlocked.Increment(ref _oversizePayloadsSkipped);
        Interlocked.Add(ref _bytesSkipped, declaredLength - keptBytes);
        long seen;
        while ((seen = Interlocked.Read(ref _largestOversizePayload)) < declaredLength &&
               Interlocked.CompareExchange(ref _largestOversizePayload, declaredLength, seen) != seen)
        {
        }

        Degrade(connectionId, CaptureDegradationKind.OversizePayloadSkipped,
            $"payload of {declaredLength.ToString("N0", CultureInfo.InvariantCulture)} B streamed past (over the capture cap); " +
            $"{keptBytes.ToString("N0", CultureInfo.InvariantCulture)} B kept as a preview");
    }

    internal void CountClosedMidMessage(long connectionId, string detail)
    {
        Interlocked.Increment(ref _connectionsClosedMidMessage);
        TryLog($"[{_options.DisplayName}] tcp-tap connection {connectionId} closed mid-message ({detail}); its last interaction(s) were not recorded.");
        Degrade(connectionId, CaptureDegradationKind.ConnectionClosedMidMessage, detail);
    }

    /// <summary>
    /// Capture health as report diagnostics: one <see cref="DiagnosticKind.CaptureDegraded"/> entry per non-zero
    /// counter — accepts that failed, a <c>localhost</c> port that something else holds on ::1, connections that could not
    /// be forwarded because the connect to the real server failed or ran past <see cref="TcpTapOptions.ConnectTimeout"/>,
    /// connections whose decoding was disabled (and since when), oversize payloads streamed past, decoder resets, dropped
    /// segments, connections closed mid-message, stuck connections reaped, pairs closed after a half-close went silent or a
    /// write stalled — plus a heuristic "decoding may have stalled" entry when bytes keep flowing without an interaction
    /// being recorded (<see cref="TcpTapOptions.DecodingStallBytes"/>).
    /// Empty when capture was complete. A host hands the list to <c>IngestRequest.HostDiagnostics</c> so it appears
    /// in <c>IngestResult.Diagnostics</c> and the report.
    /// </summary>
    public IReadOnlyList<DiagnosticEntry> Diagnostics()
    {
        var name = _options.DisplayName;
        var entries = new List<DiagnosticEntry>();

        if (Accepting.DiagnosticLine(name) is { } acceptLine)
            entries.Add(new DiagnosticEntry(DiagnosticKind.CaptureDegraded, acceptLine));

        if (Volatile.Read(ref _alsoListenTaken) is { } taken)
            entries.Add(new DiagnosticEntry(DiagnosticKind.CaptureDegraded,
                $"{name}: could not also listen on {taken}, which something else holds; a client that dials {_options.ListenHost} and tries that address first may reach it instead of the tap, and its calls are then missing"));

        var failedConnects = Interlocked.Read(ref _connectsFailed);
        var timedOutConnects = Interlocked.Read(ref _connectsTimedOut);
        if (failedConnects + timedOutConnects > 0)
            entries.Add(new DiagnosticEntry(DiagnosticKind.CaptureDegraded, ConnectFailureLine(
                name, ForwardTarget, _options.CallerName, _options.ServiceName, failedConnects, timedOutConnects,
                Volatile.Read(ref _lastConnectFailure), _options.ConnectTimeout,
                new DateTimeOffset(Interlocked.Read(ref _firstConnectFailureAtTicks), TimeSpan.Zero))));

        var disabled = DecodingDisabledConnections;
        if (disabled > 0)
        {
            var firstTicks = Interlocked.Read(ref _firstDisabledAtTicks);
            var since = firstTicks == 0 ? "" : string.Create(CultureInfo.InvariantCulture, $" after {new DateTimeOffset(firstTicks, TimeSpan.Zero):HH:mm:ss}Z");
            var reason = Volatile.Read(ref _lastDisabledReason);
            entries.Add(new DiagnosticEntry(DiagnosticKind.CaptureDegraded,
                string.Create(CultureInfo.InvariantCulture, $"{name}: decoding disabled on {disabled:N0} connection(s) — {_options.ServiceName} arrows on them{since} are missing") +
                (reason is null ? "" : $" ({reason})")));
        }

        var oversize = OversizePayloadsSkipped;
        if (oversize > 0)
            entries.Add(new DiagnosticEntry(DiagnosticKind.CaptureDegraded,
                string.Create(CultureInfo.InvariantCulture, $"{name}: {oversize:N0} oversize payload(s) streamed past (largest {LargestOversizePayload:N0} B, {BytesSkipped:N0} B not kept) — values recorded as previews")));

        var resets = DecoderResets;
        if (resets > 0)
            entries.Add(new DiagnosticEntry(DiagnosticKind.CaptureDegraded,
                string.Create(CultureInfo.InvariantCulture, $"{name}: decoder reset {resets:N0} time(s) after a desynchronised stream — interactions after a reset may be mis-paired until the connection goes idle; the first is stamped \"resynchronised — pairing uncertain\"")));

        var dropped = SegmentsDropped;
        if (dropped > 0)
            entries.Add(new DiagnosticEntry(DiagnosticKind.CaptureDegraded,
                string.Create(CultureInfo.InvariantCulture, $"{name}: {dropped:N0} segment(s) dropped because the decode queue was full ({SegmentsDroppedClientToServer:N0} service→server, {SegmentsDroppedServerToClient:N0} server→service) — interactions may be missing or mis-paired; forwarding was unaffected")));

        var closedMid = ConnectionsClosedMidMessage;
        if (closedMid > 0)
            entries.Add(new DiagnosticEntry(DiagnosticKind.CaptureDegraded,
                string.Create(CultureInfo.InvariantCulture, $"{name}: {closedMid:N0} connection(s) closed mid-message — their last command(s) were not recorded")));

        var reaped = StuckConnectionsReaped;
        if (reaped > 0)
            entries.Add(new DiagnosticEntry(DiagnosticKind.CaptureDegraded,
                string.Create(CultureInfo.InvariantCulture, $"{name}: {reaped:N0} stuck connection(s) reaped (a command unanswered for {_options.ReapStuckConnectionsAfter}) so a wedged client could reconnect")));

        var halfClosed = HalfClosedPairsClosed;
        if (halfClosed > 0)
            entries.Add(new DiagnosticEntry(DiagnosticKind.CaptureDegraded,
                string.Create(CultureInfo.InvariantCulture, $"{name}: {halfClosed:N0} connection(s) closed after one side finished sending and the other moved nothing for HalfClosedTimeout ({_options.HalfClosedTimeout})")));

        var stalledWrites = StalledWritesClosed;
        if (stalledWrites > 0)
            entries.Add(new DiagnosticEntry(DiagnosticKind.CaptureDegraded,
                string.Create(CultureInfo.InvariantCulture, $"{name}: {stalledWrites:N0} connection(s) closed because a write to one side did not complete for StalledWriteTimeout ({_options.StalledWriteTimeout}): that side had stopped reading")));

        if (_options.DecodingStallBytes is { } stallBytes && BytesSinceLastInteraction >= stallBytes)
        {
            var last = LastInteractionAt;
            entries.Add(new DiagnosticEntry(DiagnosticKind.CaptureDegraded,
                string.Create(CultureInfo.InvariantCulture, $"{name}: {BytesSinceLastInteraction:N0} B have flowed since the last recorded interaction") +
                (last is null ? " (none recorded yet)" : string.Create(CultureInfo.InvariantCulture, $" at {last.Value:HH:mm:ss}Z")) +
                " — decoding may have stalled, or the traffic is all excluded chatter"));
        }

        return entries;
    }

    // ------------------------------------------------------------------ capture

    /// <summary>
    /// Records one decoded exchange as a Kronikol request/response pair. Called by decoders; safe to call
    /// concurrently.
    /// </summary>
    public void Record(TapInteraction interaction)
    {
        ArgumentNullException.ThrowIfNull(interaction);

        var identity = ResolveIdentity();
        var traceId = Guid.NewGuid();
        var requestResponseId = Guid.NewGuid();

        string? activityTraceId = null;
        string? activitySpanId = null;
        if (_options.EmitActivities)
        {
            using var activity = ActivitySource.StartActivity(
                $"{_options.ServiceName} {Describe(interaction.Method)}", ActivityKind.Client,
                parentContext: default, tags: null, links: null, startTime: interaction.RequestTimestamp);
            if (activity is not null)
            {
                activity.SetTag("kronikol.caller", _options.CallerName);
                activity.SetTag("kronikol.service", _options.ServiceName);
                activity.SetTag("kronikol.test.id", identity.Id);
                activity.SetTag("db.system", _options.DependencyCategory);
                activity.SetTag("url.full", RecordedUri.Escaped(interaction.Uri));
                activity.SetEndTime(interaction.ResponseTimestamp.UtcDateTime);
                activityTraceId = activity.TraceId.ToString();
                activitySpanId = activity.SpanId.ToString();
            }
        }

        var requestContent = Cap(interaction.RequestContent);
        var responseContent = _options.CaptureReplies ? Cap(interaction.ResponseContent) : null;
        var headers = interaction.Headers ?? [];

        _options.Sink.Log(new RequestResponseLog(
            identity.Name, identity.Id,
            interaction.RequestMethod ?? interaction.Method,
            requestContent, interaction.Uri, headers,
            _options.ServiceName, _options.CallerName,
            RequestResponseType.Request, traceId, requestResponseId, false,
            DependencyCategory: _options.DependencyCategory,
            CallerDependencyCategory: _options.CallerDependencyCategory)
        {
            Timestamp = interaction.RequestTimestamp,
            ActivityTraceId = activityTraceId,
            ActivitySpanId = activitySpanId,
            Phase = _options.Phase,
            RecordedBefore12 = interaction.RecordedSince12 ? RecordedBefore.NotRecorded : null,
        });

        _options.Sink.Log(new RequestResponseLog(
            identity.Name, identity.Id,
            interaction.Method,
            responseContent, interaction.Uri, headers,
            _options.ServiceName, _options.CallerName,
            RequestResponseType.Response, traceId, requestResponseId, false,
            interaction.StatusCode,
            DependencyCategory: _options.DependencyCategory,
            CallerDependencyCategory: _options.CallerDependencyCategory)
        {
            // A decoder's error is the reply's own text (a MongoDB errmsg), so it is a reply payload too.
            Error = _options.CaptureReplies ? interaction.Error : null,
            Timestamp = interaction.ResponseTimestamp,
            ActivityTraceId = activityTraceId,
            ActivitySpanId = activitySpanId,
            Phase = _options.Phase,
        });

        Interlocked.Increment(ref _interactions);
        Interlocked.Exchange(ref _lastInteractionAtTicks, DateTimeOffset.UtcNow.UtcTicks);
        Interlocked.Exchange(ref _bytesSinceLastInteraction, 0);
    }

    private static string Describe(OneOf<HttpMethod, string> method) =>
        method.Value?.ToString() ?? "call";

    private (string Name, string Id) ResolveIdentity()
    {
        if (_options.IdentityResolver is not null)
        {
            try
            {
                var resolved = _options.IdentityResolver();
                if (resolved is not null)
                    return resolved.Value;
            }
            catch (Exception ex)
            {
                TryLog($"[{_options.DisplayName}] tcp-tap identity resolver threw ({ex.Message}); using the fallback identity.");
            }
        }

        return (_options.FallbackTestName, _options.FallbackTestId);
    }

    internal string? Cap(string? text)
    {
        if (text is null)
            return null;
        if (_options.BodyCapBytes is { } cap && text.Length > cap)
            return $"{text[..cap]}\n\n…truncated ({text.Length} chars total)";
        return text;
    }

    internal void CountDecodeError() => Interlocked.Increment(ref _decodeErrors);

    internal void Diagnostic(string message) => TryLog($"[{_options.DisplayName}] {message}");

    /// <summary>
    /// Writes a line through <see cref="TcpTapOptions.Log"/>. The callback is the host's code, and nothing it throws
    /// changes what the tap does: one that writes to a test's output after the test has ended throws.
    /// </summary>
    private void TryLog(string message)
    {
        try
        {
            _options.Log?.Invoke(message);
        }
        catch
        {
            // The host's callback failed; the tap carries on.
        }
    }

    /// <summary>Stops listening, briefly drains live connections so their captures land, and releases the socket.</summary>
    public async ValueTask DisposeAsync()
    {
        lock (_lifecycle)
        {
            if (_disposed == 1)
                return;
            _disposed = 1;
        }

        // The time limits' heartbeat stops first: the stop ends every pair itself from here on.
        _watch?.Dispose();
        if (_cts is not null)
            await _cts.CancelAsync().ConfigureAwait(false);

        foreach (var listener in _listeners)
        {
            try { listener.Stop(); }
            catch (Exception ex) when (ex is ObjectDisposedException or SocketException) { /* already stopped */ }
        }

        if (_loop is not null)
        {
            try { await _loop.ConfigureAwait(false); }
            catch (OperationCanceledException) { /* expected */ }
        }

        var deadline = (int)Math.Max(0, _options.DrainTimeout.TotalMilliseconds);
        for (var waited = 0; Volatile.Read(ref _live) > 0 && waited < deadline; waited += 25)
            await Task.Delay(25).ConfigureAwait(false);

        _cts?.Dispose();
        TryLog(
            $"[{_options.DisplayName}] tcp-tap stopped ({ConnectionsAccepted} connections, {InteractionsCaptured} interactions, " +
            $"{SegmentsDropped} segments dropped, {DecodeErrors} decode errors, {OversizePayloadsSkipped} oversize payloads skipped, " +
            $"{DecoderResets} decoder resets, {DecodingDisabledConnections} connections with decoding disabled, " +
            $"{ConnectionsClosedMidMessage} connections closed mid-message, {StuckConnectionsReaped} stuck connections reaped, {AcceptFailures} failed accepts, " +
            $"{UpstreamConnectFailures} failed connects, {HalfClosedPairsClosed} half-closed pairs closed, {StalledWritesClosed} stalled writes closed)");
        GC.SuppressFinalize(this);
    }

    internal readonly record struct TapSegment(TapDirection Direction, byte[] Data, DateTimeOffset Timestamp);

    /// <summary>
    /// One pair's time limits (plans/TAP_CALLER_TIME_LIMITS_PLAN.md §4.5): a write watched while it is pending, and once one
    /// pump has ended, the other watched for silence. A pending write is the clock's timestamp, which the pump sets before its
    /// write and clears after, read by one entry for the pair, so the pumps allocate nothing for the limit. A limit that fires
    /// closes the pair once, and the reaper's close takes the same one turn: it cancels the pair's token and disposes both
    /// sockets, so both pumps end and the connection is released as any other.
    /// </summary>
    internal sealed class PairLimits
    {
        private const int Open = 0, ByHalfClose = 1, ByStalledWrite = 2, ByReaper = 3, Ended = 4;

        // A direction's write mark: 0 while no write is pending, the timestamp its write began at while one is, and Fired
        // once the limit took it. The pump's end of a write and the limit settle by one move on the mark.
        private const long Fired = long.MinValue;

        private readonly TcpTap _tap;
        private readonly long _connectionId;
        private readonly CancellationTokenSource _pair;
        private readonly TcpClient _client;
        private readonly TcpClient _upstream;
        private readonly StallWatch.Entry? _writes;
        private StallWatch.Entry? _halfClosed;
        private long _toServer;
        private long _toClient;
        private long _toServerLast;
        private long _toClientLast;
        private int _stalled;
        private int _pumpsEnded;
        private int _closedBy;

        public PairLimits(TcpTap tap, long connectionId, CancellationTokenSource pair, TcpClient client, TcpClient upstream)
        {
            _tap = tap;
            _connectionId = connectionId;
            _pair = pair;
            _client = client;
            _upstream = upstream;
            if (tap._options.StalledWriteLimit is { } limit)
                _writes = tap._watch?.WatchWhen(WritePhase, limit, WriteDue, () => Close(ByStalledWrite, (TapDirection)Volatile.Read(ref _stalled)), evenUnderDebugger: false, subject: this);
        }

        /// <summary>A pump moved bytes: the half-closed pair's wait, if one has begun, starts again.</summary>
        public void Progress() => Volatile.Read(ref _halfClosed)?.Progress();

        /// <summary>A write to the side <paramref name="direction"/> carries bytes to begins; the mark to end it with.</summary>
        public long BeginWrite(TapDirection direction)
        {
            if (_writes is null)
                return 0;

            // One mark per write, later than the last, so one pending write is told from the next on a clock that has not
            // moved; only the direction's pump writes its marks.
            ref var last = ref direction == TapDirection.ClientToServer ? ref _toServerLast : ref _toClientLast;
            last = Math.Max(last + 1, _tap.Clock.GetTimestamp());
            Volatile.Write(ref Mark(direction), last);
            return last;
        }

        /// <summary>The write has completed or failed; false when its limit fired first, which closes the pair.</summary>
        public bool EndWrite(TapDirection direction, long mark) =>
            mark == 0 || Interlocked.CompareExchange(ref Mark(direction), 0, mark) == mark;

        /// <summary>Takes the pair's one close for the reaper; false when a limit, or the pair's end, took it first.</summary>
        public bool TryCloseForReaper() => Interlocked.CompareExchange(ref _closedBy, ByReaper, Open) == Open;

        /// <summary>A pump ended: the first to end starts the other's half-closed wait, the second ends it.</summary>
        public void PumpEnded(TapDirection direction)
        {
            if (Interlocked.Increment(ref _pumpsEnded) == 1)
                Volatile.Write(ref _halfClosed, _tap._watch?.Watch(HalfClosedPhase, _tap._options.HalfClosedLimit, () => Close(ByHalfClose, direction)));
            else
                Interlocked.Exchange(ref _halfClosed, null)?.TryEnd();
        }

        /// <summary>Ends whatever is still watched, once the pumps have ended.</summary>
        public void End()
        {
            _writes?.TryEnd();
            Interlocked.Exchange(ref _halfClosed, null)?.TryEnd();
            Interlocked.CompareExchange(ref _closedBy, Ended, Open);
        }

        // When the pending write to the side the direction carries bytes to began, or null (Kronikol.Tests.TcpTap).
        internal long? WritePendingSince(TapDirection direction) => Volatile.Read(ref Mark(direction)) is > 0 and var mark ? mark : null;

        private ref long Mark(TapDirection direction) => ref direction == TapDirection.ClientToServer ? ref _toServer : ref _toClient;

        // The heartbeat's check: a write pending past the limit is taken, by one move on its mark.
        private bool WriteDue() => Stalled(TapDirection.ClientToServer) || Stalled(TapDirection.ServerToClient);

        private bool Stalled(TapDirection direction)
        {
            var mark = Volatile.Read(ref Mark(direction));
            if (mark <= 0 || !Overdue(mark) || Interlocked.CompareExchange(ref Mark(direction), Fired, mark) != mark)
                return false;
            Volatile.Write(ref _stalled, (int)direction);
            return true;
        }

        private bool Overdue(long mark) => _tap.Clock.GetElapsedTime(mark) >= _tap._options.StalledWriteLimit!.Value;

        private void Close(int limit, TapDirection direction)
        {
            // Both limits can come due in one beat: a pair whose remaining pump is stuck in a write past its own limit has a
            // reader that stopped, which is the stalled write's to report, whichever of the two the beat came to first.
            if (limit == ByHalfClose && _writes is not null)
            {
                var remaining = direction == TapDirection.ClientToServer ? TapDirection.ServerToClient : TapDirection.ClientToServer;
                var mark = Volatile.Read(ref Mark(remaining));
                if (mark == Fired || (mark > 0 && Overdue(mark)))
                    (limit, direction) = (ByStalledWrite, remaining);
            }

            if (Interlocked.CompareExchange(ref _closedBy, limit, Open) != Open)
                return;
            if (limit == ByHalfClose)
            {
                Interlocked.Increment(ref _tap._halfClosedPairsClosed);
                var finished = direction == TapDirection.ClientToServer ? "the client" : "the server";
                var other = direction == TapDirection.ClientToServer ? "the server" : "the client";
                _tap.TryLog($"[{_tap._options.DisplayName}] tcp-tap connection {_connectionId} closed: {finished} finished sending and {other} moved nothing for {_tap._options.HalfClosedTimeout}");
            }
            else
            {
                Interlocked.Increment(ref _tap._stalledWritesClosed);
                var reader = direction == TapDirection.ClientToServer ? "the server" : "the client";
                _tap.TryLog($"[{_tap._options.DisplayName}] tcp-tap connection {_connectionId} closed: a write to {reader} did not complete for {_tap._options.StalledWriteTimeout} (it stopped reading)");
            }

            try
            {
                _pair.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // The pair has already ended.
            }

            try { _client.Dispose(); } catch { /* already closing */ }
            try { _upstream.Dispose(); } catch { /* already closing */ }
        }
    }

    internal sealed class ConnectionPumpState(long connectionId)
    {
        public long ConnectionId { get; } = connectionId;

        public long LastDropReportTicks;

        /// <summary>1 once both pumps have ended — stops the stuck-connection reaper.</summary>
        public int Closed;

        /// <summary>1 once decoding has been disabled for the connection — the reaper is blind then and never guesses.</summary>
        public int DecodingBroken;

        /// <summary>
        /// 1 once a segment has been dropped for this connection, so the decoder has been shown less
        /// than the wire carried. Forwarding is unaffected; what is affected is the reaper, which reads
        /// the decoder's oldest-unanswered command and would otherwise close a healthy connection whose
        /// reply it simply never saw.
        /// </summary>
        public int DecodeViewIncomplete;
    }
}

/// <summary>What a decoder is given about the connection it is decoding, and how it reports what it finds.</summary>
public sealed class TcpTapConnectionContext
{
    private readonly TcpTap _tap;

    internal TcpTapConnectionContext(TcpTap tap, long connectionId, IPEndPoint? remoteEndPoint)
    {
        _tap = tap;
        ConnectionId = connectionId;
        RemoteEndPoint = remoteEndPoint;
    }

    /// <summary>Sequence number of this connection within the tap (1-based).</summary>
    public long ConnectionId { get; }

    /// <summary>The address the tapped service dialled from, when known.</summary>
    public IPEndPoint? RemoteEndPoint { get; }

    /// <summary>The tap's options.</summary>
    public TcpTapOptions Options => _tap.Options;

    /// <summary>Records one decoded exchange.</summary>
    public void Record(TapInteraction interaction) => _tap.Record(interaction);

    /// <summary>Writes a diagnostic line through the tap's <see cref="TcpTapOptions.Log"/>.</summary>
    public void Log(string message) => _tap.Diagnostic($"connection {ConnectionId}: {message}");

    /// <summary>Counts a recoverable decode problem the decoder chose to swallow rather than give up on.</summary>
    public void CountDecodeError() => _tap.CountDecodeError();

    /// <summary>Counts a payload the decoder streamed past because it was longer than the capture cap (the interaction is still recorded, as a preview).</summary>
    public void CountOversizePayload(long declaredLength, int keptBytes) => _tap.CountOversizePayload(ConnectionId, declaredLength, keptBytes);

    /// <summary>Reports that the connection closed with a command unanswered or a message only partly received.</summary>
    public void ReportClosedMidMessage(string detail) => _tap.CountClosedMidMessage(ConnectionId, detail);

    /// <summary>Reports any other capture-loss event on this connection through <see cref="TcpTapOptions.OnCaptureDegraded"/>.</summary>
    public void ReportDegraded(CaptureDegradationKind kind, string detail) => _tap.Degrade(ConnectionId, kind, detail);
}
