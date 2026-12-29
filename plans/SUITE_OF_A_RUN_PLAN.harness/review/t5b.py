from craft import *
import t5 as t
A, B = "Orders.Tests", "Payments.Tests"
an = ["Handles the message", "Rejects a bad message", "Stores the order", "Cancels the order"]
bn = ["Charges a card", "Retries twice", "Refunds a payment", "Lists payments"]
d = W / "t5"
both = roster(None, an + bn)
ra, rb = roster(A, an), roster(B, bn)
old = [(both, run(f"gh:{i}:1", None, both, "PPPPPPPP", at(i, 5), "main")) for i in range(1, 7)]
# runs 7 to 40 on the new version: Orders' first test fails from run 9 on
new = []
for i in range(7, 41):
    new.append((ra, run(f"gh:{i}:1", A, ra, "FPPP" if i >= 9 else "PPPP", at(i, 6), "main", aliases=aliases_of(A, an) if i == 7 else None, generator="5.35.3")))
    new.append((rb, run(f"gh:{i}:1", B, rb, "PPPP", at(i, 6), "main", aliases=aliases_of(B, bn) if i == 7 else None, generator="5.35.3")))
led = ledger(d / "two.jsonl", old + new)
stay = [(both, run(f"gh:{i}:1", None, both, "FPPPPPPP" if i >= 9 else "PPPPPPPP", at(i, 6), "main")) for i in range(7, 41)]
led0 = ledger(d / "two0.jsonl", old + stay)
import t4b as b
def one(tag, suite, names, results, n):
    p = report(d / tag, suite, names, results, at(n, 6)); doc = json.loads(p.read_text()); f = doc.pop("features"); doc["ciMetadata"] = b.ci(n); doc["features"] = f; p.write_text(json.dumps(doc))
    return t.mergeable(p, f"{tag}.m.json")
print("(b) two projects merged, run 41; Orders' test has failed since run 9")
t.merge(OLD, [one("bo", None, an, "FPPP", 41), one("bp", None, bn, "PPPP", 41)], led0, "b-old")
t.merge(NEW, [one("co", A, an, "FPPP", 41), one("cp", B, bn, "PPPP", 41)], led, "b-new")
print("(c) the same once the test passes again, run 41: fixed for the first time; then for ever")
t.merge(NEW, [one("do", A, an, "PPPP", 41), one("dp", B, bn, "PPPP", 41)], led, "c-new")
