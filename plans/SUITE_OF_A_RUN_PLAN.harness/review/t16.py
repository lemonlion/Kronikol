from craft import *
# T16: Orders has had SuiteName set by hand, to its assembly's name, from its first run. Payments has not, and quarantined ITS test of a name both have.
A = "Orders.Tests"
an, bn = ["Handles the message", "Rejects a bad message", "Stores the order", "Cancels the order"], ["Handles the message", "Retries twice", "Refunds a payment", "Lists payments"]
d = W / "t16"
ra, pb = roster(A, an), roster(None, bn)
lines = []
for i in range(1, 7):
    lines += [(pb, run(f"gh:{i}:1", None, pb, "FPPP" if i % 2 else "PPPP", at(i, 5), "main")), (ra, run(f"gh:{i}:1", A, ra, "PPPP", at(i, 5), "main"))]
led = ledger(d / "history.jsonl", lines)
(d / "quarantine.json").write_text(json.dumps({"entries": [{"id": sid(None, "Messages", an[0]), "reason": "Payments' handler is flaky", "addedOn": "2026-12-01"}]}))
rep0 = report(d / "old", A, an, "FPPP", at(7, 6), run("gh:7:1", A, ra, "FPPP", at(7, 6), "main", partial=None), ra)
rep = report(d / "new", A, an, "FPPP", at(7, 6), run("gh:7:1", A, ra, "FPPP", at(7, 6), "main", partial=None, aliases=aliases_of(A, an), generator="5.35.3"), ra)
print("--- Orders' test breaks. As 5.35.2 records it (SuiteName by hand, no old ids)"); tool(OLD, "history", "gate", rep0, "--history", led, show=14)
print("--- as the fix records it (RunSuite.IsNewlyFound: found by the host's list, and 5.35.2 would have found none)"); tool(NEW, "history", "gate", rep, "--history", led, show=14)
