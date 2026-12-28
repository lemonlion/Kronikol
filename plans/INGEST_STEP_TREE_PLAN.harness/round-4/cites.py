"""Every file:line citation in the plan, read at the plan's commit and at main's tip: same text (where it moved to), or changed."""
import re, subprocess, sys, collections
sys.stdout.reconfigure(encoding='utf8')
repo='C:/Code/Kronikol'; old='55999241'; new=sys.argv[2] if len(sys.argv)>2 else 'origin/main'
plan=open(sys.argv[1],encoding='utf8').read().split('\n')
files=subprocess.run(['git','-C',repo,'ls-tree','-r','--name-only',old],capture_output=True,text=True,encoding='utf8').stdout.split('\n')
by=collections.defaultdict(list)
for f in files: by[f.split('/')[-1]].append(f)
cache={}
def text(rev,f):
    k=(rev,f)
    if k not in cache:
        r=subprocess.run(['git','-C',repo,'show',f'{rev}:{f}'],capture_output=True); cache[k]=r.stdout.decode('utf8','replace').split('\n') if r.returncode==0 else None
    return cache[k]
pref=['src/Kronikol/','src/Kronikol.Tool/','tests/Kronikol.Tests/','']
def find(name):
    c=[f for f in by.get(name,[])]
    if not c: return None
    c.sort(key=lambda f: next((i for i,p in enumerate(pref) if f.startswith(p)),9)); return c[0]
seen={}
last=None
for n,line in enumerate(plan,1):
    for m in re.finditer(r'(?:([A-Za-z_][\w.\-]*\.(?:cs|md|ts|js|py))|(?<=[\s(,]))(?::)(\d+)(?:-(\d+))?((?:, ?\d+(?:-\d+)?)*)',line):
        name=m.group(1) or last
        if not name: continue
        if m.group(1): last=name
        f=find(name)
        ranges=[(int(m.group(2)),int(m.group(3) or m.group(2)))]
        for x in re.findall(r'(\d+)(?:-(\d+))?',m.group(4) or ''): ranges.append((int(x[0]),int(x[1] or x[0])))
        for a,b in ranges: seen.setdefault((name,f,a,b),[]).append(n)
for (name,f,a,b),ls in sorted(seen.items(),key=lambda x:(str(x[0][1]),x[0][2])):
    if f is None: print(f'?? {name}:{a}-{b} not in repo (plan lines {ls})'); continue
    o=text(old,f); w=text(new,f)
    if o is None or a>len(o): print(f'!! {f}:{a}-{b} beyond the file at {old} (plan {ls})'); continue
    block=o[a-1:b]
    where=[i+1 for i in range(len(w)-len(block)+1) if w[i:i+len(block)]==block] if w else []
    first=next((l.strip() for l in block if l.strip()),'')
    if a in where: st='same'
    elif where: st='moved to '+','.join(map(str,[min(where,key=lambda x:abs(x-a))]))
    else: st='CHANGED'
    print(f'{st:18} {f}:{a}-{b} plan {ls} | {first[:130]}')
