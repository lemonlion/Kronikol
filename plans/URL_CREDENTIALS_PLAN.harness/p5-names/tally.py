"""Tallies names.py's cache. Usage: python -I tally.py <cache.json>"""
import collections, json, sys
d = json.load(open(sys.argv[1], encoding='utf-8'))
cred, plain, desc, eg = (collections.defaultdict(set) for _ in range(4))
for p, specs in d['providers'].items():
    for names, ordinary, looks in specs:
        for n in names: cred[n.lower()].add(p)
        for n, t in ordinary.items(): plain[n.lower()].add(p); eg[n.lower()].add((p, t[:90]))
        for n in looks: desc[n.lower()].add(p)
total = len(d['providers'])
print(f"{total} providers. credential = declared as an apiKey security scheme in the query, or described as one; ordinary = any other query parameter of that name.")
anycred = {p for n in cred for p in cred[n]}
print(f"providers that take a credential in the query: {len(anycred)}")
print("\nevery name a security scheme declares, by providers:")
print('  ' + ', '.join(f"{n} {len(ps)}" for n, ps in sorted(cred.items(), key=lambda x: (-len(x[1]), x[0]))))
cands = ['key','sig','signature','token','code','auth','secret','password','api_key','apikey','api-key','access_token','accesstoken','oauth_token','client_secret','refresh_token','id_token','subscription-key','subscription_key','app_key','appkey','appid','app_id','apitoken','api_token','auth_token','authtoken','session','sessionid','session_id','hash','sign','jwt','user_key','x-api-key','x-amz-signature','x-amz-security-token','x-amz-credential','awsaccesskeyid','x-goog-signature','x-goog-credential','sas','ticket','nonce','state','username','user','email','access_key','private_key','credentials','authorization','pwd','pass','passwd']
print(f"\n{'name':24}{'credential':>11}{'ordinary':>10}   ordinary examples")
for n in cands:
    c = cred[n] | desc[n]; o = plain[n] - c
    if not c and not o: print(f"{n:24}{0:>11}{0:>10}"); continue
    print(f"{n:24}{len(c):>11}{len(o):>10}   " + ' | '.join(f"{p}: {t.strip()!r}" for p, t in sorted(eg[n]) if p in o)[:230])
