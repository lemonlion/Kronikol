"""Three large reports for the cost of the scan: every body as text, each large body stored compressed, and the first of them
as a run writes it from 5.0.0, a .krkl (Kronikol's marker, then one zstd frame; needs Python 3.14).

Usage: python make_large.py <out dir> [calls]
"""
import json
import os
import random
import sys

sys.path.insert(0, os.path.dirname(__file__))
from make_fixtures import call, report, scenario, wrap  # noqa: E402  (finds its pairs on import, about 6 s)

out, calls = sys.argv[1], int(sys.argv[2]) if len(sys.argv) > 2 else 12_000
rng = random.Random(239)
os.makedirs(out, exist_ok=True)


def body(n):
    # About 9.5 KB, distinct, and as compressible as JSON usually is.
    rows = [{"id": rng.randrange(10**9), "name": f"item {n}-{r}", "status": rng.choice(["APPROVED", "DECLINED"]),
             "amount": round(rng.random() * 1000, 2)} for r in range(125)]
    return json.dumps({"page": n, "rows": rows}, separators=(",", ":"))


texts = [body(n) for n in range(calls // 2)]  # each body is carried twice, as repeated responses are
for name, version, store in (("large-plain.json", 1, lambda t: t), ("large-compressed.json", 2, None)):
    if store is None:
        stored = [wrap(t, 6) for t in texts]
        store = dict(zip(texts, stored)).__getitem__
    scenarios = [scenario(s, f"Scenario {s}", [
        call(s * 60 + c, "shop", "GET", f"http://shop/items/{c}", None, store(texts[(s * 60 + c) % len(texts)])) for c in range(60)])
        for s in range(calls // 60)]
    path = os.path.join(out, name)
    with open(path, "w", encoding="utf-8", newline="\n") as handle:
        json.dump(report(scenarios, version), handle, ensure_ascii=False, separators=(",", ":"))
    print(f"{name}: {os.path.getsize(path) / 2**20:.1f} MB, {calls:,} bodies, {len(texts):,} distinct")

from compression import zstd  # noqa: E402

with open(os.path.join(out, "large-plain.json"), "rb") as handle:
    data = handle.read()
with open(os.path.join(out, "large.krkl"), "wb") as handle:
    marker = b"\x50\x2a\x4d\x18" + (16).to_bytes(4, "little") + b"KRKL" + bytes([1, 0, 0, 0]) + len(data).to_bytes(8, "little")
    handle.write(marker + zstd.compress(data))
print(f"large.krkl: {os.path.getsize(os.path.join(out, 'large.krkl')) / 2**20:.1f} MB")
