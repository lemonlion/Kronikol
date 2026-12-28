"""Prints the written steps around each call a build reads wrong (or above), from a sim run: python -I why.py <sim dir> <set> <label> <verdicts> <max>"""
import json,pathlib,re,sys
from datetime import datetime
sys.stdout.reconfigure(encoding='utf-8')
d=pathlib.Path(sys.argv[1]); name=sys.argv[2]; l=sys.argv[3]; want=sys.argv[4].split(','); top=int(sys.argv[5])
g=json.load(open(d/'grades.json')); per=g[f'{name}|{l}']; base=g[f'{name}|5.35.2']
ts=lambda s:datetime.fromisoformat(s.replace('Z','+00:00')).timestamp()*1000
f=d/name.replace('+','_'); T=[json.loads(x) for x in open(f/'tests.ndjson')]; C=[json.loads(x) for x in open(f/'calls.ndjson')]
name2id={t['testName']:t['testId'] for t in T if t['event']=='start'}; n=0
for k,v in per.items():
    tn,u=k.split('|')
    if v[0] not in want: continue
    tid=name2id[tn]; st0=ts(next(t['timestamp'] for t in T if t['testId']==tid))
    rows=[t for t in T if t['testId']==tid and t['event']=='step']; c=[x for x in C if x['testId']==tid and x['uri']==u]
    q=ts(c[0]['timestamp'])-st0; p=ts(c[1]['timestamp'])-st0
    print(f'{tn} {u} {c[0]["callerName"]}->{c[0]["serviceName"]} [{q:.3f}, {p:.3f}] {l}: {v[0]} {v[1]}   5.35.2: {base[k][0]} {base[k][1]}')
    for r in rows:
        s=ts(r['timestamp'])-st0; e=s+r['durationMs'] if 'durationMs' in r else None
        if e is None or (s-3<=q<=e+3): print('      '+'  '*r['level']+f'{r["text"]} L{r["level"]} [{s:.3f}, {e if e is None else format(e,".3f")})')
    n+=1
    if n>=top: break
