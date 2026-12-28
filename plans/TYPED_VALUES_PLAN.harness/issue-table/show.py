import json,sys
sys.path.insert(0,'../m')
from make import report
for v in ("v2","v3"):
    line=[l for l in open(v+".txt",encoding="utf-8") if l.startswith("ROWS ")]
    if not line: print(v,"no rows:",open(v+".txt",encoding="utf-8").read()[:600]); continue
    rows=json.loads(line[0][5:]); print("=====",v)
    by={}
    for r in rows: by.setdefault(r["rr"],{})[r["type"]]=r
    calls=[]
    for p in by.values():
        q,s=p["Request"],p.get("Response",{})
        print(q["method"]); print("   sent:",(q["content"] or "none")[:330]); print("   back:",(s.get("content") or "none")[:330])
        calls.append(("MongoDB",q["cat"],q["content"],s.get("content")))
    report(v+".json",calls)
