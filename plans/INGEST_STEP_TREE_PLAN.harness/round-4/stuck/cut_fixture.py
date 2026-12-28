"""Cuts the two tests that timed out inside a step (t2 and t10) into a fixture, with Playwright's own tree and each call's own step as its truth.

    python -I cut_fixture.py <fixture folder>"""
import json, pathlib, re, sys
HERE = pathlib.Path(__file__).resolve().parent
out = pathlib.Path(sys.argv[1])
KEEP_TEST = ("event", "testId", "testName", "feature", "text", "keyword", "level", "timestamp", "durationMs", "status", "error")
KEEP_CALL = ("testId", "type", "method", "uri", "serviceName", "callerName", "requestResponseId", "timestamp", "statusCode")
unkeyed = lambda t: re.sub(r"^(given|when|then|and|but) ", "", re.sub(r"[^a-z0-9]+", " ", t.lower()).strip())
tests, calls, truth = [], [], []
for run, wanted in (("run-a", "t2 "), ("run-b", "t10 ")):
    t = next(t for t in map(json.loads, open(HERE / run / "pw-tree.jsonl", encoding="utf-8")) if t["title"].startswith(wanted))
    chains = {}
    def walk(steps, chain):
        for s in steps:
            if s["category"] == "test.step":
                chains[unkeyed(s["title"])] = chain
                walk(s.get("steps") or [], [unkeyed(s["title"]), *chain])
            elif s["category"] not in ("hook", "fixture"):
                walk(s.get("steps") or [], chain)
    walk(t["steps"], [])
    mine = lambda r: r["testId"] == t["kronikolTestId"]
    of = [r for r in map(json.loads, open(HERE / run / "tests.ndjson", encoding="utf-8")) if mine(r) and r["event"] != "attachment"]
    made = [r for r in map(json.loads, open(HERE / run / "interactions.ndjson", encoding="utf-8")) if mine(r) and "/t/" in r["uri"]]
    for r in of:
        if r.get("testName"):
            r["testName"] = t["title"]
    tests += of; calls += made
    truth += [f"{t['title']} | {name} | {' < '.join(chain) or '-'}" for name, chain in chains.items()]
    for uri in dict.fromkeys(r["uri"] for r in made):
        step, name = uri.split("/")[-2:]
        step = unkeyed(step.replace("-", " "))
        truth.append(f"{t['title']} | /{name} | {' < '.join([step, *chains[step]])}")
cut = lambda r, keep: json.dumps({k: r[k] for k in keep if k in r}, separators=(",", ":"), ensure_ascii=False)
dump = lambda p, lines: p.write_text("\n".join(lines) + "\n", encoding="utf-8", newline="\n")
(out / "captures").mkdir(parents=True, exist_ok=True)
dump(out / "tests.ndjson", [cut(r, KEEP_TEST) for r in tests])
dump(out / "captures" / "interactions.ndjson", [cut(r, KEEP_CALL) for r in calls])
dump(out / "truth.txt", truth)
print(*truth, sep="\n")
