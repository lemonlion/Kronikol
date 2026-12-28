"""F36 and F38: python limits/deep.py deep|overlap|ordinary <labels> [sizes]; writes under PROBE_OUT."""
import json, os, pathlib, sys, time
sys.path.insert(0,str(pathlib.Path(__file__).resolve().parent.parent/'tool')); sys.stdout.reconfigure(encoding='utf-8')
import inrun
W=pathlib.Path(os.environ.get('PROBE_OUT','.')).resolve(); W.mkdir(parents=True,exist_ok=True)
at=lambda ms:'2026-12-01T10:%02d:%02d.%03dZ'%(ms//60000,ms//1000%60,ms%1000)
def write(name,steps,calls,end):
    d=W/name; d.mkdir(exist_ok=True)
    t=[dict(event='start',testId='t',testName='T',feature='F',timestamp=at(0))]+[dict(event='step',testId='t',text=f'step {i}',level=l,timestamp=at(s),**({'durationMs':dur} if dur is not None else {}),status='passed') for i,(l,s,dur) in enumerate(steps)]+[dict(event='end',testId='t',status='passed',timestamp=at(end))]
    c=[]
    for i,ms in enumerate(calls):
        b=dict(testId='t',method='GET',uri=f'http://svc/c{i}',serviceName='Svc',callerName='Test',requestResponseId='00000000-0000-0000-0000-%012d'%i,traceId='11111111-0000-0000-0000-000000000001')
        c+=[dict(b,type='Request',timestamp=at(ms)),dict(b,type='Response',statusCode='200',timestamp=at(ms+1))]
    (d/'t.ndjson').write_text('\n'.join(map(json.dumps,t))+'\n'); (d/'c.ndjson').write_text('\n'.join(map(json.dumps,c))+'\n'); return d
which=sys.argv[1]; cases={}
if which=='deep':
    for n in (map(int,sys.argv[3].split(",")) if len(sys.argv)>3 else (10,20,28,32,40,100,400,2000)): cases[f'deep-{n}']=write(f'deep-{n}',[(i,1000+i,20000-2*i) for i in range(n)],[1000+n+5],30000)
elif which=='ordinary': # 100 steps one after the other, each with two children, and 1,000 calls
    steps=[x for i in range(100) for x in ((0,1000+300*i,300),(1,1010+300*i,130),(1,1150+300*i,130))]; cases['ordinary']=write('ordinary',steps,[1005+30*i for i in range(1000)],32000)
else:
    for n in (map(int,sys.argv[3].split(",")) if len(sys.argv)>3 else (100,300,1000)): cases[f'overlap-{n}']=write(f'overlap-{n}',[(0,1000+10*i,40000-10*i) for i in range(n)],[1000+10*n+i%3000 for i in range(1000)],50000)
for l in sys.argv[2].split(','):
    for name,d in cases.items():
        o=d/l.replace('+','_'); o.mkdir(exist_ok=True); t=time.time()
        js=[dict(cwd=str(o),args=['ingest',str(d/'c.ndjson'),'--tests',str(d/'t.ndjson'),'-o',str(o/'rep')],out=str(o/'i.txt')),dict(cwd=str(o),args=['query','interactions',str(o/'rep'),'s0','--json','--max-bytes','0','--limit','2'],out=str(o/'c.txt')),dict(cwd=str(o),args=['query','steps',str(o/'rep'),'s0','--max-bytes','0'],out=str(o/'s.txt'))]
        try: said=inrun.run(l,js,W/'work',60)
        except Exception as e: said='!! '+type(e).__name__
        try:
            code,ing=inrun.text(o/'i.txt'); cc,ct=inrun.text(o/'c.txt'); sc,st=inrun.text(o/'s.txt')
            bad=[x for x in ing.splitlines() if 'rror' in x or 'ould not' in x or 'xception' in x or 'depth' in x.lower()][:2]
            try: reads=[i['stepPath'] for i in json.loads(ct)['items'][:1]]
            except Exception: reads=[ct.strip()[:160]]
            print(f'{name:12} {l:7} ingest exit {code}, read {cc}/{sc}, first call at {str(reads)[:60]}, {time.time()-t:.1f} s {bad}'[:330])
        except Exception as e: print(f'{name:12} {l:7} {said[-300:]}')
