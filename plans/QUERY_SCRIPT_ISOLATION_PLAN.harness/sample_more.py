"""The other files those build files name, for the repositories replayed: sample_more.py <sample> <eval.jsonl ...>
Signing keys, analyzer configuration and the shared source files, so that a replay does not fail for a file the survey left out."""
import json, pathlib, subprocess, sys, urllib.parse, urllib.request
from concurrent.futures import ThreadPoolExecutor
sample = pathlib.Path(sys.argv[1])
rows = [json.loads(l) for f in sys.argv[2:] for l in open(f, encoding='utf-8')]
rows = [r for r in rows if r.get('imports')]
def one(r):
    repo = r['repo']; folder = sample / repo.replace('/', '__')
    if (folder / '_more').exists(): return 0
    done = subprocess.run(['gh', 'api', f'repos/{repo}/git/trees/HEAD?recursive=1'], capture_output=True)
    if done.returncode: return -1
    blobs = [e['path'] for e in json.loads(done.stdout.decode('utf-8'))['tree'] if e['type'] == 'blob' and e.get('size', 0) < 400_000]
    shared = {pathlib.PurePath(c.replace('\\', '/')).name.lower() for c in r['compile']}
    want = [p for p in blobs if p.lower().endswith(('.snk', '.ruleset', '.globalconfig', '.editorconfig', 'stylecop.json', 'bannedsymbols.txt')) or p.rsplit('/', 1)[-1].lower() in shared][:200]
    got = 0
    for p in want:
        try: data = urllib.request.urlopen(urllib.request.Request(f'https://raw.githubusercontent.com/{repo}/HEAD/{urllib.parse.quote(p)}', headers={'User-Agent': 'build-file-survey'}), timeout=30).read()
        except Exception: continue
        target = (folder / p).resolve()
        if folder.resolve() not in target.parents: continue
        target.parent.mkdir(parents=True, exist_ok=True); target.write_bytes(data); got += 1
    (folder / '_more').write_text(str(got)); return got
with ThreadPoolExecutor(12) as pool: counts = list(pool.map(one, rows))
print(len(rows), 'repositories,', sum(c for c in counts if c > 0), 'files,', counts.count(-1), 'unreadable')
