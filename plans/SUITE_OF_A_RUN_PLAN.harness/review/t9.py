from craft import *
names = ["Handles the message", "Rejects a bad message"]
A = "Orders.Component"
rn, r0 = roster(A, names), roster(None, names)
d = W / "t9"
# one CI run: Orders.Functional, still without a suite, runs the same features; Orders.Component has its suite
lines = [(r0, run("gh:1:1", None, r0, "PP", at(1), "main")), (rn, run("gh:1:1", A, rn, "PP", at(2), "main", aliases=aliases_of(A, names), generator="5.35.3")),
         (rn, run("gh:2:1", A, rn, "PP", at(3), "main", generator="5.35.3"))]
led = ledger(d / "history.jsonl", lines)
tool(NEW, "query", "history", "--suite", A, "--history", led, show=6)
tool(NEW, "query", "history", "--suite", A, "--sid", sid(A, "Messages", names[0]), "--history", led, show=30)
