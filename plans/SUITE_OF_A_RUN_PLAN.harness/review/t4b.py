from craft import *
# T4b: CI. The report alone (no fragment), its run's own line in the ledger with the old ids on it: the first run on the new version.
names = ["Handles the message", "Rejects a bad message", "Stores the order", "Cancels the order"]
A = "Orders.Tests"
rn, r0 = roster(A, names), roster(None, names)
d = W / "t4b"
def ci(n): return {"provider": "GitHubActions", "buildNumber": str(n), "branch": "main", "commitSha": f"abc{n}", "pipelineUrl": None, "repository": "x/y", "runId": str(n), "runAttempt": "1"}
def rep_ci(folder, suite, results, n):
    p = report(folder, suite, names, results, at(n, 5)); doc = json.loads(p.read_text()); f = doc.pop("features"); doc["ciMetadata"] = ci(n); doc["features"] = f; p.write_text(json.dumps(doc)); return p
lines = [(r0, run(f"gh:{i}:1", None, r0, "PPPP" if i < 4 else "FPPP", at(i, 5), "main")) for i in range(1, 7)]
own = run("gh:7:1", A, rn, "FPPP", at(7, 5), "main", aliases=aliases_of(A, names), generator="5.35.3")
led = ledger(d / "history.jsonl", lines + [(rn, own)])
led0 = ledger(d / "history0.jsonl", lines + [(r0, run("gh:7:1", None, r0, "FPPP", at(7, 5), "main"))])
rep, rep0 = rep_ci(d / "new", A, "FPPP", 7), rep_ci(d / "old", None, "FPPP", 7)
tool(OLD, "history", "gate", rep0, "--history", led0, show=11)
tool(NEW, "history", "gate", rep, "--history", led, show=11)
# the merged report of one project's shards, read against the ledger its shards were recorded in: the documented lane
print("=== merge --history of the first run")
out = d / "merged" / "m.html"; out.parent.mkdir(exist_ok=True)
