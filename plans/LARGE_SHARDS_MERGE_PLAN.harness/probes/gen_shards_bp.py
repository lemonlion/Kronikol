"""Builds a mergeable Kronikol shard (#244 measurement) from BreakfastProvider's report, internal flow included.

The variant of gen_shards.py for a template that carries internalFlowSegments and wholeTestFlow (BreakfastProvider,
Kronikol 4.26.4, decoded to compact JSON). The template's features are replicated in copies; each copy gets ONE fresh
mapping for every GUID and every 32- or 16-hex id, applied alike to its scenarios (ids, requestResponseIds, the
[[#iflow-<id>]] links in the diagram source), to the internal-flow segments its scenarios link (the segment keys
iflow-<requestResponseId>, each holder's "table" ~iflow-<id>, each "sameAs"), to the shared table under ~iflow-<id>, and
to the wholeTestFlow entries, whose keys are scenario ids. So every reference inside a copy still resolves, and no id is
shared between copies or shards (each shard's tag seeds its own random ids). Feature and scenario names get the copy's
suffix, as in gen_shards.py.

Sizes: JSON call bodies are enlarged as in gen_shards.py (a realistic body replaces the old one, and the note that drew
the old body is redrawn with the new one; a body whose note is not found is left as it was, so the two stay alike). The
shared table's contents (popup diagrams) and flames (flame-chart frames) are grown by repeating their inner lines and
frames, and each whole-test-flow fragment's HTML by repeating its children, so segments and whole-test flow keep about
the template's shares of the file (--seg-share, --wtf-share). The bodies take the rest of --bytes.

Usage: python -I gen_shards_bp.py --template inputs/BreakfastProvider.ReqNRoll.compact.json --bytes B --scenarios N
           --tag A -o shards/x/a.json [--krkl] [--seed 1] [--seg-share 0.177] [--wtf-share 0.032]
"""
import argparse
import json
import os
import random
import re
import struct
import sys
import time

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(HERE, 'pylib'))

ap = argparse.ArgumentParser()
ap.add_argument('--template', required=True)
ap.add_argument('--bytes', type=int, required=True)
ap.add_argument('--scenarios', type=int, required=True)
ap.add_argument('--tag', required=True)
ap.add_argument('--seed', type=int, default=1)
ap.add_argument('-o', '--out', required=True)
ap.add_argument('--krkl', action='store_true')
ap.add_argument('--seg-share', type=float, default=0.177)
ap.add_argument('--wtf-share', type=float, default=0.032)
args = ap.parse_args()

t0 = time.time()
rng = random.Random(args.seed * 7919 + sum(map(ord, args.tag)))
template = json.load(open(args.template, encoding='utf-8'))

# ------------------------------------------------------------------ bodies (as gen_shards.py)
WORDS = ("fresh baked daily blueberry muffin oat bran cinnamon apple batch oven tray order pickup delivery morning "
         "warm crisp golden glaze sugar butter flour yeast sourdough rye wholegrain seeded loaf roll bagel croissant "
         "pastry custom request allergen gluten dairy nut free vegan option customer note please call on arrival "
         "leave at door ring bell twice gate code front desk reception office floor building side entrance").split()
PRODUCTS = ["Blueberry Muffin", "Apple Cinnamon Muffin", "Oat Bran Muffin", "Sourdough Loaf", "Rye Bread", "Croissant",
            "Pain au Chocolat", "Cinnamon Roll", "Bagel Sesame", "Bagel Plain", "Seeded Wholegrain", "Banana Bread",
            "Lemon Drizzle", "Carrot Cake Slice", "Almond Croissant", "Focaccia Rosemary"]
