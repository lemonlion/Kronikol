"""Grades ways of giving a downstream call to a test, against the test it really belongs to (#181).

Input: decoded TestRunReport.json files of in-process runs, where every call's true scenario is known. The calls the test
made into the service under test keep their test, as an HTTP tap reads it off a header. Every call the service made has its
test hidden, as a database tee records it. A background call belongs to no test, so giving it one is wrong.
"""
import json, sys, collections
from datetime import datetime, timedelta

SUT = "Breakfast Provider"
def at(s):
    s = s.replace("Z", "+00:00")
    head, _, tail = s.partition("+")
    if "." in head:
        a, b = head.split("."); head = a + "." + (b + "000000")[:6]
    return datetime.fromisoformat(head + "+" + tail).timestamp()

def calls(items, truth):
    by = {}
    for i in items:
        slot = by.setdefault(i["requestResponseId"], [None, None])
        slot[0 if i["type"] == "Request" else 1] = i
    for q, a in by.values():
        if q is None or not q.get("timestamp"): continue
        t = at(q["timestamp"]); u = at(a["timestamp"]) if a and a.get("timestamp") else t
        yield dict(caller=q["callerName"], service=q["serviceName"], t=t, u=max(t, u), truth=truth, answered=a is not None)

def load(path):
    r = json.load(open(path, encoding="utf-8-sig"))
    windows, cs = {}, []
    for f in r["features"]:
        for s in f["scenarios"]:
            if not s.get("endedAt"): continue
            e = at(s["endedAt"]); windows[s["id"]] = (e - (s.get("durationSeconds") or 0), e)
            cs += calls(s.get("httpInteractions", []), s["id"])
    bg = r.get("background") or {}
    items = bg.get("interactions") if isinstance(bg, dict) else None
    cs += calls(items or [], None)
    return windows, cs

def grade(name, windows, cs):
    own = [c for c in cs if c["service"] == SUT and c["caller"] == "Caller" and c["truth"] and c["answered"]]
    down = [c for c in cs if c["caller"] == SUT]
    rules = collections.OrderedDict((k, collections.Counter()) for k in ["only one window", "latest window", "latest request in flight", "only one test's request in flight"])
    seats = collections.Counter(); contested = collections.Counter()
    for c in down:
        held = [(w[0], i) for i, w in windows.items() if w[0] <= c["t"] <= w[1]]
        inside = [p for p in own if p["t"] <= c["t"] and p["u"] >= c["u"]]
        tests = {p["truth"] for p in inside}
        open_now = [p for p in own if p["t"] <= c["t"] <= p["u"]]
        given = {
            "only one window": held[0][1] if len(held) == 1 else None,
            "latest window": max(held)[1] if held else None,
            "latest request in flight": max(open_now, key=lambda p: p["t"])["truth"] if open_now else None,
            "only one test's request in flight": next(iter(tests)) if len(tests) == 1 else None,
        }
        n = len(held); seats["0" if n == 0 else "1" if n == 1 else "2-4" if n < 5 else "5+"] += 1
        for k, g in given.items():
            verdict = "left" if g is None else "right" if g == c["truth"] else "wrong"
            rules[k][verdict] += 1
            if k == "only one test's request in flight" and n > 1:
                contested[verdict + ("" if c["truth"] else " (background)")] += 1
    nobody = sum(1 for c in down if c["truth"] is None)
    print(f"{name}: {len(windows)} tests, {len(own)} own calls, {len(down)} downstream calls ({nobody} background); test windows holding a call: {dict(sorted(seats.items()))}")
    for k, v in rules.items():
        print(f"   {k:36} right {v['right']:4}  wrong {v['wrong']:4}  left {v['left']:4}")
    print(f"   of the calls inside two or more windows, the last rule: {dict(contested)}")

if __name__ == "__main__":
  for p in sys.argv[1:]:
    grade(p.replace("\\", "/").split("/")[-1][:-5], *load(p))
