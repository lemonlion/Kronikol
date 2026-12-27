"""What a content search reaches with each .ignore block, measured with real ripgrep.

usage: python matrix.py <rg-dir> <gitignores-dir> <blocks-dir> <work-dir>
                        [--only block,block] [--gitignore name] [--versions 14.1.1,16.0.0] [--modes root,sub-path]
                        [--detail] [--git] [--all-layouts]

For every .gitignore a .NET repository really has, build one tree holding every place Kronikol can write a report, the
rest of a build's output around it, and folders named bin / TestResults / .logs that git does NOT ignore. Then run
`rg --files` with no block and with each block, and compare:

  reach  the four files of the newest run of each reports folder that the search lists (wanted, out of the total)
  leak   files the search did not list without the block, lists with it, and that are not one of the four
  loss   files the search listed without the block and no longer lists with it, the run's own report files left out
         (a report nobody ignored is meant to be read through kronikol query)

--git also asks git for the list, with the block's lines as command-line patterns, and says where it differs from the
newest ripgrep: git's command-line patterns outrank every .gitignore, as .ignore does in ripgrep.
"""
import os, pathlib, shutil, subprocess, sys
from concurrent.futures import ThreadPoolExecutor

RG, GITIGNORES, BLOCKS, WORK = (pathlib.Path(a).resolve() for a in sys.argv[1:5])
DETAIL = "--detail" in sys.argv


def option(name):
    return sys.argv[sys.argv.index(name) + 1].split(",") if name in sys.argv else None


ONLY, VERSIONS, IGNORES, ONLY_MODES = option("--only"), option("--versions"), option("--gitignore"), option("--modes")

FOUR = ["Failures.md", "Failures.jsonl", "CLAUDE.md", "AGENTS.md"]
REST = ["TestRunReport.krkl", "TestRunReport.html", "TestRunReport.schema.json", "Run.json", "query.cs",
        "Specifications.md", "attachments/trace.txt"]

# Every place a run can put a reports folder, by the layout that puts it there.
LAYOUTS = {
    "root project":            "bin/Debug/net10.0/Reports",
    "tests/<P>":               "tests/X.Tests/bin/Debug/net10.0/Reports",
    "services/a/test/<P>":     "services/a/test/A.Tests/bin/Release/net10.0/Reports",
    "runtime identifier":      "tests/Rid.Tests/bin/Release/net10.0/linux-x64/Reports",
    "platform":                "tests/Plat.Tests/bin/x64/Debug/net10.0/Reports",
    "no framework folder":     "tests/NoTfm.Tests/bin/Debug/Reports",
    "own configuration":       "tests/Cfg.Tests/bin/Staging/net10.0/Reports",
    "publish":                 "tests/Pub.Tests/bin/Release/net10.0/publish/Reports",
    "folder renamed":          "tests/X.Tests/bin/Debug/net10.0/MyReports",
    ".logs under bin":         "tests/Dot.Tests/bin/Debug/net10.0/.logs/kronikol",
    "TestResults, root":       "TestResults/run-1",
    "TestResults, nested":     "services/a/test/A.Tests/TestResults/run-1",
    ".logs, root":             ".logs/kronikol",
    ".logs, nested":           "e2e/web/.logs/kronikol",
    "artifacts output":        "artifacts/bin/X.Tests/debug/Reports",
    "artifacts, nested":       "services/b/artifacts/bin/B.Tests/release_net10.0/Reports",
}
# Added when the plan was carried out, so the plan's own tables are without it: a folder a suite.
if "--all-layouts" in sys.argv:
    LAYOUTS |= {".logs, a folder down": ".logs/kronikol/orders"}

# A build's own output around them. None of it was searchable before, so none of it may be after.
OUTPUT = ["X.Tests.dll", "X.Tests.deps.json", "X.Tests.runtimeconfig.json", "appsettings.json", "xunit.abstractions.xml",
          "runtimes/linux-x64/native/lib.so", "refs/System.Runtime.dll", "cs/X.resources.dll", ".playwright/package/index.js", "wwwroot/app.js",
          "Features/Orders.feature"]
NOISE = [f"{b}/{f}" for b in ("bin/Debug/net10.0", "tests/X.Tests/bin/Debug/net10.0",
                              "services/a/test/A.Tests/bin/Release/net10.0", "tests/Cfg.Tests/bin/Staging/net10.0",
                              "tests/Plat.Tests/bin/x64/Debug/net10.0", "tests/NoTfm.Tests/bin/Debug",
                              "tests/Pub.Tests/bin/Release/net10.0/publish", "artifacts/bin/X.Tests/debug",
                              "services/b/artifacts/bin/B.Tests/release_net10.0") for f in OUTPUT]
