"""R1d: R1c with the corrections notes/review-1.md asked for (items 1, 5, 6, 7), run over every StepWalk fixture and
every probe case.

    python -I r1d_rule.py            # writes ../results/spec-r1d.txt and ../results/spec-r1d-probes.txt
    python -I r1d_rule.py --stdout   # prints both instead

Changes from R1c (r1c_rule.py), whose start order, tree, pairing, regimes and fallback are kept:

(a) Among the windows that hold a call's time, the latest-started step wins; on equal starts the deeper one; then the
    later in start order. (R1 to R1c took the deepest first, which gave a step's first instant to the previous step's
    child: review item 1.)
(b) A window ends at timestamp + durationMs when durationMs > 0; at the instant itself, [t, t], when it is 0; and, with no
    durationMs, at the start of the next step at the same depth or shallower (none: no end). Every window is then
    clipped to its parent's end. A step with its own durationMs is not clipped at its next sibling's start.
(c) Overlap: two siblings (one parent, or both top level) whose windows both hold the call's time and overlap for more
    than an instant ran at once, and the call reads their parent, the nearest step they share, or no step at the top
    level. Where pairs overlap at several depths, the shallowest decides. A step that starts while two shallower siblings
    are both running stays in the tree under the later-started one (the stack rule puts it there), but no call is read
    into it or into anything under it: a call it would take reads the latest-started readable step instead.
    Windows that only touch (one ends at the instant the other starts) did not run at once: the later one wins by (a).
(d) Pairing stays the resolver's (latest earlier request with the same id), a pair judged at its earliest timestamp.
(e) Capture-bars scenarios keep today's answer: the pin for a fixture, 5.31.2's observed answer for a probe.

The fallback is R1c's: a call no window holds reads the last top-level row that started at or before it, unless an
untimed step row follows that row in the file before the next timed top-level row (then no step).
"""
from __future__ import annotations

import glob
import itertools
import json
import os
import re
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)  # python -I leaves the script's folder off sys.path

import r1_rule as r1  # noqa: E402
import r1b_rule as r1b  # noqa: E402
import r1c_rule as r1c  # noqa: E402
import run_all as ra  # noqa: E402

OUT = os.path.join(HERE, '..', 'results', 'spec-r1d.txt')
OUT_PROBES = os.path.join(HERE, '..', 'results', 'spec-r1d-probes.txt')
PROBES = os.path.normpath(os.path.join(HERE, '..', 'probes'))
SYNTHETIC = os.path.join(HERE, 'synthetic')
INF = r1.INF


# ─── Reading a case: a fixture (captures/*.ndjson) or a probe (interactions.ndjson) ───────────

def load_any(folder: str):
    if os.path.isdir(os.path.join(folder, 'captures')):
        return r1.load_case(folder)
    tests, _, _ = r1.load_case(folder)  # tests.ndjson only; a probe has no captures/ folder
    caps = []
    with open(os.path.join(folder, 'interactions.ndjson'), encoding='utf-8') as f:
        for line in (l for l in f if l.strip()):
            r = json.loads(line)
            caps.append(r1.CapRec(index=len(caps), raw=r, test_id=r.get('testId') or '', ts=r1.parse_ts(r.get('timestamp')),
                                  kind=r.get('kind'), type=r.get('type') or '', uri=r.get('uri') or '',
                                  rr_id=r.get('requestResponseId') or None))
    return tests, caps, []


# ─── (b) Windows ───────────

def compute_windows(steps_in_order: list) -> None:
    timed = [s for s in steps_in_order if s.rec.ts is not None]
    for i, s in enumerate(timed):
        s.start = s.rec.ts
        d = s.rec.duration_ms
        if d is not None and d > 0:
            end = s.start + round(d * r1.TICKS_PER_MS)
        elif d is not None and d == 0:
            end = s.start
        else:  # absent (a negative durationMs is read as absent)
            end = INF
            for later in timed[i + 1:]:
                if later.depth <= s.depth:
                    end = later.rec.ts
                    break
        if s.parent is not None and s.parent.start is not None:
            end = min(end, s.parent.end)
        s.end = end
    for s in steps_in_order:
        if s.rec.ts is None:
            s.start, s.end = None, INF


