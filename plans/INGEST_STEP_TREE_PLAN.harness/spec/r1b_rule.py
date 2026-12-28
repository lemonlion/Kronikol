"""R1b: R1 (r1_rule.py) with the coordinator's five changes, run over every StepWalk case.

    python -I r1b_rule.py            # writes ../results/spec-r1b.txt
    python -I r1b_rule.py --stdout   # prints it instead

What changes from R1:

1. A regime per scenario. "Capture bars": the scenario's capture holds step bars of its own, read exactly as
   IngestPipeline.AddDiagramMarkers reads them (IngestPipeline.cs:1312-1322), over the records left after
   DropEarlierAttempts: a record of the test whose `kind` is `marker` (InteractionRecord.IsRawMarker, case-insensitive)
   and whose `markerKind` resolves to Step (ResolvedMarkerKind: a member name in any case, or its number, 1; anything
   else reads as Custom), or whose `kind` is `step` (case-insensitive). Under capture bars R1b changes nothing: the
   answer is today's pin. Everything else is "tests-file bars", where the window rule applies at every depth.
2. Start order: timed records by (timestamp, level, file order); an untimed record keeps its place in the file, right
   after the record that comes before it there (among the test's step and assertion records of the attempt shown), or
   first when nothing does. It is not moved to the front.
3. A call is judged at the earliest timestamp of its pair. Pairing is the resolver's (ReportGenerator.ThroughTheirCalls,
   ReportGenerator.cs:5499-5524): records in listing order; a request is remembered under its id; a response joins the
   latest request before it with the same id, or stands alone. The id is the record's requestResponseId, or, when that
   is empty, `testId|uri|timestamp` (InteractionRecord.ToLog, InteractionRecord.cs:304-306), so an id written twice (H1,
   F4) pairs each response with the request just before it. IngestPipeline.OrderAsCallTree (IngestPipeline.cs:1572-1592)
   pairs a repeated id the same way.
4. Background rows have windows and count for the fallback: the last top-level row that started at or before the call,
   as StepCollector.OrdinalOfOpenStep's LastTopLevel reads the last step started with no parent (StepCollector.cs:194-195,
   663).
5. Window depth is the row's depth in the built tree; equal starts keep start order (the later in it is the
   latest-started).

Reads only the fixture files and StepWalkTests.cs. Nothing here builds or runs Kronikol.
"""
from __future__ import annotations

import os
import sys
import uuid

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)  # python -I leaves the script's folder off sys.path

import r1_rule as r1  # noqa: E402
import run_all as ra  # noqa: E402  (pin parsing and mapping only; spec-r1 is not rewritten)

OUT = os.path.join(HERE, '..', 'results', 'spec-r1b.txt')
CH = r1.Choices()  # tree depth, negative level read as 0, Background windows, any root is a bar above, later start wins


# ─── 1. The regime ───────────

_MARKER_KINDS = ['Custom', 'Step', 'Assertion', 'Row', 'Phase']  # DiagramMarkerKind, RequestResponseLog.cs:250-269


def resolves_to_step(value) -> bool:
    """InteractionRecord.ResolvedMarkerKind (ParseMember, InteractionRecord.cs:465-469) == Step."""
    if not isinstance(value, str) or ',' in value:
        return False
    text = value.strip()
    for i, name in enumerate(_MARKER_KINDS):
        if text.lower() == name.lower():
            return name == 'Step'
    try:
        number = int(text)
    except ValueError:
        return False
    return 0 <= number < len(_MARKER_KINDS) and _MARKER_KINDS[number] == 'Step'


def bars_in_capture(kept: list) -> set:
    """IngestPipeline.AddDiagramMarkers' barsInCapture over the records DropEarlierAttempts kept."""
    out = set()
    for c in kept:
        kind = (c.kind or '').lower()
        if (kind == 'marker' and resolves_to_step(c.raw.get('markerKind'))) or kind == 'step':
            out.add(c.test_id)
    return out


# ─── 2. Start order ───────────

def eff_level(r) -> int:
    return max(r.level or 0, 0)


