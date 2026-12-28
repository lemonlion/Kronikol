"""R1, an executable spec of the proposed ingest step rule (#240), over one StepWalk case.

R1, per test (testId), from fields the wire already has:

1. Tree from `level` as a depth. Step records sorted by timestamp, untimed first, ties in file order (as today,
   FeatureSynthesizer.cs:98 and :430, both stable sorts). A stack: for a step of level L (absent = 0, negative read as 0),
   pop while the stack top's level >= L; if L > 0 and the stack is not empty the step is a child of the top, else a root.
   Push it. Background rows (`background: true`) are their own list, built by the same rule, addressed b0, b1, ...
   (FeatureSynthesizer.cs:134-137, 193; Query/ReportIndex.cs:269-276).
2. Ids: every row, step or assertion, root or child, gets an id in start order.
3. Windows: a timed step opens at its timestamp and ends at the earliest of timestamp + durationMs (when > 0), the start
   of the next step in start order whose depth is the same or shallower, and its parent's end. Untimed steps have none.
   Inclusive at both ends.
4. A call: a request is judged by its own timestamp, a response reads its request's step. Among the test's steps whose
   window holds t, the deepest; on a tie the latest-started. If none holds t, the last top-level step that started at or
   before t (the bar above it); if none, no step (`-`). An untimed call keeps today's pinned answer (UNTIMED).
5. Assertions: (a) as today, under the last top-level step (a root when none came before); (b) under the deepest step
   whose window holds the assertion's timestamp, else as (a).
6. Addresses as the report gives them: 0, 1, ...; 0.0, 0.1, 0.0.0; b0, b1. The report's Background guess
   (BackgroundStepsDetector.cs) runs on the top-level rows as today and moves a shared prefix to b0, b1, ...

Where the rule as written leaves a choice, `Choices` names it. The defaults are the reading taken for the main answer;
run_all.py flips each one and reports every case whose answer changes, which is where the rule needs one more decision.

Reads only the fixture files. Nothing here builds or runs Kronikol.
"""
from __future__ import annotations

import glob
import json
import os
import re
from dataclasses import dataclass, field, replace
from typing import Optional

TICKS_PER_MS = 10_000  # .NET DateTimeOffset resolution: 100 ns
INF = float('inf')


# ─── Reading the wire ───────────

_ISO = re.compile(r'^(\d{4})-(\d{2})-(\d{2})[T ](\d{2}):(\d{2}):(\d{2})(?:[.,](\d+))?(Z|[+-]\d{2}:?\d{2})?$')


def parse_ts(text: Optional[str]) -> Optional[int]:
    """An ISO-8601 instant as integer ticks (100 ns) since 0001-01-01 UTC, exact to the 7th fractional digit."""
    if not text:
        return None
    m = _ISO.match(text.strip())
    if not m:
        raise ValueError(f'unreadable timestamp {text!r}')
    y, mo, d, h, mi, s, frac, zone = m.groups()
    import datetime as _dt
    days = (_dt.date(int(y), int(mo), int(d)) - _dt.date(1, 1, 1)).days
    ticks = ((days * 24 + int(h)) * 60 + int(mi)) * 60 + int(s)
    ticks *= 10_000_000
    if frac:
        ticks += int((frac + '0000000')[:7])
    if zone and zone != 'Z':
        sign = 1 if zone[0] == '+' else -1
        hh, mm = int(zone[1:3]), int(zone[-2:])
        ticks -= sign * (hh * 60 + mm) * 60 * 10_000_000
    return ticks


KNOWN_EVENTS = ('start', 'step', 'assertion', 'attachment', 'end')


@dataclass
class TestRec:
    """One tests-file line, as TestRunRecord reads it."""
    index: int
    raw: dict
    event: str
    test_id: str
    ts: Optional[int]
    level: Optional[int]
    background: bool
    text: Optional[str]
    keyword: Optional[str]
    duration_ms: Optional[float]
    status: Optional[str]
    attempt: Optional[int]
    feature: Optional[str]
    rule: Optional[str]


