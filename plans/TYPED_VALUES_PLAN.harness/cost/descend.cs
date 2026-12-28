// What `..` costs beside the path it stands for: one engine, each question both ways, turn and turn about.
// dotnet run -c Release -- <Release Kronikol.dll> <report.json> [rounds]
using System.Diagnostics; using System.Reflection; using System.Runtime.Loader;
var run = new AssemblyLoadContext("e", false).LoadFromAssemblyPath(Path.GetFullPath(args[0])).GetType("Kronikol.Query.QueryCommand")!.GetMethod("Run", [typeof(string[]), typeof(TextWriter), typeof(TextWriter)])!;
var report = args[1]; var rounds = args.Length > 2 ? int.Parse(args[2]) : 11;
(string[] Named, string[] Descending)[] questions =
[
  (["interactions", report, "--where", "$[*].CurrentAmount > 99999", "--count"], ["interactions", report, "--where", "$..CurrentAmount > 99999", "--count"]),
  (["interactions", report, "--where", "$[*].n > 999990", "--count"], ["interactions", report, "--where", "$..n > 999990", "--count"]),
  (["values", report, "--path", "$[*].n", "--stats"], ["values", report, "--path", "$..n", "--stats"]),
  (["values", report, "--path", "$[*].Lines[*].sku"], ["values", report, "--path", "$..sku"]),
];
Console.WriteLine($"{"",-46}{"named ms",10}{"..  ms",10}{"ratio",8}{"named MB",10}{"..  MB",10}  same answer");
foreach (var (named, descending) in questions)
{
  var ms = new[] { new List<double>(), new List<double>() }; var mb = new double[2]; var said = new string[2];
  for (var round = 0; round < rounds + 2; round++)
    foreach (var e in round % 2 == 0 ? new[] { 0, 1 } : new[] { 1, 0 })
    {
      GC.Collect(); GC.WaitForPendingFinalizers();
      var allocated = GC.GetAllocatedBytesForCurrentThread(); var watch = Stopwatch.StartNew();
      using var output = new StringWriter(); using var error = new StringWriter(); run.Invoke(null, [e == 0 ? named : descending, output, error]);
      watch.Stop(); said[e] = output.ToString(); if (round < 2) continue;
      ms[e].Add(watch.Elapsed.TotalMilliseconds); mb[e] = (GC.GetAllocatedBytesForCurrentThread() - allocated) / 1e6;
    }
  var ratio = ms[0].Zip(ms[1], (a, b) => b / a).Order().ElementAt(rounds / 2);
  Console.WriteLine($"{string.Join(' ', descending.Where((_, i) => i != 1)),-46}{ms[0].Min(),10:0.0}{ms[1].Min(),10:0.0}{ratio,8:0.00}{mb[0],10:0.0}{mb[1],10:0.0}  {said[0].Replace("[*].Lines[*].sku", "..sku").Replace("$[*].", "$..") == said[1]}");
}
