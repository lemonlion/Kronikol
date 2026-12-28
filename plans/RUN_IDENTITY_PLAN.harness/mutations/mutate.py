# Each mutant undoes one rule of plan section 5 in the source, builds the library and the tool, and runs the facts of this release:
# at least one has to fail. The source is put back after every mutant, whatever happens.
#
#   python mutate.py <repository> <scratch folder> [2/4 | id ...]
#
# The scratch folder gets a copy of the test project's output, into which each mutant's two assemblies are copied, so the test project is
# built once. Results go to mutations.tsv beside this script: the mutant, what it does, and the facts that caught it. 2/4 is the second of
# four parts, for four worktrees at a time, each with a script of its own; together.py lays their tables together. TEST_OUTPUT names the
# test project's output where the repository does not hold it, so that such a worktree builds the library and the tool alone.
import os, re, shutil, subprocess, sys, time

repo, scratch = sys.argv[1].replace("\\", "/"), sys.argv[2].replace("\\", "/")
share = re.fullmatch(r"(\d+)/(\d+)", sys.argv[3]) if len(sys.argv) > 3 else None
only = set() if share else set(sys.argv[3:])
here = os.path.dirname(os.path.abspath(__file__))
H, Q, R, T = "src/Kronikol/History/", "src/Kronikol/Query/", "src/Kronikol/Reports/", "src/Kronikol.Tool/"

