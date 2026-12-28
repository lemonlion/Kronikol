import sys, copy, time
from world import *
def bare(key, v): return [{k: x[k] for k in x if k != 'suite'} for x in v] if key == 'absent' else v
N0, N1 = int(sys.argv[1]), int(sys.argv[2])
d = fresh(f't27-{N0}')
KEYS = ['primary','verdicts','evidence','series','runsSeen','failRate','flipRate','flips','failingEpisodes','failingSince','durationMs','durationP95Ms','durationP95IsRaw','failuresInDegradedRuns','quarantine']
worlds, prep, own, rec1, rec2 = [], [], [], [], []
def strip_ids(files, root, sub):
    out = []
    for f in files:
        r = read(f); r.pop('runIds', None)
        p = f.replace('/cur', f'/{sub}'); write(p, r); out.append(p)
    return out
for seed in range(N0, N1):
    w = World(seed + 50000, f'{d}/{seed}'); r = w.r
    led = f'{w.root}/ledger.jsonl'
    if w.runs == 0: w.runs = 2; w.first = {s: 0 for s in w.suites}
    w.mode = 'stale'; w.kind = r.choice(['gh', 'local']); w.first = {s: 0 for s in w.suites}; w.hist = {}
    if w.mode.startswith('attempt'): w.kind = 'gh'
    w.says = r.random() < 0.6
    os.makedirs(f'{w.root}/hist')
    for n in range(w.runs):
        for i, s in enumerate(w.suites):
            if n < w.first[s]: continue
            w.hist[(n, s)] = w.make(n, s, f'hist/{n}', offset=i * 7)[0]
    w.final, w.recs, w.att1 = {}, {}, {}
    for i, s in enumerate(w.suites):
        files, _ = w.make(w.runs, s, 'cur1', last=True, offset=i * 7)
        w.recs[s] = list(files); w.final[s] = list(files); w.att1[s] = files
        if w.mode.startswith('attempt') and (i == 0 or r.random() < 0.5):
            # the job is run again: whole suite, a new roll of the dice for what failed
            f2, _ = w.make(w.runs, s, 'cur2', last=True, attempt=2, offset=600 + i * 7)
            w.recs[s] += f2
            w.final[s] = (files if w.mode == 'attempt-both' else []) + f2
    old = w.suites[0]
    w.final[old] = list(w.hist[(w.runs - 1, old)]); w.att1[old] = []; w.recs[old] = []; w.says = True
    if not w.says:
        w.final = {s: strip_ids(fs, w.root, 'noids') for s, fs in w.final.items()}
    if any(os.scandir(f'{w.root}/hist')): prep.append((['history','import',f'{w.root}/hist','--history',led],{}))
    else: open(led,'w',newline='\n').write('{"t":"header","historyFormatVersion":1,"generator":"5.37.0"}\n')
    allf = [f for s in w.suites for f in w.final[s]]; r.shuffle(allf)
    prep.append((['merge',*allf,'-o',f'{w.root}/M/M.html'],{}))
    for s in w.suites: own.append((['merge',*[f for f in allf if f in w.final[s]],'-o',f'{w.root}/own-{tag(s)}/M.html'],{}))
    # stage 1: what is recorded when it is read
    which = w.suites if w.mode != 'partrec' else r.sample(w.suites, max(1, len(w.suites) - 1))
    first = [f for s in which for f in (w.att1[s] if w.mode.startswith('attempt') else w.recs[s])]
    second = [f for s in w.suites for f in w.recs[s] if f not in first]
    if w.mode == 'later':
        w.runs += 1; keep = w.runs
        for n in range(keep, keep + 2):
            for i, s in enumerate(w.suites): second += w.make(n, s, f'later/{n}', offset=i * 7)[0]
    rec1.append((['history','import',*first,'--history',led],{}))
    if second: rec2.append((['history','import',*second,'--history',led],{}))
    w.led = led; worlds.append(w)
t = time.time()
for c, x in zip(prep, batch(NEWD, prep, f't27n-{N0}')):
    if x[0]: print('PREP', x[0], c[0][:3], x[1][-500:], x[2][-500:])
for c, x in zip(own, batch(BASED, own, f't27b-{N0}')):
    if x[0]: print('OWN', x[0], c[0][:3], x[2][-500:])
print('prep', time.time() - t)
Q = ['--json','--limit','1000','--max-bytes','9999999']
def compare(stage):
    AB, AN = [], []
    for w in worlds:
        for s in w.suites:
            AB += [(['query','history',f'{w.root}/own-{tag(s)}/M.json','--history',w.led,*Q],{}), (['history','gate',f'{w.root}/own-{tag(s)}/M.json','--history',w.led,'--fail-on','new-failures,flaky,duration-regression'],{})]
            AN += [(['query','history',f'{w.root}/M/M.json','--history',w.led,'--suite',s or '(no suite)',*Q],{}), (['history','gate',f'{w.root}/M/M.json','--history',w.led,'--fail-on','new-failures,flaky,duration-regression','--suite',s or '(no suite)'],{})]
    RB, RN = batch(BASED, AB, f't27qb-{N0}'), batch(NEWD, AN, f't27qn-{N0}')
    k = diffs = 0
    for w in worlds:
        for s in w.suites:
            qb, gb, qn, gn = RB[k], RB[k+1], RN[k], RN[k+1]; k += 2
            head = f'{stage} seed={w.seed} {w.mode} {w.kind} says={w.says} shards={w.shards[s]} suite={s}'
            if qb[0] != qn[0]:
                if 'No suite' in qn[2]: continue
                diffs += 1; print(head, 'EXIT', qb[0], qn[0], qn[2][:300]); continue
            if gb[0] != gn[0]: diffs += 1; print(head, 'GATE', gb[0], gn[0], '\n  B', gb[1][-700:], '\n  N', gn[1][-700:])
            if qb[0]: continue
            jb, jn = json.loads(qb[1]), json.loads(qn[1])
            def rows(j):
                out = {}
                for it in j['items']: out.setdefault(it['stableId'], []).append({x: it.get(x) for x in KEYS})
                return out
            a, b = rows(jb), rows(jn)
            hb, hn = jb['history'], jn['history']
            msgs = []
            if a != b:
                for sid_ in sorted(set(a) | set(b)):
                    if a.get(sid_) != b.get(sid_): msgs.append(f'   ROW own {a.get(sid_)}\n       new {b.get(sid_)}'); break
            for key in ('summary','runsRecorded','coldStart','partial','previousFullCount','pace','degraded','counts','newDependencies','behaviourVerdicts','absent'):
                if hb[key] != bare(key, hn[key]): msgs.append(f'   {key}: own {hb[key]} | new {hn[key]}')
            if msgs:
                diffs += 1; print(head, 'own run', hb['runId'], 'new run', hn['runId']); print('\n'.join(m[:700] for m in msgs[:3]))
    print(stage, 'worlds', len(worlds), 'diffs', diffs)
compare('unrecorded')
for c, x in zip(rec1, batch(NEWD, rec1, f't27r1-{N0}')):
    if x[0]: print('REC1', x[0], x[1][-400:], x[2][-300:])
compare('recorded-1')
for c, x in zip(rec2, batch(NEWD, rec2, f't27r2-{N0}')):
    if x[0]: print('REC2', x[0], x[1][-400:], x[2][-300:])
compare('recorded-2')
print('done', time.time() - t)
