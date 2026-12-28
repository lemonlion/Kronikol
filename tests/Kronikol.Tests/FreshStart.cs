namespace Kronikol.Tests;

/// <summary>
/// Starts something a machine can kill while it starts, and starts another from new when it did. A MongoDB container exited before
/// its replica set was made ("container is not running", Docker's 409) on three CI runs of October 2026, 14 s into the job, and
/// passed on each re-run: the start failed, not anything a fact asserts. Linked into the test projects with a container fixture.
/// </summary>
internal static class FreshStart
{
    public const int Attempts = 3;

    /// <summary>
    /// The first of <see cref="Attempts"/> built by <paramref name="build"/> that <paramref name="start"/> starts. One that does not
    /// start is disposed. A failure <paramref name="isFinal"/> names (no Docker on this machine) is thrown at once, and the last one's always.
    /// </summary>
    public static async Task<T> Of<T>(Func<T> build, Func<T, Task> start, Func<Exception, bool> isFinal) where T : IAsyncDisposable
    {
        for (var attempt = 1; ; attempt++)
        {
            var made = build();
            try
            {
                await start(made);
                return made;
            }
            catch (Exception e)
            {
                try { await made.DisposeAsync(); } catch (Exception) { /* what did not start may not stop either */ }
                if (attempt == Attempts || isFinal(e))
                    throw;
                Console.WriteLine($"{typeof(T).Name} did not start (attempt {attempt} of {Attempts}), so another is started: {e.Message}");
            }
        }
    }
}
