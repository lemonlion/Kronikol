from craft import *
# T14: CI, one test project. A step runs the tests again when they fail, so a test that keeps failing is recorded as F on attempt 2.
# One other test was deleted since.
A = "Orders.Tests"
was = ["Handles the message", "Rejects a bad message", "Stores the order", "Cancels the order", "A test since deleted"]
is_ = was[:4]
d = W / "t14"
r5, ra, r0 = roster(None, was), roster(A, is_), roster(None, is_)
lines = [(r5, run(f"gh:{i}:1", None, r5, "FPPPP" if i > 1 else "PPPPP", at(i, 5), "main", attempts="22222" if i > 1 else "-----")) for i in range(1, 11)]
led = ledger(d / "history.jsonl", lines)
rep = report(d / "new", A, is_, "FPPP", at(11, 6), run("gh:11:1", A, ra, "FPPP", at(11, 6), "main", partial=None, attempts="2222", aliases=aliases_of(A, is_), generator="5.35.3"), ra)
rep0 = report(d / "old", None, is_, "FPPP", at(11, 6), run("gh:11:1", None, r0, "FPPP", at(11, 6), "main", partial=None, attempts="2222"), r0)
tool(OLD, "history", "gate", rep0, "--history", led, show=16)
tool(NEW, "history", "gate", rep, "--history", led, show=16)
