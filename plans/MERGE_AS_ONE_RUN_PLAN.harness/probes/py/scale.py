# a mergeable shard by hand: n services, each called by the tests and calling k things of its own and its neighbours. usage: scale.py <n> <k> <out.json>
import json, sys
n, k, out = int(sys.argv[1]), int(sys.argv[2]), sys.argv[3]
kinds = [("DB", "SqlServer", ["Insert", "Select", "Update"]), ("Cache", "Redis", ["Get (Hit)", "Get (Miss)", "Set"]), ("Events", "MessageQueue", ["Publish"])]
rows, calls = [], []
def edge(a, b, protocol, methods, category, scenario):
    rows.append({"caller": a, "service": b, "protocol": protocol, "methods": methods, "callCount": 12, "testCount": 5, "dependencyCategory": category})
    calls.append((a, b, category, scenario))
for i in range(n):
    s = f"Service {i:02}"
    edge("Caller", s, "HTTP", ["GET", "POST"], None, i)
    for j in range(k):
        if j < 3: kind, cat, m = kinds[j]; edge(s, f"{s} {kind}", cat, m, cat, i)
        else: edge(s, f"Service {(i + j) % n:02}", "HTTP", ["GET"], None, i)
features = [{"name": f"Service {i:02} management", "scenarios": [{"id": f"t{i}", "name": f"Works {i}", "result": "Passed", "durationSeconds": 0.1, "diagrams": [], "httpInteractions": [
    {"type": "Request", "method": "GET", "uri": "http://x/y", "serviceName": b, "callerName": a, "dependencyCategory": c, "traceId": f"{e:08x}-0000-0000-0000-000000000001", "requestResponseId": f"{e:08x}-0000-0000-0000-000000000002", "metaType": "Default", "headers": []}
    for e, (a, b, c, sc) in enumerate(calls) if sc == i]}]} for i in range(n)]
json.dump({"formatVersion": 1, "mergeableFormatVersion": 1, "kronikolVersion": "5.35.2", "suite": "Scale", "startTime": "2026-12-27T10:00:00Z", "endTime": "2026-12-27T10:01:00Z", "features": features, "componentRelationships": rows}, open(out, "w"))
print(n, "services,", len(rows), "connections")
