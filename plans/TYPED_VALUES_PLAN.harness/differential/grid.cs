// Both engines in one process, over a grid of values x operators x literals: every kind of difference, once, with its count.
// dotnet run -- <old Kronikol.dll> <new Kronikol.dll> <work folder>
using System.Reflection; using System.Runtime.Loader; using System.Text.Json; using System.Text.RegularExpressions;
Console.OutputEncoding = System.Text.Encoding.UTF8;
var old = Engine(args[0]); var now = Engine(args[1]); var folder = args[2]; Directory.CreateDirectory(folder);

(string Kind, string? Category, string Json)[] values =
[
  ("number", null, "1000"), ("number", null, "1000.50"), ("number", null, "5"), ("number", null, "-3"), ("number", null, "1E3"), ("number", null, "0"), ("number", null, "9007199254740993"), ("number", null, "1.10"),
  ("decimal wrapper", "MongoDB", """{ "$numberDecimal" : "1000.50" }"""), ("decimal wrapper", "MongoDB", """{ "$numberDecimal" : "5" }"""), ("long wrapper", "MongoDB", """{ "$numberLong" : "1000" }"""), ("double wrapper NaN", "MongoDB", """{ "$numberDouble" : "NaN" }"""),
  ("date wrapper", "MongoDB", """{ "$date" : "2026-12-27T09:41:43.138Z" }"""), ("date wrapper", "MongoDB", """{ "$date" : "2026-12-27T00:00:00Z" }"""), ("id wrapper", "MongoDB", """{ "$oid" : "65a1b2c3d4e5f60718293a4b" }"""), ("id wrapper", "MongoDB", """{ "$uuid" : "0f8fad5b-d9cb-469f-a165-70867728950e" }"""),
  ("dynamo number", "DynamoDB", """{"N":"1000.50"}"""), ("dynamo string", "DynamoDB", """{"S":"Ready"}"""), ("dynamo bool", "DynamoDB", """{"BOOL":true}"""), ("dynamo null", "DynamoDB", """{"NULL":true}"""), ("N elsewhere", "CosmosDB", """{"N":"1000.50"}"""),
  ("string amount", null, "\"1000.50\""), ("string amount", null, "\"5\""), ("string amount", null, "\"600\""), ("string amount", null, "\"1.10\""), ("string amount", null, "\"-3\""),
  ("string date", null, "\"2026-12-27T09:41:43.138Z\""), ("string date", null, "\"2026-12-27T11:41:43.138+02:00\""), ("string date", null, "\"2026-12-27T09:41:43\""), ("string date", null, "\"2026-12-27\""),
  ("string word", null, "\"Ready\""), ("string word", null, "\"\""), ("string word", null, "\"null\""), ("string word", null, "\"true\""), ("string word", null, "\"[]\""), ("string word", null, "\"07700900000\""), ("string word", null, "\"1234e567\""), ("string word", null, "\"1,000\""), ("string word", null, "\"NaN\""),
  ("true", null, "true"), ("false", null, "false"), ("null", null, "null"),
  // What an independent review found the first grid could not show: doubles in 17 digits, days in other zones, other spellings, separators.
  ("double, 17 digits", null, "19.989999999999998"), ("double, 17 digits", "MongoDB", """{ "$numberDouble" : "19.989999999999998" }"""), ("double, 17 digits", null, "1.0000000000000001E+300"), ("number", null, "19.99"), ("number", null, "200"), ("long decimal", null, "3.3333333333333333333333333333"),
  ("day at an offset", null, "\"2026-12-27T01:00:00+02:00\""), ("day at an offset", null, "\"2026-12-26T20:00:00-05:00\""), ("day at an offset", null, "\"2026-12-27T00:00:00+02:00\""),
  ("date, other spelling", null, "\"2026-12-27 11:41:43 +0200 SAST\""), ("date, other spelling", null, "\"2026-12-27T11:41:43+02:00[Europe/Paris]\""), ("date, other spelling", null, "\"2026-12-27 09:41:43,138\""), ("date, other spelling", null, "\"2026-12-27 09:41:43 UTC\""),
  ("no ISO date", null, "\"20261227T094143Z\""), ("no ISO date", null, "\"27/12/2026\""), ("no ISO date", null, "\"2026-W52-7\""), ("no ISO date", null, "\"Sun, 27 Dec 2026 09:41:43 GMT\""), ("epoch", null, "1798364503"), ("epoch", null, "1798364503138"),
  ("date wrapper, far", "MongoDB", """{ "$date" : { "$numberLong" : "8640000000000000" } }"""), ("date wrapper, far", "MongoDB", """{ "$date" : { "$numberLong" : "-62135596800000" } }"""), ("timestamp wrapper", "MongoDB", """{ "$timestamp" : { "t" : 1798364503, "i" : 1 } }"""),
  ("string, dressed number", null, "\"4,173.00\""), ("string, dressed number", null, "\"$500\""), ("string, dressed number", null, "\"5%\""), ("string, dressed number", null, "\"1.2.3\""), ("string, dressed number", null, "\"v1.10\""), ("string, dressed number", null, "\"0x10\""), ("string, dressed number", null, "\"PT5M\""), ("string, dressed number", null, "\"0f8fad5b-d9cb-469f-a165-70867728950e\""),
  // And what its third look found: an id and its double, an amount past a thousand.
  ("long id", null, "1234567890123456789"), ("long id", "MongoDB", """{ "$numberLong" : "1234567890123456789" }"""), ("long id", null, "1.2345678901234568E18"), ("long id", null, "\"1234567890123456789\""), ("number", null, "1234.5"), ("number", null, "-1234.5"), ("number", null, "1234500"),
  ("empty object", null, "{ }"), ("empty array", null, "[]"), ("object", null, """{"a":1,"b":"x"}"""), ("object", null, """{"integerValue":"5"}"""), ("array", null, "[1,2]"), ("array", null, """["EUR"]"""),
];
(string Kind, string Text)[] literals =
[
  ("number", "500"), ("number", "1000.5"), ("number", "1000.50"), ("number", "5"), ("number", "1.1"), ("number", "-3"), ("number", "0"), ("number", "9007199254740992"), ("number", "07700900000"), ("number", "1e3"), ("number", "1234e567"),
  ("quoted number", "\"500\""), ("quoted number", "\"1000.5\""), ("quoted number", "\"1000.50\""), ("quoted number", "\"5\""), ("quoted number", "'-3'"),
  ("date", "2026-12-27"), ("date", "2026-12-27T09:41:43.138Z"), ("date", "2026-12-27T09:41:43Z"), ("date", "2099-01-01"), ("date", "2026-12-27T09:41:43"),
  ("quoted date", "\"2026-12-27\""), ("quoted date", "\"2026-12-27T09:41:43.138Z\""), ("quoted date", "\"2099-01-01\""),
  ("word", "Ready"), ("word", "ready"), ("word", "apple"), ("word", "true"), ("word", "false"), ("word", "2026-12"), ("word", "65a1b2c3d4e5f60718293a4b"), ("word", "65A1B2C3D4E5F60718293A4B"), ("word", "oid"), ("word", "NaN"), ("word", "Infinity"), ("word", "a"), ("word", "{"),
  ("quoted word", "\"Ready\""), ("quoted word", "\"null\""), ("quoted word", "\"true\""),
  ("number", "19.99"), ("number", "19.989999999999998"), ("number", "200"), ("number", "3.33"), ("number", "1798364503"), ("number", "+5"), ("quoted number", "\"19.99\""),
  ("date", "2026-12-26"), ("date", "2026-12-28"), ("date", "2026-12-27 09:41:43"), ("date", "2026-12-27T01:00:00+02:00"), ("date", "0001-01-01"),
  ("dressed number", "1,000"), ("dressed number", "$500"), ("dressed number", "4,173.00"), ("dressed number", "5%"), ("dressed number", "1.2.3"), ("quoted word", "\"1,000\""), ("no ISO date", "27/12/2026"), ("no ISO date", "20261227"), ("no ISO date", "2026-W52"),
  ("long id", "1234567890123456789"), ("long id", "1234567890123456780"), ("long id as a double", "1.2345678901234568E18"), ("long id as a double", "1234567890123456780.0"),
  ("dressed number", "€1.234"), ("dressed number", "-$1,234.50"), ("dressed number", "1.234,50 €"), ("dressed number", "1,234.50 USD"), ("dressed number", "1.234.500"), ("dressed number", "$19.99"), ("quoted dressed number", "\"1,234.50\""),
  ("two comparisons", "5 AND $.w = 6"), ("two comparisons", "5 AND($.w = 6)"), ("two comparisons", "Ready || $.w exists"), ("word", "M"), ("word", "z"),
  ("null", "null"), ("null", "NULL"),
  ("json", "{}"), ("json", "{ }"), ("json", "[]"), ("json", "[1,2]"), ("json", "[1, 2]"), ("json", """{"a":1,"b":"x"}"""), ("json", """{"b":"x","a":1}"""), ("json", """["eur"]"""), ("json", """{ "$numberDecimal" : "1000.50" }"""), ("json", """{ "$date" : "2026-12-27T09:41:43.138Z" }"""), ("json", """{"N":"1000.50"}"""),
  ("quoted json", "\"{ }\""), ("quoted json", "\"[]\""), ("quoted json", "'{ \"$numberDecimal\" : \"1000.50\" }'"),
];
var report = Write("grid.json", values); // all of them at once, and each alone for what is said of it
var alone = values.Select((v, n) => Write($"one{n}.json", [v])).ToArray();