# ─── (c) Overlap ───────────

def ran_at_once(a, b) -> bool:
    """Two windows that share more than an instant."""
    return min(a.end, b.end) > max(a.start, b.start)


def siblings(a, b) -> bool:
    return a.parent is b.parent


def is_under(x, a) -> bool:
    p = x.parent
    while p is not None:
        if p is a:
            return True
        p = p.parent
    return False


def mark_unreadable(steps_in_order: list) -> None:
    """A step that starts while two shallower siblings are both running, and anything under it, takes no call."""
    timed = [s for s in steps_in_order if s.start is not None]
    for x in steps_in_order:
        x.unreadable = False
    for x in timed:
        if x.parent is not None and getattr(x.parent, 'unreadable', False):
            x.unreadable = True
            continue
        for a, b in itertools.combinations([s for s in timed if s.depth < x.depth], 2):
            if (siblings(a, b) and ran_at_once(a, b)
                    and max(a.start, b.start) <= x.start < min(a.end, b.end)
                    and (is_under(x, a) or is_under(x, b))):
                x.unreadable = True
                break


# ─── (a) + (c): the step a time reads ───────────

def choose(t: int, steps: list):
    """(row or None, how). None with how 'none-held' means no window holds t (the caller falls back)."""
    held = [s for s in steps if s.start is not None and s.start <= t <= s.end]
    if not held:
        return None, 'none-held'
    pairs = [(a, b) for a, b in itertools.combinations(held, 2) if siblings(a, b) and ran_at_once(a, b)]
    if pairs:
        depth = min(a.depth for a, _ in pairs)
        a, b = next((a, b) for a, b in pairs if a.depth == depth)
        shared = a.parent
        while shared is not None and getattr(shared, 'unreadable', False):
            shared = shared.parent
        return shared, ('overlap-parent' if shared is not None else 'overlap-top')
    readable = [s for s in held if not getattr(s, 'unreadable', False)]
    if not readable:
        return None, 'none-held'
    best = max(readable, key=lambda s: (s.start, s.depth, s.order))
    skipped = len(readable) < len(held) and any(s.start > best.start for s in held)
    return best, ('window-skipping' if skipped else 'window')


def place_assertions(m, order: list, pos: dict, mode: str, steps: list) -> None:
    """Rule 5: (a) under the last top-level own step before it in start order; (b) under the step (a)+(c) give its time."""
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
            row, how = choose(rec.ts, steps)
            if row is not None:
                host = row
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


# ─── One case ───────────

def run_case(folder: str, assertions: str = 'a'):
    """(CaseResult, {testId: regime}), the shape r1b_rule.run_case returns."""
    tests, caps, _ = load_any(folder)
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
    capture_bars = r1b.bars_in_capture(kept)
    calls = [c for c in r1.listing_order(kept) if c.is_call]

    order_ids = r1.scenario_order(tests, earlier, calls)
    models = {}
    for tid in order_ids:
        recs = [r for r in tests if r.test_id == tid and r.index not in earlier]
        feature = next((r.feature for r in reversed(sorted(recs, key=r1._sort_key)) if (r.feature or '').strip()), None) or 'Ingested'
        rule = next((r.rule for r in recs if r.event == 'start' and r.rule), None)
        rows = [r for r in recs if r.event in ('step', 'assertion')]
        m = r1.TestModel(test_id=tid, records=rows, feature=feature, rule=rule)
        order = r1b.start_order(rows)
        pos = {r.index: i for i, r in enumerate(order)}
        m.bg_roots = r1b.build_rows([r for r in order if r.event == 'step' and r.background], True)
        m.own_roots = r1b.build_rows([r for r in order if r.event == 'step' and not r.background], False)
        steps = sorted(m.all_steps(), key=lambda s: pos[s.rec.index])
        for s in steps:
            s.order = pos[s.rec.index]
        compute_windows(steps)
        mark_unreadable(steps)
        place_assertions(m, order, pos, assertions, steps)
        for r in m.all_rows():
            r.row_id = pos[r.rec.index]
        models[tid] = m

    features = {}
    for tid in order_ids:
        features.setdefault(models[tid].feature, []).append(models[tid])
    for group in features.values():
        r1.detect_background(group)
    for m in models.values():
        r1.assign_addresses(m)

    scenarios, regimes = [], {}
    for n, tid in enumerate(x.test_id for group in features.values() for x in group):
        m = models[tid]
        regimes[tid] = 'capture bars' if tid in capture_bars else 'tests-file bars'
        steps = m.all_steps()
        roots = m.bg_roots + m.own_roots
        answers = []
        for first, members in r1b.pairs_of([c for c in calls if c.test_id == tid]):
            stamps = [c.ts for c in members if c.ts is not None]
            if not stamps:
                row, how = None, 'untimed'
            else:
                row, how = choose(min(stamps), steps)
                if how == 'none-held':
                    row = r1.bar_above(min(stamps), roots, r1.Choices())
                    how = 'bar-above' if row is not None else 'none'
                    if row is not None and r1c.untimed_row_after(m, row):
                        row, how = None, 'untimed-row-after'
            for c in members:
                answers.append(r1.CallAnswer(c, row.address if row is not None else None, how, row, first.index))
        answers.sort(key=lambda a: calls.index(a.rec))
        scenarios.append((f's{n}', m, answers))
    return r1.CaseResult(scenarios=scenarios, notes=[], calls_by_test={}), regimes