@dataclass
class CapRec:
    """One capture line: a call half, or a marker / kind: step record (which R1 does not read)."""
    index: int
    raw: dict
    test_id: str
    ts: Optional[int]
    kind: Optional[str]
    type: str
    uri: str
    rr_id: Optional[str]

    @property
    def is_call(self) -> bool:
        return (self.kind or '').lower() not in ('marker', 'step')

    @property
    def is_response(self) -> bool:
        return (self.type or '').lower() == 'response'

    @property
    def last_segment(self) -> str:
        return self.uri[self.uri.rfind('/') + 1:]


def load_case(folder: str):
    tests = []
    with open(os.path.join(folder, 'tests.ndjson'), encoding='utf-8') as f:
        for i, line in enumerate(l for l in f if l.strip()):
            r = json.loads(line)
            ev = (r.get('event') or '').strip().lower()
            lvl = r.get('level')
            tests.append(TestRec(
                index=i, raw=r, event=ev, test_id=r.get('testId') or '', ts=parse_ts(r.get('timestamp')),
                level=None if lvl is None else int(lvl), background=r.get('background') is True,
                text=r.get('text'), keyword=r.get('keyword'), duration_ms=r.get('durationMs'), status=r.get('status'),
                attempt=r.get('attempt'), feature=r.get('feature'), rule=r.get('rule')))
    caps = []
    for path in sorted(glob.glob(os.path.join(folder, 'captures', '*'))):
        with open(path, encoding='utf-8') as f:
            for line in (l for l in f if l.strip()):
                r = json.loads(line)
                caps.append(CapRec(
                    index=len(caps), raw=r, test_id=r.get('testId') or '', ts=parse_ts(r.get('timestamp')),
                    kind=r.get('kind'), type=r.get('type') or '', uri=r.get('uri') or '', rr_id=r.get('requestResponseId') or None))
    flags_file = os.path.join(folder, 'flags.txt')
    flags = open(flags_file, encoding='utf-8').read().split() if os.path.exists(flags_file) else []
    return tests, caps, flags


# ─── Attempts (TestAttempts.cs, as today) ───────────

def split_attempts(tests: list[TestRec]):
    """Returns (records of earlier attempts, {testId: start ticks of the last attempt when there were several})."""
    MIN = -1
    by_test: dict[str, list[TestRec]] = {}
    for r in tests:
        if not r.test_id.strip() or r.event not in KNOWN_EVENTS:
            continue
        by_test.setdefault(r.test_id, []).append(r)
    earlier: set[int] = set()
    last_start: dict[str, Optional[int]] = {}
    for test_id, recs in by_test.items():
        starts = sorted((r for r in recs if r.event == 'start'), key=lambda r: (r.ts if r.ts is not None else MIN, r.index))
        if not starts:
            continue
        numbers = [s.attempt if s.attempt is not None else i + 1 for i, s in enumerate(starts)]
        if len(starts) == 1:
            continue
        last_start[test_id] = starts[-1].ts

        def attempt_of(r: TestRec) -> int:
            for i, s in enumerate(starts):
                if s is r:
                    return i
            if r.attempt is not None and r.attempt in numbers:
                return numbers.index(r.attempt)
            found = 0
            if r.ts is not None:
                for i, s in enumerate(starts):
                    if s.ts is not None and s.ts <= r.ts:
                        found = i
                return found
            for i, s in enumerate(starts):
                if s.index < r.index:
                    found = i
            return found

        for r in recs:
            if attempt_of(r) != len(starts) - 1:
                earlier.add(r.index)
    return earlier, last_start


# ─── Rows ───────────

@dataclass(eq=False)
class Row:
    rec: TestRec
    is_assertion: bool
    background: bool
    level: int                 # level as R1 reads it (negative read as 0 unless Choices.negative_as_zero is off)
    raw_level: int
    parent: Optional['Row'] = None
    children: list = field(default_factory=list)
    order: int = 0             # place in start order
    row_id: int = 0            # R1 rule 2
    start: Optional[int] = None
    end: float = INF           # window end, ticks (INF: no end)
    address: str = ''

    @property
    def depth(self) -> int:
        d, p = 0, self.parent
        while p is not None:
            d, p = d + 1, p.parent
        return d

    @property
    def keyword(self):
        return None if self.is_assertion else self.rec.keyword

    @property
    def text(self) -> str:
        """ScenarioStep.Text as FeatureSynthesizer builds it (BuildStep / BuildAssertionStep)."""
        if self.is_assertion:
            failed = (self.rec.status or '').lower() in ('failed', 'fail')
            return ('✗ ' if failed else '✓ ') + (self.rec.text if self.rec.text is not None else 'assertion')
        return self.rec.text if self.rec.text is not None else '(step)'

    @property
    def label(self) -> str:
        t = self.text.replace('\n', ' ')
        return t if len(t) <= 24 else t[:23] + '…'


