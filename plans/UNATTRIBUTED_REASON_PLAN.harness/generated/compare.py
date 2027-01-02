"""What R1 and R2 change in an ingest, and whether what they say is so, on the captures Program.cs wrote.
usage: compare.py <release.jsonl> <prototype.jsonl> [<#179's unchanged/compare.py>]

Two checks:
1. Nothing differs but what the plan says does (3.3, 3.4): the end of the two lines, the option they name, the number of the line that
   names a contest, and a start-up kept under the tap's own id. Anything else is printed as UNEXPLAINED.
2. What they say is right. Why each record has no test, and every figure, is worked out here again from the documentation, on the
   reading of the ingest's rules that #179's session wrote for its own release. That class is taken from its file as it stands.
"""
import json, pathlib, re, sys
from collections import Counter

here = pathlib.Path(__file__).resolve().parent
theirs = pathlib.Path(sys.argv[3]) if len(sys.argv) > 3 else here / "../../ATTRIBUTION_COUNTS_PLAN.harness/unchanged/compare.py"
source = theirs.read_text(encoding="utf-8")
exec(source[source.index("class Reading:"):source.index("seen, unexplained, wrong")])

before, after = ([json.loads(l) for l in open(p, encoding="utf-8")] for p in sys.argv[1:3])
assert len(before) == len(after) and before, "both files hold the same captures"
CONTESTED = re.compile(r"^Other: (\d+) interaction record\(s\) matched the claims of more than one.*$")
SPLIT = r"(?:, ([1-9]\d*) made during tests(?: \(([1-9]\d*) claimed by more than one test\))?)?\.$"
DROPPED = re.compile(r"^DroppedUnattributed: (\d+) unattributed interaction record\(s\) dropped by (DropUnattributed|DropUnattributedWhen|DropUnattributed and DropUnattributedWhen)" + SPLIT)
LEFT = re.compile(r"^UnattributedInteractions: (\d+) interaction record\(s\) could not be attributed to a test" + SPLIT)
START_UP = "the start-up's own"


def line(run, pattern):
    """The figures of the one line a pattern reads, or none: the number, how many were made during tests, how many contested."""
    found = [m.groups() for d in run["diagnostics"] if (m := pattern.match(d))]
    assert len(found) <= 1, found
    return found[0] if found else None


def figures(groups, first=1):
    return (0, 0, 0) if groups is None else (int(groups[0]), int(groups[first] or 0), int(groups[first + 1] or 0))


class Reasons(Reading):
    """The rules as documented, with the start-up's records left alone, and why each record has no test."""

    def __init__(self, run):
        o = run["options"]
        began = {}
        for r in run["records"]:
            if r["pair"] and r["at"] is not None:
                began[r["pair"]] = min(began.get(r["pair"], r["at"]), r["at"])
        when = {r["key"]: began.get(r["pair"], r["at"]) if r["pair"] else r["at"] for r in run["records"]}
        # The run window begins at -2,000 ms and the start-up window is all before it.
        self.start_up = {k for k, at in when.items() if o["setup"] is not None and at is not None and at < -2000}
        super().__init__({**run, "records": [{**r, "test": START_UP} if r["key"] in self.start_up else r for r in run["records"]]})
        # A record that carries the start-up's id is the start-up's, unless its tap writes that id on what it cannot name.
        self.tests = self.tests + [{"id": START_UP}] + ([{"id": o["setup"]}] if o["setup"] not in (None, o["fallback"]) else [])
        self.by_key = {r["key"]: r for r in self.records}
        self.claimed, self.contested = self.claims_pass()
        self.contested_calls = {self.by_key[k]["pair"] for k in self.contested if self.by_key[k]["pair"]}

    def reason(self, key, test):
        r = self.by_key[key]
        call = self.call_of(r)
        if self.outside(r):
            return "OutsideAnyTest"
        if not self.nobody(test):
            return "UnknownTest"
        if r["pair"] in self.contested_calls if r["pair"] else key in self.contested:
            return "Contested"
        return "NoTimestamp" if call["at"] is None else "DuringTests"

    def call_of(self, r):
        return self.first.get(r["pair"], r) if r["type"] == "Response" and r["pair"] else r

    def outside(self, r):
        """Whether the record's call was made while no test ran."""
        made = self.call_of(r)["at"]
        return made is not None and not self.running(made)

    def contested_line(self):
        """The records that the claims left without a test, of the calls two tests claimed by either half and that were made while one ran."""
        return sum(self.nobody(self.claimed[r["key"]]) and not self.outside(r) and (r["pair"] in self.contested_calls if r["pair"] else r["key"] in self.contested) for r in self.records)


