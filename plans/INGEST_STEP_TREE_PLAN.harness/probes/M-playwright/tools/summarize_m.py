"""Probe M across its runs: one table per call and the counts, written to M-playwright/summary.txt.

    python -I -B summarize_m.py <M-playwright dir> <run>...

Reads each run's compare.txt (model_m.py) and extra.txt (extra_m.py). An answer is:
  exact     the true address;
  short     a proper ancestor of it (stops short, never names a wrong step);
  none      '-' where the call was made in a step;
  WRONG     anything else: a step that is not on the call's true path, or a step where the truth is '-'.
"""
import os
import re
import sys

sys.stdout.reconfigure(encoding='utf-8')
root, runs = sys.argv[1], sys.argv[2:]
ROW = re.compile(r'^  (\S+)\s+true (\S+)\s+\| 5\.31\.2 (\S+)\s*[=x] \| R1d\(a\) (\S+)\s*[=x] \| R1d\(b\) (\S+)\s*[=x] \|')
VAR = re.compile(r'^   (\S+)\s+true (\S+)\s+variant (\S+)\s*[=x] ')


def klass(got, want):
    if got == want:
        return 'exact'
    if want != '-' and got != '-' and want.startswith(got + '.'):
        return 'short'
    if got == '-' and want != '-':
        return 'none'
    return 'WRONG'


table, order, counts = {}, [], {}
for run in runs:
    test = None
    for line in open(os.path.join(root, run, 'compare.txt'), encoding='utf-8'):
        if line.startswith('== '):
            test = line[3:].split(' (testId')[0]
            continue
        m = ROW.match(line)
        if m:
            call, want, old, a, b = m.groups()
            key = (test, call)
            if key not in table:
                order.append(key)
                table[key] = {'true': want}
            table[key][run] = {'5.31.2': old, 'R1d(a)': a, 'R1d(b)': b}
    for line in open(os.path.join(root, run, 'extra.txt'), encoding='utf-8'):
        m = VAR.match(line)
        if m:
            call, want, got = m.groups()
            for key in order:
                if key[1] == call:
                    table[key][run]['variant'] = got.strip()
    for key in order:
        cell = table[key][run]
        for who, got in cell.items():
            c = counts.setdefault((run, who), {'exact': 0, 'short': 0, 'none': 0, 'WRONG': 0})
            c[klass(got, table[key]['true'])] += 1

out = ['# Probe M: every call, true address (Playwright\'s own tree) against published 5.31.2 and the model, per run',
       '# columns: run1 / run2 / run3-fast; a cell shows one answer when the three runs agree. Class: exact, short (an ancestor of',
       '# the true step), none, WRONG (a step off the true path). R1d(a) and R1d(b) are the model with assertions (a) and (b);',
       '# "variant" is NOT the plan\'s rule: R1d(b) with the tree built from file order (extra_m.py, part B).', '']
whos = ['5.31.2', 'R1d(a)', 'R1d(b)', 'variant']


def cell(key, who):
    vals = [table[key][r].get(who, '?') for r in runs]
    want = table[key]['true']
    if len(set(vals)) == 1:
        return f'{vals[0]} ({klass(vals[0], want)})'
    return ' / '.join(f'{v} ({klass(v, want)})' for v in vals)


test = None
for key in order:
    if key[0] != test:
        test = key[0]
        out.append(f'== {test}')
    out.append(f"  {key[1]:<28} true {table[key]['true']:<6} | " + ' | '.join(f'{w} {cell(key, w)}' for w in whos))
out.append('')
out.append('# counts per run: exact / short / none / WRONG')
for run in runs:
    out.append(f'- {run}: ' + '; '.join(f"{w} {counts[(run, w)]['exact']}/{counts[(run, w)]['short']}/{counts[(run, w)]['none']}/{counts[(run, w)]['WRONG']}" for w in whos))
with open(os.path.join(root, 'summary.txt'), 'w', encoding='utf-8', newline='') as f:
    f.write('\n'.join(out) + '\n')
print('\n'.join(out))
