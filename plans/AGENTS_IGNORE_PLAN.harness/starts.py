"""What a search finds by the folder it is started in, with each block and with none.

usage: python starts.py <rg-dir> <gitignores-dir> <block.ignore>[,<block>...] <work-dir> [--files] [--git]

A root .ignore speaks about every file below it, wherever a search starts, while a .gitignore's `bin/` only keeps a search
from walking into bin: started inside it, a search without a block finds everything there. So each block is asked from
every folder on the way down to a report, and what it takes away there is counted as well as what it gives.

--git says whether git gives ripgrep 16.0's list for each start, asked as the facts ask it: the way down to the folder is
opened by name, as ripgrep never asks a rule about the folder it starts in or those above it.
"""
import pathlib, shutil, subprocess, sys
from concurrent.futures import ThreadPoolExecutor
sys.stdout.reconfigure(encoding="utf-8")
RG = {p.name: next(p.rglob("rg.exe")) for p in sorted(pathlib.Path(sys.argv[1]).iterdir()) if p.name in ("14.1.1", "16.0.0")}
IGNORES, BLOCKS, WORK = pathlib.Path(sys.argv[2]), [pathlib.Path(b) for b in sys.argv[3].split(",")], pathlib.Path(sys.argv[4])
P, L, A = "tests/A.Tests", "e2e/web", "artifacts/bin/B.Tests/debug"
R, K = f"{P}/bin/Debug/net10.0/Reports", f"{L}/.logs/kronikol"
RUN = ["Failures.md", "Failures.jsonl", "CLAUDE.md", "AGENTS.md", "TestRunReport.krkl", "TestRunReport.html", "Specifications.md", "Run.json",
       "attachments/server.txt", "attachments/shots/one.txt", "runs/gh_1/Failures.md", "runs/gh_1/TestRunReport.krkl", "baseline/Failures.md"]
FILES = [f"{d}/{f}" for d in (R, K, f"{A}/Reports") for f in RUN] + [f"{P}/bin/Debug/net10.0/{f}" for f in ("A.deps.json", "appsettings.json", "refs/x.xml")] + [
    f"{P}/A.cs", f"{L}/web.ts", "src/Program.cs", "infra/bin/app.ts", "artifacts/log/build.txt", f"{L}/.logs/other/x.log"]
STARTS = [".", "tests", P, f"{P}/bin", f"{P}/bin/Debug", f"{P}/bin/Debug/net10.0", R, f"{R}/attachments", f"{R}/runs/gh_1", f"{R}/runs", L, f"{L}/.logs", K, f"{K}/attachments", "artifacts", "artifacts/bin", A, f"{A}/Reports", "artifacts/log"]
FOUR = ("Failures.md", "Failures.jsonl", "CLAUDE.md", "AGENTS.md")


def kind(f):
    if "/runs/" in f: return "earlier"
    if "/baseline/" in f: return "baseline"
    if "/attachments/" in f: return "attachment"
    if any(f.startswith(d + "/") for d in (R, K, f"{A}/Reports")): return "digest" if f.rsplit("/", 1)[-1] in FOUR else "report"
    return "build" if "/bin/Debug/" in f or "artifacts/log" in f or ".logs/other" in f else "source"


def tree(name):
    root = WORK / name
    shutil.rmtree(root, ignore_errors=True)
    for f in FILES:
        (root / f).parent.mkdir(parents=True, exist_ok=True); (root / f).write_text("x")
    subprocess.run(["git", "init", "-q"], cwd=root, check=True)
    text = {"by-hand": "bin/\nobj/\nTestResults/\nartifacts/\n"}.get(name) or (IGNORES / f"{name}.gitignore").read_text("utf-8")
    (root / ".gitignore").write_text(text + "\n.logs/\n!/infra/bin/\n!/infra/bin/*\n", "utf-8", newline="\n")
    return root


def found(root, rg, start, hidden):
    out = subprocess.run([str(rg), "--files", *(["--hidden", "--glob", "!.git"] if hidden else []), start], cwd=root, capture_output=True, text=True, encoding="utf-8").stdout
    return {o.replace("\\", "/").removeprefix("./") for o in out.splitlines()} - {".gitignore", ".ignore"}


def by_git(root, block, start):
    rules = [l for l in block.read_text("utf-8").splitlines() if l and not l.startswith("#")] if block else []
    ways = [] if start == "." else ["/".join(start.split("/")[:n]) for n in range(1, start.count("/") + 2)]
    out = subprocess.run(["git", "-c", "core.ignoreCase=false", "-c", "core.quotePath=false", "-c", "core.excludesFile=", "ls-files", "--others", "--exclude-standard",
                          *[a for r in [*rules, *(f"!/{w}/" for w in ways)] for a in ("-x", r)], "--", start], cwd=root, capture_output=True, text=True, encoding="utf-8", check=True).stdout
    return set(out.splitlines()) - {".gitignore", ".ignore"}


for name in ("dotnet-new", "visualstudio", "by-hand"):
    root = tree(name)
    base = {}
    for block in [None, *BLOCKS]:
        (root / ".ignore").write_text(block.read_text("utf-8") if block else "", "utf-8", newline="\n")
        cases = [(v, s) for v in RG for s in STARTS]
        with ThreadPoolExecutor(8) as pool:
            got = dict(zip(cases, pool.map(lambda c: found(root, RG[c[0]], c[1], True), cases)))
        if "--git" in sys.argv:
            differ = [s for s in STARTS if by_git(root, block, s) != got["16.0.0", s]]
            print(f"git gives ripgrep 16.0's list from every start: {'no, not from ' + ', '.join(differ) if differ else 'yes'}  ({name}, {block.stem if block else 'no block'})")
        if block is None:
            base = got; continue
        print(f"\n### .gitignore {name}, block {block.stem} (searched with --hidden, as Claude Code's Grep is)")
        for s in STARTS:
            row = []
            for v in RG:
                lost, new = base[v, s] - got[v, s], got[v, s] - base[v, s]
                count = lambda files: ", ".join(f"{sum(kind(f) == k for f in files)} {k}" for k in ("digest", "attachment", "report", "earlier", "baseline", "build", "source") if any(kind(f) == k for f in files)) or "-"
                row.append(f"{v}: lost {count(lost)}; new {count(new)}")
            print(f"{s:<48} " + " | ".join(f"{r:<92}" for r in row))
            if "--files" in sys.argv:
                for v in RG: print("      ", v, "lost", sorted(base[v, s] - got[v, s])[:8])
