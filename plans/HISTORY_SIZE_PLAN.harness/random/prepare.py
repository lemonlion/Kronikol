"""Copies a checkout's sources to OUT/tree with a hook that makes the 8-digit hashes weak, builds the tool there, and puts the facts beside it.

usage: prepare.py CHECKOUT OUT
"""
import os, re, shutil, subprocess, sys
tree, out, here = sys.argv[1], os.path.abspath(sys.argv[2]), os.path.dirname(os.path.abspath(__file__))
copy = os.path.join(out, 'tree')
os.makedirs(os.path.join(out, 'tests'), exist_ok=True)
for f in ('random.csproj', 'RandomLedgerTests.cs', 'DamagedLedgerTests.cs'):
    shutil.copyfile(os.path.join(here, f), os.path.join(out, 'tests', f))
files = subprocess.run(['git', '-C', tree, 'ls-files', '-co', '--exclude-standard', '-z'], capture_output=True).stdout.decode('utf-8').split('\0')
kept = set()
for f in files:
    if not f or not re.match(r'(src/Kronikol/|src/Kronikol\.Tool/|src/Kronikol\.Extensions\.Otlp/|src/Kronikol\.Extensions\.TcpTap/|schemas/|templates/|[^/]+$)', f) or not os.path.exists(os.path.join(tree, f)):
        continue
    kept.add(f)
    a, b = os.path.join(tree, f), os.path.join(copy, f)
    data = open(a, 'rb').read()
    if f == 'src/Kronikol/History/InteractionShape.cs':
        text = data.decode('utf-8')
        m = re.search(r'(internal|public) static string Hash8\(string \w+\)\s*\{(.*?)\n    \}', text, re.S)
        assert m, 'Hash8 is not where it was'
        body = m.group(2)
        at = body.rindex('return ')
        assert 'hash' in body, body
        body = body[:at] + 'if (WeakHashes.Of > 0) return "000000" + (hash[0] % WeakHashes.Of).ToString("x2");\n        ' + body[at:]
        data = (text[:m.start(2)] + body + text[m.end(2):] + '\ninternal static class WeakHashes { public static int Of; }\n').encode('utf-8')
    if f == 'src/Kronikol/History/HistoryKnown.cs':
        text = data.decode('utf-8')
        old = 'public static readonly string NoCalls = Fingerprint([]);'
        if text.count(old) == 1:
            text = text.replace(old, 'public static string NoCalls => Fingerprint([]);')
        data = text.encode('utf-8')
    if os.path.exists(b) and open(b, 'rb').read() == data:
        continue
    os.makedirs(os.path.dirname(b), exist_ok=True)
    open(b, 'wb').write(data)
for root, dirs, names in os.walk(os.path.join(copy, 'src')):
    dirs[:] = [d for d in dirs if d not in ('bin', 'obj')]
    for n in names:
        rel = os.path.relpath(os.path.join(root, n), copy).replace(os.sep, '/')
        if rel not in kept:
            os.remove(os.path.join(root, n)); print('gone:', rel)
r = subprocess.run(['dotnet', 'build', 'src/Kronikol.Tool/Kronikol.Tool.csproj', '-c', 'Release', '-v', 'q', '-nologo', '-clp:ErrorsOnly', '-p:GeneratePackageOnBuild=false', '-p:GenerateDocumentationFile=false'], cwd=copy, capture_output=True, text=True)
print((r.stdout + r.stderr)[-1500:].strip() or 'built', r.returncode)
sys.exit(r.returncode)
