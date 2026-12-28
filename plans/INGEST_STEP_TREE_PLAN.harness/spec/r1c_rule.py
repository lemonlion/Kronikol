"""R1c: R1b (r1b_rule.py) with one exception to the fallback, run over every StepWalk case.

    python -I r1c_rule.py            # writes ../results/spec-r1c.txt
    python -I r1c_rule.py --stdout   # prints it instead

R1b's fallback: a call no window holds reads the last top-level row that started at or before it. R1c's exception: if an
untimed step row comes after that row in the file, and before the next timed top-level row, the call reads no step (`-`).
The call may be that untimed row's, and nothing says which.

"In the file" is the order of the test's step records of the attempt shown (Background rows and the scenario's own,
any level). "Top-level" is a root of the built tree (a Background row, a parentless level-1 row and a row the Background
guess lifted included). Everything else is R1b's, unchanged: the model runs r1b_rule.run_case and only rereads the
answers its fallback gave. r1b's files are not touched.
"""
from __future__ import annotations

import os
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)  # python -I leaves the script's folder off sys.path

import r1_rule as r1  # noqa: E402
import r1b_rule as r1b  # noqa: E402
import run_all as ra  # noqa: E402

OUT = os.path.join(HERE, '..', 'results', 'spec-r1c.txt')


def untimed_row_after(m, above) -> bool:
    """Whether an untimed step row follows `above` in the file before the next timed top-level row."""
    tops = {r.rec.index for r in m.bg_roots + m.own_roots if not r.is_assertion}
    in_file = sorted((r for r in m.records if r.event == 'step'), key=lambda r: r.index)
    after = in_file[[r.index for r in in_file].index(above.rec.index) + 1:]
    for rec in after:
        if rec.ts is not None and rec.index in tops:
            return False
        if rec.ts is None:
            return True
    return False


def run_case(folder: str, assertions: str = 'a'):
    res, regimes = r1b.run_case(folder, assertions)
    for addr, m, answers in res.scenarios:
        for a in answers:
            if a.how == 'bar-above' and untimed_row_after(m, a.row):
                a.step, a.how = None, 'untimed-row-after'
    return res, regimes


def run(assertions: str = 'a', model=None) -> dict:
    model = model or run_case
    out = {}
    for name in ra.case_folders():
        res, regimes = model(os.path.join(ra.STEPWALK, name), assertions)
        if name == 'labels/all':
            for addr, m, answers in res.scenarios:
                out[f'{name} {addr}'] = (r1.CaseResult(scenarios=[(addr, m, answers)], notes=[], calls_by_test={}), regimes)
        else:
            out[name] = (res, regimes)
    return out


def compose(name, res, regimes, pin):
    """The answer line as r1b_rule.main composes it: capture-bars scenarios read their pin, the rest the model."""
    scen_pins = dict(zip([a for a, _, _ in res.scenarios], pin.split('; '))) if pin else {}
    parts, todays, tags = [], {}, []
    for addr, m, answers in res.scenarios:
        sp = scen_pins.get(addr)
        if sp is not None:
            todays[addr] = ra.map_pin(sp, answers)
        if regimes[m.test_id] == 'capture bars':
            tags.append('C')
            parts.append(sp if sp is not None else f'{addr} (capture bars, no pin: today\'s walk, not modelled)')
            continue
        tags.append('T')
        parts.append(r1.reads_line(addr, answers, lambda a, addr=addr: (todays[addr].get(a.rec.index) if a.how == 'untimed' and addr in todays else a.step)))
    tag = 'capture bars' if set(tags) == {'C'} else 'tests-file bars' if set(tags) == {'T'} else 'mixed ' + ''.join(tags)
    return '; '.join(parts), todays, tag


JUDGMENTS = {k: v for k, v in r1b.JUDGMENTS.items() if k != 'position/Z8-only-marked-rows'}


