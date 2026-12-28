// Two builds of the query engine in one process, turn and turn about on each query, so that whatever else the machine is doing falls on both.
// dotnet run -c Release -- <old Release Kronikol.dll> <new Release Kronikol.dll> <report.json> [rounds]
using System.Diagnostics; using System.Reflection; using System.Runtime.Loader;
var engines = new[] { Engine(args[0]), Engine(args[1]) }; var report = args[2]; var rounds = args.Length > 3 ? int.Parse(args[3]) : 15;
string[][] queries =
[
  ["interactions", report, "--where", "$[*].n > 999990", "--count"], ["interactions", report, "--where", "$[*].Name = nobody", "--count"], ["interactions", report, "--where", "$[*].Name ~ nobody", "--count"],
  ["values", report, "--path", "$[*].n", "--stats"], ["values", report, "--path", "$[*].Name"], ["values", report, "--path", "$[*]"],
  ["interactions", report, "--where", "$[*].CurrentAmount > 99999", "--count"], ["interactions", report, "--where", "$[*].CreatedAt > 2099-01-01", "--count"], ["grep", report, "4173", "--number", "--in", "bodies", "--count"],
];
Console.WriteLine($"{"",-58}{"before ms",12}{"after ms",12}{"ratio",8}{"before MB",12}{"after MB",11}");
foreach (var query in queries)
{
  var ms = new[] { new List<double>(), new List<double>() }; var mb = new double[2];
  for (var round = 0; round < rounds + 2; round++)
    foreach (var e in round % 2 == 0 ? new[] { 0, 1 } : new[] { 1, 0 })
    {
      GC.Collect(); GC.WaitForPendingFinalizers();
      var allocated = GC.GetAllocatedBytesForCurrentThread(); var watch = Stopwatch.StartNew();
      using var output = new StringWriter(); using var error = new StringWriter(); engines[e].Invoke(null, [query, output, error]);
      watch.Stop(); if (round < 2) continue; // the JIT's rounds
      ms[e].Add(watch.Elapsed.TotalMilliseconds); mb[e] = (GC.GetAllocatedBytesForCurrentThread() - allocated) / 1e6;
    }
  // Each round's own ratio, and the middle one of them; the times are the fastest rounds, which the load touched least.
  var ratio = ms[0].Zip(ms[1], (a, b) => b / a).Order().ElementAt(rounds / 2);
  Console.WriteLine($"{string.Join(' ', query.Where((_, i) => i != 1)),-58}{ms[0].Min(),12:0.0}{ms[1].Min(),12:0.0}{ratio,8:0.00}{mb[0],12:0.0}{mb[1],11:0.0}");
}
static MethodInfo Engine(string dll) => new AssemblyLoadContext(dll, false).LoadFromAssemblyPath(Path.GetFullPath(dll)).GetType("Kronikol.Query.QueryCommand")!.GetMethod("Run", [typeof(string[]), typeof(TextWriter), typeof(TextWriter)])!;