def describe(m, base=None, unit='ms') -> str:
    """Each row: address, label, level and window past `base` (default: the test's first row) in ms or s; '!' marks a row
    no call is read into."""
    rows = m.all_rows()
    if base is None:
        base = min((r.rec.ts for r in rows if r.rec.ts is not None), default=0)
    scale = r1.TICKS_PER_MS * (1000 if unit == 's' else 1)

    def sec(t):
        return '-' if t is None else 'inf' if t == INF else f'{(t - base) / scale:g}'
    out = []
    for r in r1.walk(m.bg_roots + m.own_roots):
        if r.is_assertion:
            out.append(f'{r.address} {r.label!r} @{sec(r.rec.ts)}')
        else:
            flag = '!' if getattr(r, 'unreadable', False) else ''
            win = f'[{sec(r.start)},{sec(r.end)}]' if r.start is not None else 'untimed'
            out.append(f'{r.address}{flag} {r.label!r} L{r.raw_level} {win}')
    return ' | '.join(out)


def why(a) -> str:
    row = a.row
    if a.how == 'overlap-top':
        return 'two top-level rows that hold it ran at once'
    if a.how == 'overlap-parent':
        return f'two steps under {a.step} that hold it ran at once'
    if a.how == 'window':
        return f'{a.step} is the latest-started window that holds it'
    if a.how == 'window-skipping':
        return f'{a.step}: a later-started step that holds it began while two siblings ran, and takes no call'
    if a.how == 'bar-above':
        return f'no window holds it; the bar above is {a.step}'
    if a.how == 'untimed-row-after':
        return 'no window holds it, and an untimed row follows the bar above in the file'
    if a.how == 'none':
        return 'no window holds it and no top-level row started before it'
    return a.how


# ─── Fixtures ───────────

def run_fixtures(model, assertions='a'):
    out = {}
    for name in ra.case_folders():
        res, regimes = model(os.path.join(ra.STEPWALK, name), assertions)
        if name == 'labels/all':
            for addr, m, answers in res.scenarios:
                out[f'{name} {addr}'] = (r1.CaseResult(scenarios=[(addr, m, answers)], notes=[], calls_by_test={}), regimes)
        else:
            out[name] = (res, regimes)
    return out


# Verdicts for tests-file-bars fixtures whose answer differs from the pin, read case by case. {auto} is the per-call reason.
_NOISE = ('; the rows ran one after another and the fixture\'s durations are made up, so this is (c) reading a duration that '
          'outlasts the next row\'s start as steps run at once: {auto}')
