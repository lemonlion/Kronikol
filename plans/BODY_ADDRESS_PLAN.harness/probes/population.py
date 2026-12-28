"""What real reports' bodies look like: how many are distinct, how often two of them have one length, and whether two of them
share an 8-digit address. Each report alone, then all of them as one merged report would hold them.

Usage: python population.py <query.py> <TestRunReport.krkl or .json>...
"""
import collections
import hashlib
import importlib.util
import os
import sys

sys.dont_write_bytecode = True  # query.py is imported from the template folder, which must stay clean
spec = importlib.util.spec_from_file_location("query", sys.argv[1])
query = importlib.util.module_from_spec(spec)
spec.loader.exec_module(query)


def bodies(path):
    _, report = query.load(path)
    found = [i["content"] for s in query.scenarios(report) for i in s.get("httpInteractions") or [] if isinstance(i.get("content"), str)]
    return report.get("kronikolVersion", "").split("+")[0], found


def describe(name, count, distinct):
    n = len(distinct)
    pairs = n * (n - 1) / 2 or 1
    same = sum(c * (c - 1) / 2 for c in collections.Counter(map(len, distinct)).values()) / pairs
    by = collections.defaultdict(set)
    for body in distinct:
        whole = hashlib.sha1(body.encode("utf-8")).hexdigest()
        by[whole[:8]].add(whole)
    shared = sum(len(x) > 1 for x in by.values())
    large = sum(len(b) >= 8192 for b in distinct)
    return (f"{name:<28} {count:>7,} bodies {n:>7,} distinct  one length: {same:6.2%} of pairs  8,192 characters or more: {large:>3}  "
            f"shared addresses: {shared} (expected {n * n / 2 ** 33:.4f})")


together, total = set(), 0
for path in sys.argv[2:]:
    version, found = bodies(path)
    print(describe(os.path.basename(os.path.dirname(path)) or os.path.basename(path), len(found), set(found)) + f"  {version}")
    together |= set(found)
    total += len(found)
if len(sys.argv) > 3:
    print(describe("all of them, merged", total, together))
