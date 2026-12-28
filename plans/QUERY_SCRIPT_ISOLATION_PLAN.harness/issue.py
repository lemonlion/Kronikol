"""The issue's own repository on each SDK, first and second run: issue.py <sdks folder> <installed dotnet> <query.cs> <answer> <work> [sdk ...]"""
import sys, pathlib, shutil, concurrent.futures as cf
from probe import *
sdks, installed, script, answer, work = sys.argv[1:6]
want = pathlib.Path(answer).read_bytes()
text = pathlib.Path(script).read_text(encoding='utf-8')

CPM = '<Project><PropertyGroup><ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally></PropertyGroup></Project>\n'
TWO = '''<?xml version="1.0" encoding="utf-8"?>
<configuration><packageSources><clear />
<add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
<add key="dotnet-public" value="https://pkgs.dev.azure.com/dnceng/public/_packaging/dotnet-public/nuget/v3/index.json" />
</packageSources></configuration>
'''
versions = sys.argv[6:] or ['10.0.100', '10.0.116', '10.0.204', '10.0.300', '10.0.405', '11.0.101']

def one(v):
    own = pathlib.Path(sdks, v, 'dotnet.exe')
    dotnet = str(own) if own.exists() else installed
    root = pathlib.Path(work, 'issue-' + v)
    shutil.rmtree(root, ignore_errors=True)
    write(root, {'Directory.Packages.props': CPM, 'nuget.config': TWO, 'global.json': '{"sdk":{"version":"%s","rollForward":"disable"}}' % v, f'{REPORTS}/query.cs': text})
    env = environment(dotnet, work)
    rows = []
    for n in (1, 2):
        code, out, err, t = run(dotnet, root / REPORTS, ['run', '--file', 'query.cs', '--', '--describe'], env)
        rows.append(f'run {n}: exit {code}, {judge(want, code, out)}, {out.count(b"NU1507")} lines of NU1507 on stdout, {len(err)} bytes on stderr, {t:.1f} s')
    return v, rows
with cf.ThreadPoolExecutor(3) as pool:
    for v, rows in pool.map(one, versions):
        for r in rows: print(f'{v:9} {r}', flush=True)