def main():
    to_stdout = '--stdout' in sys.argv
    reads_pins, rows_pins, instep_pins = ra.parse_pins(open(ra.TESTS_CS, encoding='utf-8').read())
    now, before = run(), run(model=r1b.run_case)
    counts = {'SAME': 0, 'MOVES': 0, 'SUSPECT': 0, 'UNTIMED': 0, 'unpinned': 0}
    regime_count = {'capture bars': 0, 'tests-file bars': 0}
    lines, changed, problems = [], [], []

    for name, (res, regimes) in now.items():
        pin = reads_pins.get(name, [None])[0]
        model, todays, tag = compose(name, res, regimes, pin)
        old, _, _ = compose(name, before[name][0], before[name][1], pin)
        for _, m, _ in res.scenarios:
            regime_count[regimes[m.test_id]] += 1
        extra = []
        if name in rows_pins:
            got = res.scenarios[0][1].address_list()
            extra.append(f"rows {' '.join(rows_pins[name])} -> {' '.join(got)}{'' if got == rows_pins[name] else ' (DIFFERS)'}")
        if name in instep_pins:
            got = [a.step if a.step is not None else '-' for a in res.scenarios[0][2]]
            extra.append(f"in step i0.. {' '.join(instep_pins[name])} -> {' '.join(got)}{'' if got == instep_pins[name] else ' (DIFFERS)'}")
        tf = [a for _, m, ans in res.scenarios if regimes[m.test_id] == 'tests-file bars' for a in ans]
        if pin is None and name not in rows_pins:
            verdict = 'unpinned'
            reason = (f"#240 expects {ra.EXPECTED_240[name]}: {'R1c gives it' if model == ra.EXPECTED_240[name] else 'R1c does NOT give it'}"
                      if name in ra.EXPECTED_240 else '')
        elif tf and all(a.how == 'untimed' for a in tf) and model == pin:
            verdict, reason = 'UNTIMED', 'every call untimed: the pin kept'
        elif (pin is None or model == pin) and not any('(DIFFERS)' in e for e in extra):
            verdict, reason = 'SAME', ('' if pin is not None else f'calls unpinned (R1c: {model})')
        else:
            auto = ra.auto_reason([(addr, ans) for addr, m, ans in res.scenarios if regimes[m.test_id] == 'tests-file bars'], todays)
            if name not in JUDGMENTS:
                problems.append(f'{name}: differs from its pin and has no reviewed verdict')
            verdict, reason = JUDGMENTS.get(name, ('MOVES', '{auto}'))
            reason = reason.replace('{auto}', auto)
        counts[verdict] += 1
        if model != old:
            why = []
            for (_, _, ans), (_, _, old_ans) in zip(res.scenarios, before[name][0].scenarios):
                for a, old_a in zip(ans, old_ans):
                    if a.step == old_a.step or a.rec.is_response:
                        continue
                    if a.how != 'untimed-row-after':
                        problems.append(f'{name}: /{a.rec.last_segment} changed from R1b by something other than the exception')
                    why.append(f"/{a.rec.last_segment} {a.step or '-'}: no window holds it; the bar above, {old_a.step}, "
                               "is followed in the file by an untimed row")
            changed.append(f'{name}: R1b {old} => R1c {model} ({"; ".join(why)})')
        shown_pin = pin if pin is not None else ('unpinned' if name not in ra.PUBLISHED_UNPINNED else f'unpinned (5.31.2 read: {ra.PUBLISHED_UNPINNED[name]})')
        tail = f' [{"; ".join(extra)}]' if extra else ''
        lines.append(f'{name} | {tag} | pin: {shown_pin} | R1c: {model}{tail} | {verdict}{": " + reason if reason else ""}')

    out = [f"SAME {counts['SAME']} / MOVES {counts['MOVES']} / SUSPECT {counts['SUSPECT']} / UNTIMED {counts['UNTIMED']} / unpinned {counts['unpinned']}"
           f" ({len(now)} lines); scenarios: tests-file bars {regime_count['tests-file bars']}, capture bars {regime_count['capture bars']}"]
    out += lines
    out.append('')
    out.append(f'## Lines that changed from R1b (spec-r1b.txt): {len(changed)}')
    out += [f'- {c}' for c in changed]
    out.append('')
    out.append('## Cases asked about')
    for name in ('labels/all s0', 'labels/all s1'):
        res, _ = now[name]
        addr, m, answers = res.scenarios[0]
        got = r1.reads_line(addr, answers)
        out.append(f"- {name}: {got}; #240 expects {ra.EXPECTED_240[name]}: {'yes' if got == ra.EXPECTED_240[name] else 'NO'}")
    if problems:
        out.append('')
        out.append('## Model notes')
        out += [f'- PROBLEM {p}' for p in problems]

    text = '\n'.join(out) + '\n'
    if to_stdout:
        sys.stdout.reconfigure(encoding='utf-8')
        sys.stdout.write(text)
    else:
        with open(OUT, 'w', encoding='utf-8', newline='') as f:
            f.write(text)
        print(out[0])
        print(f'wrote {os.path.normpath(OUT)}')
    if problems:
        print('\n'.join('PROBLEM ' + p for p in problems), file=sys.stderr)


if __name__ == '__main__':
    main()
