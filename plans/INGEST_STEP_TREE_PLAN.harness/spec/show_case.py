"""Prints one StepWalk case compactly: tests records, then capture records, times as ms past the first start.

Usage: python -I show_case.py <StepWalk dir> <case> [<case> ...]
A survey helper for reading fixtures by eye; r1_rule.py does not use it.
"""
import glob
import json
import os
import sys
from datetime import datetime


def ms(ts, base):
    if not ts:
        return None
    t = datetime.fromisoformat(ts.replace('Z', '+00:00'))
    return round((t - base).total_seconds() * 1000, 4)


def main():
    root = sys.argv[1]
    for case in sys.argv[2:]:
        folder = os.path.join(root, case)
        tests = [json.loads(l) for l in open(os.path.join(folder, 'tests.ndjson'), encoding='utf-8') if l.strip()]
        caps = []
        for f in sorted(glob.glob(os.path.join(folder, 'captures', '*'))):
            caps += [json.loads(l) for l in open(f, encoding='utf-8') if l.strip()]
        stamps = [t['timestamp'] for t in tests if t.get('timestamp')]
        base = min(datetime.fromisoformat(s.replace('Z', '+00:00')) for s in stamps) if stamps else datetime.fromisoformat('2026-11-03T10:00:00+00:00')
        print('=== ' + case)
        for t in tests:
            text = (t.get('text') or '')
            text = text.replace('\n', '\n')[:40]
            extra = []
            for k in ('level', 'background', 'attempt', 'status', 'durationMs', 'keyword'):
                if k in t:
                    extra.append(f'{k}={t[k]}')
            print(f"  T {t['testId']:>4} {t['event']:9s} @{ms(t.get('timestamp'), base)} {text!r} {' '.join(extra)}")
        for r in caps:
            kind = r.get('kind') or ''
            if kind == 'marker':
                label = (r.get('plantUml') or '').replace('\n', '\n')
                label = label[label.find('>', label.find('#black')) + 1:][:50] if '#black' in label else label[:50]
                desc = f"marker:{r.get('markerKind')}{' END' if r.get('markerEnd') else ''} {label!r}"
            elif kind == 'step':
                desc = f"kind:step {r.get('keyword')!r} {(r.get('text') or '')[:40]!r}"
            else:
                desc = f"{(r.get('type') or '')[:4]} {r.get('uri', '').rsplit('/', 1)[-1]} id={str(r.get('requestResponseId'))[:12]}"
            print(f"  C {str(r.get('testId')):>4} @{ms(r.get('timestamp'), base)} {desc}")


if __name__ == '__main__':
    main()
