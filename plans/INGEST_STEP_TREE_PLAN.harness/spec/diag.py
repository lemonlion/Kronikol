"""Prints, for each case whose R1 answer is not its pin, what a reviewer needs to judge it.

    python -I diag.py [case-substring ...]

Per case: the R1 rows with their windows (ms past the test's first timed row or bar), the capture's own step bars
(raw Step markers and kind: step records, which R1 does not read) and each call with today's pin and R1's answer.
A survey helper for the verdicts in run_all.py's JUDGMENTS; it writes nothing.
"""
import os
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)

import r1_rule as r1  # noqa: E402
import run_all as ra  # noqa: E402


def bar_label(raw):
    if (raw.get('kind') or '').lower() == 'step':
        return f"kind:step {raw.get('keyword') or ''} {raw.get('text') or ''}".strip()
    label = (raw.get('plantUml') or '')
    i = label.find('#black')
    if i >= 0:
        label = label[label.find('>', i) + 1:]
    return 'bar ' + label.replace('\n', ' ').strip()[:60]


def main():
    sys.stdout.reconfigure(encoding='utf-8')
    wanted = sys.argv[1:]
    cs = open(ra.TESTS_CS, encoding='utf-8').read()
    pins, _, _ = ra.parse_pins(cs)
    base = ra.run()
    for name, res in base.items():
        if wanted and not any(w in name for w in wanted):
            continue
        pin = pins.get(name, [None])[0]
        if pin is None:
            continue
        todays = {}
        for (addr, m, answers), sp in zip(res.scenarios, pin.split('; ')):
            todays[addr] = ra.map_pin(sp, answers)
        model = '; '.join(ra.lines_of(res, todays))
        if model == pin and not wanted:
            continue
        tests, caps, _ = r1.load_case(os.path.join(ra.STEPWALK, name.split(' ')[0]))
        print(f'=== {name}\n  pin {pin}\n  R1  {model}')
        for addr, m, answers in res.scenarios:
            stamps = [r.rec.ts for r in m.all_rows() if r.rec.ts is not None] + [c.ts for c in caps if c.ts is not None and c.test_id == m.test_id]
            base_t = min(stamps) if stamps else 0

            def ms(t):
                if t is None:
                    return 'untimed'
                if t == r1.INF:
                    return 'inf'
                return f'{(t - base_t) / r1.TICKS_PER_MS:g}'
            if len(res.scenarios) > 1:
                print(f'  -- {addr} ({m.test_id})')
            for r in r1.walk(m.bg_roots + m.own_roots):
                if r.is_assertion:
                    print(f'    row {r.address:6s} assertion {r.label!r} @{ms(r.rec.ts)}')
                else:
                    print(f'    row {r.address:6s} {(r.rec.keyword or "")!s:6s} {r.label!r} L{r.raw_level} @{ms(r.rec.ts)} win[{ms(r.start)},{ms(r.end)}]')
            events = []
            for c in caps:
                if c.test_id != m.test_id:
                    continue
                k = (c.kind or '').lower()
                if k == 'step' or (k == 'marker' and (c.raw.get('markerKind') or '') in ('Step', 'Row', 'Custom') and not c.raw.get('markerEnd')):
                    events.append((c.ts, c.index, f'    cap @{ms(c.ts)} {bar_label(c.raw) if k == "step" or c.raw.get("markerKind") == "Step" else "marker:" + c.raw.get("markerKind")}'))
            for a in answers:
                if a.rec.is_response:
                    continue
                t = todays.get(addr, {}).get(a.rec.index, '?')
                events.append((a.rec.ts, a.rec.index, f'    call @{ms(a.rec.ts)} /{a.rec.last_segment}: today {t or "-"}, R1 {a.step or "-"} ({a.how})'))
            for _, _, line in sorted(events, key=lambda e: (e[0] if e[0] is not None else -1, e[1])):
                print(line)


if __name__ == '__main__':
    main()
