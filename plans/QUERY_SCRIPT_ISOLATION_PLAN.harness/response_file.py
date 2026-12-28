# Does a Directory.Build.rsp above the script reach it? One folder per content, today's script alone, no other build file.
import sys, pathlib, shutil, concurrent.futures as cf
sys.path.insert(0, sys.argv[1])
from probe import *
dotnet, script, answer, work = sys.argv[2:6]
want = pathlib.Path(answer).read_bytes(); text = pathlib.Path(script).read_text(encoding='utf-8'); env = environment(dotnet, work)
CASES = {
 'control, nothing': None,
 'a response file nobody could parse': '-thisIsNoSwitch\n',
 'a property that breaks the build': '-p:TargetFramework=net8.0\n-p:OutputType=Library\n',
 'every message': '-v:diag\n',
}
def one(item):
    name, rsp = item
    root = pathlib.Path(work, 'rsp-' + name.replace(' ', '-').replace(',', '')); shutil.rmtree(root, ignore_errors=True)
    files = {'tests/bin/Reports/query.cs': text, 'global.json': '{"sdk":{"version":"10.0.405","rollForward":"disable"}}'}
    if rsp is not None: files['Directory.Build.rsp'] = rsp
    write(root, files)
    code, out, err, t = run(dotnet, root / 'tests/bin/Reports', ['run', '--file', 'query.cs', '--', '--describe'], env)
    return f'{name:40} exit {code} {judge(want, code, out)} {t:.0f} s'
with cf.ThreadPoolExecutor(2) as pool:
    for line in pool.map(one, CASES.items()): print(line)
