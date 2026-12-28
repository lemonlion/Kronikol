"""F44 and F45 on each build: a step under a millisecond that the next one follows, a call whose phase and step could part, and a duration past the
calendar's end. python edges/short.py <out dir> 5.35.2,R1,corrected"""
import json, pathlib, re, sys
sys.path.insert(0,str(pathlib.Path(__file__).resolve().parent.parent/'tool')); sys.stdout.reconfigure(encoding='utf-8')
from inrun import each, text
W=pathlib.Path(sys.argv[1]).resolve(); labels=sys.argv[2].split(','); at=lambda ms:'2026-12-01T10:00:%02d.%06dZ'%(ms//1000,round(ms%1000*1000))
st=lambda x,ms,d,l=0,k=None:dict(event='step',testId='t',text=x,level=l,timestamp=at(ms),durationMs=d,status='passed',**({'keyword':k} if k else {}))
def call(n,ms,d,i): b=dict(testId='t',method='GET',uri='http://svc/'+n,serviceName='S',callerName='T',requestResponseId='00000000-0000-0000-0000-%012d'%i); return [dict(b,type='Request',timestamp=at(ms)),dict(b,type='Response',statusCode='200',timestamp=at(ms+d))]
C={'F44 a step under 1 ms':([st('basket',100,.7,0,'Given'),st('one',100,.2,1),st('two',100,.3,1),st('pay',100,50.2,0,'When')],call('c',120,5,1),[]),
 'F45 the phase':([st('basket',100.1,9.9,0,'Given'),st('pay',110.4,50,0,'When')],call('c',110,5,1),['--phase-from-steps']),
 'F45 a duration with no end':([st('basket',100,50,0,'Given'),st('pay',200,922337203685477.6,0,'When')],call('c',210,5,1),[])}
def jobs(l):
    js=[]
    for i,(n,(s,c,f)) in enumerate(C.items()):
        d=W/f'{i}-{l}'; d.mkdir(parents=True,exist_ok=True); T=[dict(event='start',testId='t',testName='T',feature='F',timestamp=at(0))]+s+[dict(event='end',testId='t',status='passed',timestamp=at(900))]
        (d/'t').write_text('\n'.join(map(json.dumps,T))+'\n'); (d/'c').write_text('\n'.join(map(json.dumps,c))+'\n')
        js+=[dict(cwd=str(d),args=['ingest',str(d/'c'),'--tests',str(d/'t'),'-o',str(d/'rep'),*f],out=str(d/'i')),dict(cwd=str(d),args=['query','steps',str(d/'rep'),'s0'],out=str(d/'s')),dict(cwd=str(d),args=['query','interactions',str(d/'rep'),'s0','--phase','Setup','--count'],out=str(d/'p')),dict(cwd=str(d),args=['query','interactions',str(d/'rep'),'s0','--json'],out=str(d/'j'))]
    return js
each(jobs,W/'work',labels)
for i,n in enumerate(C):
    for l in labels:
        d=W/f'{i}-{l}'; rows=[' '.join(m.groups()) for m in (re.match(r'^\s*(\d+(?:\.\d+)*)\s+(\S+(?: \S+)?)',x) for x in text(d/'s')[1].splitlines()) if m and 'call' not in m.group(2)]
        try: step=json.loads(text(d/'j')[1])['items'][0]['stepPath']
        except Exception: step='no report'
        print(f'{n:28} {l:10} call at {step}'+(f", in Setup: {'yes' if text(d/'p')[1].strip()=='1' else 'no'}" if 'phase' in n else '')+f'   rows: {" | ".join(rows)}')
