"""Runs each deliberate break against the facts that should see it. Usage: run.py <root> <group,group|all|numbers> [parallel]
Results in breaks-result.txt beside this file: number, caught/SURVIVED, group, how many failed of how many, what it breaks."""
import concurrent.futures
import os
import re
import subprocess
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT, WHICH = sys.argv[1].rstrip('/\\') + '/', sys.argv[2]
PARALLEL = int(sys.argv[3]) if len(sys.argv) > 3 else 2
CORE = ROOT + 'tests/Kronikol.Tests/bin/Debug/net10.0/Kronikol.Tests.exe'
PAGE = ROOT + 'tests/Kronikol.Tests.EndToEnd/bin/Debug/net10.0/Kronikol.Tests.EndToEnd.exe'
P = 'Kronikol.Tests.'
CLASSES = {'merge': [P + 'Reports.Merge.MergedSuitesTests'], 'labels': [P + 'Reports.Merge.MergedSuitesLabelsTests'], 'query': [P + 'Tool.MergedSuitesQueryTests'],
           'history': [P + 'History.MergedSuitesHistoryTests'], 'gate': [P + 'History.MergedSuitesGateTests'], 'recorded': [P + 'History.MergedSuitesRecordedTests'],
           'import': [P + 'History.RunIdentityReviewTests'], 'page': [P + 'EndToEnd.MergedSuitesPageTests'], 'search': ['SearchSuitesTests']}


def run(number, group, stop=True):
    exe = PAGE if group == 'page' else CORE
    env = dict(os.environ, KRONIKOL_HISTORY='off', KRONIKOL_KEEP_RUNS='off', KRON_MUTANT=str(number))
    if group == 'search':
        out = subprocess.run(['dotnet', 'test', ROOT + 'tests/Kronikol.Tests.SearchEngine', '--no-build', '-c', 'Debug', '--filter', 'FullyQualifiedName~' + CLASSES[group][0]],
                             capture_output=True, env=env, timeout=1800).stdout.decode('utf-8', 'replace')
        m = re.search(r'Failed:\s*(\d+), Passed:\s*(\d+)', out)
        names = re.findall(r'\.([A-Za-z_]+)\([^\n]*\[FAIL\]', out)
        return (int(m[1]), (names or [''])[0]) if m and int(m[1]) + int(m[2]) else (None, out[-400:])
    args = [exe, '-noColor', '-noLogo', '-maxThreads', '2'] + (['-stopOnFail'] if stop else [])
    for c in CLASSES[group]:
        args += ['-class', c]
    out = subprocess.run(args, capture_output=True, env=env, timeout=1800).stdout.decode('utf-8', 'replace')
    m = re.search(r'Total: (\d+), Errors: (\d+), Failed: (\d+)', out)
    if not m or int(m[1]) == 0:
        return None, out[-400:]
    names = re.findall(r'^\s+Kronikol\.Tests\.\S*?\.([A-Za-z_]+)(?:\(.*)? \[FAIL\]', out, re.M)
    return int(m[3]) + int(m[2]), (names or [''])[0]


mutants = [line.rstrip('\n').split('\t') for line in open(os.path.join(HERE, 'breaks.txt'), encoding='utf-8')]
if WHICH != 'all':
    wanted = set(WHICH.split(','))
    mutants = [m for m in mutants if m[1] in wanted or m[0] in wanted]


def judge(m):
    number, group, what = m
    failed, by = run(number, group)
    if failed is None:
        return number, 'BROKEN RUN', group, by.replace('\n', ' '), what
    if failed == 0:
        for other in CLASSES:
            if other in (group, 'page', 'search', 'import'):
                continue
            failed, by = run(number, other)
            if failed:
                return number, 'caught', other, by, what
        return number, 'SURVIVED', group, '', what
    return number, 'caught', group, by, what


with open(os.path.join(HERE, 'breaks-result.txt'), 'a', encoding='utf-8', newline='\n') as result:
    with concurrent.futures.ThreadPoolExecutor(PARALLEL) as pool:
        for r in pool.map(judge, mutants):
            line = '\t'.join(r)
            result.write(line + '\n')
            result.flush()
            if r[1] != 'caught':
                print(line, flush=True)
print('done', len(mutants))
