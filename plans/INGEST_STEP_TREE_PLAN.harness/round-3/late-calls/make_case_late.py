"""Builds one case folder of the late-call probe from a run, in the shape run_cases.py reads.

    python -I -B make_case_late.py <run dir> <case dir>

Adapted from probe M's tools/make_case.py (C:/Code/Kronikol-240/plans/INGEST_STEP_TREE_PLAN.harness/probes/M-playwright/
tools/make_case.py). What is the same: tests.ndjson is the reference reporter's tests.jsonl byte for byte;
interactions.ndjson is the tap's capture followed by the reporter's ui.ndjson byte for byte (as the reference's report
service reads every *.ndjson/*.jsonl under .logs/taps); a row's address is numbered as a report that read the tree right
numbers rows (Playwright's child order; hook and fixture subtrees left out). What is new:

- Three URL shapes instead of one. /t/<test>/<path>/<label> (an awaited request-fixture call, pw:api `GET "/t/..."`),
  /page/<test>/<path>/<label> (the page, awaited by its pw:api `Navigate to "/page/..."`), /late/<test>/<cause>/<label>
  (a call the page's script sends and no step awaits). For an awaited call the true address is the nearest enclosing
  test.step of its pw:api step. For a late call it is the CAUSE: the nearest enclosing test.step of the action that set
  it off (`Fill` for a search, `Click` for a poll, `Navigate to` for a beacon), and the URL's declared cause is checked
  against it.
- For every call, the step RUNNING when its request reached the tap: the deepest test.step (outside hooks and fixtures)
  whose window [startTime, startTime + duration) holds the tap's Request timestamp; else 'gap'. Also at the time the page
  says it sent it (request-heads.ndjson's sentAt), for a late call.
- expected.json's `calls` holds, per label, the true address as its first token (what run_cases.py compares stepPath
  with), followed by words for a reader: e.g. "1 (cause; reached the tap in 2)".
- calls.json: every call of the run with all of the above, for compare_late.py.
"""
import json
import os
import re
import sys
from datetime import datetime

run_dir, case_dir = sys.argv[1], sys.argv[2]
os.makedirs(case_dir, exist_ok=True)
LATE_ROOT = os.path.normpath(os.path.join(run_dir, '..', '..'))


def rb(p):
    with open(p, 'rb') as f:
        return f.read()


def wb(p, data):
    with open(p, 'wb') as f:
        f.write(data)


def opt(p):
    return rb(p) if os.path.exists(p) else b''


def ms(iso):
    return datetime.fromisoformat(iso.replace('Z', '+00:00')).timestamp() * 1000.0


wb(os.path.join(case_dir, 'tests.ndjson'), rb(os.path.join(run_dir, 'tests.jsonl')))
wb(os.path.join(case_dir, 'interactions.ndjson'), rb(os.path.join(run_dir, 'tap-interactions.ndjson')) + opt(os.path.join(run_dir, 'ui.ndjson')))
for name in ('ui.ndjson', 'pw-tree.jsonl', 'otlp-posts.ndjson', 'run-info.json', 'request-heads.ndjson', 'browsers-before.txt',
             'browsers-after.txt'):
    wb(os.path.join(case_dir, name), opt(os.path.join(run_dir, name)))
out = rb(os.path.join(run_dir, 'playwright-output.txt')).decode('utf-8')
for form in (LATE_ROOT, LATE_ROOT.replace('\\', '/')):
    out = out.replace(form, '<late>')
wb(os.path.join(case_dir, 'playwright-output.txt'), out.encode('utf-8'))

REQ = re.compile(r'^[A-Z]+ "(?:https?://[^/]+)?/t/([^/]+)/([^/]+)/([^/"]+)"$')
NAV = re.compile(r'^Navigate to "(?:https?://[^/]+)?/page/([^/]+)/([^/]+)/([^/"#]+)(?:#[^"]*)?"$')
ACTION_OF_KIND = {'search': 'Fill ', 'poll': 'Click ', 'beacon': 'Navigate to '}


def truth(test):
    """Rows (pre-order, addressed), the awaited calls' and actions' addresses, and every step window."""
    roots, awaited, actions, windows = [], {}, [], []

    def visit(steps, parent, in_hook):
        for s in steps:
            cat = s['category']
            hook = in_hook or cat in ('hook', 'fixture')
            row = None
            if not hook and cat == 'test.step':
                row = {'text': s['title'], 'children': [], 'start': ms(s['startTime']), 'duration': s['duration']}
                (parent['children'] if parent is not None else roots).append(row)
                windows.append(row)
            if cat == 'pw:api':
                m = REQ.match(s['title']) or NAV.match(s['title'])
                if m:
                    awaited[m.group(3)] = {'row': None if hook else parent, 'declared': m.group(2), 'hook': hook,
                                           'via': 'request' if s['title'][0] != 'N' else 'goto'}
                for kind, verb in ACTION_OF_KIND.items():
                    if s['title'].startswith(verb) and not hook:
                        actions.append({'kind': kind, 'row': parent, 'title': s['title'], 'start': ms(s['startTime']),
                                        'end': ms(s['startTime']) + s['duration']})
            visit(s['steps'], row if row is not None else parent, hook)

    visit(test['steps'], None, False)
    rows = []

    def number(items, prefix):
        for i, r in enumerate(items):
            r['address'] = f'{prefix}{i}'
            rows.append(r)
            number(r['children'], r['address'] + '.')

    number(roots, '')
    return roots, rows, awaited, actions


