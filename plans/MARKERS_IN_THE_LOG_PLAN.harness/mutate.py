"""One fault at a time in a copy of the prototype, and which facts fail: python mutate.py <empty folder> <results file>
Every fault is compiled in at once behind a switch, so there is one build and each run takes seconds; three run side by side.
python mutate.py <empty folder> <results file> --as <commit> runs the facts once on that commit's src/Kronikol: the red run.
The copy holds src/Kronikol, the linked test files and facts/, so the checkout itself is never touched."""
import concurrent.futures, os, pathlib, re, shutil, subprocess, sys
sys.stdout.reconfigure(encoding="utf-8", newline="\n", line_buffering=True)
here = pathlib.Path(__file__).resolve().parent; repo = here.parents[1]
work, results = pathlib.Path(sys.argv[1]).resolve(), pathlib.Path(sys.argv[2]).resolve()
commit = sys.argv[4] if len(sys.argv) > 4 and sys.argv[3] == "--as" else None
facts = work/"plans/h/facts"
K = work/"src/Kronikol"

# (what the fault is, file, the code, the code with the fault behind ON, on how many lines)
FAULTS = [
 # the page and the console
 ("the page counts services over the whole log", "Reports/DiagnosticReportGenerator.cs", "var byService = entries.GroupBy(", "var byService = (ON ? logs : entries).GroupBy(", 1),
 ("the page counts tests over the whole log", "Reports/DiagnosticReportGenerator.cs", "var byTest = entries.GroupBy(", "var byTest = (ON ? logs : entries).GroupBy(", 1),
 ("the page's total is the whole log's", "Reports/DiagnosticReportGenerator.cs", "{entries.Length} total log entries", "{(ON ? logs.Length : entries.Length)} total log entries", 1),
 ("the page's unknown breakdown is over the whole log", "Reports/DiagnosticReportGenerator.cs", "var unknownLogs = entries.Where(", "var unknownLogs = (ON ? logs : entries).Where(", 1),
 ("the page names an orphan of markers by its id, twice", "Reports/DiagnosticReportGenerator.cs", 'name is null ? $"{IdOrNone(id)} (diagram markers only)"', 'name is null ? (ON ? $"{id} ({id})" : $"{IdOrNone(id)} (diagram markers only)")', 1),
 ("an orphan with no name has a blank", "Reports/DiagnosticReportGenerator.cs", '(string.IsNullOrWhiteSpace(name) ? "?" : name)', '(!ON && string.IsNullOrWhiteSpace(name) ? "?" : name)', 1),
 ("the page does not say what it left out", "Reports/DiagnosticReportGenerator.cs", "if (summary.MarkerCount > 0)", "if (!ON && summary.MarkerCount > 0)", 1),
 ("the console's total is the whole log's", "Reports/ReportDiagnostics.cs", "{summary.Entries.Length} log entries", "{(ON ? logs.Length : summary.Entries.Length)} log entries", 1),
 ("the console does not say what it left out", "Reports/ReportDiagnostics.cs", "(summary.MarkerCount > 0 ?", "(!ON && summary.MarkerCount > 0 ?", 1),
 ("markers alone do not say that no test reached the report", "Reports/ReportDiagnostics.cs", "features.Length == 0 && logs.Length > 0", "features.Length == 0 && (ON ? summary.Entries.Length : logs.Length) > 0", 1),
 # the reading they share
 ("a click is an unanswered request", "Reports/LogSummary.cs", " && !l.IsUserAction", " && (ON || !l.IsUserAction)", 1),
 ("a marker is an unanswered request", "Reports/LogSummary.cs", "Unpaired = entries.Where(", "Unpaired = (ON ? logs : entries).Where(", 1),
 ("an id that only markers carry is no orphan", "Reports/LogSummary.cs", "Orphans = logs.Select(", "Orphans = (ON ? entries : logs).Select(", 1),
 ("the unknown id is an orphan", "Reports/OrphanedCalls.cs", "testId != TestIdentityScope.UnknownTestId &&", "(ON || testId != TestIdentityScope.UnknownTestId) &&", 1),
 ("an empty id is told of by neither", "Reports/LogSummary.cs", ".Where(id => OrphanedCalls.NamesNoScenario(id, scenarioIds))", ".Where(id => !(ON && id.Length == 0) && OrphanedCalls.NamesNoScenario(id, scenarioIds))", 1),
 ("an empty id is an empty cell", "Reports/DiagnosticReportGenerator.cs", 'string.IsNullOrEmpty(testId) ? "no test id"', '!ON && string.IsNullOrEmpty(testId) ? "no test id"', 1),
 ("a run's diagnostics leave its calls with an empty id out", "Reports/OrphanedCalls.cs", "!(ofAnIngest && l.ReadFromRecord && string.IsNullOrEmpty", "!((ON || ofAnIngest && l.ReadFromRecord) && string.IsNullOrEmpty", 1),
 ("an ingest leaves the process's own such calls out with its capture's", "Reports/OrphanedCalls.cs", "ofAnIngest && l.ReadFromRecord)", "ofAnIngest && (ON || l.ReadFromRecord))", 1), # as the fault before it left the line
 ("an ingest tells of its records with no id twice", "Reports/ReportGenerator.cs", "ofAnIngest: attachmentContext is not null", "ofAnIngest: !ON && attachmentContext is not null", 1),
 ("a bar's two records are two markers", "Reports/LogSummary.cs", "if (marker.IsOverrideEnd && open > 0)", "if (!ON && marker.IsOverrideEnd && open > 0)", 1),
 ("an override that was only closed is no marker", "Reports/LogSummary.cs", "marker.IsOverrideEnd && open > 0)", "marker.IsOverrideEnd && (ON || open > 0))", 1),
 ("an orphan's name is its first call's, if that has none", "Reports/LogSummary.cs", "|| string.IsNullOrWhiteSpace(name))", "|| (!ON && string.IsNullOrWhiteSpace(name)))", 1),
 ("a scenario with only markers has entries", "Reports/LogSummary.cs", "foreach (var entry in entries)", "foreach (var entry in ON ? logs : entries)", 1),
 # the readers beside them
 ("the ingest counts the markers it drew", "Ingestion/IngestPipeline.cs", "new IngestResult(interactionCount, scenarioCount,", "new IngestResult(ON ? logs.Count : interactionCount, scenarioCount,", 1),
 ("the ingest counts the calls alone, which adds up to no file", "Ingestion/IngestPipeline.cs", "var interactionCount = records.Count;", "var interactionCount = records.Count(r => !(ON && r.IsMarker));", 1),
 ("a bar names a diagram's test", "PlantUml/PlantUmlCreator.cs", "testTraces.FirstOrDefault(t => !t.IsDiagramMarker)", "testTraces.FirstOrDefault(t => ON ? !t.IsActionStart : !t.IsDiagramMarker)", 1),
 # the two readers the plan had not found
 ("a marker makes up for a lost request to the root", "Reports/RecordedCalls.cs", "l is { Type: RequestResponseType.Request, IsDiagramMarker: false, IsUserAction: false, Uri: not null, Timestamp: not null }", "l is { Type: RequestResponseType.Request, IsUserAction: false, Uri: not null, Timestamp: not null } && (ON || !l.IsDiagramMarker)", 1),
 ("a click makes up for a lost request to the page it was on", "Reports/RecordedCalls.cs", "IsUserAction: false, Uri: not null, Timestamp: not null } &&", "Uri: not null, Timestamp: not null } && (ON || !l.IsUserAction) &&", 1), # as the fault before it left the line
 ("a label at the service's own root is no record of a lost request", "Reports/RecordedCalls.cs", 'if (path == "/" && ', 'if (!ON && path == "/" && ', 1),
 ("a bar names a scenario the synthesizer makes", "Ingestion/FeatureSynthesizer.cs", "if (log.IsDiagramMarker)", "if (!ON && log.IsDiagramMarker)", 1),
 ("a name that only markers carry is lost", "Ingestion/FeatureSynthesizer.cs", "acc.Name ?? acc.MarkerName ?? testId", "acc.Name ?? (ON ? null : acc.MarkerName) ?? testId", 1),
 # a reader elsewhere takes a marker for a call: is the comparison of a run with and without its markers enough to see it?
 ("ELSEWHERE the component diagram draws markers", "ComponentDiagram/ComponentDiagramGenerator.cs", "!log.IsDiagramMarker &&", "(ON || !log.IsDiagramMarker) &&", 1),
 ("ELSEWHERE the data file lists markers as calls, as before 3.0.45", "Reports/ReportGenerator.cs", "trackedLogs?.Where(l => !l.IsDiagramMarker).ToLookup(", "trackedLogs?.Where(l => ON || !l.IsDiagramMarker).ToLookup(", 2),
 ("ELSEWHERE the failures digest lists markers as calls", "Reports/FailuresDigestGenerator.cs", "if (log.IsDiagramMarker)", "if (!ON && log.IsDiagramMarker)", 1),
 ("ELSEWHERE the history line's calls hold markers", "History/InteractionShape.cs", "log.TrackingIgnore || log.IsDiagramMarker", "log.TrackingIgnore || (!ON && log.IsDiagramMarker)", 3),
 ("ELSEWHERE a scenario with markers alone has calls on the page", "Reports/ReportGenerator.cs", "l is { TrackingIgnore: false, IsDiagramMarker: false })", "l is { TrackingIgnore: false } && (ON || !l.IsDiagramMarker))", 1),
 ("ELSEWHERE a marker of nobody's is a background call on the page", "Reports/BackgroundAttribution.cs", "l is not null && !l.IsDiagramMarker && l.TestId == TestIdentityScope.UnknownTestId", "l is not null && (ON || !l.IsDiagramMarker) && l.TestId == TestIdentityScope.UnknownTestId", 1),
 ("ELSEWHERE a flame chart has a line for each marker, as before 3.31.4", "InternalFlow/InternalFlowSegmentBuilder.cs", "l.Timestamp.HasValue && !l.IsDiagramMarker)", "l.Timestamp.HasValue && (ON || !l.IsDiagramMarker))", 1),
 ("ELSEWHERE a marker is a call to a party with no name", "Parties/PartiesReport.cs", "&& !l.IsDiagramMarker)", "&& (ON || !l.IsDiagramMarker))", 1),
]

