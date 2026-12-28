# element-level difference of two plain pages, scripts and styles left out unless --all. usage: difftok.py a.html b.html [--all]
import sys, re
from collections import Counter
sys.stdout.reconfigure(encoding="utf-8")
def toks(p):
    t = open(p, encoding="utf-8").read()
    if "--all" not in sys.argv:
        t = re.sub(r"<style.*?</style>", "<style/>", t, flags=re.S)
        t = re.sub(r"<script(?![^>]*application/json)[^>]*>.*?</script>", "<script/>", t, flags=re.S)
    return Counter(x.strip() for x in re.split(r"(?=<)|\n", t) if x.strip())
a, b = toks(sys.argv[1]), toks(sys.argv[2])
for name, d in (("only in " + sys.argv[1].split("/")[-3 if "/" in sys.argv[1] else 0], a - b), ("only in second", b - a)):
    print("==", name, sum(d.values()))
    for t, c in d.most_common(60): print(f"  {c:3} {t[:260]}")
