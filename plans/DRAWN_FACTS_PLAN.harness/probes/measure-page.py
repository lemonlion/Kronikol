import sys,re,json,gzip,base64,html,collections
lane=sys.argv[1]
page=open(f'dec/{lane}.html',encoding='utf-8').read()
d=json.load(open(f'dec/{lane}.json',encoding='utf-8'))
def steps(s):
    for x in (s.get('backgroundSteps') or [])+(s.get('steps') or []):
        yield x
        yield from steps({'steps':x.get('subSteps') or []})
scen=[s for f in d['features'] for s in f['scenarios']]
notes=sum(sum(x.count('<<assertionNote>>\u0020') if False else len(re.findall(r'^hnote across <<assertionNote>>',x,re.M)) for x in s.get('diagrams') or []) for s in scen)
rows=sum(1 for s in scen for x in steps(s) if x.get('assertion'))
calls=[c for s in scen for c in s.get('httpInteractions') or [] if c['type']=='Request']
m=re.search(r'<script id="iflow-segments" type="application/json">(.*?)</script>',page,re.S)
el=json.loads(m.group(1)); data=json.loads(gzip.decompress(base64.b64decode(el['z'])))
table=next(v for k,v in data.items() if k.startswith('~'))
seg={k:v for k,v in data.items() if not k.startswith('~')}
def flame(v):
    while 'sameAs' in v: v=data[v['sameAs']]
    return table['flames'][v['flameAt']] if 'flameAt' in v else None
counts=[len(flame(v)['f']) for v in seg.values() if flame(v)]
ids={'iflow-'+c['requestResponseId'] for c in calls}
have=sum(1 for i in ids if i in seg)
src=collections.Counter(); 
for v in seg.values():
    f=flame(v)
    if f:
        for s in f['f']: src[f['s'][s[0]]]+=1
whole=[int(x) for x in re.findall(r'data-span-count="(\d+)"',page)]
print(json.dumps(dict(lane=lane,version=d['kronikolVersion'][:7],scenarios=len(scen),assertionNotes=notes,assertionSteps=rows,calls=len(calls),callsWithSegment=have,spansOverCalls=sum(counts),maxPerCall=max(counts) if counts else 0,iflowGzipB64=len(el['z']),iflowJson=len(json.dumps(data)),std_json=len(json.dumps(d,ensure_ascii=False)),sources=src.most_common(8))))
