"""What a ledger's bytes are, by kind of line, by member, and what the file compresses to.

usage: composition.py LEDGER...
Sizes are of the bytes as written (UTF-8, one line each, the newline counted with its line).
"""
import collections
import datetime
import gzip
import json
import sys
import compression.zstd as zstd


def member_bytes(line, obj):
    """The bytes each top-level member of a line takes, name, colon and comma included."""
    out = collections.Counter()
    for name, value in obj.items():
        out[name] = len(json.dumps(value, separators=(",", ":"), ensure_ascii=True).encode()) + len(name) + 4
    return out


def main(path):
    raw = open(path, "rb").read()
    lines = [l for l in raw.split(b"\n") if l]
    kinds, count = collections.Counter(), collections.Counter()
    members = {"run": collections.Counter(), "roster": collections.Counter()}
    suites = collections.defaultdict(lambda: collections.Counter())
    firsts, lasts = {}, {}
    callset_total = callset_distinct = 0
    bridge_lines = 0
    for l in lines:
        o = json.loads(l)
        t = o["t"]
        kinds[t] += len(l) + 1
        count[t] += 1
        if t in members:
            members[t].update(member_bytes(l, o))
            s = suites[o.get("suite")]
            s[t] += 1
            s[t + "_bytes"] += len(l) + 1
            if t == "run":
                s["scenarios"] = max(s["scenarios"], len(o["results"]))
                firsts.setdefault(o.get("suite"), o["at"])
                lasts[o.get("suite")] = o["at"]
                if "bridge" in o:
                    bridge_lines += 1
                if o.get("callSets"):
                    whole = [json.dumps(c, separators=(",", ":")) for c in o["callSets"]]
                    callset_total += len(whole)
                    callset_distinct += len(set(whole))
    print(f"== {path}: {len(raw):,} bytes, {len(lines):,} lines")
    for t, b in kinds.most_common():
        print(f"  {t:8} {count[t]:6,} lines {b:13,} bytes {100 * b / len(raw):5.1f}%  mean {b // count[t]:,}")
    for t in ("run", "roster"):
        print(f"  members of the {t} lines:")
        total = sum(members[t].values())
        for name, b in members[t].most_common(16):
            print(f"    {name:14} {b:13,} {100 * b / total:5.1f}%")
    print(f"  run lines with a bridge: {bridge_lines}")
    if callset_total:
        print(f"  call sets: {callset_total:,} positions, {callset_distinct:,} distinct within their line ({100 * callset_distinct / callset_total:.1f}%)")
    days = (datetime.datetime.fromisoformat(max(lasts.values()).replace("Z", "+00:00"))
            - datetime.datetime.fromisoformat(min(firsts.values()).replace("Z", "+00:00"))).total_seconds() / 86400
    print(f"  {min(firsts.values())} to {max(lasts.values())}: {days:.1f} days, {len(raw) / days / 1e6:.2f} MB a day, "
          f"{count['run'] / days:.1f} run lines a day; 100 MiB is {(104857600 - len(raw)) / (len(raw) / days):.0f} days away at that rate")
    print(f"  gzip -6 {len(gzip.compress(raw, 6)):,}   zstd -3 {len(zstd.compress(raw, level=3)):,}")
    print(f"  suites: {len(suites)}")
    for name, s in sorted(suites.items(), key=lambda p: -p[1]["run_bytes"])[:24]:
        print(f"    {str(name)[:46]:46} runs {s['run']:4} ({s['run_bytes']:11,} B) rosters {s['roster']:3} ({s['roster_bytes']:10,} B) scenarios <= {s['scenarios']}")


for p in sys.argv[1:]:
    main(p)
