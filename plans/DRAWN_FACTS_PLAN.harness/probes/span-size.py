# What recording spans adds to a data file: the same file with and without each part, compressed the same way.
# usage: span-size.py <decoded report.json> [zstd level]     (Python 3.14, whose standard library has zstd)
import copy,json,sys
from compression import zstd
d=json.load(open(sys.argv[1],encoding='utf-8')); level=int(sys.argv[2]) if len(sys.argv)>2 else 19
def size(x):
    raw=json.dumps(x,ensure_ascii=False,separators=(',',':')).encode()
    return len(raw),len(zstd.compress(raw,level))
def without(*keys,calls=False,root=False,spans=False):
    x=copy.deepcopy(d)
    if root: x.pop('internalFlow',None)
    for f in x['features']:
        for s in f['scenarios']:
            if spans: s.pop('spans',None)
            for p in s.get('spans') or []:
                for k in keys: p.pop(k,None)
            if calls:
                for c in s.get('httpInteractions') or []: c.pop('spans',None); c.pop('spansLeftOut',None)
    return x
base=size(without(calls=True,root=True,spans=True)); full=size(d)
n=sum(len(s.get('spans') or []) for f in d['features'] for s in f['scenarios'])
print(f'{n} spans recorded, {d.get("internalFlow",{}).get("captured")} captured')
row=lambda name,s: print(f'{name:34} {s[0]:>11,} bytes as JSON {100*(s[0]/base[0]-1):+6.1f}%   {s[1]:>9,} compressed {100*(s[1]/base[1]-1):+6.1f}%')
row('without spans',base); row('as proposed',full); row('without span ids',size(without('spanId'))); row('without span and trace ids',size(without('spanId','traceId')))
