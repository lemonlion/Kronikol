"""The last code review's simulation: suites whose truth is known, written in 147 kinds of file (the order of its records, how finely times and durations are
written, what lacks them, levels that jump, failing tests, Promise.all, user actions and the command's flags). Each kind is read by each build and by the model.

    python -B kinds.py <out folder> <label=folder of a build,...> <runner> [family ...]     # the last build named is held to the model (../spec/r1f_rule.py)

<runner> is kinds/kinds.csproj, built. Prints, per kind and build, what is wrong: a row under a wrong parent (flat: under the right top-level step only), an
assertion, a call, a note or a call drawn below a wrong bar; then the totals."""
import collections, concurrent.futures, json, math, os, pathlib, random, shutil, subprocess, sys, tempfile

HERE = pathlib.Path(__file__).resolve().parent
sys.dont_write_bytecode = True
sys.stdout.reconfigure(encoding="utf-8")
PER, SEEDS = 30, {"files": 3, "jumps": 5, "failing": 5, "at-once": 3, "actions": 3}
KEYWORDS = ["Given", "When", "Then", "And"]


# ─── The suites ───
class Node:
    def __init__(self, name, level, parent):
        self.name, self.level, self.parent, self.kids, self.start, self.end, self.bg = name, level, parent, [], 0, 0, False

    def top(self):
        return self if self.parent is None else self.parent.top()

    def ancestors(self):
        while self.parent is not None:
            self = self.parent
            yield self


class Run:
    """One test, its steps one after another: what happened, in its order (events), with the truth of every assertion and call."""

    def __init__(self, rng, kind):
        self.rng, self.kind, self.n, self.speed = rng, kind, 0, kind.get("speed", 1.0)
        self.nodes, self.asserts, self.calls, self.events, self.roots = [], [], [], [], []
        self.build()

    def build(self):
        self.t = 1000 + self.rng.random() * 50
        for _ in range(self.rng.randint(2, 4)):
            self.roots.append(self.step(0, None))
            self.gap()
        self.end = self.t

    def name(self, letter):
        self.n += 1
        return f"{letter}{self.n}"

    def go(self, a, b):
        self.t += (a + (b - a) * self.rng.random()) * self.speed

    def gap(self):
        self.go(0, 0.2) if self.rng.random() < 0.75 else self.go(0.5, 6)
        if self.kind.get("gapcalls") and self.rng.random() < self.kind["gapcalls"]:
            self.call(None)
            self.go(0, 0.5)

    def call(self, node):
        start = self.t
        self.go(0.1, 4) if self.rng.random() < 0.8 else self.go(5, 30)
        self.calls.append((self.name("c"), start, self.t, node))

    def check(self, node):
        name = self.name("a")
        self.asserts.append((name, self.t, node))
        self.events.append(("assert", name, self.t, node))

    def step(self, level, parent):
        node = Node(self.name("s"), level, parent)
        node.start = self.t
        self.events.append(("begin", node))
        self.nodes.append(node)
        self.go(0, 0.15)
        for _ in range(self.rng.choice([0, 1, 1, 2, 2, 3])):
            what = self.rng.random()
            if what < 0.4 and level < 2:
                node.kids.append(self.step(level + 1, node))
                self.go(0, 0.15) if self.rng.random() < 0.8 else self.go(0.3, 3)
            elif what < 0.7:
                self.call(node)
                self.go(0, 0.2)
            elif what < 0.9:
                self.check(node)
                self.go(0, 0.1)
            else:
                self.go(0, 3)
        if self.rng.random() < 0.4:
            self.check(node)
            self.go(0, 0.05)
        node.end = self.t
        self.events.append(("end", node))
        return node


