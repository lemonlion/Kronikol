"""Ground-truth check of R1. Simulates tests in microseconds (nested, sequential and concurrent steps; awaited calls; a service's own calls),
writes them as each kind of producer writes steps and as each kind of capture stamps calls, ingests each set on every build, and grades every
call: exact (the step that made it), above (an ancestor of it), none, or WRONG (any other step). The sets named asserts-* also write assertions, in the
orders a producer might, and grade the step each is listed under and the bar its note is drawn below.

    python -I sim.py <out dir> <tests per set> <seed> <labels,comma> [sets,comma]
"""
import json, pathlib, random, re, sys, collections
sys.stdout.reconfigure(encoding='utf-8',errors='replace')
sys.path.insert(0,str(pathlib.Path(__file__).resolve().parent.parent/'tool'))
from inrun import each, text, TOOLS

OUT=pathlib.Path(sys.argv[1]).resolve(); N=int(sys.argv[2]); SEED=int(sys.argv[3]); LABELS=sys.argv[4].split(',')
BASE=1_798_000_000_000_000  # a time in microseconds

class Step:
    def __init__(s,name,parent): s.name=name; s.parent=parent; s.kids=[]; s.start=s.end=None; s.calls=[]; s.gaps=[]
    def ancestors(s):
        p=s.parent
        while p: yield p; p=p.parent

class Assertion:
    def __init__(s,name,owner,at): s.name=name; s.owner=owner; s.start=s.end=at

