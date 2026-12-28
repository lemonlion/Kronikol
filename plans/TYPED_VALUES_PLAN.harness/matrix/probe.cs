#:property PublishAot=false
#:property JsonSerializerIsReflectionEnabledByDefault=true
#:property NoWarn=IL2026;IL2075;IL2072
// Runs many `kronikol query` invocations in one process against the Kronikol.dll in a given folder.
// usage: probe <folder with Kronikol.dll> <cases.jsonl>   each line: {"id":…,"args":[…],"want":"…"|null,"grep":"regex"|null}
using System.Reflection; using System.Runtime.Loader; using System.Text.Json; using System.Text.RegularExpressions;
var dir = Path.GetFullPath(args[0]);
AssemblyLoadContext.Default.Resolving += (c, n) => { var p = Path.Combine(dir, n.Name + ".dll"); return File.Exists(p) ? c.LoadFromAssemblyPath(p) : null; };
var asm = AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.Combine(dir, "Kronikol.dll"));
var run = asm.GetType("Kronikol.Query.QueryCommand")!.GetMethod("Run", BindingFlags.Public | BindingFlags.Static, [typeof(IReadOnlyList<string>), typeof(TextWriter), typeof(TextWriter)])!;
Console.OutputEncoding = System.Text.Encoding.UTF8;
int bad = 0, silent = 0, n = 0;
foreach (var line in File.ReadLines(args[1])) {
  if (line.Length == 0) continue;
  using var d = JsonDocument.Parse(line); var r = d.RootElement;
  var a = r.GetProperty("args").EnumerateArray().Select(e => e.GetString()!).ToArray();
  var o = new StringWriter(); var e2 = new StringWriter(); int code;
  try { code = (int)run.Invoke(null, [a, o, e2])!; } catch (TargetInvocationException x) { code = -1; e2.Write(x.InnerException!.GetType().Name + ": " + x.InnerException.Message); }
  var text = o.ToString().ReplaceLineEndings("\n").TrimEnd(); var err = e2.ToString().ReplaceLineEndings("\n").TrimEnd();
  var id = r.GetProperty("id").GetString();
  if (r.TryGetProperty("want", out var w) && w.ValueKind == JsonValueKind.String) {
    n++; var ok = text == w.GetString(); if (!ok) { bad++; if (err.Length == 0) silent++; }
    Console.WriteLine($"{(ok ? "ok   " : "WRONG")} {id,-76} got {text} want {w.GetString()}{(ok ? "" : err.Length > 0 ? "   said: " + err.Split('\n')[0] : "   SILENT")}");
  } else Console.WriteLine($"## {id}  [exit {code}]\n{text}{(err.Length > 0 ? "\n(stderr) " + err : "")}\n");
}
if (n > 0) Console.WriteLine($"{bad} wrong of {n}, {silent} of them silent");
