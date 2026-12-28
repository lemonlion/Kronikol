import random, datetime
from batch import *
SUITES = ['Orders.Tests', 'Payments.Tests', 'Billing.Tests', None]
FEATURES = ['Messages', 'Health', 'Accounts']
NAMES = ['Handles the message', 'Returns 200', 'Rejects bad input', 'Retries twice', 'Lists all']
BASE_T = datetime.datetime(2026, 11, 1, 9, 0, 0)
def iso(t): return t.strftime('%Y-%m-%dT%H:%M:%S') + ('.%03dZ' % (t.microsecond // 1000) if t.microsecond else 'Z')
def tag(suite): return 'none' if suite is None else suite.split('.')[0].lower()

class World:
    def __init__(self, seed, root, allow_none=True, kinds=('gh', 'local', 'host'), max_suites=4):
        self.r = r = random.Random(seed); self.root = root; self.seed = seed
        pool = SUITES if allow_none else SUITES[:3]
        self.suites = r.sample(pool, r.randint(2, min(max_suites, len(pool))))
        self.kind = r.choice(kinds)
        self.tests = {}   # suite -> list of (feature, name, base duration, mood)
        for s in self.suites:
            t = []
            for f in r.sample(FEATURES, r.randint(1, 3)):
                for n in r.sample(NAMES, r.randint(1, 4)):
                    t.append([f, n, r.choice([0.02, 0.15, 0.9, 2.5]), r.choice(['pass', 'pass', 'pass', 'fail', 'flaky', 'broke', 'skip', 'fixed'])])
            self.tests[s] = t
        self.runs = r.randint(0, 9)
        self.first = {s: (0 if r.random() < 0.7 else r.randint(0, max(0, self.runs))) for s in self.suites}   # when the suite was added
        self.shards = {s: r.choice([1, 1, 2]) for s in self.suites}
        self.branch = 'main'
        self.count = 0
    def result(self, mood, n, last):
        r = self.r
        if mood == 'pass': return 'Passed'
        if mood == 'fail': return 'Failed'
        if mood == 'skip': return 'Skipped'
        if mood == 'flaky': return r.choice(['Passed', 'Failed'])
        if mood == 'broke': return 'Failed' if last else 'Passed'
        if mood == 'fixed': return 'Passed' if last else 'Failed'
    def run_id(self, n, suite, end, attempt=1):
        if self.kind == 'gh': return f'gh:{1000 + n}:{attempt}'
        if self.kind == 'host': return f'build-{n}'
        return f'local:{end.strftime("%Y%m%dT%H%M%SZ")}:{hashlib.sha256((tag(suite) + str(n)).encode()).hexdigest()[:8]}'
    def ci(self, n, attempt=1):
        return gh(1000 + n, attempt, self.branch, f'c{n}') if self.kind == 'gh' else None
    def make(self, n, suite, folder, last=False, attempt=1, only=None, drop=0.0, offset=0, says=True, override=None):
        """The report of one suite's run n, in its shards. Returns the files."""
        r = self.r
        start = BASE_T + datetime.timedelta(hours=n, seconds=offset)
        end = start + datetime.timedelta(seconds=r.randint(20, 50))
        rid = self.run_id(n, suite, end, attempt)
        parts = [[] for _ in range(self.shards[suite])]
        for i, (f, name, d, mood) in enumerate(self.tests[suite]):
            if only is not None and (f, name) not in only: continue
            if r.random() < drop: continue
            res = (override or {}).get((f, name)) or self.result(mood, n, last)
            self.count += 1
            dur = 0 if res == 'Skipped' else round(d * r.uniform(0.9, 1.12) * (4 if r.random() < 0.04 else 1), 7)
            parts[i % len(parts)].append((f, scen(f'{tag(suite)}-{n}-{i}-{attempt}', name, res, dur, 'boom ' + r.choice(['a', 'b']) if res == 'Failed' else None)))
        files = []
        for k, part in enumerate(parts):
            feats = {}
            for f, s in part: feats.setdefault(f, []).append(s)
            rep = report(suite, [feat(f, ss) for f, ss in feats.items()], start=iso(start), end=iso(end), ci=self.ci(n, attempt), run_ids=[rid] if says else None)
            p = f'{self.root}/{folder}/{tag(suite)}-{k}/TestRunReport.json'
            write(p, rep); files.append(p)
        return files, rid