class Sim:
    """speed: how long a service works, in microseconds (lo, hi); conc: chance that a step's children run at once; own: overhead around things."""
    def __init__(s,rng,speed,conc,depth): s.r=rng; s.speed=speed; s.conc=conc; s.depth=depth; s.n=0; s.calls=[]; s.steps=[]
    def think(s): return s.r.choice([s.r.randint(5,120),s.r.randint(50,900),s.r.randint(500,6000)]) if s.r.random()<.75 else s.r.randint(2000,40000)
    def call(s,owner,t):
        """An awaited call: request reaches the service after a hop, it may call another service, the answer hops back. Returns when the test has it."""
        q=t+s.r.randint(150,600); w=s.r.randint(*s.speed); subs=[]
        cur=q
        for _ in range(s.r.choice([0,1,1,2])):
            a=cur+s.r.randint(20,max(21,w//3+21)); b=a+s.r.randint(80,500)+s.r.randint(0,s.speed[1]//2); subs.append((a,b)); cur=b
        p=max(cur,q+w)+s.r.randint(20,150)
        s.calls.append(dict(owner=owner,q=q,p=p,caller='Test',service='Svc'))
        for a,b in subs: s.calls.append(dict(owner=owner,q=a,p=b,caller='Svc',service='Db'))
        return p+s.r.randint(120,700)
    def step(s,parent,t,level):
        st=Step(f'n{s.n}',parent); s.n+=1; st.level=level; s.steps.append(st)
        if parent: parent.kids.append(st)
        st.start=t; st.gaps.append(t+1); t+=s.r.randint(5,60)
        for _ in range(s.r.choice([1,1,2,3])):
            what=s.r.random()
            if what<.5 or level>=s.depth: t=s.call(st,t)
            elif what<.9 and s.r.random()<s.conc:
                t=max(s.step(st,t+s.r.randint(0,40)*k,level+1).end for k in range(s.r.choice([2,2,3])))+s.r.randint(5,60)
            elif what<.95: t=s.step(st,t,level+1).end+s.r.randint(3,40)
            st.gaps.append(t)
            if s.r.random()<.35: t+=s.think()
        st.end=t+s.r.randint(5,60); st.gaps.append(st.end-1)
        return st
    def test(s):
        t=s.r.randint(0,999)+2000
        for _ in range(s.r.choice([2,3,4])):
            if s.r.random()<s.conc/2: t=max(s.step(None,t+s.r.randint(0,40)*k,0).end for k in range(2))
            else: t=s.step(None,t,0).end
            t+=s.r.randint(3,40) if s.r.random()<.8 else s.think()
        s.end=t+500; return s

iso=lambda us,ms: (lambda u: __import__('datetime').datetime.fromtimestamp(u//1_000_000,__import__('datetime').timezone.utc).strftime('%Y-%m-%dT%H:%M:%S')+('.%03dZ'%(u%1_000_000//1000) if ms else '.%06dZ'%(u%1_000_000)))(us)
fl=lambda us: us//1000
when=lambda s:(s.start,not isinstance(s,Assertion))  # an assertion made as a step begins was made before it
def write_steps(sim,kind,base,tid,style=None):
    """The step records as a producer of this kind writes them, and where a style is given its assertions: first, last, or placed where they were made."""
    out=[]
    order=sorted(sim.steps,key=lambda s:(s.start,)) 
    if kind=='pre': # pre-order, children by start: the reference Playwright reporter
        order=[]
        def walk(ks):
            for k in sorted(ks,key=when): order.append(k); walk([*getattr(k,'kids',[]),*([a for a in sim.asserts if a.owner is k] if style=='placed' else [])])
        walk([s for s in sim.steps if s.parent is None])
    elif style=='placed': order=sorted([*order,*sim.asserts],key=when)
    if kind=='asend' : order=sorted([*sim.steps,*(sim.asserts if style=='placed' else [])],key=lambda s:s.end)
    if style in ('first','last'): order=[*sim.asserts,*order] if style=='first' else [*order,*sim.asserts]
    for s in order:
        a,b=base+s.start,base+s.end
        if isinstance(s,Assertion): out.append(dict(event='assertion',testId=tid,text=s.name,status='passed',timestamp=iso(a,kind!='exact'))); continue
        r=dict(event='step',testId=tid,text=s.name,level=s.level,status='passed')
        if kind=='exact': r.update(timestamp=iso(a,False),durationMs=(b-a)/1000)                      # .NET: ticks at both
        elif kind=='rounded': r.update(timestamp=iso(a,True),durationMs=round((b-a)/1000))             # a clock and a stopwatch
        elif kind=='nodur': r.update(timestamp=iso(a,True))
        else: r.update(timestamp=iso(a,True),durationMs=fl(b)-fl(a))                                   # Playwright: Date.now() twice
        out.append(r)
    return out

SETS={ # name: (step writer, capture in whole ms, service speed, concurrency, depth)
 'playwright+js-tap':('pre',True,(300,4000),0,3), 'playwright+net-tap':('pre',False,(300,4000),0,3),
 'playwright-slow+net-tap':('pre',False,(5000,60000),0,3), 'playwright+promise.all':('pre',False,(300,9000),.45,3),
 'flat-fast+js-tap':('pre',True,(50,700),0,0), 'flat-fast+net-tap':('pre',False,(50,700),0,0),
 'as-they-end+js-tap':('asend',True,(300,4000),0,3), 'stopwatch+net-tap':('rounded',False,(300,4000),0,3),
 'net-steps+js-tap':('exact',True,(300,4000),0,3), 'net-steps+net-tap':('exact',False,(300,4000),0,3), 'no-duration+net-tap':('nodur',False,(300,4000),0,3)}
ASSERTED={ # a sixth value: where the assertions are written
 'asserts-first':('pre',True,(300,4000),0,3,'first'), 'asserts-placed':('pre',True,(300,4000),0,3,'placed'), 'asserts-last':('pre',True,(300,4000),0,3,'last'),
 'asserts-placed-flat':('pre',True,(50,700),0,0,'placed'), 'asserts-first-flat':('pre',True,(50,700),0,0,'first'), 'asserts-placed+net-steps':('exact',True,(300,4000),0,3,'placed'),
 'asserts-placed-no-duration':('nodur',True,(300,4000),0,3,'placed'), 'asserts-placed-as-they-end':('asend',True,(300,4000),0,3,'placed'), 'asserts-placed+promise.all':('pre',True,(300,9000),.45,3,'placed')}
SETS.update(ASSERTED)
want=sys.argv[5].split(',') if len(sys.argv)>5 else [n for n in SETS if n not in ASSERTED]
if want==['asserts']: want=list(ASSERTED)
MADE={}
truth={}; STEPS={}
for name in want:
    kind,msTap,speed,conc,depth,style=(*SETS[name],None)[:6]; ra=random.Random(f'assertions/{SEED}/{name}'); MADE[name]={}; rng=random.Random(f'{SEED}/{name}'); d=OUT/name.replace('+','_'); d.mkdir(parents=True,exist_ok=True)
    tests=[]; calls=[]; truth[name]={}; STEPS[name]={}
    for k in range(N):
        sim=Sim(rng,speed,conc,depth).test(); tid=f'{k:032x}'; base=BASE+k*60_000_000; name_=f'T{k:04d}'; sim.asserts=[]
        if style:  # most often the last thing a step does, as an expect is
            for x in sim.steps:
                for at in sorted({ra.choice([x.gaps[-1],x.gaps[-1],ra.choice(x.gaps),x.gaps[0]]) for _ in range(ra.choice([0,1,1,2]))}): sim.asserts.append(Assertion(f'a{len(sim.asserts)}',x,at))
            sim.asserts.sort(key=lambda a:a.start)
            top=lambda x: top(x.parent) if x.parent else x.name
            MADE[name][name_]={a.name:(a.owner.name,[y.name for y in a.owner.ancestors()],top(a.owner)) for a in sim.asserts}
        tests.append(dict(event='start',testId=tid,testName=name_,feature='F',timestamp=iso(base,True))); tests+=write_steps(sim,kind,base,tid,style)
        tests.append(dict(event='end',testId=tid,status='passed',timestamp=iso(base+sim.end,True)))
        t={}
        for j,c in enumerate(sorted(sim.calls,key=lambda c:c['q'])):
            rid=f'{k:08x}-0000-0000-0000-{j:012x}'; url=f'http://{c["service"].lower()}/c{j}'
            b=dict(testId=tid,testName=name_,method='GET',uri=url,serviceName=c['service'],callerName=c['caller'],requestResponseId=rid,traceId=f'{k:08x}-1111-0000-0000-000000000000')
            calls.append(dict(b,type='Request',timestamp=iso(base+c['q'],msTap))); calls.append(dict(b,type='Response',statusCode='200',timestamp=iso(base+c['p'],msTap)))
            t[url]=(c['owner'].name,[a.name for a in c['owner'].ancestors()],c['q'],c['p'],c['owner'])
        truth[name][name_]=t; STEPS[name][name_]={x.name:(x.parent.name if x.parent else None) for x in sim.steps}
    (d/'tests.ndjson').write_text('\n'.join(map(json.dumps,tests))+'\n',encoding='utf-8'); (d/'calls.ndjson').write_text('\n'.join(map(json.dumps,calls))+'\n',encoding='utf-8')
def jobs(l):
    js=[]
    for name in want:
        d=OUT/name.replace('+','_'); o=d/l.replace('+','_'); o.mkdir(exist_ok=True)
        js.append(dict(cwd=str(o),args=['ingest',str(d/'calls.ndjson'),'--tests',str(d/'tests.ndjson'),'-o',str(o/'rep'),'--formats','json'] if False else ['ingest',str(d/'calls.ndjson'),'--tests',str(d/'tests.ndjson'),'-o',str(o/'rep')],out=str(o/'ingest.txt')))
        for k in range(N):
            js.append(dict(cwd=str(o),args=['query','steps',str(o/'rep'),f's{k}','--max-bytes','0'],out=str(o/f's{k}.txt')))
            js.append(dict(cwd=str(o),args=['query','interactions',str(o/'rep'),f's{k}','--json','--max-bytes','0'],out=str(o/f'c{k}.txt')))
            if name in ASSERTED: js.append(dict(cwd=str(o),args=['query','diagram',str(o/'rep'),f's{k}/d0','--out',str(o/f'd{k}.puml')],out=str(o/f'd{k}.txt')))
    return js
print(each(jobs,OUT/'work',LABELS))
ROW=re.compile(r'^\s*(?:[^\s\w]\s*)?(b?\d+(?:\.\d+)*)\s+(N\d+)\b')
grades={}
TREE=collections.defaultdict(lambda:[0,0]); PARENT={}
for name in want:
    for l in LABELS:
        o=OUT/name.replace('+','_')/l.replace('+','_'); g=collections.Counter(); per={}
        for k in range(N):
            _,st=text(o/f's{k}.txt'); rows={}
            m=re.search(r'\b(T\d{4})\b',st); tname=m.group(1) if m else None
            for line in st.splitlines():
                r=ROW.match(line)
                if r: rows[r.group(1)]=r.group(2).lower()
            seen=set()
            for a,x in rows.items():
                up=rows.get(a.rpartition('.')[0]) if '.' in a else None; ok=STEPS[name][tname].get(x,'?')==up; TREE[(name,l)][0 if ok else 1]+=1
            _,ct=text(o/f'c{k}.txt'); 
            for i in json.loads(ct)['items']:
                if str(i.get('type','Request')).lower()=='response': continue
                TREE[(name,l)][0 if tname in seen else 1]+=0; own,anc,q,p,ow=truth[name][tname][i['uri']]; at=i.get('stepPath'); got=rows.get(at) if at else None
                v='none' if not at else 'exact' if got==own else 'above' if got in anc else 'WRONG'
                g[v]+=1; per[(tname,i['uri'])]=(v,got)
        grades[(name,l)]=(g,per)
print(f'{"set":26} {"build":9} {"calls":>6} {"exact":>7} {"above":>6} {"none":>6} {"WRONG":>6}   against 5.35.2: better / worse')
rank={'exact':3,'above':2,'none':1,'WRONG':0}
for name in want:
    basep=grades[(name,LABELS[0])][1]
    for l in LABELS:
        g,per=grades[(name,l)]; n=sum(g.values()); b=sum(rank[per[k][0]]>rank[basep[k][0]] for k in per); w=sum(rank[per[k][0]]<rank[basep[k][0]] for k in per)
        print(f'{name:26} {l:9} {n:6} {100*g["exact"]/n:6.1f}% {100*g["above"]/n:5.1f}% {100*g["none"]/n:5.1f}% {100*g["WRONG"]/n:5.1f}%   '+('' if l==LABELS[0] else f'{b:5} / {w:4}')+f'   rows under a wrong parent: {TREE[(name,l)][1]} of {sum(TREE[(name,l)])}')
json.dump({f'{n}|{l}':{f'{a}|{u}':v for (a,u),v in p.items()} for (n,l),(g,p) in grades.items()},open(OUT/'grades.json','w'))
# where R1 is wrong or worse: how far the call lies from its own step's written edges
for name in want:
    for l in LABELS[1:]:
        per=grades[(name,l)][1]; bp=grades[(name,LABELS[0])][1]; why=collections.Counter()
        for (tn,u),(v,got) in per.items():
            if v!='WRONG' and rank[v]>=rank[bp[(tn,u)][0]]: continue
            own,anc,q,p,ow=truth[name][tn][u]; e=ow.end; s0=ow.start
            where='last ms of its step, whole call in it' if fl(q)==fl(e) and fl(p)<=fl(e) else 'last ms of its step' if fl(q)==fl(e) else 'first ms of its step' if fl(q)==fl(s0) else 'inside its step'
            why[(v+(' (worse)' if rank[v]<rank[bp[(tn,u)][0]] else ''),where)]+=1
        if why: print(f'  {name} {l}: '+'; '.join(f'{v}, {w}: {c}' for (v,w),c in why.most_common(8)))
# assertions: the step each is listed under, and the bar its note is drawn below
AROW=re.compile(r'^\s*(?:[^\s\w]\s*)?(b?\d+(?:\.\d+)*)\s+\u2713\s*(A\d+)\b')
for name in [n for n in want if n in ASSERTED]:
    for l in LABELS:
        o=OUT/name.replace('+','_')/l.replace('+','_'); g=collections.Counter(); bars=collections.Counter(); wrong=[]
        for k in range(N):
            _,st=text(o/f's{k}.txt'); tn=re.search(r'\b(T\d{4})\b',st).group(1); rows={}
            for line in st.splitlines():
                m=ROW.match(line) or AROW.match(line)
                if m: rows[m.group(1)]=m.group(2).lower()
            for a,x in rows.items():
                if x[0]!='a': continue
                own,anc,_=MADE[name][tn][x]; up=rows.get(a.rpartition('.')[0]) if '.' in a else None
                v='right' if up==own else 'above' if up in anc else 'none' if up is None else 'WRONG'; g[v]+=1
                if v=='WRONG': wrong.append((tn,x,own,up))
            bar=None; note=False
            for line in (o/f'd{k}.puml').read_text(encoding='utf-8').splitlines():
                if '<<stepDelimiter>>' in line: bar=line[line.rindex('>')+1:].strip().lower(); note=False
                elif '<<assertionNote>>' in line: note=True
                elif note and (m:=re.search(r'\b(A\d+)\b',line,re.I)): bars['right' if MADE[name][tn][m.group(1).lower()][2]==bar else 'WRONG']+=1; note=False
        n=sum(g.values()); print(f'{name:28} {l:9} assertions {n:5}: right {g["right"]}, above {g["above"]}, none {g["none"]}, WRONG {g["WRONG"]}; notes under a wrong bar {bars["WRONG"]} of {sum(bars.values())}'+('   '+str(wrong[:4]) if wrong and l!='5.35.2' else ''))
