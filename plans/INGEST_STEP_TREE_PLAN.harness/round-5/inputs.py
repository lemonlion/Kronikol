"""The 29 written inputs of rounds 3 and 4 on each build: what every call reads, and whether ingest said that steps ran at once.
python -B inputs.py <out folder> <labels,comma>"""
import json, pathlib, sys
HARNESS = pathlib.Path(__file__).resolve().parent.parent
sys.path.insert(0, str(HARNESS / "round-4/tool")); sys.stdout.reconfigure(encoding="utf-8", errors="replace")
from inrun import each, text
out, labels = pathlib.Path(sys.argv[1]).resolve(), sys.argv[2].split(",")
source = (HARNESS / "round-3/adversarial/adv2.py").read_text(encoding="utf-8")
sys.argv = ["adv2.py", str(out), "a", "b", "c"]; g = {}
exec(source[:source.index("def run(args, cwd)")], g)
first = dict(g["C"]), dict(g["FLAGS"])
exec((HARNESS / "round-4/adversarial/more_cases.py").read_text(encoding="utf-8"), g)
cases, flags = {**first[0], **g["C"]}, {**first[1], **g["FLAGS"]}
def jobs(label):
    js = []
    for case, (tests, calls) in cases.items():
        d = out / case / label; d.mkdir(parents=True, exist_ok=True)
        for name, rows in (("tests.ndjson", tests), ("calls.ndjson", calls)):
            (d / name).write_text("\n".join(map(json.dumps, rows)) + "\n", encoding="utf-8")
        js += [dict(cwd=str(d), args=["ingest", str(d / "calls.ndjson"), "--tests", str(d / "tests.ndjson"), "-o", str(d / "rep"), *flags.get(case, [])], out=str(d / "ingest.txt")),
               dict(cwd=str(d), args=["query", "interactions", str(d / "rep"), "s0", "--json", "--max-bytes", "0"], out=str(d / "calls.txt"))]
    return js
each(jobs, out / "work", labels)
for case in cases:
    for label in labels:
        d = out / case / label; said = text(d / "ingest.txt")[1]
        reads = " ".join(f"{i['uri'].rsplit('/', 1)[1]}={i.get('stepPath') or '-'}" for i in json.loads(text(d / "calls.txt")[1])["items"] if str(i.get("type", "Request")).lower() != "response")
        print(f"{case:28} {label:8} {reads}" + ("   SAID: Steps ran at once" if "ran at once" in said else "") + ("   MALFORMED" if "malformed" in said else ""))
