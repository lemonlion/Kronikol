from craft import *
import shutil
# T6: a lane that keeps its ledger from the CTRF file a run writes: history import --from-ctrf, no --suite.
names = ["Handles the message", "Rejects a bad message", "Stores the order", "Cancels the order"]
A = "Orders.Tests"
d = W / "t6"; shutil.rmtree(d, ignore_errors=True); d.mkdir(parents=True)
def ctrf(n, suite, results):
    base = 1796100000000 + n * 86400000
    doc = {"reportFormat": "CTRF", "specVersion": "0.0.0", "results": {"tool": {"name": "Kronikol"}, "summary": {"tests": 4, "start": base, "stop": base + 1000},
           "tests": [{"name": x, "status": "failed" if results[i] == "F" else "passed", "duration": 100, "suite": "Messages", "message": "boom" if results[i] == "F" else None,
                      "extra": {"stableId": sid(suite, "Messages", x)}} for i, x in enumerate(names)], "environment": {"branchName": "main"}}}
    p = d / f"run{n}{'n' if suite else ''}" / "ctrf.json"; p.parent.mkdir(exist_ok=True); p.write_text(json.dumps(doc)); return p
led = d / "history.jsonl"
tool(NEW, "history", "init", "--history", led, quiet=True)
for n in range(1, 4): tool(NEW, "history", "import", "--from-ctrf", ctrf(n, None, "FPPP"), "--history", led, show=1)
print("... upgraded: the CTRF file's stableIds have the suite in them")
for n in range(4, 9): tool(NEW, "history", "import", "--from-ctrf", ctrf(n, A, "FPPP"), "--history", led, show=1)
for raw in led.read_text(encoding="utf-8").splitlines():
    e = json.loads(raw)
    if e["t"] == "run": print("    ", e["id"], e["suite"], e["results"], "partial", e["partial"], "aliases", len(e.get("aliases") or {}))
tool(NEW, "query", "history", "--history", led, show=12)
