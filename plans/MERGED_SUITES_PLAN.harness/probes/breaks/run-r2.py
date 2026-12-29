"""Runs each deliberate break of #152 R2 against the facts that should see it. Usage: run-r2.py <root> <group,group|all|numbers> [parallel]
Results are added to breaks-r2-result.txt beside this file: number, caught/SURVIVED, group, the first fact that failed, what it breaks.
Each run at a time has a copy of the test programs to itself, and runs their facts with nothing broken first: two runs of one class in one folder write
the same files, and one that failed for that was taken for a break that is caught."""
import concurrent.futures, os, queue, re, shutil, subprocess, sys
HERE = os.path.dirname(os.path.abspath(__file__))
ROOT, WHICH = sys.argv[1].rstrip('/\\') + '/', sys.argv[2]
PARALLEL = int(sys.argv[3]) if len(sys.argv) > 3 else 2
CLASSES = {'row': 'Kronikol.Tests.Reports.SuiteFilterRowTests', 'verbs': 'Kronikol.Tests.Tool.MergedSuitesQueryTests', 'page': 'Kronikol.Tests.EndToEnd.SuiteFilterTests',
           'deep': 'Kronikol.Tests.EndToEnd.DeepSearchTests', 'jump': 'Kronikol.Tests.EndToEnd.JumpToFailureTests', 'build': 'Kronikol.Tests.EndToEnd.SearchBuilderTests'}
METHODS = {'tab': '*.A_tag_called_constructor_is_counted', 'tags': '*.Tags_that_are_one_to_a_query_are_one_row_that_counts_what_its_click_keeps'}
JINT = ['Kronikol.Tests.SearchEngine.SearchSuitesTests', 'Kronikol.Tests.SearchEngine.SearchQuerySpansTests', 'Kronikol.Tests.SearchEngine.SearchQueryFormsTests']


def project(group):
    return 'Kronikol.Tests.SearchEngine' if group == 'jint' else 'Kronikol.Tests' if group in ('row', 'verbs') else 'Kronikol.Tests.EndToEnd'


def program(group, copy):
    p = project(group)
    return f'{ROOT}tests/{p}/bin/copy{copy}/net10.0/{p}.exe'


def run(number, group, copy):
    env = dict(os.environ, KRONIKOL_HISTORY='off', KRONIKOL_KEEP_RUNS='off', KRON_MUTANT=str(number))
    what = [a for c in JINT for a in ('-class', c)] if group == 'jint' else ['-method', METHODS[group]] if group in METHODS else ['-class', CLASSES[group]]
    # (stopped at its first failure, the search's own program loses its totals; it takes seconds)
    stop = [] if group == 'jint' else ['-stopOnFail']
    out = subprocess.run([program(group, copy), '-noColor', '-noLogo', '-maxThreads', '2', *stop, *what], capture_output=True, env=env, timeout=900).stdout.decode('utf-8', 'replace')
    m = re.search(r'Total: (\d+), Errors: (\d+), Failed: (\d+)', out)
    if not m or int(m[1]) == 0:
        return None, out[-400:]
    names = re.findall(r'^\s+Kronikol\.Tests\.\S*?\.([A-Za-z_]+)(?:\(.*)? \[FAIL\]', out, re.M)
    return int(m[3]) + int(m[2]), (names or [''])[0]


mutants = [line.rstrip('\n').split('\t') for line in open(os.path.join(HERE, 'breaks-r2.txt'), encoding='utf-8')]
if WHICH != 'all':
    wanted = set(WHICH.split(','))
    mutants = [m for m in mutants if m[1] in wanted or m[0] in wanted]
groups = sorted({m[1] for m in mutants})
for p in {project(g) for g in groups}:
    for n in range(PARALLEL):
        to = f'{ROOT}tests/{p}/bin/copy{n}/net10.0'
        shutil.copytree(f'{ROOT}tests/{p}/bin/Debug/net10.0', to, dirs_exist_ok=True)
copies = queue.Queue()
for n in range(PARALLEL):
    copies.put(n)


def judge(m):
    number, group, what = m
    copy = copies.get()
    try:
        failed, by = run(number, group, copy)
    finally:
        copies.put(copy)
    if failed is None:
        return number, 'BROKEN RUN', group, by.replace('\n', ' '), what
    return number, 'caught' if failed else 'SURVIVED', group, by, what


with concurrent.futures.ThreadPoolExecutor(PARALLEL) as pool:
    controls = list(pool.map(judge, [('0', g, 'nothing') for g in groups]))
    print('with nothing broken:', ', '.join(f'{c[2]} {"passes" if c[1] == "SURVIVED" else c[1] + " " + c[3]}' for c in controls), flush=True)
    if any(c[1] != 'SURVIVED' for c in controls):
        sys.exit(1)
    with open(os.path.join(HERE, 'breaks-r2-result.txt'), 'a', encoding='utf-8', newline='\n') as result:
        for r in pool.map(judge, mutants):
            line = '\t'.join(r)
            result.write(line + '\n')
            result.flush()
            if r[1] != 'caught':
                print(line, flush=True)
print('done', len(mutants))
