# random worlds: what a chip, a suite: query, a facet and --suite give, against the data file read here
from mk import *
import random
POOL = ['Orders.Tests', 'Orders.Tests.Api', 'orders.tests', 'Payments.Tests', 'Payments', 'Pay', 'Payments, nightly', 'Nightly', 'Stock & Co', 'R&D (EU)', 'A=B', 'Ünïcode.Tests', '支付.Tests', 'x', 'No tests', "O'Neil", '50% off', 'a#b', '[brackets]', 'semi;colon', 'back\\slash', 'plus+plus', 'q?x', 'Tests/Unit', None]
seed = int(sys.argv[1]); r = random.Random(seed)
reps = []
for i, n in enumerate(r.sample(POOL, r.randint(3, 9))):
    feats = []
    for f in r.sample(['Messages', 'Health', 'Accounts', 'Receipts'], r.randint(1, 3)):
        feats.append(feat(f, [scen(f's{i}-{f}-{k}', nm, r.choice(['Passed', 'Passed', 'Failed', 'Skipped', 'Bypassed']), round(r.uniform(0.01, 3), 3), None, labels=r.sample(['smoke', 'slow', 'api'], r.randint(0, 2)), isHappyPath=r.random() < 0.2) for k, nm in enumerate(r.sample(['Handles the message', 'Rejects bad input', 'Returns 200', 'Lists all', 'Retries twice'], r.randint(1, 5)))]))
    reps.append(report(n, feats))
res, out = merge(f'rnd{seed}', reps); assert res[0] == 0, res
d = read(out + '/Combined.json')
rows = [dict(suite=f.get('suite'), feature=f['name'], name=s['name'], result=s['result'], tags=s.get('tags') or s.get('labels') or [], hp=s.get('isHappyPath'), sid=s['stableId']) for f in d['features'] for s in f['scenarios']]
json.dump(rows, open(f'rnd{seed}/rows.json', 'w', encoding='utf-8'), ensure_ascii=False)
# the command line against the same
suites = list(dict.fromkeys(x['suite'] for x in rows)); bad = 0
for s in suites:
    a = '(no suite)' if s is None else s
    for verb, want in (('scenarios', [x for x in rows if x['suite'] == s]), ('failures', [x for x in rows if x['suite'] == s and x['result'] == 'Failed'])):
        c, o, e = run(R2, 'query', verb, out + '/Combined.json', '--suite', a, '--json', '--limit', '200', '--max-bytes', '400000')
        got = [i['stableId'] for i in json.loads(o)['items']]
        if got != [x['sid'] for x in want]: bad += 1; print('CLI', verb, a, got, [x['sid'] for x in want])
print(seed, 'suites', len(suites), 'rows', len(rows), 'cli bad', bad)