TAGS = ["bakery", "fresh", "vegan", "gluten-free", "seasonal", "bestseller", "new", "organic", "local", "promo"]
STATUSES = ["Pending", "Confirmed", "Baking", "Ready", "Dispatched", "Delivered", "Cancelled"]
STREETS = ["Baker Street", "Mill Lane", "High Street", "Station Road", "Church Lane", "Park Avenue", "Queens Road"]
CITIES = ["London", "Leeds", "Bristol", "Manchester", "Glasgow", "Cardiff", "York", "Bath", "Oxford", "Cambridge"]
RARE_CITIES = ["Zürich", "Kraków", "São Paulo", "Malmö"]
TIERS = ["Bronze", "Silver", "Gold", "Platinum"]


def guid(r):
    h = '%032x' % r.getrandbits(128)
    return f"{h[:8]}-{h[8:12]}-4{h[13:16]}-a{h[17:20]}-{h[20:]}"


def record(r):
    city = r.choice(RARE_CITIES) if r.random() < 0.002 else r.choice(CITIES)
    return {
        "orderId": guid(r),
        "customerId": f"CUST-{r.randint(10000, 99999)}",
        "status": r.choice(STATUSES),
        "createdAt": f"2026-{r.randint(1, 12):02d}-{r.randint(1, 28):02d}T{r.randint(0, 23):02d}:{r.randint(0, 59):02d}:{r.randint(0, 59):02d}Z",
        "items": [{"sku": f"SKU-{r.randint(1000, 9999)}", "name": r.choice(PRODUCTS), "quantity": r.randint(1, 12),
                   "unitPrice": round(r.uniform(0.5, 40), 2), "tags": ', '.join(r.sample(TAGS, k=r.randint(1, 3)))}
                  for _ in range(r.randint(1, 3))],
        "shippingAddress": {"line1": f"{r.randint(1, 250)} {r.choice(STREETS)}", "city": city,
                            "postcode": f"{r.choice('ABCDEGHKLMNS')}{r.choice('ABCDEFGHJ')}{r.randint(1, 20)} {r.randint(1, 9)}{r.choice('ABDEFGHJLN')}{r.choice('PQRSTUWXYZ')}",
                            "country": "GB"},
        "notes": ' '.join(r.choice(WORDS) for _ in range(r.randint(12, 40))),
        "description": ' '.join(r.choice(WORDS) for _ in range(r.randint(8, 30))),
        "loyaltyTier": r.choice(TIERS),
        "loyaltyPoints": r.randint(0, 50000),
        "isGift": r.random() < 0.1,
        "discountCode": None if r.random() < 0.7 else f"SAVE{r.randint(5, 50)}",
    }


POOL = [record(rng) for _ in range(6000)]
POOL_LEN = [len(json.dumps(x, ensure_ascii=False, separators=(',', ':'))) + 1 for x in POOL]


def body(target, r):
    start = r.randrange(len(POOL))
    orders, size, k = [], 90, 0
    while size < target or not orders:
        i = (start + k) % len(POOL)
        orders.append(POOL[i])
        size += POOL_LEN[i]
        k += 1
    return {"requestId": guid(r), "page": r.randint(1, 40), "pageSize": len(orders), "total": len(orders) * r.randint(1, 40),
            "orders": orders, "nextPageToken": None}


def drop_nulls(v):
    if isinstance(v, dict):
        return {k: drop_nulls(x) for k, x in v.items() if x is not None}
    if isinstance(v, list):
        return [drop_nulls(x) for x in v]
    return v


def indented(v, nl):
    s = json.dumps(drop_nulls(v), ensure_ascii=False, indent=2)
    return s if nl == '\n' else s.replace('\n', nl)


def indented_keep_nulls(v):
    return json.dumps(v, ensure_ascii=False, indent=2)


def compact(v):
    return json.dumps(v, ensure_ascii=False, separators=(',', ':'))


# ------------------------------------------------------------------ ids: one mapping per copy, for everything in it
# A GUID after "iflow-" or "~iflow-" is matched too: only a hex digit next to it stops a match.
GUID_RX = re.compile(r'(?<![0-9a-fA-F])[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}(?![0-9a-fA-F])')
HEX32_RX = re.compile(r'(?<![0-9a-fA-F])[0-9a-f]{32}(?![0-9a-fA-F])')
HEX16_RX = re.compile(r'(?<![0-9a-fA-F])[0-9a-f]{16}(?![0-9a-fA-F])')


