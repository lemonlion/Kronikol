# Random folders of months: what import writes against what the runs were, and against what record writes.
#   python fuzz_import.py <seed> <worlds> [zero]
from synth import *
import shutil, re
seed, N = int(sys.argv[1]), int(sys.argv[2]); ZERO = "zero" in sys.argv
rnd = random.Random(seed)
T = S + "/fuzz-import/%d" % seed; shutil.rmtree(T, ignore_errors=True); os.makedirs(T)
uniq = [0]
def dur():
    if ZERO and rnd.random() < .3: return 0
    uniq[0] += 1
    return round((rnd.randrange(1, 3_000_000) * 10 + 7) / 1e7 + 0, 7)
NAMES = ["Place", "Refund", "Cancel", "List", "Track", "Menu", "Login", "Export", "Search", "Print", "Stock", "Rate"]
truth = {}   # (suite, id) -> {"shards": {fragment path: [attempts in time order]}}
desc = {}
LEGS = ["linux", "windows", "Mac", "a", "b", "zeta", "shard-1", "shard-2", "shard-10"]

def world(w):
    suite = "S%04d" % w
    root = "%s/tree/%s" % (T, suite)
    kind = rnd.choice(["gh", "gh", "ghc", "gitlab", "local", "ado"])
    frag_world = rnd.random() < .6
    layout = rnd.choice(["artifacts", "persistent", "runs-parent", "flat"])
    clock = dt.datetime(2026, 1 + rnd.randrange(11), 1 + rnd.randrange(27), rnd.randrange(24), 0, 0)
    nruns = rnd.randrange(1, 5)
    note = [kind, layout, "frag" if frag_world else "data"]
    base = 9000 + w * 20
    matrix = rnd.random() < .4       # legs run the same tests
    nshards = rnd.choice([1, 1, 2, 2, 3])
    legs = rnd.sample(LEGS, nshards)
    tests = {}
    pool = NAMES[:]
    rnd.shuffle(pool)
    for i, leg in enumerate(legs):
        tests[leg] = pool[:4] if matrix else pool[i * 4:(i * 4) + rnd.randrange(1, 5)]
    for n in range(nruns):
        run = base + n
        ci = gh_ci(run) if kind in ("gh", "ghc") else ado_ci(run) if kind == "ado" else None
        clock += dt.timedelta(hours=rnd.randrange(1, 60))
        tops = []
        for leg in legs:
            folder = {"artifacts": "%s/%d/%s" % (root, run, leg), "persistent": "%s/%s/Reports" % (root, leg), "runs-parent": "%s/%d/runs/%s" % (root, run, leg),
                      "flat": "%s/%s-%d" % (root, leg, run)}[layout]
            ntries = rnd.choice([1, 1, 1, 2, 3])
            t = clock + dt.timedelta(seconds=rnd.randrange(1, 300))
            for k in range(ntries):
                t += dt.timedelta(seconds=rnd.randrange(5, 100))
                which = tests[leg] if k == 0 or rnd.random() < .5 else rnd.sample(tests[leg], rnd.randrange(1, len(tests[leg]) + 1))
                sc = [(x, rnd.choice("PPPPFS"), 0) for x in which]
                sc = [(x, r, 0 if r == "S" else dur()) for x, r, _ in sc]
                id = {"gh": "gh:%d:1" % run, "ghc": "custom:%d:1" % run, "gitlab": "gitlab:%d:1" % run, "ado": "ado:%d:1" % run}.get(kind) or "local:%s:%s" % (t.strftime("%Y%m%dT%H%M%SZ"), sid(leg)[:8])
                # what is on top moves to runs/, as the rotation moves it
                if os.path.exists(folder):
                    files = [f for f in os.listdir(folder) if os.path.isfile(folder + "/" + f)]
                    if files:
                        nm = dirname(open(folder + "/id.txt").read()); k2 = nm; c = 1
                        while os.path.exists(folder + "/runs/" + k2): c += 1; k2 = "%s-%d" % (nm, c)
                        os.makedirs(folder + "/runs/" + k2)
                        for f in files: shutil.move(folder + "/" + f, folder + "/runs/" + k2 + "/" + f)
                rep = report(suite, [id], ci, t, sc)
                write(folder, rep, fragment(suite, id, ci, t, sc) if frag_world else None)
                open(folder + "/id.txt", "w").write(id)
                truth.setdefault((suite, id), {}).setdefault(folder, []).append((t, sc))
            tops.append((folder, id, t, sc))
        # a merge of the run's shards, some or all, written with the tool's rules
        if len(tops) > 1 and rnd.random() < .5:
            some = tops if rnd.random() < .7 else rnd.sample(tops, 2)
            some = sorted(some, key=lambda x: x[2])
            ids = []
            for _, i, _, _ in some:
                if i in ids: ids.remove(i)
                ids.append(i)
            allsc = [s for _, _, _, sc in sorted(some) for s in sc]
            if len(set(allsc)) == len(allsc):   # the merge drops look-alikes; keep the plain case
                write("%s/%s" % (root, rnd.choice(["merged-%d" % run, "%d/Combined" % run, "zz-%d" % run])), report(suite, ids, ci, some[-1][2], allsc, start=min(x[2] for x in some) - dt.timedelta(seconds=30)))
                note.append("merge%d" % len(some))
        if rnd.random() < .15:              # the same artifact downloaded twice
            f = rnd.choice(tops)[0]
            shutil.copytree(f, "%s/copy-of-%d" % (root, run), ignore=shutil.ignore_patterns("runs")); note.append("copy")
    desc[suite] = " ".join(note)

