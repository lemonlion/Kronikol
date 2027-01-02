# What a test's diagram draws against what the test did: assertion notes, and an arrow for each request and each answer.
# usage: count-race.py <decoded report.json>...
import json,re,sys
for path in sys.argv[1:]:
    d=json.load(open(path,encoding='utf-8'))
    for f in d['features']:
        for s in f['scenarios']:
            if 'once' not in s['name']: continue
            p='\n'.join(s.get('diagrams') or [])
            notes=len(re.findall(r'^hnote across <<assertionNote>>',p,re.M))
            log=s.get('httpInteractions') or []
            requests=sum(1 for c in log if c['type']=='Request'); answers=len(log)-requests
            drawn=len(re.findall(r'\[\[#iflow-',p)); back=len(re.findall(r'^\S+ -\[#[0-9A-Fa-f]+\]-> \S+:',p,re.M))
            made=400 if s['name'].startswith('Assertions') else 80
            print(f"{s['name'][:44]:44} assertions made {made:3} drawn {notes:3} | requests {requests:3} drawn {drawn:3} | answers {answers:3} drawn {back:3}")
