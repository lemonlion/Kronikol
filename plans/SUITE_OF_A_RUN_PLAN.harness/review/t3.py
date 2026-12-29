from craft import *
# T3: a repository with one test project; what the ledger answers with no report, and what --run names, before and after its first run on the new version.
names = ["Handles the message", "Rejects a bad message", "Stores the order", "Cancels the order"]
A = "Orders.Tests"
rn, r0 = roster(A, names), roster(None, names)
d = W / "t3"
H = "aaaaaaaa"
lines = [(r0, run(f"local:20261220T0900{i:02d}Z:{H}", None, r0, "PPPP" if i < 4 else "FPPP", at(i, 20))) for i in range(1, 7)]
before = ledger(d / "before.jsonl", lines)
me = f"local:20261228T090000Z:{H}"
line = run(me, A, rn, "PPPP", at(1, 28), aliases=aliases_of(A, names), generator="5.35.3")
after = ledger(d / "after.jsonl", lines + [(rn, line)])
rep = report(d / "new", A, names, "PPPP", at(1, 28), {**line, "partial": None}, rn)
rep0 = report(d / "old", None, names, "PPPP", at(1, 28), run(me, None, r0, "PPPP", at(1, 28), partial=None), r0)
print("=== no report"); 
tool(OLD, "query", "history", "--history", before, show=4)
tool(NEW, "query", "history", "--history", after, show=4)
print("=== no report, --run last-failed")
tool(OLD, "query", "history", "--run", "last-failed", "--history", before, show=3)
tool(NEW, "query", "history", "--run", "last-failed", "--history", after, show=3)
print("=== no report, --run last-failed, the suite named")
tool(NEW, "query", "history", "--run", "last-failed", "--suite", A, "--history", after, show=6)
tool(NEW, "query", "history", "--run", "previous", "--suite", A, "--history", after, show=6)
print("=== the report of the first run on the new version")
tool(NEW, "query", "history", rep, "--history", after, show=8)
b2 = ledger(d / "before2.jsonl", lines + [(r0, run(me, None, r0, "PPPP", at(1, 28)))])
tool(OLD, "query", "history", rep0, "--run", "previous", "--history", b2, show=6)
tool(NEW, "query", "history", rep, "--run", "previous", "--history", after, show=6)
tool(NEW, "query", "history", rep, "--run", "last-failed", "--history", after, show=6)
tool(NEW, "query", "history", rep, "--run", f"local:20261220T090006Z:{H}", "--history", after, show=6)
tool(OLD, "query", "history", rep0, "--run", f"local:20261220T090006Z:{H}", "--history", b2, show=6)
