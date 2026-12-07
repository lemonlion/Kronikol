"""Builds a mergeable Kronikol shard (#244 measurement) from a decoded example report.

The template's features and scenarios are replicated with fresh feature and scenario names, fresh ids (every GUID and
every 32- or 16-hex activity id is remapped per copy, in the calls and in the diagram text alike), and every JSON call
body ("content" starting with '{') is replaced by a larger realistic JSON body. The note that drew the old body in the
scenario's diagram source is found (the body re-indented as Kronikol indents it, nulls dropped) and replaced by the new
body re-indented the same way, so the diagram grows with the body as a real report's does. Body sizes follow a lognormal
spread and are steered so the file lands on --bytes. Header keys come first: formatVersion, kronikolVersion,
mergeableFormatVersion (added: the 5.8.0 examples are not mergeable files), then the template's other keys in order.

Usage: python -I gen_shards.py --template inputs/ReqNRoll.xUnit3.json --bytes 60000000 --scenarios 132 --tag A \
           -o shards/a.json [--krkl] [--seed 1]
Prints one line of numbers (written bytes, scenarios, bodies, notes matched, largest scenario, seconds).
"""
import argparse
import json
import math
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
ap.add_argument('--bytes', type=int, required=True, help='target size of the JSON in bytes')
ap.add_argument('--scenarios', type=int, required=True)
ap.add_argument('--tag', required=True, help='makes names unique per shard')
ap.add_argument('--seed', type=int, default=1)
ap.add_argument('-o', '--out', required=True)
ap.add_argument('--krkl', action='store_true', help='also write the same JSON as a .krkl (KRKL marker + zstd level 9, checksum)')
args = ap.parse_args()

t0 = time.time()
rng = random.Random(args.seed * 7919 + sum(map(ord, args.tag)))
template = json.load(open(args.template, encoding='utf-8'))

# ------------------------------------------------------------------ realistic bodies (mostly ASCII, some repetition)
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
RARE_CITIES = ["Zürich", "Kraków", "São Paulo", "Malmö"]  # the few non-ASCII bytes a real run has
TIERS = ["Bronze", "Silver", "Gold", "Platinum"]


def guid(r):
    h = '%032x' % r.getrandbits(128)
    return f"{h[:8]}-{h[8:12]}-4{h[13:16]}-a{h[17:20]}-{h[20:]}"


def record(r):
    """One order: a flat-ish .NET API shape with prose fields, so a note's re-indentation costs what a real body's does."""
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
    """A JSON body of about `target` compact bytes: a page of orders drawn from the pool (repetition), plus unique ids."""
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
    """As Kronikol's note shows a JSON body: Utf8JsonWriter indented (2 spaces, '": '), nulls dropped."""
    s = json.dumps(drop_nulls(v), ensure_ascii=False, indent=2)
    return s if nl == '\n' else s.replace('\n', nl)


def indented_keep_nulls(v):
    return json.dumps(v, ensure_ascii=False, indent=2)


def compact(v):
    return json.dumps(v, ensure_ascii=False, separators=(',', ':'))


# ------------------------------------------------------------------ template scenarios, in order, with their feature
GUID_RX = re.compile(r'(?<![0-9a-fA-F-])[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}(?![0-9a-fA-F-])')
HEX32_RX = re.compile(r'(?<![0-9a-fA-F])[0-9a-f]{32}(?![0-9a-fA-F])')
HEX16_RX = re.compile(r'(?<![0-9a-fA-F])[0-9a-f]{16}(?![0-9a-fA-F])')

slots = []  # (feature index, scenario json text)
for fi, f in enumerate(template['features']):
    for s in f['scenarios']:
        slots.append((fi, json.dumps(s, ensure_ascii=False, separators=(',', ':'))))