var differences = new List<(string Class, string Line)>(); var asked = 0; var silent = 0;
foreach (var op in new[] { "=", "!=", "<", ">", "<=", ">=", "~", "!~" })
  foreach (var literal in literals)
  {
    var clause = $"$.v {op} {literal.Text}";
    var a = Ask(old, clause); var b = Ask(now, clause); asked++;
    if (b.Exit != 0 || a.Exit != 0) { if (a.Exit != b.Exit) differences.Add(($"refused now · {op} · {literal.Kind}", clause + " → " + b.Error)); continue; }
    for (var i = 0; i < values.Length; i++)
      if (a.Hits.Contains(i) != b.Hits.Contains(i))
      {
        var said = Said(now, alone[i], clause); if (said.Length == 0) silent++;
        differences.Add(($"{(said.Length == 0 ? "silent" : "said  ")}  {values[i].Kind,-22} {(op is "=" or "!=" ? "=/!=" : op.Contains('~') ? "~/!~" : "order")}  {literal.Kind}", $"{values[i].Json}  {op}  {literal.Text}: {a.Hits.Contains(i)} → {b.Hits.Contains(i)}{(said.Length == 0 ? "" : "   " + said)}"));
      }
  }
Console.WriteLine($"{asked} clauses x {values.Length} values = {asked * values.Length} answers, {differences.Count} differ, {silent} of them with nothing said, in {differences.Select(d => d.Class).Distinct().Count()} kinds\n");
foreach (var group in differences.GroupBy(d => d.Class).OrderBy(g => g.Key, StringComparer.Ordinal))
{ Console.WriteLine($"{group.Count(),4}  {group.Key}"); foreach (var line in group.Select(g => g.Line).Take(3)) Console.WriteLine("          " + line.Trim()); }

