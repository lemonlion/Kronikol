"""Does the warning come back once the script is compiled? again.py <dotnet> <sdk> <query.cs> <answer> <work>
The issue's repository: a first run, a second, one after the next test run has written query.cs again (the same bytes), one
after a change to a Directory.Build.props above it, and two started together on a script not compiled yet."""
import sys, pathlib, shutil, os, time, concurrent.futures as cf
from probe import *
from cases import CASES
dotnet, sdk, script, answer, work = sys.argv[1:6]
want = pathlib.Path(answer).read_bytes(); text = pathlib.Path(script).read_text(encoding='utf-8')
env = environment(dotnet, work)
def lay(name):
    root = pathlib.Path(work, f'again-{name}-{sdk}'); shutil.rmtree(root, ignore_errors=True)
    write(root, {**CASES['cpm-two-feeds'][1], f'{REPORTS}/query.cs': text, 'global.json': '{"sdk":{"version":"%s","rollForward":"disable"}}' % sdk})
    return root
def go(root, what):
    code, out, err, t = run(dotnet, root / REPORTS, ['run', '--file', 'query.cs', '--', '--describe'], env)
    print(f'{sdk:9} {what:46} exit {code} {judge(want, code, out):9} NU1507 x{out.count(b"NU1507")} {t:.0f} s  {codes(out)}', flush=True)
root = lay('one')
go(root, 'first run'); go(root, 'second run')
time.sleep(1.1); (root / REPORTS / 'query.cs').write_bytes(text.encode('utf-8'))
go(root, 'after a test run wrote the same query.cs again')
write(root, {'Directory.Build.props': '<Project />\n'})
go(root, 'after a Directory.Build.props appeared above it')
two = lay('two')
with cf.ThreadPoolExecutor(2) as pool: list(pool.map(lambda n: go(two, f'two at once on a script not compiled yet, {n}'), (1, 2)))
