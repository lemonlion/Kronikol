"""Explains every difference between the release before #179's change and the change, on the captures unchanged/Program.cs wrote.
usage: compare.py <before.jsonl> <after.jsonl>

Two checks:
1. Nothing differs but what the plan says does (5.5 and 11): the ExclusiveOnly line's number, the contested line's, a contested call's
   response, a call made between a retried test's attempts, what follows from where those are filed, and how a test id of white space is
   read. Anything else is printed as UNEXPLAINED.
2. The changed version is right by itself. A reading of the rules written here from their documentation, in another language and from
   none of the passes' code, says where every record of the captures that merge nothing ends, which are left out, and what the lines say.
"""
import json, re, sys
from collections import Counter

before, after = ([json.loads(l) for l in open(p, encoding="utf-8")] for p in sys.argv[1:3])
assert len(before) == len(after) and before, "both files hold the same captures"
EXCLUSIVE = re.compile(r"^Other: WindowAttribution ExclusiveOnly: (\d+) interaction")
CONTESTED = re.compile(r"^Other: (\d+) interaction record\(s\) matched the claims of more than one")
DROPPED = re.compile(r"^DroppedUnattributed: (\d+) ")
LEFT = re.compile(r"^UnattributedInteractions: (\d+) interaction record\(s\) could not be attributed")
EARLIER = re.compile(r"^Other: (\d+) interaction record\(s\) of earlier attempts of retried tests left out")
ORPHANS = re.compile(r"^UnattributedInteractions: \d+ calls? carried a test id that no scenario")


def number(run, line):
    found = [int(m.group(1)) for d in run["diagnostics"] if (m := line.match(d))]
    assert len(found) <= 1, found
    return found[0] if found else 0


