"""Mutants in one build: every one compiled into one copy of the sources behind a switch, and each run by naming it in KRONIKOL_MUTANT.

usage: breaks-build.py TREE FASTOUT SCRATCH LANES MODULE.py [build|run|all] [name...]

MODULE.py holds M = [(name, 'classes separated by spaces', [(file, kind, old, new), ...])]. `old` stands exactly once in the file. Kinds:
  e  an expression: old becomes (on ? new : old)
  s  statements: old becomes if (on) { new } else { old }
  r  as written: old becomes new, in which {M} is the condition
FASTOUT is the built output of the small test project; its libraries are taken from the copy.
"""
import os, re, shutil, subprocess, sys, threading, queue, runpy, time

tree, fast, scratch, lanes, module = sys.argv[1], sys.argv[2], sys.argv[3], int(sys.argv[4]), sys.argv[5]
what = sys.argv[6] if len(sys.argv) > 6 else 'all'
only = sys.argv[7:]
sys.stdout.reconfigure(encoding='utf-8')
MODULE = runpy.run_path(module)
M = MODULE['M']
# What caught each in an earlier run, and what the module says is to catch it: tried first, by itself.
HINTS = {}
for earlier in os.environ.get('MUT_HINTS', '').split(';'):
    if earlier and os.path.exists(earlier):
        for line in open(earlier, encoding='utf-8', errors='replace'):
            found = re.match(r'^([a-z0-9-]+): caught: (?:Kronikol\.Tests\.)?((?:\w+\.)*\w+Tests\.\w+)', line)
            if found:
                HINTS[found.group(1)] = found.group(2)
HINTS.update(MODULE.get('HINTS', {}))
copy, out = os.path.join(scratch, 'src-copy'), os.path.join(scratch, 'out')
base = {**os.environ, 'KRONIKOL_HISTORY': 'off', 'KRONIKOL_KEEP_RUNS': 'off'}


def robocopy(a, b, *more):
    r = subprocess.run(['robocopy', os.path.normpath(a), os.path.normpath(b), '/E', '/MT:8', '/NFL', '/NDL', '/NJH', '/NJS', '/NP', *more], capture_output=True)
    if r.returncode >= 8:
        raise RuntimeError(f'robocopy {a}: {r.returncode}')


def build():
    names = [m[0] for m in M]
    assert len(names) == len(set(names)), 'two mutants of one name'
    # The sources over the copy there is, so that a second build is an incremental one.
    for part in ('src/Kronikol', 'src/Kronikol.Tool', 'src/Kronikol.Extensions.Otlp', 'src/Kronikol.Extensions.TcpTap', 'src/Kronikol.TestLogger'):
        robocopy(os.path.join(tree, part), os.path.join(copy, part), '/XD', 'bin', 'obj') if os.path.isdir(os.path.join(copy, part, 'obj')) else \
            robocopy(os.path.join(tree, part), os.path.join(copy, part), '/XD', 'bin')
    for f in subprocess.run(['git', '-C', tree, 'ls-files', '-co', '--exclude-standard', '-z'], capture_output=True).stdout.decode('utf-8').split('\0'):
        if f and not f.startswith(('plans/', 'examples/', 'docs/', 'tests/', 'src/')) and '/' not in f or f.startswith(('schemas/', 'templates/', 'build/', '.claude/', '.claude-plugin/')):
            if os.path.exists(os.path.join(tree, f)):
                os.makedirs(os.path.dirname(os.path.join(copy, f)) or copy, exist_ok=True)
                shutil.copyfile(os.path.join(tree, f), os.path.join(copy, f))
    open(os.path.join(copy, 'src/Kronikol/Mutant.cs'), 'w', encoding='utf-8').write(
        'namespace Kronikol;\n\ninternal static class Mutant\n{\n    internal static volatile string On = System.Environment.GetEnvironmentVariable("KRONIKOL_MUTANT") ?? "";\n'
        '    public static bool Is(string name) => On == name;\n}\n')
    texts, wrong = {}, []
    for name, _, edits in M:
        on = f'global::Kronikol.Mutant.Is("{name}")'
        for file, kind, old, new in edits:
            path = os.path.join(copy, file)
            if path not in texts:
                texts[path] = open(path, encoding='utf-8', newline='').read()
            text = texts[path]
            crlf = '\r\n' in text
            if crlf:
                old, new = old.replace('\n', '\r\n'), new.replace('\n', '\r\n')
            if text.count(old) != 1:
                wrong.append(f'{name}: {file}: stands {text.count(old)} times: {old[:90]!r}')
                continue
            put = {'e': lambda: f'({on} ? ({new}) : ({old}))', 's': lambda: f'if ({on}) {{ {new} }} else {{ {old} }}', 'r': lambda: new.replace('{M}', on)}[kind]()
            texts[path] = text.replace(old, put)
    if wrong:
        print('\n'.join(wrong)); sys.exit(1)
    for path, text in texts.items():
        open(path, 'w', encoding='utf-8', newline='').write(text)
    began = time.time()
    b = subprocess.run(['dotnet', 'build', 'src/Kronikol.Tool/Kronikol.Tool.csproj', '-c', 'Debug', '-f', 'net10.0', '-v', 'q', '-nologo', '-clp:ErrorsOnly', '-p:GeneratePackageOnBuild=false', '-p:UseSharedCompilation=false'],
                       cwd=copy, env=base, capture_output=True, text=True, encoding='utf-8', errors='replace')
    errors = sorted({re.sub(r'\s*\[.*', '', l.strip()).replace(copy.replace('/', '\\'), '') for l in (b.stdout + b.stderr).split('\n') if ' error ' in l or 'error CS' in l})
    if b.returncode:
        print(f'DOES NOT BUILD ({time.time() - began:.0f} s)\n' + '\n'.join(e[:260] for e in errors[:40])); sys.exit(1)
    robocopy(fast, out)
    for dll in ('Kronikol.dll', 'Kronikol.Tool.dll', 'Kronikol.Extensions.Otlp.dll'):
        shutil.copy(os.path.join(copy, 'src/Kronikol.Tool/bin/Debug/net10.0', dll), out)
    print(f'built {len(M)} mutants in {time.time() - began:.0f} s', flush=True)


