"""The model's answer (spec/r1f_rule.py) against a build's, call by call and row by row, on simulated sets: python -I -B model_vs_build.py <label dir> <set folder>..."""
import json, pathlib, re, shutil, sys, collections
sys.stdout.reconfigure(encoding='utf-8'); sys.dont_write_bytecode=True
sys.path.insert(0,str(pathlib.Path(__file__).resolve().parent.parent.parent/'spec'))
import r1_rule as r1, r1d_rule as r1d, r1f_rule as r1f
r1f.install(); label=sys.argv[1]; total=collections.Counter()
for folder in sys.argv[2:]:
    d=pathlib.Path(folder)
    if d.name=='work': continue
    if not (d/'interactions.ndjson').exists(): shutil.copy(d/'calls.ndjson',d/'interactions.ndjson')
    res,_=r1d.run_case(str(d),'b'); n=bad=rowsbad=0; shown=0
    for addr,m,answers in res.scenarios:
        k=int(addr[1:]); t=(d/label/f'c{k}.txt').read_text(encoding='utf-8').partition('\n')[2]
        got={i['uri']:i.get('stepPath') for i in json.loads(t)['items'] if str(i.get('type','Request')).lower()!='response'}
        for a in answers:
            if a.rec.is_response or a.rec.uri not in got: continue
            n+=1
            if (a.step or None)!=(got.get(a.rec.uri) or None):
                bad+=1
                if shown<3: shown+=1; print('   ',d.name,addr,a.rec.uri,'model',a.step,a.how,'build',got.get(a.rec.uri))
        st=(d/label/f's{k}.txt').read_text(encoding='utf-8').partition('\n')[2]
        rows={r.group(1):r.group(2).lower() for r in (re.match(r'^\s*(?:[^\s\w]\s*)?(b?\d+(?:\.\d+)*)\s+(?:\u2713\s*)?([NA]\d+)\b',l) for l in st.splitlines()) if r}
        want={r.address:r.text.lower().lstrip('\u2713 ') for r in r1.walk(m.bg_roots+m.own_roots)}
        rowsbad+=rows!=want
    total.update(calls=n,differ=bad,trees=len(res.scenarios),trees_differ=rowsbad); print(f'{d.name:26} {n:5} calls, {bad} differ; {len(res.scenarios)} trees, {rowsbad} differ')
print(dict(total))
