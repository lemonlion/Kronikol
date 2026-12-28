using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Kronikol.Reports;

/// <summary>
/// What this process is, as far as what it prints is concerned: who holds its stdout, and which test project it runs
/// (plans/CI_DELIVERY_PLAN.md 5.1). Read once, from how the process was started.
/// </summary>
internal sealed record RunEndProcess
{
    /// <summary>
    /// <c>vstest.console</c> holds this process's stdout. For xUnit v2, NUnit and MSTest the process is its
    /// <c>testhost</c>; an xUnit v3 test project is a program of its own, which the VSTest adapter starts with its
    /// arguments in a file (<c>@@ &lt;file&gt;</c>, or <c>-automated</c>) and whose stdout it reads as messages: one line of
    /// anything else there and the adapter stops the run.
    /// </summary>
    public bool InVsTest { get; init; }

    /// <summary>
    /// <c>dotnet test</c> started this program on Microsoft.Testing.Platform. The .NET 10 SDK shows such a program's output
    /// only when it exits with a failure.
    /// </summary>
    public bool UnderDotnetTest { get; init; }

    /// <summary>
    /// <c>dotnet test</c> started this program through MSBuild (<c>TestingPlatformDotnetTestSupport</c>), as the .NET 10 SDK
    /// still does for a platform before 2. What it prints goes to a log file, whether its tests passed or not, unless the
    /// project turns <c>TestingPlatformCaptureOutput</c> off.
    /// </summary>
    public bool UnderMsBuild { get; init; }

    /// <summary>It was told to exit as if it had passed when tests fail (<c>--ignore-exit-code</c>), so its caller takes a failing run for a passing one.</summary>
    public bool IgnoresExitCode { get; init; }

    /// <summary>
    /// A test framework runs in this program, on Microsoft.Testing.Platform or as xUnit v3's own runner, and may have put a
    /// writer of its own in <see cref="Console.Out"/>'s place. In any other program that writes a report, <c>kronikol ingest</c>
    /// or a host of <see cref="Ingestion.IngestPipeline"/>, whoever replaced that writer meant Kronikol's lines too. Read when
    /// it is asked for, since a program is running before it has loaded its framework.
    /// </summary>
    public bool RunsTests => LoadedAssembly("Microsoft.Testing.Platform") is not null || LoadedAssembly("xunit.v3.core") is not null;

    /// <summary>Where this process's assemblies are.</summary>
    public string BaseDirectory { get; init; } = AppContext.BaseDirectory;

    /// <summary>The test project's name, or null where nothing here says it.</summary>
    public string? Project { get; init; }

    /// <summary>
    /// The framework the project was built for, as a project file writes it (<c>net10.0</c>), or null with no project. Read
    /// when it is asked for: the project's assembly says it, and a test host is running before it has loaded one.
    /// </summary>
    public string? Framework => Project is null ? null : FrameworkOf(LoadedAssembly(Project));

    /// <summary>The loaded assembly of a name, or null.</summary>
    internal Func<string, Assembly?> LoadedAssembly { private get; init; } =
        name => AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => string.Equals(a.GetName().Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// This process. A test assembly sets it: Kronikol's own facts are run both by <c>dotnet test</c> and as a program, and
    /// what they capture is <see cref="Console.Out"/> in both.
    /// </summary>
    internal static RunEndProcess Current
    {
        get => s_current ??= Detect(Assembly.GetEntryAssembly()?.GetName().Name, Environment.GetCommandLineArgs(),
            AppContext.GetData("APP_CONTEXT_DEPS_FILES") as string, AppContext.BaseDirectory);
        set => s_current = value;
    }

    private static RunEndProcess? s_current;

    /// <param name="entryAssembly">The name of the assembly the process was started on.</param>
    /// <param name="arguments">Its command line.</param>
    /// <param name="depsFiles">
    /// The runtime's <c>APP_CONTEXT_DEPS_FILES</c>, whose first file is the application's: VSTest starts its test host on the
    /// test project's, so there it names the project, also where a second one lies beside it.
    /// </param>
    /// <param name="baseDirectory">Where the process's assemblies are.</param>
    internal static RunEndProcess Detect(string? entryAssembly, IReadOnlyList<string> arguments, string? depsFiles, string baseDirectory)
    {
        var testHost = IsTestHost(entryAssembly);
        var project = entryAssembly is { Length: > 0 } && !testHost && !RunSuite.IsNotASuite(entryAssembly)
            ? entryAssembly
            : FromDepsFiles(depsFiles, baseDirectory);

        return new RunEndProcess
        {
            InVsTest = testHost || arguments.Contains("@@") || arguments.Contains("-automated"),
            UnderDotnetTest = arguments.Contains("--dotnet-test-pipe"),
            UnderMsBuild = arguments.Contains("--internal-msbuild-node"),
            IgnoresExitCode = arguments.Contains("--ignore-exit-code"),
            BaseDirectory = baseDirectory,
            Project = project,
        };
    }

    /// <summary><c>testhost</c>, or for another architecture than the machine's <c>testhost.x86</c>. A project may be named <c>TestHosting.Tests</c>.</summary>
    private static bool IsTestHost(string? name)
    {
        const string host = "testhost";
        return name is not null && name.StartsWith(host, StringComparison.OrdinalIgnoreCase)
            && (name.Length == host.Length || name[host.Length] == '.' && Enum.TryParse<Architecture>(name[(host.Length + 1)..], ignoreCase: true, out _));
    }

    /// <summary>The project the first file names, when its assembly lies here: with no file of the application's own, the first is the shared framework's.</summary>
    private static string? FromDepsFiles(string? depsFiles, string baseDirectory)
    {
        const string extension = ".deps.json";
        var first = Path.GetFileName((depsFiles ?? "").Split(';')[0]);
        if (!first.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
            return null;
        var name = first[..^extension.Length];
        return name.Length > 0 && !RunSuite.IsNotASuite(name) && File.Exists(Path.Combine(baseDirectory, name + ".dll")) ? name : null;
    }

    /// <summary>
    /// The framework <paramref name="project"/> was built for, from the attributes the SDK writes: <c>net10.0</c>, or
    /// <c>net10.0-windows7.0</c> for one built for a platform. The runtime's version where it carries none.
    /// </summary>
    private static string FrameworkOf(Assembly? project)
    {
        var platform = project?.GetCustomAttribute<TargetPlatformAttribute>()?.PlatformName;
        var suffix = string.IsNullOrEmpty(platform) ? "" : "-" + platform.ToLowerInvariant();
        if (project?.GetCustomAttribute<TargetFrameworkAttribute>()?.FrameworkName is { Length: > 0 } written)
        {
            try
            {
                var framework = new FrameworkName(written);
                if (framework.Identifier == ".NETCoreApp")
                    return (framework.Version.Major >= 5 ? "net" : "netcoreapp") + framework.Version.ToString(2) + suffix;
            }
            catch (ArgumentException)
            {
                // An attribute written by hand: the runtime answers.
            }
        }

        return "net" + Environment.Version.ToString(2) + suffix;
    }
}
