"""R1f: R1e with round 3's trim (F29), round 4's corrections (F33 to F36, F42) and round 5's (F43, F44, F46 to F49).

    python -I -B r1f_rule.py <results folder>   # writes spec-r1f.txt, spec-r1f-probes.txt and spec-r1f-playwright.txt there

(i) An end up to 1 ms past the start of a later step at its level or above is that start (F29).
(j) A step of durationMs 0 holds a call of its instant only when the call was answered in it too, or never (F33): a step
    awaits its calls, so one answered later was made by the step around it.
(k) A nested step with no durationMs has no known end, so what a window of its own would hold reads the step above it
    (F34). It stays a row, and still closes the step before it. A negative durationMs is a step that never ended, which a
    test that timed out inside one leaves: it holds what follows, as before.
(l) A call written in whole milliseconds is compared with the steps' edges cut to whole milliseconds (F35).
(m) A level above 25 is read as 25 (F36), and a durationMs longer than any time span as a negative one: neither measures anything (F48).
(n) A step's parent is one of the steps above its level that began no later and, by its window as written, may have run when it began: up to 1 ms past
    that end (F43, F44, F46), and at any time where a step with no durationMs is followed by an untimed one. (Such a step ends with the next at its level
    or above, one of its own instant that is written after it included, unless steps are written as they end.) The file's order names it: the nearest
    before the step, or in a file that writes steps as they end the nearest after it (F42). A nearer one further up, or with no time, does not hide a
    deeper one that surely ran, nor a timed one a deeper one no surer than itself, but where the file has it begin after that one had ended. Where the
    nearest was over and what may have run is further up, it is the nearest all the same. With none on that side it is the last that may have run, or else that began. An untimed step's is the step before it in
    the file, or the nearest around that one above its level.
(o) An assertion in an instant that steps share goes by the file's order. In a file that writes assertions as they are made, it goes under the step that
    began then and is written before it, the nearest that is, and no step written after it holds it. In a file that writes steps as they end: after
    it, no step that began earlier being written after it too. Where that one ran beside another, as a call. Where the order says nothing it goes
    under the step around the one that ended, or at the top level under that one (F43, F47); where steps of several branches ended then, under the
    step around them all, or none. Where a step began then, the last that ended less than 1 ms before ended then.
    A step over within the instant it began in holds none but by the file's order.
    With no step running, or several at once, it goes under the last top-level step before it that had begun: none that was skipped, and none that is
    written after it where that one began in its instant, or is another branch's, or has no time though the assertion stands among the steps.
    In start order it stands after the steps of its instant written before it.
(p) A call after a step's end reads that step, an untimed step after it or not. After a Background step that an untimed step of the scenario's
    own follows it reads none (F47).
(q) What a file's order is, its tests vote on, a test's own votes first. A file more of whose top-level steps are written after one that began once they
    had ended than before it has them newest first, and is read sorted by time (F49).

Everything else is R1e's (r1e_rule.py), which this module patches in place.
"""
from __future__ import annotations

import inspect
import itertools
import os
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)  # python -I leaves the script's folder off sys.path
sys.dont_write_bytecode = True

import r1_rule as r1  # noqa: E402
import r1b_rule as r1b  # noqa: E402
import r1c_rule as r1c  # noqa: E402
import r1d_rule as r1d  # noqa: E402
import r1e_rule as r1e  # noqa: E402

MS = r1.TICKS_PER_MS
INF = r1.INF
DEEPEST = 25


def trim(end, later_starts):
    """(i): the first later start less than `end`, when `end` runs at most 1 ms past it."""
    for start in later_starts:
        if start >= end:
            break
        if end - start <= MS:
            return start
    return end


ORDERS = {}  # test id -> its votes, or the file's: above 0 (steps as they end, assertions as they are made), below 0 the other way
PARENTS = {}  # a step's index -> its parent's
OWN_ENDS = {}  # a timed step's index -> the end its own fields give it, or the next step at its level or above