def one(name, classes):
    if name in HINTS:
        said = against(name, classes, HINTS[name])
        if ': caught: ' in said:
            return said
    return against(name, classes, None)


def against(name, classes, method):
    args = [os.path.join(out, 'Kronikol.Tests.exe'), '-nologo', '-noColor', '-maxThreads', '2']
    if method:
        where = next((c.rsplit('.', 1)[0] for c in classes.split() if '.' in c and c.rsplit('.', 1)[1] == method.split('.')[-2]), 'Kronikol.Tests.History')
        args += ['-method', f'{where}.' + '.'.join(method.split('.')[-2:])]
    for c in [] if method else classes.split():
        args += ['-class', c if '.' in c else 'Kronikol.Tests.History.' + c]
    if name:
        args.append('-stopOnFail')
    try:
        t = subprocess.run(args, cwd=out, env={**base, 'KRONIKOL_MUTANT': name}, capture_output=True, text=True, encoding='utf-8', errors='replace', timeout=1800, creationflags=0 if os.environ.get("MUT_NORMAL") else subprocess.BELOW_NORMAL_PRIORITY_CLASS)
    except subprocess.TimeoutExpired:
        return f'{name}: TIMEOUT'
    failed = [re.sub(r'^Kronikol\.Tests\.(\w+\.)*?(?=\w+Tests\.)', '', l.strip()).replace(' [FAIL]', '')[:120] for l in t.stdout.split('\n') if '[FAIL]' in l]
    total = re.search(r'Total: (\d+)', t.stdout)
    if not total or total.group(1) == '0':
        return f'{name or "(none)"}: RAN NOTHING ' + (t.stdout + t.stderr)[-300:]
    if not name:
        return f'(none): {total.group(1)} ran, {len(failed)} failed ' + '; '.join(failed)
    return f'{name}: ' + (f'caught: {failed[0]}' if failed else f'SURVIVED {total.group(1)}')


if what in ('build', 'all'):
    build()
if what in ('run', 'all'):
    work = queue.Queue()
    every = ' '.join(sorted({c for m in M for c in m[1].split()}))
    if not only:
        work.put(('', every))
    for name, classes, _ in M:
        if not only or name in only:
            work.put((name, classes))
    say = threading.Lock()

    def lane():
        while True:
            try:
                name, classes = work.get_nowait()
            except queue.Empty:
                return
            line = one(name, classes)
            with say:
                print(line, flush=True)

    threads = [threading.Thread(target=lane) for _ in range(lanes)]
    [t.start() for t in threads]
    [t.join() for t in threads]
