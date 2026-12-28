"""Per scenario: what the report draws inside its Setup partition and what it draws after it.

usage: python -I read_partitions.py [--arrows] <TestRunReport.json> [...]
Reads the PlantUML source each scenario's diagrams carry, so it reports what a reader of the report sees.
"""
import json, re, sys

ARROW = re.compile(r'^\s*(\w+)\s+-[^>]*>\s*(\w+)\s*:\s*(.*)$')
BAR = re.compile(r'^\s*[hr]?note across[^:]*:\s*(.*)$', re.I)

def scenarios(node, feature=None):
    if isinstance(node, dict):
        if 'steps' in node and ('id' in node or 'stableId' in node) and ('displayName' in node or 'name' in node):
            yield feature, node
            return
        name = node.get('displayName') or node.get('name') or feature
        for key, value in node.items():
            if key != 'steps':
                yield from scenarios(value, name if key in ('scenarios', 'rules') else feature)
    elif isinstance(node, list):
        for item in node:
            yield from scenarios(item, feature)

def sources(report, scenario):
    for diagram in scenario.get('diagrams') or []:
        text = diagram if isinstance(diagram, str) else next((v for v in diagram.values() if isinstance(v, str) and '@startuml' in v), None)
        if text:
            yield text

def label(text):
    text = re.sub(r'\[\[#[^ ]* ?|\]\]|<[^>]+>', '', text)
    return re.sub(r'\s+', ' ', text.replace('\\n', ' ')).strip()[:46]

def read(text):
    inside, before, box, after = False, [], [], []
    seen = False
    for line in text.replace('\r', '').split('\n'):
        if re.match(r'^\s*partition\b.*Setup', line):
            inside = seen = True
            continue
        # `end` alone: a note's JSON body has lines holding only a brace, and a note ends with `end note`.
        if inside and re.match(r'^\s*end\s*$', line):
            inside = False
            continue
        arrow = ARROW.match(line)
        if arrow:
            (box if inside else after if seen else before).append(f'{arrow[1]}>{arrow[2]} {label(arrow[3])}')
    return seen, before, box, after

paths = [a for a in sys.argv[1:] if a != '--arrows']
for path in paths:
    report = json.load(open(path, encoding='utf-8-sig'))
    rows = []
    for feature, scenario in scenarios(report.get('features') or report):
        seen, before, box, after = False, [], [], []
        for text in sources(report, scenario):
            s, b, x, a = read(text)
            seen |= s; before += b; box += x; after += a
        rows.append((str(feature)[-1:], scenario.get('displayName') or scenario.get('name'), seen, before, box, after))
    drawn = sum(r[2] for r in rows)
    print(f'{drawn} of {len(rows)} scenarios have a Setup partition')
    for feature, name, seen, before, box, after in sorted(rows):
        print(f"{feature} {name[:62]:<62} {'SETUP BOX' if seen else '-':<9} in the box: {len(box)}  outside: {len(before) + len(after)}")
        if '--arrows' in sys.argv:
            for tag, items in (('  |', box), ('   ', before + after)):
                for item in items:
                    print(f'      {tag} {item}')
