"""Runs jobs for several Kronikol builds at once, each build in one process (Program.cs), so a check of many small ingests costs one start.

Set PROBE_TOOLS to a JSON file {"label": "folder holding that build's Kronikol.Tool.dll"} and PROBE_INPROC to inproc.exe, built from inproc.csproj.
The labels this round used: 5.35.2 (the published tool), R1 (the build as it stands), R1+trim (with round-3's trim.py), corrected (with round4.py on top of that)."""
import json, os, pathlib, subprocess
from concurrent.futures import ThreadPoolExecutor
TOOLS={k:pathlib.Path(v) for k,v in json.load(open(os.environ['PROBE_TOOLS'],encoding='utf-8')).items()}
EXE=pathlib.Path(os.environ['PROBE_INPROC'])
ENV=dict(os.environ,KRONIKOL_HISTORY='off',KRONIKOL_KEEP_RUNS='off')
def run(label,jobs,work,timeout=1500):
    work.mkdir(parents=True,exist_ok=True); f=work/f'jobs-{label.replace("+","_")}.jsonl'
    f.write_text('\n'.join(json.dumps(j) for j in jobs)+'\n',encoding='utf-8')
    p=subprocess.run([str(EXE),str(TOOLS[label]),str(f)],env=ENV,cwd=work,capture_output=True,text=True,encoding='utf-8',errors='replace',timeout=timeout)
    return p.stdout.strip()+(' '+p.stderr.strip()[-600:] if p.returncode else '')
def each(jobs_of,work,labels=None):
    labels=labels or list(TOOLS)
    with ThreadPoolExecutor(3) as ex: return dict(zip(labels,ex.map(lambda l: run(l,jobs_of(l),work),labels)))
def text(p):
    t=pathlib.Path(p).read_text(encoding='utf-8'); code,_,rest=t.partition('\n'); return code,rest
