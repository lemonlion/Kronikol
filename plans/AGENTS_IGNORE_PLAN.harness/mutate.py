"""Breaks 5.35.3 one way at a time and asks the facts whether they notice.

usage: python mutate.py <checkout> <results.tsv> [--rules | --code] [--only id,id]

The checkout's core test project has to be built (Debug). --rules breaks the .ignore block's own lines: the tool is built once,
in a copy of the source that reads the block from a file, and the facts run once a line. --code breaks the product code, one
build a mutation, of the project it is in; its facts run in a copy of the tests' output while the next one builds. The sources
are put back at the end, whatever happens.
"""
import pathlib, shutil, subprocess, sys, tempfile, os
from concurrent.futures import ThreadPoolExecutor

ROOT, RESULTS = pathlib.Path(sys.argv[1]).resolve(), pathlib.Path(sys.argv[2])
ONLY = sys.argv[sys.argv.index("--only") + 1].split(",") if "--only" in sys.argv else None
BIN = ROOT / "tests/Kronikol.Tests/bin/Debug/net10.0"
TOOL, SWEEP, QUERY, REFUSALS, MERGE, HISTORY, INGEST, GATE, KEPT = (ROOT / f for f in (
    "src/Kronikol.Tool/InitAgentsCommand.cs", "src/Kronikol/Reports/FolderSweep.cs", "src/Kronikol/Query/QueryCommand.cs", "src/Kronikol/Query/RefusalKinds.cs",
    "src/Kronikol.Tool/MergeCommand.cs", "src/Kronikol.Tool/HistoryCommand.cs", "src/Kronikol.Tool/IngestCommand.cs",
    "src/Kronikol.Tool/HistoryCommand.Maintenance.cs", "src/Kronikol/Query/RetainedRunResolver.cs"))
IGNORE, LOOKUP, INIT = "InitAgentsIgnoreTests", "FolderLookupTests", "InitAgentsCommandTests"

