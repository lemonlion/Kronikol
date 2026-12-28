"""Two queries started together: together.py <dotnet> <sdk> <query.cs> <beside.props> <answer> <work> [seconds]

Three moments: a script never compiled, one a test run has just written again with the same bytes, and one that nothing has
touched since it was compiled. Rounds until the time given for each is spent; a query that does not print the answer alone
counts as failed, with what the compiler said."""
import sys, pathlib, shutil, time, collections, concurrent.futures as cf
from probe import *

dotnet, sdk, script, props, answer, work = sys.argv[1:7]
seconds = float(sys.argv[7]) if len(sys.argv) > 7 else 15
want = pathlib.Path(answer).read_bytes()
text = pathlib.Path(script).read_bytes()
env = environment(dotnet, work)

def lay(name):
    root = pathlib.Path(work, f'together-{sdk}-{name}'); shutil.rmtree(root, ignore_errors=True)
    folder = root / 'Reports'; folder.mkdir(parents=True)
    (root / 'global.json').write_text('{"sdk":{"version":"%s","rollForward":"disable"}}' % sdk)
    (folder / 'query.cs').write_bytes(text); (folder / 'Directory.Build.props').write_bytes(pathlib.Path(props).read_bytes())
    return folder

def go(folder):
    code, out, err, t = run(dotnet, folder, ['run', '--file', 'query.cs', '--', '--describe'], env)
    return judge(want, code, out), codes(out + err)

def moment(name, prepare):
    rounds, bad, said, start = 0, 0, collections.Counter(), time.time()
    with cf.ThreadPoolExecutor(2) as pool:
        while time.time() - start < seconds:
            folder = prepare(rounds); rounds += 1
            answers = list(pool.map(go, [folder, folder]))
            if any(verdict != 'clean' for verdict, _ in answers): bad += 1
            said.update(code for verdict, code in answers if verdict != 'clean')
    print(f'SDK {sdk}  {name:46} {bad} of {rounds} pairs had a failed query  {dict(said) if said else ""}', flush=True)

moment('never compiled', lambda n: lay(f'new-{n}'))
one = lay('one'); go(one)
def again(n): (one / 'query.cs').write_bytes(text); return one
moment('written again by a test run, the same bytes', again)
go(one)
moment('compiled, and nothing written since', lambda n: one)
