"""Runs R1 (r1_rule.py) over every StepWalk case and writes results/spec-r1.txt.

    python -I run_all.py            # writes ../results/spec-r1.txt
    python -I run_all.py --stdout   # prints it instead

Today's answers are the pins in tests/Kronikol.Tests/Ingestion/StepWalkTests.cs, read from the source: an
[InlineData(case, reads)] row, an AssertReads call, a Rows(...) or InStep(...) assertion. A case no test names is
`unpinned`. A pin lists each call once per step it reads, in listing order (StepWalkTests.Reads); this script maps it back
onto the capture's calls, renders it again from that mapping, and stops if the rendering is not the pin.
"""
from __future__ import annotations

import os
import re
import sys
from dataclasses import replace

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)  # python -I leaves the script's folder off sys.path

import r1_rule as r1  # noqa: E402

REPO = os.path.normpath(os.path.join(HERE, '..', '..', '..'))
STEPWALK = os.path.join(REPO, 'tests', 'Kronikol.Tests', 'TestData', 'StepWalk')
TESTS_CS = os.path.join(REPO, 'tests', 'Kronikol.Tests', 'Ingestion', 'StepWalkTests.cs')
OUT = os.path.join(HERE, '..', 'results', 'spec-r1.txt')

SPECIAL = ['peer/N-nested-doc-table', 'fresh/N4-K1-durations-apart', 'position/Z4-nested-row-first', 'review/J8-levels',
           'review/K1-identical-rows-substeps', 'review/K5-one-instant', 'store/S10-store-nested',
           'position/X4-untimed-row-between', 'labels/all s0', 'labels/all s1']

# What #240 expects for the two unpinned labels/all scenarios (the task's statement of a correct tree).
EXPECTED_240 = {
    'labels/all s0': 's0 /parent-own=0 /first-child=0.0 /second-child=0.1 /next=1',
    'labels/all s1': 's1 /child=0.0 /grandchild=0.0.0',
}

# What the published 5.31.2 tool read for them (plans/INGEST_STEP_TREE_PLAN.harness/probes/A-s0-s1/default/observed.txt).
PUBLISHED_UNPINNED = {
    'labels/all s0': 's0 /parent-own=0 /first-child=0 /second-child=0 /next=1; rows 0 0.0 0.1 1',
    'labels/all s1': 's1 /child=0 /grandchild=0; rows 0 0.0 0.1',
}

# The verdict for each case whose R1 answer differs from its pin, read case by case with diag.py. A case not listed here
# gets MOVES with the generated reason alone. {auto} is replaced by the generated per-call reason.
_TEXT = 'today the walk refuses or misreads the capture\'s bar by its text; R1 reads no text, and the bar\'s time opens the row that holds the call: {auto}'
_PAIRED = 'today the walk pairs the capture\'s only bar with row 0 by order; the bar (50 ms) and the call (60 ms) are row 1\'s by time: {auto}'
_HOOK_FIRST = 'a hook\'s bar before the first row put today\'s walk one out; the hook\'s call stays -, every later call reads its own row: {auto}'
_NO_TEXT = 'a row with no text put today\'s walk out; by time each call reads its own row: {auto}'
_BG = 'a Background row draws no bar today; R1 gives it a window: {auto}'
# {fake} is filled per case by fake_clock(): where the tests file's rows end and where the capture's own bars begin.
_FAKE = '{fake}'
_UNTIMED = ('the rows have no timestamp in the tests file; only the capture\'s own bars (kind: step records or Step markers) time '
            'them, and R1 reads no capture bar: ')