def address(row):
    return row['address'] if row is not None else '-'


def running_at(rows, roots, t):
    """The deepest step whose window [start, start + duration) holds t, with margins; else the gap, with the last
    top-level step that started before t (what a window rule reads where no window holds a call)."""
    held = [r for r in rows if r['start'] <= t < r['start'] + r['duration']]
    if held:
        r = max(held, key=lambda x: x['address'].count('.'))
        return {'step': r['address'], 'text': r['text'], 'afterStartMs': round(t - r['start'], 1),
                'beforeEndMs': round(r['start'] + r['duration'] - t, 1)}
    before = [r for r in roots if r['start'] <= t]
    last = max(before, key=lambda x: x['start']) if before else None
    ended = [r for r in rows if r['start'] + r['duration'] <= t]
    last_end = max((r['start'] + r['duration'] for r in ended), default=None)
    return {'step': 'gap', 'lastTopLevelBefore': address(last),
            'afterLastEndMs': round(t - last_end, 1) if last_end is not None else None,
            'where': 'before any step' if last is None else (
                'after the last step' if all(r['start'] <= t for r in roots) else 'between steps')}


requests = {}
for line in rb(os.path.join(run_dir, 'tap-interactions.ndjson')).decode('utf-8').splitlines():
    r = json.loads(line)
    if r['type'] == 'Request':
        requests[r['requestResponseId']] = r
sent = {}
for line in opt(os.path.join(run_dir, 'request-heads.ndjson')).decode('utf-8').splitlines():
    h = json.loads(line)
    sent[h['requestResponseId']] = h

trees = {}
for line in rb(os.path.join(run_dir, 'pw-tree.jsonl')).decode('utf-8').splitlines():
    t = json.loads(line)
    if 'title' in t:
        trees[t['kronikolTestId']] = t

expected, calls, problems = {}, [], []
by_test = {}
for test_id, t in trees.items():
    roots, rows, awaited, actions = truth(t)
    by_test[test_id] = (t, roots, rows, awaited, actions)
    expected[t['title']] = {'testId': test_id, 'calls': {}, 'tree': [f"{r['address']} {r['text']}" for r in rows]}

for rid, r in requests.items():
    path = r['uri'].split('/', 3)[3]
    parts = path.split('/')
    if parts[0] not in ('t', 'page', 'late') or len(parts) != 4:
        problems.append(f"unexpected call {r['uri']}")
        continue
    shape, test_short, declared, label = parts
    entry = by_test.get(r['testId'])
    if entry is None:
        problems.append(f"{label}: testId {r['testId']!r} is no test's")
        continue
    t, roots, rows, awaited, actions = entry
    at = ms(r['timestamp'])
    running = running_at(rows, roots, at)
    rec = {'test': t['title'], 'testShort': test_short, 'testId': r['testId'], 'label': label, 'shape': shape,
           'method': r['method'], 'callerName': r['callerName'], 'reachedTap': r['timestamp'], 'running': running}
    h = sent.get(rid)
    if h and h.get('sentAt'):
        rec['sentAt'] = h['sentAt']
        rec['sentToReachedMs'] = round(at - ms(h['sentAt']), 1)
        rec['runningAtSend'] = running_at(rows, roots, ms(h['sentAt']))
    if shape in ('t', 'page'):
        a = awaited.get(label)
        if a is None:
            problems.append(f"{t['title']}: {label} has no pw:api step in Playwright's tree")
            continue
        rec['kind'] = 'awaited-' + a['via']
        rec['true'] = address(a['row'])
        want_declared = '-' if declared in ('none', 'hook') else declared
        if want_declared != rec['true']:
            problems.append(f"{t['title']}: {label} declares {declared} but Playwright's tree puts it at {rec['true']}")
        note = f"{rec['true']} (awaited; reached the tap in {running['step']})"
    else:
        kind = label.split('-')[1]
        rec['kind'] = 'late-' + kind
        acts = [x for x in actions if x['kind'] == kind]
        if len(acts) != 1:
            problems.append(f"{t['title']}: {label}: {len(acts)} actions of kind {kind} in Playwright's tree")
            continue
        act = acts[0]
        rec['true'] = address(act['row'])
        rec['cause'] = {'action': act['title'], 'actionStart': round(act['start']), 'actionEnd': round(act['end']),
                        'reachedAfterActionEndMs': round(at - act['end'], 1)}
        if declared != rec['true']:
            problems.append(f"{t['title']}: {label} declares cause {declared} but its action is in {rec['true']}")
        note = f"{rec['true']} (cause; reached the tap in {running['step']})"
    expected[t['title']]['calls'][label] = note
    calls.append(rec)

calls.sort(key=lambda c: c['reachedTap'])
wb(os.path.join(case_dir, 'expected.json'), (json.dumps(expected, indent=1, ensure_ascii=False) + '\n').encode('utf-8'))
wb(os.path.join(case_dir, 'calls.json'), (json.dumps(calls, indent=1, ensure_ascii=False) + '\n').encode('utf-8'))
check = ["# Each call's URL-declared path (awaited: the step it is made in; late: its cause) against Playwright's own tree",
         '# (make_case_late.py).',
         f'# {len(calls)} calls ({sum(1 for c in calls if c["shape"] == "late")} late); differences: {len(problems)}'] + problems
wb(os.path.join(case_dir, 'expected-check.txt'), ('\n'.join(check) + '\n').encode('utf-8'))
print('\n'.join(check))
