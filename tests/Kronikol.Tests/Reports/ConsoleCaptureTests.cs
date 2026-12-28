using System.Text.RegularExpressions;
using Kronikol.Tests.Tool;

namespace Kronikol.Tests.Reports;

[Collection("DiagramsFetcher")]
public class ConsoleCaptureTests
{
    [Fact]
    public void The_text_can_be_read_while_other_threads_print()
    {
        using var console = new ConsoleCapture();
        using var stop = new CancellationTokenSource();
        var printers = Enumerable.Range(0, 4).Select(_ => new Thread(() =>
        {
            while (!stop.IsCancellationRequested)
                Console.WriteLine(new string('x', 200));
        }) { IsBackground = true }).ToList();
        printers.ForEach(p => p.Start());

        var failure = Record.Exception(() =>
        {
            for (var i = 0; i < 300; i++)
                _ = console.Text;
        });
        stop.Cancel();
        printers.ForEach(p => p.Join());

        Assert.Null(failure);
    }

    [Fact]
    public void The_console_is_put_back()
    {
        var before = Console.Out;
        using (new ConsoleCapture())
            Assert.NotSame(before, Console.Out);
        Assert.Same(before, Console.Out);
    }

    /// <summary>
    /// A capture of a test's own is read with no lock, and two captures open at once put back each other's writer, so every test
    /// that captures goes through the helpers and sits in the one collection.
    /// </summary>
    [Fact]
    public void Every_test_that_captures_the_console_goes_through_the_helpers_in_one_collection()
    {
        var root = Path.Combine(BuiltTool.RepoRoot, "tests", "Kronikol.Tests");
        var helpers = new[] { "ConsoleCapture.cs", "ConsoleCaptureTests.cs", "ThreadScopedConsole.cs" };
        var sources = Directory.GetFiles(root, "*.cs", SearchOption.AllDirectories)
            .Where(f => !Regex.IsMatch(f, @"[\\/](bin|obj)[\\/]") && !helpers.Contains(Path.GetFileName(f)))
            .Select(f => (Name: Path.GetFileName(f), Text: File.ReadAllText(f)))
            .ToList();

        var raw = sources.Where(s => Regex.IsMatch(s.Text, @"(?<!<see cref="")Console\.SetOut\((?!TextWriter\.Null|original\))")).Select(s => s.Name).ToList();
        Assert.True(raw.Count == 0, "Console.SetOut called past ConsoleCapture or ThreadScopedConsole: " + string.Join(", ", raw));

        var outside = sources.Where(s => Regex.IsMatch(s.Text, @"new (ConsoleCapture|ThreadScopedConsole)\(\)") && !s.Text.Contains("[Collection(\"DiagramsFetcher\")]"))
            .Select(s => s.Name).ToList();
        Assert.True(outside.Count == 0, "captures the console outside the DiagramsFetcher collection: " + string.Join(", ", outside));
    }
}
