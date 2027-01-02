"""The names under which public API definitions (the APIs.guru directory) declare a key sent as a header (a security scheme of
type apiKey, in header), counted by provider. For each: whether Kronikol's DefaultSecretHeaders holds it. Same sample as
names.py. Usage: python -I headers.py <cache.json> [PER]"""
import collections, concurrent.futures as cf, json, os, sys, time, urllib.request
cache, PER = sys.argv[1], int(sys.argv[2]) if len(sys.argv) > 2 else 3
def get(url, limit=12_000_000):
    with urllib.request.urlopen(urllib.request.Request(url, headers={'User-Agent': 'python-urllib'}), timeout=15) as r:
        b = r.read(limit + 1)
        return None if len(b) > limit else b
t0 = time.time()
if not os.path.exists(cache):
    index = json.loads(get('https://api.apis.guru/v2/list.json', 80_000_000))
    by = collections.defaultdict(list)
    for name, api in index.items():
        by[name.split(':')[0]].append(api['versions'][api['preferred']]['swaggerUrl'])
    todo = [(p, u) for p, us in by.items() for u in sorted(us)[:PER]]
    def read(job):
        p, u = job
        try: d = json.loads(get(u))
        except Exception as e: return p, None
        s = d.get('securityDefinitions') or (d.get('components') or {}).get('securitySchemes') or {}
        return p, sorted({x['name'] for x in s.values() if isinstance(x, dict) and x.get('type') == 'apiKey' and x.get('in') == 'header' and x.get('name')})
    out, failed = collections.defaultdict(set), 0
    with cf.ThreadPoolExecutor(64) as ex:
        for p, names in ex.map(read, todo):
            if names is None: failed += 1
            else: out[p].update(names)
    json.dump({'providers': {p: sorted(n) for p, n in out.items()}, 'read': len(todo), 'failed': failed}, open(cache, 'w', encoding='utf-8'))
d = json.load(open(cache, encoding='utf-8'))
have = {'authorization','proxy-authorization','cookie','set-cookie','x-api-key','x-auth-token','api-key','x-amz-security-token','x-goog-api-key'}
c = collections.Counter(n for names in d['providers'].values() for n in {x.lower() for x in names})
print(f"{d['read']} definitions, {len(d['providers'])} providers, {d['failed']} failed; {sum(1 for v in d['providers'].values() if v)} providers declare a header key; {time.time()-t0:.0f} s")
for n, k in c.most_common(28): print(f"{k:4}  {'on the list' if n in have else '-':12} {n}")