class AtOnce(Run):
    """The same with steps that sometimes run at once, as Promise.all runs them."""

    def build(self):
        r, t, tree = self.rng, 1000 + self.rng.random() * 50, []
        for _ in range(r.randint(2, 4)):
            if r.random() < 0.15:
                starts = [t + r.random() * 0.3 * self.speed for _ in range(r.choice([2, 2, 3]))]
                t = max([self.branch(0, None, start, self.roots, tree) for start in sorted(starts)])
            else:
                t = self.branch(0, None, t, self.roots, tree)
            t += r.random() * (0.2 if r.random() < 0.75 else 6) * self.speed
        self.end = t
        first, ended = [], []

        def walk(events):
            for e in events:
                if e[0] == "node":
                    first.append(("begin", e[1]))
                    ended.append((e[1].end, ("end", e[1])))
                    walk(e[2])
                else:
                    first.append(e)
                    ended.append((e[2], e))
        walk(tree)
        self.events = [e for _, e in sorted(ended, key=lambda x: x[0])] if self.kind.get("order") == "post" else first

    def branch(self, level, parent, t, siblings, events):
        r, mine = self.rng, []
        node = Node(self.name("s"), level, parent)
        node.start = t
        self.nodes.append(node)
        siblings.append(node)
        events.append(("node", node, mine))
        after = lambda a, b: (a + (b - a) * r.random()) * self.speed

        def check():
            name = self.name("a")
            self.asserts.append((name, t, node))
            mine.append(("assert", name, t, node))
        t += after(0, 0.15)
        for _ in range(r.choice([0, 1, 1, 2, 2, 3])):
            what = r.random()
            if what < 0.45 and level < 2:
                if r.random() < 0.4:
                    starts = sorted(t + r.random() * 0.3 * self.speed for _ in range(r.choice([2, 2, 3])))
                    t = max(self.branch(level + 1, node, start, node.kids, mine) for start in starts)
                else:
                    t = self.branch(level + 1, node, t, node.kids, mine)
                t += after(0, 0.15)
            elif what < 0.75:
                start = t
                t += after(0.1, 4) if r.random() < 0.8 else after(5, 30)
                self.calls.append((self.name("c"), start, t, node))
                t += after(0, 0.2)
            elif what < 0.92:
                check()
                t += after(0, 0.1)
            else:
                t += after(0, 3)
        if r.random() < 0.4:
            check()
            t += after(0, 0.05)
        node.end = t
        return t


# ─── The files ───
def as_fine_as(t, written):
    return {"ms": lambda: float(math.floor(t)), "tick": lambda: math.floor(t * 10000) / 10000, "us": lambda: math.floor(t * 1000) / 1000}[written]()


def at(ms):
    seconds, ticks = divmod(int(round(ms * 10000)), 10_000_000)
    return f"2026-12-01T{10 + seconds // 3600:02d}:{seconds % 3600 // 60:02d}:{seconds % 60:02d}.{ticks:07d}Z"


def tests_file(run, kind, rng, test):
    written = kind.get("ts", "ms")
    for i, root in enumerate(run.roots):
        root.bg = i < kind.get("bg", 0)
    untimed = kind.get("untimed", 0)
    run.untimed = {n for n in run.nodes if rng.random() < untimed and (kind.get("untimedkind") != "nested" or n.level > 0)}

    def duration(n):
        how, length = kind.get("dur", "diff"), n.end - n.start
        if how is None or (how == "notop" and n.level == 0) or (how == "nonest" and n.level > 0) or (how == "noleaf" and not n.kids):
            return None
        rounded = {"round": lambda: float(round(length)), "floor": lambda: float(math.floor(length)), "ceil": lambda: float(math.ceil(length)), "exact": lambda: round(length, 4)}
        return rounded.get(how, lambda: as_fine_as(n.end, written) - as_fine_as(n.start, written))()

    def step(n):
        record = dict(event="step", testId=test, text=n.name, level=n.level, timestamp=at(as_fine_as(n.start, written)))
        if (d := duration(n)) is not None:
            record["durationMs"] = round(d, 4)
        if n.level == 0 and n.bg:
            record["background"] = True
        if n in run.untimed:
            record.pop("timestamp")
            record.pop("durationMs", None)
        return record
    assertion = lambda name, t: dict(event="assertion", testId=test, text=name, status="passed", timestamp=at(as_fine_as(t, written)))

    order, place = kind.get("order", "pre"), kind.get("asserts", "in")
    begins_or_ends = "end" if order == "post" else "begin"
    steps = [step(e[1]) for e in run.events if e[0] == begins_or_ends]
    asserts = [assertion(e[1], e[2]) for e in run.events if e[0] == "assert"]
    records = {"before": asserts + steps, "after": steps + asserts}.get(place) \
        or [assertion(e[1], e[2]) if e[0] == "assert" else step(e[1]) for e in run.events if e[0] in ("assert", begins_or_ends)]
    if order.startswith("time"):
        time, of = (lambda r: r.get("timestamp") or ""), (lambda event: [r for r in records if (r["event"] == "step") == event])
        if order == "time-random":
            rng.shuffle(records)
        records = sorted(records, key=time, reverse=True) if order == "time-desc" else sorted(of(True) + of(False), key=time) if order == "time-steps" \
            else sorted(of(False) + of(True), key=time) if order == "time-asserts" else sorted(records, key=lambda r: (time(r), r["text"])) if order == "time-text" else sorted(records, key=time)
    return [dict(event="start", testId=test, testName=test, feature="F", timestamp=at(as_fine_as(900, written)))] + records \
        + [dict(event="end", testId=test, status="passed", timestamp=at(as_fine_as(run.end + 5, written)))]


