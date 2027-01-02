using System.Text;
using System.Text.Json.Nodes;
using Kronikol.History;
using Kronikol.Reports;
using Kronikol.Tool;
using Kronikol.Tests.History;

namespace Kronikol.Tests;

/// <summary>Files a process finds in its folder, damaged one at a time: the next process must finish, and no command may throw.</summary>
internal static class Fuzz
{
    private static IEnumerable<(JsonNode Parent, object Key)> Places(JsonNode? node)
    {
        if (node is JsonObject o)
            foreach (var (k, v) in o.ToList()) { yield return (o, k); foreach (var p in Places(v)) yield return p; }
        else if (node is JsonArray a)
            for (var i = 0; i < a.Count; i++) { yield return (a, i); foreach (var p in Places(a[i])) yield return p; }
    }

    private static JsonNode? Odd(Random r) => r.Next(14) switch
    {
        0 => null, 1 => JsonValue.Create(""), 2 => JsonValue.Create(-1), 3 => JsonValue.Create(1e300), 4 => JsonValue.Create("x"), 5 => new JsonArray(), 6 => new JsonObject(), 7 => JsonValue.Create(true),
        8 => JsonValue.Create(int.MaxValue), 9 => new JsonArray(JsonValue.Create(1), null, new JsonObject()), 10 => JsonValue.Create("F P/ /x F/ 9999-12-31T23:59:59Z"), 11 => JsonValue.Create("0001-01-01T00:00:00Z"),
        12 => JsonValue.Create(long.MaxValue), _ => JsonValue.Create(new string('F', 5000))
    };

    public static void Run(string[] args)
    {
        var (from, to) = (int.Parse(args[0]), int.Parse(args[1]));
        Program.Fast = true;
        var console = Console.Out;
        using var w = new ProcessWorld();
        Program._w = w;
        Console.SetOut(TextWriter.Null);
        Program.Do("run seed a=F!boom,b=P,x/1=F,x/2=P");
        Program.Do("run seed b=F!bang,x/2=F minute=1 suite=Alpha.Tests");
        Program.Do("run seed a=F!boom,x/1=P minute=2");
        Console.SetOut(console);
        var seed = w.In("seed");
        var files = new[] { "Run.json", "History.run.json", "TestRunReport.krkl", "runs/gh_1007_1/Run.json", "runs/gh_1007_1-2/Run.json", "runs/gh_1007_1/History.run.json", "runs/gh_1007_1-2/TestRunReport.krkl" };
        var (threw, notRotated, notHandled, fine) = (0, 0, 0, 0);
        for (var n = from; n <= to; n++)
        {
            var r = new Random(n);
            var folder = $"f{n}";
            w.Copied(seed, folder);
            var file = files[r.Next(files.Length)];
            var path = Path.Combine(w.In(folder), file);
            var what = "";
            if (file.EndsWith(".json") && r.Next(4) > 0)
            {
                var root = JsonNode.Parse(File.ReadAllText(path))!;
                for (var m = 0; m <= r.Next(3); m++)
                {
                    var places = Places(root).ToList();
                    var (parent, key) = places[r.Next(places.Count)];
                    var odd = Odd(r);
                    if (key is string k) { what += $"{k}={(odd?.ToJsonString() is { } t ? t[..Math.Min(40, t.Length)] : "null")} "; if (r.Next(5) == 0) ((JsonObject)parent).Remove(k); else ((JsonObject)parent)[k] = odd; }
                    else { what += $"[{key}]={(odd?.ToJsonString() is { } t ? t[..Math.Min(40, t.Length)] : "null")} "; ((JsonArray)parent)[(int)key] = odd; }
                }
                File.WriteAllText(path, root.ToJsonString());
            }
            else
            {
                var bytes = File.ReadAllBytes(path);
                switch (r.Next(4))
                {
                    case 0: bytes = bytes[..r.Next(bytes.Length)]; what = "cut"; break;
                    case 1: for (var m = 0; m < 5; m++) bytes[r.Next(bytes.Length)] = (byte)r.Next(256); what = "bytes"; break;
                    case 2: bytes = []; what = "empty"; break;
                    default: bytes = Encoding.UTF8.GetBytes("null"); what = "null"; break;
                }
                File.WriteAllBytes(path, bytes);
            }
            var noManifest = file != "Run.json" && r.Next(2) == 0;
            if (noManifest) File.Delete(Path.Combine(w.In(folder), "Run.json"));
            var said = "";
            Console.SetOut(TextWriter.Null);
            try
            {
                foreach (var (name, command) in new (string, Func<int>)[]
                {
                    ("merge before", () => { w.MergedOn = ProcessWorld.Gh(7); return w.TryMerge($"m{n}", w.In(folder)).Exit; }),
                    ("run", () => { Program.Do($"run {folder} a=P,c=P,x/2=F minute=3"); return 0; }),
                    ("merge after", () => w.TryMerge($"n{n}", w.In(folder)).Exit),
                    ("record", () => { var s = HistoryCommand.Run(["record", w.In(folder), "--history", w.In($"l{n}", "h.jsonl")], new StringWriter(), new StringWriter(), ProcessWorld.Gh(7)); return s; }),
                    ("import", () => HistoryCommand.Run(["import", w.In(folder), "--history", w.In($"i{n}", "h.jsonl")], new StringWriter(), new StringWriter(), ProcessWorld.Nowhere)),
                })
                    try { command(); }
                    catch (Exception e) { said += $" !! {name}: {e.GetType().Name}: {e.Message.ReplaceLineEndings(" ")[..Math.Min(160, e.Message.Length)]}\n{e.StackTrace?.Split('\n').FirstOrDefault(l => l.Contains("Kronikol."))}"; threw++; }
            }
            finally { Console.SetOut(console); }
            try
            {
                var data = ProcessWorld.DataFileOf(w.In(folder));
                var diagnostics = ProcessWorld.Json(data)["diagnostics"]?.AsArray().Select(d => d!["message"]!.GetValue<string>()).Where(m => m.Contains("rotated") || m.Contains("read against") || m.Contains("not moved")).ToList() ?? [];
                if (diagnostics.Count > 0) { said += " diag: " + string.Join(" | ", diagnostics.Select(d => d[..Math.Min(300, d.Length)])); if (diagnostics[0].Contains("read against")) notHandled++; else notRotated++; }
                if (!File.Exists(Path.Combine(w.In(folder), "Run.json"))) said += " NO Run.json";
            }
            catch (Exception e) { said += " NO DATA FILE " + e.Message; }
            if (said.Length > 0) console.WriteLine($"{n}: {file}{(noManifest ? " (no Run.json)" : "")}: {what} -> {said}"); else fine++;
        }
        console.WriteLine($"{fine} fine, {threw} threw, {notRotated} not rotated, {notHandled} not read against, {from} to {to}");
    }
}
