# random worlds for Next Failure: projects with rules, data-driven tests in one table or two, and what is no test; the merged page and its data file
from mk import *
import random
for seed in map(int, sys.argv[1:]):
    r = random.Random(seed * 31 + 7); reps = []
    share = r.choice([0.08, 0.3, 0.6])   # how much fails
    res = lambda: 'Failed' if r.random() < share else r.choice(['Passed', 'Passed', 'Skipped'])
    for i, n in enumerate(r.sample(['Orders.Tests', 'Payments.Tests', 'Stock', 'Shop.Tests.Api', None], r.randint(2, 4))):
        feats = []
        for f in r.sample(['Messages', 'Health', 'Accounts', 'Receipts', 'Zones'], r.randint(1, 4)):
            scens = []
            for k in range(r.randint(1, 5)):
                extra = {'rule': r.choice(['Only once', 'In order'])} if r.random() < 0.3 else {}
                if r.random() < 0.35:
                    two = r.random() < 0.5
                    if r.random() < 0.1: extra['notATest'] = True
                    # (a long table's rows seldom fail, so the first that does can be far down it)
                    long = r.random() < 0.3
                    values = [f'v{n:02}' for n in range(1, r.randint(30, 60))] if long else r.sample(['amount', 'iban', 'qty', 'sku', 'zip'], r.randint(2, 4))
                    for v in values:
                        more = dict(extra, outlineId=f'Rejects {k}', exampleValues={'field': v})
                        if two: more['exampleFlatValues'] = {'field': v}
                        x = res() if not long else 'Failed' if r.random() < 0.04 else 'Passed'
                        scens.append(scen(f's{i}-{f}-{k}-{v}', f'Rejects {k} [field: {v}]', x, round(r.uniform(0.01, 3), 3), 'No' if x == 'Failed' else None, labels=r.sample(['smoke', 'slow'], r.randint(0, 2)), **more))
                else:
                    if r.random() < 0.12: extra['notATest'] = True
                    x = res()
                    scens.append(scen(f's{i}-{f}-{k}', f'Handles {k}', x, round(r.uniform(0.01, 3), 3), 'No' if x == 'Failed' else None, labels=r.sample(['smoke', 'slow'], r.randint(0, 2)), **extra))
            feats.append(feat(f, scens))
        reps.append(report(n, feats))
    out = merge(f'nf{seed}', reps); assert out[0][0] == 0, out
    d = read(out[1] + '/Combined.json'); rows = []
    for fi, f in enumerate(d['features']):
        for s in f['scenarios']:
            rows.append(dict(sid=s['stableId'], card=f"{fi}/{s.get('outlineId') or s['stableId']}", outline=bool(s.get('outlineId')), failed=s['result'] == 'Failed', test=not s.get('notATest')))
    json.dump(rows, open(f'{R}/nf{seed}/rows.json', 'w', encoding='utf-8'))
    print(seed, 'tests', len(rows), 'failed', sum(x['failed'] for x in rows), 'no tests', sum(not x['test'] for x in rows), 'rows', sum(x['outline'] for x in rows))
