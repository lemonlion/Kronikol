from craft import *
# T4: the report without its History.run.json (GenerateHistoryFragment off, or an artifact that holds the report alone).
names = ["Handles the message", "Rejects a bad message", "Stores the order", "Cancels the order"]
A = "Orders.Tests"
rn, r0 = roster(A, names), roster(None, names)
d = W / "t4"
H = "aaaaaaaa"
lines = [(r0, run(f"local:20261220T0900{i:02d}Z:{H}", None, r0, "PPPP" if i < 4 else "FPPP", at(i, 20))) for i in range(1, 7)]
led = ledger(d / "history.jsonl", lines)
rep = report(d / "new", A, names, "FPPP", at(1, 28))
rep0 = report(d / "old", None, names, "FPPP", at(1, 28))
print("=== gate, the report alone, its run not in the ledger yet")
tool(OLD, "history", "gate", rep0, "--history", led, show=12)
tool(NEW, "history", "gate", rep, "--history", led, show=12)
# recorded first, as the documented lanes do, and the gate asked afterwards
me = f"local:20261228T000100Z:{H}"
line = run(me, A, rn, "FPPP", at(1, 28), aliases=aliases_of(A, names), generator="5.35.3")
rec = ledger(d / "recorded.jsonl", lines + [(rn, line)])
rec0 = ledger(d / "recorded0.jsonl", lines + [(r0, run(me, None, r0, "FPPP", at(1, 28)))])
print("=== the same with the run's own line in the ledger, old ids and all")
tool(OLD, "history", "gate", rep0, "--history", rec0, show=12)
tool(NEW, "history", "gate", rep, "--history", rec, show=12)
print("=== query history of it, which adopts the run's own line")
tool(NEW, "query", "history", rep, "--history", rec, show=8)
print("=== import of the report alone, then the next report alone")
import shutil
imp = d / "import.jsonl"; shutil.copy(led, imp)
tool(NEW, "history", "import", rep, "--history", imp, show=6)
imp0 = d / "import0.jsonl"; shutil.copy(led, imp0)
tool(OLD, "history", "import", rep0, "--history", imp0, show=6)
rep2 = report(d / "new2", A, names, "FPPP", at(1, 29)); rep20 = report(d / "old2", None, names, "FPPP", at(1, 29))
tool(NEW, "history", "gate", rep2, "--history", imp, show=9)
tool(OLD, "history", "gate", rep20, "--history", imp0, show=9)