NOISE += ["TestResults/a.trx", "TestResults/0a1b/coverage.cobertura.xml",
          "services/a/test/A.Tests/TestResults/b.trx", "services/a/test/A.Tests/TestResults/2c3d/coverage.cobertura.xml",
          "services/a/test/A.Tests/bin/Release/net10.0/TestResults/c.trx",
          ".logs/other-tool/trace.txt", "e2e/web/.logs/other-tool/trace.txt",
          "tests/X.Tests/obj/Debug/net10.0/X.cs", "artifacts/obj/X.Tests/debug/X.cs", "artifacts/publish/X/debug/readme.txt", "services/b/artifacts/publish/B/release/readme.txt",
          "services/b/artifacts/obj/B.Tests/release/B.cs"]
# An ignored bin that is not an SDK project's: an old web application's, and one tools are downloaded into.
ODD = ["legacy/Web/bin/Old.dll", "legacy/Web/bin/Old.xml", "legacy/Web/bin/roslyn/csc.exe.config", "java/api/bin/main/application.yml", "java/api/bin/test/App.class",
       "tools/bin/kubectl", "tools/bin/node/lib/node_modules/npm/index.js"]

# Folders that carry the same names and that git does not ignore: source.
SOURCE = ["infra/bin/app.ts", "infra/bin/lib/stack.ts", "rust/src/bin/tool.rs", "rust/src/bin/multi/main.rs",
          "web/cli/bin/cli.js", "src/App/Features/TestResults/GetTestResults.cs", "src/App/Program.cs"]
UNIGNORE_DIR = "!/infra/bin/\n!/rust/src/bin/\n!/web/cli/bin/\n!/src/App/Features/TestResults/\n"
UNIGNORE_CONTENT = "!/infra/bin/*\n!/rust/src/bin/*\n!/web/cli/bin/*\n!/src/App/Features/TestResults/\n"

MODES = {
    "root":        lambda root: (root, []),
    "root, abs":   lambda root: (root.parent, [str(root)]),
    "sub-path":    lambda root: (root, ["services/a/test/A.Tests"]),
    "sub, abs":    lambda root: (root, [str(root / "services/a/test/A.Tests")]),
    "cwd in sub":  lambda root: (root / "services/a/test/A.Tests", []),
}


if ONLY_MODES:
    MODES = {k: v for k, v in MODES.items() if k in ONLY_MODES}


def wanted():
    return {f"{d}/{f}" for d in LAYOUTS.values() for f in FOUR}


def kept():
    return {f"{d}/runs/r1/{f}" for d in LAYOUTS.values() for f in ("Failures.md", "Failures.jsonl")}


def heavy():
    return {f"{d}/{f}" for d in LAYOUTS.values() for f in REST} | {f"{d}/runs/r1/TestRunReport.krkl" for d in LAYOUTS.values()}


def build(name, text):
    root = WORK / name
    if root.exists():
        shutil.rmtree(root)
    root.mkdir(parents=True)
    subprocess.run(["git", "init", "-q", str(root)], check=True)
    paths = wanted() | kept() | heavy() | set(NOISE) | set(ODD) | set(SOURCE)
    for folder in {os.path.dirname(p) for p in paths}:
        (root / folder).mkdir(parents=True, exist_ok=True)
    with ThreadPoolExecutor(8) as pool:
        list(pool.map(lambda p: (root / p).write_bytes(b"needle\n"), paths))
    if name == "nested":  # one .gitignore per project folder and none that covers the source folders
        for project in ["tests", "services", "legacy", "tools", "e2e", "java"]:
            (root / project / ".gitignore").write_text(text + "\n.logs/\n")
        (root / ".gitignore").write_text("/bin/\n/TestResults/\n/.logs/\n/artifacts/\n")
    else:
        contents = "**/[Bb]in/*" in text
        (root / ".gitignore").write_text(text + "\n.logs/\n" + (UNIGNORE_CONTENT if contents else UNIGNORE_DIR))
    return root


def files(rg, root, mode, extra=()):
    cwd, args = MODES[mode](root)
    done = subprocess.run([str(rg), "--files", "--no-config", "--hidden", "-g", "!.git", *extra, *args], cwd=cwd,
                          capture_output=True, text=True, encoding="utf-8")
    listed = set()
    for line in done.stdout.splitlines():
        path = pathlib.Path(line)
        path = path if path.is_absolute() else (cwd / path)
        listed.add(os.path.relpath(path, root).replace("\\", "/"))
    return listed - {".gitignore", ".ignore"} - {f for f in listed if f.endswith("/.gitignore")}


