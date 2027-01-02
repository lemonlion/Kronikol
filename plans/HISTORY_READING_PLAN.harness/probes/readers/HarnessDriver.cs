using Kronikol;
using Kronikol.History;
using Kronikol.Reports;
using Kronikol.Reports.Merge;
using Kronikol.Tool;
using Kronikol.Tracking;

namespace Probe;

/// <summary>merge-round-trip-cases.py in one process: the same cases, runs, environments and readings, through the library's
/// report generation and the tool's own commands, called instead of started.</summary>
static class Driver
{
    private sealed record Variant(string? Fixture = null, int Runs = 4, bool RecordFirst = false, bool Reversed = false, int Attempts = 1, int Prune = 0, bool Ado = false,
        Dictionary<string, string>? Env = null, Dictionary<string, string>? LastEnv = null, string[]? MergeDrop = null, Dictionary<string, string>? ShardB = null);

    private static readonly Dictionary<string, string> PullRequest = new() { ["GITHUB_BASE_REF"] = "main", ["GITHUB_HEAD_REF"] = "topic", ["GITHUB_REF_NAME"] = "7/merge", ["GITHUB_EVENT_NAME"] = "pull_request", ["MRT_OWN_BRANCH"] = "main" };

    private static readonly Dictionary<string, Variant> Variants = new()
    {
        ["overlap-reversed"] = new("overlap", Reversed: true), ["two-shards-change"] = new(Runs: 7),
        ["two-shards-change-no-ledger"] = new("two-shards-change", 7, Env: new() { ["MRT_NO_LEDGER"] = "1" }), ["retry-one-id-7"] = new("retry-one-id", 7),
        ["count-7"] = new("count", 7, Env: new() { ["MRT_OWN_COUNT_RUNS"] = "1" }), ["reorder-7"] = new("reorder", 7, Env: new() { ["MRT_OWN_REORDERED"] = "1" }),
        ["flaky-min-runs"] = new(Runs: 7, Env: new() { ["MRT_OWN_MIN_RUNS"] = "2" }), ["gh-record-first"] = new("run-id-plain", RecordFirst: true), ["run-id-record-first"] = new("run-id", RecordFirst: true),
        ["pr-branch"] = new(LastEnv: PullRequest), ["pr-branch-no-base"] = new("pr-branch", LastEnv: PullRequest, MergeDrop: ["GITHUB_BASE_REF", "GITHUB_HEAD_REF"]),
        ["rerun-failed-job"] = new(ShardB: new() { ["GITHUB_RUN_ATTEMPT"] = "2" }), ["rerun-failed-job-record-first"] = new("rerun-failed-job", RecordFirst: true, ShardB: new() { ["GITHUB_RUN_ATTEMPT"] = "2" }),
        ["history-branch"] = new(LastEnv: new() { ["GITHUB_REF_NAME"] = "topic", ["MRT_OWN_BRANCH"] = "main" }), ["history-compare-branch"] = new(LastEnv: new() { ["GITHUB_REF_NAME"] = "topic" }),
        ["retry-process"] = new(Attempts: 2), ["retry-process-failed-only"] = new(Attempts: 2), ["two-shards-late-change"] = new(Runs: 7),
        ["two-shards-late-change-pruned"] = new("two-shards-late-change", 7, Prune: 3), ["flaky-min-runs-4"] = new("flaky-min-runs", Env: new() { ["MRT_OWN_MIN_RUNS"] = "2" }),
        ["slower"] = new(Env: new() { ["MRT_OWN_MIN_RUNS"] = "2", ["MRT_OWN_SLOWER_BY"] = "1.1", ["MRT_OWN_SLOWER_MIN_MS"] = "10" }), ["ado-record-first"] = new("run-id-plain", RecordFirst: true, Ado: true),
    };

    private static readonly string[] TwoShards = ["rules-two-shards-same", "rules-two-shards-differ", "two-shards", "two-suites", "overlap", "overlap-reversed", "two-shards-change", "two-shards-change-no-ledger",
        "rules-last-shard-diverges", "two-shards-same-ids", "two-shards-late-change", "two-shards-late-change-pruned", "rerun-failed-job", "rerun-failed-job-record-first"];