def oldest_first(tests: list) -> None:
    """(q): numbers a newest-first file's records, test by test, as if they were written in the order of their times."""
    over = lambda r: r.ts + round(r.duration_ms * MS)
    newest = 0
    for recs in tests:
        tops = [r for r in recs if r.event == 'step' and r.ts is not None and r1e.eff(r) == 0 and r.duration_ms is not None and r.duration_ms >= 0]
        newest += sum((over(b) <= a.ts) - (over(a) <= b.ts) for a, b in zip(tops, tops[1:]))
    for recs in tests if newest > 0 else []:
        places, times, last = [r.index for r in recs], [], -INF
        for r in recs:
            last = last if r.ts is None else r.ts
            times.append(last)
        for place, i in zip(places, sorted(range(len(recs)), key=lambda i: (times[i], i))):
            recs[i].index = place


def votes(recs: list) -> tuple:
    """(q): one test's votes for (steps written as they end, assertions written as they are made)."""
    steps = [(r.index, r1e.eff(r), r.ts, INF if r.duration_ms is None or r.duration_ms < 0 or r.ts is None else r.ts + round(r.duration_ms * MS))
             for r in recs if r.event == 'step']
    timed = [s for s in steps if s[2] is not None]
    ending = made = 0
    for i, level, t, _ in timed:
        ran = [(j, up, start < t < end) for j, up, start, end in timed if up < level and start <= t <= end + MS]
        near = [(j > i, inside) for j, up, inside in ran if up == level - 1]
        if any(j > i for j, _, _ in ran) and not any(j < i and up < level for j, up, _, _ in steps):
            ending += 1
        elif any(j < i for j, _, _ in ran) and not any(j > i and up < level for j, up, _, _ in steps):
            ending -= 1
        elif len({side for side, _ in near}) == 1 and any(inside for _, inside in near):
            ending += 1 if near[0][0] else -1
    for a in recs:
        if a.event == 'assertion' and a.ts is not None:
            begun = {j: (start - start % MS if a.ts % MS == 0 else start) <= a.ts for j, _, start, _ in timed}
            before = [j for j in begun if j < a.index]
            if before:
                made += -1 if not begun[max(before)] else 1 if any(ok and j > a.index for j, ok in begun.items()) else 0
    return ending, made


def as_they_end(test_id) -> bool:
    return ORDERS[test_id][0] > 0


def in_place(test_id) -> bool:
    return ORDERS[test_id][0] <= 0 and ORDERS[test_id][1] > 0


def start_order(records: list) -> list:
    """Timed steps by (time, level, file order), an assertion after the steps of its instant written before it, an untimed record after the one before it, or
    for a step after the step before it and the untimed assertions between them."""
    in_file = sorted(records, key=lambda r: r.index)
    order = sorted((r for r in in_file if r.ts is not None and r.event == 'step'), key=lambda r: (r.ts, r1e.eff(r), r.index))
    for a in in_file:
        if a.ts is not None and a.event != 'step':
            at = max((i for i, r in enumerate(order) if r.ts < a.ts or (r.ts == a.ts and r.index < a.index)), default=-1)
            order.insert(at + 1, a)
    for i, r in enumerate(in_file):
        if r.ts is None:
            before = [x for x in in_file[:i] if x.event == 'step' or r.event != 'step']
            at = order.index(before[-1]) + 1 if before else 0
            while at < len(order) and order[at].event != 'step' and order[at].ts is None and order[at].index < r.index:
                at += 1
            order.insert(at, r)
    return order


def own_windows(recs_in_start_order: list) -> dict:
    """R1e's (start, end), and whether the end is known: a step with no durationMs that an untimed step follows at its level or above has none."""
    out = {}
    for i, (start, end, _) in r1e_own_windows(recs_in_start_order).items():
        at = next(k for k, x in enumerate(recs_in_start_order) if x.index == i)
        rec = recs_in_start_order[at]
        following = next((x for x in recs_in_start_order[at + 1:] if r1e.eff(x) <= r1e.eff(rec)), None)
        closed_at_once = not as_they_end(rec.test_id) and any(x.ts == rec.ts and x.index > rec.index and r1e.eff(x) <= r1e.eff(rec) for x in recs_in_start_order[:at])
        if closed_at_once and (rec.duration_ms is None or rec.duration_ms < 0):
            out[i] = (start, start, True)
        else:
            out[i] = (start, end, not (rec.duration_ms is None and following is not None and following.ts is None))
    return out


