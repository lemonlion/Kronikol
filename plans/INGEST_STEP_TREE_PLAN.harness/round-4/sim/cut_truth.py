"""Cuts fixtures with a known truth out of graded runs of sim.py: the tests a build got wrong, with the fields ingest reads alone, and what is true of each.

    python -I cut_truth.py <fixture root> <run folder>:<seed>:<set>:<label that got them wrong>:<label that got them right>:<how many> ...

Writes <fixture root>/<set>/{tests.ndjson,captures/interactions.ndjson,truth.txt}. A line of truth.txt is "test | row or /call | the step it ran in, then
those around that one", "-" for a row at the top level."""
import json, pathlib, re, sys
HERE = pathlib.Path(__file__).resolve().parent
sys.stdout.reconfigure(encoding="utf-8")
root = pathlib.Path(sys.argv[1])
source = (HERE / "sim.py").read_text(encoding="utf-8")
source = source[:source.index("def jobs(l):")].replace("from inrun import each, text, TOOLS", "")
ROW = re.compile(r"^\s*(?:[^\s\w]\s*)?(b?\d+(?:\.\d+)*)\s+(N\d+)\b")
KEEP_STEP = ("event", "testId", "testName", "feature", "text", "level", "timestamp", "durationMs", "status")
KEEP_CALL = ("testId", "type", "method", "uri", "serviceName", "callerName", "requestResponseId", "timestamp", "statusCode")


def truth_of(seed, name, tests):
    """sim.py up to its first job, so the truth comes from the generator itself; its files go to a scratch folder."""
    import tempfile
    with tempfile.TemporaryDirectory() as scratch:
        g = {"__file__": str(HERE / "sim.py"), "__name__": "sim"}
        argv, sys.argv = sys.argv, ["sim.py", scratch, str(tests), str(seed), "x", name]
        try:
            exec(compile(source, "sim.py", "exec"), g)
        finally:
            sys.argv = argv
        return g["truth"][name], g["STEPS"][name]


def read(folder, label, k):
    """A build's rows (name to parent's name) and the row each call reads, for the k-th test."""
    st = (folder / label / f"s{k}.txt").read_text(encoding="utf-8").partition("\n")[2]
    rows = {m.group(1): m.group(2).lower() for m in map(ROW.match, st.splitlines()) if m}
    items = json.loads((folder / label / f"c{k}.txt").read_text(encoding="utf-8").partition("\n")[2])["items"]
    calls = {i["uri"]: rows.get(i.get("stepPath")) for i in items if str(i.get("type", "Request")).lower() != "response"}
    tree = {x: rows.get(a.rpartition(".")[0]) if "." in a else None for a, x in rows.items()}
    return re.search(r"\b(T\d{4})\b", st).group(1), tree, calls


for job in sys.argv[2:]:
    run, seed, name, wrong, right, many = job.rsplit(":", 5)
    folder = pathlib.Path(run) / name.replace("+", "_")
    tests = len(list((folder / right).glob("s*.txt")))
    truth, steps = truth_of(seed, name, tests)
    found = []
    for k in range(tests):
        if not (folder / wrong / f"s{k}.txt").exists():
            continue
        t, tree, calls = read(folder, wrong, k)
        _, tree2, calls2 = read(folder, right, k)
        ok = lambda u, got: got in (truth[t][u][0], *truth[t][u][1]) or (got is None and "promise" in name)
        exact = lambda c: sum(c[u] == truth[t][u][0] for u in c)
        bad = sum(not ok(u, got) for u, got in calls.items()) + sum(tree.get(x) != p for x, p in steps[t].items()) + max(0, exact(calls2) - exact(calls))
        good = all(ok(u, got) for u, got in calls2.items()) and all(tree2.get(x) == p for x, p in steps[t].items())
        if name != "no-duration+net-tap" and "promise" not in name:
            good = good and exact(calls2) == len(calls2)
        if good and (bad or "promise" in name) and len(calls2) >= 4:
            # Of the tests with steps at once, those whose calls stop short most: that is where the rule works.
            short = sum(got != truth[t][u][0] for u, got in calls2.items()) if "promise" in name and len(calls2) <= 20 else 0
            found.append((-(bad or short) / len(calls2), len(calls2), k, t, bad or short))
    found.sort()
    chosen = sorted(found[:int(many)], key=lambda f: f[2])
    print(f"{name}: {len(found)} of {tests} tests fit; taking {[(t, f'{bad} of {n} calls') for _, n, _, t, bad in chosen]}")
    names = {t for _, _, _, t, _ in chosen}
    T = [json.loads(l) for l in open(folder / "tests.ndjson", encoding="utf-8")]
    ids = {r["testId"]: r["testName"] for r in T if r["event"] == "start"}
    C = [json.loads(l) for l in open(folder / "calls.ndjson", encoding="utf-8")]
    out = root / name.replace("+", "-").replace(".", "-")
    (out / "captures").mkdir(parents=True, exist_ok=True)
    cut = lambda r, keep: json.dumps({k: r[k] for k in keep if k in r}, separators=(",", ":"))
    dump = lambda p, lines: p.write_text("\n".join(lines) + "\n", encoding="utf-8", newline="\n")
    dump(out / "tests.ndjson", [cut(r, KEEP_STEP) for r in T if ids[r["testId"]] in names])
    dump(out / "captures" / "interactions.ndjson", [cut(r, KEEP_CALL) for r in C if ids[r["testId"]] in names])
    lines = []
    for t in sorted(names):
        lines += [f"{t} | {x} | {p or '-'}" for x, p in steps[t].items()]
        lines += [f"{t} | /{u.rsplit('/', 1)[1]} | {' < '.join([v[0], *v[1]])}" for u, v in truth[t].items()]
    dump(out / "truth.txt", lines)
