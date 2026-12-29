from craft import *
import shutil, contextlib, io
with contextlib.redirect_stdout(io.StringIO()):
    import t4b as b
A, names, rn, r0 = b.A, b.names, b.rn, b.r0
d = W / "t5"; shutil.rmtree(d, ignore_errors=True); d.mkdir(parents=True)
def mergeable(p, dest):
    doc = json.loads(p.read_text()); f = doc.pop("features"); doc.pop("formatVersion"); doc["mergeableFormatVersion"] = 1; doc["componentRelationships"] = []; doc["features"] = f
    dest = d / dest; dest.parent.mkdir(parents=True, exist_ok=True); dest.write_text(json.dumps(doc)); return dest
def merge(which, srcs, led, tag, show=30):
    out = d / tag; out.mkdir(exist_ok=True)
    rc, text = tool(which, "merge", *srcs, "-o", out / "m.html", "--history", led, quiet=True)
    for line in text.splitlines():
        if "istory" in line or "rror" in line or "suite" in line.lower() or "Failed" in line: print("     " + line[:240])
    for f in out.glob("Failures.md"):
        for line in f.read_text(encoding="utf-8").splitlines():
            if "istory" in line or "failing" in line or "broke" in line: print("     Failures.md: " + line[:240])
if __name__ == "__main__":
    print("(a) one project: its first run on the new version recorded (own line in the ledger, old ids on it), then merged")
    merge(OLD, [mergeable(b.rep0, "a0.json")], b.led0, "a-old")
    merge(NEW, [mergeable(b.rep, "a1.json")], b.led, "a-new")
