"""Two dumps of readings (probe verdicts) compared field by field.

usage: verdict_diff.py WHOLE.txt THIN.txt
"""
import sys, re, collections
def rows(p):
    out = []
    for l in open(p, encoding="utf-8").read().splitlines():
        out.append(l.split("|"))
    return out
a, b = rows(sys.argv[1]), rows(sys.argv[2])
assert len(a) == len(b), (len(a), len(b))
kinds = collections.Counter(); samples = {}
for x, y in zip(a, b):
    if len(x) < 9 or not re.match(r"^[0-9a-f]{16}/", x[2]):
        # run lines and absent lines
        k = "run or absent line differs" if x[:3] != y[:3] or (x[2].startswith("absent") is False and x != y) else ("absent names blank" if x != y else "same")
        kinds[k] += 1
        if k not in ("same",): samples.setdefault(k, (x, y))
        continue
    named = x[3:5] != y[3:5]
    verdict = x[5:9] == y[5:9]
    ev = "|".join(x[9:]) == "|".join(y[9:])
    k = ("verdict same" if verdict else "VERDICT DIFFERS") + (", evidence same" if ev else ", evidence worded otherwise") + (", names blank" if named else "")
    kinds[k] += 1
    if not verdict or not ev: samples.setdefault(k, ("|".join(x[5:])[:420], "|".join(y[5:])[:420]))
for k, n in kinds.most_common(): print(f"  {n:7,} {k}")
for k, (x, y) in samples.items(): print("  e.g.", k, "\n     whole:", x, "\n     thin: ", y)
