"""R1's deliberate mistakes on the code as released, one at a time in a copy of src/Kronikol, built alone and dropped beside a copy of the
test output, to see which facts go red. Usage: python mutate-r1.py <repo> <results.txt> [id ...]   (build tests/Kronikol.Tests first)
The copies live in <repo>/tests/Kronikol.Tests/bin and are removed again. Three at a time."""
import concurrent.futures as cf, os, pathlib, re, shutil, subprocess, sys
repo, results = pathlib.Path(sys.argv[1]).resolve(), pathlib.Path(sys.argv[2]).resolve()
S, M, I = 'History/InteractionShape.cs', 'CallGraph/MessageTable.cs', 'Ingestion/IngestPipeline.cs'
MUTANTS = [
 ('M44', "the fragment's paths hold values", S, "        var query = path.IndexOf('?');\n        if (query < 0)\n            return path;", "        var query = path.IndexOf('?');\n        if (true)\n            return path;"),
 ('M45', "rules 6 and 7's path holds values", S, 'var path7 = WithoutQueryValues(uri.IsAbsoluteUri ? uri.PathAndQuery : uri.OriginalString);', 'var path7 = uri.IsAbsoluteUri ? uri.PathAndQuery : uri.OriginalString;'),
 ('M46', "the fragment drops a query's names too", S, 'return keys.Length == 0 ? path[..query] : path[..(query + 1)] + string.Join("&", keys);', 'return path[..query];'),
 ('M47', "a card's host holds user info", M, "authority = authority[(authority.LastIndexOf('@') + 1)..];", ''),
 ('M48', 'user info ends at the first "@"', M, "authority.LastIndexOf('@')", "authority.IndexOf('@')"),
 ('M49', "ingest's diagnostic prints the address", I, 'DropUnattributed threw for {call}:', 'DropUnattributed threw for {call} {record.Uri}:'),
 ('M59', "the call's own path holds values, its marks' do not", S, '            path = WithoutQueryValues(path);\n', ''),
 ('M60', "a mark's path holds values", S, 'WithoutQueryValues(CallOperation.PathOf(before.Uri.ToString(), request.DependencyCategory, queryKeys: true));', 'CallOperation.PathOf(before.Uri.ToString(), request.DependencyCategory, queryKeys: true);'),
 ('M61', "a mark's path is read without its entity", S, 'CallOperation.PathOf(before.Uri.ToString(), request.DependencyCategory, queryKeys: true)', 'CallOperation.PathOf(before.Uri.ToString(), null, queryKeys: true)'),
 ('M62', "a mark's path loses its query", S, 'CallOperation.PathOf(before.Uri.ToString(), request.DependencyCategory, queryKeys: true)', 'CallOperation.PathOf(before.Uri.ToString(), request.DependencyCategory, queryKeys: false)'),
 ('M63', "the values go before a GraphQL operation is read from them", S, 'request.Uri.ToString(), request.DependencyCategory, request.Content, queryKeys: true, heads);\n            path', 'WithoutQueryValues(request.Uri.ToString()), request.DependencyCategory, request.Content, queryKeys: true, heads);\n            path'),
]
CLASSES = ['Tracking.UrlCredentialTests', 'Tracking.UrlCredentialFilesTests', 'Tool.RedactQueryFlagTests', 'CallGraph.MessageTableTests', 'History.HistoryRawCallsTests',
           'History.HistoryFragmentWeightTests', 'History.HistoryBridgeTests', 'History.InteractionShapeTests']
tests = repo/'tests/Kronikol.Tests/bin/Debug'
env = dict(os.environ, KRONIKOL_HISTORY='off', KRONIKOL_KEEP_RUNS='off', MSYS_NO_PATHCONV='1')
COPY = ['robocopy', '/E', '/NFL', '/NDL', '/NJH', '/NJS', '/NP', '/MT:8']

def run_classes(folder, threads):
    r = subprocess.run([str(folder/'Kronikol.Tests.exe'), '-noLogo', '-noColor', '-maxThreads', str(threads)] + [a for c in CLASSES for a in ('-class', 'Kronikol.Tests.' + c)],
                       capture_output=True, text=True, encoding='utf-8', errors='replace', env=env, cwd=folder)
    red = sorted({re.sub(r'\(.*', '', x) for x in re.findall(r'^\s+Kronikol\.Tests\.(\S.*?) \[FAIL\]', r.stdout, re.M)})
    return re.search(r'Total: (\d+), Errors: (\d+), Failed: (\d+)', r.stdout), red

def one(m):
    id, what, file, old, new = m
    root, run = tests.parent/'mut'/id, tests/f'mut-{id}'
    shutil.rmtree(root, ignore_errors=True); shutil.rmtree(run, ignore_errors=True)
    shutil.copytree(repo/'src/Kronikol', root/'src/Kronikol', ignore=shutil.ignore_patterns('bin', 'obj'))
    f = root/'src/Kronikol'/file
    text = f.read_bytes().decode('utf-8')
    try:
        if text.count(old) != 1: return id, what, f'NOT APPLIED ({text.count(old)} matches)', []
        f.write_bytes(text.replace(old, new).encode('utf-8'))
        b = subprocess.run(['dotnet', 'build', str(root/'src/Kronikol/Kronikol.csproj'), '-c', 'Debug', '-f', 'net10.0', '-m:1', '--nologo', '-v', 'q', '-p:GeneratePackageOnBuild=false',
                            '-p:UseSharedCompilation=false', '-p:RunAnalyzers=false', '-o', str(root/'out')], capture_output=True, text=True, env=env)
        if b.returncode: return id, what, 'DOES NOT BUILD ' + ' '.join(sorted(set(re.findall(r'error \w+: [^\[]+', b.stdout)))[:2]), []
        subprocess.run(COPY[:1] + [str(tests/'net10.0'), str(run)] + COPY[1:] + ['/XD', str(tests/'net10.0/Reports')], capture_output=True)
        shutil.copy2(root/'out/Kronikol.dll', run/'Kronikol.dll')
        total, red = run_classes(run, 2)
        return id, what, f'{total.group(3)} of {total.group(1)} red' if total else 'NO RESULT', red
    finally:
        shutil.rmtree(run, ignore_errors=True); shutil.rmtree(root, ignore_errors=True)

base, red = run_classes(tests/'net10.0', 4)
if not base or base.group(2) != '0' or base.group(3) != '0': sys.exit('the facts are red before any mistake is made: ' + ', '.join(red))
print('no mistake', base.group(1), 'facts, none red', flush=True)
wanted = set(sys.argv[3:])
with cf.ThreadPoolExecutor(3) as ex:
    lines = [f'no mistake {base.group(1)} facts, none red']
    for id, what, said, red in ex.map(one, [m for m in MUTANTS if not wanted or m[0] in wanted]):
        lines.append(f"{id}  {what:60} {said:16} {', '.join(x.split('.', 1)[1] for x in red) if red else '*** NOT CAUGHT ***' if ' red' in said else ''}")
        print(lines[-1][:250], flush=True)
results.write_bytes(('\n'.join(lines) + '\n').encode('utf-8'))