def by_git(root, block):
    """The same list from git: nothing is committed, so every file not ignored is an untracked one."""
    rules = [l for l in block.read_text(encoding="utf-8").splitlines() if l and not l.startswith("#")] if block else []
    done = subprocess.run(["git", "-c", "core.ignoreCase=false", "-c", "core.quotePath=false", "-c", "core.excludesFile=",
                           "ls-files", "--others", "--exclude-standard", *[a for r in rules for a in ("-x", r)]],
                          cwd=root, capture_output=True, text=True, encoding="utf-8", check=True)
    return {f for f in done.stdout.splitlines() if f.split("/")[-1] not in (".gitignore", ".ignore")}


def main():
    gitignores = {p.stem: p.read_text(encoding="utf-8") for p in sorted(GITIGNORES.glob("*.gitignore"))}
    gitignores["nested"] = gitignores.get("dotnet-new", "bin/\n")
    if IGNORES:
        gitignores = {k: v for k, v in gitignores.items() if k in IGNORES}
    rgs = {p.name: next(p.rglob("rg.exe"), None) or next(p.rglob("rg")) for p in sorted(RG.iterdir())
           if p.is_dir() and (not VERSIONS or p.name in VERSIONS)}
    blocks = {p.stem: p for p in sorted(BLOCKS.glob("*.ignore")) if p.stem != "none"}
    if ONLY:
        blocks = {k: blocks[k] for k in ONLY}
    with ThreadPoolExecutor(8) as pool:
        roots = dict(zip(gitignores, pool.map(lambda i: build(*i), gitignores.items())))

    def cell(job):
        name, root = job
        rows = []
        inside = lambda mode, group: {f for f in group if not mode.startswith(("sub", "cwd")) or f.startswith("services/a/test/A.Tests/")}
        before = {(v, m): files(rg, root, m) for v, rg in rgs.items() for m in MODES}
        for block, path in blocks.items():
            shutil.copyfile(path, root / ".ignore")
            for v, rg in rgs.items():
                for m in MODES:
                    after = files(rg, root, m)
                    want = inside(m, wanted())
                    rows.append((block, name, v, m, len(after & want), len(want), after & inside(m, kept()),
                                 after - before[v, m] - want - kept(), before[v, m] - after - heavy()))
                    if "--git" in sys.argv and m == "root" and v == max(rgs):
                        same = by_git(root, path) == after and by_git(root, None) == before[v, m]
                        print(f"git gives ripgrep {v}'s list: {'yes' if same else 'NO'}  ({name}, {block}, {len(after)} files)")
        (root / ".ignore").unlink()
        return rows

    with ThreadPoolExecutor(8) as pool:
        rows = [row for part in pool.map(cell, roots.items()) for row in part]

    print(f"{'block':<14}{'.gitignore':<20}{'rg':<9}{'searched':<12}{'reach':>8}{'kept':>6}{'leak':>6}{'loss':>6}")
    seen = {}
    for block, name, v, m, got, want, old, leak, loss in rows:
        key = (block, name, m, got, want, len(old), frozenset(leak), frozenset(loss))
        seen.setdefault(key, []).append(v)
    for (block, name, m, got, want, old, leak, loss), versions in sorted(seen.items(), key=lambda i: (i[0][0], i[0][1], list(MODES).index(i[0][2]), i[1])):
        v = "all" if len(versions) == len(rgs) else "/".join(x.split(".")[0] + "." + x.split(".")[1] for x in versions)
        print(f"{block:<14}{name:<20}{v:<9}{m:<12}{got:>4}/{want:<3}{old:>6}{len(leak):>6}{len(loss):>6}")
        if DETAIL and m == "root":
            for f in sorted(leak):
                print(f"{'':16}leak  {f}")
            for f in sorted(loss):
                print(f"{'':16}loss  {f}")
    if DETAIL:
        newest = sorted(rgs)[-1]
        print("\nreach by layout, whole repository searched, newest ripgrep: files of the four listed, per .gitignore")
        print(f"{'block':<14}{'layout':<24}" + "".join(f"{g:>20}" for g in roots))
        for block, path in blocks.items():
            lists = {}
            for g, root in roots.items():
                shutil.copyfile(path, root / ".ignore")
                lists[g] = files(rgs[newest], root, "root")
                (root / ".ignore").unlink()
            for layout, d in LAYOUTS.items():
                print(f"{block:<14}{layout:<24}" + "".join(f"{sum(f'{d}/{f}' in lists[g] for f in FOUR):>20}" for g in roots))


main()
