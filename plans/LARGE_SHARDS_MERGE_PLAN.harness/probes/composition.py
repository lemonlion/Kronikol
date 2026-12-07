"""Composition of a decoded Kronikol data file (compact JSON): bytes by key, measured on the file's own byte spans,
and how much of each scenario's diagram source is a copy of its calls' bodies.

Usage: python -I composition.py <report.json> [<report.json> ...] > composition.txt
Prints numbers only, plus a few short boilerplate lines (PlantUML directives) to name what a line class is.
"""
import json
import re
import sys
from collections import Counter, defaultdict

DEC = json.JSONDecoder()
WS = ' \t\n\r'


def skip_ws(s, i):
    while i < len(s) and s[i] in WS:
        i += 1
    return i


def members(s, i):
    """Members of the object at s[i] == '{': [(key, value_start, value_end, member_start)], end."""
    assert s[i] == '{', s[i:i + 20]
    out = []
    i = skip_ws(s, i + 1)
    if s[i] == '}':
        return out, i + 1
    while True:
        mstart = i
        key, i = DEC.raw_decode(s, i)
        i = skip_ws(s, i)
        assert s[i] == ':'
        i = skip_ws(s, i + 1)
        vstart = i
        _, i = DEC.raw_decode(s, i)
        out.append((key, vstart, i, mstart))
        i = skip_ws(s, i)
        if s[i] == ',':
            i = skip_ws(s, i + 1)
            continue
        assert s[i] == '}'
        return out, i + 1


def items(s, i):
    """Items of the array at s[i] == '[': [(start, end)], end."""
    assert s[i] == '['
    out = []
    i = skip_ws(s, i + 1)
    if s[i] == ']':
        return out, i + 1
    while True:
        start = i
        _, i = DEC.raw_decode(s, i)
        out.append((start, i))
        i = skip_ws(s, i)
        if s[i] == ',':
            i = skip_ws(s, i + 1)
            continue
        assert s[i] == ']'
        return out, i + 1


def nbytes(s, a, b):
    return len(s[a:b].encode('utf-8'))


def pct(x, total):
    return f"{100.0 * x / total:5.1f}%" if total else "  n/a"


def table(title, counter, total, out, counts=None):
    out.append(f"  {title}")
    for k, v in sorted(counter.items(), key=lambda kv: -kv[1]):
        c = f"  n={counts[k]:,}" if counts else ""
        out.append(f"    {k:32s} {v:>14,} B  {pct(v, total)}{c}")


# ---------------------------------------------------------------- body coverage of diagram source

CODEPOINT = re.compile(r'<U\+([0-9A-Fa-f]{4,6})>')
K = 32


def normalise(text):
    """Significant characters with their positions in text: code points decoded, whitespace, ZWSP and creole tildes dropped."""
    chars, pos = [], []
    i, n = 0, len(text)
    while i < n:
        c = text[i]
        if c == '<':
            m = CODEPOINT.match(text, i)
            if m:
                ch = chr(int(m.group(1), 16))
                if not (ch.isspace() or ch == '​' or ch == '~'):
                    chars.append(ch)
                    pos.append(i)
                i = m.end()
                continue
        if not (c.isspace() or c == '​' or c == '~'):
            chars.append(c)
            pos.append(i)
        i += 1
    return ''.join(chars), pos


def drop_nulls(v):
    if isinstance(v, dict):
        return {k: drop_nulls(x) for k, x in v.items() if x is not None}
    if isinstance(v, list):
        return [drop_nulls(x) for x in v]
    return v


def body_forms(content):
    """The body as captured, and when it is JSON, re-serialised with and without its nulls (a note drops them)."""
    forms = [content]
    t = content.lstrip()
    if t.startswith('{') or t.startswith('['):
        try:
            v = json.loads(content)
            forms.append(json.dumps(v, ensure_ascii=False, separators=(',', ':')))
            forms.append(json.dumps(drop_nulls(v), ensure_ascii=False, separators=(',', ':')))
        except Exception:
            pass
    return forms


