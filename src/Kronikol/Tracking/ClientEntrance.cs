using System.Collections.Concurrent;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Http;

namespace Kronikol.Tracking;

/// <summary>
/// What enters a client <c>IHttpClientFactory</c> builds, counted before any other handler sees it, so a client nobody used can
/// be told from one whose requests a handler in front of Kronikol's answered (#198): both leave Kronikol's handler with nothing
/// to count.
/// </summary>
/// <param name="clientName">The client's name, empty for the default one. A tracker the suite added itself does not know it.</param>
/// <param name="tracker">Kronikol's handler in that client, the first where it holds two.</param>
/// <param name="inFront">The handlers between the entrance and Kronikol's, but for the factory's own logging.</param>
/// <param name="application">The name of the application the host runs, which is its assembly's. Null outside a host.</param>
internal sealed class ClientEntrance(string clientName, TestTrackingMessageHandler tracker, IReadOnlyList<Type> inFront, string? application = null)
{
    /// <summary>
    /// A scenario's call, by what a record of it would say, and when it was in the client. A record may name another host, as a
    /// handler in front may hand the request to a stub's.
    /// </summary>
    internal readonly record struct Call(string TestId, string TestName, string Method, string Host, string Path, DateTimeOffset From, DateTimeOffset To);

    // Of each scenario: enough to say what it lacks. A client that is polled, and always answered in front, would fill the memory.
    private const int MostKept = 100;

    private readonly ConcurrentQueue<Call> _answered = new();
    private readonly ConcurrentDictionary<string, int> _answeredFor = new(StringComparer.Ordinal);
    private int _sent;
    private int _synchronous;
    private int _answeredInFront;
    private int _failedInFront;

    /// <summary>The requests handed to the client, synchronous ones among them.</summary>
    public int Sent => Volatile.Read(ref _sent);

    /// <summary>Those sent synchronously, which Kronikol does not record, whoever answers them.</summary>
    public int Synchronous => Volatile.Read(ref _synchronous);

    /// <summary>Those that came back while Kronikol's handler had seen none: a handler in front answered them.</summary>
    public int AnsweredInFront => Volatile.Read(ref _answeredInFront);

    /// <summary>Those that failed while it had seen none, and so went nowhere: no token was to be had, a circuit was open, the caller gave up.</summary>
    public int FailedInFront => Volatile.Read(ref _failedInFront);

    /// <summary>
    /// The calls of <see cref="AnsweredInFront"/> a scenario's diagram would show had they come through. A start-up call or a
    /// background worker's is no scenario's, wherever it is answered. The first <see cref="MostKept"/> of each scenario's.
    /// </summary>
    public IEnumerable<Call> Answered => _answered;

    /// <summary>Whether a scenario made more of them than are kept.</summary>
    public bool AnsweredMoreFor(string testId) => _answeredFor.TryGetValue(testId, out var calls) && calls > MostKept;

    public string ClientName { get; } = clientName;

    public TestTrackingMessageHandler Tracker { get; } = tracker;

    /// <summary>The handlers in front of Kronikol's, by the name of their type.</summary>
    public IEnumerable<string> InFront => inFront.Select(h => h.Name);

    /// <summary>
    /// Whether all of them are the application's own, or of a library it uses. A cache, a fallback or a check that answers a request
    /// is the application's behaviour and hides nothing. A fake it ships, which the suite switched on, looks the same.
    /// </summary>
    public bool InFrontIsTheApplications => inFront.Count > 0 && inFront.All(h => HostedApplication.Brought(h, application));

    public static string HostOf(Uri? address) => address is { IsAbsoluteUri: true } ? address.Host : "";

    public static string PathOf(Uri? address) => address is { IsAbsoluteUri: true } ? address.AbsolutePath : address?.OriginalString ?? "";

