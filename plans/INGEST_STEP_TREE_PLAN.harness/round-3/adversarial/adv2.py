"""Adversarial inputs for #240's R1, on published 5.35.2 and on the R1 build. Reads back through `kronikol query` only."""
import json, os, pathlib, subprocess, sys
from concurrent.futures import ThreadPoolExecutor
sys.stdout.reconfigure(encoding="utf-8", errors="replace")
ROOT = pathlib.Path(sys.argv[1]); TOOLS = {"5.35.2": sys.argv[2], "R1": sys.argv[3], "R1+trim": sys.argv[4]}
ENV = dict(os.environ, KRONIKOL_HISTORY="off", KRONIKOL_KEEP_RUNS="off")
at = lambda ms: "2026-12-01T10:00:{:02d}.{:06d}Z".format(int(ms // 1000), int(round((ms % 1000) * 1000)))
def step(text, start, dur=None, level=0, kw=None, **k):
    r = dict(event="step", testId="t", text=text, level=level, timestamp=at(start), **k)
    if dur is not None: r["durationMs"] = dur
    if kw: r["keyword"] = kw
    return r
def test(steps, end=9000):
    return [dict(event="start", testId="t", testName="T", feature="F", timestamp=at(0))] + steps + [dict(event="end", testId="t", status="passed", timestamp=at(end))]
n = [0]
def call(name, ms, dur=5, **k):
    n[0] += 1; i = "00000000-0000-0000-0000-%012d" % n[0]
    b = dict(testId="t", testName="T", method="GET", uri="http://svc/" + name, serviceName="Svc", callerName="Test", requestResponseId=i, traceId=k.pop("trace", "11111111-0000-0000-0000-%012d" % n[0]))
    b.update(k)
    return [dict(b, type="Request", timestamp=at(ms)), dict(b, type="Response", timestamp=at(ms + dur), statusCode="200")]
C = {}
# Sequential steps whose rounded-up duration runs 1 ms (or less) past the next one's start.
C["round-top"] = (test([step("A", 100, 101), step("B", 200, 100)]), call("a", 150) + call("b-first-ms", 200) + call("b-half-ms", 200.5) + call("b-later", 250))
C["round-child"] = (test([step("P", 100, 500), step("A", 100, 101, 1), step("B", 200, 100, 1)]), call("a", 150) + call("b-half-ms", 200.5) + call("b-later", 250))
C["round-frac"] = (test([step("A", 100, 100.6), step("B", 200, 100.2)]), call("a", 150) + call("b-0.3ms", 200.3) + call("b-later", 250))
# A child longer than its parent by rounding, and a call in a child's last instant.
C["child-outlives"] = (test([step("P", 100, 100), step("C", 100, 104, 1), step("N", 201, 50)]), call("c", 199) + call("gap", 200.5) + call("n", 210))
# A nested step under a deeper one whose level-1 parent overlaps nothing; levels skip back up.
C["up-two"] = (test([step("P", 100, 500), step("C", 110, 100, 1), step("G", 120, 50, 2), step("D", 300, 100, 1)]), call("g", 130) + call("c-after", 180) + call("p-gap", 250) + call("d", 310) + call("p-end", 550))
# One request id used by two calls.
two = call("first", 150); two2 = [dict(r, uri="http://svc/second", timestamp=at(350 + 5 * i), requestResponseId=two[0]["requestResponseId"]) for i, r in enumerate(two)]
C["reused-id"] = (test([step("A", 100, 200), step("B", 300, 200)]), two + two2)
C["negative-duration"] = (test([step("A", 100, -5), step("B", 300, 200)]), call("a", 150) + call("b", 350))
C["neg-level-tie"] = (test([step("A", 100, 200), step("N", 150, 50, -1), step("B", 300, 100)]), call("a", 120) + call("n", 160) + call("b", 310))

C["promise-all-real"] = (test([step("P", 100, 300), step("A", 100, 80, 1), step("B", 120, 100, 1)]), call("a-alone", 110) + call("both", 150) + call("b-alone", 210) + call("p", 300))
C["round-three"] = (test([step("A", 100, 101), step("B", 200, 101), step("C", 300, 50)]), call("a", 150) + call("b0", 200) + call("c0", 300) + call("c", 320))
C["after-last"] = (test([step("A", 100, 100), step("B", 200, 100)]), call("b", 250) + call("teardown", 400))
C["no-keyword-child-only"] = (test([step("P", 100), step("A", 110, None, 1), step("B", 150, None, 1), step("N", 300)]), call("a", 120) + call("b", 160) + call("b-late", 280) + call("n", 310))
retry = [dict(event="start", testId="t", testName="T", feature="F", timestamp=at(0), attempt=1), step("A", 100, 100), step("A1", 110, 50, 1), dict(event="end", testId="t", status="failed", timestamp=at(400)),
         dict(event="start", testId="t", testName="T", feature="F", timestamp=at(1000), attempt=2), step("A", 1100, 100), step("A1", 1110, 50, 1), dict(event="end", testId="t", status="passed", timestamp=at(1400))]
C["retry-nested"] = (retry, call("first-try", 120) + call("second-try", 1120) + call("second-own", 1180))
untagged = [dict({k: v for k, v in r.items() if k != "testName"}, testId="") for r in call("no-id", 130)]
C["untagged"] = (test([step("P", 100, 200), step("A", 110, 50, 1)]), call("tagged", 120) + untagged)

# A producer that writes each step as it ends: B's child starts in the millisecond A's rounded end runs into.
C["round-written-at-end"] = (test([step("A", 100, 101), step("C", 200, 40, 1), step("B", 200, 100)]), call("a", 150) + call("c", 220) + call("b", 270))
C["round-past-a-third"] = (test([step("P", 50, 400), step("A", 100, 101, 1), step("B", 120, 30, 1), step("D", 200, 50, 1)]), call("both", 130) + call("a", 180) + call("d", 200.5))
FLAGS = {"untagged": ["--attribute-by-window"]}
def run(args, cwd): return subprocess.run(args, cwd=cwd, env=ENV, capture_output=True, text=True, encoding="utf-8", errors="replace", timeout=60)
def one(job):
    case, label, tool = job; d = ROOT / "run" / case / label; d.mkdir(parents=True, exist_ok=True); tests, calls = C[case]
    (d / "tests.ndjson").write_text("\n".join(map(json.dumps, tests)) + "\n", encoding="utf-8"); (d / "calls.ndjson").write_text("\n".join(map(json.dumps, calls)) + "\n", encoding="utf-8")
    p = run([tool, "ingest", str(d / "calls.ndjson"), "--tests", str(d / "tests.ndjson"), "-o", str(d / "out"), *FLAGS.get(case, [])], d)
    j = run([tool, "query", "interactions", str(d / "out"), "s0", "--json", "--max-bytes", "0"], d)
    try:
        v = json.loads(j.stdout); items = v if isinstance(v, list) else v.get("items") or v.get("interactions") or []
        reads = " ".join("%s=%s" % (i["uri"].rsplit("/", 1)[1], i.get("stepPath") or "-") for i in items if str(i.get("type", "Request")).lower() != "response")
    except Exception as e: reads = "?? %s %s" % (e, (p.stdout + p.stderr + j.stdout + j.stderr)[-500:])
    said = [l for l in (p.stdout + p.stderr).splitlines() if "at once" in l or "overlap" in l.lower()]
    return case, label, reads, said
with ThreadPoolExecutor(4) as ex: rows = list(ex.map(one, [(c, l, t) for c in C for l, t in TOOLS.items()]))
for case, label, reads, said in rows: print(f"{case:18} {label:7} {reads}" + ("   SAID: " + said[0][:200] if said else ""))
