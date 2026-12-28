"""A ledger with branches: the stand-in's runs, every third given to main and the rest to short-lived branches of 1 to 6 runs.

usage: branchy.py LEDGER OUT
"""
import json, random, sys
rnd = random.Random(5)
out, n, branch, left = [], 0, None, 0
for l in open(sys.argv[1], "rb"):
    if b'"t":"run"' in l[:12]:
        o = json.loads(l)
        if n % 3:
            if left == 0: branch, left = f"feature/{n}", rnd.randint(1, 6)
            o["branch"] = branch; left -= 1
        n += 1
        l = json.dumps(o, separators=(",", ":")).encode() + b"\n"
    out.append(l)
open(sys.argv[2], "wb").write(b"".join(out))
