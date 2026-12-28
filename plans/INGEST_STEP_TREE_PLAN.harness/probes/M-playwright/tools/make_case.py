"""Builds one case folder of probe M from a pw-probe run, in the shape run_cases.py and r1d_rule.load_any read.

    python -I -B make_case.py <pw-probe run dir> <case dir>

Writes into <case dir>:
- tests.ndjson: the reference reporter's tests.jsonl, byte for byte (the fixture's records and the reporter's, as written).
- interactions.ndjson: the tap's capture followed by the reporter's ui.ndjson, byte for byte (ui.ndjson is empty when no
  pw:api action matched an action verb; it is also copied on its own).
- pw-tree.jsonl: Playwright's raw step tree per test (dump-reporter.ts), byte for byte.
- playwright-output.txt (the list reporter's output, the scratch path replaced by <pw-probe>), otlp-posts.ndjson,
  run-info.json.
- expected.json: per test, keyed by title, {testId, calls: {label: true address}, tree: [...]}, computed from Playwright's
  own tree, NOT from the URL: a call's step is the nearest enclosing test.step of its pw:api step, numbered as a report
  that read the tree right numbers rows (steps and assertion rows in Playwright's child order, which is start order;
  hook and fixture subtrees left out, as the reporter leaves them out; a call there, or before any step, is '-').
  The path each call's URL declares is checked against it, and any difference is written to expected-check.txt.
"""
import json
import os
import re
import sys

run_dir, case_dir = sys.argv[1], sys.argv[2]
os.makedirs(case_dir, exist_ok=True)
PW_PROBE = os.path.normpath(os.path.join(run_dir, '..', '..'))


def rb(p):
    with open(p, 'rb') as f:
        return f.read()


def wb(p, data):
    with open(p, 'wb') as f:
        f.write(data)


def opt(p):
    return rb(p) if os.path.exists(p) else b''


wb(os.path.join(case_dir, 'tests.ndjson'), rb(os.path.join(run_dir, 'tests.jsonl')))
wb(os.path.join(case_dir, 'interactions.ndjson'), rb(os.path.join(run_dir, 'tap-interactions.ndjson')) + opt(os.path.join(run_dir, 'ui.ndjson')))
wb(os.path.join(case_dir, 'ui.ndjson'), opt(os.path.join(run_dir, 'ui.ndjson')))
for name in ('pw-tree.jsonl', 'otlp-posts.ndjson', 'run-info.json'):
    wb(os.path.join(case_dir, name), rb(os.path.join(run_dir, name)))
out = rb(os.path.join(run_dir, 'playwright-output.txt')).decode('utf-8')
for form in (PW_PROBE, PW_PROBE.replace('\\', '/')):
    out = out.replace(form, '<pw-probe>')
wb(os.path.join(case_dir, 'playwright-output.txt'), out.encode('utf-8'))

CALL = re.compile(r'^[A-Z]+ "(?:https?://[^/]+)?/t/([^/]+)/([^/]+)/([^/"]+)"$')


def truth(test):
    """(rows in pre-order [(address, kind, text)], {label: {'address', 'declared', 'hook'}})"""
    roots, calls = [], {}

    def visit(steps, parent, in_hook):
        for s in steps:
            cat = s['category']
            hook = in_hook or cat in ('hook', 'fixture')
            if cat == 'pw:api':
                m = CALL.match(s['title'])
                if m:
                    calls[m.group(3)] = {'row': None if hook else parent, 'declared': m.group(2), 'hook': hook}
            row = None
            if not hook and cat in ('test.step', 'expect'):
                row = {'kind': 'step' if cat == 'test.step' else 'assertion', 'text': s['title'], 'failed': bool(s.get('error')),
                       'children': []}
                (parent['children'] if parent is not None else roots).append(row)
            visit(s['steps'], row if row is not None and row['kind'] == 'step' else parent, hook)

    visit(test['steps'], None, False)
    rows = []

    def number(items, prefix):
        for i, r in enumerate(items):
            r['address'] = f'{prefix}{i}'
            if r['kind'] == 'step':
                rows.append(f"{r['address']} {r['text']}")
            else:
                rows.append(f"{r['address']} [{'x' if r['failed'] else 'ok'}] {r['text']}")
            number(r['children'], r['address'] + '.')

    number(roots, '')
    out = {}
    for label, c in calls.items():
        out[label] = {'address': c['row']['address'] if c['row'] is not None else '-', 'declared': c['declared'], 'hook': c['hook']}
    return rows, out


expected, problems = {}, []
for line in rb(os.path.join(run_dir, 'pw-tree.jsonl')).decode('utf-8').splitlines():
    t = json.loads(line)
    if 'title' not in t:
        continue
    rows, calls = truth(t)
    for label, c in calls.items():
        declared = '-' if c['declared'] in ('none', 'hook', 'hook.0') else c['declared']
        if declared != c['address']:
            problems.append(f"{t['title']}: {label} declares {c['declared']} but Playwright's tree puts it at {c['address']}")
    expected[t['title']] = {'testId': t['kronikolTestId'], 'calls': {k: v['address'] for k, v in calls.items()}, 'tree': rows}

wb(os.path.join(case_dir, 'expected.json'), (json.dumps(expected, indent=1, ensure_ascii=False) + '\n').encode('utf-8'))
check = ['# Each call\'s URL-declared path against the address Playwright\'s own tree gives it (make_case.py).',
         f'# {sum(len(v["calls"]) for v in expected.values())} calls; differences: {len(problems)}'] + problems
wb(os.path.join(case_dir, 'expected-check.txt'), ('\n'.join(check) + '\n').encode('utf-8'))
print('\n'.join(check))