def remap(text, r, seen):
    def sub(m, kind):
        v = m.group(0)
        if v not in seen:
            seen[v] = guid(r) if kind == 'g' else ('%032x' % r.getrandbits(128) if kind == 'h32' else '%016x' % r.getrandbits(64))
        return seen[v]

    text = GUID_RX.sub(lambda m: sub(m, 'g'), text)
    text = HEX32_RX.sub(lambda m: sub(m, 'h32'), text)
    return HEX16_RX.sub(lambda m: sub(m, 'h16'), text)


# ------------------------------------------------------------------ template: scenarios, their links, the segment closure
LINK_RX = re.compile(r'#(iflow-[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12})')
SEG = template.get('internalFlowSegments') or {}
WTF = template.get('wholeTestFlow') or {}
slots = []  # (feature index, scenario json text, scenario id, linked segment keys)
for fi, f in enumerate(template['features']):
    for s in f['scenarios']:
        text = json.dumps(s, ensure_ascii=False, separators=(',', ':'))
        links = set(LINK_RX.findall('\n'.join(d for d in s.get('diagrams', []) if isinstance(d, str))))
        slots.append((fi, text, s.get('id'), {l for l in links if l in SEG}))


def closure(keys):
    """The segments that must come along: each linked segment, the holder a sameAs names, the table a holder names."""
    need = set(keys)
    changed = True
    while changed:
        changed = False
        for k in list(need):
            v = SEG.get(k)
            if not isinstance(v, dict):
                continue
            for ref in (v.get('sameAs'), v.get('table')):
                if isinstance(ref, str) and ref in SEG and ref not in need:
                    need.add(ref)
                    changed = True
    return need


def plan_copies(n):
    out, left, copy = [], n, 0
    while left > 0:
        for fi in range(len(template['features'])):
            idx = [i for i, sl in enumerate(slots) if sl[0] == fi][:left]
            if idx:
                out.append((copy, fi, idx))
                left -= len(idx)
            if left == 0:
                break
        copy += 1
    return out


copies = plan_copies(args.scenarios)
ncopies = max(c for c, _, _ in copies) + 1
per_copy_slots = [[i for c, _, idx in copies if c == k for i in idx] for k in range(ncopies)]


# ------------------------------------------------------------------ growing the internal flow and the whole-test flow
def grow_lines(s, factor):
    """A multi-line text with its inner lines repeated about `factor` times (whole lines)."""
    lines = s.split('\n')
    if factor <= 1.0 or len(lines) < 3:
        return s
    head, mid, tail = lines[:1], lines[1:-1], lines[-1:]
    whole = int(factor)
    extra = mid[:int(round((factor - whole) * len(mid)))]
    return '\n'.join(head + mid * whole + extra + tail)


def grow_children(s, factor):
    """A one-line HTML element with its children repeated about `factor` times (whole copies)."""
    i, j = s.find('>') + 1, s.rfind('<')
    if factor <= 1.0 or not (0 < i <= j):
        return s
    reps = max(1, int(round(factor)))
    return s[:i] + s[i:j] * reps + s[j:]


def grow_table(value, factor):
    if factor <= 1.0:
        return value
    out = dict(value)
    out['contents'] = [grow_lines(c, factor) for c in value.get('contents', [])]
    flames = []
    for f in value.get('flames', []):
        if isinstance(f, dict) and isinstance(f.get('f'), list) and f['f']:
            frames = f['f']
            whole = int(factor)
            extra = frames[:int(round((factor - whole) * len(frames)))]
            g = dict(f)
            g['f'] = frames * whole + extra
            flames.append(g)
        else:
            flames.append(f)
    out['flames'] = flames
    return out


