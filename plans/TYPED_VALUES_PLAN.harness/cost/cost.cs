#:property PublishAot=false
#:property JsonSerializerIsReflectionEnabledByDefault=true
#:property NoWarn=IL2026;IL2075;IL2072
// Two builds of the engine in one process, taking turns, so the machine's load falls on both alike.
// usage: cost <old dir> <new dir> <rounds> <report> then one query per line on stdin (tab-separated args)
using System.Diagnostics; using System.Reflection; using System.Runtime.Loader;
Func<string[], (int, string)> Load(string dir) {
  dir = Path.GetFullPath(dir); var c = new AssemblyLoadContext(dir);
  c.Resolving += (x, n) => { var p = Path.Combine(dir, n.Name + ".dll"); return File.Exists(p) ? x.LoadFromAssemblyPath(p) : null; };
  var m = c.LoadFromAssemblyPath(Path.Combine(dir, "Kronikol.dll")).GetType("Kronikol.Query.QueryCommand")!.GetMethod("Run", BindingFlags.Public | BindingFlags.Static, [typeof(IReadOnlyList<string>), typeof(TextWriter), typeof(TextWriter)])!;
  return a => { var o = new StringWriter(); var e = new StringWriter(); var code = (int)m.Invoke(null, [a, o, e])!; return (code, o.ToString()); };
}
var engines = new[] { Load(args[0]), Load(args[1]) }; int rounds = int.Parse(args[2]); string? line;
while ((line = Console.ReadLine()) != null) {
  if (line.Length == 0) continue; var a = line.Split('\t'); var cpu = new List<double>[] { [], [] }; var alloc = new long[2]; var res = new string[2];
  for (var r = -1; r < rounds; r++) for (var k = 0; k < 2; k++) { var which = r % 2 == 0 ? k : 1 - k;
    var before = GC.GetAllocatedBytesForCurrentThread(); var t = Stopwatch.GetTimestamp(); var x = engines[which](a); var ms = Stopwatch.GetElapsedTime(t).TotalMilliseconds;
    if (r >= 0) { cpu[which].Add(ms); alloc[which] = GC.GetAllocatedBytesForCurrentThread() - before; res[which] = x.Item1 == 0 ? x.Item2.Trim().Split('\n')[^1].Trim() : "exit " + x.Item1; } }
  double Med(List<double> v) { v.Sort(); return v[v.Count / 2]; }
  Console.WriteLine($"{string.Join(' ', a.Where((_, i) => i != 1))}\n    old {Med(cpu[0]),7:0} ms (best {cpu[0].Min():0}) {alloc[0] / 1048576.0,6:0} MB  -> {res[0]}\n    new {Med(cpu[1]),7:0} ms (best {cpu[1].Min():0}) {alloc[1] / 1048576.0,6:0} MB  -> {res[1]}");
}
