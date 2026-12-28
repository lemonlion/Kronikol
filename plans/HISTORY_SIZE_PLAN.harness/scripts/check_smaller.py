"""Whether a ledger's smaller lines (probe smaller) say all that the lines they were made from said, checked apart from Kronikol.

usage: check_smaller.py LEDGER SMALLER [aside]     aside: the runs were recorded again by another version, so who recorded one is not compared

Every run of both files is read out in full, whichever form its lines are in: its scenarios' names, results, attempts, durations,
counts, fingerprints and errors, and the calls behind every fingerprint, its own and its bridges'. Then the two are compared, and
the key of every call and every call set is checked to be the hash of what it holds. shapeOrdered is left out of the comparison, as R2 leaves it out of a
line unless the run asked for reorders.
"""
import hashlib
import json
import sys


# The fingerprint of no calls says all there is to say of them, so no line has to.
NO_CALLS = hashlib.sha256(b"").hexdigest()[:8]


def runs_of(path):
    rosters, shapes, names, calls, sets, runs = {}, {}, {}, {}, {NO_CALLS: []}, []
    for raw in open(path, "rb"):
        o = json.loads(raw)
        if o["t"] == "shapes":
            shapes[o["hash"]] = o["calls"]
        elif o["t"] == "sets":
            calls.update(o.get("calls", {}))
            sets.update(o.get("sets", {}))
        elif o["t"] == "scenarios":
            names.update({i: (n, f) for i, n, f in zip(o["ids"], o["names"], o["features"], strict=True)})
        elif o["t"] == "roster":
            rosters[o["hash"]] = o
        elif o["t"] == "run":
            runs.append(o)

    def calls_of(prints, hash_, call_sets):
        if prints is None:
            return None
        if call_sets is not None:
            return [sorted(shapes[hash_][c] for c in s) for s in call_sets]
        return [sorted(calls[c] for c in sets[p]) if p in sets else None for p in prints]

    for o in runs:
        r = rosters[o["roster"]]
        n = len(r["ids"])
        row = {k: v for k, v in o.items() if k not in ("callSets", "shapes", "shapeOrdered", "attempts", "errors", "errorText", "bridge")}
        if "shapeSet" in o:
            row.setdefault("shapeVersion", 1)  # a line from before the rule was recorded was made by rule 1, and Kronikol writes it so
        row["ids"] = r["ids"]
        row["whose"] = list(zip(r["names"], r["features"])) if any(r.get("names") or []) else [names[i] for i in r["ids"]]
        row["attempts"] = o.get("attempts") or "-" * n
        row["errors"] = [o["errorText"][e] if e else None for e in o["errors"]] if o.get("errors") else [None] * n
        row["calls made"] = calls_of(o.get("shapeSet"), o.get("shapes"), o.get("callSets"))
        row["bridge"] = {k: ({m: v for m, v in b.items() if m not in ("callSets", "shapes", "ordered")}, calls_of(b.get("set"), b.get("shapes"), b.get("callSets")))
                         for k, b in o.get("bridge", {}).items()}
        yield row
    yield calls, sets


def main(whole, smaller, aside=None):
    a, b = list(runs_of(whole))[:-1], list(runs_of(smaller))
    if aside:
        for row in [*a, *b[:-1]]:
            row.pop("generator", None)
    (calls, sets), b = b[-1], b[:-1]
    same = gained = other = 0
    for x, y in zip(a, b, strict=True):
        if x == y:
            same += 1
        # A run from before 3.17.0 recorded no calls. One whose fingerprint a later run shares made the same calls, so the
        # smaller form names them.
        elif {**x, "calls made": 0} == {**y, "calls made": 0} and x["calls made"] and all(c is None or c == d for c, d in zip(x["calls made"], y["calls made"], strict=True)):
            gained += 1
        else:
            other += 1
    hash8 = lambda text: hashlib.sha256(text.encode()).hexdigest()[:8]
    unlike = sum(hash8("\n".join(sorted({calls[c] for c in v}, key=lambda c: c.encode("utf-16-be")))) != k for k, v in sets.items()) + sum(hash8(t) != k for k, t in calls.items())
    print(f"{whole.split('/')[-1]}: {same:,} runs read the same from the smaller lines, {gained:,} the same with calls they had not recorded, {other:,} otherwise; "
          f"{len(calls):,} calls and {len(sets) - 1:,} call sets with one in it, {unlike:,} of them under a key that is not the hash of what they hold")


if __name__ == "__main__":
    main(*sys.argv[1:4])