def jumping(run, kind, rng, test):
    """A reporter whose level counts the steps it does not write (a wrapper, a hook, an expect.toPass)."""
    records, own = tests_file(run, kind, rng, test), random.Random(test + "j")
    for n in run.nodes:
        n.jump = n.level > 0 and own.random() < kind.get("jump", 0.25)
    level = {n.name: n.level + n.jump + sum(a.jump for a in n.ancestors()) for n in run.nodes}
    for r in records:
        if r["event"] == "step":
            r["level"] = level[r["text"]]
    return records


def failing(run, kind, rng, test):
    """A test that fails at the last thing of one of its top-level steps: the steps after it are written as skipped, with no time."""
    if not kind.get("fail"):
        return tests_file(run, kind, rng, test)
    own = random.Random(test + "f")
    at_step = own.randrange(max(1, len(run.roots) - 1)) if len(run.roots) > 1 else 0
    bad, gone = run.roots[at_step], set()

    def drop(n):
        gone.add(n.name)
        for kid in n.kids:
            drop(kid)
    for root in run.roots[at_step + 1:]:
        drop(root)
    run.asserts = [a for a in run.asserts if a[2].name not in gone]
    run.calls = [c for c in run.calls if c[3] is None or c[3].name not in gone]
    run.events = [e for e in run.events if not (e[0] == "assert" and e[3].name in gone)]
    name = "f" + bad.name[1:]
    run.asserts.append((name, bad.end, bad))
    run.events.insert(next(i for i, e in enumerate(run.events) if e[0] == "end" and e[1] is bad), ("assert", name, bad.end, bad))
    records = tests_file(run, kind, rng, test)
    for r in records:
        if r["event"] == "step" and r["text"] in gone:
            r.pop("timestamp", None)
            r.pop("durationMs", None)
            r["status"] = "skipped"
        if (r["event"] == "step" and r["text"] == bad.name) or (r["event"] == "assertion" and r["text"] == name):
            r.update(status="failed", error="boom")
        if r["event"] == "end":
            r["status"] = "failed"
    run.untimed = {n for n in run.nodes if n.name in gone}
    return records


def with_keywords(run, kind, rng, test):
    records, tops = tests_file(run, kind, rng, test), {r.name: KEYWORDS[min(i, 3)] for i, r in enumerate(run.roots)}
    for r in records:
        if r["event"] == "step" and r["text"] in tops:
            r["keyword"] = tops[r["text"]]
    return records


def capture(run, kind, test):
    """The calls, and with actions a user action around most of them and an onward call within some."""
    written, out, actions, rng = kind.get("cts", "tick"), [], [], random.Random(test + str(len(run.calls)))

    def pair(base, start, end):
        out.append(dict(base, type="Request", timestamp=at(as_fine_as(start, written))))
        out.append(dict(base, type="Response", statusCode="200", timestamp=at(as_fine_as(end, written))))
    for name, start, end, node in run.calls:
        web = kind.get("ui") and rng.random() < 0.7
        if web:
            actions.append(("u" + name[1:], max(node.start if node else start - 0.05, start - rng.random() * 0.1 * run.speed), node))
        base = dict(testId=test, testName=test, method="GET", uri="http://svc/" + name, serviceName="Svc", callerName="Web" if web else "Test", requestResponseId=f"{test}-{name}")
        pair(base, start, end)
        if kind.get("onward") and rng.random() < 0.6:
            within = (end - start) * 0.2
            pair(dict(base, uri="http://db/d" + name[1:], serviceName="Db", callerName="Svc", requestResponseId=f"{test}-{name}d"), start + within, end - within)
    actions.sort(key=lambda a: a[1])
    for i, (name, start, _) in enumerate(actions):
        begun, over = as_fine_as(start, "ms"), as_fine_as(actions[i + 1][1] if i + 1 < len(actions) else run.end, "ms")
        out.append(dict(kind="ui", type="Request", method="click", uri="ui://h/" + name, serviceName="Web", callerName="User", testId=test, testName=test,
                        requestResponseId=f"{test}-{name}", timestamp=at(begun), durationMs=max(0, round(over - begun, 4))))
    run.actions = actions
    return out


