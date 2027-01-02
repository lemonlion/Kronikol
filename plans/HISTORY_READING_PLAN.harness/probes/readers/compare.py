import re,sys
sys.stdout.reconfigure(encoding='utf-8',errors='replace')
old=open(sys.argv[1],encoding='utf-8',errors='replace').read(); new=open(sys.argv[2],encoding='utf-8',errors='replace').read()
norm=lambda s:[re.sub(r'\s+',' ',l).strip() for l in s.splitlines() if l.strip() and not re.match(r'^Kronikol|\s+(gh:100[1-6]|local-[ab]-[1-6])|=====',l)]
def cases(s):
    out={}; cur=None
    for l in norm(s):
        if l.startswith('==='): cur=l.split(':')[0]; out.setdefault(cur,[])
        elif cur: out[cur].append(l)
    return out
o,n=cases(old),cases(new)
for k,v in n.items():
    d=[('-',x) for x in o.get(k,[]) if x not in v]+[('+',x) for x in v if x not in o.get(k,[])]
    print(k,'same' if not d and k in o else '(new case)' if k not in o else '')
    for a,b in d: print('  ',a,b[:260])
