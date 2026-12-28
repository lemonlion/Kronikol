"""python issue_rule.py <folder>: how the issue's whole suggestion would treat every *.json under a folder, runs/, baseline/ and attachments/ left out.
It leaves a file that parses and has no features at its root; one that does not parse, or has features, still goes to the reader."""
import json, os, sys, collections
root = sys.argv[1]; counts = collections.Counter(); stops = []
for d, dirs, names in os.walk(root):
    dirs[:] = [x for x in dirs if x.lower() not in ('runs', 'baseline', 'attachments')]
    for n in names:
        if not n.lower().endswith('.json') or n.lower().endswith('.schema.json'): continue
        p = os.path.join(d, n)
        try: v = json.loads(open(p, 'rb').read().decode('utf-8-sig'))
        except ValueError as e: counts['does not parse'] += 1; stops.append((p, 'does not parse')); continue
        if isinstance(v, dict) and 'features' in v: counts['has features'] += 1; stops.append((p, 'features'))
        else: counts['left'] += 1
print(dict(counts))
for p, why in stops[:12]: print('  still read:', os.path.relpath(p, root), '(' + why + ')')
