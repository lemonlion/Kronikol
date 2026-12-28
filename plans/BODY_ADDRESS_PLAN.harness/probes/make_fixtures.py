"""Writes the reports the probes read: genuine 32-bit collisions between ordinary bodies (#239).

Usage: python make_fixtures.py <out dir>

Every collision is found, not faked: two families of ordinary bodies are hashed until a body of one shares the first
eight hex digits of its SHA-1 with a body of the other (about 65,536 of each gives one on average). Deterministic: the
bodies are numbered, so every run finds the same pairs.
"""
import base64
import gzip
import hashlib
import json
import os
import sys

FILL = "x" * 9000  # past ReportPayloads.Threshold (8,192), so the pair can be stored compressed


def sha(text):
    return hashlib.sha1(text.encode("utf-8")).hexdigest()


def collide(left, right, limit=400_000):
    """The first pair, one body of each family, that shares its first eight hex digits."""
    seen = {}
    for n in range(limit):
        seen.setdefault(sha(left(n))[:8], left(n))
    for n in range(limit):
        body = right(n)
        other = seen.get(sha(body)[:8])
        if other is not None and other != body:
            return other, body
    raise SystemExit("no pair found; raise the limit")


PAIRS = {
    # A request and a response with nothing in common, as in the issue: two lengths.
    "lengths": collide(lambda n: json.dumps({"orderId": f"ord-{n:07d}", "quantity": 3}, separators=(",", ":")),
                       lambda n: json.dumps({"paymentId": f"pay-{n:07d}", "status": "DECLINED",
                                             "reason": "insufficient funds", "amount": 12.5}, separators=(",", ":"))),
    # Two responses of one endpoint: the same length, so comparing lengths tells nothing.
    "same-length": collide(lambda n: json.dumps({"id": f"{n:08d}", "status": "APPROVED"}, separators=(",", ":")),
                           lambda n: json.dumps({"id": f"{n:08d}", "status": "DECLINED"}, separators=(",", ":"))),
    # Two statements, which route and the pairing of calls read a body for.
    "statements": collide(lambda n: f"SELECT * FROM orders WHERE id = {n}", lambda n: f"DELETE FROM carts WHERE id = {n}"),
}


def large_pair():
    """Two bodies past the threshold and of one length, so nothing in their wrappers but the end of $z tells them apart.
    Hashing 9 KB each time is the slow part, so the shared part is hashed once."""
    a_head, b_head = '{"fill":"' + FILL + '","kind":"orders","n":"', '{"fill":"' + FILL + '","kind":"refund","n":"'
    a_state, b_state = hashlib.sha1(a_head.encode()), hashlib.sha1(b_head.encode())
    seen = {}
    for n in range(300_000):
        h = a_state.copy()
        h.update(f'{n:07d}"}}'.encode())
        seen.setdefault(h.hexdigest()[:8], n)
    for n in range(300_000):
        h = b_state.copy()
        h.update(f'{n:07d}"}}'.encode())
        m = seen.get(h.hexdigest()[:8])
        if m is not None:
            return f'{a_head}{m:07d}"}}', f'{b_head}{n:07d}"}}'
    raise SystemExit("no large pair found")


PAIRS["large"] = large_pair()


def wrap(text, level=9):
    """A payload as ReportPayloads writes it. Another level gives other bytes for the same text, as another zlib does."""
    return {"$h": "b:" + sha(text)[:8], "$n": len(text.encode("utf-16-le")) // 2,
            "$z": base64.b64encode(gzip.compress(text.encode("utf-8"), level, mtime=0)).decode()}


def call(number, service, method, uri, request, response, category=None, status=200):
    rid = f"00000000-0000-0000-0000-{number:012d}"
    base = {"method": method, "uri": uri, "serviceName": service, "callerName": "test", "requestResponseId": rid,
            "stepPath": None}
    if category:
        base["dependencyCategory"] = category
    return [{**base, "type": "Request", "content": request},
            {**base, "type": "Response", "statusCode": status, "statusText": "OK", "content": response}]


def scenario(number, name, calls):
    return {"id": f"t{number}", "stableId": f"{number:016x}", "name": name, "result": "Passed", "durationSeconds": 1,
            "steps": [], "httpInteractions": [entry for c in calls for entry in c]}


def report(scenarios, version=1):
    return {"formatVersion": version, "kronikolVersion": "5.35.2", "suite": "probe", "startTime": "2026-12-27T10:00:00Z",
            "endTime": "2026-12-27T10:01:00Z", "features": [{"name": "Orders", "scenarios": scenarios}]}


