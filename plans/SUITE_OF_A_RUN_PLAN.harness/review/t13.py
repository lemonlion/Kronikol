from craft import *
import shutil
# T13: the ids of a suite that always had its name change for another reason (the mechanism of 5.17.0: a later Kronikol computes an id
# otherwise and writes the pairs on its fragment). `record` folds the fragment, and the line is read back.
A = "Orders.Component.xUnit3"
names = ["Handles the message", "Rejects a bad message", "Stores the order", "Cancels the order"]
d = W / "t13"; shutil.rmtree(d, ignore_errors=True)
then = roster(A, names); now_ids = [hashlib.sha256(("v2" + n).encode()).hexdigest()[:16] for n in names]; now = roster(A, names, ids=now_ids)
lines = [(then, run(f"gh:{i}:1", A, then, "FPPP" if i > 2 else "PPPP", at(i, 5), "main")) for i in range(1, 6)]
pairs = dict(zip(then["ids"], now_ids))
for which, tag in ((OLD, "old"), (NEW, "new")):
    led = ledger(d / tag / "history.jsonl", lines)
    for i in (6, 7):
        rep = report(d / tag / f"run{i}", A, names, "FPPP", at(i, 6), run(f"gh:{i}:1", A, now, "FPPP", at(i, 6), "main", partial=None, aliases=pairs, generator="5.35.3"), now, ids=now_ids)
        tool(which, "history", "record", rep.parent, "--history", led, show=1)
    for raw in led.read_text(encoding="utf-8").splitlines():
        e = json.loads(raw)
        if e["t"] == "run" and e["id"] in ("gh:6:1", "gh:7:1"): print("       line", e["id"], "aliases:", len(e.get("aliases") or {}))
    tool(which, "query", "history", "--run", "gh:7:1", "--history", led, show=9)
