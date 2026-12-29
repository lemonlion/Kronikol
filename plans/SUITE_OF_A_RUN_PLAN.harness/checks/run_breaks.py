"""Runs the facts once with no break and once with each, the quick classes first and the slow ones for what those let through: python run_breaks.py <workers> [numbers]

The small project beside this file, built with -p:Tree=<the worktree breaks.py was given>/, is what is run."""
import concurrent.futures, io, os, queue, re, shutil, subprocess, sys, time
here = os.path.dirname(os.path.abspath(__file__)); out = os.path.join(here, 'bin', 'Debug', 'net10.0')
workers = int(sys.argv[1]); names = dict(l.rstrip('\n').split('\t') for l in io.open(os.path.join(here, 'breaks.tsv'), encoding='utf-8'))
wanted = sys.argv[2].split(',') if len(sys.argv) > 2 else list(names)
QUICK = 'History.HistorySuiteFoundTests,Reports.RunSuiteTests,Tool.HistoryQueryDiffNoSuiteTests,Tool.HistoryMaintenanceTests,Tool.HistoryGateTests,History.HistoryAnalyzerTests,History.HistoryIdAliasesTests'.split(',')
SLOW = 'History.HistorySuiteFoundReadersTests'.split(',')
copies = queue.Queue()
for w in range(workers):
    d = os.path.join(here, 'bin', 'Debug', f'm{os.getpid()}-{w}'); shutil.copytree(out, d); copies.put(d)
def run(n, classes):
    d = copies.get()
    try:
        env = dict(os.environ, KRONIKOL_MUTANT=str(n), KRONIKOL_HISTORY='off', KRONIKOL_KEEP_RUNS='off'); t = time.time()
        args = [a for c in classes for a in ('-class', 'Kronikol.Tests.' + c)]
        p = subprocess.run([os.path.join(d, 'Kronikol.Tests.exe'), *args, '-noColor', '-maxThreads', '4', *([] if n == '0' else ['-stopOnFail'])], capture_output=True, text=True, encoding='utf-8', errors='replace', env=env, cwd=d)
        m = re.search(r'Total: (\d+), Errors: (\d+), Failed: (\d+)', p.stdout); failed = re.findall(r'^\s+(\S.*?) \[FAIL\]', p.stdout, re.M)
        return n, (tuple(map(int, m.groups())) if m else None), failed, time.time() - t
    finally: copies.put(d)
try:
    for classes in (QUICK, SLOW):
        n, total, failed, took = run('0', classes); print('no break:', total, failed[:4], f'{took:.0f} s', flush=True)
        if not total or total[2] or total[0] < 20: sys.exit('the facts are not green without a break')
    left = wanted
    for classes in (QUICK, SLOW):
        alive = []
        with concurrent.futures.ThreadPoolExecutor(workers) as pool, io.open(os.path.join(here, 'breaks-results.tsv'), 'a', encoding='utf-8') as log:
            for n, total, failed, took in pool.map(lambda n: run(n, classes), left):
                log.write(f"{n}\t{names[n]}\t{total}\t{'; '.join(f.replace('Kronikol.Tests.', '') for f in failed[:3])}\n"); log.flush()
                if not failed: alive.append(n)
        print(f'{len(left) - len(alive)} of {len(left)} caught by {len(classes)} class(es); left:', ', '.join(alive), flush=True); left = alive
    for n in left: print('ALIVE', n, names[n])
finally:
    while not copies.empty(): shutil.rmtree(copies.get(), ignore_errors=True)
