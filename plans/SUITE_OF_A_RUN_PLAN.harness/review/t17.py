from craft import *
# T17: fifty named runs from before the first project reference, then ten without a suite, then the upgrade.
names = ["Handles the message", "Rejects a bad message", "Stores the order", "Cancels the order"]
A = "Orders.Tests"
rn, r0 = roster(A, names), roster(None, names)
d = W / "t17"
lines = [(rn, run(f"gh:{i}:1", A, rn, "PPPP", at(i, 1), "main")) for i in range(1, 52)] + [(r0, run(f"gh:{i}:1", None, r0, "FPPP", at(i, 5), "main")) for i in range(52, 62)]
led = ledger(d / "history.jsonl", lines)
rep = report(d / "new", A, names, "FPPP", at(62, 6), run("gh:62:1", A, rn, "FPPP", at(62, 6), "main", partial=None, aliases=aliases_of(A, names), generator="5.35.3"), rn)
rep0 = report(d / "old", None, names, "FPPP", at(62, 6), run("gh:62:1", None, r0, "FPPP", at(62, 6), "main", partial=None), r0)
tool(OLD, "history", "gate", rep0, "--history", led, show=11)
tool(NEW, "history", "gate", rep, "--history", led, show=11)
