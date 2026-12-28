"""Cuts one fixture out of the seven real Playwright runs beside this file: of each kind of test, some whose sub-steps or expects a build listed under
another step and that another build lists right, and one both list right. The truth is Playwright's own tree, never the file's order.

    python cut_fixture.py <fixture folder> <scratch folder> <label that got them wrong> <label that got them right> <wrong ones per kind>"""
import collections, json, pathlib, re, sys
HERE = pathlib.Path(__file__).resolve().parent
sys.path.insert(0, str(HERE.parent / "tool"))
sys.stdout.reconfigure(encoding="utf-8")
from inrun import each, text
out, scratch, wrong, right, many = pathlib.Path(sys.argv[1]), pathlib.Path(sys.argv[2]).resolve(), sys.argv[3], sys.argv[4], int(sys.argv[5])
KEEP_TEST = ("event", "testId", "testName", "feature", "text", "keyword", "level", "background", "timestamp", "durationMs", "status")
KEEP_CALL = ("testId", "type", "method", "uri", "serviceName", "callerName", "requestResponseId", "timestamp", "statusCode")
norm = lambda t: re.sub(r"[^a-z0-9]+", " ", t.lower()).strip()
unkeyed = lambda t: re.sub(r"^(given|when|then|and|but) ", "", norm(t))
tests, calls, truth, kinds = [], [], [], collections.Counter()


def truth_of(test):
    """(row, the step it ran in, the steps around that one), Playwright's hooks and fixtures left out."""
    found = []
    def walk(steps, chain):
        for s in steps:
            if s["category"] in ("hook", "fixture"):
                continue
            if s["category"] in ("test.step", "expect"):
                found.append((unkeyed(s["title"]), chain))
            walk(s.get("steps") or [], [unkeyed(s["title"]), *chain] if s["category"] == "test.step" else chain)
    walk(test["steps"], [])
    return found


def verdict(rows, t):
    """right, above or wrong, over every row of a test but those at the top level."""
    worst = "right"
    for name, chain in truth_of(t):
        at = next((a for a, y in rows.items() if y == name), None)
        if at is None:
            return "missing"
        up = rows.get(at.rpartition(".")[0]) if "." in at else None
        if chain and up != chain[0]:
            worst = "wrong" if up not in chain else worst if worst == "wrong" else "above"
    return worst


for run in sorted(HERE.glob("q[0-9]")):
    T = [t for t in (json.loads(l) for l in open(run / "pw-tree.jsonl", encoding="utf-8")) if t.get("kronikolTestId")]
    def jobs(label):
        d = scratch / run.name / label; d.mkdir(parents=True, exist_ok=True)
        return [dict(cwd=str(d), args=["ingest", str(run / "tap-interactions.ndjson"), "--tests", str(run / "tests.jsonl"), "-o", str(d / "rep")], out=str(d / "ingest.txt"))] + [
            dict(cwd=str(d), args=["query", "steps", str(d / "rep"), f"s{k}", "--max-bytes", "0"], out=str(d / f"s{k}.txt")) for k in range(len(T))]
    each(jobs, scratch / run.name / "work", [wrong, right])
    seen = {}
    for label in (wrong, right):
        for k in range(len(T)):
            lines = text(scratch / run.name / label / f"s{k}.txt")[1].splitlines()
            head = norm(" ".join(x for x in lines if re.match(r"^s\d+ ", x)))
            t = next(t for t in T if re.search(r"\b" + re.escape(norm(t["title"])) + r"\b", head))
            rows = {m.group(1): unkeyed(m.group(2)) for m in (re.match(r"^\s*(?:[^\s\w]\s*)?(b?\d+(?:\.\d+)*)\s+(.*?)(?:\s{2,}.*)?$", x) for x in lines
                    if not re.match(r"^\s*\d+ (calls|test)", x)) if m}
            seen[(label, t["kronikolTestId"])] = verdict(rows, t)
    kept = []
    for kind in sorted({t["title"].split(" ", 1)[1] for t in T}):
        of = [t for t in T if t["title"].split(" ", 1)[1] == kind]
        fell = [t for t in of if seen[(wrong, t["kronikolTestId"])] == "wrong" and seen[(right, t["kronikolTestId"])] in ("right", "above")]
        held = [t for t in of if seen[(wrong, t["kronikolTestId"])] == seen[(right, t["kronikolTestId"])] == "right"]
        kinds[f"{run.name} {kind}: {len(fell)} fell"] = min(len(fell), many)
        kept += fell[:many] + (held[:1] if fell else [])
    ids = {t["kronikolTestId"] for t in kept}
    tests += [r for r in map(json.loads, open(run / "tests.jsonl", encoding="utf-8")) if r["testId"] in ids]
    calls += [r for r in map(json.loads, open(run / "tap-interactions.ndjson", encoding="utf-8")) if r["testId"] in ids]
    truth += [f"{run.name} {t['title']} | {name} | {' < '.join(chain) or '-'}" for t in kept for name, chain in truth_of(t)]
    for r in tests:
        if r["testId"] in ids and r.get("testName") and not r["testName"].startswith("q"):
            r["testName"] = f"{run.name} " + r["testName"].split(" › ")[-1]

cut = lambda r, keep: json.dumps({k: r[k] for k in keep if k in r}, separators=(",", ":"), ensure_ascii=False)
dump = lambda p, lines: p.write_text("\n".join(lines) + "\n", encoding="utf-8", newline="\n")
(out / "captures").mkdir(parents=True, exist_ok=True)
dump(out / "tests.ndjson", [cut(r, KEEP_TEST) for r in tests])
dump(out / "captures" / "interactions.ndjson", [cut(r, KEEP_CALL) for r in calls])
dump(out / "truth.txt", truth)
print(*(f"{k}, {n} taken" for k, n in kinds.items()), sep="\n")
print(len({r["testId"] for r in tests}), "tests,", len(tests), "records,", len(calls), "call halves,", len(truth), "rows with a known place")