string Write(string name, (string Kind, string? Category, string Json)[] of)
{
  var path = Path.Combine(folder, name);
  var interactions = of.SelectMany((v, n) => new[] { "Request", "Response" }.Select(type => new Dictionary<string, object?> {
    ["type"] = type, ["method"] = "Find", ["uri"] = "db:///x", ["serviceName"] = "store", ["callerName"] = "Api", ["dependencyCategory"] = v.Category, ["requestResponseId"] = $"00000000-0000-0000-0000-{n:D12}",
    ["traceId"] = "00000000-0000-0000-0000-0000000000aa", ["timestamp"] = "2026-12-27T10:00:00.0000000+00:00", ["statusCode"] = type == "Response" ? 200 : null, ["content"] = type == "Response" ? $$"""{ "v" : {{v.Json}} }""" : null }.Where(m => m.Value is not null).ToDictionary()));
  File.WriteAllText(path, JsonSerializer.Serialize(new { formatVersion = 1, kronikolVersion = "5.37.0", features = new[] { new { name = "F", scenarios = new[] { new { id = "t0", stableId = "aaaaaaaaaaaaaaaa", name = "S", result = "Passed", httpInteractions = interactions } } } } }));
  return path;
}
string Said(MethodInfo run, string path, string clause)
{
  using var output = new StringWriter(); using var error = new StringWriter();
  run.Invoke(null, [new[] { "interactions", path, "--where", clause, "--count" }, output, error]);
  return error.ToString().ReplaceLineEndings(" · ").Trim(' ', '·');
}
(HashSet<int> Hits, int Exit, string Error) Ask(MethodInfo run, string clause)
{
  using var output = new StringWriter(); using var error = new StringWriter();
  var exit = (int)run.Invoke(null, [new[] { "interactions", report, "--where", clause, "--max-bytes", "0" }, output, error])!;
  return (Regex.Matches(output.ToString(), @"^s0/i(\d+) ", RegexOptions.Multiline).Select(m => int.Parse(m.Groups[1].Value) / 2).ToHashSet(), exit, error.ToString().Split('\n')[0]);
}
static MethodInfo Engine(string dll) => new AssemblyLoadContext(dll, false).LoadFromAssemblyPath(Path.GetFullPath(dll)).GetType("Kronikol.Query.QueryCommand")!.GetMethod("Run", [typeof(string[]), typeof(TextWriter), typeof(TextWriter)])!;
