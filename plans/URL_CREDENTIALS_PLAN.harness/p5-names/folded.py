"""The credential names with their spellings folded (case, '-' and '_' ignored), by provider: declared as a security scheme,
described as a credential, or anything else. Usage: python -I folded.py <cache.json>"""
import collections, json, sys
d = json.load(open(sys.argv[1], encoding='utf-8'))
fold = lambda n: n.lower().replace('-', '').replace('_', '')
decl, desc, other, forms = (collections.defaultdict(set) for _ in range(4))
for p, specs in d['providers'].items():
    for names, plain, described in specs:
        for n in names: decl[fold(n)].add(p); forms[fold(n)].add(n)
        for n in described: desc[fold(n)].add(p); forms[fold(n)].add(n)
        for n in plain: other[fold(n)].add(p); forms[fold(n)].add(n)
rows = []
for n in set(decl) | {fold(x) for x in 'key token code password secret client_secret signature sig user_key access_token refresh_token id_token auth_token api_token api_secret private_key private_token session_token session_id security_token x-amz-signature app_key app_id app_secret auth authorization jwt license license_key passwd pwd passphrase credentials ticket upload_id'.split()}:
    c = decl[n] | desc[n]; rows.append((len(c), len(other[n] - c), len(decl[n]), n))
print(f"{'folded name':20}{'credential':>11}{'(declared)':>11}{'other':>7}   spellings seen")
for c, o, k, n in sorted(rows, key=lambda r: (-r[0], r[1], r[3])): print(f"{n:20}{c:>11}{k:>11}{o:>7}   {', '.join(sorted(forms[n]))[:110]}")