def remap(text, r):
    seen = {}

    def sub(m, kind):
        v = m.group(0)
        if v not in seen:
            seen[v] = guid(r) if kind == 'g' else ('%032x' % r.getrandbits(128) if kind == 'h32' else '%016x' % r.getrandbits(64))
        return seen[v]

    text = GUID_RX.sub(lambda m: sub(m, 'g'), text)
    text = HEX32_RX.sub(lambda m: sub(m, 'h32'), text)
    text = HEX16_RX.sub(lambda m: sub(m, 'h16'), text)
    return text


def plan_copies(n):
    """[(copy, feature index, [slot indexes])] covering n scenarios, in template order."""
    out, left, copy = [], n, 0
    while left > 0:
        for fi in range(len(template['features'])):
            idx = [i for i, (sfi, _) in enumerate(slots) if sfi == fi][:left]
            if idx:
                out.append((copy, fi, idx))
                left -= len(idx)
            if left == 0:
                break
        copy += 1
    return out


copies = plan_copies(args.scenarios)

# weights of every body slot, drawn up front so the size can be steered
body_slots = []
for copy, fi, idx in copies:
    for i in idx:
        sc = json.loads(slots[i][1])
        for it in sc.get('httpInteractions', []):
            c = it.get('content')
            if isinstance(c, str) and c.startswith('{'):
                body_slots.append(min(6.0, max(0.08, rng.lognormvariate(0, 0.9))))
W_total = sum(body_slots)


def scenario_text(copy, i, r, scale, weights_iter, stats):
    sc = json.loads(remap(slots[i][1], r))
    sc['name'] = f"{sc.get('name', '')} [{args.tag}{copy}]"
    if 'outlineId' in sc:
        sc['outlineId'] = f"{sc['outlineId']}-{args.tag}{copy}"
    diagrams = sc.get('diagrams', [])
    for it in sc.get('httpInteractions', []):
        c = it.get('content')
        if not (isinstance(c, str) and c.startswith('{')):
            continue
        w = next(weights_iter)
        if scale is None:  # dry pass: sizes only
            continue
        new = body(int(scale * w), r)
        try:
            old = json.loads(c)
        except Exception:
            old = None
        replaced = False
        if old is not None:
            for di, d in enumerate(diagrams):
                for nl in ('\r\n', '\n'):
                    o = indented(old, nl)
                    pos = d.find(o)
                    if pos >= 0:
                        diagrams[di] = d[:pos] + indented(new, '\n') + d[pos + len(o):]
                        replaced = True
                        break
                if replaced:
                    break
        stats['matched' if replaced else 'unmatched'] += 1
        # as captured: compact, or already indented (LF line ends, as a Linux run writes it) for about half of them
        it['content'] = indented_keep_nulls(new) if r.random() < 0.5 else compact(new)
        stats['bodies'] += 1
        stats['body_bytes'] += len(it['content'].encode('utf-8'))
    return json.dumps(sc, ensure_ascii=False, separators=(',', ':'))


def feature_head(copy, fi):
    f = template['features'][fi]
    head = {k: v for k, v in f.items() if k != 'scenarios'}
    head['name'] = f"{f.get('name', '')} [{args.tag}{copy}]"
    return json.dumps(head, ensure_ascii=False, separators=(',', ':'))[:-1] + ',"scenarios":['


# header: the three version keys first, then the template's other keys; features streamed in their place
top = list(template.keys())
pre = {'formatVersion': template.get('formatVersion', 3), 'kronikolVersion': template.get('kronikolVersion'), 'mergeableFormatVersion': 1}
rest_before = [k for k in top[:top.index('features')] if k not in pre]
rest_after = [k for k in top[top.index('features') + 1:] if k not in pre]


def piece(k, v):
    return json.dumps(k) + ':' + json.dumps(v, ensure_ascii=False, separators=(',', ':'))


opening = '{' + ','.join([piece(k, v) for k, v in pre.items()] + [piece(k, template[k]) for k in rest_before]) + ',"features":['
closing = ']' + ''.join(',' + piece(k, template[k]) for k in rest_after) + '}'

