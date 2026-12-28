"""One lane's random worlds: does the new library do what section 4 of SETUP_BOUNDARY_PLAN.md says, written out again here from the plan, and what changed
since the old one?

usage: python -I compare.py <adapter|fetcher|drawing|ingest> <old.jsonl> <new.jsonl>

Three questions of every world. Is the box the one the rule gives? Does it hold an act the lane has seen? Has anything but the box moved: a call's phase, the
order of what was logged, or a line of the diagram outside the partition's own two?
"""
import collections
import json
import math
import sys

lane = sys.argv[1]
old, new = ([json.loads(line) for line in open(path, encoding='utf-8') if line[0] == '{'] for path in sys.argv[2:4])
SETUP, ACTION, UNSURE = 'Setup', 'Action', 'unsure'


def held(world):
    """The calls inside the Setup boxes, over all the diagram's parts; None where no part has a box."""
    boxes = [box for box in world['Boxes'] if box is not None]
    return [x for box in boxes for x in box if x not in ('bar', '<')] if boxes else None


def adapter(world):
    """The framework's first act: a When, or a Then with a Setup before it. A hook's step attributes are setup, and one that acts inside a step with no word stops a When
    with no Setup before it."""
    calls, acts, labelled, stack, at = [], set(), set(), [], None
    phase, frames, acted, inside, drawn = None, False, False, False, False
    for token in world['Story']:
        if token[0] == 'c':
            calls.append(token)
            acts |= {token for _, _, act in stack if act == 'step'}
            labelled |= {token for _, _, act in stack if act == 'attribute'}
        elif token in ('>', ']'):
            stack.pop()
        elif token[0] in '[<':
            frame, word = token[0] == '[', token[1:]
            says = ({'GIVEN': SETUP, 'WHEN': ACTION, 'THEN': ACTION, 'AND': phase, 'BUT': phase}.get(word.upper()) if frame
                    else {'Given': SETUP, 'But': SETUP, 'When': ACTION, 'Then': ACTION}.get(word))
            decides, under = bool(says) and not any(said for _, said, _ in stack), any(is_frame for is_frame, _, _ in stack)
            stack.append((frame, says, 'step' if decides and says == ACTION and frame else 'attribute' if decides and says == ACTION and under else None))
            if not decides or (frames and not frame):
                continue
            if frame and not frames:
                frames, acted, drawn = True, False, False
            if says == ACTION and not acted and not drawn and (frame or word != 'Then' if phase == SETUP else frame and word.upper() == 'WHEN' and not inside):
                at, drawn = len(calls), True
            if says == ACTION:
                acted, inside = True, inside or (not frame and under)
            phase = says
    world['Labelled'] = labelled
    if any(token[0] == '!' for token in world['Story']):
        return UNSURE, set()
    return (calls[:at] or None if at is not None else None), acts


def fetcher(world):
    """One client's first act after a setup call of its own, unless an act was seen before that. A step attribute's When after a Given, unless one was seen since a setup call."""
    calls, acts, early, setup, past, at = [], set(), set(), set(), set(), None
    phase, passed, stale, attribute_acted, client_drew, explicit = None, False, False, False, False, False
    for token in world['Story']:
        if token == '!action':
            if not explicit and not client_drew:
                at, acts = len(calls), None
            explicit, passed, phase = True, True, ACTION
        elif token[0] == '<':
            says = SETUP if token[1:] == 'Given' else ACTION
            if says == ACTION and phase == SETUP and token[1:] == 'When' and not passed and not attribute_acted:
                at, passed = len(calls), True
            attribute_acted, phase = attribute_acted or says == ACTION, says
        elif token != '>':
            over, rest = token.split(':')
            word, name = rest.split('=')
            if over != 'none' and word != '-' and over not in past:
                if word in ('GIVEN', 'AND', 'BUT'):
                    setup.add(over)
                elif over in setup:
                    past.add(over)
                    if not passed and not stale:
                        at, client_drew = len(calls), True
                    passed = True
                elif word in ('WHEN', 'THEN') and setup:
                    passed = True
                elif word == 'WHEN':
                    stale = True
            if over != 'none' and word in ('WHEN', 'THEN') and setup and acts is not None:
                acts.add(name)
            if over != 'none' and word == 'WHEN' and not setup:
                early.add(name)
            calls.append(name)
    world['Early'] = early
    return (calls[:at] or None if at is not None else None), acts or set()


