# Counts, per dependency category, the shapes numbers and dates arrive in, over every DISTINCT body of a report.
import sys, json, re, hashlib, compression.zstd as z, zlib, base64, collections
def load(p):
    b=open(p,'rb').read()
    i=b.find(b'\x28\xb5\x2f\xfd')
    return json.loads(z.decompress(b[i:]))
def text(v):
    if isinstance(v,dict) and '$z' in v:
        raw=base64.b64decode(v['$z'])
        for w in (31,-15,15):
            try: return zlib.decompress(raw,w).decode('utf-8')
            except Exception: pass
        return None
    return v
NUM=re.compile(r'^-?\d+(\.\d+)?([eE][+-]?\d+)?$')
DATE=re.compile(r'^\d{4}-\d\d-\d\d([T ]\d\d:\d\d)')
def walk(n,path,out):
    if isinstance(n,dict):
        ks=list(n)
        if len(ks)==1 and ks[0].startswith('$'): out.append(('wrapped '+ks[0],path,n)); return
        if len(ks)==1 and ks[0] in ('N','S','BOOL','M','L','B','SS','NS','NULL'): out.append(('dynamo '+ks[0],path,n))
        for k,v in n.items(): walk(v,path+'.'+k,out)
    elif isinstance(n,list):
        for v in n: walk(v,path+'[*]',out)
    elif isinstance(n,bool) or n is None: out.append(('bool/null',path,n))
    elif isinstance(n,(int,float)): out.append(('number',path,n))
    else:
        out.append(('numeric string' if NUM.match(n) else 'date string' if DATE.match(n) else 'string',path,n))
rep=load(sys.argv[1]); per=collections.defaultdict(collections.Counter); ex={}; seen=collections.defaultdict(set); nj=collections.Counter()
def inter(h):
    for i in h.get('httpInteractions',[]) or []: yield i
def scen(r):
    for f in r['features']:
        for s in f['scenarios']: yield s
for s in scen(rep):
    for i in inter(s):
        c=text(i.get('content'))
        if not c: continue
        cat=(i.get('dependencyCategory') or '-')+' '+(i.get('serviceName') or '')
        h=hashlib.sha1(c.encode()).hexdigest()
        if h in seen[cat]: continue
        seen[cat].add(h)
        try: d=json.loads(c)
        except Exception:
            m=re.sub(r'\n\.\.\. \(\d[\d,]* more[^)]*\)\s*$','',c)
            try: d=json.loads(m)
            except Exception: nj[cat]+=1; continue
        out=[]; walk(d,'$',out)
        for k,p,v in out:
            per[cat][k]+=1
            if k not in('string','number','bool/null'): ex.setdefault((cat,k),[]).append((p,v))
for cat in sorted(per):
    print(f'{cat}: {len(seen[cat])} bodies, {nj[cat]} not JSON; '+', '.join(f'{k} {n}' for k,n in per[cat].most_common()))
    for (c,k),v in ex.items():
        if c==cat and k!='date string':
            u=collections.OrderedDict((p,x) for p,x in v)
            print('     ',k,'e.g.','; '.join(f'{p} = {json.dumps(x,ensure_ascii=False)[:70]}' for p,x in list(u.items())[:4]))
for cat in nj:
    if cat not in per: print(f'{cat}: {len(seen[cat])} bodies, all {nj[cat]} not JSON')