def start_order(records: list) -> list:
    """Timed records by (timestamp, level, file order); each untimed one right after its predecessor in the file."""
    in_file = sorted(records, key=lambda r: r.index)
    order = sorted((r for r in in_file if r.ts is not None), key=lambda r: (r.ts, eff_level(r), r.index))
    for i, r in enumerate(in_file):
        if r.ts is not None:
            continue
        if i == 0:
            order.insert(0, r)
        else:
            order.insert(order.index(in_file[i - 1]) + 1, r)
    return order


def build_rows(steps_in_order: list, background: bool) -> list:
    """R1's stack rule over rows already in start order. Returns roots."""
    roots, stack = [], []
    for rec in steps_in_order:
        raw = rec.level if rec.level is not None else 0
        lvl = max(raw, 0)
        row = r1.Row(rec=rec, is_assertion=False, background=background, level=lvl, raw_level=raw)
        while stack and stack[-1].level >= lvl:
            stack.pop()
        if lvl > 0 and stack:
            row.parent = stack[-1]
            stack[-1].children.append(row)
        else:
            roots.append(row)
        stack.append(row)
    return roots


def place_assertions(m, order: list, pos: dict, mode: str) -> None:
    """Rule 5. (a): under the last top-level own step before it in start order, else a root. (b): under the deepest
    step whose window holds it, else as (a). Every list stays in start order."""
    current_top, placements = None, []
    own_roots = {row.rec.index: row for row in m.own_roots}
    for rec in order:
        if rec.index in own_roots:
            current_top = own_roots[rec.index]
            continue
        if rec.event != 'assertion':
            continue
        arow = r1.Row(rec=rec, is_assertion=True, background=False, level=0, raw_level=0)
        host = current_top
        if mode == 'b' and rec.ts is not None:
            deepest = r1.pick(r1.holding(rec.ts, m.all_steps()), CH)
            if deepest is not None:
                host = deepest
        placements.append((arow, host))
    for arow, host in placements:
        if host is None:
            m.own_roots.append(arow)
        else:
            arow.parent = host
            host.children.append(arow)
    m.own_roots.sort(key=lambda r: pos[r.rec.index])
    for row in r1.walk(m.bg_roots + m.own_roots):
        row.children.sort(key=lambda r: pos[r.rec.index])


# ─── 3. Pairs ───────────

def pair_key(c) -> object:
    """The Guid the resolver pairs by: the id (a GUID read as one), else testId|uri|timestamp."""
    if c.rr_id:
        try:
            return uuid.UUID(c.rr_id)
        except ValueError:
            return ('id', c.rr_id)
    return ('none', c.test_id, c.uri, c.ts)


def pairs_of(calls: list) -> list:
    """[(request or lone record, [records of the pair in listing order])] by ThroughTheirCalls' rule."""
    units, request_at = [], {}
    for c in calls:
        key = pair_key(c)
        if c.is_response and key in request_at:
            request_at[key][1].append(c)
            continue
        unit = (c, [c])
        units.append(unit)
        if not c.is_response:
            request_at[key] = unit
    return units


# ─── One case ───────────