JUDGMENTS = dict(r1c.JUDGMENTS)
JUDGMENTS.update({
    'review/J8-levels': ('SUSPECT', 'every row says durationMs 100 with rows 20 to 50 ms apart: the parentless level-1 row '
                         'overlaps "a basket", and the level -1 row (read as 0) overlaps "a basket" and "it is paid", so /b, /n '
                         'and /p read no step' + _NOISE),
    'position/Z4-nested-row-first': ('SUSPECT', '/inner=0 is right; the parentless level-1 row says 100 ms but "a basket" starts '
                                     '50 ms after it, so /basket reads no step' + _NOISE),
    'review/J6-retry-raw-bars-only-in-first-attempt': ('SUSPECT', 'the Background row "a customer" says 100 ms but "a basket" starts '
                                                       '50 ms after it, so /second reads no step' + _NOISE),
    'peer/O-heuristic-bg-other-outcome': ('SUSPECT', 'in s1 and s2 the row the Background guess lifts, "a shop", says 150 and 200 ms '
                                          'but "it works" starts at 90 ms, so /check reads no step' + _NOISE),
    'review/K5-one-instant': ('MOVES', 'three top-level rows stamped at one instant, each 100 ms long, claim the same 100 ms: (c) '
                              'reads them as run at once and /x as no step, where today\'s 2 (the last of the three) was a '
                              'guess no time can make: {auto}'),
})


def fixture_report(pins_all):
    reads_pins, rows_pins, instep_pins = pins_all
    now = run_fixtures(run_case)
    before = run_fixtures(r1c.run_case)
    counts = {'SAME': 0, 'MOVES': 0, 'SUSPECT': 0, 'UNTIMED': 0, 'unpinned': 0}
    regime_count = {'capture bars': 0, 'tests-file bars': 0}
    lines, changed, problems = [], [], []
    for name, (res, regimes) in now.items():
        pin = reads_pins.get(name, [None])[0]
        model, todays, tag = r1c.compose(name, res, regimes, pin)
        old, _, _ = r1c.compose(name, before[name][0], before[name][1], pin)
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
            reason = (f"#240 expects {ra.EXPECTED_240[name]}: {'R1d gives it' if model == ra.EXPECTED_240[name] else 'R1d does NOT give it'}"
                      if name in ra.EXPECTED_240 else '')
        elif tf and all(a.how == 'untimed' for a in tf) and model == pin:
            verdict, reason = 'UNTIMED', 'every call untimed: the pin kept'
        elif (pin is None or model == pin) and not any('(DIFFERS)' in e for e in extra):
            verdict, reason = 'SAME', ('' if pin is not None else f'calls unpinned (R1d: {model})')
        else:
            auto = ra.auto_reason([(addr, ans) for addr, m, ans in res.scenarios if regimes[m.test_id] == 'tests-file bars'], todays)
            auto = '; '.join(f"{bit} [{why(a)}]" for bit, a in _diff_calls(res, regimes, todays)) or auto
            if name not in JUDGMENTS:
                problems.append(f'{name}: differs from its pin and has no reviewed verdict')
            verdict, reason = JUDGMENTS.get(name, ('MOVES', '{auto}'))
            reason = reason.replace('{auto}', auto)
        counts[verdict] += 1
        if model != old:
            bits = []
            for (_, m, ans), (_, _, old_ans) in zip(res.scenarios, before[name][0].scenarios):
                if regimes[m.test_id] != 'tests-file bars':
                    continue
                for a, o in zip(ans, old_ans):
                    if a.step != o.step and not a.rec.is_response:
                        bits.append(f"/{a.rec.last_segment} {o.step or '-'} -> {a.step or '-'} ({why(a)})")
            changed.append(f'{name}: R1c {old} => R1d {model}: ' + '; '.join(bits))
        shown_pin = pin if pin is not None else ('unpinned' if name not in ra.PUBLISHED_UNPINNED else f'unpinned (5.31.2 read: {ra.PUBLISHED_UNPINNED[name]})')
        tail = f' [{"; ".join(extra)}]' if extra else ''
        lines.append(f'{name} | {tag} | pin: {shown_pin} | R1d: {model}{tail} | {verdict}{": " + reason if reason else ""}')

    out = [f"SAME {counts['SAME']} / MOVES {counts['MOVES']} / SUSPECT {counts['SUSPECT']} / UNTIMED {counts['UNTIMED']} / unpinned {counts['unpinned']}"
           f" ({len(now)} lines); scenarios: tests-file bars {regime_count['tests-file bars']}, capture bars {regime_count['capture bars']}"]
    out += lines
    out.append('')
    out.append(f'## Lines that changed from R1c (spec-r1c.txt): {len(changed)}')
    out += [f'- {c}' for c in changed]

    # Assertions (a) and (b) under R1d.
    alt = run_fixtures(run_case, 'b')
    diffs = []
    for name, (res, regimes) in now.items():
        for (addr, ma, aa), (_, mb, ab) in zip(res.scenarios, alt[name][0].scenarios):
            if regimes[ma.test_id] == 'tests-file bars' and (ma.address_list() != mb.address_list() or r1.reads_line(addr, aa) != r1.reads_line(addr, ab)):
                diffs.append(f'{name} {addr}')
    out.append('')
    out.append(f'## Assertions (a) and (b) differ in {len(diffs)} tests-file-bars scenario(s){": " + ", ".join(diffs) if diffs else ""}')

    out.append('')
    out.append('## Cases asked about')
    for name in ('labels/all s0', 'labels/all s1'):
        res, _ = now[name]
        addr, m, answers = res.scenarios[0]
        got = r1.reads_line(addr, answers)
        out.append(f"- {name}: {got}; #240 expects {ra.EXPECTED_240[name]}: {'yes' if got == ra.EXPECTED_240[name] else 'NO'}")
        out.append(f'    {describe(m)}')
    for name in ('review/J8-levels', 'review/K5-one-instant', 'position/X2-two-rows-two-scenarios'):
        res, _ = now[name]
        for addr, m, _ in res.scenarios:
            out.append(f'- {name} {addr}: {describe(m)}')
    out += synthetic_lines()
    if problems:
        out.append('')
        out.append('## Model notes')
        out += [f'- PROBLEM {p}' for p in problems]
    return out, problems


