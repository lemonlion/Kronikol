"""python late-calls/read_late.py late-calls/run2 <out dir> 5.35.2,R1"""
import json, pathlib, sys
sys.path.insert(0,str(pathlib.Path(__file__).resolve().parent.parent/'tool')); sys.stdout.reconfigure(encoding='utf-8'); import inrun
import shutil
W=pathlib.Path(sys.argv[2]).resolve(); shutil.copytree(sys.argv[1],W,dirs_exist_ok=True); labels=sys.argv[3].split(','); calls={c['label']:c for c in json.load(open(W/'calls.json',encoding='utf-8'))}
n=len({c['testId'] for c in calls.values()})
def jobs(l):
    d=W/('out-'+l.replace('+','_')); d.mkdir(exist_ok=True)
    return [dict(cwd=str(d),args=['ingest',str(W/'interactions.ndjson'),'--tests',str(W/'tests.ndjson'),'-o',str(d/'rep')],out=str(d/'i.txt'))]+[dict(cwd=str(d),args=['query','interactions',str(d/'rep'),f's{k}','--json','--max-bytes','0'],out=str(d/f'c{k}.txt')) for k in range(n)]
inrun.each(jobs,W/'work',labels)
got={l:{} for l in labels}
for l in labels:
    for k in range(n):
        for i in json.loads(inrun.text(W/('out-'+l.replace('+','_'))/f'c{k}.txt')[1])['items']:
            lab=i['uri'].split('#')[0].rsplit('/',1)[1]
            if i.get('callerName')=='User' or not lab in calls or i['method'].split()[0] in ('Navigate','Fill','Click','Go','Open'): continue
            got[l][lab]=i.get('stepPath') or '-'
def grade(true,at): return 'exact' if at==true else 'above' if at!='-' and true.startswith(at+'.') else 'none' if at=='-' else 'other'
tab={}
for lab,c in calls.items():
    late=c['shape']=='late'
    for l in labels:
        k=(late,l); tab.setdefault(k,{}); g=grade(c['true'],got[l].get(lab,'?')); tab[k][g]=tab[k].get(g,0)+1
    run=c['running']['step']; print(f"{lab:12} {'late, caused by' if late else 'awaited, made in':17} {c['true']:4} running {run:4} "+'  '.join(f'{l}: {got[l].get(lab,"?"):4}' for l in labels))
for (late,l),g in sorted(tab.items()): print('late   ' if late else 'awaited',l,g)
lt=[c for c in calls.values() if c['shape']=='late']
for l in labels: print(l,'late calls that read the step running when they reached the tap:',sum(got[l].get(c['label'])==c['running']['step'] for c in lt),'of',len(lt),'| gap:',sum(c['running']['step']=='gap' for c in lt))
