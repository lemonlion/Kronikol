from craft import *
import t4b as b, t5 as t
# T12: quarantined before the upgrade, under the id it had then; sixty runs later.
A = "Orders.Tests"
names = ["Handles the message", "Rejects a bad message", "Stores the order", "Cancels the order"]
d = W / "t12"
rn, r0 = roster(A, names), roster(None, names)
lines = [(r0, run(f"gh:{i}:1", None, r0, "FPPP", at(i, 5), "main")) for i in range(1, 7)]
lines += [(rn, run(f"gh:{i}:1", A, rn, "FPPP", at(i, 6), "main", aliases=aliases_of(A, names) if i == 7 else None, generator="5.35.3")) for i in range(7, 67)]
led = ledger(d / "history.jsonl", lines)
(d / "quarantine.json").write_text(json.dumps({"entries": [{"id": sid(None, "Messages", names[0]), "reason": "ticket 123", "addedOn": "2026-12-01"}]}))
rep = report(d / "r", A, names, "FPPP", at(67, 6), run("gh:67:1", A, rn, "FPPP", at(67, 6), "main", partial=None, aliases=aliases_of(A, names), generator="5.35.3"), rn)
print("=== run 67, by its fragment"); tool(NEW, "history", "gate", rep, "--history", led, show=1)
print("=== run 66, from the ledger"); tool(NEW, "query", "history", "--run", "gh:66:1", "--suite", A, "--history", led, show=1)
print("=== run 67 merged")
p = report(d / "m", A, names, "FPPP", at(67, 6)); doc = json.loads(p.read_text()); f = doc.pop("features"); doc["ciMetadata"] = b.ci(67); doc["features"] = f; p.write_text(json.dumps(doc))
t.merge(NEW, [t.mergeable(p, "q.m.json")], led, "q")
print("=== run 67's report without its fragment"); 
tool(NEW, "history", "gate", p, "--history", led, show=12)
