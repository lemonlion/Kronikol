using System.Collections.ObjectModel;
using System.Globalization;
using Kronikol.Reports;
using Kronikol.TestLogger;
using Microsoft.VisualStudio.TestPlatform.ObjectModel;
using Microsoft.VisualStudio.TestPlatform.ObjectModel.Client;
using Microsoft.VisualStudio.TestPlatform.ObjectModel.Logging;

namespace Kronikol.Tests.RunEnd;

/// <summary>
/// The logger by itself, driven through the events VSTest raises (<c>plans/CI_DELIVERY_PLAN.md</c> 5.2). VSTest stops a whole
/// test run over a logger that throws, so whatever is wrong with its folder, it says nothing and the run goes on.
/// </summary>
public sealed class RunEndLoggerTests : IDisposable
{
    private readonly string _temp = Directory.CreateTempSubdirectory("kronikol-logger-").FullName;
    private readonly string? _before = Environment.GetEnvironmentVariable(RunEndFolderFormat.Variable);
    private readonly List<(string Kind, string Text)> _printed = [];
    private readonly Events _events = new();

    public void Dispose()
    {
        Environment.SetEnvironmentVariable(RunEndFolderFormat.Variable, _before);
        try { Directory.Delete(_temp, recursive: true); } catch { /* best effort */ }
    }

    private string? Folder => Environment.GetEnvironmentVariable(RunEndFolderFormat.Variable);

    /// <summary>
    /// A logger that starts, in a temp folder of its own. It is handed the folder: this process's <c>TMPDIR</c> is also that of
    /// every build and run the other classes start meanwhile.
    /// </summary>
    private void Start(string temp)
    {
        Environment.SetEnvironmentVariable(RunEndFolderFormat.Variable, null);
        new RunEndLogger(text => _printed.Add(("text", text)), command => _printed.Add(("command", command)), temp).Initialize(_events, new Dictionary<string, string?>());
    }

    [Fact]
    public void It_prints_what_the_tests_left_and_removes_the_folder()
    {
        Start(_temp);
        var folder = Folder!;
        Assert.StartsWith(_temp, folder);

        _events.Begin(Path.Combine(_temp, "a", "Shop.Tests.dll"), Path.Combine(_temp, "b", "Pay.Tests.dll"));
        // By name: a test host may see its folder by another path than VSTest was given.
        Assert.Equal(["Shop.Tests.dll", "Pay.Tests.dll"], File.ReadAllLines(Path.Combine(folder, RunEndFolderFormat.SourcesFileName)));
        // And what this console can print, which a test host's own does not say: a name is settled for the one that prints it.
        Assert.Equal(Console.OutputEncoding.CodePage, int.Parse(File.ReadAllText(Path.Combine(folder, RunEndFolderFormat.EncodingFileName)), CultureInfo.InvariantCulture));

        File.WriteAllText(Path.Combine(folder, "1.txt"), "one\n\ntwo\n##vso[task.x name=Köln]a\n::notice title=T::b\n  ##vso is a word\n");
        _events.End();

        // A command is a write of its own, and what is between two is one.
        Assert.Equal([("text", $"one{Environment.NewLine}{Environment.NewLine}two"), ("command", "##vso[task.x name=Köln]a"), ("command", "::notice title=T::b"), ("text", "  ##vso is a word")], _printed);
        Assert.False(Directory.Exists(folder));
    }

    [Fact]
    public void A_run_that_left_nothing_prints_nothing()
    {
        Start(_temp);
        var folder = Folder!;
        _events.Begin("Shop.Tests.dll");
        _events.End();
        // A second end, as an aborted run can have.
        _events.End();

        Assert.Empty(_printed);
        Assert.False(Directory.Exists(folder));
    }

    [Fact]
    public void A_file_that_cannot_be_read_costs_itself()
    {
        Start(_temp);
        var folder = Folder!;
        _events.Begin("Shop.Tests.dll");
        File.WriteAllText(Path.Combine(folder, "a.txt"), "first\n");
        File.WriteAllText(Path.Combine(folder, "c.txt"), "last\n");
        using (var held = new FileStream(Path.Combine(folder, "b.txt"), FileMode.Create, FileAccess.ReadWrite, FileShare.None))
        {
            _events.End();
        }

        Assert.Contains(("text", "first"), _printed);
        Assert.Contains(("text", "last"), _printed);
    }

