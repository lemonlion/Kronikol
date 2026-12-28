"""What the reference reporter wrote, read against Playwright's own tree, for one case of probe M.

    python -I -B analyze_m.py <case dir>...     # writes <case dir>/analysis.txt

Per test:
1. Every record of the test in FILE order (line number in tests.ndjson), times as +ms past Playwright's result.startTime.
   A `start` or `end` is the fixture's when its testName has the spec-file prefix (testInfo.titlePath), else the reporter's.
2. Whether the step records in file order are a pre-order of the true tree (Playwright's test.steps outside hooks, as
   pw-tree.jsonl has them, with their depth), and three trees side by side: the true one; the stack rule over FILE order
   with `level` as the depth; the stack rule over START order (timestamp, then level, then file order: plan 6.1).
3. Every pair of sibling steps in the true tree whose windows [timestamp, timestamp + durationMs] share more than an
   instant (and pairs that only touch).
4. Every call: its true step, request and response times, request minus its step's start, request minus Playwright's
   own start of the pw:api step (client to tap), and any step boundary (another step's start or end) in the request's
   millisecond.
Reads only the case folder. The reporter's facts across tests (hooks, expect, box, pw:api, ui.ndjson, delimiters) close it.
"""
import datetime as dt
import json
import os
import re
import sys

sys.stdout.reconfigure(encoding='utf-8')
CALL = re.compile(r'^[A-Z]+ "(?:https?://[^/]+)?/t/([^/]+)/([^/]+)/([^/"]+)"$')


def ts(text):
    return None if not text else dt.datetime.fromisoformat(text.replace('Z', '+00:00')).timestamp() * 1000.0


def hms(text):
    return text[11:23] if text else '-'


def stack_tree(steps):
    """[(rec, address)] by the stack rule over `steps` (records, already in the order to read them)."""
    out, stack, roots = [], [], 0
    for r in steps:
        lvl = max(r.get('level') or 0, 0)
        while stack and stack[-1][0] >= lvl:
            stack.pop()
        if lvl > 0 and stack:
            parent = stack[-1]
            parent[2][0] += 1
            addr = f'{parent[1]}.{parent[2][0] - 1}'
        else:
            addr = str(roots)
            roots += 1
        out.append((r, addr))
        stack.append((lvl, addr, [0]))
    return out


def full_text(r):
    return (r['keyword'] + ' ' + r['text']) if r.get('keyword') else r['text']


