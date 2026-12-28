#:property PublishAot=false
// What a scan costs with two builds of Kronikol, loaded side by side in one process and run in turn, so that whatever else the
// machine does falls on both alike. The figure to read is the median of the ratios of neighbouring scans.
//   dotnet run -c Release scan-cost.cs -- <Kronikol.dll> <other Kronikol.dll> <report>...   (Windows)
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Loader;

static Func<string, IDisposable> ScanOf(string dll)
{
    var context = new AssemblyLoadContext(dll);
    context.Resolving += (c, name) => Path.Combine(Path.GetDirectoryName(dll)!, name.Name + ".dll") is var path && File.Exists(path) ? c.LoadFromAssemblyPath(path) : null;
    return context.LoadFromAssemblyPath(Path.GetFullPath(dll)).GetType("Kronikol.Query.ReportScanner", true)!
        .GetMethod("Scan", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!.CreateDelegate<Func<string, IDisposable>>();
}

static ulong Cycles() { QueryThreadCycleTime(GetCurrentThread(), out var cycles); return cycles; }
static double Middle(IEnumerable<double> values) { var sorted = values.Order().ToArray(); return sorted[sorted.Length / 2]; }

// The cycles this thread ran for, which another program's turn on the processor does not count towards.
var perMs = Enumerable.Range(0, 10).Select(_ =>
{
    var (clock, from) = (Stopwatch.StartNew(), Cycles());
    while (clock.ElapsedMilliseconds < 20) { }
    return (Cycles() - from) / clock.Elapsed.TotalMilliseconds;
}).Max();

Func<string, IDisposable>[] scans = [ScanOf(args[0]), ScanOf(args[1])];
foreach (var report in args[2..])
{
    double Cost(int build) { var from = Cycles(); scans[build](report).Dispose(); return (Cycles() - from) / perMs; }
    long Allocated(int build) { var from = GC.GetAllocatedBytesForCurrentThread(); scans[build](report).Dispose(); return GC.GetAllocatedBytesForCurrentThread() - from; }

    var warm = Stopwatch.StartNew();
    for (var i = 0; i < 40 || warm.ElapsedMilliseconds < 3000; i++) { Cost(0); Cost(1); }

    var pairs = new List<(double One, double Other)>();
    var clock = Stopwatch.StartNew();
    while (pairs.Count < 20 || clock.ElapsedMilliseconds < 12000)
    {
        // Each goes first every other time, so neither always finds the other's leavings in the cache.
        var first = pairs.Count % 2;
        var (a, b) = (Cost(first), Cost(1 - first));
        pairs.Add(first == 0 ? (a, b) : (b, a));
    }
    Console.WriteLine($"{Path.GetFileName(report),-24} {new FileInfo(report).Length / 1048576.0,5:0.0} MB   {Middle(pairs.Select(p => p.One)),7:0.00} ms -> {Middle(pairs.Select(p => p.Other)),7:0.00} ms (medians)   "
                      + $"ratio {Middle(pairs.Select(p => p.Other / p.One)):0.000} over {pairs.Count} pairs   allocated {Allocated(0) / 1048576.0:0.00} -> {Allocated(1) / 1048576.0:0.00} MB");
}

[DllImport("kernel32.dll")] static extern bool QueryThreadCycleTime(IntPtr thread, out ulong cycles);
[DllImport("kernel32.dll")] static extern IntPtr GetCurrentThread();