@dataclass(frozen=True)
class Choices:
    """Readings of R1 where the rule as written leaves a choice. The defaults give the main answer."""
    negative_as_zero: bool = True       # rule 1: a negative level read as 0
    window_depth: str = 'tree'          # rule 3 'same or shallower': 'tree' depth in the built tree, or the record's 'level'
    bar_above: str = 'any-root'         # rule 4 fallback: 'any-root' (every timed root, Background and orphan roots too) or 'bar' (level-0 own rows, the ones that draw a bar today)
    background_windows: bool = True     # rule 3: Background rows have windows, ending at the next row of any list
    tie_later: bool = True              # rule 4 tie on equal start: the later in start order wins
    assertions: str = 'a'               # rule 5: 'a' as today, 'b' under the deepest open step


def _sort_key(r: TestRec):
    # FeatureSynthesizer.cs:98 and :430: OrderBy(Timestamp ?? MinValue), stable, so untimed first and ties in file order.
    return (r.ts if r.ts is not None else -1, r.index)


def build_rows(records: list[TestRec], background: bool, ch: Choices) -> list[Row]:
    """R1 rule 1 for steps; assertions are placed later (place_assertions), once windows exist. Returns roots."""
    roots: list[Row] = []
    stack: list[Row] = []
    for r in sorted((r for r in records if r.event == 'step'), key=_sort_key):
        raw = r.level if r.level is not None else 0
        lvl = max(raw, 0) if ch.negative_as_zero else raw
        row = Row(rec=r, is_assertion=False, background=background, level=lvl, raw_level=raw)
        while stack and stack[-1].level >= lvl:
            stack.pop()
        if lvl > 0 and stack:
            row.parent = stack[-1]
            stack[-1].children.append(row)
        else:
            roots.append(row)
        stack.append(row)
    return roots


def walk(rows):
    for row in rows:
        yield row
        yield from walk(row.children)


def compute_windows(steps_in_start_order: list[Row], ch: Choices) -> None:
    """R1 rule 3. `steps_in_start_order` holds every step row of the test that can have a window."""
    def depth_of(row: Row) -> int:
        return row.depth if ch.window_depth == 'tree' else row.level

    timed = [s for s in steps_in_start_order if s.rec.ts is not None]
    for i, s in enumerate(timed):
        s.start = s.rec.ts
        end = INF
        if s.rec.duration_ms is not None and s.rec.duration_ms > 0:
            end = min(end, s.start + round(s.rec.duration_ms * TICKS_PER_MS))
        for later in timed[i + 1:]:
            if depth_of(later) <= depth_of(s):
                end = min(end, later.rec.ts)
                break
        if s.parent is not None and s.parent.start is not None:
            end = min(end, s.parent.end)
        s.end = end
    for s in steps_in_start_order:
        if s.rec.ts is None:
            s.start, s.end = None, INF


def holding(t: int, steps: list[Row]) -> list[Row]:
    return [s for s in steps if s.start is not None and s.start <= t <= s.end]


def pick(cands: list[Row], ch: Choices) -> Optional[Row]:
    """Deepest; on a tie the latest-started; on equal starts, start order decides (Choices.tie_later)."""
    if not cands:
        return None
    best_depth = max(c.depth for c in cands)
    deepest = [c for c in cands if c.depth == best_depth]
    latest = max(c.start for c in deepest)
    tied = sorted((c for c in deepest if c.start == latest), key=lambda c: c.order)
    return tied[-1] if ch.tie_later else tied[0]


