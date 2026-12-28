using System.Runtime.CompilerServices;

namespace Kronikol.Tests.HybridCaching;

internal static class Waiting
{
    /// <summary>A yield as a task, for a hook that may wait for something or for nothing.</summary>
    public static async Task AsTask(this YieldAwaitable yield) => await yield;

    /// <summary>
    /// Runs this with the garbage collector at work all the while: until its fetch begins, nothing but the factory a cache was
    /// given need hold its caller's flow.
    /// </summary>
    public static async Task WhileCollecting(Func<Task> work)
    {
        using var done = new CancellationTokenSource();
        var collecting = Task.Run(async () =>
        {
            for (; !done.IsCancellationRequested; await Task.Delay(1))
                GC.Collect();
        });
        try
        {
            await work();
        }
        finally
        {
            await done.CancelAsync();
            await collecting;
        }
    }
}