JUDGMENTS: dict[str, tuple[str, str]] = {
    # #240 itself: a call made in a sub-step reads the sub-step.
    'peer/N-nested-doc-table': ('MOVES', 'the #240 fix: {auto}'),
    'review/K1-identical-rows-substeps': ('MOVES', 'the #240 fix: {auto}; rows unchanged'),
    'review/J8-levels': ('MOVES', 'every row with a window now holds its calls (the orphan, the sub-step, the level -1 row): {auto}'),
    'position/Z4-nested-row-first': ('MOVES', 'a parentless level-1 row is a root with a window (today it draws no bar): {auto}'),
    'store/S10-store-nested': ('SUSPECT', '/seed 0 -> 0.0 is right, /shop 0 -> 0.0 is wrong: the generator '
                               '(plans/STEP_IDENTITY_PLAN.harness/review-probes/fifth/store-src/Program.cs:126-132) completes '
                               '"seed the stock" and then the parent calls /shop; every store row says durationMs 5, not its real '
                               '~0.1 ms, so the child\'s window runs to the next top-level row and takes the parent\'s later call'),
    # The bar's text, which R1 no longer reads.
    **{c: ('MOVES', _TEXT) for c in [
        'fresh/N2-line-break-after-label-no-cut', 'narrow/A1-first-letter-under-a-keyword', 'narrow/A4-quote-first',
        'narrow/A5-digit-first', 'narrow/A6-camelCase-first', 'narrow/A9-first-letter-wrapped-no-escape', 'narrow/C3-micro-sign',
        'narrow/C4-two-word-keyword-other-case', 'review/H5-blank-line-label-false-accept', 'review/H6-doc-string-cut-prefix',
        'review/J10-literal-step-text-no-bar', 'review/J12-capture-doc-cut-prefix-escaped',
        'review/J13-capture-doc-cut-prefix-wrapped', 'review/J14-capture-blank-line-label', 'review/J15-capture-case-only',
        'review/K6-first-word-overlap-capture']},
    'peer/Q-store-own-step-bar-in-other-words': ('MOVES', 'the bar says the outline value (Acme) where the row says <name>; by time: {auto}'),
    **{c: ('MOVES', _PAIRED) for c in [
        'narrow/A2-another-keyword', 'narrow/A2p-another-keyword-plain', 'narrow/A3-no-keyword-row-under-a-keyword-bar',
        'narrow/A7-no-capitalise', 'narrow/A8-wrapped-first-line-blank-and-pipe', 'narrow/E1-past-a-cut-no-escape']},
    **{c: ('MOVES', _HOOK_FIRST) for c in [
        'narrow/B4-control-no-assertion', 'peer/E-capture-own-bars-hook-bar', 'peer/G-shared-first-line-one-out',
        'peer/H-shared-400-chars-one-out', 'peer/J-fold-false-match-one-out', 'store/S6-store-hook-bar']},
    'peer/M-store-hook-bar-and-background': ('MOVES', _HOOK_FIRST + '; the Background row b0 has a window'),
    'store/S7-store-hook-bar-background': ('MOVES', _HOOK_FIRST + '; the Background row b0 has a window'),
    **{c: ('MOVES', _NO_TEXT) for c in [
        'review/F3-no-text-row-capture-bars', 'review/K2-no-text-middle-capture-bars', 'review/K3-no-text-then-repeat']},
    'review/F3b-blank-text-row-capture-bars': ('MOVES', 'fixes the read the CALLS_UNDER_THEIR_STEP plan lists as left (a blank text took the first bar): {auto}'),
    'position/X1-marked-background': ('MOVES', _BG),
    'position/X2-two-rows-two-scenarios': ('MOVES', _BG + ' (b1: the second Background row opened at 5 ms and holds the 10 ms call)'),
    'peer/P-store-bg-bar-in-other-words': ('MOVES', 'the bar says the outline value (Acme) where the row says <name>; by time: {auto}'),
    'store/S8-store-outline-row': ('MOVES', 'the bar says the outline value (Acme) where the row says <name>; by time: {auto}'),
    'review/K4-capture-bars-not-for-background': ('MOVES', 'the capture draws no bar for the Background row, which put the walk out; by time: {auto}'),
    'store/S11-store-row-not-run': ('MOVES', 'the untimed row that did not run (listed first) put the walk out; by time: {auto}'),
    'position/Y2-store-with-assertion-first': ('MOVES', 'the capture draws no bar for the assertion row, which leaves today\'s walk with none; by time: {auto}'),
    'review/J7-retry-raw-untimed-bar-stays': ('MOVES', 'the capture\'s untimed bar stops today\'s walk; by time: {auto}'),
    'review/J16-raw-closing-half-only': ('MOVES', 'a closing half with no opening bar gives today no step; by time: {auto}'),
    'review/H4-capture-bar-for-assertion-row': ('MOVES', 'an assertion row holds no window and is no top-level step, so a call after it and before the first step reads none; today the capture\'s bar drawn for the assertion row gives it 0: {auto}'),
    **{c: ('MOVES', 'the only step\'s 1 ms window is over; the bar above is that step, whose bar today\'s walk refuses by its text: {auto}') for c in [
        'second/O03-bar-capitalised-row-not', 'second/O04-bar-not-row-capitalised', 'second/O10-and-for-a-repeated-keyword',
        'second/O17-micro-sign-row-on-bar-off', 'second/O17b-micro-sign-short-control']},
    **{c: ('MOVES', 'the rows\' 1 ms windows are over; each call\'s bar above is its own row (the tests file and the capture agree on order): {auto}') for c in [
        'second/R1-retry-assertion-first-capture-bars', 'second/R3-retry-no-numbers', 'second/S2-kind-step-and-tests-file-both-draw',
        'second/S2b-control-no-assertion', 'second/S4-nested-assertion-bar-b3-kind']},
    # A hook between rows: R1 has no hooks.
    'narrow/B3-assertion-then-a-hook-bar-between': ('SUSPECT', '/pay - -> 1 is right; /hook - -> 1 is not: the capture\'s own "hook setup" bar (140 ms) puts it in a hook between the rows, and pay\'s 100 ms window runs to 190 ms; R1 sees no hook'),
    'position/Z8-only-marked-rows': ('SUSPECT', '/call - -> b0 by the fallback: the Background row\'s window closed at 100 ms and the scenario\'s own (untimed) row ran after it; read only rows that draw a bar, it stays -'),
    'review/J11-all-no-text-rows-capture-bars': ('SUSPECT', 'the tests file\'s two no-text rows (0 and 10 ms) and the capture\'s two bars (50 and 150 ms) disagree; R1 follows the tests file: /a=1 and /b=1, where the capture\'s order says /a is the first row\'s'),
    # Tests-file times that are not the capture's.
    'second/B1-bddfy-and-under-and-escape': ('SUSPECT', _FAKE + '/x=1 (its bar "Then x" is row 0\'s)'),
    'second/B2-bddfy-and-under-and-short-control': ('SUSPECT', _FAKE + '/x=1 (its bar "Then x" is row 0\'s)'),
    'second/C1-assertion-first': ('SUSPECT', _FAKE + '/pay=2 (after "When pay": row 1)'),
    'second/C2-several-assertions': ('SUSPECT', _FAKE + '/pay=4 (row 3)'),
    'second/C3-assertion-last-hook': ('SUSPECT', _FAKE + '/hook=0, made under the capture\'s "hook teardown" bar after the step'),
    'second/C4-row-and-custom-markers': ('SUSPECT', _FAKE + '/before=2 (before any step bar) and /pay=2 (row 1)'),
    'second/C5-two-plain-hooks-then-rows': ('SUSPECT', _FAKE + '/hook1=3, /hook2=3 (hooks before any row) and /pay=3 (row 2)'),
    'second/C6-assertion-holds-glyph-bar-late': ('SUSPECT', _FAKE + '/pay=2 and /assertcall=2 (both after "When pay", before "When ship": row 1)'),
    'second/F1-hook-bar-holds-next-rows-text': ('SUSPECT', _FAKE + '/hook=2 (a hook before pay) and /pay=2 (row 1)'),
    'second/F2-row-text-in-the-bar-prefix': ('SUSPECT', _FAKE + '/hook=2 (a hook) and /stepcall=2 (row 1)'),
    'second/F3-blank-row-after-an-assertion': ('SUSPECT', _FAKE + '/hook=2 (a hook) and /blank=2 (row 1)'),
    'second/F4-assertion-bar-no-glyph-holds-next-rows-text': ('SUSPECT', _FAKE + '/assertcall=2 (under the assertion\'s bar, before any step) and /pay=2 (row 1)'),
    'second/F5-run-of-assertions-hook-reads-a-later-one': ('SUSPECT', _FAKE + '/hook1=4, /hook2=4 (hooks), /pay=4 (row 2), /ship=4 (row 3)'),
    'second/F6-assertion-then-mid-list-assertion-hook': ('SUSPECT', _FAKE + '/pay=2 (row 0), /hook=2 (a hook after pay), /ship=2 (row 1)'),
    'second/F7-hook-bar-read-by-drawsstep-alone': ('SUSPECT', _FAKE + '/hook=2 (a hook before pay) and /pay=2 (row 1)'),
    'second/N1-no-text-row-takes-a-two-word-bar': ('SUSPECT', _FAKE + '/hook=1, made under the "Cleanup step" hook bar before ship\'s'),
    'second/N2-no-text-keyword-row-takes-a-two-word-bar': ('SUSPECT', _FAKE + '/hook=1, made under the "Cleanup step" hook bar before ship\'s'),
    'second/N3-no-text-row-after-an-assertion': ('SUSPECT', _FAKE + '/hook=2 (a hook) and /own=2 (row 1, the no-text row)'),
    'second/S1-b3-longer-rows-after-the-hook': ('SUSPECT', _FAKE + '/pay=4 (row 1), /hook=4 (a hook), /ship=4 (row 2), /bill=4 (row 3)'),
    'second/S3-row-bar-drawn-twice': ('SUSPECT', _FAKE + '/pay1=2 and /pay2=2 (both under "When pay" bars: row 1)'),
    'second/S2-capture-kind-step-and-tests-file-both-draw': ('SUSPECT', 'agrees with the pin, but both are wrong: ' + _FAKE + '/pay=2 (its kind: step "When pay" at 99 ms makes it row 1)'),
    **{c: ('SUSPECT', _FAKE + '/pay=1 (the capture\'s bar for row 0 precedes it)') for c in [
        'text/K1-keyword-row-bar-with-none-capital', 'text/K2-keyword-row-capital-bar-with-none-lower',
        'text/K3-control-keyword-row-bar-with-none-same-case', 'text/K4-control-keyword-row-own-keyword-capital']},
    'text/K5-no-text-keyword-row-bar-with-none': ('SUSPECT', _FAKE + '/own=1 (row 0\'s bar "Step" precedes it)'),
    # Untimed rows whose times only the capture has.
    'peer/F-untimed-rows-own-bars-one-bar-differs': ('SUSPECT', _UNTIMED + '/basket and /confirm lose rows 0 and 2'),
    'review/F1-kindstep-untimed-rows': ('SUSPECT', _UNTIMED + 'all three calls lose rows 0, 1, 2'),
    'review/F1b-kindstep-untimed-row-overlap': ('SUSPECT', _UNTIMED + '/first loses row 0 (timed only by a kind: step at 0 ms)'),
    'review/F1c-kindstep-background-row': ('SUSPECT', _UNTIMED + '/pay reads Background b0 by the fallback; row 0 is timed only by the capture\'s kind: step at 150 ms'),
    'review/J4-kindstep-failing-step': ('SUSPECT', _UNTIMED + 'both calls lose rows 0 and 1'),
    'position/Y3-store-with-untimed-rows': ('SUSPECT', _UNTIMED + 'both calls lose rows 0 and 1'),
    'store/S3-store-untimed': ('SUSPECT', _UNTIMED + 'all three calls lose rows 0, 1, 2'),
    'store/S9-store-outline-untimed': ('SUSPECT', _UNTIMED + '/basket and /confirm lose rows 0 and 2'),
}