M = [
    ("M01", "a history ends at the first of the run's own lines", H + "HistoryLedger.cs",
     "var end = entries.FindIndex(e => run.EndsHistory(e.Id));", "var end = entries.FindIndex(e => run.EndsHistory(e.Id) || run.IsRecordedAs(e.Id));"),
    ("M02", "the run's other own lines are counted", H + "HistoryLedger.cs",
     "&& !lines.Repeats.Contains(ordinal) && !run.IsRecordedAs(entry.Id)", "&& !lines.Repeats.Contains(ordinal)"),
    ("M03", "only one id is the run's", H + "HistoryModel.cs",
     "id is not null && (string.Equals(id, Id, StringComparison.Ordinal) || Ids?.Contains(id, StringComparer.Ordinal) == true);", "id is not null && string.Equals(id, Id, StringComparison.Ordinal);"),
    ("M04", "a line is read in the report's place whatever its results", Q + "QueryCommand.History.cs",
     "            if (!Agree(ordered.ResultAt(i), report.ResultAt(i)))\n                return null;", "            if (false)\n                return null;"),
    ("M05", "a line of any second holds what the report does", H + "HistoryLedger.cs",
     "(!lines.Ends.TryGetValue(ordinal, out var ended) || ended.ToUnixTimeSeconds() == second)\n                    && LineAt(SuiteKey(suite), lines, ordinal, ref source) is { } run && run.At.ToUnixTimeSeconds() == second)",
     "LineAt(SuiteKey(suite), lines, ordinal, ref source) is { } run)"),
    ("M06", "the content match does not compare results", Q + "QueryCommand.History.cs",
     "            if (held.Count(r => !SaysNoVerdict(r)) > reported.Count(r => r == HistoryFormat.Unknown))\n                return false;", ""),
    ("M07", "a line under another CI run's id can be found by content", Q + "QueryCommand.History.cs",
     "if (HistoryRunBuilder.IsCiRunId(line.Id) && line.Id != report.CiId || ",
     "if ("),
    ("M08", "an older report goes by its CI id alone where that has a line", Q + "QueryCommand.History.cs", "if (recorded && run.Ids is not null && run.Ids.Any(IsLocal))", "if (recorded)"),
    ("M09", "an older report goes by its content alone where that has a line", Q + "QueryCommand.History.cs", "        if (recorded)\n            own.Add(run.Id);\n", ""),
    ("M10", "the gate does not look for its line", T + "HistoryCommand.Maintenance.cs", "        ReportHistory.FindInLedger(ledger, roster, ref run, ref shapes, ref fromFragment);\n", ""),
    ("M11", "a merge writes the id older shards agree on", R + "Merge/MergeableReportMerger.cs",
     "return newestLast.Length == 1 && reports.All(report => report.RunIds.Count == 0) ? [] : newestLast;", "return newestLast;"),
    ("M12", "a merge orders its ids by name", R + "Merge/MergeableReportMerger.cs", ".OrderBy(report => report.EndTime).ThenBy(", ".OrderBy("),
    ("M13", "a fragment is believed whatever its id", Q + "QueryCommand.History.cs", "        if (!named)\n            return false;\n", ""),
    ("M14", "a fragment is believed whatever its results", Q + "QueryCommand.History.cs",
     "            if (!Agree(run.ResultAt(i), ResultOf(index.Scenarios[i])))\n                return false;", "            if (false)\n                return false;"),
    ("M15", "a run is a first run when the newest run ended after it", H + "HistoryAnalyzer.cs", "prior.TrueForAll(r => r.At > current.At)", "prior[^1].At > current.At"),
    ("M16", "the first-run rule sits in PriorRuns, where record and import judge a partial line", H + "HistoryLedger.cs",
     "            prior.Reverse();\n            return prior;", "            if (end == entries.Count && prior.TrueForAll(r => r.At > run.At)) prior.Clear();\n            prior.Reverse();\n            return prior;"),
    ("M17", "every imported report is a run of its own", T + "HistoryCommand.Maintenance.cs",
     "known.GroupBy(r => r.Run).Select(run =>",
     "known.GroupBy(r => (r.Run, r.Path)).Select(run =>"),
    ("M18", "a merge beside its shards is one more shard", T + "HistoryCommand.Maintenance.cs",
     "if (entirely && (whole.Earlier.Count == 0 || theirs.Count == 1))",
     "if (false)"),
    ("M19", "a kept attempt is a shard as well", T + "HistoryCommand.Maintenance.cs",
     "var shards = run.Where(r => !PlaceOf(r.Path, keptFolders).Kept).Select(top =>",
     "var shards = run.Select(top =>"),
    ("M20", "a report that says its id is looked for by content", T + "HistoryCommand.Maintenance.cs", "if (args.RunId is null && run.Ids is null && held() is { } ledger)", "if (args.RunId is null && held() is { } ledger)"),
    ("M21", "attempts are compared as text", H + "HistoryRunBuilder.cs", "? attempt.CompareTo(mine)", "? string.CompareOrdinal(id, of)"),
    ("M22", "a line left twice counts twice", H + "HistoryLedger.cs", "                            suiteLines.Repeats.Add(ordinal);\n                            break;", "                            ;"),
    ("M23", "a line left half written is a record of the run", H + "HistoryLedgerWriter.cs", "&& SameSuite(suite, suiteIsNull, run.Suite) && HistoryLedgerReader.IsWhole(line))", "&& SameSuite(suite, suiteIsNull, run.Suite))"),
    ("M24", "a line left half written stands for the run", H + "HistoryLedger.cs", "if (IsWhole(first.Line))", "if (true)"),
    ("M25", "an earlier attempt is an earlier run", H + "HistoryModel.cs", " || HistoryRunBuilder.IsEarlierAttempt(id, Id));", ");"),
    ("M26", "the scanner takes an object's values for ids", Q + "ReportScanner.cs", '_path[^1] == "runIds" && _containers[^1].IsArray)', '_path[^1] == "runIds")'),
    ("M27", "the merge does not read the ids", R + "Merge/MergeableReportReader.Streaming.cs", '"environment", "runIds", ', '"environment", '),
    ("M28", "a card goes by the manifest beside the report", R + "ServiceCard.cs", "1 => RunOf(index, index.RunIds[0], index.Ended is { } end ? Instant(end) : runAt),", "1 => RunOf(index, runId, runAt),"),
    ("M29", "a card of several runs has the first one's id", R + "ServiceCard.cs", "_ => RunOf(index, null, null)", "_ => RunOf(index, index.RunIds[0], runAt)"),
    ("M30", "a merge's labs page names no run", R + "Merge/MergeableReportRenderer.cs", "RunId: report.RunIds.Count > 0 ? report.RunIds[^1] : null, ", ""),
    ("M31", "how long a scenario took is not compared", T + "HistoryCommand.Maintenance.cs",
     "Math.Abs(Ticks - other.Ticks) <= Cut && ",
     ""),
    ("M32", "a kept attempt is laid under whichever report is on top", T + "HistoryCommand.Maintenance.cs",
     "(above.Find(s => string.Equals(s.Top.Name, kept.Name, StringComparison.OrdinalIgnoreCase)) ?? above.FirstOrDefault())", "above.FirstOrDefault()"),
    ("M33", "--run-id takes the runs a folder keeps as well", T + "HistoryCommand.Maintenance.cs",
     "return folder.Where(r => !named.Exists(top => top.Run == r.Run));",
     "return folder.Where(r => false);"),
    ("M34", "runs are imported in the order of their paths", T + "HistoryCommand.Maintenance.cs", "foreach (var toImport in runs.OrderBy(r => r.At))", "foreach (var toImport in runs)"),
    ("M35", "an older fragment's Kronikol is not named on its line", Q + "QueryCommand.History.cs", "if (own.Generator is null && fragment.Generator is { Length: > 0 } wrote)", "if (own.Generator is null && fragment.Generator is { Length: > 999 } wrote)"),
    ("M36", "a merge of several runs is imported as one", T + "HistoryCommand.Maintenance.cs",
     "report.Fragment.Run.Ids is { Count: > 1 } several)",
     "report.Fragment.Run.Ids is { Count: > 99 } several)"),
    ("M37", "a refused merge exits 0", T + "HistoryCommand.Maintenance.cs", "return failed > 0 || missing ? 1 : 0;", "return failed > 0 ? 1 : 0;"),
    ("M38", "the ledger is read again for every run", T + "HistoryCommand.Maintenance.cs", "HistoryLedger? Held() => ledger ??= HistoryLedgerReader", "HistoryLedger? Held() => ledger = HistoryLedgerReader"),
    ("M39", "a run is judged by the ledger as the import found it", T + "HistoryCommand.Maintenance.cs", "                    ledger = null;\n", ""),
    ("M40", "an attempt's own clock can put it over the one on top", T + "HistoryCommand.Maintenance.cs", "Earlier.OrderBy(r => r.Fragment.Run.At).Append(Top);", "Earlier.Append(Top).OrderBy(r => r.Fragment.Run.At);"),
    ("M41", "attempts are lost with a report that is left out", T + "HistoryCommand.Maintenance.cs",
     "holder.Earlier.AddRange(shard.Earlier.Where(attempt => !holder",
     "holder.Earlier.AddRange(shard.Earlier.Where(attempt => false && !holder"),
    ("M42", "raw calls are not bridged to the window's earlier patterns", T + "HistoryCommand.Maintenance.cs", "attempt.RawCalls is null || held is null", "attempt.RawCalls is null || held is not null"),
    ("M43", "an unfinished rotation's copy is an attempt", T + "HistoryCommand.Maintenance.cs", "if (InAStagedRotation(full, file) && ", "if (false && "),
    ("M44", "record folds the kept attempts it is given as shards", T + "HistoryCommand.cs",
     "            if (tops.Count == 0)\n                tops = [",
     "            if (tops.Count == 0)\n            {\n                result.AddRange(retained.Select(f => f.Fragment));\n                continue;\n            }\n            if (tops.Count < 0)\n                tops = ["),
    ("M45", "a run writes no id", R + "ReportGenerator.cs", "        if (runIds is { Count: > 0 })\n            data[\"runIds\"] = runIds;", "        if (runIds is { Count: > 99 })\n            data[\"runIds\"] = runIds;"),
    ("M46", "a merge writes no ids", R + "Merge/MergeableReportRenderer.cs", "runIds: report.RunIds);", "runIds: null);"),
    ("M47", "a re-run's line is judged without its earlier attempt", T + "HistoryCommand.cs", "if (held.WholeAttemptBefore(run) is { } attempt && ", "if (held.WholeAttemptBefore(run) is { Id: null } attempt && "),
    ("M48", "a re-run reads itself without its earlier attempt", H + "HistoryAnalyzer.cs", "ledger.WholeAttemptBefore(current) is { } attempt && ", "ledger.WholeAttemptBefore(current) is { Id: null } attempt && "),
    ("M49", "a partial attempt says what the suite holds", H + "HistoryLedger.cs", "attempt => attempt.Partial != true", "attempt => true"),
    ("M50", "a read keeps the window alone", Q + "QueryCommand.History.cs", "window <= 0 ? 0 : window + Math.Max(1, ownLines);", "window;"),
    ("M51", "a merge cuts a duration to the tick below", R + "Merge/MergeableReportReader.cs", "TimeSpan.FromTicks((long)Math.Round(seconds * TimeSpan.TicksPerSecond))", "TimeSpan.FromSeconds(seconds)"),
    ("M52", "a report that says nothing is looked for in the ledger alone", T + "HistoryCommand.Maintenance.cs",
     "        if (args.RunId is null)\n            foreach (var report in known",
     "        if (args.RunId is { Length: > 999 })\n            foreach (var report in known"),
    ("M53", "any folder below one called runs was kept by a rotation", T + "HistoryCommand.cs",
     "|| run.All(f => IsNamedByARotation(f.Path, f.Id) || ",
     "|| run.All(f => f.Path.Length > 0 || "),
    ("M54", "one folder of a run with a rotation's name makes the others there its attempts", T + "HistoryCommand.cs",
     "|| run.All(f => IsNamedByARotation(",
     "|| run.Any(f => IsNamedByARotation("),
    ("M55", "a line an older import made is an earlier run", Q + "QueryCommand.History.cs", "return minted.Count == 0 ? run : ", "return minted.Count >= 0 ? run : "),
    ("M56", "a report that cannot be read is no failure", T + "HistoryCommand.Maintenance.cs", "if (LoadReport(file, error) is not { } index)\n            {\n                failed++;", "if (LoadReport(file, error) is not { } index)\n            {"),
    ("M57", "a merge's ids are looked for under its own suite", H + "HistoryLedger.cs",
     "[.. _lines.Keys.Select(suite => RunOf(suite, id))",
     "[.. _lines.Keys.Where(suite => suite.Length == 0).Select(suite => RunOf(suite, id))"),
    ("M58", "a run older than its window is always a first run", H + "HistoryAnalyzer.cs", "options.Window, endedBy: current.At).ToList();", "options.Window, endedBy: DateTimeOffset.MinValue).ToList();"),
    ("M59", "what a re-run's other jobs left failing is not named", H + "HistoryAnalyzer.cs", "ledger.AttemptsBefore(current).Reverse()", "ledger.AttemptsBefore(current).Take(0)"),
    ("M60", "shards are ordered by their reports' paths", T + "HistoryCommand.Maintenance.cs", "HistoryFragment.PlaceOf(Path.Combine(index.Directory, HistoryFormat.FragmentFileName))", "HistoryFragment.PlaceOf(file)"),
    ("M61", "a report whose every scenario another has is a part of it, whatever chance would give", T + "HistoryCommand.Maintenance.cs",
     "        if (says >= RanScenario.Enough)\n            return parts;",
     "        if (says >= 0)\n            return parts;"),
    ("M62", "a later attempt is an earlier run", H + "HistoryLedger.cs", "                    && !HistoryRunBuilder.IsLaterAttempt(entry.Id, run.Id)\n", ""),
    ("M63", "a duration an older merge cut is another's", T + "HistoryCommand.Maintenance.cs",
     "Math.Abs(Ticks - other.Ticks) <= Cut",
     "Ticks == other.Ticks"),
    ("M64", "a report can be a part of a run that did not run when it did", T + "HistoryCommand.Maintenance.cs",
     " && !(o.Started < whole.Started) && !(o.Ended > whole.Ended))",
     ")"),
    ("M65", "a folded run's line is read in its own order", Q + "QueryCommand.History.cs", "HistoryFold.InTheOrderOf(line, theirs, roster) is not { } ordered", "line is not { } ordered || theirs.Count != roster.Count"),
    ("M66", "what a scenario called is not compared", T + "HistoryCommand.Maintenance.cs",
     " && string.Equals(Call, other.Call, StringComparison.Ordinal);",
     ";"),
    ("M67", "a call two reports share says no more than how long the test took", T + "HistoryCommand.Maintenance.cs",
     "public double Says => Call is not null ? Enough\n            : Math.Log2(",
     "public double Says => Call is { Length: 0 } ? Enough\n            : Math.Log2("),
    ("M68", "a duration in whole milliseconds says as much as one known to the microsecond", T + "HistoryCommand.Maintenance.cs",
     "Cut ? 2 * Cut : TimeSpan.TicksPerMillisecond));",
     "Cut ? 2 * Cut : 2 * Cut));"),
    ("M69", "a duration known to the microsecond says as little as one in whole milliseconds", T + "HistoryCommand.Maintenance.cs",
     "Cut ? 2 * Cut : TimeSpan.TicksPerMillisecond));",
     "Cut ? TimeSpan.TicksPerMillisecond : TimeSpan.TicksPerMillisecond));"),
    ("M70", "that two reports began and ended together says nothing", T + "HistoryCommand.Maintenance.cs",
     "if (says < RanScenario.Enough && parts.Count > 0 && ",
     "if (says < 0 && parts.Count > 0 && "),
    ("M71", "a leg of quick tests that began and ended with another is its copy", T + "HistoryCommand.Maintenance.cs",
     "(parts.Count > 1 || IsTheSameFile(whole.Path, parts[0].Path))",
     "(parts.Count > 0 || IsTheSameFile(whole.Path, parts[0].Path))"),
    ("M72", "that several reports make up another between them says nothing", T + "HistoryCommand.Maintenance.cs",
     "(parts.Count > 1 || IsTheSameFile(whole.Path, parts[0].Path))",
     "(parts.Count > 99 || IsTheSameFile(whole.Path, parts[0].Path))"),
    ("M73", "a scenario of a merge answers two of the same id", T + "HistoryCommand.Maintenance.cs",
     "                    there.RemoveAt(at);\n",
     ""),
    ("M74", "what a report has in common with a merge it is no part of is taken from the merge", T + "HistoryCommand.Maintenance.cs",
     "                foreach (var ran in taken)\n                    left[(ran.Id, ran.Result)].Add(ran);",
     "                taken.Clear();"),
    ("M75", "an older shard beside a merge that says its run is a run of its own", T + "HistoryCommand.Maintenance.cs",
     "(its.Count == 1 ? its[0] : beside.Find(",
     "(its.Count == 1 ? its[0] : beside.Where(_ => false).ToList().Find("),
    ("M76", "an older merge of several runs is a run of its own", T + "HistoryCommand.Maintenance.cs",
     "                if (its.Count > 1)",
     "                if (its.Count > 99)"),
    ("M77", "whatever their CI variables say, two reports can be of one run", T + "HistoryCommand.Maintenance.cs",
     "one[..one.LastIndexOf(':')] == other[..other.LastIndexOf(':')]",
     "one.Length + other.Length > 0"),
    ("M78", "two attempts cannot be in one merge", T + "HistoryCommand.Maintenance.cs",
     "one[..one.LastIndexOf(':')] == other[..other.LastIndexOf(':')]",
     "one == other"),
    ("M79", "a line under the id the CI variables give is another run's", Q + "QueryCommand.History.cs",
     "(IsLocal(id) || id == run.CiId)",
     "IsLocal(id)"),
    ("M80", "a line under any CI id is never found by content", Q + "QueryCommand.History.cs",
     "if (HistoryRunBuilder.IsCiRunId(line.Id) && line.Id != report.CiId || ",
     "if (HistoryRunBuilder.IsCiRunId(line.Id) || "),
    ("M81", "an attempt below its run's report is one by its folder's name alone", T + "HistoryCommand.cs",
     "onTop[run.Key.Above].Contains((run.Key.Suite, run.Key.Id))\n                          || ",
     ""),
    ("M82", "a folder numbered 1 was kept by a rotation", T + "HistoryCommand.cs",
     "out var number) && number > 1;",
     "out var number) && number > 0;"),
    ("M83", "a local run's folder is known by a hash only its own machine gives", T + "HistoryCommand.cs",
     "MintedOffCi().IsMatch(runId) ? name[..^8] : name",
     "name"),
    ("M84", "a kept report that does not say its id is a shard of the run on top", T + "HistoryCommand.cs",
     " || !f.Known && onTop.Contains(run.Key.Above)",
     ""),
    ("M85", "the Run.json beside a kept report is not asked which run it is", T + "HistoryCommand.Maintenance.cs",
     "is { } manifest ? manifest.Run : r.Fragment.Run.Id,",
     "is { Run.Length: > 999 } manifest ? manifest.Run : r.Fragment.Run.Id,"),
    ("M86", "a given id names the oldest of the runs a folder keeps", T + "HistoryCommand.Maintenance.cs",
     "named.Add(folder.MaxBy(r => r.Fragment.Run.At)!);",
     "named.Add(folder.MinBy(r => r.Fragment.Run.At)!);"),
    ("M87", "a merge with attempts of its own is a shard", T + "HistoryCommand.Maintenance.cs",
     "OrderBy(s => s.Earlier.Count > 0).ThenByDescending(",
     "OrderBy(s => s.Earlier.Count < 0).ThenByDescending("),
    ("M88", "of a report and its copy the one that has its calls can go", T + "HistoryCommand.Maintenance.cs",
     ".ThenBy(s => s.Top.HasCalls)",
     ""),
    ("M89", "what a refused merge alone holds is not missed", T + "HistoryCommand.Maintenance.cs",
     "missing |= lost.Count > 0 || lines.Exists(",
     "missing |= lines.Exists("),
    ("M90", "an import takes the baseline for a run", T + "HistoryCommand.Maintenance.cs",
     "bool LeftOut(string file) => ReportFolders.IsAttachment(full, file) || ReportFolders.IsBaseline(full, file);",
     "bool LeftOut(string file) => ReportFolders.IsAttachment(full, file);"),
    ("M91", "a report from before stable ids fails an import", T + "HistoryCommand.Maintenance.cs",
     'and history is keyed on them.");\n                continue;',
     'and history is keyed on them.");\n                failed++;\n                continue;'),
    ("M92", "attempts are in the order they were recorded", H + "HistoryLedger.cs",
     "return [.. attempts.OrderBy(attempt => HistoryRunBuilder.AttemptOf(attempt.Id))];",
     "return attempts;"),
    ("M93", "record appends its runs in the order of their folders", T + "HistoryCommand.cs",
     "foreach (var foldedRun in folded.OrderBy(f => f.Run.At))",
     "foreach (var foldedRun in folded)"),
    ("M94", "a run recorded behind later ones is read against them", H + "HistoryAnalyzer.cs",
     "if (prior.Count > 0 && prior.TrueForAll(r => r.At > current.At))",
     "if (prior.Count > 0 && !ledger.Records(current) && prior.TrueForAll(r => r.At > current.At))"),
    ("M95", "a pull request's failures are read against its own branch", Q + "QueryCommand.History.cs",
     "new HistoryAnalysisOptions { Branch = CiMetadataDetector.PullRequestTarget(getEnv) }",
     "new HistoryAnalysisOptions()"),
    ("M96", "a line read in the report's place forgets the run's other ids", Q + "QueryCommand.History.cs",
     "run = own with { Ids = run.Ids };",
     "run = own;"),
    ("M97", "a leg below another run's report is recorded with it", T + "HistoryCommand.cs",
     "AboveRuns(f.Path) is { } above && folders.Contains(above))",
     "AboveRuns(f.Path) is { Length: 0 } above && folders.Contains(above))"),
]