ZATTR_RX = re.compile(r'(data-(?:plantuml|flame)-z=")([^"]*)(")')
DIGIT_RX = re.compile(r'[0-9]')
WORD_RX = re.compile(r'[a-z]{3,}')
KEEP_WORDS = {'start', 'stop', 'end', 'partition', 'fork', 'again', 'note', 'else', 'endif', 'while', 'endwhile', 'repeat',
              'skinparam', 'title', 'detach', 'kill', 'split', 'startuml', 'enduml', 'left', 'right', 'over', 'then'}
LETTERS = 'abcdefghijklmnopqrstuvwxyz'


def _vary(line, r):
    """The line as another span would write it: its digits and its lower-case words (PlantUML's keywords kept) replaced by
    random ones of the same length, so a repeat compresses about as poorly as a real, longer flow does."""
    line = DIGIT_RX.sub(lambda m: str(r.randrange(10)), line)
    return WORD_RX.sub(lambda m: m.group(0) if m.group(0) in KEEP_WORDS else ''.join(r.choice(LETTERS) for _ in m.group(0)), line)


def _grow_activity(text, reps, r):
    """An activity diagram's PlantUML with its inner lines repeated, each repeat varied (_vary). The render only carries
    this text and indexes it for search; it does not parse it."""
    lines = text.split('\n')
    if len(lines) < 3:
        return text
    head, mid, tail = lines[:1], lines[1:-1], lines[-1:]
    out = list(mid)
    for _ in range(reps - 1):
        out += [_vary(l, r) for l in mid]
    return '\n'.join(head + out + tail)


def _grow_flame(text, reps, r):
    """A flame chart's JSON with its frames repeated, each repeat's span name (frame[1], the string the render's search
    index reads) varied (_vary); the numbers are left alone, as the render reads none of them."""
    j = json.loads(text)
    if not (isinstance(j, dict) and isinstance(j.get('f'), list) and j['f']):
        return text
    frames = j['f']
    out = list(frames)
    for _ in range(1, reps):
        out += [[x if n != 1 or not isinstance(x, str) else _vary(x, r) for n, x in enumerate(fr)]
                if isinstance(fr, list) else fr for fr in frames]
    j = dict(j)
    j['f'] = out
    return json.dumps(j, ensure_ascii=False, separators=(',', ':'))


def _regrown(b64, kind, reps, r):
    import base64
    import gzip
    text = gzip.decompress(base64.b64decode(b64)).decode('utf-8')
    text = _grow_activity(text, reps, r) if kind == 'plantuml' else _grow_flame(text, reps, r)
    return base64.b64encode(gzip.compress(text.encode('utf-8'), compresslevel=6, mtime=0)).decode('ascii')


def grow_wtf(value, factor, r=None):
    """A whole-test-flow fragment grown about `factor` times. BreakfastProvider's fragments are empty <div>s whose
    content is a gzip+base64 attribute (data-plantuml-z, data-flame-z), which a 5.35.0 render inflates (search index,
    diagram data); each is inflated, grown and deflated again, so it stays something the render can read."""
    if factor <= 1.0 or not isinstance(value, dict):
        return value
    r = r or random.Random(7)
    reps = max(1, int(round(factor)))
    out = dict(value)
    for k in ('activityHtml', 'flameHtml'):
        if isinstance(out.get(k), str):
            out[k] = ZATTR_RX.sub(
                lambda m: m.group(1) + (_regrown(m.group(2), 'plantuml' if 'plantuml' in m.group(1) else 'flame', reps, r)
                                        if m.group(2).startswith('H4sI') else m.group(2)) + m.group(3), out[k])
    return out


def seg_entries(copy, factor, r=None, seen=None):
    """The copy's segment entries in template order, as '"key":value' texts (remapped when a mapping is given)."""
    need = closure(set().union(*(slots[i][3] for i in per_copy_slots[copy])) if per_copy_slots[copy] else set())
    out = []
    for k, v in SEG.items():
        if k not in need:
            continue
        v2 = grow_table(v, factor) if isinstance(v, dict) and 'contents' in v else v
        text = json.dumps(k, ensure_ascii=False) + ':' + compact(v2)
        out.append(remap(text, r, seen) if seen is not None else text)
    return out


