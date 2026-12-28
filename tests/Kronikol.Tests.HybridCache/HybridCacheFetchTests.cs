using System.Diagnostics;
using Kronikol.Reports;
using Kronikol.Tracking;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;

namespace Kronikol.Tests.HybridCaching;

/// <summary>
/// Whose a cached fetch is (#214). Given a token that can be cancelled, a request's or a test's, Microsoft's default cache runs
/// the whole fetch on a work item without its caller's execution context, which is how Kronikol knows whose call it sees. With
/// any other token the fetch runs on its caller's flow, so what that one records is what the other has to.
/// </summary>
public sealed class HybridCacheFetchTests : IDisposable
{
    private readonly CancellationTokenSource _neverCancelled = new();

    public HybridCacheFetchTests()
    {
        // On, so that a call which lost its scenario is seen where it went.
        RequestResponseLogger.CaptureBackground = true;
        Track.TestIdResolver = Suite.CurrentTestId;
    }

    public void Dispose()
    {
        RequestResponseLogger.CaptureBackground = false;
        Track.TestIdResolver = null;
        _neverCancelled.Dispose();
    }

    [Theory]
    [MemberData(nameof(Callers.All), MemberType = typeof(Callers))]
    public Task A_fetch_that_can_be_cancelled_records_what_one_that_cannot_records(string caller) =>
        RecordsTheSame(caller, Setup.MiddlewareAlone, Setup.Propagation);

    [Theory]
    [MemberData(nameof(Callers.All), MemberType = typeof(Callers))]
    public Task TrackDependenciesForDiagrams_alone_carries_a_fetch(string caller) =>
        RecordsTheSame(caller, Setup.Nothing, Setup.TrackDependencies);

    private async Task RecordsTheSame(string caller, Setup asRegistered, Setup carried)
    {
        await using var bare = await OrdersHost.Start(asRegistered, TrackedL2.Behind);
        await using var host = await OrdersHost.Start(carried, TrackedL2.Behind);

        var wanted = await Callers.Ask(bare, caller, CancellationToken.None);
        // Each of the five trackers recorded its call and its answer, and the L2 its read and its write, or there is nothing to compare.
        Assert.All([("Stock API", 2), ("Prices API", 2), ("Kafka", 2), ("Bus", 2), ("Orders DB", 2), ("Redis", 4)],
            least => Assert.True(wanted.Count(l => l.Contains($"ServiceName {least.Item1} |", StringComparison.Ordinal)) >= least.Item2, $"no call to {least.Item1} in:\n{string.Join("\n", wanted)}"));

        Recording.AssertSame(wanted, await Callers.Ask(host, caller, _neverCancelled.Token), "a fetch that can be cancelled");
        Recording.AssertSame(wanted, await Callers.Ask(host, caller, CancellationToken.None), "a fetch that cannot be cancelled, by a cache that is carried");
    }

    [Fact]
    public async Task The_next_hosts_calls_are_the_scenarios()
    {
        await using var stock = await OrdersHost.Start(Setup.Propagation, map: app => app.MapGet("/stock/{key}", (string key, Orders ownDatabase) =>
        {
            ownDatabase.Query("in-stock-" + key);
            return "5";
        }));
        await using var orders = await OrdersHost.Start(Setup.Propagation, stock: stock.CreateHandler());
        var id = NewId();
        Suite.Run(id);

        await orders.Get(id, cancellable: true);

        Assert.Equal([$"/in-stock-{id} {id} by RequestHeader"], Calls.Requests(id).Where(l => l.Uri.AbsolutePath.StartsWith("/in-stock-", StringComparison.Ordinal)).Select(Calls.Said));
        // One trace runs through both hosts, which is what places the second host's calls under the first's.
        Assert.Single(Calls.Requests(id).Where(l => l.ServiceName is "Orders API" or "Stock API").Select(l => l.TraceId).Distinct());
    }

    [Fact]
    public async Task A_fetchs_calls_are_recorded_with_CaptureBackground_off()
    {
        RequestResponseLogger.CaptureBackground = false;
        await using var host = await OrdersHost.Start(Setup.Propagation);
        var id = NewId();
        Suite.Run(id);

        await host.Get(id, cancellable: true);

        Assert.Equal(["Bus", "Kafka", "Orders API", "Orders DB", "Prices API", "Stock API"], Calls.Requests(id).Select(l => l.ServiceName).Order(StringComparer.Ordinal));
        Assert.All(Calls.Requests(id), l => Assert.Equal(id, l.TestId));
    }

