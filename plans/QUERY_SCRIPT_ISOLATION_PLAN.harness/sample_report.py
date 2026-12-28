"""What the sampled repositories hand to a script in a test project's reports folder: sample_report.py <sample> <eval.jsonl ...>"""
import json, pathlib, re, sys
import xml.etree.ElementTree as ET
sample = pathlib.Path(sys.argv[1])
rows = [json.loads(l) for f in sys.argv[2:] for l in open(f, encoding='utf-8')]
none = [r for r in rows if r.get('none')]; errors = [r for r in rows if r.get('error')]
rows = [r for r in rows if not r.get('none') and not r.get('error')]

def feeds(r):
    """The remote feeds in force at the script's folder: nuget.config files from the root down, <clear/> honoured, nuget.org as the machine's own."""
    folder = sample / r['repo'].replace('/', '__'); at = pathlib.PurePosixPath(r['project']).parent
    chain = [p for p in reversed([at, *at.parents])]
    found, mapped = {'nuget.org': 'https://api.nuget.org/v3/index.json'}, False
    for p in chain:
        d = folder / p
        if not d.is_dir(): continue
        for f in d.iterdir():
            if f.name.lower() != 'nuget.config': continue
            try: root = ET.fromstring(f.read_text(encoding='utf-8-sig', errors='replace').strip())
            except ET.ParseError: continue
            s = root.find('packageSources')
            for e in (s if s is not None else []):
                if e.tag == 'clear': found.clear()
                elif e.tag == 'add' and str(e.get('value', '')).lower().startswith('http'): found[e.get('key')] = e.get('value')
                elif e.tag == 'remove': found.pop(e.get('key'), None)
            dis = root.find('disabledPackageSources')
            for e in (dis if dis is not None else []):
                if e.tag == 'add' and str(e.get('value')).lower() == 'true': found.pop(e.get('key'), None)
            if root.find('packageSourceMapping') is not None and len(root.find('packageSourceMapping')): mapped = True
    return found, mapped

true = lambda r, k: str(r[k]).lower() == 'true'
def pct(xs): return f'{len(xs):4} ({100 * len(xs) / len(rows):.0f}%)'
kinds = {
 'reads any build file of the repository': [r for r in rows if r['imports']],
 'central package versions': [r for r in rows if true(r, 'cpm')],
 '  and two or more feeds, not mapped (NU1507, #114)': [r for r in rows if true(r, 'cpm') and len(feeds(r)[0]) > 1 and not feeds(r)[1]],
 '  and a PackageReference without a version (NU1015 with the issue\'s property)': [r for r in rows if true(r, 'cpm') and set(r['versionless']) - set(r['global'])],
 '  and a GlobalPackageReference': [r for r in rows if true(r, 'cpm') and r['global']],
 'packages for every project': [r for r in rows if r['packages'] or r['global']],
 'a Using for every project': [r for r in rows if r['usings']],
 'a source file for every project': [r for r in rows if r['compile']],
 'a project or assembly reference for every project': [r for r in rows if r['projects'] or r['references']],
 'TargetFrameworks without net10.0': [r for r in rows if r['frameworks'] and 'net10.0' not in r['frameworks'].split(';')],
 'warnings as MSBuild errors': [r for r in rows if true(r, 'msbuildErrors')],
 'package lock files': [r for r in rows if true(r, 'lockFile')],
 'an output folder inside the repository': [r for r in rows if r['outside'] or r['artifacts']],
 'targets in the props': [r for r in rows if r['targets']],
}
print(f'{len(rows)} repositories with a project ({sum(r["test"] for r in rows)} of them with a test project), {len(none)} without one, {len(errors)} whose settings do not load')
for k, v in kinds.items(): print(f'{pct(v)}  {k}')
hit = {r['repo'] for k, v in kinds.items() if k.strip().startswith(('and two', 'packages', 'a Using', 'a source', 'a project', 'TargetFrameworks', 'package lock', 'an output', 'targets')) for r in v}
print(f'{len(hit):4} ({100 * len(hit) / len(rows):.0f}%)  any of: NU1507, packages, usings, sources, references, frameworks, lock files, output folders, targets')
print('\nwhich'); 
for k, v in kinds.items():
    if k.strip().startswith(('and two', 'and a Pack', 'and a Glob', 'a Using', 'a source', 'TargetFrameworks', 'warnings', 'package lock')): print(f'  {k.strip()}: ' + ', '.join(r['repo'] for r in v[:14]) + (' ...' if len(v) > 14 else ''))
print('\nerrors')
for r in errors: print('  ', r['repo'], r['error'][:170])