class Reading:
    """The rules as documented, on one capture."""

    def __init__(self, run):
        self.o, self.records, self.tests = run["options"], run["records"], run["tests"]
        starts, ends, last, claims, order = {}, {}, {}, {}, []
        for t in run["tests"]:
            if t["id"] not in last:
                order.append(t["id"])
            last[t["id"]] = max(last.get(t["id"], t["at"]), t["at"])
            if t["ev"] == "start":
                starts[t["id"]] = min(starts.get(t["id"], t["at"]), t["at"])
                claims.setdefault(t["id"], []).extend(t["claims"] or [])
            if t["ev"] == "end":
                ends[t["id"]] = max(ends.get(t["id"], t["at"]), t["at"])
        # Until this change a test had one window, from its first start to its last end.
        self.one_each = [(i, starts[i], max(starts[i], ends.get(i, last[i]))) for i in order]
        # Now an attempt has one. A start opens the next when it comes after the attempt's last end, by its time and in the file.
        self.windows = []
        for test in order:
            happened = sorted(((t["at"], n, t["ev"]) for n, t in enumerate(run["tests"]) if t["id"] == test))
            place, attempts = min(n for _, n, _ in happened), []
            for at, n, ev in happened:
                if ev == "start" and (not attempts or (attempts[-1]["end"] is not None and n > attempts[-1]["ended"])):
                    attempts.append({"start": at, "end": None, "seen": at, "place": n if attempts else place, "ended": -1})
                attempts[-1]["seen"] = at
                if ev == "end":
                    attempts[-1]["end"] = at
                    attempts[-1]["ended"] = n
            self.windows += [(test, w["start"], w["seen"] if w["end"] is None else w["end"], claims[test], w["place"]) for w in attempts]
        self.windows.sort(key=lambda w: w[4])
        # Every start opens an attempt for what is left out: the calls made before a test's last one.
        self.last_start = {i: max(t["at"] for t in run["tests"] if t["id"] == i and t["ev"] == "start")
                           for i in order if sum(t["id"] == i and t["ev"] == "start" for t in run["tests"]) > 1}
        self.first = {}
        for r in self.records:
            if r["type"] == "Request" and r["pair"]:
                self.first.setdefault(r["pair"], r)

    def nobody(self, test):
        return not test.strip() or (self.o["fallback"] is not None and test == self.o["fallback"])

    def holding(self, at):
        return [] if at is None else [w for w in self.windows if w[1] <= at <= w[2]]

    def running(self, at):
        return {w[0] for w in self.holding(at)}

    def retry_matters(self, r):
        """Whether the windows of retried tests say something else of this record's call, or of the record alone: which tests were running, or
        which of them had started latest."""
        def said(windows, at):
            held = [w for w in windows if at is not None and w[1] <= at <= w[2]]
            latest = None
            for w in held:
                if latest is None or w[1] > latest[1]:
                    latest = w
            return {w[0] for w in held}, latest and latest[0]
        times = {q["at"] for q in self.records if r["pair"] and q["pair"] == r["pair"]} | {r["at"]}
        return any(said(self.one_each, at) != said(self.windows, at) for at in times)

    def claiming(self, r):
        return sorted({w[0] for w in self.holding(r["at"]) if any(c in r["text"] for c in w[3])})

    def claims_pass(self):
        """What each record is after the claims pass, and the contested ones."""
        test, contested = {r["key"]: r["test"] for r in self.records}, set()
        if not self.o["claims"] or not any(w[3] for w in self.windows):
            return test, contested
        placed, contests = {}, set()
        for r in self.records:
            if r["type"] != "Request":
                continue
            if self.nobody(r["test"]):
                who = self.claiming(r)
                if len(who) == 1:
                    test[r["key"]] = who[0]
                elif who:
                    contested.add(r["key"])
                    contests.add(r["pair"])
                    continue
                else:
                    continue
            if r["pair"]:
                placed[r["pair"]] = test[r["key"]]
        for r in self.records:
            if r["type"] == "Request" or not self.nobody(r["test"]):
                continue
            if r["pair"] and r["pair"] in placed:
                test[r["key"]] = placed[r["pair"]]
            elif r["pair"] and r["pair"] in contests:
                contested.add(r["key"])
            else:
                who = self.claiming(r)
                if len(who) == 1:
                    test[r["key"]] = who[0]
                elif who:
                    contested.add(r["key"])
        return test, contested

    def window_pass(self, test):
        if not self.o["window"] or not self.windows:
            return test
        test, placed = dict(test), {}

        def one(at):
            held = self.holding(at)
            if self.o["mode"] == "ExclusiveOnly":
                return held[0][0] if len({w[0] for w in held}) == 1 else None
            best = None
            for w in held:
                if best is None or w[1] > best[1]:
                    best = w
            return best and best[0]

        for r in self.records:
            if r["type"] != "Request":
                continue
            if self.nobody(test[r["key"]]):
                who = one(r["at"])
                if who:
                    test[r["key"]] = who
                elif r["pair"]:
                    placed.setdefault(r["pair"], None)
                    continue
                else:
                    continue
            if r["pair"]:
                placed[r["pair"]] = test[r["key"]]
        for r in self.records:
            if r["type"] == "Request" or not self.nobody(test[r["key"]]):
                continue
            who = placed[r["pair"]] if r["pair"] and r["pair"] in placed else one(r["at"])
            if who:
                test[r["key"]] = who
        return test

    def made_during_several(self, r):
        asked = self.first.get(r["pair"], r) if r["type"] == "Response" and r["pair"] else r
        return len(self.running(asked["at"])) > 1

    def left_out(self, filed):
        """What the host's rule drops, each with its other half, and then the calls of earlier attempts."""
        ids = {t["id"] for t in self.tests}
        unknown = {r["key"] for r in self.records if self.nobody(filed[r["key"]]) or (self.o["fold"] and filed[r["key"]] not in ids)}
        rule = {"null": lambda r: False, "none": lambda r: False, "all": lambda r: True, "redis": lambda r: r["service"] == "redis"}[self.o["drop"]]
        dropped = {r["key"] for r in self.records if r["key"] in unknown and rule(r)}
        pairs = {r["pair"] for r in self.records if r["key"] in dropped and r["pair"]}
        dropped |= {r["key"] for r in self.records if r["pair"] in pairs}
        kept = [r for r in self.records if r["key"] not in dropped]
        began = {}
        for r in kept:
            if r["pair"] and r["at"] is not None:
                began[r["pair"]] = min(began.get(r["pair"], r["at"]), r["at"])
        earlier = set()
        for r in kept:
            at = began.get(r["pair"], r["at"]) if r["pair"] else r["at"]
            if at is not None and at < self.last_start.get(filed[r["key"]], at):
                earlier.add(r["key"])
        return dropped, earlier


