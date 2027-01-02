import base64, gzip, pathlib, re, subprocess, sys
root, tool = pathlib.Path(sys.argv[1]), sys.argv[2]
B = re.compile(r'H4sI[A-Za-z0-9+/]{20,}={0,2}')
def inflate(t, d=0):
    t = t.replace('\\u002B', '+').replace('\\u002F', '/'); out = [t]
    if d < 4:
        for m in B.findall(t):
            try: out += inflate(gzip.decompress(base64.b64decode(m + '=' * (-len(m) % 4))).decode('utf-8', 'replace'), d + 1)
            except Exception: pass
    return out
def read(p):
    if p.suffix == '.html':
        q = p.with_suffix('.plain'); subprocess.run(['dotnet', tool, 'decode', str(p), '-o', str(q)], capture_output=True)
        t = q.read_text(encoding='utf-8', errors='replace') if q.exists() else p.read_text(encoding='utf-8', errors='replace'); q.unlink(missing_ok=True)
    else: t = p.read_text(encoding='utf-8', errors='replace')
    w = '\n'.join(inflate(t)); return w + '\n' + re.sub(r'(\\+n|\r?\n|\u200b|<U\+200B>) *', '', w)
for p in sorted(q for d in sys.argv[3:] for q in (pathlib.Path(d)).rglob('*') if q.is_file() and q.suffix != '.plain'):
    t = read(p); hit = [s for s in ('SECRETPATH', 'SECRETNOTE', 'SECRETERROR', 'SECRETSPAN') if s in t]
    if hit: print(f"{p.parent.name}/{p.name:26} {' '.join(hit)}")