# A case no fixture holds: an assertion inside a sub-step's window, where rule 5's (a) and (b) part.
SYNTHETIC = os.path.join(HERE, 'synthetic')


# ─── Pins ───────────

def parse_pins(text: str):
    """Returns (reads pins {case: [reads, ...]}, rows pins {case: [...]}, instep pins {case: [...]})."""
    reads: dict[str, list[str]] = {}
    rows: dict[str, list[str]] = {}
    instep: dict[str, list[str]] = {}
    for a, b in re.findall(r'\[InlineData\("([^"]*)",\s*"([^"]*)"\)\]', text):
        if re.fullmatch(r's\d+', a):
            reads.setdefault(f'labels/all {a}', []).append(f'{a} {b}')
        else:
            reads.setdefault(a, []).append(b)
    for a, b in re.findall(r'AssertReads\("([^"]+)",\s*"([^"]*)"\)', text):
        reads.setdefault(a, []).append(b)
    # Facts: split the file into members and read each body.
    for body in re.split(r'\n\s*\[(?:Fact|Theory)\]', text):
        case = re.search(r'Ingest\("([^"]+)"', body)
        if not case:
            continue
        case = case.group(1)
        m = re.search(r'Assert\.Equal\("([^"]*)",\s*Reads\(reports\)\.Single\(\)\)', body)
        if m:
            reads.setdefault(case, []).append(m.group(1))
        m = re.search(r'Assert\.Equal\(\[([^\]]*)\],\s*Rows\(reports\)\)', body)
        if m:
            rows[case] = re.findall(r'"([^"]*)"', m.group(1))
        m = re.search(r'Assert\.Equal\(\[([^\]]*)\],\s*Enumerable\.Range\(0, (\d+)\)\.Select\(i => InStep', body)
        if m:
            instep[case] = [s.split('/', 1)[1] for s in re.findall(r'"([^"]*)"', m.group(1))]
    return reads, rows, instep