for w in range(N): world(w)

def expected(suite, id, folders):
    # attempts of one folder laid over each other in time, the folders one after another by their fragment's path
    res, att, durs, names = "", "", [], []
    at = None; tries = 1
    for f in sorted(folders, key=lambda f: (f + "/History.run.json").replace("/", "\\")):
        cells = {}
        for t, sc in folders[f]:
            at = max(at or t, t)
            for name, r, s in sc:
                cells[name] = (r, cells[name][1] + 1 if name in cells else 1, s)
        for name, (r, a, s) in cells.items():
            names.append(sid(name)); res += r; att += "-" if a == 1 else str(a); durs.append(round(s * 1000) if s else None)
    return res, att, iso(at), len(folders)

code, out, err = tool(["history", "import", T + "/tree", "--history", T + "/import.jsonl"])
rc, rout, rerr = tool(["history", "record", T + "/tree", "--history", T + "/record.jsonl"])
got = {(l["suite"], l["id"]): l for l in lines(T + "/import.jsonl")}
rec = {(l["suite"], l["id"]): l for l in lines(T + "/record.jsonl")}
bad = {}
for key, folders in truth.items():
    want = expected(*key, folders)
    l = got.get(key)
    have = (l["results"], l["attempts"], l["at"], l["shards"]) if l else None
    # 5.36.4 gave a folded run an order of its own: the same positions, in any order
    def norm(x): return x and (sorted(zip(x[0], x[1])), x[2], x[3])
    if norm(have) != norm(want): bad.setdefault(key[0], []).append("%s\n      want %s\n      have %s" % (key[1], want, have))
for key in got:
    if key not in truth: bad.setdefault(key[0], []).append("extra line %s %s" % (key[1], got[key]["results"]))
nrec = 0
for key, r in rec.items():
    l = got.get(key); nrec += 1
    if "copy" in desc[key[0]]: continue      # record counts a copy as a shard, as it always has
    # partial is judged by what the ledger held, and import adds the runs a record leaves alone
    if l is None or [l[k] for k in ("results", "attempts", "at", "shards", "roster", "durations")] != [r[k] for k in ("results", "attempts", "at", "shards", "roster", "durations")]:
        bad.setdefault(key[0], []).append("record and import differ on %s\n      record %s %s %s %s\n      import %s" % (key[1], r["results"], r["attempts"], r["at"], r["shards"], l and (l["results"], l["attempts"], l["at"], l["shards"])))
print("seed %d: %d worlds, %d runs, import exit %d, record exit %d (%d lines), %d worlds wrong" % (seed, N, len(truth), code, rc, nrec, len(bad)))
print("   ", out.strip().splitlines()[-2][-220:] if out.strip() else "", err.strip()[:300])
if "NORUNS" in os.environ: bad = {s: b for s, b in bad.items() if "runs-parent" not in desc[s]}; print("   wrong, but for the layout runs/<leg>: %d" % len(bad))
for s in sorted(bad)[:6]:
    print("  ", s, desc[s])
    for b in bad[s][:3]: print("     ", b)
    for l in out.splitlines():
        if "\\" + s + "\\" in l or "/" + s + "/" in l: print("       |", l.replace(T.replace("/", "\\"), "")[:230])
