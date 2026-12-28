# which <script>/<style> blocks two plain pages do not share, by first line and size. usage: scripts.py a.html b.html
import sys, re, hashlib
sys.stdout.reconfigure(encoding="utf-8")
def blocks(p):
    t = open(p, encoding="utf-8").read()
    out = {}
    for m in re.finditer(r"<(script|style)([^>]*)>(.*?)</\1>", t, re.S):
        body = m.group(3)
        out[hashlib.sha1((m.group(2) + body).encode()).hexdigest()] = (m.group(1) + m.group(2)[:60], len(body), re.sub(r"\s+", " ", body.strip())[:110])
    return out
a, b = blocks(sys.argv[1]), blocks(sys.argv[2])
for label, d in (("only in the run", {k: v for k, v in a.items() if k not in b}), ("only in the merge", {k: v for k, v in b.items() if k not in a})):
    print("==", label)
    for v in d.values(): print("  ", v)