def parent_of(rec, placed: list, windows: dict):
    """(n)"""
    level, t = r1e.eff(rec), rec.ts
    if level == 0:
        return None
    sure = lambda s: s.ts is not None and windows[s.index][2] and windows[s.index][0] <= t < windows[s.index][1]
    may = lambda s: s.ts is not None and windows[s.index][0] <= t and (not windows[s.index][2] or t <= windows[s.index][1] + MS)
    # A step of the scenario's own can be in a Background step that may have run then, or that has no time; no Background step in one of the scenario's own.
    seen = [s for s in placed if (s.background if rec.background else not s.background or s.ts is None or t is None or may(s))]
    if t is None:
        by_index = {s.index: s for s in placed}
        at = max((s for s in seen if s.index < rec.index), key=lambda s: s.index, default=None)
        while at is not None and r1e.eff(at) >= level:
            at = by_index.get(PARENTS[at.index])
        return at
    above = [s for s in seen if r1e.eff(s) < level]
    side = [s for s in above if (s.index > rec.index) == as_they_end(rec.test_id)]
    side.sort(key=lambda s: abs(s.index - rec.index))
    if not side:
        return next((s for s in reversed(above) if may(s)), above[-1] if above else None)
    ran = next((s for s in side if s.ts is None or may(s)), None)
    if ran is None or r1e.eff(ran) < r1e.eff(side[0]):
        return side[0]
    for s in side:
        if ran.ts is None and r1e.eff(s) >= r1e.eff(ran) and sure(s):
            return s
        closed = s.ts is not None and ran.ts is not None and not as_they_end(rec.test_id) and windows[s.index][1] <= ran.ts
        if ran.ts is not None and r1e.eff(s) > r1e.eff(ran) and (sure(s) or (not sure(ran) and may(s) and not closed)):
            return s
    return ran


def build_rows(steps_in_order: list, background: bool) -> list:
    if any(rec.index not in PARENTS for rec in steps_in_order):
        return r1e.build_rows(steps_in_order, background)  # an earlier form of the rule, which the reports compare with: it loads its cases itself
    rows, roots = {}, []
    for rec in steps_in_order:
        raw = rec.level if rec.level is not None else 0
        row = rows[rec.index] = r1.Row(rec=rec, is_assertion=False, background=background, level=max(raw, 0), raw_level=raw)
        parent = rows.get(PARENTS.get(rec.index))
        if parent is not None:
            row.parent = parent
            parent.children.append(row)
        else:
            roots.append(row)
    return roots


def flag_background_children(tests: list) -> None:
    """Every test's order (q), then every step's parent (n), a step in a Background step being one too."""
    by_test = {}
    for r in tests:
        if r.event in ('step', 'assertion'):
            by_test.setdefault(r.test_id, []).append(r)
    ORDERS.clear()
    PARENTS.clear()
    OWN_ENDS.clear()
    oldest_first(list(by_test.values()))
    own = {test_id: votes(recs) for test_id, recs in by_test.items()}
    file = [sum(v[k] for v in own.values()) for k in (0, 1)]
    for test_id, recs in by_test.items():
        ORDERS[test_id] = tuple(own[test_id][k] or file[k] for k in (0, 1))
        order = [r for r in start_order(recs) if r.event == 'step']
        windows, placed = own_windows(order), []
        OWN_ENDS.update({i: end for i, (_, end, _) in windows.items()})
        for rec in order:
            parent = parent_of(rec, placed, windows)
            PARENTS[rec.index] = None if parent is None else parent.index
            if parent is not None:
                rec.background = parent.background
            placed.append(rec)


def untimed_row_after(m, row) -> bool:
    """(p): a Background row that an untimed step of the scenario's own follows."""
    first = next((o for o in m.own_roots if o.rec.event == 'step'), None)
    return bool(row.background) and first is not None and first.rec.ts is None


def compute_windows(steps_in_order: list) -> None:
    timed = [s for s in steps_in_order if s.rec.ts is not None]
    for i, s in enumerate(timed):
        s.start = s.rec.ts
        d = s.rec.duration_ms
        if d is not None and d > 0:
            end = trim(s.start + round(d * MS), (x.rec.ts for x in timed[i + 1:] if x.depth <= s.depth))
        elif d is not None and d == 0:
            end = s.start
        else:
            end = next((x.rec.ts for x in timed[i + 1:] if x.depth <= s.depth), INF)
        if s.parent is not None and s.parent.start is not None:
            end = min(end, s.parent.end)
        s.end = end
    for s in steps_in_order:
        if s.rec.ts is None:
            s.start, s.end = None, INF