def _diff_calls(res, regimes, todays):
    for addr, m, ans in res.scenarios:
        if regimes[m.test_id] != 'tests-file bars':
            continue
        seen = set()
        for a in ans:
            if a.rec.is_response or a.call_key in seen:
                continue
            seen.add(a.call_key)
            t = todays.get(addr, {}).get(a.rec.index)
            if a.how != 'untimed' and t != a.step:
                yield (f"{addr + ' ' if len(res.scenarios) > 1 else ''}/{a.rec.last_segment} {t or '-'} -> {a.step or '-'}", a)


def synthetic_lines():
    out = []
    folder = os.path.join(SYNTHETIC, 'promise-all')
    if os.path.isdir(folder):
        res, _ = run_case(folder)
        addr, m, answers = res.scenarios[0]
        out.append('')
        out.append('## Promise.all (spec/synthetic/promise-all, the review\'s item 7 shape; not a fixture)')
        out.append(f'- tree (windows in s): {describe(m, None, "s")}')
        for a in answers:
            if not a.rec.is_response:
                base = min(r.rec.ts for r in m.all_rows() if r.rec.ts is not None)
                out.append(f"    /{a.rec.last_segment} at {(a.rec.ts - base) / r1.TICKS_PER_MS / 1000:g} s -> {a.step or '-'} ({why(a)})")
    return out


# ─── Probes ───────────

_OBS = re.compile(r'^\s+(\S+)\s+(?:s\d+/i\d+\s+)?stepPath=(\S+)\s+phase=(\S+)\s+expected=(.*?)\s*(?:ok|DIFFERS)?\s*$')


def observed(case_dir: str, variant: str) -> dict:
    """{(testId, call): stepPath} from probes/<case>/<variant>/observed.txt; null reads as '-'."""
    path = os.path.join(case_dir, variant, 'observed.txt')
    out = {}
    if not os.path.exists(path):
        return out
    test = None
    for line in open(path, encoding='utf-8'):
        line = line.rstrip('\n')
        m = re.match(r'^== (\S+)\s+.*\(testId (\S+)\)\s*$', line)
        if m:
            test = m.group(2)
            continue
        if line.startswith('== '):
            test = None
            continue
        m = _OBS.match(line)
        if m and test is not None:
            got = m.group(2)
            out[(test, m.group(1))] = '-' if got == 'null' else got
    return out


