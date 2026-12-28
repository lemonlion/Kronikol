# Which earlier runs a reading takes, against an oracle written from the plan's sections 5.3, 5.4 and 5.7 and not from the code: ledgers made by
# hand with attempts in any order and number, two streams, lines twice, lines cut short, pruned and shuffled; reports of one run or of several.
#   python fuzz_prior.py <seed> <cases>
from synth import *
import shutil
from concurrent.futures import ThreadPoolExecutor
seed, N = int(sys.argv[1]), int(sys.argv[2])
T = S + "/fuzz-prior/%d" % seed; shutil.rmtree(T, ignore_errors=True); os.makedirs(T)
SC = ["Place", "Menu"]; ids2 = [sid(x) for x in SC]; H = rhash("Shop", ids2)
HEAD = [json.dumps({"t": "header", "historyFormatVersion": 1, "generator": "5.35.2"}), json.dumps({"t": "roster", "hash": H, "suite": "Shop", "ids": ids2, "slots": [0, 0], "names": SC, "features": ["Orders"] * 2, "sources": [None] * 2})]
def line(id, at, branch, res="PP"):
    return json.dumps({"t": "run", "id": id, "suite": "Shop", "partial": False, "at": iso(at), "branch": branch, "commit": None, "provider": None, "url": None, "shards": 1, "roster": H, "results": res, "attempts": "--", "durations": [100, 30]}, separators=(",", ":"))
def attempt(id):
    p = id.split(":"); return (p[1], int(p[2])) if p[0] == "gh" and len(p) == 3 and p[2].isdigit() else None
def oracle(L, own, at, stream, window):
    newest = own[-1]; me = attempt(newest); seen = set(); runs = []
    for id, t, b in L:                               # a line twice counts once, where it was first
        if id not in seen: seen.add(id); runs.append((id, t, b))
    def earlier(id): a = attempt(id); return me and a and a[0] == me[0] and a[1] < me[1]
    def later(id): a = attempt(id); return me and a and a[0] == me[0] and a[1] > me[1]
    ends = [i for i, r in enumerate(runs) if r[0] == newest or earlier(r[0])]
    before = [r for r in runs[:ends[0] if ends else len(runs)] if r[2] == stream and r[0] not in own and not later(r[0])]
    take = before[-window:] if window else before
    if take and all(r[1] > at for r in take): take = [r for r in before if r[1] <= at]; take = take[-window:] if window else take
    return [r[0] for r in take]
def case(c):
    rnd = random.Random(seed * 100000 + c); t = dt.datetime(2026, 11, 1, 10); runs = []
    for n in range(rnd.randrange(1, 14)):
        t += dt.timedelta(hours=rnd.randrange(1, 60)); k = rnd.random(); b = "main" if rnd.random() < .75 else "feature"
        if k < .6:
            for a in range(1, rnd.choice([1, 1, 2, 3, 11]) + 1): runs.append(("gh:%d:%d" % (9000 + n, a), t + dt.timedelta(minutes=20 * a), b))
        else: runs.append((rnd.choice(["gitlab:%d:1", "custom-%d", "local:20261101T100000Z:%08d", "ado:%d:1"]) % (9000 + n), t, b))
    target = rnd.choice(runs); own = [target[0]]
    if rnd.random() < .3:
        others = [r for r in runs if r[0] != target[0]]
        for r in rnd.sample(others, min(len(others), rnd.randrange(1, 3))): own.insert(0, r[0])
    L = [r for r in runs if rnd.random() > .12]      # some never recorded
    if rnd.random() < .5: L = [r for r in L if r[0] != target[0]]
    k = rnd.random()
    if k < .3: rnd.shuffle(L)
    elif k < .6:
        for _ in range(rnd.randrange(1, 4)):
            if len(L) > 1: i = rnd.randrange(len(L) - 1); L[i], L[i + 1] = L[i + 1], L[i]
    if rnd.random() < .3 and L: L = L[rnd.randrange(len(L)):]    # pruned
    for _ in range(rnd.randrange(0, 3)):
        if L: L.insert(rnd.randrange(len(L) + 1), rnd.choice(L)) # merge=union
    body = [line(*r) for r in L]
    if rnd.random() < .3:                            # another run's line, cut short by a killed writer
        body.insert(rnd.randrange(len(body) + 1), line("gitlab:7:1", t, "main")[:rnd.randrange(60, 200)])
    d = "%s/%d" % (T, c); os.makedirs(d); open(d + "/h.jsonl", "w", encoding="utf-8", newline="\n").write("\n".join(HEAD + body) + "\n")
    window = rnd.choice([1, 2, 3, 5, 50]); stream = "main" if rnd.random() < .8 else "feature"
    ci = gh_ci(*[int(x) for x in target[0].split(":")[1:]], branch=target[2]) if target[0].startswith("gh:") else None
    write(d + "/r", report("Shop", own, ci, target[1], [("Place", "F", .1), ("Menu", "P", .03)]))
    want = oracle(L, own, target[1], stream, window)
    code, out, err = tool(["query", "history", d + "/r", "s0", "--json", "--history", d + "/h.jsonl", "--window", str(window), "--branch", stream])
    try: j = json.loads(out); item = (j.get("items") or j.get("data", {}).get("items") or [j])[0]; have = [p["runId"] for p in item["runs"]][:-1]
    except Exception as e: return c, "no answer: %s %s %s" % (e, out[:200], err[:200])
    return c, None if have == want else "window %d stream %s own %s\n    ledger %s\n    want %s\n    have %s" % (window, stream, own, [(r[0], r[2], iso(r[1])[5:16]) for r in L], want, have)
bad = 0
with ThreadPoolExecutor(3) as pool:
    for c, wrong in pool.map(case, range(N)):
        if wrong:
            bad += 1
            if bad < 6: print("case", c, wrong)
print("%d cases, %d wrong" % (N, bad))
