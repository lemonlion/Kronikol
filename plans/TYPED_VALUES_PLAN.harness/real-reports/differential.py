# Every scalar path of a real report, asked four ways: `values`, `= its own first value`, `!= it`, and `= it` quoted.
import sys,re,json,collections
exec(open('census.py').read().split("rep=load")[0])
R=sys.argv[1]; rep=load(R+'/TestRunReport.krkl'); first=collections.OrderedDict()
def go(n,p,svc,half):
    if isinstance(n,dict):
        for k,v in n.items():
            if re.fullmatch(r'[\w$-]+',k): go(v,p+'.'+k,svc,half)
    elif isinstance(n,list):
        for v in n: go(v,p+'[*]',svc,half)
    elif not isinstance(n,bool) and n is not None: first.setdefault((svc,half,p),n)
for f in rep['features']:
    for s in f['scenarios']:
        for i in s.get('httpInteractions') or []:
            c=text(i.get('content'))
            if not c: continue
            try: d=json.loads(re.sub(r'\n\.\.\. \(\d[\d,]* more[^)]*\)\s*$','',c))
            except Exception: continue
            go(d,'$',i['serviceName'],i['type'])
out=[]
for n,((svc,half,p),v) in enumerate(first.items()):
    if p.count('.')>4 or 'components' in p or 'channels' in p or 'paths' in p: continue
    lit=str(v); pre='req:' if half=='Request' else ''
    if '\n' in lit or not lit.strip() or lit!=lit.strip() or len(lit)>80: continue
    out.append(dict(id=f'values {svc} {pre}{p}',args=['values',R,'--service',svc,'--path',p,*(['--request'] if pre else [])]))
    for op,q in (('=',lit),('!=',lit),('=','"'+lit+'"')): out.append(dict(id=f'where {svc} {pre}{p} {op} {q}',args=['interactions',R,'--service',svc,'--where',f'{pre}{p} {op} {q}','--count']))
out=out[::int(sys.argv[2])]
open('m/diff.jsonl','w',encoding='utf-8').write('\n'.join(json.dumps(o,ensure_ascii=False) for o in out)); print(len(first),'paths;',len(out),'questions')
