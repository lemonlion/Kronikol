using System.Diagnostics;
using System.Globalization;
using System.Text;
using Kronikol;
using Kronikol.History;
using Kronikol.Reports;
using Kronikol.Reports.Merge;
using Kronikol.Tool;
using Kronikol.Tests.History;

namespace Kronikol.Tests;

/// <summary>A small language over ProcessWorld, so that a case needs no build. Each line of the file is a command.</summary>
internal static class Program
{
    internal static ProcessWorld _w = new();
    internal static bool Fast;
    private static FileStream? _held;
    private static int _processes;
    private static readonly long _started = Environment.TickCount64;
    private static readonly TextWriter Out = Console.Out;

    private static int Main(string[] args)
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        if (args.Length > 0 && args[0] == "commands") { CommandWorlds.Run(args[1..]); return 0; }
        if (args.Length > 0 && args[0] == "shards") { Shards.Run(args[1..]); return 0; }
        if (args.Length > 0 && args[0] == "fuzz") { Fuzz.Run(args[1..]); return 0; }
        if (args.Length > 0 && args[0] == "worlds") { Worlds5.Run(args[1..]); return 0; }
        if (args.Length > 0 && args[0] == "mix") { Mix.Run(args[1..]); return 0; }
        foreach (var raw in File.ReadLines(args[0]))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line[0] == '#') continue;
            try { Do(line); }
            catch (Exception e) { Out.WriteLine($"   !! {line}\n      {e.GetType().Name}: {e.Message.ReplaceLineEndings(" ")}"); if (Environment.GetEnvironmentVariable("RV_TRACE") is not null) Out.WriteLine(e.StackTrace); }
        }
        _w.Dispose();
        return 0;
    }

    private static string Clean(string text) => text.Replace(_w.Root + Path.DirectorySeparatorChar, "~/").Replace(_w.Root, "~").Replace('\\', '/');

    private static void Say(string what) => Out.WriteLine("   " + Clean(what).Replace("\r", "").TrimEnd().Replace("\n", "\n      "));

    internal static void Do(string line)
    {
        var words = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var options = words.Skip(1).Where(w => w.Contains('=') && !w.Contains(",") && Known.Contains(w.Split('=')[0])).ToDictionary(w => w[..w.IndexOf('=')], w => w[(w.IndexOf('=') + 1)..]);
        var rest = words.Skip(1).Where(w => !(w.Contains('=') && !w.Contains(",") && Known.Contains(w.Split('=')[0]))).ToArray();
        string Of(string name, string otherwise) => options.GetValueOrDefault(name, otherwise);
        switch (words[0])
        {
            case "case":
                _w.Dispose();
                _w = new ProcessWorld();
                Out.WriteLine();
                Out.WriteLine("== " + string.Join(' ', words.Skip(1)));
                break;
            case "say": Out.WriteLine("   -- " + string.Join(' ', words.Skip(1))); break;
            case "run": Process(rest[0], rest[1], options, rest.Skip(2).ToHashSet()); break;
            case "three":
            {
                var minute = 0;
                foreach (var process in string.Join(' ', words.Skip(1)).Split(" | "))
                {
                    var rows = process.Replace(", ", ",").Trim();
                    Process("kept", rows, new() { ["minute"] = minute.ToString() }, []);
                    Process("appends", rows, new() { ["minute"] = (minute++).ToString(), ["run"] = "8" }, ["recorded"]);
                }
                Say("merge  " + _w.Merge("out", _w.In("kept")).Rows);
                var alone = _w.Merge("outalone", _w.Alone(_w.In("kept"), "alone"));
                Say("alone  " + alone.Rows + (alone.Said.Warnings.Length > 0 ? "   ! " + string.Join(" ! ", alone.Said.Warnings) : ""));
                _w.Record(7, _w.In("kept"));
                Say("record " + _w.Line(7));
                Say("amend  " + _w.Line(8));
                Say("list   " + string.Join(" || ", ProcessWorld.Before(_w.In("kept"))));
                break;
            }
            case "store": if (Directory.Exists(rest[1])) Directory.Delete(rest[1], true); CopyAll(_w.In(rest[0]), rest[1]); break;
            case "fetch": CopyAll(rest[0], _w.In(rest[1])); break;
            case "grep": foreach (var l in File.ReadLines(_w.In(rest[0])).Where(l => l.Contains(rest[1], StringComparison.OrdinalIgnoreCase)).Take(rest.Length > 2 ? int.Parse(rest[2]) : 20)) Say(l.Trim()[..Math.Min(400, l.Trim().Length)]); break;
            case "ls": foreach (var f in Directory.EnumerateFiles(_w.In(rest[0]), "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal)) Say(Path.GetRelativePath(_w.In(rest[0]), f).Replace('\\', '/') + "  " + new FileInfo(f).Length); break;
            case "ids": foreach (var f in ProcessWorld.Json(ProcessWorld.DataFileOf(_w.In(rest[0]), rest.Length > 1 ? rest[1] : "TestRunReport"))["features"]!.AsArray()) foreach (var x in f!["scenarios"]!.AsArray()) Say($"{f["suite"]?.GetValue<string>() ?? "-"} {f["name"]} / {x!["name"]} {x["stableId"]} {x["result"]}{(x["ranAgain"] is null ? "" : " ranAgain")}{(x["callsUnknown"] is null ? "" : " callsUnknown")}"); break;
            case "root": { var r = ProcessWorld.Json(ProcessWorld.DataFileOf(_w.In(rest[0]), rest.Length > 1 ? rest[1] : "TestRunReport")); foreach (var (k, v) in r) if (k is not ("features" or "httpInteractions" or "diagnostics" or "schema")) Say($"{k}: {(v?.ToJsonString() is { } t ? t[..Math.Min(300, t.Length)] : "null")}"); break; }
            case "diags": foreach (var d in ProcessWorld.Json(ProcessWorld.DataFileOf(_w.In(rest[0]), rest.Length > 1 ? rest[1] : "TestRunReport"))["diagnostics"]?.AsArray() ?? []) Say("diag: " + (d!["message"]?.GetValue<string>() ?? d.ToJsonString())); break;
            case "file": File.Copy(_w.In(rest[0]), Made(_w.In(rest[1])), true); break;
            case "movefile": File.Move(_w.In(rest[0]), Made(_w.In(rest[1])), true); break;
            case "movedir": Directory.Move(_w.In(rest[0]), Made(_w.In(rest[1]))); break;
            case "oldtop": OldTop(_w.In(rest[0])); break;
            case "nohost":
            {
                // a fragment from before 5.36.4 names no host
                var fragment = Path.Combine(_w.In(rest[0]), HistoryFormat.FragmentFileName);
                var root = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(fragment))!.AsObject();
                root.Remove("host");
                File.WriteAllText(fragment, root.ToJsonString());
                break;
            }
            case "nofrag": File.Delete(Path.Combine(_w.In(rest[0]), HistoryFormat.FragmentFileName)); break;
            case "torn": { var bytes = File.ReadAllBytes(_w.In(rest[0])); File.WriteAllBytes(_w.In(rest[0]), bytes[..(bytes.Length / 2)]); break; }
            case "cat": Say(File.ReadAllText(_w.In(rest[0]))); break;
            case "json": Say(ProcessWorld.Json(_w.In(rest[0])).ToJsonString(new() { WriteIndented = true })); break;
            case "rawmerge": { var (o, e) = (new StringWriter(), new StringWriter()); var at = Array.FindIndex(rest, p => p == "-o") + 1; var exit = MergeCommand.Run([.. rest.Select((p, i) => p[0] == (char)45 || i > 0 && rest[i - 1] is "-t" ? p : _w.In(p))], o, e, _w.MergedOn); Say($"merge exit {exit}: {o.ToString().Trim()}\nstderr: {e.ToString().Trim()}"); break; }
            case "delif": { var it = _w.In(rest[0]); if (Directory.Exists(it)) Directory.Delete(it, true); else if (File.Exists(it)) File.Delete(it); break; }
            case "pageids":
            {
                var page = ReportHtml.Read(_w.In(rest[0], "TestRunReport.html"));
                var ids = System.Text.RegularExpressions.Regex.Matches(page, "sid-([0-9a-f]{16})").Select(m => m.Groups[1].Value).ToHashSet();
                var data = ProcessWorld.Json(ProcessWorld.DataFileOf(_w.In(rest[0])))["features"]!.AsArray().SelectMany(f => f!["scenarios"]!.AsArray()).Select(x => (Id: x!["stableId"]!.GetValue<string>(), Name: x["name"]!.GetValue<string>())).ToList();
                Say($"page has {ids.Count} ids, data file {data.Count}; not on the page: {string.Join(" | ", data.Where(d => !ids.Contains(d.Id)).Select(d => d.Name))}; on the page and not in the data: {ids.Except(data.Select(d => d.Id)).Count()}");
                break;
            }
            case "hold": _held = new FileStream(_w.In(rest[0]), FileMode.Open, FileAccess.Read, FileShare.Read); break;
            case "release": _held?.Dispose(); _held = null; break;
            case "partialof": Say("partial at the root: " + (ProcessWorld.Json(_w.In(rest[0]))["partial"]?.ToJsonString() ?? "none")); break;
            case "delmanifest": File.Delete(Path.Combine(_w.In(rest[0]), RunManifest.FileName)); break;
            case "del": if (Directory.Exists(_w.In(rest[0]))) Directory.Delete(_w.In(rest[0]), true); else File.Delete(_w.In(rest[0])); break;
            case "copy": _w.Copied(_w.In(rest[0]), rest[1]); break;
            case "alone": _w.Alone(_w.In(rest[0]), rest[1], rest.Length > 2 ? rest[2] : "TestRunReport"); break;
            case "frags":
            case "fragtop":
                foreach (var file in Directory.EnumerateFiles(_w.In(rest[0]), HistoryFormat.FragmentFileName, words[0] == "frags" ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly))
                {
                    var copy = Path.Combine(_w.In(rest[1]), Path.GetRelativePath(_w.In(rest[0]), file));
                    Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
                    File.Copy(file, copy, true);
                }
                break;
            case "reports":
                // the data files alone, laid out as they were: an artifact without Run.json
                foreach (var file in Directory.EnumerateFiles(_w.In(rest[0]), "*.krkl", SearchOption.AllDirectories))
                {
                    var copy = Path.Combine(_w.In(rest[1]), Path.GetRelativePath(_w.In(rest[0]), file));
                    Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
                    File.Copy(file, copy, true);
                }
                break;
            case "older": ProcessWorld.AsAnOlderLibraryWroteIt(_w.In(rest[0])); break;
            case "junk": File.WriteAllText(_w.In(rest[0]), "not a report"); break;
            case "baseline": _w.Baseline(Rows(rest[0])); break;
            case "mergedon": _w.MergedOn = rest[0] == "none" ? ProcessWorld.Nowhere : ProcessWorld.Gh(int.Parse(rest[0])); break;
            case "merge":
            case "trymerge":
            {
                var said = _w.TryMerge(rest[0], [.. rest.Skip(1).Where(p => p[0] != '+').Select(p => _w.In(p))]);
                if (said.Exit != 0) { Say($"merge exit {said.Exit}: {said.Err}"); break; }
                var merged = new ProcessWorld.Merged(_w.In(rest[0]), ReportFile.Resolve(Path.Combine(_w.In(rest[0]), "Combined.json")), said);
                Say($"merged: {merged.Rows}" + (said.Verdicts.Length > 0 ? $"   [{said.Verdicts}]" : ""));
                foreach (var err in said.Err.Split('\n').Where(l => l.Trim().Length > 0)) Say("  stderr: " + err);
                if (words.Contains("+diag")) foreach (var d in merged.Diagnostics) Say("  diag: " + d);
                if (words.Contains("+out")) Say(said.Out);
                break;
            }
            case "query": { var said = _w.Query([rest[0], .. rest.Skip(1).Select((p, i) => i == 0 || p.EndsWith(".krkl") ? _w.In(p) : p)]); Say($"query exit {said.Exit}: {said.Out.Trim()} {said.Err.Trim()}"); break; }
            case "peak": Say($"peak working set {System.Diagnostics.Process.GetCurrentProcess().PeakWorkingSet64 / 1048576:N0} MB, allocated {GC.GetTotalAllocatedBytes() / 1048576:N0} MB, {Environment.TickCount64 - _started:N0} ms"); break;
            case "rows": Say("rows: " + new ProcessWorld.Merged("", ReportFile.Resolve(_w.In(rest[0])), new ProcessWorld.Said("", "", 0)).Rows); break;
            case "digest": Say(File.ReadAllText(Path.Combine(_w.In(rest[0]), "Failures.md"))); break;
            case "record":
            {
                var said = _w.Record(int.Parse(Of("run", "7")), [.. rest.Select(p => _w.In(p))]);
                Say($"record exit {said.Exit}: " + said.Out.Trim() + (said.Err.Trim().Length > 0 ? "\nstderr: " + said.Err : ""));
                break;
            }
            case "import":
            {
                var (o, e) = (new StringWriter(), new StringWriter());
                var exit = HistoryCommand.Run(["import", .. rest.Select(p => _w.In(p)), "--history", _w.Ledger], o, e, ProcessWorld.Nowhere);
                Say($"import exit {exit}: " + o.ToString().Trim() + (e.ToString().Trim().Length > 0 ? "\nstderr: " + e : ""));
                break;
            }
            case "ledger":
            {
                var ledger = HistoryLedgerReader.Read(_w.Ledger, 0).Ledger!;
                foreach (var suite in ledger.Suites)
                    foreach (var run in ledger.Runs(suite))
                        if (options.GetValueOrDefault("id") is not { } id || run.Id == id)
                            Say($"ledger {run.Id} {suite ?? "(none)"}: {ProcessWorld.Text(run, ledger.Roster(run.RosterHash)!)}   partial={run.Partial?.ToString() ?? "null"} shards={run.Shards}");
                break;
            }
            case "nolegder": case "noledger": if (File.Exists(_w.Ledger)) File.Delete(_w.Ledger); break;
            case "gate": { var said = _w.Gate(_w.In(rest[0])); Say($"gate exit {said.Exit}: {said.Out.Trim()} {said.Err.Trim()}"); break; }
            case "before": foreach (var b in ProcessWorld.Before(_w.In(rest[0]))) Say("before: " + b); if (ProcessWorld.Before(_w.In(rest[0])).Length == 0) Say("before: none"); break;
            case "inthedata":
            {
                var root = ProcessWorld.Json(ProcessWorld.DataFileOf(_w.In(rest[0]), rest.Length > 1 ? rest[1] : "TestRunReport"));
                Say("data file's earlierProcesses: " + (root["earlierProcesses"]?.ToJsonString() ?? "none"));
                break;
            }
            case "size":
                foreach (var file in Directory.EnumerateFiles(_w.In(rest[0]))) Say($"{new FileInfo(file).Length,10:N0}  {Path.GetFileName(file)}");
                break;
            case "show": foreach (var file in Directory.EnumerateFiles(_w.In(rest[0]), "*", SearchOption.AllDirectories)) Say(file); break;
            case "link":
            {
                var start = new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{_w.In(rest[0])}\" \"{_w.In(rest[1])}\"") { RedirectStandardOutput = true, UseShellExecute = false };
                System.Diagnostics.Process.Start(start)!.WaitForExit();
                break;
            }
            default: throw new InvalidOperationException("no such command");
        }
    }

    private static readonly HashSet<string> Known = ["run", "minute", "sec", "host", "suite", "report", "keep", "id", "env", "threshold", "partial", "error", "compress", "wrote", "ms", "start", "attempt", "calls", "runtime", "expected", "title", "server", "found", "url"];

    private static void Process(string folder, string rows, Dictionary<string, string> options, HashSet<string> flags)
    {
        string Of(string name, string otherwise) => options.GetValueOrDefault(name, otherwise);
        var run = int.Parse(Of("run", "7"));
        var minute = double.Parse(Of("minute", "0"), CultureInfo.InvariantCulture) + double.Parse(Of("sec", "0"), CultureInfo.InvariantCulture) / 60;
        Func<string, string?> env = Of("env", options.ContainsKey("id") ? "none" : "gh") == "none" ? ProcessWorld.Nowhere : ProcessWorld.Gh(run);
        if (options.TryGetValue("attempt", out var ciAttempt)) env = ProcessWorld.Gh(run, int.Parse(ciAttempt));
        var before = options.ContainsKey("wrote") ? Top(_w.In(folder)) : null;
        if (flags.Contains("historyoff")) { var inner = env; env = name => name == "KRONIKOL_HISTORY" ? "off" : inner(name); }
        if (flags.Contains("keepoff")) { var inner = env; env = name => name == "KRONIKOL_KEEP_RUNS" ? "off" : inner(name); }
        ProcessWorld.Runtime = options.TryGetValue("runtime", out var runtime) ? runtime.Replace('_', ' ') : null;
        // Durations as tests have them: another in every process, and none at all of a test that skipped itself.
        var ms = int.Parse(Of("ms", (1000 + 17 * ++_processes).ToString()));
        if (options.TryGetValue("found", out var foundSuite)) RunSuite.AnswerForTests.Value = foundSuite == "-" ? new RunSuite.Answer(null, null, [], null) : new RunSuite.Answer(foundSuite, null, [foundSuite], foundSuite);
        try {
        _w.Run(folder, Rows(rows).Select((d, i) => d with { Ms = d.Result == 'S' ? 0 : flags.Contains("samems") ? 1000 : flags.Contains("samezero") ? 0 : ms + i, Calls = [.. Enumerable.Range(0, int.Parse(Of("calls", "0"))).Select(c => $"GET /orders/{i}/lines/{c}?with=stock,price,customer,address&trace={Guid.NewGuid()} Stock{c % 5}")] }), run, minute, env, o =>
            {
                if (options.TryGetValue("id", out var id)) o.HistoryRunId = id;
                if (options.TryGetValue("keep", out var keep)) o.KeepRuns = int.Parse(keep);
                if (options.TryGetValue("partial", out var partial)) o.HistoryPartialRun = bool.Parse(partial);
                if (flags.Contains("nohistory")) { o.HistoryFilePath = null; }
                if (flags.Contains("nofragment")) o.GenerateHistoryFragment = false;
                if (flags.Contains("json")) o.CompressTestRunReport = false;
                if (flags.Contains("standard")) o.GenerateMergeableData = false;
                if (flags.Contains("page")) { o.GenerateTestRunReport = true; o.GenerateLabsReport = true; o.CapitaliseTitles = !flags.Contains("nocap"); }
                if (Fast) (o.GenerateServiceCard, o.WriteQueryScript) = (false, false);
                if (options.TryGetValue("expected", out var expected)) o.ExpectedTestCount = () => int.Parse(expected);
                if (options.TryGetValue("title", out var title)) o.TestRunReportTitle = title.Replace('_', ' ');
                if (options.TryGetValue("server", out var server)) o.PlantUmlServerBaseUrl = server;
                if (flags.Contains("specs")) (o.GenerateSpecificationsReport, o.GenerateSpecificationsData) = (true, true);
                if (flags.Contains("component")) o.GenerateComponentDiagram = true;
                if (flags.Contains("names")) o.CapitaliseTitles = true;
            },
            Of("host", "net10.0_linux_x64").Replace('_', ' '), Of("suite", ProcessWorld.Suite) is var suite && suite == "none" ? null : suite, options.GetValueOrDefault("report"),
            recorded: flags.Contains("recorded"), finishes: !flags.Contains("dies"), sameProcess: flags.Contains("same"));
        } finally { RunSuite.AnswerForTests.Value = null; }
        if (flags.Contains("diesown")) DiesOwn(_w.In(folder));
        if (before is not null) Killed(_w.In(folder), before, options["wrote"].Split('+'));
    }

    private static void CopyAll(string from, string to)
    {
        foreach (var file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
            File.Copy(file, Made(Path.Combine(to, Path.GetRelativePath(from, file))), true);
    }

    private static string Made(string path) { Directory.CreateDirectory(Path.GetDirectoryName(path)!); return path; }

    private static Dictionary<string, byte[]> Top(string reports) => Directory.Exists(reports) ? Directory.EnumerateFiles(reports).ToDictionary(f => Path.GetFileName(f), File.ReadAllBytes) : [];

    /// <summary>
    /// The process was killed when only the files named were written: data, fragment, other (digest and the like), torn (half of the data file), none. A file it had not written yet is what a kill
    /// leaves: the one that was there, where nothing moved it, and else none. Run.json goes before the first is written.
    /// </summary>
    private static void Killed(string reports, Dictionary<string, byte[]> before, string[] wrote)
    {
        var manifest = RunManifest.TryRead(reports)!;
        // moved: what was on top is in runs/ now, byte for byte
        var moved = Directory.Exists(Path.Combine(reports, "runs"))
            ? Directory.EnumerateFiles(Path.Combine(reports, "runs"), "*", SearchOption.AllDirectories).ToList() : [];
        bool WasMoved(string name) => before.TryGetValue(name, out var bytes) && moved.Exists(f => Path.GetFileName(f) == name && File.ReadAllBytes(f).AsSpan().SequenceEqual(bytes));
        foreach (var name in manifest.Files.Append(RunManifest.FileName))
        {
            var path = Path.Combine(reports, name);
            var kind = name == RunManifest.FileName ? "manifest" : name == HistoryFormat.FragmentFileName ? "fragment" : name.EndsWith(".krkl") || name.EndsWith(".json") && !name.Contains("schema") && name != "service.json" ? "data" : "other";
            if (wrote.Contains(kind)) continue;
            if (kind == "data" && wrote.Contains("torn")) { var bytes = File.ReadAllBytes(path); File.WriteAllBytes(path, bytes[..(bytes.Length / 2)]); continue; }
            if (kind != "manifest" && before.TryGetValue(name, out var old) && !WasMoved(name)) File.WriteAllBytes(path, old);
            else File.Delete(path);
        }
    }

    /// <summary>The files on top as a Kronikol before this release wrote them, those under runs/ as they are.</summary>
    private static void OldTop(string reports)
    {
        var runs = Path.Combine(reports, "runs");
        var aside = reports + "-aside";
        if (Directory.Exists(runs)) Directory.Move(runs, aside);
        ProcessWorld.AsAnOlderLibraryWroteIt(reports);
        if (Directory.Exists(aside)) Directory.Move(aside, runs);
    }

    /// <summary>A process that was killed once it had moved the files of the one before: nothing of its own is there, and another report's files are.</summary>
    internal static void DiesOwn(string reports)
    {
        var manifest = RunManifest.TryRead(reports)!;
        foreach (var file in manifest.Files.Append(RunManifest.FileName)) File.Delete(Path.Combine(reports, file));
    }

    /// <summary>x(n.1;m.): an outline row x with example values n=1 and m=null.</summary>
    private static void Examples(Scenario s)
    {
        if (s.DisplayName.IndexOf('(') is not (> 0 and var at)) return;
        s.OutlineId = s.DisplayName[..at];
        s.ExampleValues = s.DisplayName[(at + 1)..^1].Split(';').Select(v => v.Split('.')).ToDictionary(v => v[0], v => v[1].Length == 0 ? null! : v[1]);
        s.DisplayName = s.OutlineId;
    }

    /// <summary>name[/test][:Feature]=R[@tries][!error], comma separated; N*name gives name1..nameN.</summary>
    private static List<Did> Rows(string text) => [.. text.Split(',', StringSplitOptions.RemoveEmptyEntries).SelectMany(one =>
    {
        one = one.Replace("<HS>", "\ud83d").Replace("<LS>", "\ude00").Replace("<NL>", "\n").Replace("<CR>", "\r").Replace("<NUL>", "\0").Replace("<SP>", " ").Replace("<Q>", "\"").Replace("<CO>", ",").Replace("<SL>", "\u2044").Replace("<LSEP>", "\u2028");
        var many = 1;
        if (one.IndexOf('*') is > 0 and var star) { many = int.Parse(one[..star]); one = one[(star + 1)..]; }
        var error = one.Contains('!') ? one[(one.IndexOf('!') + 1)..] : null;
        if (error is not null) one = one[..one.IndexOf('!')];
        var eq = one.Contains('=') ? one.IndexOf('=') : one.Length;
        var result = eq < one.Length ? one[(eq + 1)..] : "P";
        var what = one[..eq];
        var feature = what.Contains(':') ? what[(what.IndexOf(':') + 1)..] : "Orders";
        if (what.Contains(':')) what = what[..what.IndexOf(':')];
        var test = what.Contains('/') ? what[(what.IndexOf('/') + 1)..] : "1";
        var name = what.Contains('/') ? what[..what.IndexOf('/')] : what;
        int? tries = result.Contains('@') ? int.Parse(result[(result.IndexOf('@') + 1)..]) : null;
        // U: the runner gave no result, reported as passed; X: none either, and the host has such a test reported as failed (IngestRequest.ResultWhenUnknown = Failed)
        var defaulted = result[0] is 'U' or 'X';
        return Enumerable.Range(1, many).Select(n => new Did(many > 1 ? $"{name}{n:D4}" : name, result[0] == 'U' ? 'P' : result[0] == 'X' ? 'F' : result[0], Id: test == "?" ? null : (many > 1 ? $"{name}{n:D4}" : name) + test, Feature: feature, Attempt: tries, Error: error)
            { With = s => { if (defaulted) s.ResultDefaulted = true; Examples(s); } });
    })];
}
