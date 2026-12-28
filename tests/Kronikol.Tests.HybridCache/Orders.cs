using Confluent.Kafka;
using Grpc.Core;
using Grpc.Core.Interceptors;
using Kronikol.Constants;
using Kronikol.Extensions.Grpc;
using Kronikol.Extensions.Kafka;
using Kronikol.Tests.Kafka;
using Kronikol.Tracking;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Hybrid;
using GrpcMetadata = Grpc.Core.Metadata;

namespace Kronikol.Tests.HybridCaching;

/// <summary>
/// The service under test: it reads an order through its cache, and what the fetch calls has a tracker of each kind around it,
/// HTTP, gRPC, Kafka, messages and a database's. Nothing it calls leaves the process.
/// </summary>
internal sealed class Orders
{
    private readonly HybridCache _cache;
    private readonly IHttpContextAccessor _accessor;
    private readonly CallInvoker _prices;
    private readonly IProducer<string, string> _broker;
    private readonly MessageTracker _bus;

    /// <param name="cache">The cache under test.</param>
    /// <param name="accessor">What the trackers read the request being served by.</param>
    /// <param name="stock">Answers the stock API's calls in place of the stand-in here: another host.</param>
    public Orders(HybridCache cache, IHttpContextAccessor accessor, HttpMessageHandler? stock = null)
    {
        _cache = cache;
        _accessor = accessor;
        Stock = new HttpClient(new TestTrackingMessageHandler(new TestTrackingMessageHandlerOptions
        {
            CallerName = "Orders API",
            FixedNameForReceivingService = "Stock API",
            CurrentTestInfoFetcher = Suite.CurrentTest,
            CurrentStepTypeFetcher = Suite.CurrentStepType
        }, accessor) { InnerHandler = stock ?? new StockApi(this) }) { BaseAddress = new Uri("http://stock") };
        _prices = new PricesApi(this).Intercept(new GrpcTrackingInterceptor(
            new GrpcTrackingOptions { CallerName = "Orders API", ServiceName = "Prices API", CurrentTestInfoFetcher = Suite.CurrentTest }, accessor));
        var kafka = new KafkaTrackingOptions { CallerName = "Orders API", CurrentTestInfoFetcher = Suite.CurrentTest };
        _broker = new TrackingKafkaProducer<string, string>(new FakeProducer<string, string>(), new KafkaTracker(kafka, accessor), kafka);
        _bus = new MessageTracker(
            new MessageTrackerOptions { CallerName = "Orders API", ServiceName = "Bus", CurrentTestInfoFetcher = Suite.CurrentTest, UseHttpContextCorrelation = true }, accessor);
    }

    /// <summary>The service's tracked client, for a call made outside the cache.</summary>
    public HttpClient Stock { get; }

    /// <summary>Where the run under way notes what the fetch saw; the calls themselves are read from Kronikol's log.</summary>
    public Recording Recording { get; set; } = new("none");

    /// <summary>Waited for by each fetch before its first call and after its last, so that two can be made to run at once.</summary>
    public Func<Task>? BeforeItsCalls { get; set; }

    /// <inheritdoc cref="BeforeItsCalls"/>
    public Func<Task>? AfterItsCalls { get; set; }

    /// <summary>Waited for, with the order's key, before whoever asked for it has the answer.</summary>
    public Func<string, Task>? BeforeItAnswers { get; set; }

    /// <summary>The flow that asked for an order last: the request's, when one did.</summary>
    public ExecutionContext? AskedFrom { get; private set; }

    /// <summary>The fetch reads another entry of the same cache, and that entry's own fetch makes the calls.</summary>
    public bool ReadsAnotherEntry { get; set; }

    public async Task<string> Get(string key, CancellationToken token)
    {
        AskedFrom = ExecutionContext.Capture();
        var order = await _cache.GetOrCreateAsync(key, async fetchToken =>
        {
            if (ReadsAnotherEntry)
                return await _cache.GetOrCreateAsync(key + "-inner", _ => CallEverything(key), cancellationToken: fetchToken);
            return await CallEverything(key);
        }, cancellationToken: token);
        await (BeforeItAnswers?.Invoke(key) ?? Task.CompletedTask);
        return order;
    }

