from craft import *
# T10: CI, two projects of one run folded by `history record` into one line. Orders' first test fails on both of its tries ([Retry(2)]), for ten runs.
A, B = "Orders.Tests", "Payments.Tests"
an = ["Handles the message", "Rejects a bad message", "Stores the order", "Cancels the order"]
bn = ["Charges a card", "Retries twice", "Refunds a payment", "Lists payments"]
d = W / "t10"
both, ra, r0 = roster(None, an + bn), roster(A, an), roster(None, an)
lines = [(both, run(f"gh:{i}:1", None, both, "FPPPPPPP" if i > 2 else "PPPPPPPP", at(i, 5), "main", attempts="2......." if i > 2 else None, shards=2)) for i in range(1, 11)]
led = ledger(d / "history.jsonl", lines)
rep = report(d / "new", A, an, "FPPP", at(11, 6), run("gh:11:1", A, ra, "FPPP", at(11, 6), "main", partial=None, attempts="2...", aliases=aliases_of(A, an), generator="5.35.3"), ra)
rep0 = report(d / "old", None, an, "FPPP", at(11, 6), run("gh:11:1", None, r0, "FPPP", at(11, 6), "main", partial=None, attempts="2..."), r0)
tool(OLD, "history", "gate", rep0, "--history", led, show=12)
tool(NEW, "history", "gate", rep, "--history", led, show=12)
