using Kronikol;
using Kronikol.History;
using Kronikol.Reports;
using Kronikol.Tool;

namespace Probe;

/// <summary>One version's library writes the runs, another's tool reads them: <c>write &lt;dir&gt;</c> and <c>read &lt;dir&gt;</c>, in two builds of this probe.</summary>
static class Versions
{
    public static void Run(string mode, string root)
    {
        using var w = new World(root);
        var version = typeof(HistoryFold).Assembly.GetName().Version + (typeof(HistoryFold).Assembly.GetType("Kronikol.History.HistorySettings") is null ? typeof(HistoryFold).Assembly.GetType("Kronikol.Reports.EarlierProcess") is null ? "" : " + R1" : " + R1 + R2");
        Console.WriteLine($"--- {mode} with {version}");
        void Set(ReportConfigurationOptions o) => o.HistoryCountRuns = 1;
        if (mode == "write")
        {
            for (var run = 1; run <= 7; run++)
            {
                w.Run(w.Dir("run" + run, "a"), run, World.Gh(run), [World.F("Feature A", w.S("a1", "a one"), w.S("a2", "a two", uris: run == 7 ? ["http://h/a2", "http://h/a2"] : ["http://h/a2"]))], Set);
                w.Run(w.Dir("run" + run, "b"), run, World.Gh(run), [World.F("Feature B", w.S("b1", "b one", failed: run == 7), w.S("b2", "b two"))], Set);
                if (run == 7) w.Run(w.Dir("run" + run, "b"), run, World.Gh(run), [World.F("Feature B", w.S("b1", "b one", ms: 1100))], Set, minutes: 3);
                if (run < 7) w.Record(World.Gh(run), w.Dir("run" + run));
            }
            File.WriteAllText(w.Dir("writer.txt"), version);
            return;
        }
        Console.WriteLine($"    written with {File.ReadAllText(w.Dir("writer.txt"))}");
        void Say(string label, string text) => Console.WriteLine($"  {label,-34} {text.Replace(root, "<dir>")}");
        var env = World.Gh(7);
        var name = "read-" + Guid.NewGuid().ToString("N")[..6];
        var merged = w.Merge(name, env, w.Dir("run7"));
        Say("merge", merged.History + "   rows " + w.Rows(name, env));
        foreach (var line in merged.All.Split('\n').Where(l => l.Contains("Warning", StringComparison.Ordinal) || l.Contains("no line of history", StringComparison.Ordinal) || l.StartsWith("settings", StringComparison.Ordinal))) Say("  the merge says", line.Trim());
        Say("gate on the merged report", w.Gate(env, Path.GetDirectoryName(w.Out(name))!));
        Say("gate on shard a", w.Gate(env, w.Dir("run7", "a")));
        Say("gate on shard b", w.Gate(env, w.Dir("run7", "b")));
        Say("query history on shard a", w.Query("history", env, w.Dir("run7", "a"), "--history", w.Ledger));
        Say("query summary on shard a", World.Line(w.QueryAll("summary", env, w.Dir("run7", "a")), "") is { } first ? "exit 0, " + w.QueryAll("summary", env, w.Dir("run7", "a")).Split('\n').Length + " lines" : "nothing");
        // The ledger as it was, so a second reader finds what the first did.
        var ledger = File.ReadAllText(w.Ledger);
        Say("record", w.Record(env, w.Dir("run7")));
        Console.WriteLine(w.LedgerLines().Split('\n').Last());
        File.WriteAllText(w.Ledger, ledger);
        Directory.Delete(Path.GetDirectoryName(w.Out(name))!, true);
    }
}