def prepare():
    skip = shutil.ignore_patterns("bin", "obj")
    work.mkdir(parents=True, exist_ok=True)
    for f in ("Directory.Build.props", "global.json", "LICENSE", "nuget-readme.md", "icon.png"): shutil.copy(repo/f, work/f)
    if commit: subprocess.run(f'git -C "{repo.as_posix()}" archive {commit} src/Kronikol | tar -x -C "{work.as_posix()}"', shell=True, check=True)
    else: shutil.copytree(repo/"src/Kronikol", K, ignore=skip, dirs_exist_ok=True)
    for f in re.findall(r'Include="\.\.\\\.\.\\\.\.\\(tests[^"]+)"', (here/"facts/facts.csproj").read_text(encoding="utf-8")):
        to = work/f.replace("\\", "/"); to.parent.mkdir(parents=True, exist_ok=True); shutil.copy(repo/f.replace("\\", "/"), to)
        # an older source has no such parameter, and behaves as with neither
        if commit and f.endswith("OrphanedCallsTests.cs"): to.write_text(re.sub(r", ofAnIngest: (true|false)", "", to.read_text(encoding="utf-8")), encoding="utf-8", newline="\n")
    shutil.copytree(here/"facts", facts, ignore=skip, dirs_exist_ok=True)

