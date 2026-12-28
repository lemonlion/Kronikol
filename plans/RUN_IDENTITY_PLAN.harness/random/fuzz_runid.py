# One run in random folders, imported under a given id: the line must hold each shard once, with its attempts, whatever ids the parts had.
#   python fuzz_runid.py <seed> <worlds>
from synth import *
import shutil
from concurrent.futures import ThreadPoolExecutor
seed, N = int(sys.argv[1]), int(sys.argv[2])
NAMES = ["Place", "Refund", "Cancel", "List", "Track", "Menu", "Login", "Export", "Search"]
def world(w):
    rnd = random.Random(seed * 1000 + w); T = S + "/fuzz-runid/%d-%d" % (seed, w); shutil.rmtree(T, ignore_errors=True); os.makedirs(T)
    def dur(): return round((rnd.randrange(1, 3_000_000) * 10 + 7) / 1e7, 7)
    kind = rnd.choice(["gh", "gitlab", "local"]); old = rnd.random() < .4; frag = rnd.random() < .5; n = rnd.randrange(1, 4); t0 = dt.datetime(2026, 12, 7, 10)
    legs = rnd.sample(["linux", "windows", "mac"], n); want = {}; tops = []; earlier = rnd.randrange(0, 3); note = [kind, "old" if old else "new", "fragments" if frag else "data", "%d shards" % n]
    layout = rnd.choice(["sub", "sub", "top"]) if n == 1 else "sub"
    for i, leg in enumerate(legs):
        folder = T + "/art" + ("" if layout == "top" else "/" + leg)
        ids = lambda t, run: {"gh": "gh:%d:1" % run, "gitlab": "gitlab:%d:1" % run}.get(kind) or "local:%s:%s" % (t.strftime("%Y%m%dT%H%M%SZ"), sid(leg)[:8])
        tests = NAMES[i * 3:i * 3 + 3]
        for k in range(earlier):                    # runs of other days the folder keeps
            t = t0 - dt.timedelta(days=3 - k, seconds=i); sc = [(x, rnd.choice("PF"), dur()) for x in tests]; id = ids(t, 9000 + k); ci = gh_ci(9000 + k) if kind == "gh" else None
            write(folder + "/runs/" + dirname(id), report("Shop", None if old else [id], ci, t, sc), fragment("Shop", id, ci, t, sc) if frag else None)
        t = t0 + dt.timedelta(seconds=rnd.randrange(1, 900) + i); sc = [(x, rnd.choice("PPF"), dur()) for x in tests]; id = ids(t, 9007); ci = gh_ci(9007) if kind == "gh" else None
        write(folder, report("Shop", None if old else [id], ci, t, sc), fragment("Shop", id, ci, t, sc) if frag else None); want[folder] = sc; tops.append((folder, id, t, sc, ci))
    if n > 1 and rnd.random() < .6:
        o = sorted(tops, key=lambda x: x[2]); i2 = []
        for x in o:
            if x[1] in i2: i2.remove(x[1])
            i2.append(x[1])
        write(T + "/art/Combined", report("Shop", None if old else i2, tops[0][4], o[-1][2], [s for x in sorted(tops) for s in x[3]], start=o[0][2] - dt.timedelta(seconds=30))); note.append("merge")
    c, out, err = tool(["history", "import", T + "/art", "--run-id", "release:7", "--history", T + "/h.jsonl"]); L = lines(T + "/h.jsonl")
    res = "".join(r for f in sorted(want) for _, r, _ in want[f])
    ok = c == 0 and len(L) == 1 and sorted(L[0]["results"]) == sorted(res) and L[0]["shards"] == n and L[0]["id"] == "release:7"
    return w, ok, ", ".join(note), c, [(l["id"], l["results"], l["shards"]) for l in L], res, (out + err).replace(T.replace("/", "\\"), "")
bad = 0
with ThreadPoolExecutor(3) as pool:
    for w, ok, note, c, L, res, out in pool.map(world, range(N)):
        if not ok:
            bad += 1
            if bad <= 5: print("world", w, note, "exit", c, "\n   want", res, "have", L, "\n   ", out[:600].replace("\n", "\n    "))
print("%d worlds, %d wrong" % (N, bad))
