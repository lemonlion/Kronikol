"""fold-pairs.py <work folder>: fifteen calls, each as a wire capturer and as a span writes it, 200 ms apart, as an ingest feed (feed.ndjson) and its
test (tests.jsonl). Ten pairs are one call in two forms and five are two calls, so a fold that reads both forms draws 20."""
import json, os, sys
W = sys.argv[1]; os.makedirs(W, exist_ok=True)
rows = [  # the wire's text, the span's, whether they are one call
    ("http://shop/products/a b", "http://shop/products/a%20b", True), ("http://shop/products/café", "/products/caf%C3%A9", True),
    ("/orders/7 ", "/orders/7%20", True), ("aws_sqs://broker/orders queue", "aws-sqs://broker/orders%20queue", True),
    ("//shop/items/1 2", "http://shop/items/1%202", True), ("redis://db0/user:7 ", "redis://db0/user:7%20", True),
    ("mongodb:///shop/Order Lines", "mongodb:///shop/Order%20Lines", True), ("http://shop/a//b", "/a//b", True),
    ("trial", "mongodb:///db/Trial", True), ("http://shop/p/%E2%82%AC", "http://shop/p/€", True),
    ("/a//b", "/c//d", False), ("http://shop/f/a%2Fb", "http://shop/f/a/b", False), ("http://shop/g/x", "http://shop/g/x%20", False),
    ("http://shop/h/a%20b", "http://shop/h/a%2520b", False), ("", "/only", False)]
out = []
for i, (wire, span, _) in enumerate(rows):
    at = lambda ms: f"2026-12-27T10:00:{(i*200+ms)//1000:02d}.{(i*200+ms)%1000:03d}Z"
    base = {"method": "GET", "serviceName": "shop", "callerName": "web", "testId": "t1"}
    w = dict(base, uri=wire, requestResponseId=f"w{i}", capturedBy="wire")
    s = dict(base, uri=span, requestResponseId=f"s{i}", capturedBy="span", activitySpanId=f"{i+1:016x}")
    out += [dict(w, type="Request", timestamp=at(0)), dict(w, type="Response", statusCode="200", content="{}", timestamp=at(100)),
            dict(s, type="Request", timestamp=at(2)), dict(s, type="Response", statusCode="200", timestamp=at(98))]
with open(os.path.join(W, "feed.ndjson"), "w", encoding="utf-8", newline="\n") as f:
    f.write("\n".join(json.dumps(o, ensure_ascii=False) for o in out) + "\n")
with open(os.path.join(W, "tests.jsonl"), "w", newline="\n") as f:
    f.write('{"event":"start","testId":"t1","testName":"Buys","timestamp":"2026-12-27T10:00:00Z"}\n'
            '{"event":"end","testId":"t1","status":"passed","timestamp":"2026-12-27T10:00:09Z"}\n')
print("calls there are:", sum(1 if one else 2 for *_, one in rows))