def known_to_run(step):
    """(k): a nested step with no durationMs may have ended by then, so the step above it."""
    while step is not None and step.parent is not None and step.rec.duration_ms is None:
        step = step.parent
    return step


def fine(step, t, edge):
    """An edge of a step written more finely than in whole milliseconds, beside a time that is one."""
    return edge if step.start % MS == 0 or t % MS or edge == INF else edge - edge % MS


def whole(t, edge):
    """(l)"""
    return edge if t % MS or edge == INF else edge - edge % MS


def began_at(step, t) -> bool:
    return step.start is not None and fine(step, t, step.start) == t


def may_have_begun(step, assertion) -> bool:
    """(o): whether a step that began by an assertion's time can have begun before it was made."""
    if in_place(assertion.test_id):
        return step.rec.index < assertion.index or (ORDERS[assertion.test_id][0] == 0 and not began_at(step, assertion.ts))
    return step.parent is None or not began_at(step, assertion.ts)


def choose(t: int, steps: list, answered=None, assertion=None):
    """R1e's choose with (j), (k) and (l). `answered`: the pair's latest time when it has two, or a lone record's own end."""
    whole = t % MS == 0

    def cut(x):
        return x - x % MS if whole and x != INF else x

    def held_at(s):
        if s.start is None:
            return False
        start, end = cut(s.start), cut(s.end)
        if assertion is not None and (end <= start or not may_have_begun(s, assertion)):
            return False
        if s.rec.duration_ms == 0 or (start == end and s.start != s.end):
            return start == t and not (answered is not None and answered >= t + MS)
        return start <= t < end
    held = [s for s in steps if held_at(s)]
    if not held:
        return None, 'none-held'
    pairs = [(a, b) for a, b in itertools.combinations(held, 2) if r1d.siblings(a, b) and r1d.ran_at_once(a, b)]
    if pairs:
        depth = min(a.depth for a, _ in pairs)
        shared = next(a for a, _ in pairs if a.depth == depth).parent
        while shared is not None and getattr(shared, 'unreadable', False):
            shared = shared.parent
        return shared, ('overlap-parent' if shared is not None else 'overlap-top')
    readable = [s for s in held if not getattr(s, 'unreadable', False)]
    if not readable:
        return None, 'none-held'
    best = max(readable, key=lambda s: (s.start, s.depth, s.order))
    how = 'window-skipping' if len(readable) < len(held) and any(s.start > best.start for s in held) else 'window'
    known = known_to_run(best)
    return known, how if known is best else 'no-known-end'


def ancestors(step):
    """The steps around a step, the nearest first."""
    while step.parent is not None:
        step = step.parent
        yield step


def host_of(rec, steps):
    """(o): the step of an assertion, None where the last top-level step before it is all that is known."""
    t, test = rec.ts, rec.test_id
    timed = [s for s in steps if s.start is not None]
    began = [s for s in timed if began_at(s, t)]
    if as_they_end(test):
        earlier = any(s.parent is None and s.start < t and s.end >= t - MS and s.rec.index > rec.index for s in timed)
        begun = None if earlier else min((s for s in began if s.parent is None and s.rec.index > rec.index), key=lambda s: s.rec.index, default=None)
    else:
        named = lambda s: ORDERS[test][1] >= 0 if s.parent is None else in_place(test) and whole(t, s.end) > t
        begun = max((s for s in began if s.rec.index < rec.index and named(s)), key=lambda s: s.rec.index, default=None)
    if begun is not None and not getattr(begun, 'unreadable', False):
        if begun.end <= t or not any(o is not begun and o.parent is begun.parent and o.start <= t < o.end and may_have_begun(o, rec) for o in timed):
            return known_to_run(begun)
    if begun is None:
        end = lambda s: t if began_at(s, t) else fine(s, t, s.end)
        ended_then = lambda s: whole(t, OWN_ENDS[s.rec.index]) <= t if began_at(s, t) else s.start < t and (t - MS < end(s) if began else end(s) == t) and end(s) <= t
        over = [s for s in timed if ended_then(s) and may_have_begun(s, rec)]
        if over:
            last = max(end(s) for s in over)
            over = [s for s in over if end(s) == last]
            ended = [s for s in over if not any(s.parent is o for o in over)]
            for a in ancestors(ended[0]):
                if all(any(a is b for b in ancestors(s)) for s in ended):
                    return a
            ran_on = any(s.parent is None and s.start < t < fine(s, t, s.end) and not began_at(s, t) and may_have_begun(s, rec) for s in timed)
            return ended[0] if len(ended) == 1 and not ran_on else None
    return choose(t, steps, assertion=rec)[0]