# ─── Today's answer per call, from the pin ───────────

def calls_of(answers):
    """Request/response pairs in listing order: [(seg, [answers])]."""
    groups: dict[int, list] = {}
    order = []
    for a in answers:
        if a.call_key not in groups:
            groups[a.call_key] = []
            order.append(a.call_key)
        groups[a.call_key].append(a)
    return [(groups[k][0].rec.uri, groups[k]) for k in order]


def map_pin(pin_scenario: str, answers) -> dict:
    """{capture record index: today's step} from a pinned scenario line, or raises when the pin cannot be mapped."""
    entries = []
    for part in pin_scenario.split(' ')[1:]:
        seg, _, step = part[1:].rpartition('=')
        entries.append((seg, None if step == '-' else step))
    today: dict[int, object] = {}
    by_seg: dict[str, list] = {}
    for uri, group in calls_of(answers):
        by_seg.setdefault(uri[uri.rfind('/') + 1:], []).append(group)
    for seg, groups in by_seg.items():
        steps = [s for e, s in entries if e == seg]
        if len(steps) == 1:
            chosen = steps * len(groups)
        elif len(steps) == len(groups):
            chosen = steps
        else:
            raise ValueError(f'pin {pin_scenario!r}: {len(steps)} entries for /{seg} over {len(groups)} calls')
        for group, step in zip(groups, chosen):
            for a in group:
                today[a.rec.index] = step
    return today