def main(out):
    os.makedirs(out, exist_ok=True)

    def write(name, value):
        with open(os.path.join(out, name), "w", encoding="utf-8", newline="\n") as handle:
            json.dump(value, handle, ensure_ascii=False, indent=1)

    order, payment = PAIRS["lengths"]
    approved, declined = PAIRS["same-length"]
    select, delete = PAIRS["statements"]
    big_order, big_refund = PAIRS["large"]

    # s0 and s1 each hold one half of every pair, at the same call: i0/i1 the order, i2/i3 the status, i4/i5 the statement.
    def run(which):
        return report([
            scenario(0, "Order accepted", [
                call(1, "shop", "POST", "http://shop/orders", order, '{"ok":true}'),
                call(2, "bank", "GET", "http://bank/status", None, approved),
                call(3, "db", "QUERY", "sql://db/shop", select, "[]", "Sql")]),
            scenario(1, "Order refused", [
                call(4, "shop", "POST", "http://shop/orders", '{"orderId":"plain"}', payment),
                call(5, "bank", "GET", "http://bank/status", None, declined),
                call(6, "db", "QUERY", "sql://db/shop", delete, "[]", "Sql")])][:which])

    write("run.json", run(2))

    # Two runs of one scenario whose one response changed into a body with the same address.
    write("old.json", report([scenario(0, "Status", [call(1, "bank", "GET", "http://bank/status", None, approved)])]))
    write("new.json", report([scenario(0, "Status", [call(1, "bank", "GET", "http://bank/status", None, declined)])]))

    # Runs in which both bodies of the pair lie, so each needs more than eight digits there where old.json's needs eight:
    # the same response as old.json's, and the other one.
    for name, status, other in (("both-approved.json", approved, declined), ("both-declined.json", declined, approved)):
        write(name, report([scenario(0, "Status", [call(1, "bank", "GET", "http://bank/status", None, status)]),
                            scenario(1, "Other", [call(2, "bank", "GET", "http://bank/status", None, other)])]))

    # Payloads stored compressed (formatVersion 2): two bodies on one address, and one body compressed two ways and plain.
    write("wrapped.json", report([
        scenario(0, "Order", [call(1, "shop", "GET", "http://shop/big", None, wrap(big_order))]),
        scenario(1, "Refund", [call(2, "shop", "GET", "http://shop/big", None, wrap(big_refund))])], 2))
    # The plain one lies between the others, so joining the two forms has to put the three calls back in file order.
    write("one-body-three-ways.json", report([
        scenario(0, "Level 9", [call(1, "shop", "GET", "http://shop/big", None, wrap(big_order, 9))]),
        scenario(1, "Plain", [call(2, "shop", "GET", "http://shop/big", None, big_order)]),
        scenario(2, "Level 1", [call(3, "shop", "GET", "http://shop/big", None, wrap(big_order, 1))])], 2))

    # Wrappers Kronikol does not write: no $h, one that is no address, no $n. Each is the one body, beside the plain text.
    def odd(change):
        wrapper = wrap(big_order)
        change(wrapper)
        return wrapper
    write("odd-wrappers.json", report([
        scenario(0, "Plain", [call(1, "shop", "GET", "http://shop/big", None, big_order)]),
        scenario(1, "No hash", [call(2, "shop", "GET", "http://shop/big", None, odd(lambda w: w.pop("$h")))]),
        scenario(2, "No address", [call(3, "shop", "GET", "http://shop/big", None, odd(lambda w: w.update({"$h": "c118"})))]),
        scenario(3, "No length", [call(4, "shop", "GET", "http://shop/big", None, odd(lambda w: w.pop("$n")))])], 2))

    # Two scenarios that differ in one response alone, and one scenario that makes one call twice with two requests.
    write("one-difference.json", report([
        scenario(0, "Passes", [call(1, "bank", "GET", "http://bank/status", None, approved)]),
        scenario(1, "Fails", [call(2, "bank", "GET", "http://bank/status", None, declined)])]))
    write("twice.json", report([scenario(0, "Twice", [
        [call(1, "bank", "PUT", "http://bank/status", approved, None)[0]], [call(2, "bank", "PUT", "http://bank/status", declined, None)[0]]])]))

    # One run makes the SELECT then the DELETE, the next the DELETE then the SELECT: a pairing by statement crosses them over.
    def statements(first, second):
        return report([scenario(0, "Clean up", [call(1, "db", "QUERY", "sql://db/shop", first, '["first"]', "Sql"),
                                                call(2, "db", "QUERY", "sql://db/shop", second, '["second"]', "Sql")])])
    write("statements-old.json", statements(select, delete))
    write("statements-new.json", statements(delete, select))

    # A compressed payload cut short beside a whole one on its address.
    broken = wrap(big_refund)
    broken["$z"] = broken["$z"][:40]
    write("damaged.json", report([
        scenario(0, "Order", [call(1, "shop", "GET", "http://shop/big", None, wrap(big_order))]),
        scenario(1, "Refund", [call(2, "shop", "GET", "http://shop/big", None, broken)])], 2))

    # Two of them, on two addresses: nothing of either can be read, so what tells them apart is the address each carries.
    also_broken = {**wrap(big_order), "$h": "b:" + sha(declined)[:8], "$z": broken["$z"]}
    write("two-damaged.json", report([
        scenario(0, "Order", [call(1, "shop", "GET", "http://shop/big", None, wrap(big_order))]),
        scenario(1, "Refund", [call(2, "shop", "GET", "http://shop/big", None, broken)]),
        scenario(2, "Declined", [call(3, "bank", "GET", "http://bank/status", None, declined)]),
        scenario(3, "Damaged", [call(4, "bank", "GET", "http://bank/status", None, also_broken)])], 2))

    with open(os.path.join(out, "pairs.txt"), "w", encoding="utf-8", newline="\n") as handle:
        for name, (a, b) in PAIRS.items():
            short = [t if len(t) < 200 else f"{t[:12]}…{t[-40:]}" for t in (a, b)]
            handle.write(f"{name}\n  {sha(a)}  {len(a):>5} chars  {short[0]}\n  {sha(b)}  {len(b):>5} chars  {short[1]}\n")


if __name__ == "__main__":
    main(sys.argv[1])
