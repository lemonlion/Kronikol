import sys
from world import *
def bare(key, v): return [{k: x[k] for k in x if k != 'suite'} for x in v] if key == 'absent' else v
N0, N1 = int(sys.argv[1]), int(sys.argv[2])
d = fresh(f't05-{N0}')
KEYS = ['primary','verdicts','evidence','series','runsSeen','failRate','flipRate','flips','failingEpisodes','failingSince','durationMs','durationP95Ms','durationP95IsRaw','failuresInDegradedRuns','quarantine','newCalls','goneCalls']
worlds = []
prep, stage2, asks = [], [], []
for seed in range(N0, N1):
    w = World(seed, f'{d}/{seed}')
    r = w.r
    led = f'{w.root}/ledger.jsonl'
    for n in range(w.runs):
        for i, s in enumerate(w.suites):
            if n < w.first[s]: continue
            if r.random() < 0.05: continue
            w.make(n, s, f'hist/{n}', offset=i * 7)
    os.makedirs(f'{w.root}/hist', exist_ok=True)
    cur = {}
    for i, s in enumerate(w.suites): cur[s] = w.make(w.runs, s, 'cur', last=True, offset=i * 7, drop=0.1 if r.random() < 0.3 else 0)
    if any(os.scandir(f'{w.root}/hist')): prep.append((['history', 'import', f'{w.root}/hist', '--history', led], {}))
    else: open(led, 'w', newline='\n').write('{"t":"header","historyFormatVersion":1,"generator":"5.37.0"}\n')
    allf = [f for s in w.suites for f in cur[s][0]]
    r.shuffle(allf)
    prep.append((['merge', *allf, '-o', f'{w.root}/M/M.html', '--history', led], {}))
    w.led, w.cur, w.allf = led, cur, allf
    # the current run recorded, in a ledger of its own
    worlds.append(w)
import time
t = time.time()
rn = batch(NEWD, prep, f't05n-{N0}')
bad = [(c, x) for c, x in zip(prep, rn) if x[0] not in (0,)]
for c, x in bad[:5]: print('PREP', x[0], c[0][:3], x[1][-600:], x[2][-600:])
# own merges by the base tool
own = []
for w in worlds:
    for s in w.suites:
        own.append((['merge', *w.cur[s][0], '-o', f'{w.root}/own-{tag(s)}/M.html', '--history', w.led], {}))
rb = batch(BASED, own, f't05b-{N0}')
for c, x in zip(own, rb):
    if x[0]: print('OWN', x[0], c[0][:3], x[2][-500:])
print('prep', time.time() - t)
def asks_for(w):
    a_b, a_n = [], []
    for s in w.suites:
        a_b.append((['query', 'history', f'{w.root}/own-{tag(s)}/M.json', '--history', w.led, '--json', '--limit', '1000', '--max-bytes', '9999999'], {}))
        a_n.append((['query', 'history', f'{w.root}/M/M.json', '--history', w.led, '--suite', s or '(no suite)', '--json', '--limit', '1000', '--max-bytes', '9999999'], {}))
        a_b.append((['history', 'gate', f'{w.root}/own-{tag(s)}/M.json', '--history', w.led, '--fail-on', 'new-failures,flaky,duration-regression'], {}))
        a_n.append((['history', 'gate', f'{w.root}/M/M.json', '--history', w.led, '--fail-on', 'new-failures,flaky,duration-regression', '--suite', s or '(no suite)'], {}))
    a_n.append((['query', 'history', f'{w.root}/M/M.json', '--history', w.led, '--json', '--limit', '1000', '--max-bytes', '9999999'], {}))
    a_n.append((['history', 'gate', f'{w.root}/M/M.json', '--history', w.led, '--fail-on', 'new-failures,flaky,duration-regression'], {}))
    return a_b, a_n
def compare(stage):
    AB, AN, idx = [], [], []
    for w in worlds:
        b, n = asks_for(w); idx.append((len(AB), len(b), len(AN), len(n))); AB += b; AN += n
    RB, RN = batch(BASED, AB, f't05qb-{N0}'), batch(NEWD, AN, f't05qn-{N0}')
    diffs = 0
    for w, (ib, lb, in_, ln) in zip(worlds, idx):
        rb, rn = RB[ib:ib + lb], RN[in_:in_ + ln]
        whole = json.loads(rn[-2][1]) if rn[-2][0] == 0 else None
        gate_whole = rn[-1]
        for k, s in enumerate(w.suites):
            qb, gb, qn, gn = rb[2*k], rb[2*k+1], rn[2*k], rn[2*k+1]
            if qb[0] != qn[0]: print(stage, w.seed, s, 'EXIT q', qb[0], qn[0], qn[2][:300]); diffs += 1; continue
            if gb[0] != gn[0]: print(stage, w.seed, s, 'EXIT gate', gb[0], gn[0], '\n B:', gb[1][-900:], '\n N:', gn[1][-900:], gn[2][:200]); diffs += 1
            jb, jn = json.loads(qb[1]), json.loads(qn[1])
            def rows(j):
                out = {}
                for it in j['items']: out.setdefault(it['stableId'], []).append({x: it.get(x) for x in KEYS})
                return out
            a, b = rows(jb), rows(jn)
            c = rows({'items': [i for i in whole['items'] if i['suite'] == s]})
            for name, other in (('--suite', b), ('whole', c)):
                if a != other:
                    diffs += 1
                    print(stage, w.seed, w.kind, s, name, 'ROWS differ')
                    for sid_ in sorted(set(a) | set(other)):
                        if a.get(sid_) != other.get(sid_): print('    own', a.get(sid_)); print('    new', other.get(sid_)); break
            hb = jb['history']; hn = jn['history']['suites'][0]; hw = [x for x in jn_whole_suites(whole) if x['suite'] == s][0]
            for name, h in (('--suite', hn), ('whole', hw)):
                for key in ('summary', 'runsRecorded', 'coldStart', 'partial', 'previousFullCount', 'pace', 'degraded', 'counts', 'newDependencies', 'behaviourVerdicts', 'absent'):
                    if hb[key] != bare(key, h[key]):
                        diffs += 1; print(stage, w.seed, w.kind, s, name, key, '\n    own', hb[key], '\n    new', h[key])
    print(stage, 'worlds', len(worlds), 'diffs', diffs)
def jn_whole_suites(whole): return whole['history']['suites']
compare('before')
# record the current run and read again
rec = []
for w in worlds: rec.append((['history', 'import', f'{w.root}/cur', '--history', w.led], {}))
rr = batch(NEWD, rec, f't05rec-{N0}')
for w, x in zip(worlds, rr):
    if x[0]: print('REC', w.seed, x[0], x[1][-300:], x[2][-300:])
compare('after')
print('done', time.time() - t)