    public static readonly string[] Cases = ["uri", "uri-relative", "method", "status", "content", "content-json", "ignored", "retry-one-id", "shared-id-two-tests", "repeat", "defaulted", "examples", "examples-json", "partial", "partial-false",
        "reorder", "count", "window", "rules", "rules-two-shards-same", "rules-two-shards-differ", "error-keys", "expired", "features-one-name", "two-shards", "two-suites", "overlap", "overlap-reversed", "run-id", "real-change",
        "two-shards-change", "two-shards-change-no-ledger", "flaky-min-runs", "retry-one-id-7", "count-7", "reorder-7", "gh-record-first", "run-id-record-first", "rules-edit", "rules-last-shard-diverges", "pr-branch", "history-branch",
        "history-compare-branch", "two-shards-same-ids", "error-text", "names", "method-real-handler", "attempts", "not-a-test", "retry-process", "retry-process-failed-only", "two-shards-late-change", "two-shards-late-change-pruned",
        "rerun-failed-job", "rerun-failed-job-record-first", "pr-branch-no-base", "flaky-min-runs-4", "history-shapes-off", "history-durations-off", "slower", "ado-record-first"];

    private static readonly HashSet<string> Set = [];

    private static void Use(Dictionary<string, string> env)
    {
        foreach (var name in Set) if (!env.ContainsKey(name)) Environment.SetEnvironmentVariable(name, null);
        foreach (var (name, value) in env) { Environment.SetEnvironmentVariable(name, value); Set.Add(name); }
    }

    private static Dictionary<string, string> EnvFor(int run, bool ado) => ado
        ? new() { ["TF_BUILD"] = "True", ["BUILD_BUILDID"] = (1000 + run).ToString(), ["BUILD_SOURCEBRANCH"] = "refs/heads/main", ["BUILD_SOURCEBRANCHNAME"] = "main", ["BUILD_SOURCEVERSION"] = "abc" + run, ["SYSTEM_TEAMPROJECT"] = "p", ["BUILD_BUILDNUMBER"] = run.ToString() }
        : new() { ["GITHUB_ACTIONS"] = "true", ["GITHUB_RUN_ID"] = (1000 + run).ToString(), ["GITHUB_RUN_ATTEMPT"] = "1", ["GITHUB_REF_NAME"] = "main", ["GITHUB_SHA"] = "abc" + run, ["GITHUB_REPOSITORY"] = "x/y", ["GITHUB_SERVER_URL"] = "https://github.example", ["GITHUB_RUN_NUMBER"] = run.ToString() };

    private static Dictionary<string, string> With(Dictionary<string, string> env, params Dictionary<string, string>?[] more)
    {
        env = new(env);
        foreach (var extra in more) foreach (var (k, v) in extra ?? []) env[k] = v;
        return env;
    }

    private static string Tool(Func<TextWriter, TextWriter, int> command, out int exit) { var (o, e) = (new StringWriter(), new StringWriter()); exit = command(o, e); return o + e.ToString(); }

