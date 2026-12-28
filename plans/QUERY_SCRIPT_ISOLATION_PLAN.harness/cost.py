"""What the file beside the script costs a repository that has no build files, half of the sample: cost.py <dotnet> <sdk> <query.cs> <beside.props> <answer> <work> [rounds]

Two folders with nothing above them, one with the script alone and one with the file beside it, asked in turn so that a busy
machine slows both alike. Four queries each round: the first (nothing compiled), the next, one after a test run has written
query.cs again with the same bytes, and the next after that. The SDK's own reason for what it did is printed beside the time."""
import sys, os, pathlib, shutil, statistics, time
from probe import *

dotnet, sdk, script, props, answer, work = sys.argv[1:7]
rounds = int(sys.argv[7]) if len(sys.argv) > 7 else 3
want = pathlib.Path(answer).read_bytes()
text = pathlib.Path(script).read_text(encoding='utf-8')
beside = pathlib.Path(props).read_bytes()
env = environment(dotnet, work, {'DOTNET_CLI_CONTEXT_VERBOSE': None})
REASON = re.compile(rb'^(No need to build|Building because[^.:]*|Compiling because[^.:]*|Using CSC[^.:]*)', re.M | re.I)

def lay(form, n):
    root = pathlib.Path(work, f'cost-{form}-{sdk}-{n}'); shutil.rmtree(root, ignore_errors=True)
    (root / 'Reports').mkdir(parents=True)
    (root / 'global.json').write_text('{"sdk":{"version":"%s","rollForward":"disable"}}' % sdk)
    (root / 'Reports' / 'query.cs').write_bytes(text.encode('utf-8'))
    if form == 'beside': (root / 'Reports' / 'Directory.Build.props').write_bytes(beside)
    return root / 'Reports'

def go(folder):
    code, out, err, t = run(dotnet, folder, ['run', '--file', 'query.cs', '--', '--describe'], env)
    return t, judge(want, code, out)

def why(folder):
    """The same query once more with the SDK's reasons on, not timed."""
    code, out, err, t = run(dotnet, folder, ['run', '--file', 'query.cs', '--', '--describe'], {**env, 'DOTNET_CLI_CONTEXT_VERBOSE': 'true'})
    return '; '.join(dict.fromkeys(m.decode(errors='replace') for m in REASON.findall(out + err))) or '(none printed)'

STEPS = ('first query', 'the next query', 'after a test run wrote query.cs again', 'the next query after that')
times = {(form, step): [] for form in ('alone', 'beside') for step in STEPS}
for n in range(rounds):
    folders = {form: lay(form, n) for form in (('alone', 'beside') if n % 2 == 0 else ('beside', 'alone'))}
    for step in STEPS:
        if step.startswith('after a test run'):
            time.sleep(1.1)
            for folder in folders.values(): (folder / 'query.cs').write_bytes(text.encode('utf-8'))
        for form, folder in folders.items():
            t, verdict = go(folder)
            if verdict != 'clean': print(f'NOT CLEAN: {form} {step} round {n}: {verdict}')
            times[form, step].append(t)
print(f'SDK {sdk}, {rounds} rounds, seconds (fastest / median)')
for step in STEPS:
    print(f'  {step:40} ' + '   '.join(f'{form}: {min(times[form, step]):5.1f} / {statistics.median(times[form, step]):5.1f}' for form in ('alone', 'beside')))
for form in ('alone', 'beside'):
    folder = lay(form, 'why')
    first = why(folder); time.sleep(1.1); (folder / 'query.cs').write_bytes(text.encode('utf-8'))
    print(f'  {form}: first: {first} | query.cs written again: {why(folder)} | then: {why(folder)}')
