"""Whether a run's history line, its bridges to the older rules, its shapes and its card read the same with the credentials
redacted. Usage: python -I compare.py <out-before> <out-after>"""
import json, sys
a, b = (json.load(open(f'{d}/Json/History.run.json', encoding='utf-8')) for d in sys.argv[1:3])
skip = {'id', 'at', 'generator', 'durations', 'commit', 'errors', 'errorKeys'}
ra, rb = a['run'], b['run']
print('run members compared:', sorted(k for k in ra if k not in skip))
print('run line equal      :', all(ra[k] == rb.get(k) for k in ra if k not in skip), '| members that differ:', [k for k in ra if k not in skip and ra[k] != rb.get(k)])
print('bridge              :', json.dumps(ra.get('bridge'))[:160], '...')
print('shapes equal        :', a.get('shapes') == b.get('shapes'), '| bridge shapes equal:', a.get('bridgeShapes') == b.get('bridgeShapes'), f"({len(a.get('bridgeShapes') or [])} kept rules)")
sa, sb = (json.load(open(f'{d}/Json/service.json', encoding='utf-8')) for d in sys.argv[1:3])
print('card behaviour equal:', sa['behaviour'] == sb['behaviour'])
hosts = lambda s: sorted({h for p in s['run'].get('parties', []) for h in p.get('hosts', [])})
print('hosts that differ   :', sorted(set(hosts(sa)) ^ set(hosts(sb))))
