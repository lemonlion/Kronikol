from craft import *
names = ["Handles the message", "Rejects a bad message"]
A = "Orders.Tests"
d = W / "t7"
def withcall(p, body):
    doc = json.loads(p.read_text())
    for s in doc["features"][0]["scenarios"]:
        s["httpInteractions"] = [{"type": "Request", "method": "POST", "uri": "http://orders/messages", "serviceName": "Orders", "callerName": "Caller", "content": json.dumps({"a": body}), "requestResponseId": "1", "headers": {}},
                                 {"type": "Response", "method": "POST", "uri": "http://orders/messages", "serviceName": "Orders", "callerName": "Caller", "statusCode": "200", "content": json.dumps({"b": body}), "requestResponseId": "1", "headers": {}}]
    p.write_text(json.dumps(doc)); return p
old = withcall(report(d / "old", None, names, "PP", at(1, 5)), 1)
new = withcall(report(d / "new", A, names, "PP", at(1, 6)), 2)
new0 = withcall(report(d / "new0", None, names, "PP", at(1, 6)), 2)
print("=== the run diff"); tool(NEW, "query", "diff", old, new, show=6)
print("=== one body across the two runs"); tool(OLD, "query", "diff", old, new0, "--body", "s0/i0", show=8); tool(NEW, "query", "diff", old, new, "--body", "s0/i0", show=8)
# a report of ANOTHER project that has no suite, and this one's
other = report(d / "other", None, ["Handles the message", "Retries twice", "Refunds a payment"], "PPP", at(1, 5))
print("=== another project's old report beside this one's new one"); tool(OLD, "query", "diff", other, new, show=12); tool(NEW, "query", "diff", other, new, show=14)
