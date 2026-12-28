"""The build files of public .NET repositories: sample_fetch.py <lists folder> <out> <part>/<parts>

<lists folder> holds #218's sample (repository names by stratum). For each repository: one call for its file list, then
its MSBuild and NuGet files alone, each at its own path under <out>/<owner>__<name>/. Nothing is cloned or built.
_repo.json keeps the commit, the test projects and what was fetched."""
import json, pathlib, subprocess, sys, urllib.parse, urllib.request
from concurrent.futures import ThreadPoolExecutor
lists, out, part = pathlib.Path(sys.argv[1]), pathlib.Path(sys.argv[2]), sys.argv[3]
i, n = map(int, part.split('/'))
names = sorted({r for f in lists.glob('*.json') for r, v in json.loads(f.read_text(encoding='utf-8')).items() if v})[i::n]
WANTED = ('.props', '.targets')
def one(repo):
    folder = out / repo.replace('/', '__')
    if (folder / '_repo.json').exists(): return 'had'
    done = subprocess.run(['gh', 'api', f'repos/{repo}/git/trees/HEAD?recursive=1'], capture_output=True)
    if done.returncode: return 'unreadable'
    tree = json.loads(done.stdout.decode('utf-8'))
    blobs = [(e['path'], e.get('size', 0)) for e in tree['tree'] if e['type'] == 'blob']
    want = [p for p, s in blobs if s < 400_000 and (p.lower().endswith(WANTED) or p.lower().rsplit('/', 1)[-1] in ('nuget.config', 'global.json', 'version.json'))][:400]
    projects = [p for p, _ in blobs if p.lower().endswith(('.csproj', '.fsproj'))]
    got = 0
    for p in want:
        try:
            url = f'https://raw.githubusercontent.com/{repo}/{tree["sha"] if False else "HEAD"}/{urllib.parse.quote(p)}'
            data = urllib.request.urlopen(urllib.request.Request(url, headers={'User-Agent': 'build-file-survey'}), timeout=30).read()
        except Exception: continue
        target = (folder / p).resolve()
        if folder.resolve() not in target.parents: continue
        target.parent.mkdir(parents=True, exist_ok=True); target.write_bytes(data); got += 1
    folder.mkdir(parents=True, exist_ok=True)
    (folder / '_repo.json').write_text(json.dumps({'repo': repo, 'tree': tree['sha'], 'truncated': tree.get('truncated', False), 'projects': projects, 'fetched': got, 'wanted': len(want)}))
    return 'ok'
with ThreadPoolExecutor(8) as pool: results = list(pool.map(one, names))
print(part, {r: results.count(r) for r in set(results)})
