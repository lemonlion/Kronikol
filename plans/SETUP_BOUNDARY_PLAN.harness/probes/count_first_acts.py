"""How many scenarios of a report made calls before a first act that no Setup step came before.

usage: python -I count_first_acts.py <decoded TestRunReport.json> [...]
The report's calls are in the order they were logged. A call made before any step carries no stepPath.
"""
import json, sys, collections

SETUP, ACTION = {'GIVEN', 'BUT', 'SETUP'}, {'WHEN', 'THEN', 'BUTWHEN'}

def scenarios(node):
    if isinstance(node, dict):
        if 'steps' in node and 'httpInteractions' in node:
            yield node
        else:
            for value in node.values():
                yield from scenarios(value)
    elif isinstance(node, list):
        for item in node:
            yield from scenarios(item)

for path in sys.argv[1:]:
    c, names, who = collections.Counter(), [], collections.Counter()
    for s in scenarios(json.load(open(path, encoding='utf-8-sig')).get('features')):
        c['scenarios'] += 1
        words = [(st.get('keyword') or '').upper() for st in (s.get('backgroundSteps') or []) + (s.get('steps') or [])]
        first = next((w for w in words if w in SETUP | ACTION), None)
        c[f'first phase word {first}'] += 1
        early = []
        for call in s['httpInteractions']:
            if call.get('stepPath') is not None or call.get('step') is not None:
                break
            if call.get('type') == 'Request':
                early.append(f"{call.get('callerName')} > {call.get('serviceName')}")
        if early:
            c['with calls before the first step\'s'] += 1
            if first in ACTION:
                c['  of them, no Setup step before the first act: no box today'] += 1
                names.append((s.get('name'), len(early)))
                who.update(early)
    print(f'== {path}')
    for key, n in c.items():
        print(f'  {n:>5}  {key}')
    for name, n in names[:6]:
        print(f'         e.g. {n} call(s): {name[:90]}')
    for key, n in who.most_common(6):
        print(f'         {n:>4} x {key}')