def split(reasons):
    contested = sum(r == "Contested" for r in reasons)
    return len(reasons), contested + sum(r == "DuringTests" for r in reasons), contested


seen, why, unexplained, wrong = Counter(), Counter(), [], []
for old, new in zip(before, after):
    n, o = new["n"], new["options"]
    assert {k: old[k] for k in ("n", "options", "tests", "records")} == {k: new[k] for k in ("n", "options", "tests", "records")}, f"{n}: other input"
    rules, by_key = Reasons(new), {r["key"]: r for r in new["records"]}
    pairs = Counter((r["pair"], r["type"]) for r in new["records"] if r["pair"])
    shared = any(c > 1 for c in pairs.values())
    # The start-up window has the id its tap writes on what it cannot name, whether or not it kept anything.
    joined = o["setup"] is not None and o["setup"] == o["fallback"]
    now = {a["key"]: a for a in new["after"]}
    seen["captures"] += 1
    seen["captures with a start-up window"] += o["setup"] is not None
    seen["captures with a start-up window under the tap's own id"] += joined
    seen["records of a start-up"] += len(rules.start_up)

    # 1. What differs, and why.
    def rest(run):
        return [d for d in run["diagnostics"] if not (CONTESTED.match(d) or DROPPED.match(d) or LEFT.match(d))]
    was = (old["after"], old["asked"], old["setupRecords"], rest(old), figures(line(old, DROPPED), 2)[0], figures(line(old, LEFT))[0])
    is_ = (new["after"], new["asked"], new["setupRecords"], rest(new), figures(line(new, DROPPED), 2)[0], figures(line(new, LEFT))[0])
    if was != is_:
        if joined:
            seen["captures that change as a start-up under the tap's own id is left alone"] += 1
        else:
            unexplained.append((n, o, [(a, b) for a, b in zip(was, is_) if a != b]))
    if (line(old, DROPPED) or line(old, LEFT)) and any(figures(line(old, p), f)[1] for p, f in ((DROPPED, 2), (LEFT, 1))):
        unexplained.append((n, "the release splits a line"))
    if (dropped_line := line(new, DROPPED)) is not None:
        named = {0: "DropUnattributed", 1: "DropUnattributedWhen", 2: "DropUnattributed and DropUnattributedWhen"}[o["arm"]]
        if dropped_line[1] != named:
            wrong.append((n, "the option named", dropped_line[1], named))

    # 2. Why each record has no test, as the new option was told.
    told = {k: v.split("|", 1) for k, v in new["reasons"].items()}
    for key, (reason, test) in told.items():
        why[reason] += 1
        if key in rules.start_up:
            wrong.append((n, "asked about the start-up", key, o))
        elif reason != rules.reason(key, test):
            wrong.append((n, "the reason", by_key[key], reason, rules.reason(key, test), o))

    # Every record that was asked about, by either option, or by neither where the replayed records say the same.
    asked = {**{k: t for k, (_, t) in told.items()}, **new["asked"]}
    if o["drop"] == "null" and o["arm"] == 0:
        asked = None if o["fold"] else {k: a["test"] for k, a in now.items() if k not in rules.start_up and rules.nobody(a["test"])}
    if asked is not None:
        def taken(key):
            return o["drop"] == "all" or (o["drop"] == "redis" and by_key[key]["service"] == "redis")
        dropped = {k: rules.reason(k, t) for k, t in asked.items() if taken(k)}
        # The half that goes with its partner is counted with its call. Where two calls share a pair id, the first of them that the rule
        # took says which: the first in the file, or by time once a merge has sorted the list.
        by_pair = {}
        for r in sorted(new["records"], key=lambda r: -10**9 if r["at"] is None else r["at"]) if o["merge"] else new["records"]:
            if r["key"] in dropped and r["pair"]:
                by_pair.setdefault(r["pair"], dropped[r["key"]])
        partners = {r["key"]: by_pair[r["pair"]] for r in new["records"] if r["pair"] in by_pair and r["key"] not in dropped and r["key"] not in rules.start_up}
        want = split([*dropped.values(), *partners.values()])
        got = figures(line(new, DROPPED), 2)
        # A span whose twin took it over has left the list, and here it looks like a half that went with its partner.
        merged_away = sum(by_key[k]["by"] == "span" for k in partners) if o["merge"] else 0
        if got != want and want[0] - merged_away <= got[0] < want[0]:
            seen["captures whose dropped line the reading only bounds"] += 1
        elif got != want:
            wrong.append((n, "the dropped line", got, want, "shared pair ids" if shared else "", o))
        left = [rules.reason(k, t) for k, t in asked.items() if rules.nobody(t) and k not in dropped and k not in partners]
        if (got := figures(line(new, LEFT))) != split(left):
            wrong.append((n, "the unattributed line", got, split(left), "shared pair ids" if shared else "", o))
        seen["captures whose two lines were checked"] += 1
        seen["records dropped"] += want[0]
        seen["records dropped that were made during tests"] += want[1]
        seen["records left"] += len(left)
        seen["records left that were made during tests"] += split(left)[1]

    number, expected = figures(line(new, CONTESTED) and (*line(new, CONTESTED), None, None))[0], rules.contested_line() if o["claims"] else 0
    if number != expected:
        wrong.append((n, "the contested line", number, expected, "shared pair ids" if shared else "", o))
    earlier = figures(line(old, CONTESTED) and (*line(old, CONTESTED), None, None))[0]
    seen["captures where the contested line now counts the request of a contested answer"] += number != earlier
    # It says less only of calls made before any test, whose answers it used to count.
    before_any = sum(rules.outside(r) and r["key"] in rules.contested for r in new["records"])
    seen["captures where the contested line no longer counts the answer to a call made before any test"] += before_any > 0
    if number < earlier - before_any and not joined:
        unexplained.append((n, "the contested line went down", earlier, number, before_any))

    for key, a in now.items():
        if key in rules.start_up and (a["test"], a["phase"]) != (o["setup"], "Setup"):
            wrong.append((n, "the start-up", key, a["test"], a["phase"], o))

    # Where the captures that merge nothing file each record, by the reading.
    if not o["merge"]:
        filed = rules.window_pass(rules.claimed)
        gone, attempts = rules.left_out(filed)
        seen["captures filed by the reading"] += 1
        if set(now) != set(by_key) - gone - attempts:
            wrong.append((n, "left out", sorted(set(by_key) - set(now)), sorted(gone | attempts), o))
        ids = {t["id"] for t in new["tests"]}
        for key, a in now.items():
            want = filed[key]
            if key in rules.start_up:
                want = o["setup"]
            elif want == o["setup"] and o["setup"] != o["fallback"]:
                pass
            elif rules.nobody(want):
                want = "outside" if o["fold"] else ("" if not want.strip() else want)
            elif o["fold"] and want not in ids:
                want = "outside"
            if a["test"] != want:
                wrong.append((n, "filed", key, a["test"], want, o))

for what, count in sorted(seen.items()):
    print(f"{count:7}  {what}")
print("  asked about, by reason: " + ", ".join(f"{r} {c}" for r, c in sorted(why.items())))
print(f"{len(unexplained):7}  UNEXPLAINED differences")
for u in unexplained[:5]:
    print("        ", str(u)[:1100])
print(f"{len(wrong):7}  places where the prototype and the reading disagree: {dict(Counter((w[1], *(x for x in w[2:] if x == 'shared pair ids')) for w in wrong))}")
kinds = Counter()
for w in wrong:
    kinds[w[1]] += 1
    if kinds[w[1]] <= 3:
        print("        ", str(w)[:1100])
sys.exit(1 if unexplained or wrong else 0)
