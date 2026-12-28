// The comparison itself, old and new, over every body of real reports: each scalar path of a service, up to three of its own values, eight operators, bare and quoted.
// dotnet run -- <old Kronikol.dll> <report>...
using System.Reflection; using System.Runtime.Loader; using System.Text.Json; using System.Text.RegularExpressions; using Kronikol.Query;
Console.OutputEncoding = System.Text.Encoding.UTF8;
var old = new AssemblyLoadContext("old", false).LoadFromAssemblyPath(Path.GetFullPath(args[0])).GetType("Kronikol.Query.WhereClause")!;
var parse = old.GetMethod("TryParse")!; var evaluate = old.GetMethod("Evaluate")!;
foreach (var path in args[1..])
{
  using var index = ReportScanner.Scan(path); using var cache = new BodyCache(index);
  var groups = index.Scenarios.SelectMany(s => s.Interactions).Where(i => i.BodyHash is not null && cache.Json(i.BodyHash) is not null)
    .GroupBy(i => (i.ServiceName, i.Type)).Select(g => (g.Key, Bodies: g.Select(i => (cache.Json(i.BodyHash!)!.RootElement, i.DependencyCategory)).ToList())).ToList();
  long clauses = 0, answers = 0, noted = 0; var differ = new Dictionary<string, (int Count, string Example)>();
  foreach (var (key, bodies) in groups)
  {
    var seen = new Dictionary<string, HashSet<string>>();
    foreach (var (root, _) in bodies) Go(root, "$", 0);
    foreach (var (at, texts) in seen) foreach (var text in texts) foreach (var op in new[] { "=", "!=", "<", ">", "<=", ">=", "~", "!~" }) foreach (var quoted in new[] { false, true })
    {
      var expression = $"{at} {op} {(quoted ? $"\"{text}\"" : text)}"; clauses++;
      object?[] given = [expression, null, null]; var had = (bool)parse.Invoke(null, given)!; var has = WhereClause.TryParse(expression, out var clause, out _);
      if (!had || !has) { if (had != has) Differ($"parsed {had} → {has}", expression); continue; }
      int before = 0, after = 0;
      foreach (var (root, category) in bodies) { answers++; if ((bool)evaluate.Invoke(given[1], [root])!) before++; if (clause!.Evaluate(root, category)) after++; }
      if (clause!.Notes().Any()) noted++;
      if (before != after) Differ($"{(clause.Notes().Any() ? "said  " : "silent")}  {Kind(text)} {op} {(quoted ? "quoted" : "bare")}", $"{key.ServiceName} {expression}: {before} → {after} of {bodies.Count}" + string.Concat(clause.Notes().Select(n => "\n        " + n)));
    }
    void Go(JsonElement e, string p, int depth)
    {
      if (e.ValueKind == JsonValueKind.Object) foreach (var m in e.EnumerateObject()) { if (depth < 9) Go(m.Value, PathEngine.Append(p, m.Name), depth + 1); }
      else if (e.ValueKind == JsonValueKind.Array) foreach (var x in e.EnumerateArray()) Go(x, p + "[*]", depth);
      else { var t = e.ToString(); if (t.Length is > 0 and < 80 && t == t.Trim() && !t.Contains('\n')) { if (!seen.TryGetValue(p, out var set)) seen[p] = set = []; if (set.Count < 3) set.Add(t); } }
    }
  }
  Console.WriteLine($"{Path.GetFileName(Path.GetDirectoryName(Path.GetFullPath(path)))}: {groups.Sum(g => g.Bodies.Count)} bodies, {clauses} clauses, {answers} comparisons; {differ.Values.Sum(d => d.Count)} clauses answered otherwise, {noted} with something said");
  foreach (var (kind, d) in differ.OrderBy(d => d.Key, StringComparer.Ordinal)) Console.WriteLine($"  {d.Count,5}  {kind}\n        e.g. {d.Example}");
  void Differ(string kind, string example) => differ[kind] = differ.TryGetValue(kind, out var d) ? (d.Count + 1, d.Example) : (1, example);
}
static string Kind(string t) => Regex.IsMatch(t, @"^-?\d+(\.\d+)?$") ? "number" : Regex.IsMatch(t, @"^\d{4}-\d\d-\d\d") ? "date" : "text";
