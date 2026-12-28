import sys, random
from collections import Counter
from batch import *
N0, N1 = int(sys.argv[1]), int(sys.argv[2])
d = fresh(f't15-{N0}')
def rowsof(path):
    r = read(path); out = Counter()
    for f in r['features']:
        for s in f['scenarios']:
            out[(f.get('suite') or r.get('suite') or None, f['name'], s['name'], s['result'], round(s.get('durationSeconds') or 0, 5), s.get('errorMessage'), s.get('attempt'))] += 1
    return out
def unsuited(c):
    o = Counter()
    for k, n in c.items(): o[k[1:]] += n
    return o
stage1, stage2, worlds = [], [], []
for seed in range(N0, N1):
    r = random.Random(seed); root = f'{d}/{seed}'
    pool = ['A.Tests', 'B.Tests', 'C.Tests'] + ([None] if r.random() < 0.5 else [])
    suites = r.sample(pool, r.randint(2, len(pool)))
    shards = []
    for s in suites:
        for k in range(r.choice([1, 1, 2])):
            feats = {}
            for i in range(r.randint(1, 5)):
                f, n = r.choice(['F', 'G']), r.choice(['x', 'y', 'z'])
                res = r.choice(['Passed', 'Skipped', 'Skipped', 'Failed'])
                dur = 0 if res == 'Skipped' else r.choice([0.1025, 0.143, 0.2, 0.3])   # the first two lose a tick when they are read as merges until 5.36.5 read them
                feats.setdefault(f, []).append(scen(f't{r.randint(0, 9)}' if r.random() < 0.4 else f'{s}-{k}-{i}', n, res, dur, r.choice(['e1', 'e2']) if res == 'Failed' else None))
            p = write(f'{root}/s{len(shards)}/TestRunReport.json', report(s, [feat(f, x) for f, x in feats.items()], run_ids=['gh:1:1'], ci=gh(1)))
            shards.append((s, p))
    w = type('W', (), {})(); w.seed, w.shards, w.root, w.r, w.suites = seed, shards, root, r, suites
    allp = [p for _, p in shards]; r.shuffle(allp)
    sub = r.sample(allp, r.randint(1, len(allp)))
    w.sub = sub
    stage1 += [('new', ['merge', *allp, '-o', f'{root}/all/M.html', '--no-json'.replace('--no-json', '--schema')]), ('new', ['merge', *sub, '-o', f'{root}/part/M.html']), ('old', ['merge', *allp, '-o', f'{root}/old/M.html'])]
    rest = [p for p in allp if p not in sub]
    m1 = [f'{root}/part/M.json', *rest, *r.sample(allp, r.randint(0, len(allp)))]; r.shuffle(m1)
    some = r.sample(allp, r.randint(0, len(allp)))
    m2 = [f'{root}/old/M.json', *allp]; r.shuffle(m2)
    m3 = [f'{root}/old/M.json', *some]; r.shuffle(m3)
    w.some = some; w.m = (m1, m2, m3)
    stage2 += [['merge', *m1, '-o', f'{root}/m1/M.html'], ['merge', *m2, '-o', f'{root}/m2/M.html'], ['merge', *m3, '-o', f'{root}/m3/M.html'], ['merge', f'{root}/m1/M.json', f'{root}/all/M.json', *r.sample(allp, 1), '-o', f'{root}/m4/M.html']]
    worlds.append(w)
import threading
o = {}
def go(n, t): o[n] = batch(t, [(c, {}) for k, c in stage1 if k == n], f't15{n}-{N0}')
ts = [threading.Thread(target=go, args=a) for a in (('new', NEWD), ('old', BASED))]; [t.start() for t in ts]; [t.join() for t in ts]
for n in o:
    for x in o[n]:
        if x[0]: print('S1', n, x[0], x[2][-300:])
# a tick lost, as merges until 5.36.5 lost them: seconds times ten million, cut, once or once more for a merge of a merge
def cut(seconds): return int(seconds * 10000000) / 10000000
assert cut(0.1025) != 0.1025 and cut(0.143) != 0.143 and cut(0.2) == 0.2
for w in worlds:
    if w.r.random() < 0.5:
        p = f'{w.root}/old/M.json'; j = read(p)
        for f in j['features']:
            for s in f['scenarios']:
                if s.get('durationSeconds'):
                    for _ in range(w.r.randint(0, 2)): s['durationSeconds'] = cut(s['durationSeconds'])
        write(p, j)
for c, x in zip(stage2, batch(NEWD, [(c, {}) for c in stage2], f't15s2-{N0}')):
    if x[0]: print('S2', x[0], x[2][-300:])
bad = Counter()
for w in worlds:
    allm = rowsof(f'{w.root}/all/M.json')
    # what the plan says a merge holds: suite by suite, as many of each as the fullest shard
    want = Counter()
    for s in w.suites:
        best = Counter()
        for su, p in w.shards:
            if su == s: best |= rowsof(p)
        want += best
    if allm != want: bad['all'] += 1; print(w.seed, 'ALL', allm - want, want - allm)
    for name in ('m1', 'm2', 'm4'):
        got = rowsof(f'{w.root}/{name}/M.json')
        if got != want:
            bad[name] += 1
            if bad[name] <= 4: print(w.seed, name, 'extra', dict(got - want), 'lost', dict(want - got), '\n    inputs', [i.replace(w.root, '') for i in w.m[{'m1':0,'m2':1}.get(name, 0)]])
    got, wu = unsuited(rowsof(f'{w.root}/m3/M.json')), unsuited(want)
    if got != wu:
        bad['m3'] += 1
        if bad['m3'] <= 8: print(w.seed, 'm3 (old merge and some of its shards)', 'extra', dict(got - wu), 'lost', dict(wu - got), 'given', [(s, p.replace(w.root, '')) for s, p in w.shards if p in w.some], 'suites', w.suites)
print('worlds', len(worlds), 'bad', dict(bad))
