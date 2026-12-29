from craft import *
# T8: a test was renamed (aliased) and its old name taken by a new test, which is flaky and quarantined. Then the renamed one breaks.
P = "Orders.Tests"
OLDN, NEWN = "Pays by card", "Pays by card, online"
d = W / "t8"
before, after = [OLDN, "Stores the order"], [NEWN, "Stores the order", OLDN]
r1, r2 = roster(P, before), roster(P, after)
lines = [(r1, run("gh:1:1", P, r1, "PP", at(1), "main")), (r2, run("gh:2:1", P, r2, "PPP", at(2), "main")), (r2, run("gh:3:1", P, r2, "PPF", at(3), "main"))]
led = ledger(d / "history.jsonl", lines)
(d / "aliases.json").write_text(json.dumps({"aliases": {sid(P, "Messages", OLDN): sid(P, "Messages", NEWN)}}))
(d / "quarantine.json").write_text(json.dumps({"entries": [{"id": sid(P, "Messages", OLDN), "reason": "the new test is flaky", "addedOn": "2026-12-01"}]}))
rep = report(d / "r", P, after, "FPP", at(4), run("gh:4:1", P, r2, "FPP", at(4), "main", partial=None), r2)
tool(OLD, "history", "gate", rep, "--history", led, show=14)
tool(NEW, "history", "gate", rep, "--history", led, show=14)
