"""Every awaited or late call of a probe run: the step that made it (Playwright's own title), and the row the report lists at its stepPath, per build.
python stuck/read_stuck.py stuck/run-a 7 5.35.2,R1 <out dir>   (run-b holds 3 tests)"""
import json, pathlib, re, sys
sys.path.insert(0,str(pathlib.Path(__file__).resolve().parent.parent/'tool')); sys.stdout.reconfigure(encoding='utf-8',errors='replace')
from inrun import each, text, TOOLS
import shutil
case=pathlib.Path(sys.argv[4] if len(sys.argv)>4 else 'stuck-out').resolve(); case.mkdir(parents=True,exist_ok=True); n=int(sys.argv[2])
for a,b in (('tests.ndjson','tests.jsonl'),('interactions.ndjson','tap-interactions.ndjson')): shutil.copy(pathlib.Path(sys.argv[1])/a,case/b); labels=sys.argv[3].split(',') if len(sys.argv)>3 else ['5.35.2','R1']
extra=[]
slug=lambda t: re.sub(r'[^a-z0-9]+','-',t.lower()).strip('-')
calls=(case/'tap-interactions.ndjson').read_bytes()+((case/'ui.ndjson').read_bytes() if (case/'ui.ndjson').exists() else b'')
(case/'calls.ndjson').write_bytes(calls)
def jobs(l):
    d=case/('out-'+l.replace('+','_')); d.mkdir(exist_ok=True)
    j=[{'cwd':str(d),'args':['ingest',str(case/'calls.ndjson'),'--tests',str(case/'tests.jsonl'),'-o',str(d/'rep'),*extra],'out':str(d/'ingest.txt')}]
    for k in range(n):
        j.append({'cwd':str(d),'args':['query','steps',str(d/'rep'),f's{k}','--max-bytes','0'],'out':str(d/f'steps{k}.txt')})
        j.append({'cwd':str(d),'args':['query','interactions',str(d/'rep'),f's{k}','--json','--max-bytes','0'],'out':str(d/f'calls{k}.txt')})
    return j
print(each(jobs,case/'work',labels))
for l in labels:
    c,t=text(case/('out-'+l.replace('+','_'))/'ingest.txt')
    for line in t.splitlines():
        if 'at once' in line: print(f'[{l}] {line[:300]}')
for k in range(n):
    for l in labels:
        d=case/('out-'+l.replace('+','_')); code,st=text(d/f'steps{k}.txt'); _,ct=text(d/f'calls{k}.txt')
        if l==labels[0]: print('\n==',st.splitlines()[0][:140] if st else '?')
        rows={}; shown=[]
        for line in st.splitlines()[1:]:
            m=re.match(r'^\s*(\S)?\s*(b?\d+(?:\.\d+)*)\s{1,}(.*)$',line)
            if m and not line.startswith('!'): rows[m.group(2)]=m.group(3); shown.append(line.strip()[:120])
        print(f'  [{l}] '+' | '.join(shown))
        items=json.loads(ct)['items']
        for i in items:
            m=re.search(r'/(t|page|late)/([^/]+)/([^/]+)/([^/#]+)$',i['uri'].split('#')[0])
            if str(i.get('type','Request')).lower()=='response' or not m or i.get('callerName')=='User' or re.match(r'(Navigate|Fill|Click|Go)',i.get('method','')): continue
            at=i.get('stepPath'); true=m.group(3).lower(); row=rows.get(at or '','(none)')
            chain=[slug(rows.get('.'.join((at or '').split('.')[:x+1]),'')) for x in range(len(at.split('.')))] if at else []
            key=re.sub(r'^(given|when|then|and|but)-','',true)
            verdict='EXACT' if chain and key in chain[-1] else ('-' if not at else '')
            print(f"      {m.group(4):22} made in {true:26} reads {str(at):7} {row[:44]:44} {verdict}")