# id, file, what is there, what replaces it, the class of facts that should notice
CODE = [
    ("N1 block below the own rules", TOOL, "IgnoreBegin, IgnoreEnd, above: true)", "IgnoreBegin, IgnoreEnd)", IGNORE),
    ("N2 Environment.NewLine at the end", TOOL, 'IgnoreBegin, IgnoreEnd) + "\\n";', 'IgnoreBegin, IgnoreEnd) + Environment.NewLine;', IGNORE),
    ("N3 no newline added above own rules", TOOL, "            if (!merged.EndsWith(newLine, StringComparison.Ordinal))\n                merged += newLine;\n", "", IGNORE),
    ("N4 LF block above CRLF rules", TOOL, "merged = text.ReplaceLineEndings(newLine) + newLine + existing;", "merged = text + newLine + existing;", IGNORE),
    ("N5 above even with a block there", TOOL, "&& Kronikol.Reports.AgentInstructionsBlock.FindRegion(existing, begin, end).Count == 0)", ")", IGNORE),
    ("N6 help without .ignore", TOOL, ('w.WriteLine("  .ignore, so that ripgrep and', "# kronikol:end in .ignore, is replaced"), ('w.WriteLine("  a file, so that ripgrep and', "# kronikol:end in that file, is replaced"), INIT),
    ("N7 closing line without .ignore", TOOL, "CLAUDE.md, AGENTS.md and .ignore is left alone.", "CLAUDE.md and AGENTS.md is left alone.", INIT),
    ("N8 a rule that hides the reports unsaid", TOOL, "RulesThatHideTheReports(Encoding.UTF8.GetString(merged))", 'RulesThatHideTheReports("")', INIT),
    ("N9 the whole file asked for such a rule", TOOL, "ignore[Math.Max(end, 0)..]", "ignore", INIT),
    ("S1 links with the folders", SWEEP, "links.Enqueue(new Folder(shown, end, Linked: true));", "folders.Enqueue(new Folder(shown, end, Linked: true));", LOOKUP),
    ("S2 a link back up is followed", SWEEP, "else if (paths.Of(target) is var end && !Holds(end, top))", "else if (paths.Of(target) is var end)", LOOKUP),
    ("S3 links not followed", SWEEP, "links.Enqueue(new Folder(shown, end, Linked: true));", "{ }", LOOKUP),
    ("S4 every folder taken for no link", SWEEP, "else if (!isLink || RealPaths.LinkTarget(real) is not { } target)", "else if (!isLink || RealPaths.LinkTarget(real) is not { } target || true)", LOOKUP),
    ("S5 a link to nothing is refused", SWEEP, "            catch (DirectoryNotFoundException)\n            {\n                continue; // A link to nothing, or a folder gone since its parent was listed: a build can be running.\n            }\n", "", LOOKUP),
    ("S6 the case of a name", SWEEP, "MatchesSimpleExpression(pattern, entry.FileName, IgnoreCase)", "MatchesSimpleExpression(pattern, entry.FileName, !IgnoreCase)", LOOKUP),
    ("S7 unlisted folders skipped in silence", SWEEP, "                unlisted(folder.Shown, exception);\n", "", LOOKUP),
    ("S8 unlisted folders skipped for all", SWEEP, "                if (unlisted is null)\n                    throw;\n", "                if (unlisted is null)\n                    continue;\n", LOOKUP),
    ("S9 a folder left out can refuse", SWEEP, "                if (isLeftOut)\n                    continue;\n", "", LOOKUP),
    ("S10 what was left out counts as read", SWEEP, "(isLeftOut ? readAndLeftOut : read).Add(folder.Real);", "read.Add(folder.Real);", LOOKUP),
    ("S11 the folder given not resolved", SWEEP, "paths.Of(Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)))", "Path.TrimEndingDirectorySeparator(Path.GetFullPath(root))", LOOKUP),
    ("S12 a link resolved one step", SWEEP, "else if (paths.Of(target) is var end", "else if (target is var end", LOOKUP),
    ("S13 paths as Windows tidies them", SWEEP, "new FileSystemEnumerable<Entry>(Exact(folder),", "new FileSystemEnumerable<Entry>(folder,", LOOKUP),
    ("Q1 the report found is not named", QUERY, '            Remark(error, $"Reading {found.Report}, the only report under {path}");\n', "            { }\n", LOOKUP),
    ("Q2 first folder as listed", QUERY, "folders.Order(StringComparer.Ordinal).FirstOrDefault()", "folders.OrderDescending(StringComparer.Ordinal).FirstOrDefault()", LOOKUP),
    ("Q3 one more folder miscounted", QUERY, "and {folders.Count - 1} more folders", "and {folders.Count} more folders", LOOKUP),
    ("Q4 a full stop after the folder", QUERY, 'under {path}");\n                return default;\n            case 1:', 'under {path}.");\n                return default;\n            case 1:', LOOKUP),
    ("Q5 a remark taken for the error", REFUSALS, "&& _remarks?.Contains(line) is not true", "", LOOKUP),
    ("Q6 a kept run is not named", KEPT, '                QueryCommand.Remark(error, $"Reading {report}");\n', "                { }\n", LOOKUP),
    ("Q7 nor what was not seen on the way to it", KEPT, "                QueryCommand.Remark(error, unlisted);\n", "                { }\n", LOOKUP),
    ("G1 merge goes on without a folder", MERGE, "FolderSweep.Files(input, leftOut: f => ReportFolders.IsReserved(input, f))", "FolderSweep.Files(input, leftOut: f => ReportFolders.IsReserved(input, f), unlisted: (_, _) => { })", LOOKUP),
    ("G2 merge throws", MERGE, "catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)\n        {\n            // A folder that", "catch (Exception exception) when (exception is FormatException)\n        {\n            // A folder that", LOOKUP),
    ("G3 ingest and export go on", INGEST, "FolderSweep.Files(input, pattern)", "FolderSweep.Files(input, pattern, unlisted: (_, _) => { })", LOOKUP),
    ("G4 history record ends well", HISTORY, "        unreadable += unlisted;\n", "", LOOKUP),
    ("G5 history record throws", HISTORY, "HistoryFormat.FragmentFileName, LeftOut, Skipped)", "HistoryFormat.FragmentFileName, LeftOut)", LOOKUP),
    ("G6 the gate passes a folder over", GATE, " || looked.Unlisted is not null", "", LOOKUP),
    ("G7 the gate does not say what it read", GATE, '            error.WriteLine($"Reading {looked.Report}, the only report under {args.Inputs[0]}");\n', "            { }\n", LOOKUP),
    ("G8 merge writes through a link", MERGE, "if (!read.Contains(Real(destination)))", "if (!read.Contains(destination))", LOOKUP),
    ("G9 merge forgets a link into runs/", MERGE, "FolderSweep.Files(input, leftOut: f => ReportFolders.IsReserved(input, f))", "FolderSweep.Files(input)", LOOKUP),
]


