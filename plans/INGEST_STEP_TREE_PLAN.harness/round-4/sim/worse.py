"""Every call a build reads worse than 5.35.2, outside truly overlapping steps: does it lie within a millisecond of a step's written start or end?"""
import json,pathlib,sys
from datetime import datetime
rank={'exact':3,'above':2,'none':1,'WRONG':0}; ts=lambda s:round(datetime.fromisoformat(s.replace('Z','+00:00')).timestamp()*1e6)
tot=shared=0; other=[]
for d in map(pathlib.Path,sys.argv[2:]):
    g=json.load(open(d/'grades.json'))
    for key,per in g.items():
        name,l=key.split('|')
        if l!=sys.argv[1] or 'promise' in name: continue
        base=g[f'{name}|5.35.2']; f=d/name.replace('+','_'); T=[json.loads(x) for x in open(f/'tests.ndjson')]; C=[json.loads(x) for x in open(f/'calls.ndjson')]; ids={t['testName']:t['testId'] for t in T if t['event']=='start'}
        for k,v in per.items():
            if rank[v[0]]>=rank[base[k][0]]: continue
            tot+=1; tn,u=k.split('|'); tid=ids[tn]; q=ts(next(c for c in C if c['testId']==tid and c['uri']==u and c['type']=='Request')['timestamp'])
            edges=set()
            for r in T:
                if r['testId']==tid and r['event']=='step': s=ts(r['timestamp']); edges|={s,s+round(r.get('durationMs',0)*1000)}
            if min(abs(q-e) for e in edges)<=1000: shared+=1
            else: other.append((name,k,v,base[k]))
print(f'{sys.argv[1]}: {tot} calls worse than 5.35.2 outside Promise.all; {shared} within 1 ms of a written step edge; others: {other[:6]}')
