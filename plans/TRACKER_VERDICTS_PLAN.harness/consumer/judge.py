# What the rules say of a real suite: python judge.py raw-dump.json [DiagnosticReport.html]
import json, sys, re, html, collections, datetime
d = json.load(open(sys.argv[1], encoding='utf-8'))
t = lambda s: datetime.datetime.fromisoformat(s.replace('Z', '+00:00')) if s else None
def when(s):
    s = re.sub(r'(\.\d{6})\d+', r'\1', s or ''); return t(s) if s else None
spans, calls, trackers = d['spans'], d['calls'], d['trackers']
print(f"{len(trackers)} trackers, {len(spans)} spans, {len(calls)} records")
groups = collections.defaultdict(list)
for c in trackers: groups[c['name']].append(c)
quiet = {n: g for n, g in groups.items() if all(c['count'] == 0 for c in g)}
unused = [c for c in trackers if c['count'] == 0]
print(f"today's console line: {len(unused)} instance(s), {sum(len(c['name']) + 2 for c in unused):,} characters of names; the page's never-invoked list: {len(quiet)} of {len(groups)} names")
for n, g in sorted(quiet.items()): print(f"   quiet: {n} x{len(g)}")
warned = {n: g for n, g in groups.items() if not any(c['accessor'] for c in g) and any(c['count'] for c in g)}
print(f"the accessor column warns of {len(warned)}: {sorted(warned)}")
recorded = collections.Counter(c['service'] for c in calls if c['type'] == 'Request' and not c['marker'])
for n, g in sorted(groups.items(), key=lambda k: -sum(c['count'] for c in k[1])): print(f"   {sum(c['count'] for c in g):6} {n} x{len(g)} accessor {sum(c['accessor'] for c in g)}")
print('recorded by service:', dict(recorded.most_common(25)))
# the issue's rule: an HTTP client span with no tracked call around it
byid = {s['id']: s for s in spans}
own = {c['span'] for c in calls if c['span']}
pairs = collections.defaultdict(dict)
for c in calls: pairs[c['pair']][c['type']] = c
around = collections.defaultdict(list)
for p in pairs.values():
    a, b = p.get('Request'), p.get('Response')
    if a and b and a['span']: around[a['span']].append((when(a['at']), when(b['at'])))
http = [s for s in spans if s['source'] == 'System.Net.Http' or s['op'] == 'System.Net.Http.HttpRequestOut']
serves = {s['id'] for s in spans if s['source'].startswith('Microsoft.AspNetCore')}
def covered(s, past_the_host=False):
    if s['id'] in own: return 'own'
    p, start, end = s['parent'], when(s['start']), when(s['end'])
    while p in byid or p in around:
        if any(a and b and a <= start and b >= end - datetime.timedelta(milliseconds=2) for a, b in around.get(p, [])): return 'around'
        # the calls the host made hang from the span it serves the request under; above that is the call of whoever asked
        if p not in byid or (p in serves and not past_the_host): break
        p = byid[p]['parent']
    return None
kinds = collections.Counter(covered(s) for s in http)
print(f"HTTP client spans: {len(http)}: {dict(kinds)}")
print(f"unexplained if the caller's own call counts as around: {sum(1 for s in http if not covered(s, True))}")
parents = collections.Counter((byid[s['parent']]['source'] or byid[s['parent']]['op']) if s['parent'] in byid else 'not kept' for s in http if not covered(s)); print('their parents:', dict(parents))
print('unexplained, by address:', dict(collections.Counter(f"{s['host']}:{s['port']}" for s in http if not covered(s)).most_common(20)))
