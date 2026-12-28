"""R1e: R1d with the two changes probe M (a real Playwright run through the reference reporter) asked for.

    python -I -B r1e_rule.py            # writes ../results/spec-r1e.txt, spec-r1e-probes.txt and spec-r1e-playwright.txt
    python -I -B r1e_rule.py --stdout   # prints them instead

(f) A step's parent. A step at level L > 0 goes under a step at level L-1 whose window holds its start. Where several do
    (they ran at once, so time cannot tell), it goes under the one nearest before it in the file, or the latest-started
    when none is before it. Where none does (an untimed step, a level that jumps), R1's stack decides. The reference
    reporter writes each step after its parent and before its parent's later children (a pre-order of Playwright's
    tree), so a step started inside one branch of a Promise.all is listed under that branch, where R1d's stack put it
    under the later-started sibling. The windows used here are the steps' own (not cut at a parent's end).
(g) A window holds its start and not its end, except a step of durationMs 0, which holds its one instant. A step awaits
    its own calls, so their requests reach the capture before it ends; a call in the millisecond a step ended is the
    next thing's. R1d held both ends, which read a call made in the millisecond a Promise.all branch ended as the
    branches' parent (probe M, b-b-last, runs 1 and 2).

Everything else is R1d's (r1d_rule.py), which this module patches in place: r1b.build_rows and r1d.choose.
"""
from __future__ import annotations

import itertools
import json
import os
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)  # python -I leaves the script's folder off sys.path
sys.dont_write_bytecode = True

import r1_rule as r1  # noqa: E402
import r1b_rule as r1b  # noqa: E402
import r1d_rule as r1d  # noqa: E402

INF = r1.INF
RESULTS = os.path.normpath(os.path.join(HERE, '..', 'results'))
PLAYWRIGHT = os.path.normpath(os.path.join(HERE, '..', 'probes', 'M-playwright'))


def eff(rec) -> int:
    return max(rec.level or 0, 0)


def own_windows(recs_in_start_order: list) -> dict:
    """index -> (start, end, instant): each timed step's own window, from its fields and start order alone."""
    timed = [r for r in recs_in_start_order if r.ts is not None]
    out = {}
    for i, r in enumerate(timed):
        d = r.duration_ms
        if d is not None and d > 0:
            out[r.index] = (r.ts, r.ts + round(d * r1.TICKS_PER_MS), False)
        elif d is not None and d == 0:
            out[r.index] = (r.ts, r.ts, True)
        else:
            end = next((later.ts for later in timed[i + 1:] if eff(later) <= eff(r)), INF)
            out[r.index] = (r.ts, end, False)
    return out


def holds(window, t) -> bool:
    start, end, instant = window
    return start <= t < end or (instant and t == start)


def build_rows(steps_in_order: list, background: bool) -> list:
    """(f): R1's stack, with the parent chosen by the windows that hold a step's start."""
    windows = own_windows(steps_in_order)
    roots, stack, placed = [], [], []
    for rec in steps_in_order:
        raw = rec.level if rec.level is not None else 0
        lvl = max(raw, 0)
        row = r1.Row(rec=rec, is_assertion=False, background=background, level=lvl, raw_level=raw)
        while stack and stack[-1].level >= lvl:
            stack.pop()
        parent = stack[-1] if (lvl > 0 and stack) else None
        if lvl > 0 and rec.ts is not None:
            cands = [p for p in placed if p.level == lvl - 1 and p.rec.index in windows and holds(windows[p.rec.index], rec.ts)]
            if cands:
                before = [p for p in cands if p.rec.index < rec.index]
                parent = max(before, key=lambda p: p.rec.index) if before else cands[-1]
        if parent is not None:
            row.parent = parent
            parent.children.append(row)
        else:
            roots.append(row)
        stack.append(row)
        placed.append(row)
    return roots


def choose(t: int, steps: list):
    """R1d's choose, with (g)'s half-open windows."""
    def held_at(s):
        if s.start is None:
            return False
        instant = s.rec.duration_ms is not None and s.rec.duration_ms == 0
        return s.start <= t < s.end or (instant and t == s.start)
    held = [s for s in steps if held_at(s)]
    if not held:
        return None, 'none-held'
    pairs = [(a, b) for a, b in itertools.combinations(held, 2) if r1d.siblings(a, b) and r1d.ran_at_once(a, b)]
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