# ─── The kinds ───
def quick(kinds):
    """Each also with steps ten times as quick, most of them well within a millisecond."""
    return {**kinds, **{"q-" + name: dict(kind, speed=0.1) for name, kind in kinds.items()}}


BEFORE = dict(ts="ms", dur="diff", order="pre", asserts="before")
PLACED, PHASED = dict(BEFORE, asserts="in"), dict(pfs=True, setup=True)
FINE = dict(PLACED, ts="tick", dur="exact")
ACTIONS = dict(BEFORE, ui=True, onward=True)
KINDS = {
    "files": quick({
        "inplace": PLACED, "before": BEFORE, "after": dict(PLACED, asserts="after"),
        "post": dict(PLACED, order="post"), "post-before": dict(BEFORE, order="post"), "post-after": dict(PLACED, order="post", asserts="after"),
        "sorted-steps": dict(PLACED, order="time-steps"), "sorted-asserts": dict(PLACED, order="time-asserts"), "sorted-text": dict(PLACED, order="time-text"),
        "sorted-random": dict(PLACED, order="time-random"), "sorted-desc": dict(PLACED, order="time-desc"),
        "bg-ref": dict(BEFORE, bg=1), "bg-inplace": dict(PLACED, bg=1), "bg-post": dict(PLACED, bg=1, order="post"), "bg-post-before": dict(BEFORE, bg=1, order="post"),
        "round": dict(PLACED, dur="round"), "ceil": dict(PLACED, dur="ceil"), "floor": dict(PLACED, dur="floor"),
        "untimed": dict(PLACED, untimed=0.15), "untimed-post": dict(PLACED, untimed=0.15, order="post"), "untimed-before": dict(BEFORE, untimed=0.15)}),
    "jumps": {"jump": BEFORE, "jump-inplace": PLACED, "jump-post": dict(PLACED, order="post"), "jump-fine": dict(BEFORE, ts="tick", dur="exact"), "jump-nodur": dict(BEFORE, dur=None),
              "jump-ms-slow": dict(BEFORE, speed=5), "nojump": dict(BEFORE, jump=0)},
    "failing": {f"{fail}{place}-{how}": dict(ts="ms", order="pre", asserts=place, dur=how, fail=bool(fail))
                for place in ("before", "in", "after") for how in ("diff", "round", "floor", "exact") for fail in ("", "fail-")},
    "at-once": quick({
        "ref": BEFORE, "tree-inplace": PLACED, "after": dict(PLACED, asserts="after"), "post": dict(PLACED, order="post"), "post-before": dict(BEFORE, order="post"),
        "sorted": dict(PLACED, order="time"), "sorted-steps": dict(PLACED, order="time-steps"), "sorted-desc": dict(PLACED, order="time-desc"),
        "nodur": dict(BEFORE, dur=None), "nodur-inplace": dict(PLACED, dur=None), "nonestdur": dict(BEFORE, dur="nonest"), "notopdur": dict(BEFORE, dur="notop"), "noleafdur": dict(PLACED, dur="noleaf"),
        "bg-ref": dict(BEFORE, bg=1), "bg-inplace": dict(PLACED, bg=1), "untimed-nested": dict(PLACED, untimed=0.15, untimedkind="nested"), "untimed": dict(PLACED, untimed=0.15),
        "fine": FINE, "fine-jscap": dict(FINE, cts="ms")}),
    "actions": quick({
        "ref": ACTIONS, "ref-chrono": dict(ACTIONS, flags=dict(chrono=True)), "ref-pfs-setup": dict(ACTIONS, flags=PHASED), "ref-pfs-setup-chrono": dict(ACTIONS, flags=dict(PHASED, chrono=True)),
        "ref-setup": dict(ACTIONS, flags=dict(setup=True)), "ref-bg": dict(ACTIONS, bg=1, flags=PHASED), "ref-noassertlist": dict(ACTIONS, flags=dict(PHASED, noassertlist=True)),
        "inplace-noassertlist": dict(ACTIONS, asserts="in", flags=dict(PHASED, noassertlist=True)), "post-noassertlist": dict(ACTIONS, asserts="in", order="post", flags=dict(PHASED, noassertlist=True)),
        "nodur-pfs": dict(ACTIONS, dur=None, flags=PHASED), "nodur-pfs-chrono": dict(ACTIONS, dur=None, flags=dict(PHASED, chrono=True)),
        "fine-jscap": dict(ACTIONS, ts="tick", dur="exact", cts="ms", flags=PHASED), "fine-jscap-chrono": dict(ACTIONS, ts="tick", dur="exact", cts="ms", flags=dict(PHASED, chrono=True)),
        "fine-jscap-nodur": dict(ACTIONS, ts="tick", dur=None, cts="ms", flags=PHASED), "us-round-jscap": dict(ACTIONS, ts="us", dur="round", cts="ms", flags=PHASED),
        "ms-jscap": dict(ACTIONS, cts="ms", flags=PHASED), "ms-jscap-chrono": dict(ACTIONS, cts="ms", flags=dict(PHASED, chrono=True)), "gaps": dict(ACTIONS, gapcalls=0.4, flags=PHASED)}),
}
WRITERS = {"files": tests_file, "jumps": jumping, "failing": failing, "at-once": tests_file, "actions": with_keywords}


