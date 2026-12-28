# Months of artifacts from two libraries, 5.35.2's (which says no id) and this one's, each shard with its fragment or as a data file alone.
#   python fuzz_mixed.py <seed> <worlds>
# Every world is a suite: what record writes of the folder and what import does must be the same lines, byte for byte, wherever every
# report that does not say its id has its fragment; and with data files alone, on Actions, the same results.
from synth import *
import shutil
seed, N = int(sys.argv[1]), int(sys.argv[2]); rnd = random.Random(seed)
T = S + "/fuzz-mixed/%d" % seed; shutil.rmtree(T, ignore_errors=True); os.makedirs(T)
def dur(): return round((rnd.randrange(1, 3_000_000) * 10 + 7) / 1e7, 7)
NAMES = ["Place", "Refund", "Cancel", "List", "Track", "Menu", "Login", "Export", "Search", "Print", "Stock", "Rate"]
desc = {}; refused = {}
def world(w):
    suite = "M%04d" % w; root = "%s/tree/%s" % (T, suite)
    kind = rnd.choice(["gh", "ghc", "gitlab", "ado", "gitlab", "local"]); nruns = rnd.randrange(1, 7); base = 9000 + w * 20
    clock = dt.datetime(2026, 1 + rnd.randrange(11), 1 + rnd.randrange(20), 10); upgraded = rnd.randrange(0, nruns + 1)
    pool = NAMES[:]; rnd.shuffle(pool); nsh = rnd.choice([1, 2, 3]); note = [kind, "upgraded at %d of %d" % (upgraded, nruns), "%d shards" % nsh]
    legs = rnd.sample(["linux", "windows", "Mac", "a", "zeta", "runs"], nsh)
    attempts = {}
    for n in range(nruns):
        old = n < upgraded; run = base + n
        for attempt in range(1, rnd.choice([1, 1, 1, 2, 3]) + 1 if kind == "gh" else 2):
            clock += dt.timedelta(hours=rnd.randrange(1, 30)); ci = gh_ci(run, attempt) if kind in ("gh", "ghc") else ado_ci(run) if kind == "ado" else None
            tops = []; those = legs if attempt == 1 else rnd.sample(legs, rnd.randrange(1, nsh + 1))
            for i, leg in enumerate(legs):
                if leg not in those: continue
                t = clock + dt.timedelta(seconds=rnd.randrange(1, 600))
                tests = pool[i * 4:i * 4 + 4]
                if rnd.random() < .15: tests = tests[:1]      # a filtered run, or a run of one test
                sc = [(x, r, 0 if r == "S" else dur()) for x, r in ((x, rnd.choice("PPPPFS")) for x in tests)]
                id = {"gh": "gh:%d:%d" % (run, attempt), "ghc": "custom:%d" % run, "gitlab": "gitlab:%d:1" % run, "ado": "ado:%d:1" % run}.get(kind) or "local:%s:%s" % (t.strftime("%Y%m%dT%H%M%SZ"), sid(leg)[:8])
                folder = "%s/%02d-%d/%s/Reports" % (root, n, attempt, leg)
                write(folder, report(suite, None if old else [id], ci, t, sc), fragment(suite, id, ci, t, sc)); tops.append((folder, id, t, sc))
            if len(tops) > 1 and rnd.random() < .6:
                some = sorted(tops, key=lambda x: x[2]); ids = []
                for _, i, _, _ in some:
                    if i in ids: ids.remove(i)
                    ids.append(i)
                if old: ids = []                             # shards that do not say and agree: the merge says nothing
                allsc = [s for _, _, _, sc in sorted(tops) for s in sc]
                if len(set(allsc)) == len(allsc):
                    write("%s/%02d-%d/%s" % (root, n, attempt, rnd.choice(["Combined", "zz", "merged"])), report(suite, ids, ci, some[-1][2], allsc, start=min(x[2] for x in some) - dt.timedelta(seconds=30))); note.append(("old" if old else "new") + " merge")
    desc[suite] = ", ".join(note)
for w in range(N): world(w)
rc, rout, rerr = tool(["history", "record", T + "/tree", "--history", T + "/record.jsonl"])
code, out, err = tool(["history", "import", T + "/tree", "--history", T + "/import.jsonl"])
def by(path):
    d = {}
    for l in lines(path): d.setdefault(l["suite"], []).append(l)
    return d
a, b = by(T + "/record.jsonl"), by(T + "/import.jsonl"); bad = []
for s in desc:
    if a.get(s) != b.get(s): bad.append(s)
print("seed %d: %d worlds, record exit %d %d lines, import exit %d %d lines, %d worlds differ" % (seed, N, rc, sum(map(len, a.values())), code, sum(map(len, b.values())), len(bad)))
print("   ", err.strip()[:300])
for s in bad[:8]:
    print("  ", s, desc[s])
    x, y = a.get(s, []), b.get(s, [])
    show = lambda l: (l["id"], l["results"], l["attempts"], l["at"], l["shards"], "partial %s" % l["partial"])
    for l in x:
        if l not in y: print("      record only", show(l))
    for l in y:
        if l not in x: print("      import only", show(l))
    if sorted(map(str, x)) == sorted(map(str, y)): print("      the same lines in another order:", [l["id"] for l in x], [l["id"] for l in y])
    for l in out.splitlines():
        if "\\" + s + "\\" in l and ("left out" in l or "not imported" in l): print("       |", l.replace(T.replace("/", "\\"), "")[:230])
