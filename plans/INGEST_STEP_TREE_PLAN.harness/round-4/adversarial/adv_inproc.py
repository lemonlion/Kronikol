"""The adversarial inputs of adv2.py with their responses kept (statusCode is a string in the contract; as a number the line is dropped).
python adversarial/adv_inproc.py ../round-3/adversarial/adv2.py <out dir> <labels> [more_cases.py]"""
import json, pathlib, re, sys
sys.stdout.reconfigure(encoding='utf-8',errors='replace'); sys.path.insert(0,str(pathlib.Path(__file__).resolve().parent.parent/'tool'))
from inrun import each, text
src=open(sys.argv[1],encoding='utf-8').read(); head=src[:src.index('def run(args, cwd)')].replace('statusCode=200','statusCode="200"')
out=pathlib.Path(sys.argv[2]).resolve(); labels=sys.argv[3].split(','); more=sys.argv[4] if len(sys.argv)>4 else None
sys.argv=['adv2.py',str(out),'a','b','c']; ns={}; exec(head,ns); C=ns['C']; FLAGS=ns['FLAGS']
if more: exec(open(more,encoding='utf-8').read(),ns)
def jobs(l):
    js=[]
    for case,(tests,calls) in C.items():
        d=out/case/l.replace('+','_'); d.mkdir(parents=True,exist_ok=True)
        (d/'tests.ndjson').write_text('\n'.join(map(json.dumps,tests))+'\n',encoding='utf-8'); (d/'calls.ndjson').write_text('\n'.join(map(json.dumps,calls))+'\n',encoding='utf-8')
        js.append(dict(cwd=str(d),args=['ingest',str(d/'calls.ndjson'),'--tests',str(d/'tests.ndjson'),'-o',str(d/'rep'),*FLAGS.get(case,[])],out=str(d/'ingest.txt')))
        js.append(dict(cwd=str(d),args=['query','interactions',str(d/'rep'),'s0','--json','--max-bytes','0'],out=str(d/'calls.txt')))
    return js
said=each(jobs,out/'work',labels); print({k:v.splitlines()[-1] for k,v in said.items()})
for case in C:
    for l in labels:
        d=out/case/l.replace('+','_'); _,ing=text(d/'ingest.txt'); _,ct=text(d/'calls.txt')
        try: items=json.loads(ct)['items']; reads=' '.join('%s=%s'%(i['uri'].rsplit('/',1)[1],i.get('stepPath') or '-') for i in items if str(i.get('type','Request')).lower()!='response')
        except Exception as e: reads='?? '+ct[-300:]
        once=[x for x in ing.splitlines() if 'at once' in x]; bad=[x for x in ing.splitlines() if 'malformed' in x]
        print(f'{case:22} {l:12} {reads}'+('   SAID: Steps ran at once' if once else '')+('   !! '+bad[0] if bad else ''))