def build():
    b = subprocess.run(["dotnet", "build", "facts.csproj", "-c", "Debug", "-v", "q", "-clp:ErrorsOnly", "-m:3"], cwd=facts, capture_output=True, text=True, encoding="utf-8", errors="replace")
    if b.returncode: sys.exit("DOES NOT BUILD\n" + "\n".join(sorted(set(re.findall(r"\S+\.cs\(\d+,\d+\): error [^\[]+", b.stdout)))))

def run(fault):
    env = dict(os.environ, KRONIKOL_HISTORY="off", KRONIKOL_KEEP_RUNS="off", KRONIKOL_FAULT=str(fault))
    t = subprocess.run([str(facts/"bin/Debug/net10.0/Kronikol.Tests.exe"), "-noColor", "-maxThreads", "2"], cwd=facts, capture_output=True, text=True, encoding="utf-8", errors="replace", env=env)
    total = re.search(r"Total: (\d+), Errors: (\d+), Failed: (\d+)", t.stdout)
    if not total: return "NO SUMMARY " + t.stdout[-300:], []
    failed = sorted(set(f.split(".")[-1] for f in re.findall(r"^\s+(\S+?)(?:\(.*\))? \[FAIL\]", t.stdout, re.M)))
    files = re.findall(r"^\s*([\w.-]+): at \d+, with", t.stdout, re.M)
    return f"{total.group(3)} of {total.group(1)} failed", failed + ([f"(the comparison names {', '.join(files)})"] if files else [])

prepare()
if commit:
    build(); said, failed = run(0)
    text = f"The facts on {commit}'s src/Kronikol: {said}" + "".join(f"\n    {f}" for f in failed)
else:
    (K/"Fault.cs").write_text('namespace Kronikol;\ninternal static class Fault { private static readonly string? One = System.Environment.GetEnvironmentVariable("KRONIKOL_FAULT"); public static bool On(string n) => One == n; }\n', encoding="utf-8")
    for n, (name, file, old, new, lines) in enumerate(FAULTS, 1):
        path = K/file; text = path.read_bytes().decode("utf-8")
        if text.count(old) != lines: sys.exit(f"{name}: {file} holds the code {text.count(old)} times, not {lines}")
        path.write_bytes(text.replace(old, re.sub(r"\bON\b", f'global::Kronikol.Fault.On("{n}")', new)).encode("utf-8"))
    build()
    with concurrent.futures.ThreadPoolExecutor(3) as pool: runs = list(pool.map(run, range(len(FAULTS) + 1)))
    text = f"With no fault: {runs[0][0]}\n"
    for (name, *_), (said, failed) in zip(FAULTS, runs[1:]):
        text += f"\n{'caught  ' if failed else 'SURVIVED'}  {name}: {said}" + "".join(f"\n              {f}" for f in failed)
    text += f"\n\n{sum(1 for r in runs[1:] if r[1])} of {len(FAULTS)} caught."
print(text); results.write_text(text + "\n", encoding="utf-8", newline="\n")
