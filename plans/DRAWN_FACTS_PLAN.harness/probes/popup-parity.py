# Compares, call by call, the tree `query spans sN/iM --json` gives with the flame rows the page's popup draws.
import sys,re,json,gzip,base64,subprocess
tool,reports,page=sys.argv[1],sys.argv[2],sys.argv[3]
q=lambda *a: json.loads(subprocess.run([tool,'query',*a,'--json','--max-bytes','0'],capture_output=True,encoding='utf-8').stdout)
html=open(page,encoding='utf-8').read()
el=json.loads(re.search(r'<script id="iflow-segments" type="application/json">(.*?)</script>',html,re.S).group(1))
data=json.loads(gzip.decompress(base64.b64decode(el['z'])))
table=next(v for k,v in data.items() if k.startswith('~'))
def flame(v):
    while 'sameAs' in v: v=data[v['sameAs']]
    f=table['flames'][v['flameAt']]
    return [(s[4],f['s'][s[0]],s[1],s[5]) for s in f['f']], int(re.search(r'\((\d+) span',v['title']).group(1)) if 'title' in v else None
raw=json.load(open(sys.argv[4],encoding='utf-8'))
ids={}; n=0
for f in raw['features']:
    for s in f['scenarios']:
        for i,c in enumerate(s.get('httpInteractions') or []):
            if c['type']=='Request': ids['iflow-'+c['requestResponseId']]=(f's{n}/i{i}',s,c)
        n+=1
same=diff=nospans=0; bad=[]
import math
def tree(s,c):
    # the verb's tree is the renderer's own; here the file's spans are laid out independently, without the renderer
    idx=c.get('spans') or []; sp=s.get('spans') or []
    chosen=set(idx); kids={}
    for i in idx:
        p=sp[i].get('parent'); kids.setdefault(p if p in chosen else None,[]).append(i)
    out=[]
    FOLD={('Grpc.Net.Client','System.Net.Http'),('Kronikol.Grpc','Grpc.Net.Client')}
    def children(i):
        ch=sorted(kids.get(i,[]),key=lambda k:(sp[k]['startedAt'],k))
        # fold
        res=[(k,children(k)) for k in ch]
        while i is not None:
            f=[r for r in res if (sp[i]['source'],sp[r[0]]['source']) in FOLD]
            if len(f)!=1: break
            res.remove(f[0]); res+=f[0][1]; res.sort(key=lambda r:(sp[r[0]]['startedAt'],r[0]))
        return res
    def walk(rs,d):
        for k,sub in rs:
            ms=sp[k]['durationMs']; out.append((d,sp[k]['source'],sp[k]['name'],int(math.floor(ms+0.5)) if ms>=1 else 0)); walk(sub,d+1)
    walk(children(None),0)
    return out
for key,v in data.items():
    if key.startswith('~') or 'message' in v or key not in ids: continue
    want,title=flame(v); a,s,c=ids[key]; got=tree(s,c)
    near=len(want)==len(got) and all(w[:3]==g[:3] and abs(w[3]-g[3])<=1 for w,g in zip(want,got)) and (title is None or title==len(c.get('spans') or []))
    if near: same+=1
    else:
        diff+=1; bad.append((a,len(want),len(got),title))
print(f'popups {same+diff}: same tree {same}, different {diff}', bad[:5])
print('calls with spans in the file but no popup:', sum(1 for k,(a,s,c) in ids.items() if c.get('spans') and k not in data))
