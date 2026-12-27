"""Reads what sample_repos.py wrote. usage: python sample_report.py <sample-dir> [--list]"""
import collections, json, pathlib, re, sys

repos = {}
for f in sorted(pathlib.Path(sys.argv[1]).glob("*.json")):
    for name, r in json.loads(f.read_text(encoding="utf-8")).items():
        if r:
            repos.setdefault(name, {**r, "strata": set()})["strata"].add(re.sub(r"-\d$", "", f.stem))
TEXT = {"ts", "js", "mjs", "cjs", "rs", "sh", "bash", "ps1", "psm1", "cmd", "bat", "py", "rb", "pl", "cs", "cshtml", "razor", "fs", "fsx",
        "go", "java", "kt", "swift", "c", "cpp", "h", "json", "xml", "yml", "yaml", "md", "txt", "html", "css", "sql", "config", "props", "targets", ""}
CODE = {"ts", "js", "mjs", "cjs", "rs", "sh", "bash", "ps1", "psm1", "cmd", "bat", "py", "rb", "pl", "cs", "cshtml", "razor", "fs", "fsx",
        "go", "java", "kt", "swift", "c", "cpp", "h", "sql"}
BUILD = re.compile(r"^([Dd]ebug|[Rr]elease|net\d.*|netstandard.*|netcoreapp.*|x64|x86|ARM64|AnyCPU)$")


def ext(p):
    last = p.split("/")[-1]
    return last.rsplit(".", 1)[-1].lower() if "." in last[1:] else ""


def below(p, name):
    parts = p.split("/")
    return parts[parts.index(name) + 1:]


print(f"{len(repos)} repositories, {sum(r['truncated'] for r in repos.values())} with a truncated list\n")
for name in ("bin", "TestResults", ".logs", "artifacts"):
    hits = {n: [p for p in r["paths"] if name in p.split("/")[:-1]] for n, r in repos.items()}
    hits = {n: ps for n, ps in hits.items() if ps}
    files = [p for ps in hits.values() for p in ps]
    code = {n: [p for p in ps if ext(p) in CODE] for n, ps in hits.items()}
    code = {n: ps for n, ps in code.items() if ps}
    print(f"folder named {name}: {len(hits)} repositories track {len(files)} files in one; "
          f"{len(code)} of them track code ({sum(map(len, code.values()))} files)")
    depth1 = [p for ps in code.values() for p in ps if len(below(p, name)) == 1]
    deeper = [p for ps in code.values() for p in ps if len(below(p, name)) > 1]
    shaped = [p for p in deeper if any(BUILD.match(s) for s in below(p, name)[:-1])]
    print(f"   code directly in the folder: {len(depth1)} files, {sum(any(len(below(p, name)) == 1 for p in ps) for ps in code.values())} repositories")
    print(f"   code deeper in it:           {len(deeper)} files, {sum(any(len(below(p, name)) > 1 for p in ps) for ps in code.values())} repositories"
          f" ({len(shaped)} of the files under a Debug, Release, net* or platform folder)")
    print("   by stratum:", dict(collections.Counter(s for n in code for s in repos[n]["strata"])), "\n")
    if "--list" in sys.argv:
        for n, ps in sorted(code.items(), key=lambda i: -len(i[1]))[:45]:
            d1 = sum(len(below(p, name)) == 1 for p in ps)
            print(f"      {n:<48}{len(ps):>6} code files, {d1:>5} directly   e.g. {ps[0][:90]}")
        print()
