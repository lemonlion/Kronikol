"""What a replay found: replay_report.py <results file> [--all]"""
import collections, sys
rows = [l.rstrip('\n').split('\t') for l in open(sys.argv[1], encoding='utf-8', errors='replace') if l.strip()]
by = collections.defaultdict(dict)
for r in rows: by[r[0]][r[1]] = r
forms = [f for f in ('now', 'issue', 'beside') if any(f in v for v in by.values())]
whole = {k: v for k, v in by.items() if 'now' in v and 'beside' in v}
print(f'{len(rows)} runs, {len(whole)} repositories with both now and beside')
for f in forms:
    some = [v[f] for v in whole.values() if f in v]
    c = collections.Counter(r[2] for r in some); left = [r for r in some if int(r[6]) > 0]
    print(f'  {f:7} {len(some):4} runs: ' + ', '.join(f'{c[k]} {k}' for k in ('clean', 'polluted', 'failed')) + f'; {len(left)} wrote files into the repository')
print('issue against now, where central versions are on: ' + str(collections.Counter((v['now'][2], v['issue'][2]) for v in whole.values() if 'issue' in v)))
show = lambda title, rs: print(title) or [print('   ', r[0].replace('__', '/'), '|', r[5], '|', (r[7] if len(r) > 7 else '')[:170]) for r in rs]
show('beside, not clean:', [v['beside'] for v in whole.values() if v['beside'][2] != 'clean'])
if '--all' in sys.argv:
    show('now, polluted:', [v['now'] for v in whole.values() if v['now'][2] == 'polluted'])
    show('now, failed:', [v['now'] for v in whole.values() if v['now'][2] == 'failed'])
    show('issue, failed where now is not:', [v['issue'] for v in whole.values() if 'issue' in v and v['issue'][2] == 'failed' and v['now'][2] != 'failed'])
