"""python same.py <folder a> <folder b>: which files of two merges differ, and where."""
import os, re, sys, difflib
a, b = sys.argv[1:3]
def files(r): return sorted(os.path.relpath(os.path.join(d, f), r) for d, _, n in os.walk(r) for f in n if 'decoded' not in f)
fa, fb = files(a), files(b)
print("only in a:", sorted(set(fa) - set(fb)), "only in b:", sorted(set(fb) - set(fa)))
for f in sorted(set(fa) & set(fb)):
    x, y = (open(os.path.join(r, f), 'rb').read() for r in (a, b))
    if x == y:
        continue
    print("differs:", f, len(x), len(y))
    lx, ly = x.decode('utf-8', 'replace').splitlines(), y.decode('utf-8', 'replace').splitlines()
    shown = 0
    if len(lx) == len(ly):
        for i, (p, q) in enumerate(zip(lx, ly)):
            if p != q:
                k = next((j for j, (c, d) in enumerate(zip(p, q)) if c != d), min(len(p), len(q)))
                print("   line %d (%d/%d chars) at %d: %r | %r" % (i + 1, len(p), len(q), k, p[max(0, k - 60):k + 50], q[max(0, k - 60):k + 50]))
                shown += 1
                if shown == 4: break
    else:
        print("   lines", len(lx), len(ly))