    private void Left(HttpRequestMessage request, string method, string host, string path, DateTimeOffset from, bool answered)
    {
        if (Tracker.HasSeenAny)
            return;
        if (!answered)
        {
            Interlocked.Increment(ref _failedInFront);
            return;
        }

        Interlocked.Increment(ref _answeredInFront);
        try
        {
            if (Tracker.WouldShow(request) is { } scenario && _answeredFor.AddOrUpdate(scenario.Id, 1, static (_, calls) => calls + 1) <= MostKept)
                _answered.Enqueue(new Call(scenario.Id, scenario.Name, method, host, path, from, DateTimeOffset.UtcNow));
        }
        catch (Exception)
        {
            // A diagnostic must not fail the request it counts.
        }
    }

    /// <summary>Counts and hands on. It is the outermost of the client's additional handlers.</summary>
    internal sealed class Handler(ClientEntrance entrance) : DelegatingHandler
    {
        protected override HttpResponseMessage Send(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref entrance._sent);
            Interlocked.Increment(ref entrance._synchronous);
            return base.Send(request, cancellationToken);
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref entrance._sent);
            // One that came through is enough: what Kronikol's handler is not shown from then on, a cache answers.
            return entrance.Tracker.HasSeenAny ? base.SendAsync(request, cancellationToken) : FollowAsync(request, cancellationToken);
        }

        private async Task<HttpResponseMessage> FollowAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            // As they are here: a handler on the way may change them.
            var (method, host, path, from) = (request.Method.Method, HostOf(request.RequestUri), PathOf(request.RequestUri), DateTimeOffset.UtcNow);
            var answered = false;
            try
            {
                var response = await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
                answered = true;
                return response;
            }
            finally
            {
                entrance.Left(request, method, host, path, from, answered);
            }
        }
    }

    /// <summary>
    /// Puts the entrance in front of everything the other filters add. The factory wraps each filter around the next, so the first
    /// one registered has its turn last (<see cref="AddTo"/>).
    /// </summary>
    internal sealed class Filter : IHttpMessageHandlerBuilderFilter
    {
        public Action<HttpMessageHandlerBuilder> Configure(Action<HttpMessageHandlerBuilder> next) => builder =>
        {
            next(builder);
            try
            {
                Count(builder);
            }
            catch (Exception)
            {
                // It is the application's own CreateClient: a diagnostic must not fail the client it counts.
            }
        };

        private static void Count(HttpMessageHandlerBuilder builder)
        {
            var inFront = new List<Type>();
            ClientEntrance? entrance = null;
            foreach (var handler in builder.AdditionalHandlers)
            {
                // Two in one client, the suite's own and the host's, are two in it: what enters it is counted once.
                if (handler is TestTrackingMessageHandler tracker)
                    tracker.Entrance = entrance ??= new ClientEntrance(builder.Name ?? "", tracker, inFront, ApplicationOf(builder));
                else if (entrance is null && handler.GetType().Namespace != "Microsoft.Extensions.Http.Logging")
                    inFront.Add(handler.GetType());
            }
            if (entrance is not null)
                builder.AdditionalHandlers.Insert(0, new Handler(entrance));
        }

        // A builder of the suite's own may have no services, and an environment it fakes may answer nothing.
        private static string? ApplicationOf(HttpMessageHandlerBuilder builder)
        {
            try
            {
                return builder.Services?.GetService<IHostEnvironment>()?.ApplicationName;
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>
        /// Registers it once, ahead of every filter but the factory's own that come first. Those log and measure, and answer
        /// nothing; and a suite that swaps the logging replaces the first filter there is, which has to go on being theirs.
        /// </summary>
        public static void AddTo(IServiceCollection services)
        {
            var at = services.Count;
            for (var i = services.Count - 1; i >= 0; i--)
            {
                if (services[i] is not { IsKeyedService: false } filter || filter.ServiceType != typeof(IHttpMessageHandlerBuilderFilter))
                    continue;
                if (filter.ImplementationType == typeof(Filter))
                    return;
                if (filter.ImplementationType?.Assembly != typeof(IHttpClientFactory).Assembly)
                    at = i;
            }
            services.Insert(at, ServiceDescriptor.Singleton<IHttpMessageHandlerBuilderFilter, Filter>());
        }
    }
}
