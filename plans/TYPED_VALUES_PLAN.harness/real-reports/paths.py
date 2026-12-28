# In a real report: at how many different paths does one field sit, per service? And how many fields sit at one path only?
import sys,re,collections
exec(open('census.py').read().split("rep=load")[0])
rep=load(sys.argv[1]); at=collections.defaultdict(lambda: collections.defaultdict(set)); kinds=collections.defaultdict(lambda: collections.defaultdict(collections.Counter))
def go(n,p,svc,half):
    if isinstance(n,dict):
        for k,v in n.items():
            if not k.startswith('$'): at[svc][k].add(half+' '+p+'.'+k)
            go(v,p+'.'+k,svc,half)
    elif isinstance(n,list):
        for v in n: go(v,p+'[*]',svc,half)
for f in rep['features']:
    for s in f['scenarios']:
        for i in s.get('httpInteractions') or []:
            c=text(i.get('content'))
            if not c: continue
            try: d=json.loads(re.sub(r'\n\.\.\. \(\d[\d,]* more[^)]*\)\s*$','',c))
            except Exception: continue
            go(d,'$',i.get('dependencyCategory') or 'HTTP',i['type'][:4].lower())
for svc in sorted(at):
    m=[k for k,v in at[svc].items() if len(v)>1]
    print(f"{svc:13} {len(at[svc]):4} fields, {len(m):4} ({100*len(m)//len(at[svc])}%) at more than one path; most: "+"; ".join(f"{k} at {len(at[svc][k])}" for k in sorted(m,key=lambda k:-len(at[svc][k]))[:4]))
for p in sorted(at['MongoDB']['RecipeName']): print('   MongoDB RecipeName:',p)