BLOB_SPLIT_RX = re.compile(r'(data-(?:plantuml|flame)-z="[^"]*")')


def wtf_entries(copy, factor, r=None, seen=None):
    """The copy's whole-test-flow entries. The key (a scenario id) and the HTML around the blobs (the iflow-puml-whole-<id>
    ids) take the copy's mapping; a data-*-z blob is never remapped: a 16-hex run inside its base64 would be rewritten
    and the gzip under it broken (it happened once in 4,762 blobs before this guard)."""
    out = []
    for i in per_copy_slots[copy]:
        sid = slots[i][2]
        if sid in WTF:
            value = grow_wtf(WTF[sid], factor, r)
            key = sid
            if seen is not None:
                value = dict(value)
                for k in ('activityHtml', 'flameHtml'):
                    if isinstance(value.get(k), str):
                        value[k] = ''.join(p if BLOB_SPLIT_RX.fullmatch(p) else remap(p, r, seen)
                                           for p in BLOB_SPLIT_RX.split(value[k]))
                key = remap(sid, r, seen)
            out.append(json.dumps(key, ensure_ascii=False) + ':' + compact(value))
    return out


def size_of(entries):
    return sum(len(e.encode('utf-8')) for e in entries) + max(0, len(entries) - 1)


def factor_for(entries_of, share):
    """The growth factor that brings the part to `share` of --bytes, from its size at factors 1 and 9 (linear between)."""
    s1 = sum(size_of(entries_of(c, 1.0)) for c in range(ncopies)) + max(0, ncopies - 1)
    s9 = sum(size_of(entries_of(c, 9.0)) for c in range(ncopies)) + max(0, ncopies - 1)
    if s9 <= s1:
        return 1.0
    return max(1.0, 1.0 + (share * args.bytes - s1) / ((s9 - s1) / 8.0))


F_SEG = factor_for(seg_entries, args.seg_share) if SEG else 1.0
F_WTF = factor_for(wtf_entries, args.wtf_share) if WTF else 1.0

# the copies' mappings, then their segments and whole-test flow, written first so the bodies can take what is left
mappings = [dict() for _ in range(ncopies)]
base = os.path.splitext(args.out)[0]
seg_path, wtf_path = base + '.seg.tmp', base + '.wtf.tmp'
seg_bytes = wtf_bytes = 0
with open(seg_path, 'wb') as sf, open(wtf_path, 'wb') as wf:
    first_s = first_w = True
    for c in range(ncopies):
        for e in seg_entries(c, F_SEG, rng, mappings[c]):
            b = (b'' if first_s else b',') + e.encode('utf-8')
            sf.write(b)
            seg_bytes += len(b)
            first_s = False
        for e in wtf_entries(c, F_WTF, rng, mappings[c]):
            b = (b'' if first_w else b',') + e.encode('utf-8')
            wf.write(b)
            wtf_bytes += len(b)
            first_w = False

# ------------------------------------------------------------------ the scenarios, with the copy's mapping
body_slots = []
for copy, fi, idx in copies:
    for i in idx:
        for it in json.loads(slots[i][1]).get('httpInteractions', []):
            c = it.get('content')
            if isinstance(c, str) and c[:1] in ('{', '['):
                body_slots.append(min(6.0, max(0.08, rng.lognormvariate(0, 0.9))))
W_total = sum(body_slots)