# ─── The grades ───
def grade(run, answer, counts):
    rows = {address: text.split()[-1].lower() for address, text in answer["rows"].items()}
    where, by = {name: address for address, name in rows.items()}, {n.name: n for n in run.nodes}
    above = lambda address: rows.get(address.rsplit(".", 1)[0]) if "." in address else None
    drawn = {n.name for n in run.roots if not n.bg and n not in run.untimed}

    def verdict(got, node):
        host = by.get(got)
        return "right" if got == node.name else "none" if host is None else "right" if host in node.ancestors() else "wrong"
    for n in run.nodes:
        address, want = where.get(n.name), n.parent.name if n.parent else None
        flat = address and n.parent and rows.get(address.split(".")[0]) == n.top().name
        counts["row", "wrong" if address is None else "right" if above(address) == want else "flat" if flat else "wrong"] += 1
    for name, _, node in run.asserts:
        if name in where:
            counts["assertion", verdict(above(where[name]), node)] += 1
    truth = {name: node for name, _, _, node in run.calls}
    truth.update({"d" + name[1:]: node for name, _, _, node in run.calls})
    truth.update({name: node for name, _, node in run.actions})
    notes, bar = {name: node for name, _, node in run.asserts}, None
    for kind, *rest in answer["stream"]:
        if kind == "bar":
            bar = rest[0].split()[-1].lower()
        elif kind in ("note", "req", "ui"):
            name = rest[0].split()[-1].lower() if kind == "note" else rest[0]
            node = (notes if kind == "note" else truth).get(name)
            if node is None:
                continue
            what = "note" if kind == "note" else "action" if kind == "ui" else "call"
            if kind != "note":
                counts[what, verdict(rows.get(rest[1]), node)] += 1
            if node.top().name in drawn:
                counts[what + " drawn", "right" if bar == node.top().name else "wrong"] += 1


def against_model(folder, answer, counts):
    sys.path.insert(0, str(HERE.parent / "spec"))
    import r1_rule as r1, r1d_rule as r1d, r1f_rule as r1f
    if not getattr(against_model, "installed", False):
        r1f.install()
        against_model.installed = True
    with tempfile.TemporaryDirectory() as case:
        shutil.copy(folder / "tests.ndjson", case)
        shutil.copy(folder / "calls.ndjson", pathlib.Path(case) / "interactions.ndjson")
        result, _ = r1d.run_case(case, "b")
    for _, m, answers in result.scenarios:
        listed = list(r1.walk(m.bg_roots + m.own_roots))
        if not listed:
            continue
        built = answer[listed[0].rec.test_id]
        counts["trees"] += 1
        counts["trees that differ"] += {r.address: (r.text or "").split()[-1].lower() for r in listed} != {a: t.split()[-1].lower() for a, t in built["rows"].items()}
        reads = {e[1]: None if e[2] == "-" else e[2] for e in built["stream"] if e[0] in ("req", "ui")}
        for a in answers:
            name = a.rec.uri.rsplit("/", 1)[-1]
            if not a.rec.is_response and name in reads:
                counts["calls"] += 1
                counts["calls that differ"] += (a.step or None) != reads[name]