    public static async Task Run(IEnumerable<string> names)
    {
        Environment.SetEnvironmentVariable("KRONIKOL_HISTORY", null);
        foreach (var name in names)
        {
            var v = Variants.GetValueOrDefault(name) ?? new Variant();
            string[] shards = TwoShards.Contains(name) ? ["a", "b"] : [""];
            var last = v.Runs;
            var root = Directory.CreateTempSubdirectory("kron-231h-").FullName;
            var ledger = Path.Combine(root, "ledger.jsonl");
            Console.WriteLine($"\n=== {name} ({(shards[0] == "" ? "one shard" : "shards a,b")}, {last} runs)");
            try
            {
                for (var number = 1; number <= last; number++)
                {
                    var env = With(EnvFor(number, v.Ado), v.Env, new() { ["MRT_LAST"] = last.ToString() }, number == last ? v.LastEnv : null);
                    var folders = shards.Select(s => Path.Combine(root, "run" + number, s == "" ? "shard" : s)).ToArray();
                    foreach (var (shard, folder) in shards.Zip(folders))
                    {
                        var said = "";
                        for (var attempt = 1; attempt <= (number == last ? v.Attempts : 1); attempt++)
                        {
                            Use(With(env, new() { ["MRT_ATTEMPT"] = attempt.ToString() }, number == last && shard == "b" ? v.ShardB : null));
                            var console = Console.Out;
                            var text = new StringWriter();
                            Console.SetOut(text);
                            try { await Fixture.Run(["run", v.Fixture ?? name, folder, ledger, number.ToString(), .. shard == "" ? Array.Empty<string>() : [shard]]); }
                            finally { Console.SetOut(console); }
                            said = World.Line(text.ToString(), "history:") ?? "(no history line)";
                        }
                        if (number == last) Console.WriteLine($"  run 4{(shard == "" ? "" : " shard " + shard)}, its own console: {said}");
                    }
                    Use(env);
                    if (number < last || v.RecordFirst)
                    {
                        var text = Tool((o, e) => HistoryCommand.Run(["record", .. folders, "--history", ledger], o, e, Environment.GetEnvironmentVariable), out var recorded);
                        if (recorded != 0) Console.WriteLine("  record failed: " + text);
                    }
                }
                if (v.Prune > 0) Tool((o, e) => HistoryCommand.Run(["prune", "--history", ledger, "--window", v.Prune.ToString()], o, e, Environment.GetEnvironmentVariable), out _);
                var run4 = shards.Select(s => Path.Combine(root, "run" + last, s == "" ? "shard" : s)).ToArray();
                if (v.Reversed) Array.Reverse(run4);
                var lastEnv = With(EnvFor(last, v.Ado), v.Env, v.LastEnv);
                Use(lastEnv.Where(p => v.MergeDrop?.Contains(p.Key) != true).ToDictionary());
                var merged = Tool((o, e) => MergeCommand.Run([.. run4, "-o", Path.Combine(root, "m", "merged.html"), "--history", ledger], o, e, Environment.GetEnvironmentVariable), out var exit);
                Console.WriteLine($"-- merge exit {exit}: {merged.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.StartsWith("history:") && l.Contains('(')) ?? "(no history line)"}");
                Fixture.Read(ledger, run4);
            }
            catch (Exception exception) { Console.WriteLine("  THREW " + exception.GetType().Name + ": " + exception.Message.Split('\n')[0] + " at " + exception.StackTrace?.Split('\n').FirstOrDefault()?.Trim()); }
            finally { try { Directory.Delete(root, true); } catch { } }
        }
    }
}

static partial class Fixture
{
    private static HistoryVerdicts ReadHistory(string ledger, MergeableReport merged)
    {
        var method = typeof(MergeCommand).GetMethod("ReadHistory", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!;
        object?[] call = [ledger, merged, new StringWriter(), (Func<string, string?>)Environment.GetEnvironmentVariable, 0];
        return (HistoryVerdicts?)method.Invoke(null, call) ?? throw new InvalidOperationException("no verdicts");
    }

    /// <summary>The fragment with the place <c>history record</c> gives it, in a build that reads one.</summary>
    private static HistoryFragment FoundAt(HistoryFragment fragment, string folder)
    {
        const System.Reflection.BindingFlags any = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic;
        if (typeof(HistoryFragment).GetMethod("PlaceOf", any) is { } placeOf && typeof(HistoryFragment).GetProperty("Place", any) is { } place)
            place.SetValue(fragment, placeOf.Invoke(null, [Path.Combine(folder, "x")]));
        return fragment;
    }

    private static (HistoryRoster, HistoryRun) RunOf(MergeableReport merged, HistoryLedger ledger)
    {
        var made = MergeCommand.HistoryRunOf(merged, ledger, [null], 50);
        return (made.Roster, made.Run);
    }
}
