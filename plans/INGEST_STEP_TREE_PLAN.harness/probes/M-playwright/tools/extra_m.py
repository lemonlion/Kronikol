"""Two measurements on probe M's cases beyond the plan's model, written to <case dir>/extra.txt.

    python -I -B extra_m.py <case dir>...

A. Margins at the boundaries, from the records alone (tests.ndjson + interactions.ndjson + expected.json):
   - start margin: a call's request time minus its true step's start (0 would put it in the step's first millisecond);
   - end margin: its true step's end (timestamp + durationMs) minus the response time;
   - after-end gap: the request time minus the latest end, at or before it, of a step that is neither its own step nor an
     ancestor (a child that just ended, a sibling, an overlapping branch). 0 means the request falls in that step's last
     millisecond, which a closed window [start, start + durationMs] still holds, so a latest-started rule can pick it.
B. A VARIANT, NOT THE PLAN'S RULE: spec/r1d_rule.py unchanged, except that the tree is built from the FILE order of the
   step records (the reporter writes a pre-order) instead of start order (plan 6.1). Assertions, which the reporter
   writes before every step record, are put after the steps and placed by time (the plan's Q4, assertions (b)). The
   monkeypatch lives in this process only; spec/ is not touched. Each call's answer is set beside the truth and beside
   R1d (b) as written.
"""
import datetime as dt
import json
import os
import sys

sys.dont_write_bytecode = True
HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.normpath(os.path.join(HERE, '..', '..', '..', 'spec')))
import r1d_rule as r1d  # noqa: E402
import r1b_rule as r1b  # noqa: E402

sys.stdout.reconfigure(encoding='utf-8')


def ms(text):
    return dt.datetime.fromisoformat(text.replace('Z', '+00:00')).timestamp() * 1000.0


def margins(case_dir):
    tests = [json.loads(l) for l in open(os.path.join(case_dir, 'tests.ndjson'), encoding='utf-8') if l.strip()]
    inter = [json.loads(l) for l in open(os.path.join(case_dir, 'interactions.ndjson'), encoding='utf-8') if l.strip()]
    expected = json.load(open(os.path.join(case_dir, 'expected.json'), encoding='utf-8'))
    lines, starts, ends, gaps = [], [], [], []
    for title, v in expected.items():
        tid = v['testId']
        steps = [r for r in tests if r.get('testId') == tid and r.get('event') == 'step']
        # Rebuild the true tree's addresses from file order (a pre-order here: analysis.txt checks it), keyed by text.
        stack, rows, roots = [], {}, 0
        for r in steps:
            lvl = r.get('level') or 0
            while stack and stack[-1][0] >= lvl:
                stack.pop()
            if lvl > 0 and stack:
                stack[-1][2][0] += 1
                addr = f'{stack[-1][1]}.{stack[-1][2][0] - 1}'
            else:
                addr, roots = str(roots), roots + 1
            rows[addr] = (ms(r['timestamp']), ms(r['timestamp']) + r['durationMs'], r['text'])
            stack.append((lvl, addr, [0]))
        reqs = {r['uri'].rsplit('/', 1)[-1]: r for r in inter if r.get('testId') == tid and r['type'] == 'Request'}
        resps = {r['requestResponseId']: r for r in inter if r.get('testId') == tid and r['type'] == 'Response'}
        for call, addr in v['calls'].items():
            q = reqs[call]
            tq, tp = ms(q['timestamp']), ms(resps[q['requestResponseId']]['timestamp'])
            own = rows.get(addr)
            anc = {addr[:i] for i in range(len(addr) + 1) if i == len(addr) or addr[i] == '.'} if own else set()
            prior = [(e, a) for a, (s, e, _) in rows.items() if a not in anc and e <= tq]
            gap = (tq - max(prior)[0], max(prior)[1]) if prior else None
            bits = []
            if own:
                starts.append(tq - own[0])
                ends.append(own[1] - tp)
                bits.append(f'start margin {tq - own[0]:g}, end margin {own[1] - tp:g}')
            if gap:
                gaps.append(gap[0])
                bits.append(f'after-end gap {gap[0]:g} (step {gap[1]})')
            lines.append(f'  {title[:30]:<30} {call:<28} true {addr:<6} ' + '; '.join(bits))

    def hist(values):
        values = sorted(values)
        counts = {}
        for x in values:
            k = int(x) if x < 5 else '5+'
            counts[k] = counts.get(k, 0) + 1
        return f'n {len(values)}, min {values[0]:g}, median {values[len(values) // 2]:g}; by ms: {counts}'

    head = ['## A. margins at the boundaries (ms)',
            f'- start margin (request - own step start): {hist(starts)}',
            f'- end margin (own step end - response): {hist(ends)}',
            f'- after-end gap (request - latest end of a step neither its own nor an ancestor): {hist(gaps)}']
    return head + lines


def file_order(records):
    steps = sorted((r for r in records if r.event == 'step'), key=lambda r: r.index)
    asserts = sorted((r for r in records if r.event != 'step'), key=lambda r: (r.ts if r.ts is not None else -1, r.index))
    return steps + asserts


def variant(case_dir):
    expected = json.load(open(os.path.join(case_dir, 'expected.json'), encoding='utf-8'))
    truth = {(v['testId'], c): a for v in expected.values() for c, a in v['calls'].items()}
    title_of = {v['testId']: k for k, v in expected.items()}
    res_plan, _ = r1d.run_case(case_dir, 'b')
    plan = {(m.test_id, a.rec.last_segment): (a.step or '-') for _, m, ans in res_plan.scenarios for a in ans}
    saved = r1b.start_order
    r1b.start_order = file_order
    try:
        res, _ = r1d.run_case(case_dir, 'b')
    finally:
        r1b.start_order = saved
    lines = ['## B. VARIANT (not the plan\'s rule): R1d with the tree from FILE order, assertions (b)']
    right = {'variant': 0, 'R1d(b)': 0}
    total = 0
    for _, m, ans in res.scenarios:
        lines.append(f'== {title_of.get(m.test_id, m.test_id)}: ' + r1d.describe(m, None, 'ms'))
        seen = set()
        for a in ans:
            if a.call_key in seen:
                continue
            seen.add(a.call_key)
            key = (m.test_id, a.rec.last_segment)
            want, got, p = truth.get(key, '?'), a.step or '-', plan.get(key, '?')
            total += 1
            right['variant'] += got == want
            right['R1d(b)'] += p == want
            lines.append(f"   {a.rec.last_segment:<28} true {want:<6} variant {got:<6}{'=' if got == want else 'x'} R1d(b) {p:<6}"
                         f"{'=' if p == want else 'x'}  {r1d.why(a)}")
    lines.insert(1, f"- calls right: variant {right['variant']} of {total}, R1d(b) as written {right['R1d(b)']} of {total}")
    return lines


for case in sys.argv[1:]:
    text = [f'# probe M {os.path.basename(case)}: extra_m.py', ''] + margins(case) + [''] + variant(case)
    with open(os.path.join(case, 'extra.txt'), 'w', encoding='utf-8', newline='') as f:
        f.write('\n'.join(text) + '\n')
    print(os.path.basename(case))
    print('\n'.join(t for t in text if t.startswith('- ')))
