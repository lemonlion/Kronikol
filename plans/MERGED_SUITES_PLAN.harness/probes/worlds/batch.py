import json, os, subprocess, threading
from lib import *
def batch(tool_dir, commands, tag, timeout=3000):
    """commands: list of (args, env). Returns list of (exit, out, err)."""
    fi, fo = f'{R}/batch-{tag}.in', f'{R}/batch-{tag}.out'
    with open(fi, 'w', encoding='utf-8', newline='\n') as f:
        for c in commands:
            args, env = c if isinstance(c, tuple) else (c, {})
            f.write(json.dumps({'args': list(args), 'env': env or {}, 'cwd': LAB}, ensure_ascii=False) + '\n')
    e = dict(os.environ)
    for k in list(e):
        if k.startswith('KRONIKOL') or k in ('GITHUB_ACTIONS', 'TF_BUILD', 'CI'): e.pop(k)
    p = subprocess.run(['pwsh', '-NoProfile', '-NonInteractive', '-File', os.path.join(os.path.dirname(os.path.abspath(__file__)), 'server.ps1'), tool_dir.replace('/', '\\'), fi, fo], capture_output=True, env=e, timeout=timeout)
    if p.returncode: print('SERVER', p.returncode, p.stdout.decode('utf-8','replace')[-2000:], p.stderr.decode('utf-8','replace')[-3000:])
    res = []
    with open(fo, encoding='utf-8') as f:
        for l in f:
            r = json.loads(l); res.append((r['exit'], (r['out'] or '').replace('\r\n','\n'), (r['err'] or '').replace('\r\n','\n')))
    return res
NEWD, BASED = NEW.rsplit('/', 1)[0], BASE.rsplit('/', 1)[0]
def both(commands, tag):
    out = {}
    ts = [threading.Thread(target=lambda n=n, d=d: out.__setitem__(n, batch(d, commands, tag + '-' + n))) for n, d in (('base', BASED), ('new', NEWD))]
    [t.start() for t in ts]; [t.join() for t in ts]
    return out['base'], out['new']
