# compares two TestRunReport.html pages written by two builds, version and probe folder apart. usage: plain.py old.html new.html (both plain)
import sys, re
sys.stdout.reconfigure(encoding="utf-8")
def load(p):
    t = open(p, encoding="utf-8").read()
    t = re.sub(r'<meta name="generator"[^>]*>', "", t)
    return re.split(r"(?=<)|\n", t)
a, b = load(sys.argv[1]), load(sys.argv[2])
n = 0
for i, (x, y) in enumerate(zip(a, b)):
    if x != y:
        n += 1
        if n <= 8: print(i, "\n  -", x[:300], "\n  +", y[:300])
print("elements", len(a), len(b), "different", n)