    /// <summary>
    /// The cache answers its caller first and writes its L2 afterwards, when the request may have ended and its HttpContext with
    /// it, whichever token it was given. Here it always has.
    /// </summary>
    [Theory]
    [InlineData(Setup.Propagation, true)]
    [InlineData(Setup.Propagation, false)]
    [InlineData(Setup.TrackDependencies, true)]
    [InlineData(Setup.TrackDependencies, false)]
    public async Task The_write_to_the_L2_is_the_callers_once_its_request_has_ended(Setup setup, bool cancellable)
    {
        await using var host = await OrdersHost.Start(setup, TrackedL2.Behind);
        var requestEnded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        host.L2.BeforeASetIsRecorded = () => requestEnded.Task;
        var id = NewId();
        Suite.Run(id);

        await host.Get(id, cancellable);
        await host.RequestEnded();
        requestEnded.SetResult();
        await host.L2.Recorded("Set", id);

        Assert.Equal([$"/{id} {id} by RequestHeader"], Calls.Requests(id).Where(l => l.ServiceName == "Redis" && l.Method.Value is "Set").Select(Calls.Said));
    }

    /// <summary>
    /// A factory can be the first to build something that lives on: a client with a timer, a consumer, another host. So can the
    /// first read of the L2, whose client connects then. What that does once the request has ended is recorded as when the same
    /// is started on the request's own flow, and never as the request's own: it would be, for the rest of the run.
    /// </summary>
    [Theory]
    [InlineData("the factory", Setup.MiddlewareAlone, Setup.Propagation)]
    [InlineData("the factory", Setup.Nothing, Setup.TrackDependencies)]
    [InlineData("the read of the L2", Setup.MiddlewareAlone, Setup.Propagation)]
    [InlineData("the read of the L2", Setup.Nothing, Setup.TrackDependencies)]
    public async Task What_a_fetch_leaves_running_is_not_its_requests_for_ever(string startedBy, Setup asRegistered, Setup carried)
    {
        var wanted = await WhatLivesOnRecords(startedBy, asRegistered, cancellable: false);
        Assert.Equal("ID-for-a-message ANOTHER by Scope", wanted[1]);
        Assert.Equal("ID-detached unknown by Detached", wanted[2]);

        Assert.Equal(wanted, await WhatLivesOnRecords(startedBy, carried, cancellable: true));
        Assert.Equal(wanted, await WhatLivesOnRecords(startedBy, carried, cancellable: false));
    }

    private static async Task<string[]> WhatLivesOnRecords(string startedBy, Setup setup, bool cancellable)
    {
        await using var host = await OrdersHost.Start(setup, TrackedL2.Behind);
        var (id, another) = (NewId(), NewId());
        var requestEnded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task? livesOn = null;
        if (startedBy == "the factory")
            host.Orders.AfterItsCalls = LeaveSomethingRunning;
        else
            host.L2.BeforeAGetIsRecorded = LeaveSomethingRunning;

        Task LeaveSomethingRunning()
        {
            livesOn = Task.Run(async () =>
            {
                await requestEnded.Task;
                host.Orders.Query(id + "-on-its-own");
                TestIdentityScope.SetFromMessage(Suite.NameOf(another), another);
                host.Orders.Query(id + "-for-a-message");
                using (TestIdentityScope.Detach())
                    host.Orders.Query(id + "-detached");
            });
            return Task.CompletedTask;
        }

        Suite.Run(id);

        await host.Get(id, cancellable);
        await host.RequestEnded();
        requestEnded.SetResult();
        await livesOn!;

        return Calls.Requests(id + "-").Select(l => Calls.Said(l)[1..].Replace(id, "ID", StringComparison.Ordinal).Replace(another, "ANOTHER", StringComparison.Ordinal)).ToArray();
    }

