from craft import *
# T2: one test project, a ledger committed to the repository as `history init` says, two developers' (or Debug's and Release's) runs in the local stream.
names = ["Handles the message", "Rejects a bad message", "Stores the order", "Cancels the order"]
A = "Orders.Tests"
rn, r0 = roster(A, names), roster(None, names)
d = W / "t2"
ME, MATE = "aaaaaaaa", "bbbbbbbb"
lines = [(r0, run(f"local:20261201T0900{i:02d}Z:{ME}", None, r0, "PPPP", at(i, 1))) for i in range(1, 3)]          # mine, weeks ago: green
lines += [(r0, run(f"local:20261220T0900{i:02d}Z:{MATE}", None, r0, "FPPP", at(i, 20))) for i in range(1, 9)]      # my teammate's since: one test broken for 8 runs
led = ledger(d / "history.jsonl", lines)
me = f"local:20261228T090000Z:{ME}"
rep = report(d / "new", A, names, "FPPP", at(1, 28), run(me, A, rn, "FPPP", at(1, 28), partial=None, aliases=aliases_of(A, names), generator="5.35.3"), rn)
rep0 = report(d / "old", None, names, "FPPP", at(1, 28), run(me, None, r0, "FPPP", at(1, 28), partial=None), r0)
print("--- my first run on the new version"); tool(NEW, "history", "gate", rep, "--history", led)
print("--- the same run on 5.35.2"); tool(OLD, "history", "gate", rep0, "--history", led)
# had I never run here before: the rule by the names, not the folder
rep = report(d / "never", A, names, "FPPP", at(1, 28), run("local:20261228T090000Z:cccccccc", A, rn, "FPPP", at(1, 28), partial=None, aliases=aliases_of(A, names), generator="5.35.3"), rn)
print("--- a third developer's first run on the new version, who never ran it before"); tool(NEW, "history", "gate", rep, "--history", led, show=9)

# T2b: my teammate upgraded first and pushed; my own runs since sit after their named line (merge=union puts theirs in front)
lines = [(r0, run(f"local:20261201T0900{i:02d}Z:{ME}", None, r0, "PPPP", at(i, 1))) for i in range(1, 3)]
lines += [(rn, run(f"local:20261202T090000Z:{MATE}", A, rn, "PPPP", at(1, 2), aliases=aliases_of(A, names), generator="5.35.3"))]
lines += [(r0, run(f"local:20261220T0900{i:02d}Z:{ME}", None, r0, "FPPP", at(i, 20))) for i in range(1, 9)]
led = ledger(d / "union.jsonl", lines)
rep = report(d / "union", A, names, "FPPP", at(1, 28), run(me, A, rn, "FPPP", at(1, 28), partial=None, aliases=aliases_of(A, names), generator="5.35.3"), rn)
print("--- T2b: my own eight runs since are behind a teammate's first named line"); tool(NEW, "history", "gate", rep, "--history", led)