# Asked first, by the file a mutant is in; every class is asked before a mutant is said to survive.
FIRST = {
    T + "HistoryCommand.Maintenance.cs": ["History.RunIdentityImportTests", "History.RunIdentityReviewTests"], T + "HistoryCommand.cs": ["Tool.HistoryCommandTests", "History.RunIdentityTests"],
    R + "ServiceCard.cs": ["History.RunIdentityFileTests", "Tool.CardCommandTests"], R + "ReportGenerator.cs": ["History.RunIdentityFileTests"],
    R + "Merge/MergeableReportMerger.cs": ["History.RunIdentityFileTests"], R + "Merge/MergeableReportReader.Streaming.cs": ["History.RunIdentityFileTests"],
    R + "Merge/MergeableReportRenderer.cs": ["History.RunIdentityFileTests"], Q + "ReportScanner.cs": ["History.RunIdentityFileTests"],
}
CLASSES = ["History.RunIdentityReviewTests", "History.RunIdentityTests", "History.RunIdentityImportTests", "History.RunIdentityFileTests", "History.RunIdentityLookupTests",
           "Tool.HistoryCommandTests", "Tool.CardCommandTests", "History.HistoryAsOfTests", "History.HistoryFoldOrderTests"]


def run(args, cwd, env=None, timeout=1500):
    return subprocess.run(args, cwd=cwd, env=env, stdout=subprocess.PIPE, stderr=subprocess.STDOUT, timeout=timeout).stdout.decode("utf-8", "replace")


