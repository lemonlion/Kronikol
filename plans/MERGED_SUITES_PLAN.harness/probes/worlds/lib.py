import json, os, subprocess, hashlib, shutil, sys, re
from compression import zstd
# W: a folder of its own to work in. NEW, BASE: the folders of the two built tools, the one looked at and 5.37.0's, whose reading of a project's own report is the answer.
R = os.environ['W'].replace('\\', '/').rstrip('/')
NEW = os.environ['NEW'].replace('\\', '/').rstrip('/') + '/Kronikol.Tool.dll'
BASE = os.environ['BASE'].replace('\\', '/').rstrip('/') + '/Kronikol.Tool.dll'
LAB = R + '/lab'
os.makedirs(LAB, exist_ok=True)

def sid(suite, feature, name, outline=None, values=None):
    i = f'{feature}::{name}' if outline is None else f'{feature}::{outline}::{name}'
    if suite: i = f'{suite}::{i}'
    if values: i += '::' + '|'.join(f'{k}={values[k]}' for k in sorted(values))
    return hashlib.sha256(i.encode()).hexdigest()[:16]

def scen(id, name, result='Passed', dur=0.1, err=None, **kw):
    s = {"id": id, "name": name, "result": result, "durationSeconds": dur, "errorMessage": err}
    s.update(kw)
    return s

def feat(name, scenarios, **kw):
    f = {"name": name}
    f.update(kw)
    f["scenarios"] = scenarios
    return f

def report(suite, features, start="2026-12-01T09:00:00Z", end="2026-12-01T09:01:00Z", ci=None, run_ids=None, diagnostics=None, interactions=None, version="5.36.5", **kw):
    fs = []
    for f in features:
        f = dict(f)
        fsuite = f.get('suite', suite)
        f['scenarios'] = [dict(s) for s in f['scenarios']]
        for s in f['scenarios']:
            s.setdefault('stableId', sid(fsuite, f['name'], s['name'], s.get('outlineId'), s.get('exampleValues')))
        fs.append(f)
    r = {"formatVersion": 1, "kronikolVersion": version, "mergeableFormatVersion": 1, "suite": suite, "startTime": start, "endTime": end}
    if run_ids is not None: r["runIds"] = run_ids
    r.update({"features": fs, "wholeTestVisualization": "None", "componentRelationships": [], "internalFlowSegments": {}, "wholeTestFlow": {},
         "ciMetadata": ci or {"provider": "None"}, "background": {"calls": 0, "afterScenarioEnd": [], "interactions": []},
         "diagnostics": diagnostics or [], "environment": {"os": "Linux", "runtime": ".NET 10.0"}})
    r.update(kw)
    return r

def gh(run, attempt=1, branch="main", commit="abc"):
    return {"provider": "GitHubActions", "buildNumber": str(run), "branch": branch, "commitSha": commit, "pipelineUrl": f"https://github.example/x/y/actions/runs/{run}", "repository": "x/y", "runId": str(run), "runAttempt": str(attempt)}

def write(path, obj):
    path = path if os.path.isabs(path) else LAB + '/' + path
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, 'w', encoding='utf-8', newline='\n') as f:
        json.dump(obj, f, ensure_ascii=False)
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
    p = subprocess.run(['dotnet', tool, *args], capture_output=True, env=e, cwd=cwd or LAB)
    return p.returncode, p.stdout.decode('utf-8', 'replace').replace('\r\n', '\n'), p.stderr.decode('utf-8', 'replace').replace('\r\n', '\n')

def show(title, res, limit=6000):
    code, out, err = res
    print(f'--- {title}  [exit {code}]')
    print(out.rstrip()[:limit])
    if err.strip(): print('  (stderr)', err.rstrip()[:limit])

def fresh(name):
    p = LAB + '/' + name
    if os.path.isdir(p):
        assert p.startswith(R)
        shutil.rmtree(p)
    os.makedirs(p)
    return p
