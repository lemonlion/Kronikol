"""Which scenario carries which verdict on a merge's labs page: python labs_verdicts.py <Combined.labs.html>..."""
import html, re, sys

NAMES = ["Place order", "Refund order", "Track order", "New scenario", "Old scenario", "Cancel order", "List orders"]
for path in sys.argv[1:]:
    text = open(path, encoding="utf-8").read()
    text = re.sub(r"<script.*?</script>|<style.*?</style>", "", text, flags=re.S)
    cells = [c.strip() for c in re.split(r"<[^>]+>", text)]
    cells = [html.unescape(c) for c in cells if c.strip()]
    print("##### " + "/".join(re.split(r"[\\/]", path)[-3:-1]))
    table = cells.index("Every scenario") if "Every scenario" in cells else 0
    for name in NAMES:
        at = next((i for i in range(table, len(cells)) if cells[i].endswith(name)), None)
        row = cells[at + 1:at + 5] if at is not None else []
        verdict = next((c for c in row if re.fullmatch(r"[a-z-]+", c)), "not in the run")
        why = next((c for c in row if " " in c), "")
        print(f"{name:14} {verdict:18} {why}")
    for heading in ("Absent since the previous run", "New dependencies"):
        if heading in cells:
            i = cells.index(heading)
            print(f"{heading}: {' '.join(cells[i + 1:i + 5])}"[:120])