def expected_of(case_dir: str) -> dict:
    """{(testId, call): expected text} from expected.json."""
    out = {}
    path = os.path.join(case_dir, 'expected.json')
    if os.path.exists(path):
        for title, v in json.load(open(path, encoding='utf-8')).items():
            for call, text in (v.get('calls') or {}).items():
                out[(v.get('testId'), call)] = str(text)
    return out


def alternatives(text) -> set:
    """The answers an expected text admits: its first word, and the first word after each ' or '; null reads as '-'."""
    words = [text.split(' ', 1)[0]] + [part.split(' ', 1)[0] for part in text.split(' or ')[1:]]
    return {'-' if w.strip('()') in ('null', 'None') else w.strip('()') for w in words}


def probe_report():
    out = ['# R1d on every probe case: the model, 5.31.2 as observed (default flags; --chronological where the case ran it), '
           'and the expected answer of the probe table (expected.json; "=" agrees, "x" differs, an "X or Y" text admits '
           'either). "cap" marks a capture-bars scenario, which keeps 5.31.2\'s answer by (e); "untimed" a call with no '
           'timestamp, which keeps it too.',
           '# Rows: address, label, level, window in seconds past the test\'s start record; "!" is a row no call is read into.',
           '']
    agree = disagree = 0
    for case in sorted(d for d in os.listdir(PROBES) if os.path.isdir(os.path.join(PROBES, d))):
        case_dir = os.path.join(PROBES, case)
        if not os.path.exists(os.path.join(case_dir, 'tests.ndjson')):
            continue
        res, regimes = run_case(case_dir)
        obs = observed(case_dir, 'default')
        chrono = observed(case_dir, 'chrono')
        exp = expected_of(case_dir)
        tests, _, _ = load_any(case_dir)
        for addr, m, answers in res.scenarios:
            cap = regimes[m.test_id] == 'capture bars'
            begun = [r.ts for r in tests if r.test_id == m.test_id and r.event == 'start' and r.ts is not None]
            out.append(f'== {case} {m.test_id}{" (capture bars)" if cap else ""}: {describe(m, min(begun) if begun else None, "s")}')
            seen = set()
            for a in answers:
                if a.call_key in seen:
                    continue
                seen.add(a.call_key)
                call = a.rec.last_segment
                o = obs.get((m.test_id, call))
                ans = o if (cap or a.how == 'untimed') else (a.step or '-')
                note = 'cap' if cap else 'untimed' if a.how == 'untimed' else why(a)
                e = exp.get((m.test_id, call))
                match = '' if e is None else ('=' if ans in alternatives(e) else 'x')
                if match == '=':
                    agree += 1
                elif match == 'x':
                    disagree += 1
                ch = f' | chrono {chrono.get((m.test_id, call), "?")}' if chrono else ''
                out.append(f'  {call:<24} R1d {ans:<6} | 5.31.2 {o if o is not None else "?":<6}{ch} | expected {e if e is not None else "(none)"} {match} | {note}')
        out.append('')
    out.insert(2, f'# Against the expected answers: {agree} agree, {disagree} differ (calls with no expected answer not counted).')
    return out


def main():
    to_stdout = '--stdout' in sys.argv
    pins = ra.parse_pins(open(ra.TESTS_CS, encoding='utf-8').read())
    fixtures, problems = fixture_report(pins)
    probes = probe_report()
    if to_stdout:
        sys.stdout.reconfigure(encoding='utf-8')
        sys.stdout.write('\n'.join(fixtures) + '\n\n' + '\n'.join(probes) + '\n')
    else:
        for path, text in ((OUT, fixtures), (OUT_PROBES, probes)):
            with open(path, 'w', encoding='utf-8', newline='') as f:
                f.write('\n'.join(text) + '\n')
            print(f'wrote {os.path.normpath(path)}')
        print(fixtures[0])
    if problems:
        print('\n'.join('PROBLEM ' + p for p in problems), file=sys.stderr)


if __name__ == '__main__':
    main()
