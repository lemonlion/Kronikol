"""Seven runs of probe B into one ledger, six on 5.35.2 and the last on R1: does the upgrade read as a change? python limits/hist.py <out dir>"""
import json, os, pathlib, sys
sys.path.insert(0,str(pathlib.Path(__file__).resolve().parent.parent/'tool'))
import inrun; sys.stdout.reconfigure(encoding='utf-8')
W=pathlib.Path(sys.argv[1]).resolve(); W.mkdir(parents=True,exist_ok=True); led=W/'history.jsonl'
if led.exists(): led.unlink()
B=pathlib.Path(__file__).resolve().parent.parent.parent/'probes'/'B-depth3-siblings'; inrun.ENV['KRONIKOL_HISTORY']=str(led)
base=[json.loads(l) for l in open(B/'tests.ndjson',encoding='utf-8') if l.strip()]; calls=[json.loads(l) for l in open(B/'interactions.ndjson',encoding='utf-8') if l.strip()]
from datetime import datetime,timedelta
def shift(rows,h):
    out=[]
    for r in rows:
        r=dict(r)
        if r.get('timestamp'): r['timestamp']=(datetime.fromisoformat(r['timestamp'].replace('Z','+00:00'))+timedelta(hours=h)).strftime('%Y-%m-%dT%H:%M:%S.%f')[:-3]+'Z'
        out.append(json.dumps(r))
    return '\n'.join(out)+'\n'
def job(k):
    d=W/f'run{k}'; d.mkdir(exist_ok=True); (d/'t.ndjson').write_text(shift(base,k),encoding='utf-8'); (d/'c.ndjson').write_text(shift(calls,k),encoding='utf-8')
    return dict(cwd=str(d),args=['ingest',str(d/'c.ndjson'),'--tests',str(d/'t.ndjson'),'-o',str(d/'rep')],out=str(d/'ingest.txt')),d
old=[job(k)[0] for k in range(6)]; new,d6=job(6)
print(inrun.run('5.35.2',old,W/'work').splitlines()[-1])
q=[new]+[dict(cwd=str(d6),args=a,out=str(W/o)) for a,o in ((['query','history',str(d6/'rep')],'history.txt'),(['query','diff',str(d6/'rep'),str(W/'run5'/'rep')],'diff.txt'),(['query','interactions',str(d6/'rep'),'s0','--group-by','step'],'steps-new.txt'),(['query','interactions',str(W/'run5'/'rep'),'s0','--group-by','step'],'steps-old.txt'))]
print(inrun.run('R1',q,W/'work').splitlines()[-1]); print('ledger lines:',sum(1 for _ in open(led,encoding='utf-8')))
for o in ('steps-old.txt','steps-new.txt','history.txt','diff.txt'): print(f'--- {o}\n'+'\n'.join(x[:200] for x in inrun.text(W/o)[1].splitlines()[:16]))
