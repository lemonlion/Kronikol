using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;

/// <summary>
/// Writes what the process hosting the tests knows about itself, once per process, before any test runs:
/// everything a suite probe could read (plans/SUITE_OF_A_RUN_PLAN.md).
/// </summary>
internal static class HostFacts
{
    [ModuleInitializer]
    internal static void Write()
    {
        try
        {
            var here = AppContext.BaseDirectory;
            var facts = new Dictionary<string, object?>
            {
                ["testAssembly"] = typeof(HostFacts).Assembly.GetName().Name,
                ["entryAssembly"] = System.Reflection.Assembly.GetEntryAssembly()?.GetName().Name,
                ["baseDirectory"] = here,
                ["testAssemblyDirectory"] = Path.GetDirectoryName(typeof(HostFacts).Assembly.Location),
                ["depsFilesInBase"] = Directory.Exists(here)
                    ? Directory.GetFiles(here, "*.deps.json").Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal).ToArray()
                    : null,
                ["appContextDepsFiles"] = (AppContext.GetData("APP_CONTEXT_DEPS_FILES") as string)?.Split(Path.PathSeparator),
                ["appContextDepsFilesRaw"] = AppContext.GetData("APP_CONTEXT_DEPS_FILES") as string,
                ["fxDepsFile"] = AppContext.GetData("FX_DEPS_FILE"),
                ["commandLine"] = Environment.GetCommandLineArgs(),
                ["processPath"] = Environment.ProcessPath,
                ["os"] = RuntimeInformation.OSDescription,
                ["framework"] = RuntimeInformation.FrameworkDescription,
                ["pid"] = Environment.ProcessId
            };
            var directory = Environment.GetEnvironmentVariable("HOST_FACTS_DIR") ?? here;
            Directory.CreateDirectory(directory);
            var name = $"host-facts.{typeof(HostFacts).Assembly.GetName().Name}.{Environment.ProcessId}.json";
            File.WriteAllText(Path.Combine(directory, name), JsonSerializer.Serialize(facts, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine("host facts: " + exception);
        }
    }
}
