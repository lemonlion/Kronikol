# the decoded diagram sources two plain pages carry, compared. usage: puml.py a.html b.html
import sys, re, json, gzip, base64
sys.stdout.reconfigure(encoding="utf-8")
def load(p):
    t = open(p, encoding="utf-8").read()
    m = re.search(r'<script id="puml-data" type="application/json">(.*?)</script>', t, re.S)
    d = json.loads(m.group(1))
    return {k: gzip.decompress(base64.b64decode(v)).decode("utf-8") for k, v in d.items() if isinstance(v, str)}
a, b = load(sys.argv[1]), load(sys.argv[2])
print("keys only in first :", sorted(set(a) - set(b)))
print("keys only in second:", sorted(set(b) - set(a)))
for k in sorted(set(a) & set(b)):
    if a[k] != b[k]:
        print("differs:", k, len(a[k]), len(b[k]))
        la, lb = a[k].split("\n"), b[k].split("\n")
        for x, y in zip(la, lb):
            if x != y: print("   -", x[:200]); print("   +", y[:200]); break
