import re,sys,collections
def load(p):
    d=collections.OrderedDict(); k=None
    for l in open(p,encoding='utf-8',errors='replace'):
        l=l.rstrip('\n')
        if l.startswith('## '): k=re.sub(r'  \[exit -?\d+\]$','',l); d[k]=[l.rsplit('[',1)[1]]
        elif k and l: d[k].append(l)
    return d
a,b=load('d-old.txt'),load('d-new.txt'); both=[k for k in a if k in b]
kinds=collections.defaultdict(list)
for k in both:
    if a[k]!=b[k]: kinds[('values' if k.startswith('## values') else 'where')].append(k)
print(len(both),'questions answered by both;',sum(map(len,kinds.values())),'differ')
for t,ks in kinds.items():
    print('==',t,len(ks))
    for k in ks[:int(sys.argv[1])]:
        print(k[3:150]); 
        for x in [x for x in a[k] if x not in b[k]][:3]: print('     - ',x[:150])
        for x in [x for x in b[k] if x not in a[k]][:4]: print('     + ',x[:150])
