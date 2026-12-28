"""One run's fragments for every suite of a ledger: each suite's last line again under a new run id.

usage: eighteen.py LEDGER OUTDIR
"""
import json, os, sys
ledger, out = sys.argv[1], sys.argv[2]
rosters, shapes, last = {}, {}, {}
for l in open(ledger, "rb"):
    o = json.loads(l)
    if o["t"] == "roster": rosters[o["hash"]] = o
    elif o["t"] == "shapes": shapes[o["hash"]] = o
    elif o["t"] == "run": last[o["suite"]] = o
for suite, run in last.items():
    run = {**run, "id": "gh:99999999999:1", "at": "2026-12-28T09:44:17Z", "partial": None}
    d = os.path.join(out, suite, "Reports"); os.makedirs(d, exist_ok=True)
    doc = {"historyFormatVersion": 1, "generator": "5.35.2", "roster": rosters[run["roster"]], "run": run, "shapes": shapes[run["shapes"]]}
    if any(b.get("shapes") for b in run.get("bridge", {}).values()): doc["bridgeShapes"] = [shapes[b["shapes"]] for b in run["bridge"].values() if b.get("shapes")]
    json.dump(doc, open(os.path.join(d, "History.run.json"), "w"), indent=1)
print(len(last), "fragments")