def scenario_text(copy, i, r, scale, weights_iter, stats, seen):
    sc = json.loads(remap(slots[i][1], r, seen))
    sc['name'] = f"{sc.get('name', '')} [{args.tag}{copy}]"
    if sc.get('outlineId'):
        sc['outlineId'] = f"{sc['outlineId']}-{args.tag}{copy}"
    diagrams = sc.get('diagrams', [])
    for it in sc.get('httpInteractions', []):
        c = it.get('content')
        if not (isinstance(c, str) and c[:1] in ('{', '[')):
            continue
        w = next(weights_iter)
        if scale is None:
            continue
        try:
            old = json.loads(c)
        except Exception:
            stats['unparsed'] += 1
            continue
        new = body(int(scale * w), r)
        replaced = False
        for di, d in enumerate(diagrams):
            if not isinstance(d, str):
                continue
            for nl in ('\r\n', '\n'):
                o = indented(old, nl)
                pos = d.find(o)
                if pos >= 0:
                    diagrams[di] = d[:pos] + indented(new, '\n') + d[pos + len(o):]
                    replaced = True
                    break
            if replaced:
                break
        if not replaced:
            # the note drew the body some other way (escaped, cut, a different indentation): leave both as they were
            stats['unmatched'] += 1
            continue
        stats['matched'] += 1
        it['content'] = indented_keep_nulls(new) if r.random() < 0.5 else compact(new)
        stats['bodies'] += 1
        stats['body_bytes'] += len(it['content'].encode('utf-8'))
    if scale is not None:
        # what the file spends on them, JSON-escaped and key included, as composition.py counts "key + value bytes"
        if 'diagrams' in sc:
            stats['diagrams_json'] += len(('"diagrams":' + json.dumps(diagrams, ensure_ascii=False, separators=(',', ':'))).encode('utf-8'))
        stats['content_json'] += sum(len(('"content":' + json.dumps(it['content'], ensure_ascii=False)).encode('utf-8'))
                                     for it in sc.get('httpInteractions', []) if 'content' in it)
    return json.dumps(sc, ensure_ascii=False, separators=(',', ':'))


def feature_head(copy, fi):
    f = template['features'][fi]
    head = {k: v for k, v in f.items() if k != 'scenarios'}
    head['name'] = f"{f.get('name', '')} [{args.tag}{copy}]"
    return json.dumps(head, ensure_ascii=False, separators=(',', ':'))[:-1] + ',"scenarios":['


def piece(k, v):
    return json.dumps(k) + ':' + json.dumps(v, ensure_ascii=False, separators=(',', ':'))


top = list(template.keys())
pre = {'formatVersion': template.get('formatVersion', 3), 'kronikolVersion': template.get('kronikolVersion'), 'mergeableFormatVersion': 1}
before = [k for k in top[:top.index('features')] if k not in pre]
after = [k for k in top[top.index('features') + 1:] if k not in pre]
opening = '{' + ','.join([piece(k, v) for k, v in pre.items()] + [piece(k, template[k]) for k in before]) + ',"features":['
tail_parts = []
for k in after:
    if k == 'internalFlowSegments':
        tail_parts.append(('seg', None))
    elif k == 'wholeTestFlow':
        tail_parts.append(('wtf', None))
    else:
        tail_parts.append(('kv', piece(k, template[k])))
tail_fixed = 1 + sum((len(p.encode('utf-8')) if kind == 'kv' else 0) + 1 for kind, p in tail_parts) \
    + (len(b'"internalFlowSegments":{}') + seg_bytes if any(k == 'seg' for k, _ in tail_parts) else 0) \
    + (len(b'"wholeTestFlow":{}') + wtf_bytes if any(k == 'wtf' for k, _ in tail_parts) else 0) + 1

# dry pass: the scenarios at the template's own sizes
dry_stats = {'matched': 0, 'unmatched': 0, 'bodies': 0, 'body_bytes': 0, 'unparsed': 0, 'diagrams_json': 0, 'content_json': 0}
wit = iter(body_slots)
base_per_scen = []
for copy, fi, idx in copies:
    for i in idx:
        base_per_scen.append(len(scenario_text(copy, i, random.Random(1), None, wit, dry_stats, {}).encode('utf-8')) + 1)
feat_head_sizes = [len(feature_head(c, fi).encode('utf-8')) + 2 for c, fi, _ in copies]
features_target = args.bytes - len(opening.encode('utf-8')) - tail_fixed