seen, unexplained, wrong = Counter(), [], []
for old, new in zip(before, after):
    n = new["n"]
    assert {k: old[k] for k in ("n", "options", "tests", "records")} == {k: new[k] for k in ("n", "options", "tests", "records")}, f"{n}: other input"
    o, rules = new["options"], Reading(new)
    by_key = {r["key"]: r for r in new["records"]}
    blank_ids = any(r["test"] and not r["test"].strip() for r in new["records"])
    claimed, contested = rules.claims_pass()
    seen["captures"] += 1

    # 1. What differs, and why.
    contested_replies = {k for k in contested if by_key[k]["type"] == "Response"
                         and by_key[k]["pair"] and any(q in contested and by_key[q]["pair"] == by_key[k]["pair"] and by_key[q]["type"] == "Request" for q in contested)}
    was = {a["key"]: a for a in old["after"]}
    now = {a["key"]: a for a in new["after"]}
    moved = set()
    retried = {r["key"] for r in new["records"] if rules.retry_matters(r)}
    for key in was.keys() | now.keys():
        a, b = was.get(key), now.get(key)
        if a == b:
            continue
        if a and b and not a["test"].strip() and not b["test"].strip() and {**a, "test": "", "name": ""} == {**b, "test": "", "name": ""}:
            seen["a white-space id read as none"] += 1
        elif key in contested_replies:
            moved.add(key)
            seen["a contested call's response filed with its request"] += 1
        elif key in retried:
            moved.add(key)
            seen["a call that a retried test's one window held, or won, wrongly"] += 1
        else:
            unexplained.append((n, key, a, b))
    # The replay's order: the same, but where a white-space id was, or a call changed its test. A call-tree replay goes test by test in
    # the order they come up, so there a group can come up sooner, and each test's own calls are compared. A reply that its capturer gave
    # another test than its request is replayed beside the request, so it moves with the request's group and is left out; and so are the
    # records that share a pair id with one that moved, as it takes its place among them.
    blank = {a["key"] for a in old["after"] if a["test"] and not a["test"].strip()}
    tests_of = {}
    for a in old["after"]:
        if by_key[a["key"]]["pair"]:
            tests_of.setdefault(by_key[a["key"]]["pair"], set()).add(a["test"])
    apart = {a["key"] for a in old["after"] if (blank or moved) and len(tests_of.get(by_key[a["key"]]["pair"], ())) > 1}
    apart |= {r["key"] for r in new["records"] if r["pair"] and r["pair"] in {by_key[k]["pair"] for k in moved}}
    def orders(run):
        tests = {}
        for a in run["after"]:
            if a["key"] in was and a["key"] in now and a["key"] not in moved | blank | apart:
                tests.setdefault(a["test"] if blank or moved else "all", []).append(a["key"])
        return tests
    if orders(old) != orders(new):
        unexplained.append((n, "order", orders(old), orders(new)))

    def rest(run):
        out = []
        for d in run["diagnostics"]:
            if EXCLUSIVE.match(d) or CONTESTED.match(d) or (blank_ids and ORPHANS.match(d)):
                continue
            if (contested_replies or retried) and (DROPPED.match(d) or LEFT.match(d) or EARLIER.match(d) or d.startswith("ResultDefaulted: ")):
                continue
            out.append(d)
        return out

    if rest(old) != rest(new):
        unexplained.append((n, "diagnostics", old["diagnostics"], new["diagnostics"]))
    if number(old, EXCLUSIVE) != number(new, EXCLUSIVE):
        seen["the ExclusiveOnly line's number"] += 1
        if o["mode"] != "ExclusiveOnly" or not o["window"]:
            unexplained.append((n, "an ExclusiveOnly line without the mode", old["diagnostics"], new["diagnostics"]))
    if number(old, CONTESTED) != number(new, CONTESTED):
        seen["the contested line's number"] += 1
        if not contested_replies and not retried:
            unexplained.append((n, "a contested line changed with no contested reply", old["diagnostics"], new["diagnostics"]))
    if blank_ids and [d for d in old["diagnostics"] if ORPHANS.match(d)] != [d for d in new["diagnostics"] if ORPHANS.match(d)]:
        seen["a white-space id no longer counted again"] += 1

    # 2. The changed version by itself.
    if number(new, CONTESTED) != len(contested):
        wrong.append((n, "contested", number(new, CONTESTED), len(contested)))
    seen["contested records"] += len(contested)
    if number(new, EXCLUSIVE) > number(new, DROPPED) + number(new, LEFT):
        wrong.append((n, "ExclusiveOnly is more than what was dropped and what was left", new["diagnostics"]))
    if number(old, EXCLUSIVE) > number(old, DROPPED) + number(old, LEFT):
        seen["captures where the release before said more than was dropped and left"] += 1
    # What the host was asked about, or, where no rule was given, the replayed records with no test: those the lines describe.
    if o["drop"] != "null":
        left = [k for k, t in new["asked"].items() if rules.nobody(t)]
        dropped = [k for k in left if o["drop"] == "all" or (o["drop"] == "redis" and by_key[k]["service"] == "redis")]
    elif not o["fold"]:
        left, dropped = [k for k, a in now.items() if rules.nobody(a["test"])], []
    else:
        left = None
    if left is not None:
        several = sum(rules.made_during_several(by_key[k]) for k in left) if o["window"] and o["mode"] == "ExclusiveOnly" else 0
        seen["captures whose ExclusiveOnly number was checked"] += 1
        seen["records left by an overlap"] += several
        if number(new, EXCLUSIVE) != several:
            wrong.append((n, "ExclusiveOnly", number(new, EXCLUSIVE), several, o))
        if number(old, EXCLUSIVE) != several:
            seen["captures where the release before was wrong"] += 1
    if not o["merge"]:
        filed = rules.window_pass(claimed)
        seen["captures filed by the reading"] += 1
        dropped, earlier = rules.left_out(filed)
        if set(now) != set(by_key) - dropped - earlier:
            wrong.append((n, "left out", sorted(set(by_key) - set(now)), sorted(dropped | earlier)))
        left_without = sum(rules.nobody(filed[k]) for k in by_key if k not in dropped)
        for line, count in ((DROPPED, len(dropped)), (LEFT, left_without), (EARLIER, len(earlier))):
            if number(new, line) != count:
                wrong.append((n, line.pattern, number(new, line), count, new["diagnostics"]))
        seen["records of earlier attempts left out"] += len(earlier)
        for key, a in now.items():
            want = filed[key]
            if rules.nobody(want):
                want = "outside" if o["fold"] else ("" if not want.strip() else want)
            elif o["fold"] and new["tests"] and want not in {t["id"] for t in new["tests"]}:
                want = "outside"
            if o["fold"] and not new["tests"]:
                want = "outside"
            if a["test"] != want:
                wrong.append((n, key, a["test"], want))

for what, count in sorted(seen.items()):
    print(f"{count:7}  {what}")
print(f"{len(unexplained):7}  UNEXPLAINED differences")
for u in unexplained[:6]:
    print("        ", str(u)[:900])
print(f"{len(wrong):7}  places where the change and the reading disagree")
for w in wrong[:6]:
    print("        ", str(w)[:900])
sys.exit(1 if unexplained or wrong else 0)
