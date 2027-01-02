"""How many raw calls hold a query's values, and in which member, over every History.run.json committed under plans/ (a
consumer's runs, kept by other plans). Usage, from the repository's root: python -I fragments.py plans"""
import collections, json, pathlib, sys
files = [p for p in pathlib.Path(sys.argv[1]).rglob('History.run.json') if 'URL_CREDENTIALS' not in str(p)]
members, held, names, before, after = collections.Counter(), collections.Counter(), collections.Counter(), 0, 0
for f in files:
    calls = (json.loads(f.read_text(encoding='utf-8-sig')).get('rawCalls') or {}).get('calls', [])
    plain = set()
    for c in calls:
        for m in ('path', 'path7', 'path8', 'path9', 'path10'):
            if m not in c: continue
            members[m] += 1
            pairs = [p.split('=', 1) for p in c[m].partition('?')[2].split('&') if '=' in p]
            if any(len(p) > 1 and p[1] for p in pairs): held[m] += 1; names.update(p[0] for p in pairs)
        key = lambda s: s if '?' not in s else s.partition('?')[0] + '?' + '&'.join(sorted({p.split('=')[0] for p in s.partition('?')[2].split('&')}))
        plain.add(json.dumps({k: key(v) if k.startswith('path') else v for k, v in c.items()}, sort_keys=True))
    before += len(calls); after += len(plain)
print(f"{len(files)} fragments, {before} distinct calls")
for m in members: print(f"  {m:7} written for {members[m]:6} calls, holding a query's values in {held[m]}")
print(f"  names that carry them: {dict(names.most_common())}")
print(f"  with the values dropped, {after} distinct calls ({100 * (before - after) / before:.1f}% fewer)")
