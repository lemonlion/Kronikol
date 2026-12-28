"""Older published tools reading a ledger as it is written now and in the smaller lines.

usage: oldtools.py TOOLS WHOLE THIN   TOOLS holds one folder a version, as dotnet tool install --tool-path TOOLS/<version> leaves it
"""
import json, os, subprocess, sys, concurrent.futures as cf
TOOLS, WHOLE, THIN = sys.argv[1:4]
def read(version, ledger, suite):
    env = {**os.environ, "DOTNET_ROLL_FORWARD": "Major", "KRONIKOL_HISTORY": ""}
    r = subprocess.run([f"{TOOLS}/{version}/kronikol.exe", "query", "history", "--history", ledger, "--suite", suite, "--json", "--limit", "100000"],
                       capture_output=True, text=True, encoding="utf-8", env=env)
    return r.returncode, r.stdout, r.stderr
def rows(out):
    doc = json.loads(out)
    items = doc.get("items") or doc.get("rows") or []
    head = doc.get("history") or (doc.get("data") or {}).get("history")
    return doc, items, head
def check(job):
    v, suite = job
    a, b = read(v, WHOLE, suite), read(v, THIN, suite)
    if a[0] or b[0]:
        return f"{v} {suite}: exit {a[0]} / {b[0]}: {(a[2] or b[2])[:300]}"
    da, ia, ha = rows(a[1]); db, ib, hb = rows(b[1])
    drop = lambda r: {k: x for k, x in r.items() if k not in ("feature", "scenario", "evidence", "newCalls", "goneCalls", "ledger")}
    same = len(ia) == len(ib) and all(drop(x) == drop(y) for x, y in zip(ia, ib))
    counts = (ha or {}).get("counts") == (hb or {}).get("counts") and (ha or {}).get("summary") == (hb or {}).get("summary")
    notes = [l for l in b[2].splitlines() if l.startswith("!")] + [n for n in (db.get("notes") or []) if n not in (da.get("notes") or [])]
    return f"{v} {suite}: {len(ia)} rows, the same but for names: {same}; summary the same: {counts} ({(ha or {}).get('summary')}); notes with the smaller lines: {notes}"
jobs = [(v, s) for v in ("3.26.0", "4.20.0", "5.14.0", "5.28.2", "5.35.2", "5.36.3", "5.37.0") for s in ("xunit-in-memory", "bddfy-in-docker")]
with cf.ThreadPoolExecutor(4) as pool:
    for line in pool.map(check, jobs): print(line)
