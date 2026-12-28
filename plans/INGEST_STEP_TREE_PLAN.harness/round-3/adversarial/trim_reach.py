"""Which inputs could a 1 ms tolerance on 'ran at once' change? Only those where two steps of one test overlap by (0, 1] ms.
A superset of the rule's sibling pairs: every pair of timed steps with a duration, of one test, whatever their level."""
import json, pathlib, sys, collections, datetime as dt
files = [f for a in sys.argv[1:] for f in sorted(pathlib.Path(a).rglob("tests.ndjson"))]
T = lambda r: dt.datetime.fromisoformat(r["timestamp"].replace("Z", "+00:00")).timestamp() * 1000
hits, over, least = [], 0, None
for f in files:
    by = collections.defaultdict(list)
    for l in f.read_text(encoding="utf-8").splitlines():
        try: r = json.loads(l)
        except ValueError: continue
        if r.get("event") == "step" and r.get("timestamp") and (r.get("durationMs") or 0) > 0: by[r.get("testId")].append((T(r), T(r) + r["durationMs"], r.get("level") or 0, r.get("text") or "-"))
    for t, s in by.items():
        for i, a in enumerate(s):
            for b in s[i + 1:]:
                lo, hi = (a, b) if (a[0], a[2]) <= (b[0], b[2]) else (b, a)
                if hi[2] > lo[2]: continue
                o = lo[1] - hi[0]
                if o > 1.0005: over += 1; least = o if least is None else min(least, o)
                elif o > 0.0005: hits.append((str(f)[-70:], a[3], b[3], round(o, 3)))
print(len(files), "tests files |", over, "pairs (a later step at the same level or above) overlap by more than 1 ms (least", least, "ms) |", len(hits), "by 0-1 ms", hits[:10])
