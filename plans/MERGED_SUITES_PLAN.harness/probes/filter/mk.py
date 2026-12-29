import json, os, sys, hashlib, subprocess, shutil, re
from compression import zstd
R = os.environ['W'].replace('\\', '/').rstrip('/')
R2 = os.environ['TOOL'].replace('\\', '/').rstrip('/') + '/Kronikol.Tool.dll'

def sid(suite, feature, name, outline=None, values=None):
    i = f'{feature}::{name}' if outline is None else f'{feature}::{outline}::{name}'
    if suite: i = f'{suite}::{i}'
    if values: i += '::' + '|'.join(f'{k}={values[k]}' for k in sorted(values))
    return hashlib.sha256(i.encode()).hexdigest()[:16]

def diagram(service, path='messages'):
    return ("@startuml\nactor \"Caller\" as caller\nentity \"%s\" as svc\ncaller -> svc: GET: /%s\nsvc --> caller: 200 OK\n@enduml" % (service, path))

def scen(id, name, result='Passed', dur=0.1, err=None, **kw):
    s = {"id": id, "name": name, "result": result, "durationSeconds": dur, "errorMessage": err}
    s.update(kw)
    return s

def feat(name, scenarios, **kw):
    f = {"name": name}; f.update(kw); f["scenarios"] = scenarios
    return f

def report(suite, features, start="2026-12-01T09:00:00Z", end="2026-12-01T09:01:00Z", ci=None, run_ids=None, version="5.36.5", rel=None, **kw):
    fs = []
    for f in features:
        f = dict(f); fsuite = f.get('suite', suite)
        f['scenarios'] = [dict(s) for s in f['scenarios']]
        for s in f['scenarios']:
            s.setdefault('stableId', sid(fsuite, f['name'], s['name'], s.get('outlineId'), s.get('exampleValues')))
        fs.append(f)
    r = {"formatVersion": 1, "kronikolVersion": version, "mergeableFormatVersion": 1, "suite": suite, "startTime": start, "endTime": end}
    if run_ids is not None: r["runIds"] = run_ids
    r.update({"features": fs, "wholeTestVisualization": "None", "componentRelationships": rel or [], "internalFlowSegments": {}, "wholeTestFlow": {},
         "ciMetadata": ci or {"provider": "None"}, "background": {"calls": 0, "afterScenarioEnd": [], "interactions": []},
         "diagnostics": [], "environment": {"os": "Linux", "runtime": ".NET 10.0"}})
    r.update(kw)
    return r

def write(path, obj):
    path = path if os.path.isabs(path) else R + '/' + path
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, 'w', encoding='utf-8', newline='\n') as f: json.dump(obj, f, ensure_ascii=False)
    return path

def read(path):
    raw = open(path, 'rb').read()
    if raw[:4] == b'\x28\xb5\x2f\xfd': raw = zstd.decompress(raw)
    return json.loads(raw.decode('utf-8-sig'))

def run(tool, *args, env=None, cwd=None):
    e = dict(os.environ)
    for k in list(e):
        if k.startswith('KRONIKOL') or k in ('GITHUB_ACTIONS', 'TF_BUILD', 'CI'): e.pop(k)
    if env: e.update(env)
    p = subprocess.run(['dotnet', tool, *args], capture_output=True, env=e, cwd=cwd or R)
    return p.returncode, p.stdout.decode('utf-8', 'replace').replace('\r\n', '\n'), p.stderr.decode('utf-8', 'replace').replace('\r\n', '\n')

def show(title, res, limit=6000):
    code, out, err = res
    print(f'--- {title}  [exit {code}]')
    print(out.rstrip()[:limit])
    if err.strip(): print('  (stderr)', err.rstrip()[:limit])

def fresh(name):
    p = R + '/' + name
    if os.path.isdir(p): shutil.rmtree(p)
    os.makedirs(p); return p

def merge(name, reports, tool=R2, title='Combined', extra=()):
    """reports: list of report objects; writes them under <name>/in and merges to <name>/out-<tool>"""
    root = fresh(name)
    files = [write(f'{name}/in/{i:02}/TestRunReport.json', r) for i, r in enumerate(reports)]
    res = run(tool, 'merge', *files, '-o', f'{root}/out/Combined.html', '-t', title, *extra)
    return res, f'{root}/out'