def ingest(world):
    """The first act by the steps after a Given. Else the first by the calls' phases after a call phased Setup, or the Given after an act that no call was captured of."""
    cut, mode = world['Story'].index('/'), world['Story'][-1]
    phase, first, setup, late = None, None, False, None
    for token in world['Story'][:cut]:
        word, at = token.split('@')
        if word[0] == '*':
            continue
        phase = {'Given': SETUP, 'When': ACTION, 'Then': ACTION}.get(word, phase)
        if phase == ACTION and first is None:
            first = float(at)
        elif phase == SETUP and first is None:
            setup = True
        elif phase == SETUP and late is None:
            late = float(at)

    def began(time, step=first):
        # A call written in whole milliseconds says no more than its millisecond.
        return step is not None and time is not None and (math.floor(step) if time == math.floor(time) else step) <= time

    logged = dict(entry.split(':') for entry in world['Order'] if ':' in entry)
    calls = [(name, float(rest.split(':')[0]) if rest.split(':')[0] else None) for name, rest in (token.split('@') for token in world['Story'][cut + 1:-1])]
    calls = sorted(calls, key=lambda call: -math.inf if call[1] is None else call[1])
    # Where a Given began in the millisecond the act did, a call written then can be either's.
    shared = [math.floor(float(token.split('@')[1])) for token in world['Story'][:cut] if token[:5] == 'Given']
    acts = {name for name, time in calls if (logged[name] == ACTION and not (setup and first is not None))
            or (began(time) and logged[name] != SETUP and not (math.floor(time) == math.floor(first) and math.floor(first) in shared))}
    box = None
    if first is not None and setup:
        box = [name for name, time in calls if not began(time)]
    else:
        before, seen, ended = [], False, late is not None
        for name, time in calls:
            if began(time, late):
                break
            if logged[name] == ACTION or (logged[name] != SETUP and began(time)):
                ended = True
                break
            seen, before = seen or logged[name] == SETUP, before + [name]
        box = before if seen and ended else None
    return (box or None) if mode.startswith('whole') else UNSURE, acts


def drawing(world):
    """The box holds what is drawn before the boundary, and a call and its answer are drawn or left out together, by the phase the call was made in."""
    story = world['Story']
    marker, box, drawn, was, marked, left = story.index('!action') if '!action' in story else -1, [], [], [], {}, {}
    for i, token in enumerate(story):
        name, *marks = token.split('-')
        now = 'setup' if i < marker else 'action'
        if name[0] == 'c':
            marked[name[1:]], left[name[1:]] = marks, now in marks
            if now not in marks:
                drawn.append(name)
                was.append(name)
                if i < marker:
                    box.append(name)
        elif name[0] == 'a':
            if not left[name[1:]]:
                drawn.append(name)
            # Until R1 each half went by its own mark, and by the phase it was logged in.
            if now not in marked[name[1:]] or 'once' in marked[name[1:]]:
                was.append(name)
    world['Expected'], world['Moved'] = ['<' if name[0] == 'a' else name for name in drawn], drawn != was
    return box or None, set()


rule = globals()[lane]
wrong, kinds, examples = collections.Counter(), collections.Counter(), {}


def note(counter, kind, a, b):
    counter[kind] += 1
    examples.setdefault(kind, []).append(f"{' '.join(b['Story'])}\n             before {held(a)}  now {held(b)}")


for a, b in zip(old, new, strict=True):
    assert a['Story'] == b['Story'], 'the two runs are of different worlds'
    (box, acts), before, now = rule(b), held(a), held(b)
    if box != UNSURE and now != box:
        note(wrong, f'the box is not the rule\'s, which gives {"none" if box is None else "one"}', a, b)
    if now and acts & set(now):
        note(wrong, 'the box holds an act the lane has seen', a, b)
    if [] in b['Boxes']:
        note(wrong, 'an empty box', a, b)
    if [x for x in a['Order'] if x[0] != '|'] != [x for x in b['Order'] if x[0] != '|']:
        note(wrong, "a call's phase or the order of the log moved", a, b)
    if b.get('Expected', b['Arrows']) != b['Arrows']:
        note(wrong, 'an arrow without its answer, or an answer without its call', a, b)
    if not b.get('Moved') and a['Rest'] != b['Rest']:
        note(wrong, 'a line outside the partition moved', a, b)
    if before is None and now and b.get('Labelled', set()) & set(now):
        note(wrong, 'a new box holds the act of a step attribute inside a step with no word', a, b)

    # What changed since the old library.
    if b.get('Moved'):
        note(kinds, 'an answer whose call is left out goes, or one whose call is drawn comes', a, b)
    if a['Boxes'] == b['Boxes']:
        kinds['the same box, or none in both'] += 1
    elif lane == 'drawing':
        with_calls = [[[x for x in box if x[0] == 'c'] for box in world['Boxes'] if box and any(x[0] == 'c' for x in box)] for world in (a, b)]
        note(kinds, 'a box with no call in it goes, or an answer left alone in one' if with_calls[0] == with_calls[1] else 'other', a, b)
    elif before is None:
        note(kinds, 'gains a box', a, b)
    elif now is None:
        note(kinds, 'loses a box that held an act' if acts & set(before) else 'loses a box that held a When no setup call came before' if b.get('Early', set()) & set(before)
             else 'loses a box that held no act the lane has seen', a, b)
    else:
        note(kinds, 'its box ends sooner' if len(now) < len(before) else 'its box ends later' if len(now) > len(before) else 'other', a, b)

judged = sum(1 for world in new if rule(world)[0] != UNSURE)
print(f'\n{lane}: {len(new)} worlds, {sum(1 for w in new if held(w))} with a call in a box ({sum(1 for w in old if held(w))} before), {judged} judged by the rule')
for kind, count in kinds.most_common():
    print(f'  {count:>5}  {kind}')
print(f'  {sum(wrong.values()):>5}  WRONG' if wrong else '      0  wrong')
for counter, most in ((wrong, 4), (kinds, 2)):
    for kind, count in counter.most_common():
        for example in examples.get(kind, [])[:most]:
            print(f'    {"WRONG " + str(count) + " " if counter is wrong else ""}{kind}, for one:\n         {example}')
sys.exit(1 if wrong else 0)
