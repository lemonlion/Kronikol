from craft import *
# T1: a project that had its suite while it referenced nothing (named), gained a project reference (no suite), and is upgraded (named).
names = ["Handles the message", "Rejects a bad message", "Stores the order", "Cancels the order"]
A = "Orders.Tests"
rn, r0 = roster(A, names), roster(None, names)
d = W / "t1"
lines = [(rn, run("gh:1:1", A, rn, "PPPP", at(1), "main"))]                     # one run made before the first project reference
lines += [(r0, run(f"gh:{i}:1", None, r0, "PPPP" if i < 6 else "FPPP", at(i, 5), "main")) for i in range(2, 12)]   # ten runs with none; failing since gh:6
led = ledger(d / "history.jsonl", lines)
# run 12, on the new version: the test still fails
frag = run("gh:12:1", A, rn, "FPPP", at(12, 6), "main", partial=None, aliases=aliases_of(A, names), generator="5.35.3")
rep = report(d / "new", A, names, "FPPP", at(12, 6), frag, rn)
print("--- the upgraded run: suite found, old ids on the fragment")
tool(NEW, "history", "gate", rep, "--history", led)
# the same run as 5.35.2 records it
frag0 = run("gh:12:1", None, r0, "FPPP", at(12, 6), "main", partial=None)
rep0 = report(d / "old", None, names, "FPPP", at(12, 6), frag0, r0)
print("--- the same run on 5.35.2")
tool(OLD, "history", "gate", rep0, "--history", led)
# and without that first named line
led2 = ledger(d / "without-first.jsonl", lines[1:])
print("--- the upgraded run, had the first line not been there")
tool(NEW, "history", "gate", rep, "--history", led2, show=9)
