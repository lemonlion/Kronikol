namespace Kronikol.Tests.Reports;

/// <summary>
/// What the process prints while this is open, whichever thread prints it. <see cref="Console.SetOut"/> is process-wide, so a test
/// in another class prints into the capture too, and a write landing while the text was read tore its <c>StringBuilder</c>
/// (<c>ArgumentOutOfRangeException</c> for <c>chunkLength</c>, RunRotationTests on CI, 2026-10-29 and 11-07). The text is read under
/// the lock the writes take. <see cref="ConsoleLines.About"/> then keeps the lines about the test's own directory, and
/// <see cref="ThreadScopedConsole"/> is for lines that name none.
/// </summary>
internal sealed class ConsoleCapture : IDisposable
{
    private readonly TextWriter _previous = Console.Out;
    private readonly StringWriter _captured = new();
    private readonly TextWriter _synchronized;

    public ConsoleCapture()
    {
        _synchronized = TextWriter.Synchronized(_captured);
        Console.SetOut(_synchronized);
    }

    /// <summary>Everything printed since construction.</summary>
    public string Text
    {
        get
        {
            // The lock TextWriter.Synchronized's own methods take.
            lock (_synchronized)
                return _captured.ToString();
        }
    }

    public void Dispose() => Console.SetOut(_previous);
}
