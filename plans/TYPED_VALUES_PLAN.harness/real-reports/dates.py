# How date strings are written in a real report, and whether comparing them as text answers as comparing instants does.
import sys,re,collections,datetime as dt
exec(open('census.py').read().split("rep=load")[0])
rep=load(sys.argv[1]); D=re.compile(r'^(\d{4}-\d\d-\d\d)[T ](\d\d:\d\d(?::\d\d)?)(?:\.(\d+))?(Z|[+-]\d\d:?\d\d)?$')
forms=collections.Counter(); inst=collections.defaultdict(set); allv=set()
def leaf(n,f):
    if isinstance(n,dict):
        for v in n.values(): leaf(v,f)
    elif isinstance(n,list):
        for v in n: leaf(v,f)
    elif isinstance(n,str): f(n)
def see(s):
    m=D.match(s)
    if not m: return
    day,t,frac,z=m.groups()
    forms[('T' if 'T' in s else 'space')+' frac='+str(len(frac) if frac else 0)+' zone='+('Z' if z=='Z' else 'none' if not z else 'offset '+z)]+=1
    f=(frac or '')[:6].ljust(6,'0'); base=dt.datetime.fromisoformat(f"{day}T{t if len(t)>5 else t+':00'}.{f}")
    off=0
    if z and z!='Z': off=(1 if z[0]=='+' else -1)*(int(z[1:3])*60+int(z[-2:]))
    i=(base-dt.timedelta(minutes=off), (frac or '').ljust(7,'0')[6:7]); inst[i].add(s); allv.add((i,s))
for f in rep['features']:
    for s in f['scenarios']:
        for i in s.get('httpInteractions') or []:
            c=text(i.get('content'))
            if not c: continue
            try: d=json.loads(re.sub(r'\n\.\.\. \(\d[\d,]* more[^)]*\)\s*$','',c))
            except Exception: continue
            leaf(d,see)
print(sum(forms.values()),'date strings;',len(allv),'distinct texts;',len(inst),'distinct instants')
for k,n in forms.most_common(): print(f'  {n:6} {k}')
multi=[v for v in inst.values() if len(v)>1]
print(len(multi),'instants written in more than one form, e.g.',[sorted(v) for v in multi[:3]])
vs=sorted(allv); same=wrong=0
import itertools
for a,b in itertools.combinations(vs[:1500],2):
    if a[0]==b[0]: continue
    same+=1
    if (a[1].upper()<b[1].upper())!=(a[0]<b[0]): wrong+=1
print(f'{wrong} of {same} pairs of different instants order one way as text and the other way as instants')
