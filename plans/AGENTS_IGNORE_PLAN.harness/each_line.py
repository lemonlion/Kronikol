"""Does every line of a block do something, and does every line have to start with **/ ?

usage: python each_line.py <gitignores-dir> <block.ignore> <work-dir>

Builds matrix.py's tree once per .gitignore, asks git for the list (the same list ripgrep gives, see matrix.py --git),
then takes each line out, and puts each line back at the repository's root, one change at a time.
"""
import pathlib, runpy, subprocess, sys
from concurrent.futures import ThreadPoolExecutor

IGNORES, BLOCK, WORK = (pathlib.Path(a).resolve() for a in sys.argv[1:4])
here = pathlib.Path(__file__).parent
argv, sys.argv = sys.argv, ["matrix.py", str(WORK), str(IGNORES), str(BLOCK.parent), str(WORK), "--all-layouts"]
source = (here / "matrix.py").read_text(encoding="utf-8").rsplit("\nmain()", 1)[0]
matrix = {"__name__": "matrix", "__file__": str(here / "matrix.py")}
exec(compile(source, "matrix.py", "exec"), matrix)

gitignores = {p.stem: p.read_text(encoding="utf-8") for p in sorted(IGNORES.glob("*.gitignore"))}
gitignores["nested"] = gitignores["dotnet-new"]
with ThreadPoolExecutor(4) as pool:
    roots = dict(zip(gitignores, pool.map(lambda i: matrix["build"](*i), gitignores.items())))
rules = [l for l in BLOCK.read_text(encoding="utf-8").splitlines() if l and not l.startswith("#")]


# A search of the repository, and one of each of these folders by its name, where some of the rules matter only (starts.py).
STARTS = [None, "tests/X.Tests/bin/Debug/net10.0/Reports/attachments", "tests/X.Tests/bin/Debug/net10.0/Reports/runs",
          ".logs/kronikol/attachments", ".logs/kronikol/runs"]


def listed(rules):
    def one(root, start):
        ways = [] if start is None else ["/".join(start.split("/")[:n]) for n in range(1, start.count("/") + 2)]
        done = subprocess.run(["git", "-c", "core.ignoreCase=false", "-c", "core.quotePath=false", "-c", "core.excludesFile=",
                               "ls-files", "--others", "--exclude-standard", *[a for r in [*rules, *(f"!/{w}/" for w in ways)] for a in ("-x", r)],
                               *(["--", start] if start else [])],
                              cwd=root, capture_output=True, text=True, encoding="utf-8", check=True)
        return frozenset((start, line) for line in done.stdout.splitlines())
    return {name: frozenset().union(*(one(root, start) for start in STARTS)) for name, root in roots.items()}


whole = listed(rules)


def changed(other):
    return sum(len(whole[g] ^ other[g]) for g in roots)


with ThreadPoolExecutor(8) as pool:
    without = list(pool.map(lambda i: changed(listed(rules[:i] + rules[i + 1:])), range(len(rules))))
    rooted = list(pool.map(lambda i: changed(listed(rules[:i] + [rules[i].replace("**/", "", 1)] + rules[i + 1:])), range(len(rules))))
print(f"{'rule':<42}{'files that change without it':>30}{'and with its first **/ taken off':>36}")
for rule, a, b in zip(rules, without, rooted):
    print(f"{rule:<42}{a:>30}{b:>36}")
print("lines that do nothing:", [r for r, a in zip(rules, without) if a == 0])
