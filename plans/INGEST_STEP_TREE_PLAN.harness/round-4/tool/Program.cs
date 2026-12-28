// inproc <folder holding Kronikol.Tool.dll> <jobs.jsonl>: runs each job {"cwd","args","out"} through that build's own Commands.Dispatch,
// in one process, so a check of many small ingests costs one start. A job's stdout and stderr go to its "out" file, its exit code first.
using System.Diagnostics;
using System.Reflection;
using System.Runtime.Loader;
using System.Text;
using System.Text.Json;

var tool = Path.GetFullPath(args[0]);
AssemblyLoadContext.Default.Resolving += (_, name) =>
{
    var path = Path.Combine(tool, name.Name + ".dll");
    return File.Exists(path) ? AssemblyLoadContext.Default.LoadFromAssemblyPath(path) : null;
};
var assembly = AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.Combine(tool, "Kronikol.Tool.dll"));
var dispatch = assembly.GetType("Kronikol.Tool.Commands")!.GetMethod("Dispatch", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic,
    [typeof(string[]), typeof(TextWriter), typeof(TextWriter)])
    ?? assembly.GetType("Kronikol.Tool.Commands")!.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic).First(m => m.Name == "Dispatch");
var clock = Stopwatch.StartNew();
var count = 0;
foreach (var line in File.ReadLines(args[1]))
{
    if (line.Length == 0) continue;
    using var job = JsonDocument.Parse(line);
    var root = job.RootElement;
    if (root.TryGetProperty("cwd", out var cwd)) Directory.SetCurrentDirectory(cwd.GetString()!);
    var output = new StringWriter(); var error = new StringWriter();
    object? code;
    try { code = dispatch.Invoke(null, [root.GetProperty("args").EnumerateArray().Select(a => a.GetString()!).ToArray(), output, error]); }
    catch (TargetInvocationException e) { code = "threw"; error.Write(e.InnerException); }
    File.WriteAllText(root.GetProperty("out").GetString()!, $"{code}\n{output}{(error.ToString() is { Length: > 0 } said ? "\n--stderr--\n" + said : "")}", new UTF8Encoding(false));
    count++;
}
Console.WriteLine($"{assembly.GetName().Version} {count} jobs in {clock.Elapsed.TotalSeconds:F1} s, {Process.GetCurrentProcess().TotalProcessorTime.TotalSeconds:F2} s of processor time");
