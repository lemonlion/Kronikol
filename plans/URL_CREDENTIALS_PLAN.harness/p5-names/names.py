"""How public API definitions (the APIs.guru directory) use each query parameter name: as the credential a security scheme
declares (type apiKey, in query), or as an ordinary parameter. Counted by provider, so one vendor's hundreds of near
identical definitions count once; at most PER definitions are read for each. Usage: python -I names.py <cache.json> [PER]"""
import collections, concurrent.futures as cf, json, re, sys, time, urllib.request
cache, PER = sys.argv[1], int(sys.argv[2]) if len(sys.argv) > 2 else 3
def get(url, limit=12_000_000):
    req = urllib.request.Request(url, headers={'User-Agent': 'python-urllib'})
    with urllib.request.urlopen(req, timeout=20) as r:
        b = r.read(limit + 1)
        return None if len(b) > limit else b
t0 = time.time()
index = json.loads(get('https://api.apis.guru/v2/list.json', 80_000_000))
by = collections.defaultdict(list)
for name, api in index.items():
    v = api['versions'][api['preferred']]
    by[name.split(':')[0]].append(v['swaggerUrl'])
todo = [(p, u) for p, us in by.items() for u in sorted(us)[:PER]]
LOOKS = re.compile(r'api[\s_-]?key|access[\s_-]?token|auth|credential|secret|password|signature|session', re.I)
def read(job):
    p, u = job
    try: b = get(u)
    except Exception as e: return p, None, type(e).__name__
    if b is None: return p, None, 'too large'
    try: d = json.loads(b)
    except Exception: return p, None, 'not json'
    schemes = d.get('securityDefinitions') or (d.get('components') or {}).get('securitySchemes') or {}
    cred = {s['name'] for s in schemes.values() if isinstance(s, dict) and s.get('type') == 'apiKey' and s.get('in') == 'query' and s.get('name')}
    plain, described = {}, {}
    shared = (d.get('parameters') or (d.get('components') or {}).get('parameters') or {})
    def params(o):
        for q in o or []:
            if isinstance(q, dict) and '$ref' in q: q = shared.get(q['$ref'].split('/')[-1], {})
            if isinstance(q, dict) and q.get('in') == 'query' and q.get('name'): yield q
    for item in (d.get('paths') or {}).values():
        if not isinstance(item, dict): continue
        for q in list(params(item.get('parameters'))) + [x for m, op in item.items() if isinstance(op, dict) for x in params(op.get('parameters'))]:
            if q['name'] in cred: continue
            text = str(q.get('description') or '')
            (described if LOOKS.search(text) else plain).setdefault(q['name'], text[:160])
    return p, (sorted(cred), plain, described), None
out, errors = collections.defaultdict(list), collections.Counter()
with cf.ThreadPoolExecutor(64) as ex:
    for p, r, e in ex.map(read, todo):
        if e: errors[e] += 1
        else: out[p].append(r)
json.dump({'providers': out, 'errors': errors, 'definitions': len(todo), 'index': len(index)}, open(cache, 'w', encoding='utf-8'))
print(f"{len(index)} definitions in the index, {len(todo)} read from {len(by)} providers (at most {PER} each), {sum(errors.values())} failed {dict(errors)}, {time.time()-t0:.0f} s")