def last_before(rec, before: list, steps_written: list):
    """(o): the last top-level step of the scenario's own before an assertion, of those in start order before it."""
    among = any(i < rec.index for i in steps_written)
    for row in reversed(before):
        r = row.rec
        never_ran = r.ts is None and (r.status or '').strip().lower() in ('skipped', 'skip', 'pending', 'todo', 'ignored', 'bypassed', 'skippedafterfailure')
        not_yet = r.index > rec.index and (among if r.ts is None else r.ts == rec.ts or (in_place(rec.test_id) and ORDERS[rec.test_id][0] < 0))
        if not never_ran and not not_yet:
            return row
    return None


def place_assertions(m, order: list, pos: dict, mode: str, steps: list) -> None:
    before, placements = [], []
    own_roots = {row.rec.index: row for row in m.own_roots}
    for rec in order:
        if rec.index in own_roots:
            before.append(own_roots[rec.index])
        elif rec.event == 'assertion':
            last = last_before(rec, before, [r.index for r in order if r.event == 'step'])
            placements.append((r1.Row(rec=rec, is_assertion=True, background=False, level=0, raw_level=0), (host_of(rec, steps) if rec.ts is not None else None) or last))
    for row, host in placements:
        if host is None:
            m.own_roots.append(row)
        else:
            row.parent = host
            host.children.append(row)
    m.own_roots.sort(key=lambda r: pos[r.rec.index])
    for row in r1.walk(m.bg_roots + m.own_roots):
        row.children.sort(key=lambda r: pos[r.rec.index])


def answered_at(members, stamps):
    if len(stamps) > 1:
        return max(stamps)
    ms = getattr(members[0], 'duration_ms', None)
    return members[0].ts + round(ms * MS) if ms and ms > 0 and members[0].ts is not None else None


def install():
    r1e.install()
    r1e.flag_background_children = flag_background_children
    r1b.start_order = start_order
    r1b.build_rows = build_rows
    r1c.untimed_row_after = untimed_row_after
    r1d.place_assertions = place_assertions
    r1d.answered_at = answered_at
    r1d.compute_windows = compute_windows
    r1d.choose = choose
    source = inspect.getsource(r1d_run_case)
    for old, new in (('choose(min(stamps), steps)', 'choose(min(stamps), steps, answered_at(members, stamps))'),
                     ('r1.bar_above(min(stamps), roots, r1.Choices())',
                      'r1.bar_above(min(stamps) + (r1.TICKS_PER_MS - 1 if min(stamps) % r1.TICKS_PER_MS == 0 else 0), roots, r1.Choices())')):
        assert source.count(old) == 1, old
        source = source.replace(old, new)
    exec(source, r1d.__dict__)
    run_case = r1d.__dict__['run_case']
    r1d.run_case = lambda folder, assertions='b': run_case(folder, assertions)
    load_any = r1d.load_any

    def load_capped(folder: str):
        tests, caps, rest = load_any(folder)
        for t in tests:
            if t.level is not None and t.level > DEEPEST:
                t.level = DEEPEST
            if t.duration_ms is not None and t.duration_ms * MS >= 2 ** 63:
                t.duration_ms = -1
        return tests, caps, rest
    r1d.load_any = load_capped


r1d_run_case = r1d.run_case  # R1d's own, before R1e wraps it
r1e_own_windows = r1e.own_windows


def main():
    install()
    out = sys.argv[1]
    import run_all as ra
    fixtures, problems = r1d.fixture_report(ra.parse_pins(open(ra.TESTS_CS, encoding='utf-8').read()))
    for name, text in (('spec-r1f.txt', fixtures), ('spec-r1f-probes.txt', r1d.probe_report()), ('spec-r1f-playwright.txt', r1e.playwright_report())):
        with open(os.path.join(out, name), 'w', encoding='utf-8', newline='') as f:
            f.write('\n'.join(t.replace('R1d', 'R1f').replace('R1e', 'R1f') for t in text) + '\n')
    print(fixtures[0].replace('R1d', 'R1f'))
    if problems:
        print('\n'.join('PROBLEM ' + p for p in problems), file=sys.stderr)


if __name__ == '__main__':
    main()