LINE_CLASSES = [
    ('directive (@start/@end, !pragma, skinparam, autonumber, hide)', re.compile(r'^\s*(@start|@end|!|skinparam|autonumber|hide |show |title |scale )')),
    ('style block (<style> ... </style>)', None),  # decided by state
    ('participant declaration', re.compile(r'^\s*(participant|actor|database|queue|entity|boundary|control|collections)\b')),
    ('note open/close', re.compile(r'^\s*(note|hnote|rnote)\b.*$|^\s*end ?note\s*$')),
    ('arrow (message line)', re.compile(r'->|-\[#|<-')),
    ('group/box/separator/delay', re.compile(r'^\s*(group|end|alt|else|loop|opt|box|par|critical|==|\.\.\.|\|\|\||ref |activate|deactivate|destroy|create|return)\b|^\s*(==|\.\.\.|\|\|)')),
    ('note header line ([key=value], key line)', re.compile(r'^\s*(<color:[^>]*>|<size:[^>]*>|<font[^>]*>)?\s*\[[^\]]*=')),
]


def classify(line, in_style):
    if in_style:
        return 'style block (<style> ... </style>)'
    for name, rx in LINE_CLASSES:
        if rx is not None and rx.search(line):
            return name
    return 'other (note text not matched to a body, labels, blank)'


def coverage(scenario_contents, diagrams, agg, examples):
    """Marks the characters of each diagram source that are part of a run of K significant characters found in one of
    the scenario's bodies (>= 200 chars), and spreads the uncovered rest over line classes."""
    grams = set()
    per_body = []
    for c in scenario_contents:
        bg = set()
        for f in body_forms(c):
            n, _ = normalise(f)
            for p in range(0, len(n) - K + 1):
                bg.add(n[p:p + K])
        grams |= bg
        per_body.append(bg)
    found_grams = set()
    for d in diagrams:
        n, pos = normalise(d)
        cov = bytearray(len(n))
        if grams:
            for p in range(0, len(n) - K + 1):
                g = n[p:p + K]
                if g in grams:
                    found_grams.add(g)
                    cov[p:p + K] = b'\x01' * K
        # covered spans in the original text: from a run's first significant char to its last, whitespace inside included
        covered = bytearray(len(d))
        p = 0
        while p < len(n):
            if cov[p]:
                q = p
                while q + 1 < len(n) and cov[q + 1]:
                    q += 1
                a, b = pos[p], pos[q] + 1
                covered[a:b] = b'\x01' * (b - a)
                p = q + 1
            else:
                p += 1
        # tally per line, in UTF-8 bytes and in JSON-escaped bytes (what the data file stores)
        in_style = False
        start = 0
        for line in d.split('\n'):
            end = start + len(line)
            stripped = line.strip()
            if stripped.startswith('<style>'):
                in_style = True
            cls = classify(line, in_style)
            seg_cov = ''.join(ch for k, ch in enumerate(line) if covered[start + k])
            seg_unc = ''.join(ch for k, ch in enumerate(line) if not covered[start + k])
            nl = '\n' if end < len(d) else ''
            if len(seg_cov) >= len(seg_unc):
                seg_cov += nl
            else:
                seg_unc += nl
            agg['covered_utf8'] += len(seg_cov.encode('utf-8'))
            agg['covered_json'] += len(json.dumps(seg_cov, ensure_ascii=False)) - 2
            agg['uncovered_utf8'] += len(seg_unc.encode('utf-8'))
            agg['uncovered_json'] += len(json.dumps(seg_unc, ensure_ascii=False)) - 2
            if seg_unc.strip():
                agg['class_utf8'][cls] += len(seg_unc.encode('utf-8'))
                agg['class_json'][cls] += len(json.dumps(seg_unc, ensure_ascii=False)) - 2
                agg['class_lines'][cls] += 1
                if cls.startswith('directive') or cls.startswith('style'):
                    if len(examples[cls]) < 2 and stripped and stripped not in examples[cls]:
                        examples[cls].append(stripped[:50])
            elif seg_unc:
                agg['class_utf8']['whitespace/newlines outside bodies'] += len(seg_unc.encode('utf-8'))
                agg['class_json']['whitespace/newlines outside bodies'] += len(json.dumps(seg_unc, ensure_ascii=False)) - 2
            if stripped.startswith('</style>'):
                in_style = False
            start = end + 1
    for bg in per_body:
        share = len(bg & found_grams) / len(bg) if bg else 0.0
        if share >= 0.9:
            agg['bodies_ge90'] += 1
        elif share >= 0.5:
            agg['bodies_50_90'] += 1
        elif share > 0:
            agg['bodies_lt50'] += 1
        else:
            agg['bodies_0'] += 1