source_bin = os.environ.get("TEST_OUTPUT", repo + "/tests/Kronikol.Tests/bin/Debug/net10.0").replace("\\", "/")
work = scratch + "/bin/Debug/mutants"
if not os.path.isdir(work):
    shutil.copytree(source_bin, work, ignore=shutil.ignore_patterns("Reports", "*.trx", "TestResults"))
env = dict(os.environ, KRONIKOL_HISTORY="off", KRONIKOL_KEEP_RUNS="off")


def build(project):
    out = run(["dotnet", "build", f"src/{project}/{project}.csproj", "-c", "Debug", "-f", "net10.0", "--no-restore", "--no-dependencies", "-v", "q", "-nologo", "-p:GeneratePackageOnBuild=false"], repo)
    if ": error" in out:
        return re.search(r".*: error.*", out).group(0)[:200]
    shutil.copy2(f"{repo}/src/{project}/bin/Debug/net10.0/{project}.dll", work)
    return None


def facts(classes):
    args = [work + "/Kronikol.Tests.exe"]
    for c in classes:
        args += ["-class", "Kronikol.Tests." + c]
    out = run(args + ["-noColor", "-maxThreads", "4"], work, env)
    total = re.search(r"Total: (\d+)", out)
    failed = sorted({re.sub(r"\(.*", "", m) for m in re.findall(r"Kronikol\.Tests\.(\S+?)(?:\(.*)? \[FAIL\]", out)})
    return int(total.group(1)) if total else 0, failed


