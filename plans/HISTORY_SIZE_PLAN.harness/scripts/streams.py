"""How a ledger's runs spread over branches, and how much of them lies past the last 50 of their branch.

usage: streams.py LEDGER...
"""
import sys, json, collections, datetime
for p in sys.argv[1:]:
    runs = [json.loads(l) for l in open(p, "rb").read().split(b"\n") if b'"t":"run"' in l[:12]]
    size = {}
    for l in open(p, "rb").read().split(b"\n"):
        if b'"t":"run"' in l[:12]:
            o = json.loads(l); size[(o["suite"], o["id"])] = len(l) + 1
    by = collections.defaultdict(list)
    for r in runs: by[(r["suite"], r["branch"] or "local")].append(r)
    last = max(r["at"] for r in runs)
    streams = collections.Counter(); ages = {}
    for (s, b), rs in by.items():
        streams[b] += len(rs); ages[b] = max(ages.get(b, ""), rs[-1]["at"])
    print(p, len(runs), "runs", len({s for s, _ in by}), "suites", len(streams), "streams")
    for b, n in streams.most_common(12): print(f"   {b:50} {n:5} last {ages[b]}")
    beyond = sum(size[(r['suite'], r['id'])] for rs in by.values() for r in rs[:-50]); kept = sum(size.values()) - beyond
    print(f"   run lines beyond the last 50 of their stream: {sum(max(0, len(rs) - 50) for rs in by.values())}, {beyond:,} bytes; within: {kept:,}")
    dup = collections.Counter((r["suite"], r["id"]) for r in runs); print("   ids twice:", sum(1 for v in dup.values() if v > 1))