def run_case(folder: str, assertions: str = 'a') -> tuple:
    """Returns (CaseResult, {testId: regime}). Capture-bars scenarios get no R1b answer here (the runner uses the pin)."""
    tests, caps, _ = r1.load_case(folder)
    earlier, last_start = r1.split_attempts(tests)

    pair_start = {}
    for c in caps:
        if c.rr_id and c.ts is not None and (c.rr_id not in pair_start or c.ts < pair_start[c.rr_id]):
            pair_start[c.rr_id] = c.ts
    kept = []
    for c in caps:
        at = pair_start.get(c.rr_id, c.ts) if c.rr_id else c.ts
        ls = last_start.get(c.test_id)
        if at is not None and ls is not None and at < ls:
            continue
        kept.append(c)
    capture_bars = bars_in_capture(kept)
    calls = [c for c in r1.listing_order(kept) if c.is_call]

    order_ids = r1.scenario_order(tests, earlier, calls)
    models, orders, positions = {}, {}, {}
    for tid in order_ids:
        recs = [r for r in tests if r.test_id == tid and r.index not in earlier]
        feature = next((r.feature for r in reversed(sorted(recs, key=r1._sort_key)) if (r.feature or '').strip()), None) or 'Ingested'
        rule = next((r.rule for r in recs if r.event == 'start' and r.rule), None)
        rows = [r for r in recs if r.event in ('step', 'assertion')]
        m = r1.TestModel(test_id=tid, records=rows, feature=feature, rule=rule)
        order = start_order(rows)
        pos = {r.index: i for i, r in enumerate(order)}
        m.bg_roots = build_rows([r for r in order if r.event == 'step' and r.background], True)
        m.own_roots = build_rows([r for r in order if r.event == 'step' and not r.background], False)
        m.explicit_background = bool(m.bg_roots)
        steps = sorted(m.all_steps(), key=lambda s: pos[s.rec.index])
        for s in steps:
            s.order = pos[s.rec.index]
        r1.compute_windows(steps, CH)
        place_assertions(m, order, pos, assertions)
        for r in m.all_rows():
            r.row_id = pos[r.rec.index]
        models[tid], orders[tid], positions[tid] = m, order, pos

    features = {}
    for tid in order_ids:
        features.setdefault(models[tid].feature, []).append(models[tid])
    for group in features.values():
        r1.detect_background(group)
    for m in models.values():
        r1.assign_addresses(m)

    scenarios, regimes = [], {}
    for n, tid in enumerate(m.test_id for group in features.values() for m in group):
        m = models[tid]
        regimes[tid] = 'capture bars' if tid in capture_bars else 'tests-file bars'
        steps = m.all_steps()
        roots = m.bg_roots + m.own_roots
        answers = []
        for first, members in pairs_of([c for c in calls if c.test_id == tid]):
            stamps = [c.ts for c in members if c.ts is not None]
            if not stamps:
                how, row = 'untimed', None
            else:
                t = min(stamps)
                row = r1.pick(r1.holding(t, steps), CH)
                how = 'window'
                if row is None:
                    row = r1.bar_above(t, roots, CH)
                    how = 'bar-above' if row is not None else 'none'
            for c in members:
                answers.append(r1.CallAnswer(c, row.address if row is not None else None, how, row, first.index))
        answers.sort(key=lambda a: calls.index(a.rec))
        scenarios.append((f's{n}', m, answers))
    return r1.CaseResult(scenarios=scenarios, notes=[], calls_by_test={}), regimes


# ─── The run ───────────

def run(assertions: str = 'a') -> dict:
    out = {}
    for name in ra.case_folders():
        res, regimes = run_case(os.path.join(ra.STEPWALK, name), assertions)
        if name == 'labels/all':
            for addr, m, answers in res.scenarios:
                out[f'{name} {addr}'] = (r1.CaseResult(scenarios=[(addr, m, answers)], notes=[], calls_by_test={}), regimes)
        else:
            out[name] = (res, regimes)
    return out


# Verdicts for the tests-file-bars cases whose answer differs from the pin, read case by case. {auto} is the generated
# per-call reason.
JUDGMENTS = {
    'peer/N-nested-doc-table': ('MOVES', 'the #240 fix: {auto}'),
    'review/K1-identical-rows-substeps': ('MOVES', 'the #240 fix: {auto}; rows unchanged'),
    'review/J8-levels': ('MOVES', 'each row with a window holds its calls (the parentless level-1 row, the sub-step, the level -1 row read as 0): {auto}'),
    'position/Z4-nested-row-first': ('MOVES', 'a parentless level-1 row is a root with a window (today it draws no bar): {auto}'),
    'position/X1-marked-background': ('MOVES', 'a Background row has a window (today it draws no bar): {auto}'),
    'position/X2-two-rows-two-scenarios': ('MOVES', 'a Background row has a window; the second one opened at 5 ms and holds the 10 ms call: {auto}'),
    'position/X4-untimed-row-between': ('MOVES', 'the untimed row keeps its file place, after "a basket", which is row 0 now: {auto}'),
    'review/L2-control-no-extraction': ('MOVES', 'the unrun (untimed) row keeps its file place after "a customer", which is row 0 now; the same row as before: {auto}'),
    'review/L1-sibling-failed-early-unrun-steps-untimed': ('MOVES', 'the unrun rows keep their file place, so all three scenarios share "Given a customer, When an order is placed" and the report\'s Background guess lifts it (its generator says "Shared prefix: Given, When"); each call keeps its row under a new address: {auto}'),
    'position/Z8-only-marked-rows': ('SUSPECT', '/call - -> b0 by the fallback: the Background row\'s window closed at 110 ms, and the scenario\'s own row, untimed and listed after it, most likely made the 120 ms call; no time says so'),
}