def run_facts(names, block=None, seconds=600, tests=BIN):
    # The first two as tests/Kronikol.Tests/test.runsettings sets them, which only dotnet test reads.
    env = {**os.environ, "KRONIKOL_HISTORY": "off", "KRONIKOL_KEEP_RUNS": "off", **({"KRONIKOL_MUTANT_BLOCK": str(block)} if block else {})}
    try:
        # KRONIKOL_MUTATE_AS: a command to run the facts through, for a container's root, which may list every folder
        # ("setpriv --reuid=1654 --regid=1654 --clear-groups").
        done = subprocess.run([*os.environ.get("KRONIKOL_MUTATE_AS", "").split(), "dotnet", str(tests / "Kronikol.Tests.dll"), *[a for n in names for a in ("-class", f"Kronikol.Tests.Tool.{n}")], "-noColor"],
                              capture_output=True, text=True, encoding="utf-8", errors="replace", env=env, timeout=seconds, stdin=subprocess.DEVNULL)
    except subprocess.TimeoutExpired:
        return ["(hung)"]
    failed = sorted({line.split("[FAIL]")[0].strip().rsplit("Tests.", 1)[-1] for line in done.stdout.splitlines() if "[FAIL]" in line})
    return failed or ([] if done.returncode == 0 and "Failed: 0" in done.stdout else [f"(no result, exit {done.returncode})"])


def build(path=TOOL):
    """Builds the project a file is in, alone, and returns the assembly made, or what went wrong."""
    name = "Kronikol.Tool" if "Kronikol.Tool" in path.parts else "Kronikol"
    done = subprocess.run(["dotnet", "build", str(ROOT / f"src/{name}/{name}.csproj"), "-c", "Debug", "-f", "net10.0", "-v", "q", "--nologo", "--no-restore",
                           "-p:GeneratePackageOnBuild=false", "-p:BuildProjectReferences=false"],
                          capture_output=True, text=True, encoding="utf-8", errors="replace", stdin=subprocess.DEVNULL)
    if done.returncode:
        return None, next((l for l in done.stdout.splitlines() if " error " in l), "build failed")[:200]
    return ROOT / f"src/{name}/bin/Debug/net10.0/{name}.dll", None


def record(row):
    with RESULTS.open("a", encoding="utf-8", newline="\n") as out:
        out.write("\t".join(row) + "\n")
    print(" | ".join(row)[:230], flush=True)


def broken(path, old, new, then):
    """Changes the source, builds it, hands the assembly on, and puts the source back."""
    original = path.read_bytes()
    text = original.decode("utf-8")
    for was, becomes in zip([old] if isinstance(old, str) else old, [new] if isinstance(new, str) else new):
        if text.count(was) != 1:
            return [f"(found {text.count(was)} times)"]
        text = text.replace(was, becomes)
    try:
        path.write_bytes(text.encode("utf-8"))
        made, error = build(path)
        return [f"(does not build: {error})"] if error else then(made)
    finally:
        path.write_bytes(original)