def analyse(case_dir):
    tests = [json.loads(l) for l in open(os.path.join(case_dir, 'tests.ndjson'), encoding='utf-8') if l.strip()]
    for i, r in enumerate(tests):
        r['_line'] = i + 1
    inter = [json.loads(l) for l in open(os.path.join(case_dir, 'interactions.ndjson'), encoding='utf-8') if l.strip()]
    trees = [json.loads(l) for l in open(os.path.join(case_dir, 'pw-tree.jsonl'), encoding='utf-8') if l.strip()]
    keys = next((t['stepObjectKeysBeyondThePublicOnes'] for t in trees if 'stepObjectKeysBeyondThePublicOnes' in t), {})
    trees = [t for t in trees if 'title' in t]
    expected = json.load(open(os.path.join(case_dir, 'expected.json'), encoding='utf-8'))
    out = [f'# probe M {os.path.basename(case_dir)}: the reference reporter\'s records against Playwright\'s own tree (analyze_m.py)', '']
    facts = {'preorder': [], 'start_tree_ok': [], 'file_tree_ok': [], 'overlaps': [], 'deltas': [], 'client_to_tap': [], 'ties': []}

    for t in trees:
        tid, base = t['kronikolTestId'], ts(t['startTime'])
        mine = [r for r in tests if r.get('testId') == tid]
        out.append(f"== {t['title']}  (testId {tid}, Playwright {t['status']}, result.startTime {hms(t['startTime'])})")
        out.append('  1. records in file order (line: event ...; +ms past result.startTime)')
        for r in mine:
            ev = r['event']
            at = f"+{ts(r['timestamp']) - base:g}" if r.get('timestamp') else 'untimed'
            if ev == 'step':
                out.append(f"    {r['_line']:>3}: step      {full_text(r)!r} level {r.get('level')} at {hms(r['timestamp'])} ({at}) durationMs {r.get('durationMs')} {r.get('status')}"
                           + (f" error {r['error'][:50]!r}" if r.get('error') else ''))
            elif ev == 'assertion':
                out.append(f"    {r['_line']:>3}: assertion {r['text']!r} {r['status']} at {hms(r['timestamp'])} ({at})")
            elif ev in ('start', 'end'):
                who = 'fixture' if (r.get('testName') or '').startswith('probe.spec.ts › ') else 'reporter'
                extra = f" durationMs {r.get('durationMs')} {r.get('status')}" if ev == 'end' else ''
                out.append(f"    {r['_line']:>3}: {ev:<9} ({who}) at {hms(r['timestamp'])} ({at}){extra}")
            elif ev == 'attachment':
                out.append(f"    {r['_line']:>3}: attachment {r['name']!r} step {r.get('step')} at {hms(r['timestamp'])} ({at})")
            else:
                out.append(f"    {r['_line']:>3}: {ev}")

        # The true tree: test.steps outside hook/fixture subtrees, with depth, windows and calls.
        true_steps, calls = [], []

        def visit(steps, depth, in_hook, parent):
            for s in steps:
                hook = in_hook or s['category'] in ('hook', 'fixture')
                node = parent
                if not hook and s['category'] == 'test.step':
                    node = {'title': s['title'], 'depth': depth, 'start': ts(s['startTime']), 'end': ts(s['startTime']) + s['duration'],
                            'parent': parent, 'children': []}
                    if parent is not None:
                        parent['children'].append(node)
                    true_steps.append(node)
                if s['category'] == 'pw:api':
                    m = CALL.match(s['title'])
                    if m:
                        calls.append({'label': m.group(3), 'step': None if hook else parent, 'pw_start': ts(s['startTime']), 'hook': hook})
                visit(s['steps'], depth + (1 if node is not parent else 0), hook, node)

        visit(t['steps'], 0, False, None)
        step_recs = [r for r in mine if r['event'] == 'step']
        pre_true = [(n['title'], n['depth']) for n in true_steps]
        pre_file = [(full_text(r), r.get('level') or 0) for r in step_recs]
        is_pre = pre_true == pre_file
        facts['preorder'].append(is_pre)
        out.append(f"  2. step records in file order are a pre-order of the true tree: {'YES' if is_pre else 'NO'}")
        if not is_pre:
            out.append(f'     true pre-order {pre_true}')
            out.append(f'     file order     {pre_file}')
        exp_addr = {}
        for row in expected[t['title']]['tree']:
            a, text = row.split(' ', 1)
            if not text.startswith('['):
                exp_addr[text] = a
        by_file = {full_text(r): a for r, a in stack_tree(step_recs)}
        start_order = sorted(step_recs, key=lambda r: (ts(r['timestamp']), max(r.get('level') or 0, 0), r['_line']))
        by_start = {full_text(r): a for r, a in stack_tree(start_order)}
        file_ok = all(by_file.get(k) == v for k, v in exp_addr.items())
        start_ok = all(by_start.get(k) == v for k, v in exp_addr.items())
        facts['file_tree_ok'].append(file_ok)
        facts['start_tree_ok'].append(start_ok)
        out.append(f"     tree by the stack rule over file order {'= true tree' if file_ok else 'DIFFERS from the true tree'};"
                   f" over start order {'= true tree' if start_ok else 'DIFFERS from the true tree'}")
        for k, v in exp_addr.items():
            mark = '' if by_file.get(k) == v and by_start.get(k) == v else '   <-- '
            out.append(f"       {k!r:<34} true {v:<6} file-order {by_file.get(k, '?'):<6} start-order {by_start.get(k, '?')}{mark}")

        out.append('  3. sibling steps (true tree) whose windows overlap')
        found = False
        groups = [[n for n in true_steps if n['parent'] is None]] + [n['children'] for n in true_steps]
        for sibs in groups:
            for i, a in enumerate(sibs):
                for b in sibs[i + 1:]:
                    shared = min(a['end'], b['end']) - max(a['start'], b['start'])
                    if shared >= 0:
                        found = True
                        kind = 'OVERLAP' if shared > 0 else 'touch'
                        if shared > 0:
                            facts['overlaps'].append((t['title'], a['title'], b['title'], shared))
                        out.append(f"     {kind}: {a['title']!r} [+{a['start'] - base:g}, +{a['end'] - base:g}] and {b['title']!r} "
                                   f"[+{b['start'] - base:g}, +{b['end'] - base:g}]: {shared:g} ms shared")
        if not found:
            out.append('     none')

        out.append('  4. calls: request/response (+ms), request - its step\'s start, request - Playwright\'s pw:api start, boundaries in the request\'s ms')
        reqs = {r['uri'].rsplit('/', 1)[-1]: r for r in inter if r.get('testId') == tid and r['type'] == 'Request'}
        resps = {r['requestResponseId']: r for r in inter if r.get('testId') == tid and r['type'] == 'Response'}
        for c in calls:
            q = reqs[c['label']]
            p = resps.get(q['requestResponseId'])
            tq, tp = ts(q['timestamp']), ts(p['timestamp']) if p else None
            step = c['step']
            truth = expected[t['title']]['calls'][c['label']]
            d_start = f'{tq - step["start"]:g}' if step else '-'
            if step:
                facts['deltas'].append(tq - step['start'])
            facts['client_to_tap'].append(tq - c['pw_start'])
            bounds = []
            for n in true_steps:
                if n['start'] == tq and n is not step:
                    bounds.append(f"start of {n['title']!r}")
                if n['end'] == tq:
                    anc, s = False, step
                    while s is not None:
                        anc = anc or s is n
                        s = s['parent']
                    bounds.append(f"end of {n['title']!r}" + (' (its own step or an ancestor)' if anc else ''))
                    if not anc:
                        facts['ties'].append((t['title'], c['label'], n['title']))
            out.append(f"     {c['label']:<28} true {truth:<6} req +{tq - base:g} resp +{(tp - base) if tp else '-':g}  req-stepStart {d_start:<4}"
                       f" req-pwApiStart {tq - c['pw_start']:g}" + (f"  same ms as: {', '.join(bounds)}" if bounds else ''))
        out.append('')

    # Across the run: what the reporter wrote for hooks, expect, box, pw:api, ui, delimiters.
    ui = [l for l in open(os.path.join(case_dir, 'ui.ndjson'), encoding='utf-8') if l.strip()]
    hook_titles = set()

    def hooks(steps, in_hook):
        for s in steps:
            h = in_hook or s['category'] in ('hook', 'fixture')
            if h and s['category'] in ('test.step', 'expect'):
                hook_titles.add(s['title'])
            hooks(s['steps'], h)

    api_titles = []

    def apis(steps):
        for s in steps:
            if s['category'] == 'pw:api':
                api_titles.append(s['title'])
            apis(s['steps'])

    for t in trees:
        hooks(t['steps'], False)
        apis(t['steps'])
    written = {full_text(r) for r in tests if r.get('event') == 'step'} | {r['text'] for r in tests if r.get('event') == 'assertion'}
    lvl0 = sum(1 for r in tests if r.get('event') == 'step' and (r.get('level') or 0) == 0)
    out.append('== across the run')
    out.append(f"  test.step/expect titles inside hooks or fixtures: {sorted(hook_titles)}; written to the tests file: {sorted(hook_titles & written)}")
    out.append(f"  pw:api titles (distinct shapes): {sorted({re.sub(r'/t/.*', '/t/...', a) for a in api_titles})}")
    out.append(f"  ui.ndjson lines: {len(ui)}; level-0 step records (delimiters): {lvl0}; testrun records: {sum(1 for r in tests if r.get('event') == 'testrun')}")
    out.append(f"  step-object keys beyond the public ones, by category: {keys}")
    out.append('')
    d = sorted(facts['deltas'])
    c2t = sorted(facts['client_to_tap'])
    out.insert(1, f"# file order is a pre-order of the true tree in {sum(facts['preorder'])} of {len(facts['preorder'])} tests; the stack rule over file "
                  f"order gives the true tree in {sum(facts['file_tree_ok'])}, over start order in {sum(facts['start_tree_ok'])}; overlapping sibling "
                  f"pairs: {len(facts['overlaps'])}; request - step start: min {d[0]:g}, median {d[len(d) // 2]:g}, max {d[-1]:g} ms over {len(d)} "
                  f"calls in a step; request - pw:api start: min {c2t[0]:g}, median {c2t[len(c2t) // 2]:g}, max {c2t[-1]:g} ms; a request in the "
                  f"millisecond another step (not its own or an ancestor) ends: {len(facts['ties'])} {facts['ties']}")
    with open(os.path.join(case_dir, 'analysis.txt'), 'w', encoding='utf-8', newline='') as f:
        f.write('\n'.join(out) + '\n')
    return out[1]


for case in sys.argv[1:]:
    print(os.path.basename(case), analyse(case))
