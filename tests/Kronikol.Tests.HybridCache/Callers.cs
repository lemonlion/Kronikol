using Kronikol.Tracking;

namespace Kronikol.Tests.HybridCaching;

/// <summary>
/// The kinds of flow a fetch is asked for from. Between them they put a value in every ambient slot Kronikol keeps, and use
/// each way it has of finding a call's scenario (plans/HYBRIDCACHE_IDENTITY_PLAN.md 2.4).
/// </summary>
internal static class Callers
{
    private delegate Task Caller(OrdersHost host, Recording recording, CancellationToken token);

    private static readonly Dictionary<string, Caller> Kinds = new()
    {
        ["a request in each of two steps at once"] = async (host, recording, token) =>
        {
            Suite.Run(recording.Id);
            // Both fetches are open together, and both steps stand under one, so a request's calls are its own step's only by the
            // trace they carry. They make their calls one after the other: a step a fetch starts would else stand, now and then,
            // under one the other started.
            var (bothRead, bothOpen, bothDone, bothWritten, turn) = (new Meeting(2), new Meeting(2), new Meeting(2), new Meeting(2), new SemaphoreSlim(1));
            host.L2.BeforeAGetIsRecorded = bothRead.Arrive;
            host.Orders.BeforeItsCalls = async () =>
            {
                await bothOpen.Arrive();
                await turn.WaitAsync();
            };
            host.Orders.AfterItsCalls = () =>
            {
                turn.Release();
                return bothDone.Arrive();
            };
            host.Orders.BeforeItAnswers = async key =>
            {
                await host.L2.Recorded("Set", key);
                await bothWritten.Arrive();
            };
            recording.StartStep("both at once");
            var firstIsOpen = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var first = Task.Run(() => Step("one"));
            await firstIsOpen.Task;
            await Task.WhenAll(first, Task.Run(() => Step("two")));
            recording.CompleteStep();

            async Task Step(string name)
            {
                recording.StartStep(name);
                firstIsOpen.TrySetResult();
                await host.Get($"{recording.Id}-{name}", token.CanBeCanceled);
                recording.CompleteStep();
            }
        },
        ["the test itself, in a step, with a focus and a trace of its own"] = async (host, recording, token) =>
        {
            Suite.Run(recording.Id);
            using var store = RequestResponseLogger.IsolateForTests();
            using var trace = TrackingTraceContext.BeginTrace(out var ambient);
            recording.AmbientTrace = ambient;
            TestPhaseContext.Current = TestPhase.Action;
            recording.StartStep("asked");
            DiagramFocus.Request("Name");
            DiagramFocus.Response("Price");
            await host.Orders.Get(recording.Id + "-key", token);
            recording.Note($"for the test's next call, a focus {(DiagramFocus.ConsumePendingRequestFocus() is null ? "is gone" : "is left")}");
            recording.CompleteStep();
            recording.Keep();
        },
        ["the test itself, its steps told by a fetcher"] = async (host, recording, token) =>
        {
            Suite.Run(recording.Id);
            Suite.Step("GIVEN");
            await host.Orders.Stock.GetStringAsync("/stock/before-" + recording.Id);
            Suite.Step("WHEN");
            await host.Orders.Get(recording.Id + "-key", token);
        },
        ["a scope"] = async (host, recording, token) =>
        {
            using (TestIdentityScope.Begin(Suite.NameOf(recording.Id), recording.Id))
                await host.Orders.Get(recording.Id + "-key", token);
        },
        ["a message a consumer took"] = async (host, recording, token) =>
        {
            TestIdentityScope.SetFromMessage(Suite.NameOf(recording.Id), recording.Id);
            await host.Orders.Get(recording.Id + "-key", token);
        },
        ["a detached hosted service"] = async (host, recording, token) =>
        {
            Suite.Run(recording.Id);
            using (TestIdentityScope.Detach())
                await host.Orders.Get(recording.Id + "-key", token);
        },
        ["a detached flow at work on a scenario's document"] = async (host, recording, token) =>
        {
            using (TestIdentityScope.Detach())
            {
                TestIdentityScope.CurrentFlow!.Open(Suite.NameOf(recording.Id), recording.Id);
                await host.Orders.Get(recording.Id + "-key", token);
                TestIdentityScope.CurrentFlow!.Confirm();
            }
        },
        ["the test itself, through a fetch inside a fetch"] = async (host, recording, token) =>
        {
            Suite.Run(recording.Id);
            host.Orders.ReadsAnotherEntry = true;
            await host.Orders.Get(recording.Id + "-key", token);
        },
        ["a request, through a fetch inside a fetch"] = async (host, recording, token) =>
        {
            Suite.Run(recording.Id);
            host.Orders.ReadsAnotherEntry = true;
            await host.Get(recording.Id + "-key", token.CanBeCanceled);
        }
    };

    public static TheoryData<string> All => new(Kinds.Keys);

    /// <summary>Asks for one fetch from this kind of flow, in a scenario of its own, and reads what it left behind.</summary>
    public static async Task<string[]> Ask(OrdersHost host, string kind, CancellationToken token)
    {
        var recording = new Recording("fetch-" + Guid.NewGuid().ToString("N"));
        host.Orders.Recording = recording;
        host.Orders.BeforeItsCalls = host.Orders.AfterItsCalls = null;
        host.Orders.ReadsAnotherEntry = false;
        host.L2.BeforeAGetIsRecorded = null;
        // The cache writes its L2 after it has answered, when its caller may have gone on to its next step or be done.
        host.Orders.BeforeItAnswers = async key =>
        {
            if (host.Orders.ReadsAnotherEntry)
                await host.L2.Recorded("Set", key + "-inner");
            await host.L2.Recorded("Set", key);
        };
        await Task.Run(() => Kinds[kind](host, recording, token)); // a flow of its own, which starts with nothing set
        return recording.Lines();
    }

    /// <summary>Where a number of flows wait for one another.</summary>
    private sealed class Meeting(int expected)
    {
        private readonly TaskCompletionSource _everyone = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _here;

        public Task Arrive()
        {
            if (Interlocked.Increment(ref _here) == expected)
                _everyone.SetResult();
            return _everyone.Task.WaitAsync(TimeSpan.FromSeconds(30));
        }
    }
}
