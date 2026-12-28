"""R1's model (spec/r1d_rule.py, unchanged) on probe M's cases, beside the truth and published 5.31.2.

    python -I -B model_m.py <case dir>...

For each case dir (made by make_case.py, ingested by ../run_cases.py) it writes:
- model-r1d.txt: each test's tree as the model builds it (r1d_rule.describe: address, label, level, window in ms past the
  test's first step; '!' marks a row no call is read into), and each call's answer with the model's reason (r1d_rule.why),
  for assertions (a) (the model's default, as today) and (b) (the plan's Q4).
- compare.txt: one row per call: the true address (expected.json, from Playwright's own tree), 5.31.2's stepPath
  (default/observed.txt, read with r1d_rule.observed: null reads as '-'), the model's (a) and (b) answers, and right or
  wrong for each; then the counts.
Run with -B: the model's modules are imported from spec/, and no bytecode may be written there.
"""
import json
import os
import sys

sys.dont_write_bytecode = True
HERE = os.path.dirname(os.path.abspath(__file__))
SPEC = os.path.normpath(os.path.join(HERE, '..', '..', '..', 'spec'))
sys.path.insert(0, SPEC)
import r1d_rule as r1d  # noqa: E402
import r1_rule as r1  # noqa: E402

sys.stdout.reconfigure(encoding='utf-8')


def ms(m, t, base):
    return '-' if t is None else f'{(t - base) / r1.TICKS_PER_MS:g}'


def run(case_dir):
    expected = json.load(open(os.path.join(case_dir, 'expected.json'), encoding='utf-8'))
    title_of = {v['testId']: k for k, v in expected.items()}
    truth = {(v['testId'], call): addr for v in expected.values() for call, addr in v['calls'].items()}
    observed = r1d.observed(case_dir, 'default')
    lines = [f'# probe M {os.path.basename(case_dir)}: spec/r1d_rule.py run_case on tests.ndjson + interactions.ndjson',
             '# windows in ms past the test\'s first timed row; "!" = a row no call is read into', '']
    answers = {}
    for mode in ('a', 'b'):
        res, regimes = r1d.run_case(case_dir, mode)
        lines.append(f'## assertions ({mode})' + (' = the model\'s default, as today' if mode == 'a' else ' = Q4, under the step a call at its time reads'))
        for addr, m, ans in res.scenarios:
            lines.append(f'== {addr} {title_of.get(m.test_id, m.test_id)} ({regimes[m.test_id]})')
            lines.append('   ' + r1d.describe(m, None, 'ms'))
            base = min((r.rec.ts for r in m.all_rows() if r.rec.ts is not None), default=0)
            seen = set()
            for a in ans:
                if a.call_key in seen:
                    continue
                seen.add(a.call_key)
                label = a.rec.last_segment
                answers[(mode, m.test_id, label)] = (a.step or '-', r1d.why(a))
                lines.append(f'   {label:<28} at {ms(m, a.rec.ts, base):>6} ms  -> {a.step or "-":<7} {r1d.why(a)}')
        lines.append('')
    with open(os.path.join(case_dir, 'model-r1d.txt'), 'w', encoding='utf-8', newline='') as f:
        f.write('\n'.join(lines) + '\n')

    rows = ['# probe M ' + os.path.basename(case_dir) + ': per call, true address (Playwright\'s tree) | published 5.31.2 | '
            'model R1d (a) | model R1d (b); "=" right, "x" wrong', '']
    counts = {'5.31.2': [0, 0], 'R1d(a)': [0, 0], 'R1d(b)': [0, 0]}
    per_test = {}
    for title, v in expected.items():
        tid = v['testId']
        rows.append(f'== {title} (testId {tid})')
        for call, want in v['calls'].items():
            got = {'5.31.2': observed.get((tid, call), '?'), 'R1d(a)': answers.get(('a', tid, call), ('?', ''))[0],
                   'R1d(b)': answers.get(('b', tid, call), ('?', ''))[0]}
            marks = {}
            for k, g in got.items():
                ok = g == want
                counts[k][0 if ok else 1] += 1
                per_test.setdefault((title, k), [0, 0])[0 if ok else 1] += 1
                marks[k] = '=' if ok else 'x'
            why = answers.get(('a', tid, call), ('', ''))[1]
            rows.append(f"  {call:<28} true {want:<7} | 5.31.2 {got['5.31.2']:<6}{marks['5.31.2']} | R1d(a) {got['R1d(a)']:<6}{marks['R1d(a)']}"
                        f" | R1d(b) {got['R1d(b)']:<6}{marks['R1d(b)']} | {why}")
        rows.append('  right/wrong: ' + ', '.join(f'{k} {per_test[(title, k)][0]}/{per_test[(title, k)][1]}' for k in counts))
        rows.append('')
    rows.insert(1, '# totals right/wrong: ' + ', '.join(f'{k} {r}/{w}' for k, (r, w) in counts.items()))
    with open(os.path.join(case_dir, 'compare.txt'), 'w', encoding='utf-8', newline='') as f:
        f.write('\n'.join(rows) + '\n')
    return counts


for case in sys.argv[1:]:
    c = run(case)
    print(os.path.basename(case), ', '.join(f'{k} {r} right / {w} wrong' for k, (r, w) in c.items()))