def main():
    to_stdout = '--stdout' in sys.argv
    reads_pins, rows_pins, instep_pins = ra.parse_pins(open(ra.TESTS_CS, encoding='utf-8').read())
    base = run()
    counts = {'SAME': 0, 'MOVES': 0, 'SUSPECT': 0, 'UNTIMED': 0, 'unpinned': 0}
    regime_count = {'capture bars': 0, 'tests-file bars': 0}
    lines, problems, todays_by_case, changed_capture = [], [], {}, []

    for name, (res, regimes) in base.items():
        pins = reads_pins.get(name)
        pin = pins[0] if pins else None
        scen_pins = dict(zip([a for a, _, _ in res.scenarios], pin.split('; '))) if pin else {}
        todays, parts, shown_regimes, model_ok = {}, [], [], True
        tf_answers = []
        for addr, m, answers in res.scenarios:
            regime = regimes[m.test_id]
            regime_count[regime] += 1
            shown_regimes.append('C' if regime == 'capture bars' else 'T')
            sp = scen_pins.get(addr)
            if sp is not None:
                todays[addr] = ra.map_pin(sp, answers)
                again = r1.reads_line(addr, answers, lambda a, t=todays[addr]: t[a.rec.index])
                if again != sp:
                    problems.append(f'{name}: the pin maps back as {again!r}, not {sp!r}')
            if regime == 'capture bars':
                if sp is None:
                    model_ok = False
                    parts.append(f'{addr} (capture bars, no pin: today\'s walk, not modelled)')
                else:
                    parts.append(sp)
                continue
            tf_answers += answers

            def step_of(a, addr=addr):
                if a.how == 'untimed' and addr in todays:
                    return todays[addr].get(a.rec.index)
                return a.step
            parts.append(r1.reads_line(addr, answers, step_of))
        todays_by_case[name] = todays
        model = '; '.join(parts)
        regime_tag = 'capture bars' if set(shown_regimes) == {'C'} else 'tests-file bars' if set(shown_regimes) == {'T'} else 'mixed ' + ''.join(shown_regimes)

        extra = []
        if name in rows_pins:
            got = res.scenarios[0][1].address_list()
            extra.append(f"rows {' '.join(rows_pins[name])} -> {' '.join(got)}{'' if got == rows_pins[name] else ' (DIFFERS)'}")
        if name in instep_pins:
            got = [a.step if a.step is not None else '-' for a in res.scenarios[0][2]]
            extra.append(f"in step i0.. {' '.join(instep_pins[name])} -> {' '.join(got)}{'' if got == instep_pins[name] else ' (DIFFERS)'}")
        rows_differ = any('(DIFFERS)' in e for e in extra)
        untimed = [a for a in tf_answers if a.how == 'untimed']

        if pin is None and name not in rows_pins:
            verdict, reason = 'unpinned', ''
            if name in ra.EXPECTED_240:
                reason = f"#240 expects {ra.EXPECTED_240[name]}: {'R1b gives it' if model == ra.EXPECTED_240[name] else 'R1b does NOT give it'}"
            elif not model_ok:
                reason = 'capture bars: R1b keeps today\'s walk, which this model does not compute'
        elif tf_answers and len(untimed) == len(tf_answers) and model == pin:
            verdict, reason = 'UNTIMED', 'every call untimed: the pin kept'
        elif (pin is None or model == pin) and not rows_differ:
            verdict, reason = 'SAME', ('' if pin is not None else f'calls unpinned (R1b: {model})')
        else:
            auto = ra.auto_reason([(addr, ans) for addr, m, ans in res.scenarios if regimes[m.test_id] == 'tests-file bars'], todays)
            if name not in JUDGMENTS:
                problems.append(f'{name}: differs from its pin and has no reviewed verdict')
            verdict, reason = JUDGMENTS.get(name, ('MOVES', '{auto}'))
            reason = reason.replace('{auto}', auto)
            if 'C' in shown_regimes:
                changed_capture.append(name)
        counts[verdict] += 1
        shown_pin = pin if pin is not None else ('unpinned' if name not in ra.PUBLISHED_UNPINNED else f'unpinned (5.31.2 read: {ra.PUBLISHED_UNPINNED[name]})')
        tail = f' [{"; ".join(extra)}]' if extra else ''
        lines.append(f'{name} | {regime_tag} | pin: {shown_pin} | R1b: {model}{tail} | {verdict}{": " + reason if reason else ""}')

    out = [f"SAME {counts['SAME']} / MOVES {counts['MOVES']} / SUSPECT {counts['SUSPECT']} / UNTIMED {counts['UNTIMED']} / unpinned {counts['unpinned']}"
           f" ({len(base)} lines); scenarios: tests-file bars {regime_count['tests-file bars']}, capture bars {regime_count['capture bars']}"]
    out += lines

    out.append('')
    out.append('## Capture-bars scenarios')
    out.append(f'- Every one answers with its pin by rule 1; lines that still differ from their pin: {len(changed_capture)}'
               + (f' ({", ".join(changed_capture)})' if changed_capture else '') + '.')
    r1_moved = []
    for name, (res, regimes) in base.items():
        if any(regimes[m.test_id] == 'capture bars' for _, m, _ in res.scenarios) and name in reads_pins:
            r1_res = r1.run_case(os.path.join(ra.STEPWALK, name.split(' ')[0]), r1.Choices())
            r1_line = '; '.join(ra.lines_of(r1_res, todays_by_case[name]))
            if name.startswith('labels/all'):
                continue
            if r1_line != reads_pins[name][0]:
                r1_moved.append(name)
    out.append(f'- Of them, R1 (spec-r1.txt) moved {len(r1_moved)}, which R1b now leaves at the pin.')

    out.append('')
    out.append('## Assertions: (a) under the last top-level step, as today; (b) under the deepest step whose window holds it')
    alt = run('b')
    diffs = []
    for name, (res, regimes) in base.items():
        rb, _ = alt[name]
        for (addr, ma, aa), (_, mb, ab) in zip(res.scenarios, rb.scenarios):
            if regimes[ma.test_id] != 'tests-file bars':
                continue
            if ma.address_list() != mb.address_list() or r1.reads_line(addr, aa) != r1.reads_line(addr, ab):
                diffs.append(f'{name} {addr}: rows (a) {" ".join(ma.address_list())} (b) {" ".join(mb.address_list())}')
    out.append(f'- tests-file-bars scenarios where (a) and (b) differ: {len(diffs)}')
    out += [f'    {d}' for d in diffs]

    out.append('')
    out.append('## Pairing (rule 3)')
    out.append('- ReportGenerator.ThroughTheirCalls (ReportGenerator.cs:5499-5524): a response takes the step of the latest request '
               'before it in listing order with the same RequestResponseId; InteractionRecord.ToLog (InteractionRecord.cs:304-306) '
               'gives a record with no id the hash of testId|uri|timestamp. A pair is judged at its earliest timestamp.')
    for name in ('review/H1-reused-id-chronological', 'review/F4-reused-id'):
        res, _ = base[name]
        addr, m, answers = res.scenarios[0]
        bits = [f"{a.rec.type[:3].lower()} {a.rec.last_segment}@{(a.rec.ts - answers[0].rec.ts) / r1.TICKS_PER_MS:g}ms -> pair {a.call_key} step {a.step}" for a in answers]
        out.append(f'- {name}: ' + '; '.join(bits))

    out.append('')
    out.append('## Cases asked about')
    for name in ('labels/all s0', 'labels/all s1'):
        res, _ = base[name]
        addr, m, answers = res.scenarios[0]
        out.append(f'- {name}: {r1.describe_tree(m)}')
        out.append(f'    calls {r1.reads_line(addr, answers)}; #240 expects {ra.EXPECTED_240[name]}: '
                   f"{'yes' if r1.reads_line(addr, answers) == ra.EXPECTED_240[name] else 'NO'}")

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