# ─── Reasons ───────────

def cause(a) -> str:
    row = a.row
    if a.how == 'window':
        if row.depth >= 1:
            return f'made in level-{row.raw_level} child {a.step}'
        if row.rec.background:
            return f"in Background row {a.step}'s window"
        if row.background:
            return f"in {a.step}'s window (a row the Background guess lifted)"
        if row.raw_level > 0:
            return f"in parentless level-{row.raw_level} root {a.step}'s window"
        if row.raw_level < 0:
            return f"in level {row.raw_level} root {a.step}'s window (read as 0)"
        return f"row {a.step}'s window holds it"
    if a.how == 'bar-above':
        return f'no window holds it; bar above is {a.step}'
    if a.how == 'none':
        return 'no timed row started at or before it'
    return a.how


def auto_reason(scen_answers, todays) -> str:
    diffs = []
    for addr, answers in scen_answers:
        today = todays[addr]
        for uri, group in calls_of(answers):
            a = group[0]
            t, n = today[a.rec.index], a.step
            if a.how == 'untimed' or t == n:
                continue
            seg = uri[uri.rfind('/') + 1:]
            diffs.append(f"{addr + ' ' if len(scen_answers) > 1 else ''}/{seg} {t or '-'} -> {n or '-'} ({cause(a)})")
    return '; '.join(dict.fromkeys(diffs))


# ─── One case ───────────

def case_folders():
    out = []
    for group in sorted(os.listdir(STEPWALK)):
        gdir = os.path.join(STEPWALK, group)
        for case in sorted(os.listdir(gdir)):
            if os.path.exists(os.path.join(gdir, case, 'tests.ndjson')):
                out.append(f'{group}/{case}')
    return out


def lines_of(result, todays, use_today_for_untimed=True):
    out = []
    for addr, m, answers in result.scenarios:
        def step_of(a, addr=addr):
            if a.how == 'untimed' and use_today_for_untimed and todays.get(addr) is not None:
                return todays[addr].get(a.rec.index)
            return a.step
        out.append(r1.reads_line(addr, answers, step_of))
    return out


