from craft import *
import shutil
A = "Orders.Tests"
names = ["Handles the message", "Rejects a bad message", "Stores the order", "Cancels the order"]
rn, r0 = roster(A, names), roster(None, names)
d = W / "t15"; shutil.rmtree(d, ignore_errors=True)
print("=== import of fragments with no shapes (HistoryShapes = false): the old ids on each line")
led = ledger(d / "import.jsonl", [(r0, run(f"gh:{i}:1", None, r0, "PPPP", at(i, 5), "main")) for i in range(1, 4)])
led2 = d / "record.jsonl"; shutil.copy(led, led2)
for i in (4, 5, 6):
    rep = report(d / f"run{i}", A, names, "PPPP", at(i, 6), run(f"gh:{i}:1", A, rn, "PPPP", at(i, 6), "main", partial=None, aliases=aliases_of(A, names), generator="5.35.3"), rn, name="TestRunReport.json")
    tool(NEW, "history", "import", rep, "--history", led, quiet=True); tool(NEW, "history", "record", rep.parent, "--history", led2, quiet=True)
for l in (led, led2):
    print("    ", l.name, [(e["id"], len(e.get("aliases") or {})) for e in map(json.loads, l.read_text(encoding="utf-8").splitlines()) if e["t"] == "run"])
print("=== the unnamed suite cannot be named")
tool(NEW, "query", "history", "--suite", "(unnamed)", "--history", led2, show=3)
tool(NEW, "query", "history", "--run", "gh:2:1", "--history", led2, show=3)
print("=== back-fill: artifacts from before the upgrade, imported after the first run on the new version was recorded")
led3 = ledger(d / "backfill.jsonl", [(rn, run("gh:20:1", A, rn, "FPPP", at(20, 6), "main", generator="5.35.3"))])
led30 = ledger(d / "backfill0.jsonl", [(r0, run("gh:20:1", None, r0, "FPPP", at(20, 6), "main"))])
import t4b as b
for i in range(1, 5):
    p = report(d / f"bf{i}", None, names, "FPPP", at(i, 5), run(f"gh:{i}:1", None, r0, "FPPP", at(i, 5), "main", partial=None), r0)
    tool(NEW, "history", "import", p, "--history", led3, quiet=True); tool(OLD, "history", "import", p, "--history", led30, quiet=True)
rep = report(d / "next", A, names, "FPPP", at(21, 6), run("gh:21:1", A, rn, "FPPP", at(21, 6), "main", partial=None, aliases=aliases_of(A, names), generator="5.35.3"), rn)
rep0 = report(d / "next0", None, names, "FPPP", at(21, 6), run("gh:21:1", None, r0, "FPPP", at(21, 6), "main", partial=None), r0)
tool(OLD, "query", "history", rep0, "--history", led30, show=1); tool(NEW, "query", "history", rep, "--history", led3, show=1)