    /// <summary>
    /// A logger starts for a listing too, <c>dotnet test --list-tests</c>, and hears of no run. One that made its folder then
    /// left it behind, one for each listing on an agent that keeps its temp folder.
    /// </summary>
    [Fact]
    public void A_listing_leaves_nothing_behind()
    {
        Start(_temp);
        _events.List();

        Assert.Empty(Directory.GetFileSystemEntries(_temp));
        Assert.Empty(_printed);
    }

    /// <summary><c>--Tests:</c> names tests and not their assemblies, which a test host still has to find itself in.</summary>
    [Fact]
    public void A_run_of_chosen_tests_is_for_their_assembly()
    {
        Start(_temp);
        _events.BeginTests(new TestCase("Shop.Orders.Pay", new Uri("executor://x"), Path.Combine(_temp, "Shop.Tests.dll")), new TestCase("Shop.Orders.Ship", new Uri("executor://x"), Path.Combine(_temp, "Shop.Tests.dll")));

        Assert.Equal(["Shop.Tests.dll"], File.ReadAllLines(Path.Combine(Folder!, RunEndFolderFormat.SourcesFileName)));
    }

    /// <summary>The one VSTest makes: past <see cref="Console.Out"/>, which passes a long command on in pieces.</summary>
    [Fact]
    public void It_prints_each_command_as_one_write()
    {
        Assert.Equal((nameof(RunEndStdout.Write), nameof(RunEndStdout.WriteCommand)), new RunEndLogger().PrintsBy);
    }

    /// <summary>With nowhere to leave lines a test host finds no folder where it was told of one, and keeps to its console, as without the logger.</summary>
    [Fact]
    public void Where_no_folder_can_be_made_it_does_nothing()
    {
        var file = Path.Combine(_temp, "not-a-folder");
        File.WriteAllText(file, "");

        Start(file);
        _events.Begin("Shop.Tests.dll");
        _events.End();

        Assert.False(Directory.Exists(Folder));
        Assert.Empty(_printed);
    }

    [Fact]
    public void A_write_that_fails_does_not_stop_the_run()
    {
        new RunEndLogger(_ => throw new IOException("the pipe has been ended"), _ => throw new IOException("the pipe has been ended"), _temp).Initialize(_events, _temp);

        _events.Begin("Shop.Tests.dll");
        File.WriteAllText(Path.Combine(Folder!, "1.txt"), "one\n::notice::x\n");
        _events.End();

        Assert.Empty(Directory.GetFileSystemEntries(_temp));
    }

    /// <summary>What VSTest raises, as far as the logger listens.</summary>
    private sealed class Events : TestLoggerEvents
    {
        public override event EventHandler<TestRunStartEventArgs>? TestRunStart;
        public override event EventHandler<TestRunCompleteEventArgs>? TestRunComplete;
        public override event EventHandler<DiscoveryStartEventArgs>? DiscoveryStart;
        public override event EventHandler<DiscoveryCompleteEventArgs>? DiscoveryComplete;
#pragma warning disable CS0067 // the others have to be there
        public override event EventHandler<TestRunMessageEventArgs>? TestRunMessage;
        public override event EventHandler<TestResultEventArgs>? TestResult;
        public override event EventHandler<TestRunMessageEventArgs>? DiscoveryMessage;
        public override event EventHandler<DiscoveredTestsEventArgs>? DiscoveredTests;
#pragma warning restore CS0067

        public void Begin(params string[] sources) => TestRunStart?.Invoke(this, new TestRunStartEventArgs(new TestRunCriteria(sources, 1)));
        public void BeginTests(params TestCase[] tests) => TestRunStart?.Invoke(this, new TestRunStartEventArgs(new TestRunCriteria(tests, 1)));

        public void List()
        {
            DiscoveryStart?.Invoke(this, new DiscoveryStartEventArgs(new DiscoveryCriteria(["Shop.Tests.dll"], 1, "")));
            DiscoveryComplete?.Invoke(this, new DiscoveryCompleteEventArgs(2, false));
        }

        public void End() => TestRunComplete?.Invoke(this, new TestRunCompleteEventArgs(null, false, false, null, new Collection<AttachmentSet>(), TimeSpan.Zero));
    }
}