results = f"{here}/mutations.tsv"
rows = {}
if os.path.exists(results):
    for line in open(results, encoding="utf-8").read().splitlines()[1:]:
        rows[line.split("\t")[0]] = line
for place, (ident, what, path, old, new) in enumerate(M):
    if only and ident not in only or share and place % int(share[2]) != int(share[1]) - 1:
        continue
    full = f"{repo}/{path}"
    text = open(full, "rb").read().decode("utf-8")
    if text.count(old) != 1:
        print(f"{ident}: NOT APPLIED, the text is there {text.count(old)} times", flush=True)
        continue
    started = time.time()
    project = path.split("/")[1]
    for other in {"Kronikol", "Kronikol.Tool"} - {project}:
        shutil.copy2(f"{source_bin}/{other}.dll", work)
    try:
        open(full, "wb").write(text.replace(old, new).encode("utf-8"))
        problem = build(path.split("/")[1])
        total, failed = (0, []) if problem else facts(FIRST.get(path, ["History.RunIdentityLookupTests", "History.RunIdentityTests"]))
        if not problem and not failed:
            total, failed = facts(CLASSES)
    finally:
        open(full, "wb").write(text.encode("utf-8"))
        os.utime(full)
    verdict = f"NOT BUILT: {problem}" if problem else "SURVIVED" if not failed else f"caught by {len(failed)}: " + ", ".join(f.split(".")[-1] for f in failed[:4])
    rows[ident] = f"{ident}\t{what}\t{total}\t{verdict}"
    print(f"{rows[ident]}\t({time.time() - started:.0f} s)", flush=True)
    open(results, "wb").write(("id\twhat it does\tfacts run\tresult\n" + "\n".join(rows[k] for k in sorted(rows)) + "\n").encode("utf-8"))
print("put back:", build("Kronikol") or build("Kronikol.Tool") or "ok", facts(CLASSES)[1] or "every fact passes", flush=True)