# dry pass: the bytes of the file with the template's own bodies, per scenario, so the body scale can be steered
dry_rng = random.Random(1)
wit = iter(body_slots)
base_per_scen = []
dry_stats = {'matched': 0, 'unmatched': 0, 'bodies': 0, 'body_bytes': 0}
for copy, fi, idx in copies:
    for i in idx:
        base_per_scen.append(len(scenario_text(copy, i, dry_rng, None, wit, dry_stats).encode('utf-8')) + 1)
fixed = len(opening.encode()) + len(closing.encode()) + sum(len(feature_head(c, fi).encode()) + 2 for c, fi, _ in copies)
base_total = fixed + sum(base_per_scen)

# growth per unit of scale, first estimated from one body (content escaped + note escaped), then measured as we go
probe = body(20000, random.Random(5))
g = (len(json.dumps(compact(probe), ensure_ascii=False)) + len(json.dumps(indented(probe, '\n'), ensure_ascii=False))) / 20000.0
scale = max(50.0, (args.bytes - base_total) / (g * W_total)) if W_total else 0

stats = {'matched': 0, 'unmatched': 0, 'bodies': 0, 'body_bytes': 0}
feat_head_sizes = [len(feature_head(c, fi).encode('utf-8')) + 2 for c, fi, _ in copies]
written = 0
largest = 0
w_done = 0.0
wit = iter(body_slots)
wpos = 0
scen_no = 0
with open(args.out, 'wb') as out:
    def emit(text):
        global written
        b = text.encode('utf-8')
        out.write(b)
        written += len(b)
        return len(b)

    emit(opening)
    for q, (copy, fi, idx) in enumerate(copies):
        emit(('' if q == 0 else ',') + feature_head(copy, fi))
        for n, i in enumerate(idx):
            sc_weights = sum(1 for it in json.loads(slots[i][1]).get('httpInteractions', [])
                             if isinstance(it.get('content'), str) and it['content'].startswith('{'))
            remaining_w = W_total - w_done
            if sc_weights and remaining_w > 0:
                # what the rest of the file weighs at the template's own sizes, and the growth still wanted on top of it
                rest_base = sum(base_per_scen[scen_no:]) + sum(feat_head_sizes[q + 1:]) + len(closing.encode('utf-8'))
                scale = max(50.0, (args.bytes - written - rest_base) / (g * remaining_w))
            text = scenario_text(copy, i, rng, scale, wit, stats)
            size = emit(('' if n == 0 else ',') + text)
            largest = max(largest, size)
            if sc_weights:
                # bytes of file growth per unit of (weight x scale), measured on this scenario, folded into the estimate
                ws = sum(body_slots[wpos:wpos + sc_weights])
                actual_growth = (size + (1 if n == 0 else 0)) - base_per_scen[scen_no]
                if ws * scale > 0:
                    g = 0.7 * g + 0.3 * (actual_growth / (ws * scale))
                w_done += ws
                wpos += sc_weights
            scen_no += 1
        emit(']}')
    emit(closing)

krkl_size = None
if args.krkl:
    import zstandard
    kpath = os.path.splitext(args.out)[0] + '.krkl'
    with open(args.out, 'rb') as src, open(kpath, 'wb') as dst:
        dst.write(struct.pack('<II4sB3sq', 0x184D2A50, 16, b'KRKL', 1, b'\0\0\0', written))
        cctx = zstandard.ZstdCompressor(level=9, write_checksum=True, threads=-1)
        cctx.copy_stream(src, dst, size=written, read_size=1 << 20, write_size=1 << 20)
    krkl_size = os.path.getsize(kpath)

print(f"{args.out}\tbytes={written}\ttarget={args.bytes}\toff={written - args.bytes:+d}\tscenarios={scen_no}\tfeatures={len(copies)}"
      f"\tbodies={stats['bodies']}\tbody_bytes={stats['body_bytes']}\tnotes_matched={stats['matched']}\tnotes_unmatched={stats['unmatched']}"
      f"\tlargest_scenario={largest}\tkrkl={krkl_size}\tseconds={time.time() - t0:.1f}")