def bar_above(t: int, roots: list[Row], ch: Choices) -> Optional[Row]:
    """R1 rule 4's fallback: the last top-level step that started at or before t."""
    pool = [r for r in roots if not r.is_assertion and r.rec.ts is not None and r.rec.ts <= t]
    if ch.bar_above == 'bar':
        # TestRunRecord.IsDiagramMarker: a timed level-0 step not marked background (a row the Background guess lifts
        # still drew its bar, as the guess runs after the bars are drawn).
        pool = [r for r in pool if not r.rec.background and r.raw_level == 0]
    if not pool:
        return None
    latest = max(r.rec.ts for r in pool)
    tied = sorted((r for r in pool if r.rec.ts == latest), key=lambda r: r.order)
    return tied[-1] if ch.tie_later else tied[0]


def place_assertions(test: 'TestModel', ch: Choices) -> None:
    """R1 rule 5, after the step tree and its windows exist. Children stay in start order."""
    asserts = sorted((r for r in test.records if r.event == 'assertion'), key=_sort_key)
    if not asserts:
        return
    # Today's rule (FeatureSynthesizer.cs:430-452) walks the merged list in start order: an assertion goes under the
    # last top-level step before it, or is a root when none came before.
    merged = sorted([(r, None) for r in asserts] + [(row.rec, row) for row in test.own_roots], key=lambda x: _sort_key(x[0]))
    current_top = None
    placements = []
    for rec, row in merged:
        if row is not None:
            current_top = row
            continue
        arow = Row(rec=rec, is_assertion=True, background=False, level=0, raw_level=0)
        host = current_top
        if ch.assertions == 'b' and rec.ts is not None:
            # Every step with a window, a Background row's too: the rule names no list. run_all.py reports any case
            # where an assertion would land under a Background row.
            deepest = pick(holding(rec.ts, test.all_steps()), ch)
            if deepest is not None:
                host = deepest
        placements.append((arow, host))
    for arow, host in placements:
        if host is None:
            test.own_roots.append(arow)
        else:
            arow.parent = host
            host.children.append(arow)
    # Keep every list in start order (an assertion slots in among the rows by its timestamp).
    test.own_roots.sort(key=lambda r: _sort_key(r.rec))
    for row in walk(test.own_roots):
        row.children.sort(key=lambda r: _sort_key(r.rec))


@dataclass
class TestModel:
    test_id: str
    records: list[TestRec]          # this test's step and assertion records, last attempt only
    feature: str
    rule: Optional[str]
    own_roots: list[Row] = field(default_factory=list)
    bg_roots: list[Row] = field(default_factory=list)
    explicit_background: bool = False

    def all_rows(self) -> list[Row]:
        return list(walk(self.bg_roots)) + list(walk(self.own_roots))

    def all_steps(self) -> list[Row]:
        return [r for r in self.all_rows() if not r.is_assertion]

    def address_list(self) -> list[str]:
        """Every row's address, depth first, as `kronikol query steps` lists them (ReportIndex.AllSteps)."""
        return [r.address for r in walk(self.bg_roots)] + [r.address for r in walk(self.own_roots)]


def assign_addresses(test: TestModel) -> None:
    def name(rows, prefix):
        for i, row in enumerate(rows):
            row.address = f'{prefix}{i}'
            name_children(row)

    def name_children(row):
        for i, child in enumerate(row.children):
            child.address = f'{row.address}.{i}'
            name_children(child)

    name(test.bg_roots, 'b')
    name(test.own_roots, '')


def detect_background(tests: list[TestModel]) -> None:
    """FeatureSynthesizer.DetectBackgroundSteps + BackgroundStepsDetector.DetectAndExtract, on the top-level rows."""
    if any(t.bg_roots for t in tests):
        return
    if not any((r.keyword or '').strip() for t in tests for r in t.own_roots):
        return
    if len(tests) < 2:
        return
    groups: dict = {}
    for t in tests:
        groups.setdefault(t.rule, []).append(t)
    for group in groups.values():
        members = [t for t in group if t.own_roots]
        if len(members) < 2:
            continue
        if any(m.own_roots[0].keyword in ('And', 'When') for m in members):
            continue
        n = min(len(m.own_roots) for m in members)
        prefix = 0
        for i in range(n):
            ref = members[0].own_roots[i]
            if all(m.own_roots[i].keyword == ref.keyword and m.own_roots[i].text == ref.text for m in members):
                prefix += 1
            else:
                break
        if prefix == 0:
            continue
        if any(len(m.own_roots) > prefix and m.own_roots[prefix].keyword in ('Given', 'When') for m in members):
            continue
        for m in members:
            m.bg_roots, m.own_roots = m.own_roots[:prefix], m.own_roots[prefix:]
            for r in m.bg_roots:
                r.background = True