def one(family, name, out, builds, runner):
    kind, counts, model = KINDS[family][name], {label: collections.Counter() for label in builds}, collections.Counter()
    folder, runs, jobs = out / family / name, {}, []
    shutil.rmtree(folder, ignore_errors=True)
    for seed in range(SEEDS[family]):
        rng, tests, calls = random.Random(f"{seed}"), [], []
        for i in range(PER):
            run = runs[seed, f"t{i}"] = (AtOnce if family == "at-once" else Run)(rng, kind)
            tests += WRITERS[family](run, kind, rng, f"t{i}")
            calls += capture(run, kind, f"t{i}")
        case = folder / str(seed)
        case.mkdir(parents=True)
        for file, records in (("tests.ndjson", tests), ("calls.ndjson", calls)):
            (case / file).write_text("\n".join(map(json.dumps, records)) + "\n", encoding="utf-8")
        jobs.append(case)
    for label, build in builds.items():
        listed = folder / f"{label}.jsonl"
        listed.write_text("\n".join(json.dumps(dict(kind.get("flags", {}), tests=str(c / "tests.ndjson"), calls=str(c / "calls.ndjson"), out=str(c / f"{label}.json"))) for c in jobs) + "\n", encoding="utf-8")
        ran = subprocess.run([runner, build, str(listed)], cwd=folder, capture_output=True, text=True, encoding="utf-8", errors="replace", env=dict(os.environ, KRONIKOL_HISTORY="off", KRONIKOL_KEEP_RUNS="off"))
        for seed, case in enumerate(jobs):
            answer = json.loads((case / f"{label}.json").read_text(encoding="utf-8")) if (case / f"{label}.json").exists() else {"threw": ran.stderr[-800:]}
            if "threw" in answer:
                raise SystemExit(f"{family}/{name} seed {seed} on {label}: {answer['threw'][:800]}")
            for i in range(PER):
                grade(runs[seed, f"t{i}"], answer["tests"][f"t{i}"], counts[label])
            # The model has no user actions and no flags.
            if label == list(builds)[-1] and family != "actions":
                against_model(case, answer["tests"], model)
    shutil.rmtree(folder, ignore_errors=True)
    return family, name, counts, model


def main():
    out, runner = pathlib.Path(sys.argv[1]).resolve(), str(pathlib.Path(sys.argv[3]).resolve())
    builds = dict(pair.split("=", 1) for pair in sys.argv[2].split(","))
    chosen, columns = sys.argv[4:] or list(KINDS), [("row", "wrong"), ("row", "flat"), ("assertion", "wrong"), ("assertion", "none"), ("note drawn", "wrong"), ("call", "wrong"), ("call", "none"), ("call drawn", "wrong")]
    print(f"{'kind of file':32}" + "".join(f"{a} {b}".rjust(22) for a, b in columns) + "      " + " / ".join(builds))
    totals, model = {label: collections.Counter() for label in builds}, collections.Counter()
    with concurrent.futures.ProcessPoolExecutor(int(os.environ.get("KINDS_AT_ONCE", os.cpu_count() or 4))) as pool:
        for family, name, counts, differ in pool.map(one, *zip(*[(f, n, out, builds, runner) for f in chosen for n in KINDS[f]])):
            print(f"{family + '/' + name:32}" + "".join(" / ".join(str(counts[label][column]) for label in builds).rjust(22) for column in columns), flush=True)
            for label in builds:
                totals[label].update(counts[label])
            model.update(differ)
    print("\nin all, wrong or none of how many:")
    for what in sorted({key[0] for t in totals.values() for key in t}):
        print("  " + what.ljust(18) + "".join(f"{label}: " .rjust(12) + f"{totals[label][what, 'wrong']} wrong, {totals[label][what, 'none'] + totals[label][what, 'flat']} {'flat' if what == 'row' else 'none'} of "
                                              f"{sum(n for (w, _), n in totals[label].items() if w == what)}" for label in builds))
    print(f"\nmodel against {list(builds)[-1]}: {dict(model)}")


if __name__ == "__main__":
    main()
