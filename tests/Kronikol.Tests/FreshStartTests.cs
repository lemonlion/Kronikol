namespace Kronikol.Tests;

public class FreshStartTests
{
    private sealed class Server(int number) : IAsyncDisposable
    {
        public int Number { get; } = number;
        public bool Disposed { get; private set; }

        public ValueTask DisposeAsync()
        {
            Disposed = true;
            return ValueTask.CompletedTask;
        }
    }

    private readonly List<Server> _built = [];

    private Server Build()
    {
        _built.Add(new Server(_built.Count + 1));
        return _built[^1];
    }

    private static Task Fail(string message) => Task.FromException(new InvalidOperationException(message));

    [Fact]
    public async Task One_that_dies_while_it_starts_is_replaced_and_disposed()
    {
        var server = await FreshStart.Of(Build, s => s.Number == 1 ? Fail("not running") : Task.CompletedTask, _ => false);

        Assert.Equal(2, server.Number);
        Assert.Equal([true, false], _built.Select(s => s.Disposed));
    }

    [Fact]
    public async Task The_last_failure_is_thrown_and_nothing_is_left_running()
    {
        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => FreshStart.Of(Build, s => Fail($"attempt {s.Number}"), _ => false));

        Assert.Equal($"attempt {FreshStart.Attempts}", failure.Message);
        Assert.Equal(FreshStart.Attempts, _built.Count);
        Assert.All(_built, s => Assert.True(s.Disposed));
    }

    [Fact]
    public async Task A_final_failure_is_not_tried_again()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() => FreshStart.Of(Build, _ => Fail("no Docker"), e => e.Message == "no Docker"));

        Assert.Single(_built);
    }
}
