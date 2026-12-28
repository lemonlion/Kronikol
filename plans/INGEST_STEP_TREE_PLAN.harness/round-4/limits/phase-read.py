"""Which phase each call of phase.py's cases took: python limits/phase-read.py <the same out dir>"""
import json, pathlib, sys
sys.path.insert(0,str(pathlib.Path(__file__).resolve().parent.parent/'tool')); sys.stdout.reconfigure(encoding='utf-8'); import inrun
W=pathlib.Path(sys.argv[1]).resolve(); names=['capture bars, placeholder times','capture bars, real times','tests-file bars, real times','tests-file bars, a duration']; labels=['5.35.2','R1','corrected']
jobs=lambda l:[dict(cwd=str(W),args=['query','interactions',str(W/f'{k}-{l}'/'rep'),'s0','--phase',p,'--json','--max-bytes','0'],out=str(W/f'{k}-{l}'/f'p-{p}.txt')) for k in range(4) for p in ('Setup','Action')]
inrun.each(jobs,W/'work',labels)
for k,n in enumerate(names):
    for l in labels:
        got={p:[i['uri'].rsplit('/',1)[1] for i in json.loads(inrun.text(W/f'{k}-{l}'/f'p-{p}.txt')[1])['items']] for p in ('Setup','Action')}
        print(f'{n:34} {l:7} Setup: {", ".join(got["Setup"]) or "-":14} Action: {", ".join(got["Action"]) or "-"}')
