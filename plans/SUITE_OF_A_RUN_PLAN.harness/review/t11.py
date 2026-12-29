from craft import *
A = "Orders.Tests"
d = W / "t11"; H = "aaaaaaaa"
ten = [f"Test {i}" for i in range(10)]
r0 = roster(None, ten)
print("=== (a) off CI: a test just written, run alone, is the first run on the new version")
lines = [(r0, run(f"local:20261220T0900{i:02d}Z:{H}", None, r0, "P" * 10, at(i, 20))) for i in range(1, 7)]
led = ledger(d / "a.jsonl", lines)
one = ["A test just written"]
ra, rb = roster(A, one), roster(None, one)
i = f"local:20261228T090000Z:{H}"
rep = report(d / "a1", A, one, "P", at(1, 28), run(i, A, ra, "P", at(1, 28), partial=None, aliases=aliases_of(A, one), generator="5.35.3"), ra)
rep0 = report(d / "a0", None, one, "P", at(1, 28), run(i, None, rb, "P", at(1, 28), partial=None), rb)
tool(OLD, "query", "history", rep0, "--history", led, show=5)
tool(NEW, "query", "history", rep, "--history", led, show=5)
print("=== (b) CI, one project: the upgrade also deletes a test")
lines = [(r0, run(f"gh:{i}:1", None, r0, "P" * 10, at(i, 5), "main")) for i in range(1, 8)]
led = ledger(d / "b.jsonl", lines)
nine = ten[:9]; ra, rb = roster(A, nine), roster(None, nine)
rep = report(d / "b1", A, nine, "P" * 9, at(8, 6), run("gh:8:1", A, ra, "P" * 9, at(8, 6), "main", partial=None, aliases=aliases_of(A, nine), generator="5.35.3"), ra)
rep0 = report(d / "b0", None, nine, "P" * 9, at(8, 6), run("gh:8:1", None, rb, "P" * 9, at(8, 6), "main", partial=None), rb)
tool(OLD, "query", "history", rep0, "--history", led, show=8)
tool(NEW, "query", "history", rep, "--history", led, show=8)
print("=== (c) CI, one project: the upgrade also adds two tests to ten")
twelve = ten + ["Test 10", "Test 11"]; ra, rb = roster(A, twelve), roster(None, twelve)
slow = [100] * 12
rep = report(d / "c1", A, twelve, "P" * 12, at(8, 6), run("gh:8:1", A, ra, "P" * 12, at(8, 6), "main", partial=None, aliases=aliases_of(A, twelve), generator="5.35.3"), ra)
rep0 = report(d / "c0", None, twelve, "P" * 12, at(8, 6), run("gh:8:1", None, rb, "P" * 12, at(8, 6), "main", partial=None), rb)
tool(OLD, "query", "history", rep0, "s0", "--history", led, show=16)
tool(NEW, "query", "history", rep, "s0", "--history", led, show=16)