def run(choices=r1.Choices()):
    """{name: (result, [answer lines per scenario])} for every case, labels/all split per scenario."""
    out = {}
    for name in case_folders():
        res = r1.run_case(os.path.join(STEPWALK, name), choices)
        if name == 'labels/all':
            for addr, m, answers in res.scenarios:
                sub = r1.CaseResult(scenarios=[(addr, m, answers)], notes=res.notes, calls_by_test=res.calls_by_test)
                out[f'{name} {addr}'] = sub
        else:
            out[name] = res
    return out


def fake_clock(name, res) -> str:
    """Where a case's tests-file rows end and where its capture's own step bars begin, in ms past its first row."""
    _, caps, _ = r1.load_case(os.path.join(STEPWALK, name))
    m = res.scenarios[0][1]
    steps = [s for s in m.all_steps() if s.start is not None]
    first = min(s.start for s in steps)
    last_end = max(s.end for s in steps)
    bars = [c.ts for c in caps if c.ts is not None and c.test_id == m.test_id and ((c.kind or '').lower() == 'step' or (
        (c.kind or '').lower() == 'marker' and c.raw.get('markerKind') == 'Step' and not c.raw.get('markerEnd')))]

    calls = [c.ts for c in caps if c.ts is not None and c.test_id == m.test_id and c.is_call]

    def ms(t):
        return f'{(t - first) / r1.TICKS_PER_MS:g}'
    return (f"the tests file's rows all end by {ms(last_end)} ms (1 ms each); the capture's first step bar is at {ms(min(bars))} ms "
            f"and its first call at {ms(min(calls))} ms: R1 reads only the tests file, so every call reads the bar above, the last "
            "row. Wrong: ")