def copy_of_the_tests(name, made):
    """The tests' output with one assembly changed, as deep as the original, since the tests find the repository from it."""
    folder = BIN.parent.parent / name / "net10.0"
    shutil.rmtree(folder.parent, ignore_errors=True)
    shutil.copytree(BIN, folder)
    shutil.copyfile(made, folder / made.name)
    return folder


def rules():
    source = TOOL.read_text(encoding="utf-8")
    start = source.index('IgnoreBody = """\n') + len('IgnoreBody = """\n')
    body = [line[8:] for line in source[start:source.index('        """;', start)].splitlines()]
    at = [i for i, line in enumerate(body) if not line.startswith("#")]
    variants = [(f"without {body[i]}", body[:i] + body[i + 1:]) for i in at]
    # One that shows and one that hides: Every_rule_holds_at_any_depth reads each rule's first characters, and each_line.py has
    # what every one of them changes.
    variants += [(f"at the root only {body[i]}", body[:i] + [body[i].replace("**/", "", 1)] + body[i + 1:]) for i in at if body[i] in ("**/bin/*/**", "!**/bin/**/Failures.md")]
    variants += [(f"{old} for {new}", [new if line == old else line for line in body]) for old, new in (
        ("**/bin/*/**", "**/bin/**"), ("**/artifacts/*/", "**/artifacts/*/**"), ("**/bin/**/attachments/", "**/bin/**/attachments/**"),
        ("**/bin/**/runs/", "**/bin/**/runs/**"), ("**/.logs/**/attachments/", "**/.logs/**/attachments/**"), ("**/.logs/**/runs/", "**/.logs/**/runs/**"))]

    def all_of_them(made):
        tests = copy_of_the_tests("MutantRules", made)
        with tempfile.TemporaryDirectory() as folder, ThreadPoolExecutor(3) as pool:
            def one(numbered):
                number, (name, lines) = numbered
                block = pathlib.Path(folder) / f"{number}.txt"
                block.write_text("\n".join(lines), encoding="utf-8", newline="\n")
                return name, run_facts([IGNORE], block, tests=tests)
            whole = one((-1, ("the block as it is", body)))
            record(["-", whole[0], "nothing fails" if not whole[1] else "; ".join(whole[1])])
            for name, failed in pool.map(one, enumerate(variants)):
                record(["caught" if failed else "SURVIVED", name, "; ".join(failed)])
        shutil.rmtree(tests.parent, ignore_errors=True)
        return []

    declared = 'private const string IgnoreBody = """\n'
    # The body stays as the fallback, so nothing else about the file changes.
    problem = broken(TOOL, declared, 'private static string IgnoreBody => Environment.GetEnvironmentVariable("KRONIKOL_MUTANT_BLOCK") is { } file ? File.ReadAllText(file) : AsWritten;\n    private const string AsWritten = """\n', all_of_them)
    if problem:
        record(["ERROR", "the block read from a file", "; ".join(problem)])


def code():
    def judge(name, facts, tests):
        failed = run_facts([facts], tests=tests)
        shutil.rmtree(tests.parent, ignore_errors=True)
        record(["ERROR" if failed and failed[0].startswith("(no result") else "caught" if failed else "SURVIVED", name, "; ".join(failed)])

    with ThreadPoolExecutor(2) as pool:
        for name, path, old, new, facts in CODE:
            if ONLY and name.split()[0] not in ONLY:
                continue
            problem = broken(path, old, new, lambda made: pool.submit(judge, name, facts, copy_of_the_tests("Mutant" + name.split()[0], made)) and None)
            if problem:
                record(["ERROR", name, "; ".join(problem)])


try:
    if "--code" not in sys.argv:
        rules()
    if "--rules" not in sys.argv:
        code()
finally:
    print("the sources are as they were; built from them:", ", ".join(error or made.name for made, error in (build(SWEEP), build(TOOL))))