probe = body(20000, random.Random(5))
g = (len(json.dumps(compact(probe), ensure_ascii=False)) + len(json.dumps(indented(probe, '\n'), ensure_ascii=False))) / 20000.0
scale = 50.0
stats = {'matched': 0, 'unmatched': 0, 'bodies': 0, 'body_bytes': 0, 'unparsed': 0, 'diagrams_json': 0, 'content_json': 0}
written = 0
largest = 0
w_done = 0.0
wit = iter(body_slots)
wpos = 0
scen_no = 0
with open(args.out, 'wb') as out:
    def emit(text):
        global written
        b = text.encode('utf-8') if isinstance(text, str) else text
        out.write(b)
        written += len(b)
        return len(b)

    emit(opening)
    feat_start = written
    for q, (copy, fi, idx) in enumerate(copies):
        emit(('' if q == 0 else ',') + feature_head(copy, fi))
        for n, i in enumerate(idx):
            sc_weights = sum(1 for it in json.loads(slots[i][1]).get('httpInteractions', [])
                             if isinstance(it.get('content'), str) and it['content'][:1] in ('{', '['))
            remaining_w = W_total - w_done
            if sc_weights and remaining_w > 0:
                rest_base = sum(base_per_scen[scen_no:]) + sum(feat_head_sizes[q + 1:])
                scale = max(50.0, (features_target - (written - feat_start) - rest_base) / (g * remaining_w))
            text = scenario_text(copy, i, rng, scale, wit, stats, mappings[copy])
            size = emit(('' if n == 0 else ',') + text)
            largest = max(largest, size)
            if sc_weights:
                ws = sum(body_slots[wpos:wpos + sc_weights])
                grown = (size + (1 if n == 0 else 0)) - base_per_scen[scen_no]
                if ws * scale > 0 and grown > 0:
                    g = 0.7 * g + 0.3 * (grown / (ws * scale))
                w_done += ws
                wpos += sc_weights
            scen_no += 1
        emit(']}')
    emit(']')
    for kind, p in tail_parts:
        if kind == 'kv':
            emit(',' + p)
        else:
            emit(',"internalFlowSegments":{' if kind == 'seg' else ',"wholeTestFlow":{')
            with open(seg_path if kind == 'seg' else wtf_path, 'rb') as src:
                while True:
                    chunk = src.read(1 << 20)
                    if not chunk:
                        break
                    emit(chunk)
            emit('}')
    emit('}')
os.remove(seg_path)
os.remove(wtf_path)

krkl_size = None
if args.krkl:
    import zstandard
    kpath = os.path.splitext(args.out)[0] + '.krkl'
    with open(args.out, 'rb') as src, open(kpath, 'wb') as dst:
        dst.write(struct.pack('<II4sB3sq', 0x184D2A50, 16, b'KRKL', 1, b'\0\0\0', written))
        cctx = zstandard.ZstdCompressor(level=9, write_checksum=True, threads=-1)
        cctx.copy_stream(src, dst, size=written, read_size=1 << 20, write_size=1 << 20)
    krkl_size = os.path.getsize(kpath)

print(f"{args.out}\tbytes={written}\ttarget={args.bytes}\toff={written - args.bytes:+d}\tscenarios={scen_no}\tcopies={ncopies}"
      f"\tF_seg={F_SEG:.2f}\tseg_bytes={seg_bytes}\tF_wtf={F_WTF:.2f}\twtf_bytes={wtf_bytes}\tbodies={stats['bodies']}"
      f"\tbody_bytes={stats['body_bytes']}\tnotes_matched={stats['matched']}\tnotes_unmatched={stats['unmatched']}"
      f"\tlargest_scenario={largest}\tkrkl={krkl_size}\tseconds={time.time() - t0:.1f}"
      f"\tshares: segments={seg_bytes / written:.3f} wholeTestFlow={wtf_bytes / written:.3f}"
      f" diagrams={stats['diagrams_json'] / written:.3f} content={stats['content_json'] / written:.3f}")