    private async ValueTask<string> CallEverything(string key)
    {
        await (BeforeItsCalls?.Invoke() ?? Task.Yield().AsTask());

        await Stock.GetStringAsync("/stock/" + key);
        await _prices.AsyncUnaryCall(PricesApi.Get, null, new CallOptions(), key);
        await _broker.ProduceAsync("orders-" + key, new Message<string, string> { Key = key, Value = "read" });
        _bus.TrackSendEvent("Publish", "Bus", new Uri("bus://topic/" + key), new { key });
        Query(key);

        // What a test's own factory can do besides: a step by its scenario's id, one a woven method starts, which looks its test
        // up, and an assertion, which does too.
        if (TestInfoResolver.ResolveWithSource(_accessor, Suite.CurrentTest) is { IsAttributed: true } scenario)
        {
            StepCollector.StartStep(scenario.Id, null, "by id, for " + key, null, null);
            StepCollector.CompleteStep(scenario.Id, true);
        }

        StepCollector.StartStep(null, "woven, for " + key, null, null);
        StepCollector.CompleteStep(true);
        Track.That(() => Assert.True(true));

        Recording.Note($"the ambient trace is {Recording.Said(TrackingTraceContext.CurrentTraceId)}, and the scope is {(TestIdentityScope.Mark is null ? "nobody's" : "somebody's")}");
        TestIdentityScope.ClearMessageIdentity();
        Recording.Note($"with the message done, the scope is {TestIdentityScope.Current?.Id ?? "none"}");

        if (AfterItsCalls is not null)
            await AfterItsCalls();
        return "order " + key;
    }

    /// <summary>A database call, recorded as a tracker of the application's own records one.</summary>
    public void Query(string key)
    {
        if (TestInfoResolver.ResolveWithSource(_accessor, Suite.CurrentTest) is { } who)
            RequestResponseLogger.LogPair(who.Name, who.Id, "Select", new Uri("sql://orders/" + key), "Orders DB", "Orders API", phase: TestPhaseContext.Current, source: who.Source);
    }

    private sealed class StockApi(Orders caller) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            caller.Recording.Sent("GET " + request.RequestUri!.AbsolutePath, name => request.Headers.TryGetValues(name, out var values) ? values.First() : null);
            return Task.FromResult(new HttpResponseMessage { Content = new StringContent("""{"Name":"a","Price":5}""") });
        }
    }

    private sealed class PricesApi(Orders caller) : CallInvoker
    {
        private static readonly Marshaller<string> Text = Marshallers.StringMarshaller;

        public static readonly Method<string, string> Get = new(MethodType.Unary, "prices.Prices", "Get", Text, Text);

        public override AsyncUnaryCall<TResponse> AsyncUnaryCall<TRequest, TResponse>(Method<TRequest, TResponse> method, string? host, CallOptions options, TRequest request)
        {
            caller.Recording.Sent("prices.Prices/Get " + request, name => options.Headers?.FirstOrDefault(h => h.Key == name.ToLowerInvariant())?.Value);
            return new AsyncUnaryCall<TResponse>(Task.FromResult((TResponse)(object)"5"), Task.FromResult(new GrpcMetadata()), () => Status.DefaultSuccess, () => [], () => { });
        }

        public override TResponse BlockingUnaryCall<TRequest, TResponse>(Method<TRequest, TResponse> method, string? host, CallOptions options, TRequest request) => throw new NotSupportedException();
        public override AsyncServerStreamingCall<TResponse> AsyncServerStreamingCall<TRequest, TResponse>(Method<TRequest, TResponse> method, string? host, CallOptions options, TRequest request) => throw new NotSupportedException();
        public override AsyncClientStreamingCall<TRequest, TResponse> AsyncClientStreamingCall<TRequest, TResponse>(Method<TRequest, TResponse> method, string? host, CallOptions options) => throw new NotSupportedException();
        public override AsyncDuplexStreamingCall<TRequest, TResponse> AsyncDuplexStreamingCall<TRequest, TResponse>(Method<TRequest, TResponse> method, string? host, CallOptions options) => throw new NotSupportedException();
    }
}