def main():
    to_stdout = '--stdout' in sys.argv
    cs = open(TESTS_CS, encoding='utf-8').read()
    reads_pins, rows_pins, instep_pins = parse_pins(cs)

    base = run()
    lines, counts = [], {'SAME': 0, 'MOVES': 0, 'SUSPECT': 0, 'UNTIMED': 0, 'unpinned': 0}
    todays_by_case = {}
    problems = []

    for name, res in base.items():
        pins = reads_pins.get(name)
        if pins and len(set(pins)) > 1:
            problems.append(f'{name}: pinned twice with different reads: {pins}')
        pin = pins[0] if pins else None
        scen_pins = pin.split('; ') if pin else []
        todays = {}
        if pin is not None:
            if len(scen_pins) != len(res.scenarios):
                problems.append(f'{name}: pin has {len(scen_pins)} scenarios, the model {len(res.scenarios)}')
            for (addr, m, answers), sp in zip(res.scenarios, scen_pins):
                if not sp.startswith(addr):
                    problems.append(f'{name}: pin scenario {sp!r} does not start with {addr}')
                todays[addr] = map_pin(sp, answers)
                again = r1.reads_line(addr, answers, lambda a, t=todays[addr]: t[a.rec.index])
                if again != sp:
                    problems.append(f'{name}: the pin maps back as {again!r}, not {sp!r}')
        todays_by_case[name] = todays

        model = '; '.join(lines_of(res, todays))
        all_answers = [a for _, _, ans in res.scenarios for a in ans]
        untimed = [a for a in all_answers if a.how == 'untimed']
        extra = []
        # Rows and InStep pins.
        if name in rows_pins:
            got = res.scenarios[0][1].address_list()
            extra.append(f"rows {' '.join(rows_pins[name])} -> {' '.join(got)}{'' if got == rows_pins[name] else ' (DIFFERS)'}")
        if name in instep_pins:
            addr, m, answers = res.scenarios[0]
            got = [a.step if a.step is not None else '-' for a in answers]
            extra.append(f"in step i0.. {' '.join(instep_pins[name])} -> {' '.join(got)}{'' if got == instep_pins[name] else ' (DIFFERS)'}")

        rows_differ = any('(DIFFERS)' in e for e in extra)
        if pin is None and name not in rows_pins:
            verdict = 'unpinned'
            reason = ''
            if name in EXPECTED_240:
                exp = EXPECTED_240[name]
                reason = f"#240 expects {exp}: {'R1 gives it' if model == exp else 'R1 does NOT give it'}"
        elif all_answers and len(untimed) == len(all_answers):
            verdict, reason = 'UNTIMED', 'every call untimed: the pin kept'
        elif (pin is None or model == pin) and not rows_differ:
            verdict, reason = 'SAME', ''
            if pin is None:
                reason = f"calls unpinned (R1: {model})"
            if untimed:
                reason = (reason + '; ' if reason else '') + f'{len(untimed)} untimed record(s) keep the pin'
            if JUDGMENTS.get(name, ('',))[0] == 'SUSPECT':
                verdict, reason = JUDGMENTS[name]
        else:
            auto = auto_reason([(addr, ans) for addr, _, ans in res.scenarios], todays) if pin else ''
            if name not in JUDGMENTS:
                problems.append(f'{name}: differs from its pin and has no reviewed verdict')
            verdict, reason = JUDGMENTS.get(name, ('MOVES', '{auto}'))
            reason = reason.replace('{auto}', auto)
        if '{fake}' in reason:
            reason = reason.replace('{fake}', fake_clock(name, res))
        counts[verdict] += 1
        shown_pin = pin if pin is not None else ('unpinned' if name not in PUBLISHED_UNPINNED else f'unpinned (5.31.2 read: {PUBLISHED_UNPINNED[name]})')
        tail = f' [{"; ".join(extra)}]' if extra else ''
        lines.append(f'{name} | pin: {shown_pin} | R1: {model}{tail} | {verdict}{": " + reason if reason else ""}')

    out = [f"SAME {counts['SAME']} / MOVES {counts['MOVES']} / SUSPECT {counts['SUSPECT']} / UNTIMED {counts['UNTIMED']} / unpinned {counts['unpinned']}"
           f" ({len(base)} lines: {len(case_folders())} case folders, labels/all one line per scenario)"]
    out += lines

    # ─── Readings the rule leaves open ───────────
    variants = [
        ('window depth = the record\'s level, not the row\'s depth in the tree', r1.Choices(window_depth='level')),
        ('negative level kept as written (tree depth for windows)', r1.Choices(negative_as_zero=False)),
        ('negative level kept as written, window depth = level', r1.Choices(negative_as_zero=False, window_depth='level')),
        ('bar above = only rows that draw a bar today (level 0, timed, not marked background)', r1.Choices(bar_above='bar')),
        ('Background rows have no window', r1.Choices(background_windows=False)),
        ('Background rows have no window and are no bar above (Background as today)', r1.Choices(background_windows=False, bar_above='bar')),
        ('equal starts: the earlier in start order wins', r1.Choices(tie_later=False)),
    ]
    out.append('')
    out.append('## Readings the rule leaves open: each line flips one reading against the main answer above')
    for title, ch in variants:
        alt = run(ch)
        hits = []
        for name, res in alt.items():
            a_line = '; '.join(lines_of(res, todays_by_case[name]))
            b_line = '; '.join(lines_of(base[name], todays_by_case[name]))
            if a_line != b_line:
                hits.append(f'{name}: {b_line}  =>  {a_line}')
            elif any(x.address_list() != y.address_list() for (_, x, _), (_, y, _) in zip(res.scenarios, base[name].scenarios)):
                hits.append(f'{name}: rows {base[name].scenarios[0][1].address_list()} => {res.scenarios[0][1].address_list()}')
        out.append(f'- {title}: {len(hits)} case(s) change')
        out += [f'    {h}' for h in hits]

    # ─── Assertions (a) as today, (b) under the deepest open step ───────────
    out.append('')
    out.append('## Assertions: (a) under the last top-level step, as today; (b) under the deepest step whose window holds it')
    alt_b = run(r1.Choices(assertions='b'))
    n_with, n_diff = 0, 0
    for name, res in base.items():
        rb = alt_b[name]
        a_rows = {r.rec.index: r.address for _, m, _ in res.scenarios for r in m.all_rows() if r.is_assertion}
        if not a_rows:
            continue
        n_with += 1
        b_rows = {r.rec.index: (r.address, r) for _, m, _ in rb.scenarios for r in m.all_rows() if r.is_assertion}
        moved = [f"{b_rows[i][1].label!r} {a_rows[i]}->{b_rows[i][0]}" for i in a_rows if a_rows[i] != b_rows[i][0]]
        under_bg = [f"{b_rows[i][1].label!r} under Background row {b_rows[i][1].parent.address}" for i in b_rows
                    if b_rows[i][1].parent is not None and b_rows[i][1].parent.background]
        la = '; '.join(lines_of(res, todays_by_case[name]))
        lb = '; '.join(lines_of(rb, todays_by_case[name]))
        steps_a = [x for _, m, _ in res.scenarios for x in m.address_list()]
        steps_b = [x for _, m, _ in rb.scenarios for x in m.address_list()]
        if moved or la != lb or under_bg:
            n_diff += 1
            bits = []
            if moved:
                bits.append('assertion rows ' + ', '.join(moved))
            if la != lb:
                bits.append(f'calls (a) {la} (b) {lb}')
            if under_bg:
                bits.append('; '.join(under_bg))
            bits.append(f"rows (a) {' '.join(steps_a)} (b) {' '.join(steps_b)}")
            out.append(f'- {name}: ' + ' | '.join(bits))
    leveled = [n for n, r in base.items() if any(x.raw_level != 0 for _, m, _ in r.scenarios for x in m.all_steps())]
    out.append(f'  {n_with} case(s) hold assertion records; (a) and (b) differ in {n_diff}. None of the {len(leveled)} lines with a '
               f'level other than 0 ({", ".join(leveled)}) holds an assertion, so no fixture puts an assertion inside a '
               'sub-step\'s window.')
    syn = os.path.join(SYNTHETIC, 'assertion-in-child')
    if os.path.isdir(syn):
        out.append('  Synthetic check (spec/synthetic/assertion-in-child, not a fixture): parent [100,1100] ms, children at 200 '
                   '(300 ms) and 600 (200 ms), an assertion at 300 inside the first child, calls at 250, 650, 900, 1250.')
        for label, ch in (('(a)', r1.Choices()), ('(b)', r1.Choices(assertions='b'))):
            res = r1.run_case(syn, ch)
            addr, m, answers = res.scenarios[0]
            out.append(f"    {label} rows {' '.join(f'{r.address}{chr(39)}{r.label}{chr(39)}' if r.is_assertion else r.address for r in r1.walk(m.bg_roots + m.own_roots))}; "
                       f"calls {r1.reads_line(addr, answers)}")

    # ─── Special attention ───────────
    out.append('')
    out.append('## Cases asked about: R1 tree (address #id label level [window ms past the first row]) and today\'s rows')
    for name in SPECIAL:
        res = base[name]
        for addr, m, answers in res.scenarios:
            out.append(f"- {name}{'' if name.endswith(addr) else ' ' + addr}: {r1.describe_tree(m)}")
            out.append(f"    today's rows: {' '.join(r1.today_addresses(m.records))}; R1 rows: {' '.join(m.address_list())}")
            calls = []
            for uri, group in calls_of(answers):
                a = group[0]
                calls.append(f"/{uri[uri.rfind('/') + 1:]}={a.step or '-'} ({a.how}{', ' + cause(a) if a.how in ('window', 'bar-above') else ''})")
            out.append('    calls: ' + '; '.join(calls))
        if name in EXPECTED_240:
            got = '; '.join(lines_of(res, {}))
            out.append(f"    #240 expects {EXPECTED_240[name]}: R1 gives {got}: {'yes' if got == EXPECTED_240[name] else 'NO'}")

    notes = sorted({n for res in base.values() for n in res.notes})
    if notes or problems:
        out.append('')
        out.append('## Model notes')
        out += [f'- {n}' for n in notes]
        out += [f'- PROBLEM {p}' for p in problems]

    text = '\n'.join(out) + '\n'
    if to_stdout:
        sys.stdout.reconfigure(encoding='utf-8')
        sys.stdout.write(text)
    else:
        os.makedirs(os.path.dirname(OUT), exist_ok=True)
        with open(OUT, 'w', encoding='utf-8', newline='') as f:
            f.write(text)
        print(out[0])
        print(f'wrote {os.path.normpath(OUT)}')
    if problems:
        print('\n'.join('PROBLEM ' + p for p in problems), file=sys.stderr)


if __name__ == '__main__':
    main()
