"""#240's places in plans/ROADMAP.md (row 1.43), applied to the file as it is at release time; placeholders filled from argv.

    python -I roadmap_edits.py <ROADMAP.md> version=5.37.0 place=1.43 Q5=#1 Q6=#2 F16=#3 F17=#4 Q13=#5 F26=#6 F32=#7
"""
import sys

path = sys.argv[1]
values = dict(a.split('=', 1) for a in sys.argv[2:])


def fill(text):
    for key, value in values.items():
        text = text.replace('{{' + key + '}}', value)
    assert '{{' not in text, text
    return text


AMENDED = (' **Amended 2026-12-28:** #240 placed as {{place}} (stage 1, rule 1), green-lit in full by the owner on 2026-11-08 and again on '
           '2026-12-27, and shipped as {{version}}, `INGEST_STEP_TREE_PLAN.md`; nothing else moved.')
STAGE = ('| {{place}} | **Done: {{version}}, 2026-12-28; #240 closed, leftovers in Appendix C.** **#240** On a `kronikol ingest` lane a call made in '
         'a sub-step read its top-level step, and a grandchild was listed one level up. Nothing on an ingest lane decided which step a '
         'call was made in: the contract has no step identity and no link from a call to its step, so the report walked the drawn '
         'bars, which see the top level only, and the step tree kept one pointer. Now ingest builds each test\'s tree from `level` as '
         'a depth, gives every row an id and stamps each call before the replay with the step whose time window holds it, so the '
         'report reads an ingested scenario by identity, as it reads an in-process one; a call made while sibling steps ran at once '
         'reads the step they ran under. Plan: `plans/INGEST_STEP_TREE_PLAN.md`. |')
REGISTER = ('| `INGEST_STEP_TREE_PLAN` (2026-11-07) | DONE; green-lit in full 2026-11-08 and again 2026-12-27 by the owner, Q1 to Q17 as recommended | '
            '{{version}} | {{place}} | #240: one step tree per test from `level` as a depth, an id on every row and each call stamped from the '
            'tree\'s time windows before the replay; where the capture draws its own bars, and for the Cucumber lane, the tree\'s top '
            'level and the calls as published. |')
LEFT = ('| `INGEST_STEP_TREE_PLAN` | Filed: an exact link from a producer that knows, `id` and `parentId` on a step and `stepId` on a '
        'call (Q5, R2, {{Q5}}); the Cucumber lane\'s dropped `step` records (Q6, {{Q6}}); step records in the capture breaking a '
        'scenario\'s attribution (F16, {{F16}}); the run-wide mismatch banner (F17, {{F17}}); the digest\'s calls of a failing step\'s '
        'failing ancestors (Q13, {{Q13}}); the reference Playwright reporter\'s two `start` records per test, its attachment index that '
        'counts Background steps and its unfinished steps written as passed (F26, F28, F40, {{F26}}); and the Jest recipe, which writes no '
        '`end` for a skipped test (F32, {{F32}}). #147, a call sent after the last step ended, keeps its own release (Q15). A Background '
        'guessed from shared steps stays #222\'s R3, for v6 (F20). | The issues stay open for their own releases |')

lines = open(path, encoding='utf-8', newline='').read().split('\n')
assert not any('#240 placed as' in line for line in lines), 'already applied'
assert lines[2].startswith('**Written:**')
lines[2] = lines[2].rstrip() + fill(AMENDED)

before = f"| 1.{int(values['place'].split('.')[1]) - 1} |"
at = next(i for i, line in enumerate(lines) if line.startswith(before))
lines.insert(at + 1, fill(STAGE))

issues = [i for i, line in enumerate(lines) if '#232 → 1.41' in line]
assert len(issues) == 1
lines[issues[0]] = lines[issues[0]].rstrip() + fill(' · #240 → {{place}}')

plans = [i for i, line in enumerate(lines) if '`FAILED_CALLS` → 1.41 · ' in line]
assert len(plans) == 1
lines[plans[0]] = lines[plans[0]].replace('`FAILED_CALLS` → 1.41 · ', fill('`FAILED_CALLS` → 1.41 · `INGEST_STEP_TREE` → {{place}} · '))

b1 = next(i for i, line in enumerate(lines) if line.startswith('### B.1 Open or partly done'))
header = next(i for i in range(b1, len(lines)) if lines[i].startswith('|---|---|---|---|---|'))
lines.insert(header + 1, fill(REGISTER))

c = next(i for i, line in enumerate(lines) if line.startswith('| From | Left | Standing |'))
assert lines[c + 1].startswith('|---|---|---|')
lines.insert(c + 2, fill(LEFT))

open(path, 'w', encoding='utf-8', newline='').write('\n'.join(lines))
print('roadmap: five places written')