    /// <summary>
    /// A test framework's identity is inherited, so what still runs in it after the test ended is background. A scope would make
    /// it a stated one, which never is.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_fetch_of_a_test_that_has_ended_expires(bool cancellable)
    {
        await using var host = await OrdersHost.Start(Setup.Propagation);
        var id = NewId();
        Suite.Run(id);
        var ended = DateTimeOffset.UtcNow.AddMilliseconds(-1);

        await host.Orders.Get(id, cancellable ? _neverCancelled.Token : CancellationToken.None);

        var feature = new Feature { DisplayName = "F", Scenarios = [new Scenario { Id = id, DisplayName = "S", EndedAt = ended }] };
        var calls = BackgroundAttribution.Expire([feature], Calls.Requests(id).Where(l => l.ServiceName == "Orders DB").ToArray());
        Assert.Equal((TestIdentityScope.UnknownTestId, AttributionSource.Expired, id), (Assert.Single(calls).TestId, calls[0].AttributionSource!.Value, calls[0].ExpiredFromTestId));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_fetch_two_scenarios_share_is_the_first_ones(bool cancellable)
    {
        await using var host = await OrdersHost.Start(Setup.Propagation);
        var token = cancellable ? _neverCancelled.Token : CancellationToken.None;
        var (key, first, second) = (NewId(), NewId(), NewId());
        var both = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        host.Orders.BeforeItsCalls = () => both.Task;

        // Each joins the fetch, or begins it, before its call returns.
        var asked = new[] { first, second }.Select(id =>
        {
            using (TestIdentityScope.Begin(Suite.NameOf(id), id))
                return host.Orders.Get(key, token);
        }).ToArray();
        both.SetResult();
        await Task.WhenAll(asked);

        Assert.Equal([first], Calls.Requests(key).Select(l => l.TestId).Distinct());
        Assert.Equal(5, Calls.Requests(key).Length);
    }

    [Fact]
    public async Task Twenty_scenarios_at_once_each_keep_their_own_calls()
    {
        await using var host = await OrdersHost.Start(Setup.Propagation, TrackedL2.Behind);
        var scenarios = Enumerable.Range(0, 20).Select(_ => NewId()).ToArray();

        await Waiting.WhileCollecting(() => Task.WhenAll(scenarios.SelectMany(id => Enumerable.Range(0, 10).Select(n => Task.Run(async () =>
        {
            Suite.Run(id);
            await host.Get($"{id}-{n}", cancellable: true);
            await host.L2.Recorded("Set", $"{id}-{n}");
        })))));

        foreach (var id in scenarios)
        {
            var calls = Calls.Requests(id);
            Assert.Equal(10 * 8, calls.Length); // the request, its five calls, and the read and the write of the L2
            Assert.Equal([id], calls.Select(l => l.TestId).Distinct());
        }
    }

#if ENTRY_CONTEXT
    /// <summary>
    /// The overloads from 11.0 are newer than the HybridCache Kronikol is built with, so they go through code made at run time.
    /// </summary>
    [Theory]
    [InlineData("a key", true)]
    [InlineData("a key", false)]
    [InlineData("a key as a span", true)]
    [InlineData("a factory with no state", true)]
    public async Task A_fetch_whose_factory_is_given_the_entrys_context_is_its_callers_too(string overload, bool cancellable)
    {
        await using var host = await OrdersHost.Start(Setup.Propagation, map: app => app.MapGet("/context/{cancellable}/{key}", async (bool cancellable, string key, HybridCache cache, Orders orders, HttpContext context) =>
        {
            ValueTask<string> Fetch(Orders state, HybridCacheEntryContext entry, CancellationToken token)
            {
                state.Query(key);
                return ValueTask.FromResult("read");
            }

            var token = cancellable ? context.RequestAborted : CancellationToken.None;
            return await (overload switch
            {
                "a key as a span" => cache.GetOrCreateAsync(key.AsSpan(), orders, Fetch, cancellationToken: token),
                "a factory with no state" => cache.GetOrCreateAsync(key, (entry, ct) => Fetch(orders, entry, ct), cancellationToken: token),
                _ => cache.GetOrCreateAsync(key, orders, Fetch, cancellationToken: token)
            });
        }));
        var id = NewId();
        Suite.Run(id);

        await host.Client.GetStringAsync($"/context/{cancellable}/{id}", TestContext.Current.CancellationToken);

        Assert.Equal([$"/{id} {id} by RequestHeader"], Calls.Requests(id).Where(l => l.ServiceName == "Orders DB").Select(Calls.Said));
    }
#endif

    /// <summary>
    /// What the application's own code finds in a fetch is what it finds in production: a factory that wrongly reads the
    /// request in a cut fetch has to fail in a test too.
    /// </summary>
    [Theory]
    [InlineData(Setup.Propagation)]
    [InlineData(Setup.TrackDependencies)]
    public async Task The_factory_sees_no_HttpContext_and_no_Activity(Setup setup)
    {
        var applicationsOwn = new AsyncLocal<string?>();
        await using var host = await OrdersHost.Start(setup, map: app => app.MapGet("/ambient/{cancellable}/{key}", async (bool cancellable, string key, HybridCache cache, Orders orders, IHttpContextAccessor accessor, HttpContext context) =>
        {
            applicationsOwn.Value = "the application's value";
            using var activity = new Activity("a request").Start();
            return await cache.GetOrCreateAsync(key, async _ =>
            {
                // Kronikol finds whose calls these are by what the caller's flow had, and must leave nothing of that behind.
                orders.Query(key);
                await orders.Stock.GetStringAsync("/stock/" + key);
                return $"{(accessor.HttpContext is null ? "no HttpContext" : "the HttpContext")}, {(Activity.Current is null ? "no Activity" : "the Activity")}, {applicationsOwn.Value ?? "no value of the application's"}";
            }, cancellationToken: cancellable ? context.RequestAborted : CancellationToken.None);
        }));
        var id = NewId();
        Suite.Run(id);

        Assert.Equal("no HttpContext, no Activity, no value of the application's", await host.Client.GetStringAsync($"/ambient/true/{id}", TestContext.Current.CancellationToken));
        Assert.Equal("the HttpContext, the Activity, the application's value", await host.Client.GetStringAsync($"/ambient/false/{id}-uncut", TestContext.Current.CancellationToken));
    }

    private static string NewId() => "scenario-" + Guid.NewGuid().ToString("N");
}
