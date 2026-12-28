"""Every nested step and every expect of a Playwright run: the step Playwright ran it in, and the row each build lists it under.
python edges/read_pw.py edges/q1 <out dir> 5.35.2,R1,corrected"""
import json, pathlib, re, sys, collections
sys.stdout.reconfigure(encoding='utf-8',errors='replace')
sys.path.insert(0,str(pathlib.Path(__file__).resolve().parent.parent/'tool'))
from inrun import each, text
run=pathlib.Path(sys.argv[1]).resolve(); out=pathlib.Path(sys.argv[2]).resolve(); labels=sys.argv[3].split(','); show=int(sys.argv[4]) if len(sys.argv)>4 else 0
T=[json.loads(l) for l in open(run/'pw-tree.jsonl',encoding='utf-8')]; T=[t for t in T if t.get('kronikolTestId')]
def jobs(l):
    d=out/l.replace('+','_'); d.mkdir(parents=True,exist_ok=True)
    return [dict(cwd=str(d),args=['ingest',str(run/'tap-interactions.ndjson'),'--tests',str(run/'tests.jsonl'),'-o',str(d/'rep')],out=str(d/'ingest.txt'))]+[dict(cwd=str(d),args=['query','steps',str(d/'rep'),f's{k}','--max-bytes','0'],out=str(d/f's{k}.txt')) for k in range(len(T))]
print({k:v.splitlines()[-1] for k,v in each(jobs,out/'work',labels).items()})
norm=lambda t: re.sub(r'[^a-z0-9]+',' ',t.lower()).strip()
def truth_of(t):
    res=[]
    def walk(ks,chain,hook):
        for s in ks:
            h=hook or s['category'] in ('hook','fixture'); c=chain
            if not h and s['category']=='test.step': res.append(('step',norm(s['title']),chain)); c=chain+[norm(s['title'])]
            elif not h and s['category']=='expect': res.append(('expect',norm(s['title']),chain))
            walk(s.get('steps') or [],c,h)
    walk(t['steps'],[],False); return res
for l in labels:
    d=out/l.replace('+','_'); once=[x for x in text(d/'ingest.txt')[1].splitlines() if 'at once' in x]; tot=collections.defaultdict(collections.Counter); bad=[]
    for k in range(len(T)):
        st=text(d/f's{k}.txt')[1]; head=norm(' '.join(x for x in st.splitlines() if re.match(r'^s\d+ ',x)))
        t=next(t for t in T if re.search(r'\b'+re.escape(norm(t['title']))+r'\b',head)); rows={}
        for line in st.splitlines():
            m=re.match(r'^\s*(?:[^\s\w]\s*)?(b?\d+(?:\.\d+)*)\s+(.*?)(?:\s{2,}.*)?$',line)
            if m and not re.match(r'^\s*\d+ (calls|test)',line): rows[m.group(1)]=norm(m.group(2))
        for kind,x,chain in truth_of(t):
            if not chain: continue
            a=next((a for a,y in rows.items() if y==x),None)
            up=rows.get(a.rpartition('.')[0]) if a and '.' in a else None
            v='NOT LISTED' if a is None else 'right' if up==chain[-1] else 'at an ancestor' if up in chain else 'UNDER ANOTHER STEP'
            tot[(t['title'].split(' ',1)[1],kind)][v]+=1
            if v=='UNDER ANOTHER STEP': bad.append((t['title'].split()[0],kind,x,'ran in',chain[-1],'listed under',up))
    for (g,kind),c in tot.items(): print(f'{l:10} {g:42} {kind:7} {dict(c)}')
    if once: print('   SAID',once[0][:150])
    for b in bad[:show]: print('     ',b)
