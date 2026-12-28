"""Q8 where the capture draws the bars: the tests file's times are placeholders and its steps have no duration. --phase-from-steps on each build.
phase.py <out dir>, then phase-read.py <out dir>."""
import json, pathlib, sys
sys.path.insert(0,str(pathlib.Path(__file__).resolve().parent.parent/'tool')); sys.stdout.reconfigure(encoding='utf-8'); import inrun
W=pathlib.Path(sys.argv[1]).resolve(); W.mkdir(parents=True,exist_ok=True); at=lambda ms:'2026-12-01T10:00:%02d.%03dZ'%(ms//1000,ms%1000)
def bar(text,ms,i): 
    b=dict(testId='t',kind='marker',markerKind='Step',type='Request',method='',uri='http://override.com/',serviceName='',callerName='',requestResponseId='22222222-0000-0000-0000-%012d'%i,timestamp=at(ms))
    return [dict(b,plantUml=f'hnote across <<stepDelimiter>>:{text}')]
def call(n,ms,i): b=dict(testId='t',method='GET',uri=f'http://svc/{n}',serviceName='Svc',callerName='Test',requestResponseId='00000000-0000-0000-0000-%012d'%i); return [dict(b,type='Request',timestamp=at(ms)),dict(b,type='Response',statusCode='200',timestamp=at(ms+5))]
steps=lambda dur,times:[dict(event='start',testId='t',testName='T',feature='F',timestamp=at(0))]+[dict(event='step',testId='t',keyword=k,text=x,timestamp=at(ms),status='passed',**({'durationMs':dur} if dur is not None else {})) for (k,x),ms in zip((('Given','a basket'),('When','I pay'),('Then','it is paid')),times)]+[dict(event='end',testId='t',status='passed',timestamp=at(5000))]
cap=call('given',1100,1)+call('when',2100,2)+call('then',3100,3); bars=bar('Given a basket',1000,1)+bar('When I pay',2000,2)+bar('Then it is paid',3000,3)
cases={'capture bars, placeholder times':(steps(None,(1,2,3)),bars+cap),'capture bars, real times':(steps(None,(1000,2000,3000)),bars+cap),'tests-file bars, real times':(steps(None,(1000,2000,3000)),cap),'tests-file bars, a duration':(steps(900,(1000,2000,3000)),cap)}
labels=['5.35.2','R1','corrected']
def jobs(l):
    js=[]
    for k,(name,(t,c)) in enumerate(cases.items()):
        d=W/f'{k}-{l}'; d.mkdir(exist_ok=True); (d/'t.ndjson').write_text('\n'.join(map(json.dumps,t))+'\n'); (d/'c.ndjson').write_text('\n'.join(map(json.dumps,c))+'\n')
        js+=[dict(cwd=str(d),args=['ingest',str(d/'c.ndjson'),'--tests',str(d/'t.ndjson'),'-o',str(d/'rep'),'--phase-from-steps'],out=str(d/'i.txt')),dict(cwd=str(d),args=['query','interactions',str(d/'rep'),'s0','--json','--max-bytes','0'],out=str(d/'c.txt'))]
    return js
inrun.each(jobs,W/'work',labels)
for k,name in enumerate(cases):
    for l in labels:
        d=W/f'{k}-{l}'; _,ct=inrun.text(d/'c.txt'); _,ing=inrun.text(d/'i.txt'); items=json.loads(ct)['items']
        print(f"{name:34} {l:7} "+'  '.join(f"{i['uri'].rsplit('/',1)[1]}: {i.get('phase') or '-'} (step {i.get('stepPath') or '-'})" for i in items)+'  | '+next((x.strip()[:60] for x in ing.splitlines() if x.startswith('--phase')),''))