def report(path):
    s = open(path, encoding='utf-8').read()
    out = []
    total = len(s.encode('utf-8'))
    out.append(f"=== {path}")
    root, end = members(s, skip_ws(s, 0))
    data = json.loads(s)
    out.append(f"  file bytes {total:,} (compact JSON as `kronikol decode` writes it); formatVersion={data.get('formatVersion')} "
               f"kronikolVersion={str(data.get('kronikolVersion'))[:12]} mergeableFormatVersion={data.get('mergeableFormatVersion')}")
    feats = data.get('features', [])
    scen = [x for f in feats for x in f.get('scenarios', [])]
    out.append(f"  features {len(feats):,}, scenarios {len(scen):,}, bytes per scenario {total / max(1, len(scen)):,.0f}")

    top = Counter()
    for key, a, b, m in root:
        top[key] = nbytes(s, a, b)
    overhead = total - sum(top.values())
    table("top-level keys (value bytes; keys, commas and braces = " + f"{overhead:,} B)", top, total, out)

    # features and scenarios
    fkeys = Counter()
    skeys = Counter()
    skeys_n = Counter()
    ikeys = Counter()
    ikeys_n = Counter()
    diag_n = 0
    diag_bytes = 0
    diag_per_scen = Counter()
    sval = dict((k, (a, b)) for k, a, b, m in root)
    agg = {'covered_utf8': 0, 'covered_json': 0, 'uncovered_utf8': 0, 'uncovered_json': 0,
           'class_utf8': Counter(), 'class_json': Counter(), 'class_lines': Counter(),
           'bodies_ge90': 0, 'bodies_50_90': 0, 'bodies_lt50': 0, 'bodies_0': 0}
    examples = defaultdict(list)
    agg2 = {'covered_utf8': 0, 'covered_json': 0, 'uncovered_utf8': 0, 'uncovered_json': 0,
            'class_utf8': Counter(), 'class_json': Counter(), 'class_lines': Counter(),
            'bodies_ge90': 0, 'bodies_50_90': 0, 'bodies_lt50': 0, 'bodies_0': 0}
    content_ge200 = 0
    content_ge200_bytes = 0
    if 'features' in sval:
        fitems, _ = items(s, sval['features'][0])
        for fa, fb in fitems:
            fm, _ = members(s, fa)
            for key, a, b, m in fm:
                if key != 'scenarios':
                    fkeys[key] += nbytes(s, m, b)
                    continue
                sitems, _ = items(s, a)
                for sa, sb in sitems:
                    sm, _ = members(s, sa)
                    sd = {}
                    for skey, a2, b2, m2 in sm:
                        skeys[skey] += nbytes(s, m2, b2)
                        skeys_n[skey] += 1
                        sd[skey] = (a2, b2)
                    if 'httpInteractions' in sd:
                        iitems, _ = items(s, sd['httpInteractions'][0])
                        for ia, ib in iitems:
                            im, _ = members(s, ia)
                            for ikey, a3, b3, m3 in im:
                                ikeys[ikey] += nbytes(s, m3, b3)
                                ikeys_n[ikey] += 1
                    scen_obj = json.loads(s[sa:sb])
                    dl = [d for d in scen_obj.get('diagrams', []) if isinstance(d, str)]
                    diag_n += len(dl)
                    diag_per_scen[len(dl)] += 1
                    diag_bytes += sum(len(d.encode('utf-8')) for d in dl)
                    contents = [i.get('content') for i in scen_obj.get('httpInteractions', [])]
                    contents = [c for c in contents if isinstance(c, str) and len(c) >= 200]
                    content_ge200 += len(contents)
                    content_ge200_bytes += sum(len(c.encode('utf-8')) for c in contents)
                    coverage(contents, dl, agg, examples)
                    short = [i.get('content') for i in scen_obj.get('httpInteractions', [])]
                    short = [c for c in short if isinstance(c, str) and len(c) >= 40]
                    coverage(short, dl, agg2, defaultdict(list))
    scen_total = sum(skeys.values())
    out.append(f"  features: non-scenario keys {sum(fkeys.values()):,} B; scenario members total {scen_total:,} B ({pct(scen_total, total)} of file)")
    table("scenario members, summed over all scenarios (key + value bytes; % of file)", skeys, total, out, skeys_n)
    inter_total = sum(ikeys.values())
    table(f"httpInteractions members (key + value bytes; % of file; interactions total {inter_total:,} B)", ikeys, total, out, ikeys_n)
    out.append(f"  diagrams: {diag_n:,} sources over {len(scen):,} scenarios (sources per scenario: "
               + ", ".join(f"{k}:{v}" for k, v in sorted(diag_per_scen.items())) + f"); decoded text {diag_bytes:,} B UTF-8")

    for key in ('internalFlowSegments', 'wholeTestFlow', 'background', 'componentRelationships'):
        if key in sval:
            a, b = sval[key]
            v = json.loads(s[a:b])
            n = len(v) if isinstance(v, (dict, list)) else 0
            extra = ''
            if key == 'background' and isinstance(v, dict):
                inter = v.get('interactions', [])
                cb = sum(len(i.get('content', '').encode('utf-8')) for i in inter if isinstance(i.get('content'), str))
                extra = f"; interactions {len(inter):,}, their content {cb:,} B"
            if key == 'wholeTestFlow' and isinstance(v, dict):
                act = sum(len((x.get('activityHtml') or '').encode('utf-8')) for x in v.values() if isinstance(x, dict))
                fl = sum(len((x.get('flameHtml') or '').encode('utf-8')) for x in v.values() if isinstance(x, dict))
                extra = f"; activityHtml {act:,} B, flameHtml {fl:,} B"
            if key == 'internalFlowSegments' and isinstance(v, dict):
                sizes = sorted((len(json.dumps(x, ensure_ascii=False, separators=(',', ':'))) for x in v.values()), reverse=True)
                extra = f"; largest entry {sizes[0] if sizes else 0:,} B, median {sizes[len(sizes) // 2] if sizes else 0:,} B"
            out.append(f"  {key}: {nbytes(s, a, b):,} B ({pct(nbytes(s, a, b), total)}), entries {n:,}{extra}")
        else:
            out.append(f"  {key}: absent")

    out.append(f"  body coverage of diagram source (bodies = httpInteractions content >= 200 chars: {content_ge200:,}, {content_ge200_bytes:,} B):")
    if agg2['covered_json'] + agg2['uncovered_json']:
        dj2 = agg2['covered_json'] + agg2['uncovered_json']
        out.append(f"    [secondary: with every body >= 40 chars counted, covered {agg2['covered_json']:,} B ({pct(agg2['covered_json'], dj2)}) of the stored diagram text]")
    dj = agg['covered_json'] + agg['uncovered_json']
    du = agg['covered_utf8'] + agg['uncovered_utf8']
    out.append(f"    diagram text, decoded UTF-8: {du:,} B; covered by a body {agg['covered_utf8']:,} B ({pct(agg['covered_utf8'], du)}), not {agg['uncovered_utf8']:,} B")
    out.append(f"    diagram text as stored (JSON-escaped): {dj:,} B; covered {agg['covered_json']:,} B ({pct(agg['covered_json'], dj)}), not {agg['uncovered_json']:,} B; = {pct(agg['covered_json'], total)} / {pct(agg['uncovered_json'], total)} of the file")
    out.append(f"    bodies found in their scenario's diagrams (share of the body's {K}-char runs): >=90% {agg['bodies_ge90']:,}; 50-90% {agg['bodies_50_90']:,}; <50% {agg['bodies_lt50']:,}; none {agg['bodies_0']:,}")
    out.append("    the diagram text NOT covered by a body, by line class (JSON-escaped bytes, lines):")
    for k, v in sorted(agg['class_json'].items(), key=lambda kv: -kv[1]):
        out.append(f"      {k:62s} {v:>12,} B  {pct(v, dj)} of diagram  lines={agg['class_lines'].get(k, 0):,}")
    for cls, ex in examples.items():
        out.append(f"      e.g. {cls[:20]}: " + " | ".join(ex))
    return out


if __name__ == '__main__':
    for p in sys.argv[1:]:
        print('\n'.join(report(p)))
        print()