# ─── Today's tree (FeatureSynthesizer.BuildStepTree, :421-461), for the row comparison only ───────────

def today_addresses(records: list[TestRec]) -> list[str]:
    """Row addresses as 5.31.2 lists them (no Background guess applied): level > 0 and assertions under the last root."""
    roots: list[list] = []   # [rec, children]
    current = None
    for r in sorted((r for r in records if r.event in ('step', 'assertion')), key=_sort_key):
        is_a = r.event == 'assertion'
        nested = is_a or (r.level or 0) > 0
        if nested and current is not None:
            current[1].append(r)
        else:
            node = [r, []]
            roots.append(node)
            if not is_a:
                current = node
    out = []
    for i, (_, kids) in enumerate(roots):
        out.append(str(i))
        out.extend(f'{i}.{j}' for j in range(len(kids)))
    return out


# ─── A case ───────────

@dataclass
class CallAnswer:
    rec: CapRec
    step: Optional[str]          # R1's address, or None for no step
    how: str                     # 'window', 'bar-above', 'none', 'response', 'untimed'
    row: Optional[Row] = None
    call_key: int = -1           # the request's record index, shared by its response


@dataclass
class CaseResult:
    scenarios: list              # [(address 's0', TestModel, [CallAnswer, ...])]
    notes: list
    calls_by_test: dict


def scenario_order(tests: list[TestRec], earlier: set[int], calls: list[CapRec]) -> list[str]:
    """FeatureSynthesizer.Build's order: test ids as first seen in timestamp order (earlier attempts skipped), then logs."""
    order: list[str] = []
    for r in sorted(tests, key=_sort_key):
        if not r.test_id.strip() or r.event not in KNOWN_EVENTS or r.index in earlier:
            continue
        if r.test_id not in order:
            order.append(r.test_id)
    for c in calls:
        if c.test_id.strip() and c.test_id not in order:
            order.append(c.test_id)
    return order


def listing_order(caps: list[CapRec]) -> list[CapRec]:
    """IngestPipeline.ByTimestamp: stable, untimed first."""
    return sorted(caps, key=lambda c: (c.ts if c.ts is not None else -1, c.index))


