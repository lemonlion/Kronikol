"""What each block takes out of a search in the sampled repositories that track files under a folder it names.

usage: python sample_replay.py <sample-dir> <rg.exe> <blocks-dir> <work-dir> <block,block,...>

For each such repository: its tracked paths under bin, TestResults, .logs or artifacts as empty files, with the
.gitignore files above them fetched as they are, then `rg --files` with no block and with each block. Nothing is
cloned. A file the search lists without the block and not with it is one the block hides.
"""
import collections, json, pathlib, re, shutil, subprocess, sys
from concurrent.futures import ThreadPoolExecutor

SAMPLE, RG, BLOCKS, WORK = (pathlib.Path(a).resolve() for a in sys.argv[1:5])
NAMES = sys.argv[5].split(",")
CODE = set("ts js mjs cjs rs sh bash ps1 psm1 cmd bat py rb pl cs cshtml razor fs fsx go java kt swift c cpp h sql".split())
FOLDERS = ("bin", "TestResults", ".logs", "artifacts")


def fetch(repo, path):
    done = subprocess.run(["gh", "api", f"repos/{repo}/contents/{path}", "-H", "Accept: application/vnd.github.raw"], capture_output=True)
    return done.stdout if done.returncode == 0 else b""


def listed(root):
    done = subprocess.run([str(RG), "--files", "--no-config", "--hidden", "-g", "!.git"], cwd=root, capture_output=True, text=True, encoding="utf-8")
    return {l.replace("\\", "/") for l in done.stdout.splitlines()}


def replay(item):
    repo, r = item
    root = WORK / repo.replace("/", "_")
    shutil.rmtree(root, ignore_errors=True)
    root.mkdir(parents=True)
    subprocess.run(["git", "init", "-q", str(root)], check=True)
    above = {"/".join(p.split("/")[:i]) for p in r["paths"] for i in range(len(p.split("/")))}
    for g in r["gitignores"]:
        if "/".join(g.split("/")[:-1]) in above:
            (root / g).parent.mkdir(parents=True, exist_ok=True)
            (root / g).write_bytes(fetch(repo, g))
    for p in r["paths"]:
        try:
            (root / p).parent.mkdir(parents=True, exist_ok=True)
            (root / p).write_bytes(b"x\n")
        except OSError:
            pass  # a path Windows cannot hold
    before = listed(root) & set(r["paths"])
    hidden = {}
    for name in NAMES:
        shutil.copyfile(BLOCKS / f"{name}.ignore", root / ".ignore")
        hidden[name] = before - listed(root)
    return repo, len(r["paths"]), before, hidden


repos = {}
for f in sorted(SAMPLE.glob("*.json")):
    repos.update({n: r for n, r in json.loads(f.read_text(encoding="utf-8")).items() if r})
affected = {n: r for n, r in repos.items() if r["paths"]}
with ThreadPoolExecutor(8) as pool:
    rows = list(pool.map(replay, affected.items()))


def code(files):
    return [f for f in files if f.rsplit(".", 1)[-1].lower() in CODE]


print(f"{len(repos)} repositories sampled; {len(affected)} track a file under {', '.join(FOLDERS)}")
print(f"{'block':<16}{'repositories that lose files':>30}{'files':>8}{'that lose code':>16}{'code files':>12}")
for name in NAMES:
    lose = [(repo, h[name]) for repo, _, _, h in rows if h[name]]
    print(f"{name:<16}{len(lose):>30}{sum(len(h) for _, h in lose):>8}{sum(bool(code(h)) for _, h in lose):>16}{sum(len(code(h)) for _, h in lose):>12}")
print()
for name in NAMES:
    kinds = collections.Counter(f.rsplit(".", 1)[-1].lower() if "." in f.split("/")[-1] else "(none)" for _, _, _, h in rows for f in h[name])
    print(f"{name}: what is hidden, by extension: {dict(kinds.most_common(12))}")
print()
for repo, total, before, hidden in sorted(rows, key=lambda r: r[0].lower()):
    if any(code(h) for h in hidden.values()):
        print(f"{repo}: {total} tracked there, {len(before)} searchable today; code hidden by " +
              ", ".join(f"{n} {len(code(h))}" for n, h in hidden.items()))
        for f in sorted(set().union(*[code(h) for h in hidden.values()]))[:4]:
            print(f"      {f}   [{', '.join(n for n in NAMES if f in hidden[n])}]")