def flag_background_children(tests: list) -> None:
    """(h), from review 2: the reference reporter writes a test.step nested in a playwright-bdd Background step at level 1
    with no `background` flag (kronikol-reporter.ts:119-122, 238). A step whose parent, chosen by (f) over Background and
    own steps alike, is a Background step is a Background step too, so the two lists never split one tree."""
    by_test = {}
    for r in tests:
        if r.event == 'step':
            by_test.setdefault(r.test_id, []).append(r)
    for recs in by_test.values():
        order = r1b.start_order(recs)
        windows = own_windows(order)
        placed = []
        for rec in order:
            lvl = eff(rec)
            if lvl > 0 and not rec.background and rec.ts is not None:
                cands = [p for p in placed if eff(p) == lvl - 1 and p.index in windows and holds(windows[p.index], rec.ts)]
                if cands:
                    before = [p for p in cands if p.index < rec.index]
                    parent = max(before, key=lambda p: p.index) if before else cands[-1]
                    if parent.background:
                        rec.background = True
            placed.append(rec)


def install():
    """Patches R1d in place, and makes assertion mode (b), the plan's Q4, the main answer (R1d wrote (a) first)."""
    r1b.build_rows = build_rows
    r1d.choose = choose
    load_any_r1d = r1d.load_any

    def load_any(folder: str):
        tests, caps, rest = load_any_r1d(folder)
        flag_background_children(tests)
        return tests, caps, rest
    r1d.load_any = load_any
    run_case_r1d = r1d.run_case

    def run_case(folder: str, assertions: str = 'b'):
        return run_case_r1d(folder, assertions)
    r1d.run_case = run_case
    r1d.run_fixtures.__defaults__ = ('b',)


# ─── Probe M: the truth is Playwright's own tree (expected.json) ───────────

def klass(got: str, want: str) -> str:
    if got == want:
        return 'exact'
    if got == '-':
        return 'none'
    if want != '-' and want.startswith(got + '.'):
        return 'short'
    return 'WRONG'


def playwright_report() -> list:
    out = ['# R1e on probe M (a real Playwright run through the reference reporter): each call against the true step '
           '(Playwright\'s own tree), assertions placed as Q4 says (mode b). Then each test\'s tree as R1e lists it.', '']
    for run in sorted(d for d in os.listdir(PLAYWRIGHT) if os.path.isfile(os.path.join(PLAYWRIGHT, d, 'tests.ndjson'))):
        case = os.path.join(PLAYWRIGHT, run)
        truth = r1d.expected_of(case)
        res, regimes = r1d.run_case(case, 'b')
        counts = {'exact': 0, 'short': 0, 'none': 0, 'WRONG': 0}
        lines = []
        for _, m, answers in res.scenarios:
            lines.append(f'== {run} {m.test_id}: {r1d.describe(m, None, "ms")}')
            seen = set()
            for a in answers:
                if a.call_key in seen:
                    continue
                seen.add(a.call_key)
                want = truth.get((m.test_id, a.rec.last_segment))
                if want is None:
                    continue
                got = a.step or '-'
                k = klass(got, want)
                counts[k] += 1
                lines.append(f'  {a.rec.last_segment:<28} true {want:<7} R1e {got:<7} {k:<6} {r1d.why(a)}')
        out.append(f'# {run}: ' + ', '.join(f'{k} {v}' for k, v in counts.items()))
        out.extend(lines)
        out.append('')
    return out


def main():
    install()
    to_stdout = '--stdout' in sys.argv
    import run_all as ra
    pins = ra.parse_pins(open(ra.TESTS_CS, encoding='utf-8').read())
    fixtures, problems = r1d.fixture_report(pins)
    probes = r1d.probe_report()
    playwright = playwright_report()
    fixtures[0] = fixtures[0].replace('R1d', 'R1e')
    texts = ((os.path.join(RESULTS, 'spec-r1e.txt'), fixtures), (os.path.join(RESULTS, 'spec-r1e-probes.txt'), probes),
             (os.path.join(RESULTS, 'spec-r1e-playwright.txt'), playwright))
    if to_stdout:
        sys.stdout.reconfigure(encoding='utf-8')
        for _, text in texts:
            sys.stdout.write('\n'.join(text) + '\n\n')
    else:
        for path, text in texts:
            with open(path, 'w', encoding='utf-8', newline='') as f:
                f.write('\n'.join(t.replace('R1d', 'R1e') for t in text) + '\n')
            print(f'wrote {path}')
        print(fixtures[0])
    if problems:
        print('\n'.join('PROBLEM ' + p for p in problems), file=sys.stderr)


if __name__ == '__main__':
    main()
