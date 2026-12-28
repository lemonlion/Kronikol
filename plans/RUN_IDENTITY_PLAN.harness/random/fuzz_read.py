# Random weeks of one suite: pushes, pull requests, re-runs of a part or of all, local shards; every report read when it ended, right after
# it was recorded, and at the end of the week, in a ledger with lines twice and compacted as well. The reading must never move.
#   python fuzz_read.py <first seed> <worlds>
from synth import *
import shutil, re
from concurrent.futures import ThreadPoolExecutor
first, N = int(sys.argv[1]), int(sys.argv[2])
NAMES = ["Place", "Refund", "Cancel", "List", "Track", "Menu", "Login", "Export"]
def reading(exit, out, err):
    h = [l for l in out.splitlines() if l.startswith("history: ")]; n = re.findall(r"^(new-failures|already-failing|flaky): (\d+)", out, re.M)
    return exit, h[0][9:] if h else out + err, tuple(n)
def world(seed):
    rnd = random.Random(seed); T = S + "/fuzz-read/%d" % seed; shutil.rmtree(T, ignore_errors=True); os.makedirs(T); h = T + "/h.jsonl"; bad = []; suite = "Shop"
    kind = rnd.choice(["gh", "gh", "gh", "ghc", "gitlab", "local"]); shards = [NAMES[:4], NAMES[4:]] if rnd.random() < .7 else [NAMES]
    window = rnd.choice(["1", "2", "3", "50", "50"]); clock = dt.datetime(2026, 12, 1, 10); state = {n: "P" for n in NAMES}; kept = []; run = 9000; last = {}
    log = ["seed %d kind %s shards %d window %s" % (seed, kind, len(shards), window)]
    def gate(path, env, ledger): return reading(*tool(["history", "gate", path, "--history", ledger, "--window", window], env))
    for e in range(rnd.randrange(5, 10)):
        clock += dt.timedelta(hours=rnd.randrange(1, 40)); rerun = kind == "gh" and last and rnd.random() < .4
        if rerun:
            r = rnd.choice(list(last)); attempt, base, files = last[r]; attempt += 1; those = [i for i in range(len(shards)) if rnd.random() < .6] or [0]
        else:
            run += 1; r = run; attempt, files, those = 1, {}, range(len(shards)); base = "main" if kind in ("gh", "ghc") and rnd.random() < .25 else None
            for n in NAMES:
                if rnd.random() < .25: state[n] = "F" if state[n] == "P" else "P"
        files = dict(files); branch = "%d/merge" % r if base else "main"; ci = gh_ci(r, attempt, branch) if kind in ("gh", "ghc") else None; env = ghenv(r, attempt, branch, base) if ci else {}
        folder = "%s/%d-%d" % (T, r, attempt); parts = []
        for i in those:
            t = clock + dt.timedelta(seconds=rnd.randrange(1, 500)); sc = [(n, state[n] if rnd.random() > .1 else rnd.choice("PF"), round((rnd.randrange(100, 200) * 10000 + rnd.randrange(9999)) / 1e7, 7)) for n in shards[i]]
            id = {"gh": "gh:%d:%d" % (r, attempt), "ghc": "custom:%d" % r, "gitlab": "gitlab:%d:1" % r}.get(kind) or "local:%s:%s" % (t.strftime("%Y%m%dT%H%M%SZ"), sid(str(i))[:8])
            write("%s/s%d" % (folder, i), report(suite, [id], ci, t, sc), fragment(suite, id, ci, t, sc)); files[i] = "%s/s%d" % (folder, i); parts.append(files[i])
        reads = []
        for p in parts: reads.append((p, p))
        if len(files) > 1:
            os.makedirs(folder + "/m"); order = list(files.values()); rnd.shuffle(order); c, o, er = tool(["merge"] + [p + "/TestRunReport.json" for p in order] + ["-o", folder + "/m/Combined.html"], env)
            m = [f for f in os.listdir(folder + "/m") if f in ("Combined.json", "Combined.krkl")]
            if c or not m: bad.append("merge failed: %s %s" % (o[-200:], er[-300:])); continue
            reads.append((folder + "/m/" + m[0],) * 2)
        d = folder + "/d"; os.makedirs(d); shutil.copy(parts[0] + "/TestRunReport.json", d); reads.append((d, d))
        if not os.path.exists(h): tool(["history", "init", "--history", h])
        before = {p: gate(p, env, h) for p, _ in reads}
        recorded = not (base and rnd.random() < .5)
        if recorded:
            c, o, er = tool(["history", "record"] + (parts if rnd.random() < .5 else parts[::-1]) + ["--history", h], env)
            if c: bad.append("record: " + o + er)
        log.append("%s-%d %s %s%s" % (r, attempt, "pull request" if base else "push", ",".join(map(str, those)), "" if recorded else " never recorded"))
        for p, _ in reads:
            now = gate(p, env, h)
            if now != before[p]: bad.append("%s moved at the record\n      %s\n      %s" % (p.replace(T, ""), before[p], now))
            if recorded: kept.append((p, env, before[p]))
        last[r] = (attempt, base, files)
    # the end of the week; then with some lines there twice, and compacted
    text = open(h, encoding="utf-8").read(); L = text.splitlines(); runs = [l for l in L if '"t":"run"' in l]
    for name, body in (("at the end", None), ("with lines twice", "\n".join(L + rnd.sample(runs, min(3, len(runs)))) + "\n"), ("compacted", "compact")):
        x = "%s/%s.jsonl" % (T, name.split()[-1]); open(x, "w", encoding="utf-8", newline="\n").write(body if body and body != "compact" else open(T + "/twice.jsonl", encoding="utf-8").read() if body else text)
        if body == "compact": tool(["history", "compact", "--history", x])
        for p, env, was in kept if body is None else rnd.sample(kept, min(3, len(kept))):
            now = gate(p, env, x)
            if now != was: bad.append("%s moved %s\n      %s\n      %s" % (p.replace(T, ""), name, was, now))
    return seed, len(kept), log, bad
total = 0
with ThreadPoolExecutor(int(os.environ.get("POOL", "3"))) as pool:
    for seed, n, log, bad in pool.map(world, range(first, first + N)):
        total += n
        if bad:
            print("; ".join(log)); [print("   ", b[:700]) for b in bad[:4]]
print("%d worlds, %d reports read" % (N, total))
