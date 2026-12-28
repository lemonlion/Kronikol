using System.Runtime.CompilerServices;

namespace Kronikol.Tests.HybridCaching;

internal static class Waiting
{
    /// <summary>A yield as a task, for a hook that may wait for something or for nothing.</summary>
    public static async Task AsTask(this YieldAwaitable yield) => await yield;
}