def run_case(folder: str, ch: Choices = Choices()) -> CaseResult:
    tests, caps, flags = load_case(folder)
    earlier, last_start = split_attempts(tests)
    notes: list[str] = []

    # Calls: IngestPipeline.DropEarlierAttempts (a pair judged at its earliest timestamp), markers and kind: step left out.
    pair_start: dict[str, int] = {}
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
    calls = [c for c in listing_order(kept) if c.is_call]

    order = scenario_order(tests, earlier, calls)
    models: dict[str, TestModel] = {}
    for tid in order:
        recs = [r for r in tests if r.test_id == tid and r.index not in earlier]
        feature = next((r.feature for r in reversed(sorted(recs, key=_sort_key)) if (r.feature or '').strip()), None) or 'Ingested'
        rule = next((r.rule for r in recs if r.event == 'start' and r.rule), None)
        m = TestModel(test_id=tid, records=[r for r in recs if r.event in ('step', 'assertion')], feature=feature, rule=rule)
        bg = [r for r in m.records if r.event == 'step' and r.background]
        own = [r for r in m.records if r.event == 'step' and not r.background]
        m.explicit_background = bool(bg)
        m.bg_roots = build_rows(bg, True, ch)
        m.own_roots = build_rows(own, False, ch)
        models[tid] = m

    # Start order over both lists, then windows (Background rows first in the list only when they started first).
    for m in models.values():
        steps = sorted(m.all_steps(), key=lambda r: _sort_key(r.rec))
        for i, s in enumerate(steps):
            s.order = i
        windowed = steps if ch.background_windows else [s for s in steps if not s.background]
        compute_windows(windowed, ch)
        if not ch.background_windows:
            for s in steps:
                if s.background:
                    s.start, s.end = None, INF
        place_assertions(m, ch)
        # Rule 2: one id per row, in start order (the order the rows were sorted into, steps and assertions merged).
        everything = sorted(m.all_rows(), key=lambda r: _sort_key(r.rec))
        for i, r in enumerate(everything):
            r.row_id = i

    # The report's Background guess, per feature, on the top-level rows (rows lifted keep their windows).
    features: dict[str, list[TestModel]] = {}
    for tid in order:
        features.setdefault(models[tid].feature, []).append(models[tid])
    for group in features.values():
        detect_background(group)
    for m in models.values():
        assign_addresses(m)

    # Calls. A scenario's ordinal is its place in the report: features in the order first seen, each one's scenarios in
    # order (FeatureSynthesizer.Build's featureOrder; Query/ReportScanner.cs:445 numbers them as written).
    scenarios = []
    calls_by_test: dict[str, list[CallAnswer]] = {}
    report_order = [m.test_id for group in features.values() for m in group]
    for n, tid in enumerate(report_order):
        m = models[tid]
        steps = m.all_steps()
        roots = m.bg_roots + m.own_roots
        answers: list[CallAnswer] = []
        last_request: dict[str, CallAnswer] = {}
        for c in (c for c in calls if c.test_id == tid):
            # A half with no id pairs by its URI with the last request before it (H3 has no ids and no times).
            pair = c.rr_id or ('uri', c.uri)
            if c.is_response and pair in last_request:
                # Rule 4: a response reads its request's step; where an id repeats, the last request before it
                # (StepWalkTests pins this as today's reading, H1/F4).
                req = last_request.pop(pair) if not c.rr_id else last_request[pair]
                answers.append(CallAnswer(c, req.step, req.how if req.how == 'untimed' else 'response', req.row, req.call_key))
                continue
            if c.is_response and c.ts is not None:
                notes.append(f'{tid}: a response to {c.last_segment} with no request before it is judged by its own time')
            if c.ts is None:
                ans = CallAnswer(c, None, 'untimed', None, c.index)
            else:
                hit = pick(holding(c.ts, steps), ch)
                if hit is not None:
                    ans = CallAnswer(c, hit.address, 'window', hit, c.index)
                else:
                    above = bar_above(c.ts, roots, ch)
                    ans = CallAnswer(c, above.address if above else None, 'bar-above' if above else 'none', above, c.index)
            if not c.is_response:
                last_request[pair] = ans
            answers.append(ans)
        calls_by_test[tid] = answers
        scenarios.append((f's{n}', m, answers))
    return CaseResult(scenarios=scenarios, notes=notes, calls_by_test=calls_by_test)


def reads_line(address: str, answers: list, step_of=None) -> str:
    """StepWalkTests.Reads: each call once for each step it reads, `-` for none, in listing order."""
    seen, parts = set(), []
    for a in answers:
        step = step_of(a) if step_of else a.step
        key = (a.rec.uri, step)
        if key in seen:
            continue
        seen.add(key)
        parts.append(f'/{a.rec.last_segment}={step if step is not None else "-"}')
    return f'{address} {" ".join(parts)}'.rstrip()


def describe_tree(m: TestModel) -> str:
    """One line: each row's address, label, level and window in ms past the test's first row."""
    rows = m.all_rows()
    base = min((r.rec.ts for r in rows if r.rec.ts is not None), default=0)

    def ms(t):
        if t is None:
            return '-'
        if t == INF:
            return 'inf'
        v = (t - base) / TICKS_PER_MS
        return f'{v:g}'

    parts = []
    for r in list(walk(m.bg_roots)) + list(walk(m.own_roots)):
        win = f'[{ms(r.start)},{ms(r.end)}]' if (r.start is not None and not r.is_assertion) else ('untimed' if not r.is_assertion else '@' + ms(r.rec.ts))
        lvl = '' if r.is_assertion else f' L{r.raw_level}'
        parts.append(f'{r.address} #{r.row_id} {r.label!r}{lvl} {win}')
    return ' | '.join(parts)
