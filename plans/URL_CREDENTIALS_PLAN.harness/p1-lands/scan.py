"""Which credential is in which file. Pages are decoded with `kronikol decode`; every gzip+base64 payload is inflated,
after the JSON escapes a page writes inside its base64 (\\u002B for +) are undone; a label's display breaks are joined.
Usage: python -I scan.py <out> <kronikol.dll>"""
import base64, gzip, pathlib, re, subprocess, sys, zlib, concurrent.futures as cf
out, tool = pathlib.Path(sys.argv[1]), sys.argv[2]
rows = [l.split('\t') for l in (out/'secrets.tsv').read_text(encoding='utf-8').splitlines()]
B64 = re.compile(r'[A-Za-z0-9+/]{40,}={0,2}')
def inflate(text, depth=0):
    text = text.replace('\\u002B', '+').replace('\\u002F', '/').replace('\\u002b', '+')
    parts = [text]
    if depth > 3: return parts
    for m in B64.finditer(text):
        s = m.group()
        if not s.startswith('H4sI'): continue
        try: raw = gzip.decompress(base64.b64decode(s + '=' * (-len(s) % 4)))
        except Exception: continue
        parts += inflate(raw.decode('utf-8', 'replace'), depth + 1)
    return parts
def read(p):
    if p.suffix == '.html' and p.stat().st_size:
        plain = p.with_suffix('.plain')
        r = subprocess.run(['dotnet', tool, 'decode', str(p), '-o', str(plain)], capture_output=True, text=True)
        text = plain.read_text(encoding='utf-8', errors='replace') if plain.exists() else p.read_text(encoding='utf-8', errors='replace')
        plain.unlink(missing_ok=True)
    else: text = p.read_text(encoding='utf-8', errors='replace')
    whole = '\n'.join(inflate(text))
    return whole + '\n' + re.sub(r'(\\+n|\r?\n|\u200b|<U\+200B>) *', '', whole)
files = sorted(p for p in out.rglob('*') if p.is_file() and p.name != 'secrets.tsv' and p.suffix != '.plain')
with cf.ThreadPoolExecutor(8) as ex: texts = dict(zip(files, ex.map(read, files)))
seen = {}
for p, t in texts.items():
    hit = [r[0] for r in rows if r[2] in t]
    seen.setdefault(p.name if p.parent.name != 'ledger' else 'ledger/' + p.name, {})[p.parent.name] = hit
for name, by in sorted(seen.items()):
    sets = {tuple(v) for v in by.values()}
    for dirs, hit in ([('all', next(iter(sets)))] if len(sets) == 1 else [(d, tuple(v)) for d, v in by.items()]):
        print(f"{name:26} {dirs:6} {len(hit):2} of {len(rows)}  {' '.join(h[4:] for h in hit)}")
print()
for r in rows:
    where = sorted({p.name for p, t in texts.items() if r[2] in t})
    print(f"{r[0]}  {r[1]:44} {len(where):2} files  {', '.join(where)}")
