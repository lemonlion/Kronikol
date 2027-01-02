"""The contest as #181 has it: two tests claim the call's data, its own and one other running at that moment ("the sweep").
Every such pair in the run is tried. The rule: give the call to the claimant whose request the calling service was handling,
when exactly one claimant has one. Graded on the true test, by whether the call was made inside its test's own request."""
import sys, collections
sys.path.insert(0, sys.argv[1])
from grade import load, SUT
for p in sys.argv[2:]:
    windows, cs = load(p)
    own = collections.defaultdict(list)
    for c in cs:
        if c["service"] == SUT and c["caller"] == "Caller" and c["truth"] and c["answered"]: own[c["truth"]].append(c)
    inside = lambda test, c: any(q["t"] <= c["t"] and q["u"] >= c["u"] for q in own[test])
    tally = collections.Counter(); outside_own = 0; n = 0
    for c in cs:
        if c["caller"] != SUT or not c["truth"]: continue
        rivals = [i for i, w in windows.items() if i != c["truth"] and w[0] <= c["t"] <= w[1]]
        if not rivals: continue
        n += 1; mine = inside(c["truth"], c); outside_own += not mine
        for r in rivals:
            his = inside(r, c)
            tally["right" if mine and not his else "wrong" if his and not mine else "left: both have one" if mine else "left: neither has one"] += 1
    total = sum(tally.values()) or 1
    print(p.replace("\\", "/").split("/")[-1][:-5], f"{n} calls, {total} contests:", {k: f"{v} ({100*v/total:.1f}%)" for k, v in tally.most_common()}, f"| calls not made inside their own test's request: {outside_own}")
